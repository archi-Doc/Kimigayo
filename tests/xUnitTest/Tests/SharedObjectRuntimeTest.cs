// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Verification;
using Xunit;

namespace XunitTest;

public class SharedObjectRuntimeTest
{
    private const string Item = "struct Item\n    public let value: i32\n    public init(value: i32) => self.value = value\n    drop => Console.writeLine(\"drop\")\n";

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void RcCloneRetainsOneAllocationUntilTheFinalOwnerIsDestroyed()
    {
        const string Source = """
            struct Item
                public let value: i32
                public init(value: i32) => self.value = value
                drop => Console.writeLine("drop")
            do
                let first = Item.init(7)@rc
                do
                    let second = first@clone
                    require second.value == 7 and second is Item else => $abort("clone")
                Console.writeLine("alive")
                require first.value == 7 else => $abort("owner")
            Console.writeLine("done")
            """;
        NativeAllocationAudit.WriteFixture("SharedRcCloneLifetime", Source, 1, 1, 20, "alive\ndrop\ndone\n");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void RcResultsOutliveTheirSourceSlotsAndReplacementReleasesTheOldOwner()
    {
        const string Source = Item + """
            func duplicate(value: ref/rc/Item) -> rc/Item => value@clone
            let retained = label selected: do
                let local = Item.init(7)@rc
                exit to selected duplicate(local@ref)
            var current = retained@move
            require current.value == 7 else => $abort("escaped slot")
            current = Item.init(9)@rc
            require current.value == 9 else => $abort("replacement")
            Console.writeLine("replaced")
            """;
        NativeAllocationAudit.WriteFixture("SharedRcResultsReplacement", Source, 2, 2, 40, "drop\nreplaced\ndrop\n");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void OwningModesSharePayloadMetadataButKeepTheirOwnCleanup()
        => WriteModes("MixedModes", Item + "let exclusive = Item.init(1)@obj\nlet shared = Kimi.Intrinsics.makeRc(Item.init(2))\nlet clone = shared@clone\nrequire exclusive.value == 1 and clone.value == 2 else => $abort(\"modes\")", 2, 2, 40, "drop\ndrop\n");

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmRcAnalysisAndEmissionAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(VerificationWorkloads.RcClone);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RcRetainChecksTheMaximumBeforeUpdating(bool maximum)
    {
        const string Source = "let first = 7@rc\nlet second = first@clone\nConsole.writeLine(\"retained\")";
        var c = MinimalEmissionTest.Analyze(Source);
        var ir = CompilationTestHelper.WriteIr(c);
        const string InitialControl = "store i64 %controlValue, ptr %control, align 8";
        // Exercise the real generated transition at otherwise impractically large counts. Only the unpublished
        // initial control is injected; the checked clone, call location and failure runtime remain unchanged.
        ir = NativeAllocationAudit.Instrument(ir, InitialControl, "store i64 " + (maximum ? "-2" : "-4") + ", ptr %control, align 8");
        var stderr = maximum ? "Hello.kimi:2:14: abort KIMI_E_REF_COUNT: Reference count limit exceeded\n" : string.Empty;
        ScalarEmissionTest.WriteFixture("SharedRcCount" + (maximum ? "Maximum" : "BelowMaximum"), ir, maximum ? string.Empty : "retained\n", maximum ? 1 : 0, stderr);
    }

    [Fact]
    public void RcGeneratedTransitionsCheckBeforeRetentionAndPublishZeroBeforeFinalization()
    {
        var ir = CompilationTestHelper.WriteIr(MinimalEmissionTest.Analyze("let value = 7@rc\nlet copy = value@clone"));
        var clone = ir[ir.IndexOf("define internal void @__kimi_clone_rc(", StringComparison.Ordinal)..];
        clone = clone[..clone.IndexOf("\n}", StringComparison.Ordinal)];
        Assert.Contains("%maximum = icmp eq i64 %old, -2\n  br i1 %maximum, label %overflow, label %retain\nretain:\n  %next = add i64 %old, 2\n  store i64 %next, ptr %control", clone, StringComparison.Ordinal);
        Assert.DoesNotContain("store ", clone[(clone.IndexOf("overflow:\n", StringComparison.Ordinal) + 10)..], StringComparison.Ordinal);
        var release = ir[ir.IndexOf("define internal void @__kimi_drop_rc(", StringComparison.Ordinal)..];
        release = release[..release.IndexOf("\n}", StringComparison.Ordinal)];
        Assert.Contains("store i64 %next, ptr %control, align 8\n  %final = icmp eq i64 %old, 2\n  br i1 %final, label %destroy, label %done", release, StringComparison.Ordinal);
        Assert.EndsWith("call void @__kimi_drop_object(ptr %slot, ptr %location, i64 %length)\n  br label %done\ndone:\n  ret void", release, StringComparison.Ordinal);
        Assert.DoesNotContain("atomic", clone + release, StringComparison.Ordinal);
    }

    // Both counted modes obey the same ownership and allocation contracts; only their runtime transitions differ.
    internal static void WriteModes(string name, string rcSource, int allocations, int frees, long bytes, string stdout = "")
    {
        NativeAllocationAudit.WriteFixture("SharedRc" + name, rcSource, allocations, frees, bytes, stdout);
        NativeAllocationAudit.WriteFixture("SharedArc" + name, ArcSource(rcSource), allocations, frees, bytes, stdout);
    }

    internal static string ArcSource(string source)
        => source.Replace(".makeRc(", ".makeArc(", StringComparison.Ordinal).Replace("rc/", "arc/", StringComparison.Ordinal).Replace("@rc", "@arc", StringComparison.Ordinal);
}
