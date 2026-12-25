// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Verification;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 8.14, 8.15 and 13.6.2: one fixed input and the ordinary operation in every admitted Semantics case.</summary>
public class GenericAdaptationTest
{
    [Theory]
    [InlineData("Short", "s")]
    [InlineData("Complete", "s/T")]
    [InlineData("Grouped", "(s/T)")]
    public void ObjectCasesSelectTheExistingFactories(string name, string target)
    {
        var source = $"func box<s/T>(value: T) -> s/T\n    s is object\n    T is ObjectPayload\n    return value@move@{target}\n" +
            "let first = box<obj/i32>(7)\nlet second = box<rc/i32>(8)\nlet third = box<arc/i32>(9)\n" +
            "require first@follow == 7 and second@follow == 8 and third@follow == 9 else => $abort(\"payload\")";
        NativeAllocationAudit.WriteFixture("GenericAdaptation" + name, source, 3, 3, 60);
    }

    [Fact]
    public void OwnerAndObjectCasesShareTheFixedInputWithoutInventingAnObject()
    {
        const string Source = "func box<s/T>(value: T) -> s/T\n    s is owner or object\n    T is ObjectPayload\n    return value@move@s\n" +
            "let value = box<i32>(6)\nlet first = box<obj/i32>(7)\nlet second = box<rc/i32>(8)\nlet third = box<arc/i32>(9)\n" +
            "require value == 6 and first@follow == 7 and second@follow == 8 and third@follow == 9 else => $abort(\"cases\")";
        NativeAllocationAudit.WriteFixture("GenericAdaptationOwnerAndObjects", Source, 3, 3, 60);
    }

    [Fact]
    public void TypeIdentityPremiseSelectsTheSameObjectAdaptation()
    {
        const string Source = "func box<s/T, U>(value: T) -> U\n    s is object\n    T is ObjectPayload\n    U is s/T\n    return value@move@U\n" +
            "let first = box<obj/i32, obj/i32>(7)\nlet second = box<rc/i32, rc/i32>(8)\nlet third = box<arc/i32, arc/i32>(9)\n" +
            "require first@follow == 7 and second@follow == 8 and third@follow == 9 else => $abort(\"identity premise\")";
        NativeAllocationAudit.WriteFixture("GenericAdaptationTypeIdentity", Source, 3, 3, 60);
    }

    [Theory]
    [InlineData("s")]
    [InlineData("s/T")]
    public void SameTypeMovesCreateNoAdditionalObjects(string target)
    {
        var source = $"func keep<s/T>(value: s/T) -> s/T\n    s is object\n    return value@move@{target}\n" +
            "let first = keep<obj/i32>(7@obj)\nlet second = keep<rc/i32>(8@rc)\nlet third = keep<arc/i32>(9@arc)\n" +
            "require first@follow == 7 and second@follow == 8 and third@follow == 9 else => $abort(\"transfer\")";
        NativeAllocationAudit.WriteFixture("GenericAdaptationMove" + (target == "s" ? "Short" : "Complete"), source, 3, 3, 60);
    }

    [Theory]
    [InlineData("func box<s/T>(value: T) -> s/T\n    s is object\n    T is ObjectPayload\n    return value@s", DiagnosticCode.TransferRequired_Kd)]
    [InlineData("func keep<s/T>(value: s/T) -> s/T\n    s is object\n    return value@s", DiagnosticCode.TransferRequired_Kd)]
    [InlineData("func wrong<s/T>() -> s/i64\n    s is object\n    return 1@s/i64", DiagnosticCode.TypeMismatch_Kd)]
    public void UnusedDefinitionsMustProveEveryAdmittedOperation(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == code);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.Unsupported_Kd);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Fact]
    public void CopyEvidenceAllowsBarePayloadAcquisitionInEveryCase()
    {
        const string Source = "func box<s/T>(value: T) -> s/T\n    s is owner or object\n    T is Copy and ObjectPayload\n    return value@s\n" +
            "let number = 7\nlet plain = box<i32>(number)\nlet first = box<obj/i32>(number)\nlet second = box<rc/i32>(number)\nlet third = box<arc/i32>(number)\n" +
            "require number == 7 and plain == 7 and first@follow == 7 and second@follow == 7 and third@follow == 7 else => $abort(\"copy\")";
        NativeAllocationAudit.WriteFixture("GenericAdaptationCopy", Source, 3, 3, 60);
    }

    [Theory]
    [InlineData("s")]
    [InlineData("s/i32")]
    public void NeverDoesNotAcquireOrFormAPayload(string target)
    {
        var c = MinimalEmissionTest.Analyze($"func stop() -> Never => $abort(\"stop\")\nfunc run<s/T>() -> Never\n    s is object\n    return stop()@{target}\n()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var conversion = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ConversionKoto>());
        Assert.Same(BoundType.Never, conversion.TypeOf());
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("Complete", "s/Base")]
    [InlineData("Grouped", "(s/Base)")]
    public void GenericUpcastsKeepTheOriginalAllocationAndDynamicDestructor(string name, string target)
    {
        var source = "open struct Base\n    public let value: i32 = 9\nstruct Derived: Base\n    public init() => ()\n    drop => Console.writeLine(\"derived\")\n" +
            $"func widen<s/T>(value: s/Derived) -> s/Base\n    s is object\n    return value@move@{target}\n" +
            "let first = widen<obj/Derived>(Derived.init()@obj)\nlet second = widen<rc/Derived>(Derived.init()@rc)\nlet third = widen<arc/Derived>(Derived.init()@arc)\n" +
            "require first.value == 9 and second.value == 9 and third.value == 9 else => $abort(\"upcast\")";
        NativeAllocationAudit.WriteFixture("GenericAdaptationUpcast" + name, source, 3, 3, 60, "derived\nderived\nderived\n");
    }

    [Fact]
    public void GenericOwningInputsBorrowTheirBaseWithoutCreatingAnotherObject()
    {
        const string Source = "open struct Base\n    public let value: i32 = 9\nstruct Derived: Base\n    public init() => ()\n    drop => Console.writeLine(\"derived\")\n" +
            "func inspect<s/T>(value: s/Derived) -> i32\n    s is object\n    let view = value@objref/Base\n    return view.value\n" +
            "require inspect<obj/Derived>(Derived.init()@obj) == 9 and inspect<rc/Derived>(Derived.init()@rc) == 9 and inspect<arc/Derived>(Derived.init()@arc) == 9 else => $abort(\"borrow upcast\")";
        NativeAllocationAudit.WriteFixture("GenericAdaptationBorrowUpcast", Source, 3, 3, 60, "derived\nderived\nderived\n");
    }

    // The reference case borrows the written reference slot (its view: MirBuildTest.ViewsResolveAdaptations `Fn mixed [Ref]`).
    [Fact]
    public void MixedObjectAndReferenceShorthandBorrowsTheWrittenReferenceSlot()
    {
        const string Source = "func inspect<s/T>(value: s/T) -> ()\n    s is obj or ref\n    T is ObjectPayload\n    _ = value@move@s\n" +
            "let number = 7\ninspect(number@ref)\ninspect<obj/i32>(8@obj)\nrequire number == 7 else => $abort(\"slot\")";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        NativeAllocationAudit.WriteFixture("GenericAdaptationMixedSlot", Source, 1, 1, 20);
    }

    [Fact]
    public void DiscardedCasesSeparateOwnerBorrowAndCreation()
    {
        const string Source = "func inspect<s/T>(value: i32) -> ()\n    s is owner or ref or object\n    _ = value@s\n" +
            "inspect<i32>(7)\ninspect<ref/i32 during static>(7)\ninspect<obj/i32>(7)\ninspect<rc/i32>(7)\ninspect<arc/i32>(7)";
        NativeAllocationAudit.WriteFixture("GenericAdaptationMixedDiscard", Source, 3, 3, 60);
    }

    [Fact]
    public void RawShorthandTakesAnAddressWhileObjectCaseCreates()
    {
        const string Source = "func inspect<s/T>(value: i32) -> ()\n    s is obj or raw\n    _ = value@s\n" +
            "inspect<raw/i32>(7)\ninspect<obj/i32>(7)";
        NativeAllocationAudit.WriteFixture("GenericAdaptationMixedAddress", Source, 1, 1, 20);
    }

    [Fact]
    public void DefaultEvaluatorsSelectTheirOwnCreationCase()
    {
        const string Source = "func take<s/T>(value: s/i32 = 7@s) -> s/i32\n    s is owner or object\n    return value@move\n" +
            "let plain = take<i32>()\nlet first = take<obj/i32>()\nlet second = take<rc/i32>()\nlet third = take<arc/i32>()\n" +
            "require plain == 7 and first@follow == 7 and second@follow == 7 and third@follow == 7 else => $abort(\"default\")";
        NativeAllocationAudit.WriteFixture("GenericAdaptationDefault", Source, 3, 3, 60);
    }

    [Fact]
    public void ClosureBodiesKeepTheEnclosingSemanticsSelection()
    {
        const string Source = "func make<s/T>() -> ()\n    s is owner or object\n    let create = func [] (value: i32) -> s/i32 => value@s\n    _ = create(7)@move\n    _ = create(8)@move\n" +
            "make<i32>()\nmake<obj/i32>()\nmake<rc/i32>()\nmake<arc/i32>()";
        NativeAllocationAudit.WriteFixture("GenericAdaptationClosure", Source, 6, 6, 120);
    }

    [Fact]
    public void TargetEditsRevokeAndRebuildEverySelectedCase()
    {
        const string Source = "func box<s/T>() -> s/i32\n    s is owner or object\n    return 7@s\n" +
            "let plain = box<i32>()\nlet first = box<obj/i32>()\nlet second = box<rc/i32>()\nlet third = box<arc/i32>()";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var conversion = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ConversionKoto>());
        var invalid = MinimalEmissionTest.Analyze(Source.Replace("7@s", "7@s/i64", StringComparison.Ordinal));
        var donor = Assert.Single(KotoTree.Walk(invalid.Kotonoha.RootKoto).OfType<ConversionKoto>());
        Assert.True(KotoHelper.Replace(conversion, conversion.Right, ParseTestHelper.Detach(donor.Right, new CodeBlockKoto(donor.CodeContext))));
        Assert.Null(conversion.ConversionOf().Adaptation);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.TypeMismatch_Kd);
        Assert.False(c.Generate(TextWriter.Null));

        var restored = MinimalEmissionTest.Analyze(Source);
        donor = Assert.Single(KotoTree.Walk(restored.Kotonoha.RootKoto).OfType<ConversionKoto>());
        Assert.True(KotoHelper.Replace(conversion, conversion.Right, ParseTestHelper.Detach(donor.Right, new CodeBlockKoto(donor.CodeContext))));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    // SPEC 3.4.2, 13.5.5, 13.5.6, 8.14 (PLAN G766): a case that Reborrows an object view lends the object, as the concrete @objuniq does,
    // so a let slot storing an objuniq view lends it exclusively in each case, an upcast case (SPEC 13.6.1) included; a value borrow's
    // case still borrows the let slot, a shared layer still denies and two live Reborrows conflict. A case Borrow through a field lives
    // within the layers reaching it, the shorthand's too, through an exclusive layer as well (15.6.3, R7-M201); the typed case route's
    // Copy of a view keeps the view's Origin, which outlives the reference reaching it (13.5.6, 15.3.4).
    [Theory]
    [InlineData("<s/T, t/U>(q: t/Node)", "s is objuniq\n    t is objuniq", "let y = q@s\n    y.n = 1", null, null)]
    [InlineData("<s/T>(q: objuniq/Node)", "s is objuniq", "let y = q@s\n    y.bump()", null, null)]
    [InlineData("<s/T, t/U>(q: t/Node)", "s is objref or objuniq\n    t is objuniq", "let y = q@s", null, null)]
    [InlineData("<s/T>(q: objuniq/Derived)", "s is objuniq", "let y = q@s/Base", null, null)]
    [InlineData("<s/T>(q: objuniq/Node)", "s is objuniq or uniq", "let y = q@s", nameof(DiagnosticCode.InvalidAssignment_Kd), "q")]
    [InlineData("<s/T>(r: ref/(objuniq/Node during a))", "s is objuniq", "let y = r@follow@s", nameof(DiagnosticCode.SharedPathAccess_Kd), "r@follow")]
    [InlineData("<s/T, t/U>(q: t/Node)", "s is objuniq\n    t is objuniq", "let y = q@s\n    let z = q@s\n    y.n = 1", nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "q@s")]
    [InlineData("<s/T>(q: objuniq/Derived) -> i32", "s is objuniq", "let z = q@objref/Base\n    let y = q@s/Base\n    return z.n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "q@s/Base")]
    [InlineData("<s/T>(k: ref/i32, r: ref/(H during k)) -> s/Node during k", "s is objref", "let y = r.o@s/Node\n    return y", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "y")]
    [InlineData("<s/T>(k: ref/i32, r: ref/(H during k)) -> objref/Node during k", "s is objref", "return r.o@s", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "r.o@s")]
    [InlineData("<s/T>(k: ref/i32, r: ref/(H during k)) -> s/Node during r", "s is objref", "let y = r.o@s/Node\n    return y", null, null)]
    [InlineData("<s/T>(k: ref/i32, u: uniq/(H during k)) -> objuniq/Node during k", "s is objuniq", "return u.o@s", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "u.o@s")]
    [InlineData("<t/U>(other: t/U, k: ref/i32, r: ref/(t/Node during k)) -> objref/Node during r", "t is objref", "return r@follow@objref/Node", null, null)]
    public void ObjectReborrowCasesLendTheObject(string signature, string premises, string body, string? code, string? at)
    {
        var source = "struct Node\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func bump(self: uniq/Self) => self.n += 1\n" +
            "open struct Base\n    public var n: i32 = 9\nstruct Derived: Base\n    public init() => ()\n" +
            "struct H {a}\n    public var o: objuniq/Node during a\n" +
            $"func f{signature}\n    {premises}\n    {body}\n";
        var diagnostics = DiagnosticCorpus.Check(source, "Library").Diagnostics;
        if (code is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var error = Assert.Single(diagnostics);
        Assert.Equal((code, at), (error.Code, source.Substring(error.Span!.Value.Start, error.Span.Value.Length)));
    }

    // PLAN G1553 (SPEC 13.5.2, 13.5.3, 13.5.6, 3.8, 15.3.5): an explicit adaptation selects its operation by the Types' structure, a
    // pair slot's or a local region's Origin set aside, then fits its result against the written target with the relation's variance:
    // covariant for an Identity Acquisition, exactly the stored Type for a Borrow (13.5.6). An Origin-only difference is A5's record,
    // never a Type mismatch; a different structure stays one; a raw pointer conversion keeps SPEC 5.4's exact reading. A typed borrow's
    // written V is the stored Type by normalized identity (13.5.6, 3.8; DECISIONS R7-M176): rhTypedUniqBad and rhTypedRefBad keep its
    // TypeMismatch_Kd. A Copy
    // local's case adaptation is a Copy under owner and a Borrow under uniq (SPEC 8.14, 13.5.3): its case Type keeps the pair-slot argument
    // as formed (SPEC 8.15.2; PLAN G1514), so annotAdaptOk, explicitAdaptOk and paramAdaptOk are accepted, and explicitAdaptBad's write of
    // `c` while the uniq Borrow lives is its one record, in the uniq case (15.6.4).
    // SPEC 23.1.2: the result fit and the acquisition are independent, so a Non-Copy Place's identity (3.5.2) or a Place that does not
    // lend (15.1.5) keeps the fit's Origin record beside its own, plainly and in a case (nonCopyOriginBad, caseNonCopyOriginBad,
    // caseLendOriginBad); with the premise or the written V that proves the fit, the acquisition's record stands alone. Cp stores its
    // bare target V, so its slot is covariant (SPEC 15.3.5; PLAN G1466): the local's region takes the init's Origin (15.3.6), the init
    // fits, and identOriginBad and uniqOriginBad fail at the adaptation and at the written layer, which asks T to outlive w (15.6.1; PLAN
    // G2904), as `uniq/T during w` does. A safe case borrow's written target lives within the
    // Origin the Borrow takes (SPEC 13.5.1, 13.5.6, 15.6.5; R7-M199): its escape is the relation at the return (caseBorrowEscapeBad,
    // caseReborrowEscapeBad), and within that Origin it holds in every case (caseBorrowLocalOk, caseBorrowCasesOk).
    public static TheoryData<string, string, string> IdentityRows => new()
    {
        { "identAdaptOk", IdentityCaller(string.Empty, "owner or uniq", "var c = Cp<s/T>.init(z)", "Cp<s/T>"), string.Empty },
        { "uniqAdaptOk", IdentityCaller(string.Empty, "uniq", "var c = Cp<s/T>.init(z)", "s/Cp<s/T>"), string.Empty },
        { "letAdaptOk", IdentityCaller(string.Empty, "owner or uniq", "let c = Cp<s/T>.init(z)", "Cp<s/T>"), string.Empty },
        { "annotAdaptOk", IdentityCaller(string.Empty, "owner or uniq", "var c: Cp<s/T> = Cp<s/T>.init(z)", "s/Cp<s/T>"), string.Empty },
        { "explicitAdaptOk", IdentityCaller(string.Empty, "owner or uniq", "var c = Cp<s/T>.init(z)", "s/Cp<s/T>"), string.Empty },
        { "paramAdaptOk", IdentityCaller(", p: Cp<s/T>", "owner or uniq", "var c = p", "s/Cp<s/T>"), string.Empty },
        { "explicitAdaptBad", IdentityCaller(string.Empty, "owner or uniq", "var c = Cp<s/T>.init(z)", "s/Cp<s/T>\n    c.b = z"), "ComparisonLoanConflict_Kd c.b = z" },
        { "identOriginBad", IdentityCaller(", w: ref/i32", "owner or uniq", "var c = Cp<s/T>.init(z)", "Cp<s/T during w>"), "UnprovenOriginRelation_Kd c|UnprovenOriginRelation_Kd s/T during w" },
        { "uniqOriginBad", IdentityCaller(", w: ref/i32", "uniq", "var c = Cp<s/T>.init(z)", "s/Cp<s/T during w>"), "UnprovenOriginRelation_Kd c|UnprovenOriginRelation_Kd s/T during w" },
        { "identShapeBad", IdentityCaller(string.Empty, "owner or uniq", "var c = Cp<s/T>.init(z)", "Cp<s/i32>"), "TypeMismatch_Kd c@Cp<s/i32>" },
        { "rhCaseUniqBad", IdentityHolder("<s/T>(z: T, ", "s is uniq\n    ", "s/Rh<ref/i32 during w>", "a@follow.r = w\n    return c.r"), "UnprovenOriginRelation_Kd c" },
        { "rhCaseRefBad", IdentityHolder("<s/T>(z: T, ", "s is ref\n    ", "s/Rh<ref/i32 during w>", "_ = a\n    return c.r"), "UnprovenOriginRelation_Kd c" },
        { "rhTypedUniqBad", IdentityHolder("(", string.Empty, "uniq/Rh<ref/i32 during w>", "a@follow.r = w\n    return c.r"), "TypeMismatch_Kd c@uniq/Rh<ref/i32 during w>" },
        { "rhTypedRefBad", IdentityHolder("(", string.Empty, "ref/Rh<ref/i32 during w>", "_ = a\n    return c.r"), "TypeMismatch_Kd c@ref/Rh<ref/i32 during w>" },
        { "rhTypedRefOk", IdentityHolder("(", string.Empty, "ref/Rh<ref/i32 during x>", "return a@follow.r"), string.Empty },
        { "nonCopyOriginBad", IdentityPlace("(", string.Empty, "var", "Rh<ref/i32 during w>"), "TransferRequired_Kd c|UnprovenOriginRelation_Kd c" },
        { "nonCopyOriginProven", IdentityPlace("(", "origin x outlives w\n    ", "var", "Rh<ref/i32 during w>"), "TransferRequired_Kd c" },
        { "caseNonCopyOriginBad", IdentityPlace("<s/T>(z: T, ", "s is owner\n    ", "var", "s/Rh<ref/i32 during w>"), "TransferRequired_Kd c|UnprovenOriginRelation_Kd c" },
        { "caseNonCopyOriginProven", IdentityPlace("<s/T>(z: T, ", "s is owner\n    origin x outlives w\n    ", "var", "s/Rh<ref/i32 during w>"), "TransferRequired_Kd c" },
        { "caseLendOriginBad", IdentityPlace("<s/T>(z: T, ", "s is uniq\n    ", "let", "s/Rh<ref/i32 during w>"), "InvalidAssignment_Kd c|UnprovenOriginRelation_Kd c" },
        { "caseLendOriginExact", IdentityPlace("<s/T>(z: T, ", "s is uniq\n    ", "let", "s/Rh<ref/i32 during x>"), "InvalidAssignment_Kd c" },
        { "caseBorrowEscapeBad", CaseBorrow("ref", "v@follow", "ref", "k"), "UnprovenOriginRelation_Kd w" },
        { "caseReborrowEscapeBad", CaseBorrow("uniq", "v@follow", "uniq", "k"), "UnprovenOriginRelation_Kd w" },
        { "caseBorrowLocalOk", CaseBorrow("ref", "v@follow", "ref", "v"), string.Empty },
        { "caseBorrowCasesOk", CaseBorrow("uniq", "v@follow", "ref or uniq", "v"), string.Empty },
        { "caseViewEscapeBad", CaseBorrow("objref", "v", "objref", "k"), "UnprovenOriginRelation_Kd w" },
        { "caseViewReborrowEscapeBad", CaseBorrow("objuniq", "v", "objref or objuniq", "k"), "UnprovenOriginRelation_Kd w" },
        { "caseViewLocalOk", CaseBorrow("objref", "v", "objref", "v"), string.Empty },
        { "caseViewCasesOk", CaseBorrow("objuniq", "v", "objref or objuniq", "v"), string.Empty },
        {
            "rawCaseOk",
            IdentityCp + "func cast<s/T>(z: T, w: ref/i32, p: raw/Cp<s/T>) -> raw/Cp<s/T during w>\n    s is owner or uniq\n    T is Copy\n" +
                "    return p@raw/Cp<s/T during w>\n",
            string.Empty
        },
    };

    [Theory]
    [MemberData(nameof(IdentityRows))]
    public void IdentityRowsSelectByStructureAndFitTheirResult(string row, string source, string records)
    {
        var found = DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {(x.Span is { } at ? source.Substring(at.Start, at.Length) : x.Message)}").Order(StringComparer.Ordinal).ToArray();
        Assert.True(records.Split('|', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).SequenceEqual(found), $"{row}: {string.Join(" | ", found)}");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void RepeatedCaseBindingOwnershipAndGenerationAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(AdaptationWorkloads.Single);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    private const string IdentityCp = """
        struct Cp<h/V>
            h is owner or uniq
            V is Copy
            Self is Copy
            public var b: V
            public init(b: V) => self.b = b
        public func main() => ()

        """;

    private const string IdentityRh = """
        struct Rh<h/V>
            h is ref
            public var r: h/V
            public init(r: h/V) => self.r = r
        public func main() => ()

        """;

    private static string IdentityCaller(string parameter, string semantics, string local, string target)
        => IdentityCp + $"func caller<s/T>(z: T{parameter}) -> T\n    s is {semantics}\n    T is Copy\n    {local}\n" +
            $"    let a = c@{target}\n    _ = a\n    return c.b\n";

    private static string IdentityHolder(string head, string premise, string target, string use)
        => IdentityRh + $"func leak{head}x: ref/i32, w: ref/i32) -> ref/i32 during x\n    {premise}origin x outlives w\n" +
            $"    var c: Rh<ref/i32 during x> = Rh<ref/i32 during x>.init(x)\n    let a = c@{target}\n    {use}\n";

    private static string CaseBorrow(string parameter, string operand, string semantics, string result)
        => "struct Vec2\n    public var x: i32 = 0\n    public init() => ()\npublic func main() => ()\n" +
            $"func h<s/T>(marker: s/T, k: ref/i32, v: {parameter}/Vec2) -> s/Vec2 during {result}\n    s is {semantics}\n    let w = {operand}@s/Vec2\n    return w\n";

    private static string IdentityPlace(string head, string premise, string local, string target)
        => IdentityRh + $"func f{head}x: ref/i32, w: ref/i32) -> ()\n    {premise}{local} c: Rh<ref/i32 during x> = Rh<ref/i32 during x>.init(x)\n" +
            $"    let a = c@{target}\n    _ = a@move\n";
}
