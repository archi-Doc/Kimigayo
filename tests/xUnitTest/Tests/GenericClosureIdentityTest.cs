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
    private const string CaptureCall = "    let c = func [z@ref] (y: ref/i32 during q) -> ref/i32 during q => y\n";

    // A Contract whose static requirement tells A (1) from B (2), and a struct whose stored Field holds a Closure that returns T's tag.
    private static readonly string[] Tagged =
    [
        "contract Tag", "    func tag() -> isize", "struct A", "    Self is Tag", "    public init() => ()", "    public func tag() -> isize => 1",
        "struct B", "    Self is Tag", "    public init() => ()", "    public func tag() -> isize => 2",
    ];

    private static readonly string[] TaggedBox = [.. Tagged, "struct Box<T>", "    T is Tag and Owned", "    public var n: () -> isize = func [] () -> isize => T.tag()", "    public init() => ()"];

    // A struct whose member function returns T's tag and takes a ref/T; each instance's Item called, and one erased.
    private static readonly string[] HeldItem =
    [
        .. Tagged, "struct Box<T>", "    T is Tag", "    public func pk(x: ref/T) -> isize => T.tag()",
        "let a = A.init()", "let b = B.init()", "let f = Box<A>.pk", "let g = Box<B>.pk", "let e: (ref/B) -> isize = Box<B>.pk",
        "require f(a@ref) * 100 + g(b@ref) * 10 + e(b@ref) == 122 else => $abort(\"item\")", Ok,
    ];

    // The form and its program lines.
    public static TheoryData<string, string[]> HeldCases => new()
    {
        {
            "WrapSelf",
            [
                .. Tagged, "struct W<X>", "    X is Tag", "    Self is Tag", "    public init() => ()", "    public func tag() -> isize => X.tag() + 100",
                "struct Box<T>", "    T is Tag and Owned", "    public var n: () -> isize = func [] () -> isize => T.tag()", "    public init() => ()",
                "    public func m(self: ref/Self, other: Box<W<T>>) -> isize => other.n()",
                "require Box<A>.init().m(Box<W<A>>.init()) == 101 else => $abort(\"wrapself\")", Ok,
            ]
        },
        {
            "Cross",
            [
                .. TaggedBox, "    public func cross(self: ref/Self, other: Box<B>) -> isize => self.n() * 10 + other.n()",
                "require Box<A>.init().cross(Box<B>.init()) == 12 else => $abort(\"cross\")", Ok,
            ]
        },
        {
            "Generic",
            [
                .. TaggedBox, "func through<U>(box: Box<U>) -> isize", "    U is Tag and Owned", "    return box.n()",
                "require through(Box<A>.init()) == 1 and through(Box<B>.init()) == 2 else => $abort(\"through\")", Ok,
            ]
        },
        {
            "Nested",
            [
                .. Tagged, "struct Outer<T>", "    T is Tag and Owned", "    public init() => ()", "    public func pick(self: ref/Self, i: Outer<T>.Inner<B>) -> isize => i.m()",
                "    public struct Inner<U>", "        U is Tag and Owned", "        public var m: () -> isize = func [] () -> isize => T.tag() * 10 + U.tag()",
                "        public init() => ()", "        public func read(self: ref/Self, other: Outer<T>.Inner<B>) -> isize => other.m()",
                "require Outer<A>.Inner<A>.init().read(Outer<A>.Inner<B>.init()) == 12 else => $abort(\"inner\")",
                "require Outer<B>.init().pick(Outer<B>.Inner<B>.init()) == 22 else => $abort(\"outer\")", Ok,
            ]
        },
        {
            "Inherited",
            [
                .. Tagged, "open struct Base<T>", "    T is Tag and Owned", "    public var n: () -> isize = func [] () -> isize => T.tag()", "    public init() => ()",
                "struct Derived<V> : Base<V>", "    V is Tag and Owned", "    public init() : base() => ()",
                "    public func cross(self: ref/Self, other: Derived<B>, own: Derived<V>) -> isize => other.n() * 10 + own.n()",
                "func viaFn<W>(d: Derived<W>) -> isize", "    W is Tag and Owned", "    return d.n()",
                "let d = Derived<A>.init()", "require d.n() == 1 and viaFn(Derived<B>.init()) == 2 else => $abort(\"top\")",
                "require Derived<A>.init().cross(Derived<B>.init(), Derived<A>.init()) == 21 else => $abort(\"cross\")", Ok,
            ]
        },
        {
            "Projection",
            [
                .. TaggedBox, "contract HasItem", "    associate Item", "struct SrcA", "    Self is HasItem", "    associate HasItem.Item is A", "    public init() => ()",
                "func viaWrap<S>(s: S) -> isize", "    S is HasItem", "    S.(HasItem).Item is Tag and Owned", "    let b = Box<S.Item>.init()", "    let a = Box<A>.init()",
                "    return b.n() * 10 + a.n()", "require viaWrap(SrcA.init()) == 11 else => $abort(\"projection\")", Ok,
            ]
        },
        {
            "Signature",
            [
                "struct Box<T>", "    T is Copy and Owned", "    public var f: (T) -> T = func [] (x: T) -> T => x", "    public init() => ()",
                "func through<T>(box: Box<T>, x: T) -> T", "    T is Copy and Owned", "    return box.f(x)", "let a = Box<i32>.init()",
                "require a.f(7) == 7 and through(Box<i64>.init(), 9000000002) == 9000000002 else => $abort(\"signature\")", Ok,
            ]
        },
        { "Context", HeldContext },
        { "ContextRef", HeldContextRef },
    };

    // R5's B1 (DECISIONS BU-60): a generic function's Closure held in Holder<F>'s instance, whose Field initializer's Closure calls it, so
    // the instance Holder<C> is closed in each instance of the function (InstanceCollectorTest reads them too); also in a function with an
    // Origin parameter.
    internal static string[] HeldContext
        => [.. Holding, "func outer<V>() -> isize", .. Outer, "    return (h.g)(h.f@ref)", "require outer<A>() == 1 and outer<B>() == 2 else => $abort(\"context\")", Ok];

    internal static string[] HeldContextRef
        => [.. Holding, "func outer<V>(y: ref/i32) -> isize", .. Outer, "    return (h.g)(h.f@ref)", "let y = 1", "require outer<A>(y@ref) == 1 and outer<B>(y@ref) == 2 else => $abort(\"ref\")", Ok];

    private static string[] Holding
        => [.. Tagged, "struct Holder<F>", "    F is Callable<() -> isize> and Owned", "    public var f: F", "    public var g: (ref/F) -> isize = func [] (x: ref/F) -> isize => x()", "    public init(f: F) => self.f = f@move"];

    private static string[] Outer => ["    V is Tag and Owned", "    let c = func [] () -> isize => V.tag()", "    let h = Holder.init(f: c)"];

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

    // SPEC 6.1.3, 6.3.3, 7.7.4 (DECISIONS BU-60, PLAN G300): a Closure in a generic struct's Field initializer is erased in its Type's
    // instance, wherever the Field is called: through another instance in a member (Box<W<T>> in Box<T>'s, Box<B> in Box<A>'s), through a
    // generic function's Box<U>, a nested Type's Outer<T>.Inner<B> in Outer's and Inner's members, a derived Type's base Field, a
    // projection's Box<S.Item> beside Box<A>, and with a signature naming T. Each run observes T, so another instance's body would abort.
    [Theory]
    [MemberData(nameof(HeldCases))]
    public void AFieldInitializersClosureRunsInItsTypesInstance(string name, string[] lines)
        => ScalarEmissionTest.EmitFixture("GenericClosureHeld" + name, string.Join('\n', lines) + "\n", "ok\n");

    // SPEC 3.2.1, 23.1 (DECISIONS BU-222, R7-M135): the Items of one member function in two instances differ only in the instance they hold, so
    // a mismatch shows it.
    [Fact]
    public void AnItemShowsTheInstanceItHolds()
    {
        const string Source = "struct Box<T>\n    public func pk(x: ref/T) -> isize => 1\n" + Main + "    var f = Box<i32>.pk\n    f = Box<i64>.pk\n";
        var error = Assert.Single(DiagnosticCorpus.Check(Source).Diagnostics);
        Assert.Equal(
            ("TypeMismatch_Kd", "Box<i64>.pk", "expected function item Box.pk<Box<i32>>, found function item Box.pk<Box<i64>>"),
            (error.Code, Source.Substring(error.Span!.Value.Start, error.Span.Value.Length), error.Label));
    }

    // SPEC 3.2.1, 6.1.3, 8.13.3 (PLAN G846; the owner's O-258 (a)): the Item of a member function holds its Type's instance: read from Box<A>
    // and Box<B> it runs A's and B's bodies and takes an A and a B, called and erased.
    [Fact]
    public void AMemberFunctionsItemRunsInItsTypesInstance()
        => ScalarEmissionTest.EmitFixture("GenericClosureHeldItem", string.Join('\n', HeldItem) + "\n", "ok\n");

    // SPEC 8.2.3, 7.7.2, 15.6 (PLAN G2510, G2644): a capture's Type is read in the form that a premise of its function or of its Type gives it
    // (MirBuilder.FollowTo). A call whose Function Type names no Origin of a capture gives a result that keeps none of its Loans (SPEC 15.8.2, 15.6.4;
    // DECISIONS R7-M634): under each premise `z` may go once `c(x)` is taken. Fail-before: InternalInvariant_Kd at the capture of each valid row.
    [Theory]
    [InlineData("follow-v", "func use<X>(x: X) -> i32\n    X is ref/i32 during static\n    let k = func [x@ref] () -> i32\n        match x@follow\n            let v => return v@follow\n    return k()\n", "")]
    [InlineData("result-ref-v", "func use<U>(x: ref/i32 during q, z: U) -> ref/i32 during q\n    U is ref/i32 during static\n" + CaptureCall + "    return c(x)\n", "")]
    [InlineData("result-rc-v", "func use<U>(x: ref/i32 during q, z: U) -> ref/i32 during q\n    U is rc/(Option<ref/i32 during static>)\n" + CaptureCall + "    return c(x)\n", "")]
    [InlineData("member-v", "struct Bx<T>\n    T is ref/i32 during static\n    public init() => ()\n    public func gc(self: ref/Self, x: ref/i32 during q, z: T) -> ref/i32 during q\n        let c = func [z@ref] (y: ref/i32 during q) -> ref/i32 during q => y\n        return c(x)\n", "")]
    [InlineData("write-i", "func use<X>(x: X, y: X)\n    X is ref/i32 during static\n    var z = x\n    let k = func [z@ref] () -> i32 => z@follow@follow\n    z = y\n    let n = k()\n", "ComparisonLoanConflict_Kd: z = y")]
    public void ACaptureIsReadInTheFormItsPremiseGives(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    // Such a call under a premise that names no borrow, run: the result outlives what the Closure borrows. A counterpart: it passes before.
    [Fact]
    public void ACapturesFormIsReadAtRunTime()
        => ScalarEmissionTest.EmitFixture(
            "GenericClosureCapturePremise",
            "func gc<U>(x: ref/i32 during q, z: U) -> ref/i32 during q\n    U is Array<i32>\n" + CaptureCall + "    return c(x)\n" + Main + "    let n: i32 = 8\n    let m: Array<i32> = [1, 2]\n    Console.writeLine(\"\\(gc(n@ref, m@move)@follow)\")\n",
            "8\n");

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
