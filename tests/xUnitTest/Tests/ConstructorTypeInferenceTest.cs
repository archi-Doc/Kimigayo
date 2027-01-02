// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class ConstructorTypeInferenceTest
{
    private const string Box = "struct Box<T>\n    public let value: T\n    public init(value: T) => self.value = value@move\n";
    private const string UnknownPremise = "struct Box<T, V>\n    public var tag: i32 = 0\n    public init(value: Option<T>, other: Option<V>) => self.tag = 1\n    public init(value: Option<T>, other: Option<T>, extra: i32 = 0)\n        T is Equatable\n        self.tag = 2\nfunc make<U>(value: Option<U>, other: Option<U>) -> i32\n    let box = ";

    // Own Origin slots: one a borrowed input names, one an optional input names (with a method), one no storage uses, one invariant.
    private const string Held = "struct H {origin a}\n    public let r: ref{a}/i32\n    public init(x: ref{a}/i32) => self.r = x\n";
    private const string Optional = "struct H2 {origin a}\n    public let r: Option<ref{a}/i32>\n    public init(o: Option<ref{a}/i32>) => self.r = o@move\n    public func has(self: ref/Self) -> bool\n        return match self.r\n            .Some(_) => true\n            .None => false\n";
    private const string Phantom = "struct P {origin a}\n    public let n: i32\n    public init() => self.n = 1\n    public func get(self: ref/Self) -> i32 => self.n\n";
    private const string Invariant = "struct U {origin a}\n    public let r: Option<uniq{a}/ref{a}/i32>\n    public init(o: Option<uniq{a}/ref{a}/i32>) => self.r = o@move\n";
    private const string Main = "public func main() => ()\n";
    private const string Case = "enum E {origin a}\n    A(ref{a}/i32)\n    B\n";

    // An inferred T beside a contextual Case at Option<T>, and its form with two own Origin slots (PLAN G463's G2).
    private const string Paired = "struct Gc<T>\n    public let t: T\n    public let o: Option<T>\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n        self.o = o@move\n";
    private const string TwoSlots = "struct G2<T> {origin a, origin b}\n    public let r: ref{a}/T\n    public let s: Option<ref{b}/i32>\n    public init(x: ref{a}/T, y: Option<ref{b}/i32>)\n        self.r = x\n        self.s = y@move\n";

    [Theory]
    [InlineData("let n: i32 = 42\nlet box = Box.init(n)", "i32")]
    [InlineData("let box: Box<i64> = Box.init(42)", "i64")]
    [InlineData("let box = Box.init(42)", "i32")]
    [InlineData("let box = Box.init(true)", "bool")]
    [InlineData("let box = Box.init(value: 42)", "i32")]
    public void OwnTypeSlotsUseTheCommonCallInference(string use, string name)
    {
        var c = MinimalEmissionTest.Analyze(Box + use);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), x => x.CallOf()?.Target.Declaration is FunctionKoto { IsConstructor: true });
        var plan = Assert.IsType<CallPlan>(call.CallOf());
        Assert.True(plan.TypeArguments.IsEmpty);
        Assert.Equal(name, Assert.Single(plan.DeclaringType!.Components).Name);
        Assert.Same(plan.DeclaringType, call.TypeOf());
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    // SPEC 10.5.1, 10.8.1, 14.9.2 steps 2 and 3: a construction without Type arguments is a result source as any call is. One whose arguments
    // fix its Type supplies it; one whose argument is a literal waits for the Type the others supply, and takes its default where none
    // does (10.2.1). The returned value states the join's Type.
    [Theory]
    [InlineData("let j = if c => Box.init(x) else => Box.init(y)", "i64")]
    [InlineData("let j = if c => Box.init(1) else => Box.init(x)", "i64")]
    [InlineData("let j = if c => Box.init(1) else => Box.init(2)", "i32")]
    [InlineData("let j = if c => (if d => Box.init(x) else => Box.init(1)) else => Box.init(y)", "i64")]
    [InlineData("let j = do => Box.init(x)", "i64")]
    [InlineData("let g = func () => Box.init(x)\n    let j = g()", "i64")]
    [InlineData("let j = loop\n        if c => exit Box.init(x)\n        exit Box.init(y)", "i64")]
    public void AConstructionSuppliesItsOwnTypeToItsJoin(string join, string name)
    {
        var c = MinimalEmissionTest.Analyze($"{Box}func f(c: bool, d: bool, x: i64, y: i64) -> {name}\n    {join}\n    return j.value\nlet r = f(true, false, 1, 2)");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    // The same, invalid (SPEC 14.9.2, 23.1.2): constructions of two Types are the join's one conflict; an argument that does not fit the
    // waiting construction's Type, or fails, is that source's own record, on which the join rests, and the other source has none.
    [Theory]
    [InlineData("Box.init(x)", "Box.init(s)", "TypeMismatch_Kd: let j = match c")]
    [InlineData("Box.init(2.5)", "Box.init(x)", "NoApplicableOverload_Kd: true => Box.init(2.5)")]
    [InlineData("Box.init(1)", "Box.init(c)", "NoApplicableOverload_Kd: true => Box.init(1)")]
    [InlineData("Box.init(missing)", "Box.init(x)", "UnresolvedBinding_Kd: true => Box.init(missing)")]
    [InlineData("Box.init(x)", "1", "TypeMismatch_Kd: false => 1")]
    public void AConstructionThatMisfitsItsJoinHasOneRecord(string first, string second, string records)
        => CompilationTestHelper.AssertRecordsAtLines(
            first + " beside " + second,
            $"{Box}func f(c: bool, x: i64, s: i32) -> ()\n    let j = match c\n        true => {first}\n        false => {second}\n{Main}",
            records);

    // SPEC 10.2.2 step 1, 3.5.3 (valid): a parameter of a read Type binds the terminal referent of a `ref` argument, which is value-read;
    // whether T is a read Type is decided under the binder's Constraints: a constructor's own clause (its conditional member, SPEC 7.5)
    // as its structure's (the solve's binder, SolveBinder).
    [Theory]
    [InlineData("struct Cell<T>\n    public let value: T\n    public init(value: T)\n        T is PrimitiveInteger\n        self.value = value\n")]
    [InlineData("struct Cell<T is PrimitiveInteger>\n    public let value: T\n    public init(value: T) => self.value = value\n")]
    public void AReadTypeSlotOfAConstructorBindsTheReferent(string cell)
    {
        var c = MinimalEmissionTest.Analyze(cell + "func k(n: ref/i32) -> i32\n    let c = Cell.init(n)\n    return c.value\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), x => x.CallOf()?.Target.Declaration is FunctionKoto { IsConstructor: true });
        var plan = Assert.IsType<CallPlan>(call.CallOf());
        Assert.Equal("i32", Assert.Single(plan.DeclaringType!.Components).Name);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void IndependentInputsAreNotAdaptedToAnEarlierInference(bool explicitType, bool reverse)
    {
        var source = "struct Pair<T>\n    public init(first: T, second: T) => ()\nlet n: i32 = 42\nlet pair = Pair" + (explicitType ? "<i32>" : string.Empty) + ".init(" + (reverse ? "n@ref, n" : "n, n@ref") + ")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete == explicitType, MinimalEmissionTest.Describe(c));
        if (!explicitType)
        {
            Assert.Contains(c.Binding.Issues, x => x.Failure == BindingRequirement.NoApplicableCandidate);
        }
    }

    [Fact]
    public void ExpectedResultNeverChangesIndependentInputEvidence()
    {
        var c = MinimalEmissionTest.Analyze(Box + "let n: i32 = 42\nlet box: Box<i64> = Box.init(n)");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Failure == BindingRequirement.NoApplicableCandidate);
    }

    [Theory]
    [InlineData("let empty: Empty<i64> = Empty.init()", true)]
    [InlineData("let empty = Empty.init()", false)]
    public void IndependentExpectationFillsOtherwiseUnboundSlots(string use, bool valid)
    {
        var c = MinimalEmissionTest.Analyze("struct Empty<T>\n    public init() => ()\n" + use);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        if (!valid)
        {
            Assert.Contains(c.Binding.Issues, x => x.Failure == BindingRequirement.UnboundTypeArgument);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitAndInferredConstructionExecuteTheSamePlan(bool explicitType)
        => ScalarEmissionTest.EmitFixture("ConstructorTypeInference" + explicitType, Box + "let box = Box" + (explicitType ? "<i32>" : string.Empty) + ".init(42)\nrequire box.value == 42 else => $abort(\"construction\")\nConsole.writeLine(\"ok\")", "ok\n");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FixedBindingRestoresAnInferenceRejectedCandidate(bool reverse)
    {
        const string A = "    public init(x: ref/i32, y: ref/T) => ()\n";
        const string B = "    public init(x: ref/T, y: ref/T) => ()\n";
        var source = "struct C<T>\n" + (reverse ? B + A : A + B) + "let n: i32 = 42\nlet r = n@ref\nlet c = C.init(r@ref, n@ref)";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Failure == BindingRequirement.ConstructorSelectionChanged);
        var explicitCall = MinimalEmissionTest.Analyze(source.Replace("C.init", "C<i32>.init", StringComparison.Ordinal));
        Assert.Contains(explicitCall.Binding.Issues, x => x.Failure == BindingRequirement.Ambiguous);
    }

    [Theory]
    [InlineData("let box = Box.init(func (n: i32) => n + 1)")]
    [InlineData("let box = Box.init(func () => 42)")]
    public void OneWaitingConstructorKeepsItsConcreteClosure(string use)
    {
        var c = MinimalEmissionTest.Analyze(Box + use);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), x => x.CallOf()?.Target.Declaration is FunctionKoto { IsConstructor: true });
        Assert.Equal(BoundTypeKind.Closure, call.TypeOf()!.Components[0].Kind);
    }

    [Theory]
    [InlineData("struct A\n    public init(value: i32) => ()\nstruct A<T>\n    public init(value: T) => ()\nlet a = A.init(42)", true)]
    [InlineData("struct A<T>\n    public init(value: T) => ()\nstruct A<T, U>\n    public init(value: T) => ()\nlet a: A<i32> = A.init(42)", false)]
    [InlineData("struct Outer<A>\n    public struct Inner<B>\n        public init(value: B, other: A) => ()\nlet a = Outer<i32>.Inner.init(true, 42)", true)]
    [InlineData("struct Outer<A>\n    public struct Inner<B>\n        public init(value: B, other: A) => ()\nlet a = Outer.Inner.init(true, 42)", false)]
    [InlineData("alias H = Outer<i32>.Helpers\nstruct Outer<A>\n    public group Helpers\n        public struct Inner<B>\n            public init(value: B, other: A) => ()\nlet a = H.Inner.init(true, 42)", true)]
    [InlineData("struct A<T>\n    public init(value: T) => ()\n    public func make(value: T) -> Self => Self.init(value@move)\nlet a = A<i32>.make(42)", true)]
    public void LookupCommitsTheDeclarationAndOuterBindings(string source, bool valid)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("let a = Box.init((1, true))")]
    [InlineData("let values = [1, 2]\nlet a = Box.init(values@move)")]
    [InlineData("let a: Box<[2 of i32]> = Box.init([1, 2])")]
    [InlineData("let n: i32 = 42\nlet a = Box.init(n@ref)")]
    [InlineData("var n: i32 = 42\nlet a = Box.init(n@uniq)")]
    [InlineData("let a = Box.init(Box.init(42@i32))")]
    public void CompositeAndBorrowTypesFollowTheExistingStoragePath(string use)
    {
        var c = MinimalEmissionTest.Analyze(Box + use);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("raw/T")]
    [InlineData("(T, T)")]
    public void ExplicitRecursiveConstructionSubstitutesOnce(string argument)
    {
        var c = MinimalEmissionTest.Analyze($"struct Grow<T>\n    public init() => ()\n    public func make() -> Grow<{argument}> => Grow<{argument}>.init()\nlet value = Grow<i32>.init()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), x => x.TypeOf()?.Components.FirstOrDefault()?.Kind is BoundTypeKind.Tuple or BoundTypeKind.Semantics);
        Assert.Equal(argument == "raw/T" ? "Grow<raw/T>" : "Grow<(T, T)>", Binding.DiagnosticTypeName(call.TypeOf()!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitOriginSlotsAndStoredLoansRemainTheSame(bool explicitType)
    {
        var source = "struct View<T>{origin source}\n    public let value: ref{source}/T\n    public init(value: ref{source}/T) => self.value = value\nlet n: i32 = 42\nlet view = View" + (explicitType ? "<i32>" : string.Empty) + ".init(n@ref)\nrequire view.value@follow == 42 else => $abort(\"loan\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("ConstructorStoredLoan" + explicitType, source, string.Empty);
    }

    // SPEC 10.8, 10.8.1, 15.3.6 (PLAN G463): an own Origin slot that no argument fixes is no mismatch: the expected result fills it by
    // direct match, and otherwise (a Never or waiting argument, or none) it is a region of the call, which its uses bound
    // (NoApplicableOverload_Kd before). Rows: Never, `do => return`, `.None` with a method, `.Some(v@ref)`, a Phantom Origin with a method,
    // two slots, a generic structure with explicit and inferred T, and the expected-only slot at a `let`, at results and at an invariant slot.
    // The last row's candidate with the unfixed slot now applies and wins by fewer defaults (10.4 step 4), so `v` is not held by `h`
    // (ComparisonLoanConflict_Kd before, from the storing candidate). SPEC 6.5.2 (O-1054 (L)): a Case construction is such a construction,
    // so its unfixed Origin is the construction's region too: a Never payload, a payload-free Case and the concrete Pair whose `r` a later
    // fit bounds (MissingOriginBinding_Kd before).
    [Theory]
    [InlineData(Held + "func f() -> i32\n    let h = H.init($abort(\"x\"))\n    return 0\n")]
    [InlineData(Held + "func f() -> i32\n    let h = H.init(do => return 7)\n    return 0\n")]
    [InlineData(Optional + "func f() -> bool\n    let h = H2.init(.None)\n    return h.has()\n")]
    [InlineData(Optional + "func f() -> i32\n    let v: i32 = 1\n    let h = H2.init(.Some(v@ref))\n    return 0\n")]
    [InlineData(Phantom + "func f() -> i32\n    let p = P.init()\n    return p.get()\n")]
    [InlineData("struct T2 {origin a, origin b}\n    public let r: ref{a}/i32\n    public let s: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.r = x\n        self.s = y\nfunc f() -> i32\n    let v: i32 = 1\n    let t = T2.init(v, $abort(\"x\"))\n    return 0\n")]
    [InlineData("struct G<T> {origin a}\n    public let r: ref{a}/T\n    public init(x: ref{a}/T) => self.r = x\nfunc f() -> i32\n    let g = G<i32>.init($abort(\"x\"))\n    return 0\n")]
    [InlineData("struct G<T> {origin a}\n    public let r: ref{a}/i32\n    public let t: T\n    public init(x: ref{a}/i32, y: T)\n        self.r = x\n        self.t = y@move\nfunc f() -> i32\n    let n: i64 = 2\n    let g = G.init($abort(\"x\"), n)\n    return 0\n")]
    [InlineData(Held + "func f(p: ref/i32) -> i32\n    let h: H{p} = H.init($abort(\"x\"))\n    return 0\n")]
    [InlineData(Optional + "func g(q: ref/i32) -> H2{q} => H2.init(.Some(q))\n")]
    [InlineData(Phantom + "func g(q: ref/i32) -> P{q} => P.init()\n")]
    [InlineData(Invariant + "func g(p: ref/i32) -> U{p} => U.init(.None)\n")]
    [InlineData("struct HS {origin a}\n    public let r: Option<ref{a}/i32>\n    public init(x: ref{a}/i32, y: i32) => self.r = .Some(x)\n    public func has(self: ref/Self) -> bool\n        return match self.r\n            .Some(_) => true\n            .None => false\n    public init(x: ref/i32) => self.r = .None\nfunc f() -> bool\n    var v: i32 = 1\n    let h = HS.init(v@ref)\n    v = 2\n    return h.has()\n")]
    [InlineData(Case + "func f() -> i32\n    let e = E.A($abort(\"x\"))\n    return 0\n")]
    [InlineData(Case + "func f() -> i32\n    let e = E.B\n    return 0\n")]
    [InlineData("enum Both<s2/U> {origin r}\n    s2 is owner or ref\n    Pair(s2{r}/U)\n    Nil\nfunc f(wa: i32, x: ref/i32) -> i32\n    let t = Both<i32>.Pair(wa@move)\n    let e: Option<ref{t.r}/i32> = .Some(x)\n    return 0\n")]
    public void AnOwnOriginSlotNoArgumentFixesKeepsTheCandidateApplicable(string body)
    {
        var check = DiagnosticCorpus.Check(body + Main);
        Assert.True(check.Accepted, string.Join("\n", check.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 10.4, 10.8, 10.8.1, 15.6 (PLAN G463): the invalid twins keep their own records (each NoApplicableOverload_Kd before): two
    // such candidates are ambiguous (10.4 step 2), an unbound T is the inference boundary, a Loan the region holds conflicts with a write,
    // and a local's borrow at a slot the expected result fills fails that relation, as at a slot an argument fixes (also through an
    // invariant slot), and passes no Loan (15.6.5; DECISIONS Q34). Unchanged: a mismatched other argument.
    [Theory]
    [InlineData("struct H {origin a}\n    public let n: i32\n    public init(x: ref{a}/i32) => self.n = 1\n    public init(x: ref{a}/i64) => self.n = 2\nfunc f() -> i32\n    let h = H.init($abort(\"x\"))\n    return 0\n", new[] { nameof(DiagnosticCode.AmbiguousBinding_Kd) })]
    [InlineData("struct G<T> {origin a}\n    public let r: ref{a}/T\n    public init(x: ref{a}/T) => self.r = x\nfunc f() -> i32\n    let g = G.init($abort(\"x\"))\n    return 0\n", new[] { nameof(DiagnosticCode.UnboundTypeArgument_Kd) })]
    [InlineData(Optional + "func f() -> bool\n    var v: i32 = 1\n    let h = H2.init(.Some(v@ref))\n    v = 2\n    return h.has()\n", new[] { nameof(DiagnosticCode.ComparisonLoanConflict_Kd) })]
    [InlineData(Optional + "func g(q: ref/i32) -> H2{q}\n    let v: i32 = 1\n    return H2.init(.Some(v@ref))\n", new[] { nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) })]
    [InlineData(Optional + "func g(q: ref/i32) -> H2{q}\n    let v: i32 = 1\n    let h = H2.init(.Some(v@ref))\n    return h@move\n", new[] { nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) })]
    [InlineData(Optional + "func g(p: ref/i32) -> H2{p}\n    let v: i32 = 1\n    let h: H2{p} = H2.init(.Some(v@ref))\n    return h@move\n", new[] { nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) })]
    [InlineData(Invariant + "func g(p: ref/i32) -> U{p}\n    let v: i32 = 1\n    var w = v@ref\n    return U.init(.Some(w@uniq))\n", new[] { nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) })]
    [InlineData("struct H {origin a}\n    public let r: ref{a}/i32\n    public init(x: ref{a}/i32, y: i32) => self.r = x\nfunc f() -> i32\n    let h = H.init($abort(\"x\"), true)\n    return 0\n", new[] { nameof(DiagnosticCode.NoApplicableOverload_Kd) })]
    public void TheTwinsOfAnUnfixedOwnOriginSlotKeepTheirRecords(string body, string[] codes)
        => Assert.Equal(codes, DiagnosticCorpus.Check(body + Main).Diagnostics.Select(static x => x.Code));

    // SPEC 10.8.1, 10.8, 9.7 (PLAN G1516): Box's own inferred construction inside Box leaves T open and takes T' := T from its argument
    // part by part, though the member's `ref/Option<T>` is the constructor's pattern instance: alone (p4) and at the expected `Box<T>`
    // (t5-exp), both V and UnboundTypeArgument_Kd before (Q13 named class 1 acceptance moves). The I twins conflict at T' (10.8):
    // `ref/i32` against T (p4x) and `Option<i32>` against the expected T (t5-expx). PLAN G1569 (BU-294 (b), Q13 class 3 acceptance
    // moves, V, UnboundTypeArgument_Kd before): `v: ref/T` binds the slot to the enclosing T (own), first also at the expected `Box<T>`
    // (ownx, each init fixed again by its arity), and the expected `Box<T>` alone fills it (ownte, SPEC 10.8.1's direct match). The I
    // twin ownm keeps its record: the argument binds T' := T, so `Box<T>` does not fit `Box<i64>` (10.3, 12.3). Guards, unchanged:
    // nothing binds the slot (ownt), the bare-slot pattern (ownv), and an unrelated, an explicit and a `Self` construction (ownd).
    [Theory]
    [InlineData("own", "struct Box<T>\n    init(v: ref/T) => ()\n    init(v: ref/T, w: i32) => ()\n    func make(v: ref/T) -> i32\n        let b = Box.init(v)\n        return 0\n", "")]
    [InlineData("ownx", "struct Box<T>\n    init(v: ref/T) => ()\n    init(v: ref/T, w: i32) => ()\n    func make(v: ref/T) -> i32\n        let b: Box<T> = Box.init(v)\n        let c: Box<T> = Box.init(v, 2)\n        return 0\n", "")]
    [InlineData("ownte", "struct Box<T>\n    init(w: i32) => ()\n    func make(v: ref/T) -> i32\n        let b: Box<T> = Box.init(2)\n        return 0\n", "")]
    [InlineData("ownm", "struct Box<T>\n    init(v: ref/T) => ()\n    init(v: ref/T, w: i32) => ()\n    func make(v: ref/T) -> i32\n        let b: Box<i64> = Box.init(v)\n        return 0\n", "NoApplicableOverload_Kd: let b: Box<i64> = Box.init(v)")]
    [InlineData("ownt", "struct Box<T>\n    init(w: i32) => ()\n    func make(v: ref/T) -> i32\n        let b = Box.init(2)\n        return 0\n", "UnboundTypeArgument_Kd: let b = Box.init(2)")]
    [InlineData("ownv", "struct Box<T>\n    init(v: T) => ()\n    func make(v: T) -> i32\n        let b = Box.init(v@move)\n        return 0\n", "")]
    [InlineData("ownd", "struct Box<T>\n    init(v: ref/T) => ()\n    func make(v: ref/T, w: ref/i64) -> i32\n        let b = Box.init(w)\n        let c = Box<T>.init(v)\n        let d = Self.init(v)\n        return 0\n", "")]
    [InlineData("p4", "struct Box<T>\n    init(x: ref/Option<T>) => ()\n    func make(x: ref/Option<T>) -> i32\n        let b = Box.init(x)\n        return 0\n", "")]
    [InlineData("p4x", "struct Box<T>\n    init(x: ref/Option<T>, y: ref/T) => ()\n    func make(x: ref/Option<T>, n: ref/i32) -> i32\n        let b = Box.init(x, n)\n        return 0\n", "NoApplicableOverload_Kd: let b = Box.init(x, n)")]
    [InlineData("t5-exp", "struct Box<T>\n    init(x: ref/Option<T>) => ()\n    func make(x: ref/Option<T>) -> i32\n        let b: Box<T> = Box.init(x)\n        return 0\n", "")]
    [InlineData("t5-expx", "struct Box<T>\n    init(x: ref/Option<T>) => ()\n    func make(x: ref/Option<T>, n: ref/Option<i32>) -> i32\n        let b: Box<T> = Box.init(n)\n        return 0\n", "NoApplicableOverload_Kd: let b: Box<T> = Box.init(n)")]
    public void AnOwnConstructionMeetsItsSlotsPartByPart(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G1516]", program + Main, records);

    // SPEC 6.1, 9.7.2, 15.3.1 (PLAN G3681): a slot that the qualifier gives is no argument's to propose, also where it gives the declaration's own
    // Origin: `Self` holds the slots of the enclosing value, and a name below its container those of the container. The bare name leaves its own open.
    [Theory]
    [InlineData("self", "struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n    func m(self: ref/Self, r: ref/i32) -> i32\n        let z = Self.init(r)\n        return 0\n", "UnprovenOriginRelation_Kd: let z = Self.init(r)")]
    [InlineData("self-own", "struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n    func m(self: ref/Self, r: ref/i32) -> ref{self.at}/i32 => Self.init(self.item).item\n", "")]
    [InlineData("name", "struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n    func m(self: ref/Self, r: ref/i32) -> i32\n        let z = Cur.init(r)\n        return z.item\n", "")]
    [InlineData("enclosing", "struct Outer {origin o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public struct Own {origin w}\n        public let b: ref{w}/i32\n        public let z: ref{o}/i32\n        public init(b: ref{w}/i32, z: ref{o}/i32)\n            self.b = b\n            self.z = z\n    func mk(self: ref/Self, b: ref/i32, c: ref/i32) -> i32\n        let z = Own.init(b, c)\n        return 0\n", "UnprovenOriginRelation_Kd: let z = Own.init(b, c)")]
    [InlineData("enclosing-own", "struct Outer {origin o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public struct Own {origin w}\n        public let b: ref{w}/i32\n        public let z: ref{o}/i32\n        public init(b: ref{w}/i32, z: ref{o}/i32)\n            self.b = b\n            self.z = z\n    func mk(self: ref/Self, b: ref/i32, c: ref/i32) -> i32\n        let z = Own.init(b, self.r)\n        return 0\n", "")]
    [InlineData("written", "struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n    func m(self: ref/Self, r: ref/i32) -> i32\n        let z = Self{self.at}.init(r)\n        return 0\n", "UnprovenOriginRelation_Kd: let z = Self{self.at}.init(r)")]
    [InlineData("written-name", "struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n    func m(self: ref/Self, r: ref/i32) -> i32\n        let z = Cur{self.at}.init(r)\n        return 0\n", "UnprovenOriginRelation_Kd: let z = Cur{self.at}.init(r)")]
    [InlineData("written-own", "struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n    func m(self: ref/Self, r: ref/i32) -> ref{self.at}/i32 => Cur{self.at}.init(self.item).item\n", "")]
    [InlineData("written-foreign", "struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n    func m(self: ref/Self, r: ref/i32) -> i32\n        let z = Cur{r}.init(r)\n        return 0\n", "")]
    [InlineData("written-self-foreign", "struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n    func m(self: ref/Self, r: ref/i32) -> i32\n        let z = Self{r}.init(r)\n        return 0\n", "")]
    [InlineData("written-enclosing-foreign", "struct Outer {origin o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public struct Own {origin w}\n        public let b: ref{w}/i32\n        public let z: ref{o}/i32\n        public init(b: ref{w}/i32, z: ref{o}/i32)\n            self.b = b\n            self.z = z\n    func mk(self: ref/Self, b: ref/i32, c: ref/i32) -> i32\n        let z = Outer{c}.Own.init(b, c)\n        return 0\n", "")]
    public void AConstructionKeepsTheSlotsThatItsQualifierGives(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 6.5.2, 10.8, 10.8.1, 15.3.6, 15.6.4: a Case construction is solved as the constructor that it is like, and each row is read as both. What binds a slot
    // F gives its known call signature to the slots of S, and an argument that gives the construction its Type is no longer checked at the expected one
    // (10.5.1). What the constructed Type stores bounds its Origins, whether the Type argument is written, inferred or abstract, and so does what a callable that waited
    // beside it holds. A misfit is the Case's own record, a constructor's the call's.
    [Theory]
    [InlineData("name", "Job", "<T, F is Callable<() -> T>>", "", "F", "func five() -> i32 => 5\nfunc need<F is Callable<() -> i32>>(v: ref/Job<i32, F>) => ()\nfunc use()\n    let v = Job.«make»(five)\n    need(v@ref)\n", "", null)]
    [InlineData("name-i", "Job", "<T, F is Callable<() -> T>>", "", "F", "func five(n: i32) -> i32 => n\nfunc need<F is Callable<() -> i32>>(v: ref/Job<i32, F>) => ()\nfunc use()\n    let v = Job.«make»(five)\n    need(v@ref)\n", "NoApplicableOverload_Kd: let v = Job.«make»(five)", "UnsatisfiedConstraint_Kd")]
    [InlineData("closure", "Job", "<T, F is Callable<() -> T>>", "", "F", "func need<F is Callable<() -> i32>>(v: ref/Job<i32, F>) => ()\nfunc use(n: i32)\n    let g = func [n] () => n + 1\n    let v = Job.«make»(g@move)\n    need(v@ref)\n", "", null)]
    [InlineData("closure-i", "Job", "<T, F is Callable<() -> T>>", "", "F", "func need<F is Callable<() -> i32>>(v: ref/Job<i32, F>) => ()\nfunc use()\n    let g = func [] (n: i32) => n + 1\n    let v = Job.«make»(g@move)\n    need(v@ref)\n", "NoApplicableOverload_Kd: let v = Job.«make»(g@move)", "UnsatisfiedConstraint_Kd")]
    [InlineData("input", "Job", "<T, F is Callable<(T) -> i32>>", "", "F", "func twice(n: i32) -> i32 => n + n\nfunc need<F is Callable<(i32) -> i32>>(v: ref/Job<i32, F>) => ()\nfunc use()\n    let v = Job.«make»(twice)\n    need(v@ref)\n", "", null)]
    [InlineData("input-i", "Job", "<T, F is Callable<(T) -> i32>>", "", "F", "func twice(n: i32, m: i32) -> i32 => n + m\nfunc need<F is Callable<(i32) -> i32>>(v: ref/Job<i32, F>) => ()\nfunc use()\n    let v = Job.«make»(twice)\n    need(v@ref)\n", "NoApplicableOverload_Kd: let v = Job.«make»(twice)", "TypeMismatch_Kd")]
    [InlineData("below", "Job", "<T, F is Callable<(ref/T) -> i32>>", "", "F", "func size(n: ref/i32) -> i32 => 3\nfunc need<F is Callable<(ref/i32) -> i32>>(v: ref/Job<i32, F>) => ()\nfunc use()\n    let v = Job.«make»(size)\n    need(v@ref)\n", "", null)]
    [InlineData("below-i", "Job", "<T, F is Callable<(ref/T) -> i32>>", "", "F", "func size(n: i32) -> i32 => 3\nfunc need<F is Callable<(ref/i32) -> i32>>(v: ref/Job<i32, F>) => ()\nfunc use()\n    let v = Job.«make»(size)\n    need(v@ref)\n", "NoApplicableOverload_Kd: let v = Job.«make»(size)", "TypeMismatch_Kd")]
    [InlineData("larger", "Job", "<T, F is Callable<() -> T>>", "", "Option<F>", "func five() -> i32 => 5\nfunc need<F is Callable<() -> i32>>(v: ref/Job<i32, F>) => ()\nfunc use()\n    let v = Job.«make»(Option.Some(five))\n    need(v@ref)\n", "", null)]
    [InlineData("larger-i", "Job", "<T, F is Callable<() -> T>>", "", "Option<F>", "func five(n: i32) -> i32 => n\nfunc need<F is Callable<() -> i32>>(v: ref/Job<i32, F>) => ()\nfunc use()\n    let v = Job.«make»(Option.Some(five))\n    need(v@ref)\n", "NoApplicableOverload_Kd: let v = Job.«make»(Option.Some(five))", "UnsatisfiedConstraint_Kd")]
    [InlineData("borrow", "Job", "<T, F is Callable<() -> T>>", "", "F", "func result<T, F is Callable<() -> T>>(v: ref/Job<T, F>) -> Option<T> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p}/i32>\n    let g = func [p] () -> ref{p}/i32 => p\n    let v = Job.«make»(g@move)\n    return result(v@ref)\n", "", null)]
    [InlineData("borrow-i", "Job", "<T, F is Callable<() -> T>>", "", "F", "func result<T, F is Callable<() -> T>>(v: ref/Job<T, F>) -> Option<T> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{q}/i32>\n    let g = func [p] () -> ref{p}/i32 => p\n    let v = Job.«make»(g@move)\n    return result(v@ref)\n", "UnprovenOriginRelation_Kd: return result(v@ref)", null)]
    [InlineData("two", "Job", "<T, F is Callable<() -> T>, G is Callable<() -> T>>", "", "F, G", "func result<T, F is Callable<() -> T>, G is Callable<() -> T>>(v: ref/Job<T, F, G>) -> Option<T> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p and q}/i32>\n    let g = func [p] () -> ref{p}/i32 => p\n    let k = func [q] () -> ref{q}/i32 => q\n    let v = Job.«make»(g@move, k@move)\n    return result(v@ref)\n", "", null)]
    [InlineData("two-i", "Job", "<T, F is Callable<() -> T>, G is Callable<() -> T>>", "", "F, G", "func result<T, F is Callable<() -> T>, G is Callable<() -> T>>(v: ref/Job<T, F, G>) -> Option<T> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p}/i32>\n    let g = func [p] () -> ref{p}/i32 => p\n    let k = func [q] () -> ref{q}/i32 => q\n    let v = Job.«make»(g@move, k@move)\n    return result(v@ref)\n", "UnprovenOriginRelation_Kd: return result(v@ref)", null)]
    [InlineData("waiting", "Job", "<T, F is Callable<() -> T>, G is Callable<() -> T>>", "", "F, G", "func result<T, F is Callable<() -> T>, G is Callable<() -> T>>(v: ref/Job<T, F, G>) -> Option<T> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p}/i32>\n    let g = func [p] () -> ref{p}/i32 => p\n    let v = Job.«make»(g@move, func [p] () => p)\n    return result(v@ref)\n", "", null)]
    [InlineData("argument", "Job", "<T, F is Callable<() -> T>>", "", "F", "func five() -> i32 => 5\nfunc take<T, F is Callable<() -> T>>(v: Job<T, F>) => ()\nfunc use() => take(Job.«make»(five))\n", "", null)]
    [InlineData("argument-i", "Job", "<T, F is Callable<() -> T>>", "", "F", "func five() -> i32 => 5\nfunc take(v: Job<i32, () -> i32>) => ()\nfunc use() => take(Job.«make»(five))\n", "NoApplicableOverload_Kd: func use() => take(Job.«make»(five))", null)]
    [InlineData("layer", "Job", "<T> {origin o}", "ref{o}/T", "ref{o}/i32", "func mark<T>(v: ref/Job<T>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p and q}/i32>\n    let v = Job<ref{q}/i32>.«make»(p)\n    return mark(v@ref)\n", "", null)]
    [InlineData("pair", "Job", "<s/T> {origin o}\n    s is ref or uniq", "ref{o}/s/T", "ref{o}/i32", "func mark<s/T>(v: ref/Job<s/T>) -> Option<ref{v.o}/i32>\n    s is ref or uniq\n    return .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p and q}/i32>\n    let v = Job<ref{q}/i32>.«make»(p)\n    return mark(v@ref)\n", "", null)]
    [InlineData("payload", "Job", "<T> {origin o}", "ref{o}/T", "ref{o}/i32, T", "func mark<T>(v: ref/Job<T>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p and q}/i32>\n    let v = Job.«make»(p, q)\n    return mark(v@ref)\n", "", null)]
    [InlineData("beside-work", "Job", "<T, F is Callable<() -> i32>> {origin o}", "ref{o}/T", "ref{o}/i32, T, F", "func mark<T, F is Callable<() -> i32>>(v: ref/Job<T, F>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p and q}/i32>\n    let v = Job.«make»(p, q, func () -> i32 => 2)\n    return mark(v@ref)\n", "", null)]
    [InlineData("over-work", "Job", "<T, F is Callable<() -> i32>> {origin o}", "(ref{o}/T, ref{o}/F)", "ref{o}/i32, T, F", "func mark<T, F is Callable<() -> i32>>(v: ref/Job<T, F>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p and q}/i32>\n    let v = Job.«make»(p, q, func [q] () -> i32 => q@follow)\n    return mark(v@ref)\n", "", null)]
    [InlineData("work", "Job", "<F is Callable<() -> i32>> {origin o}", "ref{o}/F", "ref{o}/i32, F", "func mark<F is Callable<() -> i32>>(v: ref/Job<F>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p and q}/i32>\n    let v = Job.«make»(p, func [q] () -> i32 => q@follow)\n    return mark(v@ref)\n", "", null)]
    [InlineData("work-i", "Job", "<F is Callable<() -> i32>> {origin o}", "ref{o}/F", "ref{o}/i32, F", "func mark<F is Callable<() -> i32>>(v: ref/Job<F>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p}/i32>\n    let v = Job.«make»(p, func [q] () -> i32 => q@follow)\n    return mark(v@ref)\n", "UnprovenOriginRelation_Kd: return mark(v@ref)", null)]
    [InlineData("two-works", "Job", "<F is Callable<() -> i32>, G is Callable<() -> i32>> {origin o}", "(ref{o}/F, ref{o}/G)", "ref{o}/i32, F, G", "func mark<F is Callable<() -> i32>, G is Callable<() -> i32>>(v: ref/Job<F, G>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p and q}/i32>\n    let v = Job.«make»(p, func [p] () -> i32 => p@follow, func [q] () -> i32 => q@follow)\n    return mark(v@ref)\n", "", null)]
    [InlineData("two-works-i", "Job", "<F is Callable<() -> i32>, G is Callable<() -> i32>> {origin o}", "(ref{o}/F, ref{o}/G)", "ref{o}/i32, F, G", "func mark<F is Callable<() -> i32>, G is Callable<() -> i32>>(v: ref/Job<F, G>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p}/i32>\n    let v = Job.«make»(p, func [p] () -> i32 => p@follow, func [q] () -> i32 => q@follow)\n    return mark(v@ref)\n", "UnprovenOriginRelation_Kd: return mark(v@ref)", null)]
    [InlineData("near-work", "Job", "<F is Callable<() -> i32>> {origin o}", "ref{o}/F", "ref{o}/i32, F", "func mark<F is Callable<() -> i32>>(v: ref/Job<F>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32) -> i32\n    let near = 3\n    let v = Job.«make»(p, func [near@ref] () -> i32 => near)\n    return match mark(v@ref)\n        .Some(let m) => m@follow\n        .None => 0\n", "", null)]
    [InlineData("near-work-i", "Job", "<F is Callable<() -> i32>> {origin o}", "ref{o}/F", "ref{o}/i32, F", "func mark<F is Callable<() -> i32>>(v: ref/Job<F>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32) -> Option<ref{p}/i32>\n    let near = 3\n    let v = Job.«make»(p, func [near@ref] () -> i32 => near)\n    return mark(v@ref)\n", "UnsatisfiedOriginRelation_Kd: return mark(v@ref)", null)]
    [InlineData("later-work", "Job", "<F is Callable<() -> i32>> {origin o}", "ref{o}/F", "ref{o}/i32, F", "func mark<F is Callable<() -> i32>>(v: ref/Job<F>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32)\n    var n = 3\n    let v = Job.«make»(p, func [n@ref] () -> i32 => n)\n    let m = mark(v@ref)\n    n = 5\n", "", null)]
    [InlineData("later-work-i", "Job", "<F is Callable<() -> i32>> {origin o}", "ref{o}/F", "ref{o}/i32, F", "func mark<F is Callable<() -> i32>>(v: ref/Job<F>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32)\n    var n = 3\n    let v = Job.«make»(p, func [n@ref] () -> i32 => n)\n    n = 5\n    let m = mark(v@ref)\n", "ComparisonLoanConflict_Kd: n = 5", null)]
    [InlineData("numbers-work", "Job", "<T, F is Callable<() -> i32>> {origin o}", "ref{o}/F", "ref{o}/i32, T, T, F", "func mark<T, F is Callable<() -> i32>>(v: ref/Job<T, F>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p and q}/i32>\n    let near = 3\n    let v = Job.«make»(p, q, near@ref, func [q] () -> i32 => q@follow)\n    return mark(v@ref)\n", "", null)]
    [InlineData("literals-work", "Job", "<T, F is Callable<() -> i32>> {origin o}", "ref{o}/F", "ref{o}/i32, T, T, F", "func mark<T, F is Callable<() -> i32>>(v: ref/Job<T, F>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p and q}/i32>\n    let v = Job.«make»(p, 1, 2, func [q] () -> i32 => q@follow)\n    return mark(v@ref)\n", "", null)]
    [InlineData("nested", "Shelf.Job", "<T> {origin o}", "ref{o}/T", "ref{o}/i32", "func mark<T>(v: ref/Shelf.Job<T>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p and q}/i32>\n    let v = Shelf.Job<ref{q}/i32>.«make»(p)\n    return mark(v@ref)\n", "", null)]
    [InlineData("layer-i", "Job", "<T> {origin o}", "ref{o}/T", "ref{o}/i32", "func mark<T>(v: ref/Job<T>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p}/i32>\n    let v = Job<ref{q}/i32>.«make»(p)\n    return mark(v@ref)\n", "UnprovenOriginRelation_Kd: return mark(v@ref)", null)]
    [InlineData("pair-i", "Job", "<s/T> {origin o}\n    s is ref or uniq", "ref{o}/s/T", "ref{o}/i32", "func mark<s/T>(v: ref/Job<s/T>) -> Option<ref{v.o}/i32>\n    s is ref or uniq\n    return .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p}/i32>\n    let v = Job<ref{q}/i32>.«make»(p)\n    return mark(v@ref)\n", "UnprovenOriginRelation_Kd: return mark(v@ref)", null)]
    [InlineData("payload-i", "Job", "<T> {origin o}", "ref{o}/T", "ref{o}/i32, T", "func mark<T>(v: ref/Job<T>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p}/i32>\n    let v = Job.«make»(p, q)\n    return mark(v@ref)\n", "UnprovenOriginRelation_Kd: return mark(v@ref)", null)]
    [InlineData("beside-work-i", "Job", "<T, F is Callable<() -> i32>> {origin o}", "ref{o}/T", "ref{o}/i32, T, F", "func mark<T, F is Callable<() -> i32>>(v: ref/Job<T, F>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p}/i32>\n    let v = Job.«make»(p, q, func () -> i32 => 2)\n    return mark(v@ref)\n", "UnprovenOriginRelation_Kd: return mark(v@ref)", null)]
    [InlineData("over-work-i", "Job", "<T, F is Callable<() -> i32>> {origin o}", "(ref{o}/T, ref{o}/F)", "ref{o}/i32, T, F", "func mark<T, F is Callable<() -> i32>>(v: ref/Job<T, F>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p}/i32>\n    let v = Job.«make»(p, q, func [q] () -> i32 => q@follow)\n    return mark(v@ref)\n", "UnprovenOriginRelation_Kd: return mark(v@ref)", null)]
    [InlineData("nested-i", "Shelf.Job", "<T> {origin o}", "ref{o}/T", "ref{o}/i32", "func mark<T>(v: ref/Shelf.Job<T>) -> Option<ref{v.o}/i32> => .None\nfunc use(p: ref/i32, q: ref/i32) -> Option<ref{p}/i32>\n    let v = Shelf.Job<ref{q}/i32>.«make»(p)\n    return mark(v@ref)\n", "UnprovenOriginRelation_Kd: return mark(v@ref)", null)]
    [InlineData("abstract", "Job", "<T> {origin o}", "ref{o}/T", "ref{o}/i32", "func use<T>(p: ref/i32, q: ref/T) -> i32\n    let v = Job<T>.«make»(p)\n    return 0\n", "", null)]
    public void ACaseIsSolvedAsTheConstructorThatItIsLike(string form, string path, string slots, string stored, string inputs, string use, string records, string? @case)
    {
        var parts = inputs.Split(", ");
        (string Case, string Field, string Value) kept = stored.Length == 0 ? (string.Empty, string.Empty, string.Empty) : ($"    Kept({stored})\n", $"    public let s: Option<{stored}>\n", "        self.s = .None\n");
        var structure = $"struct Job{slots}\n{kept.Field}{string.Concat(parts.Select((x, i) => $"    public let x{i}: {x}\n"))}    public init({string.Join(", ", parts.Select((x, i) => $"x{i}: {x}"))})\n{kept.Value}{string.Concat(parts.Select((_, i) => $"        self.x{i} = x{i}@move\n"))}";
        foreach (var (type, name, expected) in new[] { (structure, "init", records), ($"enum Job{slots}\n{kept.Case}    Made({inputs})\n", "Made", @case is null ? records : @case + records[records.IndexOf(':')..]) })
        {
            var declared = path == "Job" ? type : "struct Shelf {origin w}\n    public let at: ref{w}/i32\n    public " + type.TrimEnd('\n').Replace("\n", "\n    ", StringComparison.Ordinal) + "\n";
            CompilationTestHelper.AssertRecordsAtLines($"{form} {name}", declared + use.Replace("«make»", name, StringComparison.Ordinal) + Main, expected.Replace("«make»", name, StringComparison.Ordinal));
        }
    }

    // SPEC 10.5.1, 10.8, 10.8.1 (PLAN G527): the fixed-binding check gives a completed waiting argument the context its completion used:
    // a waiting callable the fixed expected call signature S, every other part (a contextual Case) its instantiated parameter Type, so
    // waiting alone never rejects the single constructor (ConstructorSelectionChanged_Kd before, the first ten rows, the ninth at a
    // literal's default, the tenth a write to a borrowed payload's local after which the construction is not used: SPEC 15.6, its Loan is
    // not live). Guards: a Closure at a common Function Type and at a Callable slot F, which keep S, and the explicit construction.
    [Theory]
    [InlineData(Paired + "func g() -> i32\n    let n: i32 = 1\n    let x = Gc.init(n, .None)\n    return 0\n")]
    [InlineData(Paired + "func g(q: ref/i32) -> i32\n    let x = Gc.init(q, .Some(q))\n    return 0\n")]
    [InlineData(Paired + "func g() -> i32\n    let n: i32 = 1\n    let x = Gc.init(n, .Some(n))\n    return 0\n")]
    [InlineData(Paired + "func g(n: i32) -> Gc<i32>\n    return Gc.init(n, .None)\n")]
    [InlineData(TwoSlots + "func g(q: ref/i32) -> G2<i32>{a: q, b: q}\n    return G2.init(q, .Some(q))\n")]
    [InlineData(TwoSlots + "func g(q: ref/i32) -> i32\n    let x = G2.init(q, .Some(q))\n    return 0\n")]
    [InlineData(TwoSlots + "func g(q: ref/i32) -> G2<i32>{a: q, b: q}\n    return G2.init(q, .None)\n")]
    [InlineData(TwoSlots + "func g(q: ref/i32) -> i32\n    let x: G2<i32>{a: origin tA, b: origin tB} = G2.init(q, .Some(q))\n    return 0\n")]
    [InlineData(Paired + "func g() -> i32\n    let x = Gc.init(1, .None)\n    return 0\n")]
    [InlineData(TwoSlots + "func g(q: ref/i32) -> i32\n    var v: i32 = 1\n    let x = G2.init(q, .Some(v@ref))\n    v = 2\n    return 0\n")]
    [InlineData("struct Gf<T>\n    public let t: T\n    public let k: i32\n    public init(x: T, f: () -> i32)\n        self.t = x@move\n        self.k = f()\nfunc g() -> i32\n    let n: i32 = 1\n    let x = Gf.init(n, func () -> i32 => 2)\n    return 0\n")]
    [InlineData("struct B<F is Callable<() -> i32>>\n    public let f: F\n    public init(f: F)\n        self.f = f@move\nfunc g() -> i32\n    let b = B.init(func () => 1)\n    return 0\n")]
    [InlineData(Paired + "func g() -> i32\n    let n: i32 = 1\n    let x = Gc<i32>.init(n, .None)\n    return 0\n")]
    public void AWaitingArgumentKeepsItsContextAtTheFixedConstruction(string body)
    {
        var check = DiagnosticCorpus.Check(body + Main);
        Assert.True(check.Accepted, string.Join("\n", check.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 10.4, 10.8, 10.8.1 (PLAN G527): the invalid twins keep their records: a slot only a waiting Case could fix is the inference
    // boundary, two constructors that a waiting Case cannot tell apart are ambiguous, SPEC 10.8.1's changed selection stays one beside a
    // waiting `.None`, and a payload that does not fit the instantiated parameter Type is its own mismatch. SPEC 15.6, 15.6.2: a write to a
    // local whose Loan the constructed local holds through a payload, borrowed (`v@ref`) or adapted (`n` at `ref/`), conflicts when the
    // payload is read later (accepted with no record before, as the explicit `G2<i32>.init` gives); the other Field, `x.r`, may be read.
    [Theory]
    [InlineData("struct Gu<T, U>\n    public let t: T\n    public let o: Option<U>\n    public init(x: T, o: Option<U>)\n        self.t = x@move\n        self.o = o@move\nfunc g() -> i32\n    let n: i32 = 1\n    let x = Gu.init(n, .None)\n    return 0\n", new[] { nameof(DiagnosticCode.UnboundTypeArgument_Kd) })]
    [InlineData("struct W<T>\n    public let t: T\n    public init(x: T, o: Option<T>)\n        self.t = x@move\n    public init(x: T, o: Option<i64>)\n        self.t = x@move\nfunc g() -> i32\n    let n: i32 = 1\n    let w = W.init(n, .None)\n    return 0\n", new[] { nameof(DiagnosticCode.AmbiguousBinding_Kd) })]
    [InlineData("struct V<T>\n    public let k: i32\n    public init(x: ref/i32, y: ref/T, o: Option<T>)\n        self.k = 0\n    public init(x: ref/T, y: ref/T, o: Option<T>)\n        self.k = 1\nfunc g(x: ref/ref/i32, y: ref/i32) -> i32\n    let c = V.init(x, y, .None)\n    return 0\n", new[] { nameof(DiagnosticCode.ConstructorSelectionChanged_Kd) })]
    [InlineData(Paired + "func g() -> i32\n    let n: i32 = 1\n    let x = Gc.init(n, .Some(true))\n    return 0\n", new[] { nameof(DiagnosticCode.NoApplicableOverload_Kd) })]
    [InlineData(TwoSlots + "func g(q: ref/i32) -> i32\n    var v: i32 = 1\n    let x = G2.init(q, .Some(v@ref))\n    v = 2\n    let k = x.s\n    return 0\n", new[] { nameof(DiagnosticCode.ComparisonLoanConflict_Kd) })]
    [InlineData(TwoSlots + "func g(q: ref/i32) -> i32\n    var n: i32 = 1\n    let x = G2.init(q, .Some(n))\n    n = 2\n    let k = x.s\n    return 0\n", new[] { nameof(DiagnosticCode.ComparisonLoanConflict_Kd) })]
    public void TheTwinsOfAWaitingArgumentAtTheFixedConstructionKeepTheirRecords(string body, string[] codes)
        => Assert.Equal(codes, DiagnosticCorpus.Check(body + Main).Diagnostics.Select(static x => x.Code));

    // SPEC 10.1, 10.2.1, 10.8.1 (PLAN G680): the fixed-binding check reads the selected constructor's verdict as the selection's other
    // re-checks do (AsSelected): a clause refuted only after the Literal's default, the constructor's or the struct's, is the selected
    // call's record at the call, never a changed selection (ConstructorSelectionChanged_Kd before; NoApplicableOverload_Kd on dev
    // 47849280f). The struct's clause also fails the uses of the call's result Type, records of the same code (dependent, DECISIONS Q13
    // rule W). The valid twins hold after the default.
    [Theory]
    [InlineData("struct Box<T>\n    public var tag: i32 = 0\n    public init(value: T)\n        T is PrimitiveInteger\n        self.tag = 1\nfunc g() -> ()\n    let box = Box.init(1.5)\n", nameof(DiagnosticCode.UnsatisfiedConstraint_Kd))]
    [InlineData("struct Box<T is PrimitiveInteger>\n    public var tag: i32 = 0\n    public init(value: T) => self.tag = 1\nfunc g() -> ()\n    let box = Box.init(1.5)\n", nameof(DiagnosticCode.UnsatisfiedConstraint_Kd))]
    [InlineData("struct Box<T>\n    public var tag: i32 = 0\n    public init(value: T)\n        T is PrimitiveInteger\n        self.tag = 1\nfunc g() -> ()\n    let box = Box.init(1)\n", null)]
    [InlineData("struct Box<T is PrimitiveInteger>\n    public var tag: i32 = 0\n    public init(value: T) => self.tag = 1\nfunc g() -> ()\n    let box = Box.init(1)\n", null)]
    public void AClauseRefutedAfterTheDefaultIsTheFixedConstructionsRecord(string body, string? code)
    {
        var source = body + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty)).ToArray();
        Assert.Equal(code is null ? [] : new[] { code }, errors.Select(static x => x.Code).Distinct().ToArray());
        if (code is not null)
        {
            Assert.Contains((code, "Box.init(1.5)"), errors);
        }
    }

    // SPEC 10.8.1 (DECISIONS R7-M181): the fixed-binding query's outcome on each construction: completion, the Failures, the
    // construction Types and the records (Code, Label, Note). tw-g944-fb (PLAN G944): the premises over T state `U is Eats<ref{q}/i32>` for every
    // Origin of a selection (SPEC 10.1; the owner's O-1228 (A)), so the query answers as the first selection does.
    [Theory]
    [InlineData("struct Box<T>\n    public init(value: T) => ()\nlet n: i32 = 42\nlet box = Box.init(n)", true, "", "Box<i32>:25", "")]
    [InlineData("struct Box<T>\n    public init(value: T, extra: i32 = 0) => ()\nlet n: i32 = 42\nlet box = Box.init(n)", true, "", "Box<i32>:25", "")]
    [InlineData("struct Box<T>\n    public init(value: T) => ()\nlet box = Box.init(42)", true, "", "Box<i32>:25", "")]
    [InlineData("struct Box<T>\n    public init(value: T) => ()\nlet box = Box.init(func () => 42)", true, "", "Box<closure () -> i32>:25", "")]
    [InlineData("struct C<T>\n    public init(x: ref/i32, y: ref/T) => ()\n    public init(x: ref/T, y: ref/T) => ()\nlet n: i32 = 42\nlet r = n@ref\nlet c = C.init(r@ref, n@ref)", false, "ConstructorSelectionChanged", "", "ConstructorSelectionChanged_Kd|Rechecking the original constructor group with C<i32> does not preserve the selected declaration|The original constructor group, including inference-rejected candidates, no longer has the same unique Best Candidate when the construction Type is fixed (SPEC 10.8)")]
    [InlineData("struct C<T>\n    public init(value: (T, i32), code: i32) => ()\n    public init(value: ref/(i64, T), name: string) => ()\nlet x: (i64, i32) = (1, 2)\nlet c = C.init(x, 0)", false, "UnprovenAcquisitionCorrelation", "", "UnprovenAcquisitionCorrelation_Kd|The required correlation for 'T' is not established across the corresponding candidates|The group contract is checked before applicability filtering; independent inputs and fixed bindings do not establish the required shared acquisition (SPEC 7.4)")]
    [InlineData(UnknownPremise + "Box.init(value@move, other@move)\n    return box.tag", true, "", "Box<U, U>:56", "")]
    [InlineData("struct V<T, S>\n    public let k: i32\n    public init(x: ref/i32, y: ref/T, s: ref/S)\n        self.k = 0\n    public init(x: ref/T, y: ref/T, s: ref/S)\n        S is Equatable\n        self.k = 1\nfunc g<U>(x: ref/ref/i32, y: ref/i32, u: ref/U) -> i32\n    let c = V.init(x, y, u)\n    return 0\nlet z = 0", false, "ConstructorSelectionChanged", "", "ConstructorSelectionChanged_Kd|Rechecking the original constructor group with V<i32, U> does not preserve the selected declaration|The original constructor group, including inference-rejected candidates, no longer has the same unique Best Candidate when the construction Type is fixed (SPEC 10.8)")]
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nstruct Pick<s2/U, t2/W, X>\n    s2 is owner or ref\n    t2 is owner or ref\n    public init {origin q} (a: s2{q}/U, b: t2{q}/W, c: ref{q}/i32, m: ref/i32, n: ref/X) => ()\n    public init {origin q} (a: s2{q}/U, b: t2{q}/W, c: ref{q}/i32, m: ref/X, n: ref/X, d: i32 = 0)\n        U is Eats<ref{q}/i32>\n        ()\n\nfunc k<s/T, t/V> {origin e, origin l1, origin l2} (p: ref{e}/i32, x: s{l1}/T, w: t{l2}/V, y: ref{e}/s{l2}/i32, mm: ref/ref/i32, nn: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref{e}/i32>\n    T is Eats<ref{e and l2}/i32>\n    T is Eats<ref{e and l1 and l2}/i32>\n    let r = Pick.init(x@move, w@move, p, mm, nn)\n    return 0\n", true, "", "Pick<s/T, t/V, i32>:144", "")]
    public void TheFixedBindingQueryKeepsTheseRecords(string source, bool complete, string failures, string constructions, string records)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(complete, c.Binding.Result.IsComplete);
        Assert.Equal(failures, string.Join(' ', c.Binding.Issues.Select(static x => x.Failure)));
        Assert.Equal(constructions, string.Join(' ', Constructions(c)));
        c.Binding.ReportDiagnostics();
        Assert.Equal(records, string.Join("\n", TestDiagnostics.Of(c).Select(static x => $"{x.Code}|{x.Label}|{x.Note}")));

        static string[] Constructions(Compilation compilation)
            => KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<InvocationKoto>().Where(x => x.CallOf()?.Target.Declaration is FunctionKoto { IsConstructor: true })
                .Select(x => Binding.DiagnosticTypeName(x.CallOf()!.DeclaringType!) + ":" + x.CallOf()!.Target.Declaration.Span.Start).ToArray();
    }

    // SPEC 8.3.3: the fixed construction defers on an Unknown premise only as the first selection does, so the plain init, still
    // strictly best with the conditional one ranked as applicable, is kept, as with the written Type.
    [Theory]
    [InlineData("Box")]
    [InlineData("Box<U, U>")]
    public void AnUnknownPremiseThatCannotAffectTheSelectionKeepsTheConstruction(string type)
    {
        var c = CompilationTestHelper.ParseSuccess(UnknownPremise + type + ".init(value@move, other@move)\n    return box.tag");
        Assert.True(c.Bind().IsComplete);
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single(x => x.CallOf()?.Target.Declaration is FunctionKoto { IsConstructor: true });
        Assert.Equal(2, ((FunctionKoto)call.CallOf()!.Target.Declaration).Parameters.Count);
    }

    [Fact]
    public void InferredConcreteClosureExecutesWithoutErasure()
        => ScalarEmissionTest.EmitFixture("ConstructorClosureInference", Box + "let box = Box.init(func (value: i32) => value + 1)\nrequire box.value(41) == 42 else => $abort(\"closure\")\nConsole.writeLine(\"ok\")", "ok\n");

    [Fact]
    [Trait("Purpose", "Allocation")]
    public void WarmInferredConstructionReusesEveryPhase()
    {
        var c = MinimalEmissionTest.Analyze(Box + "let box = Box.init(42)\nrequire box.value == 42 else => $abort(\"construction\")");
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        c.Binding.CheckStartup(OutputKind.Application);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }
}
