// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 13.5.5, 15.6.2: a reference stored in an inline Field, Tuple element or nested part of an owned root is followed
// through that slot; let forbids replacing the slot but keeps the stored reference's capability.
public class OwnedStoredReferenceTest
{
    private const string Holder = "struct Holder {origin a}\n    public let item: uniq{a}/i32\n    public let extra: i32\n    public init(item: uniq{a}/i32, extra: i32)\n        self.item = item@move\n        self.extra = extra\n";

    [Theory]
    [InlineData("LetWrite", "var value = 42\nlet item = (value@uniq, 7)\nitem.0@follow = 99\nrequire value == 99 else => $abort(\"changed\")")]
    [InlineData("VarWrite", "var value = 42\nvar item = (value@uniq, 7)\nitem.0@follow = 99\nrequire value == 99 else => $abort(\"changed\")")]
    [InlineData("Compound", "var value = 42\nlet item = (value@uniq, 7)\nitem.0@follow += 57\nrequire value == 99 else => $abort(\"changed\")")]
    [InlineData("Read", "var value = 42\nlet item = (value@uniq, 7)\nlet read: i32 = item.0@follow\nrequire read == 42 else => $abort(\"read\")")]
    [InlineData("Reborrow", "var value = 42\nlet item = (value@uniq, 7)\nlet target = item.0@follow@uniq\ntarget@follow = 99\nrequire value == 99 else => $abort(\"changed\")")]
    [InlineData("DisjointRead", "var value = 42\nlet item = (value@uniq, 7)\nlet child = item.0@follow@ref\nlet other = item.1\nrequire child == 42 and other == 7 else => $abort(\"child\")")]
    [InlineData("Parameter", "func run(value: uniq{origin a}/i32)\n    let item = (value@move, 7)\n    item.0@follow = 99\nvar value = 42\nrun(value@uniq)\nrequire value == 99 else => $abort(\"changed\")")]
    [InlineData("Nested", "func run(value: uniq{origin a}/i32)\n    let nested = ((value@move, 1), 2)\n    nested.0.0@follow = 99\nvar value = 42\nrun(value@uniq)\nrequire value == 99 else => $abort(\"changed\")")]
    [InlineData("OptionPayload", "func run(value: uniq{origin a}/i32)\n    let item = Option.Some((value@move, 7))\n    match item@move\n        .Some(let pair) => pair.0@follow = 99\n        .None => ()\nvar value = 42\nrun(value@uniq)\nrequire value == 99 else => $abort(\"changed\")")]
    [InlineData("DictionaryRemoved", "func run(value: uniq{origin a}/i32)\n    var entries = [1: (value@move, 7)]\n    match entries.remove(1)\n        .Some((let key, let item)) => item.0@follow = 99\n        .None => $abort(\"missing\")\nvar value = 42\nrun(value@uniq)\nrequire value == 99 else => $abort(\"changed\")")]
    [InlineData("StructField", Holder + "func run(value: uniq{origin a}/i32)\n    let holder = Holder.init(value@move, 7)\n    holder.item@follow += 57\n    let child = holder.item@follow@ref\n    require child == 99 and holder.extra == 7 else => $abort(\"child\")\nvar value = 42\nrun(value@uniq)\nrequire value == 99 else => $abort(\"changed\")")]
    [InlineData("DictionaryRemovedStruct", Holder + "func run(value: uniq{origin a}/i32)\n    var entries = [1: Holder.init(value@move, 7)]\n    match entries.remove(1)\n        .Some((let key, let holder)) => holder.item@follow = 99\n        .None => $abort(\"missing\")\nvar value = 42\nrun(value@uniq)\nrequire value == 99 else => $abort(\"changed\")")]
    public void StoredReferencesInOwnedPathsLendTheirCapability(string name, string source)
        => ScalarEmissionTest.EmitFixture("OwnedStoredReference" + name, source, string.Empty);

    // An owning-iteration item was transferred out of the iterator, which keeps the input's authority for the remaining
    // elements; the item's slot borrow descends from the iterator like a direct use of the item (SPEC 14.6.2, 15.6.2).
    [Theory]
    [InlineData("ArrayWrite", "var items = [(value@move, 7)]\n    for item in items@move\n        item.0@follow = 99")]
    [InlineData("ArrayRead", "var items = [(value@move, 7)]\n    for item in items@move\n        let read: i32 = item.0@follow\n        require read == 42 else => $abort(\"read\")\n        item.0@follow = 99")]
    [InlineData("ArrayMoved", "var items = [(value@move, 7)]\n    for item in items@move\n        let pair = item@move\n        pair.0@follow = 99")]
    [InlineData("DictionaryWrite", "var entries = [1: (value@move, 7)]\n    for (key, item) in entries@move\n        item.0@follow = 99")]
    [InlineData("DictionaryMoved", "var entries = [1: (value@move, 7)]\n    for (key, item) in entries@move\n        let pair = item@move\n        pair.0@follow += 57\n        pair.0@follow -= 57\n        pair.0@follow = 99")]
    public void OwningIterationItemsLendTheirStoredReferences(string name, string body)
    {
        var source = "func run(value: uniq{origin a}/i32)\n    " + body + "\nvar value = 42\nrun(value@uniq)\nrequire value == 99 else => $abort(\"changed\")";
        ScalarEmissionTest.EmitFixture("OwnedStoredReferenceIteration" + name, source, string.Empty);
    }

    // SPEC 10.2: at a ref/uniq parameter the stored reference is Reborrowed through its slot, as at a borrowed root.
    private const string Calls = "func change(target: uniq/i32) => target@follow = 99\nfunc inspect(target: ref/i32) -> i32 => target@follow\nfunc both(target: uniq/i32, other: ref/i32) => target@follow = other@follow + 1\n";

    [Theory]
    [InlineData("LetExclusive", "var value = 42\nlet item = (value@uniq, 7)\nchange(item.0)\nrequire value == 99 else => $abort(\"changed\")")]
    [InlineData("VarExclusive", "var value = 42\nvar item = (value@uniq, 7)\nchange(item.0)\nrequire value == 99 else => $abort(\"changed\")")]
    [InlineData("Shared", "var value = 42\nlet item = (value@uniq, 7)\nrequire inspect(item.0) == 42 else => $abort(\"read\")")]
    [InlineData("Field", Holder + "func run(value: uniq{origin a}/i32)\n    let holder = Holder.init(value@move, 7)\n    require inspect(holder.item) == 42 else => $abort(\"read\")\n    change(holder.item)\nvar value = 42\nrun(value@uniq)\nrequire value == 99 else => $abort(\"changed\")")]
    [InlineData("Iteration", "func run(value: uniq{origin a}/i32)\n    var items = [(value@move, 7)]\n    for item in items@move\n        require inspect(item.0) == 42 else => $abort(\"read\")\n        change(item.0)\nvar value = 42\nrun(value@uniq)\nrequire value == 99 else => $abort(\"changed\")")]
    public void StoredReferenceArgumentsReborrowThroughTheSlot(string name, string source)
        => ScalarEmissionTest.EmitFixture("OwnedStoredReferenceArgument" + name, Calls + source, string.Empty);

    // A live child conflicts at the call's activation, or, for a shared inspection, at the argument. The MIR's record (H5, DECISIONS
    // R5-M185) relates the child's Borrow, its later use and, at an activation, the reservation.
    [Theory]
    [InlineData("let child = item.0@follow@ref\nchange(item.0)\nrequire child == 42 else => $abort(\"child\")", DiagnosticCode.CallActivationConflict_Kd, "change(item.0)", null, "borrow 6:13 item.0@follow@ref | loan 8:9 child == 42 | reservation 7:8 item.0")]
    [InlineData("both(item.0, item.0)", DiagnosticCode.CallActivationConflict_Kd, "both(item.0, item.0)", null, "borrow 6:14 item.0 | loan 6:1 both(item.0, item.0) | reservation 6:6 item.0")]
    [InlineData("let child = item.0@follow@uniq\nlet read = inspect(item.0)\nchild@follow = 1", DiagnosticCode.ComparisonLoanConflict_Kd, "item.0", "item.0)", "borrow 6:13 item.0@follow@uniq | loan 8:1 child@follow = 1")]
    public void StoredReferenceArgumentsRespectLiveChildren(string body, DiagnosticCode code, string text, string? at, string related)
    {
        var c = CallReservationTest.AssertMirRecord(Calls + "var value = 42\nlet item = (value@uniq, 7)\n" + body, code, text, related, at);
        Assert.False(c.Generate(TextWriter.Null));
    }

    // SPEC 15.6.7: the slot borrow and the loaded reference of a reserved stored-reference argument are reserved with it, so
    // a later argument may still inspect the stored reference, as for a local reference, until the call activates them.
    private const string Reserved = "func change3(target: uniq/i32, amount: i32) => target@follow = amount + 1\nfunc inspect(target: ref/i32) -> i32 => target@follow\n";

    [Theory]
    [InlineData("Let", "var value = 42\nlet item = (value@uniq, 7)\nchange3(item.0, inspect(item.0))\nrequire value == 43 else => $abort(\"changed\")")]
    [InlineData("Var", "var value = 42\nvar item = (value@uniq, 7)\nchange3(item.0, inspect(item.0))\nrequire value == 43 else => $abort(\"changed\")")]
    [InlineData("Sibling", "var value = 42\nlet item = (value@uniq, 7)\nchange3(item.0, item.1)\nrequire value == 8 else => $abort(\"changed\")")]
    [InlineData("Iteration", "func run(value: uniq{origin a}/i32)\n    var items = [(value@move, 7)]\n    for item in items@move\n        change3(item.0, inspect(item.0))\nvar value = 42\nrun(value@uniq)\nrequire value == 43 else => $abort(\"changed\")")]
    public void AReservedStoredReferenceStaysInspectableUntilActivation(string name, string source)
        => ScalarEmissionTest.EmitFixture("OwnedStoredReferenceReserved" + name, Reserved + source, string.Empty);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeclaredOriginReservationsPermitReadsButStillRejectWrites(bool write)
    {
        var source = Reserved + "func poke(target: uniq/i32) -> i32\n    target@follow = 3\n    return 1\n" +
            "func run(value: uniq{origin a}/i32)\n    var items = [(value@move, 7)]\n    for item in items@move\n        change3(item.0, " +
            (write ? "poke" : "inspect") + "(item.0))\nvar value = 42\nrun(value@uniq)";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(!write, c.Analysis.IsVerified);
        if (write)
        {
            // Both preparations reserve the same stored referent: one overlap, at the later input's call (H5; H3b T44: at its `item.0`
            // before), relating the earlier reservation's Borrow and call and the later input's own reservation, as for a local
            // (CallReservationTest.OverlappingExclusiveInputsConflictOnceAtTheCall), without the implicit acquisitions' Note (A6 has no
            // acquisition fact, PLAN G433).
            CallReservationTest.AssertMirRecord(source, DiagnosticCode.CallReservationConflict_Kd, "poke(item.0)", "borrow 9:17 item.0 | loan 9:9 change3(item.0, poke(item.0)) | reservation 9:30 item.0");
        }
    }

    // A reserved stored reference is acquired exclusively: an overlapping input, a write or a Move during preparation conflicts with its
    // reservation, and a live child with its activation (H5; H3b T46: activation conflicts at the overlap and the write before), each
    // without the implicit acquisition's Note (A6 has no acquisition fact, PLAN G433). The Move's record has no `reservation` related:
    // the reservation it meets is the Loan, related as `borrow` (DIAGNOSTICS A6's `Reservation` is an activation's or a destruction's).
    [Theory]
    [InlineData("twice(item.0, item.0)", DiagnosticCode.CallReservationConflict_Kd, "twice(item.0, item.0)", null, "borrow 10:15 item.0 | loan 10:1 twice(item.0, item.0) | reservation 10:7 item.0")]
    [InlineData("change3(item.0, poke(item.0))", DiagnosticCode.CallReservationConflict_Kd, "poke(item.0)", null, "borrow 10:9 item.0 | loan 10:1 change3(item.0, poke(item.0)) | reservation 10:22 item.0")]
    [InlineData("change3(item.0, take(item@move))", DiagnosticCode.CallReservationConflict_Kd, "item", "item@move", "borrow 10:9 item.0 | loan 10:1 change3(item.0, take(item@move))")]
    [InlineData("let child = item.0@follow@ref\nchange3(item.0, inspect(item.0))\nrequire child == 1 else => $abort(\"child\")", DiagnosticCode.CallActivationConflict_Kd, "change3(item.0, inspect(item.0))", null, "borrow 10:13 item.0@follow@ref | loan 12:9 child == 1 | reservation 11:9 item.0")]
    public void AReservedStoredReferenceActivatesExclusively(string body, DiagnosticCode code, string text, string? at, string related)
    {
        const string helpers = "func twice(target: uniq/i32, other: uniq/i32) => target@follow = 1\nfunc take(t: (uniq{origin a}/i32, i32)) -> i32 => 1\nfunc poke(t: uniq/i32) -> i32\n    t@follow = 3\n    return 1\n";
        var c = CallReservationTest.AssertMirRecord(Reserved + helpers + "var value = 42\nlet item = (value@uniq, 7)\n" + body, code, text, related, at);
        Assert.False(c.Generate(TextWriter.Null));
    }

    // SPEC 15.6.2: a borrow of a part reaches only that part's referent; a Scalar part does not depend on the reference
    // stored beside it, so it coexists with a child of that reference's referent.
    [Theory]
    [InlineData("Local", "var value = 42\nlet item = (value@uniq, 5)\nlet child = item.0@follow@uniq\nlet other = item.1@ref\nchild@follow = 7\nrequire other == 5 and value == 7 else => $abort(\"other\")")]
    [InlineData("Arguments", Calls + "var value = 42\nlet item = (value@uniq, 5)\nboth(item.0, item.1@ref)\nrequire value == 6 else => $abort(\"changed\")")]
    [InlineData("ExplicitArguments", Calls + "var value = 42\nlet item = (value@uniq, 5)\nboth(item.0@follow@uniq, item.1@ref)\nrequire value == 6 else => $abort(\"changed\")")]
    [InlineData("TwoReferences", Calls + "var value = 42\nvar other = 1\nlet item = (value@uniq, other@uniq)\nboth(item.0, item.1)\nrequire value == 2 else => $abort(\"changed\")")]
    public void DisjointPartsKeepTheirOwnDependencies(string name, string source)
        => ScalarEmissionTest.EmitFixture("OwnedStoredReferenceDisjoint" + name, source, string.Empty);

    // SPEC 15.6.2 (A5 S1, P3): the conflict is at `item@ref`, a shared Borrow of a prefix of the live exclusive child's path.
    [Fact]
    public void ABorrowThatReachesTheReferenceStillConflicts()
    {
        var c = MinimalEmissionTest.Analyze("var value = 42\nlet item = (value@uniq, 5)\nlet child = item.0@follow@uniq\nlet whole = item@ref\nlet read: i32 = whole.0@follow\nchild@follow = 1");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        MirTargetSide.Check(c, (DiagnosticCode.ComparisonLoanConflict_Kd, new("item@ref")));
    }

    // The record is the MIR's (H5), at the write through the parent.
    [Theory]
    [InlineData("var items = [(value@move, 7)]\n    for item in items@move\n        let child = item.0@follow@uniq\n        item.0@follow = 5\n        child@follow = 1", "item.0@follow = 5")]
    [InlineData("let first = (value@follow@uniq, 1)\n    value@follow = 5\n    first.0@follow = 99", "value@follow = 5")]
    public void ChildrenOfTheItemStillSuspendItsParent(string body, string conflict)
    {
        var c = MinimalEmissionTest.Analyze("func run(value: uniq{origin a}/i32)\n    " + body);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.DoesNotContain(c.Problems, static x => x.Code == DiagnosticCode.Unsupported_Kd);
        Assert.Contains(c.Problems, x => x.Code.IsLoanConflict() && c.SyntaxOf(x.Subject).ToString() == conflict);
        Assert.False(c.Generate(TextWriter.Null));
    }

    // In the `slot` row the conflict is at `item@ref` (SPEC 15.6.2, A5 S1, P3).
    [Theory]
    [InlineData("let child = item.0@follow@uniq\nitem.0@follow = 5\nchild@follow = 1", "item.0@follow = 5")]
    [InlineData("let child = item.0@follow@ref\nitem.0@follow = 5\nrequire child == 42 else => $abort(\"child\")", "item.0@follow = 5")]
    [InlineData("let child = item.0@follow@uniq\nlet copy = item.0@follow\nchild@follow = 1", "copy = item.0@follow", "item.0@follow")]
    [InlineData("let child = item.0@follow@uniq\nlet slot = item@ref\nlet read: i32 = slot.0@follow\nchild@follow = 1", "item@ref")]
    [InlineData("value = 5\nitem.0@follow = 99", "value = 5")]
    public void ConflictingAccessThroughTheParentRejects(string body, string mir, string? subject = null)
    {
        var c = MinimalEmissionTest.Analyze("var value = 42\nvar item = (value@uniq, 7)\n" + body);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        MirTargetSide.Check(c, (DiagnosticCode.ComparisonLoanConflict_Kd, MirTargetSide.At(mir, subject)));
    }

    // The MIR's MovedPlace_Kd is at the write through the moved root (H5).
    [Fact]
    public void AMovedRootNoLongerLends()
    {
        var c = MinimalEmissionTest.Analyze("var value = 42\nlet item = (value@uniq, 7)\nlet moved = item@move\nitem.0@follow = 99");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.DoesNotContain(c.Problems, static x => x.Code == DiagnosticCode.Unsupported_Kd);
        Assert.Contains(c.Problems, x => x.Code == DiagnosticCode.MovedPlace_Kd && c.SyntaxOf(x.Subject).ToString() == "item.0@follow = 99");
    }

    [Fact]
    public void ASharedStoredReferenceStaysReadOnly()
    {
        var c = MinimalEmissionTest.Analyze("var value = 42\nlet item = (value@ref, 7)\nitem.0@follow = 99");
        c.Binding.ReportDiagnostics();
        c.ReportAnalysis();
        var error = Assert.Single(c.Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.SharedPathAccess_Kd), error.Code);
        Assert.False(c.Generate(TextWriter.Null));
    }

    // SPEC 3.4, 13.5.5: a referent selected through a reference to a stored exclusive reference (`uniq/uniq/i32`,
    // `ref/uniq/i32`) is reached through both addresses; the inner exclusive reference is not copied.
    [Theory]
    [InlineData("SlotWrite", "var t = (value@uniq, 2)\nlet r = t.0@uniq\nr@follow@follow = 5\nrequire value == 5 else => $abort(\"changed\")")]
    [InlineData("SlotCompound", "var t = (value@uniq, 2)\nlet r = t.0@uniq\nr@follow@follow += 4\nrequire value == 5 else => $abort(\"changed\")")]
    [InlineData("SlotRead", "let t = (value@uniq, 2)\nlet r = t.0@ref\nlet seen: i32 = r@follow@follow\nrequire seen == 1 and r@follow == 1 and r == 1 else => $abort(\"read\")")]
    [InlineData("SlotReborrow", "var t = (value@uniq, 2)\nlet r = t.0@uniq\nlet inner = r@follow@follow@uniq\ninner@follow = 6\nrequire value == 6 else => $abort(\"changed\")")]
    [InlineData("LocalWrite", "var p = value@uniq\nlet q = p@uniq\nq@follow@follow = 3\nrequire value == 3 else => $abort(\"changed\")")]
    [InlineData("LocalRead", "let p = value@uniq\nlet q = p@ref\nrequire q@follow@follow == 1 and q@follow == 1 else => $abort(\"read\")")]
    [InlineData("Parameter", "let t = (value@uniq, 2)\nrequire read(t.0@ref) == 1 else => $abort(\"read\")")]
    public void AReferenceToAStoredReferenceFollowsBothLayers(string name, string body)
    {
        const string Read = "func read(p: ref/uniq{origin inner}/i32) -> i32 => p@follow@follow\n";
        ScalarEmissionTest.EmitFixture("OwnedStoredReferenceLayered" + name, Read + "var value = 1\n" + body, string.Empty);
    }

    // In the `view` row the conflict is at `t.0@uniq`, an exclusive Borrow of the base of the live child `view` (SPEC 15.6.3, A5 S1).
    [Theory]
    [InlineData("var t = (value@uniq, 2)\nlet r = t.0@uniq\nlet inner = r@follow@follow@ref\nr@follow@follow = 5\nrequire inner == 1 else => $abort(\"inner\")", "r@follow@follow = 5")]
    [InlineData("var t = (value@uniq, 2)\nlet view = t.0@follow@ref\nlet r = t.0@uniq\nr@follow@follow = 5\nrequire view == 1 else => $abort(\"view\")", "t.0@uniq")]
    [InlineData("var t = (value@uniq, 2)\nlet r = t.0@uniq\nlet inner = r@follow@follow@ref\nlet other = r@follow@follow@uniq\nother@follow = 2\nrequire inner == 1 else => $abort(\"inner\")", "r@follow@follow@uniq")]
    [InlineData("var p = value@uniq\nlet q = p@uniq\nlet peek = q@follow@follow@ref\nq@follow@follow = 3\nrequire peek == 1 else => $abort(\"peek\")", "q@follow@follow = 3")]
    public void ConflictsThroughBothLayersReject(string body, string mir)
    {
        var c = MinimalEmissionTest.Analyze("var value = 1\n" + body);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        MirTargetSide.Check(c, (DiagnosticCode.ComparisonLoanConflict_Kd, new(mir)));
    }

    // SPEC 3.3.2: a shared borrow of a slot holding an exclusive reference (`ref/uniq/i32`) has only shared access to the
    // referent, so two such borrows and reads through either coexist; each kept the inner reference's exclusive Loan before.
    [Theory]
    [InlineData("SharedLocal", "let p = value@uniq\nlet r = p@ref\nlet r2 = p@ref\nlet x: i32 = r\nrequire x == 1 and r2 == 1 and r == r2 else => $abort(\"read\")")]
    [InlineData("SharedLocalTyped", "let p = value@uniq\nlet r: ref/uniq/i32 = p@ref\nlet r2: ref/uniq/i32 = p@ref\nrequire r == 1 and r2 == 1 else => $abort(\"read\")")]
    [InlineData("SharedParentRead", "let p = value@uniq\nlet r = p@ref\nlet x: i32 = p\nrequire x == 1 and r == 1 else => $abort(\"read\")")]
    [InlineData("SharedSlot", "let t = (value@uniq, 2)\nlet r = t.0@ref\nlet r2 = t.0@ref\nrequire r@follow@follow == r2@follow@follow and r == 1 else => $abort(\"read\")")]
    public void SharedBorrowsOfAnExclusiveReferenceSlotCoexist(string name, string body)
        => ScalarEmissionTest.EmitFixture("OwnedStoredReferenceSharedSlot" + name, "var value = 1\n" + body, string.Empty);

    // The MIR's record (H5): at the write or the exclusive Reborrow, at a read of `value` its operand.
    [Theory]
    [InlineData("let p = value@uniq\nlet r = p@ref\nvalue = 5\nrequire r == 1 else => $abort(\"read\")", "value = 5")]
    [InlineData("let p = value@uniq\nlet r = p@ref\np@follow = 5\nrequire r == 1 else => $abort(\"read\")", "p@follow = 5")]
    [InlineData("let p = value@uniq\nlet r = p@ref\nlet w = p@follow@uniq\nw@follow = 3\nrequire r == 1 else => $abort(\"read\")", "p@follow@uniq")]
    [InlineData("let p = value@uniq\nlet r = p@ref\nlet x: i32 = value\nrequire r == 1 else => $abort(\"read\")", "value")]
    [InlineData("var t = (value@uniq, 2)\nlet r = t.0@ref\nt.0@follow = 7\nrequire r == 1 else => $abort(\"read\")", "t.0@follow = 7")]
    public void ASharedSlotBorrowStillFreezesItsReference(string body, string conflict)
    {
        var c = MinimalEmissionTest.Analyze("var value = 1\n" + body);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.DoesNotContain(c.Problems, static x => x.Code == DiagnosticCode.Unsupported_Kd);
        Assert.Equal(conflict, c.SyntaxOf(c.Problems.First(static x => x.Code.IsLoanConflict()).Subject).ToString());
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Fact]
    public void ASharedOuterLayerStaysReadOnly()
    {
        var c = MinimalEmissionTest.Analyze("var value = 1\nvar t = (value@uniq, 2)\nlet r = t.0@ref\nr@follow@follow = 5");
        c.Binding.ReportDiagnostics();
        c.ReportAnalysis();
        var error = Assert.Single(c.Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.SharedPathAccess_Kd), error.Code);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void OwnedStoredReferenceAnalysisReusesItsStorage()
    {
        var c = MinimalEmissionTest.Analyze("func run(value: uniq{origin a}/i32)\n    let item = (value@move, 7)\n    item.0@follow += 1\n    let child = item.0@follow@ref\n    require child == 43 else => $abort(\"value\")");
        Assert.True(c.Analyze().IsVerified);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Analyze()));
    }
}
