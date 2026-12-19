// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class GenericClosureIdentityTest
{
    // Two closures of equal result Type in one generic function, run under two instances (InstanceCollectorTest reads it too).
    internal const string TwoClosures = "func pair<T>(value: T) -> i32\n    T is Copy\n    let first = func [] (x: T) -> i32 => 1\n    let second = func [] (x: T) -> i32 => 2\n" +
        "    return first(value) * 10 + second(value)\nrequire pair(3) == 12 and pair(true) == 12 else => $abort(\"two closures\")";

    private const string Identity = "func identity<length N>(value: [N of i32]) -> [N of i32]\n    let action = func [] (inner: [N of i32]) -> [N of i32] => inner\n    return action(value)\n";
    private const string Ok = "Console.writeLine(\"ok\")";
    private const string Main = "public func main()\n";
    private const string HeldCall = "    public init() => ()\n    public var call = func [] (x: X, v: E) -> i32 => 7\n";

    // Contracts whose supplies reach i32 in two steps (T.Next is Leaf, Leaf's Item is i32), the premises that make X i32 by both and by one, and a
    // holder whose Closure names no parameter.
    private const string Supplies = "contract HasItem\n    associate Item\ncontract Leaf: HasItem\n    Self.(HasItem).Item is i32\ncontract Ch\n    associate Next is Leaf\n";
    private const string TwoSteps = "    T is Ch\n    T.(Ch).Next.(HasItem).Item is X\n";
    private const string OneStep = "    T is Leaf\n    T.(HasItem).Item is X\n";
    private const string OwnCall = "    public init() => ()\n    public var call = func [] (x: X) -> i32 => 7\n";
    private const string Holder = "struct Bx<A>\n    public init() => ()\n    public var call = func [] (x: i32) -> i32 => x\n    public var o: Option<A> = .None\nfunc use<T, X>(a: uniq/Bx<X>, b: Bx<i32>) -> ()\n";

    // A Contract whose static requirement tells A (1) from B (2), and a struct whose stored Field initializer's Closure returns T's tag.
    private static readonly string[] Tagged =
    [
        "contract Tag", "    func tag() -> isize", "struct A", "    Self is Tag", "    public init() => ()", "    public func tag() -> isize => 1",
        "struct B", "    Self is Tag", "    public init() => ()", "    public func tag() -> isize => 2",
    ];

    private static readonly string[] TaggedBox = [.. Tagged, "struct Box<T>", "    T is Tag", "    public var n = func [] () -> isize => T.tag()", "    public init() => ()"];

    // A struct whose stored Field initializer's Closure returns the Item of a function declared in it, which returns T's tag and takes
    // a ref/T; each instance's Item called, and one erased.
    private static readonly string[] HeldItem =
    [
        .. Tagged, "struct Box<T>", "    T is Tag", "    public let p = func ()", "        func pk(x: ref/T) -> isize => T.tag()", "        return pk", "    public init() => ()",
        "let a = A.init()", "let b = B.init()", "let f = Box<A>.init().p()", "let g = Box<B>.init().p()", "let e: (ref/B) -> isize = Box<B>.init().p()",
        "require f(a@ref) * 100 + g(b@ref) * 10 + e(b@ref) == 122 else => $abort(\"item\")", Ok,
    ];

    // The form and its program lines.
    public static TheoryData<string, string[]> HeldCases => new()
    {
        {
            "WrapSelf",
            [
                .. Tagged, "struct W<X>", "    X is Tag", "    Self is Tag", "    public init() => ()", "    public func tag() -> isize => X.tag() + 100",
                "struct Box<T>", "    T is Tag", "    public var n = func [] () -> isize => T.tag()", "    public init() => ()",
                "    public func m(self: ref/Self, other: Box<W<T>>) -> isize", "        let g = other.n", "        return g()",
                "require Box<A>.init().m(Box<W<A>>.init()) == 101 else => $abort(\"wrapself\")", "Console.writeLine(\"ok\")",
            ]
        },
        {
            "Cross",
            [
                .. TaggedBox, "    public func cross(self: ref/Self, other: Box<B>) -> isize", "        let g = other.n", "        let e: () -> isize = other.n",
                "        return g() * 10 + e()", "require Box<A>.init().cross(Box<B>.init()) == 22 else => $abort(\"cross\")", "Console.writeLine(\"ok\")",
            ]
        },
        {
            "Generic",
            [
                .. TaggedBox, "func through<U>(box: Box<U>) -> isize", "    U is Tag and Owned", "    let g = box.n", "    let e: () -> isize = box.n", "    return g() * 10 + e()",
                "require through(Box<A>.init()) == 11 and through(Box<B>.init()) == 22 else => $abort(\"through\")", "Console.writeLine(\"ok\")",
            ]
        },
        {
            "Nested",
            [
                .. Tagged, "struct Outer<T>", "    T is Tag", "    public init() => ()", "    public func pick(self: ref/Self, i: Outer<T>.Inner<B>) -> isize",
                "        let g = i.m", "        return g()", "    public struct Inner<U>", "        U is Tag",
                "        public var m = func [] () -> isize => T.tag() * 10 + U.tag()", "        public init() => ()",
                "        public func read(self: ref/Self, other: Outer<T>.Inner<B>) -> isize", "            let g = other.m", "            return g()",
                "require Outer<A>.Inner<A>.init().read(Outer<A>.Inner<B>.init()) == 12 else => $abort(\"inner\")",
                "require Outer<B>.init().pick(Outer<B>.Inner<B>.init()) == 22 else => $abort(\"outer\")", "Console.writeLine(\"ok\")",
            ]
        },
        {
            "Inherited",
            [
                .. Tagged, "open struct Base<T>", "    T is Tag", "    public var n = func [] () -> isize => T.tag()", "    public init() => ()",
                "struct Derived<V> : Base<V>", "    V is Tag", "    public init() : base() => ()",
                "    public func cross(self: ref/Self, other: Derived<B>, own: Derived<V>) -> isize", "        let g = other.n", "        let h = own.n",
                "        return g() * 10 + h()", "func viaFn<W>(d: Derived<W>) -> isize", "    W is Tag", "    let g = d.n", "    return g()",
                "let d = Derived<A>.init()", "require d.n() == 1 and viaFn(Derived<B>.init()) == 2 else => $abort(\"top\")",
                "require Derived<A>.init().cross(Derived<B>.init(), Derived<A>.init()) == 21 else => $abort(\"cross\")", "Console.writeLine(\"ok\")",
            ]
        },
        {
            "Projection",
            [
                .. TaggedBox, "contract HasItem", "    associate Item", "struct SrcA", "    Self is HasItem", "    associate HasItem.Item is A", "    public init() => ()",
                "func viaWrap<S>(s: S) -> isize", "    S is HasItem", "    S.(HasItem).Item is Tag and Owned", "    let e: () -> isize = Box<S.Item>.init().n",
                "    let f: () -> isize = Box<A>.init().n", "    let b = Box<S.Item>.init()", "    let g = b.n", "    return e() * 100 + f() * 10 + g()",
                "require viaWrap(SrcA.init()) == 111 else => $abort(\"projection\")", "Console.writeLine(\"ok\")",
            ]
        },
        {
            "ProjectionJoin",
            [
                .. TaggedBox, "contract HasItem", "    associate Item", "struct R {o}", "    Self is HasItem", "    associate HasItem.Item is A",
                "    let r: ref/i32 during o", "    public init(r: ref/i32 during o) => self.r = r", "struct Holder<S>", "    S is HasItem",
                "    S.(HasItem).Item is Tag", "    public var g = Box<S.Item>.init().n", "    public init() => ()", "func pick(c: bool, x: ref/i32) -> isize",
                "    let g = if c => Holder<R>.init().g else => Box<A>.init().n", "    return g()", "let x = 1",
                "require pick(true, x@ref) == 1 and pick(false, x@ref) == 1 else => $abort(\"projection join\")", "Console.writeLine(\"ok\")",
            ]
        },
        {
            "Signature",
            [
                "struct Box<T>", "    T is Copy", "    public var f = func [] (x: T) -> T => x", "    public init() => ()",
                "func through<T>(box: Box<T>, x: T) -> T", "    T is Copy", "    return box.f(x)", "let a = Box<i32>.init()",
                "require a.f(7) == 7 and through(Box<i64>.init(), 9000000002) == 9000000002 else => $abort(\"signature\")", "Console.writeLine(\"ok\")",
            ]
        },
        {
            "Forwarded",
            [
                "struct Box<T>", "    public var n = func [] () -> u16 => 5", "    public init() => ()", "func inner<W>(box: ref/Box<W>) -> isize", "    return 1",
                "func outer<U>(box: ref/Box<U>) -> isize", "    return inner(box)", "let a = Box<i32>.init()",
                "require outer(a@ref) == 1 and a.n() == 5 else => $abort(\"forwarded\")", "Console.writeLine(\"ok\")",
            ]
        },
        { "Context", HeldContext },
        { "ContextRef", HeldContextRef },
        { "ContextNested", HeldContextNested },
    };

    // R5's B1 (DECISIONS BU-60): a generic function's Closure held in Holder<F>'s instance, whose Field initializer's Closure calls it, so
    // the held instance Holder<C> is closed in each instance of the function (InstanceCollectorTest reads them too); also in a function
    // with an Origin parameter, and inside a second held context, Keep<H> holding the held Closure.
    internal static string[] HeldContext
        => [.. Holding, "func outer<V>() -> isize", .. Outer, "    return g(h.f@ref)", "require outer<A>() == 1 and outer<B>() == 2 else => $abort(\"context\")", Ok];

    internal static string[] HeldContextRef
        => [.. Holding, "func outer<V>(y: ref/i32) -> isize", .. Outer, "    return g(h.f@ref)", "let y = 1", "require outer<A>(y@ref) == 1 and outer<B>(y@ref) == 2 else => $abort(\"ref\")", Ok];

    internal static string[] HeldContextNested
        => [
            .. Holding, "struct Keep<H>", "    public var h: H", "    public var k = func [] () -> isize => 10", "    public init(h: H) => self.h = h@move",
            "func outer<V>() -> isize", .. Outer, "    let kp = Keep.init(h: g)", "    let k = kp.k", "    let gg = kp.h", "    return k() + gg(h.f@ref)",
            "require outer<A>() == 11 and outer<B>() == 12 else => $abort(\"nested\")", Ok,
        ];

    private static string[] Holding
        => [.. Tagged, "struct Holder<F>", "    F is Callable<() -> isize>", "    public var f: F", "    public var g = func [] (x: ref/F) -> isize => x()", "    public init(f: F) => self.f = f@move"];

    private static string[] Outer => ["    V is Tag", "    let c = func [] () -> isize => V.tag()", "    let h = Holder.init(f: c)", "    let g = h.g"];

    [Fact]
    public void EmptyEnvironmentsKeepLengthOnlyAbiSubstitutions()
    {
        const string Source = Identity + "let empty: [0 of i32] = []\nlet first = identity(empty)\nlet second = identity([2, 4])\nrequire first.length == 0 and second[1] == 4 else => $abort(\"length\")";
        ScalarEmissionTest.EmitFixture("GenericClosureIdentityLength", Source, string.Empty);
    }

    [Fact]
    public void EmptyEnvironmentsKeepContainerOnlySubstitutions()
    {
        const string Source = "struct Factory<T>\n    public func identity(value: T) -> T\n        let action = func [] (inner: T) -> T => inner@move\n        return action(value@move)\nrequire Factory<i32>.identity(7) == 7 else => $abort(\"container\")\nConsole.writeLine(Factory<string>.identity(\"owned\"))";
        ScalarEmissionTest.EmitFixture("GenericClosureIdentityContainer", Source, "owned\n");
    }

    [Fact]
    public void LengthContextIdentityIsCanonicalAndDistinct()
    {
        var c = MinimalEmissionTest.Analyze(Identity + "_ = identity([1, 2])\n_ = identity([3, 4])\n_ = identity([5])");
        var closure = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => x.IsAnonymous).ClosureOf()!.EnvironmentType!;
        var calls = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Where(x => x.CallOf()?.Target.Name == "identity").Select(x => x.CallOf()!).ToArray();
        var first = c.Types.ReadableInstance(closure, c.Types.SubstOf(calls[0])!)!;
        var same = c.Types.ReadableInstance(closure, c.Types.SubstOf(calls[1])!)!;
        var different = c.Types.ReadableInstance(closure, c.Types.SubstOf(calls[2])!)!;
        Assert.Same(first, same);
        Assert.NotSame(first, different);
        Assert.False(c.Binding.FitsType(first, different));
        Assert.False(c.Binding.FitsType(different, first));
        Assert.Empty(first.Components);
    }

    // DECISIONS R5-M36, S2-S4 X10: two closures of equal result Type in one generic instance share the instance's context and keep their
    // own closed Types, which key their instances, so each instance runs each closure's own body.
    [Fact]
    public void TwoClosuresOfOneInstanceKeepTheirOwnBodies()
    {
        var c = MinimalEmissionTest.Analyze(TwoClosures);
        var nodes = KotoTree.Walk(c.Kotonoha.RootKoto).ToArray();
        var call = nodes.OfType<InvocationKoto>().First(static x => x.CallOf()?.Target.Name == "pair").CallOf()!;
        var closures = nodes.OfType<FunctionKoto>().Where(static x => x.IsAnonymous).Select(x => c.Types.ReadableInstance(x.ClosureOf()!.EnvironmentType!, c.Types.SubstOf(call)!)!).ToArray();
        Assert.Equal(2, closures.Length);
        Assert.Same(closures[0].InstanceContext, closures[1].InstanceContext);
        Assert.Same(c.Types.SubstOf(call), closures[0].InstanceContext);
        ScalarEmissionTest.EmitFixture("GenericClosureIdentityTwo", TwoClosures, string.Empty);
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "zero\n")]
    public void ZeroSizedEnvironmentsAllocateNothing(bool destructor, string output)
    {
        var source = "struct Zero\n" + (destructor ? "    drop => Console.writeLine(\"zero\")\n" : string.Empty) +
            "func keep<T>(value: T) -> () -> i32\n    T is Owned\n    let action = func [value@move] () -> i32 => 7\n    return action@move\nlet result = keep(Zero.init())\nrequire result() == 7 else => $abort(\"zero\")";

        // A zero-sized environment is stored in the Function value's word, also one that needs destruction (PD19, IMPL 21.1.3; DECISIONS
        // R5-M104).
        NativeAllocationAudit.WriteFixture("GenericClosureIdentityZero" + destructor, source, 0, 0, 0, output);
    }

    // SPEC 6.1.3, 6.3.3 (DECISIONS BU-60, PLAN G300): a Closure in a generic struct's Field initializer holds its Type's instance, wherever
    // it is read: through another instance in a member (Box<W<T>> in Box<T>'s, Box<B> in Box<A>'s, stored locally or erased), through
    // a generic function's Box<U>, a nested Type's Outer<T>.Inner<B> in Outer's and Inner's members, a derived Type's base Field, a
    // projection's Box<S.Item> beside Box<A>, also joined with it through R{o}.Item, one instance modulo Origins (before: TypeMismatch_Kd,
    // the context formed before the projection completed), at the top level with a signature naming T, and in a function its holder's generic caller
    // passes on. Each run observes T, so another instance's body would abort (before: the EnclosingInstance gap, wrong code or
    // CheckFaulted_Kd under the first designs).
    [Theory]
    [MemberData(nameof(HeldCases))]
    public void AFieldInitializersClosureRunsInItsTypesInstance(string name, string[] lines)
        => ScalarEmissionTest.EmitFixture("GenericClosureHeld" + name, string.Join('\n', lines) + "\n", "ok\n");

    // SPEC 3.2.1, 6.1.3, 15.2.3, 7.7.4 (the owner's O-249 Q4 (a); PLAN G846, G856): a held Closure read through `Box<U>` holds U in its
    // instantiation, so its erasure needs U Owned (HeldCases' "Generic" and "Projection" without the Owned premise, accepted until G856).
    [Theory]
    [InlineData("func through<U>(box: Box<U>) -> isize\n    U is Tag\n    let e: () -> isize = box.n\n    return e()\n", "box.n")]
    [InlineData("contract HasItem\n    associate Item\nfunc viaWrap<S>(s: S) -> isize\n    S is HasItem\n    S.(HasItem).Item is Tag\n    let e: () -> isize = Box<S.Item>.init().n\n    let f: () -> isize = Box<A>.init().n\n    return e() + f()\n", "Box<S.Item>.init().n")]
    public void AHeldClosuresErasureNeedsItsInstancesArgumentOwned(string use, string at)
    {
        var source = string.Join('\n', TaggedBox) + "\n" + use + Ok + "\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(("UnprovenConstraint_Kd", at), (error.Code, source.Substring(error.Span!.Value.Start, error.Span.Value.Length)));
    }

    // SPEC 3.2.1, 23.1 (DECISIONS BU-60, BU-222, R7-M135): one definition's nested Types in two instances differ only in the instance
    // they hold, so a mismatch shows it: a Closure whose signature names T, one whose signature does not, a held function's Item and a
    // nested Type's Closure; a Closure read in its own Type's frame holds none and shows none.
    [Theory]
    [InlineData("struct Box<T>\n    T is Copy\n    public var f = func [] (x: T) -> T => x\n    public init() => ()\n" + Main + "    var g = Box<i32>.init().f\n    g = Box<i64>.init().f\n", "Box<i64>.init().f", "expected closure (T) -> T in Box<i32>, found closure (T) -> T in Box<i64>")]
    [InlineData("struct Box<T>\n    public var n = func [] () -> u16 => 5\n    public init() => ()\n" + Main + "    var g = Box<i32>.init().n\n    g = Box<i64>.init().n\n", "Box<i64>.init().n", "expected closure () -> u16 in Box<i32>, found closure () -> u16 in Box<i64>")]
    [InlineData("struct Box<T>\n    public let p = func ()\n        func pk(x: ref/T) -> isize => 1\n        return pk\n    public init() => ()\n" + Main + "    var f = Box<i32>.init().p()\n    f = Box<i64>.init().p()\n", "Box<i64>.init().p()", "expected function item pk in Box<i32>, found function item pk in Box<i64>")]
    [InlineData("struct Outer<T>\n    public init() => ()\n    public struct Inner\n        public var m = func [] () -> u16 => 5\n        public init() => ()\n" + Main + "    var g = Outer<i32>.Inner.init().m\n    g = Outer<i64>.Inner.init().m\n", "Outer<i64>.Inner.init().m", "expected closure () -> u16 in Inner<i32>, found closure () -> u16 in Inner<i64>")]
    [InlineData("struct Box<T>\n    T is Copy\n    public var f = func [] (x: T) -> T => x\n    public init() => ()\n    public func m(self: ref/Self)\n        var g = self.f\n        g = Box<i32>.init().f\npublic func main() => ()\n", "Box<i32>.init().f", "expected closure (T) -> T, found closure (T) -> T in Box<i32>")]
    public void ANestedTypeShowsTheInstanceItHolds(string source, string at, string label)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(("TypeMismatch_Kd", at, label), (error.Code, source.Substring(error.Span!.Value.Start, error.Span.Value.Length), error.Label));
    }

    // SPEC 3.2.1, 6.1.3, 8.13.3 (PLAN G846; the owner's O-258 (a)): the Item of a function declared in a Field initializer's Closure
    // holds its Type's instance: read through Box<A> and Box<B> it runs A's and B's bodies and takes an A and a B, called and erased
    // (before: the EnclosingInstance gap, and TypeMismatch_Kd for the signature read with Box's formal T).
    [Fact]
    public void AFieldInitializersFunctionItemRunsInItsTypesInstance()
        => ScalarEmissionTest.EmitFixture("GenericClosureHeldItem", string.Join('\n', HeldItem) + "\n", "ok\n");

    // SPEC 8.2.3, 6.1.3, 8.15.1 (PLAN G2644): a held Closure's components are its instance's Type arguments, its own frame's included, so a premise
    // gives its Type another form (BoundType.TakesForm): under `X is E` the Closures of Hk<X, X> and Hk<X, E> are one Type, where no premise says so
    // they are two; a capture's Type takes the form that a premise of its function gives it, and its Loan stays seen. Fail-before: each but the second
    // row ended in InternalInvariant_Kd, which hid the conflict of the last two.
    [Theory]
    [InlineData("set-v", "struct Hk<X, E>\n    X is E\n" + HeldCall + "    public func set(self: uniq/Self, o: Hk<X, X>) -> () => self.call = o.call\n", "")]
    [InlineData("set-i", "struct Hk<X, E>\n" + HeldCall + "    public func set(self: uniq/Self, o: Hk<X, X>) -> () => self.call = o.call\n", "TypeMismatch_Kd: public func set(self: uniq/Self, o: Hk<X, X>) -> () => self.call = o.call")]
    [InlineData("tuple-v", "struct Hk<X, E>\n    X is E\n    public init() => ()\n    public let call = (func [] (x: X, v: E) -> i32 => 7, 1)\n", "")]
    [InlineData("capture-v", "func use<X>(x: X) -> i32\n    X is ref/i32 during static\n    let k = func [x@ref] () -> i32\n        match x@follow\n            let v => return v@follow\n    return k()\n", "")]
    [InlineData("capture-i", "func use<U>(x: ref/i32 during q, z: U) -> ref/i32 during q\n    U is ref/i32 during static\n    let c = func [z@ref] (y: ref/i32 during q) -> ref/i32 during q => y\n    return c(x)\n", "ComparisonLoanConflict_Kd: func use<U>(x: ref/i32 during q, z: U) -> ref/i32 during q")]
    [InlineData("capture-rc-i", "func use<U>(x: ref/i32 during q, z: U) -> ref/i32 during q\n    U is rc/(Option<ref/i32 during static>)\n    let c = func [z@ref] (y: ref/i32 during q) -> ref/i32 during q => y\n    return c(x)\n", "ComparisonLoanConflict_Kd: func use<U>(x: ref/i32 during q, z: U) -> ref/i32 during q")]
    public void APremiseFormsTheInstanceThatAClosureHolds(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    // SPEC 8.2.3, 8.3.2, 8.3.3 (PLAN G2644): a form rests on what the premises say of every part that it forms, also of the parts of the instance that a
    // Closure holds (Binding.AddAbstractParts): the supply of a supplied premise is found only for a part that is asked for. So the Closure of a
    // Type has the form that a Field of the same Type has ("field-v"). Fail-before: InternalInvariant_Kd at the initializer of each "own" row, at two
    // steps also where the instance is formed and its parts are not asked for; the others are its counterparts.
    [Theory]
    [InlineData("own-v", "struct Hk<T, X>\n" + TwoSteps + OwnCall, "")]
    [InlineData("own-one-v", "struct Hk<T, X>\n" + OneStep + OwnCall, "")]
    [InlineData("own-set-v", "struct Hk<T, X>\n" + TwoSteps + OwnCall + "    public func set(self: uniq/Self, o: Hk<T, i32>) -> () => self.call = o.call\n", "")]
    [InlineData("held-v", Holder + TwoSteps + "    a.call = b.call\n", "")]
    [InlineData("held-one-v", Holder + OneStep + "    a.call = b.call\n", "")]
    [InlineData("field-v", Holder + TwoSteps + "    a.o = b.o\n", "")]
    [InlineData("held-i", Holder + "    T is Ch\n    a.call = b.call\n", "TypeMismatch_Kd: a.call = b.call")]
    public void AClosuresFormAsksForThePartsOfItsInstance(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Supplies + program + "public func main() => ()\n", records);

    // A premise's form run: the derived Type's base is Hk<X, X>, whose initializer's Closure is the base's of Hk<X, E>.
    [Fact]
    public void AClosureOfABasesInstanceRunsUnderItsPremise()
        => ScalarEmissionTest.EmitFixture("GenericClosureHeldPremise", "open struct Hk<X, E>\n    X is E\n" + HeldCall + "struct Dv<X>: Hk<X, X>\n    public init() => ()\nlet k = Dv<i32>.init()\nConsole.writeLine(\"\\((k.call)(1, 2))\")\n", "7\n");

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmLengthOnlyContextsAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(Identity + "let empty: [0 of i32] = []\n_ = identity(empty)\n_ = identity([1, 2])");
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }
}
