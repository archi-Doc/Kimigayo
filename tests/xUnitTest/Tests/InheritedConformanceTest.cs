// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class InheritedConformanceTest
{
    // A shelf's entries, and a base that says what they are.
    private const string Entry = "contract Shelf\n    associate Entry\n";
    private const string Top = Entry + "    func first(self: ref/Self) -> Self.Entry\nfunc top<S is Shelf>(s: ref/S) -> S.(Shelf).Entry\n    return s.first()\n";
    private const string Books = Top + "open struct Books\n    Self is Shelf\n    associate Shelf.Entry is string\n    public init() => ()\n    public func first(self: ref/Self) -> string => \"atlas\"\n";
    private const string OldBooks = "    public init(): base() => ()\nfunc read(o: ref/Old) -> string => top(o)\n";
    private const string BoxOfOne = Top + "open struct Box<T is Copy>\n    Self is Shelf\n    associate Shelf.Entry is T\n    public let item: T\n    public init(item: T) => self.item = item\n    public func first(self: ref/Self) -> T => self.item\nstruct Old<T is Copy>: Box<T>\n";
    private const string OldBox = "    public init(item: T): base(item) => ()\nfunc read(o: ref/Old<i32>) -> i32 => top(o)\n";
    private const string BoxWhenCopy = Entry + "open struct Box<T>\n    public let item: Option<T>\n    public init() => self.item = .None\n    Self is Shelf when T is Copy\n        associate Shelf.Entry is T\n";
    private const string BaseTwice = "contract Named: Shelf\nopen struct Base\n    Self is Named\n    Self is Shelf\n    associate Shelf.Entry is string\n";
    private const string Indexed = "contract Indexed<K>\n    associate Element\nopen struct Row\n    Self is Indexed<i32>\n    associate Indexed<i32>.Element is string\nstruct Wide: Row\n    Self is Indexed<i64>\n    associate Indexed<i64>.Element is bool\n";
    private const string ByKey = "contract HasKey\n    associate Key\n    func key(self: ref/Self) -> Self.Key\ncontract Indexed<K>\n    associate Element\ncontract CopyIndexed<K>: Indexed<K>\n";
    private const string Keyed = ByKey + "open struct Row\n    Self is HasKey\n    Self is Indexed<Self.(HasKey).Key>\n    associate Indexed<Self.(HasKey).Key>.Element is string\n    public init() => ()\n    public func key(self: ref/Self) -> i32 => 3\n";

    private const string CopiedByKey = ByKey + "open struct Row<T>\n    Self is HasKey\n    Self is Indexed<i32>\n    associate Indexed<i32>.Element is T\n    public init() => ()\n    public func key(self: ref/Self) -> i32 => 3\n" +
        "struct Short<T>: Row<T>\n    Self is CopyIndexed<Self.(HasKey).Key> when T is Copy\n    public init(): base() => ()\n";

    private const string Shape = "contract Same\n    associate Key\n    func same(self: ref/Self, other: ref/Self) -> bool\nopen struct Shape\n    Self is Same\n    associate Same.Key is i32\n    public init() => ()\n    public func same(self: ref/Self, other: ref/Self) -> bool => true\n";

    private const string ObjectReader = "contract Reader: ObjectPayload\n    func score(self: objref/Self) -> i32\nfunc call<T is Reader>(value: objref/T) -> i32\n    return value.score()\n";
    private const string ObjectBase = "open struct Base\n    public init() => ()\n    public virtual func score(self: objref/Self) -> i32 => 1\n";
    private const string ObjectConforming = "open struct Base\n    Self is Reader\n    public init() => ()\n    public virtual func score(self: objref/Self) -> i32 => 1\n";
    private const string ObjectShelf = "struct Shelf<T is Reader>\n    public var items: Array<obj/T>\n    public init() => self.items = []\n";
    private const string SentCircle = "contract Sent: Transferable\nstruct Crate<T is Sent>\n    public init() => ()\nstruct Left\n    Self is Sent\n    public let right: Crate<Right>\n    public let inner: Array<Right>\n    public init()\n        self.right = Crate<Right>.init()\n        self.inner = []\n" +
        "struct Right\n    Self is Sent\n    public let left: Crate<Left>\n    public let inner: Array<Left>\n    public init()\n        self.left = Crate<Left>.init()\n        self.inner = []\n        self.v = .None\n    public let v: Option<";

    private const string ObjectBumps = "contract Bumps: ObjectPayload\n    func bump(self: objuniq/Self) -> ()\n";
    private const string LimitedHeirs = ObjectBumps + "contract Marker\ncontract Both\ncontract Two\n    associate A is Bumps\n    associate B is Copy\nopen struct Base\n    Self is Bumps\n    public init() => ()\n    public func bump(self: objuniq/Self) -> () => ()\n" +
        "struct Leaf: Base\n    public init() => ()\nstruct Pair<U is Owned>: Base\n    Self is Marker when U is Copy\n    public init() => ()\nstruct Rack<U>: Base\n    var item: U\nstruct Op<T, V>\n    Self is Both when T is Bumps, V is Copy\n    public init() => ()\n" +
        "contract Show\n    func show<T is Bumps>(self: ref/Self, x: ref/T) -> ()\nstruct Shown<V>\n    Self is Show when V is Copy\n        public func show<T is Bumps>(self: ref/Self, x: ref/T) -> () => ()\n";

    // A base that can be bumped when its item is Copy, one without the clause, one that conforms to a Contract `Moves`, and a comparison that rests on `Bumps`.
    private const string Clear = "func clear<T is Bumps>(x: objuniq/T) => x.bump()\n";
    private const string Bump = "    public func bump(self: objuniq/Self) -> () => ()\n    public init() => ()\n";
    private const string Sheets = Clear + "open struct Sheet<V>\n    Self is Bumps when V is Copy\n    " + Bump;
    private const string Plain = Clear + "open struct Plain\n" + Bump;
    private const string Moved = "open struct Desk\n    Self is Moves\n" + Bump + "func send<T is Moves>(x: objuniq/T) => x.bump()\n";
    private const string Held = "    public var v: Option<V> = .None\n    public init() => ()\n";
    private const string Signs = "struct Sign<T>\n    Self is Equatable when T is Bumps\n        public func equals(self: ref/Self, other: ref/Self) -> bool => true\n    public init() => ()\nfunc same<T is Equatable>(x: ref/T) => ()\n";

    private const string ObjectExclusive = ObjectBumps + "func up<T is Bumps>(x: objuniq/T) -> ()\n    x.bump()\n";

    private const string InheritedNamesItsBase = """
        contract C
            func m(self: ref/Self, other: ref/Box<B>) -> i32
        struct Box<T is C>
            public init() => ()
        open struct B
            Self is C
            public init() => ()
            public func m(self: ref/Self, other: ref/Box<B>) -> i32 => 1
        struct D : B
            public init() => ()
        func need<T is C>(t: ref/T, b: ref/Box<B>) -> i32
            return t.m(b)
        func use(d: ref/D, b: ref/Box<B>) -> i32 => need(d, b)
        """;

    private const string InheritedNamedByItsDerived = """
        contract C
            func m(self: ref/Self, other: ref/Box<B>) -> i32
        struct Box<T is C>
            public init() => ()
        open struct B
            Self is C
            public init() => ()
            public func m(self: ref/Self, other: ref/Box<B>) -> i32 => 1
        struct D : B
            public init() => ()
            public func n(self: ref/Self, other: ref/Box<D>) -> i32 => 1
        """;

    private const string InheritedPathFails = """
        contract C
            func m(self: ref/Self, other: ref/Self) -> i32
        struct Box<T is C>
            public init() => ()
        open struct B
            Self is C
            public init() => ()
            public func m(self: ref/Self, other: ref/Self) -> i32 => 1
        struct D : B
            public init() => ()
            public func n(self: ref/Self, other: ref/Box<D>) -> i32 => 1
        """;

    private const string LimitOneCall = """
        contract Bumps: ObjectPayload
            func bump(self: objuniq/Self) -> ()
        open struct Base
            Self is Bumps
            public var count: i32 = 1
            public init() => ()
            public func bump(self: objuniq/Self) -> () => self.count += 1
        struct Leaf: Base
            public init() => ()
        struct Box<T is Bumps>
            var item: T
        func peek(b: ref/Box<Leaf>) -> () => ()
        func a(b: ref/Box<Leaf>) -> () => peek(b)
        """;

    private const string LimitTwoCalls = """
        contract Bumps: ObjectPayload
            func bump(self: objuniq/Self) -> ()
        open struct Base
            Self is Bumps
            public var count: i32 = 1
            public init() => ()
            public func bump(self: objuniq/Self) -> () => self.count += 1
        struct Leaf: Base
            public init() => ()
        struct Box<T is Bumps>
            var item: T
        func peek(b: ref/Box<Leaf>) -> () => ()
        func a(b: ref/Box<Leaf>) -> () => peek(b)
        func c(b: ref/Box<Leaf>) -> () => peek(b)
        """;

    private const string LimitCallThenReference = """
        contract Bumps: ObjectPayload
            func bump(self: objuniq/Self) -> ()
        open struct Base
            Self is Bumps
            public var count: i32 = 1
            public init() => ()
            public func bump(self: objuniq/Self) -> () => self.count += 1
        struct Leaf: Base
            public init() => ()
        struct Box<T is Bumps>
            var item: T
        func peek(b: ref/Box<Leaf>) -> () => ()
        func a(b: ref/Box<Leaf>) -> () => peek(b)
        func c(b: ref/Box<Leaf>) -> ()
            let f: (ref/Box<Leaf>) -> () = peek
            f(b)
        """;

    private const string LimitExplicit = """
        contract Bumps: ObjectPayload
            func bump(self: objuniq/Self) -> ()
        open struct Base
            public var count: i32 = 1
            public func bump(self: objuniq/Self) -> () => self.count += 1
        struct Leaf: Base
            Self is Bumps
            public init() => ()
        struct Box<T is Bumps>
            var item: T
        func peek(b: ref/Box<Leaf>) -> () => ()
        func a(b: ref/Box<Leaf>) -> () => peek(b)
        func c(b: ref/Box<Leaf>) -> () => peek(b)
        """;

    private const string LimitConformance = """
        contract Bumps: ObjectPayload
            func bump(self: objuniq/Self) -> ()
        open struct Base
            Self is Bumps
            public var count: i32 = 1
            public init() => ()
            public func bump(self: objuniq/Self) -> () => self.count += 1
        struct Leaf: Base
            public init() => ()
        struct Box<T is Bumps>
            var item: T
        contract D
            func n(self: ref/Self, b: ref/Box<Leaf>) -> i32
        struct U
            Self is D
            public init() => ()
            public func n(self: ref/Self, b: ref/Box<Leaf>) -> i32 => 1
        func use(u: ref/U, b: ref/Box<Leaf>) -> i32 => u.n(b)
        """;

    private const string LimitConformanceTwoCalls = """
        contract Bumps: ObjectPayload
            func bump(self: objuniq/Self) -> ()
        open struct Base
            Self is Bumps
            public var count: i32 = 1
            public init() => ()
            public func bump(self: objuniq/Self) -> () => self.count += 1
        struct Leaf: Base
            public init() => ()
        struct Box<T is Bumps>
            var item: T
        contract D
            func n(self: ref/Self, b: ref/Box<Leaf>) -> i32
        struct U
            Self is D
            public init() => ()
            public func n(self: ref/Self, b: ref/Box<Leaf>) -> i32 => 1
        func use(u: ref/U, b: ref/Box<Leaf>) -> i32 => u.n(b)
        func use2(u: ref/U, b: ref/Box<Leaf>) -> i32 => u.n(b)
        """;

    private const string LimitConformanceNoCall = """
        contract Bumps: ObjectPayload
            func bump(self: objuniq/Self) -> ()
        open struct Base
            Self is Bumps
            public var count: i32 = 1
            public init() => ()
            public func bump(self: objuniq/Self) -> () => self.count += 1
        struct Leaf: Base
            public init() => ()
        struct Box<T is Bumps>
            var item: T
        contract D
            func n(self: ref/Self, b: ref/Box<Leaf>) -> i32
        struct U
            Self is D
            public init() => ()
            public func n(self: ref/Self, b: ref/Box<Leaf>) -> i32 => 1
        """;

    private const string Arithmetic = """
        open struct Base<T is PrimitiveInteger>
            Self is Addable<T>
            associate Output is T
            public let value: T
            public init(value: T) => self.value = value
            public func added(self: ref/Self, right: ref/T) -> T => self.value + right
        open struct Middle<T is PrimitiveInteger>: Base<T>
            public init(value: T) : base(value) => ()
        struct Derived: Middle<i32>
            public init() : base(40) => ()
        func sum<T is Addable<i32>>(value: ref/T, right: ref/i32) -> T.(Addable<i32>).Output
            return value + right
        func invoke<F is Callable<(ref/T, ref/i32) -> i32>, T>(action: ref/F, value: ref/T) -> i32
            return action(value, 2)
        let value = Derived.init()
        require value + 2 == 42 and sum(value, 2) == 42 else => $abort("inherited call")
        """;

    private const string Bumps = "contract Bumps\n    func bump(self: uniq/Self) -> ()\n";

    // BW and BX declare HasItem before its refinement HasMore, conditionally and unconditionally.
    private const string Refinements = """
        contract HasItem
            associate Item
        contract HasMore: HasItem
            associate Elem
            associate HasItem.Item is Elem
        struct Src
            Self is HasMore
            associate HasMore.Elem is i32
        struct SrcI
            Self is HasItem
            associate HasItem.Item is i32
        struct HA<S is HasItem>
            public var x: S.Item
        struct HM<S is HasMore>
            public var x: S.Elem
        open struct BW<S is HasItem>
            Self is HasItem
            associate HasItem.Item is S.(HasItem).Item
            Self is HasMore when S is HasMore
                associate HasMore.Elem is S.(HasMore).Elem
        open struct BX
            Self is HasItem
            associate HasItem.Item is i32
            Self is HasMore
            associate HasMore.Elem is i32

        """;

    private const string ItemHead = "contract Shape\n    associate Item\nopen struct Shell<T>\n    Self is Shape\n    associate Item is T\n    public init() => ()\n";
    private const string CycleHead = "contract HasBase\n    associate Parent\nopen struct Root\n    public func r(self) -> i32 => 1\n    public init() => ()\nopen struct Shell<X>\n    public func r(self) -> i32 => 1\n    public init() => ()\n";
    private const string CycleA = "open struct A: Shell<B.(HasBase).Parent>\n    Self is HasBase\n    associate HasBase.Parent is Root\n    public init(): base() => ()\n";
    private const string CycleB = "open struct B: A\n    public init(): base() => ()\n";
    private const string TwoPathBase = "contract C\n    associate E\n    func get(self: ref/Self) -> i32\ncontract C2: C\n    func two(self: ref/Self) -> i32\nfunc use<T is C>(value: ref/T)\n    ()\nopen struct T0<X, W>\n    public func get(self: ref/Self) -> i32 => 1\n    public func two(self: ref/Self) -> i32 => 2\n";
    private const string TwoPathDirect = "    Self is C when X is Option<W>\n        associate C.E is X\n";
    private const string TwoPathUses = "func t(v: ref/T1<Option<i32>, i32>) => use(v)\nfunc u(v: ref/T1<i64, i32>) => use(v)\n";
    private const string IdentityBase = "contract C\n    associate E\n    E is Copy\n    func get(self: ref/Self) -> i32\nfunc use<T is C>(value: ref/T)\n    ()\nopen struct T0<X>\n    Self is C when X is Option<i32>\n        associate C.E is X\n    public func get(self: ref/Self) -> i32 => 1\n";

    // PLAN G375: a failed signature is computed at each read, so the channel's cause (SPEC 23.1.1) reaches every reader, a call or a reference.
    // An explicit Constraint's proof names the failed conformance it read, so its readers rest on the Unsupported_Kd too (DECISIONS Q13,
    // rule W; R7-C8 U-D2 fix 2: LimitExplicit's three InvalidConstraint_Kd at Box<Leaf> are dependents).
    [Theory]
    [InlineData(LimitOneCall, "1*Unsupported_Kd")]
    [InlineData(LimitTwoCalls, "1*Unsupported_Kd")]
    [InlineData(LimitCallThenReference, "1*Unsupported_Kd")]
    [InlineData(LimitExplicit, "1*Unsupported_Kd")]
    public void ALimitsCauseReachesEveryReaderOfASignature(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // PLAN G375: a limited signature's answer depends on who asks, so none is stored. The conformance reads no signature (the owner's O-44), so the
    // limit's one record stands alone, DECISIONS Q13.
    [Theory]
    [InlineData(LimitConformance, "1*Unsupported_Kd")]
    [InlineData(LimitConformanceTwoCalls, "1*Unsupported_Kd")]
    [InlineData(LimitConformanceNoCall, "1*Unsupported_Kd")]
    public void ALimitedSignaturesAnswerIsNotStored(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // The owner's O-44, SPEC 8.6.2: an inherited conformance's mapping forms no signature either: Box<B> and Box<D> are judged where they are written.
    [Theory]
    [InlineData(InheritedNamesItsBase, "clean")]
    [InlineData(InheritedNamedByItsDerived, "clean")]
    [InlineData(InheritedPathFails, "1*UnsatisfiedConstraint_Kd")]
    public void AnInheritedConformanceFormsNoSignature(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // SPEC 8.6.2, 9.6.1, 12.7: an exclusive implementation reached through a base borrows the base's part, a function's as a setter's, whether the
    // conformance is inherited or declared and whoever needs it. That of an object is the conformance's located limit (PLAN G156; 23.1.1, 23.1.2): one
    // Unsupported_Kd at an explicit `Self is C`, or at the derived Type's base clause once a check that needs it fails; every check resting on it is derived.
    [Theory]
    [InlineData(Bumps + "open struct Base\n    Self is Bumps\n    public var count: i32 = 1\n    public init() => ()\n    public func bump(self: uniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    public init() => ()\nfunc up<T is Bumps>(x: uniq/T) -> ()\n    x.bump()\nvar x = Leaf.init()\nup(x@uniq)\n", null)]
    [InlineData(Bumps + "open struct Base\n    public var count: i32 = 1\n    public func bump(self: uniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    Self is Bumps\n    public init() => ()\nfunc up<T is Bumps>(x: uniq/T) -> ()\n    x.bump()\nvar x = Leaf.init()\nup(x@uniq)\n", null)]
    [InlineData("contract Counted\n    property count: i32 has get, set\nopen struct Base\n    var raw: i32 = 1\n    public computed count: i32\n        get(self: ref/Self) => self.raw\n        set(self: uniq/Self, value: i32) => self.raw = value\nstruct Leaf: Base\n    Self is Counted\n    public init() => ()\nvar x = Leaf.init()\n", null)]
    [InlineData(Bumps + "open struct Base\n    Self is Bumps\n    public var count: i32 = 1\n    public init() => ()\n    public func bump(self: uniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    public init() => ()\nvar x = Leaf.init()\n", null)]
    [InlineData(Bumps + "open struct Base\n    Self is Bumps\n    public var count: i32 = 1\n    public init() => ()\n    public func bump(self: uniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    public init() => ()\nfunc up<T is Bumps and Owned>(x: uniq/T) -> ()\n    x.bump()\nvar x = Leaf.init()\nup(x@uniq)\n", null)]
    [InlineData(Bumps + "open struct Base\n    Self is Bumps\n    public var count: i32 = 1\n    public init() => ()\n    public func bump(self: uniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    public init() => ()\nfunc up<T is Bumps>(x: uniq/T) -> ()\n    x.bump()\n_ = up<Leaf>\n", null)]
    [InlineData(Bumps + "open struct Base\n    Self is Bumps\n    public var count: i32 = 1\n    public init() => ()\n    public func bump(self: uniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    public init() => ()\nfunc up<T is Bumps>(x: uniq/T) -> ()\n    x.bump()\nlet f: (uniq/Leaf) -> () = up\n", null)]
    [InlineData(Bumps + "open struct Base\n    Self is Bumps\n    public var count: i32 = 1\n    public init() => ()\n    public func bump(self: uniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    public init() => ()\nfunc up<T is Bumps>(x: uniq/T) -> ()\n    x.bump()\nvar x = Leaf.init()\nup(x@uniq)\nup(x@uniq)\n", null)]
    [InlineData(Bumps + "open struct Base\n    Self is Bumps\n    public var count: i32 = 1\n    public init() => ()\n    public func bump(self: uniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    public init() => ()\nfunc up<T is Bumps>(x: uniq/T) -> ()\n    x.bump()\nfunc up(x: uniq/Leaf) -> () => ()\nvar x = Leaf.init()\nup(x@uniq)\n", null)]
    [InlineData(Bumps + "open struct Base\n    Self is Bumps\n    public var count: i32 = 1\n    public init() => ()\n    public func bump(self: uniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    public init() => ()\nstruct Box<T is Bumps>\n    var item: T\nfunc peek(b: ref/Box<Leaf>) -> () => ()\nvar x = Leaf.init()\n", null)]
    [InlineData("contract Reader: ObjectPayload\n    func score(self: objref/Self, bias: i32) -> i32\nopen struct Base\n    Self is Reader\n    public init() => ()\n    public virtual func score(self: objref/Self, bias: i32 = 1) -> i32 => bias\nfunc call<T is Reader>(value: objref/T) -> i32\n    return value.score(1)\nstruct Leaf: Base\n    public init() : base() => ()\n    override func score(self: objref/Self, bias: i32) -> i32 => base.score(bias) + 1\nlet value = Leaf.init()@obj\n_ = call(value@objref)\n", null)] // PLAN G83: a shared object receiver is projected.
    [InlineData(ObjectExclusive + "open struct Base\n    Self is Bumps\n    public var count: i32 = 1\n    public init() => ()\n    public func bump(self: objuniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    public init() => ()\nvar x = Leaf.init()@obj\nup(x@objuniq)\n", "struct Leaf: |Base")]
    [InlineData(ObjectExclusive + "open struct Base\n    public var count: i32 = 1\n    public init() => ()\n    public func bump(self: objuniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    Self is Bumps\n    public init() => ()\nvar x = Leaf.init()@obj\nup(x@objuniq)\n", "|Self is Bumps")]
    public void AnExclusiveWitnessOfABaseIsAcceptedAndAnObjectsIsOneLimit(string source, string? at)
    {
        var diagnostics = DiagnosticCorpus.Check(source).Diagnostics;
        if (at is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var record = Assert.Single(diagnostics);
        var marker = at.IndexOf('|', StringComparison.Ordinal);
        var start = source.IndexOf(at.Remove(marker, 1), StringComparison.Ordinal) + marker;
        Assert.Equal((nameof(DiagnosticCode.Unsupported_Kd), start, at.Length - marker - 1), (record.Code, record.Span!.Value.Start, record.Span.Value.Length));

        // The limit is published from its recorded cause only; an independent error is still reported.
        var independent = DiagnosticCorpus.Check(source + "let bad: bool = 1\n").Diagnostics;
        Assert.Equal([nameof(DiagnosticCode.TypeMismatch_Kd), nameof(DiagnosticCode.Unsupported_Kd)], independent.Select(static x => x.Code).Order());
    }

    // SPEC 6.4.5, 8.6.2, 9.6.1 (PLAN G83, G3685): a member of a base implements a requirement with an `objref/Self` receiver for a derived Type that
    // its own declaration proves Owned: at the call where the conformance is inherited, at the clause where the Type declares it. An
    // override is no member of its own, a member of its own is not projected, and a `ref/Self` receiver erases nothing. Owned is read from
    // what the Type stores alone (SPEC 15.2.3, DECISIONS Q183), so a Type may store itself behind the conformance (`circle*`; PLAN G1020), also
    // where the Contract asks Owned itself (`circle-kept`); a stored Type whose Constraint fails has its record at the Field. Transferable visits the same storage (15.2.4; `circle-sent*`).
    [Theory]
    [InlineData("borrowed", ObjectConforming + "struct Leaf {origin a}: Base\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) : base() => self.r = r\nfunc run(n: ref/i32) -> i32\n    let x = Leaf.init(n)@obj\n    return call(x@objref)\n", "UnprovenConstraint_Kd: call(x@objref)")]
    [InlineData("borrowed-declared", ObjectBase + "struct Leaf {origin a}: Base\n    Self is Reader\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) : base() => self.r = r\n", "UnprovenConstraint_Kd: Self is Reader")]
    [InlineData("borrowed-override", ObjectBase + "struct Leaf {origin a}: Base\n    Self is Reader\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) : base() => self.r = r\n    override func score(self: objref/Self) -> i32 => self.r@follow\n", "UnprovenConstraint_Kd: Self is Reader")]
    [InlineData("borrowed-own", "open struct Base\n    public init() => ()\nstruct Leaf {origin a}: Base\n    Self is Reader\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) : base() => self.r = r\n    public func score(self: objref/Self) -> i32 => self.r@follow\nfunc run(n: ref/i32) -> i32\n    let x = Leaf.init(n)@obj\n    return call(x@objref)\n", "")]
    [InlineData("borrowed-unused", ObjectConforming + "struct Leaf {origin a}: Base\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) : base() => self.r = r\n", "")]
    [InlineData("generic", ObjectConforming + "struct Leaf<T>: Base\n    public let t: T\n    public init(t: T) : base() => self.t = t@move\nfunc run() -> i32\n    let x = Leaf.init(1)@obj\n    return call(x@objref)\n", "UnprovenConstraint_Kd: call(x@objref)")]
    [InlineData("generic-owned", ObjectConforming + "struct Leaf<T is Owned>: Base\n    public let t: T\n    public init(t: T) : base() => self.t = t@move\nfunc run() -> i32\n    let x = Leaf.init(1)@obj\n    return call(x@objref)\n", "")]
    [InlineData("generic-declared", ObjectBase + "struct Leaf<T>: Base\n    Self is Reader\n    public let t: T\n    public init(t: T) : base() => self.t = t@move\n", "UnprovenConstraint_Kd: Self is Reader")]
    [InlineData("generic-when", ObjectBase + "struct Leaf<T>: Base\n    Self is Reader when T is Owned\n    public let t: T\n    public init(t: T) : base() => self.t = t@move\nfunc run() -> i32\n    let x = Leaf.init(1)@obj\n    return call(x@objref)\n", "")]
    [InlineData("generic-middle", ObjectConforming + "open struct Middle<T>: Base\n    public let t: T\n    public init(t: T) : base() => self.t = t@move\nstruct Leaf: Middle<i32>\n    public init() : base(1) => ()\nfunc run() -> i32\n    let x = Leaf.init()@obj\n    return call(x@objref)\n", "UnprovenConstraint_Kd: call(x@objref)")]
    [InlineData("other-self", "contract Pairs: ObjectPayload\n    func with(self: objref/Self, other: objref/Self) -> i32\nopen struct Base\n    Self is Pairs\n    public init() => ()\n    public func with(self: objref/Self, other: objref/Self) -> i32 => 1\nstruct Leaf: Base\n    public init() => ()\nfunc use<T is Pairs>(value: objref/T) -> i32\n    return value.with(value)\nfunc run() -> i32\n    let x = Leaf.init()@obj\n    return use(x@objref)\n", "NoApplicableOverload_Kd: use(x@objref)")]
    [InlineData("refuted-when", "contract Named\nstruct Shelf\n    public init() => ()\nopen struct Table<R>\n    Self is Reader when R is Named\n        public func score(self: objref/Self) -> i32 => 1\n    public init() => ()\nstruct Leaf: Table<Shelf>\n    public init() : base() => ()\nstruct Twig<R is not Named>: Table<R>\n    public init() : base() => ()\n", "")]
    [InlineData("contradicted-when", "contract Named\nopen struct Table<R>\n    Self is Reader when R is i32\n        public func score(self: objref/Self) -> i32 => 1\n    public init() => ()\nstruct Leaf<R is Named and Owned>: Table<R>\n    public init() : base() => ()\n", "")]
    [InlineData("contradicted-part", "open struct Table<R>\n    Self is Reader when R is Option<i32>\n        public func score(self: objref/Self) -> i32 => 1\n    public init() => ()\nstruct Leaf<V is (not i32) and Owned>: Table<Option<V>>\n    public init() : base() => ()\n", "")]
    [InlineData("contradicted-parent", "contract Named\ncontract Kept: Reader, Owned\nopen struct Table<R>\n    Self is Kept when R is i32\n        public func score(self: objref/Self) -> i32 => 1\n    public init() => ()\nstruct Leaf<R is Named and Owned>: Table<R>\n    public init() : base() => ()\n", "")]
    [InlineData("circle", ObjectConforming + ObjectShelf + "struct Leaf: Base\n    public var leaves: Shelf<Leaf>\n    public init() : base() => self.leaves = Shelf<Leaf>.init()\nfunc run() -> i32\n    let x = Leaf.init()@obj\n    return call(x@objref)\n", "")]
    [InlineData("circle-two", ObjectConforming + ObjectShelf + "struct Leaf: Base\n    public var leaves: Shelf<Twig>\n    public init() : base() => self.leaves = Shelf<Twig>.init()\nstruct Twig: Base\n    public var leaves: Shelf<Leaf>\n    public init() : base() => self.leaves = Shelf<Leaf>.init()\nfunc run() -> i32\n    let x = Leaf.init()@obj\n    return call(x@objref)\n", "")]
    [InlineData("circle-declared", ObjectBase + ObjectShelf + "struct Leaf: Base\n    Self is Reader\n    public var leaves: Shelf<Leaf>\n    public init() : base() => self.leaves = Shelf<Leaf>.init()\nfunc run() -> i32\n    let x = Leaf.init()@obj\n    return call(x@objref)\n", "")]
    [InlineData("circle-none", ObjectConforming + ObjectShelf + "struct Tile<U>: Base\n    public let u: U\n    public init(u: U) : base() => self.u = u@move\nstruct Leaf: Base\n    public var leaves: Shelf<Tile<i32>>\n    public init() : base() => self.leaves = Shelf<Tile<i32>>.init()\nfunc run() -> i32\n    let x = Leaf.init()@obj\n    return call(x@objref)\n", "UnprovenConstraint_Kd: var leaves: Shelf<Tile<i32>> | UnprovenConstraint_Kd: Shelf<Tile<i32>> | UnprovenConstraint_Kd: Shelf<Tile<i32>> | UnprovenConstraint_Kd: Shelf<Tile<i32>>.init()")]
    [InlineData("circle-borrowed", ObjectConforming + ObjectShelf + "struct Leaf {origin a}: Base\n    public let r: ref{a}/i32\n    public let leaves: Option<rc/Shelf<Leaf{a}>>\n    public init(r: ref{a}/i32) : base()\n        self.r = r\n        self.leaves = .None\n", "UnprovenConstraint_Kd: let leaves: Option<rc/Shelf<Leaf{a}>> | UnprovenConstraint_Kd: Shelf<Leaf{a}>")]
    [InlineData("circle-kept", "contract Kept: ObjectPayload, Owned\n    func get(self: objref/Self) -> i32\nopen struct Root\n    Self is Kept\n    public init() => ()\n    public func get(self: objref/Self) -> i32 => 1\nstruct Rack<T is Kept>\n    public var items: Array<obj/T>\n    public init() => self.items = []\nstruct Leaf: Root\n    public var leaves: Rack<Leaf>\n    public init() : base() => self.leaves = Rack<Leaf>.init()\nfunc use<T is Kept>(value: objref/T) -> i32\n    return value.get()\nfunc run() -> i32\n    let x = Leaf.init()@obj\n    return use(x@objref)\n", "")]
    [InlineData("circle-sent", SentCircle + "i32>\n", "")]
    [InlineData("circle-sent-rc", SentCircle + "rc/i32>\n", "UnsatisfiedConstraint_Kd: Self is Sent | UnsatisfiedConstraint_Kd: let right: Crate<Right> | UnsatisfiedConstraint_Kd: Crate<Right> | NoApplicableOverload_Kd: Crate<Right>.init() | UnsatisfiedConstraint_Kd: Self is Sent | UnsatisfiedConstraint_Kd: let left: Crate<Left> | UnsatisfiedConstraint_Kd: Crate<Left> | NoApplicableOverload_Kd: Crate<Left>.init()")]
    public void AnInheritedObjectReceiverNeedsAnOwnedType(string form, string program, string records)
    {
        var source = ObjectReader + program;
        var actual = string.Join(" | ", DiagnosticCorpus.Check(source, "Library").Diagnostics.Select(x => $"{x.Code}: {source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}"));
        Assert.True(records == actual, $"{form}: {actual}");
    }

    // SPEC 8.3.2, 8.3.3 Limits, 12.7, 23.1.1, 23.1.2 (G1585's guards): a judgment that depends on a conformance's limit (PLAN G156) alone is that limit's one
    // record (g-occ-v, a reader inside a check; g-occ-or-r, a disjunction whose other operand is Refuted), and an exact refutation beside it
    // decides (g-occ-a-i, a refinement over the limited ancestor, which says its own limit at the same clause; g-occ-i-rev, the reader declared first).
    [Theory]
    [InlineData("g-occ-a-i", ObjectBumps + "struct Plain\n    let x: i32\nopen struct Base\n    public var count: i32 = 1\n    public func bump(self: objuniq/Self) -> () => self.count += 1\ncontract C2x: Bumps\n    associate K is Copy\nstruct Leaf: Base\n    Self is C2x\n    associate C2x.K is Plain\n    public init() => ()\n()\n", "Unsupported_Kd: Self is C2x | UnsatisfiedConstraint_Kd: Self is C2x")]
    [InlineData("g-occ-v", ObjectBumps + "open struct Base\n    public var count: i32 = 1\n    public func bump(self: objuniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    Self is Bumps\n    public init() => ()\ncontract C2\n    associate X is Bumps\nstruct Y\n    Self is C2\n    associate C2.X is Leaf\n()\n", "Unsupported_Kd: Self is Bumps")]
    [InlineData("g-occ-or-r", ObjectBumps + "contract Marker\n    associate M is Copy\nopen struct Base\n    Self is Bumps\n    public var count: i32 = 1\n    public init() => ()\n    public func bump(self: objuniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    public init() => ()\nfunc pick<T is Bumps or Marker>(x: uniq/T) -> ()\n    ()\nvar x = Leaf.init()\npick(x@uniq)\n", "Unsupported_Kd: struct Leaf: Base")]
    [InlineData("g-occ-i-rev", ObjectBumps + "struct Plain\n    let x: i32\ncontract C2\n    associate X is Bumps\n    associate K is Copy\nstruct Y\n    Self is C2\n    associate C2.X is Leaf\n    associate C2.K is Plain\nopen struct Base\n    public var count: i32 = 1\n    public func bump(self: objuniq/Self) -> () => self.count += 1\nstruct Leaf: Base\n    Self is Bumps\n    public init() => ()\n()\n", "UnsatisfiedConstraint_Kd: Self is C2 | Unsupported_Kd: Self is Bumps")]
    [InlineData("g-denied", Bumps + "open struct Base\n    Self is Bumps\n    public init() => ()\n    public func bump(self: uniq/Self) -> () => ()\nstruct Leaf: Base\n    public init() => ()\nfunc up<T is not Bumps>(x: uniq/T) -> ()\n    ()\nvar x = Leaf.init()\nup(x@uniq)\n", "NoApplicableOverload_Kd: up(x@uniq)")] // No limit any more: proven.
    public void AConformancesLimitDecidesOnlyTheJudgmentsRestingOnIt(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 8.3.2 (the owner's O-711 (A); PLAN G1928), 8.3.3 Limits, 23.1.2 (PLAN G1930): in one conjunction, whatever its order, an operand that is Unknown by itself
    // decides before one that rests on a limit, so the check has its own record and no failing check needs the limit: the clauses of a list, a
    // conditional conformance's too, the operands of `and`, a struct's Constraints, a call's step 5 (its own clauses beside its member's conditions) and a conformance's parts. Alone, the limit is the record (`held`); a
    // disjunction rests on it, and so does the denial of a conjunction, which its operand on the limit could still prove (8.3.3's own example).
    [Theory]
    [InlineData("list-own", "func up<T is Bumps, V is Copy>(x: ref/T, v: ref/V) => ()\nfunc outer<U>(x: ref/Leaf, u: ref/U) => up(x, u)\n", "UnprovenConstraint_Kd: func outer<U>(x: ref/Leaf, u: ref/U) => up(x, u)")]
    [InlineData("list-own-turned", "func up<V is Copy, T is Bumps>(x: ref/T, v: ref/V) => ()\nfunc outer<U>(x: ref/Leaf, u: ref/U) => up(x, u)\n", "UnprovenConstraint_Kd: func outer<U>(x: ref/Leaf, u: ref/U) => up(x, u)")]
    [InlineData("list-held", "func up<T is Bumps, V is Copy>(x: ref/T, v: ref/V) => ()\nfunc outer<U is Copy>(x: ref/Leaf, u: ref/U) => up(x, u)\n", "Unsupported_Kd: struct Leaf: Base")]
    [InlineData("list-refuted", "func up<T is Bumps, V is Copy>(x: ref/T, v: ref/V) => ()\nfunc outer(x: ref/Leaf, u: ref/string) => up(x, u)\n", "NoApplicableOverload_Kd: func outer(x: ref/Leaf, u: ref/string) => up(x, u)")]
    [InlineData("and-own", "func up<T is Bumps and Marker>(x: ref/T) => ()\nfunc outer<U is Owned>(x: ref/Pair<U>) => up(x)\n", "UnprovenConstraint_Kd: func outer<U is Owned>(x: ref/Pair<U>) => up(x)")]
    [InlineData("and-own-turned", "func up<T is Marker and Bumps>(x: ref/T) => ()\nfunc outer<U is Owned>(x: ref/Pair<U>) => up(x)\n", "UnprovenConstraint_Kd: func outer<U is Owned>(x: ref/Pair<U>) => up(x)")]
    [InlineData("and-owned", "func up<T is Bumps and Owned>(x: ref/T) => ()\nfunc outer<U>(x: ref/Rack<U>) => up(x)\n", "UnprovenConstraint_Kd: func outer<U>(x: ref/Rack<U>) => up(x)")]
    [InlineData("and-owned-use", "func up<T is Bumps and Owned>(x: ref/T) => ()\nfunc outer<U>(x: ref/Rack<U>) => _ = up<Rack<U>>\n", "UnprovenConstraint_Kd: func outer<U>(x: ref/Rack<U>) => _ = up<Rack<U>>")]
    [InlineData("and-held", "func up<T is Bumps and Marker>(x: ref/T) => ()\nfunc outer<U is Owned and Copy>(x: ref/Pair<U>) => up(x)\n", "Unsupported_Kd: struct Pair<U is Owned>: Base")]
    [InlineData("not-and", "func up<T is not (Bumps and Marker)>(x: ref/T) => ()\nfunc outer<U is Owned>(x: ref/Pair<U>) => up(x)\n", "Unsupported_Kd: struct Pair<U is Owned>: Base")]
    [InlineData("not-and-turned", "func up<T is not (Marker and Bumps)>(x: ref/T) => ()\nfunc outer<U is Owned>(x: ref/Pair<U>) => up(x)\n", "Unsupported_Kd: struct Pair<U is Owned>: Base")]
    [InlineData("or-own", "func up<T is Marker or Bumps>(x: ref/T) => ()\nfunc outer<U is Owned>(x: ref/Pair<U>) => up(x)\n", "Unsupported_Kd: struct Pair<U is Owned>: Base")]
    [InlineData("or-and", "func up<T is (Marker and Bumps) or Bumps>(x: ref/T) => ()\nfunc outer<U is Owned>(x: ref/Pair<U>) => up(x)\n", "Unsupported_Kd: struct Pair<U is Owned>: Base")]
    [InlineData("or-proven", "func up<T is Bumps or Marker>(x: ref/T) => ()\nfunc outer<U is Owned and Copy>(x: ref/Pair<U>) => up(x)\n", "")]
    [InlineData("when-own", "func need<K is Both>(x: ref/K) => ()\nfunc outer<U>(x: ref/Op<Leaf, U>) => need(x)\n", "UnprovenConstraint_Kd: func outer<U>(x: ref/Op<Leaf, U>) => need(x)")]
    [InlineData("when-denied", "func need<K is not Both>(x: ref/K) => ()\nfunc outer<U>(x: ref/Op<Leaf, U>) => need(x)\n", "Unsupported_Kd: struct Leaf: Base")]
    [InlineData("member-own", "func outer<U>(o: ref/Shown<U>, x: ref/Leaf) => o.show(x)\n", "UnprovenConstraint_Kd: func outer<U>(o: ref/Shown<U>, x: ref/Leaf) => o.show(x)")]
    [InlineData("member-held", "func outer<U is Copy>(o: ref/Shown<U>, x: ref/Leaf) => o.show(x)\n", "Unsupported_Kd: struct Leaf: Base")]
    [InlineData("type-own", "struct Box<T is Bumps, V is Copy>\n    public init() => ()\nfunc outer<U>(x: ref/Box<Leaf, U>) => ()\n", "UnprovenConstraint_Kd: func outer<U>(x: ref/Box<Leaf, U>) => ()")]
    [InlineData("part-own", "struct Y<U>\n    Self is Two\n    associate Two.A is Leaf\n    associate Two.B is U\n", "UnprovenConstraint_Kd: Self is Two")]
    [InlineData("part-own-turned", "struct Y<U>\n    Self is Two\n    associate Two.B is U\n    associate Two.A is Leaf\n", "UnprovenConstraint_Kd: Self is Two")]
    [InlineData("part-held", "struct Y<U is Copy>\n    Self is Two\n    associate Two.A is Leaf\n    associate Two.B is U\n", "Unsupported_Kd: struct Leaf: Base")]
    public void AnOperandThatIsUnknownByItselfDecidesBeforeALimit(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, LimitedHeirs + program + "()\n", records);

    // SPEC 8.3.2, 8.3.3 Limits, 8.6.2, 8.8.2, 13.4.1, 23.1.2 (PLAN G1930): so do the parts that a proof joins by itself: a path's definition and its `when`
    // condition (the base's or the heir's clause), what an heir's conformance inherits (the Contract's other parents, in both orders) and the parts of a composed
    // comparison. With `objref`, which is no limit, each program has the same unproven requirement alone, and its twin is accepted (`shared`).
    [Theory]
    [InlineData("when-own", Sheets + "struct Page<V is Owned>: Sheet<V>\n    public init() => ()\nfunc wipe<U is Owned>(x: objuniq/Page<U>) => clear(x)\n", "UnprovenConstraint_Kd: func wipe", "UnprovenConstraint_Kd: func wipe")]
    [InlineData("when-held", Sheets + "struct Page<V is Owned>: Sheet<V>\n    public init() => ()\nfunc wipe<U is Owned and Copy>(x: objuniq/Page<U>) => clear(x)\n", "Unsupported_Kd: struct Page", "")]
    [InlineData("when-heir-own", Plain + "struct Page<V is Owned>: Plain\n    Self is Bumps when V is Copy\n    public init() => ()\nfunc wipe<U is Owned>(x: objuniq/Page<U>) => clear(x)\n", "Unsupported_Kd: Self is Bumps when V is Copy | UnprovenConstraint_Kd: func wipe", "UnprovenConstraint_Kd: func wipe")]
    [InlineData("when-heir-held", Plain + "struct Page<V is Owned>: Plain\n    Self is Bumps when V is Copy\n    public init() => ()\nfunc wipe<U is Owned and Copy>(x: objuniq/Page<U>) => clear(x)\n", "Unsupported_Kd: Self is Bumps when V is Copy", "")]
    [InlineData("parent-own", "contract Moves: Bumps, Transferable\n" + Moved + "struct Page<V is Owned>: Desk\n" + Held + "func wipe<U is Owned>(x: objuniq/Page<U>) => send(x)\n", "UnprovenConstraint_Kd: func wipe", "UnprovenConstraint_Kd: func wipe")]
    [InlineData("parent-own-turned", "contract Moves: Transferable, Bumps\n" + Moved + "struct Page<V is Owned>: Desk\n" + Held + "func wipe<U is Owned>(x: objuniq/Page<U>) => send(x)\n", "UnprovenConstraint_Kd: func wipe", "UnprovenConstraint_Kd: func wipe")]
    [InlineData("parent-held", "contract Moves: Bumps, Transferable\n" + Moved + "struct Page<V is Owned and Transferable>: Desk\n" + Held + "func wipe<U is Owned and Transferable>(x: objuniq/Page<U>) => send(x)\n", "Unsupported_Kd: struct Page", "")]
    [InlineData("requirement-own", "contract Moves: ObjectPayload, Transferable\n    func bump(self: objuniq/Self) -> ()\n" + Moved + "struct Page<V is Owned>: Desk\n" + Held + "func wipe<U is Owned>(x: objuniq/Page<U>) => send(x)\n", "UnprovenConstraint_Kd: func wipe", "UnprovenConstraint_Kd: func wipe")]
    [InlineData("compared-own", Signs + "func outer<U>(x: ref/(Sign<Leaf>, U)) => same(x)\n", "UnprovenConstraint_Kd: func outer", "UnprovenConstraint_Kd: func outer")]
    [InlineData("compared-own-turned", Signs + "func outer<U>(x: ref/(U, Sign<Leaf>)) => same(x)\n", "UnprovenConstraint_Kd: func outer", "UnprovenConstraint_Kd: func outer")]
    [InlineData("compared-own-nested", Signs + "func outer<U>(x: ref/((Sign<Leaf>, i32), (Sign<Leaf>, i32), U)) => same(x)\n", "UnprovenConstraint_Kd: func outer", "UnprovenConstraint_Kd: func outer")]
    [InlineData("compared-held", Signs + "func outer<U is Equatable>(x: ref/((Sign<Leaf>, U), (Sign<Leaf>, U))) => same(x)\n", "Unsupported_Kd: struct Leaf: Base", "")]
    public void APartOfAPathsProofThatIsUnknownByItselfDecidesBeforeALimit(string form, string program, string records, string shared)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, LimitedHeirs + program + "()\n", Whole(records));
        CompilationTestHelper.AssertRecordsAtLines(form + "-shared", (LimitedHeirs + program + "()\n").Replace("objuniq", "objref", StringComparison.Ordinal), Whole(shared).Replace("objuniq", "objref", StringComparison.Ordinal));

        // A record names its whole line; the rows name the line's head.
        string Whole(string heads) => string.Join(" | ", heads.Split(" | ").Select(x => x.IndexOf(": ", StringComparison.Ordinal) is var at and >= 0 ? x[..(at + 2)] + program.Split('\n').Concat(LimitedHeirs.Split('\n')).First(y => y.Trim().StartsWith(x[(at + 2)..], StringComparison.Ordinal)).Trim() : x));
    }

    // SPEC 8.6.2, 23.1.2: an heir whose base names no Type, because a projection in it rests on a broken conformance, rests on that conformance's record, and so does
    // what asks the heir's conformance; a condition on another argument fails by itself. With the conformance mended, each program but `own` is accepted.
    [Theory]
    [InlineData("plain", "open struct B<T>\n    Self is V\n    public func f(self: ref/Self) -> i32 => 1\nstruct H: B<A.(IO).I>\n    public let q: i32\nfunc g(h: ref/H) -> i32 => need(h)\n", "")]
    [InlineData("when", "open struct B<T>\n    Self is V when T is Copy\n        public func f(self: ref/Self) -> i32 => 1\nstruct H: B<A.(IO).I>\n    public let q: i32\nfunc g(h: ref/H) -> i32 => need(h)\n", "")]
    [InlineData("through", "open struct B<T>\n    Self is V\n    public func f(self: ref/Self) -> i32 => 1\nopen struct M<T>: B<T>\n    public let p: i32\nstruct H: M<A.(IO).I>\n    public let q: i32\nfunc g(h: ref/H) -> i32 => need(h)\n", "")]
    [InlineData("held", "open struct B<T, W>\n    Self is V when W is Copy\n        public func f(self: ref/Self) -> i32 => 1\nstruct H<W>: B<A.(IO).I, W>\n    public let q: i32\nfunc g<W is Copy>(h: ref/H<W>) -> i32 => need(h)\n", "")]
    [InlineData("own", "open struct B<T, W>\n    Self is V when W is Copy\n        public func f(self: ref/Self) -> i32 => 1\nstruct H<W>: B<A.(IO).I, W>\n    public let q: i32\nfunc g<W>(h: ref/H<W>) -> i32 => need(h)\n", "UnprovenConstraint_Kd: func g<W>(h: ref/H<W>) -> i32 => need(h)")]
    public void AnHeirOfABaseThatNamesNoTypeRestsOnTheRecordThatSaysSo(string form, string program, string own)
    {
        const string Needs = "contract IO\n    associate I\n    func i(self: ref/Self) -> Self.I\ncontract V\n    func f(self: ref/Self) -> i32\nfunc need<Z is V>(z: ref/Z) -> i32 => 0\nstruct A\n    Self is IO\n";
        CompilationTestHelper.AssertRecordsAtLines(form, Needs + program + "()\n", string.Join(" | ", new[] { "MissingContractImplementation_Kd: Self is IO", own }.Where(x => x.Length != 0)));
        CompilationTestHelper.AssertRecordsAtLines(form + "-mended", Needs + "    public func i(self: ref/Self) -> i32 => 1\n" + program + "()\n", own);
    }

    [Fact]
    public void MultipleLevelsRetainGenericWitnessesAndFunctionValues()
        => ScalarEmissionTest.EmitFixture("InheritedConformanceArithmetic", Arithmetic + "\nfunc items<T is Addable<i32> and Owned>(value: ref/T) -> i32\n    T.(Addable<i32>).Output is i32\n    let item = T.added\n    let erased: (ref/T, ref/i32) -> i32 = T.added\n    return item(value, 2) + invoke(item, value) + erased(value, 2)\nrequire items(value) == 126 else => $abort(\"inherited item\")", string.Empty);

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void InheritedMappingsReuseStorage()
    {
        var c = MinimalEmissionTest.Analyze(Arithmetic);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid);
    }

    // An heir's line is given to its conformance by the relation of two references, which a warm rebind asks again without storage.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(Keyed + "struct Short: Row\n    associate Indexed<i32>.Element is string\n    public init(): base() => ()\n")]
    [InlineData(CopiedByKey + "    associate Indexed<i32>.Element is T and Copy\n")]
    public void AnHeirsLineReusesStorage(string source)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        var valid = c.Bind().IsComplete;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid);
    }

    [Fact]
    public void InheritedConformancesRetainArithmeticAndHeaderTypes()
    {
        var program = Arithmetic + "\nfunc answer() -> Derived.(Addable<i32>).Output => 42\nrequire answer() == 42 else => $abort(\"associated header\")";
        ScalarEmissionTest.EmitFixture("InheritedConformanceHeader", program, string.Empty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFailedSelfDependentPathDoesNotInvalidateTheDerivedDeclaration(bool requireConformance)
    {
        const string Types = "contract C\n    func same(self: ref/Self, other: ref/Self) -> bool\nopen struct Base\n    Self is C\n    public init() => ()\n    public func same(self: ref/Self, other: ref/Self) -> bool => true\nstruct Derived: Base\n    public init() : base() => ()\n";
        var source = Types + (requireConformance ? "func use<T is C>(value: ref/T)\n    ()\nlet value = Derived.init()\nuse(value)" : "let value = Derived.init()");
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.Equal(!requireConformance, c.Bind().IsComplete);
        var derived = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().Single(x => x.Name == "Derived");
        Assert.NotEqual(BindingState.Invalid, derived.StateOf());
        if (requireConformance)
        {
            var result = DiagnosticCorpus.Check(source);
            var error = Assert.Single(result.Diagnostics);
            Assert.Equal(nameof(DiagnosticCode.NoApplicableOverload_Kd), error.Code);
            Assert.Equal("use(value)", source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
            Assert.Contains("Base.same keeps Base as Self", error.Note, StringComparison.Ordinal);
            Assert.Contains("input signature does not match Self = Derived", error.Note, StringComparison.Ordinal);
            var console = new DiagnosticContractTest.DiagnosticConsole();
            new Kimigayo(console).Render(new(result.Diagnostics, result.Sources), string.Empty);
            Assert.Contains("Base.same keeps Base as Self", console.Text, StringComparison.Ordinal);
            var identity = SourceIdentity.FromPath(result.Sources[error.Source].Path);
            var sent = Assert.Single(DiagnosticPlacement.Place(result, [identity], identity, true)[identity]);
            Assert.Equal(error.Display!.Range, sent.Range);
            Assert.Contains("Base.same keeps Base as Self", sent.Message, StringComparison.Ordinal);
            var independent = DiagnosticCorpus.Check(source + "\nlet bad: bool = 1");
            Assert.Equal(2, independent.Diagnostics.Length);
            Assert.Contains(independent.Diagnostics, x => x.Code == nameof(DiagnosticCode.TypeMismatch_Kd));
            Assert.Contains(independent.Diagnostics, x => x.Code == nameof(DiagnosticCode.NoApplicableOverload_Kd) && x.Note!.Contains("Base.same keeps Base as Self", StringComparison.Ordinal));
        }
    }

    // SPEC 8.6.2, 23.3 (PLAN G1386): a refuted clause names the retained implementation of the conformance its proof selected, however the
    // base spells the Contract reference: over a concrete (ri1) or generic base argument (ri1g), or under a premise (ri1p); a condition of a
    // conditional conformance is a clause as any other (ri1w; SPEC 8.8.2); a clause the conformance does not answer names none (ri1n).
    [Theory]
    [InlineData("ri1", "struct Derived: Base<SrcI>\n", "i32", "let value = Derived.init()\nuse(value)", true)]
    [InlineData("ri1g", "struct Derived<X is HasItem>: Base<X>\n", "i32", "let value = Derived<SrcI>.init()\nuse(value)", true)]
    [InlineData("ri1p", "struct Derived<X is HasItem>: Base<X>\n", "i32", "func g<X is HasItem>(value: ref/Derived<X>)\n    X.(HasItem).Item is i32\n    use(value)\npublic func main() => ()", true)]
    [InlineData("ri1w", "contract Go\n    func go(self: ref/Self) -> i32\nstruct S<F>\n    public init() => ()\n    Self is Go when F is C<i32>\n        public func go(self: ref/Self) -> i32 => 1\nfunc wrap<F>(f: ref/F) -> S<F> => S<F>.init()\nstruct Derived: Base<SrcI>\n", "i32", "let value = Derived.init()\nlet n = wrap(value@ref).go()", true)]
    [InlineData("ri1n", "struct Derived: Base<SrcI>\n", "i64", "let value = Derived.init()\nuse(value)", false)]
    public void ARefutedClauseNamesTheRetainedImplementationOfItsSelectedConformance(string form, string derived, string argument, string use, bool retained)
    {
        const string Types = "contract HasItem\n    associate Item\nstruct SrcI\n    Self is HasItem\n    associate HasItem.Item is i32\n    public init() => ()\ncontract C<E>\n    func same(self: ref/Self, other: ref/Self) -> bool\nopen struct Base<S is HasItem>\n    Self is C<S.(HasItem).Item>\n    public init() => ()\n    public func same(self: ref/Self, other: ref/Self) -> bool => true\n";
        var source = Types + derived + "    public init() : base() => ()\nfunc use<T is C<" + argument + ">>(value: ref/T)\n    ()\n" + use;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.NoApplicableOverload_Kd), error.Code);
        Assert.True(retained == error.Note!.Contains("The retained implementation Base.same keeps Base as Self", StringComparison.Ordinal), form + ": " + error.Note);
    }

    [Theory]
    [InlineData("i32", true)]
    [InlineData("string", false)]
    public void InheritedConditionsKeepTheirBaseSubstitution(string argument, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func read(self: ref/Self) -> i32\nopen struct Base<T>\n    Self is C when T is Copy\n    public func read(self: ref/Self) -> i32 => 42\nstruct Derived<T>: Base<T>\nfunc use<T is C>(value: ref/T)\n    ()\nfunc test(value: ref/Derived<" + argument + ">) => use(value)");
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RefinementDoesNotInheritCopyWithoutTheDerivedOptIn(bool optIn)
    {
        var c = CompilationTestHelper.ParseSuccess("contract C: Copy\nopen struct Base\n    Self is Copy\n    Self is C\nstruct Derived: Base\n" + (optIn ? "    Self is Copy\n" : string.Empty) + "func use<T is C>(value: ref/T)\n    ()\nfunc test(value: ref/Derived) => use(value)");
        Assert.Equal(optIn, c.Bind().IsComplete);
    }

    [Theory]
    [InlineData("i32", true)]
    [InlineData("string", false)]
    public void ExplicitAndInheritedAssociatedBindingsMustAgree(string associated, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate E\nopen struct Base\n    Self is C\n    associate E is i32\nstruct Derived: Base\n    Self is C\n    associate E is " + associated);
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    // SPEC 8.6.2, 8.5.1: an heir's `associate` line about a binding that it inherits only checks it: the binding must satisfy all of the line under the inherited
    // conformance's conditions. A line that does not hold is one record at the line, whatever uses the heir.
    [Theory]
    [InlineData(Books + "struct Old: Books\n    associate Shelf.Entry is string\n" + OldBooks, "")]
    [InlineData(Books + "struct Old: Books\n    associate Shelf.Entry is Equatable\n" + OldBooks, "")]
    [InlineData(Books + "struct Old: Books\n    associate Shelf.Entry is string or i32\n" + OldBooks, "")]
    [InlineData(Books + "struct Old: Books\n    associate Shelf.Entry is i32\n" + OldBooks, "UnsatisfiedConstraint_Kd Shelf.Entry is i32")]
    [InlineData(Books + "struct Old: Books\n    associate Shelf.Entry is Copy\n" + OldBooks, "UnsatisfiedConstraint_Kd Shelf.Entry is Copy")]
    [InlineData(Books + "struct Old: Books\n    associate Shelf.Entry is string and Copy\n" + OldBooks, "UnsatisfiedConstraint_Kd Shelf.Entry is string and Copy")]
    [InlineData(Books + "open struct Old: Books\n    associate Shelf.Entry is i32\n" + OldBooks + "struct Older: Old\n    associate Shelf.Entry is Copy\n    public init(): base() => ()\n", "UnsatisfiedConstraint_Kd Shelf.Entry is i32|UnsatisfiedConstraint_Kd Shelf.Entry is Copy")]
    [InlineData(BoxOfOne + "    associate Shelf.Entry is T\n" + OldBox, "")]
    [InlineData(BoxOfOne + "    associate Shelf.Entry is Copy\n" + OldBox, "")]
    [InlineData(BoxOfOne + "    associate Shelf.Entry is i32\n" + OldBox, "UnprovenConstraint_Kd Shelf.Entry is i32")]
    // A Function Type is the same by other Names (8.2.3), not where it lends another input.
    [InlineData(Entry + "open struct Base\n    Self is Shelf\n    associate Shelf.Entry is {origin a} (ref/Array<ref{a}/i32>) -> ref{a}/i32\nstruct Old: Base\n    associate Shelf.Entry is {origin k} (all: ref/Array<ref{k}/i32>) -> ref{k}/i32\n", "")]
    [InlineData(Entry + "open struct Base\n    Self is Shelf\n    associate Shelf.Entry is (p: ref/i32) -> ref{p}/i32\nstruct Old: Base\n    associate Shelf.Entry is (first: ref/i32) -> ref{first}/i32\n", "")]
    [InlineData(Entry + "open struct Base\n    Self is Shelf\n    associate Shelf.Entry is (p: ref/i32, q: ref/i32) -> ref{p}/i32\nstruct Old: Base\n    associate Shelf.Entry is (p: ref/i32, q: ref/i32) -> ref{q}/i32\n", "UnsatisfiedConstraint_Kd Shelf.Entry is (p: ref/i32, q: ref/i32) -> ref{q}/i32")]
    // Two inherited paths to one Contract are one conformance: one record.
    [InlineData(Entry + BaseTwice + "struct Old: Base\n    associate Shelf.Entry is string\n", "")]
    [InlineData(Entry + BaseTwice + "struct Old: Base\n    associate Shelf.Entry is i32\n", "UnsatisfiedConstraint_Kd Shelf.Entry is i32")]
    // The heir declares a conformance to another bound reference, so this line speaks of the inherited one.
    [InlineData(Indexed + "    associate Indexed<i32>.Element is string\n", "")]
    [InlineData(Indexed + "    associate Indexed<i32>.Element is i64\n", "UnsatisfiedConstraint_Kd Indexed<i32>.Element is i64")]
    // SPEC 8.6.1: Row's key is an i32, so Indexed<Self.(HasKey).Key> and Indexed<i32> are one reference: the line is of the conformance to it, in either spelling, the one that the heir
    // declares (Copy is its condition's) or else the one that it inherits, and a false line is one record: at the line, or at the conformance declared.
    [InlineData(Keyed + "struct Short: Row\n    associate Indexed<i32>.Element is string\n    public init(): base() => ()\n", "")]
    [InlineData(Keyed + "struct Short: Row\n    associate Indexed<i32>.Element is i64\n    public init(): base() => ()\n", "UnsatisfiedConstraint_Kd Indexed<i32>.Element is i64")]
    [InlineData(Keyed + "struct Short: Row\n    associate Indexed<Self.(HasKey).Key>.Element is i64\n    public init(): base() => ()\n", "UnsatisfiedConstraint_Kd Indexed<Self.(HasKey).Key>.Element is i64")]
    [InlineData(CopiedByKey + "    associate Indexed<i32>.Element is T and Copy\n", "")]
    [InlineData(CopiedByKey + "    associate Indexed<i32>.Element is T and Equatable\n", "UnprovenConstraint_Kd Self is CopyIndexed<Self.(HasKey).Key>")]
    // The inherited conformance's condition gives Copy, and nothing gives Equatable.
    [InlineData(BoxWhenCopy + "struct Old<T>: Box<T>\n    associate Shelf.Entry is Copy\n    public init(): base() => ()\n", "")]
    [InlineData(BoxWhenCopy + "struct Old<T>: Box<T>\n    associate Shelf.Entry is Equatable\n    public init(): base() => ()\n", "UnprovenConstraint_Kd Shelf.Entry is Equatable")]
    // The heir does not inherit the conformance, by the base's condition or by its mapping (`other: ref/Self`), so its line is an error.
    [InlineData(BoxWhenCopy + "struct Old: Box<string>\n    associate Shelf.Entry is string\n    public init(): base() => ()\n", "UnsatisfiedConstraint_Kd Shelf.Entry is string")]
    [InlineData(Shape + "struct Circle: Shape\n    public init(): base() => ()\n", "")]
    [InlineData(Shape + "struct Circle: Shape\n    associate Same.Key is i32\n    public init(): base() => ()\n", "UnsatisfiedConstraint_Kd Same.Key is i32")]
    public void AnHeirsLineChecksTheBindingThatItInherits(string source, string records) => Assert.Equal(records, Records(source));

    // SPEC 8.2.3, 8.6.2, 8.8.2 (PLAN G695): an inherited path whose condition is an identity premise is verified with its Self normalized
    // in its conformance scope, as a declared path is: it is available at an heir, two heirs down, and through a base clause's Type
    // argument; where the condition is refuted the use has no conformance, and no record names a Self mismatch.
    [Theory]
    [InlineData("", "T1<Option<i32>>", "clean")]
    [InlineData("open struct T2<Z> : T1<Z>\n", "T2<Option<i32>>", "clean")]
    [InlineData("open struct T2<Z> : T1<Option<Z>>\n", "T2<i32>", "clean")]
    [InlineData("", "T1<i64>", "1*NoApplicableOverload_Kd")]
    [InlineData("open struct T2<Z> : T1<Z>\n", "T2<i64>", "1*NoApplicableOverload_Kd")]
    public void AnInheritedPathUnderAnIdentityConditionIsAvailable(string heir, string use, string records)
    {
        var source = IdentityBase + "open struct T1<Y> : T0<Y>\n" + heir + "func t(v: ref/" + use + ") => use(v)\n";
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));
        Assert.DoesNotContain(DiagnosticCorpus.Check(source, "Library").Diagnostics, static x => x.Note?.Contains("as Self", StringComparison.Ordinal) == true);
    }

    // SPEC 8.9.2 (PLAN G695): the heir's own path meets the inherited identity path at Y = Option<i32>, so their bindings of E must
    // agree: Option<i64> is rejected at both declarations whatever the use, Option<i32> agrees.
    [Theory]
    [InlineData("Option<i64>", "T1<i64>", 2)]
    [InlineData("Option<i64>", "T1<Option<i32>>", 2)]
    [InlineData("Option<i32>", "T1<i64>", 0)]
    [InlineData("Option<i32>", "T1<Option<i32>>", 0)]
    public void AnInheritedIdentityPathMustAgreeWithTheHeirsOwnPath(string associated, string use, int disagreements)
    {
        var records = Records(IdentityBase + "open struct T1<Y> : T0<Y>\n    Self is C when Y is Copy\n        associate C.E is " + associated + "\nfunc t(v: ref/" + use + ") => use(v)\n").Split('|');
        Assert.Equal(disagreements, records.Count(static x => x == "IncompatibleContractImplementation_Kd Self is C"));
        Assert.True(disagreements != 0 || records is [""], string.Join('|', records));
    }

    // SPEC 8.2.3, 8.9.2 (PLAN G695): an heir inherits two paths of one Contract, T0's own and the one under C2, which meet where T0's do
    // (X = Option<W>, W Copy); their agreement is judged under both paths' premises whichever T0 declares first, so the heir is accepted
    // with or without a use, and a source whose paths disagree is rejected at its two declarations once.
    [Theory]
    [InlineData(false, "X", "", 0)]
    [InlineData(true, "X", "", 0)]
    [InlineData(false, "X", TwoPathUses, 0)]
    [InlineData(true, "X", TwoPathUses, 0)]
    [InlineData(false, "W", "", 2)]
    [InlineData(true, "W", TwoPathUses, 2)]
    public void TwoInheritedPathsOfOneContractAgreeInEitherOrder(bool swapped, string associated, string uses, int disagreements)
    {
        var refined = "    Self is C2 when X is Copy\n        associate C.E is " + associated + "\n";
        var source = TwoPathBase + (swapped ? refined + TwoPathDirect : TwoPathDirect + refined) + "open struct T1<A, B> : T0<A, B>\n" + uses;
        var records = Records(source).Split('|');
        Assert.Equal(disagreements, records.Count(static x => x.StartsWith("IncompatibleContractImplementation_Kd Self is C", StringComparison.Ordinal)));
        Assert.True(disagreements != 0 || records is [""], string.Join('|', records));
    }

    // SPEC 9.5 (PLAN G602; the owner's O-120 (a)): a projection T.(C).X in a struct's base clause is an unresolvable dependency cycle when
    // T is the struct or derives from it, with any Type arguments: B: A, B with its own HasBase, A itself and B<T>: A<i32>, each in both
    // declaration orders. CyclicBinding_Kd at the projection; its count is not pinned (DECISIONS Q13: the member walk's
    // second record at the same span is PLAN G602b's).
    [Theory]
    [InlineData(CycleA, CycleB + "func f(b: ref/B) -> i32 => b.r()\n", "B.(HasBase).Parent")]
    [InlineData(CycleA, "open struct B: A\n    Self is HasBase\n    associate HasBase.Parent is Root\n    public init(): base() => ()\nfunc f(b: ref/B) -> i32 => b.r()\n", "B.(HasBase).Parent")]
    [InlineData("open struct A: Shell<A.(HasBase).Parent>\n    Self is HasBase\n    associate HasBase.Parent is Root\n    public init(): base() => ()\n", "func f(a: ref/A) -> i32 => a.r()\n", "A.(HasBase).Parent")]
    [InlineData("open struct A<T>: Shell<B<T>.(HasBase).Parent>\n    Self is HasBase\n    associate HasBase.Parent is Root\n    public init(): base() => ()\n", "open struct B<T>: A<i32>\n    public init(): base() => ()\nfunc f(b: ref/B<u8>) -> i32 => b.r()\n", "B<T>.(HasBase).Parent")]
    public void AProjectionInABaseClauseWhoseSubjectDerivesFromTheStructIsACycle(string first, string second, string projection)
    {
        Assert.Contains($"CyclicBinding_Kd {projection}", Records(CycleHead + first + second).Split('|'));
        Assert.Contains($"CyclicBinding_Kd {projection}", Records(CycleHead + second + first).Split('|'));
    }

    // SPEC 9.5, 8.6.2, 8.3.3 Recursion (PLAN G4057): an associated Type that a struct inherits is its base's binding under the base clause, so clauses may make it of
    // itself. It names no Type then: one CyclicBinding_Kd for each ring, at the base clause that gives the binding first read.
    [Theory]
    [InlineData(ItemHead + "struct A : Shell<B.(Shape).Item>\n    public init(): base() => ()\nstruct B : Shell<A.(Shape).Item>\n    public init(): base() => ()\n", "CyclicBinding_Kd Shell<B.(Shape).Item>")] // two
    [InlineData(ItemHead + "struct A : Shell<B.(Shape).Item>\n    public init(): base() => ()\nstruct B : Shell<C.(Shape).Item>\n    public init(): base() => ()\nstruct C : Shell<A.(Shape).Item>\n    public init(): base() => ()\n", "CyclicBinding_Kd Shell<B.(Shape).Item>")] // three
    [InlineData(ItemHead + "struct A : Shell<ref{static}/B.(Shape).Item>\n    public init(): base() => ()\nstruct B : Shell<ref{static}/A.(Shape).Item>\n    public init(): base() => ()\n", "CyclicBinding_Kd Shell<ref{static}/B.(Shape).Item>")] // through a borrow, which stores nothing inline
    [InlineData(ItemHead + "struct A<T> : Shell<B<Option<T>>.(Shape).Item>\n    public init(): base() => ()\nstruct B<T> : Shell<A<Option<T>>.(Shape).Item>\n    public init(): base() => ()\n", "CyclicBinding_Kd Shell<B<Option<T>>.(Shape).Item>")] // of generic heirs, whose Types grow
    [InlineData(ItemHead + "open struct W<T>: Shell<T>\n    public init(): base() => ()\nstruct A : W<B.(Shape).Item>\n    public init(): base() => ()\nstruct B : W<A.(Shape).Item>\n    public init(): base() => ()\n", "CyclicBinding_Kd W<B.(Shape).Item>")] // two layers of bases down
    [InlineData("contract Shape\n    associate Item\nopen struct Shell<T, U>\n    Self is Shape\n    associate Item is T\n    public init() => ()\nstruct A : Shell<B.(Shape).Item, B.(Shape).Item>\n    public init(): base() => ()\nstruct B : Shell<A.(Shape).Item, A.(Shape).Item>\n    public init(): base() => ()\n", "CyclicBinding_Kd Shell<B.(Shape).Item, B.(Shape).Item>")] // one binding for two arguments
    [InlineData(ItemHead + "struct A : Shell<B.(Shape).Item>\n    public init(): base() => ()\nstruct B : Shell<A.(Shape).Item>\n    public init(): base() => ()\nstruct C : Shell<D.(Shape).Item>\n    public init(): base() => ()\nstruct D : Shell<C.(Shape).Item>\n    public init(): base() => ()\n", "CyclicBinding_Kd Shell<B.(Shape).Item>|CyclicBinding_Kd Shell<D.(Shape).Item>")] // one record for each
    [InlineData("contract Shape\n    associate Item\n    func make(self: ref/Self) -> Self.Item\nopen struct Shell<T>\n    Self is Shape\n    public init() => ()\n    public func make(self: ref/Self) -> T => $abort(\"no\")\nstruct A : Shell<B.(Shape).Item>\n    public init(): base() => ()\nstruct B : Shell<A.(Shape).Item>\n    public init(): base() => ()\n", "CyclicBinding_Kd Shell<A.(Shape).Item>")] // the base infers its binding
    [InlineData(ItemHead + "struct A<T is Shape> : Shell<T.(Shape).Item>\n    public init(): base() => ()\nstruct B : Shell<A<B>.(Shape).Item>\n    public init(): base() => ()\n", "CyclicBinding_Kd Shell<A<B>.(Shape).Item>")] // closed by a Type argument
    [InlineData("contract Shape\n    associate Item\nopen struct Shell<T is Shape>\n    Self is Shape\n    associate Item is T.(Shape).Item\n    public init() => ()\nstruct A : Shell<A>\n    public init(): base() => ()\n", "CyclicBinding_Kd Shell<A>")] // no clause names a projection
    [InlineData(ItemHead + "func f(x: B.(Shape).Item) => ()\nstruct A : Shell<B.(Shape).Item>\n    public init(): base() => ()\nstruct B : Shell<A.(Shape).Item>\n    public init(): base() => ()\n", "CyclicBinding_Kd Shell<B.(Shape).Item>")] // a use before it moves no record
    [InlineData(ItemHead + "struct A : Shell<B.(Shape).Item>\n    public init(): base() => ()\nstruct B\n    Self is Shape\n    associate Item is A.(Shape).Item\n", "InvalidAssociatedType_Kd Self is Shape")] // a specification ends its own ring
    public void AnInheritedAssociatedTypeMadeOfItselfIsACycle(string source, string records) => Assert.Equal(records, Records(source));

    // The same clauses where the bindings do not lead back: valid.
    [Theory]
    [InlineData("contract Shape\n    associate Item\nopen struct Shell<T>\n    Self is Shape\n    associate Item is i32\n    public init() => ()\nstruct A : Shell<B.(Shape).Item>\n    public init(): base() => ()\nstruct B : Shell<A.(Shape).Item>\n    public init(): base() => ()\nfunc f(x: A.(Shape).Item) -> i32 => x\n")] // the binding does not name the argument
    [InlineData("contract Shape\n    associate Item\nopen struct Shell<T, U>\n    Self is Shape\n    associate Item is T\n    public init() => ()\nstruct A : Shell<B.(Shape).Item, i32>\n    public init(): base() => ()\nstruct B : Shell<i32, A.(Shape).Item>\n    public init(): base() => ()\nfunc f(x: A.(Shape).Item) -> i32 => x\n")] // another argument
    [InlineData("contract Shape\n    associate Item\nopen struct Shell<T, U>\n    Self is Shape\n    associate Item is T\n    public init() => ()\nstruct A : Shell<B.(Shape).Item, B.(Shape).Item>\n    public init(): base() => ()\nstruct B : Shell<i32, i32>\n    public init(): base() => ()\nfunc f(x: A.(Shape).Item) -> i32 => x\n")] // one binding for two arguments
    [InlineData(ItemHead + "contract Kind\n    associate Sort\nstruct A : Shell<B.(Shape).Item>\n    public init(): base() => ()\n    Self is Kind\n    associate Sort is i32\nstruct B : Shell<A.(Kind).Sort>\n    public init(): base() => ()\nfunc f(x: A.(Shape).Item) -> i32 => x\n")] // another Contract
    [InlineData("contract Shape\n    associate One\n    associate Two\nopen struct Shell<T, U>\n    Self is Shape\n    associate One is T\n    associate Two is U\n    public init() => ()\nstruct A : Shell<B.(Shape).Two, i32>\n    public init(): base() => ()\nstruct B : Shell<A.(Shape).One, i32>\n    public init(): base() => ()\nfunc f(x: B.(Shape).One) -> i32 => x\n")] // another associated Type
    [InlineData(ItemHead + "struct A : Shell<B>\n    public init(): base() => ()\nstruct B : Shell<A>\n    public init(): base() => ()\nfunc f(x: A.(Shape).Item) -> B => x@move\n")] // each other as a Type
    [InlineData(ItemHead + "struct A : Shell<A>\n    public init(): base() => ()\nfunc f(x: A.(Shape).Item) -> A => x@move\n")] // itself as a Type
    [InlineData(ItemHead + "struct A<T is Shape> : Shell<T.(Shape).Item>\n    public init(): base() => ()\nstruct B : Shell<i32>\n    public init(): base() => ()\nfunc f(x: A<A<B>>.(Shape).Item) -> i32 => x\n")] // the heir in its own argument
    [InlineData(ItemHead + "struct A<T> : Shell<B<T>.(Shape).Item>\n    public init(): base() => ()\nstruct B<T> : Shell<T>\n    public init(): base() => ()\nfunc f(x: A<i32>.(Shape).Item) -> i32 => x\n")] // a generic heir
    [InlineData("contract Shape\n    associate Item\n    func make(self: ref/Self) -> Self.Item\nopen struct Shell<T>\n    Self is Shape\n    public init() => ()\n    public func make(self: ref/Self) -> T => $abort(\"no\")\nstruct A : Shell<B.(Shape).Item>\n    public init(): base() => ()\nstruct B : Shell<i32>\n    public init(): base() => ()\nfunc f(x: A.(Shape).Item) -> i32 => x\n")] // the base infers its binding
    [InlineData(ItemHead + "struct A : Shell<B.(Shape).Item>\n    public init(): base() => ()\nstruct B\n    Self is Shape\n    associate Item is i32\n    public let a: A.(Shape).Item\n    public init() => self.a = 1\nfunc f(x: A.(Shape).Item) -> i32 => x\n")] // a Field
    [InlineData(ItemHead + "struct A : Shell<B<i32>.(Shape).Item>\n    public init(): base() => ()\nstruct B<T>\n    Self is Shape when T is Copy\n        associate Item is i32\nfunc f(x: A.(Shape).Item) -> i32 => x\n")] // a when block
    [InlineData(ItemHead + "struct A : Shell<B.(Shape).Item>\n    public init(): base() => ()\n    public func again(self: ref/Self) -> A => A.init()\n    public func it(self: ref/Self, x: A.(Shape).Item) -> B.(Shape).Item => x\nstruct B : Shell<i32>\n    public init(): base() => ()\n")] // its own body
    public void AnInheritedAssociatedTypeThatOnlyLooksCyclicIsFormed(string source) => Assert.Equal(string.Empty, Records(source));

    // SPEC 8.6.2, 8.9.2: a derived Type inherits every path of its base, also a refinement path the base declares after the refined
    // Contract's own conformance (registration read its root path before registering it); it gives the base's verdict.
    [Theory]
    [InlineData("struct D: BW<Src>\n", "HA<D>, g: HM<D>", true)]
    [InlineData("struct D<T is HasItem>: BW<T>\n", "HA<D<Src>>, g: HM<D<Src>>", true)]
    [InlineData("struct D<T is HasItem>: BW<T>\n", "HA<D<SrcI>>, g: HM<D<SrcI>>", false)] // The condition is refuted.
    [InlineData("struct D<T is HasItem>: BW<T>\n", "HA<D<i32>>, g: HM<D<Src>>", false)]
    [InlineData("open struct D<T is HasItem>: BW<T>\nstruct E<T is HasItem>: D<T>\n", "HA<E<Src>>, g: HM<E<Src>>", true)]
    [InlineData("struct D: BX\n", "HA<D>, g: HM<D>", true)]
    [InlineData(null, "HA<BW<Src>>, g: HM<BW<Src>>", true)] // The base itself.
    public void ARefinementDeclaredAfterItsParentIsInherited(string? derived, string parameters, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess(Refinements + derived + "func f(h: " + parameters + ") -> i32 => h.x + g.x\n");
        Assert.Equal(valid, c.Bind().IsComplete);
        Assert.All(c.Binding.Issues, static x => Assert.Equal(DiagnosticCode.UnsatisfiedConstraint_Kd, x.Code));
    }

    // SPEC 8.6.2, 9.7.1 (PLAN G2607): H<V> inherits what G declares at its base `G<Option<V>>`: the own K, and K2's parent K, are
    // `G<Option<V>>.K`, not `G<T>.K`; and `G<B>.K`, whose part takes a B, stays the same for every base.
    [Theory]
    [InlineData("Self is K", "x: T", "G<Option<A>>.K", "G<A>.K")]
    [InlineData("Self is K2", "x: T", "G<Option<A>>.K", "G<A>.K")]
    [InlineData("Self is G<B>.K", "x: B", "G<B>.K", "G<Option<A>>.K")]
    public void AnInheritedConformanceBindsItsContractsOwnReferenceAtTheBase(string clause, string input, string valid, string invalid)
    {
        var program = "struct A\nstruct B\nopen struct G<T>\n    " + clause + "\n    public contract K\n        func r(self: ref/Self, x: T) -> i32\n    public contract K2: K\n        func q(self: ref/Self) -> i32\n" +
            "    public func r(self: ref/Self, " + input + ") -> i32 => 1\n    public func q(self: ref/Self) -> i32 => 1\n    public init() => ()\nstruct H<V>: G<Option<V>>\n    public init() : base() => ()\n" +
            "struct U\n    public func call<X is @@>(k: ref/X) -> i32\n        return 1\n    public func go(h: ref/H<A>) -> i32 => U.call(h)\n";
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(program.Replace("@@", valid, StringComparison.Ordinal)));
        Assert.Equal("1*NoApplicableOverload_Kd", DiagnosticCorpus.RecordProfile(program.Replace("@@", invalid, StringComparison.Ordinal)));
    }

    // SPEC 8.6.2, DIAGNOSTICS I2: the derived Type lists its base's conformances in the base's order, whatever order registration
    // meets their paths in (KB's root path is met first, through HasItem), so DB.Z's ambiguity is BB.Z's record.
    [Fact]
    public void AnInterleavedBaseKeepsItsConformanceOrder()
    {
        const string Types = "contract HasItem\n    associate Item\ncontract KA: HasItem\ncontract KC\n    associate Z\ncontract KB: HasItem\n    associate Z\nopen struct BB\n    Self is KA\n    associate HasItem.Item is i32\n    Self is KC\n    associate KC.Z is i64\n    Self is KB\n    associate KB.Z is u8\nstruct DB: BB\n";
        var records = Array.ConvertAll(["BB", "DB"], static x => Assert.Single(DiagnosticCorpus.Check(Types + "func f(z: " + x + ".Z) -> () => ()\n()\n").Diagnostics));
        Assert.Equal(nameof(DiagnosticCode.AmbiguousBinding_Kd), records[0].Code);
        Assert.Equal((records[0].Code, records[0].Message, records[0].Note), (records[1].Code, records[1].Message, records[1].Note));
        Assert.Equal(records[0].Related, records[1].Related);
    }

    [Fact]
    public void RefinementAndConditionalBodiesKeepTheOriginalMapping()
    {
        const string Source = "contract C: Addable<i32>\nopen struct Base<T>\n    Self is C when T is Copy\n        associate Output is i32\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 40 + right\n    public init() => ()\nstruct Derived: Base<i32>\n    public init() : base() => ()\nlet value = Derived.init()\nrequire value + 2 == 42 else => $abort(\"conditional witness\")";
        ScalarEmissionTest.EmitFixture("InheritedConformanceConditional", Source, string.Empty);
    }

    [Fact]
    public void BaseOriginArgumentsPreserveAnExternalBorrowOutput()
    {
        const string Source = "open struct Base {origin a}\n    Self is Addable<()>\n    associate Output is ref{a}/i32\n    let value: ref{a}/i32\n    public init(value: ref{a}/i32) => self.value = value\n    public func added(self: ref/Self, right: ref/()) -> ref{a}/i32 => self.value\nstruct Derived {origin b}: Base{b}\n    public init(value: ref{b}/i32) : base(value) => ()\nlet n = 42\nlet value = Derived.init(n@ref)\nlet result = value + ()\nrequire result == 42 else => $abort(\"inherited external output\")";
        ScalarEmissionTest.EmitFixture("InheritedConformanceOrigin", Source, string.Empty);
    }

    // SPEC 8.6.1, 8.6.2 "The inherited conformance publishes the base's conditions" (PLAN G4079): an heir's path over a library Contract is judged with what the signatures state, of which the library's requirement
    // has none to add, and each use of it owes `a outlives b`. An internal error before, by the declarations alone. The operator's call shortens `b` to `(p and k)` to owe it, as a function's
    // does (DECISIONS R7-M836), so the result may stay in the body, and the relation that fails is the return's.
    [Theory]
    [InlineData("one step", "", "Negatable", "struct Sub {origin a, origin b}: Tab{a: a, b: b}\n")]
    [InlineData("two steps", "", "Negatable", "open struct Mid {origin a, origin b}: Tab{a: a, b: b}\n    public init(x: ref{a}/i32, y: ref{b}/i32): base(x, y) => ()\nstruct Sub {origin a, origin b}: Mid{a: a, b: b}\n")]
    [InlineData("stated again", "", "Negatable", "struct Sub {origin a, origin b}: Tab{a: a, b: b}\n    Self is Negatable\n    associate Output is It{a: a, b: b}\n")]
    [InlineData("a refinement", "contract Moves: Negatable\n", "Moves", "struct Sub {origin a, origin b}: Tab{a: a, b: b}\n")]
    public void AnHeirOfALibraryContractOwesTheConditionsOfItsBase(string form, string contracts, string contract, string heir)
    {
        foreach (var given in new[] { "    p outlives q\n", string.Empty })
        {
            var source = $"{contracts}{Tabled(contract)}{heir}    public init(x: ref{{a}}/i32, y: ref{{b}}/i32): base(x, y) => ()\nfunc use(p: ref/i32, q: ref/i32) -> ref{{q}}/i32\n{given}    let t = Sub.init(p, q)\n    let i = -t\n    return i.y\n";
            OriginRelationDiagnosticTest.AssertRecords(form + given, source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd i.y", null);
            OriginRelationDiagnosticTest.AssertRecords(form + given + " kept", source.Replace("-> ref{q}/i32\n" + given + "    let t", "-> i32\n" + given + "    let t").Replace("return i.y\n", "return i.y@follow\n"), string.Empty, null);
        }
    }

    // SPEC 8.6.2 (PLAN G4079): so it is beside a conformance that has nothing to do with it and publishes a condition: an heir has each path that its base's mapping satisfies, and none over `other: ref/Self`,
    // which leaves the heir as it is and is the record of its use alone.
    [Theory]
    [InlineData("Equatable", "    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n", "func use(x: ref/Base) -> bool => x == x\n", "")]
    [InlineData("Equatable", "    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n", "func use(x: ref/Heir) -> bool => x == x\n", "UnsatisfiedConstraint_Kd x == x")]
    [InlineData("Utf8Format", "    public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull> => writer.write(\"n\")\n", "func use(x: ref/Heir) -> string => \"\\(x)\"\n", "")]
    [InlineData("Indexable<i32>", "    associate Element is i32\n    let n: i32\n    public func index(self: ref/Self, key: ref/i32) -> ref{self}/i32 => self.n@ref\n", "func use(x: ref/Heir) -> i32 => x[1]\n", "")]
    [InlineData("Iterator", "    associate Item is i32\n    public func next(self: uniq/Self) -> Option<i32> => .None\n", "", "")]
    [InlineData("IntoIterable", "    associate IntoIterable.IteratorType is ClosedRangeIterator<i32>\n    public func intoIterator(self: Self) -> ClosedRangeIterator<i32> => (1..=2).intoIterator()\n", "", "")]
    public void AnHeirOfALibraryContractStandsBesideAnyCondition(string contract, string members, string use, string records)
        => OriginRelationDiagnosticTest.AssertRecords(contract + use, $"{Tabled("Negatable")}open struct Base\n    Self is {contract}\n{members}struct Heir: Base\n{use}", records, null);

    [Fact]
    public void AnOperatorOverAnHeirCallsTheImplementationOfItsBase()
        => ScalarEmissionTest.EmitFixture("InheritedConformanceCondition", Tabled("Negatable") + "struct Sub {origin a, origin b}: Tab{a: a, b: b}\n    public init(x: ref{a}/i32, y: ref{b}/i32): base(x, y) => ()\nfunc use(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    p outlives q\n    let t = Sub.init(p, q)\n    let i = -t\n    return i.y\nlet one = 1\nlet two = 2\nrequire use(one@ref, two@ref) == 2 else => $abort(\"inherited cursor\")", string.Empty);

    [Fact]
    public void ReplacingTheBaseRevokesItsInheritedMapping()
    {
        var c = MinimalEmissionTest.Analyze(Arithmetic);
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var original = c.Kotonoha.RootKoto.NestedContainers.OfType<StructKoto>().Single(x => x.Name == "Base");
        var donor = CompilationTestHelper.ParseSuccess("open struct Base<T is PrimitiveInteger>\n    public let value: T\n    public init(value: T) => self.value = value\n    public func added(self: ref/Self, right: ref/T) -> T => self.value + right");
        var changed = Assert.Single(donor.Kotonoha.RootKoto.NestedContainers.OfType<StructKoto>());
        ParseTestHelper.Detach(changed, new GroupKoto(changed.CodeContext, default, default));
        Assert.True(KotoHelper.Replace(original.Parent!, original, changed));
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.ArithmeticSelection_Kd);
        Assert.False(c.Generate(TextWriter.Null));
    }

    // A cursor over two borrows, and a table whose conformance to `contract` gives it: the conformance publishes `a outlives b`.
    private static string Tabled(string contract)
    {
        const string Fields = "    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n";
        return "struct It {origin a, origin b}\n    a outlives b\n" + Fields + $"open struct Tab {{origin a, origin b}}\n    Self is {contract}\n    associate Negatable.Output is It{{a: a, b: b}}\n" + Fields + "    public func negated(self: ref/Self) -> It{a: a, b: b} => It.init(self.x, self.y)\n";
    }

    // A program's records as a Library, by position: the code and the first line of the span's text.
    private static string Records(string source)
        => string.Join('|', DiagnosticCorpus.Check(source, "Library").Diagnostics.OrderBy(static x => x.Span!.Value.Start).ThenBy(static x => x.Code, StringComparer.Ordinal)
            .Select(x => $"{x.Code} {source.Substring(x.Span!.Value.Start, x.Span.Value.Length).Split('\n')[0]}"));
}
