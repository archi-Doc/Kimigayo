// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 8.7.3 and 13.5.1: payload role evidence and independent adaptation-target lookup.</summary>
public class AdaptationTargetBindingTest
{
    // The Non-Copy struct of ATypeTargetsAdaptationIsItsTablesRow's rows.
    private const string Res = "struct Res\n    public var n: i32\n    public init(n: i32)\n        self.n = n\n";

    [Theory]
    [InlineData("T is ObjectPayload", "")]
    [InlineData("T is Payload", "contract Payload: ObjectPayload\n")]
    public void ObjectPayloadProvesThePairTargetsValueRole(string premise, string declarations)
    {
        var source = declarations + "func box<s/T>(value: T) -> obj/T\n    s is object\n    " + premise + "\n    return value@move@obj";
        var c = CompilationTestHelper.Parse(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Theory]
    [InlineData("s is object")]
    [InlineData("s is objectborrow")]
    public void ObjectTargetEvidenceAloneDoesNotProveAValuePayload(string premise)
    {
        var c = CompilationTestHelper.Parse("func box<s/T>(value: T) -> obj/T\n    " + premise + "\n    return value@move@obj");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.UnprovenConstraint_Kd);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.Unsupported_Kd);
    }

    [Theory]
    [InlineData("value@move@s")]
    [InlineData("7@s")]
    public void ATypeAndSemanticsAtDifferentStagesAreAmbiguous(string expression)
    {
        var c = CompilationTestHelper.Parse("struct s\nfunc adapt<s/T>(value: T)\n    s is object\n    T is ObjectPayload\n    _ = " + expression);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.AmbiguousBinding_Kd);
    }

    [Fact]
    public void AnAmbiguityWithinTheTypeRoleCannotBeSolvedByTheOperand()
    {
        const string Source = "alias A\nalias B\ngroup A\n    public struct Target\ngroup B\n    public struct Target\nlet value = 7@Target";
        var c = CompilationTestHelper.Parse(Source);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.AmbiguousBinding_Kd);
    }

    // SPEC 13.5.1: each role fixes its own stage, so the Type role's ambiguity is reported and the pair binder is still the target it selects.
    [Fact]
    public void AnAmbiguousTypeRoleStandsBesideTheSelectedBinder()
    {
        const string Source = "alias A\nalias B\ngroup A\n    public struct s\ngroup B\n    public struct s\nfunc f<s/T>(v: s/T) -> ()\n    let w = v@s\n    return ()";
        var c = CompilationTestHelper.Parse(Source);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.AmbiguousBinding_Kd);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.TransferRequired_Kd);
    }

    [Fact]
    public void ACompleteSemanticsTargetDoesNotCompeteWithTheTypeRole()
    {
        const string Source = "struct s\nfunc adapt<s/T>(value: T) -> s/T\n    s is object\n    T is ObjectPayload\n    return value@move@s/T";
        var c = CompilationTestHelper.Parse(Source);
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void QualificationSelectsOnlyTheTypeRole()
    {
        const string Source = "struct s\n    Self is Copy\nfunc adapt<s/T>(value: ::s) -> ::s\n    s is object\n    return value@::s";
        var c = CompilationTestHelper.Parse(Source);
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void TheFirstEligibleTypeStageDoesNotReopenForArity()
    {
        const string Source = "struct Target\ngroup Scope\n    struct Target<T>\n    func adapt(value: ::Target)\n        _ = value@move@Target";
        var c = CompilationTestHelper.Parse(Source);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidTypeFormation_Kd);
    }

    [Theory]
    [InlineData("Missing")]
    [InlineData("Container")]
    [InlineData("Requirement")]
    public void MissingAndWrongRoleTargetsRetainOrdinaryErrors(string target)
    {
        var c = CompilationTestHelper.Parse("group Container\ncontract Requirement\nlet value = 7@" + target);
        Assert.False(c.Bind().IsComplete);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.Unsupported_Kd || x.Code == DiagnosticCode.AmbiguousBinding_Kd);
    }

    // SPEC 13.5.1, 15.4.2, 8.15.2 (PLAN G203 (1), DECISIONS R7-M147, R7-M211): outside a local, every target but an object form's takes
    // the operand's Origins (NamesOperand's table), so another target's omitted Origin is the operand's: rev7v (also d3-q2 B), rev7
    // (whose `{c}` names takeO's fresh region, which meets b as `Option` is covariant, 15.6.4, 15.3.6), nbb, and escn, esc3 and
    // esc4 with their v twins (a callee's `{c}` is its fresh region) are accepted, and a relation the operand's Origin breaks is
    // that relation's record (esc1, escr, esc3r: UnprovenOriginRelation_Kd at the returned conversion). A selector layer on the operand
    // alone takes b in every case of a second binder below it: twv is accepted and twi is the relation's record (dev gave
    // InternalInvariant_Kd on both). A case target whose pair binder admits one Semantics has that head (8.2.3), which no Type
    // represents yet but for owner, where `s/U` is U (13.5.5, Q-1482: ctv, mctr and n2m are accepted, cti and n2mi are the relation's
    // record). For another one (PLAN G1696, G1008: its result `s/U` would mismatch the head at a fit) its omission is the guard's located
    // Unsupported_Kd at the target until G1696 or G1008 lands: ctra and nest (V; nest's acceptance is withdrawn by B's ruling on U8's ctv fix). A static initializer's target is
    // a Given row too, so s3, s4c and sb (its static stores a Borrow, 11.8) are accepted, and an object target's omission there is the row's located
    // Unsupported_Kd, as in every other context (sobj V; sobjw writes the Origin and is accepted; G203 (1)'s object row). Per case
    // (8.15.2), a case without an operation is the case route's TypeMismatch_Kd at the conversion, and the definition proof owes no
    // MissingOriginBinding_Kd for the target's omission, which 15.4.2 completes From the operand (n2r, n2ro, n2r2, n2mr). A target that
    // keeps a pair layer of the selector's own binder below its compared U, so that AgreeingCase finds no agreeing case while every case
    // has an operation, is the located Unsupported_Kd at the target (G203 (1)'s residue, removed when AgreeingCase
    // compares the case-mapped target with the case-mapped operand). A condition on a Type argument reads the Origin taken (owned; PLAN G4095;
    // UnprovenConstraint_Kd at the argument before).
    [Theory]
    [InlineData("func takeO(c: ref/i32, o: Option<ref{c}/i32>) => ()\nfunc f(b: ref/i32, o: Option<ref{b}/i32>)\n    takeO(b, o@Option<ref/i32>)")] // rev7v
    [InlineData("func takeO(c: ref/i32, o: Option<ref{c}/i32>) => ()\nfunc f(b: ref/i32, c: ref/i32, o: Option<ref{b}/i32>)\n    takeO(c, o@Option<ref/i32>)")] // rev7
    [InlineData("func keep<T>(x: T) => ()\nfunc g<s/T>(b: ref/i32, o: Option<s{b}/i32>, m: s/T)\n    s is owner or ref\n    keep(o@Option<s/i32>)")] // nbb
    [InlineData("struct Vec2\n    public var x: i32 = 0\n    public init() => ()\nfunc keep<T>(x: T) => ()\nfunc h<s/T, t/U>(m: s/T, n: t/U, a: t/Vec2) -> i32\n    s is ref\n    t is owner or ref\n    keep(a@s/(t/Vec2))\n    return 0", "Unsupported_Kd: s/(t/Vec2)")] // nest
    [InlineData("func g<s/T>(b: ref/i32, v: s/Option<ref{b}/i32>, m: s/T) -> Option<ref{static}/i32>\n    s is owner\n    return v@Option<ref/i32>", "UnprovenOriginRelation_Kd: v@Option<ref/i32>")] // esc1
    [InlineData("group Values\n    public func ignore<T>(x: T) -> i32 => 0\n    public let n: i32 = ignore(Option<ref/i32>.None@Option<ref/i32>)", "DeclarationOrderWarning_Kd: let")] // s3
    [InlineData("group Values\n    public func ignoreO(o: Option<ref{static}/i32>) -> i32 => 0\n    public let n: i32 = ignoreO(Option<ref/i32>.None@Option<ref/i32>)", "DeclarationOrderWarning_Kd: let")] // s4c
    [InlineData("group Values\n    public let o: Option<ref/i32> = .None\n    public func readO(r: ref/Option<ref{static}/i32>) -> i32 => 0\n    public let n: i32 = readO(o@ref/Option<ref/i32>)", "DeclarationOrderWarning_Kd: let")] // sb
    [InlineData("group Values\n    public func ignore<T>(x: T) -> i32 => 0\n    public let n: i32 = ignore(Option<ref/i32>.None@rc/Option<ref/i32>)", "DeclarationOrderWarning_Kd: let", "Unsupported_Kd: ref/i32")] // sobj
    [InlineData("group Values\n    public func ignore<T>(x: T) -> i32 => 0\n    public let n: i32 = ignore(Option<ref/i32>.None@rc/Option<ref{static}/i32>)", "DeclarationOrderWarning_Kd: let")] // sobjw
    [InlineData("struct Keep<T>\n    T is Owned\n    public let item: T\n    public init(item: T) => self.item = item@move\nfunc same(k: Keep<ref{static}/i32>) => ()\nfunc f(k: Keep<ref{static}/i32>) => same(k@move@Keep<ref/i32>)")] // owned
    [InlineData("func keepC(c: ref/i32, x: Option<ref{c}/i32>) => ()\nfunc g(b: ref/i32, c: ref/i32, o: Option<ref{b}/i32>)\n    keepC(c, o@Option<ref/i32>)")] // escn
    [InlineData("func keepC(c: ref/i32, x: Option<ref{c}/i32>) => ()\nfunc g(b: ref/i32, c: ref/i32, o: Option<ref{b}/i32>)\n    keepC(b, o@Option<ref/i32>)")] // escnv
    [InlineData("func keep<T>(x: T) => ()\nfunc keepS<s/T>(c: ref/i32, x: Option<s{c}/i32>, m: s/T)\n    s is owner or ref\n    keep(c)\nfunc g<s/T>(b: ref/i32, c: ref/i32, o: Option<s{b}/i32>, m: s/T)\n    s is owner or ref\n    keepS(c, o@Option<s/i32>, m@move)")] // esc3
    [InlineData("func keep<T>(x: T) => ()\nfunc keepS<s/T>(c: ref/i32, x: Option<s{c}/i32>, m: s/T)\n    s is owner or ref\n    keep(c)\nfunc g<s/T>(b: ref/i32, c: ref/i32, o: Option<s{b}/i32>, m: s/T)\n    s is owner or ref\n    keepS(b, o@Option<s/i32>, m@move)")] // esc3v
    [InlineData("func keep<T>(x: T) => ()\nfunc takeC<s/T>(c: ref/i32, w: s/Option<ref{c}/i32>, m: s/T)\n    s is owner or ref\n    keep(c)\nfunc g<s/T>(b: ref/i32, c: ref/i32, p: Option<ref{b}/i32>, m: s/T)\n    s is owner or ref\n    takeC(c, p@s/Option<ref/i32>, m@move)")] // esc4
    [InlineData("func keep<T>(x: T) => ()\nfunc takeC<s/T>(c: ref/i32, w: s/Option<ref{c}/i32>, m: s/T)\n    s is owner or ref\n    keep(c)\nfunc g<s/T>(b: ref/i32, c: ref/i32, p: Option<ref{b}/i32>, m: s/T)\n    s is owner or ref\n    takeC(b, p@s/Option<ref/i32>, m@move)")] // esc4v
    [InlineData("func g(b: ref/i32, c: ref/i32, o: Option<ref{b}/i32>) -> Option<ref{c}/i32>\n    return o@Option<ref/i32>", "UnprovenOriginRelation_Kd: o@Option<ref/i32>")] // escr
    [InlineData("func g<s/T>(b: ref/i32, c: ref/i32, o: Option<s{b}/i32>, m: s/T) -> Option<s{c}/i32>\n    s is owner or ref\n    return o@Option<s/i32>", "UnprovenOriginRelation_Kd: o@Option<s/i32>")] // esc3r
    [InlineData("func g<s/T, t/U>(b: ref/i32, c: ref/i32, o: s/Option<(t{b}/i32, i32)>, m: s/T, n: t/U) -> Option<(t{b}/i32, i32)>\n    s is owner\n    t is owner or ref\n    return o@Option<(t/i32, i32)>")] // twv
    [InlineData("func g<s/T, t/U>(b: ref/i32, c: ref/i32, o: s/Option<(t{b}/i32, i32)>, m: s/T, n: t/U) -> Option<(t{c}/i32, i32)>\n    s is owner\n    t is owner or ref\n    return o@Option<(t/i32, i32)>", "UnprovenOriginRelation_Kd: o@Option<(t/i32, i32)>")] // twi
    [InlineData("func keep<T>(x: T) => ()\nfunc g<s/T>(c: ref/i32, x: s/Option<s{c}/i32>, m: s/T)\n    s is ref\n    keep(x@s/Option<s/i32>)", "TypeMismatch_Kd: x@s/Option<s/i32>")] // n2r
    [InlineData("func keep<T>(x: T) => ()\nfunc g<s/T>(c: ref/i32, x: s/Option<s{c}/i32>, m: s/T)\n    s is owner or ref\n    keep(x@s/Option<s/i32>)", "TypeMismatch_Kd: x@s/Option<s/i32>")] // n2ro
    [InlineData("func keep<T>(x: T) => ()\nfunc g<s/T, t/U>(c: ref/i32, x: s/Option<t{c}/i32>, m: s/T, n: t/U)\n    s is ref\n    t is owner or ref\n    keep(x@s/Option<t/i32>)", "TypeMismatch_Kd: x@s/Option<t/i32>")] // n2r2
    [InlineData("func keep<T>(x: T) => ()\nfunc g<s/T>(b: ref/i32, c: ref/i32, x: s/(Option<s{c}/i32>, ref{b}/i32), m: s/T)\n    s is owner or ref\n    keep(x@s/(Option<s/i32>, ref/i32))", "TypeMismatch_Kd: x@s/(Option<s/i32>, ref/i32)")] // n2mr
    [InlineData("func keep<T>(x: T) => ()\nfunc g<s/T>(b: ref/i32, c: ref/i32, x: s/(Option<s{c}/i32>, ref{b}/i32), m: s/T)\n    s is owner\n    keep(x@s/(Option<s/i32>, ref/i32))")] // n2m
    [InlineData("func g<s/T>(b: ref/i32, c: ref/i32, x: s/(Option<s{c}/i32>, ref{b}/i32), m: s/T) -> s/(Option<s{c}/i32>, ref{c}/i32)\n    s is owner\n    return x@s/(Option<s/i32>, ref/i32)", "UnprovenOriginRelation_Kd: x@s/(Option<s/i32>, ref/i32)")] // n2mi
    [InlineData("func g<s/T>(b: ref/i32, c: ref/i32, p: Option<ref{b}/i32>, m: s/T) -> Option<ref{b}/i32>\n    s is owner\n    return p@s/Option<ref/i32>")] // ctv
    [InlineData("func g<s/T>(b: ref/i32, c: ref/i32, p: Option<ref{b}/i32>, m: s/T) -> Option<ref{c}/i32>\n    s is owner\n    return p@s/Option<ref/i32>", "UnprovenOriginRelation_Kd: p@s/Option<ref/i32>")] // cti
    [InlineData("func g<s/T>(b: ref/i32, x: s/Option<ref{b}/i32>, m: s/T) -> Option<ref{b}/i32>\n    s is owner\n    return x@s/Option<ref/i32>")] // mctr
    [InlineData("func take(b: ref/i32, q: ref/Option<ref{b}/i32>) => ()\nfunc g<s/T>(b: ref/i32, p: Option<ref{b}/i32>, m: s/T)\n    s is ref\n    take(b, p@s/Option<ref/i32>)", "Unsupported_Kd: s/Option<ref/i32>")] // ctra
    public void AnotherTargetsOmittedOriginIsTheOperands(string declarations, params string[] records)
        => Assert.Equal(records, RawPointerSyntaxTest.Records(declarations));

    // SPEC 15.6.1, 13.5.1: a target that writes one Origin and takes another from the operand is a Type of its own, whose relations the conversion owes, a
    // layer's and a declared clause's alike: a Closure and a callee trust them in the Type of a value that they never read (RawPointerSyntaxTest has the
    // pointer's rows).
    [Theory]
    [InlineData("func keep(b: ref/string, c: ref/string, p: Option<ref{b}/ref{b}/string>) -> ref{b}/string\n    b outlives c\n    let q = p@Option<ref/ref{c}/string>\n    let f = func [q, c] () -> ref{b}/string => c\n    return f()", "UnprovenOriginRelation_Kd: Option<ref/ref{c}/string>")] // opt-i: the Closure hands out c at b by what the Type of q says
    [InlineData("func keep(b: ref/string, c: ref/string, p: Option<(i32, ref{b}/ref{b}/string)>) -> ref{b}/string\n    b outlives c\n    let q = p@Option<(i32, ref/ref{c}/string)>\n    let f = func [q, c] () -> ref{b}/string => c\n    return f()", "UnprovenOriginRelation_Kd: Option<(i32, ref/ref{c}/string)>")] // tuple-i
    [InlineData("struct View {origin a, origin z}\n    z outlives a\n    Self is Copy\n    public let one: ref{a}/string\n    public let two: ref{z}/string\n    public init(one: ref{a}/string, two: ref{z}/string)\n        self.one = one\n        self.two = two\nfunc keep(b: ref/string, c: ref/string, p: Option<View{a: b, z: b}>) -> ref{b}/string\n    b outlives c\n    let q = p@Option<View{z: c}>\n    let f = func [q, c] () -> ref{b}/string => c\n    return f()", "UnprovenOriginRelation_Kd: Option<View{z: c}>")] // clause-i: a declared clause
    [InlineData("func keep(b: ref/string, c: ref/string, p: Option<ref{b}/ref{b}/string>) -> ref{b}/string\n    c outlives b\n    b outlives c\n    let q = p@Option<ref/ref{c}/string>\n    let f = func [q, c] () -> ref{b}/string => c\n    return f()")] // opt-prem-v
    [InlineData("func keep(b: ref/string, c: ref/string, p: Option<ref{b}/ref{b}/string>) -> ref{b}/string\n    b outlives c\n    let q = p@Option<ref/ref{b}/string>\n    let f = func [q, b] () -> ref{b}/string => b\n    return f()")] // same: the operand's own Type
    [InlineData("func hold<s/T>(b: ref/string, c: ref/string, x: s/Option<ref{b}/ref{b}/string>, m: s/T)\n    s is owner\n    b outlives c\n    _ = x@Option<ref/ref{c}/string>", "UnprovenOriginRelation_Kd: Option<ref/ref{c}/string>")] // pair-i: an operand under a pair layer, its agreeing case
    [InlineData("func hold(b: ref/string, c: ref/string, p: Option<ref{b}/ref{b}/string>)\n    b outlives c\n    _ = p@Option<ref{c}/ref{c}/string>")] // both-v: the way out, both Origins written
    public void ATargetBesideTheOperandsTypeOwesItsRelations(string declarations, params string[] records)
        => Assert.Equal(records, RawPointerSyntaxTest.Records(declarations));

    // SPEC 15.4.2, 13.5.3, 8.15.2 (PLAN G203 (1), DECISIONS R7-M211): the guard records an omission no rule took only where it decides the
    // verdict, so an omission beside a plain difference keeps the general path's TypeMismatch_Kd (mml, mmo, mmx, mxp), in a local's
    // initializer and outside one.
    [Theory]
    [InlineData("func keep<T>(x: T) => ()\nfunc f(n: i32)\n    let q = n@Option<ref/i32>\n    keep(q)", "TypeMismatch_Kd: n@Option<ref/i32>")] // mml
    [InlineData("func keep<T>(x: T) => ()\nfunc f(o: Option<i32>)\n    let q = o@Option<ref/i32>\n    keep(q)", "TypeMismatch_Kd: o@Option<ref/i32>")] // mmo
    [InlineData("func keep<T>(x: T) => ()\nfunc f(o: Option<i32>)\n    keep(o@Option<ref/i32>)", "TypeMismatch_Kd: o@Option<ref/i32>")] // mmx
    [InlineData("func keep<T>(x: T) => ()\nfunc f<s/T>(b: ref/i32, t: (s{b}/i32, i32), m: s/T)\n    s is ref\n    let q = t@(ref/i32, ref/i32)\n    keep(q)", "TypeMismatch_Kd: t@(ref/i32, ref/i32)")] // mxp
    public void AnOmissionBesideAPlainDifferenceKeepsTheGeneralVerdict(string declarations, params string[] records)
        => Assert.Equal(records, RawPointerSyntaxTest.Records(declarations));

    // SPEC 15.4.2, 13.5.3 (PLAN G203 (1); RC-F76 1; S1-h44: a raw layer states no Origin but the owning mark): an omission in a raw
    // layer's pointee takes the operand's Origin, beside no Origin of the layer's own, in a local's initializer (rawl2), outside one
    // (rawx2) and beside a pair layer (mxr2). Labels from SPEC before the run: each V.
    [Theory]
    [InlineData("func keep<T>(x: T) => ()\nfunc f(b: ref/i32, p: Option<raw/ref{b}/i32>)\n    let q = p@Option<raw/(ref/i32)>\n    keep(q)")] // rawl2
    [InlineData("func keep<T>(x: T) => ()\nfunc f(b: ref/i32, p: Option<raw/ref{b}/i32>)\n    keep(p@Option<raw/(ref/i32)>)")] // rawx2
    [InlineData("func keep<T>(x: T) => ()\nfunc f<s/T>(b: ref/i32, t: (s{b}/i32, raw/ref{b}/i32), m: s/T)\n    s is ref\n    let q = t@(s/i32, raw/(ref/i32))\n    keep(q)")] // mxr2
    public void AnOmissionInARawLayersPointeeTakesTheOperandsOrigin(string declarations, params string[] records)
        => Assert.Equal(records, RawPointerSyntaxTest.Records(declarations));

    // SPEC 15.4.2, 8.15 (PLAN G203 (1), DECISIONS R7-M211): a conversion target's omissions taken from the operand (TakeOmissions) are
    // built on Binding's nested scratch, and the guard reads the case enumeration (Binding.Cases) once in it, so a warm rebind allocates
    // nothing: a typed borrow whose V takes its omission (here before its mismatch), and a conversion with two pair binders in scope on
    // the general arm (npr's form, every case read) and on the selecting arm (n2's form).
    [Theory]
    [Trait("Purpose", "Allocation")]
    [InlineData("func keep<T>(x: T) => ()\nfunc g(b: ref/i32, q: ref/ref{b}/i32)\n    keep(q@ref/(ref/i32))", "TypeMismatch_Kd")] // tb
    [InlineData("func keep<T>(x: T) => ()\nfunc g<s/T, t/U>(b: ref/i32, o: Option<s{b}/i32>, m: s/T, n: t/U)\n    s is ref\n    t is owner or ref or uniq or raw\n    keep(o@Option<ref/i32>)", "Unsupported_Kd")] // npr, 4 cases
    [InlineData("func keep<T>(x: T) => ()\nfunc g<s/T, t/U>(c: ref/i32, x: s/Option<s{c}/i32>, m: s/T, n: t/U)\n    s is owner\n    t is owner or ref\n    keep(x@s/Option<s/i32>)")] // n2, 2 cases
    public void AWarmConversionTakesItsTargetsOmissionsWithoutAllocation(string declarations, params string[] records)
    {
        var c = MinimalEmissionTest.Analyze(declarations + "\npublic func main() => ()\n");
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
        Assert.Equal(records, c.Binding.Issues.Select(static x => x.Code.ToString()));
    }

    // SPEC 13.5.3 (PLAN G1261): a Type target's adaptation that no route above takes is its table's row at BindConversion's tail, by the
    // operand's and the target's outer Semantics; the rows are artifacts/units/g1261/twins, labelled from SPEC before the run. Identity
    // Acquisition of an owning operand's own Type: a Temporary Value, a Copy Place and the value read of a reference to a read Type (13.5.2)
    // are accepted, a Non-Copy Place is TransferRequired_Kd. No defined operation reaches an owned target from another owned Core (Shape for
    // a Core primitive on one side only), an object handle or a safe reference: TypeMismatch_Kd. Every other pair is the located
    // Unsupported_Kd: objref or objuniq to owner (13.6.2), r@T with T identical with ref/U (13.5.6) and an owned local to a Type-named ref/U
    // are Language errors recorded as Unsupported (a PLAN open issue), and v@follow@T and t@T with T identical with objref/U (13.5.6) are
    // valid forms without a verified path.
    [Theory]
    [InlineData(Res + "func make() -> Res => Res.init(1)\nfunc probe() -> ()\n    let r = make()@Res")] // idTemp
    [InlineData("func probe() -> ()\n    let b: bool = true\n    let c = b@bool")] // idCopyPlace
    [InlineData("func probe() -> ()\n    var b: bool = true\n    let rb = b@ref\n    let c = rb@bool")] // idValueRead
    [InlineData(Res + "func make() -> Res => Res.init(1)\nfunc probe() -> ()\n    let r = make()\n    let s = r@Res", "TransferRequired_Kd: r")] // idNonCopyPlace
    [InlineData(Res + "func probe() -> ()\n    let n: i32 = 1\n    let x = n@Res", "TypeMismatch_Kd: n@Res")] // mmShape
    [InlineData(Res + "struct Other\n    public var n: i32\n    public init(n: i32)\n        self.n = n\nfunc make() -> Res => Res.init(1)\nfunc probe() -> ()\n    let o = make()@Other", "TypeMismatch_Kd: make()@Other")] // mmOwned
    [InlineData(Res + "func make() -> Res => Res.init(1)\nfunc probe() -> ()\n    let x = make()@obj@Res", "TypeMismatch_Kd: make()@obj@Res")] // mmHandle
    [InlineData(Res + "func make() -> Res => Res.init(1)\nfunc probe() -> ()\n    let p = make()\n    let rp = p@ref\n    let x = rp@Res", "TypeMismatch_Kd: rp@Res")] // mmSafeRef
    [InlineData(Res + "func make() -> Res => Res.init(1)\nfunc probe() -> ()\n    let o = make()@obj\n    let v = o@objref\n    let x = v@Res", "Unsupported_Kd: v@Res")] // unObjrefOwned, I
    [InlineData(Res + "func make() -> Res => Res.init(1)\nfunc probe() -> ()\n    var o = make()@obj\n    let v = o@objuniq\n    let x = v@Res", "Unsupported_Kd: v@Res")] // unObjuniqOwned, I
    [InlineData("func pick<T>(v: ref{origin a}/i32, t: T) -> ()\n    T is ref{a}/i32\n    let x = t@T", "Unsupported_Kd: t@T")] // unRefTarget, I
    [InlineData("func pick<T>(v: ref{origin a}/i32, t: T) -> ()\n    T is ref{a}/i32\n    var n: i32 = 1\n    let x = n@T", "Unsupported_Kd: n@T")] // unRefTargetPlace, I
    [InlineData("func pick<T>(v: ref{origin a}/i32, t: T) -> T\n    T is ref{a}/i32\n    return v@follow@T", "Unsupported_Kd: v@follow@T")] // unRefTargetFollow, V
    [InlineData(Res + "func pick<T>(v: objref{origin a}/Res, t: T) -> ()\n    T is objref{a}/Res\n    let x = t@T", "Unsupported_Kd: t@T")] // unObjrefTarget, V
    public void ATypeTargetsAdaptationIsItsTablesRow(string declarations, params string[] records)
        => Assert.Equal(records, RawPointerSyntaxTest.Records(declarations));

    // SPEC 13.5.3, 7.7.4 (PLAN G4019): a Function Item or a Closure is erased at a fixed expected Type alone, never by a written target, whose
    // mismatch asks no erasure's outcome: none beside it, nor the one of another use of the same two Types (the last row).
    [Theory]
    [InlineData("func inc(k: i32) -> i32 => k + 1\nfunc make() -> ((i32) -> i32) => inc\nfunc probe() -> ()\n    let f = make()@((i32) -> i32)\n    let g = f@move@((i32) -> i32)\n    let h: (i32) -> i32 = func [] (k: i32) => k")]
    [InlineData("func inc(k: i32) -> i32 => k + 1\nfunc probe() -> ()\n    let f = inc@((i32) -> i32)", "TypeMismatch_Kd: inc@((i32) -> i32)")]
    [InlineData("func inc(k: i32) -> i32 => k + 1\nfunc probe() -> ()\n    let f: (i32) -> i32 = inc@((i32) -> i32)", "TypeMismatch_Kd: inc@((i32) -> i32)")]
    [InlineData("func inc(k: i32) -> i32 => k + 1\nfunc probe() -> ()\n    let f = inc@owner/((i32) -> i32)", "TypeMismatch_Kd: inc@owner/((i32) -> i32)")]
    [InlineData("func inc(k: i32) -> i32 => k + 1\nfunc probe() -> ()\n    let f = inc@ref/((i32) -> i32)", "TypeMismatch_Kd: inc@ref/((i32) -> i32)")]
    [InlineData("func inc(k: i32) -> i32 => k + 1\nfunc probe() -> ()\n    let g: (i32) -> i32 = inc\n    let f = inc@((i32) -> i32)", "TypeMismatch_Kd: inc@((i32) -> i32)")]
    [InlineData("func probe() -> ()\n    let g = func [] (k: i32) => k\n    let f = g@move@((i32) -> i32)", "TypeMismatch_Kd: g@move@((i32) -> i32)")]
    [InlineData("func probe() -> ()\n    var g = func [] (k: i32) => k\n    let f = g@uniq/((i32) -> i32)", "TypeMismatch_Kd: g@uniq/((i32) -> i32)")]
    [InlineData("func probe(c: bool) -> ()\n    let n = 3\n    let g = func [n@ref] (k: i32) => k + n\n    if c\n        let a: (i32) -> i32 = g@move\n    else\n        let b = g@move@((i32) -> i32)", "UnsatisfiedConstraint_Kd: g@move", "TypeMismatch_Kd: g@move@((i32) -> i32)")]
    public void AWrittenTargetErasesNoFunction(string declarations, params string[] records)
        => Assert.Equal(records, RawPointerSyntaxTest.Records(declarations));

    // SPEC 13.5.1: a target name with Origin braces is a Type name, no Semantics shorthand: a pair binder of that name is none, and a Type of the
    // binder's name is not ambiguous. The braces' own failure stays its record.
    [Theory]
    [InlineData("func f<s/T>(a: ref/i32, x: s/T) -> i32\n    s is owner or ref\n    let w = x@move@s{a}\n    return 0", "UnresolvedBinding_Kd: s{a}")]
    [InlineData("func f<s/T>(a: ref/i32, x: s/T) -> i32\n    s is owner or ref\n    let w = x@move@s{nosuch}\n    return 0", "UnresolvedBinding_Kd: s{nosuch}", "MissingOriginBinding_Kd: nosuch")]
    [InlineData("func f<s/T>(a: ref/i32, x: s/T) -> i32\n    s is owner or ref\n    let w = x@move@s\n    return 0")]
    [InlineData("struct s {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f<s/T>(a: ref/i32, x: ::s{a}, y: s/T) -> ::s{a}\n    return x@move@s{a}")]
    [InlineData("struct s {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc f<s/T>(a: ref/i32, x: ::s{a}, y: s/T) -> ::s{static}\n    return x@move@s{a}", "UnprovenOriginRelation_Kd: x@move@s{a}")]
    public void ANameWithBracesIsNoBareTarget(string declarations, params string[] records)
        => Assert.Equal(records, RawPointerSyntaxTest.Records(declarations));

    // SPEC 13.5.1, 8.5.4: a family's name in a target carries the family's arguments, and the operand fits the Type applied to them. A target whose
    // Type is a borrow that no word of it writes is a limit, as `x@T` is.
    [Theory]
    [InlineData("(a: ref/i32, x: Cur{a}) -> Cur{a} => x@move@S.(L).V{a}")]
    [InlineData("(a: ref/i32, x: Cur{a}) -> Cur{static} => x@move@S.(L).V{static}", "UnprovenOriginRelation_Kd: x@move")]
    [InlineData("(a: ref/i32, o: Option<Cur{a}>) -> Option<Cur{a}> => o@move@S.(L).V{a}?")]
    [InlineData("(a: ref/i32, o: Option<Cur{a}>) -> Option<Cur{static}> => o@move@Option<S.(L).V{static}>", "UnprovenOriginRelation_Kd: o@move")]
    [InlineData("(a: ref/i32, x: Cur{a}) -> i32\n    let w = x@ref/S.(L).V{static}\n    return 0", "TypeMismatch_Kd: x@ref/S.(L).V{static}")]
    [InlineData("(a: ref/i32) -> ref{a}/i32 => a@follow@S.(L).B{a}", "Unsupported_Kd: a@follow@S.(L).B{a}")]
    [InlineData("(a: ref/i32, x: Cur{a}) -> i32\n    let w = x@move@S.(L).V{a, a}\n    return 0", "InvalidOriginBinding_Kd: S.(L).V{a, a}")]
    [InlineData("(a: ref/i32, x: Cur{a}) -> i32\n    let w = x@move@S.(L).V{nosuch}\n    return 0", "MissingOriginBinding_Kd: nosuch")]
    public void AFamilyInATargetAppliesItsBraces(string function, params string[] records)
        => Assert.Equal(records, RawPointerSyntaxTest.Records("struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n" +
            "contract L\n    associate V{origin s}\n    associate B{origin s}\nstruct S\n    Self is L\n    associate L.V{origin s} is Cur{s}\n    associate L.B{origin s} is ref{s}/i32\nfunc f" + function));

    private static string Describe(Compilation c) => string.Join("; ", c.Binding.Issues);
}
