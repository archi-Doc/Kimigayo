// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public class InheritedAccessorEmissionTest
{
    private const string Source = """
        open struct Base<T>
            public var item: i32 = 42
            public computed number: i32
                get(self: ref/Self) => self.item
            public computed view: ref/i32
                get(self: ref/Self) => self.item@ref
            public let stored: i32 = 2
                get(self: ref/Self) => storage + self.item
            public computed fresh: string
                get(self: ref/Self) => "fresh"
        struct Leaf: Base<i64>
            public init() => ()

        """;

    private const string Leveled = "open struct Leveled<T>\n    public var level: i32 = 1\n        get(self: ref/Self) => storage\nstruct Leaf: Leveled<i64>\n    public init() => ()\n";

    [Theory]
    [InlineData("Owner", "let x = Leaf.init()\nrequire x.number == 42 else => $abort(\"getter\")")]
    [InlineData("Reference", "func read(x: ref/Leaf) -> i32 => x.number\nlet x = Leaf.init()\nrequire read(x@ref) == 42 else => $abort(\"getter\")")]
    [InlineData("Result", "let x = Leaf.init()\nlet r = x.view\nrequire r == 42 else => $abort(\"getter\")")]
    [InlineData("Stored", "let x = Leaf.init()\nrequire x.stored == 44 else => $abort(\"getter\")")]
    [InlineData("OwnedResult", "let x = Leaf.init()\nConsole.writeLine(x.fresh)", "fresh\n")]
    [InlineData("Temporary", "require Leaf.init().number == 42 else => $abort(\"getter\")")]
    [InlineData("Nested", "let x = (Leaf.init(), 0)\nrequire x.0.number == 42 else => $abort(\"getter\")")]
    [InlineData("Generic", "struct Other<U>: Base<U>\n    public init() => ()\nfunc read<V>(x: ref/Other<V>) -> i32 => x.number\nlet x = Other<bool>.init()\nrequire read(x@ref) == 42 else => $abort(\"getter\")")]
    public void SharedInheritedGettersUseTheOrdinaryCallPipeline(string name, string body, string stdout = "")
        => ScalarEmissionTest.EmitFixture("InheritedAccessor" + name, Source + body, stdout);

    // SPEC 13.7.2, 9.6.1: a compound update of an inherited Property with a custom `get` and a standard `set` reads through the getter
    // with the whole located receiver lent at its base prefix, as a getter call does (it failed generation with "Borrow source has no
    // matching aggregate storage" or "Reborrow has no matching reference source").
    [Theory]
    [InlineData("Compound", "var x = Leaf.init()\nx.level += 1\nConsole.writeLine(\"\\(x.level)\")", "2\n")]
    [InlineData("Exclusive", "func up(x: uniq/Leaf) -> ()\n    x.level += 1\nvar x = Leaf.init()\nup(x@uniq)\nConsole.writeLine(\"\\(x.level)\")", "2\n")]
    [InlineData("Mixed", "var x = Leaf.init()\nx.level = 5\nx.level += 1\nConsole.writeLine(\"\\(x.level)\")", "6\n")]
    [InlineData("Generic", "struct Other<U>: Leveled<U>\n    public init() => ()\nfunc up<V>(x: uniq/Other<V>) -> ()\n    x.level += 2\nvar x = Other<bool>.init()\nup(x@uniq)\nConsole.writeLine(\"\\(x.level)\")", "3\n")]
    public void CompoundUpdatesReadThroughAProjectedGetter(string name, string body, string stdout)
        => ScalarEmissionTest.EmitFixture("InheritedAccessorUpdate" + name, Leveled + body, stdout);

    // The update's placement activation meets the live shared borrow `r` (the MIR's record, H5).
    [Fact]
    public void ACompoundUpdateKeepsTheReceiverExclusive()
        => Assert.Equal("PlacementActivationConflict_Kd", Assert.Single(DiagnosticCorpus.Check(Leveled + "var x = Leaf.init()\nlet r = x@ref\nx.level += 1\n_ = r").Diagnostics).Code);

    [Theory]
    [InlineData("var x = Leaf.init()\nlet r = x.view\nx.item = 0\n_ = r")]
    [InlineData("let r = Leaf.init().view\n_ = r")]
    public void GetterResultsRetainTheirSourceLoan(string body)
        => Assert.Equal("ComparisonLoanConflict_Kd", Assert.Single(DiagnosticCorpus.Check(Source + body).Diagnostics).Code);

    // SPEC 11.3.1, 9.6.1, 13.7.2 (PLAN G1117): an inherited setter takes the base's part exclusively, on a value and on an object, and an
    // update calls the getter and the setter on that one receiver; a Field of the heir is read beside the reservation.
    [Theory]
    [InlineData("Owner", "Leaf.init()")]
    [InlineData("Object", "Leaf.init()@obj")]
    public void AnInheritedSetterRunsThroughTheHeir(string name, string value)
        => ScalarEmissionTest.EmitFixture("InheritedSetter" + name, "open struct Base\n    public var held: i32 = 0\n    public computed number: i32\n        get(self: ref/Self) => self.held\n        set(self: uniq/Self, value: i32) => self.held = value\nstruct Leaf: Base\n    public var own: i32 = 7\n    public init() => ()\nvar x = " + value + "\nx.number = 3\nx.number += x.own\nConsole.writeLine(\"\\(x.number) \\(x.own)\")", "10 7\n");

    [Theory]
    [InlineData("Owner", "let x = Leaf.init()@obj\nrequire x.number == 42 else => $abort(\"object getter\")")]
    [InlineData("Rc", "let x = Leaf.init()@rc\nrequire x.number == 42 else => $abort(\"shared getter\")")]
    [InlineData("Arc", "let x = Leaf.init()@arc\nrequire x.number == 42 else => $abort(\"shared getter\")")]
    [InlineData("Borrow", "let x = Leaf.init()@obj\nlet r = x@objref\nrequire r.number == 42 else => $abort(\"object getter\")")]
    [InlineData("Result", "let x = Leaf.init()@obj\nlet r = x.view\nrequire r == 42 else => $abort(\"object result\")")]
    [InlineData("OpenView", "let x = Leaf.init()@obj\nlet r = x@objref@objref/Base<i64>\nrequire r.number == 42 else => $abort(\"open view\")")]
    [InlineData("OwnSealed", "struct Plain\n    public computed value: i32\n        get(self: ref/Self) => 42\nlet x = Plain.init()@obj\nrequire x.value == 42 else => $abort(\"own getter\")")]
    [InlineData("Generic", "struct Generic<T>: Base<T>\n    public init() => ()\nfunc read<T>(x: objref/Generic<T>) -> i32 => x.number\nlet x = Generic<bool>.init()@obj\nrequire read(x@objref) == 42 else => $abort(\"generic getter\")")]
    public void ObjectGettersUseTheProvenPayloadProjection(string name, string body)
        => ScalarEmissionTest.EmitFixture("InheritedObjectGetter" + name, Source + body, string.Empty);

    [Theory]
    [InlineData("var x = Leaf.init()@obj\nlet r = x.view\nx.item = 0\n_ = r")]
    [InlineData("let x = Leaf.init()@obj\nlet r = x.view\nlet moved = x@move\n_ = r")]
    [InlineData("var x = Leaf.init()@obj\nlet r = x.view\nx = Leaf.init()@obj\n_ = r")]
    public void ObjectGetterResultsRetainTheirOriginalObjectLoan(string body)
        => Assert.Equal("ComparisonLoanConflict_Kd", Assert.Single(DiagnosticCorpus.Check(Source + body).Diagnostics).Code);

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("Leaf.init()")]
    [InlineData("Leaf.init()@obj")]
    public void SharedGetterPlansAreReused(string value)
    {
        var c = MinimalEmissionTest.Analyze(Source + "let x = " + value + "\n_ = x.number\nlet r = x.view\n_ = r");
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        c.Binding.CheckStartup(OutputKind.Application);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid);
    }
}
