// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi.Build;
using Xunit;

namespace XunitTest;

/// <summary>Kimi's allocator (IMPL 21.4.3; KimiAlloc's ThreadCacheA2, DECISIONS T-M72) in executables: blocks of every class, their
/// reuse after release, large runs, the alignment of every result, and the failures of the platform layer's pages.</summary>
public class HeapRuntimeTest
{
    // The allocator program of design §5 row 14 (BlocksOfEveryClassAreAlignedAndReused, below), committed once as
    // tests/linux-elf/Heap/Heap.kimi (Tatara B7b9; CI's linux-elf job builds it), which the Linux module rows emit and link too
    // (TataraExecutorTest). Its helpers: whether an address is 16-aligned, and a block's first and last bytes written and read
    // back, so overlapping blocks would fail.
    internal static readonly string AllocatorProgram = LinuxPair.Program("Heap", "Heap.kimi");

    // Every class (the 22 widths of a Slab's slots, 16 to 1,008 bytes; the medium blocks, 2 KiB << c with the 16-byte header, c = 0 to 7)
    // by its smallest and largest payload, aligned and apart; their release and the class's LIFO reuse (the last released block first);
    // each boundary pinned by the payloads one byte past it, which take another class and so neither released block (above the largest,
    // the next class or, past 262,128 bytes, the smallest large run; below the smallest, the class before). Five 256 KiB blocks (two
    // carved areas), large runs of 300 KiB and 1 MiB, Raw.allocate<u64>(n) for n = 0 to 40, and 10^5 Arrays of 1 to 300 bytes built and
    // dropped (design §5 row 14). Fail-before: the power-of-two classes put 33 bytes in the class of 32, so `above` takes `d`.
    [Fact]
    public void BlocksOfEveryClassAreAlignedAndReused()
    {
        ScalarEmissionTest.EmitFixture("HeapRuntimeBlocks", AllocatorProgram, "heap ok\n");
    }

    // SPEC 22.5.2: the layer has no pages, for a small block (its first request, the thread records' 64 KiB) or for a large run:
    // KIMI_E_ALLOC at the allocation, without an OS error. The adapter suite's mode 15 refuses the first request under the runtime alone;
    // these rows add the large run's path and the report at a program's allocating source location.
    [Theory]
    [InlineData("Region", 10)]
    [InlineData("Run", 307200)]
    public void NoPagesIsAnAllocationFailure(string name, int bytes)
    {
        var ir = CompilationTestHelper.WriteIr(MinimalEmissionTest.Analyze("let p = Raw.allocate<u8>(" + bytes + ")"));
        Assert.Contains("call ptr @VirtualAlloc(", ir, StringComparison.Ordinal);
        ir = ir.Replace("call ptr @VirtualAlloc(", "call ptr @fail_pages(", StringComparison.Ordinal) +
            "\ndefine internal ptr @fail_pages(ptr %address, i64 %bytes, i32 %kind, i32 %protect) {\nentry:\n  ret ptr null\n}\n";
        ScalarEmissionTest.WriteFixture("HeapRuntimeNoPages" + name, ir, string.Empty, 1, "Hello.kimi:1:9: abort KIMI_E_ALLOC: Failed to allocate memory\n");
    }

    // IMPL 21.4.3 as amended (PLAN G1311): a released large run of at most 1 MiB is kept, and the next block of its length takes it
    // without the layer. The wrapper refuses a second mapping of the last run's length (a region's 1 MiB passes and is not remembered).
    // Three 300 KiB Arrays (the take and the keep), three 600 KiB ones (the first release hands the kept 300 KiB run back, the
    // replacement), then a 300 KiB one (a new length after it). Fail-before: the second 300 KiB Array asks the layer again and Aborts
    // KIMI_E_ALLOC.
    [Fact]
    public void AReleasedRunIsTakenAgainWithoutTheLayer()
    {
        const string Source = """
            var sum: i64 = 0
            for _ in 0..3
                let ones = Array<u8>.init(repeating: 1, count: 307200)
                sum += ones[0]@i64
            for _ in 0..3
                let twos = Array<u8>.init(repeating: 2, count: 614400)
                sum += twos[0]@i64
            let threes = Array<u8>.init(repeating: 3, count: 307200)
            sum += threes[0]@i64
            require sum == 12 else => $abort("sum")
            Console.writeLine("runs ok")
            """;
        var ir = CompilationTestHelper.WriteIr(MinimalEmissionTest.Analyze(Source));
        Assert.Contains("call ptr @VirtualAlloc(", ir, StringComparison.Ordinal);
        ir = ir.Replace("call ptr @VirtualAlloc(", "call ptr @map_once(", StringComparison.Ordinal) + """

            @last_run = internal global i64 0
            define internal ptr @map_once(ptr %address, i64 %bytes, i32 %kind, i32 %protect) {
            entry:
              %last = load i64, ptr @last_run
              %again = icmp eq i64 %bytes, %last
              br i1 %again, label %refuse, label %map
            refuse:
              ret ptr null
            map:
              %region = icmp eq i64 %bytes, 1048576
              br i1 %region, label %call, label %remember
            remember:
              store i64 %bytes, ptr @last_run
              br label %call
            call:
              %pages = call ptr @VirtualAlloc(ptr %address, i64 %bytes, i32 %kind, i32 %protect)
              ret ptr %pages
            }

            """;
        ScalarEmissionTest.WriteFixture("HeapRuntimeRunTakenAgain", ir, "runs ok\n");
    }

    // SPEC 22.5.2: a large run's release that the system refuses (VirtualFree given a size with MEM_RELEASE, ERROR_INVALID_PARAMETER)
    // Aborts KIMI_E_FREE with the OS error at the release that hands a run to the layer (PLAN G1311): a run above the spare's bound goes
    // back at its own release, and a kept run at the release that replaces it. A run of exactly 1 MiB is kept, and a smaller run never
    // takes a larger spare (it maps its own, whose release replaces the spare). The adapter suite's mode 17 fakes the refusal and its
    // error; these rows have the real system refuse it and report at a program's releasing source location.
    [Theory]
    [InlineData("Above", "let big = Raw.allocate<u8>(1048576)\nunsafe => Raw.release(big)", 2)]
    [InlineData("AtTheBound", "let a = Raw.allocate<u8>(1048560)\nunsafe => Raw.release(a)\nlet b = Raw.allocate<u8>(307200)\nunsafe => Raw.release(b)", 4)]
    [InlineData("Replaced", "let a = Raw.allocate<u8>(307200)\nunsafe => Raw.release(a)\nlet b = Raw.allocate<u8>(614400)\nunsafe => Raw.release(b)", 4)]
    [InlineData("Smaller", "let a = Raw.allocate<u8>(614400)\nunsafe => Raw.release(a)\nlet b = Raw.allocate<u8>(307200)\nunsafe => Raw.release(b)", 4)]
    public void ARefusedReleaseIsAFreeFailure(string name, string source, int line)
    {
        const string Release = "call i32 @VirtualFree(ptr %pages, i64 0, i32 32768)";
        var ir = CompilationTestHelper.WriteIr(MinimalEmissionTest.Analyze(source));
        Assert.Contains(Release, ir, StringComparison.Ordinal);
        ir = ir.Replace(Release, "call i32 @VirtualFree(ptr %pages, i64 1, i32 32768)", StringComparison.Ordinal);
        ScalarEmissionTest.WriteFixture(
            "HeapRuntimeRefusedRelease" + name, ir, string.Empty, 1, $"Hello.kimi:{line}:11: abort KIMI_E_FREE: Failed to free memory (win32=87)\n");
    }

    // DECISIONS T-M44 as kept by T-M72: every path that leaves the thread's cache is unlikely. At O2 each inlined allocation and the
    // release still test the template's `%is_small` (a Slab's slot, not a medium block or a large run), the allocation its `%found` (a
    // block in the thread's active list; the medium allocation's own `%found` is weighted too but is not that test) and the release its
    // `%has_room` (room in it), and each such branch weights the cached path's edge over the edge toward the refill, spill or other
    // routine, which has weight 1.
    // The edge is read from the condition, since jump threading renames the blocks: the cached path is the true edge, or the false edge
    // when instcombine inverted the compare (`.not`) and swapped the weights. A loop allocates and releases blocks of 4^0 to 4^10 bytes,
    // so no site's size is constant.
    [Fact]
    public void PathsLeavingTheCacheAreUnlikelyAtO2()
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        var text = Optimized("var n: isize = 1\nwhile n < 2000000\n    let p = Raw.allocate<u8>(n)\n    unsafe => Raw.release(p)\n    n *= 4");
        var weights = Regex.Matches(text, @"^!(\d+) = !\{!""branch_weights""(?:, !""expected"")?, i32 (\d+), i32 (\d+)\}", RegexOptions.Multiline)
            .ToDictionary(static x => x.Groups[1].Value, static x => (First: long.Parse(x.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), Second: long.Parse(x.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture)));
        var medium = Definitions(text).GetValueOrDefault("__kimi_heap_medium_allocate", string.Empty);
        var branches = Regex.Matches(text, @"\bbr i1 %((is_small|found|has_room)(?:\.[\w.]*)?), label %[\w.$-]+, label %[\w.$-]+(.*)$", RegexOptions.Multiline);
        Assert.True(branches.Count(static x => x.Groups[2].Value == "is_small") >= 2, "the allocation's and the release's small tests");
        Assert.True(branches.Any(x => x.Groups[2].Value == "found" && !medium.Contains(x.Value, StringComparison.Ordinal)), "the allocation's cache test");
        Assert.True(branches.Any(static x => x.Groups[2].Value == "has_room"), "the release's cache test");
        Assert.All(branches, x =>
        {
            var profile = Regex.Match(x.Groups[3].Value, @"!prof !(\d+)");
            Assert.True(profile.Success, x.Value);
            var (first, second) = weights[profile.Groups[1].Value];
            var (hot, cold) = x.Groups[1].Value.Contains(".not", StringComparison.Ordinal) ? (second, first) : (first, second);
            Assert.True(cold == 1 && hot > cold, x.Value);
        });
    }

    // DECISIONS T-M44 as kept by T-M72: the paths that reach the layer are the allocator's noinline routines, so at O2 the inlined
    // allocation sites and the release keep the cached path only. A small, a medium and a large block's program through the product's O2:
    // the refill, the spill, the medium and large allocation and the other release stay defined and are called from another definition,
    // the spare run's global appears in the large routines alone, and no definition outside the allocator's own routines maps or releases
    // pages. The release is noinline too, so __kimi_free inlines at its sites and is no longer defined. Fail-before: folded into
    // __kimi_free, the release made it too costly to inline at O2 (cost 260 against 225), so every release site called __kimi_free.
    [Fact]
    public void ThePathsToTheLayerStayOutOfLineAtO2()
    {
        Assert.SkipUnless(Repository.NativeBuilds, Repository.NoNativeBuilds);
        const string Source = "let small = Raw.allocate<u8>(48)\nlet medium = Raw.allocate<u8>(4000)\nlet large = Raw.allocate<u8>(307200)\n" +
            "unsafe => Raw.release(small)\nunsafe => Raw.release(medium)\nunsafe => Raw.release(large)";
        string[] routines = ["__kimi_heap_refill", "__kimi_heap_spill", "__kimi_heap_medium_allocate", "__kimi_heap_large_allocate", "__kimi_heap_other_release"];
        var definitions = Definitions(Optimized(Source));
        foreach (var routine in routines)
        {
            Assert.Contains(routine, definitions.Keys);
            Assert.Contains(definitions, x => x.Key != routine && x.Value.Contains("@" + routine + "(", StringComparison.Ordinal));
        }

        Assert.All(
            definitions.Where(static x => x.Key is not ("__kimi_heap_large_allocate" or "__kimi_heap_other_release")),
            static x => Assert.DoesNotContain("@__kimi_heap_spare_run", x.Value, StringComparison.Ordinal));
        Assert.All(
            definitions.Where(static x => !x.Key.StartsWith("__kimi_heap_", StringComparison.Ordinal) || x.Key is "__kimi_heap_allocate" or "__kimi_heap_release"),
            static x => Assert.DoesNotMatch(@"@Virtual(Alloc|Free)\(", x.Value));
        Assert.DoesNotContain("__kimi_free", definitions.Keys);
        Assert.Contains("__kimi_heap_release", definitions.Keys);
    }

    // A program's module after the product's O2 (Tatara's optimize, as NativeBuild calls it).
    private static string Optimized(string source)
    {
        var directory = Path.Combine(Path.GetTempPath(), "kimi-heap-o2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var ir = Path.Combine(directory, "Hello.ll");
            File.WriteAllText(ir, CompilationTestHelper.WriteIr(MinimalEmissionTest.Analyze(source)));
            return Tatara.Instance.Optimize(TataraExecutorTest.Context, ir);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    // An optimized module's definitions by name, each its define line to its closing brace.
    private static Dictionary<string, string> Definitions(string text)
    {
        var definitions = new Dictionary<string, string>(StringComparer.Ordinal);
        var lines = text.Split('\n');
        var start = -1;
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("define ", StringComparison.Ordinal))
            {
                start = i;
            }
            else if (start >= 0 && lines[i].TrimEnd() == "}")
            {
                var header = lines[start];
                var at = header.IndexOf('@', StringComparison.Ordinal);
                definitions.Add(header[(at + 1)..header.IndexOf('(', at)], string.Join('\n', lines[start..(i + 1)]));
                start = -1;
            }
        }

        return definitions;
    }
}
