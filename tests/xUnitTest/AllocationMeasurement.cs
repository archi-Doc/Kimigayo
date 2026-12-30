// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Reflection.Emit;
using System.Runtime;
using Kimi.Compiler;
using Kimi.Compiler.Target;
using Xunit;

namespace XunitTest;

internal static class AllocationMeasurement
{
    // The standard window of every warm compiler-allocation regression, both on the measuring thread: warm-up operations,
    // then measured ones. After p operations on the measured state and b operations of this helper (b = 4 for the standard
    // window), a window of b + 8 operations adds entries k(p + b) + 1 to k(p + 2b + 8) of a leak of k entries per operation;
    // for p <= 8 that range doubles, so it contains a growth of any doubling storage whose first capacity is below
    // k(p + 2b + 8), k(p + 16) for the standard window. Call sites pass no counts and run no warm-up of their own.
    internal const int WarmupOperations = 4;
    internal const int MeasuredOperations = 12;

    // ArrayPool<T>.Shared empties every thread's pooled buffers when it trims under High memory pressure after a full
    // collection, or after any collection of a pool first used in the process; the next Rent then allocates. A window with
    // pooled-buffer events that all have such a cause, or a full pool, is invalid, and another warm-up and window follow; any
    // other pooled allocation, such as storage that first grows after the warm-up, is measured.
    // The first tier-0 run of a comparison creates EqualityComparer<T>.Default or Comparer<T>.Default (88 bytes on .NET 10)
    // once per process, charged to the running thread; optimized code needs none. A comparison that OSR or inlined code ran
    // first therefore creates it whenever tiering first runs it at tier 0, such as in a callee first called on its own once its
    // caller's tier-1 code stops inlining it. A window that allocated while the measuring thread compiled such a comparer's
    // class constructor, as the runtime's JIT events report in the thread's order between the window's two markers, is invalid
    // in the same way; any other compilation excuses nothing. The whole window is invalid, so the operation's own one-time
    // allocation in it is not measured either, as with a trim. Not covered: a comparer whose class constructor is precompiled
    // (ReadyToRun) or shared (a reference type T) or was compiled by another thread before this one ran it. Cost: every
    // compilation in the process sends the listener an event, each window compiles a start marker, and a window that allocated
    // while compiling compiles an end marker and waits for it (at most MarkerWait; nothing is excused without it).
    private const int MaximumWindows = 3;

    private const string PoolSource = "System.Buffers.ArrayPoolEventSource";

    private static readonly TimeSpan MarkerWait = TimeSpan.FromSeconds(10);

    // MeasureSeries' unmeasured runs of one size at most: ArrayPool<T>.Shared's shared stacks hold at most 32 buffers of one length
    // per core, a run that finds one there takes at least one out, and the last run allocates.
    private static readonly int MaximumSettlingRuns = (32 * Environment.ProcessorCount) + 1;

    private static readonly PoolEvents Pool = new();

    private static readonly CompileEvents Compiles = new();

    // Keep test-runner execution context and thread setup outside the measured interval: the operation runs on a compiler thread
    // of its own (CompilerThread.Create), where every site runs inline. The result is the largest allocation of MeasuredOperations
    // consecutive operations of the valid window, the whole standard window. Zero remains a strict assertion at every call site.
    internal static long Measure(Action operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        FreezeLibraries();
        return OnNewThread(() =>
        {
            Pool.RecordCurrentThread();
            List<string>? causes = null;
            var run = 0;
            for (var window = 1; window <= MaximumWindows; window++)
            {
                var trims = Pool.Trims;
                for (var i = 0; i < WarmupOperations; i++)
                {
                    operation();
                }

                // The counter before and after each of the window's b + 8 operations (12, then 28 and 60).
                run += WarmupOperations;
                var readings = new long[run + 8 + 1];
                var events = Pool.OnCurrentThread;
                var marker = CompileEvents.Start();
                RetireAllocationContext();
                var compiled = JitInfo.GetCompiledMethodCount(currentThread: true);
                readings[0] = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 1; i < readings.Length; i++)
                {
                    operation();
                    readings[i] = GC.GetAllocatedBytesForCurrentThread();
                }

                compiled = JitInfo.GetCompiledMethodCount(currentThread: true) - compiled;
                run += readings.Length - 1;
                var largest = Largest(readings);
                var cause = Pool.FollowTrims(events, trims) ? "High-pressure ArrayPool trims or full pools"
                    : largest > 0 && compiled > 0 && Compiles.CreatedComparer(marker, MarkerWait) ? $"a default comparer created on the measuring thread, {largest} bytes"
                    : null;
                if (cause is null)
                {
                    return largest;
                }

                (causes ??= []).Add($"window {window}: {cause}");
            }

            throw new InvalidOperationException($"All {MaximumWindows} allocation windows were invalid ({string.Join("; ", causes!)}).");
        });
    }

    // The allocation of one run of an operation that cannot repeat on its state: a cold first build or analysis, or a designed
    // second pass. Measure is the rule otherwise. It runs on a compiler thread, the calling thread when it is one, after the step
    // that retires the thread's allocation context; no warm-up, no repeated or retried window and no excused cause.
    internal static long MeasureOnce(Action operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        FreezeLibraries();
        if (!CompilerThread.IsCurrent)
        {
            return CompilerThread.Run(operation, static operation => MeasureOnce(operation));
        }

        RetireAllocationContext();
        var before = GC.GetAllocatedBytesForCurrentThread();
        operation();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    // The allocations of a cold scaling series, sizes in ascending order: for each index, fresh(index) makes that size's fresh state
    // outside any window and returns the run that MeasureOnce measures, the operation the series measures and nothing else (what that
    // operation reads, such as a built body, belongs to the state). Before each measured run, unmeasured runs of fresh copies of its
    // size until one settles the pools' shared stacks (RentEvents; the owner's O-738 (A)): the process's one-time initialization of
    // the operation (class constructors, the runtime's first instantiations) falls in no measured run, and every size is measured in
    // the same process state, alone or after other tests (R5-M172). That one-time cost stays measured and bounded on the check path
    // by its owner, MirBuildTest.AFreshProcessPaysLittleOnceForItsFirstBuild. A size's own kept state falls in no measured run
    // either: process-wide storage that grows to the largest size run so far, such as a table kept for reuse, is paid by the size's
    // settling run, and no series' path has one (a search of src/Kimi's static declarations, G650 (C)); storage that keeps something
    // of every run still shows, as the measured run adds its own. A series has no warm-up of its own. Its runs compare only in one
    // process state (G650): the test process runs without tiered compilation (xUnitTest.csproj), the series runs in
    // AllocationIsolationCollection, where no other collection runs beside it, or it refuses before it makes any state, and each
    // run, an unmeasured one too, has a new compiler thread, whose own pooled buffers are empty. A thread's pooled buffers are
    // process state that the series does not control: ArrayPool<T>.Shared empties them when it trims under High memory pressure,
    // and they hold what the thread ran before, so on one thread a run paid a buffer that its neighbours found pooled. On a new
    // thread a run pays the pooled buffers it rents, a constant or the size's own, as observed on every series; the rule
    // guarantees the thread's own buffers. The pool's shared stacks hold what a thread returned while its own slot of that length
    // was full, another test's thread or the operation's own: a size that found such a buffer paid less than its neighbours (PLAN
    // G650 (C)). Cost: one thread per run, and a run's buffers become garbage with it (a Bind's syntax numbering chain, about
    // 0.69 MB of it on the large object heap). Left, not observed: a High-pressure trim inside one run, between two rents of one
    // length, adds that buffer to the run. A run has none of the runner's ExecutionContext, as Measure's windows have none. The
    // states are still made on one pooled worker, outside every run.
    internal static long[] MeasureSeries(int count, Func<int, Action> fresh)
    {
        ArgumentNullException.ThrowIfNull(fresh);
        if (TestContext.Current.TestCollection?.TestCollectionClassName != typeof(AllocationIsolationCollection).FullName)
        {
            throw new InvalidOperationException("A cold series runs in AllocationIsolationCollection: put its test in a nested AllocationTests class.");
        }

        FreezeLibraries();
        if (!CompilerThread.IsCurrent)
        {
            return CompilerThread.Run((count, fresh), static series => MeasureSeries(series.count, series.fresh));
        }

        var allocated = new long[count];
        for (var i = 0; i < count; i++)
        {
            Settle(i);
            allocated[i] = Run(fresh(i));
        }

        return allocated;

        static long Run(Action run) => OnNewThread(() => MeasureOnce(run));

        // Unmeasured runs of the size until one settles the stacks; each state is made before its run's thread counts rents.
        void Settle(int size)
        {
            using var rents = new RentEvents();
            for (var runs = 0; runs < MaximumSettlingRuns; runs++)
            {
                var run = fresh(size);
                var settled = false;
                Run(() =>
                {
                    rents.Begin();
                    run();
                    settled = rents.End();
                });
                if (settled)
                {
                    return;
                }
            }

            throw new InvalidOperationException($"The pools' shared stacks did not settle in {MaximumSettlingRuns} unmeasured runs of size {size}.");
        }
    }

    // The allocation of a warm hop (CompilerThread.Run), on its caller and on its worker, which no window on a compiler thread takes:
    // Run refuses such a caller. From a plain thread of its own, started under the calling thread's context, so that the warm-up
    // creates the thread's cached jobs whatever the calling thread ran before: the standard warm-up of hops, the step that retires
    // the allocation contexts, then MeasuredOperations hops on one worker, each reading that worker's counter. Every other measured
    // hop pauses its caller before it and its work before the reading, 1 ms, past both waits' spin, so that the caller's and the
    // worker's waits really block in the window, as well as end in the spin (G580). The result is the caller's allocation over the
    // hops and the worker's between its first and last reading, in the first window without any, else in the last of MaximumWindows: the
    // runtime makes the state of a wait once, at whichever hop first blocks or contends (a few hundred bytes for a thread and a lock, .NET 11),
    // while what a hop allocates is in every window. It needs an isolated collection
    // (AllocationIsolationCollection): another test's hop could take the worker between two hops, and the measurement then fails
    // ("two workers").
    internal static (long Caller, long Worker) MeasureHops()
    {
        (long Caller, long Worker) allocated = default;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                allocated = Hops();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        return allocated;
    }

    // PLAN G949 Stage 2 U3 (design 8, s10): a compilation reads the process's frozen library for its target (KimiLibrary.Of), which
    // the target's first reader freezes. Each measurement forces it first for two keys only, windows-x64 (the test profile's) and none
    // (TargetTriple.Invalid), so no window or run of a compilation for those measures the freeze, only the program's share; a row that
    // measures a compilation for another target forces that target's library itself (the implementation review's N7).
    private static void FreezeLibraries()
    {
        _ = KimiLibrary.Of(TargetTriple.Parse(TargetProfile.Windows.Target));
        _ = KimiLibrary.Of(TargetTriple.Invalid);
    }

    private static (long Caller, long Worker) Hops()
    {
        for (var i = 0; i < WarmupOperations; i++)
        {
            CompilerThread.Run(0, Reading);
        }

        (long Caller, long Worker) allocated = default;
        for (var window = 0; window == 0 || (window < MaximumWindows && allocated != default); window++)
        {
            RetireAllocationContext();
            var before = GC.GetAllocatedBytesForCurrentThread();
            var first = CompilerThread.Run(0, Reading);
            var last = first;
            for (var i = 1; i < MeasuredOperations; i++)
            {
                var pause = i % 2;
                Pause(pause);
                last = CompilerThread.Run(pause, Reading);
            }

            allocated = (GC.GetAllocatedBytesForCurrentThread() - before, last.Allocated - first.Allocated);
            _ = first.Worker == last.Worker ? 0 : throw new InvalidOperationException("The hops ran on two workers.");
        }

        return allocated;

        static (int Worker, long Allocated) Reading(int pause)
        {
            Pause(pause);
            return (Environment.CurrentManagedThreadId, GC.GetAllocatedBytesForCurrentThread());
        }

        static void Pause(int milliseconds)
        {
            if (milliseconds > 0)
            {
                Thread.Sleep(milliseconds);
            }
        }
    }

    // Runs a measurement on a new compiler thread (CompilerThread.Create) and returns its result, or rethrows its failure on the
    // caller with its original stack. The join bound only stops a hung measurement: a parallel Debug run can take several times
    // longer than an isolated one, so it is generous, for each of Measure's windows; no assertion at a call site depends on it.
    private static long OnNewThread(Func<long> measure)
    {
        long allocated = 0;
        Exception? failure = null;
        var thread = CompilerThread.Create(() =>
        {
            try
            {
                allocated = measure();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        if (!thread.Join(MaximumWindows * 300_000))
        {
            throw new TimeoutException("Allocation measurement did not complete.");
        }

        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        return allocated;
    }

    // A runtime pause that is not a collection can charge the unused tail of a partially used allocation context (up to ~8 KB)
    // to this thread. Retire it so zero-allocation work holds none. A gen0 collection retires it; a full one would also trim
    // shared pools (gen2 callbacks) under the measurements running on other threads.
    private static void RetireAllocationContext() => GC.Collect(0, GCCollectionMode.Forced, blocking: true);

    // The largest allocation of MeasuredOperations consecutive operations of a window's readings.
    private static long Largest(long[] readings)
    {
        long largest = 0;
        for (var i = MeasuredOperations; i < readings.Length; i++)
        {
            largest = Math.Max(largest, readings[i] - readings[i - MeasuredOperations]);
        }

        return largest;
    }

    // BufferRented, BufferAllocated and BufferTrimmed begin with the buffer's identity, its length and the pool's identity.
    private static (int Pool, int Length) PoolLength(EventWrittenEventArgs eventData) => ((int)eventData.Payload![2]!, (int)eventData.Payload[1]!);

    // ArrayPoolEventSource reports a pool's allocation or full-pool drop of a buffer synchronously on the thread that rents
    // or returns it, and each trim's memory pressure, then its drops, on the finalizer thread. The instance only keeps the
    // source enabled.
    private sealed class PoolEvents : EventListener
    {
        // Utilities.MemoryPressure.High; Low and Medium pressure trims drop only buffers left unused for 15 s or more.
        private const int HighPressure = 2;

        // The trim count after a High-pressure trim last dropped a buffer of each pool and length.
        private static readonly ConcurrentDictionary<(int Pool, int Length), long> Trimmed = new();
        private static long trims;
        private static int pressure;

        [ThreadStatic]
        private static bool recorded;

        [ThreadStatic]
        private static List<(int Pool, int Length)>? allocated;

        [ThreadStatic]
        private static int dropped;

        internal long Trims => Volatile.Read(ref trims);

        internal (int Allocated, int Dropped) OnCurrentThread => (allocated?.Count ?? 0, dropped);

        internal void RecordCurrentThread() => recorded = true;

        // Whether this thread raised pool events since the mark, each with a cause outside the measured operation: a buffer of
        // the same pool and length that a High-pressure trim dropped after the trim count `since`, or a full pool.
        internal bool FollowTrims((int Allocated, int Dropped) mark, long since)
        {
            if (this.OnCurrentThread == mark)
            {
                return false;
            }

            if (allocated?.Count > mark.Allocated)
            {
                // A trim runs as a finalizer; once the pending finalizers are done, every trim that ran in the window has
                // recorded its drops.
                GC.WaitForPendingFinalizers();
                for (var i = mark.Allocated; i < allocated.Count; i++)
                {
                    if (!Trimmed.TryGetValue(allocated[i], out var at) || at <= since)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == PoolSource)
            {
                this.EnableEvents(eventSource, EventLevel.Informational);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            switch (eventData.EventName)
            {
                case "BufferAllocated" when recorded:
                    (allocated ??= []).Add(PoolLength(eventData));
                    break;
                case "BufferDropped" when recorded:
                    dropped++;
                    break;
                case "BufferTrimPoll":
                    pressure = (int)eventData.Payload![1]!;
                    break;
                case "BufferTrimmed" when pressure == HighPressure:
                    Trimmed[PoolLength(eventData)] = Interlocked.Increment(ref trims);
                    break;
            }
        }
    }

    // The pooled rents of one run, on the run's thread from Begin to End, while the instance lives: the source raises BufferRented for
    // every rent and BufferAllocated too for one that the pool held nothing for, both synchronously on the renting thread. The run's
    // thread begins with no buffers of its own, so a length that the run rents and never allocates lay in the pool's shared stacks.
    // A run settles them when it allocates each length that it rents: a run that allocates a length found the stacks empty of it at
    // that moment, so it leaves them at that operation's own level, whatever they held before; the next run of its size, the measured
    // one, finds that level and pays one buffer of each length it rents and returns, and each one it keeps. An operation that holds
    // two buffers of one length at once leaves one there in every run, so from its second run on each run finds one and allocates one.
    // Not measured, then: how many buffers of one length a run holds at once (each size pays one of each length it returns, and those
    // it keeps).
    private sealed class RentEvents : EventListener
    {
        private readonly Dictionary<(int Pool, int Length), int> allocations = []; // Each length rented since Begin, and its allocations.
        private int thread;

        internal void Begin()
        {
            this.allocations.Clear();
            this.thread = Environment.CurrentManagedThreadId;
        }

        // On the run's thread, before it ends: no later thread with its identity counts.
        internal bool End()
        {
            this.thread = 0;
            return this.allocations.Values.All(static x => x > 0);
        }

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == PoolSource)
            {
                this.EnableEvents(eventSource, EventLevel.Verbose);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (Environment.CurrentManagedThreadId == this.thread && eventData.EventName is "BufferRented" or "BufferAllocated")
            {
                var length = PoolLength(eventData);
                this.allocations[length] = this.allocations.GetValueOrDefault(length) + (eventData.EventName == "BufferAllocated" ? 1 : 0);
            }
        }
    }

    // The runtime reports each method it compiles, with the compiling thread, on its JIT keyword (0x10); the events reach the
    // listener on one thread, in each compiling thread's order. A window is bounded by two marker methods that the measuring
    // thread compiles, named after the window; a class constructor of EqualityComparer<T> or Comparer<T>, which creates the
    // Type's default comparer, that the same thread compiled between them is in the window.
    private sealed class CompileEvents : EventListener
    {
        private const EventKeywords Jit = (EventKeywords)0x10;
        private const string StartName = "AllocationWindowStart:";
        private const string EndName = "AllocationWindowEnd:";

        // The window each thread has open, by marker, and whether the thread created a default comparer in it; then the
        // closed windows' results until the measuring thread reads them. Only the listener's thread writes Open.
        private static readonly ConcurrentDictionary<long, (long Marker, bool Comparer)> Open = new();
        private static readonly ConcurrentDictionary<long, bool> Closed = new();
        private static long markers;

        // Opens a window on the current thread: compiles its start marker and returns the marker.
        internal static long Start()
        {
            var marker = Interlocked.Increment(ref markers);
            Compile(StartName + marker);
            return marker;
        }

        // Whether the current thread created a default comparer in the window: compiles its end marker and waits at most the
        // bound for the listener to close the window; without that, nothing is excused.
        internal bool CreatedComparer(long marker, TimeSpan wait)
        {
            Compile(EndName + marker);
            var deadline = DateTime.UtcNow + wait;
            bool created;
            while (!Closed.TryRemove(marker, out created))
            {
                if (DateTime.UtcNow > deadline)
                {
                    return false;
                }

                Thread.Sleep(10);
            }

            return created;
        }

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == "Microsoft-Windows-DotNETRuntime")
            {
                this.EnableEvents(eventSource, EventLevel.Verbose, Jit);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (eventData.EventName?.StartsWith("MethodLoadVerbose", StringComparison.Ordinal) != true)
            {
                return;
            }

            var names = eventData.PayloadNames!;
            var name = eventData.Payload![names.IndexOf("MethodName")] as string ?? string.Empty;
            var thread = eventData.OSThreadId;
            if (name.StartsWith(StartName, StringComparison.Ordinal))
            {
                Open[thread] = (long.Parse(name.AsSpan(StartName.Length), CultureInfo.InvariantCulture), false);
            }
            else if (Open.TryGetValue(thread, out var open))
            {
                if (name.StartsWith(EndName, StringComparison.Ordinal))
                {
                    Open.TryRemove(thread, out _);
                    if (long.Parse(name.AsSpan(EndName.Length), CultureInfo.InvariantCulture) == open.Marker)
                    {
                        Closed[open.Marker] = open.Comparer;
                    }
                }
                else if (name == ".cctor" && eventData.Payload[names.IndexOf("MethodNamespace")] is string type &&
                    (type.StartsWith("System.Collections.Generic.EqualityComparer`1[", StringComparison.Ordinal) ||
                    type.StartsWith("System.Collections.Generic.Comparer`1[", StringComparison.Ordinal)))
                {
                    Open[thread] = (open.Marker, true);
                }
            }
        }

        // Compiles and runs a fresh empty method with the name on the current thread.
        private static void Compile(string name)
        {
            var method = new DynamicMethod(name, null, null, typeof(CompileEvents).Module, skipVisibility: true);
            method.GetILGenerator().Emit(OpCodes.Ret);
            method.CreateDelegate<Action>()();
        }
    }
}
