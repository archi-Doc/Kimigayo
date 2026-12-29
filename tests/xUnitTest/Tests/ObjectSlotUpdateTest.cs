// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class ObjectSlotUpdateTest
{
    private const string Item = """
        struct Item
            public let id: i32
            public init(id: i32) => self.id = id
            drop
                if self.id == 1 => Console.writeLine("one")
                else if self.id == 2 => Console.writeLine("two")
                else => Console.writeLine("three")
        """;

    [Theory]
    [InlineData("Obj", "obj")]
    [InlineData("Rc", "rc")]
    [InlineData("Arc", "arc")]
    public void CompleteSlotsShareTransferAndCleanup(string name, string mode)
        => NativeAllocationAudit.WriteFixture("ObjectSlotUpdate" + name, Source(mode), 3, 3, 60, "three\nupdated\none\ntwo\n");

    // SPEC 15.6.7: a call's exclusive reservation of the slot cannot activate while the payload view lives. The MIR's record
    // (H5, DECISIONS R5-M185) relates the view's Borrow, its later use and the reservation.
    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void AStoredPayloadViewPreventsSlotReplacement(string mode)
    {
        var exchange = "Kimi.Intrinsics.exchange(owner@uniq, with: Item.init(2)@" + mode + ")";
        var source = Item + "\nvar owner = Item.init(1)@" + mode + "\nlet view = owner@objref\n_ = " + exchange + "\nrequire view.id == 1 else => $abort(\"view\")";
        var c = CallReservationTest.AssertMirRecord(source, DiagnosticCode.CallActivationConflict_Kd, exchange, "borrow 9:12 owner@objref | loan 11:9 view.id == 1 | reservation 10:30 owner@uniq");
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("rc")]
    [InlineData("arc")]
    public void WarmSlotUpdatesAllocateNothing(string mode)
    {
        var c = MinimalEmissionTest.Analyze(Source(mode));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid);
    }

    private static string Source(string mode)
        => Item + "\nvar first = Item.init(1)@" + mode + "\nvar second = Item.init(2)@" + mode + "\n" +
            "let old = Kimi.Intrinsics.exchange(first@uniq, with: Item.init(3)@" + mode + ")\n" +
            "Kimi.Intrinsics.swap(first@uniq, second@uniq)\nsecond = old@move\n" +
            "require first.id == 2 and second.id == 1 else => $abort(\"slots\")\nConsole.writeLine(\"updated\")";
}
