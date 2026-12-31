// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class ObjectCreationAdaptationTest(ITestOutputHelper output)
{
    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void ShortCompleteAndGroupedTargetsShareCreation(string mode)
    {
        var source = $"let n = 7\nlet a = n@{mode}\nlet b = n@{mode}/i32\nlet c = n@({mode}/i32)\n" +
            "require a@follow == 7 and b@follow == 7 and c@follow == 7 and n == 7 else => $abort(\"payload\")";
        NativeAllocationAudit.WriteFixture("ObjectCreationForms" + mode, source, 3, 3, 60);
    }

    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void SameTypeTransferCreatesNoSecondObject(string mode)
    {
        var source = $"let a = 7@{mode}\nlet b = a@move@{mode}\nlet c = b@move@{mode}/i32\nrequire c@follow == 7 else => $abort(\"identity\")";
        NativeAllocationAudit.WriteFixture("ObjectCreationIdentity" + mode, source, 1, 1, 20);
    }

    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void ExistingContainerAliasesKeepTargetIdentity(string mode)
    {
        var source = $"alias A = Types\ngroup Types\n    public struct Payload\n        public let value: i32 = 9\nlet h = A.Payload.init()@{mode}/Types.Payload\nrequire h.value == 9 else => $abort(\"alias\")";
        NativeAllocationAudit.WriteFixture("ObjectCreationAlias" + mode, source, 1, 1, 20);
    }

    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void ConstructorAndZeroSizedDestructionRunOnce(string mode)
    {
        var source = $"struct Empty\n    public init() => Console.writeLine(\"init\")\n    drop => Console.writeLine(\"drop\")\nlet h = Empty.init()@{mode}\nlet same = h@move@{mode}\nConsole.writeLine(\"body\")";
        NativeAllocationAudit.WriteFixture("ObjectCreationZero" + mode, source, 1, 1, 16, "init\nbody\ndrop\n");
    }

    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void CreationAndUpcastRemainSeparate(string mode)
    {
        var types = "open struct Base\n    public let value: i32 = 9\nstruct Derived: Base\n    public init() => ()\n    drop => Console.writeLine(\"derived\")\n";
        var source = types + $"let h = Derived.init()@{mode}\nlet b = h@move@{mode}/Base\nrequire b.value == 9 else => $abort(\"base\")";
        NativeAllocationAudit.WriteFixture("ObjectCreationUpcast" + mode, source, 1, 1, 20, "derived\n");
        var invalid = MinimalEmissionTest.Analyze(types + $"let b = Derived.init()@{mode}/Base");
        Assert.Contains(invalid.Binding.Issues, x => x.Code == DiagnosticCode.TypeMismatch_Kd);
        var missingMove = MinimalEmissionTest.Analyze(types + $"let h = Derived.init()@{mode}\nlet b = h@{mode}/Base");
        Assert.Contains(missingMove.Binding.Issues, x => x.Code == DiagnosticCode.TransferRequired_Kd);
    }

    [Fact]
    public void ACreationKeepsItsSourcesWidth()
    {
        const string Source = "let wide = 3@i64@obj\nlet narrow = 4@obj\nrequire wide@follow == 3 and narrow@follow == 4 else => $abort(\"width\")";
        NativeAllocationAudit.WriteFixture("ObjectCreationFactories", Source, 2, 2, 44);
    }

    // SPEC 13.6.2: a creation's operand is typed without its expected Type; the Type written at the operand is the way out of the two failures below.
    [Fact]
    public void ACreationsOperandStatesItsType()
    {
        const string Source = """
            let none: obj/Option<i32> = Option<i32>.None@obj
            match none@follow@ref
                .Some(_) => Console.writeLine("some")
                .None => Console.writeLine("none")
            let items: Array<i64> = [1, 2]
            let list: rc/Array<i64> = items@move@rc
            Console.writeLine("\(list@follow.length)")
            """;
        ScalarEmissionTest.EmitFixture("ObjectCreationStatedOperand", Source, "none\n2\n");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AllocationIsConfinedButOperandEffectsRemainVisible(bool environment)
    {
        var source = "contract Maker\n    func create(self: ref/Self) -> obj/i32\n        effect confined\n" +
            "struct Factory\n    Self is Maker\n    public func create(self: ref/Self) -> obj/i32\n" +
            (environment ? "        Console.writeLine(\"effect\")\n" : string.Empty) +
            "        return 7@obj\nlet factory = Factory.init()\nlet value = factory.create()";
        var c = MinimalEmissionTest.Analyze(source);
        if (environment)
        {
            MinimalEmissionTest.AssertEffectBoundRejected(c);
        }
        else
        {
            Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
            Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        }
    }

    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void ExactPayloadKeepsInternalLoansWithoutOwned(string mode)
    {
        var source = $"struct View{{origin source}}\n    public let value: ref{{source}}/i32\n    public init(value: ref{{source}}/i32) => self.value = value\nvar n = 7\nlet h = View.init(n@ref)@{mode}\nrequire h.value@follow == 7 else => $abort(\"loan\")";
        NativeAllocationAudit.WriteFixture("ObjectCreationLoan" + mode, source, 1, 1, 24);
        var invalid = MinimalEmissionTest.Analyze(source.Replace("require h.value", "n = 8\nrequire h.value", StringComparison.Ordinal));
        Assert.True(invalid.Binding.Result.IsComplete, MinimalEmissionTest.Describe(invalid));
        Assert.False(invalid.Analysis.IsVerified);
        Assert.False(invalid.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void GenericPayloadUsesTheExistingFactoryPlan(string mode)
    {
        var source = $"func box<T>(value: T) -> {mode}/T\n    T is ObjectPayload\n    return value@move@{mode}\n" +
            "let number = box(7)\nlet flag = box(true)\nrequire number@follow == 7 and flag@follow else => $abort(\"generic\")";
        NativeAllocationAudit.WriteFixture("ObjectCreationGeneric" + mode, source, 2, 2, 37);
    }

    // DECISIONS R5-M89, R5-M110, R5-M111: a creating adaptation under a Semantics parameter passes a Copy in memory through a copy slot, as
    // a creation call does, so the object holds the value the creation copied, whatever its local holds after it.
    [Fact]
    public void AGenericCreationCopiesAPayloadInMemory()
    {
        const string Source = "func make<s/T>(value: s/T) -> s/(i32, i64)\n    s is obj\n    var x: (i32, i64) = (1, 2)\n    let made = x@s\n" +
            "    x = (3, 4)\n    return made@move\nlet h = make(5@obj)\nrequire h@follow.0 == 1 and h@follow.1 == 2 else => $abort(\"payload\")";
        NativeAllocationAudit.WriteFixture("ObjectCreationCopiedPayload", Source, 2, 2, 52);
    }

    [Theory]
    [InlineData("let h = 1@obj/i64", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("let h: obj/i64 = 1@obj", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("let n = 1\nlet h = n@ref@obj", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("let a: obj/Option<i32> = .None@obj", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("let a: rc/Array<i64> = [1, 2]@rc", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("let h = 1@obj\nlet wrong = h@move@rc", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("let h = 1@rc\nlet wrong = h@move@arc", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("let text = \"text\"\nlet h = text@obj", DiagnosticCode.TransferRequired_Kd)]
    [InlineData("let h = 1@obj\nlet again = h@obj", DiagnosticCode.TransferRequired_Kd)]
    [InlineData("let h = 1@owner", DiagnosticCode.BareOwningShorthand_Kd)]
    [InlineData("struct Payload\n    Self is not ObjectPayload\nlet h = Payload.init()@obj", DiagnosticCode.NotObjectPayload_Kd)]
    public void InvalidOperationsKeepTheirSpecificCause(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == code);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.Unsupported_Kd);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    public void NeverDoesNotFormAPayloadType(string mode)
    {
        var c = MinimalEmissionTest.Analyze($"func stop() -> Never => $abort(\"stop\")\nfunc run() => stop()@{mode}\n()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var conversion = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ConversionKoto>().Single();
        Assert.Same(BoundType.Never, conversion.TypeOf());
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void NeverStillChecksExplicitTargetFormation()
    {
        var c = MinimalEmissionTest.Analyze("func stop() -> Never => $abort(\"stop\")\nfunc run() => stop()@obj/Never");
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidTypeFormation_Kd);
    }

    [Fact]
    public void MoveFailurePublishesTheWrittenSourceInCliAndLsp()
    {
        const string Source = "let text = \"text\"\nlet boxed = text@obj";
        var path = Path.GetFullPath("object-creation.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal("TransferRequired_Kd", error.Code);
        Assert.Contains("text", error.Text!, StringComparison.Ordinal);
        Assert.Contains("@move", error.Explanation, StringComparison.Ordinal);
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize();
        var diagnostic = Assert.Single(result.Diagnostics);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(diagnostic.Display!.Range, sent.Range);
            Assert.Contains("@move", sent.Message, StringComparison.Ordinal);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    [Fact]
    public void TargetEditsReplaceTheFactoryAndRevokeStalePlans()
    {
        var c = MinimalEmissionTest.Analyze("let n = 7@obj");
        var conversion = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ConversionKoto>().Single();
        var original = Assert.IsType<InvocationKoto>(conversion.ConversionOf().Creation);
        Assert.Equal(new IntrinsicDisposition(DispositionKind.Intrinsic, IntrinsicId.MakeObj), original.CallOf()!.Target.Definition);
        var donor = KotoTree.Walk(MinimalEmissionTest.Analyze("let n = 7@rc").Kotonoha.RootKoto).OfType<ConversionKoto>().Single();
        Assert.True(KotoHelper.Replace(conversion, conversion.Right, ParseTestHelper.Detach(donor.Right, new CodeBlockKoto(conversion.CodeContext))));
        Assert.Null(conversion.ConversionOf().Creation);
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(new IntrinsicDisposition(DispositionKind.Intrinsic, IntrinsicId.MakeRc), conversion.ConversionOf().Creation!.CallOf()!.Target.Definition);
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    // PLAN G1553 (SPEC 13.6.1, 13.6.2, 13.5.6, 15.3.5, 15.8.1): an object adaptation selects creation, identity, borrow or upcast by the
    // payloads' structure, an Origin set aside, then fits its result against the written target: `obj` and `objuniq` are invariant in
    // their View Target and `objref` covariant, so an Origin-only difference is A5's record at the operand, never a Type mismatch; an
    // upcast fits its matched base, and erasure still needs the payload Owned.
    public static TheoryData<string, string, string> ObjectIdentityRows => new()
    {
        { "rhObjRefOk", ObjectView("var h: obj/Rh<ref{x}/i32> = Rh<ref{x}/i32>.init(x)@obj", "h@objref/Rh<ref{w}/i32>\n    _ = a"), string.Empty },
        { "rhObjUniqBad", ObjectView("var h: obj/Rh<ref{x}/i32> = Rh<ref{x}/i32>.init(x)@obj", "h@objuniq/Rh<ref{w}/i32>\n    _ = a"), "UnprovenOriginRelation_Kd h" },
        { "objIdentBad", ObjectView("var h: obj/Rh<ref{x}/i32> = Rh<ref{x}/i32>.init(x)@obj", "h@move@obj/Rh<ref{w}/i32>\n    _ = a@move"), "UnprovenOriginRelation_Kd h@move" },
        { "objCreateBad", ObjectView("let c: Rh<ref{x}/i32> = Rh<ref{x}/i32>.init(x)", "c@move@obj/Rh<ref{w}/i32>\n    _ = a@move"), "UnprovenOriginRelation_Kd c@move" },
        { "upcastStaticOk", ObjectUpcast("{static}", string.Empty, "static", "dog@objref/Animal{w}\n    _ = a"), string.Empty },
        { "upcastStaticSame", ObjectUpcast("{static}", string.Empty, "static", "dog@objref/Animal{static}\n    _ = a"), string.Empty },
        { "upcastObjStaticBad", ObjectUpcast("{static}", string.Empty, "static", "dog@move@obj/Animal{w}\n    _ = a@move"), "UnprovenOriginRelation_Kd dog@move" },
        { "upcastObjStaticSame", ObjectUpcast("{static}", string.Empty, "static", "dog@move@obj/Animal{static}\n    _ = a@move"), string.Empty },
        { "upcastOriginOk", ObjectUpcast(string.Empty, "x outlives w\n    ", "x", "dog@objref/Animal{w}\n    _ = a"), "UnprovenConstraint_Kd dog@objref/Animal{w}" },
        { "upcastOriginSame", ObjectUpcast(string.Empty, "x outlives w\n    ", "x", "dog@objref/Animal{x}\n    _ = a"), "UnprovenConstraint_Kd dog@objref/Animal{x}" },
    };

    [Theory]
    [MemberData(nameof(ObjectIdentityRows))]
    public void ObjectAdaptationsSelectByStructureAndFitTheirResult(string row, string source, string records)
    {
        var found = DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {(x.Span is { } at ? source.Substring(at.Start, at.Length) : x.Message)}").Order(StringComparer.Ordinal).ToArray();
        Assert.True(records.Split('|', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).SequenceEqual(found), $"{row}: {string.Join(" | ", found)}");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void RepeatedBindingOwnershipAndEmissionAllocateNothing()
    {
        const string Source = "func box<T>(value: T) -> rc/T\n    T is ObjectPayload\n    return value@move@rc\nlet n = box(7)\nlet b = box(true)\nlet direct = 1@obj";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    private static string ObjectView(string local, string adapt)
        => "struct Rh<h/V>\n    h is ref\n    public var r: h/V\n    public init(r: h/V) => self.r = r\npublic func main() => ()\n\n" +
            $"func view(x: ref/i32, w: ref/i32) -> ()\n    x outlives w\n    {local}\n    let a = {adapt}\n";

    private static string ObjectUpcast(string parameter, string premise, string origin, string adapt)
        => "open struct Animal {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n" +
            "struct Dog {origin d}: Animal{d}\n    public init(r: ref{d}/i32) : base(r) => ()\npublic func main() => ()\n\n" +
            $"func up(x: ref{parameter}/i32, w: ref/i32) -> ()\n    {premise}let dog: obj/Dog{{{origin}}} = Dog.init(x)@obj\n" +
            $"    let a = {adapt}\n";
}
