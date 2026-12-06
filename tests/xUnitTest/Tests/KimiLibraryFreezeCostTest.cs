// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Kimi.Compiler;
using Kimi.Compiler.Target;
using Xunit;

namespace XunitTest;

// PLAN G949 Stage 2 U2a, row s10a (design u2-design 3 and 9): the freeze's cost, once per process and target, recorded as information
// (not a gate): its wall time, the bytes it allocates and the bytes the library it returns keeps. The kept bytes are the settled heap's
// drop when that library becomes unreachable (PLAN G1800): a heap taken before and after the freeze also counted what the process
// released meanwhile, such as the shared array pools' trims that GC.GetTotalMemory(true)'s first collection queues on the finalizer
// thread and, when that collection moved the heap by less than 5%, leaves uncollected.
[Collection<AllocationIsolationCollection>]
public sealed class KimiLibraryFreezeCostTest
{
    [Fact]
    [Trait("Purpose", "Allocation")]
    public void TheFreezesCostIsRecorded()
    {
        var target = TargetTriple.Parse(TargetProfile.Windows.Target);
        var kimigayo = Compilation.CreateForTest().Kimigayo;
        var (time, allocated, kept) = Measure(() => KimiLibrary.Freeze(KimiLibrary.Unfrozen(target, kimigayo, new Kimi.Project(kimigayo))));
        var retained = kept - Settled(); // The library died with Measure's frame.
        Assert.True(allocated > 0 && retained > 0, $"allocated {allocated}, retained {retained}");
        TestContext.Current.TestOutputHelper?.WriteLine($"freeze ({TargetProfile.Windows.Target}): {time.TotalMilliseconds:F1} ms, {allocated} bytes allocated, {retained} bytes retained");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (TimeSpan Time, long Allocated, long Kept) Measure(Func<KimiLibrary> freeze)
    {
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true); // The Bind hops to a compiler thread: the process total.
        var watch = Stopwatch.StartNew();
        var library = freeze();
        watch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        var kept = Settled();
        GC.KeepAlive(library);
        return (watch.Elapsed, allocated, kept);
    }

    // The heap after a collection, the finalizers and gen2 callbacks it queued, and a collection of what they released.
    private static long Settled()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(forceFullCollection: false);
    }
}
