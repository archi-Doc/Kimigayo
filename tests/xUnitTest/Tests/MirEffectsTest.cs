// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>A4, effect summaries on MIR (SPEC 8.11.2, 8.11.3, 8.11.4, 15.6.4; docs/dev/DECISIONS.md R4-M22): each rule with a
/// valid program and an invalid one, through the problems <c>Compilation.BuildMir</c> finds (R4 shadow: unpublished), each as its code,
/// the first line of its subject and its views.</summary>
public sealed partial class MirEffectsTest(ITestOutputHelper output)
{
    // An immutable static, the source's last Property, whose Type stores a layer `s/Box<t{static}/Item>` of a Type whose own argument
    // `X.(K).B` leaves t to no one: its Transferable proof meets that located limit (DECISIONS R7-M642, BU-22), at a valid declaration.
    internal const string Undecided = "struct Item\n    public var value: i32 = 7\n    public init() => ()\nstruct Box<T>\n    let value: T\n" +
        "    public init(value: T) => self.value = value@move\ncontract K\n    associate B\nstruct Q\n    Self is K\n    associate K.B is i32\n" +
        "struct Two<s/T, t/W>\n    s is owner or arc\n    T is ObjectPayload\n    let z: Option<s/Box<t{static}/Item>>\n" +
        "    public init() => self.z = .None\nstruct Hold<X>\n    X is K\n    public var value: i32 = 7\n    let p: Two<arc/Item, X.(K).B>\n" +
        "    public init() => self.p = Two<arc/Item, X.(K).B>.init()\ngroup G\n    public let item: Hold<Q> = Hold<Q>.init()\n";

    // The root range of every source module, every obligation of the program judged; the library's are the library check's (PLAN G951
    // E3), whose bodies a built program need not hold (an owing definition without a body is a broken contract since Z2).
    private const int All = Kimi.Compiler.Parsing.SyntaxTable.LibraryModule;

    private const string Sink = "contract Sink\n    func put(self: uniq/Self, value: i32) -> Result<(), BufferFull>\n        effect confined\n";

    private const string Witness = "struct S\n    Self is Sink\n    var loud: Loud = Loud.init()\n" +
        "    public func put(self: uniq/Self, value: i32) -> Result<(), BufferFull>\n";

    private const string Loud = "struct Loud\n    public var n: i32 = 0\n    drop => Console.writeLine(\"drop\")\n";

    private const string Failed = "IncompatibleContractImplementation_Kd Self is Sink 18446744073709551615";

    private const string Unbounded = "IncompatibleContractImplementation_Kd Self is Check 18446744073709551615";

    private const string Located = "Unsupported_Kd Self is Sink 18446744073709551615";

    // An immutable static whose value is an rc handle, not Transferable, beside a Transferable one.
    private const string Shared = "struct Item\n    public var value: i32 = 7\n    public init() => ()\ngroup Shared\n    public let limit: i32 = 10\n" +
        "    public let node: rc/Item = Item.init()@rc\n";

    // Immutable statics by their Type's Transferable verdict, each read by a copy of an i32 part: an arc handle
    // to a Sealed payload, a view of an open one, a struct that holds a Function value, a Type that grows through an arc handle, and a
    // generic Container's, whose Type its premises do not prove.
    private const string Handles = "struct Item\n    public var value: i32 = 7\n    public init() => ()\n" +
        "open struct Base\n    public var value: i32 = 7\n    public init() => ()\n" +
        "struct Hook\n    public var value: i32 = 7\n    var act: () -> ()\n    public init(act: () -> ()) => self.act = act@move\n" +
        "struct Nest<T>\n    public var value: T\n    var next: Option<arc/Nest<(T, T)>>\n    public init(value: T)\n        self.value = value@move\n" +
        "        self.next = .None\nstruct Slot<T>\n    public var value: i32 = 7\n    var item: Option<T> = .None\n    public init() => ()\n" +
        "struct Cache<T>\n    T is Owned\n    public group Store\n        public let slot: Slot<T> = Slot<T>.init()\n" +
        "        public func peek() -> i32 => slot.value\ngroup Handles\n    public let item: arc/Item = Item.init()@arc\n" +
        "    public let view: arc/Base = Base.init()@arc\n    public let hook: Hook = Hook.init(func [] () => ())\n" +
        "    public let nest: Nest<i32> = Nest<i32>.init(1)\n";

    // Statics whose Type stores a binder's layer under an unknown outer Semantics (Fwd's Any<T>), where the Transferable proof meets a located
    // limit (DECISIONS R7-M642); the second's raw argument refutes it before that.
    private const string Limited = "open struct Base\n    public init() => ()\nstruct Any<s/T>\n    let below: Option<s{static}/Base> = .None\n" +
        "    public init() => ()\nstruct Fwd<T>\n    public var value: i32 = 7\n    let any: Any<T> = Any<T>.init()\n    public init() => ()\n" +
        "group Limited\n    public let plain: Fwd<i32> = Fwd<i32>.init()\n    public let wild: Fwd<raw/i32> = Fwd<raw/i32>.init()\n";

    // A chain that grows through a destructor's composed atom, Deep past Binding's storage bound (AChainGrowingThroughADestructorEndsAtTheBound).
    private const string GrowingChain = "struct D<T>\n    var value: T\n    drop => ()\nstruct G<U>\n    var next: Option<rc/D<G<(U, U)>>>\n    public init()\n" +
        "        self.next = .None\n";

    // Z3's composed forms (AWorkCallUsesItsSelectedSignaturesBound): inner's f() answered by its own confined premise and f(1) composed
    // into the caller; two signatures one premise of the caller proves at T = U = i32; two signatures a Closure `(i32) -> Never` satisfies.
    private const string Mixed = "group H\n    public func inner<F>(f: ref/F) -> i32\n        F is Callable<() -> i32>\n            effect confined\n" +
        "        F is Callable<(i32) -> i32>\n        return f() + f(1)\n";

    private const string Collapse = "group H\n    public func inner<T, U, F>(x: T, y: U, f: ref/F) -> i32\n        T is Copy\n        U is Copy\n" +
        "        F is Callable<(ref/T) -> i32>\n        F is Callable<(ref/U) -> i32>\n        return f(x) + f(y)\n";

    private const string Never = "group H\n    public func inner<F>(f: ref/F) -> i32\n        F is Callable<(i32) -> i32>\n        F is Callable<(i32) -> bool>\n" +
        "        let a: i32 = f(1)\n        let b: bool = f(2)\n        if b => return a\n        return 0\n";

    // A generic's put and, in a put's body, a writer over a fixed buffer of 64 bytes.
    private const string Put = "    public func put(self: uniq/Self, value: i32) -> Result<(), BufferFull>\n";

    private const string Writer = "        var bytes = [64 of 0@u8]\n        var buffer = Text.fixed(bytes@uniq)\n        var writer = Text.writer(buffer@uniq)\n";

    // A generic Type's method with an i32 specialization that destroys an Option<T>, and a pair-binder Container's (O-109 (a)).
    private const string Box = "struct Box<T>\n    public var item: Option<T> = .None\n    public func clear<U>(self: uniq/Self) => ()\n" +
        "    specialize func clear<i32>(self: uniq/Self) => self.item = .None\n";

    private const string Holder = "struct Holder<s/T>\n    s is owner or uniq\n    public var n: i32 = 0\n    public func put<U>(self: ref/Self, v: s/T) => ()\n" +
        "    specialize func put<i32>(self: ref/Self, v: s/T) => ()\n";

    // The same forms in a nested generic Container, with two own slots, with an own pair binder the specialization fixes, and in a cycle
    // between the specialization and its original (the O-109 design review's R17, R19, R20, R23).
    private const string Nested = "struct Outer<T>\n    public struct Inner<U>\n        public var first: Option<T> = .None\n" +
        "        public var second: Option<U> = .None\n        public func clear<V>(self: uniq/Self) => ()\n" +
        "        specialize func clear<i32>(self: uniq/Self)\n            self.first = .None\n            self.second = .None\n";

    private const string TwoSlots = "struct Box<T>\n    public var item: Option<T> = .None\n    public func m<A, B>(self: uniq/Self) => ()\n" +
        "    specialize func m<i32, bool>(self: uniq/Self) => self.item = .None\n";

    private const string OwnBinder = "struct Box<T>\n    public var n: i32 = 0\n    public func put<r/U>(self: ref/Self, v: r/U)\n        r is owner or uniq\n" +
        "        let k = 0\n    specialize func put<";

    private const string Cycle = "struct Box<T>\n    public var item: Option<T> = .None\n    public func clear<U>(self: uniq/Self, d: i32)\n" +
        "        if d > 0 => self.clear<i32>(d - 1)\n    specialize func clear<i32>(self: uniq/Self, d: i32)\n        self.item = .None\n" +
        "        if d > 0 => self.clear<u8>(d - 1)\n";

    private const string Apply = "func apply<F>(f: ref/F) -> i32\n    F is Callable<() -> i32>\n        effect confined\n    return f()\n";

    private const string Noisy = "struct Noisy\n    Self is Equatable\n    public var n: i32 = 0\n    public func equals(self: ref/Self, other: ref/Self) -> bool\n" +
        "        Console.writeLine(\"eq\")\n        return self.n == other.n\n";

    private const string Ranked = "struct Ranked\n    Self is Comparable\n    public var n: i32 = 0\n" +
        "    public func equals(self: ref/Self, other: ref/Self) -> bool => self.n == other.n\n" +
        "    public func compare(self: ref/Self, other: ref/Self) -> i32\n        Console.writeLine(\"cmp\")\n        return self.n - other.n\n";

    private const string Fixed = "contract Fixed: Equatable\n    effect Equatable.equals confined\nstruct Key\n    Self is Fixed\n" +
        "    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n";

    // G308 E1: the DAG Tuple t4 of depth 4 over the pair t1, compared with itself.
    private const string Dag4 = "        let t2 = (t1, t1)\n        let t3 = (t2, t2)\n        let t4 = (t3, t3)\n        _ = t4 == t4\n";

    // G308 review (R4's N5): Dag4 under an ordering, whose 16 leaves share one compare.
    private const string Dag4Less = "        let t2 = (t1, t1)\n        let t3 = (t2, t2)\n        let t4 = (t3, t3)\n        _ = t4 < t4\n";

    // An ordered struct whose compare reads an environment (Ranked) and a pure one (Level).
    private const string Ordered = "struct Ranked\n    Self is Comparable\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n" +
        "    public func compare(self: ref/Self, other: ref/Self) -> i32\n        _ = State.value\n        return 0\n" +
        "struct Level\n    Self is Comparable\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n" +
        "    public func compare(self: ref/Self, other: ref/Self) -> i32 => 0\n";

    // G308 E2: a generic comparison of a DAG Tuple of depth 3 over its leaf T, under Fixed.
    private const string DeepSame = "    public func deep<T>(a: ref/T, b: ref/T) -> bool\n        T is Fixed\n        let x = ((a, a), (a, a))\n" +
        "        let y = ((b, b), (b, b))\n        return (x, x) == (y, y)\n";

    // AnOpenSelfRunsItsWitness's uses of Box<T>: a row's requirement on Box<K> (a Dictionary's key), a default's copy and a tuple
    // operator on (Box<A>, i32) in a generic body (R7-P5a's B1V, B1I and B1T), each reached from S's confined put at i32.
    private const string OpenFind = "group H\n    public func find<K>(table: ref/Dictionary<Box<K>, i32>, key: ref/Box<K>)\n        _ = table.tryGet(key)\n" +
        "struct S\n    Self is Sink\n    var loud: Loud = Loud.init()\n    var boxes: Dictionary<Box<i32>, i32> = [:]\n" + Put +
        "        H.find(self.boxes@ref, Box<i32>.init())\n";

    private const string OpenCopy = "group H\n    public func same<T>(a: ref/T, b: ref/T, marker: bool = a == b) -> bool\n        T is Equatable\n" +
        "        return marker\n    public func peek<A>() -> bool\n        let x = (Box<A>.init(), 1)\n        let y = (Box<A>.init(), 1)\n" +
        "        return H.same(x, y)\n" + Witness + "        _ = H.peek<i32>()\n";

    private const string OpenOperator = "group H\n    public func peek<A>() -> bool\n        return (Box<A>.init(), 1) == (Box<A>.init(), 1)\n" + Witness +
        "        _ = H.peek<i32>()\n";

    // SPEC 8.11.2: an access to a mutable static, any access to an immutable static whose Type is not Transferable (SPEC 15.2.4), a write
    // or an exclusive borrow through its value included, an integer made a pointer and a foreign call obtain authority from the
    // environment; reading a Transferable immutable static (its initializer enters the summary), writing through a raw input and a foreign
    // call where nothing owes confined do not. A part a rejected form reads is read at its own node (DECISIONS Z17, SPEC 13.7.1 step 1),
    // so a derived write's right side reading an rc payload of an immutable static obtains that authority as its decided twin does, and
    // one reading a Transferable static does not (fail-before: the first, no problem, the site's undecided use of the static a dependent
    // of the error). A generic Container's static is asked at the read's own occurrence under the reader's premises (PLAN Q-1616): the direct
    // read at `Cache<i32>` is valid; the read in `peek` is INVALID, since a summary is one for each declaration, under its own premises (SPEC
    // 15.6.4). A static whose proof met a limit is undecided: the located Unsupported_Kd at the obligation (fail-before: no problem).
    // Fail-before: view, hook, peek, the write and the exclusive borrow, no problem; nest, the conflict (a growing Type passed the
    // old walk's bound).
    [Theory]
    [InlineData("group G\n    public var count: i32 = 0\n", "        _ = G.count\n", Failed)]
    [InlineData("group G\n    public let count: i32 = 2 + 3\n", "        _ = G.count\n", "")]
    [InlineData("group G\n    public let count: i32 = G.noisy()\n    public func noisy() -> i32\n        Console.writeLine(\"x\")\n        return 2\n", "        _ = G.count\n", Failed)]
    [InlineData("group G\n    public let pointer: raw/i32 = null\n", "        _ = G.pointer\n", Failed)]
    [InlineData("group G\n    public let value: i32 = 4\n", "        _ = G.value\n", "")]
    [InlineData("group G\n    public let pair: (i32, i32) = (1, 2)\n", "        _ = G.pair.0\n", "")]
    [InlineData("group G\n    public var pair: (i32, i32) = (1, 2)\n", "        _ = G.pair.0\n", Failed)]
    [InlineData("struct H\n    public let n: i32 = 1\n    public let p: Option<raw/i32> = .None\n    public init() => ()\ngroup G\n    public let h: H = H.init()\n", "        _ = G.h.n\n", Failed)]
    [InlineData(Limited, "        _ = Limited.plain.value\n", Located)]
    [InlineData(Limited, "        _ = Limited.wild.value\n", Failed)]
    [InlineData("", "        unsafe\n            let register = 0x40000000@raw/i32\n            *register = value\n", Failed)]
    [InlineData("", "        let output: raw/i32 = null\n        unsafe => *output = value\n", "")]
    [InlineData(
        "group Native\n    #LibraryImport(\"kernel32\", \"QueryPerformanceCounter\")\n    public unsafe func query(value: raw/i64) -> i32\n",
        "        let output: raw/i64 = null\n        unsafe => _ = Native.query(output)\n",
        Failed)]
    [InlineData(Shared, "        missing = Shared.node.value\n", Failed)]
    [InlineData(Shared, "        var m = 0\n        m = Shared.node.value\n", Failed)]
    [InlineData(Shared, "        missing = Shared.limit\n", "")]
    [InlineData(Handles, "        _ = Handles.item.value\n", "")]
    [InlineData(Handles, "        _ = Handles.view.value\n", Failed)]
    [InlineData(Handles, "        _ = Handles.hook.value\n", Failed)]
    [InlineData(Handles, "        _ = Handles.nest.value\n", "")]
    [InlineData(Handles, "        _ = Cache<i32>.Store.slot.value\n", "")]
    [InlineData(Handles, "        _ = Cache<i32>.Store.peek()\n", Failed)]
    [InlineData(Undecided, "        _ = G.item.value\n", "Unsupported_Kd Self is Sink 18446744073709551615")]
    [InlineData("group G\n    public let loud: Loud = Loud.init()\n", "        _ = G.loud.n\n", "")]
    [InlineData("group G\n    public let pointer: raw/i32 = null\n", "        unsafe => *G.pointer = 1\n", Failed)]
    [InlineData("group H\n    public func set(t: uniq/i32) => t@follow = 1\ngroup G\n    public let pointer: raw/i32 = null\n", "        unsafe => H.set((*G.pointer)@uniq)\n", Failed)]
    public void ConfinedExcludesEnvironmentAuthority(string declarations, string body, string expected)
        => Assert.Equal(Expected(expected), Problems(Sink + Loud + declarations + Witness + body + "        return .Ok(())\n"));

    // DECISIONS R7-M642: an unproven Type of a generic Container's static is no limit of the proof: another body reads it at a closed instance,
    // where it is proven (VALID); the Container's own does under its premises, without the proof an environment effect (INVALID).
    [Theory]
    [InlineData("struct Cache<T>\n    T is Owned\n    public init() => ()\n    public group G\n        public let n: Option<T> = .None\nstruct R\n    Self is Sink\n", "Cache<i32>.G.n", "")]
    [InlineData("struct S<T>\n    T is Owned\n    Self is Sink\n    public group G\n        public let n: Option<T> = .None\n", "S<T>.G.n", Failed)]
    public void AGenericContainersStaticIsNoLimitOfTheProof(string declarations, string field, string expected)
    {
        var c = MirBuildTest.Compile("contract Sink\n    func put(self: uniq/Self, value: i32) -> i32\n        effect confined\n" + declarations +
            $"    public init() => ()\n    public func put(self: uniq/Self, value: i32) -> i32\n        match {field}\n            .Some(_) => return 1\n" +
            "            .None => return value\npublic func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(Expected(expected), Problems(c, c.BuildMir()));
    }

    // SPEC 8.11.2, 15.6.4: the summary is transitive through callees, also through mutual recursion, whose fixed point terminates.
    [Theory]
    [InlineData("    public func c() => Console.writeLine(\"c\")\n", Failed)]
    [InlineData("    public func c() => ()\n", "")]
    [InlineData("    public func c() => H.a()\n", "")]
    [InlineData("    public func c()\n        H.a()\n        Console.writeLine(\"c\")\n", Failed)]
    public void SummariesAreTransitive(string last, string expected)
        => Assert.Equal(Expected(expected), Problems(Transitive(last)));

    // SPEC 8.15, 8.11.3 (plan Appendix B X2): a requirement call in a generic body has the bounds of that body's own premises, never those
    // of an instance: the helper calls take under `S is Source`, which declares no confined bound, though Feed also proves Confined.
    [Theory]
    [InlineData("Source", Failed)]
    [InlineData("Confined", "")]
    public void RequirementCallsUseTheCallersPremises(string premise, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + "contract Source\n    associate Item\n    func take(self: uniq/Self) -> Option<Self.Item>\n" +
                "contract Confined: Source\n    effect Source.take confined\nstruct Feed\n    Self is Confined\n    associate Source.Item is i32\n" +
                "    public func take(self: uniq/Self) -> Option<i32> => .None\n" +
                $"group H\n    public func drain<T>(source: uniq/T)\n        T is {premise}\n        _ = source.take()\n" +
                Witness.Replace("Loud = Loud.init()\n", "Loud = Loud.init()\n    var feed: Feed = Feed.init()\n", StringComparison.Ordinal) +
                "        H.drain(self.feed@uniq)\n        return .Ok(())\n"));

    // SPEC 8.7: every implementation of a closed Contract (Position, PositionRange) reads only its boundaries and the length and has no
    // other effect, so the library's position operations need no bound of their own; a generic helper over another Contract keeps X2.
    [Theory]
    [InlineData("        var view = values.sliceUniq()\n        view[0] = 7\n", "")]
    [InlineData("        values.insert(0, 5)\n        _ = values.remove(0)\n", "")]
    [InlineData("        _ = values.tryGet(1)\n        _ = values.trySlice(0..1)\n", "")]
    [InlineData("        _ = H.at(3, values.length)\n", "")]
    [InlineData("        _ = H.locate(Spot.init(), values.length)\n", "IncompatibleContractImplementation_Kd Self is Filler 18446744073709551615")]
    [InlineData("        _ = H.atItem(3, values.length)\n", "")]
    [InlineData("        _ = H.locateItem(Spot.init(), values.length)\n", "IncompatibleContractImplementation_Kd Self is Filler 18446744073709551615")]
    public void ClosedContractRequirementsHaveNoEffect(string body, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems("contract Locate\n    func locate(self: ref/Self, length: isize) -> Option<isize>\nstruct Spot\n    Self is Locate\n" +
                "    public func locate(self: ref/Self, length: isize) -> Option<isize> => .None\ngroup H\n" +
                "    public func at<P>(p: P, length: isize) -> Option<isize>\n        P is Position\n        return p.tryResolve(length)\n" +
                "    public func locate<P>(p: P, length: isize) -> Option<isize>\n        P is Locate\n        return p.locate(length)\n" +
                "    public func atItem<P>(p: P, length: isize) -> Option<isize>\n        P is Position\n        let resolve = P.tryResolve\n" +
                "        return resolve(p, length)\n    public func locateItem<P>(p: P, length: isize) -> Option<isize>\n        P is Locate\n" +
                "        let locate = P.locate\n        return locate(p@ref, length)\n" +
                "contract Filler\n    func fill(self: ref/Self, values: uniq/Array<i32>)\n        effect confined\nstruct F\n    Self is Filler\n" +
                "    public func fill(self: ref/Self, values: uniq/Array<i32>)\n" + body));

    // SPEC 7.2.3, 8.11.3, 21.3.1: a default's copy calls its requirement on the call's closed Self. On a Type of the library witness table the
    // witness is a generic group function, which A4 enters at the Self's arguments (TyCtxt.LibraryInstance): a fixed array's enumeration, also
    // of elements with a destructor, which it never destroys, and an integer's position read, whether or not a specialization covers the
    // integer, have no effect (fail-before: each, a limit); a default that also writes to the console has one, a conflict under `confined`.
    [Theory]
    [InlineData("H.walk(a)", "")]
    [InlineData("H.walk(c)", "")]
    [InlineData("H.walk(d)", "")]
    [InlineData("H.place(b)", "")]
    [InlineData("H.place(7@u8)", "")]
    [InlineData("H.place(7@isize)", "")]
    [InlineData("H.loud(a)", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    public void ADefaultsCopyEntersALibraryWitnessAtItsInstance(string call, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Loud + "contract Work\n" +
                "    func run(self: ref/Self, a: ref/[2 of i32], b: i32, c: ref/[3 of i64], d: ref/[2 of Loud]) -> i32\n        effect confined\n" +
                "group H\n    public func take<I>(item: I) -> bool => true\n" +
                "    public func shout<I>(item: I) -> bool\n        Console.writeLine(\"shout\")\n        return true\n" +
                "    public func walk<C>(values: ref/C, seen: bool = H.take(values.iterate())) -> i32\n        C is Iterable\n        return 1\n" +
                "    public func loud<C>(values: ref/C, seen: bool = H.shout(values.iterate())) -> i32\n        C is Iterable\n        return 1\n" +
                "    public func place<P>(p: P, at: Option<isize> = p.tryResolve(4)) -> i32\n        P is Position\n        return 1\n" +
                "struct W\n    Self is Work\n" +
                $"    public func run(self: ref/Self, a: ref/[2 of i32], b: i32, c: ref/[3 of i64], d: ref/[2 of Loud]) -> i32 => {call}\n"));

    // SPEC 7.2.3, 8.11.3, 15.6.4 (PLAN G589, G663; O-109 (a)): a default's copy calls a requirement on a closed Self whose witness has a
    // specialization that writes to the console: A4 enters the witness's declaration, whose summary includes the writing `f<i32>` at
    // every key, a conflict under `confined`. Only this record is asserted: the call's depth record is G664's.
    [Theory]
    [InlineData("i32")]
    [InlineData("i64")]
    public void ADefaultsCopyEntersTheWitnessesSpecialization(string key)
        => Assert.Contains(
            "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615",
            Problems("contract Gen\n    func f<T>(self: ref/Self, x: ref/T) -> bool\nstruct S\n    Self is Gen\n" +
                "    public func f<T>(self: ref/Self, x: ref/T) -> bool => true\n" +
                "    specialize func f<i32>(self: ref/Self, x: ref/i32) -> bool\n        Console.writeLine(\"s\")\n        return true\n" +
                $"contract Work\n    func run(self: ref/Self, s: ref/S, v: ref/{key}) -> i32\n        effect confined\n" +
                $"group H\n    public func d<C>(c: ref/C, v: ref/{key}, seen: bool = c.f(v)) -> i32\n        C is Gen\n        return 1\n" +
                $"struct W\n    Self is Work\n    public func run(self: ref/Self, s: ref/S, v: ref/{key}) -> i32\n        _ = H.d(s, v)\n        return 1\n"));

    // SPEC 7.2.3, 8.6.3, 15.6.4 (PLAN G663): a default's copy calls a requirement with own Type parameters on a closed Self, a generic
    // Type's instance: A4 enters the witness at the call's own Types, its own slots the requirement's by position (the witness names them
    // `X` and `Y`), so its `Drop(X)` composes at the call: nothing at a Copy Type or one without a destructor, also beside a Loud the witness
    // only borrows or the Self only holds (fail-before: a limit, `Unsupported_Kd` at the conformance), and Loud's console write at Loud
    // (fail-before: the same limit instead of the conflict). Only the conformance's records are asserted: the call's depth record is G664's.
    [Theory]
    [InlineData("S<Loud>", "1, v", "")]
    [InlineData("S<i32>", "Quiet.init(), v", "")]
    [InlineData("S<i32>", "Loud.init(), v", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    public void ADefaultsCopyEntersTheWitnessAtTheCallsOwnTypes(string self, string arguments, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Loud + "struct Quiet\n    public var n: i32 = 0\ncontract Gen\n    func f<T, U>(self: ref/Self, x: T, y: ref/U) -> bool\n" +
                "struct S<A>\n    Self is Gen\n    public var item: Option<A> = .None\n" +
                "    public func f<X, Y>(self: ref/Self, x: X, y: ref/Y) -> bool => true\n" +
                $"contract Work\n    func run(self: ref/Self, s: ref/{self}, v: ref/Loud) -> i32\n        effect confined\n" +
                $"group H\n    public func d<C>(c: ref/C, v: ref/Loud, seen: bool = c.f({arguments})) -> i32\n        C is Gen\n        return 1\n" +
                $"struct W\n    Self is Work\n    public func run(self: ref/Self, s: ref/{self}, v: ref/Loud) -> i32 => H.d(s, v)\n")
                .Where(static x => x.Contains("Self is Work", StringComparison.Ordinal)).ToArray());

    // SPEC 8.6.3 (PLAN G663): the witness's own slots are its requirement's by position, names not counting, a length slot among them: a
    // witness that names its Type slots in the other order destroys its first slot's Type, the call's first (by name the two rows would
    // swap verdicts), and one with a length slot destroys the call's elements at the call's length (fail-before: each row the limit,
    // `Unsupported_Kd` at the conformance).
    [Theory]
    [InlineData("f<T, U>(self: ref/Self, x: T, y: ref/U)", "f<U, T>(self: ref/Self, x: U, y: ref/T)", "1, v", "")]
    [InlineData("f<T, U>(self: ref/Self, x: T, y: ref/U)", "f<U, T>(self: ref/Self, x: U, y: ref/T)", "Loud.init(), n", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData("f<T, length N>(self: ref/Self, x: [N of T])", "f<U, length M>(self: ref/Self, x: [M of U])", "[1, 2]", "")]
    [InlineData("f<T, length N>(self: ref/Self, x: [N of T])", "f<U, length M>(self: ref/Self, x: [M of U])", "[Loud.init(), Loud.init()]", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    public void ADefaultsCopyBindsTheWitnessesOwnSlotsByPosition(string requirement, string witness, string arguments, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Loud + $"contract Gen\n    func {requirement} -> bool\nstruct S\n    Self is Gen\n    public func {witness} -> bool => true\n" +
                "contract Work\n    func run(self: ref/Self, s: ref/S, v: ref/Loud, n: ref/i32) -> i32\n        effect confined\n" +
                $"group H\n    public func d<C>(c: ref/C, v: ref/Loud, n: ref/i32, seen: bool = c.f({arguments})) -> i32\n        C is Gen\n        return 1\n" +
                "struct W\n    Self is Work\n    public func run(self: ref/Self, s: ref/S, v: ref/Loud, n: ref/i32) -> i32 => H.d(s, v, n)\n")
                .Where(static x => x.Contains("Self is Work", StringComparison.Ordinal)).ToArray());

    // SPEC 7.2.3, 8.11.2, 13.4.1: a default's copy compares the call's closed Self, a Tuple with a string part: A4 reads each leaf the
    // comparison runs, the string's library witness among them, which has no environment effect; a leaf that writes to the console has one,
    // a conflict under `confined`.
    [Theory]
    [InlineData("(string, i32)", "same", "bool", "", "")]
    [InlineData("(string, i32)", "order", "i32", "", "")]
    [InlineData("((string, i32), bool)", "same", "bool", "", "")]
    [InlineData("(Noisy, string)", "same", "bool", Noisy, "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData("(Ranked, string)", "order", "i32", Ranked, "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData("((Noisy, string), bool)", "same", "bool", Noisy, "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    public void AComparisonOfAStringPartReadsItsWitness(string self, string call, string result, string leaf, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems($"contract Work\n    func run(self: ref/Self, a: ref/{self}, b: ref/{self}) -> {result}\n        effect confined\n" + leaf +
                "group H\n    public func same<T>(x: ref/T, y: ref/T, seen: bool = x.equals(y)) -> bool\n        T is Equatable\n        return seen\n" +
                "    public func order<T>(x: ref/T, y: ref/T, seen: i32 = x.compare(y)) -> i32\n        T is Comparable\n        return seen\n" +
                $"struct W\n    Self is Work\n    public func run(self: ref/Self, a: ref/{self}, b: ref/{self}) -> {result} => H.{call}(a, b)\n"));

    // SPEC 22.2.2, 8.11.2: a lookup compares its Tuple key with each entry's, the string part by the library's witness: no environment effect.
    [Fact]
    public void ALookupByATupleKeyWithAStringPartIsConfined()
        => Assert.Empty(Problems(
            "contract Work\n    func run(self: ref/Self, d: ref/Dictionary<(string, i32), i32>) -> bool\n        effect confined\n" +
            "struct W\n    Self is Work\n    public func run(self: ref/Self, d: ref/Dictionary<(string, i32), i32>) -> bool\n" +
            "        let key = (\"a\", 1)\n        _ = d.tryGet(key@ref)\n        return true\n"));

    // SPEC 15.6.4, 8.13.3 (the owner's O-109 (a)): a call's callee is the original declaration, whose summary includes every
    // implementation of its closed explicit-specialization set, whichever body the key selects: an effect of either body is the call's.
    // A function item's call too; with neither body writing, nothing.
    [Theory]
    [InlineData("Console.writeLine(\"g\")", "()", "        H.trace(1)\n", Failed)]
    [InlineData("Console.writeLine(\"g\")", "()", "        H.trace(true)\n", Failed)]
    [InlineData("()", "Console.writeLine(\"s\")", "        H.trace(true)\n", Failed)]
    [InlineData("()", "Console.writeLine(\"s\")", "        H.trace(1)\n", Failed)]
    [InlineData("Console.writeLine(\"g\")", "()", "        let f = H.trace<i32>\n        f(1)\n", Failed)]
    [InlineData("()", "Console.writeLine(\"s\")", "        let f = H.trace<i32>\n        f(1)\n", Failed)]
    [InlineData("()", "()", "        H.trace(true)\n        H.trace(1)\n        let f = H.trace<i32>\n        f(1)\n", "")]
    public void CallsRunEveryBodyOfTheirDeclaration(string original, string specialization, string call, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + $"group H\n    public func trace<T>(v: T) => {original}\n    specialize func trace<i32>(v: i32) => {specialization}\n" +
                Witness + call + "        return .Ok(())\n"));

    // SPEC 8.13.1, 15.6.4, 16.3.3 (O-109 (a)): a generic Type's method specialization fixes only its own slots, so the declaration's summary
    // enters it in the Container's case of the caller's view: Box<Loud>'s family destroys an Option<Loud> at any key, Box<i32>'s nothing at
    // the matching key (before: its atoms over T reached the caller), Holder<s/T> at uniq/Loud destroys no Loud at either key (before: every
    // case at the matching key), the owner case does. The same in a nested Container, at a key matching one of two own slots, with an own
    // pair binder the specialization fixes at Loud (destroyed) or Quiet, and in a cycle between the specialization and its original.
    [Theory]
    [InlineData(Box, "b: uniq/Box<Loud>", "b.clear<bool>()", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData(Box, "b: uniq/Box<i32>", "b.clear<i32>()", "")]
    [InlineData(Holder, "x: uniq/Loud, h: ref/Holder<uniq{x}/Loud>", "h.put<bool>(x)", "")]
    [InlineData(Holder, "x: uniq/Loud, h: ref/Holder<uniq{x}/Loud>", "h.put<i32>(x)", "")]
    [InlineData(Holder, "h: ref/Holder<Loud>, x: Loud", "h.put<bool>(x@move)", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData(Nested, "b: uniq/Outer<Loud>.Inner<i32>", "b.clear<bool>()", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData(Nested, "b: uniq/Outer<i32>.Inner<Quiet>", "b.clear<i32>()", "")]
    [InlineData(TwoSlots, "b: uniq/Box<Loud>", "b.m<i32, i32>()", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData(TwoSlots, "b: uniq/Box<i32>", "b.m<i32, bool>()", "")]
    [InlineData(OwnBinder + "Loud>(self: ref/Self, v: Loud) => ()\n", "b: ref/Box<i32>, x: uniq/Loud", "b.put(x)", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData(OwnBinder + "Quiet>(self: ref/Self, v: Quiet) => ()\n", "b: ref/Box<i32>, x: uniq/Loud", "b.put(x)", "")]
    [InlineData(Cycle, "b: uniq/Box<Loud>", "b.clear<u8>(2)", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData(Cycle, "b: uniq/Box<i32>", "b.clear<u8>(2)", "")]
    public void AMethodSpecializationIsEnteredInItsContainersCase(string container, string parameters, string call, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Loud + Quiet + $"contract Work\n    func run(self: ref/Self, {parameters}) -> i32\n        effect confined\n" + container +
                $"struct W\n    Self is Work\n    public func run(self: ref/Self, {parameters}) -> i32\n        {call}\n        return 1\n"));

    // SPEC 8.13, 15.6.4: a declaration's summary enters each of its specializations once, in the order they are declared: after the
    // declaration's own atom (D) those of its specializations at bool, i32 and u8, which destroy an Option of B, of A and of C.
    [Fact]
    public void ADeclarationsSpecializationsAreEnteredInTheirOrder()
    {
        var c = MirBuildTest.Compile(
            "struct Box<A, B, C, D>\n    public var a: Option<A> = .None\n    public var b: Option<B> = .None\n    public var c: Option<C> = .None\n" +
            "    public var d: Option<D> = .None\n    public func clear<U>(self: uniq/Self) => self.d = .None\n" +
            "    specialize func clear<bool>(self: uniq/Self) => self.b = .None\n    specialize func clear<i32>(self: uniq/Self) => self.a = .None\n" +
            "    specialize func clear<u8>(self: uniq/Self) => self.c = .None\npublic func main() => ()\n");
        var (effects, _, program) = Analyzed(c);
        var clear = program.VersionBodies.ToArray().First(static x => x.Key.Decl?.Name == "clear");
        Assert.Equal(["D", "B", "A", "C"], effects.Items(clear, 0, out _).ToArray().Select(static x => TyCtxt.Name(x.Type!)));
        Assert.Equal(Enumerable.Range(1, 4).Select(i => c.Types.Implementation(clear.Key.Decl!, null, i)), Enumerable.Range(0, 4).Select(i => c.Types.SpecializationAt(clear.Key.Decl!, i)));
    }

    // PLAN G3880: A4 reads the list of a declaration's specializations once, so the entries read grow with N (an index into the
    // selection's list, counted from the front, read 3/2 N²).
    [Fact]
    public void ADeclarationsSpecializationsAreReadOnce()
    {
        var reads = new[] { 500, 1000, 2000 }.Select(static n =>
        {
            var c = MirBuildTest.Compile("group H\n    public func f<T>() -> i32 => 0\n" + string.Concat(Enumerable.Range(1, n).Select(static i => string.Create(
                System.Globalization.CultureInfo.InvariantCulture, $"    specialize func f<[{i} of i32]>() -> i32 => {i}\n"))) + "public func main() => ()\n");
            var before = c.Binding.SpecializationReads;
            _ = Analyzed(c);
            return c.Binding.SpecializationReads - before;
        }).ToArray();
        output.WriteLine($"N 500, 1000, 2000: entries read {string.Join(", ", reads)}");
        Assert.True(reads[0] > 0 && reads[2] - reads[1] == 2 * (reads[1] - reads[0]), string.Join(", ", reads));
    }

    // SPEC 8.4, 15.6.4: a conformance checks every implementation of its witness, specializations included: the witness's summary includes
    // its specialization's effect, reported in each view of the witness.
    [Theory]
    [InlineData("Console.writeLine(\"s\")", "IncompatibleContractImplementation_Kd Self is Show 18446744073709551615")]
    [InlineData("()", "")]
    public void AWitnessesSpecializationsOweItsBound(string specialization, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems("contract Show\n    func show<U>(self: ref/Self, u: ref/U)\n        effect confined\nstruct S\n    Self is Show\n" +
                $"    public func show<U>(self: ref/Self, u: ref/U) => ()\n    specialize func show<i32>(self: ref/Self, u: ref/i32) => {specialization}\n"));

    // SPEC 8.13: an omitted argument evaluates the original's default, also where a specialization is called: inline, or as a call of the
    // template where the defaults reach each other (a's default calls b, whose default calls a; b prints).
    [Theory]
    [InlineData("        _ = H.a(1)\n", Failed)]
    [InlineData("        _ = H.a(1, n: 2)\n", "")]
    public void ADefaultIsTheOriginalsUnderASpecialization(string call, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + "group H\n    public func a<T>(v: T, n: i32 = H.b(1)) -> i32 => n\n    specialize func a<i32>(v: i32, n: i32) -> i32 => n\n" +
                "    public func b(m: i32, k: i32 = H.a(m)) -> i32\n        Console.writeLine(\"b\")\n        return k\n" + Witness + call + "        return .Ok(())\n"));

    // SPEC 8.11.3: a requirement call whose Self is closed runs that Type's implementation, entered like any call.
    [Theory]
    [InlineData("", "")]
    [InlineData("        Console.writeLine(\"equals\")\n", Failed)]
    public void AClosedSelfRequirementCallRunsItsWitness(string effect, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + "struct Key\n    Self is Equatable\n    public var n: i32 = 0\n    public func equals(self: ref/Self, other: ref/Self) -> bool\n" +
                effect + "        return self.n == other.n\n" + Witness + "        let key = Key.init()\n        _ = key == key\n        return .Ok(())\n"));

    // SPEC 16.3, 8.11.3 rule 1: destroying a value runs its destructor; a generic helper's destruction of its parameter composes through
    // the caller's argument (Loud's drop prints, i32 has none); an abstract value destroyed at the top is unknown unless proven Copy.
    [Theory]
    [InlineData("        H.discard(Loud.init())\n", Failed)]
    [InlineData("        H.discard(value)\n", "")]
    [InlineData("        H.discard(self.loud@ref)\n", "")]
    public void DestructionComposesThroughTheArgument(string body, string expected)
        => Assert.Equal(Expected(expected), Problems(Sink + Loud + "group H\n    public func discard<T>(item: T) => ()\n" + Witness + body + "        return .Ok(())\n"));

    [Theory]
    [InlineData("", "IncompatibleContractImplementation_Kd Self is Eater 18446744073709551615")]
    [InlineData("        T is Copy\n", "")]
    public void AnAbstractDestructionNeedsCopyAtTheTop(string premise, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems($"contract Eater\n    func eat<T>(self: ref/Self, item: T)\n{premise}        effect confined\nstruct E\n    Self is Eater\n" +
                $"    public func eat<T>(self: ref/Self, item: T)\n{premise}        ()\n"));

    // SPEC 4.9.6 (R8-A1d): an owning iterator's destruction, Array or fixed array, destroys its elements through destroyValues, which reports the
    // same Drop of `E` the bodies' loops did: a loud element fails a confined bound, a cleanup-free one does not. A fixed array's owning
    // iterator is its loop's (SPEC 22.1: its entry is no member; PLAN G776-b).
    [Theory]
    [InlineData("Loud", "Array<Loud> = []", "let it = a@move.intoIterator()", "IncompatibleContractImplementation_Kd Self is Make 18446744073709551615")]
    [InlineData("Loud", "[1 of Loud] = [Loud.init()]", "for _ in a@move => exit", "IncompatibleContractImplementation_Kd Self is Make 18446744073709551615")]
    [InlineData("i32", "Array<i32> = []", "let it = a@move.intoIterator()", "")]
    [InlineData("i32", "[1 of i32] = [1]", "for _ in a@move => exit", "")]
    public void AnOwningIteratorsDestructionDropsItsElements(string element, string declaration, string entry, string expected)
    {
        _ = element;
        Assert.Equal(
            Expected(expected),
            Problems(Loud + "contract Make\n    func make(self: ref/Self) -> i32\n        effect confined\nstruct M\n    Self is Make\n" +
                $"    public func make(self: ref/Self) -> i32\n        var a: {declaration}\n        {entry}\n        return 0\n"));
    }

    // R4-M6a: a Drop destroys what A2's verdicts leave in the view: a moved value nothing (Elide), a partly moved one its remaining parts
    // (Open: the moved Field's row is Elide, the other Field has none and follows the own bit), a whole one its Type (Keep).
    [Theory]
    [InlineData("        let l = Loud.init()\n        return l@move\n", "")]
    [InlineData("        let l = Loud.init()\n        return Loud.init()\n", "IncompatibleContractImplementation_Kd Self is Make 18446744073709551615")]
    [InlineData("        let p = Pair.init()\n        return p.a@move\n", "")]
    [InlineData("        let p = Twin.init()\n        return p.a@move\n", "IncompatibleContractImplementation_Kd Self is Make 18446744073709551615")]
    public void DropsDestroyWhatA2Leaves(string body, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Loud + "struct Pair\n    public var a: Loud = Loud.init()\n    public var b: i32 = 0\nstruct Twin\n    public var a: Loud = Loud.init()\n" +
                "    public var b: Loud = Loud.init()\ncontract Make\n    func make(self: ref/Self) -> Loud\n        effect confined\nstruct M\n    Self is Make\n" +
                "    public func make(self: ref/Self) -> Loud\n" + body));

    // PLAN G220 (SPEC 15.1.6, 16.3.2): a matched Subject's Drop after the arms' join destroys only what its active Case still holds. The
    // Some arm appending the exchanged Loud (SPEC 4.9.6: `append` destroys nothing) and a None arm leave nothing to destroy, so the witness
    // is confined (8.11.2; A2: `open ((_ as case 0) elide)`); a `.Some(_)` arm leaves the Loud in the Subject, destroyed at the join
    // (G220 review C1's sinkAppendsItsLoud and sinkDropsItsLoud).
    [Theory]
    [InlineData("            .Some(let l) => self.items.append(l@move)\n", "")]
    [InlineData("            .Some(_) => ()\n", Failed)]
    public void AJoinDestroysOnlyTheActiveCasesPayload(string some, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + "struct S\n    Self is Sink\n    var slot: Option<Loud> = .None\n    var items: Array<Loud> = []\n" + Put +
                "        match self.slot@exchange(.None)\n" + some + "            .None => ()\n        return .Ok(())\n"));

    // R4-M6a: a Drop only the checks reach runs no destructor (drop elaboration applies to runtime paths only, SPEC 14.10.3), whatever its
    // group (a whole value's Keep, a partly moved one's Open: PLAN G641 kind 4), while the check-only statements' own effects count.
    [Theory]
    [InlineData("        let l = Loud.init()\n", "")]
    [InlineData("        let p = (Loud.init(), Loud.init())\n        let a = p.0@move\n", "")]
    [InlineData("        Console.writeLine(\"x\")\n", Failed)]
    public void ACheckOnlyDropRunsNothing(string checkOnly, string expected)
        => Assert.Equal(Expected(expected), Problems(Sink + Loud + Witness + "        return .Ok(())\n" + checkOnly));

    // R4-M6b: a struct that declares a drop is destroyed by its destructor body alone, whose field cleanup destroys its Fields; the
    // library's fixed-array remainder, which holds its elements in an InlineStorage, destroys the remaining elements in its drop body.
    [Theory]
    [InlineData("Loud = Loud.init()", "        let o = Outer.init()\n", Failed)]
    [InlineData("i32 = 0", "        let o = Outer.init()\n", "")]
    [InlineData("i32 = 0", "        let values: [2 of Loud] = [Loud.init(), Loud.init()]\n        for item in values@move => ()\n", Failed)]
    [InlineData("i32 = 0", "        let values: [2 of i32] = [1, 2]\n        for item in values@move => ()\n", "")]
    public void AStructThatDeclaresADropIsDestroyedByItsBody(string inner, string body, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + $"struct Outer\n    public var inner: {inner}\n    drop => ()\n" + Witness + body + "        return .Ok(())\n"));

    // SPEC 8.15: a callee's Semantics case views are those its call selects: a pair binder bound to a reference is the reference case,
    // whose value is not destroyed.
    [Theory]
    [InlineData("        H.keep(Loud.init())\n", Failed)]
    [InlineData("        H.keep(self.loud@ref)\n", "")]
    public void CallsEnterTheViewsTheirSubstitutionSelects(string body, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + "group H\n    public func keep<s/T>(item: s/T)\n        s is owner or ref\n        ()\n" + Witness + body + "        return .Ok(())\n"));

    // SPEC 8.11.4: a call through a Callable input composes the actual Closure's or function item's summary at the caller; a bounded
    // input's binding owes its bound after selection, decided by the premises where they can (a missing premise, an erased Function Type)
    // at the argument; an owner call also destroys the remaining environment. Declared before the helpers, the worker is evaluated before
    // invoke has its atom, so the Closure's body is a read only a later evaluation makes: a dependency recorded only at a node's first
    // evaluation would lose the failure (the 2b-7 review's mutant).
    [Theory]
    [InlineData("42", false, "")]
    [InlineData("Helpers.noisy()", false, "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData("Helpers.noisy()", true, "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    public void SummariesComposeCallbacksThroughActualArguments(string expression, bool workerFirst, string expected)
    {
        const string Helpers = "group Helpers\n    public func invoke<F>(f: ref/F) -> i32\n        F is Callable<() -> i32>\n        return f()\n" +
            "    public func noisy() -> i32\n        Console.writeLine(\"noisy\")\n        return 0\n";
        var worker = $"struct Worker\n    Self is Work\n    public func run(self: ref/Self) -> i32 => Helpers.invoke(func [] () -> i32 => {expression})\n";
        Assert.Equal(
            Expected(expected),
            Problems("contract Work\n    func run(self: ref/Self) -> i32\n        effect confined\n" + (workerFirst ? worker + Helpers : Helpers + worker)));
    }

    [Theory]
    [InlineData("func entry() -> i32 => apply(func [] () -> i32 => 42)\n", "")]
    [InlineData("func noisy() -> i32\n    Console.writeLine(\"noisy\")\n    return 0\nfunc entry() -> i32 => apply(noisy)\n", "UnsatisfiedEffectBound_Kd noisy 18446744073709551615")]
    [InlineData("func forward<G>(g: ref/G) -> i32\n    G is Callable<() -> i32>\n    return apply(g)\n", "UnsatisfiedEffectBound_Kd g 18446744073709551615")]
    [InlineData("func entry() -> i32\n    let f: () -> i32 = func [] () -> i32 => 5\n    return apply(f@ref)\n", "UnsatisfiedEffectBound_Kd f@ref 18446744073709551615")]
    public void CallableBindingsOweTheirBound(string declarations, string expected)
        => Assert.Equal(Expected(expected), Problems(Apply + declarations));

    // SPEC 8.11.4: a binding's remaining atoms are resolved by the premises of the use: consume's destruction of its T is the user's T,
    // which only the user's premise proves Copy.
    [Theory]
    [InlineData("    T is Copy\n", "")]
    [InlineData("", "UnsatisfiedEffectBound_Kd consume<T> 18446744073709551615")]
    public void ACallableBindingIsJudgedUnderTheUsesPremises(string premise, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems("func take<U, F>(f: ref/F, value: U)\n    F is Callable<(U) -> ()>\n        effect confined\n    f(value@move)\n" +
                $"func consume<T>(v: T) => ()\nfunc user<T>(v: T)\n{premise}    take(consume<T>, v@move)\n"));

    // SPEC 8.11.4, 8.14, 8.15.2 (G642, C-155 L1): a Closure Copy in every Semantics case (owner or ref, T is Copy) destroys nothing in
    // any instance, so the owner call meets `effect confined`; in an rc case the capture is no Copy, so its drop owes the bound.
    [Theory]
    [InlineData("owner or ref", "value", "")]
    [InlineData("owner or rc", "value@move", "UnsatisfiedEffectBound_Kd c@move 18446744073709551615")]
    public void AClosureCopyInEveryCaseMeetsAConfinedBound(string admitted, string capture, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems("func run<F>(f: F) -> i32\n    F is Callable<owner, () -> i32>\n        effect confined\n    return f@move()\n" +
                $"func h<s/T>(value: s/T) -> i32\n    s is {admitted}\n    T is Copy\n    let c = func [{capture}] () -> i32\n" +
                "        return 1\n    return run(c@move)\n"));

    // SPEC 8.10, 8.11.4 (Z3): a call through an abstract input uses the bounds of the premises with the signature the call selected
    // (CallPlan.DeclaredSignature, the Value callee's TypeToken), never a second selection: with several signatures `f()` selects
    // `() -> i32`, whose premise is confined, `f(1)` `(i32) -> i32` and `f(true)` `(bool) -> i32`, each confined only with its own
    // bound; an unbounded selected premise fails the requirement's bound. Fail-before: every row with two or three signatures was the
    // obligation's located Unsupported_Kd (E5).
    [Theory]
    [InlineData("", "f()", "")]
    [InlineData("        F is Callable<(i32) -> i32>\n            effect confined\n", "f()", "")]
    [InlineData("        F is Callable<(i32) -> i32>\n", "f()", "")]
    [InlineData("        F is Callable<(i32) -> i32>\n", "f(1)", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData("        F is Callable<(i32) -> i32>\n            effect confined\n        F is Callable<(bool) -> i32>\n            effect confined\n", "f() + f(1) + f(true)", "")]
    [InlineData("        F is Callable<(i32) -> i32>\n            effect confined\n        F is Callable<(bool) -> i32>\n", "f() + f(1) + f(true)", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    public void ACallThroughSeveralSignaturesUsesTheSelectedOnesBounds(string second, string call, string expected)
    {
        var premises = "        F is Callable<() -> i32>\n            effect confined\n" + second;
        Assert.Equal(
            Expected(expected),
            Problems("contract Work\n    func run<F>(self: ref/Self, f: ref/F) -> i32\n" + premises + "        effect confined\nstruct W\n    Self is Work\n" +
                "    public func run<F>(self: ref/Self, f: ref/F) -> i32\n" + premises + $"        return {call}\n"));
    }

    // SPEC 8.11.4, 15.6.4 (Z3): a declaration's call through its Callable input composes into its caller with the signature it selected:
    // `inner` calls `f()` without a bound, so its summary keeps the call with `() -> i32`; the witness binds F to its own G, whose premise
    // with that signature is confined (valid) or not (the requirement's bound fails). The Type bound to an input with several signatures
    // satisfies each (SPEC 8.10): another premise-bound Type here, a concrete Closure in AWorkCallUsesItsSelectedSignaturesBound's
    // clo-never row (SPEC 10.7). Fail-before: both rows were the obligation's located Unsupported_Kd.
    [Theory]
    [InlineData("            effect confined\n", "")]
    [InlineData("", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    public void ASelectedSignatureComposesIntoTheCaller(string bound, string expected)
    {
        var premises = "        G is Callable<() -> i32>\n" + bound + "        G is Callable<(i32) -> i32>\n            effect confined\n";
        Assert.Equal(
            Expected(expected),
            Problems("group H\n    public func inner<F>(f: ref/F) -> i32\n        F is Callable<() -> i32>\n        F is Callable<(i32) -> i32>\n" +
                "        return f()\ncontract Work\n    func run<G>(self: ref/Self, g: ref/G) -> i32\n" + premises + "        effect confined\nstruct W\n" +
                "    Self is Work\n    public func run<G>(self: ref/Self, g: ref/G) -> i32\n" + premises + "        return H.inner(g)\n"));
    }

    // SPEC 4.9.6, 8.11.4 (Z3): a published row's Callable input is called with its one signature (removeAll's `(ref/T) -> bool` at the
    // call's T, TyCtxt.CallsSignature), so an F with several signatures takes the bound of its premise with that signature. Fail-before:
    // both rows were the obligation's located Unsupported_Kd.
    [Theory]
    [InlineData("            effect confined\n", "")]
    [InlineData("", "IncompatibleContractImplementation_Kd Self is Prune 18446744073709551615")]
    public void APublishedRowsCallableInputUsesItsOneSignature(string bound, string expected)
    {
        var premises = "        F is Copy\n        F is Callable<(ref/i32) -> bool>\n" + bound + "        F is Callable<() -> bool>\n            effect confined\n";
        var header = "func prune<F>(self: ref/Self, items: uniq/Array<i32>, matching: F)\n";
        Assert.Equal(
            Expected(expected),
            Problems("contract Prune\n    " + header + premises + "        effect confined\nstruct P\n    Self is Prune\n    public " + header + premises +
                "        items.removeAll(matching)\n"));
    }

    // SPEC 8.10, 8.11.4 (Z3, its reviews' rows): the selected signature's bound in every form a Work witness reaches, each fail-before
    // (the obligation's located Unsupported_Kd on dev 47a26bf9e): a captured F called in a Closure (clo-two), a per-call Origin
    // (borrow-two), a projection callee T.Fn (proj-two), a case-dependent premise under a pair binder (pair-two), each with its unbounded
    // twin; a G passed on whose bound inner's own premise answers for f() while f(1) composes to G's (pass-mixed-u0: only the
    // argument's UnsatisfiedEffectBound_Kd, G lacking inner's bound on `() -> i32`); two callee signatures composed onto one premise of the caller
    // (pass-collapse3, with its unbounded twin); and a concrete Closure `(i32) -> Never`, compatible with both of inner's signatures (SPEC
    // 10.7), so a body with several signatures now has a concrete instance (clo-never, an acceptance move).
    [Theory]
    [InlineData("", "<F>(self: ref/Self, f: ref/F)", "        F is Callable<() -> i32>\n            effect confined\n        F is Callable<(i32) -> i32>\n", "        let c = func [f] () -> i32 => f()\n        return c()\n", "")]
    [InlineData("", "<F>(self: ref/Self, f: ref/F)", "        F is Callable<() -> i32>\n            effect confined\n        F is Callable<(i32) -> i32>\n", "        let c = func [f] () -> i32 => f(1)\n        return c()\n", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData("", "<F>(self: ref/Self, f: ref/F)", "        F is Callable<(ref/i32) -> i32>\n            effect confined\n        F is Callable<() -> i32>\n            effect confined\n", "        let x: i32 = 1\n        return f(x)\n", "")]
    [InlineData("", "<F>(self: ref/Self, f: ref/F)", "        F is Callable<(ref/i32) -> i32>\n        F is Callable<() -> i32>\n            effect confined\n", "        let x: i32 = 1\n        return f(x)\n", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData("contract Source\n    associate Fn\n", "<T>(self: ref/Self, f: ref/T.Fn)", "        T is Source\n        T.Fn is Callable<() -> i32>\n            effect confined\n        T.Fn is Callable<(i32) -> i32>\n", "        return f()\n", "")]
    [InlineData("contract Source\n    associate Fn\n", "<T>(self: ref/Self, f: ref/T.Fn)", "        T is Source\n        T.Fn is Callable<() -> i32>\n            effect confined\n        T.Fn is Callable<(i32) -> i32>\n", "        return f(1)\n", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData("", "<s/T, F>(self: ref/Self, x: s/T, f: ref/F)", "        s is owner or ref\n        T is Copy\n        F is Callable<(s/T) -> i32>\n            effect confined\n        F is Callable<() -> i32>\n            effect confined\n", "        return f(x)\n", "")]
    [InlineData("", "<s/T, F>(self: ref/Self, x: s/T, f: ref/F)", "        s is owner or ref\n        T is Copy\n        F is Callable<(s/T) -> i32>\n        F is Callable<() -> i32>\n            effect confined\n", "        return f(x)\n", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData(Mixed, "<G>(self: ref/Self, g: ref/G)", "        G is Callable<() -> i32>\n        G is Callable<(i32) -> i32>\n            effect confined\n", "        return H.inner(g)\n", "UnsatisfiedEffectBound_Kd g 18446744073709551615")]
    [InlineData(Collapse, "<G>(self: ref/Self, g: ref/G)", "        G is Callable<(ref/i32) -> i32>\n            effect confined\n", "        let one: i32 = 1\n        return H.inner(one, one, g)\n", "")]
    [InlineData(Collapse, "<G>(self: ref/Self, g: ref/G)", "        G is Callable<(ref/i32) -> i32>\n", "        let one: i32 = 1\n        return H.inner(one, one, g)\n", "IncompatibleContractImplementation_Kd Self is Work 18446744073709551615")]
    [InlineData(Never, "(self: ref/Self)", "", "        let c = func [] (x: i32) -> Never => $abort(\"no\")\n        return H.inner(c@ref)\n", "")]
    public void AWorkCallUsesItsSelectedSignaturesBound(string before, string head, string premises, string body, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(before + "contract Work\n    func run" + head + " -> i32\n" + premises + "        effect confined\nstruct W\n    Self is Work\n    public func run" + head +
                " -> i32\n" + premises + body));

    // SPEC 6.4.2 step 3, 8.11.1, 8.11.4 (Z3 after Z3-B1): an override's call selects among its inherited premises, judged by the union of
    // their Statements' bounds (Derived<G> : Base<G, G> makes F's and H's premises with one signature one proposition, in either written
    // order): f() selects the confined `() -> i32`; the override's f(1) or h(1) an unbounded premise, which fails the inherited slot bound.
    // Fail-before: each row was the obligation's located Unsupported_Kd on dev 47a26bf9e.
    [Theory]
    [InlineData("F", "        F is Callable<() -> i32>\n            effect confined\n        F is Callable<(i32) -> i32>\n", "f()", "f()", "")]
    [InlineData("F", "        F is Callable<() -> i32>\n            effect confined\n        F is Callable<(i32) -> i32>\n", "f()", "f(1)", "UnsatisfiedEffectBound_Kd override func run(self: objref/Self, f: ref/G) -> i32 18446744073709551615")]
    [InlineData("F, H", "        F is Callable<() -> i32>\n            effect confined\n        H is Callable<(i32) -> i32>\n            effect confined\n        H is Callable<() -> i32>\n", "0", "f() + h(1)", "")]
    [InlineData("F, H", "        H is Callable<() -> i32>\n        H is Callable<(i32) -> i32>\n        F is Callable<() -> i32>\n            effect confined\n", "0", "f() + h(1)", "UnsatisfiedEffectBound_Kd override func run(self: objref/Self, f: ref/G, h: ref/G) -> i32 18446744073709551615")]
    public void AnOverridesCallUsesItsSelectedInheritedPremisesBound(string parameters, string premises, string original, string call, string expected)
    {
        var names = parameters.Split(", ");
        var inputs = string.Join(", ", names.Select(static x => $"{char.ToLowerInvariant(x[0])}: ref/{x}"));
        var derived = string.Join(", ", names.Select(static x => $"{char.ToLowerInvariant(x[0])}: ref/G"));
        Assert.Equal(
            Expected(expected),
            Problems($"open struct Base<{parameters}>\n    public init() => ()\n    public virtual func run(self: objref/Self, {inputs}) -> i32\n" + premises +
                $"        effect confined\n        return {original}\nstruct Derived<G> : Base<{string.Join(", ", names.Select(static _ => "G"))}>\n" +
                $"    override func run(self: objref/Self, {derived}) -> i32\n        return {call}\n"));
    }

    // SPEC 7.5, 8.11.1, 8.11.4 (Z3): a struct's premises on its own parameter answer a virtual slot's call by the selected signature: f()
    // the confined `() -> i32`, f(1) the unbounded `(i32) -> i32`, which fails the slot's bound. Fail-before: the obligation's located
    // Unsupported_Kd on dev 47a26bf9e.
    [Theory]
    [InlineData("f()", "")]
    [InlineData("f(1)", "UnsatisfiedEffectBound_Kd public virtual func run(self: objref/Self, f: ref/F) -> i32 18446744073709551615")]
    public void AStructPremisesSelectedSignatureBoundsItsSlot(string call, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems("open struct Box<F>\n    F is Callable<() -> i32>\n        effect confined\n    F is Callable<(i32) -> i32>\n    public init() => ()\n" +
                $"    public virtual func run(self: objref/Self, f: ref/F) -> i32\n        effect confined\n        return {call}\n"));

    // SPEC 23.1.1, 23.1.2 (DECISIONS R4-M153, R4-M237; implementation review 1's N3): the witness destroys a Tuple nested past the
    // destruction walk's bound, Deep; beside it a chain growing through a destructor (GrowingChain) ends past Binding's storage bound,
    // Deep too: one verdict, so one depth limit record either way. Before Z25 the chain was a Limit, whose located Unsupported_Kd
    // outranked the part past the bound (before Z3 that Limit was a call through several Callable signatures); no Limit class remains
    // (E7 went with R7-P5a), and the walks' ranking stays pinned by MirTypesTest's limitDeep40.
    [Theory]
    [InlineData("", "OwnershipDepthLimit_Kd Self is Work 18446744073709551615")]
    [InlineData("        _ = G<i32>.init()\n", "OwnershipDepthLimit_Kd Self is Work 18446744073709551615")]
    public void APartPastEitherBoundIsOneDepthLimit(string chain, string expected)
    {
        var premises = "        F is Callable<() -> i32>\n            effect confined\n";
        var deep = new string('(', 40) + "0" + string.Concat(Enumerable.Range(0, 40).Select(static i => $", {i})"));
        Assert.Equal(
            Expected(expected),
            Problems(GrowingChain + "contract Work\n    func run<F>(self: ref/Self, f: ref/F) -> i32\n" + premises + "        effect confined\nstruct W\n    Self is Work\n" +
                "    public func run<F>(self: ref/Self, f: ref/F) -> i32\n" + premises + $"        _ = {deep}\n{chain}        return f()\n"));
    }

    // SPEC 23.1.1 (DECISIONS R4-M153's revision 3): a destruction walk enters a Type at the shallowest depth it meets it, so a destroyed
    // Loud, 41 levels down a Tuple and 9 levels down beside it (one Type at both depths), gives its environment effect, which fails the
    // contract's `confined`, in either order of the components, never the depth limit for the part past the bound.
    [Theory]
    [InlineData("deep first")]
    [InlineData("shallow first")]
    public void APartsTypeEnteredWithinTheBoundIsNoDeepInEitherOrder(string order)
    {
        var (deep, shallow) = (Nested(40), Nested(8));
        var premises = "        F is Callable<() -> i32>\n            effect confined\n";
        Assert.Equal(
            Expected("IncompatibleContractImplementation_Kd Self is Work 18446744073709551615"),
            Problems(Loud + "contract Work\n    func run<F>(self: ref/Self, f: ref/F) -> i32\n" + premises + "        effect confined\nstruct W\n" +
                "    Self is Work\n    public func run<F>(self: ref/Self, f: ref/F) -> i32\n" + premises +
                $"        _ = ({(order == "deep first" ? $"{deep}, {shallow}" : $"{shallow}, {deep}")})\n        return f()\n"));

        static string Nested(int levels) => new string('(', levels) + "Loud.init()" + string.Concat(Enumerable.Range(0, levels).Select(static i => $", {i})"));
    }

    [Theory]
    [InlineData("ref", "")]
    [InlineData("owner", "UnsatisfiedEffectBound_Kd f@move 18446744073709551615")]
    public void AnOwnerCallDestroysTheRemainingEnvironment(string receiver, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Loud + $"func apply<F>(f: {(receiver == "ref" ? "ref/F" : "F")}) -> i32\n    F is Callable<{receiver}, () -> i32>\n        effect confined\n" +
                $"    return {(receiver == "ref" ? "f()" : "f@move()")}\nfunc entry() -> i32\n    let loud = Loud.init()\n" +
                $"    let f = func [loud@move] () -> i32 => loud.n\n    return apply(f@{(receiver == "ref" ? "ref" : "move")})\n"));

    // virtual-dispatch 6: every original and override owes its slot's bound; destruction counts (Binding's own check does not see it).
    [Theory]
    [InlineData("Loud.init()", "UnsatisfiedEffectBound_Kd override func read(self: objref/Self) -> i32 18446744073709551615")]
    [InlineData("7", "")]
    public void AnOverrideOwesItsSlotsBound(string value, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Loud + "group H\n    public func discard<T>(item: T) => ()\nopen struct Base\n    public virtual func read(self: objref/Self) -> i32\n" +
                $"        effect confined\n        return 1\nstruct Derived : Base\n    override func read(self: objref/Self) -> i32\n        H.discard({value})\n        return 1\n"));

    // SPEC 6.4.3 (the owner's O-370): an override whose declaring Type refutes its slot's condition is a declaration error, and a rejected
    // definition publishes no body (DECISIONS R4-M18), so its effect against the slot's bound is a dependent of the rejection: no MIR record.
    [Fact]
    public void ARejectedOverridesBodyHasNoMirRecord()
        => Assert.Equal(
            Expected(string.Empty),
            Problems(Loud + "group H\n    public func discard<T>(item: T) => ()\nopen struct Base<T>\n    public init() => ()\n" +
                "    public virtual func read(self: objref/Self) -> i32\n        T is Copy\n        effect confined\n        return 1\n" +
                "struct Derived : Base<string>\n    public init() => ()\n    override func read(self: objref/Self) -> i32\n        H.discard(Loud.init())\n        return 2\n"));

    // virtual-dispatch 6: an override is judged under its premises, the slot's inherited ones included (`T is Copy` makes dropping the item
    // nothing; Owned does not).
    [Theory]
    [InlineData("Copy", "")]
    [InlineData("Owned", "UnsatisfiedEffectBound_Kd public virtual func keep(self: objref/Self, item: T) 18446744073709551615|UnsatisfiedEffectBound_Kd override func keep(self: objref/Self, item: U) 18446744073709551615")]
    public void AnOverrideIsJudgedUnderItsInheritedPremises(string premise, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems("open struct Base<T>\n    public init() => ()\n    public virtual func keep(self: objref/Self, item: T)\n" +
                $"        T is {premise}\n        effect confined\n        ()\nstruct Derived<U> : Base<U>\n    override func keep(self: objref/Self, item: U)\n        ()\n"));

    // virtual-dispatch 6, SPEC 8.11.4: a virtual witness and a virtual function item dispatch, so their slot's bound decides, never the
    // original's body. Getter's requirement forms `objref/Self`, so Getter has the parent ObjectPayload (SPEC 8.7.3) and Binding
    // completes: the rows judge the effect alone.
    [Theory]
    [InlineData(
        "",
        "    Self is Getter\n",
        "IncompatibleContractImplementation_Kd Self is Getter 18446744073709551615|IncompatibleContractImplementation_Kd Self is Reader 18446744073709551615")]
    [InlineData("        effect confined\n", "    Self is Getter\n", "")]
    [InlineData("", "", "IncompatibleContractImplementation_Kd Self is Reader 18446744073709551615")]
    [InlineData("        effect confined\n", "", "")]
    public void DispatchedCalleesUseTheirSlotsBound(string bound, string witness, string expected)
    {
        var c = MirBuildTest.Compile("contract Getter: ObjectPayload\n    func get(self: objref/Self) -> i32\n        effect confined\ncontract Reader\n" +
            $"    func read(self: ref/Self, value: objref/Base) -> i32\n        effect confined\nopen struct Base\n{witness}    public virtual func get(self: objref/Self) -> i32\n" +
            $"{bound}        return 1\nstruct Probe\n    Self is Reader\n    public func read(self: ref/Self, value: objref/Base) -> i32\n        let operation = Base.get\n" +
            "        return operation(value)\npublic func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => x.Code)));
        Assert.Equal(Expected(expected), Problems(c, c.BuildMir()));
    }

    // R4-M10: an effect only an Opaque site causes is a dependent of the error that made it; an independent environment effect is not.
    [Theory]
    [InlineData("        _ = missing\n", "")]
    [InlineData("        _ = missing\n        Console.writeLine(\"x\")\n", Failed)]
    public void AnOpaqueSiteCausesNoProblem(string body, string expected)
        => Assert.Equal(Expected(expected), Problems(Sink + Loud + Witness + body + "        return .Ok(())\n"));

    // SPEC 4.9.6, 12.4.3 (R4-M28): a published operation adds its row through the call's substitution, never its private body: K equality
    // for a Dictionary lookup, update or literal key check, which runs i32's built-in witness and Noisy's printing one (fail-before: the
    // first and third, through the private Storage helper's requirement call under its own premises).
    [Theory]
    [InlineData(
        "        var seen: Dictionary<i32, i32> = [:]\n        seen.reserve(1)\n        _ = seen.tryInsert(value, value)\n        _ = seen.insertOrReplace(value, 2)\n" +
        "        _ = seen.tryGet(value)\n        _ = seen.remove(value)\n        seen.shrinkToFit()\n        seen[value] = 3\n        _ = seen[value]\n",
        "")]
    [InlineData("        let seen: Dictionary<Noisy, i32> = [:]\n        _ = seen[Noisy.init()]\n", Failed)]
    [InlineData("        let seen: Dictionary<i32, i32> = [1: 2, 3: 4]\n", "")]
    [InlineData("        let seen: Dictionary<Noisy, i32> = [Noisy.init(): 2, Noisy.init(): 4]\n", Failed)]
    public void PublishedOperationsAddTheirRows(string body, string expected)
        => Assert.Equal(Expected(expected), Problems(Sink + Loud + Noisy + Witness + body + "        return .Ok(())\n"));

    // SPEC 4.9.6: a row's destruction is of the Type below its parameter: Dictionary clear destroys the values, insertOrReplace the
    // unused key, also through a function item, Array clear the elements (fail-before: the first,
    // through insertOrReplace's private body).
    [Theory]
    [InlineData("Dictionary<i32, i32> = [:]", "        self.table.clear()\n        _ = self.table.insertOrReplace(1, 2)\n", "")]
    [InlineData("Dictionary<i32, Loud> = [:]", "        self.table.clear()\n", Failed)]
    [InlineData("Dictionary<LoudKey, i32> = [:]", "        _ = self.table.insertOrReplace(LoudKey.init(), 1)\n", Failed)]
    [InlineData("Dictionary<i32, i32> = [:]", "        let clear = Dictionary<i32, i32>.clear\n        clear(self.table@uniq)\n", "")]
    [InlineData("Dictionary<i32, Loud> = [:]", "        let clear = Dictionary<i32, Loud>.clear\n        clear(self.table@uniq)\n", Failed)]
    [InlineData("Array<i32> = []", "        self.table.clear()\n", "")]
    [InlineData("Array<Loud> = []", "        self.table.clear()\n", Failed)]
    public void ARowDestroysBelowItsParameter(string table, string body, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + "struct LoudKey\n    Self is Equatable\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n" +
                "    drop => Console.writeLine(\"drop\")\n" + WithField($"table: {table}") + body + "        return .Ok(())\n"));

    // SPEC 4.9.6, 8.11.3 (R4-M28): a row's requirement on an abstract Type composes like its destruction, resolved where the Type closes;
    // a requirement call written in a generic body keeps the bounds of that body's premises (X2), whatever its caller's Type (fail-before:
    // the first, through the private Storage helper's requirement call).
    [Theory]
    [InlineData("i32", "value", "Equatable", "_ = table.remove(key)", "")]
    [InlineData("Noisy", "Noisy.init()", "Equatable", "_ = table.remove(key)", Failed)]
    [InlineData("i32", "value", "Equatable", "_ = key == key", Failed)]
    [InlineData("Key", "Key.init()", "Fixed", "_ = key == key", "")]
    public void ARowsRequirementComposesAtTheCaller(string key, string argument, string premise, string statement, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + Noisy + Fixed + $"group H\n    public func put<K>(table: uniq/Dictionary<K, i32>, key: ref/K)\n        K is {premise}\n" +
                $"        {statement}\n" + WithField($"table: Dictionary<{key}, i32> = [:]") + $"        H.put(self.table@uniq, {argument})\n        return .Ok(())\n"));

    // SPEC 4.9.6, 8.11.3: at the top, a row's requirement on an abstract Type is judged by the premises (fail-before: the first).
    [Theory]
    [InlineData("Fixed", "")]
    [InlineData("Equatable", Failed)]
    public void ARowsRequirementIsJudgedByThePremisesAtTheTop(string premise, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Fixed + $"struct G<K>\n    K is {premise}\n    Self is Sink\n    var table: Dictionary<K, i32> = [:]\n    var key: K\n" +
                "    public init(key: K) => self.key = key@move\n    public func put(self: uniq/Self, value: i32) -> Result<(), BufferFull>\n" +
                "        _ = self.table.tryGet(self.key)\n        return .Ok(())\n"));

    // SPEC 8.11.2 (R8-G1 rows D1, D2): a confined slot's call reaches a body-less intrinsic's class through a library body. Console
    // output is an environment effect, so a slot whose body calls the view overload of Console.writeLine, whose body calls
    // Console.writeStdout, fails its bound: one record at the slot (D1); its twin without the call reports none. Raw.allocate and
    // Raw.release act on their inputs and the allocator, which confined permits (D2).
    [Theory]
    [InlineData("        let text = \"x\"\n        Console.writeLine(Text.utf8(text@ref))\n", "UnsatisfiedEffectBound_Kd public virtual func read(self: objref/Self) -> i32 18446744073709551615")]
    [InlineData("        let x = 1\n", "")]
    [InlineData("        let p = Kimi.Raw.allocate<i32>(count: 1)\n        unsafe\n            Kimi.Raw.release(storage: p)\n", "")]
    public void AConfinedSlotOwesTheClassOfTheIntrinsicItReaches(string body, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems("open struct Base\n    public virtual func read(self: objref/Self) -> i32\n        effect confined\n" + body + "        return 1\n"));

    // SPEC 8.11.2, 22.1's Test row (R8-G1 row D3): Test.tempDirectory, the case's temporary directory from the environment, is an
    // environment effect, so a confined slot of a test-only source in a test build that calls it fails its bound: one record at the slot;
    // its twin without the call reports none. A direct call takes the intrinsic's class from its descriptor; a call through its function
    // item takes it from Binding's category of the function (MirEffects.Class): the same record, and none through Raw.allocate's item,
    // whose Storage is created in the call (SPEC 8.11.2's table; Raw.release on it is a raw access, Allocation is permitted).
    [Theory]
    [InlineData("        let path = Test.tempDirectory()\n", "UnsatisfiedEffectBound_Kd public virtual func read(self: objref/Self) -> i32 18446744073709551615")]
    [InlineData("        let path = \"x\"\n", "")]
    [InlineData("        let f = Test.tempDirectory\n        let path = f()\n", "UnsatisfiedEffectBound_Kd public virtual func read(self: objref/Self) -> i32 18446744073709551615")]
    [InlineData("        let f = Kimi.Raw.allocate<i32>\n        let p = f(1)\n        unsafe\n            Kimi.Raw.release(storage: p)\n", "")]
    public void AConfinedTestSlotOwesTheTemporaryDirectorysClass(string body, string expected)
    {
        var c = Compilation.CreateForTest();
        c.IsTestBuild = true;
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument(
            "Tests.kimi",
            "open struct Base\n    public virtual func read(self: objref/Self) -> i32\n        effect confined\n" + body + "        return 1\n#Test\nfunc sample() => ()\n",
            isTestOnly: true));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Binding.CheckTestStartup().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(Expected(expected), Problems(c, c.BuildMir()));
    }

    // SPEC 8.11.2, 22.9.1 (R8-W1b-3, C-188; R8-W2 b2-1): A4 classes a Storage.erasedReserve call, ErasedReserve's producer (MirDescriptors:
    // no effect of its own), as an intrinsic (TyCtxt.Bodyless) by that row, Inputs, as Storage.reserveDispatch's, the call of Text.writer's
    // body that erases the Writer's reserve: the reserve it runs is checked against its confined bound where Text.writer erases it. S2a's
    // built-in bodies are its first callers (AConfinedLeafWriteReportsNothing).
    [Fact]
    public void AnErasedReserveCallIsClassedByItsIntrinsicRow()
    {
        var library = Compilation.CreateForTest().Library;
        var reserve = LibrarySource.Symbol(library, "Storage.erasedReserve");
        var dispatch = LibrarySource.Symbol(library, "Storage.reserveDispatch");
        Assert.Equal((BodylessKind.Intrinsic, IntrinsicId.ErasedReserve), (TyCtxt.Bodyless(reserve), reserve.Definition.Id));
        Assert.Equal((BodylessKind.Intrinsic, IntrinsicId.ReserveDispatch), (TyCtxt.Bodyless(dispatch), dispatch.Definition.Id));
        Assert.Equal(MirDescriptors.Of(IntrinsicId.ReserveDispatch).Effects, MirDescriptors.Of(IntrinsicId.ErasedReserve).Effects);
        Assert.Equal((MirEffect.None, (sbyte)0), (MirDescriptors.Of(IntrinsicId.ReserveDispatch).Effects, MirDescriptors.Of(IntrinsicId.ReserveDispatch).Arity));
        Assert.Equal((MirEffect.None, (sbyte)2), (MirDescriptors.Of(IntrinsicId.ErasedReserve).Effects, MirDescriptors.Of(IntrinsicId.ErasedReserve).Arity));
    }

    // SPEC 8.11.2, 22.10.2 (R8-S2c, C-244): A4 classes a Storage.formatFloat call, FormatFloat's producer, as an intrinsic by its row, Inputs; its
    // descriptor states no effect of its own over its three operands (the bits, the width flag and the destination), and its signature's
    // `uniq` destination states the one write (fail-before: the descriptor's arity was -1, the kind did not exist).
    [Fact]
    public void AFormatFloatCallIsClassedByItsStorageFamily()
    {
        var library = Compilation.CreateForTest().Library;
        var descriptor = MirDescriptors.Of(IntrinsicId.FormatFloat);
        Assert.Equal(
            (BodylessKind.Intrinsic, IntrinsicId.FormatFloat, (MirEffect.None, (sbyte)3)),
            (TyCtxt.Bodyless(LibrarySource.Symbol(library, "Storage.formatFloat")), LibrarySource.Symbol(library, "Storage.formatFloat").Definition.Id, (descriptor.Effects, descriptor.Arity)));
    }

    // SPEC 8.11.2, 22.10.2 (R8-S2b2, C-258): A4 classes a Storage.formatInteger128 call, FormatInteger128's producer, as an intrinsic by its
    // row, Inputs; its descriptor states no effect of its own over its two operands (the value and the destination: the routine neither
    // allocates nor Aborts), and its signature's `uniq` destination states the one write (fail-before: the kind did not exist, the
    // descriptor's arity was -1).
    [Fact]
    public void AFormatInteger128CallIsClassedByItsStorageFamily()
    {
        var library = Compilation.CreateForTest().Library;
        var descriptor = MirDescriptors.Of(IntrinsicId.FormatInteger128);
        Assert.Equal(
            (BodylessKind.Intrinsic, IntrinsicId.FormatInteger128, (MirEffect.None, (sbyte)2)),
            (TyCtxt.Bodyless(LibrarySource.Symbol(library, "Storage.formatInteger128")), LibrarySource.Symbol(library, "Storage.formatInteger128").Definition.Id, (descriptor.Effects, descriptor.Arity)));
    }

    // SPEC 8.11.2, 22.9.1 (R8-S2a, C-188; R8-S2b1, C-254): a confined caller's write(true) runs BoolFormat's body and its write of an i64
    // the IntegerFormat body at i64, whose comparison and conversions on its I are built-in operators, no calls; each leaf write reaches
    // Storage.erasedReserve; the erased reserve is checked against BufferWriter.reserve's own confined bound (SPEC 22.9.1), and
    // Allocation and Abort are permitted under confined (SPEC 8.11.2), so the caller reports nothing over either buffer; an i128's and a
    // u128's write runs IntegerFormat's specialization, whose Storage.formatInteger128 call is classed Inputs (R8-S2b2) (pins: the i64
    // rows pass through builtinFormat before R8-S2b1, the 128-bit rows before R8-S2b2).
    [Theory]
    // A growing writer, Text.heap(0): allocation permitted (SPEC 8.11.2), nothing reported.
    [InlineData("        var buffer = Text.heap(0)\n", "true")]
    // A fixed buffer of 3 bytes, which the reserve of 4 (6) fails with BufferFull (SPEC 22.9.4): nothing reported.
    [InlineData("        var bytes = [3 of 0@u8]\n        var buffer = Text.fixed(bytes@uniq)\n", "true")]
    [InlineData("        var buffer = Text.heap(0)\n", "-12345@i64")]
    [InlineData("        var bytes = [3 of 0@u8]\n        var buffer = Text.fixed(bytes@uniq)\n", "-12345@i64")]
    [InlineData("        var buffer = Text.heap(0)\n", "-170141183460469231731687303715884105728@i128")]
    [InlineData("        var bytes = [3 of 0@u8]\n        var buffer = Text.fixed(bytes@uniq)\n", "-170141183460469231731687303715884105728@i128")]
    [InlineData("        var buffer = Text.heap(0)\n", "340282366920938463463374607431768211455@u128")]
    [InlineData("        var bytes = [3 of 0@u8]\n        var buffer = Text.fixed(bytes@uniq)\n", "340282366920938463463374607431768211455@u128")]
    public void AConfinedLeafWriteReportsNothing(string buffer, string value)
        => Assert.Empty(Problems(Sink + Loud + Witness + buffer + $"        var writer = Text.writer(buffer@uniq)\n        _ = writer.write({value})\n        return .Ok(())\n"));

    // SPEC 8.11.2, 8.11.3, 22.9.1 (R8-W2 b2-1; the Middle's C-330 note N2, its twin ef2): a user Writer's reserve, confined by
    // BufferWriter.reserve's bound, that makes a local adapter over a local user Writer and writes through it runs Text.writer's generic
    // body, whose Storage.reserveDispatch call is classed by its intrinsic row, Inputs (AnErasedReserveCallIsClassedByItsIntrinsicRow), and
    // the write's erased reserve is checked against Inner's own confined bound, so Outer reports nothing (the rows above reach only the
    // two specializations). The counterpart, Inner's reserve writing to the console, is Inner's record at its clause and the only one:
    // Outer's erased call still meets the bound it is checked against. Rows labelled from SPEC before running.
    [Theory]
    [InlineData("", "")]
    [InlineData("        Console.writeLine(\"reserve\")\n", "IncompatibleContractImplementation_Kd Self is BufferWriter 18446744073709551615")]
    public void AConfinedReservesAdapterOverAUserWriterReportsNothingOfItsOwn(string noise, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(
                "struct Inner\n    Self is BufferWriter\n    public var count: i32 = 0\n    public init() => ()\n" +
                "    public func reserve(self: uniq/Self, minimum: isize) -> Result<WriteWindow, BufferFull>\n        self.count += 1\n" + noise +
                "        return .Err(BufferFull.init())\nstruct Outer\n    Self is BufferWriter\n    public var calls: i32 = 0\n    public init() => ()\n" +
                "    public func reserve(self: uniq/Self, minimum: isize) -> Result<WriteWindow, BufferFull>\n        var inner = Inner.init()\n" +
                "        var writer = Text.writer(inner@uniq)\n        _ = (writer@uniq).write(1)\n        self.calls += inner.count\n" +
                "        return .Err(BufferFull.init())\nfunc run() -> i32\n    var outer = Outer.init()\n    var writer = Text.writer(outer@uniq)\n" +
                "    _ = (writer@uniq).write(5)\n    return outer.calls\n"));

    // SPEC 4.9.6, 8.11.3: a formatting function's row runs the value's Utf8Format witness: the witness table's bodies for the integers
    // (R8-S2b1: the IntegerFormat body's comparison and conversions on its I are built-in operators, no calls, so its summary is the same
    // at every instance; R8-S2b2: the summary also holds the i128 and u128 specializations, SPEC 15.6.4, whose Storage.formatInteger128
    // call is classed Inputs; pins, which pass through builtinFormat before them), for bool, char and Unit (R8-S2a), for f32 and f64
    // (R8-S2c: their Storage.formatFloat call has no effect, and the leaf's Allocation and Abort are permitted under confined, SPEC 8.11.2,
    // so no record) and for string, the view and Wrapping<i32> (R8-S2d1; the view of a local string, since a
    // temporary's ends with its statement, SPEC 3.6), Shown's printing one, also in an interpolation (fail-before: the earlier rows, a
    // limit; R8-S2d1's and R8-S2b1's rows pass before too, through builtinFormat).
    [Theory]
    [InlineData("        _ = Text.toString(42)\n        _ = \"\\(value)\"\n", "")]
    [InlineData("        _ = Text.toString(7@u8)\n", "")]
    [InlineData("        let small = 9@u8\n        _ = \"\\(small)\"\n", "")]
    [InlineData("        _ = Text.toString(-5@i64)\n", "")]
    [InlineData("        let long = value@i64\n        _ = \"\\(long)\"\n", "")]
    [InlineData("        _ = Text.toString(-3@isize)\n", "")]
    [InlineData("        let index = value@isize\n        _ = \"\\(index)\"\n", "")]
    [InlineData("        _ = Text.toString(9@usize)\n", "")]
    [InlineData("        let size = 9@usize\n        _ = \"\\(size)\"\n", "")]
    [InlineData("        _ = Text.toString(-7@i128)\n        let huge = value@i128\n        _ = \"\\(huge)\"\n", "")]
    [InlineData("        _ = Text.toString(7@u128)\n        let wide = value@u128\n        _ = \"\\(wide)\"\n", "")]
    [InlineData("        _ = Text.toString(true)\n        let flag = value == 1\n        _ = \"\\(flag)\"\n", "")]
    [InlineData("        _ = Text.toString('x')\n        let letter = 'é'\n        _ = \"\\(letter)\"\n", "")]
    [InlineData("        _ = Text.toString(())\n        let unit = ()\n        _ = \"\\(unit)\"\n", "")]
    [InlineData("        _ = Text.toString(1.5@f32)\n        let narrow = value@f32\n        _ = \"\\(narrow)\"\n", "")]
    [InlineData("        _ = Text.toString(1.5)\n        let wide = value@f64\n        _ = \"\\(wide)\"\n", "")]
    [InlineData("        _ = Text.toString(\"abc\")\n        let text = \"x\"\n        _ = \"\\(text)\"\n", "")]
    [InlineData("        _ = Text.toString(Text.utf8(\"abc\"))\n        let text = \"x\"\n        let view = Text.utf8(text)\n        _ = \"\\(view)\"\n", "")]
    [InlineData("        _ = Text.toString((7@u8)@Wrapping<u8>)\n        let wrapped = value@Wrapping<i32>\n        _ = \"\\(wrapped)\"\n", "")]
    [InlineData("        _ = Text.toString(Shown.init())\n", Failed)]
    [InlineData("        let shown = Shown.init()\n        _ = \"\\(shown)\"\n", Failed)]
    public void FormattingRunsTheValuesWitness(string body, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + "struct Shown\n    Self is Utf8Format\n    public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull>\n" +
                "        Console.writeLine(\"format\")\n        return .Ok(())\n" + Witness + body + "        return .Ok(())\n"));

    // SPEC 8.11.3, 8.7.5, 4.6.1, 3.1.1 (PLAN G771): Position bounds format with confined and a proven PrimitiveInteger supplies Position
    // (SPEC 8.7.4), so a generic's confined put may format its abstract T: through a formatting function's row or called directly, and
    // as an abstract Wrapping<T>, whose WrappingFormat body runs T's format under the bounds guaranteed for T; without formatting, or at
    // a concrete Wrapping<u8>, nothing either. A printing formatter beside it still reports (SPEC 8.11.2). The rows through write, an
    // interpolation and toString compose format at the caller by SPEC 22.10.1's published effects; the direct call on T resolves through
    // member lookup's Position clause (PLAN G776).
    [Theory]
    [InlineData("        let w: Wrapping<T> = 7\n        return writer.write(w)\n", "")]
    [InlineData("        let w: Wrapping<T> = 7\n        _ = \"\\(w)\"\n        return .Ok(())\n", "")]
    [InlineData("        let w: Wrapping<T> = 7\n        _ = Text.toString(w)\n        return .Ok(())\n", "")]
    [InlineData("        let v: T = 7\n        return writer.write(v)\n", "")]
    [InlineData("        let v: T = 7\n        _ = \"\\(v)\"\n        return .Ok(())\n", "")]
    [InlineData("        let v: T = 7\n        _ = Text.toString(v)\n        return .Ok(())\n", "")]
    [InlineData("        let v: T = 7\n        return v.format(writer@uniq)\n", "")]
    [InlineData("        let v: T = 7\n        let x = v + v\n        return .Ok(())\n", "")]
    [InlineData("        let w: Wrapping<u8> = 7\n        _ = Text.toString(w)\n        _ = \"\\(w)\"\n        return writer.write(w)\n", "")]
    [InlineData("        let w: Wrapping<T> = 7\n        _ = writer.write(w)\n        return writer.write(Loudly.init())\n", Failed)]
    public void AnAbstractWrappingIntegerFormatsAsItsArgument(string body, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + "struct Loudly\n    Self is Utf8Format\n    public init() => ()\n" +
                "    public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull>\n        Console.writeLine(\"format\")\n" +
                "        return .Ok(())\nstruct G<T>\n    T is PrimitiveInteger\n    Self is Sink\n" + Put + Writer + body));

    // SPEC 8.11.3, 8.11.1, 4.6.1, 4.6.3 (PLAN G771): a requirement call of format on an abstract P takes the bound of the Contract its
    // premise proves: confined under Position or PositionRange, and none under Utf8Format, which declares no bound (any formatter may
    // bind P); each called directly and through a formatting function's row (write, an interpolation, toString), which composes format
    // at the caller by SPEC 22.10.1's published effects. The bound covers format alone: a call of Plain's put, which bounds nothing,
    // beside a bounded format keeps its unknown environment effect.
    [Theory]
    [InlineData("Position", "        return writer.write(self.p)\n", "")]
    [InlineData("Position", "        _ = \"\\(self.p)\"\n        return .Ok(())\n", "")]
    [InlineData("Position", "        _ = Text.toString(self.p)\n        return .Ok(())\n", "")]
    [InlineData("Position", "        return self.p.format(writer@uniq)\n", "")]
    [InlineData("PositionRange", "        return writer.write(self.p)\n", "")]
    [InlineData("PositionRange", "        return self.p.format(writer@uniq)\n", "")]
    [InlineData("Utf8Format", "        return writer.write(self.p)\n", Failed)]
    [InlineData("Utf8Format", "        _ = \"\\(self.p)\"\n        return .Ok(())\n", Failed)]
    [InlineData("Utf8Format", "        _ = Text.toString(self.p)\n        return .Ok(())\n", Failed)]
    [InlineData("Utf8Format", "        return self.p.format(writer@uniq)\n", Failed)]
    [InlineData("Position", "        _ = self.p.format(writer@uniq)\n        return self.inner.put(value)\n", Failed)]
    public void AnAbstractPositionFormatsUnderItsContractsBound(string premise, string body, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + "contract Plain\n    func put(self: uniq/Self, value: i32) -> Result<(), BufferFull>\n" +
                $"struct H<P, U>\n    P is {premise}\n    U is Plain\n    Self is Sink\n    var p: P\n    var inner: U\n" + Put + Writer + body));

    // SPEC 15.6.4, 8.11.3 (PLAN G771): a generic function's summary is computed once under its own premises, so its call at u8 from a
    // confined put is valid where the premise bounds format (PrimitiveInteger, through Position; the member call on T resolves through
    // member lookup's Position clause, PLAN G776) and a conflict where it is Utf8Format.
    [Theory]
    [InlineData("PrimitiveInteger", "")]
    [InlineData("Utf8Format", Failed)]
    public void AGenericFormatterIsJudgedUnderItsOwnPremise(string premise, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + "group Show\n    public func show<T>(value: ref/T, writer: uniq/Utf8Writer) -> Result<(), BufferFull>\n" +
                $"        T is {premise}\n        return value.format(writer)\n" + Witness + Writer +
                "        let n = 7@u8\n        return Show.show(n@ref, writer@uniq)\n"));

    // SPEC 15.6, 8.11.3 (PLAN G771): the bound makes the format call confined, not its borrow valid: borrowing the writer `uniq` while a
    // shared Loan of it lives stays a Loan conflict at the call, the program's only problem (the member call on T resolves through
    // member lookup's Position clause, PLAN G776).
    [Fact]
    public void AConfinedFormatCallKeepsItsLoanConflict()
    {
        var c = MinimalEmissionTest.Analyze(
            Sink + "group Look\n    public func at(writer: ref/Utf8Writer) => ()\nstruct G<T>\n    T is PrimitiveInteger\n    Self is Sink\n" + Put + Writer +
            "        let v: T = 7\n        let held = writer@ref\n        let result = v.format(writer@uniq)\n        Look.at(held)\n        return result\n" +
            "public func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Empty(c.Binding.Issues);
        Assert.Equal("CallActivationConflict_Kd v.format(writer@uniq)", MinimalEmissionTest.Problems(c));
    }

    // SPEC 8.11.3 (R8-S2d1, C-252): a generic with no effect bound that formats an abstract Wrapping<T> keeps no record.
    [Fact]
    public void AnUnboundedGenericFormatsAnAbstractWrappingInteger()
        => Assert.Empty(Problems(
            "func plain<T>(writer: uniq/Utf8Writer) -> Result<(), BufferFull>\n    T is PrimitiveInteger\n    let w: Wrapping<T> = 7\n" +
            "    _ = Text.toString(w)\n    _ = \"\\(w)\"\n    return writer.write(w)\n"));

    // SPEC 8.11.3, 13.4: a tuple operator runs its leaves' witnesses (its expansion, DECISIONS R5-M75): built-in for i32, Compared's
    // environment read, also nested; an abstract leaf runs its requirement under the caller's premises: Fixed's confined
    // equals, and Equatable's, which bounds no effect (fail-before: the first three, a limit; the fourth was a limit until R5-M75).
    [Theory]
    [InlineData("        _ = (value, 1) == (value, 2)\n        _ = value == 2\n", "")]
    [InlineData("        let first = Compared.init()\n        _ = (first@ref, 1) == (first@ref, 2)\n", Failed)]
    [InlineData("        let first = Compared.init()\n        _ = ((first@ref, 1), 3) == ((first@ref, 2), 3)\n", Failed)]
    [InlineData("        let key = Key.init()\n        _ = H.same(key, key)\n", "")]
    [InlineData("        let key = Key.init()\n        _ = H.loose(key, key)\n", Failed)]
    // G308 E1: a DAG Type of depth 4, whose 16 leaves share one witness: Compared's environment read fails, Key's pure equals does not.
    [InlineData("        let first = Compared.init()\n        let t1 = (first@ref, first@ref)\n" + Dag4, Failed)]
    [InlineData("        let first = Key.init()\n        let t1 = (first@ref, first@ref)\n" + Dag4, "")]
    [InlineData("        let first = Ranked.init()\n        let t1 = (first@ref, first@ref)\n" + Dag4Less, Failed)]
    [InlineData("        let first = Level.init()\n        let t1 = (first@ref, first@ref)\n" + Dag4Less, "")]
    // G308 E2: a generic body comparing a DAG Self over its leaf T, Fixed's confined equals and Equatable's, which bounds no effect.
    [InlineData("        let key = Key.init()\n        _ = H.deep(key, key)\n", "")]
    [InlineData("        let key = Key.init()\n        _ = H.deepLoose(key, key)\n", Failed)]
    public void ACompositeComparisonRunsItsPartsWitnesses(string body, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + Fixed + Ordered + "group State\n    public var value: i32 = 0\nstruct Compared\n    Self is Equatable\n" +
                "    public func equals(self: ref/Self, other: ref/Self) -> bool\n        _ = State.value\n        return true\n" +
                "group H\n    public func same<T>(a: ref/T, b: ref/T) -> bool\n        T is Fixed\n        return (a, 1) == (b, 1)\n" +
                "    public func loose<T>(a: ref/T, b: ref/T) -> bool\n        T is Equatable\n        return (a, 1) == (b, 1)\n" +
                DeepSame.Replace("Fixed", "Equatable", StringComparison.Ordinal).Replace("deep", "deepLoose", StringComparison.Ordinal) + DeepSame +
                Witness + body + "        return .Ok(())\n"));

    // SPEC 8.11.3, 8.15, 13.4.1 (PLAN G4316): a part at `s/Key` runs Key's equals in both cases of the one body, `owner` and `ref`: one that writes a
    // static breaks the bound in each, one that touches nothing in none. Fail-before without the case: the quiet one unknown, an abstract part.
    [Theory]
    [InlineData("State.value += 1\n        return true\n", MirEffects.Static, Unbounded)]
    [InlineData("return true\n", 0, "")]
    public void AComparisonBelowAPairLayerRunsItsWitnessInEachCase(string equals, byte expected, string problems)
    {
        const string Head = "check<s/T>(self: ref/Self, k: s/T, a: ref/(s/Key, i32), b: ref/(s/Key, i32)) -> bool\n        s is owner or ref\n        T is Copy\n";
        var c = MirBuildTest.Compile("group State\n    public var value: i32 = 0\nstruct Key\n    Self is Equatable\n    public func equals(self: ref/Self, other: ref/Self) -> bool\n        " +
            equals + "contract Check\n    func " + Head + "        effect confined\nstruct C\n    Self is Check\n    public func " + Head + "        return a == b\npublic func main() => ()\n");
        Assert.Equal(Expected(problems), Problems(c, c.BuildMir()));
        var (effects, _, program) = Analyzed(c);
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "check");
        Assert.Equal(2, MirCases.Count(body));
        for (var view = 0; view < 2; view++)
        {
            Assert.DoesNotContain(effects.Items(body, view, out var classes).ToArray(), static x => x.Kind == MirEffects.Requires); // No abstract part is asked.
            Assert.Equal(expected, classes & (MirEffects.Static | MirEffects.Unknown));
        }
    }

    // SPEC 8.11.3, 8.2.3, 8.15 (PLAN G4316): a requirement is asked at its Self as the body states it: the bound that a premise states at `U` before the
    // pair layer `U` is, by the operator in a Tuple, at `U` itself and in a struct's part, by name and through a requirement as a value, and below a layer
    // that forwards the one at its target. `U is Equatable` states none, so a layer that may be a handle has no known callee. Fail-before: with `ref`, asked
    // of the target alone, in a struct at `Box<ref/T>` and by name at `U` alone; with `rc`, a case `rc/Key` without a witness (an internal error).
    [Theory]
    [InlineData("ref", "Fixed", "ref/(U, i32)", "return a == b", "")]
    [InlineData("rc", "Fixed", "ref/(U, i32)", "return a == b", "")]
    [InlineData("rc", "Equatable", "ref/(U, i32)", "return a == b", Unbounded)]
    [InlineData("rc", "Fixed", "ref/U", "return a == b", "")]
    [InlineData("rc", "Equatable", "ref/U", "return a == b", Unbounded)]
    [InlineData("rc", "Fixed", "ref/U", "let ask = U.equals\n        return ask(a, b)", "")]
    [InlineData("rc", "Equatable", "ref/U", "let ask = U.equals\n        return ask(a, b)", Unbounded)]
    [InlineData("ref", "Fixed", "ref/Box<U>", "return a == b", "")]
    [InlineData("rc", "Fixed", "ref/(Box<U>, i32)", "return a == b", "")]
    [InlineData("ref", "Equatable\n        T is Fixed", "ref/U", "return U.equals(a, b)", "")]
    [InlineData("ref", "Equatable", "ref/U", "return U.equals(a, b)", Unbounded)]
    public void APremisesBoundIsAskedBeforeThePairLayerItStandsOn(string semantics, string contract, string operand, string body, string problems)
    {
        var (key, whole) = semantics == "ref" ? ("s{origin o}/T", "s{o}/T") : ("s/T", "s/Key");
        var head = $"check<U, s/T>(self: ref/Self, k: ref/({key}), a: {operand}, b: {operand}) -> bool\n        s is owner or {semantics}\n" +
            $"        U is {whole}\n        U is {contract}\n";
        Assert.Equal(
            Expected(problems),
            Problems("contract Fixed: Equatable\n    effect Equatable.equals confined\nstruct Key\n    Self is Fixed\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n" +
                "struct Box<T>\n    Self is Equatable when T is Fixed\n        public func equals(self: ref/Self, other: ref/Self) -> bool => self.v == other.v\n    public let v: T\n    public init(v: T) => self.v = v@move\n" +
                "contract Check\n    func " + head + "        effect confined\nstruct C\n    Self is Check\n" +
                "    public func " + head + "        " + body + "\n"));
    }

    // SPEC 8.11.3, 13.4.1, 15.6.2 (PLAN G4316): a requirement asked of a pair layer that forwards it, by itself and not as a part, runs the target's
    // witness in each case, whoever asks: by name, as a value, through a generic helper's row at its key. While the content of a static is lent, an
    // operation of Key's that replaces it conflicts, and the same one that touches nothing is accepted where no callee's own premise leaves it open
    // (`quiet`). Fail-before: U.equals, its value, U.compare and the helper's row accepted, the lent text read after its replacement.
    [Theory]
    [InlineData("U", "Equatable", "_ = U.equals(a, b)", true)]
    [InlineData("U", "Equatable", "let ask = U.equals\n            _ = ask(a, b)", true)]
    [InlineData("U", "Comparable", "_ = U.compare(a, b)", true)]
    [InlineData("U", "Equatable", "_ = a.equals(b)", true)]
    [InlineData("U", "Equatable", "_ = a == b", true)]
    [InlineData("U", "Equatable", "_ = find(t, a)", true)]
    [InlineData("(U, i32)", "Equatable", "_ = a == b", true)]
    [InlineData("(U, i32)", "Equatable", "_ = find(t, a)", true)]
    [InlineData("Box<U>", "Equatable", "_ = a == b", false)]
    [InlineData("Box<U>", "Equatable", "_ = Box<U>.equals(a, b)", false)]
    public void ARequirementAtALayerThatForwardsItRunsTheTargetsWitness(string operand, string contract, string use, bool quiet)
    {
        foreach (var semantics in (string[])["ref", "uniq"])
        {
            var loud = Source("        State.last = .None\n");
            var line = loud.AsSpan(0, loud.LastIndexOf("_ = ", StringComparison.Ordinal)).Count('\n') + 1;
            Assert.StartsWith($"ComparisonLoanConflict_Kd {line}:17 ", Assert.Single(DiagnosticCorpus.LocatedRecords(loud)), StringComparison.Ordinal);
            if (quiet)
            {
                Assert.Empty(DiagnosticCorpus.LocatedRecords(Source(string.Empty)));
            }

            string Source(string effect)
                => "group State\n    public var last: Option<i32> = .Some(0)\nstruct Key\n    Self is Comparable\n    public let n: i32 = 0\n" +
                    "    public func equals(self: ref/Self, other: ref/Self) -> bool\n" + effect + "        return self.n == other.n\n" +
                    "    public func compare(self: ref/Self, other: ref/Self) -> i32\n" + effect + "        return self.n - other.n\n" +
                    "struct Box<T>\n    Self is Equatable when T is Equatable\n        public func equals(self: ref/Self, other: ref/Self) -> bool => self.v == other.v\n    public let v: T\n    public init(v: T) => self.v = v@move\n" +
                    "func find<X is Equatable>(t: uniq/Dictionary<X, i32>, a: ref/X) -> bool\n    _ = t.remove(a)\n    return true\n" +
                    $"func check<U, s/T>(k: ref/(s{{origin o}}/T), t: uniq/Dictionary<{operand}, i32>, a: ref/{operand}, b: ref/{operand}) -> i32\n    s is owner or {semantics}\n" +
                    $"    U is s{{o}}/Key\n    U is {contract}\n    match State.last\n        .Some(let w)\n            {use}\n            return w@follow\n        .None => return 0\npublic func main() => ()\n";
        }
    }

    // SPEC 4.9.6, 8.3.2, 8.15 (PLAN G4389): a published row asks its requirement at the Type that the body states, whose premise proves it, and not in its
    // case: `rc/Key` has no comparison, `ref/Key` no format. Under `U is Equatable` alone the callee is open, so a static that Key's own code may
    // replace conflicts while its content is lent; without a live Loan each is accepted. Fail-before: an internal error (CheckFaulted_Kd) in both.
    [Theory]
    [InlineData("rc", "U", "Equatable", "_ = t.remove(a)")]
    [InlineData("rc", "Box<U>", "Equatable", "_ = t.tryGet(a)")]
    [InlineData("arc", "(U, i32)", "Equatable", "_ = t.remove(a)")]
    [InlineData("ref", "U", "Equatable and Utf8Format", "_ = Text.toString(a)")]
    public void APublishedRowAsksItsRequirementAtTheStatedType(string semantics, string operand, string contract, string use)
    {
        Assert.Empty(DiagnosticCorpus.LocatedRecords(Source($"    {use}\n    return 1\n")));
        var lent = Source($"    match State.last\n        .Some(let w)\n            {use}\n            return w@follow\n        .None => return 0\n");
        var record = Assert.Single(DiagnosticCorpus.LocatedRecords(lent));
        Assert.StartsWith($"ComparisonLoanConflict_Kd {lent.AsSpan(0, lent.LastIndexOf(use, StringComparison.Ordinal)).Count('\n') + 1}:17 ", record, StringComparison.Ordinal);

        string Source(string body)
        {
            var (named, origin) = semantics == "ref" ? ("{origin o}", "{o}") : (string.Empty, string.Empty);
            return "group State\n    public var last: Option<i32> = .Some(0)\nstruct Key\n    Self is Equatable\n    Self is Utf8Format\n    public let n: i32 = 0\n" +
                "    public func equals(self: ref/Self, other: ref/Self) -> bool\n        State.last = .None\n        return self.n == other.n\n" +
                "    public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull>\n        State.last = .None\n        return .Ok(())\n" +
                "struct Box<T>\n    Self is Equatable when T is Equatable\n        public func equals(self: ref/Self, other: ref/Self) -> bool => self.v == other.v\n    public let v: T\n    public init(v: T) => self.v = v@move\n" +
                $"func check<U, s/T>(k: ref/(s{named}/T), t: uniq/Dictionary<{operand}, i32>, a: ref/{operand}) -> i32\n    s is owner or {semantics}\n    U is s{origin}/Key\n    U is {contract}\n" +
                body + "public func main() => ()\n";
        }
    }

    // SPEC 4.9.6, 8.11.3, 8.11.4, 8.11.2 (PLAN G4389): a published row's input has the layer that the operation declares, whatever layers its argument's Type
    // has, and what stands below it is read as the body states it: a key given by value is asked at `U`, not at a handle's payload; a borrowed
    // key is destroyed without what it borrows; a test given by value has the bound that a premise states at `U`; and the proof that a static's
    // Type is Transferable reads the premise at `U`. Fail-before: the key at `U` accepted without a bound, the others refused with one.
    [Theory]
    [InlineData("<U, s/T>", "k: ref/(s/T), t: uniq/Dictionary<U, i32>, c: U", "s is owner or rc|U is s/Key|U is Equatable", "_ = t.tryInsert(c@move, 5)", Unbounded)]
    [InlineData("<U, s/T>", "k: ref/(s/T), t: uniq/Dictionary<U, i32>, c: U", "s is owner or rc|U is s/Key|U is Fixed", "_ = t.tryInsert(c@move, 5)", "")]
    [InlineData("", "t: uniq/Dictionary<ref{origin o}/Loose, i32>, c: ref{o}/Loose", "", "_ = t.insertOrReplace(c, 5)", "")]
    [InlineData("", "t: uniq/Dictionary<Loose, i32>, c: Loose", "", "_ = t.insertOrReplace(c@move, 5)", Unbounded)]
    [InlineData("<U, s/F>", "k: ref/(s{origin o}/F), xs: uniq/Array<i32>, c: U", "s is owner or ref|F is Owned and Copy|U is s{o}/F|U is Copy|U is Callable<(ref/i32) -> bool>|    effect confined", "xs.removeAll(c)", "")]
    [InlineData("<U, s/F>", "k: ref/(s{origin o}/F), xs: uniq/Array<i32>, c: U", "s is owner or ref|F is Owned and Copy|U is s{o}/F|U is Copy|U is Callable<(ref/i32) -> bool>", "xs.removeAll(c)", Unbounded)]
    [InlineData("<U, s/T>", "k: ref/(s/T)", "s is owner or rc|U is s/i32|U is Owned and Copy and Transferable", "let r = Cache<U>.S.item@ref", "")]
    [InlineData("<U, s/T>", "k: ref/(s/T)", "s is owner or rc|U is s/i32|U is Owned and Copy", "let r = Cache<U>.S.item@ref", Unbounded)]
    public void APublishedRowsInputHasItsDeclaredLayerAndItsStatedType(string generics, string parameters, string premises, string use, string problems)
    {
        var head = $"check{generics}(self: ref/Self, {parameters})\n" + string.Concat(premises.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(static x => $"        {x}\n"));
        const string Equals = "    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n";
        Assert.Equal(
            Expected(problems),
            Problems("group State\n    public var value: i32 = 0\ncontract Fixed: Equatable\n    effect Equatable.equals confined\nstruct Key\n    Self is Fixed\n" + Equals +
                "struct Loose\n    Self is Fixed\n" + Equals + "    drop => State.value += 1\nstruct Cache<T>\n    T is Owned and Copy\n    public group S\n        public let item: Option<T> = .None\n" +
                "contract Check\n    func " + head + "        effect confined\nstruct C\n    Self is Check\n    public func " + head + "        " + use + "\n"));
    }

    // SPEC 8.11.3, 8.6.1: a requirement on an open Type that is not abstract runs the witness its conformance maps it to, entered through
    // the instance, also as a comparison's leaf at a call the body writes, a default's copy (SPEC 7.2.3) or a tuple operator (13.4.1):
    // Box<A>'s callee is known (fail-before: the first, judged by the premises; R7-P5a's B1V and B1T, the call's leaf judged by the
    // premises' bound, B1T since R5-M166). Each writing equals is its pure twin's invalid counterpart.
    [Theory]
    [InlineData(" => true\n", OpenFind, "")]
    [InlineData("\n        Console.writeLine(\"eq\")\n        return true\n", OpenFind, Failed)]
    [InlineData(" => true\n", OpenCopy, "")]
    [InlineData("\n        Console.writeLine(\"eq\")\n        return true\n", OpenCopy, Failed)]
    [InlineData(" => true\n", OpenOperator, "")]
    [InlineData("\n        Console.writeLine(\"eq\")\n        return true\n", OpenOperator, Failed)]
    public void AnOpenSelfRunsItsWitness(string equals, string use, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + $"struct Box<T>\n    Self is Equatable\n    public func equals(self: ref/Self, other: ref/Self) -> bool{equals}" +
                use + "        return .Ok(())\n"));

    // SPEC 8.11.3: a requirement on a Type whose conformance maps it to a base's function runs that inherited witness, entered through
    // the base's instance (the base path ConformanceWitness resolves; fail-before: each, a limit of the formatting function).
    [Theory]
    [InlineData(" => .Ok(())\n", "")]
    [InlineData("\n        Console.writeLine(\"format\")\n        return .Ok(())\n", Failed)]
    public void AnInheritedWitnessRunsThroughItsBase(string format, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + "open struct Base\n    public init() => ()\n    public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull>" +
                $"{format}struct Leaf : Base\n    Self is Utf8Format\n    public init() => ()\n" + Witness + "        _ = Text.toString(Leaf.init())\n" +
                "        return .Ok(())\n"));

    // SPEC 8.11.3: a witness entered for a row runs its own body, whose requirement call on its parameter keeps the witness's premises
    // (X2) whatever the instance: `Box<Key>`'s equality is confined under `T is Fixed` and unknown under `T is Equatable`, reached
    // directly and through a generic helper (fail-before: the confined ones, through the private Storage helper). The confined row
    // through H.find also pins TyCtxt.Witness's premise scope: read under the library root's premises, Box<Key>'s equality is unknown
    // there (R7-P5a; the mutant `EffectPremises(null)` fails it).
    [Theory]
    [InlineData("Fixed", "_ = self.boxes.tryGet(Box<Key>.init(Key.init()))", "")]
    [InlineData("Equatable", "_ = self.boxes.tryGet(Box<Key>.init(Key.init()))", Failed)]
    [InlineData("Fixed", "H.find(self.boxes@ref, Box<Key>.init(Key.init()))", "")]
    [InlineData("Equatable", "H.find(self.boxes@ref, Box<Key>.init(Key.init()))", Failed)]
    public void AWitnessKeepsItsOwnPremises(string premise, string statement, string expected)
        => Assert.Equal(
            Expected(expected),
            Problems(Sink + Loud + Fixed + $"struct Box<T>\n    T is {premise}\n    Self is Equatable\n    public var value: T\n" +
                "    public init(value: T) => self.value = value@move\n    public func equals(self: ref/Self, other: ref/Self) -> bool => self.value == other.value\n" +
                $"group H\n    public func find<K>(table: ref/Dictionary<Box<K>, i32>, key: ref/Box<K>)\n        K is {premise}\n        _ = table.tryGet(key)\n" +
                WithField("boxes: Dictionary<Box<Key>, i32> = [:]") + $"        {statement}\n        return .Ok(())\n"));

    // SPEC 15.3.5, 16.3.3, 8.15: a growing recursive Type, Nest<(T, T)> below a Sealed rc payload, ends at the destruction walk's bound,
    // since the payload's walk goes on below its handle: a body destroying one is analyzed (it hung before), and where it owes confined
    // that destruction is a limit, OwnershipDepthLimit_Kd (the owner's 「G272: (1)」, R4-M153).
    [Fact]
    public void AGrowingRecursiveDestructionEndsAtTheBound()
    {
        const string Nest = "struct Nest<T>\n    var value: T\n    var next: Option<rc/Nest<(T, T)>>\n    public init(value: T)\n" +
            "        self.value = value@move\n        self.next = .None\n";
        Assert.Empty(Problems(Nest + "func release(nest: Nest<i32>) => ()\n"));
        Assert.Equal(
            ["OwnershipDepthLimit_Kd Self is Sink 18446744073709551615"],
            Problems(Sink + Loud + Nest + Witness + "        _ = Nest<i32>.init(value: 1)\n        return .Ok(())\n"));
    }

    // SPEC 16.3, 15.3.5 (DECISIONS R4-M58): the destruction walk enters each Type once per query, so a recursive Type that repeats through
    // an Array ends where it repeats: a confined witness destroying one has no limit (before, the walk reached its bound).
    [Fact]
    public void ARepeatingRecursiveDestructionEndsWhereItRepeats()
    {
        const string Tree = "struct Tree\n    var children: Array<Tree>\n    public init()\n        self.children = []\n";
        Assert.Empty(Problems(Sink + Loud + Tree + Witness + "        _ = Tree.init()\n        return .Ok(())\n"));
    }

    // SPEC 16.3, 8.11.2 (R4-M22): an Open Drop destroys each part its own bit covers, which no child row covers: a struct whose part 64
    // is partly moved still destroys its part 63, whose destructor writes a mutable static, so a confined witness fails.
    [Fact]
    public void AnOpenDropDestroysEveryUncoveredPart()
    {
        var wide = new StringBuilder("group Metrics\n    public var n: i32 = 0\nstruct Counted\n    public var k: i32 = 0\n    drop => Metrics.n += 1\nstruct Wide\n");
        for (var i = 0; i < 63; i++)
        {
            wide.Append(System.Globalization.CultureInfo.InvariantCulture, $"    public var x{i}: i32 = 0\n");
        }

        wide.Append("    public var x63: Counted = Counted.init()\n    public var x64: (string, i32) = (\"a\", 1)\n    public init() => ()\n");
        Assert.Equal([Failed], Problems(Sink + Loud + wide + Witness + "        var w = Wide.init()\n        let s = w.x64.0@move\n        return .Ok(())\n"));
    }

    // SPEC 15.3.5, 8.15 (DECISIONS R4-M58): a chain that grows through a destructor's composed atom, D's T as G<(U, U)>, terminates:
    // Binding's storage instantiation bounds the growing instance (TyCtxt.ReadableInstance gives none), so the first composition past it
    // is A4's Deep, the depth limit where it owes confined (R4-M153, R7-M54; Z25, before: the located Unsupported_Kd).
    [Fact]
    public void AChainGrowingThroughADestructorEndsAtTheBound()
    {
        Assert.Empty(Problems(GrowingChain + "func release(g: G<i32>) => ()\n"));
        Assert.Equal(
            ["OwnershipDepthLimit_Kd Self is Sink 18446744073709551615"],
            Problems(Sink + Loud + GrowingChain + Witness + "        _ = G<i32>.init()\n        return .Ok(())\n"));
    }

    // The Z2 DECISIONS draft (PLAN G396 (3), E1): A4's broken contract has one form per place, in a complete compilation. A call Local
    // reads whose callee has no MIR body, no published row and no Bodyless category (here: a program holding the caller alone, so
    // H.helper's body is withheld) is InternalInvariant_Kd at the call in its view, its class Derived (before Z2: no record there, the
    // obligation over it Unsupported_Kd); in an incomplete compilation (an unrelated function Binding rejects) the same call rests on
    // Binding's records, no record (MirReport.BindingIncomplete, which the builder states). The solve meeting an owing definition without a body throws (BU-102's form:
    // the check ends as CheckFaulted_Kd; before Z2: the obligation's located Unsupported_Kd).
    [Fact]
    public void ABodylessCallWithoutACategoryIsABrokenContract()
    {
        const string Calls = "group H\n    public func helper() => ()\n    public func caller() => H.helper()\n";
        Assert.Equal(["InternalInvariant_Kd H.helper() 1"], LocalRecords(Calls));
        Assert.Empty(LocalRecords(Calls + "    public func other() -> i32 => missingName\n"));

        var witness = MirBuildTest.Compile(Sink + Loud + Witness + "        return .Ok(())\npublic func main() => ()\n");
        _ = witness.BuildMir();
        var solveCases = new MirCases(witness.Types);
        var solve = new MirEffects(witness.Types, solveCases, new MirDataflow(new MirReach(), solveCases));
        solve.BeginLibrary();
        var thrown = Assert.Throws<InvalidOperationException>(() => solve.Run(new MirProgram(), new MirReport(), witness.SourceModules.Length));
        Assert.Contains("every callee A4 enters has one or the other (InternalInvariant)", thrown.Message, StringComparison.Ordinal);

        // A4's Local over `caller` alone, in a program that holds no body: every problem it records.
        static string[] LocalRecords(string source)
        {
            var c = MirBuildTest.Compile(source + "public func main() => ()\n");
            var caller = c.BuildMir().VersionBodies.ToArray().Single(static x => x.Key.Decl?.Name == "caller");
            var cases = new MirCases(c.Types);
            var (flow, held) = (new MirDataflow(new MirReach(), cases), new MirProgram());
            held.Problems.BindingIncomplete = !c.Types.BindingComplete;
            var effects = new MirEffects(c.Types, cases, flow);
            effects.BeginLibrary();
            effects.BeginProgram();
            flow.Begin(caller);
            cases.Select(caller, 0);
            effects.Local(held, caller, 0);
            return [.. held.Problems.All.ToArray().Select(x => $"{x.Code} {c.SyntaxOf(x.Subject).ToString().Split('\n')[0].Trim()} {x.Views}")];
        }
    }

    // Z2's E6 (DECISIONS R7-M57; SPEC 8.10, 7.3.3): Binding proves only Closures, function items and Function Types Callable and acquires a
    // value call's callee to one reference over one (AcquireValueCallee), so a call through any other Type is a broken contract the solve
    // meets with no site: it throws in a complete compilation (the check ends as CheckFaulted_Kd), and in an incomplete one (an unrelated
    // function Binding rejects) it is Derived, with no record. No program reaches it, so the test forges `rr()`'s operand back to `rr`,
    // ref/ref/<closure>, the callee before the acquisition (before E6: the obligation's located Unsupported_Kd in both).
    [Fact]
    public void ACallThroughNoCallableIsABrokenContract()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => Forged(string.Empty));
        Assert.Contains(
            "every Callable A4 calls through is a Closure, a function item, a Function value or abstract (InternalInvariant)", thrown.Message, StringComparison.Ordinal);
        Assert.Empty(Forged("group H2\n    public func other() -> i32 => missingName\n"));

        // A4's problems over the program whose S.put calls `rr()` through rr's own local.
        static string[] Forged(string rest)
        {
            var c = MirBuildTest.Compile(Sink + Loud + Witness + "        let g = func () -> i32 => 2\n        let r = g@ref\n        let rr = r@ref\n" +
                "        _ = rr()\n        return .Ok(())\n" + rest + "public func main() => ()\n");
            var program = c.BuildMir();
            var put = program.VersionBodies.ToArray().Single(static x => x.Key.Decl?.Name == "put");
            var block = Enumerable.Range(0, put.Blocks.Length).Single(b => put.Blocks[b].Terminator is { Kind: MirTerminatorKind.Call, Callee.Kind: MirCalleeKind.Value });
            var rr = Enumerable.Range(0, put.Locals.Length).Single(x => put.Locals[x].Name == "rr");
            put.Terminate(block, put.Blocks[block].Terminator with { Operand = MirOperand.Copy(new(rr)) });
            var cases = new MirCases(c.Types);
            var flow = new MirDataflow(new MirReach(), cases);
            var report = new MirReport();
            Analyze(new MirEffects(c.Types, cases, flow), flow, cases, program, report, All);
            return Problems(c, report);
        }
    }

    // PLAN G951 E3 (DECISIONS R5-M168's input rule): A4 judges the obligations whose subject is in the root range; one outside it is the
    // library check's (MirAnalysisTest.TheLibraryHasNoAnalysisProblem, the library as a root module), so the failing witness of S
    // (LocalRecordsTheProgramsVersion's program) is not judged under a root range that excludes its module.
    [Fact]
    public void AnObligationOutsideTheRootRangeIsNotJudged()
    {
        var c = MirBuildTest.Compile(Sink + Loud + "group G\n    public func noisy() => Console.writeLine(\"x\")\n" + Witness + "        G.noisy()\n" +
            "        return .Ok(())\npublic func main() => ()\n");
        var program = c.BuildMir();
        var cases = new MirCases(c.Types);
        var flow = new MirDataflow(new MirReach(), cases);
        var (outside, inside) = (new MirReport(), new MirReport());
        Analyze(new MirEffects(c.Types, cases, flow), flow, cases, program, outside, 0);
        Analyze(new MirEffects(c.Types, cases, flow), flow, cases, program, inside, c.SourceModules.Length);
        Assert.Empty(Problems(c, outside));
        Assert.Equal([Failed], Problems(c, inside));
    }

    // R4-M1 (G126; PLAN G950's begin path): A4 records the segment its begin call starts (MirEffects.BeginLibrary, BeginProgram), whatever
    // body comes first: a fresh A4 recording each segment's bodies last first, so that body 0's first view comes last and must not start a
    // version, finds the witness's failure, which composes its call of G.noisy (before G126, that view restarted the recording and lost
    // every other body); the next begin starts empty, so recording the next version in the driver's order takes a fresh A4's evaluations;
    // and a begin with no body recorded, here over a program without bodies, solves no node (before G126, Run evaluated the previous
    // version's nodes); it judges no obligation, whose owing definition would have no body there (a broken contract since Z2:
    // ABodylessCallWithoutACategoryIsABrokenContract).
    [Fact]
    public void LocalRecordsTheProgramsVersion()
    {
        var c = MirBuildTest.Compile(Sink + Loud + "group G\n    public func noisy() => Console.writeLine(\"x\")\n" + Witness + "        G.noisy()\n" +
            "        return .Ok(())\npublic func main() => ()\n");
        var program = c.BuildMir();
        var cases = new MirCases(c.Types);
        var flow = new MirDataflow(new MirReach(), cases);
        var effects = new MirEffects(c.Types, cases, flow);
        Assert.Equal([Failed], Record(lastFirst: true));
        program.Version++;
        Assert.Equal([Failed], Record(lastFirst: false));
        var fresh = new MirEffects(c.Types, cases, flow);
        Analyze(fresh, flow, cases, program, new MirReport(), All);
        Assert.Equal(fresh.Evaluations, effects.Evaluations);
        effects.BeginLibrary();
        Assert.True(effects.Run(new MirProgram { Version = program.Version + 1 }, new MirReport(), 0)); // No obligation: none has its body here.
        Assert.Equal(0, effects.Evaluations);

        string[] Record(bool lastFirst)
        {
            effects.BeginLibrary();
            Segment(program.LibraryBodies.ToArray(), lastFirst);
            effects.BeginProgram();
            Segment(program.VersionBodies.ToArray(), lastFirst);
            var report = new MirReport();
            Assert.True(effects.Run(program, report, All));
            return Problems(c, report);
        }

        void Segment(MirBody[] bodies, bool lastFirst)
        {
            for (var i = 0; i < bodies.Length; i++)
            {
                var body = bodies[lastFirst ? bodies.Length - 1 - i : i];
                flow.Begin(body);
                for (var view = 0L; view < MirCases.Count(body); view++)
                {
                    cases.Select(body, view);
                    effects.Local(program, body, view);
                }
            }
        }
    }

    // SummariesAreTransitive's program: S.put, which implements Sink.put (effect confined), calls H.a, which reaches the last function,
    // H.c, through H.b (G950KeptPathTest's row M4 reads it in later versions).
    internal static string Transitive(string last)
        => Sink + Loud + "group H\n    public func a() => H.b()\n    public func b() => H.c()\n" + last + Witness + "        H.a()\n        return .Ok(())\n";

    // The driver's A4 rows over a built program and its A2 table: per segment, the segment begun, each body begun and its views' local
    // facts; then the run, clean since the table holds every body.
    private static void Analyze(MirEffects effects, MirDataflow flow, MirCases cases, MirProgram program, MirReport report, int rootModules)
    {
        effects.BeginLibrary();
        Record(program.LibraryBodies);
        effects.BeginProgram();
        Record(program.VersionBodies);
        Assert.True(effects.Run(program, report, rootModules));

        void Record(ReadOnlySpan<MirBody> bodies)
        {
            foreach (var body in bodies)
            {
                flow.Begin(body);
                for (var view = 0L; view < MirCases.Count(body); view++)
                {
                    cases.Select(body, view);
                    effects.Local(program, body, view);
                }
            }
        }
    }

    private static string[] Expected(string expected) => expected.Length == 0 ? [] : expected.Split('|');

    // The witness S with one more Field.
    private static string WithField(string field) => Witness.Replace("Loud.init()\n", $"Loud.init()\n    var {field}\n", StringComparison.Ordinal);

    private static string[] Problems(string source)
    {
        var c = MirBuildTest.Compile(source + "public func main() => ()\n");
        return Problems(c, c.BuildMir());
    }

    // The A4 problems of module 0: code, the first line of the subject, views.
    private static string[] Problems(Compilation c, MirProgram program)
    {
        Assert.Empty(program.Findings);
        return Problems(c, program.Problems);
    }

    private static string[] Problems(Compilation c, MirReport report)
        => [.. report.All.ToArray().Where(static x => !x.IsRecord && x.Subject.Module == 0 && x.Code is DiagnosticCode.IncompatibleContractImplementation_Kd or
            DiagnosticCode.UnsatisfiedEffectBound_Kd or DiagnosticCode.Unsupported_Kd or DiagnosticCode.OwnershipDepthLimit_Kd).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject).ToString().Split('\n')[0].Trim()} {x.Views}")];

    [Collection<AllocationIsolationCollection>]
    [Trait("Purpose", "Allocation")]
    public class AllocationTests(ITestOutputHelper output)
    {
        private const string Last = "    public func last() => Console.writeLine(\"x\")\n";

        private const string Start = "        H.step0()\n";

        private const string GenericStep = "    public func step{0}<K>(t: uniq/Dictionary<(Box<K>, i32), i32>, k: ref/(Box<K>, i32))\n        _ = t.remove(k)\n" +
            "        _ = H.same(k, k)\n        H.{1}<K>(t, k)\n";

        private const string GenericLast = "    public func last<K>(t: uniq/Dictionary<(Box<K>, i32), i32>, k: ref/(Box<K>, i32)) => Console.writeLine(\"x\")\n" +
            "    public func same<T>(a: ref/T, b: ref/T) -> bool\n        T is Equatable\n        return a == b\n" +
            "struct Box<T>\n    Self is Equatable\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n";

        // The slot of a generic container's static is an open atom of each step; the caller at i32 makes it closed.
        private const string SlotStep = "    public func step{0}<K>()\n        _ = Cache<K>.S.n\n        H.{1}<K>()\n";

        private const string SlotLast = "    public func last<K>() => Console.writeLine(\"x\")\nstruct Cache<T>\n    public group S\n        public let n: i32 = S.one(.None)\n        public func one(v: Option<T>) -> i32 => 1\n";

        private const string GenericStart = "        var t: Dictionary<(Box<i32>, i32), i32> = [:]\n        let k = (Box<i32>.init(), 1)\n        H.step0<i32>(t@uniq, k)\n";

        // V16 (plan "New V-checks"): A4 is linear: an N-deep call chain whose last member prints and an N-member ring of mutual calls (one
        // member prints), each with one problem, grow the evaluations and the cold allocation of a fresh A4 over the program (the library
        // included) linearly; a warm re-analysis of the same bodies in a new version, which Local starts, allocates nothing and takes the same
        // evaluations. The pooled arrays double, so the cold allocation steps where the program and the library together fill them; each
        // interval must span the same number of those doublings, or the ratio measures where a step falls instead of the growth. N is
        // 512/1024/2048, the smallest doubling sizes at which each interval spans one doubling, so the two differences stand 2:1 (119,552 and
        // 238,912 bytes for the chain, R8-K1b-1's base and head alike). At 256 the library's own bodies decide whether a doubling falls in the
        // first interval: R8-K1b-1's two more moved it from 256-512 to before 256 (+21,704 bytes at 256, 3.13:1; 16/32/64 stepped the same way:
        // +336, then +9,504). A larger library may need the next sizes. The third row (R7-P5a's C3) is a generic chain over (Box<K>, i32):
        // each step runs Dictionary's row on it (a comparison Shim at the row entry), a call to same on it (a Shim at the call entry) and
        // so Box<K>'s witness under the premises (Require's Body arm for a Self with an abstract part). The fourth (PLAN Q-1616) reads a
        // generic container's static at each step.
        [Theory]
        [InlineData("    public func step{0}() => H.{1}()\n", Last, Start)]
        [InlineData("    public func step{0}()\n        if G.flag => H.step{2}()\n        H.{1}()\n", Last, Start)]
        [InlineData(GenericStep, GenericLast, GenericStart)]
        [InlineData(SlotStep, SlotLast, "        H.step0<i32>()\n")]
        public void SummariesScaleLinearly(string member, string last, string start)
        {
            var (sizes, evaluations) = (new[] { 512, 1024, 2048 }, new long[3]);
            var analyses = new (MirEffects Effects, MirDataflow Flow, MirCases Cases, MirProgram Program, MirReport Report)[3];
            var allocated = AllocationMeasurement.MeasureSeries(sizes.Length, i =>
            {
                var text = new StringBuilder(Sink + "group G\n    public let flag: bool = false\ngroup H\n");
                for (var n = 0; n < sizes[i]; n++)
                {
                    var next = n + 1 == sizes[i] ? "last" : $"step{n + 1}";
                    text.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, member, n, next, n == 0 ? sizes[i] - 1 : n - 1);
                }

                var source = text.Append(last)
                    .Append(Witness.Replace("    var loud: Loud = Loud.init()\n", string.Empty, StringComparison.Ordinal)).Append(start).Append("        return .Ok(())\n").ToString();
                var c = MirBuildTest.Compile(source);
                var program = c.BuildMir();
                Assert.Equal([Failed], Problems(c, program));
                var (cases, report) = (new MirCases(c.Types), new MirReport());
                var flow = new MirDataflow(new MirReach(), cases);
                var effects = new MirEffects(c.Types, cases, flow);
                analyses[i] = (effects, flow, cases, program, report);
                return () => Analyze(effects, flow, cases, program, report, All);
            });
            for (var i = 0; i < sizes.Length; i++)
            {
                var (effects, flow, cases, program, report) = analyses[i];
                evaluations[i] = effects.Evaluations;
                Assert.Equal(0, AllocationMeasurement.Measure(() =>
                {
                    program.Version++; // A new version of the same bodies, which Analyze begins.
                    report.Clear();
                    Analyze(effects, flow, cases, program, report, All);
                }));
                Assert.Equal(evaluations[i], effects.Evaluations);
            }

            output.WriteLine($"N {string.Join(", ", sizes)}: evaluations {string.Join(", ", evaluations)}, cold A4 allocation {string.Join(", ", allocated)}");
            Assert.True(evaluations[2] - evaluations[1] <= 2 * (evaluations[1] - evaluations[0]), $"evaluations {string.Join(", ", evaluations)}");
            Assert.True(allocated[2] - allocated[1] <= 3 * (allocated[1] - allocated[0]), $"cold A4 allocation {string.Join(", ", allocated)}");
        }
    }
}
