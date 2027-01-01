// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public partial class ContractBindingTest
{
    private const string Labels = "    func f(self: ref/Self, x: i32) -> i32\n    func f(self: ref/Self, y: i32) -> i32\n";
    private const string OuterC = "struct Outer<T>\n    public contract C\n        associate X\n";
    private const string Projected = "Self is Iter<S.(HasItem).Item>\n    associate Tag is bool";
    private const string Uses = "func f(a: ref/B<SrcI>, b: ref/B<Src>) -> ()\n    use(a)\n    use(b)";
    private const string NameKey = "struct Name\n    Self is Copy\n    public let id: isize\n    public init(id: isize) => self.id = id\n";

    private const string Added = "S.(HasItem).Item is PrimitiveInteger\n    Self is Addable<S.(HasItem).Item>\n    associate Output is i32\n" +
        "    public func added(self: ref/Self, right: ref/S.(HasItem).Item) -> i32 => 6";

    private const string Add = "func add<T, U>(a: T, b: U.(HasItem).Item) -> T.Output\n    U is HasItem\n    T is Addable<U.(HasItem).Item>\n" +
        "    return a + b\n";

    private const string Keyed = "Self is Indexable<Option<S.(HasItem).Item>>\n    Self is Indexable<Name>\n" +
        "    associate Indexable<Option<S.(HasItem).Item>>.Element is i32\n    associate Indexable<Name>.Element is i64\n    var small: i32 = 3\n" +
        "    var large: i64 = 4\n    public func index(self, key: ref/Option<S.(HasItem).Item>) -> ref{self}/i32 => self.small@ref\n" +
        "    public func index(self, key: ref/Name) -> ref{self}/i64 => self.large@ref";

    private const string ShowWide = "contract Shown\n    func show(self, wide: bool) -> i32";
    private const string SizedGet = "contract Sized\n    property size: i32 has get";
    private const string PutRef = "contract Puts\n    func put<T>(self, x: ref/T) -> i32";

    // Two requirements; `hide` is implemented with a clause that ShowHide does not give (SPEC 8.4.2), a failure of its own.
    private const string ShowHide = ShowWide + "\n    func hide<T>(self, x: ref/T) -> i32";

    private const string HideCopy = "public func hide<T>(self, x: ref/T) -> i32\n        T is Copy\n        return 1";

    // A conformance of Box<T> under `T is i32`, which two overloads of its own meet; S conforms to None alone.
    private const string BoxTakes = "contract Taker\n    func take(self, x: ref/i32) -> i32\ncontract None\npublic struct Box<T>\n    Self is Taker when T is i32\n    ";

    // A conditional conformance whose condition names no Contract, with the member that the block holds.
    private const string Conditional = "contract Shown\n    func show(self) -> i32\n    func hide(self) -> i32\ncontract None\npublic struct Held<T>\n    Self is Shown when T is Wrong\n        public func show(self) -> i32 => 1\n        ";

    private const string TakeT = "public func take(self, x: ref/T) -> i32 => 1";

    private const string TakeInt = "public func take(self, x: ref/i32) -> i32 => 2";

    private const string HiddenType = "public group Api\n    struct Hidden\n        public init() => ()\n    public contract Give\n        REQUIREMENT\n    public struct S\n        Self is Give\n        public init() => ()\n        IMPLEMENTATION\n";

    private const string Get32 = "\n    public func get(self: ref/Self) -> i32 => 0";
    private const string Get64 = "\n    public func get(self: ref/Self) -> i64 => 0";

    // PLAN G949 S1-b1: three Contracts with one requirement each (Sources adds Types of their own sources conforming to them).
    private const string ThreeContracts = "contract C\n    func get(self: ref/Self) -> i32\ncontract D\n    func get(self: ref/Self) -> i32\n" +
        "contract E\n    func get(self: ref/Self) -> i32\n";

    private const string NeedOf = "func need<T>(v: T) -> T\n    T is ";
    private const string UseOfC = "\n    return v@move\nfunc use<T>(v: T) -> T\n    T is C\n    return need(v@move)";

    private const string PutOfT = "contract Put<T>\n    func put<U>(self: uniq/Self, u: U)\n        U is T\n";
    private const string PutAtI32 = PutOfT + "struct S\n    Self is Put<i32>\n    public func put<U>(self: uniq/Self, u: ";
    private const string PutAtE = PutOfT + "struct Box<E>\n    Self is Put<E>\n    public func put<U>(self: uniq/Self, u: U)\n        U is ";
    private const string PutUW = "contract Put\n    func put<U, W>(self: uniq/Self, u: U, w: W)\n        U is W\nstruct S\n    Self is Put\n    public func put<U, W>(self: uniq/Self, u: U, w: W)";
    private const string GetU = "contract Get<T>\n    func get<U>(self: ref/Self, u: U) -> U\n        U is T\nstruct S\n    Self is Get<i32>\n    public func get<U>(self: ref/Self, u: U) -> ";
    private const string PutSelf = "contract Put\n    func put<U>(self: uniq/Self, u: U)\n        U is Self\nstruct S\n    Self is Put\n    public func put<U>(self: uniq/Self, u: U)\n        U is ";
    private const string ViewIsL = "struct View {origin source}\n    Self is L\n    let data: ref{source}/i32\n";

    // C2's clause supplies C2, which refines Named, two Tree steps down: at heights 2 and 4 from a `T is C2`, never at 3.
    private const string TreeC2 = "contract Tree[9]\n    associate Child is Tree\ncontract Named\n    func name(self: ref/Self) -> i32\n";
    private const string C2 = "contract C2[9]: Tree, Named\n    Self.(Tree).Child.(Tree).Child is C2\n";
    private const string Height4 = "T.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child";

    // PeekTree's clause proves PeekTree one Tree step down from each row, so at height 2 from a `T is PeekTree` (the Middle's twins).
    private const string PeekTree = "contract Tree[9]\n    associate Child is Tree\ncontract PeekTree[9]: Tree, Copy\n    Self.(Tree).Child is PeekTree\n" +
        "    func peek(self: ref/Self) -> ref{self}/i32\n";

    private const string PeekProbe = "func probe<T>(a: T.(Tree).Child.(Tree).Child, b: T.(Tree).Child.(Tree).Child) -> i32\n    T is PeekTree\n    var v = a\n";
    private const string PeekMain = "public func main() -> ()\n    Console.writeLine(\"ok\")\n";

    private const string PeekStore = "func put<V>(src: ref/V, dst: uniq/(Option<ref{src}/V>))\n    V is PeekTree[0]\n    dst@follow = .Some(src)\n" + PeekProbe +
        "    var slot: Option<ref/T.(Tree).Child.(Tree).Child> = .None\n    put<T.(Tree).Child.(Tree).Child>(v@ref, slot@uniq)\n    match slot\n" +
        "        .Some(let s) => return s.peek()\n        .None => return 0\n";

    // A depth-3 chain of clause rows (CL1 -> CL2 -> CL3) used by a member call, a copy, a capture and an erasure, instantiated with S1:
    // DepthThreeChain ends at `cap<T>`'s clause `T is CL1`; DepthThreeCap is `cap`'s body, which erases a Closure formed in it, and main.
    private const string DepthThreeChain = "contract L3\n    associate Item\ncontract CL3: L3\n    Self.(L3).Item is Copy\n    Self.(L3).Item is Owned\n" +
        "    func get(self: ref/Self) -> i32\ncontract L2\n    associate Inner is L3\ncontract CL2: L2\n    Self.(L2).Inner is CL3\ncontract L1\n" +
        "    associate Mid is L2\ncontract CL1: L1\n    Self.(L1).Mid is CL2\nstruct P\n    Self is Copy\n    public let x: i32\n" +
        "    public init(x: i32) => self.x = x\nstruct S3\n    Self is CL3\n    associate L3.Item is P\n    public let k: i32\n" +
        "    public init(k: i32) => self.k = k\n    public func get(self: ref/Self) -> i32 => self.k\nstruct S2\n    Self is CL2\n" +
        "    associate L2.Inner is S3\nstruct S1\n    Self is CL1\n    associate L1.Mid is S2\nfunc need<V>(x: V) -> i32\n    V is Owned\n    return 1\n" +
        "func keep<V>(x: ref/V) -> i32\n    V is CL3\n    return x.get()\n" +
        "func dup<T>(v: T.(L1).Mid.(L2).Inner.(L3).Item) -> (T.(L1).Mid.(L2).Inner.(L3).Item, T.(L1).Mid.(L2).Inner.(L3).Item)\n    T is CL1\n" +
        "    return (v, v)\nfunc read<T>(v: T.(L1).Mid.(L2).Inner) -> i32\n    T is CL1\n    let n = keep<T.(L1).Mid.(L2).Inner>(v@ref)\n" +
        "    return n + v.get()\nfunc cap<T>(v: T.(L1).Mid.(L2).Inner.(L3).Item) -> i32\n    T is CL1";

    private const string DepthThreeCap = "\n    let c = func () -> (T.(L1).Mid.(L2).Inner.(L3).Item, T.(L1).Mid.(L2).Inner.(L3).Item) => (v, v)\n    let d = c\n    let p = c()\n" +
        "    let q = d()\n    let f: () -> (T.(L1).Mid.(L2).Inner.(L3).Item, T.(L1).Mid.(L2).Inner.(L3).Item) = c\n    let s = f()\n" +
        "    return need(v) + need(s.0)\npublic func main() -> ()\n    let p = dup<S1>(P.init(x: 3))\n    let n = read<S1>(S3.init(5))\n" +
        "    let m = cap<S1>(P.init(x: 4))\n    if p.0.x + p.1.x == 6 and n == 10 and m == 2 => Console.writeLine(\"ok\")\n    else => Console.writeLine(\"bad\")\n";

    [Fact]
    public void AppendingSourceRevokesRetainedConformanceAndPropertyCertificates()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    property item: i32 has get\nstruct S\n    Self is C\n    public let item: i32");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var type = Container(c, "S");
        var contract = Container(c, "C").SymbolOf()!;
        var conformance = Assert.IsType<BoundConformance>(c.Binding.GetConformance(type.TypeOf()!, contract));
        var property = Assert.IsType<PropertyKoto>(Assert.Single(type.Members)).SymbolOf()!.Property!;
        Assert.True(conformance.IsVerified);
        Assert.True(property.IsVerified);

        c.Kotonoha.AddSource(new SourceDocument("Added.kimi", "func added() => ()"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(conformance.IsVerified);
        Assert.False(property.IsVerified);
        Assert.Null(c.Binding.GetConformance(type.TypeOf()!, contract));
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Same(conformance, c.Binding.GetConformance(type.TypeOf()!, contract));
        Assert.True(conformance.IsVerified);
        Assert.True(property.IsVerified);
    }

    [Fact]
    public void VerifiedMappingUsesDeclarationIdentities()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func read(self: ref/Self) -> i32\nstruct S\n    Self is C\n    public func read(self: ref/Self) -> i32 => 1");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var contract = Container(c, "C").SymbolOf()!;
        var type = Container(c, "S").TypeOf()!;
        var mapping = Assert.IsType<BoundConformance>(c.Binding.GetConformance(type, contract));
        var witness = Assert.Single(mapping.Witnesses);
        Assert.Equal(Assert.Single(contract.Contract!.Requirements), witness.Identity);
        Assert.Equal("read", witness.Implementation.Name);
        Assert.NotSame(witness.Requirement, witness.Implementation);
    }

    [Theory]
    [InlineData("public func read(self: ref/Self) -> i32 => 1", true)]
    [InlineData("public func read(self: ref/Self) -> string => \"x\"", false)]
    [InlineData("public func read(self: ref{static}/Self) -> i32 => 1", false)]
    [InlineData("private func read(self: ref/Self) -> i32 => 1", false)]
    [InlineData("public unsafe func read(self: ref/Self) -> i32 => 1", false)]
    [InlineData("public func read() -> i32 => 1", false)]
    [InlineData("public func other(self: ref/Self) -> i32 => 1", false)]
    public void ImplementationContractIsCheckedAfterIdentification(string member, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\n    func read(self: ref/Self) -> i32\nstruct S\n    Self is C\n    {member}");
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    // SPEC 8.6.3, 19.2.1, 22.1 with IMPL 21.6 (OSF's rows 11 and 23): Kimi.X86's interrupt frame and Contracts lie outside its
    // `os == "none"` block, so a handler Type conforms on every x86-64 row, the hosted ones included, as to any Contract; a missing
    // `handle`, or one whose frame's Semantics differ from the requirement's, is zero candidates, the conformance's missing implementation.
    // A member is private by default (SPEC 9.4.1), so each `handle` is public: a private one misses the conformance's domain (9.4.6).
    // The frame and both Contracts are catalog rows (OSF3b, design 6.2; T's ruling 193 (b)), which each row's compilation registers.
    [Theory]
    [InlineData("x86_64-pc-windows-msvc", "X86.InterruptHandler", "\n    public func handle(frame:ref/X86.InterruptFrame) => ()", "")]
    [InlineData("x86_64-unknown-linux-musl", "X86.InterruptHandler", "\n    public func handle(frame:ref/X86.InterruptFrame) => ()", "")]
    [InlineData("x86_64-unknown-none", "X86.InterruptHandler", "\n    public func handle(frame:ref/X86.InterruptFrame) => ()", "")]
    [InlineData("x86_64-unknown-none", "X86.ErrorCodeHandler", "\n    public func handle(frame:ref/X86.InterruptFrame, code: u64) => ()", "")]
    [InlineData("x86_64-unknown-none", "X86.InterruptHandler", "", "MissingContractImplementation_Kd: Self is X86.InterruptHandler")]
    [InlineData("x86_64-unknown-none", "X86.InterruptHandler", "\n    public func handle(frame:uniq/X86.InterruptFrame) => ()", "MissingContractImplementation_Kd: Self is X86.InterruptHandler")]
    public void AnInterruptHandlerConformsOnEveryX86Row(string triple, string contract, string handle, string records)
    {
        var source = $"struct TimerTick\n    Self is {contract}{handle}\n";
        var c = MinimalEmissionTest.Analyze(TargetProfile.Find(triple)!, source, "Hello.kimi", OutputKind.Library);
        var actual = string.Join(" | ", CompilationTestHelper.PublishedErrors(c).Select(x => $"{x.Code}: {source.Substring(x.Span.Start, x.Span.Length)}").Order(StringComparer.Ordinal));
        Assert.True(records == actual, $"{triple}{handle}: {actual}");
        Assert.All(new[] { "InterruptFrame", "InterruptHandler", "ErrorCodeHandler" }, x => Assert.Equal(x, c.Library.GetSymbol(KimiLibraryCatalog.LangItem(x)!.Value)?.Name));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("    U is Copy\n", true)]
    [InlineData("    U is Owned\n", false)]
    public void RequirementPremisesMustProveImplementationConstraints(string premise, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\n    func apply<T>(value: T)\n        T is Copy\nstruct S\n    Self is C\n    public func apply<U>(value: U)\n{premise.Replace("    ", "        ")}        ()");
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    // SPEC 8.6.4, 10.1 step 5 (selfcall F1): a requirement call under `M is Maker<i32>` reads the Contract's T as the reference's i32
    // (c1-req; `true` is no i32, c1-reqx), and a requirement candidate forms no owner clause, so `key` adds no record of its own: the
    // premise `M is Keyed<Plain>` is the only failure (c1-reqform, c1-reqformx). A requirement's `Self.Item` parameter reads the
    // premise's i32 for a typed and a literal argument (c1-reqassoc, 8.5.1). Each requirement plan's Declaring is its reference's Type
    // (selfcall S8): a call through a non-generic Contract (S8a), a primitive Self's built-in Equatable (S8b), an inherited witness (S8c,
    // 8.6.2, 9.6.1), properties through a generic and a non-generic reference (S8d, 11.9.2) and their Function Items (S8e, 7.3.4).
    [Theory]
    [InlineData("contract Maker<T>\n    func make(self: ref/Self, x: T) -> T\nfunc use<M>(m: ref/M) -> i32\n    M is Maker<i32>\n    return m.make(1)\n", "clean")] // c1-req
    [InlineData("contract Maker<T>\n    func make(self: ref/Self, x: T) -> T\nfunc use<M>(m: ref/M) -> i32\n    M is Maker<i32>\n    return m.make(true)\n", "1*NoApplicableOverload_Kd")] // c1-reqx
    [InlineData("contract Keyed<K>: Copy\n    K is Copy\n    func key(self: ref/Self) -> K\nstruct Box\n    Self is Copy\n    Self is Keyed<i32>\n    var v: i32\n    public func key(self: ref/Self) -> i32 => self.v\nfunc keyOf<M>(m: ref/M) -> i32\n    M is Keyed<i32>\n    return m.key()\n", "clean")] // c1-reqform
    [InlineData("contract Tag\n    func tag(self: ref/Self) -> i32\ncontract Keyed<K>\n    K is Tag\n    func key(self: ref/Self) -> K\nstruct Plain\n    var v: i32\nfunc keyOf<M>(m: ref/M) -> Plain\n    M is Keyed<Plain>\n    return m.key()\n", "1*InvalidConstraint_Kd")] // c1-reqformx
    [InlineData("contract Source\n    associate Item\n    func take(self: ref/Self, x: Self.Item) -> i32\nfunc pick<S>(s: ref/S) -> i32\n    S is Source\n    S.(Source).Item is i32\n    let i: i32 = 1\n    return s.take(i) + s.take(1)\n", "clean")] // c1-reqassoc
    [InlineData("contract ResetA\n    func reset(self: uniq/Self)\nstruct Counter\n    Self is ResetA\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func reset(self: uniq/Self) => self.n = 0\nfunc resetA<T>(x: uniq/T)\n    T is ResetA\n    x.reset()\nfunc run() -> i32\n    var c = Counter.init(3)\n    resetA(c@uniq)\n    return c.n\n", "clean")] // S8a
    [InlineData("func same<T>(a: ref/T, b: ref/T) -> bool\n    T is Equatable\n    return a.equals(b)\nfunc check() -> bool\n    let x: i32 = 1\n    return same(x, x)\n", "clean")] // S8b
    [InlineData("contract Named\n    func id(self: ref/Self) -> i32\nopen struct Base\n    Self is Named\n    public func id(self: ref/Self) -> i32 => 7\nstruct Derived : Base\n    public init() => ()\nfunc idOf<T>(x: ref/T) -> i32\n    T is Named\n    return x.id()\nfunc run() -> i32\n    let d = Derived.init()\n    return idOf(d)\n", "clean")] // S8c
    [InlineData("contract Measured<U>\n    property size: U has get\ncontract Counted\n    property count: i32 has get\nstruct Box\n    Self is Measured<i32>\n    Self is Counted\n    public var size: i32\n    public var count: i32\n    public init(size: i32, count: i32)\n        self.size = size\n        self.count = count\nfunc sizeOf<T>(x: ref/T) -> i32\n    T is Measured<i32>\n    return x.size\nfunc countOf<T>(x: ref/T) -> i32\n    T is Counted\n    return x.count\nfunc run() -> i32\n    let b = Box.init(2, 3)\n    return sizeOf(b) + countOf(b)\n", "clean")] // S8d
    [InlineData("contract Maker<T>\n    func make() -> T\ncontract Zero\n    func zero() -> i32\nstruct Box\n    Self is Maker<i32>\n    Self is Zero\n    public var v: i32\n    public init(v: i32) => self.v = v\n    public func make() -> i32 => 1\n    public func zero() -> i32 => 0\nfunc viaMaker<M>(m: ref/M) -> i32\n    M is Maker<i32>\n    let f = M.make\n    return f()\nfunc viaZero<Z>(z: ref/Z) -> i32\n    Z is Zero\n    let f = Z.zero\n    return f()\nfunc run() -> i32\n    let b = Box.init(1)\n    return viaMaker(b) + viaZero(b)\n", "clean")] // S8e
    public void RequirementCallsReadTheirContractReference(string source, string profile)
        => Assert.Equal(profile, DiagnosticCorpus.RecordProfile(source));

    [Fact]
    public void DiamondRefinementRetainsOneRequirementIdentity()
    {
        var c = CompilationTestHelper.ParseSuccess("contract A\n    func f()\ncontract B: A\ncontract C: A\ncontract D: B, C\nstruct S\n    Self is D\n    Self is A\n    public func f() => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var d = Container(c, "D").SymbolOf()!.Contract!;
        Assert.Single(d.Requirements);
        Assert.Equal(3, d.Ancestors.Count);
        Assert.Equal(Container(c, "A").SymbolOf()!.Contract!.Requirements[0], d.Requirements[0]);
    }

    [Theory]
    [InlineData("contract A: B\ncontract B: A")]
    [InlineData("contract A: A")]
    [InlineData("struct S\ncontract A: S")]
    [InlineData("contract A\n    Self is A")]
    public void InvalidRefinementAndContractHeadersFail(string source)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.False(c.Bind().IsComplete);
    }

    // R7-E2 E2-5a (the Front's B1; probes a1, a2, q1, labelled from SPEC first): a refinement's reference without its Type arguments
    // (9.7.1) and a specification's Name ambiguous among its owner's conformances (8.5.2) are each one failed requirement at that node;
    // its verdict that nothing was formed rests on it and adds no record. Regression rows
    // for the records E2-5a's first commit published there, as `Code: span`; the twins are valid. q1-held: the same Name ambiguity on a
    // held clause, judged after completion, is that one record; the bindings it would name rest on it (rule W).
    // R7-E5 W3 (SPEC 9.7.1, 9.7.3): a reference failed by a part holds that part's failure in every position, and neither it nor the
    // projection, parent, requirement or specification over it adds a record: failed Type arguments (arg), below a root name (root), a
    // failed qualifier (qual), each beside its valid twin. A nested Contract with Type arguments is no associated Type of its Name (SPEC 9.7), so
    // its projection lacks its evidence alone (amb).
    [Theory]
    [InlineData("a1", "contract K<T>\n    func k(self: ref/Self) -> i32\ncontract A: K", "TypeMismatch_Kd: K")]
    [InlineData("a1t", "contract K<T>\n    func k(self: ref/Self) -> i32\ncontract A: K<i32>", "")]
    [InlineData("a2", "contract K\n    func k(self: ref/Self) -> i32\ncontract A: K<i32>", "TypeMismatch_Kd: K<i32>")]
    [InlineData("parent-arg", "contract K<T>\n    func k(self: ref/Self) -> i32\ncontract A: K<Missing>", "UnresolvedBinding_Kd: Missing")]
    [InlineData("parent-qual", OuterC + "contract D: Outer<Missing>.C", "UnresolvedBinding_Kd: Missing")]
    [InlineData("projection-arg", "contract C<V, W>\n    associate X\nfunc f<T>(x: T.(C<Missing1, Missing2>).X) -> i32 => 0", "UnresolvedBinding_Kd: Missing1 | UnresolvedBinding_Kd: Missing2")]
    [InlineData("projection-root", "contract C<V>\n    associate X\nfunc f<T>(x: T.(::C<Missing>).X) -> i32 => 0", "UnresolvedBinding_Kd: Missing")]
    [InlineData("projection-qual", OuterC + "func f<T>(x: T.(Outer<Missing>.C).X) -> i32 => 0", "UnresolvedBinding_Kd: Missing")]
    [InlineData("projection-qual-v", OuterC + "func f<T>(x: T.(Outer<i32>.C).X) -> i32\n    T is Outer<i32>.C\n    return 0", "")]
    [InlineData("projection-amb", "contract K\n    associate Item\nstruct S\n    Self is K\n    associate Item is i64\n    public contract Item<V>\n        associate X\nfunc f<T>(x: T) -> i32\n    let a: Option<T.(S.Item<i32>).X> = .None\n    return 0", "UnprovenConstraint_Kd: T.(S.Item<i32>).X")]
    [InlineData("projection-amb-v", "struct S\n    public contract Item<V>\n        associate X\nfunc f<T>(x: T) -> i32\n    T is S.Item<i32>\n    let a: Option<T.(S.Item<i32>).X> = .None\n    return 0", "")]
    [InlineData("requirement-qual", OuterC + "struct S<U>\n    U is Outer<Missing>.C", "UnresolvedBinding_Kd: Missing")]
    [InlineData("specification-arity", "contract C<V>\n    associate X\nstruct S\n    Self is C<i32>\n    associate C.X is i32", "AssociatedTypeInferenceFailed_Kd: Self is C<i32> | TypeMismatch_Kd: C")]
    [InlineData("specification-arg", "contract C<V>\n    associate X\nstruct S\n    Self is C<i32>\n    associate C<Missing>.X is i32", "AssociatedTypeInferenceFailed_Kd: Self is C<i32> | UnresolvedBinding_Kd: Missing")]
    [InlineData("specification-qual", OuterC + "struct S\n    Self is Outer<i32>.C\n    associate Outer<Missing>.C.X is i32", "AssociatedTypeInferenceFailed_Kd: Self is Outer<i32>.C | UnresolvedBinding_Kd: Missing")]
    [InlineData("specification-when", "contract C<V>\n    associate X\nstruct W<T>\n    Self is C<i32> when T is Copy\n        associate C<Missing>.X is i32", "AssociatedTypeInferenceFailed_Kd: Self is C<i32> | UnresolvedBinding_Kd: Missing")]
    [InlineData("q1", "contract C<E>\n    associate Item\nstruct S\n    Self is C<i32>\n    Self is C<i64>\n    associate Item is i32", "AmbiguousBinding_Kd: Item | AssociatedTypeInferenceFailed_Kd: Self is C<i32> | AssociatedTypeInferenceFailed_Kd: Self is C<i64>")]
    [InlineData("q1t", "contract C<E>\n    associate Item\nstruct S\n    Self is C<i32>\n    associate Item is i32", "")]
    [InlineData("q1-held", "contract HasItem\n    associate Item\nstruct Vi\n    Self is HasItem\n    associate HasItem.Item is i32\ncontract C<E>\n    associate X\nstruct S\n    Self is C<Vi.(HasItem).Item>\n    Self is C<u8>\n    associate X is bool", "AmbiguousBinding_Kd: X")]
    public void AReferenceThatFormedNothingAddsNoRecordOfItsOwn(string form, string program, string records)
    {
        var source = program + "\npublic func main() => ()";
        var errors = CompilationTestHelper.BindingErrors(MinimalEmissionTest.Analyze(source));
        var actual = string.Join(" | ", errors.Select(x => $"{x.Code}: {source.Substring(x.Span.Start, x.Span.Length)}").Order(StringComparer.Ordinal));
        Assert.True(records == actual, $"{form}: {actual}");
    }

    // R7-E2 E2-5a (the Front's C-a, M1; probes k1, k1t, k2, labelled from SPEC first): two requirements of one signature that differ
    // only by labels are a Contract's own failed requirement (SPEC 8.4.3), read from its declared requirements, so it is its own record
    // at the Contract beside another requirement's failure there: a public Contract exposing a private parent (9.4.4, k1) or a refinement
    // cycle (8.4.3, k2); dev kept the first only. k1t, the parent public, gives that record alone.
    [Theory]
    [InlineData("k1", "contract B\n    func b(self: ref/Self) -> i32\npublic contract A: B\n" + Labels, "DuplicateBinding_Kd: func f(self: ref/Self, y: i32) -> i32 | InaccessibleBinding_Kd: public contract A: B | InvalidConstraint_Kd: public contract A: B")]
    [InlineData("k1t", "public contract B\n    func b(self: ref/Self) -> i32\npublic contract A: B\n" + Labels, "DuplicateBinding_Kd: func f(self: ref/Self, y: i32) -> i32 | InvalidConstraint_Kd: public contract A: B")]
    [InlineData("k2", "contract A: B\n" + Labels + "contract B: A", "CyclicBinding_Kd: contract A: B | DuplicateBinding_Kd: func f(self: ref/Self, y: i32) -> i32 | InvalidConstraint_Kd: contract A: B")]
    public void AContractsLabelConflictIsItsOwnRecordBesideAnotherFailure(string form, string program, string records)
        => CompilationTestHelper.AssertBindingRecordsAtLines(form, program + "\npublic func main() => ()", records);

    // SPEC 8.5.1 Qualification, 8.5.3: in a Contract, `associate C.X is R` names an ancestor C, with its Type arguments, and one of
    // its associated Types; the Contract itself, under any path, is no ancestor.
    [Theory]
    [InlineData("contract D\n    associate Item\n    associate D.Item is i32", false)]
    [InlineData("group G\n    contract D\n        associate Item\n        associate G.D.Item is i32", false)]
    [InlineData("contract D<T>\n    associate Item\n    associate D<T>.Item is i32", false)]
    [InlineData("contract C\n    associate Item\ncontract D\n    associate C.Item is i32", false)]
    [InlineData("contract C<T>\n    associate Item\ncontract D: C<i32>\n    associate C<i64>.Item is i32", false)]
    [InlineData("contract C\n    associate Item\ncontract D: C\n    associate C.Item is i32", true)]
    [InlineData("contract C<T>\n    associate Item\ncontract D: C<i32>\n    associate C<i32>.Item is i32", true)]
    [InlineData("contract C<T>\n    associate Item\ncontract D<T>: C<T>\n    associate C<T>.Item is T\nfunc f<U>(x: U.(C<i32>).Item) -> i32\n    U is D<i32>\n    return x", true)]
    [InlineData("contract C\n    associate Item\ncontract D: C\ncontract E: D\n    associate (C).Item is i32", true)]
    [InlineData("contract C\n    associate Item\ncontract D: C\n    associate ::C.Item is i32", true)]
    [InlineData("contract C<T>\n    associate Item\ncontract D: C<i32>\n    associate (C<i32>).Item is i32", true)]
    [InlineData("contract C<T>\n    associate Item\ncontract D<U>: C<U>\n    associate (C<U>).Item is U", true)]
    [InlineData("contract L\n    associate View{origin a}\ncontract D: L\n    associate (L).View{origin a} is ref{a}/i32", true)]
    [InlineData("group G\n    public contract C\n        associate Item\ncontract D: G.C\n    associate (G.C).Item is i32", true)]
    [InlineData("contract C\n    associate Item\ngroup G\n    group C\n        func z() -> i32 => 0\n    contract D: ::C\n        associate (C).Item is i32", true)]
    [InlineData("contract C\n    associate Item\ncontract K\n    associate Item\ncontract D: C, K\n    associate (C).Item is i32\n    associate (K).Item is i64", true)]
    [InlineData("contract C\n    associate Item\ncontract D\n    associate (C).Item is i32", false)]
    [InlineData("contract C<T>\n    associate Item\ncontract D: C<i32>\n    associate (C<i64>).Item is i32", false)]
    [InlineData("contract C<U>\n    associate Item\ncontract D<U>: C<U>\n    associate (C<i32>).Item is i32", false)]
    [InlineData("contract D<U>\n    associate Item\n    associate (D<i32>).Item is i32", false)]
    [InlineData("contract C\n    associate Item\ncontract D: C\n    associate (C).Missing is i32", false)]
    [InlineData("contract D\n    associate Item\n    associate Self.Item is i32", false)]
    [InlineData("contract D\n    associate Item\n    associate ::D.Item is i32", false)]
    [InlineData("contract D\n    associate Item\n    associate (D).Item is i32", false)]
    [InlineData("contract C\n    associate Item\ncontract D: C\n    associate (Self).Item is i32", false)]
    [InlineData("contract C\n    associate Item\ncontract D: C\ncontract E: C\n    associate D.Item is i32", false)]
    [InlineData("group G\n    contract C\n        associate Item\n    contract D: C\n        associate (G.D).Item is i32", false)]
    public void AContractsAssociatedSpecificationNamesAnAncestor(string source, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
        if (!valid)
        {
            Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidAssociatedType_Kd);
        }
    }

    // SPEC 8.5.1 Qualification (G683): in a struct, an enum or a conditional block, a selector, grouped, rooted or a path, names a direct
    // conformance or an ancestor of one, with its Type arguments; a descendant, the Type itself or a group in a group names none.
    [Theory]
    [InlineData("contract C\n    associate Item\nstruct S\n    Self is C\n    associate (C).Item is i32", true)]
    [InlineData("contract C<T>\n    associate Item\nstruct S\n    Self is C<i32>\n    associate (C<i32>).Item is i32", true)]
    [InlineData("contract C<T>\n    associate Item\nstruct S<U>\n    Self is C<U>\n    associate (C<U>).Item is U", true)]
    [InlineData("contract C<T>\n    associate Item\nstruct S\n    Self is C<i32>\n    Self is C<i64>\n    associate (C<i32>).Item is i32\n    associate (C<i64>).Item is i64", true)]
    [InlineData("contract C\n    associate Item\ncontract D: C\nstruct S\n    Self is D\n    associate (C).Item is i32", true)]
    [InlineData("contract C\n    associate Item\nstruct S\n    Self is C\n    associate ::C.Item is i32", true)]
    [InlineData("contract C<T>\n    associate Item\nstruct S\n    Self is C<i32>\n    associate ::C<i32>.Item is i32", true)]
    [InlineData("struct S\n    contract Inner\n        associate Item\n    Self is Inner\n    associate Self.Inner.Item is i32", true)]
    [InlineData("contract C\n    associate Item\ngroup G\n    group C\n        func z() -> i32 => 0\n    struct S\n        Self is ::C\n        associate (C).Item is i32", true)]
    [InlineData("contract C\n    associate Item\nenum E\n    A\n    Self is C\n    associate (C).Item is i32", true)]
    [InlineData("contract C\n    associate Item\ncontract D: C\nenum E\n    A\n    Self is D\n    associate ::C.Item is i32", true)]
    [InlineData("contract C\n    associate Item\nstruct W<T>\n    Self is C when T is Copy\n        associate (C).Item is T", true)]
    [InlineData("contract C\n    associate Item\ncontract D: C\nstruct W<T>\n    Self is D when T is Copy\n        associate (C).Item is T", true)]
    [InlineData("contract C<T>\n    associate Item\nstruct S\n    Self is C<i32>\n    associate (C<i64>).Item is i32", false)]
    [InlineData("contract C<U>\n    associate Item\nstruct S<T>\n    Self is C<T>\n    associate (C<i32>).Item is i32", false)]
    [InlineData("contract C\n    associate Item\nstruct S\n    Self is C\n    associate (Self).Item is i32", false)]
    [InlineData("contract C\n    associate Item\ncontract D: C\nstruct S\n    Self is C\n    associate (D).Item is i32", false)]
    [InlineData("contract C\n    associate Item\ncontract D: C\nstruct S\n    Self is C\n    associate D.Item is i32", false)]
    [InlineData("struct C\n    let v: i32 = 0\ncontract D\n    associate Item\nstruct S\n    Self is D\n    associate (C).Item is i32", false)]
    [InlineData("contract C\n    associate Item\nenum E\n    A\n    associate (C).Item is i32", false)]
    [InlineData("contract C\n    associate Item\nenum E\n    A\n    Self is C\n    associate Self.Item is i32", false)]
    [InlineData("contract C\n    associate Item\ncontract D: C\nenum E\n    A\n    Self is C\n    associate (D).Item is i32", false)]
    [InlineData("contract C\n    associate Item\ncontract K\n    associate Item\nstruct W<T>\n    Self is C when T is Copy\n        associate (K).Item is T", false)]
    [InlineData("contract C\n    associate Item\ncontract D: C\nstruct W<T>\n    Self is C when T is Copy\n        associate (D).Item is T", false)]
    public void ATypesAssociatedSpecificationNamesAConformance(string source, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
        if (!valid)
        {
            Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidAssociatedType_Kd);
        }
    }

    // SPEC 8.5.3, 8.4.3 (G683): a Contract's specification, a member of the Contract and no Constraint clause, is still a premise of the
    // Contract: its conformers and descendants are held to it, and `T is D` supplies it.
    [Theory]
    [InlineData("struct S\n    Self is D\n    associate C.Item is i32" + Get32, true)]
    [InlineData("struct S\n    Self is D\n    associate C.Item is i64" + Get64, false)]
    [InlineData("struct S\n    Self is D" + Get32, true)]
    [InlineData("struct S\n    Self is D" + Get64, false)]
    [InlineData("contract E: D\nstruct S\n    Self is E\n    associate C.Item is i32" + Get32, true)]
    [InlineData("contract E: D\nstruct S\n    Self is E\n    associate C.Item is i64" + Get64, false)]
    [InlineData("contract E: D\n    associate (C).Item is i64\nstruct S\n    Self is E\n    associate C.Item is i32" + Get32, false)]
    [InlineData("struct W<T>\n    Self is D when T is Copy\n        associate C.Item is i32\n        public func get(self: ref/Self) -> i32 => 0", true)]
    [InlineData("struct W<T>\n    Self is D when T is Copy\n        associate C.Item is i64\n        public func get(self: ref/Self) -> i64 => 0", false)]
    [InlineData("func f<T>(x: ref/T) -> i32\n    T is D\n    return x.get()", true)]
    [InlineData("contract E: C\nfunc f<T>(x: ref/T) -> i32\n    T is E\n    return x.get()", false)]
    public void AContractsAssociatedSpecificationIsAPremise(string use, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate Item\n    func get(self: ref/Self) -> Self.Item\ncontract D: C\n    associate (C).Item is i32\n" + use);
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
    }

    // SPEC 8.5.1, 8.5.3 (G683): a premise through a generic Contract's selector, a Copy requirement and a declaration's own requirement.
    [Theory]
    [InlineData("contract C<U>\n    associate Item\ncontract D<U>: C<U>\n    associate (C<U>).Item is U\nstruct S\n    Self is D<i32>\n    associate C<i32>.Item is i32", true)]
    [InlineData("contract C<U>\n    associate Item\ncontract D<U>: C<U>\n    associate (C<U>).Item is U\nstruct S\n    Self is D<i32>\n    associate C<i32>.Item is i64", false)]
    [InlineData("contract C\n    associate Item\ncontract D: C\n    associate (C).Item is Copy\nstruct S\n    Self is D\n    associate C.Item is i32", true)]
    [InlineData("contract C\n    associate Item\ncontract D: C\n    associate (Missing).Item is i32\nstruct S\n    Self is D\n    associate C.Item is i32", false)]
    [InlineData("contract D\n    associate Item is Copy\nstruct S\n    Self is D\n    associate D.Item is i32", true)]
    public void AContractsAssociatedSpecificationRequirementHolds(string source, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
    }

    // SPEC F.5, 8.5.2 (G683, WrittenReference): a projection's `.(C).` holds one group around a ContainerPath; `((C))` names no Contract
    // in a signature, a function's Constraint region or a Contract's Constraint.
    [Theory]
    [InlineData("func one<T>(source: ref/T) -> T.(C).Item\n    T is C\n    return source.get()", true)]
    [InlineData("func one<T>(source: ref/T) -> T.(::C).Item\n    T is C\n    return source.get()", true)]
    [InlineData("func f<T>(x: ref/T) -> i32\n    T is C\n    T.(C).Item is i32\n    return 0", true)]
    [InlineData("contract D: C\n    Self.(C).Item is i32", true)]
    public void AProjectionsContractIsOneGroupedReference(string use, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate Item\n    func get(self: ref/Self) -> Self.Item\n" + use);
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
    }

    // SPEC F.6.2 (PB3, F's ruling 16): a grouped Contract holds a ContractReference, a ContainerPath, so a group inside it, `((C))`, in an
    // associate selector or a `.(C).` suffix is Parsing's record at the inner group (ContractReference); Binding rejected it on base.
    [Theory]
    [InlineData("contract C\n    associate Item\ncontract D: C\n    associate ((C)).Item is i32")]
    [InlineData("contract C\n    associate Item\nstruct S\n    Self is C\n    associate ((C)).Item is i32")]
    [InlineData("contract C\n    associate Item\nenum E\n    A\n    Self is C\n    associate ((C)).Item is i32")]
    [InlineData("contract C\n    associate Item\nstruct W<T>\n    Self is C when T is Copy\n        associate ((C)).Item is T")]
    [InlineData("contract C\n    associate Item\n    func get(self: ref/Self) -> Self.Item\nfunc one<T>(source: ref/T) -> T.((C)).Item\n    T is C\n    return source.get()")]
    [InlineData("contract C\n    associate Item\n    func get(self: ref/Self) -> Self.Item\nfunc f<T>(x: ref/T) -> i32\n    T is C\n    T.((C)).Item is i32\n    return 0")]
    [InlineData("contract C\n    associate Item\n    func get(self: ref/Self) -> Self.Item\ncontract D: C\n    Self.((C)).Item is i32")]
    public void AGroupInAGroupedContractIsOneParsingRecord(string source)
    {
        var record = Assert.Single(TestDiagnostics.Of(CompilationTestHelper.Parse(source, "Hello.kimi"), "Hello.kimi"));
        Assert.Equal(nameof(DiagnosticCode.ExpectedSyntax_Kd), record.Code);
        Assert.Contains("Expected contract reference", record.Message, StringComparison.Ordinal);
        Assert.Equal(source.IndexOf("((C))", StringComparison.Ordinal) + 1, record.Span.Start);
        Assert.Equal(3, record.Span.Length);
    }

    // SPEC 8.5.1 Qualification, 8.5.2, 9.7 (PLAN G705): a Contract qualifier is a bound Contract reference, so a Contract with Type
    // parameters is named with its Type arguments in every associated selector and projection; without them it names no reference,
    // whether one bound reference of it is available or several.
    [Theory]
    [InlineData("contract D: C<i32>\n    associate C.Item is i32", false)]
    [InlineData("contract D: C<i32>\n    associate C<i32>.Item is i32", true)]
    [InlineData("    func f(self: ref/Self) -> Self.(C).Item", false)]
    [InlineData("    func f(self: ref/Self) -> Self.(C<T>).Item", true)]
    [InlineData("contract A: C<i32>\ncontract B: C<i64>\ncontract D: A, B\n    associate C.Item is i32", false)]
    [InlineData("contract A: C<i32>\ncontract B: C<i64>\ncontract D: A, B\n    associate C<i32>.Item is i32\n    associate C<i64>.Item is i64", true)]
    [InlineData("func f<U>(x: U.(::C<i32>).Item) -> i32\n    U is C<i32>\n    U.(C<i32>).Item is i32\n    return x", true)]
    [InlineData("contract D<T>: C<T>\n    associate C.Item is T", false)]
    [InlineData("contract B: C<i32>\ncontract D: B\n    associate C.Item is i32", false)]
    [InlineData("contract B: C<i32>\ncontract D: B\n    associate C<i32>.Item is i32", true)]
    [InlineData("contract D: C<i32>\n    Self.(C).Item is i32", false)]
    [InlineData("contract D: C<i32>\n    Self.(C<i32>).Item is i32", true)]
    [InlineData("struct S\n    Self is C<i32>\n    associate C.Item is i32", false)]
    [InlineData("struct S\n    Self is C<i32>\n    associate C<i32>.Item is i32", true)]
    [InlineData("contract B: C<i32>\nstruct S\n    Self is B\n    associate C.Item is i32", false)]
    [InlineData("contract B: C<i32>\nstruct S\n    Self is B\n    associate C<i32>.Item is i32", true)]
    [InlineData("struct S<U>\n    Self is C<i32> when U is Copy\n        associate C.Item is i32", false)]
    [InlineData("struct S<U>\n    Self is C<i32> when U is Copy\n        associate C<i32>.Item is i32", true)]
    [InlineData("func f<U>(x: U.(C).Item) -> i32\n    U is C<i32>\n    U.(C<i32>).Item is i32\n    return x", false)]
    [InlineData("func f<U>(x: U.(C<i32>).Item) -> i32\n    U is C<i32>\n    U.(C).Item is i32\n    return x", false)]
    [InlineData("func f<U>(x: U.(C<i32>).Item) -> i32\n    U is C<i32>\n    U.(C<i32>).Item is i32\n    return x", true)]
    [InlineData("struct S\n    Self is C<i32>\n    associate C<i32>.Item is i32\nfunc g(x: S.(C).Item) -> i32\n    return x", false)]
    [InlineData("struct S\n    Self is C<i32>\n    associate C<i32>.Item is i32\nfunc g(x: S.(C<i32>).Item) -> i32\n    return x", true)]
    [InlineData("func f<U>(x: i32) -> i64\n    U is C<i32>\n    U.(C<i32>).Item is i64\n    return x@(U.(C).Item)", false)]
    [InlineData("func f<U>(x: i32) -> i64\n    U is C<i32>\n    U.(C<i32>).Item is i64\n    return x@(U.(C<i32>).Item)", true)]
    [InlineData("func apply<U, F>(f: ref/F, x: i64) -> i32\n    U is C<i32>\n    U.(C<i32>).Item is i64\n    F is Callable<(U.(C).Item) -> i32>\n    return f(x)", false)]
    [InlineData("func apply<U, F>(f: ref/F, x: i64) -> i32\n    U is C<i32>\n    U.(C<i32>).Item is i64\n    F is Callable<(U.(C<i32>).Item) -> i32>\n    return f(x)", true)]
    [InlineData("struct W<U>\n    U is C<i32>\n    public let e: U.(C).Item", false)]
    [InlineData("struct W<U>\n    U is C<i32>\n    public let e: U.(C<i32>).Item", true)]
    [InlineData("    associate View{origin a}\ncontract D: C<i32>\n    associate C<i32>.View{_} is i32\nfunc f<U>(x: U.(C).View{static}) -> i32\n    U is D\n    return x", false)]
    [InlineData("    associate View{origin a}\ncontract D: C<i32>\n    associate C<i32>.View{_} is i32\nfunc f<U>(x: U.(C<i32>).View{static}) -> i32\n    U is D\n    return x", true)]
    public void AGenericContractQualifierTakesItsTypeArguments(string use, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess("contract C<T>\n    associate Item\n" + use);
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
        if (!valid)
        {
            Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.TypeMismatch_Kd && x.Node.ToString() == "C");
            Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.AmbiguousBinding_Kd);
        }
    }

    // SPEC 8.4.3, 9.7.1 (PLAN G705): a Contract nested in a generic Container is named with its outer Type arguments outside that
    // Container in every written position: a parent, an associate selector, a projection qualifier and an effect target. Every one is
    // formed by the one former, whose rule this is, so the effect rows are here and not with the effect owner's records.
    [Theory]
    [InlineData("struct X\n    Self is Outer<i32>.C\n    associate Outer<i32>.C.Item is i32", true)]
    [InlineData("struct X\n    Self is Outer<i32>.C\n    associate Outer.C.Item is i32", false)]
    [InlineData("func f<U>(x: U.(Outer<i32>.C).Item) -> i32\n    U is Outer<i32>.C\n    U.(Outer<i32>.C).Item is i32\n    return x", true)]
    [InlineData("contract D: Outer<i32>.C", true)]
    [InlineData("contract D: Outer.C", false)]
    [InlineData("contract D: Outer<i32>.C\n    associate Outer<i32>.C.Item is i32", true)]
    [InlineData("contract D: Outer.C\n    associate Outer.C.Item is i32", false)]
    [InlineData("contract D: Outer<i32>.C\nstruct S\n    Self is D\n    associate Outer<i32>.C.Item is i32", true)]
    [InlineData("contract D: Outer<i32>.C\nstruct S\n    Self is D\n    associate Outer.C.Item is i32", false)]
    [InlineData("    public contract G<U>\n        associate Item\ncontract D: Outer<i32>.G<i64>", true)]
    [InlineData("    public contract G<U>\n        associate Item\ncontract D: Outer.G<i64>", false)]
    [InlineData("    public contract G<U>\n        associate Item\ncontract D: Outer<i32>.G<i64>\n    associate Outer<i32>.G<i64>.Item is i32", true)]
    [InlineData("        func f(self: ref/Self) -> i32\ncontract D: Outer<i32>.C\n    effect Outer<i32>.C.f confined", true)]
    [InlineData("        func f(self: ref/Self) -> i32\ncontract D: Outer<i32>.C\n    effect Outer.C.f confined", false)]
    public void ANestedContractReferenceTakesItsOuterTypeArguments(string use, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess("struct Outer<T>\n    public contract C\n        associate Item\n" + use);
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
    }

    [Theory]
    [InlineData("associate Element is i32", "i32", true)]
    [InlineData("associate C.Element is i32", "i32", true)]
    [InlineData("associate C.Element is string", "i32", false)]
    [InlineData("", "i32", true)]
    [InlineData("associate C.Element is ref{static}/i32", "i32", false)]
    public void AssociatedIdentityUsesExplicitOrBoundedDeclarationEvidence(string specification, string result, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\n    associate Element\n    func read() -> Element\nstruct S\n    Self is C\n    {specification}\n    public func read() -> {result} => 1");
        Assert.Equal(valid, c.Bind().IsComplete);
        if (valid)
        {
            Assert.Equal("i32", Assert.Single(c.Binding.GetConformance(Container(c, "S").TypeOf()!, Container(c, "C").SymbolOf()!)!.AssociatedTypes).Value.Name);
        }
    }

    [Fact]
    public void ChildIdentityConstraintDeterminesInheritedAssociatedType()
    {
        var c = CompilationTestHelper.ParseSuccess("contract A\n    associate Element\n    func read() -> Element\ncontract B: A\n    Self.(A).Element is i32\nstruct S\n    Self is B\n    public func read() -> i32 => 1");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Theory]
    [InlineData("Element", false)]
    [InlineData("A.Element", true)]
    public void IndependentSameNamedAssociatedTypesRequireQualification(string name, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract A\n    associate Element\ncontract B\n    associate Element\nstruct S\n    Self is A\n    Self is B\n    associate {name} is i32\n    associate B.Element is string");
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    [Fact]
    public void ContradictoryAssociatedSpecificationsFail()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate Element is i32\nstruct S\n    Self is C\n    associate C.Element is string");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidAssociatedType_Kd);
    }

    [Fact]
    public void VerifiedConformanceDischargesGenericCalls()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f()\nstruct S\n    Self is C\n    public func f() => ()\nfunc use<T>(value: T)\n    T is C\n    ()\nfunc caller(value: S) => use(value@move)");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void GenericDefinitionCannotRelyOnFavorableTypeArguments()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f()\nstruct S<T>\n    Self is C\n    public func f<U>(value: U)\n        U is Copy\n        ()\nfunc caller(value: S<i32>) => ()");
        Assert.False(c.Bind().IsComplete);
    }

    [Fact]
    public void ProjectionUsesRequireConformanceEvidence()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate Element\nfunc f<T>(value: T.(C).Element) => ()");
        Assert.False(c.Bind().IsComplete);
    }

    [Fact]
    public void SignatureProjectionsSeeAllLeadingConstraints()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate Element\nfunc f<T>(value: T.(C).Element) -> i32\n    T.(C).Element is i32\n    T is C\n    return value");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void GenericTypeRequirementCallRetainsSelfAndRequirementIdentity()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func empty() -> Self\nfunc make<T>() -> T\n    T is C\n    return T.empty()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.NotNull(call.CallOf());
        Assert.Equal(BoundTypeKind.Parameter, call.CallOf()!.ConformingType!.Kind);
        Assert.Equal(Container(c, "C").SymbolOf()!.Contract!.Requirements[0], new(call.CallOf()!.Target, call.CallOf()!.RequirementContract!));
        Assert.Same(call.CallOf()!.ConformingType, call.TypeOf());
        Assert.Null(call.CallOf()!.Receiver);
    }

    [Theory]
    [InlineData("T.(C).Element", "T is C")]
    [InlineData("i32", "T is C\n    T.(C).Element is i32")]
    [InlineData("i32", "T.(C).Element is i32\n    T is C")]
    public void GenericInstanceRequirementCallsSubstituteAssociatedTypes(string result, string constraints)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\n    associate Element\n    func read(self: ref/Self) -> Element\nfunc readOne<T>(source: ref/T) -> {result}\n    {constraints}\n    return source.read()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.NotNull(call.CallOf()!.Receiver);
        Assert.Equal(BoundTypeKind.Parameter, call.CallOf()!.ConformingType!.Kind);
    }

    [Fact]
    public void GenericCallsDeduplicateDiamondPathsButNotIndependentRequirements()
    {
        var good = CompilationTestHelper.ParseSuccess("contract A\n    func f()\ncontract B: A\ncontract C: A\nfunc call<T>()\n    T is B and C\n    T.f()");
        Assert.True(good.Bind().IsComplete, Describe(good));
        var bad = CompilationTestHelper.ParseSuccess("contract A\n    func f()\ncontract B\n    func f()\nfunc call<T>()\n    T is A and B\n    T.f()");
        Assert.False(bad.Bind().IsComplete);
        Assert.Contains(bad.Binding.Issues, x => x.Code == DiagnosticCode.AmbiguousBinding_Kd);
    }

    [Fact]
    public void ContractNameCannotSupplyAnImplementationType()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f() -> i32\nlet value = C.f()");
        Assert.False(c.Bind().IsComplete);
    }

    [Fact]
    public void GenericRequirementCallsCheckTheirOwnConstraints()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func echo<T>(value: T) -> T\n        T is Copy\nfunc call<S, U>(value: U) -> U\n    S is C\n    U is Copy\n    return S.echo(value)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var bad = CompilationTestHelper.ParseSuccess("contract C\n    func echo<T>(value: T) -> T\n        T is Copy\nfunc call<S, U>(value: U) -> U\n    S is C\n    return S.echo(value)");
        Assert.False(bad.Bind().IsComplete);
    }

    [Theory]
    [InlineData("(x: ref{origin a}/i32) -> ref{a}/i32", true)]
    [InlineData("(x: ref/i32) -> ref{x}/i32", true)]
    [InlineData("(x: ref{static}/i32) -> ref{static}/i32", false)]
    public void OriginCorrespondencePreservesInputAndResultContracts(string signature, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\n    func f(x: ref{{origin r}}/i32) -> ref{{r}}/i32\nstruct S\n    Self is C\n    public func f {signature} => x");
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    [Fact]
    public void WeakerResultLifetimeFailsEvenThoughInputKeyMatches()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f(x: ref/i32, y: ref/i32) -> ref{x}/i32\nstruct S\n    Self is C\n    public func f(x: ref/i32, y: ref/i32) -> ref{y}/i32 => y");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.IncompatibleContractImplementation_Kd);
    }

    [Fact]
    public void SharedInputOriginsCanMeetAtARequirementCall()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f(x: ref{origin a}/i32, y: ref{a}/i32) -> ref{a}/i32\nfunc call<T>(x: ref/i32, y: ref/i32) -> ref{x and y}/i32\n    T is C\n    return T.f(x, y)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.Equal(OriginKind.Intersection, call.TypeOf()!.Origin!.Kind);
    }

    [Fact]
    public void RefinementRejectsIncompatibleLabelsWithoutAnImplementation()
    {
        var c = CompilationTestHelper.ParseSuccess("contract A\n    func f(x: i32)\ncontract B\n    func f(y: i32)\ncontract C: A, B");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(BindingState.Invalid, Container(c, "C").StateOf());
    }

    [Fact]
    public void RefinementRejectsContradictoryFixedAssociatedTypesWithoutUses()
    {
        var c = CompilationTestHelper.ParseSuccess("contract A\n    associate E is i32\ncontract B: A\n    Self.(A).E is string");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(BindingState.Invalid, Container(c, "B").StateOf());
    }

    [Fact]
    public void ARequirementInheritsEnclosingTypeParameters()
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare("x86_64-pc-windows-msvc"));
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, "struct Outer<T>\n    contract C\n        func f(x: T)");
        Assert.Empty(TestDiagnostics.Of(c));
        Assert.True(c.Bind().IsComplete);
    }

    [Theory]
    [InlineData("i32", true)]
    [InlineData("T", true)]
    [InlineData("ref{static}/i32", true)]
    public void GenericAssociatedBindingsRetainCompleteTypes(string binding, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\n    associate E\nstruct S<T>\n    Self is C\n    associate C.E is {binding}");
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    [Fact]
    public void OrdinaryConstraintsCanProveAGenericAssociatedCoreBinding()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate E\nstruct S<T>\n    T is i32\n    Self is C\n    associate C.E is T");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    // SPEC 8.6.1, 8.2.3 (PLAN G290): a bound reference whose argument is a projection over the Type's parameter (`B<S>`'s
    // `Iter<S.(HasItem).Item>`) is, for an instance, the reference the projection names: `B<SrcI>` and `B<Src>` (HasMore's refinement
    // binds its Item) are `Iter<i32>` through a direct, refinement, conditional or inherited path and as a projection's qualifier, and
    // `B<SrcI>` is `Addable<i32>` for `a + 2`, `Indexable<Option<i32>>` beside `Indexable<Name>` for an `Option<i32>` key and
    // `B<SrcR>` `Indexable<Range<isize, isize>>` for a range key, and i32 is the builtin `Addable<SrcI.(HasItem).Item>`; `B<U>` is under
    // the use scope's premise `U.(HasItem).Item is i32` and unproven without one (DECISIONS BU-50); `B<SrcU>` is not, nor is it
    // `Iter<u8>` as a qualifier, nor does `B<SrcI>` take an `Option<u8>` key, nor is i32 `Addable<SrcU.(HasItem).Item>`. Before, each
    // valid form was NoApplicableOverload_Kd, UnprovenConstraint_Kd, TypeMismatch_Kd, Unsupported_Kd, AmbiguousBinding_Kd or
    // NotIndexable_Kd.
    [Theory]
    [InlineData(Projected, Uses, null)]
    [InlineData("Self is Seq<S.(HasItem).Item>\n    associate Tag is bool", Uses, null)]
    [InlineData("Self is Iter<S.(HasItem).Item> when S is Copy\n        associate Tag is bool", Uses, null)]
    [InlineData(Projected, "struct D : B<SrcI>\nfunc f(d: ref/D) -> ()\n    use(d)", null)]
    [InlineData(Projected, "func f(a: ref/B<SrcI>) -> ()\n    let t: B<SrcI>.(Iter<i32>).Tag = true", null)]
    [InlineData(Added, "func f(a: ref/B<SrcI>) -> i32\n    return a + 2", null)]
    [InlineData(Projected, Add + "func f() -> i32\n    return add<i32, SrcI>(1, 2)", null)]
    [InlineData(Keyed, NameKey + "func f(m: ref/B<SrcI>, k: Option<i32>) -> i32\n    return m[k]", null)]
    [InlineData(
        "Self is Indexable<S.(HasItem).Item>\n    associate Element is i32\n    var small: i32 = 3\n" +
        "    public func index(self, key: ref/S.(HasItem).Item) -> ref{self}/i32 => self.small@ref",
        "struct SrcR\n    Self is HasItem\n    associate HasItem.Item is Range<isize, isize>\nfunc f(m: ref/B<SrcR>) -> i32\n    return m[0..2]",
        null)]
    [InlineData(Projected, "func g<U>(x: ref/B<U>) -> ()\n    U is HasItem\n    U.(HasItem).Item is i32\n    use(x)", null)]
    [InlineData(Projected, "func g<U>(x: ref/B<U>) -> ()\n    U is HasItem\n    use(x)", DiagnosticCode.UnprovenConstraint_Kd)]
    [InlineData(Projected, "func f(a: ref/B<SrcU>) -> ()\n    use(a)", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData(Projected, "func f(a: ref/B<SrcI>) -> ()\n    let t: B<SrcI>.(Iter<u8>).Tag = true", DiagnosticCode.UnsatisfiedConstraint_Kd)]
    [InlineData(Keyed, NameKey + "func f(m: ref/B<SrcI>, k: Option<u8>) -> i32\n    return m[k]", DiagnosticCode.AmbiguousBinding_Kd)]
    [InlineData(Projected, Add + "func f() -> i32\n    return add<i32, SrcU>(1, 2)", DiagnosticCode.NoApplicableOverload_Kd)]
    public void ABoundReferenceIsTheTypeItsProjectionArgumentNames(string conformance, string use, DiagnosticCode? code)
    {
        var c = CompilationTestHelper.ParseSuccess(
            "contract HasItem\n    associate Item\ncontract HasMore: HasItem\n    associate Elem\n    associate HasItem.Item is Elem\nstruct Src\n" +
            "    Self is HasMore\n    Self is Copy\n    associate HasMore.Elem is i32\nstruct SrcI\n    Self is HasItem\n    Self is Copy\n" +
            "    associate HasItem.Item is i32\nstruct SrcU\n    Self is HasItem\n    associate HasItem.Item is u8\ncontract Iter<T>\n    associate Tag\n" +
            $"contract Seq<T>: Iter<T>\nopen struct B<S>\n    S is HasItem\n    {conformance}\nfunc use<T>(x: ref/T) -> ()\n    T is Iter<i32>\n    ()\n{use}");
        Assert.True(c.Bind().IsComplete == (code is null), Describe(c));
        if (code is { } expected)
        {
            Assert.Contains(c.Binding.Issues, x => x.Code == expected);
        }
    }

    [Theory]
    [InlineData("public", "public", "internal", false)]
    [InlineData("internal", "public", "internal", true)]
    [InlineData("public", "internal", "internal", true)]
    [InlineData("public", "public", "public", true)]
    public void WitnessAccessCoversTheEffectiveConformanceDomain(string typeAccess, string contractAccess, string memberAccess, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"{contractAccess} contract C\n    func f()\n{typeAccess} struct S\n    Self is C\n    {memberAccess} func f() => ()");
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmContractBindingReusesMetadataAndCallStorage()
    {
        var source = "contract A\n    associate E\n    func read(self: ref/Self) -> E\ncontract B: A\n    Self.(A).E is i32\nstruct S\n    Self is B\n    public func read(self: ref/Self) -> i32 => 1\nfunc use<T>(x: ref/T)\n    T is B\n";
        source += string.Concat(Enumerable.Repeat("    x.read()\n", 128));
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        var allocated = AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final));
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        Assert.Equal(0, allocated);
    }

    // PLAN D-942 (R7-N5 B3-2; SPEC 9.6, 23.1.2; DIAGNOSTICS rule 3): a member access's requirement group is its pass's working state.
    // An edit that replaces only `x`'s Type node (`ref/T` under `T is Reader` -> `ref/i32`) leaves `x.size` unlooked-up through
    // requirements; the edited Bind reports what a fresh compilation of the edited text reports: the missed Name, not the Property
    // requirement's limit an earlier pass's group would answer.
    [Fact]
    public void AnEditedReceiverReadsNoEarlierPasssRequirementGroup()
    {
        const string Reader = "contract Reader\n    property size: i32 has get\n";
        var c = CompilationTestHelper.Parse(Reader + "func f<T>(x: ref/T) -> i32\n    T is Reader\n    return x.size\n", "Hello.kimi");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        var donor = KotoTree.Walk(CompilationTestHelper.ParseSuccess("func g(x: ref/i32) -> i32 => 1").Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "g").Parameters[0].Type;
        ParseTestHelper.Detach(donor, new CodeBlockKoto(donor.CodeContext));
        Assert.True(KotoHelper.Replace(f, f.Parameters[0].Type, donor));
        Assert.False(c.Bind().IsComplete);
        var fresh = CompilationTestHelper.Parse(Reader + "func f<T>(x: ref/i32) -> i32\n    T is Reader\n    return x.size\n", "Hello.kimi");
        Assert.False(fresh.Bind().IsComplete);
        Assert.Equal([(DiagnosticCode.UnresolvedBinding_Kd, "x.size")], fresh.Binding.Issues.Select(static x => (x.Code, x.Node.ToString())));
        Assert.Equal(fresh.Binding.Issues.Select(static x => (x.Code, x.Node.ToString())), c.Binding.Issues.Select(static x => (x.Code, x.Node.ToString())));
    }

    // SPEC 9.6, 8.6.1 (DIAGNOSTICS rule 3; PLAN G1156): a Property requirement a value reaches through two identities (Reader's and
    // Sized's `size` under both Constraints) is not implemented: the value path takes none (ReceiverMember), and the access is the
    // Unsupported_Kd its requirement group names (MissingFailure), whose gather records nothing.
    [Fact]
    public void APropertyRequirementOfTwoIdentitiesIsTheImplementationsLimit()
    {
        var c = CompilationTestHelper.Parse("contract Reader\n    property size: i32 has get\ncontract Sized\n    property size: i32 has get\nfunc f<T>(x: ref/T) -> i32\n    T is Reader\n    T is Sized\n    return x.size\n", "Hello.kimi");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal([(DiagnosticCode.Unsupported_Kd, "x.size")], c.Binding.Issues.Select(static x => (x.Code, x.Node.ToString())));
    }

    [Fact]
    public void RebindingChecksNewMembersInsteadOfReusingAVerifiedMapping()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f()\nstruct S\n    Self is C\n    public func f() => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var mapping = c.Binding.GetConformance(Container(c, "S").TypeOf()!, Container(c, "C").SymbolOf()!)!;
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, "struct S\n    public func f() => ()");
        Assert.False(c.Bind().IsComplete);
        Assert.False(mapping.IsVerified);
    }

    [Fact]
    public void QualifiedContractNamesUseTheSameRegistrationAndProjectionRules()
    {
        var c = CompilationTestHelper.ParseSuccess("group P\n    public contract C\n        associate E\n        func f() -> E\nstruct S\n    Self is P.C\n    associate P.C.E is i32\n    public func f() -> i32 => 1\nfunc call<T>() -> T.(P.C).E\n    T is P.C\n    return T.f()");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void AssociatedTypeNamesCannotBeSilentlyHiddenByAChildDeclaration()
    {
        var c = CompilationTestHelper.ParseSuccess("contract A\n    associate E\ncontract B: A\n    associate E\n    func f() -> E");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.AmbiguousBinding_Kd);
    }

    // SPEC 8.5.5, 23.1.2: the cyclic specifications are invalid; the conformance's completeness names them and they rest on it, so the
    // cycle keeps its first record, the conformance's, on which every use rests (G34-8; R7-E5 c2-rw).
    [Fact]
    public void AssociatedIdentityCyclesCannotValidateAnImplementation()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate E\n    associate F\nstruct S\n    Self is C\n    associate C.E is S.(C).F\n    associate C.F is S.(C).E");
        Assert.False(c.Bind().IsComplete);
        var issue = Assert.Single(c.Binding.Issues);
        Assert.Equal((DiagnosticCode.InvalidAssociatedType_Kd, "Self is C"), (issue.Code, issue.Node.ToString()));
    }

    [Fact]
    public void PublicConformanceCannotExposePrivateAssociatedTypes()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Hidden\npublic contract C\n    associate E\npublic struct S\n    Self is C\n    associate C.E is Hidden");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InaccessibleBinding_Kd);
    }

    [Fact]
    public void PublicRequirementsCannotExposePrivateTypes()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Hidden\npublic contract C\n    func f() -> Hidden");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InaccessibleBinding_Kd);
    }

    // SPEC 9.4.4, 23.1.2, 23.3 (R7-E2 E2-4a; probes a1, a3m, b3a): each (declaration, inaccessible T) pair is its own failed requirement,
    // recorded at the part that shows T (a requirement's parameter or result) and relating T's declaration: the requirement's two pairs
    // are two records (M1), as are a Contract's two inaccessible ancestors, each located at the Contract (its base references are
    // BuildContract's, R7-N2a) and relating its ancestor; a public conformance's binding exposing a private Type is located at the
    // conformance and relates it. The twins name public declarations and are valid.
    [Theory]
    [InlineData("struct H1\nstruct H2\npublic contract C\n    func f(value: H1) -> H2\n", "InaccessibleBinding_Kd 4:19 H1, inaccessible declaration 'H1'|InaccessibleBinding_Kd 4:26 H2, inaccessible declaration 'H2'")] // a1
    [InlineData("public struct H1\npublic struct H2\npublic contract C\n    func f(value: H1) -> H2\n", "")] // a1t
    [InlineData("contract H1\ncontract H2\npublic contract C: H1, H2\n", "InaccessibleBinding_Kd 3:8 contract, inaccessible declaration 'H1'|InaccessibleBinding_Kd 3:8 contract, inaccessible declaration 'H2'")] // a3m
    [InlineData("public contract H1\npublic contract C: H1\n", "")] // a3t
    [InlineData("struct Hidden\npublic contract C\n    associate E\npublic struct S\n    Self is C\n    associate C.E is Hidden\n", "InaccessibleBinding_Kd 5:5 Self is C, inaccessible declaration 'Hidden'")] // b3a
    [InlineData("public struct Hidden\npublic contract C\n    associate E\npublic struct S\n    Self is C\n    associate C.E is Hidden\n", "")] // b3t
    public void EachInaccessibleDeclarationOfAContractIsItsOwnRecord(string source, string records)
        => Assert.Equal(records, string.Join('|', DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n")));

    // SPEC 9.4, 9.5, 23.1.2 (PLAN G1207; R7-E2 E2-4b, probes x1, x1s, x1t, x2): a parent no lookup selects is the resolver's miss, explained
    // by an inaccessible qualifier where one is: a qualified parent naming a private Contract or struct records InaccessibleBinding_Kd at
    // its reference relating it, a missing one UnresolvedBinding_Kd; the Contract keeps its own record over its failed parent. Before E2-4b
    // the reference recorded InvalidConstraint_Kd (another requirement's record). The twin is valid. The miss sits where a Type use's does
    // (C-405 C1, probes x5, x2g with their Type-position twins x5t, x2gt): a walk at its failing qualifier step, a generic at its Name.
    // The site is read from the use's published lookup (R7-N1 e3, F's ruling N1-13 B1, PLAN G1298): a generic whose walk fails at a
    // qualifier records there too, as its plain twin (g2 as x5, g1 as x5t, g3 at `Missing`; before, each at its Name `G.Missing.P` or
    // `Missing.P`), and a requirement too (r1, r1g; before, r1g at `G.Missing.P`), whose owner keeps its record over the failed
    // requirement, which rests on the miss (R7-E5 b2-sel, Q13).
    // The resolver's other outcomes keep their own records (C-405 C2): an inherited Contract reached without its qualifier is
    // QualificationRequired_Kd relating the base clause and the declaration (x6; SPEC 9.5, before E2-4b InvalidConstraint_Kd), and an
    // ambiguity is AmbiguousBinding_Kd alone (x7; its dependent InvalidConstraint_Kd went, M2). The qualified twins are valid.
    [Theory]
    [InlineData("group G\n    contract P\ncontract A: G.P\n", "InaccessibleBinding_Kd 3:13 G.P, inaccessible declaration 'P'")] // x1
    [InlineData("group G\n    struct S\ncontract A: G.S\n", "InaccessibleBinding_Kd 3:13 G.S, inaccessible declaration 'S'")] // x1s
    [InlineData("group G\n    public contract P\ncontract A: G.P\n", "")] // x1t
    [InlineData("contract A: Nope\n", "UnresolvedBinding_Kd 1:13 Nope")] // x2
    [InlineData("group G\n    public contract Q\ncontract A: G.Missing.P\n", "UnresolvedBinding_Kd 3:13 G.Missing")] // x5
    [InlineData("group G\n    public contract Q\nfunc f(x: ref/G.Missing.P) -> () => ()\n", "UnresolvedBinding_Kd 3:15 G.Missing")] // x5t
    [InlineData("contract A: Nope<i32>\n", "UnresolvedBinding_Kd 1:13 Nope")] // x2g
    [InlineData("func f(x: ref/Nope<i32>) -> () => ()\n", "UnresolvedBinding_Kd 1:15 Nope")] // x2gt
    [InlineData("group G\n    public contract Q\ncontract A: G.Missing.P<i32>\n", "UnresolvedBinding_Kd 3:13 G.Missing")] // g2
    [InlineData("group G\n    public contract P<T>\ncontract A: G.P<i32>\n", "")] // g2t
    [InlineData("group G\n    public contract Q\nfunc f(x: ref/G.Missing.P<i32>) -> () => ()\n", "UnresolvedBinding_Kd 3:15 G.Missing")] // g1
    [InlineData("func f(x: ref/Missing.P<i32>) -> () => ()\n", "UnresolvedBinding_Kd 1:15 Missing")] // g3
    [InlineData("group G\n    public contract Q\nstruct S<T>\n    T is G.Missing.P\n", "UnresolvedBinding_Kd 4:10 G.Missing")] // r1
    [InlineData("group G\n    public contract Q\nstruct S<T>\n    T is G.Missing.P<i32>\n", "UnresolvedBinding_Kd 4:10 G.Missing")] // r1g
    [InlineData("open struct B\n    public contract P\n    public init() => ()\nstruct D: B\n    contract A: P\n    public init(): base() => ()\n", "QualificationRequired_Kd 5:17 P, base clause of D, inherited declaration")] // x6
    [InlineData("open struct B\n    public contract P\n    public init() => ()\nstruct D: B\n    contract A: B.P\n    public init(): base() => ()\n", "")] // x6t
    [InlineData("alias G1\nalias G2\ngroup G1\n    public contract P\ngroup G2\n    public contract P\ncontract A: P\n", "AmbiguousBinding_Kd 7:13 P")] // x7
    [InlineData("alias G1\nalias G2\ngroup G1\n    public contract P\ngroup G2\n    public contract P\ncontract A: G1.P\n", "")] // x7t
    public void AParentNoLookupSelectsIsTheResolversMiss(string source, string records)
        => Assert.Equal(records, string.Join('|', DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n")));

    [Theory]
    [InlineData("i32", true)]
    [InlineData("string", false)]
    public void RefiningCopyStillRequiresItsIntrinsicDerivation(string field, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C: Copy\nstruct S\n    Self is C\n    Self is Copy\n    let value: {field}");
        Assert.Equal(valid, c.Bind().IsComplete);
        if (valid)
        {
            Assert.Equal(ConstraintProof.Proven, c.Binding.ProveCopy(Container(c, "S").TypeOf()!, Container(c, "S")));
        }
    }

    [Fact]
    public void RefinementPremisesProveIntrinsicRequirementsInGenericBodies()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C: Copy\nfunc copy<T>(x: T) -> T\n    T is Copy\n    return x\nfunc use<T>(x: T) -> T\n    T is C\n    return copy(x)");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Theory]
    [InlineData("value as left", "value as right", true)]
    [InlineData("left", "right", false)]
    public void IdentificationUsesExternalLabelsButNotInternalNames(string a, string b, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\n    func f({a}: i32)\nstruct S\n    Self is C\n    public func f({b}: i32) => ()");
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    [Fact]
    public void GenericSlotKindsMatterToWitnessIdentification()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f<s/T>(x: s/T)\nstruct S\n    Self is C\n    public func f<T>(x: T) => ()");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.MissingContractImplementation_Kd);
    }

    [Fact]
    public void ImplementationDefaultsDoNotChangeTheRequirementCallContract()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f(x: i32) -> i32\nstruct S\n    Self is C\n    public func f(x: i32 = 1) -> i32 => x\nfunc call<T>() -> i32\n    T is C\n    return T.f()");
        Assert.False(c.Bind().IsComplete);
        Assert.NotNull(c.Binding.GetConformance(Container(c, "S").TypeOf()!, Container(c, "C").SymbolOf()!));
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.NoApplicableOverload_Kd);
    }

    // SPEC 15.3.6: a requirement's result-only Origin never escapes as the requirement's abstract binder; at the call it is a local
    // region of that call.
    [Fact]
    public void ResultOnlyOriginsCannotEscapeAsUnsubstitutedRequirementBinders()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f() -> ref{origin a}/i32\nfunc call<T>()\n    T is C\n    T.f()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.NotNull(call.CallOf());
        var origin = call.TypeOf()!.Origin!;
        Assert.Equal((OriginKind.Inference, true), (origin.Kind, origin.Open));
        Assert.Same(call, origin.Binder);
    }

    [Fact]
    public void GeneratedMembersCanCompleteAProvisionalConformance()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f()\nstruct S\n    Self is C");
        c.Binding.Bind(BindingMode.Provisional);
        var shape = Container(c, "C").SymbolOf()!.Contract;
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, "struct S\n    public func f() => ()");
        Assert.True(c.Binding.Bind(BindingMode.Final).IsComplete, Describe(c));
        Assert.Same(shape, Container(c, "C").SymbolOf()!.Contract);
        var mapping = c.Binding.GetConformance(Container(c, "S").TypeOf()!, Container(c, "C").SymbolOf()!)!;
        Assert.Same(mapping.Witnesses[0].Implementation, mapping.GetImplementation(mapping.Witnesses[0].Identity));
    }

    [Fact]
    public void ReferencedNestedAssociatedContractsSupplyTheirFixedIdentities()
    {
        var c = CompilationTestHelper.ParseSuccess("contract D\n    associate F is i32\ncontract C\n    associate E is D\nfunc f<T>(value: T.(C).E.(D).F) -> i32\n    T is C\n    return value");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void APrivateChildCannotNarrowItsPublicAncestorsConformanceDomain()
    {
        var c = CompilationTestHelper.ParseSuccess("public contract A\n    func f()\ncontract B: A\npublic struct S\n    Self is B\n    internal func f() => ()");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.IncompatibleContractImplementation_Kd);
    }

    [Fact]
    public void ConditionalCopyUsesTheSameRefinementPremiseExpansion()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C: Copy\nstruct S<T>\n    Self is Copy when T is C\n    let value: T");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void WitnessPremisesUseRefinementWithoutLeakingToTheImplementationBody()
    {
        var c = CompilationTestHelper.ParseSuccess("contract A: Copy\ncontract C\n    func f<T>(x: T)\n        T is A\nstruct S\n    Self is C\n    public func f<U>(x: U)\n        U is Copy\n        ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    // SPEC 8.6.3, 8.4.2: a requirement's own identity premise is a premise for compatibility, so the implementation's slots correspond
    // to the requirement's before it normalizes either side; identification never reads it (PLAN G679).
    [Theory]
    [InlineData(PutAtI32 + "U) => ()", "")]
    [InlineData(PutAtI32 + "U)\n        U is i32\n        return", "")]
    [InlineData(PutAtI32 + "U)\n        U is bool\n        return", "IncompatibleContractImplementation_Kd")]
    [InlineData(PutAtI32 + "i32) => ()", "MissingContractImplementation_Kd")]
    [InlineData(PutAtE + "E\n        return", "")]
    [InlineData(PutAtE + "i32\n        return", "UnprovenConstraint_Kd")]
    [InlineData("contract Put\n    func put<U>(self: uniq/Self, u: U)\n        U is i32\nstruct S\n    Self is Put\n    public func put<U>(self: uniq/Self, u: U)\n        U is i32\n        return", "")]
    [InlineData(PutUW + " => ()", "")]
    [InlineData(PutUW + "\n        U is i32\n        return", "UnprovenConstraint_Kd")]
    [InlineData(GetU + "i32 => 0", "")]
    [InlineData(GetU + "bool => true", "IncompatibleContractImplementation_Kd")]
    public void RequirementIdentityPremisesJudgeCorrespondingSlots(string source, string codes) => AssertBindingCodes(source, codes);

    // SPEC 8.4.1: `Self` in a Contract's requirement denotes the conforming Type, never the Contract, so `U is Self` is an identity
    // premise (PLAN G701); a conformance supplies no evidence before its implementations are compatible (8.3.2, 8.3.3). A bound
    // Contract's requirement reads the same (`Put<X>`), and so do a Contract-wide identity of an associated Type and a Contract nested
    // in a struct, whose `Self` is the conformer and not the struct (6.1.4). A call through the requirement proves `U is Self` for the
    // receiver's Type only (8.2.3; the last rows).
    [Theory]
    [InlineData(PutSelf + "S\n        return", "")]
    [InlineData(PutSelf + "Self\n        return", "")]
    [InlineData(PutSelf + "i32\n        return", "IncompatibleContractImplementation_Kd")]
    [InlineData("struct R\n" + PutSelf + "R\n        return", "IncompatibleContractImplementation_Kd")]
    [InlineData("contract Q\n" + PutSelf + "Q\n        return", "IncompatibleContractImplementation_Kd")]
    [InlineData(PutSelf + "Put\n        return", "UnprovenConstraint_Kd")]
    [InlineData("contract C\n    associate E is Self\nstruct S\n    Self is C\n    associate E is S", "")]
    [InlineData("contract C\n    associate E is Self\nstruct S\n    Self is C\n    associate E is i32", "InvalidAssociatedType_Kd")]
    [InlineData("contract Put<X>\n    func put<U>(self: uniq/Self, u: U, x: X)\n        U is Self\nstruct S\n    Self is Put<i32>\n    public func put<U>(self: uniq/Self, u: U, x: i32)\n        U is Self\n        return", "")]
    [InlineData("contract Put<X>\n    func put<U>(self: uniq/Self, u: U, x: X)\n        U is Self\nstruct S\n    Self is Put<i32>\n    public func put<U>(self: uniq/Self, u: U, x: i32)\n        U is Put<i32>\n        return", "UnprovenConstraint_Kd")]
    [InlineData("struct S\n    contract C\n        func put<U>(self: ref/Self, u: U)\n            U is Self\n    Self is C\n    public func put<U>(self: ref/Self, u: U)\n        U is S\n        return", "")]
    [InlineData("contract Put\n    func put<U>(self: ref/Self, u: U) -> i32\n        U is Self\nfunc call<T>(a: ref/T, b: T) -> i32\n    T is Put\n    return a.put(b@move)", "")]
    [InlineData("contract Put\n    func put<U>(self: ref/Self, u: U) -> i32\n        U is Self\nfunc call<T, V>(a: ref/T, b: V) -> i32\n    T is Put\n    V is Put\n    return a.put(b@move)", "UnprovenConstraint_Kd")]
    public void RequirementSelfNamesTheConformingType(string source, string codes) => AssertBindingCodes(source, codes);

    // SPEC 8.6.3, 15.3.7, 15.6.1: implementation matching is a whole-contract comparison, so its proofs assume the own well-formedness of
    // the requirement as substituted: under `Self` = `View{source}`, `self: ref/Self` gives `source outlives self`, so a result or getter
    // at `{source}` gives at least the required guarantee, as Slice's `index` does (SPEC 4.7.1). The premise relates `source` to `self`
    // alone: never to `static`, to another input or to a requirement without a receiver, and never the reverse.
    [Theory]
    [InlineData("contract L\n    func lend(self: ref/Self) -> ref{self}/i32\n" + ViewIsL + "    public func lend(self: ref/Self) -> ref{self.source}/i32 => self.data", "")]
    [InlineData("struct W<T> {origin source}\n    Self is Indexable<isize>\n    associate Element is T\n    let data: ref{source}/T\n    public func index(self: ref/Self, key: ref/isize) -> ref{source}/T => self.data", "")]
    [InlineData("contract L\n    property item: ref/i32\n        get(self: ref/Self)\n" + ViewIsL + "    public computed item: ref{source}/i32\n        get(self: ref/Self) => self.data", "")]
    [InlineData("contract L\n    func lend(self: ref/Self) -> ref{static}/i32\n" + ViewIsL + "    public func lend(self: ref/Self) -> ref{self.source}/i32 => self.data", "IncompatibleContractImplementation_Kd")]
    [InlineData("contract L\n    func lend(self: ref/Self, other: ref/i32) -> ref{other}/i32\n" + ViewIsL + "    public func lend(self: ref/Self, other: ref/i32) -> ref{self.source}/i32 => self.data", "IncompatibleContractImplementation_Kd")]
    [InlineData("contract L\n    func make(x: ref/i32) -> ref{x}/i32\n" + ViewIsL + "    public func make(x: ref/i32) -> ref{source}/i32 => $abort(\"none\")", "IncompatibleContractImplementation_Kd")]
    [InlineData("contract L\n    func take(self: ref/Self, x: ref{self}/i32) -> ()\n" + ViewIsL + "    public func take(self: ref/Self, x: ref{self.source}/i32) -> () => ()", "IncompatibleContractImplementation_Kd")]
    [InlineData("contract L\n    property item: ref{static}/i32\n        get(self: ref/Self)\n" + ViewIsL + "    public computed item: ref{source}/i32\n        get(self: ref/Self) => self.data", "IncompatibleContractImplementation_Kd")]
    public void ResultOriginsAssumeTheSubstitutedRequirementWellFormed(string source, string codes) => AssertBindingCodes(source, codes);

    // SPEC 8.4.3, 8.7.1: a compiler-intrinsic Contract the capability engine judges is a refinement parent; a conformance to the child
    // entails the parent by the parent's own judgment (SPEC 8.7.2 to 8.7.4), and `T is C` supplies it with what it supplies (PLAN G717).
    // A Contract that requires Copy never opts a conforming Type in: the Type's own `Self is Copy` does (3.5.2).
    // The rows from NPay on ask the clauses of a Contract's body.
    [Theory]
    [InlineData("contract C: PrimitiveInteger", "")]
    [InlineData("contract C: Kimi.PrimitiveInteger", "")]
    [InlineData("contract D\ncontract C: D, PrimitiveInteger", "")]
    [InlineData("contract B: PrimitiveInteger\ncontract C<K>: B", "")]
    [InlineData("contract C: Sealed", "")]
    [InlineData("contract C: Callable", "InvalidConstraint_Kd")] // SPEC 8.7.1: Callable is written only as Callable<r, S> or Callable<S> in a Constraint.
    [InlineData("contract C: Callable<(i32) -> i32>", "InvalidConstraint_Kd")]
    [InlineData("func f<F>(g: F) -> F\n    F is Callable\n    return g@move", "InvalidConstraint_Kd")]
    [InlineData("contract C: PrimitiveInteger, Nope", "UnresolvedBinding_Kd")] // Nope: the resolver's miss (SPEC 9.5; PLAN G1207)
    [InlineData("contract C: Copy\nstruct S\n    Self is C\n    var x: i32", "UnsatisfiedConstraint_Kd")]
    [InlineData("contract C\n    Self is Copy\nstruct S\n    Self is C\n    var x: i32", "InvalidConstraint_Kd")] // The body form is no requirement (R7-M736).
    [InlineData("contract B: Copy\ncontract C: B\nenum E\n    Self is C\n    A", "UnsatisfiedConstraint_Kd")]
    [InlineData("contract B: Copy\ncontract C: B\nenum E\n    Self is Copy\n    Self is C\n    A", "")]
    [InlineData("contract C: Copy\nstruct S<T>\n    Self is Copy when T is Copy\n    Self is C when T is Copy\n    var x: T", "")]
    [InlineData("contract C: Copy\nstruct S<T>\n    Self is C when T is Copy\n    var x: T", "UnsatisfiedConstraint_Kd")]
    [InlineData("contract C: Copy\nstruct S<T>\n    Self is Copy when T is Copy\n    Self is C\n    var x: T", "UnprovenConstraint_Kd")]
    [InlineData("contract C: Copy\nopen struct A\n    Self is Copy\n    var x: i32\nstruct D: A\n    Self is C", "UnsatisfiedConstraint_Kd")]
    [InlineData("contract C: ObjectPayload\nstruct S<T>\n    Self is not ObjectPayload\n    var x: T\n    Self is C when T is Copy", "UnsatisfiedConstraint_Kd")]
    [InlineData("contract C: ObjectPayload\nopen struct A\n    Self is not ObjectPayload\n    var x: i32\nstruct D: A\n    Self is C", "UnsatisfiedConstraint_Kd")]
    [InlineData("contract C: PrimitiveInteger\nfunc at<T>(xs: ref/Array<i32>, i: T) -> i32\n    T is C\n    return xs[i]", "")]
    [InlineData("contract C: PrimitiveInteger\nfunc wide<T>(a: T) -> i64\n    T is C\n    return a@i64", "")]
    [InlineData("contract C: PrimitiveInteger\nstruct S\n    Self is C\n    var x: i32", "MissingContractImplementation_Kd UnsatisfiedConstraint_Kd")] // u4-sub (S1, Q13): five MissingContractImplementation_Kd beside the kept UnsatisfiedConstraint_Kd (S's Copy and PrimitiveInteger, SPEC 23.1.2)
    [InlineData("contract B: PrimitiveInteger\ncontract C: B\nenum E\n    Self is C\n    A", "MissingContractImplementation_Kd UnsatisfiedConstraint_Kd")] // the same
    [InlineData("contract C: ObjectPayload\nstruct S\n    Self is C\n    var x: i32", "")]
    [InlineData("contract C: ObjectPayload\nstruct S\n    Self is not ObjectPayload\n    Self is C\n    var x: i32", "UnsatisfiedConstraint_Kd")]
    [InlineData("contract B: ObjectPayload\ncontract C: B\nstruct S\n    Self is not ObjectPayload\n    Self is C\n    var x: i32", "UnsatisfiedConstraint_Kd")]
    [InlineData("contract C: PrimitiveInteger\n" + NeedOf + "PrimitiveInteger" + UseOfC, "")]
    [InlineData("contract B: PrimitiveInteger\ncontract C: B\n" + NeedOf + "PrimitiveInteger" + UseOfC, "")]
    [InlineData("contract C\n" + NeedOf + "PrimitiveInteger" + UseOfC, "UnprovenConstraint_Kd")]
    [InlineData("contract C: PrimitiveInteger\n" + NeedOf + "Copy" + UseOfC, "")]
    [InlineData("contract B: PrimitiveInteger\ncontract C: B\n" + NeedOf + "Owned" + UseOfC, "")]
    [InlineData("contract C\n" + NeedOf + "Copy" + UseOfC, "UnprovenConstraint_Kd")]
    [InlineData("contract C: PrimitiveInteger\nfunc add<T>(a: T, b: T) -> T\n    T is C\n    return a + b", "")]
    [InlineData("contract C\nfunc add<T>(a: T, b: T) -> T\n    T is C\n    return a + b", "UnprovenConstraint_Kd")] // PLAN G1356, Q13: was ArithmeticSelection_Kd
    [InlineData("contract C: PrimitiveInteger\nfunc same<T>(a: T, b: T) -> bool\n    T is C\n    return a == b", "")]
    [InlineData("contract C: PrimitiveInteger\nfunc zero<T>() -> T\n    T is C\n    return 0", "")]
    [InlineData("contract C: Owned", "")] // HOwned: SPEC 8.7.1
    [InlineData("contract C: ::Kimi.Copy, Kimi.Owned", "")] // Rooted: SPEC 8.7.1, 9.5
    [InlineData("contract C\n    Self is not ObjectPayload", "")] // NPay: SPEC 8.7.1, the negation
    [InlineData("contract Node\n    associate Child\ncontract C: Node, Copy\n    Self.(Node).Child is Copy", "")] // CopyNode: SPEC 8.5.3, a projection of `Self`
    [InlineData("contract C\n    #if false\n        Self is Copy", "")] // Sel: SPEC 19.4, excluded syntax
    [InlineData("contract Bag\n    associate Item is Copy\n    func take<T>(self: ref/Self, x: T) -> i32\n        T is Copy", "")] // Of-self: SPEC 8.7.1, no clause on `Self`
    public void JudgedIntrinsicParentsRefineOrdinarily(string source, string codes) => AssertBindingCodes(source, codes);

    // SPEC 8.4.3, 8.7.1 (DECISIONS R7-M736): a Contract requires a compiler-intrinsic Contract of its `Self` only as a refinement parent, so a Contract-wide
    // `Self is X` is one error at the clause, as `Self is B` is for a user Contract B: in every spelling, beside the parent too, in a generic and in a nested
    // Contract and where `#if` selects it. The Contract's own object forms, a conformer and the Copy or Owned that it declares report nothing more.
    [Theory]
    [InlineData("copy", "contract B\n    Self is Copy", "InvalidConstraint_Kd: Self is Copy")]
    [InlineData("owned", "contract B\n    Self is Owned", "InvalidConstraint_Kd: Self is Owned")]
    [InlineData("payload", "contract B\n    Self is ObjectPayload", "InvalidConstraint_Kd: Self is ObjectPayload")]
    [InlineData("payload, objref over Self", "contract Named\n    Self is ObjectPayload\n    func get(self: objref/Self) -> i32", "InvalidConstraint_Kd: Self is ObjectPayload")]
    [InlineData("a generic Contract", "contract G<T>\n    Self is Copy", "InvalidConstraint_Kd: Self is Copy")]
    [InlineData("a nested Contract", "struct S\n    contract G\n        Self is Copy", "InvalidConstraint_Kd: Self is Copy")]
    [InlineData("selected by #if", "contract Sel2\n    #if true\n        Self is Copy", "InvalidConstraint_Kd: Self is Copy")]
    [InlineData("parentheses", "contract A\n    Self is (Copy)", "InvalidConstraint_Kd: Self is (Copy)")]
    [InlineData("qualified", "contract B\n    Self is Kimi.Copy", "InvalidConstraint_Kd: Self is Kimi.Copy")]
    [InlineData("rooted", "contract C\n    Self is ::Kimi.Owned", "InvalidConstraint_Kd: Self is ::Kimi.Owned")]
    [InlineData("beside the parent", "contract Dup: Copy\n    Self is Copy", "InvalidConstraint_Kd: Self is Copy")]
    [InlineData("a conformer that is not Copy", "contract Named\n    Self is Copy\nstruct S\n    Self is Named\n    var x: i32 = 0\nfunc f<T>(x: T) -> ()\n    T is Named\n    ()", "InvalidConstraint_Kd: Self is Copy")]
    [InlineData("a conformer that is Copy", "contract Named\n    Self is Copy\nstruct S\n    Self is Kimi.Copy\n    Self is Named\n    var x: i32 = 0\nfunc f<T>(x: T) -> ()\n    T is Named\n    ()", "InvalidConstraint_Kd: Self is Copy")]
    [InlineData("a conditional Copy", "contract HC\n    Self is Copy\n    func get(self: ref/Self) -> i32\nstruct BadH<T>\n    Self is Copy when T is Copy\n    Self is HC when T is Equatable\n    var x: T\n    public func get(self: ref/Self) -> i32 => 1", "InvalidConstraint_Kd: Self is Copy")]
    [InlineData("a conditional Owned", "contract HC\n    Self is Owned\n    func get(self: ref/Self) -> i32\nstruct BadH<T>\n    Self is Owned when T is Owned\n    Self is HC when T is Equatable\n    var x: T\n    public func get(self: ref/Self) -> i32 => 1", "InvalidConstraint_Kd: Self is Owned")]
    [InlineData("a condition", "contract C\n    Self is Copy when Self is Owned", "InvalidConstraint_Kd: Self is Copy when Self is Owned")]
    [InlineData("a conjunction", "contract C\n    Self is Copy and Owned", "InvalidConstraint_Kd: Self is Copy and Owned")]
    [InlineData("Sealed", "contract C\n    Self is Sealed", "InvalidConstraint_Kd: Self is Sealed")]
    [InlineData("PrimitiveInteger", "contract C\n    Self is PrimitiveInteger", "InvalidConstraint_Kd: Self is PrimitiveInteger")]
    [InlineData("Callable", "contract C\n    Self is Callable<(i32) -> i32>", "InvalidConstraint_Kd: Self is Callable<(i32) -> i32>")]
    public void AContractWideIntrinsicSelfClauseIsAnError(string form, string program, string records)
    {
        CompilationTestHelper.AssertBindingRecordsAtLines(form, program, records);
        Assert.Single(CompilationTestHelper.BindingErrors(MinimalEmissionTest.Analyze(program))); // Lines take two records at one clause as one.
    }

    // SPEC 8.6.1, 23.1.2 (O-639 (e) S1 C1): a refuted part keeps its record beside the check's own records. A conformance check that records a
    // part of its clause (here the missing `f`, 8.6.3) also records the parts that answered Refuted, each an independent failed requirement: an
    // intrinsic ancestor (c1-k-m: Copy, 8.7.1, 3.5.2), a Contract clause (c1-cl-m: `i32 is Marker`, 8.4.3), a refuted Contract requirement
    // `associate Item is Marker` (c1-assoc-m: `i32 is Marker`, 8.5.1) and a specification, the specification arm (c1-spec-m: `associate C.Item
    // is i32 and Marker`, 8.5.1). A refuted part alone keeps its clause's record (c1-k, c1-assoc, c1-cl, c1-spec); a Copy the Type opts into is
    // not refuted (c1-k-m-copy).
    [Theory]
    [InlineData("contract C: Copy\n    func f(self: ref/Self) -> i32\nstruct S\n    Self is C\n    var x: i32", "MissingContractImplementation_Kd UnsatisfiedConstraint_Kd")] // c1-k-m
    [InlineData("contract Marker\ncontract C\n    associate Item\n    Self.(C).Item is Marker\n    func f(self: ref/Self) -> i32\nstruct S\n    Self is C\n    associate C.Item is i32\n    var x: i32", "MissingContractImplementation_Kd UnsatisfiedConstraint_Kd")] // c1-cl-m
    [InlineData("contract Marker\ncontract C\n    associate Item is Marker\n    func f(self: ref/Self) -> i32\nstruct S\n    Self is C\n    associate C.Item is i32\n    var x: i32", "MissingContractImplementation_Kd UnsatisfiedConstraint_Kd")] // c1-assoc-m
    [InlineData("contract Marker\ncontract C\n    associate Item\n    func f(self: ref/Self) -> i32\nstruct S\n    Self is C\n    associate C.Item is i32 and Marker\n    var x: i32", "MissingContractImplementation_Kd UnsatisfiedConstraint_Kd")] // c1-spec-m
    [InlineData("contract C: Copy\n    func f(self: ref/Self) -> i32\nstruct S\n    Self is C\n    var x: i32\n    public func f(self: ref/Self) -> i32 => 1", "UnsatisfiedConstraint_Kd")] // c1-k
    [InlineData("contract Marker\ncontract C\n    associate Item\n    Self.(C).Item is Marker\n    func f(self: ref/Self) -> i32\nstruct S\n    Self is C\n    associate C.Item is i32\n    var x: i32\n    public func f(self: ref/Self) -> i32 => 1", "UnsatisfiedConstraint_Kd")] // c1-cl
    [InlineData("contract Marker\ncontract C\n    associate Item is Marker\n    func f(self: ref/Self) -> i32\nstruct S\n    Self is C\n    associate C.Item is i32\n    var x: i32\n    public func f(self: ref/Self) -> i32 => 1", "UnsatisfiedConstraint_Kd")] // c1-assoc
    [InlineData("contract Marker\ncontract C\n    associate Item\n    func f(self: ref/Self) -> i32\nstruct S\n    Self is C\n    associate C.Item is i32 and Marker\n    var x: i32\n    public func f(self: ref/Self) -> i32 => 1", "UnsatisfiedConstraint_Kd")] // c1-spec
    [InlineData("contract C: Copy\n    func f(self: ref/Self) -> i32\nstruct S\n    Self is Copy\n    Self is C\n    var x: i32", "MissingContractImplementation_Kd")] // c1-k-m-copy
    public void ARefutedPartKeepsItsRecordBesideTheChecksOwnRecords(string source, string codes) => AssertBindingCodes(source, codes);

    // SPEC 8.6.3, 9.1, 23.1.2: each requirement that a Type fails is a record at the one clause, and its last fact names the requirement: the Contract, the
    // Name and a function's Type parameters and input Types, which tell overloads apart. So does one that fails an Origin condition or a Callable premise.
    [Theory]
    [InlineData("contract C\n    func put(self: ref/Self, x: i32) -> i32\n    func put(self, x: string) -> i32\nstruct S\n    Self is C", "Missing C.put(ref/Self, i32) | Missing C.put(ref/Self, string)")]
    [InlineData("contract C\n    func one() -> i32\n    func take<T, s/U>(x: T, y: Option<s/U>)\nstruct S\n    Self is C", "Missing C.one() | Missing C.take<T, s/U>(T, Option<s/U>)")]
    [InlineData("contract P\n    func f(self: ref/Self) -> i32\ncontract C: P\n    func f(self: ref/Self) -> i32\nstruct S\n    Self is C", "Missing P.f(ref/Self) | Missing C.f(ref/Self)")]
    [InlineData("contract C\n    func one(self: ref/Self) -> i32\n    func two(self: ref/Self) -> i32\nstruct S\n    Self is C\n    public func one(self: ref/Self) -> bool => true\n    public func two(self: ref/Self) -> bool => true", "Incompatible C.one(ref/Self) | Incompatible C.two(ref/Self)")]
    [InlineData("contract C\n    property width: i32 has get\n    property height: i32 has get\nstruct S\n    Self is C", "Incompatible C.width | Incompatible C.height")]
    [InlineData("contract C\n    func one(self: ref/Self, x: i32) -> i32\n    func two(self: ref/Self, x: i32) -> i32\nstruct S<T>\n    Self is C when T is i32\n    public func one(self: ref/Self, x: i32) -> i32 => 1\n    public func one(self: ref/Self, x: T) -> i32 => 2\n    public func two(self: ref/Self, x: i32) -> i32 => 1\n    public func two(self: ref/Self, x: T) -> i32 => 2", "Ambiguous C.one(ref/Self, i32) | Ambiguous C.two(ref/Self, i32)")]
    [InlineData("contract C\n    associate X\nstruct S\n    internal alias Mine = Self.X\n    Self is C\n    associate X is Mine", "InvalidAssociatedType C.X")]
    [InlineData("group A\n    public contract C\n        func f(self: ref/Self) -> i32\ngroup B\n    public contract C\n        func f(self: ref/Self) -> i32\ncontract D: A.C, B.C\nstruct S\n    Self is D", "Missing A.C.f(ref/Self) | Missing B.C.f(ref/Self)")]
    [InlineData("contract Codec\n    func read(self: ref/Self) -> i32\n    func read<T>(self: ref/Self) -> Option<T>\nstruct Buffer\n    Self is Codec\n    let size: i32", "Missing Codec.read(ref/Self) | Missing Codec.read<T>(ref/Self)")]
    [InlineData("contract Desk\n    associate Finder{origin o}\n    func show {origin u} (self: ref/Self, find: ref/Self.Finder{u}) -> ref{u}/string\n    func show {origin u} (self: ref/Self, find: ref/Self.Finder{u}, times: i32) -> ref{u}/string\nstruct Find {origin x, origin o}\n    public let first: (ref{x}/Array<string>) -> ref{o}/string\nstruct Names {origin x}\n    Self is Desk\n    associate Finder{origin o} is Find{x: x, o: o}\n    let all: ref{x}/Array<string>\n    public func show(self: ref/Self, find: ref/Find{x: x}) -> ref{find.o}/string => find.first(self.all)\n    public func show(self: ref/Self, find: ref/Find{x: x}, times: i32) -> ref{find.o}/string => find.first(self.all)", "Incompatible Desk.show(ref/Self, ref/Self.Finder{u}) | Incompatible Desk.show(ref/Self, ref/Self.Finder{u}, i32)")]
    [InlineData("contract Mapper\n    func map<F>(self: ref/Self, f: ref/F) -> i32\n        F is Callable<(i32) -> i32>\n    func map<F>(self: ref/Self, f: ref/F, from: i32) -> i32\n        F is Callable<(i32) -> i32>\nstruct Table\n    Self is Mapper\n    let size: i32\n    public func map<F>(self: ref/Self, f: ref/F) -> i32\n        F is Callable<(i32) -> i32>\n            effect confined\n        return f(1)\n    public func map<F>(self: ref/Self, f: ref/F, from: i32) -> i32\n        F is Callable<(i32) -> i32>\n            effect confined\n        return f(from)", "Incompatible Mapper.map<F>(ref/Self, ref/F) | Incompatible Mapper.map<F>(ref/Self, ref/F, i32)")]
    public void AConformancesRecordNamesItsRequirement(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.Check(source + "\n").Diagnostics.Where(static x => x.Related?.Any(static related => related.Role == "requirement") == true).Select(static x =>
            $"{x.Code.Replace("ContractImplementation_Kd", null, StringComparison.Ordinal).Replace("Binding_Kd", null, StringComparison.Ordinal).Replace("_Kd", null, StringComparison.Ordinal)} {(x.Reason is [.., { Name: "requirement" } fact] ? fact.Value : "no fact")}")));

    // SPEC 8.3.1, 8.6.3, 23.1.2 (Q-1830; PLAN G893, G1352): a conformance whose comparison with a requirement is an Error rests on what failed, and has
    // no record beside it: an attribute that is not read, on the declaration, on a parameter or on a Property; a misspelled Type or Contract name in the
    // implementation, in the requirement or in the condition; a Type that is less accessible; a failed Field. A Signature that does not fit is a failure of its own, whatever
    // else failed at the declaration (the rows with -r), and so are a clause that the requirement does not give, a missing requirement and an error in the body.
    // What rests is silent for itself alone: beside it another part of the conformance that is unproven keeps its record (the rows own clause*).
    [Theory]
    [InlineData("w-attr", ShowWide, "Shown", "#Wrong\n    public func show(self, wide: bool) -> i32 => 1", "1*UnresolvedBinding_Kd")]
    [InlineData("w-attr-r", ShowWide, "Shown", "#Wrong\n    public func show(self, wide: bool) -> string => \"\"", "1*IncompatibleContractImplementation_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("w-attr-2", ShowWide + "\n    func hide(self) -> i32", "Shown", "#Wrong\n    public func show(self, wide: bool) -> i32 => 1", "1*MissingContractImplementation_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("two, one attribute", ShowWide + "\n    func hide(self) -> i32", "Shown", "#Wrong\n    public func show(self, wide: bool) -> i32 => 1\n    public func hide(self) -> string => \"\"", "1*IncompatibleContractImplementation_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("recursive", ShowWide, "Shown", "#Wrong\n    public func show(self, wide: bool) -> i32 => if wide => self.show(false) else => 1", "1*UnresolvedBinding_Kd")]
    [InlineData("parameter", ShowWide, "Shown", "public func show(self, #Wrong wide: bool) -> i32 => 1", "1*UnresolvedBinding_Kd")]
    [InlineData("parameter-r", ShowWide, "Shown", "public func show(self, #Wrong wide: bool) -> string => \"\"", "1*IncompatibleContractImplementation_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("Property", SizedGet, "Sized", "#Wrong\n    public computed size: i32\n        get() => 1", "1*UnresolvedBinding_Kd")]
    [InlineData("Property-r", SizedGet, "Sized", "#Wrong\n    public computed size: string\n        get() => \"\"", "1*IncompatibleContractImplementation_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("Field", SizedGet, "Sized", "#Wrong\n    public var size: i32 = 0", "1*UnresolvedBinding_Kd")]
    [InlineData("Field-r", SizedGet, "Sized", "#Wrong\n    public var size: string = \"\"", "1*IncompatibleContractImplementation_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("w-res", ShowWide, "Shown", "public func show(self, wide: bool) -> Wrong => 1", "1*UnresolvedBinding_Kd")]
    [InlineData("own clause", ShowHide, "Shown", "public func show(self, wide: bool) -> Wrong => 1\n    " + HideCopy, "1*UnprovenConstraint_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("own clause, first", ShowHide, "Shown", HideCopy + "\n    public func show(self, wide: bool) -> Wrong => 1", "1*UnprovenConstraint_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("own clause, refined", ShowWide + "\ncontract Told: Shown\n    func hide<T>(self, x: ref/T) -> i32", "Told", "public func show(self, wide: bool) -> Wrong => 1\n    " + HideCopy, "1*UnprovenConstraint_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("own clause, attribute", ShowHide, "Shown", "#Wrong\n    public func show(self, wide: bool) -> i32 => 1\n    " + HideCopy, "1*UnprovenConstraint_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("own clause of an associated Type", "contract Src\n    associate Item is Copy\n    func read(self) -> i32\ncontract None\npublic struct Held<T>\n    Self is Src\n    associate Src.Item is T\n    public func read(self) -> Wrong => 1", "None", "public init() => ()", "1*UnprovenConstraint_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("condition", Conditional + "public func hide(self) -> i32 => 2", "None", "public init() => ()", "1*UnresolvedBinding_Kd")]
    [InlineData("condition-r", Conditional + "public func hide(self) -> string => \"\"", "None", "public init() => ()", "1*IncompatibleContractImplementation_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("condition, one missing", Conditional + "public func other(self) -> i32 => 2", "None", "public init() => ()", "1*MissingContractImplementation_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("w-prop-r", SizedGet, "Sized", "public computed size: Wrong\n        get() => 1", "1*UnresolvedBinding_Kd")]
    [InlineData("clause", PutRef, "Puts", "public func put<T>(self, x: ref/T) -> i32\n        T is Wrong\n        return 1", "1*UnresolvedBinding_Kd")]
    [InlineData("clause-r", PutRef, "Puts", "public func put<T>(self, x: ref/T) -> string\n        T is Wrong\n        return \"\"", "1*IncompatibleContractImplementation_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("clause not given", PutRef, "Puts", "#Wrong\n    public func put<T>(self, x: ref/T) -> i32\n        T is Copy\n        return 1", "1*UnprovenConstraint_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("requirement's result", "contract Shown\n    func show(self, wide: bool) -> Wrong", "Shown", "public func show(self, wide: bool) -> i32 => 1", "1*UnresolvedBinding_Kd")]
    [InlineData("requirement's input", "contract Shown\n    func show(self, wide: Wrong) -> i32", "Shown", "public func show(self, wide: bool) -> i32 => 1", "1*UnresolvedBinding_Kd")]
    [InlineData("and the body", "contract Shown\n    func show(self, wide: bool) -> Wrong", "Shown", "public func show(self, wide: bool) -> i32 => \"\"", "1*TypeMismatch_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("one Type twice", "contract Pairs<K, V>\n    func pick(self, k: ref/K, v: V) -> i32", "Pairs<i32, i32>", "#Wrong\n    public func pick(self, k: ref/i32, v: i32) -> i32 => v", "1*UnresolvedBinding_Kd")]
    [InlineData("a Field's Constraint", "public contract C7\n    property b: Box7<Self> has get\npublic struct Box7<T>\n    T is C7\n    Self is Copy", "C7", "public var b: Box7<S>", "1*UnprovenConstraint_Kd")]
    public void AConformanceRestsOnAFailedImplementation(string form, string contract, string reference, string members, string records)
        => Assert.Equal(form + ": " + records, form + ": " + DiagnosticCorpus.RecordProfile($"{contract}\npublic struct S\n    Self is {reference}\n    {members}\n"));

    // SPEC 9.1, 23.1.2 (PLAN G4010, G1352): as above over a Duplicate. Two implementations that match rest on it, what infers an associated Type too; one that
    // matches is judged by its Signature, so one that does not fit and one that is missing keep their records; so does a requirement that is a duplicate. What
    // is ambiguous without the later of the pair too (a third*), or beside another failure of one of the two (not a pair), is no Duplicate's doing.
    [Theory]
    [InlineData("w-dup", ShowWide, "Shown", "public func show(self, wide: bool) -> i32 => 1\n    public func show(self, wide: bool) -> i32 => 2", "1*DuplicateBinding_Kd")]
    [InlineData("w-dup-d", ShowWide, "Shown", "public func show(self, wide: bool) -> i32 => 1\n    public func show(self, wide: bool, deep: bool = false) -> i32 => 2", "1*DuplicateBinding_Kd")]
    [InlineData("w-dup-d-r", ShowWide, "Shown", "public func show(self, wide: bool) -> string => \"\"\n    public func show(self, wide: bool, deep: bool = false) -> i32 => 2", "1*DuplicateBinding_Kd 1*IncompatibleContractImplementation_Kd")]
    [InlineData("w-dup-2", ShowWide, "Shown", "public func show(self, wide: string) -> i32 => 1\n    public func show(self, wide: string) -> i32 => 2", "1*DuplicateBinding_Kd 1*MissingContractImplementation_Kd")]
    [InlineData("w-dup-hide", ShowWide + "\n    func hide(self) -> i32", "Shown", "public func show(self, wide: bool) -> i32 => 1\n    public func show(self, wide: bool) -> i32 => 2", "1*DuplicateBinding_Kd 1*MissingContractImplementation_Kd")]
    [InlineData("w-dup-as", "contract Src\n    associate Item\n    func read(self) -> Self.Item", "Src", "public func read(self) -> i32 => 1\n    public func read(self) -> i32 => 2", "1*DuplicateBinding_Kd")]
    [InlineData("w-dup-req", ShowWide + "\n    func show(self, wide: bool) -> i32", "Shown", "public func show(self, wide: bool) -> i32 => 1", "1*DuplicateBinding_Kd")]
    [InlineData("w-dup-req-r", ShowWide + "\n    func show(self, wide: bool) -> i32", "Shown", "public func show(self, wide: bool) -> string => \"\"", "1*DuplicateBinding_Kd 2*IncompatibleContractImplementation_Kd")]
    [InlineData("w-dup-cl", ShowHide, "Shown", "public func show(self, wide: bool) -> i32 => 1\n    public func show(self, wide: bool) -> i32 => 2\n    " + HideCopy, "1*DuplicateBinding_Kd 1*UnprovenConstraint_Kd")]
    [InlineData("a third", BoxTakes + TakeT + "\n    " + TakeInt + "\n    " + TakeInt, "None", "public init() => ()", "1*AmbiguousBinding_Kd 1*DuplicateBinding_Kd")]
    [InlineData("a third, last", BoxTakes + TakeInt + "\n    " + TakeInt + "\n    " + TakeT, "None", "public init() => ()", "1*AmbiguousBinding_Kd 1*DuplicateBinding_Kd")]
    [InlineData("not a pair", BoxTakes + "#Wrong\n    " + TakeT + "\n    " + TakeInt, "None", "public init() => ()", "1*AmbiguousBinding_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("not a pair, last", BoxTakes + TakeT + "\n    #Wrong\n    " + TakeInt, "None", "public init() => ()", "1*AmbiguousBinding_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("w-prop", SizedGet, "Sized", "public computed size: i32\n        get() => 1\n    public computed size: i32\n        get() => 2", "1*DuplicateBinding_Kd")]
    [InlineData("w-prop, one fits", SizedGet, "Sized", "public computed size: string\n        get() => \"\"\n    public computed size: i32\n        get() => 2", "1*DuplicateBinding_Kd")]
    [InlineData("w-prop, the other fits", SizedGet, "Sized", "public var size: i32 = 0\n    public var size: string = \"\"", "1*DuplicateBinding_Kd")]
    [InlineData("one Type twice", "contract Pairs<K, V>\n    func pick(self, k: ref/K, v: V) -> i32", "Pairs<i32, i32>", "public func pick(self, k: ref/i32, v: i32) -> i32 => v\n    public func pick(self, a: ref/i32, b: i32) -> i32 => b", "1*DuplicateBinding_Kd")]
    public void AConformanceRestsOnADuplicatedImplementation(string form, string contract, string reference, string members, string records)
        => this.AConformanceRestsOnAFailedImplementation(form, contract, reference, members, records);

    // As above: a Type of the implementation that is less accessible than its member.
    [Theory]
    [InlineData("x-acc-w", "func give(self, h: ref/Hidden) -> i32", "public func give(self, h: ref/Hidden) -> i32 => 1", "2*InaccessibleBinding_Kd")]
    [InlineData("x-acc-wr", "func give(self, h: i32) -> i32", "public func give(self, h: i32) -> Hidden => Hidden.init()", "1*InaccessibleBinding_Kd 1*IncompatibleContractImplementation_Kd")]
    public void AConformanceRestsOnALessAccessibleType(string form, string requirement, string implementation, string records)
        => Assert.Equal(form + ": " + records, form + ": " + DiagnosticCorpus.RecordProfile(HiddenType.Replace("REQUIREMENT", requirement).Replace("IMPLEMENTATION", implementation)));

    // SPEC 8.8.3, 23.1.2 (DECISIONS R7-M650): a parent's path through a child Contract "has its own verification, which does not rest on the
    // child's, while the child's conformance rests on it". So where a child's clause fails, by a missing implementation (8.6.3), as a duplicate
    // (8.6.1) or by a condition that does not prove its parent (8.7.1), a valid clause of the Type that reaches the same parent, an intrinsic or
    // a user Contract and in either order, has no record. Each row's valid twin (-v) follows it; F-dup-user's is F-user-v.
    [Theory]
    [InlineData("F-owned", "contract HC: Owned\n    func get(self: ref/Self) -> i32\nstruct S\n    Self is Owned\n    Self is HC\n    var x: i32\n", "MissingContractImplementation_Kd: Self is HC")]
    [InlineData("F-owned-v", "contract HC: Owned\n    func get(self: ref/Self) -> i32\nstruct S\n    Self is Owned\n    Self is HC\n    var x: i32\n    public func get(self: ref/Self) -> i32 => 1\n", "")]
    [InlineData("F-children", "contract A\ncontract B: A\n    func get(self: ref/Self) -> i32\ncontract C: A\n    func put(self: ref/Self) -> i32\nstruct S\n    Self is B\n    Self is C\n    var x: i32\n    public func get(self: ref/Self) -> i32 => 1\n", "MissingContractImplementation_Kd: Self is C")]
    [InlineData("F-children-v", "contract A\ncontract B: A\n    func get(self: ref/Self) -> i32\ncontract C: A\n    func put(self: ref/Self) -> i32\nstruct S\n    Self is B\n    Self is C\n    var x: i32\n    public func get(self: ref/Self) -> i32 => 1\n    public func put(self: ref/Self) -> i32 => 2\n", "")]
    [InlineData("F-user-rev", "contract A\ncontract B: A\n    func get(self: ref/Self) -> i32\nstruct S\n    Self is B\n    Self is A\n    var x: i32\n", "MissingContractImplementation_Kd: Self is B")]
    [InlineData("F-user-rev-v", "contract A\ncontract B: A\n    func get(self: ref/Self) -> i32\nstruct S\n    Self is B\n    Self is A\n    var x: i32\n    public func get(self: ref/Self) -> i32 => 1\n", "")]
    [InlineData("F-dup-user", "contract A\ncontract B: A\n    func get(self: ref/Self) -> i32\nstruct S\n    Self is A\n    Self is B\n    Self is B\n    var x: i32\n    public func get(self: ref/Self) -> i32 => 1\n", "DuplicateBinding_Kd: Self is B")]
    [InlineData("F-user-v", "contract A\ncontract B: A\n    func get(self: ref/Self) -> i32\nstruct S\n    Self is A\n    Self is B\n    var x: i32\n    public func get(self: ref/Self) -> i32 => 1\n", "")]
    [InlineData("X-hcopy", "contract HC: Copy\n    func get(self: ref/Self) -> i32\nstruct H<T>\n    Self is Copy when T is Copy\n    Self is HC when T is Equatable\n    var x: T\n    public func get(self: ref/Self) -> i32 => 1\n", "UnprovenConstraint_Kd: Self is HC when T is Equatable")]
    [InlineData("X-hcopy-v", "contract HC: Copy\n    func get(self: ref/Self) -> i32\nstruct H<T>\n    Self is Copy when T is Copy\n    Self is HC when T is Copy\n    var x: T\n    public func get(self: ref/Self) -> i32 => 1\n", "")]
    public void AFailedClauseLeavesNoRecordAtAnotherPathToItsParent(string form, string program, string records)
        => CompilationTestHelper.AssertBindingRecordsAtLines(form, program + "\npublic func main() => ()", records);

    // SPEC 8.3.2, 8.6.4, 9.6: a member call gathers the requirements of every Contract the premises supply for its receiver, a clause row
    // at depth included (d1: C2's at height 4); one requirement reached by two paths is one (8.6.1), a second same-named requirement is
    // ambiguous (r11, accepted before R7-C2c2 c2-3a read Enumerate's rows), and height 3 has no C2 row (d1n).
    [Theory]
    [InlineData(TreeC2 + C2 + "func f<T>(v: ref/" + Height4 + ") -> i32\n    T is C2\n    return v.name()", "")]
    [InlineData(TreeC2 + "contract Other\n    func name(self: ref/Self) -> i32\n" + C2 + "func f<T>(v: ref/" + Height4 + ") -> i32\n    T is C2\n    " + Height4 + " is Other\n    return v.name()", "AmbiguousBinding_Kd")]
    [InlineData(TreeC2 + C2 + "func f<T>(v: ref/" + Height4 + ") -> i32\n    T is C2\n    " + Height4 + " is Named\n    return v.name()", "")]
    [InlineData(TreeC2 + C2 + "func f<T>(v: ref/T.(Tree).Child.(Tree).Child.(Tree).Child) -> i32\n    T is C2\n    return v.name()", "UnresolvedBinding_Kd")]
    public void AMemberCallGathersTheRequirementsOfEveryRowAtDepth(string source, string codes) => AssertBindingCodes(ContractChain.Expand(source), codes);

    // SPEC 8.3.2, 8.6.4, 15.6: a Contract a clause row proves at depth gives its members (the Middle's R7-C2a a1 consent, R1; an
    // UnresolvedBinding_Kd before R7-C2c2 c2-3a read Enumerate's rows): a member call (f-member-v), one through a stored reference
    // (f-store-v) and a depth-3 chain (r-l3) are accepted; a write while the call's Loan is live is the Loan's conflict (f-member-n).
    // r-l3's `cap<T>` erases a Closure formed in it; `T is Owned` beside `T is CL1` changes nothing, since the Closure's capture is
    // no T (SPEC 7.7.4; DECISIONS R7-M595; r-l3-unowned, the program as c2-3a wrote it, was the Constraint failure).
    [Theory]
    [InlineData(PeekTree + PeekProbe + "    let r = v.peek()\n    return r\n" + PeekMain, "")]
    [InlineData(PeekTree + PeekProbe + "    let r = v.peek()\n    v = b\n    return r\n" + PeekMain, "ComparisonLoanConflict_Kd")]
    [InlineData(PeekTree + PeekStore + PeekMain, "")]
    [InlineData(DepthThreeChain + " and Owned" + DepthThreeCap, "")]
    [InlineData(DepthThreeChain + DepthThreeCap, "")]
    public void AConformanceProvenAtDepthGivesItsMembers(string source, string codes)
    {
        var c = MinimalEmissionTest.Check(ContractChain.Expand(source));
        Assert.Equal(codes, string.Join(" ", TestDiagnostics.Of(c).Select(static x => x.Code)));
    }

    // PLAN G949 S1-b1 d4 (DECISIONS BU-220): an edit that removes a conformance keeps no identity or path of it after the next pass;
    // the overlay drops what the pass did not register at the end of the Bind (before: the identity stayed, unregistered and named).
    [Fact]
    public void AnEditThatRemovesAConformanceKeepsNoIdentityOrPathOfIt()
    {
        var c = Sources("Self is C");
        var (s, contract) = (Container(c, "S").SymbolOf()!, Container(c, "C").SymbolOf()!);
        var impls = Impls(c);
        Assert.NotNull(impls.Find(s, contract));
        ReplaceSelfClause(c, "Self is E");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Null(impls.Find(s, contract));
        Assert.DoesNotContain(impls.Paths, x => ReferenceEquals(x.Contract, contract));
        Assert.DoesNotContain(impls.Identities, x => ReferenceEquals(x.Contract, contract));
    }

    // PLAN G949 S1-r2 (s1r1-design 1.4; review-s1r2 C1): ImplTable's pass view lists only the stores of the pass's modules. Begun again
    // at the overlay's own value (the run's, so no row goes stale) with the source modules alone, it lists the program's paths,
    // identities and Type lists and no library one; the composed lists are that view, then the base's
    // rows, each a library Type's, and they equal the composed lists after the Bind. PLAN G949 S1-1 (B6; ruling 203 (3b)): no pass
    // begins the frozen base again (a write to the frozen layer), so the base's rows are
    // read through a program pass's composed lists, not a library-only view.
    [Fact]
    public void ThePassViewListsOnlyThePassModulesStores()
    {
        var c = Sources("Self is C");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var impls = Impls(c);
        var (paths, identities) = (impls.Paths.ToList(), impls.Identities.ToList());
        impls.Begin(impls.Pass, new(c.SourceModules, null, new()));
        Assert.NotEmpty(impls.InPass.Paths);
        Assert.All(impls.InPass.Paths, static x => Assert.False(Library(x.Type)));
        Assert.All(impls.InPass.Identities, static x => Assert.False(Library(x.Type)));
        Assert.All(impls.InPass.ByType, static x => Assert.All(x, static y => Assert.False(Library(y.Type))));
        var (programPaths, programIdentities) = (impls.InPass.Paths.ToList(), impls.InPass.Identities.ToList());
        var (libraryPaths, libraryIdentities) = (impls.Paths.Skip(programPaths.Count).ToList(), impls.Identities.Skip(programIdentities.Count).ToList());
        Assert.NotEmpty(libraryPaths);
        Assert.All(libraryPaths, static x => Assert.True(Library(x.Type)));
        Assert.All(libraryIdentities, static x => Assert.True(Library(x.Type)));
        Assert.Equal(paths, [.. programPaths, .. libraryPaths]);
        Assert.Equal(identities, [.. programIdentities, .. libraryIdentities]);

        static bool Library(BindingSymbol type) => type.Declaration.Kotonoha.Syntax.IsLibrary;
    }

    // PLAN G949 S1-b1 d8: after an edit that removes one conformance and adds another, Identities lists the pass's registrations in
    // their order, the program's first (before: the removed identity kept its place and the added one followed every other).
    [Fact]
    public void IdentitiesAfterAnEditFollowTheRegistrationOrder()
    {
        var c = Sources("Self is C");
        ReplaceSelfClause(c, "Self is E");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(["S: E", "T: D"], Impls(c).Identities.Where(static x => !x.Type.Declaration.Kotonoha.Syntax.IsLibrary).Select(static x => x.Type.Name + ": " + x.Contract.Name));
    }

    // PLAN G949 S1-b1 c15 (the Front's RR3, review C4): Paths lists the program's paths in registration order, declared, conditional
    // and inherited, then the library's; the base interleaved them (program declared, library declared, program conditional, library
    // conditional, program inherited, library inherited), and this row fails there on that order alone. The order is internal: the
    // program completes with no record, its obligations are the library's alone as without its conformances, and EffectObligations'
    // rows, which read Paths, are the program's in their order and the library's as without the program's conformances: only where the
    // program's rows stand among the library's follows Paths.
    [Fact]
    public void PathsListTheProgramsPathsInRegistrationOrderThenTheLibrarys()
    {
        const string Contract = "contract C\n    func get(self: ref/Self) -> i32\n        effect confined\n";
        var c = CompilationTestHelper.ParseSuccess(Contract + "open struct B\n    Self is C\n    public init() => ()\n    public func get(self: ref/Self) -> i32 => 1\n" +
            "struct H : B\n    public init() => ()\n");
        c.Kotonoha.AddSource(new SourceDocument("G.kimi", "struct G<T>\n    public init() => ()\n    Self is C when T is Copy\n        public func get(self: ref/Self) -> i32 => 2\n"));
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.True(c.Analyze().IsVerified);
        var library = CompilationTestHelper.ParseSuccess(Contract);
        Assert.True(library.Bind().IsComplete, Describe(library));
        Assert.Equal(library.Binding.Obligations.Select(static x => x.ToString()), c.Binding.Obligations.Select(static x => x.ToString()));
        var rows = EffectRows(c);
        Assert.Equal(["B: Self is C get", "G: Self is C get", "H: B get"], rows.Where(static x => !x.Library).Select(static x => x.Row));
        Assert.NotEmpty(EffectRows(library));
        Assert.Equal(EffectRows(library).Select(static x => x.Row), rows.Where(static x => x.Library).Select(static x => x.Row));
        var paths = Impls(c).Paths.ToList();
        var first = paths.FindIndex(static x => x.Type.Declaration.Kotonoha.Syntax.IsLibrary);
        Assert.Equal(["B: C", "G: C", "H: C"], paths.Take(first).Select(static x => x.Type.Name + ": " + x.Contract.Name));
        Assert.DoesNotContain(paths.Skip(first), static x => !x.Type.Declaration.Kotonoha.Syntax.IsLibrary);
    }

    // PLAN G949 S1-r1b (c15's extension, F's ruling 65; s1r1-design 8.8): EffectObligations reads three per-pass sources in order:
    // ImplTable's paths, the virtual declarations and the selected uses of bounded Callable clauses, each list Binding's own part's
    // entries, then LibraryLayer.Part's (S1-b2's commits 3a-3c). From the split the library pass fills the layer's part and the program
    // pass Binding's own; the library declares no `virtual` and no bounded Callable clause, so the layer's three lists (the virtual
    // declarations, the uses and the clauses) are empty and Binding's own part holds every row: the program's obligations stand in the
    // three sources' order, and AvailableCallableEffects finds apply's bound in the program part's clause. Fails on a head that hands
    // the program pass the layer's lists or composes them first. Valid: each confined body is confined (SPEC 8.11.2-8.11.4).
    [Fact]
    public void TheEffectSourcesAreTheProgramPartsInTheirOrder()
    {
        const string Contract = "contract C\n    func get(self: ref/Self) -> i32\n        effect confined\n";
        var c = CompilationTestHelper.ParseSuccess(Contract + "struct S\n    Self is C\n    public init() => ()\n    public func get(self: ref/Self) -> i32 => 1\n" +
            "open struct Base\n    public init() => ()\n    public virtual func score(self: objref/Self) -> i32\n        effect confined\n        return 1\n" +
            "func apply<F>(f: ref/F) -> i32\n    F is Callable<() -> i32>\n        effect confined\n    return f()\n" +
            "func entry() -> i32\n    let f = func [] () -> i32 => 12\n    return apply(f@ref)\n");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.True(c.Analyze().IsVerified);
        Assert.Equal(["S: Self is C get", "Base: public virtual func score(self: objref/Self) -> i32 score", ": f@ref entry"], EffectRows(c).Where(static x => !x.Library).Select(static x => x.Row));
        var (layer, own) = (c.Library.Layer.Part, (Binding.PassPart)typeof(Binding).GetField("programPart", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!);
        Assert.Equal((0, 0, 0), (layer.VirtualDeclarations.Count, layer.CallableEffectUses.Count, layer.CallableEffectClauses.Count));
        Assert.Equal("score", Assert.Single(own.VirtualDeclarations).Name);
        var clause = Assert.Single(own.CallableEffectClauses);
        var use = Assert.Single(own.CallableEffectUses);
        Assert.Equal("f@ref", use.At.ToString());
        Assert.Same(clause, use.Clause);
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), static x => x.ValueCallOf() is not null);
        var plan = call.ValueCallOf()!;
        var evidence = new List<EffectEvidence>();
        Assert.Equal(ConstraintProof.Proven, c.Binding.AvailableCallableEffects(plan.CalleeType.Components[0], plan.DeclaredSignature, plan.ReceiverKind, c.Binding.ConstraintScope(call), evidence));
        Assert.Same(clause, Assert.Single(evidence).Clause);
    }

    // PLAN G949 S1-b1 (the Front's RR2): a path the sweep removed is taken from the pool for the next new key, emptied of the
    // satellites and witnesses of its earlier conformance, and a warm rebind afterwards allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ANewPathReusesARemovedPathEmptiedAndAWarmRebindAllocatesNothing()
    {
        var c = Sources("Self is C");
        var (s, d, e) = (Container(c, "S").SymbolOf()!, Container(c, "D").SymbolOf()!, Container(c, "E").SymbolOf()!);
        var removed = Impls(c).Paths.Single(x => ReferenceEquals(x.Type, s));
        Assert.NotEmpty(removed.FunctionWitnesses!);
        ReplaceSelfClause(c, "Self is D");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.DoesNotContain(Impls(c).Paths, x => ReferenceEquals(x, removed));
        ReplaceSelfClause(c, "Self is E");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var reused = Impls(c).Paths.Single(x => ReferenceEquals(x.Type, s));
        Assert.Same(removed, reused);
        Assert.Same(e, reused.Contract);
        Assert.All(reused.FunctionWitnesses!, x => Assert.Same(e, x.Requirement.Contract));
        Assert.All(reused.WitnessScopes!, x => Assert.Same(e, x.Requirement.Contract));
        Assert.Same(e, Assert.Single(reused.Witnesses).Identity.Contract);
        Assert.DoesNotContain(Impls(c).Paths, x => ReferenceEquals(x.Type, s) && ReferenceEquals(x.Contract, d));
        c.Binding.Bind(BindingMode.Final);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
    }

    // PLAN G949 S1-b1 (the Front's RR2, review C2): Reuse, then ResetPass as the first access in a pass runs it, leaves a used path and
    // identity no entry and no state of their earlier conformance. Their lists, maps and settable fields are found by reflection, so one
    // added later without its line in Reuse or ResetPass fails here.
    [Fact]
    public void AReusedPathAndIdentityKeepNoEntryOrStateOfTheirEarlierConformance()
    {
        var c = Sources("Self is C");
        var (s, e) = (Container(c, "S").SymbolOf()!, Container(c, "E").SymbolOf()!);
        var path = Impls(c).Paths.Single(x => ReferenceEquals(x.Type, s));
        var (identity, scope) = (path.Identity, path.Scope);
        object?[] values = [path, s, s.Type, path.Declaration];
        Spoil(path, values);
        Spoil(identity, values);
        identity.Reuse(s, e).ResetPass(Impls(c).Pass);
        path.Reuse(s, e, identity).ResetPass(Impls(c).Pass);
        AssertEmptied(path);
        AssertEmptied(identity);
        Assert.Same(e, path.Contract);
        Assert.Same(identity, path.Identity);
        Assert.NotSame(scope, path.Scope);
        Assert.Same(path, path.Scope.ConformancePath);
    }

    // SPEC 8.3.3 Finality, 8.5.2, 8.6.1 (R7-D2 d3; DECISIONS R7-M640): a program pass reads a library Type's conformances from its start, so an
    // unqualified projection over a library Type in a conformance declaration (R5, R6) or a Contract's header (R7) finds its associated Type,
    // as its qualified twin does, and its value counts: it breaks the Contract's own Constraint (bound), or makes two references one (two). A
    // Name that no Contract of the Type declares is missing (R5n); one that three declare is ambiguous (R10).
    [Theory]
    [InlineData("contract K<T>\nstruct W\n    Self is K<Kimi.Array<i32>.Element>", "")]
    [InlineData("contract K<T>\nstruct V\n    Self is K<i32>\nstruct W\n    Self is K<Kimi.Dictionary<i32, i32>.Element>", "")]
    [InlineData("contract K<T>\ncontract Sub: K<Kimi.Array<i32>.Element>", "")]
    [InlineData("contract K<T>\nstruct W\n    Self is K<Kimi.Array<i32>.Nope>", "UnresolvedBinding_Kd")]
    [InlineData("contract K<T>\nstruct W\n    Self is K<Kimi.Range<i32, i32>.IteratorType>", "AmbiguousBinding_Kd")]
    [InlineData("contract K<T>\n    T is PrimitiveInteger\nstruct W\n    Self is K<Kimi.Array<string>.Element>", "UnsatisfiedConstraint_Kd")]
    [InlineData("contract K<T>\nstruct W\n    Self is K<i32>\n    Self is K<Kimi.Array<i32>.Element>", "DuplicateBinding_Kd")]
    [InlineData("contract K<T>\n    T is PrimitiveInteger\ncontract Sub: K<Kimi.Array<string>.Element>", "InvalidConstraint_Kd")]
    public void ALibraryConformanceIsReadFromThePassStart(string source, string codes) => AssertBindingCodes(source, codes);

    // SPEC 8.2.3, 8.9.1 steps 3 and 4, 8.9.2 (PLAN G3338, G3345): Origins and a Function Type's quantification structure are compared attributes,
    // which prove no two references apart: two that they alone tell apart (`meet`) collide as direct clauses, and the paths of two Contracts that
    // reach them agree on their Item or are refused, in either order. A head or a constant length that differs keeps the references apart.
    [Theory]
    [InlineData("", "(ref/i32) -> i32", "(ref{static}/i32) -> i32", true)]
    [InlineData(" {origin a}", "(ref/i32) -> i32", "(ref{a}/i32) -> i32", true)]
    [InlineData("", "(a: ref/i32, b: ref/i32) -> ref{a and b}/i32", "(a: ref/i32, ref{static}/i32) -> ref{a}/i32", true)]
    [InlineData("", "(ref/i32, ref{static}/i32) -> i32", "(ref{static}/i32, ref/i32) -> i32", true)]
    [InlineData("", "(ref/i32) -> ref/i32", "(ref/i32) -> ref{static}/i32", true)]
    [InlineData("", "((ref/i32) -> i32) -> i32", "((ref{static}/i32) -> i32) -> i32", true)]
    [InlineData("", "Option<(ref/i32) -> i32>", "Option<(ref{static}/i32) -> i32>", true)]
    [InlineData("<T>", "(T, (ref/i32) -> i32)", "((ref{static}/i32) -> i32, T)", true)]
    [InlineData(" {origin a}", "ref{a}/i32", "ref{static}/i32", true)]
    [InlineData(" {origin a, origin b}", "Option<ref{a}/i32>", "Option<ref{b}/i32>", true)]
    [InlineData("", "(ref/i32) -> i32", "(ref/i64) -> i32", false)]
    [InlineData("", "(ref/i32) -> i32", "(ref{static}/i32) -> i64", false)]
    [InlineData("", "(ref/i32, i32) -> i32", "(ref{static}/i32, i64) -> i32", false)]
    [InlineData("", "[2 of (ref/i32) -> i32]", "[3 of (ref{static}/i32) -> i32]", false)]
    public void AComparedAttributeTellsNoTwoReferencesApart(string head, string left, string right, bool meet)
    {
        foreach (var (first, second) in new[] { (left, right), (right, left) })
        {
            Assert.Equal(meet ? "1*DuplicateBinding_Kd" : "clean", DiagnosticCorpus.RecordProfile($"contract Sel<F>\nstruct D{head}\n    Self is Sel<{first}>\n    Self is Sel<{second}>\n    public let n: i32\n"));
            Assert.Equal(("clean", meet ? "1*IncompatibleContractImplementation_Kd" : "clean"), (DiagnosticCorpus.RecordProfile(Paths("i32")), DiagnosticCorpus.RecordProfile(Paths("i64"))));

            string Paths(string item) => $"contract Sel<F>\n    associate Item\ncontract P1<F>: Sel<F>\n    associate Sel<F>.Item is i32\ncontract P2<F>: Sel<F>\n    associate Sel<F>.Item is {item}\n" +
                $"struct D{head}\n    Self is P1<{first}>\n    Self is P2<{second}>\n    public let n: i32\n";
        }
    }

    // SPEC 8.6.3, 8.9.2: a mapping is a requirement's member: one member that serves two references which an Origin alone tells apart is one mapping,
    // though each reference gives it other Origin arguments, with a parameter beside the Origin or without one; two members are two mappings.
    [Theory]
    [InlineData(" {origin a}", "ref{a}/i32", "ref{static}/i32", "func put(self: ref/Self, f: ref/F) -> i32", "public func put(self: ref/Self, f: ref/ref{origin x}/i32) -> i32 => 1")]
    [InlineData("<T> {origin a}", "(ref{a}/i32, T)", "(ref{static}/i32, T)", "func put(self: ref/Self, f: ref/F) -> i32", "public func put(self: ref/Self, f: ref/(ref{origin x}/i32, T)) -> i32 => 1")]
    [InlineData(" {origin a, origin b}", "ref{a}/i32", "ref{b}/i32", "property f: Option<F> has get", "public let f: Option<ref{static}/i32>")]
    [InlineData("", "(ref/i32) -> i32", "(ref{static}/i32) -> i32", "func put(self: ref/Self, f: ref/F) -> i32", "public func put(self: ref/Self, f: ref/((ref{static}/i32) -> i32)) -> i32 => 1")]
    public void OneMemberIsOneMappingAtEveryOrigin(string head, string left, string right, string requirement, string member)
    {
        foreach (var (first, second) in new[] { (left, right), (right, left) })
        {
            Assert.Equal("clean", DiagnosticCorpus.RecordProfile(
                $"contract Sel<F>\n    {requirement}\ncontract P1<F>: Sel<F>\ncontract P2<F>: Sel<F>\nstruct D{head}\n    Self is P1<{first}>\n    Self is P2<{second}>\n    public let n: i32\n    {member}\n"));
        }
    }

    // SPEC 8.4-8.6, 22.4.5: Binding verifies the conformance of the Kernel's Board (Hello.kimi's body beside Board.kimi) to the
    // library's Platform, hosted or freestanding; without `terminate`, Binding's issues are the clause's one missing-requirement record
    // (SPEC 8.6.3), and without `Self is Copy` the one of Platform's parent (SPEC 8.7.1). Bind runs no startup check, so no fact depends on a
    // target's startup rule.
    [Theory]
    [InlineData("x86_64-pc-windows-msvc", "", "")]
    [InlineData("x86_64-pc-windows-msvc", KernelSources.BoardTerminate, "MissingContractImplementation_Kd")]
    [InlineData("x86_64-unknown-linux-musl", "", "")]
    [InlineData("x86_64-unknown-linux-musl", KernelSources.BoardTerminate, "MissingContractImplementation_Kd")]
    [InlineData("x86_64-unknown-none", "", "")]
    [InlineData("x86_64-unknown-none", KernelSources.BoardTerminate, "MissingContractImplementation_Kd")]
    [InlineData("x86_64-unknown-none", "    Self is Copy\n", "UnsatisfiedConstraint_Kd")]
    public void AProgramsBoardConformsToTheLibrarysPlatform(string target, string omitted, string code)
    {
        var board = KernelSources.Board + KernelSources.BoardTerminate;
        Assert.Contains(omitted, board);
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(target));
        c.Kotonoha.AddSource(new SourceDocument("Hello.kimi", KernelSources.Hello));
        c.Kotonoha.AddSource(new SourceDocument("Board.kimi", omitted.Length == 0 ? board : board.Replace(omitted, string.Empty)));
        Assert.Empty(TestDiagnostics.Of(c));
        Assert.Equal(code.Length == 0, c.Bind().IsComplete);
        var conformance = c.Binding.GetConformance(Container(c, "Board").TypeOf()!, c.Library.GetSymbol(KimiDeclarationId.Platform)!);
        if (code.Length == 0)
        {
            Assert.True(Assert.IsType<BoundConformance>(conformance).IsVerified, Describe(c));
            return;
        }

        var issue = Assert.Single(c.Binding.Issues);
        Assert.Equal((code, "Self is Platform"), (issue.Code.ToString(), issue.Node.ToString()));
    }

    // SPEC 8.4.1, 8.6.1, 8.6.3, 9.7.1 (PLAN G2607; the rule at Binding.RequirementPart): K is nested in G<T>, so under `Self is G<B>.K` its
    // T, a B, and the implementation's T are one Type. The reference maps a requirement's declared part alone, once: an implementation's
    // own T and G's Self stay, beside K's T too.
    [Theory]
    [InlineData("func r(self: ref/Self, x: T) -> i32", "public func r(self: ref/Self, x: @@) -> i32 => 1", "B", "T", "MissingContractImplementation_Kd")]
    [InlineData("func r(self: ref/Self) -> Option<T>", "public func r(self: ref/Self) -> Option<@@> => .None", "B", "T", "IncompatibleContractImplementation_Kd")]
    [InlineData("func r<length N, s/W>(self: ref/Self, x: [N of T], y: s/W) -> i32", "public func r<length N, s/W>(self: ref/Self, x: [N of @@], y: s/W) -> i32 => 1", "B", "T", "MissingContractImplementation_Kd")]
    [InlineData("func r(self: ref/Self, x: T) -> Option<Self>", "public func r(self: ref/Self, x: B) -> Option<@@> => .None", "G<T>", "G<B>", "IncompatibleContractImplementation_Kd")]
    [InlineData("func r(self: ref/Self, x: ref/Self) -> i32", "public func r(self: ref/Self, x: ref/@@) -> i32 => 1", "G<T>", "G<B>", "MissingContractImplementation_Kd")]
    [InlineData("func r<W>(self: ref/Self, x: W) -> i32\n            W is P<T>", "public func r<W>(self: ref/Self, x: W) -> i32\n        W is P<@@>\n        return 1", "B", "T", "UnprovenConstraint_Kd")]
    [InlineData("func r<W>(self: ref/Self, x: W) -> i32\n            W is P<Self>", "public func r<W>(self: ref/Self, x: W) -> i32\n        W is P<@@>\n        return 1", "G<T>", "G<B>", "UnprovenConstraint_Kd")]
    [InlineData("associate Out is P<T>", "associate Out is Q<@@>", "B", "T", "UnprovenConstraint_Kd")]
    [InlineData("associate Out is P<Self>", "associate Out is Q<@@>", "G<T>", "G<B>", "UnprovenConstraint_Kd")]
    [InlineData("associate Out\n        func r(self: ref/Self, x: Self.Out, y: T) -> i32", "associate Out is Option<T>\n    public func r(self: ref/Self, x: Option<@@>, y: B) -> i32 => 1", "T", "B", "MissingContractImplementation_Kd")]
    [InlineData("property p: Option<T> has get", "public computed p: Option<@@>\n        get() => .None", "B", "T", "IncompatibleContractImplementation_Kd")]
    public void ABoundReferenceToANestedContractMapsTheRequirementsPartsAlone(string requirement, string implementation, string valid, string invalid, string codes)
        => AssertBindingTwins(
            "contract P<V>\nstruct Q<X>\n    Self is P<X>\nstruct B\nstruct G<T>\n    Self is G<B>.K\n    public contract K\n        " + requirement + "\n    " + implementation + "\n", valid, invalid, codes);

    // SPEC 8.6.3, 8.8.2 ("with both sides normalized there"), 8.2.3 (PLAN G2607; the rule at Binding.SignatureRelation): a requirement's part and
    // its implementation's are compared in the conformance's scope, so where the path's condition or the declaration's clause makes two
    // spellings one Type each implements the other, whole or inside a part, for K outside G and nested in it.
    [Theory]
    [InlineData("func r(self: ref/Self, x: @) -> i32", "public func r(self: ref/Self, x: @) -> i32 => 1", "MissingContractImplementation_Kd")]
    [InlineData("func r(self: ref/Self, x: Option<@>) -> i32", "public func r(self: ref/Self, x: Option<@>) -> i32 => 1", "MissingContractImplementation_Kd")]
    [InlineData("func r<Q>(self: ref/Self, q: Q, x: @) -> i32", "public func r<P>(self: ref/Self, q: P, x: @) -> i32 => 1", "MissingContractImplementation_Kd")]
    [InlineData("func r(self: ref/Self) -> Option<@>", "public func r(self: ref/Self) -> Option<@> => .None", "IncompatibleContractImplementation_Kd")]
    [InlineData("property p: i32\n        get()\n        set(value: @)", "public computed p: i32\n        get() => 1\n        set(value: @) => ()", "IncompatibleContractImplementation_Kd")]
    public void ARequirementsPartIsItsImplementationsWhereTheConformanceMakesThemOneType(string requirement, string implementation, string codes)
    {
        foreach (var (asked, written) in new[] { ("B", "T"), ("T", "B") })
        {
            var (required, member) = (requirement.Replace("@", "X", StringComparison.Ordinal), "    " + implementation.Replace("@", written, StringComparison.Ordinal) + "\n");
            foreach (var (outside, inside, reference) in new[]
            {
                ("contract K<X>\n    " + required + "\n", string.Empty, "K<" + asked + ">"),
                (string.Empty, "    public contract K\n        " + required.Replace("\n", "\n    ", StringComparison.Ordinal).Replace("X", "T", StringComparison.Ordinal) + "\n", "G<" + asked + ">.K"),
            })
            {
                AssertBindingTwins("struct B\nstruct C\n" + outside + "struct G<T>\n" + inside + "    Self is " + reference + " when T is @@\n" + member, "B", "C", codes);
                AssertBindingTwins("struct B\nstruct C\n" + outside + "struct G<T>\n    T is @@\n    Self is " + reference + "\n" + inside + member, "B", "C", codes + (reference == "G<B>.K" ? " UnsatisfiedConstraint_Kd" : string.Empty)); // G<B> where T is C.
            }
        }
    }

    // The same rule for a stored Field, for a projection, and for a condition whose Type names an Origin: `x: T` takes `ref{a}/i32`, so an
    // implementation's `{b}` needs `a outlives b`.
    [Theory]
    [InlineData("contract K<X>\n    property p: X\n        get()\n        set(value: X)\nstruct G<T>\n    T is Copy\n    public var p: T\n    Self is K<i32> when T is @@\n    public init(p: T) => self.p = p\n", "i32", "i64", "IncompatibleContractImplementation_Kd")]
    [InlineData("contract I\n    associate Item\ncontract K<X>\n    func r(self: ref/Self, x: X) -> i32\nstruct G<T>\n    T is I\n    Self is K<i32> when T.Item is @@\n    public func r(self: ref/Self, x: T.Item) -> i32 => 1\n", "i32", "i64", "MissingContractImplementation_Kd")]
    [InlineData("contract K<X>\n    func r(self: ref/Self, x: X) -> i32\nstruct G<T> {origin a, origin b}\n    @@\n    Self is K<T> when T is ref{a}/i32\n    public func r(self: ref/Self, x: ref{b}/i32) -> i32 => 1\n", "a outlives b", "b outlives a", "IncompatibleContractImplementation_Kd")]
    public void AFieldsAProjectionsAndABorrowsPartIsReadInTheConformancesScope(string program, string valid, string invalid, string codes)
        => AssertBindingTwins(program, valid, invalid, codes);

    // SPEC 8.4.3, 8.6.3, 15.3.7, 15.6.1, 8.5.4 (PLAN G2607; the rule at ComparedRequirement): a requirement's premises are premises of its
    // implementation's comparison at the bound reference alone. Under `G{a: b, b: a}` what K says of its a and b is said of the
    // conforming declaration's b and a, so `{a}`, where K's `{a}` is `{b}`, needs K to state `b outlives a`; as written that
    // would be `a outlives b` of G's, and the other way round. Each part that states it: an input, its Type's clause, the assumed result, a where Type, a
    // clause, one beside an equality, a domain, the last three rows' getter, stored Field and nested comparison (which needs the converse);
    // for G itself, a struct beside K and one outside.
    [Theory]
    [InlineData("func f(self: ref/Self, w: Option<ref{{{1}}}/ref{{{0}}}/i32>) -> ref{{a}}/i32", "public func f(self: ref/Self, w: Option<ref{{{0}}}/ref{{{1}}}/i32>) -> ref{{a}}/i32 => self.x")]
    [InlineData("func f(self: ref/Self, w: Option<Ordered{{p: {0}, q: {1}}}>) -> ref{{a}}/i32", "public func f(self: ref/Self, w: Option<Ordered{{p: {1}, q: {0}}}>) -> ref{{a}}/i32 => self.x")]
    [InlineData("func f(self: ref/Self) -> (Option<ref{{{1}}}/ref{{{0}}}/i32>, ref{{a}}/i32)", "public func f(self: ref/Self) -> (Option<ref{{{0}}}/ref{{{1}}}/i32>, ref{{a}}/i32) => (.None, self.x)")]
    [InlineData("func f<M>(self: ref/Self, m: M) -> ref{{a}}/i32\n    M is Mark<ref{{{1}}}/ref{{{0}}}/i32>", "public func f<M>(self: ref/Self, m: M) -> ref{{a}}/i32 => self.x")]
    [InlineData("func f(self: ref/Self) -> ref{{a}}/i32\n    {0} outlives {1}", "public func f(self: ref/Self) -> ref{{a}}/i32 => self.x")]
    [InlineData("func f(self: ref/Self, w: ref{{origin o}}/i32) -> ref{{a}}/i32\n    o outlives {0}\n    {0} outlives o\n    o outlives {1}", "public func f(self: ref/Self, w: ref{{origin o}}/i32) -> ref{{a}}/i32 => self.x")]
    [InlineData("func f<X>(self: ref/Self, w: Option<X.(KV).View{{{0}, {1}}}>) -> ref{{a}}/i32\n    X is KV", "public func f<X>(self: ref/Self, w: Option<X.(KV).View{{{1}, {0}}}>) -> ref{{a}}/i32\n    X is KV\n    return self.x")]
    [InlineData("property p: (Option<ref{{{1}}}/ref{{{0}}}/i32>, ref{{a}}/i32) has get", "public computed p: (Option<ref{{{0}}}/ref{{{1}}}/i32>, ref{{a}}/i32)\n    get() => (.None, self.x)")]
    [InlineData("property p: (Option<ref{{{1}}}/ref{{{0}}}/i32>, ref{{a}}/i32) has get", "public let p: (Option<ref{{{0}}}/ref{{{1}}}/i32>, ref{{a}}/i32) = (.None, $abort(\"p\"))")]
    [InlineData("func f(self: ref/Self, g: (i32) -> ref{{a}}/i32) -> i32\n    {1} outlives {0}", "public func f(self: ref/Self, g: (i32) -> ref{{a}}/i32) -> i32 => 0")]
    public void ARequirementsPremisesAreReadAtItsBoundReference(string requirement, string implementation)
    {
        const string Before = "contract Mark<E>\ncontract KV\n    associate View{origin a, origin b}\n        a outlives b\nstruct Ordered {origin p, origin q}\n    p outlives q\n    public let v: ref{p}/i32\n    public let w: ref{q}/i32\n    public init(v: ref{p}/i32, w: ref{q}/i32)\n        self.v = v\n        self.w = w\n";
        const string Conforming = "    Self is G{a: b, b: a}.K\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n";
        foreach (var (longer, shorter, records) in new[] { ("b", "a", "clean"), ("a", "b", "1*IncompatibleContractImplementation_Kd") })
        {
            var contract = "    public contract K\n" + Indented(requirement, 2);
            var conforming = Conforming + Indented(implementation, 1);
            Assert.Equal(records, DiagnosticCorpus.RecordProfile(Before + "struct G {origin a, origin b}\n" + Conforming + contract + Indented(implementation, 1)));
            Assert.Equal(records, DiagnosticCorpus.RecordProfile(Before + "struct G {origin a, origin b}\n" + contract + "    public struct N\n" + Nested(conforming)));
            Assert.Equal(records, DiagnosticCorpus.RecordProfile(Before + "struct G {origin a, origin b}\n" + contract + "struct S {origin a, origin b}\n" + conforming));

            string Indented(string text, int depth)
                => Nested(string.Format(CultureInfo.InvariantCulture, text, longer, shorter) + "\n", depth);
        }

        static string Nested(string text, int depth = 1)
            => string.Concat(text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => new string(' ', 4 * depth) + x + "\n"));
    }

    // SPEC 8.6.1, 8.6.3, 8.8.2, 15.6.5 (PLAN G2607): the comparison is made at the conformance: the conforming Type's own clauses are premises of it
    // where the requirement names no Self, and its pair binder and the requirement's are two, so what holds where s is a borrow says
    // nothing of where t is one.
    [Theory]
    [InlineData("contract K<B>\n    func mk() -> Option<B>\nstruct S {origin a, origin b}\n    @@\n    Self is K<ref{b}/i32>\n    public func mk() -> Option<ref{a}/i32> => .None\n", "a outlives b", "b outlives a")]
    [InlineData("struct G {origin b}\n    public contract K\n        func f<t/V>(self: ref/Self, v: t/V) -> Option<t{b}/i32>\n            t is ref or owner\nstruct S<s/T> {origin a, origin b}\n    s is ref or owner\n    T is Owned\n    Self is G{b}.K\n    public let m: Option<@@{b}/ref{a}/i32>\n    public init() => self.m = .None\n    public func f<t/V>(self: ref/Self, v: t/V) -> Option<t{a}/i32>\n        t is ref or owner\n        return .None\n", "ref", "s")]
    public void AConformancesComparisonIsMadeAtTheConformance(string program, string valid, string invalid)
        => AssertBindingTwins(program, valid, invalid, "IncompatibleContractImplementation_Kd");

    // SPEC 8.6.1 (PLAN G2242): a condition of a conformance in a case of the conforming Type's own pair, which a binding states, is a
    // premise of its comparison, and each use as evidence owes it where the Type there has the case (blind batch 1225au).
    [Theory]
    [InlineData("contract K\n    associate Item\n    func mk() -> Self.Item\nstruct S<s/T> {origin a, origin b}\n    s is ref or owner\n    Self is K\n    public let z: Option<s/T>\n    public func mk() -> Option<s{b}/ref{a}/i32> => .None\nfunc g<T>(t: ref/T) -> ()\n    T is K\nfunc k(p: ref/i32, q: ref/i32, s: ref/S<ref{q}/i32>{a: p, b: q}) -> ()\n    @@\n    g(s)\n", "p outlives q", "q outlives p")]
    [InlineData("contract K\n    associate Item\n    func mk() -> Self.Item\nstruct S<s/T> {origin a, origin b}\n    s is ref or owner\n    Self is K\n    public let z: Option<s/T>\n    public func mk() -> Option<s{b}/ref{a}/i32> => .None\nfunc g<T>(t: ref/T) -> ()\n    T is K\nfunc k(p: ref/i32, q: ref/i32, s: ref/S<@@>{a: p, b: q}) -> ()\n    g(s)\n", "i32", "ref{q}/i32")]
    public void AConformancesConditionInAPairsCaseIsOwedAtEachUse(string program, string valid, string invalid)
    {
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(program.Replace("@@", valid, StringComparison.Ordinal)));
        Assert.Equal("1*UnprovenOriginRelation_Kd", DiagnosticCorpus.RecordProfile(program.Replace("@@", invalid, StringComparison.Ordinal)));
    }

    // SPEC 8.6.1 (PLAN G2602): a call of the implementing member on the concrete Type is no use of the conformance, so the condition that the
    // conformance's reference states in a case of the Type's own pair (`a outlives b` where s is a borrow) is not asked there. The requirement
    // reads the reference in a parameter, its result alone, and a clause of its own.
    [Theory]
    [InlineData("(self: ref/Self, w: @@) -> @@", " => .None")]
    [InlineData("(self: ref/Self) -> @@", " => .None")]
    [InlineData("<M>(self: ref/Self, m: M) -> @@\n        M is Mark<@@>", "\n        return .None")]
    public void ACallOnTheConcreteTypeIsNoUseOfItsConformance(string header, string body)
    {
        const string Bound = "Option<s{b}/ref{a}/i32>";
        AssertBindingCodes(
            "contract Mark<X>\n    func mark(self: ref/Self) -> i32\ncontract K<B>\n    func mk" + header.Replace("@@", "B", StringComparison.Ordinal) +
            "\n    func num(self: ref/Self) -> i32\nstruct Pc<s/T> {origin a, origin b}\n    s is ref or owner\n    Self is K<" + Bound +
            ">\n    public let z: Option<s/T>\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public func mk" +
            header.Replace("@@", Bound, StringComparison.Ordinal) + body +
            "\n    public func num(self: ref/Self) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/Pc<ref{q}/i32>{a: p, b: q}) -> i32\n    return s.num()\n",
            string.Empty);
    }

    // SPEC 9.7.1, 8.9 (PLAN G2607, G837): the K that G<T> writes is `G<T>.K`, so `G<B>.K2` refines `G<B>.K`, whose parts read T as B: the
    // parent by its name or in full, K2 one level deeper, and a conditional conformance, each with a parameter, a result, a Property and an
    // associated Type.
    [Theory]
    [InlineData("    Self is G<B>.K2\n", "    public contract K2: K\n", "")]
    [InlineData("    Self is G<B>.K2\n", "    public contract K2: G<T>.K\n", "")]
    [InlineData("    Self is G<B>.N<A>.K2\n", "    public struct N<U>\n        public contract K2: K\n", "    ")]
    [InlineData("    Self is G<B>.K2 when T is Copy\n", "    public contract K2: K\n", "")]
    public void ANestedContractsOwnReferenceIsBoundAlongRefinement(string clause, string refinement, string nesting)
    {
        (string Requirement, string Implementation, string Codes)[] parts =
        [
            ("func r(self: ref/Self, x: T) -> i32", "public func r(self: ref/Self, x: @@) -> i32 => 1", "MissingContractImplementation_Kd"),
            ("func r(self: ref/Self) -> Option<T>", "public func r(self: ref/Self) -> Option<@@> => .None", "IncompatibleContractImplementation_Kd"),
            ("property p: Option<T> has get", "public computed p: Option<@@>\n        get() => .None", "IncompatibleContractImplementation_Kd"),
            ("associate Out is Option<T>", "associate Out is Option<@@>", "InvalidAssociatedType_Kd"),
        ];
        foreach (var (requirement, implementation, codes) in parts)
        {
            var written = "    " + implementation + "\n    public func q(self: ref/Self) -> i32 => 1\n";
            var inside = clause.Contains(" when ", StringComparison.Ordinal) ? written.Replace("\n", "\n    ", StringComparison.Ordinal).Insert(0, "    ").TrimEnd(' ') : written;
            AssertBindingTwins(
                "struct A\nstruct B\nstruct G<T>\n    public contract K\n        " + requirement + "\n" + refinement + nesting + "        func q(self: ref/Self) -> i32\n" + clause + inside, "B", "T", codes);
        }
    }

    // SPEC 9.7.1, 8.6.1, 8.3.1 (PLAN G2646; the rule at Binding.BoundContractReference): the K that a member of G<T> writes is `G<T>.K`, so a
    // question by it is answered by a conformance to that reference alone: N, which conforms to `G<B>.K`, answers at G<B> (the question
    // asked there) or where `T is B` makes the two one reference. Each position that asks, a premise as evidence, and a refinement.
    [Theory]
    [InlineData("", "public func go(n: ref/N) -> i32 => @@need(n)", "G<B>.", "", "UnprovenConstraint_Kd")]
    [InlineData("", "public func go(n: ref/N) -> i32\n        let f = func [] (m: ref/N) -> i32 => @@need(m)\n        return f(n)", "G<B>.", "", "UnprovenConstraint_Kd")]
    [InlineData("", "public func go(n: ref/N) -> i32\n        T is @@\n        return need(n)", "B", "A", "NoApplicableOverload_Kd")]
    [InlineData("", "public func go<X>(k: ref/X) -> i32\n        X is G<@@>.K\n        return need(k)", "T", "B", "UnprovenConstraint_Kd")]
    [InlineData("", "public func go<X>(k: ref/X) -> i32\n        T is @@\n        X is G<B>.K\n        return need(k)", "B", "A", "UnprovenConstraint_Kd")]
    [InlineData("", "public func go<X>(k: ref/X) -> i32\n        T is @@\n        X is K\n        return G<B>.need(k)", "B", "A", "UnprovenConstraint_Kd")]
    [InlineData("public contract K3: G<@@>.K", "public func go<X>(k: ref/X) -> i32\n        X is K3\n        return need(k)", "T", "B", "UnprovenConstraint_Kd")]
    [InlineData("public contract K2: K", "public func go<X>(k: ref/X) -> i32\n        X is G<@@>.K2\n        return need(k)", "T", "B", "UnprovenConstraint_Kd")]
    [InlineData("public struct W<X>\n        Self is Mark when X is K", "public func go(w: ref/G<@@>.W<N>) -> i32 => Marks.mark(w)", "B", "T", "UnprovenConstraint_Kd")]
    [InlineData("public struct W<X>\n        X is K", "public func go(w: ref/G<@@>.W<N>) -> i32 => 1", "B", "T", "UnprovenConstraint_Kd")]
    [InlineData("public func m(self: ref/Self) -> i32\n        T is K\n        return 1", "public func go(self: ref/Self) -> i32\n        T is @@\n        return self.m()", "K", "G<B>.K", "UnprovenConstraint_Kd")]
    [InlineData("public contract C\n        associate Item is K", "public struct S\n        Self is G<@@>.C\n        associate Item is N", "B", "T", "UnprovenConstraint_Kd")]
    [InlineData("public struct M\n        Self is K", "public func go(m: ref/G<@@>.M) -> i32 => need(m)", "T", "B", "UnprovenConstraint_Kd")]
    [InlineData("", "public func no<X>(k: ref/X) -> i32\n        X is not K\n        return 1\n    public func go(n: ref/N) -> i32\n        T is @@\n        return no(n)", "A", "B", "NoApplicableOverload_Kd")]
    public void AContractsOwnReferenceIsAskedAsAReference(string declared, string member, string valid, string invalid, string codes)
    {
        const string Before = "contract Mark\nstruct Marks\n    public func mark<Y>(y: ref/Y) -> i32\n        Y is Mark\n        return 1\nstruct A\nstruct B\nstruct N\n    Self is G<B>.K\nstruct G<T>\n    public contract K\n";
        const string Need = "    public func need<X>(k: ref/X) -> i32\n        X is K\n        return 1\n";
        var program = Before + (declared.Length == 0 ? string.Empty : "    " + declared + "\n") + Need + "    " + member + "\n";
        AssertBindingTwins(program, valid, invalid, codes);
    }

    // SPEC 8.6.1 (PLAN G2646): a conformance is to its reference at the conforming Type's arguments, so in `struct M<T>` with `Self is R<T>`
    // M<B> conforms to R<B> and no more. No nesting: the Contract is at the root, and R<E> asked inside a Contract is R at that one's own E.
    [Theory]
    [InlineData("struct M<T>\n    Self is R<T>\n    public func need<X>(k: ref/X) -> i32\n        X is R<T>\n        return 1\n    public func go(m: ref/M<@@>) -> i32 => need(m)\n", "T", "B", "UnprovenConstraint_Kd")]
    [InlineData("struct M<T, U>\n    Self is R<T>\n    public func need<X>(k: ref/X) -> i32\n        X is R<@@>\n        return 1\n    public func go(m: ref/M<U, T>) -> i32 => need(m)\n", "U", "T", "UnprovenConstraint_Kd")]
    [InlineData("struct W<E, X>\n    X is R<E>\ncontract Q<E>\n    func s<X>(self: ref/Self, w: ref/W<E, X>) -> i32\n        X is R<@@>\n", "E", "i32", "UnprovenConstraint_Kd")]
    [InlineData("struct W<E, X>\n    X is S<E>\ncontract S<E>\n    associate Next\ncontract S1<E>: S<E>\n    Self.(S<E>).Next is S<@@>\n    func s(self: ref/Self, w: ref/W<E, Self.(S<E>).Next>) -> i32\n", "E", "i32", "UnprovenConstraint_Kd")]
    public void AConformanceIsToItsReferenceAtTheConformingType(string program, string valid, string invalid, string codes)
        => AssertBindingTwins("struct B\ncontract R<E>\n" + program, valid, invalid, codes);

    // SPEC 8.5.1, 8.11.1 (PLAN G2646): a Contract's selector and its effect item name a proper ancestor by its reference, compared as any two
    // are: under `A is V`, `P<V>` is the ancestor `P<A>`; the K of G<T> is no ancestor of `K2: G<B>.K`.
    [Theory]
    [InlineData("contract P<E>\n    associate Out\nstruct G<A, V>\n    A is @@\n    public contract K2: P<A>\n        associate P<V>.Out is i32\n", "V", "Option<V>", "InvalidAssociatedType_Kd")]
    [InlineData("contract P<E>\n    func r(self: ref/Self) -> i32\nstruct G<A, V>\n    A is @@\n    public contract K2: P<A>\n        effect P<V>.r confined\n", "V", "Option<V>", "InvalidEffectBound_Kd")]
    [InlineData("struct B\nstruct G<T>\n    public contract K\n        associate Out\n    public contract K2: G<B>.K\n        associate @@.Out is i32\n", "G<B>.K", "K", "InvalidAssociatedType_Kd")]
    public void AContractsSelectorNamesAnAncestorByItsReference(string program, string valid, string invalid, string codes)
        => AssertBindingTwins(program, valid, invalid, codes);

    // SPEC 8.4.3, 8.6.1 (PLAN G2607): a bound through `G<B>.K2` calls the parent's requirement at `G<B>.K`, whose T is B; checked through MIR,
    // at an instance whose own T is A.
    [Theory]
    [InlineData("B", "B", "B", "")]
    [InlineData("T", "B", "B", "MissingContractImplementation_Kd")]
    [InlineData("B", "T", "A", "NoApplicableOverload_Kd")]
    public void ACallThroughANestedChildReferenceTakesTheParentsRequirementAtItsArguments(string implementation, string input, string argument, string codes)
    {
        var c = MinimalEmissionTest.Check(
            "struct A\n    public init() => ()\nstruct B\n    public init() => ()\nstruct G<T>\n    Self is G<B>.K2\n    public init() => ()\n    public contract K\n        func r(self: ref/Self, x: T) -> T\n    public contract K2: K\n        func q(self: ref/Self) -> i32\n    public func r(self: ref/Self, x: @I) -> @I => x@move\n    public func q(self: ref/Self) -> i32 => 1\n    public func use<X>(k: ref/X, x: @X) -> B\n        X is G<B>.K2\n        return k.r(x@move)\npublic func main()\n    let g = G<A>.init()\n    let b: B = G<A>.use(g@ref, @A.init())\n"
                .Replace("@I", implementation, StringComparison.Ordinal).Replace("@X", input, StringComparison.Ordinal).Replace("@A", argument, StringComparison.Ordinal));
        Assert.Equal(codes, string.Join(" ", TestDiagnostics.Of(c).Select(static x => x.Code)));
    }

    // SPEC 8.6.3, 8.2.3: the binding that a generic use reads is G's own, `T.Item` written or inferred (`string` for G<A>), not its image
    // under the reference.
    [Theory]
    [InlineData("    associate Out is T.Item\n")]
    [InlineData("")]
    public void AUseReadsTheConformingTypesOwnBinding(string specification)
        => AssertBindingTwins(
            "contract I\n    associate Item\nstruct A\n    Self is I\n    associate Item is string\nstruct B\n    Self is I\n    associate Item is i32\nstruct G<T>\n    T is I\n    Self is G<B>.K\n" + specification + "    public contract K\n        associate Out\n        func mk(self: ref/Self) -> Option<Self.Out>\n    public func mk(self: ref/Self) -> Option<T.Item> => .None\n    public func call<X>(k: ref/X) -> Option<X.Out>\n        X is G<B>.K\n        return k.mk()\n    public func go(a: ref/G<A>) -> i32\n        let r: Option<@@> = G<B>.call(a)\n        return 1\n", "string", "i32", "NoApplicableOverload_Kd");

    // SPEC 8.4, 8.3.2: the premise `T is G<B>.K` supplies K's parent `E<Self>` at T: the Self takes no part of the reference, whose T is B.
    [Fact]
    public void APremiseSuppliesANestedContractsParentAtItsSubject()
        => AssertBindingTwins(
            "contract E<V>\nstruct D\n    public func need<X, Y>(x: ref/X) -> i32\n        X is E<Y>\n        return 1\nstruct B\n    Self is G<B>.K\nstruct G<T>\n    T is G<B>.K\n    public contract K: E<Self>\n    public func go(t: ref/T) -> i32 => D.need<T, @@>(t)\n", "T", "B", "UnprovenConstraint_Kd");

    // `Self is G<Option<T>>.K`: the reference's argument names T and is not mapped again, so the substitution ends.
    [Fact]
    public void AReferenceWhoseArgumentNamesTheConformingTypesOwnSlotIsAppliedOnce()
        => AssertBindingTwins(
            "struct G<T>\n    Self is G<Option<T>>.K\n    public contract K\n        func r(self: ref/Self, x: T) -> i32\n    public func r(self: ref/Self, x: @@) -> i32 => 1\n", "Option<T>", "T", "MissingContractImplementation_Kd");

    // ThreeContracts, then S conforming by `clause` and T conforming to D, each in a source of its own; bound.
    private static Compilation Sources(string clause)
    {
        var c = CompilationTestHelper.ParseSuccess(ThreeContracts);
        c.Kotonoha.AddSource(new SourceDocument("S.kimi", "struct S\n    " + clause + "\n    public func get(self: ref/Self) -> i32 => 1"));
        c.Kotonoha.AddSource(new SourceDocument("T.kimi", "struct T\n    Self is D\n    public func get(self: ref/Self) -> i32 => 2"));
        Assert.True(c.Bind().IsComplete, Describe(c));
        return c;
    }

    // Replaces the Contract S's Self clause names by the one `clause` names, an edit.
    private static void ReplaceSelfClause(Compilation c, string clause)
    {
        var target = Assert.Single(Container(c, "S").ConstraintNodes);
        var donor = Assert.Single(CompilationTestHelper.ParseSuccess("struct S\n    " + clause).Kotonoha.RootKoto.NestedContainers.Single().ConstraintNodes).Right;
        ParseTestHelper.Detach(donor, new CodeBlockKoto(donor.CodeContext));
        Assert.True(KotoHelper.Replace(target, target.Right, donor));
    }

    private static ImplTable Impls(Compilation c) => (ImplTable)typeof(Binding).GetField("impls", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;

    // EffectObligations' rows of the latest pass in their order: a library row as its subject's reference and definition, a program
    // row as its subject's declaration, the subject's first line and the definition.
    private static List<(bool Library, string Row)> EffectRows(Compilation c)
    {
        var rows = new List<EffectObligation>();
        c.Binding.EffectObligations(rows);
        return [.. rows.Select(x => (x.Subject.IsLibrary, (x.Subject.IsLibrary ? x.Subject.ToString() : Site(c.SyntaxOf(x.Subject))) + " " + x.Definition?.Name))];
    }

    // A program node as its enclosing declaration's name and its own first line.
    private static string Site(Koto node)
    {
        var owner = node.Parent;
        while (owner is not DeclarationContainerKoto)
        {
            owner = owner!.Parent;
        }

        return ((DeclarationContainerKoto)owner).Name + ": " + node.ToString().Split('\n')[0];
    }

    // A conformance identity's or path's state that Reuse and ResetPass empty or reset: each list and map, and each other settable
    // property but the key Reuse sets (Type, Contract, Identity), the pass stamp and the scope Reuse replaces.
    private static IEnumerable<PropertyInfo> PassState(object model)
        => model.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Where(static x =>
            x.Name is not ("Type" or "Contract" or "Identity" or "Stamp" or "Scope") && (IsCollection(x.PropertyType) || x.GetSetMethod(true) is not null));

    private static bool IsCollection(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() is var definition && (definition == typeof(List<>) || definition == typeof(Dictionary<,>));

    // Gives each list and map of PassState one more entry (a map's key the first of `values` its type accepts, else a default or an
    // uninitialized instance) and each other settable property a value other than its default: true, 1, the first of `values` its type
    // accepts, else an instance of a concrete type.
    private static void Spoil(object model, object?[] values)
    {
        foreach (var property in PassState(model))
        {
            var type = property.PropertyType;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                var list = (IList)(property.GetValue(model) ?? Activator.CreateInstance(type)!);
                var entry = type.GetGenericArguments()[0];
                list.Add(entry.IsValueType ? Activator.CreateInstance(entry) : null);
                property.GetSetMethod(true)?.Invoke(model, [list]);
            }
            else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                var map = (IDictionary)(property.GetValue(model) ?? Activator.CreateInstance(type)!);
                var (key, value) = (type.GetGenericArguments()[0], type.GetGenericArguments()[1]);
                map[key.IsValueType ? Activator.CreateInstance(key)! : values.FirstOrDefault(key.IsInstanceOfType) ?? RuntimeHelpers.GetUninitializedObject(key)] =
                    value.IsValueType ? Activator.CreateInstance(value) : null;
                property.GetSetMethod(true)?.Invoke(model, [map]);
            }
            else if (property.GetSetMethod(true) is { } setter)
            {
                var value = type == typeof(bool) ? true : type == typeof(int) ? 1 : type.IsEnum ? Enum.ToObject(type, 1)
                    : values.FirstOrDefault(type.IsInstanceOfType) ?? (type.IsAbstract || type.IsValueType ? null : RuntimeHelpers.GetUninitializedObject(type));
                setter.Invoke(model, [value]);
            }
        }
    }

    // Each PassState property of a model object reads empty, null, false or 0.
    private static void AssertEmptied(object model)
    {
        foreach (var property in PassState(model))
        {
            var value = property.GetValue(model);
            Assert.True(value is null or false or 0 || value is ICollection { Count: 0 } || (value is Enum e && Convert.ToInt64(e) == 0), $"{model.GetType().Name}.{property.Name}: {value}");
        }
    }

    private static void AssertBindingTwins(string program, string valid, string invalid, string codes)
    {
        AssertBindingCodes(program.Replace("@@", valid, StringComparison.Ordinal), string.Empty);
        AssertBindingCodes(program.Replace("@@", invalid, StringComparison.Ordinal), codes);
    }

    // Whether `source` binds completely exactly when `codes` is empty, with these distinct issue codes.
    private static void AssertBindingCodes(string source, string codes)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.Equal(codes.Length == 0, c.Bind().IsComplete);
        Assert.Equal(codes, string.Join(" ", c.Binding.Issues.Select(static x => x.Code.ToString()).Distinct().Order()));
    }

    private static DeclarationContainerKoto Container(Compilation c, string name) => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<DeclarationContainerKoto>().Single(x => x.Name == name);

    private static string Describe(Compilation c) => string.Join("\n", c.Binding.Issues.Select(x => $"{x.Code} ({x.Node.GetType().Name}, {x.Node.Akind}, {x.Node.Parent?.GetType().Name}): {x.Node}"));
}
