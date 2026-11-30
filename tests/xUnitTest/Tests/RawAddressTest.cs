// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// SPEC 5.4: P@raw is the address of the written Place P, a raw/V where V is the stored Type of P. It needs no unsafe context,
// performs the checks of an immediately ending @ref (initialization, read capability, Loan conflicts), reads no value and leaves
// no Loan; @raw/U only converts.
public class RawAddressTest
{
    private const string Point = "struct Point\n    public var x: i32\n    public var y: i32\n    public init(x: i32, y: i32)\n        self.x = x\n        self.y = y\n";

    [Theory]
    [InlineData("var number: i32 = 1\n    let address = number@raw\n", "raw/i32")]
    [InlineData("var number: i32 = 1\n    let pointer = number@raw\n    let address = pointer@raw\n", "raw/raw/i32")]
    [InlineData("var number: i32 = 1\n    let r = number@uniq\n    let address = r@follow@raw\n", "raw/i32")]
    [InlineData("var number: i32 = 1\n    let r = number@ref\n    let address = r@raw\n", "raw/ref/i32")]
    [InlineData("var point = Point.init(1, 2)\n    let address = point.y@raw\n", "raw/i32")]
    [InlineData("var point = Point.init(1, 2)\n    let address = point@raw\n", "raw/Point")]
    [InlineData("var point = Point.init(1, 2)\n    let p = point@raw\n    unsafe\n        let address = (*p).y@raw\n", "raw/i32")]
    [InlineData("var point = Point.init(1, 2)\n    let p = point@raw\n    unsafe\n        let address = p[0].x@raw\n", "raw/i32")]
    [InlineData("var point = Point.init(1, 2)\n    let p = point@raw\n    unsafe\n        let address = (*p)@raw\n", "raw/Point")]
    [InlineData("var values: [3 of i32] = [1, 2, 3]\n    let p = values@raw\n    unsafe\n        let address = (*p)[1]@raw\n", "raw/i32")]
    public void TheAddressHasTheStoredTypeOfTheWrittenSlot(string body, string type)
    {
        var source = Point + "public func main()\n    " + body;
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var address = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FieldKoto>().Single(static x => x.NameKoto.IdentifierName == "address");
        Assert.Equal(type, Text(address.TypeOf()!));
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
    }

    // The pointer keeps no Loan, so later writes to the Place and accesses through the pointer coexist.
    [Fact]
    public void TheAddressKeepsNoLoan()
    {
        var source = "public func main()\n    var number: i32 = 1\n    let pointer = number@raw\n    number += 1\n    unsafe => *pointer = 3\n    let other = number@uniq\n    other@follow += 1\n";
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
    }

    // The address is checked as an immediately ending shared borrow.
    [Theory]
    [InlineData("var number: i32 = 1\n    let r = number@uniq\n    let pointer = number@raw\n    r@follow += 1\n")]
    [InlineData("var number: i32\n    let pointer = number@raw\n")]
    [InlineData("var text = \"a\"\n    let moved = text@move\n    let pointer = text@raw\n")]
    public void TheAddressChecksItsPlaceLikeAnImmediatelyEndingBorrow(string body)
    {
        var c = MinimalEmissionTest.Analyze("public func main()\n    " + body);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified);
    }

    // SPEC 5.4, 8.11.2: in an effect summary the address is an access to its Place, an environment effect only on a mutable static.
    [Theory]
    [InlineData("    let slot = self.count@raw\n", true)]
    [InlineData("    let p = self@raw\n        var slot = p@raw/i32\n        unsafe => slot = (*p).count@raw\n", true)]
    [InlineData("    let slot = Metrics.puts@raw\n", false)]
    public void TheAddressIsAnAccessToItsPlace(string body, bool valid)
    {
        const string Sink = "contract Sink\n    func put(self: uniq/Self, value: i32)\n        effect confined\ngroup Metrics\n    public var puts: i32 = 0\n" +
            "struct AddressSink\n    Self is Sink\n    var count: i32 = 0\n    public func put(self: uniq/Self, value: i32)\n    ";
        var c = MinimalEmissionTest.Analyze(Sink + body + "        unsafe => *slot = value\npublic func main() => ()\n");
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(valid || !c.Accepts, MinimalEmissionTest.Describe(c));

        // R6-check H3b T40: the bound is A4's record at `Self is Sink` (EffectBoundImplementationTest.AssertBound), beside Binding's located
        // Unsupported_Kd at the static's address (no static raw authority, DECISIONS BU-24), which keeps Binding incomplete. Since Binding
        // is incomplete, its completeness cannot show a returning Binding effect record, so Binding's issues are counted: only the
        // address's. Every row also has P42's StaticStorage record at the settable Metrics.puts (DECISIONS R5-M82; STATUS Static members),
        // so a valid row is refused by it until P42 (group review tests-b N1).
        Assert.Equal(valid ? 0 : 1, c.Binding.Issues.Count);
        (DiagnosticCode, SyntaxLocation) storage = (DiagnosticCode.Unsupported_Kd, MirTargetSide.At(Sink, "var puts: i32 = 0"));
        (DiagnosticCode, SyntaxLocation)[] records =
            [(DiagnosticCode.Unsupported_Kd, new("Metrics.puts@raw")), (DiagnosticCode.IncompatibleContractImplementation_Kd, new("Self is Sink")), storage];
        MirTargetSide.Check(c, valid ? [storage] : records);
    }

    // SPEC 13.5.6: a slot storing a raw pointer is borrowed like any other slot.
    [Fact]
    public void APointerSlotIsBorrowable()
    {
        var source = "public func main()\n    var number: i32 = 1\n    var pointer = number@raw\n    let slot = pointer@ref\n    let copied: raw/i32 = slot@follow\n    let edit = pointer@uniq\n    edit@follow = null\n";
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
    }

    // SPEC 5, 5.4 (G843): a pointer conversion of a Place Copies its operand, raw/T being Copy for every pointee (a pair layer's, a Type
    // parameter's), with no unsafe context for @usize and a claim inside one; a warm bind of each allocates nothing.
    [Theory]
    [Trait("Purpose", "Allocation")]
    [InlineData("func f<s/T>(p: raw/(s/u64 during a)) -> usize\n    s is ref or uniq\n    return p@usize\n")] // pairPointee2
    [InlineData("func g<T>(p: raw/T) -> usize\n    return p@usize\n")] // genericPointee
    [InlineData("func h()\n    var x: u64 = 1\n    unsafe\n        let q = x@raw@(raw/u32 during static)\n")] // plainClaimIn
    public void APointerConversionCopiesItsOperandWithoutAllocation(string declarations)
    {
        var c = MinimalEmissionTest.Analyze(declarations + "public func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid);
    }

    [Fact]
    public void ABareConversionTakesNoAddress()
    {
        var source = "public func main()\n    var number: i32 = 1\n    let pointer = number@raw\n    let address = pointer@raw/u8\n    let integer = pointer@usize\n";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var address = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FieldKoto>().Single(static x => x.NameKoto.IdentifierName == "address");
        Assert.Equal("raw/u8", Text(address.TypeOf()!));
    }

    [Fact]
    public void WritesThroughTheAddressReachThePlace()
    {
        var source = Point + """
            func bump(pointer: raw/i32)
                unsafe => *pointer += 1
            var number: i32 = 1
            let pointer = number@raw
            bump(pointer)
            bump(number@raw)
            require number == 3 else => $abort("local")
            var point = Point.init(1, 2)
            bump(point.y@raw)
            require point.x == 1 and point.y == 3 else => $abort("field")
            var r = number@uniq
            bump(r@follow@raw)
            r@follow += 1
            require number == 5 else => $abort("referent")
            var slot = pointer
            let indirect = slot@raw
            unsafe => *indirect = null
            require slot == null else => $abort("pointer slot")
            Console.writeLine("addressed")
            """;
        ScalarEmissionTest.EmitFixture("RawAddressWrite", source, "addressed\n");
    }

    // SPEC 5.4, 5.2.2: the address of a raw Place part is displaced from the pointer; nothing is read.
    [Fact]
    public void WritesThroughARawPlacePartAddressReachThePart()
    {
        var source = Point + """
            func bump(pointer: raw/i32)
                unsafe => *pointer += 1
            var point = Point.init(1, 2)
            let p = point@raw
            unsafe
                bump((*p).y@raw)
                bump(p[0].x@raw)
            require point.x == 2 and point.y == 3 else => $abort("field")
            var values: [3 of i32] = [1, 2, 3]
            let q = values@raw
            var i: isize = 2
            unsafe
                bump((*q)[i]@raw)
                bump((*q)[0]@raw)
            require values[0] == 2 and values[1] == 2 and values[2] == 4 else => $abort("element")
            Console.writeLine("parts")
            """;
        ScalarEmissionTest.EmitFixture("RawAddressPart", source, "parts\n");
    }

    // SPEC 5.7 (Typed paths): P@raw states the Origin of the last borrow or raw pointer P is reached through, whatever the borrow's mode;
    // through no dereference, or through a pointer that states none, it states none.
    [Theory]
    [InlineData("var number: i32 = 1\n    let r = number@uniq\n    let address = r@follow@raw\n", "r")]
    [InlineData("var number: i32 = 1\n    let r = number@ref\n    let address = r@follow@raw\n", "r")]
    [InlineData("var number: i32 = 1\n    let address = number@raw\n", null)]
    [InlineData("var point = Point.init(1, 2)\n    let p = point@raw\n    unsafe\n        let address = (*p).y@raw\n", null)]
    public void ATypedPathStatesTheOriginItIsReachedThrough(string body, string? borrow)
    {
        var c = MinimalEmissionTest.Analyze(Point + "public func main()\n    " + body);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var fields = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FieldKoto>().ToArray();
        var raw = fields.Single(static x => x.NameKoto.IdentifierName == "address").TypeOf()!.RawOrigin;
        if (borrow is null)
        {
            Assert.Null(raw);
            return;
        }

        // The borrow's slot is its region; the path reads it in its own body, its value (PLAN G492-a (ii); the owner's O-385 (a)).
        var origin = fields.Single(x => x.NameKoto.IdentifierName == borrow).TypeOf()!.Origin!;
        Assert.Same(c.Binding.RegionValueAtUse(origin, origin.Binder!), raw);
    }

    private static string Text(BoundType type)
        => type.Kind == BoundTypeKind.Semantics ? type.Semantics.ToString().ToLowerInvariant() + "/" + Text(type.Components[0]) : type.Name;
}
