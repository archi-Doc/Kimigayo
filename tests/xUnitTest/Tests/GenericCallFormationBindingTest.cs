// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class GenericCallFormationBindingTest
{
    private const string SelfCallContainers = "struct P<A, B>\n    public var n: i32 = 0\nstruct G<T>\n    public var n: i32 = 0\n";

    private const string AssociatedOverloads = "contract Source\n    associate Item\n    func item(self: ref/Self) -> Item\n\nstruct C\n    Self is Source\n    associate Source.Item is i32\n    public func item(self: ref/Self) -> i32 => 1\n\nstruct W<T>\n    T is Source\n";

    // PLAN G464, E3e ruling 13 (SPEC 23.1.2, 15.3.4, 8.3): a use whose own syntax holds a written Type with a failed occurrence inside a
    // Function Type rests on it, as an explicit argument's call does (below): a reference's explicit Type argument (t5), a constructor's
    // (t6), a Case's (t6e) and a payload-less Case's (t10) Type-application qualifier, a member call's explicit Type argument (t7). Each
    // records only the written `Box<string>`'s UnsatisfiedConstraint_Kd (DECISIONS Q13, rule W: dev's restating UnsatisfiedConstraint_Kd
    // or NoApplicableOverload_Kd at the use goes) and publishes no decision of its own. Its readers rest too (ruling 18 P1): a value call
    // of a resting call (d1), of a resting group around it (d1p: no InternalInvariant_Kd, ruling 22 (2)) and a call whose argument is a
    // reference awaiting it (f6) record no NoApplicableOverload_Kd.
    [Theory]
    [InlineData("func inc(x: i32) -> i32 => x\nfunc make<U>() -> (i32) -> i32 => inc\nfunc host() -> i32\n    return make<() -> Box<string>>()(1)\n", "make<() -> Box<string>>()")] // d1
    [InlineData("func inc(x: i32) -> i32 => x\nfunc make<U>() -> (i32) -> i32 => inc\nfunc host() -> i32\n    return (make<() -> Box<string>>())(1)\n", "make<() -> Box<string>>()")] // d1p
    [InlineData("func ku2<U>(x: i32) -> i32 => x\nfunc apply(f: (i32) -> i32, x: i32) -> i32 => f(x)\nfunc host() -> i32\n    return apply(ku2<() -> Box<string>>, 1)\n", "ku2<() -> Box<string>>")] // f6
    [InlineData("func ku<U>(f: U) -> i32 => 0\nfunc host() -> i32\n    let g = ku<() -> Box<string>>\n    return 0\n", "ku<() -> Box<string>>")] // t5
    [InlineData("struct Holder<U>\n    public let u: i32\n    public init(u: i32) => self.u = u\nfunc host() -> i32\n    let h = Holder<() -> Box<string>>.init(u: 1)\n    return 0\n", "Holder<() -> Box<string>>.init(u: 1)")] // t6
    [InlineData("enum E<U>\n    C(i32)\n    N\nfunc host() -> i32\n    let e = E<() -> Box<string>>.C(1)\n    return 0\n", "E<() -> Box<string>>.C(1)")] // t6e
    [InlineData("enum E<U>\n    C(i32)\n    N\nfunc host() -> i32\n    let e = E<() -> Box<string>>.N\n    return 0\n", "E<() -> Box<string>>.N")] // t10
    [InlineData("struct S\n    public init() => ()\n    public func take<V>(self: ref/Self) => ()\nfunc host(s: ref/S) -> i32\n    s.take<() -> Box<string>>()\n    return 0\n", "s.take<() -> Box<string>>()")] // t7
    public void AFailedOccurrenceInAUsesWrittenTypeRestsTheUse(string program, string use)
    {
        var source = "struct Box<T>\n    T is i32\n" + program;
        Assert.Equal("1*UnsatisfiedConstraint_Kd", DiagnosticCorpus.RecordProfile(source));
        var c = MinimalEmissionTest.Analyze(source);
        var node = KotoTree.Walk(c.Kotonoha.RootKoto).First(x => x is InvocationKoto or GenericsKoto or MemberAccessKoto && x.Span.Length == use.Length && source.Substring(x.Span.Start, x.Span.Length) == use);
        Assert.NotEqual(BindingState.Resolved, node.StateOf());
    }

    // PLAN G144 F1 (SPEC 23.1.2, 9.6, 18.1): a decision's one read inside its own unheld frame is a read of that frame, so the frame's
    // end keeps it. The Case call's frame reads its callee (resting on the written list) before the call rests on the written
    // `Kimi.Option<i32, i64>`, so both are its causes; dev's frame end kept the callee alone (f1-o). The argument `missing` reads
    // neither, so its record stays beside the written Type's (f1-o2).
    [Theory]
    [InlineData("Kimi.Option<i32, i64>.Some(1)", "InvalidTypeFormation_Kd Kimi.Option<i32, i64>")] // f1-o
    [InlineData("Kimi.Option<i32, i64>.Some(missing)", "InvalidTypeFormation_Kd Kimi.Option<i32, i64>|UnresolvedBinding_Kd missing")] // f1-o2
    public void ADecisionsReadInItsOwnFrameIsAReadOfTheFrame(string use, string records)
    {
        var c = CompilationTestHelper.Parse("func f()\n    let e = " + use + "\n");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(records, string.Join('|', c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}").Order(StringComparer.Ordinal)));
        var nodes = KotoTree.Walk(c.Kotonoha.RootKoto).ToArray();
        var written = nodes.OfType<GenericsKoto>().Single(x => x.ToString() == "Kimi.Option<i32, i64>");
        var call = nodes.OfType<InvocationKoto>().Single(x => x.ToString() == use);
        Assert.Contains(c.Binding.FailureCauses(call)!, x => x.Subject.Id > 0 && x.Subject == SourceRef.Written(written));
    }

    // PLAN's open issue on a decision's inline-bound callee or reference path (E3e ruling 23; SPEC 23.1.2, 8.3): a static member's call
    // (r2l) or reference (r2r) whose failed Type-application qualifier sits under its explicit-Type-argument name, a member access its
    // binder binds inline, is read by no decision, so the use keeps its Type and its reader records a dependent TypeMismatch_Kd beside
    // the written `Box<string>`'s record: today's records, pinned until the issue closes (then the reader rests: the record alone).
    // Controls: without explicit Type arguments the call rests (r2bl); with a valid qualifier only the reader's mismatch (r2vl, r2rv).
    [Theory]
    [InlineData("Holder<() -> Box<string>>.make<i32>(v: 1)", "TypeMismatch_Kd x|UnsatisfiedConstraint_Kd Box<string>")] // r2l
    [InlineData("Holder<() -> Box<string>>.make<i32>", "TypeMismatch_Kd x|UnsatisfiedConstraint_Kd Box<string>")] // r2r
    [InlineData("Holder<() -> Box<string>>.make(v: 1)", "UnsatisfiedConstraint_Kd Box<string>")] // r2bl
    [InlineData("Holder<() -> Box<i32>>.make<i32>(v: 1)", "TypeMismatch_Kd x")] // r2vl
    [InlineData("Holder<() -> Box<i32>>.make<i32>", "TypeMismatch_Kd x")] // r2rv
    public void AnInlineBoundQualifierUnderAnExplicitArgumentNameKeepsTheUsesType(string use, string records)
    {
        var source = "struct Box<T>\n    T is i32\nstruct Holder<U>\n    public let u: i32\n    public init(u: i32) => self.u = u\n" +
            "    public func make<V>(v: V) -> i32 => 0\nfunc host() -> i32\n    let x = " + use + "\n    let y: bool = x\n    return 0\npublic func main() => ()\n";
        Assert.Equal(records, string.Join('|', DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Span is { } span ? $"{x.Code} {source.Substring(span.Start, span.Length)}" : x.Code).Order(StringComparer.Ordinal)));
    }

    // PLAN G464, E3e ruling 15 (a) (SPEC 23.1.2, 15.2.3; R7-C2e2 e2-5a): a use rests only on the written Type syntax under its own
    // syntax; a declaration's written Type keeps the states its occurrences' judgments give it. `needOwned(r)` proves R<i32> Owned by
    // reading R's stored Type, whose `S<R<Wrap<T>>>` is unproven under an Array layer, so the use keeps its own UnprovenConstraint_Kd
    // beside the Field's and the written occurrence's (rf3; ComponentSummaryTest counts the family's records).
    [Fact]
    public void AUseReadingADeclarationsWrittenTypeKeepsItsRecord()
    {
        var source = "struct S<U>\n    U is Owned\n    public var u: U\nstruct Wrap<A>\n    public var a: A\nstruct R<T>\n    let next: Array<S<R<Wrap<T>>>>\n" +
            "func needOwned<V>(v: ref/V)\n    V is Owned\n    ()\nfunc use1(r: ref/R<i32>) -> ()\n    needOwned(r)\npublic func main() => ()\n";
        Assert.Equal(
            ["UnprovenConstraint_Kd let next: Array<S<R<Wrap<T>>>>", "UnprovenConstraint_Kd S<R<Wrap<T>>>", "UnprovenConstraint_Kd needOwned(r)"],
            DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Span is { } span ? $"{x.Code} {source.Substring(span.Start, span.Length)}" : x.Code));
    }

    // PLAN G464, E3e rulings 15 (b) and 18 (SPEC 23.1.2): a conversion's target is written Type syntax under its own syntax, so a
    // conversion whose target has failed, for any cause, when the conversion is decided rests on it: here each `objref/Missing` is
    // UnresolvedBinding_Kd at its own binding (SPEC 9.2), the conversion writes nothing and the Loans over it record nothing.
    // A target failing by a later check keeps dev's records (MirBorrowsTest's uSliceBad3; ruling 18, PLAN's open issue).
    [Fact]
    public void AFailedConversionTargetRestsTheConversion()
    {
        var source = "open struct Base\n    public let value: i32 = 9\nstruct Derived: Base\n    public init() => ()\nfunc own(x: objref/Base) -> () => ()\n" +
            "func probe<s/T>(flag: bool, a: s/Derived, b: s/Derived) -> ()\n    s is obj\n    own(if flag => a@move@objref/Missing else => b@move@objref/Missing)\n";
        Assert.Equal("2*UnresolvedBinding_Kd", DiagnosticCorpus.RecordProfile(source));
    }

    // SPEC 3.6, 13.5.3, 13.5.6, 13.6.1 (PLAN G464's program; R7-P9 U3a, DECISIONS R7-M147): `a@move` is a Temporary Value and
    // `@objref/Base` a shared object Borrow of its materialization, which ends with its selection source, so the borrow cannot leave
    // the source: A5's two ComparisonLoanConflict_Kd. The target's outer Origin is the Borrow's new Loan (13.5.1), so the conversion
    // binds it (SuppressOuter) and the result survey takes no Type from it (Binding.IndependentTargetType). Borrowing the Places
    // themselves is valid (14.9.2 step 3).
    [Theory]
    [InlineData("a@move@objref/Base else => b@move@objref/Base", "2*ComparisonLoanConflict_Kd")]
    [InlineData("a@objref/Base else => b@objref/Base", "clean")]
    public void ABorrowOfASelectionSourcesTemporaryCannotLeaveTheSource(string branches, string records)
    {
        var source = "open struct Base\n    public let value: i32 = 9\nstruct Derived: Base\n    public init() => ()\nfunc own(x: objref/Base) -> () => ()\n" +
            $"func probe<s/T>(flag: bool, a: s/Derived, b: s/Derived) -> ()\n    s is obj\n    own(if flag => {branches})\n";
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));
    }

    // PLAN G464, O-8 (a) (SPEC 23.1.2, 15.3.4, 8.3): an explicit Type argument whose written occurrence inside a Function Type failed
    // rests the call (no plan, InvalidExplicitArgumentCannotPublishCall) and the call records nothing of its own (DECISIONS Q13, rule W:
    // dev's NoApplicableOverload_Kd at the call, from the call's own formation of the nested result, goes), inside an Option too (o8c2).
    [Theory]
    [InlineData("struct Box<T>\n    T is i32\ngroup Consumer\n    func take<T>() => ()\n    func call() => take<() -> Box<string>>()\n", "1*UnsatisfiedConstraint_Kd")] // o8c
    [InlineData("struct Box<T>\n    T is i32\ngroup Consumer\n    func take<T>() => ()\n    func call() => take<Option<() -> Box<string>>>()\n", "1*UnsatisfiedConstraint_Kd")] // o8c2
    [InlineData("struct Box<T>\n    T is i32\ngroup Consumer\n    func take<T>() => ()\n    func call() => take<() -> Box<i32>>()\n", "clean")] // o8v
    public void AFailedOccurrenceInAnExplicitArgumentRestsTheCall(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    [Theory]
    [InlineData("Box<string>")]
    [InlineData("(i32, Box<string>)")]
    [InlineData("[2 of Box<string>]")]
    [InlineData("raw/Box<string>")]
    [InlineData("() -> Box<string>")]
    public void InvalidExplicitArgumentCannotPublishCall(string argument)
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\ngroup Consumer\n    func take<T>() => ()\n    func call() => take<" + argument + ">()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.UnsatisfiedConstraint_Kd);
        Assert.Null(Call(c).CallOf());
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Call(c).CallOf());
        var restored = CompilationTestHelper.Reload(c);
        Assert.False(restored.Bind().IsComplete);
        Assert.Null(Call(restored).CallOf());
    }

    [Fact]
    public void InvalidInferredArgumentCannotPublishCall()
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\ngroup Consumer\n    func take<T>(value: T) => ()\n    func call(value: Box<string>) => take(value)");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Null(Call(c).CallOf());
    }

    [Theory]
    [InlineData("Box<i32>")]
    [InlineData("(i32, Box<i32>)")]
    [InlineData("[2 of Box<i32>]")]
    [InlineData("raw/Box<i32>")]
    [InlineData("() -> Box<i32>")]
    public void ValidExplicitArgumentsRemainApplicable(string argument)
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\ngroup Consumer\n    func take<T>() => ()\n    func call() => take<" + argument + ">()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.NotNull(Call(c).CallOf());
        var restored = CompilationTestHelper.Reload(c);
        Assert.True(restored.Bind().IsComplete);
        Assert.NotNull(Call(restored).CallOf());
    }

    [Theory]
    [InlineData("take<Box<U>>(value@move)")]
    [InlineData("take(value@move)")]
    public void DependentArgumentsUseCallerEvidence(string expression)
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is Copy\ngroup Consumer\n    func take<T>(value: T) => ()\n    func call<U>(value: Box<U>)\n        U is Copy\n        " + expression);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    // SPEC 9.7.1, 10.8 (selfcall F1): a method's call slots are its own, then its container's, the container's fixed by the receiver
    // before any evidence: in a call of put3 or put4 from its own body through `gu: ref/G<U>`, T is the caller's U and only the own U
    // is inferred, so a parameter naming both (`p: ref/P<T, U>`) is matched under T's binding (c1-meth, c1-pair, c1-pair-sel-a/-b, c1-wait-a/-b, m_cross_ok).
    [Theory]
    [InlineData("    public func put3<U>(self: ref/Self, t: ref/G<T>, u: ref/U, gu: ref/G<U>, gi: ref/G<i32>, n: ref/i32)\n        gu.put3(gu, n, gi, gi, n)\n")] // c1-meth
    [InlineData("    public func put4<U>(self: ref/Self, p: ref/P<T, U>, gu: ref/G<U>, pu: ref/P<U, i32>, pii: ref/P<i32, i32>, gi: ref/G<i32>)\n        gu.put4(pu, gi, pii, pii, gi)\n")] // c1-pair
    [InlineData("    public func put4<U>(self: ref/Self, p: ref/P<T, U>, gu: ref/G<U>, pu: ref/P<U, i32>, pii: ref/P<i32, i32>, gi: ref/G<i32>)\n        gu.put4(pu, gi, pii, pii, gi)\n    public func put4<U>(self: ref/Self, p: ref/P<U, T>, gu: ref/G<U>, pu: ref/P<U, i32>, pii: ref/P<i32, i32>, gi: ref/G<i32>) => ()\n")] // c1-pair-sel-a
    [InlineData("    public func put4<U>(self: ref/Self, p: ref/P<T, U>, gu: ref/G<U>, pu: ref/P<U, i32>, pii: ref/P<i32, i32>, gi: ref/G<i32>)\n        let ready = true\n        gu.put4(if ready => pu else => pu, gi, pii, pii, gi)\n")] // c1-pair-sel-b
    [InlineData("    public func put3<U>(self: ref/Self, t: ref/G<T>, u: ref/U, v: U, gu: ref/G<U>, gi: ref/G<i32>, n: ref/i32)\n        gu.put3(gu, n, 1, gi, gi, n)\n")] // c1-wait-a
    [InlineData("    public func get3<U>(self: ref/Self, t: ref/G<T>) -> Option<U>\n        let gu = G<U>.init()\n        let r: Option<i32> = gu.get3(gu)\n        return .None\n")] // c1-wait-b
    [InlineData("    public func m<U>(self: ref/Self, u: U, t: T)\n        let b: G<U> = G<U>.init()\n        b.m<i32>(1, u@move)\n")] // m_cross_ok
    public void AMethodCallsContainerSlotsAreFixedByItsReceiver(string method)
    {
        var c = MinimalEmissionTest.Analyze(SelfCallContainers + method);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    // SPEC 8.2.3, 10.8 (selfcall F1): the receiver `gu` fixes T to the caller's U, which `gi: ref/G<i32>` does not meet at `t: ref/G<T>`
    // (c1-methw), nor `gu` at `gi` (c1-methx): the one candidate is inapplicable. Where every argument fits, `u: ref/U` meets put3's
    // own U part by part and binds U' := U (c1-methu, V; UnboundTypeArgument_Kd before BU-294 (b), a Q13 acceptance move).
    [Theory]
    [InlineData("gu.put3(gi, n, gi, gi, n)", "1*NoApplicableOverload_Kd")] // c1-methw
    [InlineData("gu.put3(gu, n, gu, gi, n)", "1*NoApplicableOverload_Kd")] // c1-methx
    [InlineData("gu.put3(gu, u, gu, gi, n)", "clean")] // c1-methu
    public void AMethodCallsMismatchUnderItsReceiversBinding(string use, string profile)
        => Assert.Equal(profile, DiagnosticCorpus.RecordProfile(SelfCallContainers + "    public func put3<U>(self: ref/Self, t: ref/G<T>, u: ref/U, gu: ref/G<U>, gi: ref/G<i32>, n: ref/i32)\n        " + use + "\n"));

    // SPEC 7.4.1-7.4.4, 10.1 (selfcall F1, c1-assoc-ovr and c1-assoc-ovr1): under `W<C>` the overloads `x: ref/T.(Source).Item` and
    // `x: ref/bool` differ in shape, and each call has one applicable candidate: the receiver fixes T before the parameter is read.
    [Fact]
    public void AContainerSlotsProjectionSelectsUnderTheReceiversBinding()
    {
        var c = MinimalEmissionTest.Analyze(AssociatedOverloads + "    public func take(self: ref/Self, x: ref/T.(Source).Item) -> i32 => 1\n    public func take(self: ref/Self, x: ref/bool) -> i32 => 2\nfunc pick(w: ref/W<C>) -> i32\n    let b = true\n    let i: i32 = 1\n    return w.take(b) + w.take(i)\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 8.5.1, 10.1 step 4 (selfcall F1, S7: c1-assoc, c1-assocx): under `W<C>` the parameter `x: T.(Source).Item` is C's i32 for a
    // typed and a literal argument; `true` is no i32, so the one candidate is inapplicable.
    [Theory]
    [InlineData("let i: i32 = 1\n    return w.take(i) + w.take(1)", "clean")] // c1-assoc
    [InlineData("return w.take(true)", "1*NoApplicableOverload_Kd")] // c1-assocx
    public void AContainerSlotsProjectionIsReadUnderTheReceiversBinding(string body, string profile)
        => Assert.Equal(profile, DiagnosticCorpus.RecordProfile(AssociatedOverloads + "    public func take(self: ref/Self, x: T.(Source).Item) -> i32 => 1\nfunc pick(w: ref/W<C>) -> i32\n    " + body + "\n"));

    // SPEC 7.4.4 step 3 (selfcall F1, c1-assoc-ovl and c1-assoc-ovl1; SF-14 item 3): `x: T.(Source).Item` and `x: bool` have one shape,
    // so the second declaration's parameter is the one record, and neither call records one of its own (dev's set, unmoved).
    [Theory]
    [InlineData("w.take(true)")]
    [InlineData("w.take(1)")]
    public void ByValueOverloadsOverAContainerSlotsProjectionShareOneShape(string use)
        => Assert.Equal("1*ParameterShapeMismatch_Kd", DiagnosticCorpus.RecordProfile(AssociatedOverloads + "    public func take(self: ref/Self, x: T.(Source).Item) -> i32 => 1\n    public func take(self: ref/Self, x: bool) -> i32 => 2\nfunc pick(w: ref/W<C>) -> i32\n    return " + use + "\n"));

    [Fact]
    public void InvalidDeclarationContextCannotSupplyArgument()
    {
        var c = MinimalEmissionTest.Analyze("#Unknown\ngroup Invalid\n    public struct S\ngroup Consumer\n    func take<T>() => ()\n    func call() => take<Invalid.S>()");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Null(Call(c).CallOf());
    }

    [Fact]
    public void ChangingArgumentRevokesAndRestoresSameCallPlan()
    {
        const string source = "struct Box<T>\n    T is i32\ngroup Consumer\n    func take<T>() => ()\n    func call() => take<Box<i32>>()";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete);
        var call = Call(c);
        var plan = call.CallOf();
        Assert.NotNull(plan);
        var generic = Assert.IsType<GenericsKoto>(call.Method);
        var original = Assert.Single(generic.TypeArguments);
        var donor = MinimalEmissionTest.Analyze(source.Replace("Box<i32>", "Box<string>", StringComparison.Ordinal));
        var replacement = Assert.Single(Assert.IsType<GenericsKoto>(Call(donor).Method).TypeArguments);
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(generic, original, replacement));
        Assert.False(c.Bind().IsComplete);
        Assert.Null(call.CallOf());
        Assert.True(KotoHelper.Replace(generic, replacement, original));
        Assert.True(c.Bind().IsComplete);
        Assert.Same(plan, call.CallOf());
    }

    // SPEC 10.8, 8.2.3, 8.1.3 (PLAN G1516): in a self-call the caller's Types are the callee's patterns' own instances, yet each slot a
    // pattern names meets the caller's Type of the same symbol, part by part: T' := T at a reference (p1), inside an application (p2),
    // at a value moved in (p0m, accepted before too), a length slot's N' := N (p5v), two arguments agreeing (t10-ok) and an
    // Origin-carrying Type whose source is the call's own (t4-view; t4-orig, its guard, has no Type slot). p1, p2, p5v, t10-ok and
    // t4-view, all V, were UnboundTypeArgument_Kd before (Q13 named class 1 acceptance moves). The I twins conflict at a slot (10.8):
    // T' := T against `ref/i32` or `i32` (p1x, p2x, p0mx), N' := N against 2 (p5vx), T' := Option<T> against T' := T (t10-conf).
    // PLAN G1569 (BU-294 (b), V, UnboundTypeArgument_Kd before, Q13 acceptance moves): a length slot under `ref/` (p5, recl's `h`: N' := N
    // through MentionsLength), a method's own slot inside a generic container called through `Box<T>` (rec-9) and through `self`
    // (t1-meth), the expected result's path (rece: T' := T from `Option<T>`, no argument naming T) and polymorphic recursion's growing
    // argument (h3, PLAN G711 (H3), SPEC 8.15.3: T' := ref/T from `rx: ref/(ref/T)` against `ref/T`). Guards, unchanged: `Box<T>`
    // fixes the container slot to the enclosing T, which `x: ref/T` meets (recc), and `Box<i64>` or an explicit `f<i64>` makes the
    // parameter `ref/i64`, which the caller's `ref/T` does not fit (recx, recxo, SPEC 9.7.1, 8.2.3).
    [Theory]
    [InlineData("p5", "func f<length N>(x: ref/[N of i32]) -> i32\n    return f(x)\n", "")]
    [InlineData("rec-9", "struct Box<T>\n    public var k: i32 = 0\n    public func g<U>(x: ref/U) -> i32\n        return Box<T>.g(x)\n", "")]
    [InlineData("t1-meth", "struct Box<T>\n    public var k: i32 = 0\n    public func n<U>(self: ref/Self, u: ref/U) -> i32\n        return self.n(u)\n", "")]
    [InlineData("rece", "func f<T>(n: ref/i32) -> Option<T>\n    let r: Option<T> = f(n)\n    return .None\n", "")]
    [InlineData("h3", "func g<T>(x: ref/T, n: i32) -> i32\n    if n == 0\n        return 0\n    let rx = x@ref\n    return g(rx, n - 1)\n", "")]
    [InlineData("recc", "struct Box<T>\n    public var k: i32 = 0\n    public func m(x: ref/T) -> i32\n        return Box<T>.m(x)\n", "")]
    [InlineData("recx", "struct Box<T>\n    public var k: i32 = 0\n    public func m(x: ref/T) -> i32\n        return Box<i64>.m(x)\n", "NoApplicableOverload_Kd: return Box<i64>.m(x)")]
    [InlineData("recxo", "func f<T>(x: ref/T) -> i32\n    return f<i64>(x)\n", "NoApplicableOverload_Kd: return f<i64>(x)")]
    [InlineData("p1", "func f<T>(x: ref/T) -> i32\n    return f(x)\n", "")]
    [InlineData("p1x", "func f<T>(x: ref/T, y: ref/T, n: ref/i32) -> i32\n    return f(x, n, n)\n", "NoApplicableOverload_Kd: return f(x, n, n)")]
    [InlineData("p2", "func f<T>(x: ref/Option<T>) -> i32\n    return f(x)\n", "")]
    [InlineData("p2x", "func f<T>(x: ref/Option<T>, y: ref/T, n: ref/i32) -> i32\n    return f(x, n, n)\n", "NoApplicableOverload_Kd: return f(x, n, n)")]
    [InlineData("p0m", "func f<T>(x: T) -> i32\n    return f(x@move)\n", "")]
    [InlineData("p0mx", "func f<T>(x: T, y: T, n: i32) -> i32\n    return f(x@move, n, n)\n", "NoApplicableOverload_Kd: return f(x@move, n, n)")]
    [InlineData("p5v", "func f<length N>(x: [N of i32]) -> i32\n    return f(x)\n", "")]
    [InlineData("p5vx", "func f<length N>(x: [N of i32], y: [N of i32], z: [2 of i32]) -> i32\n    return f(x, z, z)\n", "NoApplicableOverload_Kd: return f(x, z, z)")]
    [InlineData("t10-ok", "func f<T>(x: ref/T, y: ref/Option<T>) -> i32\n    return f(x, y)\n", "")]
    [InlineData("t10-conf", "func f<T>(x: ref/T, y: ref/Option<T>) -> i32\n    return f(y, y)\n", "NoApplicableOverload_Kd: return f(y, y)")]
    [InlineData("t4-view", "struct View<T> {source}\n    let data: ref/T during source\nfunc f<T>(x: View<T>) -> i32\n    return f(x@move)\n", "")]
    [InlineData("t4-orig", "func f(x: ref/i32 during a) -> i32\n    return f(x)\n", "")]
    public void ASelfCallMeetsEachSlotItsPatternNames(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G1516]", program + "public func main() => ()\n", records);

    // SPEC 10.2, 10.2.2 item 1, 10.8, 8.15.3 (PLAN G1569, DECISIONS BU-294 (b)): a pattern naming a slot its fixed bindings leave open
    // (FixedPattern.NamesOpenSlot) is never compared with a Type of the call's scope, so a self-call or an own construction takes its
    // non-self twin's path. Polymorphic recursion binds T' := ref/T from `rx: ref/(ref/T)`: it conflicts with `y: ref/Option<T>`'s
    // T' := T (mpoly, oconsp; I, accepted before), agrees with `o@ref: ref/Option<ref/T>` (mpolyv, oconspv; V) and gives the result
    // `Option<ref/T>` (mres, V); the V rows were rejected before. A transferred reference at an open pattern takes the row a call result of its
    // Type takes there (DECISIONS R7-M308): its slots are bound from that row and the completed Type is judged by the fit (mmoven, muniqn,
    // mmovep, mmovepn; V, NoApplicableOverload_Kd before; Q13 acceptance moves), and a `uniq/T` takes 10.2's shared-reference row at `ref/U`
    // (gself, gnon; V, pinned I after a row that followed a 10.2 older than SPEC commit 46b55e3b4). Guards, unchanged: the self-call transfers (mmove,
    // muniq), formed pair layers (fposc, fposcs, fposi, fposin), a fixed slot whose binding is the open slot's symbol or the slot's own
    // parameter (e6, e5) and the value-read row (mreadt).
    [Theory]
    [InlineData("mpoly", "func g<T>(x: ref/T, y: ref/Option<T>, n: i32) -> i32\n    if n == 0\n        return 0\n    let rx = x@ref\n    return g(rx, y, n - 1)\n", "NoApplicableOverload_Kd: return g(rx, y, n - 1)")]
    [InlineData("mpolyv", "func g<T>(x: ref/T, y: ref/Option<T>, n: i32) -> i32\n    if n == 0\n        return 0\n    let rx = x@ref\n    let o = Option.Some(x)\n    return g(rx, o@ref, n - 1)\n", "")]
    [InlineData("mres", "func g<T>(x: ref/T, n: i32) -> Option<T>\n    if n == 0\n        return .None\n    let rx = x@ref\n    let r: Option<ref/T> = g(rx, n - 1)\n    return .None\n", "")]
    [InlineData("oconsp", "struct Box<T>\n    public let k: i32\n    public init(v: ref/T, w: ref/Option<T>)\n        self.k = 0\n    public func m(v: ref/T, y: ref/Option<T>) -> i32\n        let rv = v@ref\n        let b = Box.init(rv, y)\n        return b.k\n", "NoApplicableOverload_Kd: let b = Box.init(rv, y)")]
    [InlineData("oconspv", "struct Box<T>\n    public let k: i32\n    public init(v: ref/T, w: ref/Option<T>)\n        self.k = 0\n    public func m(v: ref/T) -> i32\n        let rv = v@ref\n        let o = Option.Some(v)\n        let b = Box.init(rv, o@ref)\n        return b.k\n", "")]
    [InlineData("mmoven", "func g<U>(x: ref/U, n: i32) -> i32\n    return n\nfunc f<T>(x: ref/T, n: i32) -> i32\n    let r = x\n    return g(r@move, n - 1)\n", "")]
    [InlineData("muniqn", "func g<U>(x: uniq/U, n: i32) -> i32\n    return n\nfunc f<T>(x: uniq/T, n: i32) -> i32\n    return g(x@move, n - 1)\n", "")]
    [InlineData("mmovep", "func f<T>(x: ref/T, n: i32) -> i32\n    if n == 0\n        return 0\n    let rx = x@ref\n    return f(rx@move, n - 1)\n", "")]
    [InlineData("mmovepn", "func g<U>(x: ref/U, n: i32) -> i32\n    return n\nfunc f<T>(x: ref/T, n: i32) -> i32\n    let rx = x@ref\n    return g(rx@move, n - 1)\n", "")]
    [InlineData("mmove", "func f<T>(x: ref/T, n: i32) -> i32\n    if n == 0\n        return 0\n    let r = x\n    return f(r@move, n - 1)\n", "")]
    [InlineData("muniq", "func f<T>(x: uniq/T, n: i32) -> i32\n    if n == 0\n        return 0\n    return f(x@move, n - 1)\n", "")]
    [InlineData("gself", "func f<T>(x: ref/T, n: i32) -> i32\n    T is PrimitiveInteger\n    if n == 0\n        return 0\n    var t: T = x\n    let u = t@uniq\n    return f(u@move, n - 1)\n", "")]
    [InlineData("gnon", "func g<U>(x: ref/U, n: i32) -> i32\n    return n\nfunc f<T>(x: ref/T, n: i32) -> i32\n    T is PrimitiveInteger\n    var t: T = x\n    let u = t@uniq\n    return g(u@move, n - 1)\n", "")]
    [InlineData("fposc", "func g<t/U>(m: t/U, y: t/FromEnd<i32>, n: i32) -> i32\n    t is owner\n    return n\nfunc f<s/T>(m: s/T, y: s/FromEnd<i32>, n: i32) -> i32\n    s is owner\n    return g(m@move, y, n - 1)\n", "")]
    [InlineData("fposcs", "func f<s/T>(m: s/T, y: s/FromEnd<i32>, n: i32) -> i32\n    s is owner\n    if n == 0\n        return 0\n    return f(m@move, y, n - 1)\n", "")]
    [InlineData("fposi", "func f<s/T>(m: s/T, y: s/Option<s/FromEnd<i32>>, n: i32) -> i32\n    s is owner\n    if n == 0\n        return 0\n    return f(m@move, y@move, n - 1)\n", "")]
    [InlineData("fposin", "func g<t/U>(m: t/U, y: t/Option<t/FromEnd<i32>>, n: i32) -> i32\n    t is owner\n    return n\nfunc f<s/T>(m: s/T, y: s/Option<s/FromEnd<i32>>, n: i32) -> i32\n    s is owner\n    return g(m@move, y@move, n - 1)\n", "")]
    [InlineData("e5", "func g<T>(x: ref/T, n: i32) -> i32\n    if n == 0\n        return 0\n    let rx = x@ref\n    return g<T>(rx, n - 1)\n", "")]
    [InlineData("e6", "struct Box<T>\n    public let k: i32\n    public init(v: ref/T)\n        self.k = 0\n    public func h<U>(u: ref/U, t: ref/T) -> i32\n        let ru = u@ref\n        return Box<U>.h(t, ru)\n", "")]
    [InlineData("mreadt", "func f<T>(x: T, n: i32) -> T\n    T is PrimitiveInteger\n    if n == 0\n        return x\n    let r = x@ref\n    return f(r, n - 1)\n", "")]
    public void AnOpenSlotIsNeverReadAsTheCallersType(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G1569]", program + "public func main() => ()\n", records);

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmGenericCallChecksAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\ngroup Consumer\n    func take<T>() => ()\n    func call() => take<Box<i32>>()");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Generic call formation failed.");
            }
        }));
    }

    // design-f1 §9 (selfcall F1): a call of a generic container's method with no own slot (`list.append(1)` on `Array<i32>`) rents a
    // frame and infers over the container's fixed slots, as a constructor does; a warm rebind allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmContainerMethodCallWithNoOwnSlotAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("func fill(list: uniq/Array<i32>)\n    list.append(1)\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var complete = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => complete &= c.Bind().IsComplete));
        Assert.True(complete, MinimalEmissionTest.Describe(c));
    }

    private static InvocationKoto Call(Compilation c)
        => Assert.IsType<InvocationKoto>(c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Consumer").Members.OfType<FunctionKoto>().Single(x => x.Name == "call").ExpressionBody);
}
