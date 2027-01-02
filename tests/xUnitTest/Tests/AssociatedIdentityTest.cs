// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class AssociatedIdentityTest(ITestOutputHelper output)
{
    private const string StoredElement = "contract Source\n    associate Element\nstruct Src\n    Self is Source\n    associate Source.Element is i32\nstruct W<S is Source>\n    public let e: S.Element\n";

    private const string FunctionOverProjection = "contract Q\n    associate B\nstruct M\n    Self is Q\n    associate Q.B is i32\nstruct M2\n    Self is Q\n    associate Q.B is i32\nstruct N\n    Self is Q\n    associate Q.B is string\n" +
        "func one(x: i32) -> i32 => x\nlet g: (i32) -> i32 = one\n";

    private const string ConditionsOverProjection = "contract Port\n    associate Item\ncontract Gives: Port\n    func give(self: ref/Self) -> Self.Item\ncontract Takes: Port\n    func take(self: ref/Self, item: Self.Item) -> i32\n" +
        "func pass<T is Gives and Takes>(port: ref/T) -> i32\n    return port.take(port.give())\nstruct Hook<F is (i32) -> M.(Q).B, X>\n    public init() => ()\n" +
        "    Self is Takes when X is Owned\n        associate Port.Item is (i64,)\n        public func take(self: ref/Self, item: (i64,)) -> i32 => 7\n" +
        "    Self is Gives when F is (i32) -> M2.(Q).B\n        associate Port.Item is (i64,)\n        public func give(self: ref/Self) -> (i64,) => (4096,)\n" +
        "let hook = Hook<(i32) -> i32, i32>.init()\nlet n = pass(hook)\n";

    private const string CyclicBaseA = "open struct BaseA\n    Self is HasItem\n    associate HasItem.Item is BaseA.Item\n";
    private const string CyclicBaseG = "open struct BaseG<T>\n    Self is HasItem\n    associate HasItem.Item is BaseG<T>.Item\n    var t: T\n";
    private const string Candidates = "contract C<E>\n    associate Item is E\ncontract Q<U>: C<i32>, C<U>\nstruct Gx<A>\n    Self is Q<A>\n" +
        "contract Box<K>\n    associate Item\ncontract UBox<K>: Box<K>\nstruct Map<K>\n    Self is UBox<K>\n    associate Item is u8\n" +
        "struct Two\n    Self is Box<i64>\n    Self is Box<i32>\n    associate Box<i64>.Item is u8\n    associate Box<i32>.Item is u8\n" +
        "struct G<A>\n    Self is Box<A>\n    Self is Box<Option<A>>\n    associate Box<A>.Item is u8\n    associate Box<Option<A>>.Item is u8\n" +
        "struct Bag<K>\n    Self is Box<K>\n    associate Item is u8\n    public struct Item\n        public init() => ()\n";

    private const string PathAtOrigin = "contract Sel<F>\n    associate Item\nstruct E {origin k}\n    Self is Sel<ref{k}/i32>\n    associate Item is i64\n" +
        "    public let n: ref{k}/i32\n    public init(n: ref{k}/i32) => self.n = n\nstruct Box<X>\n    public let v: Option<X>\n    public init() => self.v = .None\n" +
        "struct Dq\n    Self is Sel<((ref/i32) -> i32, ref{static}/i32)>\n    associate Item is i64\n    public init() => ()\n";

    private const string PathsByCondition = "contract Sel<F>\n    associate Item\ncontract P1<F>: Sel<F>\n    associate Sel<F>.Item is i32\ncontract P2<F>: Sel<F>\n    associate Sel<F>.Item is i64\nstruct Dg<V>\n";
    private const string FirstPath = "    Self is P1<ref{static}/i32> when V is i32\n";
    private const string SecondPath = "    Self is P2<ref{static}/i32> when V is i64\n";
    private const string PathsStorage = "    public let v: Option<V>\n    public init() => self.v = .None\n";
    private const string BothWays = "    x outlives y\n    y outlives x\n";

    private const string ConditionalInit = "struct HC<S is Addable<S>>\n    public var x: S.Output\n    public var y: S\n    public init(a: S)\n        S is PrimitiveInteger\n";

    [Theory]
    [InlineData("C<i32>, C<i64>")]
    [InlineData("C<i64>, C<i32>")]
    public void DistinctBoundParentsKeepBothAssociatedTypes(string parents)
    {
        var c = MinimalEmissionTest.Analyze(Declarations(parents));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var q = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<ContractKoto>().Single(static x => x.Name == "Q");
        Assert.Equal(2, q.SymbolOf()!.Contract!.AssociatedTypes.Count);
    }

    [Theory]
    [InlineData("Forward", "C<i32>, C<i64>")]
    [InlineData("Reverse", "C<i64>, C<i32>")]
    public void BothFamiliesExecuteThroughTheRefiningContract(string name, string parents)
    {
        const string Use = """

            func relay<T is Q> {origin a} (source: ref/T, small: ref{a}/i32, large: ref{a}/i64) -> T.(C<i64>).Item{a}
                let first: T.(C<i32>).Item{a} = source.borrow(small)
                return source.borrow(large)
            let source = S.init()
            let small: i32 = 7
            let large: i64 = 9
            require relay(source@ref, small@ref, large@ref) == 9 else => $abort("family")
            Console.writeLine("families")
            """;
        ScalarEmissionTest.EmitFixture("AssociatedIdentity" + name, Declarations(parents) + Use, "families\n");
    }

    [Theory]
    [InlineData("C<i32>, C<i64>")]
    [InlineData("C<i64>, C<i32>")]
    public void AnUnqualifiedFamilyIsAmbiguousAcrossDistinctBindings(string parents)
    {
        var c = MinimalEmissionTest.Analyze("contract C<E>\n    associate Item{origin a}\ncontract Q: " + parents + "\nfunc use<T is Q>(value: ref/T) -> T.Item{value}\n    $abort(\"unused\")");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, static x => x.Code == DiagnosticCode.AmbiguousBinding_Kd);
    }

    // SPEC 8.5.2, 8.3.2: an unqualified associated Type is unique under every Contract the premises supply for its receiver, a clause row
    // at depth included: at height 4 C2's row supplies Boxed's Item, and a premise naming Other adds a second (accepted before R7-C2c2 c2-3a
    // read Enumerate's rows: r17).
    [Theory]
    [InlineData("", "")]
    [InlineData("    T.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child is Other\n", "AmbiguousBinding_Kd")]
    public void AnUnqualifiedAssociatedTypeIsUniqueAcrossTheRowsAtDepth(string premise, string codes)
    {
        var c = MinimalEmissionTest.Check(ContractChain.Expand("contract Tree[9]\n    associate Child is Tree\ncontract Boxed\n    associate Item\ncontract Other\n    associate Item\n" +
            "contract C2[9]: Tree, Boxed\n    Self.(Tree).Child.(Tree).Child is C2\nfunc f<T is C2>(v: ref/T.(Tree).Child.(Tree).Child.(Tree).Child.(Tree).Child.Item) -> i32\n" +
            string.Empty + premise + "    return 0\n()"));
        Assert.Equal(codes, string.Join(" ", TestDiagnostics.Of(c).Select(static x => x.Code)));
    }

    // SPEC 8.5.2, 8.4.3, 8.9.2 (PLAN G1804; DECISIONS R7-M30): an inherited associated Type is read on its ancestor's row at the subject,
    // so `T.Output` under `T is PA` (`contract PA: Addable<Self>`) is `Addable<T>`'s one Output, which PA's clause makes T, and `need<T>()`
    // proves `T is Marker` (b1-assoc; it was AmbiguousBinding_Kd 9:5 with PA's key `Addable<Self>.Output` beside `Addable<T>.Output`,
    // and InvalidConstraint_Kd 10:5 at `need<T>()`). One declaration under two bindings stays two associated Types (b1r-assoc-args-i;
    // 8.5.1), so the unqualified name is ambiguous (it had a third, PA's key). PrimitiveInteger refines the five binary arithmetic Contracts
    // (SPEC 8.7.4), each with its own `Output`, so `T.Output` under `T is PrimitiveInteger` is ambiguous among five (s1-out-u; it was
    // UnresolvedBinding_Kd) and beside `T is Addable<i64>` among six (s1-out-w; it was accepted, `Addable<i64>`'s alone).
    [Theory]
    [InlineData("b1-assoc", "contract Marker\ncontract PA: Addable<Self>\n    Self.(Addable<Self>).Output is Self\nfunc need<X is Marker>()\n    ()\nfunc f<T is PA>()\n    T.Output is Marker\n    need<T>()\n", "")]
    [InlineData("b1r-assoc-args-i", "contract Marker\ncontract PA: Addable<Self>\n    Self.(Addable<Self>).Output is Self\nfunc f<T is PA and Addable<i32>>()\n    T.Output is Marker\n    ()\n", "AmbiguousBinding_Kd 5:5 T.Output, Addable<T>.Output, Addable<i32>.Output")]
    [InlineData("s1-out-u", "func keep<T is PrimitiveInteger>(x: T) -> T.Output\n    return x\n", "AmbiguousBinding_Kd 1:43 T.Output, Addable<T>.Output, Subtractable<T>.Output")]
    [InlineData("s1-out-w", "func keep<T is PrimitiveInteger and Addable<i64>>(x: T) -> T.Output\n    T.(Addable<i64>).Output is T\n    return x\n", "AmbiguousBinding_Kd 1:60 T.Output, Addable<T>.Output, Addable<i64>.Output")]
    public void AnInheritedAssociatedTypeIsReadOnItsAncestorsRow(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program + "public func main() => ()\n"))));

    // SPEC 8.4.3, 8.5.2, 8.5.1 (PLAN G2646): a projection names its declaring Contract at its receiver (Binding.ReferenceAt): under
    // `contract Q: P<Self>`, `S.Out` and `S.(Q).Out` are `S.(P<S>).Out`, `T.(Q).Out` is `T.(P<T>).Out`, and T.Next's is at T.Next. One
    // conformance reached by Q and by its own clause is one candidate of an unqualified name; another reference's is a second.
    [Theory]
    [InlineData("struct S\n    Self is Q\n    associate P<S>.Out is i32\nfunc f() -> S.Out => @@\n", "5", "\"a\"", "TypeMismatch_Kd")]
    [InlineData("struct S\n    Self is Q\n    associate P<S>.Out is i32\nfunc f() -> S.(Q).Out => @@\n", "5", "\"a\"", "TypeMismatch_Kd")]
    [InlineData("struct S<T>\n    Self is Q\n    associate P<S<T>>.Out is Option<T>\nfunc f(x: Option<@@>) -> S<i32>.Out => x\n", "i32", "i64", "TypeMismatch_Kd")]
    [InlineData("func f<T is Q and P<i32>>(x: T.(Q).Out) -> T.(P<@@>).Out\n    return x@move\n", "T", "i32", "TypeMismatch_Kd")]
    [InlineData("contract K\n    associate Next is Q\nfunc f<T is K>(x: T.Next.(Q).Out) -> T.Next.(P<@@>).Out\n    T.Next is P<i32>\n    return x@move\n", "T.Next", "i32", "TypeMismatch_Kd")]
    [InlineData("struct S\n    Self is Q\n    associate P<S>.Out is i32\n    Self is P<@@\nfunc f() -> S.Out => 5\n", "S>", "i64>\n    associate P<i64>.Out is i32", "AmbiguousBinding_Kd")]
    public void AProjectionNamesItsContractAtItsReceiver(string program, string valid, string invalid, string code)
    {
        foreach (var (argument, codes) in new[] { (valid, string.Empty), (invalid, code) })
        {
            var c = MinimalEmissionTest.Check("contract P<E>\n    associate Out\ncontract Q: P<Self>\n" + program.Replace("@@", argument, StringComparison.Ordinal) + "public func main() => ()\n");
            Assert.Equal((argument, codes), (argument, string.Join(" ", TestDiagnostics.Of(c).Select(static x => x.Code))));
        }
    }

    [Theory]
    [InlineData("i32", 1)]
    [InlineData("i64", 2)]
    public void SubstitutionDeduplicatesOnlyEqualFamilyReferences(string argument, int count)
    {
        var source = "contract C<E>\n    associate Item{origin a} is E\ncontract Q<U>: C<i32>, C<U>\nstruct S\n    Self is Q<" + argument + ">\n    public init() => ()\nlet value = S.init()";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var s = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<StructKoto>().Single(static x => x.Name == "S");
        var reference = Assert.Single(s.ConstraintNodes).ConstraintOf()!.Contract!;
        Assert.Equal(count, reference.Contract!.AssociatedTypes.Count);
        Assert.Equal(count, c.Binding.GetConformance(s.TypeOf()!, reference)!.AssociatedTypes.Count);
    }

    [Theory]
    [InlineData("C<i32>", true)]
    [InlineData("C<i64>", true)]
    [InlineData("C", false)]
    [InlineData("C<i16>", false)]
    public void RefinementsSelectAnExactAvailableReference(string qualifier, bool valid)
    {
        var source = "contract C<E>\n    associate Item{origin a} for ref{a}/E\ncontract Q: C<i32>, C<i64>\n    associate " + qualifier + ".Item{origin b} is ref{b}/i32\nlet present = 1";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        if (qualifier == "C")
        {
            // SPEC 8.5.1, 9.7 (the owner's O-145 (a)): a Contract with Type parameters named without them names no reference.
            Assert.Contains(c.Binding.Issues, static x => x.Code == DiagnosticCode.TypeMismatch_Kd && x.Node.ToString() == "C");
            Assert.DoesNotContain(c.Binding.Issues, static x => x.Code == DiagnosticCode.AmbiguousBinding_Kd);
        }
    }

    [Theory]
    // The unproven Copy of the other family's Item is SPEC 3.5's error at the bare read, Binding's TransferRequired_Kd (R6-check H1).
    [InlineData("i32", "")]
    [InlineData("i64", "TransferRequired_Kd value")]
    public void UniversalFamilyFactsDoNotCrossBoundReferences(string projected, string records)
    {
        var source = "contract C<E>\n    associate Item{origin a}\ncontract Q: C<i32>, C<i64>\n    associate C<i32>.Item{_} is Copy\n" +
            "func copy<T is Q> {origin a} (value: T.(C<" + projected + ">).Item{a}, marker: ref{a}/T)\n    let duplicate = value\nlet present = 1";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(records, string.Join("|", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        Assert.True(records.Length != 0 || c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    // SPEC 9.7.3, 8.4.3 (PLAN G798): a conformance is one associated candidate at the receiver's arguments, whether a premise added by
    // an earlier projection or the conformance table reaches it (the PLAN row, a generic Key, a user Contract); `Gx<i32>`'s two paths
    // reach one `C<i32>.Item`. The twins stay ambiguous: `Gx<i64>`'s two paths, two distinct conformances (`Two`, `G<i64>`) and a
    // nested Type named like the associated one (`Bag<i64>`, 9.7.3 both ways).
    [InlineData("()\n    let a: Dictionary<i64, u8>.(Indexable<i64>).Element = 7\n    let b: Dictionary<i64, u8>.Element = 7", "")]
    [InlineData("()\n    let a: Dictionary<i64, u8>.(Indexable<i64>).Element = 7\n    let b: Dictionary<i64, u8>.(UniqIndexable<i64>).Element = 7\n    let c: Dictionary<i64, u8>.Element = 7", "")]
    [InlineData("()\n    let a: Dictionary<i64, u8>.Element = 7\n    let b: Dictionary<i64, u8>.(UniqIndexable<i64>).Element = 7", "")]
    [InlineData(
        "<P is Equatable>(d: ref/Dictionary<P, u8>, v: Dictionary<P, u8>.(Indexable<P>).Element) -> Dictionary<P, u8>.Element\n" +
            "    let a: Dictionary<P, u8>.(UniqIndexable<P>).Element = 7\n    let b: Dictionary<P, u8>.Element = 7\n    return v@move",
        "")]
    [InlineData("()\n    let a: Map<i64>.(Box<i64>).Item = 7\n    let b: Map<i64>.(UBox<i64>).Item = 7\n    let c: Map<i64>.Item = 7", "")]
    [InlineData("()\n    let a: Gx<i32>.Item = 7", "")]
    [InlineData("()\n    let a: Gx<i32>.(C<i32>).Item = 7\n    let b: Gx<i32>.Item = 7", "")]
    [InlineData("()\n    let a: Gx<i64>.Item = 7", "AmbiguousBinding_Kd Gx<i64>.Item")]
    [InlineData("()\n    let a: Gx<i64>.(C<i64>).Item = 7\n    let b: Gx<i64>.Item = 7", "AmbiguousBinding_Kd Gx<i64>.Item")]
    [InlineData("()\n    let a: Two.(Box<i64>).Item = 7\n    let b: Two.Item = 7", "AmbiguousBinding_Kd Two.Item")]
    [InlineData("()\n    let a: G<i64>.(Box<i64>).Item = 7\n    let b: G<i64>.Item = 7", "AmbiguousBinding_Kd G<i64>.Item")]
    [InlineData("()\n    let a: Bag<i64>.(Box<i64>).Item = 7\n    let b: Bag<i64>.Item = 7", "AmbiguousBinding_Kd Bag<i64>.Item")]
    public void AConformanceIsOneCandidateAtTheReceiversArguments(string probe, string records)
    {
        var c = MinimalEmissionTest.Analyze(Candidates + "func probe" + probe + "\nlet present = 1");
        Assert.Equal(records, string.Join("|", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        Assert.True(records.Length != 0 || c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("U", true)]
    [InlineData("V", false)]
    public void FormationDomainsUseTheSelectedDeclaringReference(string target, bool valid)
    {
        var source = "contract C<E>\n    associate Item{origin a} for ref{a}/E\ncontract Q<U, V>: C<U>, C<V>\n" +
            "func use<T is Q<U, V>, U, V>(source: ref/T, value: ref/U) -> T.(C<" + target + ">).Item{value}\n    $abort(\"unused\")\nlet present = 1";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("i32", 1)]
    [InlineData("i64", 2)]
    public void InheritedAssociatedIdentitiesComposeBaseSubstitution(string argument, int count)
    {
        var source = "contract C<E>\n    associate Item{origin a} is E\ncontract Q<U>: C<i32>, C<U>\nopen struct Base<U>\n    Self is Q<U>\n    public init() => ()\n" +
            "struct Derived: Base<" + argument + ">\n    Self is Q<" + argument + ">\n    public init() : base() => ()\nlet present = 1";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var derived = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<StructKoto>().Single(static x => x.Name == "Derived");
        var reference = Assert.Single(derived.ConstraintNodes).ConstraintOf()!.Contract!;
        Assert.All(c.Binding.GetConformanceDefinition(derived.TypeOf()!, reference)!.Paths, path =>
        {
            Assert.True(path.IsVerified);
            Assert.Equal(count, path.AssociatedTypes.Count);
            foreach (var (identity, type) in path.AssociatedTypes)
            {
                Assert.Same(identity.Contract.Type!.Components[0], type);
            }
        });
    }

    // SPEC 8.5.1 (O-639 (e) U3): a path stores a specified binding as written, a Type of its head scope: the clause's own Type. Sd's
    // `A.(K).Y` and Sc's `Src.(K).Y` (i32 in Sc's conformance scope) stay projections, and the library's OwningIterator stores its
    // out-of-block specification of LentItem on its Iterator path too, where Iterator's `LentItem{_} is Item` is an obligation.
    [Fact]
    public void APathStoresItsSpecifiedBindingsAsWritten()
    {
        const string Source = "contract HasItem\n    associate Item\ncontract K\n    associate Y\ncontract K2: K\n    Self.(K).Y is i32\n" +
            "struct Sd<A is K2>\n    Self is HasItem\n    associate HasItem.Item is A.(K).Y\n" +
            "struct Src\n    Self is K\n    associate K.Y is i32\nstruct Sc\n    Self is HasItem\n    associate HasItem.Item is Src.(K).Y\n" +
            "contract K3: K\n    associate Z\n    Self.(K).Y is Self.(K3).Z\nstruct Sk\n    Self is K3\n    associate K3.Z is i32\nlet present = 1";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var hasItem = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<ContractKoto>().Single(static x => x.Name == "HasItem").SymbolOf()!;
        foreach (var name in (string[])["Sd", "Sc"])
        {
            var type = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<StructKoto>().Single(x => x.Name == name);
            var written = type.Members.OfType<IsKoto>().Single(static x => x.IsAssociatedConstraint).ConstraintOf()!.RequiredType;
            var path = Assert.Single(c.Binding.GetConformanceDefinition(type.TypeOf()!, hasItem)!.Paths);
            Assert.Same(written, Assert.Single(path.AssociatedTypes).Value);
        }

        // With no specification, the first candidate with the Contract's Self substituted: Sk's K3 path stores K3's `Self.(K).Y is
        // Self.(K3).Z` as `Sk.(K3).Z`, not i32.
        var sk = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<StructKoto>().Single(static x => x.Name == "Sk").TypeOf()!;
        var k3 = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<ContractKoto>().Single(static x => x.Name == "K3").SymbolOf()!;
        var skPath = Assert.Single(c.Binding.GetConformanceDefinition(sk, k3)!.Paths);
        var stored = skPath.AssociatedTypes.Single(static x => x.Key.Symbol.Name == "Y").Value;
        Assert.Equal(BoundTypeKind.AssociatedProjection, stored.Kind);
        Assert.Same(sk, stored.Components[0]);
        Assert.Equal("Z", stored.Symbol!.Name);

        var library = KotoTree.Walk(c.Library.Kotonoha.RootKoto).ToArray();
        var owning = library.OfType<StructKoto>().Single(static x => x.Name == "OwningIterator");
        var lent = c.Semantics.ConstraintOf(owning.Members.OfType<IsKoto>().First(static x => x.IsAssociatedConstraint))!.RequiredType;
        var iterator = library.OfType<ContractKoto>().Single(static x => x.Name == "Iterator").SymbolOf(c)!;
        var iteratorPath = Assert.Single(c.Binding.GetConformanceDefinition(owning.TypeOf(c)!, iterator)!.Paths);
        Assert.Same(lent, iteratorPath.AssociatedTypes.Single(static x => x.Key.Symbol.Name == "LentItem").Value);
    }

    [Fact]
    public void EqualBoundDiamondsNeedOnlyOneSpecification()
    {
        const string Source = "contract C<E>\n    associate Item{origin a}\ncontract Left: C<i32>\ncontract Right: C<i32>\ncontract Q: Left, Right\nstruct S\n    Self is Q\n    associate Item{_} is i32\nlet present = 1";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var q = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<ContractKoto>().Single(static x => x.Name == "Q");
        Assert.Single(q.SymbolOf()!.Contract!.AssociatedTypes);
    }

    [Fact]
    public void EditsRemoveObsoleteAssociatedMappings()
    {
        const string Source = "contract C<E>\n    associate Item{origin a} is E\ncontract Q: C<i32>, C<i64>\nstruct S\n    Self is Q\nlet present = 1";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var q = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<ContractKoto>().Single(static x => x.Name == "Q");
        var s = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<StructKoto>().Single();
        var mapping = c.Binding.GetConformance(s.TypeOf()!, q.SymbolOf()!)!;
        var old = mapping.AssociatedTypes.Keys.ToArray();
        Assert.Equal(2, old.Length);
        var donor = CompilationTestHelper.ParseSuccess("contract Q: C<i64>").Kotonoha.RootKoto.NestedDeclarationContainers.OfType<ContractKoto>().Single();
        Assert.True(KotoHelper.Replace(q, q.Bases[0], ParseTestHelper.Detach(donor.Bases[0], new CodeBlockKoto(q.CodeContext))));
        Assert.False(mapping.IsVerified);
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(old[1], Assert.Single(mapping.AssociatedTypes).Key);
        Assert.False(mapping.AssociatedTypes.ContainsKey(old[0]));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmBoundAssociatedRebindDoesNotAllocate()
    {
        var c = MinimalEmissionTest.Analyze(Declarations("C<i32>, C<i64>"));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var bytes = AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void AmbiguityExplainsBothBoundReferencesInCliAndLsp()
    {
        const string Source = "contract C<E>\n    associate Item\nfunc f<U is C<i32> and C<i64>>(x: U.Item) -> i32\n    return 0\nlet present = 1";
        var path = Path.GetFullPath("associated-identity.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var record = Assert.Single(result.Diagnostics);
        Assert.Equal("AmbiguousBinding_Kd", record.Code);
        Assert.Equal("no unique best candidate among 2 candidates", record.Label);
        Assert.Equal(new SourceSpan(Source.IndexOf("U.Item", StringComparison.Ordinal), "U.Item".Length), record.Span);
        Assert.Equal(["C<i32>.Item", "C<i64>.Item"], record.Related!.Select(static x => x.Label));
        Assert.Null(record.Note); // R7-E2 E2-5b (D3, Q13's M3): the identities the Note named stay the related labels, in CLI and LSP.
        Assert.Empty(record.Repairs ?? []);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("C<i32>.Item", console.Text, StringComparison.Ordinal);
        Assert.Contains("C<i64>.Item", console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(record.Display!.Range!.Value, sent.Range);
            Assert.Equal(record.Code, sent.Code);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    [Fact]
    public void AnAmbiguousSubjectKeepsIndependentRequirementAndExpressionFailures()
    {
        const string Source = "contract C<E>\n    associate Item\nfunc f<U is C<i32> and C<i64>>(x: i32) -> i32\n    U.Item is Missing\n    return x\nlet wrong: i32 = true";
        var c = MinimalEmissionTest.Analyze(Source);
        c.Binding.ReportDiagnostics();
        // A requirement name may denote either a Type or a Contract, so a missing one is UnresolvedBinding. The clause's verdict over
        // its failed (ambiguous) subject rests on that subject's record (SPEC 23.1.2; G507, the owner's O-169 (a): one record per
        // invalid subject); the requirement's and the expression's records are independent.
        Assert.Equal(["AmbiguousBinding_Kd", "UnresolvedBinding_Kd", "TypeMismatch_Kd"], TestDiagnostics.Of(c).Select(static x => x.Code));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AmbiguousBindingsCountDistinctReferencesAndReuseFailureStorage()
    {
        const string Source = "contract C<E>\n    associate Item\nfunc f<U is C<i32> and C<i64> and C<i16>>(x: U.Item) -> i32\n    return 0\nlet present = 1";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.False(c.Binding.Result.IsComplete);
        var bytes = AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final));
        Assert.Equal(0, bytes);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        Assert.Equal("no unique best candidate among 3 candidates", Assert.Single(TestDiagnostics.Of(c)).Label);
    }

    [Fact]
    public void InheritedFamiliesExecuteWithTheirOriginalMappings()
    {
        var declarations = Declarations("C<i32>, C<i64>").Replace("struct S", "open struct S", StringComparison.Ordinal);
        const string Use = """

            struct Derived: S
                public init() : base() => ()
            func relay<T is Q> {origin a} (source: ref/T, small: ref{a}/i32, large: ref{a}/i64) -> T.(C<i64>).Item{a}
                let first: T.(C<i32>).Item{a} = source.borrow(small)
                return source.borrow(large)
            let source = Derived.init()
            let small: i32 = 7
            let large: i64 = 9
            require relay(source@ref, small@ref, large@ref) == 9 else => $abort("inherited family")
            Console.writeLine("inherited")
            """;
        ScalarEmissionTest.EmitFixture("AssociatedIdentityInherited", declarations + Use, "inherited\n");
    }

    // SPEC 8.3.3 Recursion, Unbounded Types (DECISIONS BU-50): a conformance binding revisited while it is being resolved, directly
    // (`A.Item is A.Item`), through another binding (A and B) or with a growing argument (`G<T> { Item is G<G<T>>.Item }`, A<T> and B<T>),
    // names no Type. The cycle's first conformance has its InvalidAssociatedType_Kd (SPEC 23.1.2), on which the others, each specification
    // on the cycle and each use of the conformance (a parameter's Type, a call's) rest, none on its own record; the call keeps its
    // NoApplicableOverload_Kd. Normalizing or storing an instance whose Field projects through it ends; the growing forms overflowed the stack before (ContractTypeCore at the call, KeptType in the MIR).
    // A Field whose projection names no Type does not substitute (null), so the instance's storage is Rejected, a dependent of the
    // specification's record (SPEC 23.1.2, DECISIONS BU-38): the analysis, and on sel the collector, add no record (before, sel's `check`
    // added CheckFaulted_Kd, "Layout has no row for the Type Item"). PLAN G4422: so it is where another binding asks the same parts before and after the one that uses itself.
    [Theory]
    [InlineData("struct A\n    Self is HasItem\n    associate HasItem.Item is A.Item\n", "A")]
    [InlineData("struct A\n    Self is HasItem\n    associate HasItem.Item is B.Item\nstruct B\n    Self is HasItem\n    associate HasItem.Item is A.Item\n", "A")]
    [InlineData("struct G<T>\n    Self is HasItem\n    associate HasItem.Item is G<G<T>>.Item\n", "G<i32>")]
    [InlineData("struct A<T>\n    Self is HasItem\n    associate HasItem.Item is B<A<T>>.Item\nstruct B<T>\n    Self is HasItem\n    associate HasItem.Item is A<T>.Item\n", "A<i32>")]
    [InlineData("struct G<T>\n    Self is HasItem\n    associate HasItem.Item is G<G<T>>.Item\nstruct W<T>\n    Self is HasItem\n    associate HasItem.Item is (G<T>.Item, G<G<T>>.Item, G<T>.Item)\n", "W<i32>")]
    [InlineData("struct A\n    Self is HasItem\n    associate HasItem.Item is (B.Item, i32)\nstruct B\n    Self is HasItem\n    associate HasItem.Item is (A.Item, bool)\nstruct W<T>\n    Self is HasItem\n    associate HasItem.Item is (B.Item, A.Item, B.Item)\n", "W<W<i32>>")]
    public void ABindingThatUsesItselfNamesNoType(string declarations, string subject)
    {
        var source = "contract HasItem\n    associate Item\nstruct HA<S is HasItem>\n    var x: S.Item\n" +
            "    public init(x: S.Item) => self.x = x@move\n" + declarations + $"func f(h: HA<{subject}>) => ()\npublic func main() -> ()\n" +
            $"    var h = HA<{subject}>.init(null)\n    return\n";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(["InvalidAssociatedType_Kd Self is HasItem", $"NoApplicableOverload_Kd HA<{subject}>.init(null)"], c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}"));
        Assert.Empty(c.Problems);
        Assert.Empty(c.BuildMir().Records(MirRecordClass.Collection));
        var holder = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Parameters[0].Type.TypeOf()!;
        Assert.Equal((Binding.StorageOutcome.Rejected, null), (c.Binding.PrepareTypeStorage(holder), AdtDef.FieldType(c.Types, holder, 0)));
        Assert.Empty(c.BuildMir().Findings);
    }

    // SPEC 8.2.3 (PLAN G4422): `T.Item` is i32 and `U.Item` is `(T.Item, bool)`, and each is read on the way to the other, since the Type that a premise gives its subject names the other one.
    // So what `U.Item` is while `T.Item` is being formed (`(T.Item, bool)`) is no answer beside it: the Type of z is formed whole at each place.
    [Fact]
    public void WhatAProjectionIsWithinAnothersFormationStaysThere()
    {
        var c = CompilationTestHelper.BindSuccess("contract Src\n    associate Item\nstruct Pack<A, B>\n    Self is Src\n    associate Src.Item is A\n" +
            "func f<T is Pack<i32, U.(Src).Item>, U is Pack<(T.(Src).Item, bool), i32>, Z is Pack<(T.(Src).Item, U.(Src).Item, T.(Src).Item), i32>>(z: Z.(Src).Item, whole: (i32, (i32, bool), i32)) => ()\n" +
            "public func main() => ()\n");
        var parameters = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Parameters;
        Assert.Same(parameters[1].Type.TypeOf(), parameters[0].Type.TypeOf());
    }

    // SPEC 8.3.3, 8.6.1 (DECISIONS BU-50): an inherited conformance binds what its base's binds, so where the base's binding is rejected
    // (`BaseA.Item is BaseA.Item`) a derived Type's projection names no Type either, one level down (inhcyc), two levels down or under a
    // generic base's arguments: the base's conformance has the one record, on which its specification and projection, each base clause, each
    // derived declaration and the use rest (SPEC 23.1.2), and the Field's storage is Rejected, a dependent (before, the inherited arm reported no rejection, so the Field kept
    // `DerA.Item`, which sel's `check` faulted on: CheckFaulted_Kd, "Layout has no row for the Type Item"). The twin whose base binds `i32`
    // is valid, its Field i32.
    [Theory]
    [InlineData(CyclicBaseA + "struct DerA : BaseA\n    var m: i32\n", "DerA", true)]
    [InlineData(CyclicBaseA + "open struct DerA : BaseA\n    var m: i32\nstruct DerB : DerA\n    var n: i32\n", "DerB", true)]
    [InlineData(CyclicBaseG + "struct DerG : BaseG<i32>\n    var m: i32\n", "DerG", true)]
    [InlineData("open struct BaseA\n    Self is HasItem\n    associate HasItem.Item is i32\nstruct DerA : BaseA\n    var m: i32\n", "DerA", false)]
    public void AnInheritedBindingKeepsItsBasesVerdict(string declarations, string subject, bool rejected)
    {
        var c = MinimalEmissionTest.Analyze("contract HasItem\n    associate Item\nstruct HA<S is HasItem>\n    var x: S.Item\n" + declarations +
            $"func f(h: HA<{subject}>) => ()\npublic func main() -> ()\n    return\n");
        Assert.Equal(rejected ? ["InvalidAssociatedType_Kd Self is HasItem"] : [], c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}"));
        Assert.Empty(c.Problems);
        Assert.Empty(c.BuildMir().Records(MirRecordClass.Collection));
        var holder = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Parameters[0].Type.TypeOf()!;
        var verdict = rejected ? (Binding.StorageOutcome.Rejected, null) : (Binding.StorageOutcome.Prepared, BoundType.I32);
        Assert.Equal(verdict, (c.Binding.PrepareTypeStorage(holder), AdtDef.FieldType(c.Types, holder, 0)));
        Assert.Empty(c.BuildMir().Findings);
    }

    // SPEC 8.2.3, 8.7.4 (PLAN G281): a body reads a stored part in its own scope, as a call's signature is read, so the use's premise
    // completes a projection the generic declaration's storage keeps pending (DECISIONS BU-50): `h.x` of `HAd<T>` and `HAd<Wrapping<T>>`
    // (also through `ref/`) and `HNg<Wrapping<T>>` under `T is PrimitiveInteger`, a Case payload constructed (`.A(a + a)`, `.A(s@move)`)
    // and bound by a Pattern, a Field written, and `T.(HasItem).Item is i32`'s premise, also as a conditional constructor's `self.x`
    // (SPEC 7.5: written, read, under the identity premise); closed instances read as before. Before, each was TypeMismatch_Kd ("found
    // T.Output", "expected S.Output"). Read without the premise (`T is Addable<T>`), or a read, write, payload, Pattern binding or
    // constructor write as bool, stays TypeMismatch_Kd. The constructor's `self.x` write Binding rejects for its value still places a
    // value derived from that failure (DECISIONS R5-M195), so A1 records nothing there (Q13: the two dependent UninitializedPlace_Kd at that
    // write and at the constructor went).
    [Theory]
    [InlineData("func f<T is PrimitiveInteger>(a: T) -> T\n    let h = HAd<T>.init(x: a + a)\n    return h.x\n", "let v = f(3@i32)", "")]
    [InlineData("func f<T is PrimitiveInteger>(a: Wrapping<T>) -> Wrapping<T>\n    let h = HAd<Wrapping<T>>.init(x: a + a)\n    return h.x\n", "let v = f(3@Wrapping<i32>)", "")]
    [InlineData("func f<T is PrimitiveInteger>(a: Wrapping<T>) -> Wrapping<T>\n    let h = HNg<Wrapping<T>>.init(x: -a)\n    return h.x\n", "let v = f(3@Wrapping<u8>)", "")]
    [InlineData("func f<T is PrimitiveInteger>(h: ref/HAd<Wrapping<T>>) -> Wrapping<T>\n    return h.x\n", "let h = HAd<Wrapping<i32>>.init(x: 3@Wrapping<i32>)\n    let v = f(h@ref)", "")]
    [InlineData("func f<T is PrimitiveInteger>(a: Wrapping<T>) -> EW<Wrapping<T>>\n    let e = EW<Wrapping<T>>.A(a + a)\n    return e@move\n", "let v = f(3@Wrapping<i32>)", "")]
    [InlineData("func f<T is PrimitiveInteger>(a: Wrapping<T>) -> EW<Wrapping<T>>\n    let s = a + a\n    let e: EW<Wrapping<T>> = .A(s@move)\n    return e@move\n", "let v = f(3@Wrapping<i32>)", "")]
    [InlineData("func f<T is PrimitiveInteger>(e: EW<Wrapping<T>>, a: Wrapping<T>) -> Wrapping<T>\n    return match e@move\n        .A(let v) => v\n        .B => a\n", "let v = f(EW<Wrapping<i32>>.A(3@Wrapping<i32>), 1@Wrapping<i32>)", "")]
    [InlineData("func f<T is PrimitiveInteger>(h: uniq/HAd<T>, a: T) -> ()\n    h.x = a + a\n    return\n", "var h = HAd<i32>.init(x: 1)\n    f(h@uniq, 2)", "")]
    [InlineData("func f<T is HasItem>(h: ref/HP<T>) -> i32\n    T.(HasItem).Item is i32\n    return h.x\n", "let h = HP<SrcI>.init(x: 3)\n    let v = f(h@ref)", "")]
    [InlineData(ConditionalInit + "        self.x = a + a\n        self.y = a\n", "let h = HC<i32>.init(a: 3)", "")]
    [InlineData(ConditionalInit + "        self.x = a + a\n        self.y = self.x + a\n", "let h = HC<i32>.init(a: 3)", "")]
    [InlineData("struct HQ<S is HasItem>\n    public var x: S.Item\n    public init(n: i32)\n        S.(HasItem).Item is i32\n        self.x = n\n", "let h = HQ<SrcI>.init(n: 3)", "")]
    [InlineData("func f(a: i32, w: Wrapping<i32>) -> (i32, Wrapping<i32>)\n    let h = HAd<i32>.init(x: a + a)\n    let k = HAd<Wrapping<i32>>.init(x: w + w)\n    return (h.x, k.x)\n", "let v = f(3, 4@Wrapping<i32>)", "")]
    [InlineData("func f<T is PrimitiveInteger>(a: T) -> bool\n    let h = HAd<T>.init(x: a + a)\n    return h.x\n", "let v = f(3@i32)", "return h.x")]
    [InlineData("func f<T is Addable<T>>(h: ref/HAd<T>) -> T\n    return h.x\n", "let h = HAd<i32>.init(x: 3)\n    let v = f(h@ref)", "return h.x")]
    [InlineData("func f<T is PrimitiveInteger>(h: uniq/HAd<T>, a: T) -> ()\n    h.x = true\n    return\n", "var h = HAd<i32>.init(x: 1)\n    f(h@uniq, 2)", "h.x = true")]
    [InlineData("func f<T is PrimitiveInteger>(a: T) -> EW<T>\n    return EW<T>.A(true)\n", "let v = f(3@i32)", "EW<T>.A(true)")]
    [InlineData("func f<T is PrimitiveInteger>(e: EW<T>, a: T) -> bool\n    return match e@move\n        .A(let v) => v\n        .B => true\n", "let v = f(EW<i32>.A(3), 1)", "match e@move")]
    [InlineData(ConditionalInit + "        self.x = true\n        self.y = a\n", "let h = HC<i32>.init(a: 3)", "self.x = true")]
    public void AStoredPartIsReadInItsUseScope(string declarations, string use, string mismatch, params string[] problems)
    {
        const string Holders = """
            contract HasItem
                associate Item
            struct SrcI
                Self is HasItem
                associate HasItem.Item is i32
            struct HP<S is HasItem>
                public var x: S.Item
                public init(x: S.Item) => self.x = x@move
            struct HAd<S is Addable<S>>
                public var x: S.Output
                public init(x: S.Output) => self.x = x@move
            struct HNg<S is Negatable>
                public var x: S.Output
                public init(x: S.Output) => self.x = x@move
            enum EW<S is Addable<S>>
                A(S.Output)
                B

            """;
        var c = MinimalEmissionTest.Analyze(Holders + declarations + $"public func main() -> ()\n    {use}\n    return\n");
        Assert.Equal(mismatch.Length == 0 ? [] : [$"TypeMismatch_Kd {mismatch}"], c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}".Split('\n')[0]));
        Assert.Equal(problems, c.Problems.Select(x => $"{x.Code} {c.SyntaxOf(x.Subject)}".Split('\n')[0]));
    }

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records), the verdict from SPEC. A marker other
    // than guard names the unit or PLAN row that the row came with; an Explicit row is Explicit until its PLAN row closes and its unit removes the marker.
    [Theory]
    // SPEC 8.2.3 Projections: an instance's stored projection is its binding, substituted.
    [InlineData("guard", "g187", StoredElement + "func g(w: W<Src>) -> i32 => w.e\n", "")]
    [InlineData("guard", "g187r", StoredElement + "func g(w: ref/W<Src>) -> i32\n    let v: i32 = w.e\n    return v\n", "")]
    [InlineData("guard", "g187n", StoredElement + "func g(w: W<Src>) -> u8 => w.e\n", "TypeMismatch_Kd: func g(w: W<Src>) -> u8 => w.e")]
    // The result of a Constraint's Function Type, and of the conditions of two conformances that then agree.
    [InlineData("guard", "function", FunctionOverProjection + "func f<F is (i32) -> M.(Q).B>(f: ref/F) -> i32\n    return 1\nlet r = f(g)\n", "")]
    [InlineData("guard", "function-other", FunctionOverProjection + "func f<F is (i32) -> N.(Q).B>(f: ref/F) -> i32\n    return 1\nlet r = f(g)\n", "NoApplicableOverload_Kd: let r = f(g)")]
    [InlineData("guard", "conditions", FunctionOverProjection + "func f<F>(f: ref/F) -> i32\n    return 1\n" + ConditionsOverProjection, "")]
    public void AnInstancesStoredProjectionIsItsBinding(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 8.2.3 (Projections, common Function Types), 15.6.5 (DECISIONS R7-M659): a projection selects the path whose reference its view proves
    // identical with its own: Origins equal by premises, quantified ones by position. A relation proven one way, in one Semantics case or of
    // another region proves nothing, and a proven one gives the Item of the path that holds, in either order of the paths. An equality over a
    // region of the body selects the path and is owed where the Type is written (region-other: that record alone). `item` is what
    // `f` returns for a local of `type`. Fail-before: every valid row is refused.
    [Theory]
    [InlineData("equal", PathAtOrigin, "func f(x: ref/i32, y: ref/i32)", BothWays, "E{x}.(Sel<ref{y}/i32>).Item", "i64", "")]
    [InlineData("equal-item", PathAtOrigin, "func f(x: ref/i32, y: ref/i32)", BothWays, "E{x}.(Sel<ref{y}/i32>).Item", "i32", "TypeMismatch_Kd")]
    [InlineData("one-way", PathAtOrigin, "func f(x: ref/i32, y: ref/i32)", "    x outlives y\n", "E{x}.(Sel<ref{y}/i32>).Item", "i64", "UnprovenConstraint_Kd TypeMismatch_Kd")]
    [InlineData("identity", PathAtOrigin, "func f<T is E{x}.(Sel<ref{y}/i32>).Item>(x: ref/i32, y: ref/i32)", BothWays + "", "T", "i64", "")]
    [InlineData("quantified", PathAtOrigin, "func f(x: ref/i32)", "    x outlives static\n", "Dq.(Sel<((ref/i32) -> i32, ref{x}/i32)>).Item", "i64", "")]
    [InlineData("quantified-fixed", PathAtOrigin, "func f(x: ref/i32)", "    x outlives static\n", "Dq.(Sel<((ref{static}/i32) -> i32, ref{x}/i32)>).Item", "i64", "UnsatisfiedConstraint_Kd TypeMismatch_Kd")]
    [InlineData("region", PathAtOrigin, "func f(x: ref/i32, y: ref/i32)", "    let e: E{origin r} = E.init(x)\n", "E{x}.(Sel<ref{r}/i32>).Item", "i64", "")]
    [InlineData("region-other", PathAtOrigin, "func f(x: ref/i32, y: ref/i32)", "    let e: E{origin r} = E.init(y)\n", "E{x}.(Sel<ref{r}/i32>).Item", "i64", "UnprovenConstraint_Kd")]
    [InlineData("region-other-item", PathAtOrigin, "func f(x: ref/i32, y: ref/i32)", "    let e: E{origin r} = E.init(y)\n", "E{x}.(Sel<ref{r}/i32>).Item", "i32", "UnprovenConstraint_Kd TypeMismatch_Kd")]
    [InlineData("case", PathAtOrigin, "func f<s/T> {origin a} (x: ref/Box<s{a}/T>)", "    s is ref\n    x outlives a\n", "E{a}.(Sel<ref{x}/i32>).Item", "i64", "")]
    [InlineData("one-case", PathAtOrigin, "func f<s/T> {origin a} (x: ref/Box<s{a}/T>)", "    s is owner or ref\n    x outlives a\n", "E{a}.(Sel<ref{x}/i32>).Item", "i64", "UnprovenConstraint_Kd TypeMismatch_Kd")]
    [InlineData("paths-1", PathsByCondition + FirstPath + SecondPath + PathsStorage, "func f<W is i64>(x: ref/i32)", "    x outlives static\n", "Dg<W>.(Sel<ref{x}/i32>).Item", "i64", "")]
    [InlineData("paths-2", PathsByCondition + SecondPath + FirstPath + PathsStorage, "func f<W is i64>(x: ref/i32)", "    x outlives static\n", "Dg<W>.(Sel<ref{x}/i32>).Item", "i64", "")]
    [InlineData("paths-item-1", PathsByCondition + FirstPath + SecondPath + PathsStorage, "func f<W is i64>(x: ref/i32)", "    x outlives static\n", "Dg<W>.(Sel<ref{x}/i32>).Item", "i32", "TypeMismatch_Kd")]
    [InlineData("paths-item-2", PathsByCondition + SecondPath + FirstPath + PathsStorage, "func f<W is i64>(x: ref/i32)", "    x outlives static\n", "Dg<W>.(Sel<ref{x}/i32>).Item", "i32", "TypeMismatch_Kd")]
    [InlineData("paths-open-1", PathsByCondition + FirstPath + SecondPath + PathsStorage, "func f<W>(x: ref/i32)", "    x outlives static\n", "Dg<W>.(Sel<ref{x}/i32>).Item", "i64", "UnprovenConstraint_Kd TypeMismatch_Kd")]
    [InlineData("paths-open-2", PathsByCondition + SecondPath + FirstPath + PathsStorage, "func f<W>(x: ref/i32)", "    x outlives static\n", "Dg<W>.(Sel<ref{x}/i32>).Item", "i64", "UnprovenConstraint_Kd TypeMismatch_Kd")]
    public void AProjectionSelectsByProvenIdentity(string form, string declarations, string signature, string premises, string type, string item, string codes)
    {
        var local = $"let t: Option<{type}> = .None";
        var records = codes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => x == "TypeMismatch_Kd" ? x + ": return t" : $"{x}: {local}");
        CompilationTestHelper.AssertRecordsAtLines(form, $"{declarations}{signature} -> Option<{item}>\n{premises}    {local}\n    return t\n()", string.Join(" | ", records));
    }

    private static string Declarations(string parents) => """
        contract C<E>
            associate Item{origin a}
            func borrow(self: ref/Self, value: ref/E) -> Self.Item{value}
        contract Q: PARENTS
        struct S
            Self is Q
            associate C<i32>.Item{origin a} is ref{a}/i32
            associate C<i64>.Item{origin a} is ref{a}/i64
            public init() => ()
            public func borrow(self: ref/Self, value: ref/i32) -> ref{value}/i32 => value
            public func borrow(self: ref/Self, value: ref/i64) -> ref{value}/i64 => value

        """.Replace("PARENTS", parents, StringComparison.Ordinal);
}
