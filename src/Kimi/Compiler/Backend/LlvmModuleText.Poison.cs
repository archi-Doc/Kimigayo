// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Backend;

// What dead storage holds in a checking build (Compilation.PoisonsDeadStorage, which only the repository's own tools set): a read after
// the storage's end gives a fixed wrong value instead of the old one, so running a program shows a Borrow that outlived its storage. A
// dead local's home holds DeadLocal (FunctionCodegen.Frame's EndStorage) and a released heap block's payload DeadBlock: the module's
// runtime, the product's or the test build's, has its release call the routine below first, and a class block (at most 256 KiB,
// HeapRuntime.ll.in) then stays off its list for good, so no later block takes its address. A larger block takes its ordinary path after
// the fill, which bounds what a loop of large blocks keeps, so the next run may take its pages. Both writes are volatile: no pass removes
// a write to storage nothing reads again. Every other build writes none of this text.
internal static partial class LlvmModuleText
{
    /// <summary>The byte of a dead local's home in a checking build, 0xDD as an <c>i8</c>.</summary>
    internal const string DeadLocal = "-35";

    private const string DeadBlock = "-51"; // 0xCD as an i8.

    // The fill's declaration, then the release's routine: a payload filled; whether its block is a class block, whose word 0 is its class
    // (at most 18), never a run's length.
    private const string PoisonRuntime =
        "declare void @llvm.memset.p0.i64(ptr, i8, i64, i1 immarg)\n" +
        """
        define internal i1 @__kimi_heap_poison(ptr %block) #0 {
        entry:
          %start = getelementptr i8, ptr %block, i64 -16
          %word = load i64, ptr %start, align 16
          %class = icmp ule i64 %word, 18
          %class_size = shl i64 1, %word
          %size = select i1 %class, i64 %class_size, i64 %word
          %payload = sub i64 %size, 16
        """ + "\n  call void @llvm.memset.p0.i64(ptr %block, i8 " + DeadBlock + ", i64 %payload, i1 true)\n  ret i1 %class\n}\n";

    // The release's head in a runtime text.
    private static readonly string ReleaseEntry = RuntimeAbi.HeapRelease.GetDefinition(exported: false) + "entry:\n";

    // A runtime text in a checking build: its release first fills the payload and returns a class block as released without listing it.
    private static void WritePoisoned(TextWriter output, string runtime)
    {
        var body = runtime.IndexOf(ReleaseEntry, StringComparison.Ordinal) + ReleaseEntry.Length;
        output.Write(runtime.AsSpan(0, body));
        output.Write("  %dead = call i1 @__kimi_heap_poison(ptr %block)\n  br i1 %dead, label %kept, label %live\nkept:\n  ret i64 -1\nlive:\n");
        output.Write(runtime.AsSpan(body));
        output.Write(PoisonRuntime);
    }
}
