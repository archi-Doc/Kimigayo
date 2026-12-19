// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Backend;

// What dead storage holds in a checking build (Compilation.PoisonsDeadStorage, which only the repository's own tools set): a read after
// the storage's end gives a fixed wrong value instead of the old one, so running a program shows a Borrow that outlived its storage. A
// dead local's home holds DeadLocal (FunctionCodegen.Frame's EndStorage) and a released heap block's payload DeadBlock: the module's
// runtime, the product's or the test build's, has its release call the routine below first, and a block of at most 256 KiB with its
// header (a Slab's slot or a medium block, HeapRuntime.ll.in) then stays off its lists for good, so no later block takes its address. A
// large run takes its ordinary path after the fill, which bounds what a loop of large blocks keeps, so the next run may take its pages.
// The routine reads the allocator's block layout, the kind in the first byte of the block's 4 KiB page, and its width table. Both writes
// are volatile: no pass removes a write to storage nothing reads again. Every other build writes none of this text.
internal static partial class LlvmModuleText
{
    /// <summary>The byte of a dead local's home in a checking build, 0xDD as an <c>i8</c>.</summary>
    internal const string DeadLocal = "-35";

    private const string DeadBlock = "-51"; // 0xCD as an i8.

    // The fill's declaration, then the release's routine: a payload filled; whether its block stays off the lists. The page's first byte
    // is a Slab's class + 1 (1 to 22; the slot's width), a medium block's class + 32 (32 to 39; 2 KiB << class with its 16-byte header) or
    // 0 for a large run (its length in word 0, with its 16-byte header).
    private const string PoisonRuntime =
        "declare void @llvm.memset.p0.i64(ptr, i8, i64, i1 immarg)\n" +
        """
        define internal i1 @__kimi_heap_poison(ptr %block) #0 {
        entry:
          %page = call ptr @llvm.ptrmask.p0.i64(ptr %block, i64 -4096)
          %tag8 = load i8, ptr %page, align 4096
          %tag = zext i8 %tag8 to i64
          %kept = icmp ne i64 %tag, 0
          br i1 %kept, label %listed, label %run
        listed:
          %is_medium = icmp uge i64 %tag, 32
          br i1 %is_medium, label %medium, label %slot
        slot:
          %class = add i64 %tag, -1
          %width_at = getelementptr inbounds i16, ptr @__kimi_heap_width, i64 %class
          %width16 = load i16, ptr %width_at, align 2
          %width = zext i16 %width16 to i64
          br label %fill
        medium:
          %medium_class = add i64 %tag, -32
          %medium_size = shl i64 2048, %medium_class
          %medium_payload = sub i64 %medium_size, 16
          br label %fill
        run:
          %length = load i64, ptr %page, align 4096
          %run_payload = sub i64 %length, 16
          br label %fill
        fill:
          %payload = phi i64 [ %width, %slot ], [ %medium_payload, %medium ], [ %run_payload, %run ]
        """ + "\n  call void @llvm.memset.p0.i64(ptr %block, i8 " + DeadBlock + ", i64 %payload, i1 true)\n  ret i1 %kept\n}\n";

    // The release's head in a runtime text.
    private static readonly string ReleaseEntry = RuntimeAbi.HeapRelease.GetDefinition(exported: false) + "entry:\n";

    // A runtime text in a checking build: its release first fills the payload and returns a slot or a medium block as released without
    // listing it.
    private static void WritePoisoned(TextWriter output, string runtime)
    {
        var body = runtime.IndexOf(ReleaseEntry, StringComparison.Ordinal) + ReleaseEntry.Length;
        output.Write(runtime.AsSpan(0, body));
        output.Write("  %dead = call i1 @__kimi_heap_poison(ptr %block)\n  br i1 %dead, label %kept, label %live\nkept:\n  ret i64 -1\nlive:\n");
        output.Write(runtime.AsSpan(body));
        output.Write(PoisonRuntime);
    }
}
