// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public partial class EnumLocalOriginTest
{
    private const string Paths = "contract L\n    associate View\nstruct Outer {origin o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public enum G<T>\n        No\n        Som(T, ref{o}/i32)\n    public enum W {origin w}\n        Both(ref{o}/i32, ref{w}/i32)\n" +
        "    public open struct Bs\n        public let q: ref{o}/i32\n        public init(q: ref{o}/i32) => self.q = q\n        public enum E3\n            No\n            So(ref{o}/i32)\n    public group Helpers\n        public enum E2\n            No\n            So(ref{o}/i32)\n" +
        "    public enum J\n        None\n        F((ref{o}/i32) -> ref{o}/i32)\n    public enum E\n        None\n        Some(ref{o}/i32)\n";

    private const string Bases = "struct Outer {origin o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public open struct B9\n        public init() => ()\n        public struct X\n            public init() => ()\n            public enum Ex\n                No\n                Go(ref{o}/i32)\n" +
        "        public group Gp\n            public enum E8\n                No\n                So(ref{o}/i32)\n        public enum G9<T>\n            No\n            Som(T, ref{o}/i32)\n        public enum E9\n            No\n            So(ref{o}/i32)\n";

    private const string Derived = "open struct D {origin d} : Outer{d}.B9\n    public init() : base() => ()\n";

    private const string Slots = "struct A {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public open struct Bp {origin b} : Outer{b}.B9\n        public init() : base() => ()\n    public open struct Bo {origin b} : Outer{a}.B9\n        public let r: ref{b}/i32\n        public init(r: ref{b}/i32) : base() => self.r = r\n";

    private const string Clauses = "contract L\n    associate View\nstruct Outer {origin o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public enum C {origin w}\n        origin o outlives w\n        None\n        Two(ref{o}/i32, ref{w}/i32)\n        One(ref{w}/i32)\n    public enum D {origin w}\n        origin w outlives o\n        origin o outlives w\n        None\n        One(ref{w}/i32)\n    public enum M {origin w}\n        None\n        Mut(uniq{w}/ref{o}/i32)\n    public enum N {origin w}\n        None\n        In(ref{o}/ref{w}/i32)\n";

    [Theory]
    [InlineData("let n = 7\nlet value: Option<ref/i32> = .Some(n@ref)")]
    [InlineData("struct Item\n    public let id: i32 = 7\nlet owner = Kimi.Intrinsics.makeObj(Item.init())\nlet value: Option<objref/Item> = .Some(owner)")]
    [InlineData("let n = 7\nlet value: Option<(ref/i32, i32)> = .Some((n@ref, 9))")]
    [InlineData("enum Pair<T>\n    Both(T, T)\nlet a = 7\nlet b = 9\nlet value: Pair<ref/i32> = .Both(a@ref, b@ref)")]
    public void LocalAnnotationsInferTheAcquiredPayloadOrigins(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("let n = 7\nlet value: Option<ref{static}/i32> = .Some(n@ref)")]
    [InlineData("func bad(n: ref/i32) -> Option<ref{static}/i32> => .Some(n)")]
    public void PublishedAndExplicitOriginsRemainFixed(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified); // R7-O1 H: the analysis rejects it (A5's record; Binding judges no body relation, F-H1-5).
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void InferredObjectPayloadKeepsItsOwnerWithoutAllocation()
    {
        const string Source = "struct Item\n    public let id: i32 = 7\n    drop => Console.writeLine(\"drop\")\nlet owner = Kimi.Intrinsics.makeObj(Item.init())\nlet value: Option<objref/Item> = .Some(owner)\nmatch value@copy\n    .Some(let view)\n        require view.id == 7 else => $abort(\"view\")\n    .None => $abort(\"missing\")";
        NativeAllocationAudit.WriteFixture("EnumLocalOriginObject", Source, 1, 1, 20, "drop\n");
    }

    [Fact]
    public void InferredPayloadRetainsTheLoan()
    {
        var c = MinimalEmissionTest.Analyze("struct Item\n    public let id: i32 = 7\nlet owner = Kimi.Intrinsics.makeObj(Item.init())\nlet value: Option<objref/Item> = .Some(owner)\nlet moved = owner@move\nmatch value@copy\n    .Some(let view)\n        require view.id == 7 else => $abort(\"view\")\n    .None => $abort(\"missing\")");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Problems, x => x.Code.IsLoanConflict());
        Assert.DoesNotContain(c.Problems, x => x.Code == DiagnosticCode.Unsupported_Kd);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void RebindingReusesTheInferenceAndAcquisitionPlan()
    {
        const string Source = "let n = 7\nlet value: Option<ref/i32> = .Some(n@ref)\nmatch value\n    .Some(let view)\n        require view == 7 else => $abort(\"view\")\n    .None => $abort(\"missing\")";
        var c = MinimalEmissionTest.Analyze(Source);
        var expected = CompilationTestHelper.WriteIr(c);
        ScalarEmissionTest.WriteFixture("EnumLocalOriginScalar", expected, string.Empty);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid);
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Equal(expected, CompilationTestHelper.WriteIr(c));
    }

    [Fact]
    public void BorrowedObjectViewReceiverUsesItsStoredReference()
    {
        var c = MinimalEmissionTest.Analyze("struct Item\n    public let id: i32 = 7\nlet owner = Kimi.Intrinsics.makeObj(Item.init())\nlet value = Option.Some(owner@objref)\nmatch value\n    .Some(let view)\n        require view.id == 7 else => $abort(\"view\")\n    .None => $abort(\"missing\")");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(new StringWriter()), MinimalEmissionTest.Describe(c));
    }

    // SPEC 6.5.2, 9.7.2, 15.4.4 (PLAN G3680): a Case takes the Origins of the Containers that enclose its enum from its path, however the path
    // names them; the payload has to bear them, and nothing infers them anew.
    [Theory]
    [InlineData("path", Paths + "func f(x: ref/i32) -> i32\n    let e = Outer{static}.E.Some(x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = Outer{static}.E.Some(x)")]
    [InlineData("generic", Paths + "func f(x: ref/i32) -> i32\n    let e = Outer{static}.G.Som(1, x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = Outer{static}.G.Som(1, x)")]
    [InlineData("opened", "alias (Outer{static})\n" + Paths + "func f(x: ref/i32) -> i32\n    let e = E.Some(x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = E.Some(x)")]
    [InlineData("alias", "alias H => Outer{static}.Helpers\n" + Paths + "func f(x: ref/i32) -> i32\n    let e = H.E2.So(x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = H.E2.So(x)")]
    [InlineData("associated", Paths + "struct S1\n    Self is L\n    associate L.View is Outer{static}.E\nfunc f(x: ref/i32) -> i32\n    let e = S1.View.Some(x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = S1.View.Some(x)")]
    [InlineData("constraint", Paths + "func f<T>(t: ref/T, x: ref/i32) -> i32\n    T is L\n    T.View is Outer{static}.E\n    let e = T.View.Some(x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = T.View.Some(x)")]
    [InlineData("base", Paths + "open struct D : Outer{static}.Bs\n    public init(q: ref{static}/i32) : base(q) => ()\nfunc f(x: ref/i32) -> i32\n    let e = D.E3.So(x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = D.E3.So(x)")]
    [InlineData("base-of-base", Paths + "open struct D : Outer{static}.Bs\n    public init(q: ref{static}/i32) : base(q) => ()\nstruct D2 : D\n    public init(q: ref{static}/i32) : base(q) => ()\nfunc f(x: ref/i32) -> i32\n    let e = D2.E3.So(x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = D2.E3.So(x)")]
    [InlineData("inside", Paths + "    public func mk(x: ref/i32) -> i32\n        let e = E.Some(x)\n        return 0\n()", "UnprovenOriginRelation_Kd: let e = E.Some(x)")]
    [InlineData("self", Paths + "        public func mk(x: ref/i32) -> i32\n            let e = Self.Some(x)\n            return 0\n()", "UnprovenOriginRelation_Kd: let e = Self.Some(x)")]
    [InlineData("result", Paths + "func f(x: ref/i32, y: ref/i32) -> Outer{x}.E\n    return Outer{y}.E.None\n()", "UnprovenOriginRelation_Kd: return Outer{y}.E.None")]
    [InlineData("own-slot", Paths + "func f(x: ref/i32, y: ref/i32) -> i32\n    let e = Outer{y}.W.Both(x, y)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = Outer{y}.W.Both(x, y)")]
    [InlineData("argument", "alias (Outer{static})\n" + Paths + "func use<T>(v: T) -> i32 => 0\nfunc f(x: ref/i32) -> i32 => use(E.Some(x))\n()", "UnprovenOriginRelation_Kd: func f(x: ref/i32) -> i32 => use(E.Some(x))")]
    [InlineData("assigned", Paths + "func f(x: ref/i32, y: ref/i32) -> i32\n    var e: Outer{x}.E = Outer{x}.E.None\n    e = Outer.E.Some(y)\n    return 0\n()", "UnprovenOriginRelation_Kd: e = Outer.E.Some(y)")]
    [InlineData("local", "alias (Outer{static})\n" + Paths + "func f(x: ref/i32) -> i32\n    let n = 3\n    let e = E.Some(n@ref)\n    return 0\n()", "UnsatisfiedOriginRelation_Kd: let e = E.Some(n@ref)")]
    [InlineData("derived", Bases + Derived + "func f(x: ref/i32, y: ref/i32) -> i32\n    let e = D{x}.E9.So(y)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = D{x}.E9.So(y)")]
    [InlineData("derived-static", Bases + "open struct D {origin d} : Outer{static}.B9\n    public init() : base() => ()\nfunc f(x: ref/i32) -> i32\n    let e = D.E9.So(x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = D.E9.So(x)")]
    [InlineData("derived-nested", Bases + Derived + "func f(x: ref/i32, y: ref/i32) -> i32\n    let e = D{x}.X.Ex.Go(y)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = D{x}.X.Ex.Go(y)")]
    [InlineData("derived-self", Bases + Derived + "    public func mk(v: ref/i32) -> i32\n        let e = Self.E9.So(v)\n        return 0\n()", "UnprovenOriginRelation_Kd: let e = Self.E9.So(v)")]
    [InlineData("one-open", Bases + Slots + "func f(x: ref/i32, y: ref/i32) -> i32\n    let e = A{x}.Bo.E9.So(y)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = A{x}.Bo.E9.So(y)")]
    [InlineData("one-open-inside", Bases + Slots + "    public func m(v: ref{a}/i32, w: ref/i32) -> i32\n        let e = Bo.E9.So(w)\n        return 0\n()", "UnprovenOriginRelation_Kd: let e = Bo.E9.So(w)")]
    [InlineData("own-parameter", Bases + "    public struct Dn {origin n} : B9\n        public let u: ref{n}/i32\n        public init(u: ref{n}/i32) : base() => self.u = u\n    public func m(v: ref{o}/i32, w: ref/i32) -> i32\n        let e = Dn.E9.So(w)\n        return 0\n()", "UnprovenOriginRelation_Kd: let e = Dn.E9.So(w)")]
    [InlineData("constraint-result", Paths + "func f<T>(x: ref{origin p}/i32, y: ref{origin q}/i32, g: (ref{p}/i32) -> ref{p}/i32) -> Outer{q}.J\n    origin p outlives q\n    T is L\n    T.View is Outer{p}.J\n    let e: Outer.J = T.View.F(g@move)\n    return e@move\n()", "UnprovenOriginRelation_Kd: return e@move")]
    [InlineData("clause-own-payload", Clauses + "func f<T>(t: ref/T, x: ref{origin p}/i32, y: ref{origin q}/i32) -> ref{p}/i32\n    origin p outlives q\n    T is L\n    T.View is Outer{p}.C{q}\n    let e = T.View.One(y)\n    match e\n        .Two(_, let b) => return b\n        .One(let b) => return b\n        .None => return x\n()", "UnprovenOriginRelation_Kd: .Two(_, let b) => return b | UnprovenOriginRelation_Kd: .One(let b) => return b")]
    [InlineData("clause-open", Clauses + "func f(x: ref{origin p}/i32, y: ref{origin q}/i32) -> ref{p}/i32\n    origin p outlives q\n    let e = Outer.C.Two(x, y)\n    match e\n        .Two(_, let b) => return b\n        .One(let b) => return b\n        .None => return x\n()", "UnprovenOriginRelation_Kd: .Two(_, let b) => return b | UnprovenOriginRelation_Kd: .One(let b) => return b")]
    [InlineData("clause-open-own-payload", Clauses + "func f(x: ref{origin p}/i32, y: ref{origin q}/i32) -> ref{p}/i32\n    origin p outlives q\n    let e = Outer.C.One(y)\n    match e\n        .Two(_, let b) => return b\n        .One(let b) => return b\n        .None => return x\n()", "UnprovenOriginRelation_Kd: .Two(_, let b) => return b | UnprovenOriginRelation_Kd: .One(let b) => return b")]
    [InlineData("clause-unrelated", Clauses + "func f(x: ref{origin p}/i32, y: ref{origin q}/i32) -> ref{q}/i32\n    let e = Outer{p}.C.Two(x, y)\n    match e\n        .Two(_, let b) => return b\n        .One(_) => return y\n        .None => return y\n()", "UnprovenOriginRelation_Kd: .Two(_, let b) => return b")]
    [InlineData("clause-loan", Clauses + "func use<T>(t: T) -> i32 => 0\nfunc f(x: ref{origin p}/i32) -> i32\n    var n = 1\n    n = 2\n    let e = Outer.C.Two(x, n@ref)\n    n = 3\n    return use(e@move) + n\n()", "ComparisonLoanConflict_Kd: n = 3")]
    [InlineData("payload-formation", Clauses + "func f(x: ref{origin q}/ref{origin p}/i32) -> i32\n    let e = Outer{p}.N.In(x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = Outer{p}.N.In(x)")]
    public void ACaseTakesItsPathsOrigins(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // The counterparts: a slot that the path leaves open, below a base clause too, is inferred from the payload; a Pattern takes its slots from
    // the matched Type. What the enum's clauses and payloads say of an enclosing Origin bounds the enum's own at the path's Origin (PLAN G3707).
    [Theory]
    [InlineData("path", Paths + "func f(x: ref{static}/i32) -> i32\n    let e = Outer{static}.E.Some(x)\n    return 0\n()")]
    [InlineData("open", Paths + "func f(x: ref/i32) -> i32\n    let e = Outer.E.Some(x)\n    return 0\n()")]
    [InlineData("open-local", Paths + "func f(x: ref/i32) -> i32\n    let n = 3\n    let e = Outer.E.Some(n@ref)\n    return 0\n()")]
    [InlineData("result", Paths + "func f(x: ref/i32, y: ref/i32) -> Outer{x}.E\n    return Outer.E.Some(x)\n()")]
    [InlineData("shorter", Paths + "func f(x: ref/i32, y: ref/i32) -> Outer{y}.E\n    origin x outlives y\n    return Outer{y}.E.Some(x)\n()")]
    [InlineData("pattern", "alias (Outer{static})\n" + Paths + "func f(e: Outer{x}.E, x: ref/i32) -> i32 => match e\n    E.Some(let v) => v\n    E.None => 0\n()")]
    [InlineData("constraint", Paths + "func f<T>(g: (ref{p}/i32) -> ref{p}/i32) -> Outer{origin p}.J\n    T is L\n    T.View is Outer{p}.J\n    let e: Outer.J = T.View.F(g@move)\n    return e@move\n()")]
    [InlineData("derived", Bases + Derived + "func f(x: ref{origin p}/i32) -> i32\n    let e = D.E9.So(x)\n    return 0\n()")]
    [InlineData("derived-twice", Bases + Derived + "open struct D2 {origin c} : D{c}\n    public init() : base() => ()\nfunc f(x: ref{origin p}/i32) -> i32\n    let e = D2.E9.So(x)\n    return 0\n()")]
    [InlineData("derived-group", Bases + Derived + "func f(x: ref{origin p}/i32) -> i32\n    let e = D.Gp.E8.So(x)\n    return 0\n()")]
    [InlineData("derived-nested", Bases + Derived + "func f(x: ref{origin p}/i32) -> i32\n    let e = D.X.Ex.Go(x)\n    return 0\n()")]
    [InlineData("derived-generic", Bases + Derived + "func f(x: ref{origin p}/i32) -> i32\n    let e = D.G9.Som(1, x)\n    return 0\n()")]
    [InlineData("derived-inside", Bases + Derived + "    public func mk(v: ref/i32) -> i32\n        let e = D.E9.So(v)\n        return 0\n()")]
    [InlineData("derived-meet", Bases + "open struct D {origin d, origin u} : Outer{d and u}.B9\n    public let t: ref{u}/i32\n    public init(t: ref{u}/i32) : base() => self.t = t\nfunc f(x: ref{origin p}/i32) -> i32\n    let e = D.E9.So(x)\n    return 0\n()")]
    [InlineData("derived-argument", Bases + Derived + "func use<T>(v: T) -> i32 => 0\nfunc f(x: ref{origin p}/i32) -> i32 => use(D.E9.So(x))\n()")]
    [InlineData("derived-pattern", Bases + Derived + "func f(e: Outer{origin p}.B9.E9, x: ref{p}/i32) -> i32 => match e\n    D.E9.So(let v) => v@follow\n    D.E9.No => 0\n()")]
    [InlineData("one-written", Bases + Slots + "func f(x: ref/i32, y: ref/i32) -> i32\n    let e = A{x}.Bp.E9.So(y)\n    return 0\n()")]
    [InlineData("own-parameter", Bases + "    public struct Dn {origin n} : B9\n        public let u: ref{n}/i32\n        public init(u: ref{n}/i32) : base() => self.u = u\n    public func m(v: ref{o}/i32, w: ref/i32) -> i32\n        let e = Dn.E9.So(v)\n        let g = Dn.X.Ex.Go(v)\n        let h = Dn.Gp.E8.So(v)\n        return 0\n()")]
    [InlineData("clause", Clauses + "func f<T>(t: ref/T, x: ref{origin p}/i32, y: ref{origin q}/i32) -> ref{q}/i32\n    origin p outlives q\n    T is L\n    T.View is Outer{p}.C{q}\n    let e = T.View.Two(x, y)\n    match e\n        .Two(_, let b) => return b\n        .One(let b) => return b\n        .None => return x\n()")]
    [InlineData("clause-own-payload", Clauses + "func f<T>(t: ref/T, x: ref{origin p}/i32, y: ref{origin q}/i32) -> ref{q}/i32\n    origin p outlives q\n    T is L\n    T.View is Outer{p}.C{q}\n    let e = T.View.One(y)\n    match e\n        .Two(_, let b) => return b\n        .One(let b) => return b\n        .None => return x\n()")]
    [InlineData("clause-open", Clauses + "func f(x: ref{origin p}/i32, y: ref{origin q}/i32) -> ref{q}/i32\n    origin p outlives q\n    let e = Outer.C.Two(x, y)\n    match e\n        .Two(_, let b) => return b\n        .One(let b) => return b\n        .None => return x\n()")]
    [InlineData("clause-open-own-payload", Clauses + "func f(x: ref{origin p}/i32, y: ref{origin q}/i32) -> ref{q}/i32\n    origin p outlives q\n    let e = Outer.C.One(y)\n    match e\n        .Two(_, let b) => return b\n        .One(let b) => return b\n        .None => return x\n()")]
    [InlineData("clause-unrelated", Clauses + "func f(x: ref{origin p}/i32, y: ref{origin q}/i32) -> ref{q}/i32\n    let e = Outer{p}.C.Two(x, y)\n    return y\n()")]
    [InlineData("clause-static", Clauses + "func f(x: ref{origin p}/i32, s: ref{static}/i32) -> i32\n    let e = Outer{p}.C.Two(x, s)\n    return 0\n()")]
    [InlineData("clause-local", Clauses + "func f(x: ref{origin p}/i32) -> i32\n    let n = 1\n    let e = Outer{p}.C.One(n@ref)\n    return 0\n()")]
    [InlineData("clause-open-local", Clauses + "func f(x: ref{origin p}/i32) -> i32\n    let n = 1\n    let e = Outer.C.Two(x, n@ref)\n    return 0\n()")]
    [InlineData("clause-equality", Clauses + "func f(x: ref{origin p}/i32) -> i32\n    let e = Outer{p}.D.One(x)\n    return 0\n()")]
    [InlineData("clause-loan", Clauses + "func use<T>(t: T) -> i32 => 0\nfunc f(x: ref{origin p}/i32) -> i32\n    var n = 1\n    n = 2\n    let e = Outer.C.Two(x, n@ref)\n    let k = use(e@move)\n    n = 3\n    return k + n\n()")]
    [InlineData("payload-bound", Clauses + "func f(x: uniq{origin q}/ref{origin p}/i32) -> uniq{q}/ref{p}/i32\n    let e = Outer{p}.M.Mut(x@move)\n    match e@move\n        .Mut(let b) => return b@move\n        .None => $abort(\"none\")\n()")]
    [InlineData("clause-no-payload", Clauses + "func f(x: ref{origin p}/i32) -> i32\n    let e = Outer{p}.C.None\n    return 0\n()")]
    public void APathsOriginLeavesTheRestInferred(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, string.Empty);

    // SPEC 9.7.2, 18.2.1 (PLAN G3703): a base clause's own Origin parameter is one that no body of a use can name, and no alias carries it:
    // Gp, which D inherits, is no target (the owner's O-1292), and the path to its declaration binds the Origin in the target itself.
    [Theory]
    [InlineData("D.Gp", "UnresolvedBinding_Kd: alias H => D.Gp | ...")]
    [InlineData("Outer{static}.B9.Gp", "")]
    public void ACaseThroughAnAliasNamesNoForeignOrigin(string target, string records)
        => CompilationTestHelper.AssertRecordsAtLines(target, "alias H => " + target + "\n" + Bases + Derived + "func f(x: ref{origin p}/i32) -> ref{p}/i32\n    let e = H.E8.No\n    match e\n        .So(let b) => return b\n        .No => return x\n()", records);

    [Fact]
    public void ACaseOfAFixedPathRuns()
        => ScalarEmissionTest.EmitFixture("EnumLocalOriginFixedPath", Paths + "func f(x: ref/i32, y: ref/i32) -> i32\n    origin x outlives y\n    let e = Outer{y}.E.Some(x)\n    return match e\n        .Some(let v) => v\n        .None => 0\nlet a: i32 = 41\nlet b: i32 = 2\nConsole.writeLine(\"got \\(f(a@ref, b@ref))\")", "got 41\n");
}
