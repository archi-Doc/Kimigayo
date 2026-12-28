// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class GenericCallFormationBindingTest
{
    private const string SelfCallContainers = "struct P<A, B>\n    public var n: i32 = 0\nstruct G<T>\n    public var n: i32 = 0\n";

    // A struct of one or two pair parameters, each owner or ref.
    private const string OnePair = "struct G<t/Y>\n    t is owner or ref\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n";

    private const string TwoPairs = "struct G<t/Y, u/Z>\n    t is owner or ref\n    u is owner or ref\n    public let y: t/Y\n    public let z: u/Z\n    public init(y: t/Y, z: u/Z)\n        self.y = y@move\n        self.z = z@move\n";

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
    // binds it (SuppressOuter). Borrowing the Places themselves is valid (14.9.2 step 3).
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

    // SPEC 8.6.4, 8.6.1, 9.7.1, 10.4, 15.6.1 (PLAN G2798): a requirement call `T.m(..)` through `G<B>.K` binds Self to the caller's T and K's
    // enclosing slots to the reference's B, both before any evidence and each image in the caller's terms. In G's own member the caller's
    // T and G's slot T are one name, yet Self's image T is never read as G's slot: the argument (sf-tk-v), the expected result (ns-mk-v), the
    // Types alone (nl-v), Self's projection (pj-v), the receiver (rc-v) and a Function-Type parameter whose closure argument's parameter is
    // then a ref/T (cz3-v) apply at T (V; NoApplicableOverload_Kd or InternalInvariant_Kd before), and a B is no T there (sf-tk-i, nl-i;
    // cz2-i: T has no member q). With a second requirement of the name, both apply where both fit, so the call is ambiguous (8.6.4) at the
    // argument (ovra-i, at-lit-i, at-nest-i, J nested in `H<X>`), the result (ovr-i, at-litm-i) and the receiver (ovrc-i, at-litr-i: J's
    // Contract has no slots) (I, accepted before), and K is inapplicable where its Self, T, meets a B (ovr-v: J alone; V, AmbiguousBinding_Kd
    // before). Guards, unchanged: K's own `T` is the reference's B (cg-v, cg-i) and Self after five slots (wide-v).
    [Theory]
    [InlineData("sf-tk-v", "contract I\n    associate Item\nstruct A\n    Self is I\n    associate Item is string\n    public init() => ()\nstruct B\n    Self is G<B>.K\n    Self is I\n    associate Item is i32\n    public init() => ()\n    public func take(x: B) -> i32 => 1\nstruct G<T>\n    T is G<B>.K\n    public contract K\n        func take(x: Self) -> i32\n    public func go(t: T) -> i32 => T.take(t@move)\n", "clean")]
    [InlineData("ns-mk-v", "contract I\n    associate Item\nstruct A\n    Self is I\n    Self is G<B>.K\n    associate Item is i64\n    public let n: i64\n    public init(n: i64) => self.n = n\n    public func make() -> A => A.init(5)\nstruct B\n    Self is I\n    Self is G<B>.K\n    associate Item is string\n    public let t: string\n    public init(t: string) => self.t = t@move\n    public func make() -> B => B.init(\"bb\")\n    drop => Console.writeLine(\"drop \\(self.t)\")\nstruct G<T>\n    T is I\n    T is G<B>.K\n    public contract K\n        func make() -> Self\n    public func go() -> T\n        return T.make()\n", "clean")]
    [InlineData("nl-v", "struct B\n    Self is G<B>.K\n    public init() => ()\n    public func make() -> B => B.init()\nstruct G<T>\n    T is G<B>.K\n    public contract K\n        func make() -> Self\n    public func go() -> T\n        let x = T.make()\n        return x@move\n", "clean")]
    [InlineData("pj-v", "struct B\n    Self is G<B>.K\n    associate Item is i32\n    public init() => ()\n    public func it() -> i32 => 1\nstruct G<T>\n    T is G<B>.K\n    public contract K\n        associate Item\n        func it() -> Item\n    public func go() -> T.Item\n        return T.it()\n", "clean")]
    [InlineData("rc-v", "struct B\n    Self is G<B>.K\n    public init() => ()\n    public func size(self: ref/Self) -> i32 => 1\nstruct G<T>\n    T is G<B>.K\n    public contract K\n        func size(self: ref/Self) -> i32\n    public func go(t: ref/T) -> i32\n        return t.size()\n", "clean")]
    [InlineData("sf-tk-i", "contract I\n    associate Item\nstruct A\n    Self is I\n    associate Item is string\n    public init() => ()\nstruct B\n    Self is G<B>.K\n    Self is I\n    associate Item is i32\n    public init() => ()\n    public func take(x: B) -> i32 => 1\nstruct G<T>\n    T is G<B>.K\n    public contract K\n        func take(x: Self) -> i32\n    public func go(b: B) -> i32 => T.take(b@move)\n", "1*NoApplicableOverload_Kd")]
    [InlineData("nl-i", "struct A\n    Self is G<B>.K\n    public let s: string\n    public init(s: string) => self.s = s@move\n    public func make() -> A => A.init(\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\")\nstruct B\n    Self is G<B>.K\n    public let n: i64\n    public init(n: i64) => self.n = n\n    public func make() -> B => B.init(5)\nstruct G<T>\n    T is G<B>.K\n    public contract K\n        func make() -> Self\n    public func go() -> B\n        let x = T.make()\n        return x@move\n", "1*TypeMismatch_Kd")]
    [InlineData("ovr-v", "contract J\n    func make() -> B\nstruct B\n    Self is G<B>.K\n    Self is J\n    public init() => ()\n    public func make() -> B => B.init()\nstruct G<T>\n    T is G<B>.K\n    T is J\n    public contract K\n        func make() -> Self\n    public func go() -> i32\n        let x: B = T.make()\n        return 1\n", "clean")]
    [InlineData("ovr-i", "contract J<U>\n    func make() -> U\nstruct B\n    Self is G<B>.K\n    Self is J<B>\n    public init() => ()\n    public func make() -> B => B.init()\nstruct G<T>\n    T is G<B>.K\n    T is J<T>\n    public contract K\n        func make() -> Self\n    public func go() -> T\n        let x: T = T.make()\n        return x@move\n", "1*AmbiguousBinding_Kd")]
    [InlineData("ovra-i", "contract J<U>\n    func take(x: ref/U) -> i32\nstruct B\n    Self is G<B>.K\n    Self is J<B>\n    public init() => ()\n    public func take(x: ref/B) -> i32 => 1\nstruct G<T>\n    T is G<B>.K\n    T is J<T>\n    public contract K\n        func take(x: ref/Self) -> i32\n    public func go(r: ref/T) -> i32\n        return T.take(r)\n", "1*AmbiguousBinding_Kd")]
    [InlineData("ovrc-i", "contract J\n    func size(self: ref/Self) -> i32\nstruct B\n    Self is G<B>.K\n    Self is J\n    public init() => ()\n    public func size(self: ref/Self) -> i32 => 1\nstruct G<T>\n    T is G<B>.K\n    T is J\n    public contract K\n        func size(self: ref/Self) -> i32\n    public func go(t: ref/T) -> i32\n        return t.size()\n", "1*AmbiguousBinding_Kd")]
    [InlineData("at-lit-i", "contract J<U>\n    func take(x: ref/U, n: i64) -> i32\nstruct B\n    Self is G<B>.K\n    Self is J<B>\n    public init() => ()\n    public func take(x: ref/B, n: i32) -> i32 => 1\n    public func take(x: ref/B, n: i64) -> i32 => 2\nstruct G<T>\n    T is G<B>.K\n    T is J<T>\n    public contract K\n        func take(x: ref/Self, n: i32) -> i32\n    public func go(r: ref/T) -> i32\n        return T.take(r, 5)\n", "1*AmbiguousBinding_Kd")]
    [InlineData("at-litm-i", "contract J<U>\n    func make(n: i64) -> U\nstruct B\n    Self is G<B>.K\n    Self is J<B>\n    public let q: i32\n    public init(q: i32) => self.q = q\n    public func make(n: i32) -> B => B.init(1)\n    public func make(n: i64) -> B => B.init(2)\nstruct G<T>\n    T is G<B>.K\n    T is J<T>\n    public contract K\n        func make(n: i32) -> Self\n    public func go() -> T\n        let x: T = T.make(5)\n        return x@move\n", "1*AmbiguousBinding_Kd")]
    [InlineData("at-litr-i", "contract J\n    func size(self: ref/Self, n: i64) -> i32\nstruct B\n    Self is G<B>.K\n    Self is J\n    public init() => ()\n    public func size(self: ref/Self, n: i32) -> i32 => 1\n    public func size(self: ref/Self, n: i64) -> i32 => 2\nstruct G<T>\n    T is G<B>.K\n    T is J\n    public contract K\n        func size(self: ref/Self, n: i32) -> i32\n    public func go(t: ref/T) -> i32\n        return t.size(5)\n", "1*AmbiguousBinding_Kd")]
    [InlineData("at-nest-i", "struct H<X>\n    public contract J\n        func take(x: ref/X, n: i64) -> i32\nstruct B\n    Self is G<B>.K\n    Self is H<B>.J\n    public init() => ()\n    public func take(x: ref/B, n: i32) -> i32 => 1\n    public func take(x: ref/B, n: i64) -> i32 => 2\nstruct G<T>\n    T is G<B>.K\n    T is H<T>.J\n    public contract K\n        func take(x: ref/Self, n: i32) -> i32\n    public func go(r: ref/T) -> i32\n        return T.take(r, 5)\n", "1*AmbiguousBinding_Kd")]
    [InlineData("cz3-v", "struct A\n    Self is G<B>.K\n    public let k: i32\n    public init(k: i32) => self.k = k\n    public func apply(f: (ref/A) -> i32) -> i32 => f(A.init(10))\n    public func size(self: ref/Self) -> i32 => self.k\nstruct B\n    Self is G<B>.K\n    public let q: i32\n    public init(q: i32) => self.q = q\n    public func apply(f: (ref/B) -> i32) -> i32 => f(B.init(1))\n    public func size(self: ref/Self) -> i32 => 1\nstruct G<T>\n    T is G<B>.K\n    T is Owned\n    public contract K\n        func apply(f: (ref/Self) -> i32) -> i32\n        func size(self: ref/Self) -> i32\n    public func go() -> i32\n        return T.apply(func (x) => x.size())\n", "clean")]
    [InlineData("cz2-i", "struct A\n    Self is G<B>.K\n    public let k: i32\n    public init(k: i32) => self.k = k\n    public func apply(f: (ref/A) -> i32) -> i32 => f(A.init(10))\nstruct B\n    Self is G<B>.K\n    public let q: i32\n    public init(q: i32) => self.q = q\n    public func apply(f: (ref/B) -> i32) -> i32 => f(B.init(1))\nstruct G<T>\n    T is G<B>.K\n    T is Owned\n    public contract K\n        func apply(f: (ref/Self) -> i32) -> i32\n    public func go() -> i32\n        return T.apply(func (x) => x.q)\n", "1*UnresolvedBinding_Kd")]
    [InlineData("cg-v", "struct B\n    Self is G<B>.K\n    public init() => ()\n    public func mk2() -> B => B.init()\nstruct G<T>\n    T is G<B>.K\n    public contract K\n        func mk2() -> T\n    public func go() -> B\n        return T.mk2()\n", "clean")]
    [InlineData("cg-i", "struct B\n    Self is G<B>.K\n    public init() => ()\n    public func mk2() -> B => B.init()\nstruct G<T>\n    T is G<B>.K\n    public contract K\n        func mk2() -> T\n    public func go() -> T\n        return T.mk2()\n", "1*NoApplicableOverload_Kd")]
    [InlineData("wide-v", "struct B\n    Self is G<i32, i32, i32, i32>.K\n    public init() => ()\n    public func take<U>(x: B, u: U) -> i32 => 1\nstruct G<P, Q, R, W>\n    public contract K\n        func take<U>(x: Self, u: U) -> i32\nfunc go2<T>(t: T) -> i32\n    T is G<i32, i32, i32, i32>.K\n    let n: i32 = 5\n    return T.take(t@move, n)\n", "clean")]
    public void ARequirementCallsSelfIsTheCallersType(string form, string program, string profile)
        => Assert.Equal((form, profile), (form, DiagnosticCorpus.RecordProfile(program)));

    // SPEC 10.4, 8.6.4 (PLAN G2798): the requirement call in go selects under Self := the caller's T, and the program is valid. 10.4 step 1
    // prefers K, whose n: i32 takes the literal 5 by its Expected Type, over J, whose n: ref/i64 borrows it, at the argument (at-s1b-v), the
    // result (at-s1m-v) and the receiver (at-s1r-v); step 3 prefers K, with no generic parameter of its own, over J's take<V> (rk-v). K's
    // Self, T, meets no B, so J alone applies (at-kw2-v, at-kr2-v). Before, J was selected, or K and then InternalInvariant_Kd.
    [Theory]
    [InlineData("at-s1b-v", "contract J<U>\n    func take(x: ref/U, n: ref/i64) -> i32\nstruct B\n    Self is G<B>.K\n    Self is J<B>\n    public init() => ()\n    public func take(x: ref/B, n: i32) -> i32 => 1\n    public func take(x: ref/B, n: ref/i64) -> i32 => 2\nstruct G<T>\n    T is G<B>.K\n    T is J<T>\n    public contract K\n        func take(x: ref/Self, n: i32) -> i32\n    public func go(r: ref/T) -> i32\n        return T.take(r, 5)\n", "K")]
    [InlineData("at-s1m-v", "contract J<U>\n    func make(n: ref/i64) -> U\nstruct B\n    Self is G<B>.K\n    Self is J<B>\n    public let q: i32\n    public init(q: i32) => self.q = q\n    public func make(n: i32) -> B => B.init(1)\n    public func make(n: ref/i64) -> B => B.init(2)\nstruct G<T>\n    T is G<B>.K\n    T is J<T>\n    public contract K\n        func make(n: i32) -> Self\n    public func go() -> T\n        let x: T = T.make(5)\n        return x@move\n", "K")]
    [InlineData("at-s1r-v", "contract J\n    func size(self: ref/Self, n: ref/i64) -> i32\nstruct B\n    Self is G<B>.K\n    Self is J\n    public init() => ()\n    public func size(self: ref/Self, n: i32) -> i32 => 1\n    public func size(self: ref/Self, n: ref/i64) -> i32 => 2\nstruct G<T>\n    T is G<B>.K\n    T is J\n    public contract K\n        func size(self: ref/Self, n: i32) -> i32\n    public func go(t: ref/T) -> i32\n        return t.size(5)\n", "K")]
    [InlineData("at-kw2-v", "contract J\n    func take(x: ref/B, n: ref/i64) -> i32\nstruct A\n    Self is G<B>.K\n    Self is J\n    public let k: i32\n    public init(k: i32) => self.k = k\n    public func take(x: ref/A, n: i32) -> i32 => x.k\n    public func take(x: ref/B, n: ref/i64) -> i32 => 2\nstruct B\n    Self is G<B>.K\n    Self is J\n    public let q: i32\n    public init(q: i32) => self.q = q\n    public func take(x: ref/B, n: i32) -> i32 => 1\n    public func take(x: ref/B, n: ref/i64) -> i32 => 3\nstruct G<T>\n    T is G<B>.K\n    T is J\n    public contract K\n        func take(x: ref/Self, n: i32) -> i32\n    public func go(b: ref/B) -> i32\n        return T.take(b, 5)\n", "J")]
    [InlineData("at-kr2-v", "contract J\n    func make(n: ref/i64) -> B\nstruct A\n    Self is G<B>.K\n    Self is J\n    public let k: i32\n    public init(k: i32) => self.k = k\n    public func make(n: i32) -> A => A.init(10)\n    public func make(n: ref/i64) -> B => B.init(2)\nstruct B\n    Self is G<B>.K\n    Self is J\n    public let q: i32\n    public init(q: i32) => self.q = q\n    public func make(n: i32) -> B => B.init(1)\n    public func make(n: ref/i64) -> B => B.init(3)\nstruct G<T>\n    T is G<B>.K\n    T is J\n    public contract K\n        func make(n: i32) -> Self\n    public func go() -> i32\n        let x: B = T.make(5)\n        return x.q\n", "J")]
    [InlineData("rk-v", "contract J\n    func take<V>(x: ref/V) -> i32\nstruct B\n    Self is G<B>.K\n    Self is J\n    public init() => ()\n    public func take(x: ref/B) -> i32 => 1\n    public func take<V>(x: ref/V) -> i32 => 2\nstruct G<T>\n    T is G<B>.K\n    T is J\n    public contract K\n        func take(x: ref/Self) -> i32\n    public func go(r: ref/T) -> i32\n        return T.take(r)\n", "K")]
    public void ARequirementCallSelectsUnderItsSelf(string form, string program, string contract)
    {
        var c = MinimalEmissionTest.Analyze(program, output: OutputKind.Library);
        var records = string.Join(' ', CompilationTestHelper.PublishedErrors(c).Select(static x => x.Code));
        var go = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "go");
        var call = Assert.Single(KotoTree.Walk(go).OfType<InvocationKoto>());
        Assert.Equal((form, string.Empty, contract), (form, records, (call.CallOf()?.Target.Declaration.Parent as ContractKoto)?.Name));
    }

    // SPEC 10.4 step 1, 8.6.3, 8.6.4 (PLAN G2798; wrong code before: J's witness ran and printed 2): the selection above runs K's witness
    // of B. One fixture: after selection the argument, result and receiver forms reach generation through the same readers (the plan's
    // Target and ConformingType, the instance's StorageInstance).
    [Fact]
    public void ARequirementCallRunsTheWitnessItsSelfSelects()
        => ScalarEmissionTest.EmitFixture("RequirementSelfArgument", "contract J<U>\n    func take(x: ref/U, n: ref/i64) -> i32\nstruct B\n    Self is G<B>.K\n    Self is J<B>\n    public init() => ()\n    public func take(x: ref/B, n: i32) -> i32 => 1\n    public func take(x: ref/B, n: ref/i64) -> i32 => 2\nstruct G<T>\n    T is G<B>.K\n    T is J<T>\n    public contract K\n        func take(x: ref/Self, n: i32) -> i32\n    public func go(r: ref/T) -> i32\n        return T.take(r, 5)\nlet b = B.init()\nConsole.writeLine(\"argument \\(G<B>.go(b))\")\n", "argument 1\n");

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
    [InlineData("t4-view", "struct View<T> {origin source}\n    let data: ref{source}/T\nfunc f<T>(x: View<T>) -> i32\n    return f(x@move)\n", "")]
    [InlineData("t4-orig", "func f(x: ref{origin a}/i32) -> i32\n    return f(x)\n", "")]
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

    // SPEC 8.2.3, 8.15.1 (PLAN G2602; the rule at Binding.DeclaredImage): the direct forms of FunctionItemTest's
    // AnItemsSignatureReadsTheCallersTypesInNoPremiseOfItsFunction. Selection reads the callee's Types in the caller's premises, and so
    // does the selected instance (the callee's own `T is B` made it another Type: InternalInvariant_Kd): a call, under a container
    // argument and the caller's own `U is B`, a default, a constructor, a nested struct's Field, a virtual slot; and a requirement's call,
    // whose declared signature is proven by its declaration's premises, not under the Contract reference it is called through (br-dc:
    // `P<T.Item>` there read the caller's T as B, whose Item is no Copy).
    [Theory]
    [InlineData("dc-own", "struct G<T>\n    T is I\n    public func m<W>(x: W) -> W\n        T is B\n        return x@move\n    public func go(x: Option<T.Item>, o: Option<i32>)\n        let r = G<B>.m<Option<T.Item>>(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("dc-cont", "struct G<T, U>\n    T is I\n    public func m(x: U) -> U\n        T is B\n        return x@move\n    public func go(x: Option<T.Item>, o: Option<i32>)\n        let r = G<B, Option<T.Item>>.m(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("dc-swap", "struct G<T, U>\n    T is I\n    U is I\n    public func m<W>(x: W) -> W\n        T is B\n        return x@move\n    public func go(x: Option<T.Item>, o: Option<i32>)\n        U is B\n        let r = G<U, T>.m<Option<T.Item>>(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("df-dc", "struct G<T>\n    T is I\n    public func m<W>(n: i32, x: Option<W> = .None) -> Option<W>\n        T is B\n        return x@move\n    public func go()\n        let r: Option<@@> = G<B>.m<T.Item>(3)\n", "T.Item", "i32", "NoApplicableOverload")]
    [InlineData("cn-dc", "struct G<T, U>\n    T is I\n    public let u: Option<U>\n    public init(u: Option<U>)\n        T is B\n        self.u = u@move\n    public func go(x: Option<T.Item>, o: Option<i32>)\n        let n = G<B, T.Item>.init(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("ns-fld", "struct G<T>\n    T is I\n    public struct N<U>\n        T is B\n        public let v: U\n        public init(v: U) => self.v = v@move\n    public func go(x: Option<T.Item>)\n        let n = G<B>.N<Option<T.Item>>.init(x@move)\n        let w: Option<@@> = n.v@move\n", "T.Item", "i32", "TypeMismatch")]
    [InlineData("vs-dc", "open struct G<T, U>\n    T is I\n    public virtual func f(self: objref/Self, x: U) -> i32\n        T is B\n        return 0\n    public func go(k: obj/G<B, Option<T.Item>>, x: Option<T.Item>, o: Option<i32>) -> i32 => k.f(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    [InlineData("br-dc", "struct P<E>\n    E is Copy\n    public let e: E\nstruct G<T>\n    T is I\n    public contract K<U>\n        U is Copy\n        func r(self: ref/Self, x: P<U>)\n    public func go<X>(k: ref/X, x: P<T.Item>, o: P<i32>)\n        T.Item is Copy\n        X is G<A>.K<T.Item>\n        k.r(@@)\n", "x@move", "o@move", "NoApplicableOverload")]
    public void ACalleesInstanceReadsTheCallersTypesInNoPremiseOfItsOwn(string id, string program, string valid, string invalid, string record)
        => FunctionItemTest.AssertTwins(id, program, valid, invalid, record);

    // SPEC 8.2.3: what that rule keeps. A premise still reads the Types of its own scope: the caller's `T is B` an image over its T, of a
    // member of another instance (ok-go) and of its own (ok-str), and m's own a declared `T.Item` (ok-decl); never the other instance's:
    // `G<A>.p` takes a string under the caller's `T is B` (rv). By an Item and directly.
    [Theory]
    [InlineData("ok-go", "struct G<T>\n    T is I\n    public func m<W>(x: W.Item) -> W.Item\n        W is I\n        return x@move\n    public func go()\n        T is B\n", "G<A>.m<T>", "let r: i32 = {0}(4)")]
    [InlineData("ok-str", "struct G<T>\n    T is I\n    T is B\n    public func m<W>(x: W.Item) -> W.Item\n        W is I\n        return x@move\n    public func go()\n", "G<T>.m<T>", "let r: i32 = {0}(4)")]
    [InlineData("ok-decl", "struct G<T>\n    T is I\n    public func m(x: T.Item) -> Option<T.Item>\n        T is B\n        return .Some(x@move)\n    public func go()\n", "G<B>.m", "let r: Option<i32> = {0}(4)")]
    [InlineData("rv", "struct G<T>\n    T is I\n    public func p(z: T.Item) -> Option<T.Item> => .Some(z@move)\n    public func go()\n        T is B\n", "G<A>.p", "let r: Option<string> = {0}(\"s\")")]
    public void APremiseReadsTheTypesOfItsOwnScope(string id, string program, string callee, string use)
    {
        var direct = DiagnosticCorpus.RecordProfile(FunctionItemTest.TwoItems + program + $"        {string.Format(null, use, callee)}\n");
        var item = DiagnosticCorpus.RecordProfile(FunctionItemTest.TwoItems + program + $"        let f = {callee}\n        {string.Format(null, use, "f")}\n");
        Assert.Equal((id, "clean", "clean"), (id, direct, item));
    }

    // SPEC 8.1.1, 8.1.2, 8.2.3, 10.4, 10.8 (PLAN G2467; the owner's O-777): under the caller's `t is owner` a layer of t is its target in
    // the caller's terms, and a callee's pattern is read by no premise of the caller while a slot of it is open, though a member of
    // another instance of the caller's struct names one `t`. So a call's layer is formed as the caller reads it and is met by what
    // stands below it, and the pair's own original is never formed over the callee's target (`u/Y` at u := `t/Y` is `t/(the callee's Y)`).
    [Theory]
    [InlineData("se-ov-opt-1-v", OnePair + "    public func ov(self: ref/Self, x: Option<t/i64 during b>) -> i32 => 1\n    public func ov<W>(self: ref/Self, x: Option<W>) -> bool => true\n    public func go(self: ref/Self, h: ref/G<ref/i32 during q>, n: i64) -> i32\n        t is owner\n        let o: Option<ref/i64> = .Some(n@ref)\n        let r = h.ov(o@move)\n        return r\n", "clean")] // V: overload 1 is called
    [InlineData("se-ov-opt-2-i", OnePair + "    public func ov(self: ref/Self, x: Option<t/i64 during b>) -> i32 => 1\n    public func ov<W>(self: ref/Self, x: Option<W>) -> bool => true\n    public func go(self: ref/Self, h: ref/G<ref/i32 during q>, n: i64) -> bool\n        t is owner\n        let o: Option<ref/i64> = .Some(n@ref)\n        let r = h.ov(o@move)\n        return r\n", "1*TypeMismatch_Kd")] // I: never overload 2
    [InlineData("mix-h-v", OnePair + "    public func tk(self: ref/Self, x: ref/Option<t/i64 during b>) -> i32 => 1\n    public func go(self: ref/Self, h: ref/G<ref/i32 during q>, n: i64) -> i32\n        t is owner\n        let o: Option<ref/i64> = .Some(n@ref)\n        return h.tk(o@ref)\n", "clean")] // V
    [InlineData("op-S-i-own-exp-v", "group M\n    public func g<s/T, U>(x: s/U during b, k: s/T) -> i32\n        s is owner or ref\n        return 1\nstruct S<t/Y>\n    t is owner or ref\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func f(x: t/i32, k: t/Y) -> i32\n        t is owner\n        return M.g<t/Y, i32>(x@move, k@move)\n", "clean")] // V: the layer that the call's binding forms over i32 is i32
    [InlineData("op-S-i-flat-exp-v", "group M\n    public func g<s/T, U>(x: s/U during b, k: s/T) -> i32\n        s is owner or ref\n        return 1\nstruct S<t/Y>\n    t is owner or ref\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func f(x: i32, k: t/Y) -> i32\n        t is owner\n        return M.g<t/Y, i32>(x@move, k@move)\n", "clean")] // V, fail-first: its flat twin
    [InlineData("tg-nat-v", "func g<s/T, U>(x: s/U, k: s/T) -> s/U\n    s is owner or ref\n    return x@move\nfunc f<t/Y>(x: t/Y, k: t/Y) -> t/Y\n    t is owner\n    return g<t/Y, Y>(x@move, k@move)\n", "clean")] // V: an explicit binding's own target
    [InlineData("pt-D-v", "group M\n    public func g<s/T, v/W>(x: s/W, k: s/T, j: v/W) -> i32\n        s is owner or ref\n        v is owner or ref\n        return 1\nfunc f<t/Y>(x: t/Y, k: t/Y, j: t/Y) -> i32\n    t is owner\n    return M.g(x@move, k@move, j@move)\n", "clean")] // V: another pair's target, inferred below the owner layer
    [InlineData("nz-D-v", "group M\n    public func g<s/T, U>(x: s/U, k: s/T, z: U) -> i32\n        s is owner or ref\n        return 1\nfunc f<t/Y>(x: t/Y, k: t/Y, z: Y) -> i32\n    t is owner\n    return M.g(x@move, k@move, z@move)\n", "clean")] // V: a plain slot, inferred there and by z alike
    [InlineData("io-ref-v", "struct P<t/Y> {b}\n    t is owner or ref\n    public let y: t/Y\n    public let n: Option<t/i64 during b>\n    public let l: t/Option<i32> during b\n    public init(y: t/Y, n: Option<t/i64 during b>, l: t/Option<i32> during b)\n        self.y = y@move\n        self.n = n@move\n        self.l = l@move\n    public func go(self: ref/Self, k: ref/i32 during q, o: Option<ref/i64 during q>, l: ref/Option<i32> during q) -> i32\n        t is owner\n        let p = P.init(k@move, o@move, l@move)\n        return 1\n", "clean")] // V: the caller's own binder is the open slot
    [InlineData("sw-t-v", TwoPairs + "    public func m(self: ref/Self, x: t/Option<i32> during b) -> i32 => 1\n    public func n(self: ref/Self, x: Option<t/i32 during b>) -> i32 => 1\n    public func go(self: ref/Self, h: ref/G<u/Z, t/Y>, v: u/Option<i32> during b, o: Option<u/i32 during b>) -> i32\n        t is owner\n        return h.m(v@move) + h.n(o@move)\n", "clean")] // V: each binder stands where the other does
    [InlineData("sw-t-i", TwoPairs + "    public func m(self: ref/Self, x: t/Option<i32> during b) -> i32 => 1\n    public func n(self: ref/Self, x: Option<t/i32 during b>) -> i32 => 1\n    public func go(self: ref/Self, h: ref/G<u/Z, t/Y>, v: u/Option<i32> during b, o: Option<i32>) -> i32\n        t is owner\n        return h.m(v@move) + h.n(o@move)\n", "1*NoApplicableOverload_Kd")] // I: n's layer is of u, which mixes
    [InlineData("yo-dist-v", TwoPairs + "    public func m(self: ref/Self, x: Option<u/Y during b>) -> i32 => 1\n    public func m<W>(self: ref/Self, x: Option<W>) -> bool => true\n    public func go(self: ref/Self, h: ref/G<ref/i32 during q, t/Y>, v: Option<t/i32 during b>) -> i32\n        t is owner\n        let r = h.m(v@move)\n        return r\n", "clean")] // V: overload 1 is called
    [InlineData("yo-dist-i", TwoPairs + "    public func m(self: ref/Self, x: Option<u/Y during b>) -> i32 => 1\n    public func m<W>(self: ref/Self, x: Option<W>) -> bool => true\n    public func go(self: ref/Self, h: ref/G<ref/i32 during q, t/Y>, v: Option<t/i32 during b>) -> i32\n        t is owner\n        let r = h.m(v@move)\n        let s: bool = r\n        return 1\n", "1*TypeMismatch_Kd")] // I: never overload 2
    [InlineData("cy-own-v", OnePair + "    public func m<s/T>(self: ref/Self, k: s/T, x: Option<s/Y during b>) -> i32\n        s is owner or ref\n        return 1\n    public func go(self: ref/Self, h: ref/G<ref/i32 during q>, k: t/Y, v: Option<t/i32 during b>) -> i32\n        t is owner\n        return h.m(k@move, v@move)\n", "clean")] // V: a method's own pair over the Container's target
    [InlineData("yz-con-v", TwoPairs + "    public func m(self: ref/Self, x: Option<u/Y during b>) -> i32 => 1\n    public func go(self: ref/Self, h: ref/G<ref/i32 during q, t/Y>, v: Option<t/i32 during b>) -> i32\n        t is owner\n        return h.m(v@move)\n", "clean")] // V: the Container's other pair over it
    [InlineData("qc-v", "struct Q<t/Y, u/Z> {b}\n    t is owner or ref\n    u is owner or ref\n    public let y: t/Y\n    public let z: u/Z\n    public let v: Option<u/Y during b>\n    public init(y: t/Y, z: u/Z, v: Option<u/Y during b>)\n        self.y = y@move\n        self.z = z@move\n        self.v = v@move\n    public func go(self: ref/Self, r: ref/i32 during q, k: t/Y, v: Option<t/i32 during c>) -> i32\n        t is owner\n        let n = Q<ref/i32 during q, t/Y>.init(r, k@move, v@move)\n        return 1\n", "clean")] // V: a construction
    public void AnOwnerLayerIsReadInTheCallersTermsAlone(string id, string program, string records)
        => Assert.Equal((id, records), (id, DiagnosticCorpus.RecordProfile(program)));

    // SPEC 8.2.3, 8.15.2, 15.6.1, 15.6.4 step 3 (PLAN G2904): a pair splits at the Type that an identity premise gives its argument, read
    // where the occurrence is written: a callee's signature under the callee's premises, never under another premise of the caller.
    [Theory]
    [InlineData("prg-flat-v", "struct D<t/X> {r}\n    t is ref or uniq\n    public var y: Option<t/X during r>\n    public init() => self.y = .None\ncontract K\n    associate Item\nstruct B1\n    Self is K\n    associate K.Item is ref/i32 during static\nfunc f<s/T, C>(z: s/T, q: C, d: Option<D<C.(K).Item>{c}>) -> i32\n    s is owner\n    C is K\n    C.(K).Item is ref/i32 during static\n    return 0\nfunc k(b: B1) -> i32 => f(0, b@move, .None)\npublic func main() => ()\n", "clean")] // V
    [InlineData("prg-app-v", "struct D<t/X> {r}\n    t is ref or uniq\n    public var y: Option<t/Option<X> during r>\n    public init() => self.y = .None\ncontract K\n    associate Item\nstruct B1\n    Self is K\n    associate K.Item is ref/i32 during static\nfunc f<s/T, C>(z: s/T, q: C, d: Option<D<C.(K).Item>{c}>) -> i32\n    s is owner\n    C is K\n    C.(K).Item is ref/i32 during static\n    return 0\nfunc k(b: B1) -> i32 => f(0, b@move, .None)\npublic func main() => ()\n", "clean")] // V: t/Option<X>
    [InlineData("d2-ref-v", "struct D<t/X> {r}\n    t is ref or uniq\n    public var y: Option<ref/X during r>\n    public init() => self.y = .None\ncontract K\n    associate Item\nstruct B1\n    Self is K\n    associate K.Item is ref/i32 during static\n    public init() => ()\nfunc f<C>(q: C, d: Option<D<C.(K).Item>{c}>) -> i32\n    C is K\n    C.(K).Item is ref/i32 during static\n    return 0\nfunc k(b: B1) -> i32 => f(b@move, .None)\npublic func main() => ()\n", "clean")] // V: ref/X
    [InlineData("d2-par-v", "struct D<t/X> {r}\n    t is ref or uniq\n    public var y: Option<t/X during r>\n    public init() => self.y = .None\nfunc f<T>(q: T, d: Option<D<T>{c}>) -> i32\n    T is ref/i32 during static\n    return 0\nfunc k(x: ref/i32 during static) -> i32 => f(x, .None)\npublic func main() => ()\n", "clean")] // V: the premise closes a Type parameter
    [InlineData("d2-nest-v", "struct O<t/X> {r}\n    t is ref or uniq\n    public struct In\n        public var y: Option<t/X during r>\n        public init() => self.y = .None\ncontract K\n    associate Item\nstruct B1\n    Self is K\n    associate K.Item is ref/i32 during static\n    public init() => ()\nfunc f<C>(q: C, d: Option<O<C.(K).Item>.In{c}>) -> i32\n    C is K\n    C.(K).Item is ref/i32 during static\n    return 0\nfunc k(b: B1) -> i32 => f(b@move, .None)\npublic func main() => ()\n", "clean")] // V: a nested Type
    [InlineData("d2-hold-v", "struct D<t/X> {r}\n    t is ref or uniq\n    public var y: Option<t/X during r>\n    public init() => self.y = .None\nstruct H<t/X> {r}\n    t is ref or uniq\n    public var h: Option<D<t/X>{c}>\n        origin c.r == r\n    public init() => self.h = .None\ncontract K\n    associate Item\nstruct B1\n    Self is K\n    associate K.Item is ref/i32 during static\n    public init() => ()\nfunc f<C>(q: C, d: Option<H<C.(K).Item>{c}>) -> i32\n    C is K\n    C.(K).Item is ref/i32 during static\n    return 0\nfunc k(b: B1) -> i32 => f(b@move, .None)\npublic func main() => ()\n", "clean")] // V: a holder of the pair
    [InlineData("d2-pat-v", "struct D<t/X> {r}\n    t is owner or ref or uniq\n    public var y: Option<t/X during r>\n    public init() => self.y = .None\ncontract K\n    associate Item\nstruct B1\n    Self is K\n    associate K.Item is ref/i32 during static\n    public init() => ()\nstruct S<C>\n    C is K\n    public init() => ()\n    public func a(self: ref/Self, d: Option<D<C.(K).Item>{c}>) -> i32\n        C.(K).Item is ref/i32 during static\n        return 1\n    public func b(self: ref/Self, o: ref/S<B1>) -> i32\n        C.(K).Item is i32\n        return o.a(.None)\npublic func main() => ()\n", "clean")] // V: the caller's own premise says i32
    [InlineData("d2-ctor-v", "struct D<t/X> {r}\n    t is ref or uniq\n    public var y: Option<t/X during r>\n    public init() => self.y = .None\ncontract K\n    associate Item\nstruct B1\n    Self is K\n    associate K.Item is ref/i32 during static\n    public init() => ()\nstruct S<C>\n    C is K\n    C.(K).Item is ref/i32 during static\n    public init(q: C, d: Option<D<C.(K).Item>{c}>) => ()\nfunc k(b: B1) -> i32\n    let s = S.init(b@move, .None)\n    return 0\npublic func main() => ()\n", "clean")] // V: a constructor
    [InlineData("d2-row-i", "struct D<t/X> {r}\n    t is ref or uniq\n    public var y: Option<t/X during r>\n    public init() => self.y = .None\ncontract K\n    associate Item\nstruct B2 {a}\n    Self is K\n    associate K.Item is ref/(ref/i32 during a) during a\n    public init() => ()\nfunc f<C>(q: C, d: D<C.(K).Item>{c}, v: ref/i32 during c.r) -> ref/i32 during a\n    C is K\n    C.(K).Item is ref/(ref/i32 during a) during a\n    return v\npublic func main() => ()\n", "1*UnprovenOriginRelation_Kd")] // I: never c.r > a
    [InlineData("d2-rescq-v", "struct D<t/X> {r}\n    t is ref or uniq\n    public var y: Option<t/X during r>\n    public init() => self.y = .None\ncontract K\n    associate Item\nstruct B2 {a}\n    Self is K\n    associate K.Item is ref/(ref/i32 during a) during a\n    public init() => ()\nfunc f<C>(q: C, x: ref/i32 during a, y: uniq/(ref/i32 during c)) -> Option<D<C.(K).Item>{e}>\n    C is K\n    C.(K).Item is ref/(ref/i32 during a) during a\n    origin e.r == a\n    return .None\nfunc k(b: B2{s}, x: ref/i32 during p, y: uniq/(ref/i32 during q)) -> i32\n    origin s.a == p\n    let w = f(b@move, x, y)\n    return 0\npublic func main() => ()\n", "clean")] // V: the result at a = p
    [InlineData("d2-resmq-v", "struct D<t/X> {r}\n    t is ref or uniq\n    public var y: Option<t/X during r>\n    public init() => self.y = .None\ncontract K\n    associate Item\nstruct B2 {a}\n    Self is K\n    associate K.Item is ref/(ref/i32 during a) during a\n    public init() => ()\nstruct S<C>\n    C is K\n    public init() => ()\n    public func a(self: ref/Self, x: ref/i32 during a, y: uniq/(ref/i32 during c)) -> Option<D<C.(K).Item>{e}>\n        C.(K).Item is ref/(ref/i32 during a) during a\n        origin e.r == a\n        return .None\nfunc k(o: ref/S<B2{s}>, x: ref/i32 during p, y: uniq/(ref/i32 during q)) -> i32\n    origin s.a == p\n    let w = o.a(x, y)\n    return 0\npublic func main() => ()\n", "clean")] // V: a member of S<C>
    public void APairSplitsAtTheTypeAPremiseNames(string id, string program, string records)
        => Assert.Equal((id, records), (id, DiagnosticCorpus.RecordProfile(program)));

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
