// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public sealed partial class HoverProjectionTest
{
    [Fact]
    public void DeclarationsAndResolvedUsesShareDetachedContractsAndComments()
    {
        const string text = "/// The record.\nstruct Record\n    /// The count.\n    public var count: i32 = 0\n/// Read a count.\nfunc read(value: ref/Record) -> i32 => value.count\n";
        var snapshot = Project(text);
        var type = At(snapshot, text.IndexOf("Record", StringComparison.Ordinal));
        Assert.Equal("struct Record", Assert.Single(type.Declarations).Header);
        Assert.Equal(ConstraintProof.Refuted, type.Copy);
        var reference = At(snapshot, text.LastIndexOf("Record", StringComparison.Ordinal));
        Assert.Same(type.Declarations[0], Assert.Single(reference.Declarations));
        var property = At(snapshot, text.IndexOf("count:", StringComparison.Ordinal));
        Assert.Equal("public var count: i32", Assert.Single(property.Declarations).Header);
        Assert.Null(property.Copy);
        Assert.Same(property.Declarations[0], Assert.Single(At(snapshot, text.LastIndexOf("count", StringComparison.Ordinal)).Declarations));
        var comment = Assert.Single(property.Declarations[0].Documentation);
        Assert.Equal("The count.", comment.Text());
        var function = At(snapshot, text.IndexOf("read(", StringComparison.Ordinal));
        Assert.Equal("func read(value: ref/Record) -> i32", Assert.Single(function.Declarations).Header);
        Assert.NotNull(At(snapshot, text.IndexOf("value:", StringComparison.Ordinal)).Variable);
        Assert.NotNull(At(snapshot, text.LastIndexOf("value.", StringComparison.Ordinal)).Variable);
        Assert.Equal(-1, Document(snapshot).Find(text.IndexOf("///", StringComparison.Ordinal)));
    }

    [Fact]
    public void CopyQueriesKeepCompleteTypesAndUseConstraints()
    {
        const string text = "func unknown<T>(x: ref/T) => ()\nfunc copied<T>(x: T)\n    T is Copy\n    return\nfunc borrowed(x: uniq/i32) => ()\n";
        var snapshot = Project(text);
        Assert.Equal(ConstraintProof.Unknown, At(snapshot, text.IndexOf("T>", StringComparison.Ordinal)).Copy);
        Assert.Equal(ConstraintProof.Proven, At(snapshot, text.IndexOf("ref/", StringComparison.Ordinal)).Copy);
        Assert.StartsWith("ref{x}/T", At(snapshot, text.IndexOf("ref/", StringComparison.Ordinal)).CopyType);
        Assert.Equal(ConstraintProof.Proven, At(snapshot, text.IndexOf("x: T", StringComparison.Ordinal) + 3).Copy);
        Assert.Equal(ConstraintProof.Refuted, At(snapshot, text.IndexOf("uniq/", StringComparison.Ordinal)).Copy);
        Assert.Equal(ConstraintProof.Proven, At(snapshot, text.IndexOf("i32", StringComparison.Ordinal)).Copy);
    }

    [Fact]
    public void CallsUseOneTokenAndPreserveOriginalStaticContract()
    {
        const string text = "/// Identity.\nfunc same<T>(x: T) -> T => x@move\nfunc main() -> i32 => same(42)\n";
        var snapshot = Project(text);
        var callStart = text.LastIndexOf("same", StringComparison.Ordinal);
        var name = At(snapshot, callStart);
        Assert.Equal("func same<T>(x: T) -> T", Assert.Single(name.Declarations).Header);
        Assert.Contains("i32", name.Use);
        Assert.Same(name, At(snapshot, callStart + 4));
        Assert.Equal(-1, Document(snapshot).Find(callStart + 5));
        Assert.Equal(-1, Document(snapshot).Find(callStart + 7));
    }

    [Fact]
    public void HiddenClosureContextsKeepLengthSubstitutionsInAgreement()
    {
        const string text = "func identity<length N>(value: [N of i32]) -> [N of i32]\n    let action = func [] (inner: [N of i32]) -> [N of i32] => inner\n    return action(value)\nfunc inspect<T>(value: T) => ()\nfunc main()\n    _ = identity([1, 2])\n    _ = identity([3])\n    inspect(7)\n";

        HoverInfo ProjectContext(int index)
        {
            var compilation = Create(text);
            Assert.True(compilation.Bind().IsComplete);
            var nodes = KotoTree.Walk(compilation.Kotonoha.RootKoto).ToArray();
            var closure = Assert.Single(nodes.OfType<FunctionKoto>(), static x => x.IsAnonymous).ClosureOf()!.EnvironmentType!;
            var calls = nodes.OfType<InvocationKoto>().Where(static x => x.CallOf()?.Target.Name == "identity").Select(static x => x.CallOf()!).ToArray();
            var closed = compilation.Types.ReadableInstance(closure, compilation.Types.SubstOf(calls[index])!)!;
            Assert.Empty(closed.Components); // The varying length is only in the hidden instantiation context.
            var inspect = Assert.Single(nodes.OfType<InvocationKoto>(), static x => x.CallOf()?.Target.Name == "inspect");
            var selected = inspect.CallOf()!;
            selected.Set(compilation.Binding, selected.Target, selected.ReturnType, null, [0], [closed]);
            return At(HoverBuilder.Create(compilation), text.LastIndexOf("inspect(", StringComparison.Ordinal));
        }

        var first = ProjectContext(0);
        var same = ProjectContext(0);
        var different = ProjectContext(1);
        Assert.Equal(first.Use, different.Use);
        Assert.True(new HoverAgreement().Equal(new(default, first), new(default, same)));
        Assert.False(new HoverAgreement().Equal(new(default, first), new(default, different)));
    }

    [Fact]
    public void OwnProjectDocumentsAreIndexedBeforeBeingOpenedAndSplitCommentsAreStable()
    {
        var compilation = Create("/// First.\nstruct Split\n");
        compilation.Kotonoha.AddSource(new("other.kimi", "/// Second.\nstruct Split\n"));
        Assert.True(compilation.Bind().IsComplete);
        var snapshot = HoverBuilder.Create(compilation);
        Assert.Equal(2, snapshot.Documents.Count);
        var declaration = Assert.Single(At(snapshot, "/// First.\nstruct ".Length).Declarations);
        Assert.Equal(2, declaration.Origins.Length);
        Assert.Equal(2, declaration.Documentation.Length);
        Assert.Equal("First.", Extract(declaration.Documentation[0]));
        Assert.Equal("Second.", Extract(declaration.Documentation[1]));
    }

    [Fact]
    public void DetachedSnapshotsDoNotKeepCompilationsAlive()
    {
        var (snapshot, weak) = Detached();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(weak.TryGetTarget(out _));
        Assert.NotEmpty(Document(snapshot).Entries.ToArray());
        GC.KeepAlive(snapshot);
    }

    [Fact]
    public void AssociatedUsesKeepContractDocumentationAndSpecificationsHaveTheirOwnDescription()
    {
        const string text = "contract Source\n    /// The abstract item.\n    associate Item\nstruct Concrete\n    Self is Source\n    /// The concrete item.\n    associate Source.Item is i32\nfunc use(x: Concrete.Item) => ()\n";
        var snapshot = Project(text);
        var use = At(snapshot, text.LastIndexOf("Item", StringComparison.Ordinal));
        Assert.Equal("associate Item", Assert.Single(use.Declarations).Header);
        Assert.Equal("The abstract item.", Extract(Assert.Single(use.Declarations[0].Documentation)));
        Assert.Equal("i32", use.CopyType);
        Assert.Equal(ConstraintProof.Proven, use.Copy);
        var specification = At(snapshot, text.IndexOf("Source.Item", StringComparison.Ordinal) + "Source.".Length);
        Assert.Equal("associate Source.Item is i32", Assert.Single(specification.Declarations).Header);
        Assert.Equal("The concrete item.", Extract(Assert.Single(specification.Declarations[0].Documentation)));
    }

    // SPEC 9.1 (PLAN G701): a written `Self` in a Contract selects the Contract's Self Type parameter and is described as that Contract,
    // in a receiver and in a parameter.
    [Fact]
    public void SelfInAContractIsDescribedAsItsContract()
    {
        const string text = "contract C\n    func get(self: ref/Self, other: Self) -> i32\nstruct S\n    Self is C\n    public func get(self: ref/Self, other: S) -> i32 => 0\n";
        var snapshot = Project(text);
        var contract = Assert.Single(At(snapshot, text.IndexOf("C\n", StringComparison.Ordinal)).Declarations);
        Assert.Equal("contract C", contract.Header);
        Assert.Same(contract, Assert.Single(At(snapshot, text.IndexOf("ref/Self", StringComparison.Ordinal) + 4).Declarations));
        Assert.Same(contract, Assert.Single(At(snapshot, text.IndexOf("other: Self", StringComparison.Ordinal) + 7).Declarations));
    }

    // SPEC 6.1.5, 9.5 (R7-N1 f): a written `Self` in a struct or an enum selects the declaration's Self symbol and is described as that
    // declaration with its own Type, generic or not, in a receiver and in a parameter.
    [Fact]
    public void SelfInAStructOrAnEnumIsDescribedAsItsDeclaration()
    {
        const string text = "struct Box<T>\n    public init() => ()\n    func f(self: ref/Self, x: Self) => ()\nenum E<T>\n    A(T)\n    B\n    public func g(self: ref/Self, x: Self) => ()\nstruct S\n    public init() => ()\n    func h(x: Self) => ()\n";
        var snapshot = Project(text);
        (string Header, string Type, string[] Uses)[] declarations =
            [("struct Box<T>", "Box<T>", ["ref/Self", "x: Self"]), ("enum E<T>", "E<T>", ["ref/Self", "x: Self"]), ("struct S", "S", ["x: Self"])];
        foreach (var (header, type, uses) in declarations)
        {
            var start = text.IndexOf(header, StringComparison.Ordinal);
            var declaration = Assert.Single(At(snapshot, start + header.IndexOf(' ') + 1).Declarations);
            Assert.Equal(header, declaration.Header);
            foreach (var use in uses)
            {
                var self = At(snapshot, text.IndexOf(use, start, StringComparison.Ordinal) + use.IndexOf("Self", StringComparison.Ordinal));
                Assert.Same(declaration, Assert.Single(self.Declarations));
                Assert.Equal(type, self.CopyType);
                Assert.Equal(ConstraintProof.Refuted, self.Copy);
            }
        }
    }

    [Fact]
    public void SyntaxErrorDefersAllFragmentsWithoutErasingTheEstablishedDeclaration()
    {
        const string text = "/// First.\nstruct Split\n";
        var compilation = Create(text);
        compilation.Kotonoha.AddSource(new("other.kimi", "/// Second.\nstruct Split\nfunc broken(\n"));
        compilation.Bind();
        var snapshot = HoverBuilder.Create(compilation);
        var declaration = Assert.Single(At(snapshot, text.IndexOf("Split", StringComparison.Ordinal)).Declarations);
        Assert.Equal("Documentation deferred: syntax errors", declaration.DocumentationNotice);
        Assert.Equal("First.", Extract(Assert.Single(declaration.Documentation)));
    }

    [Fact]
    public void TypeParameterItemsKeepTheParentsClassificationInputs()
    {
        const string text = "/// * T: Item type.\n/// * value: Input.\nfunc same<T>(value: T) -> T => value@move\n";
        var snapshot = Project(text);
        var parent = Assert.Single(At(snapshot, text.IndexOf("same", StringComparison.Ordinal)).Declarations);
        var parameter = Assert.Single(At(snapshot, text.IndexOf("<T>", StringComparison.Ordinal) + 1).Declarations);
        Assert.Equal("T", parameter.Parameter);
        Assert.Same(parent.Documentation, parameter.Documentation);
        Assert.Equal(new[] { "T", "value" }, Assert.Single(parameter.Documentation).Parameters.Select(static p => p.Name));
    }

    [Fact]
    [Trait("Purpose", "Allocation")]
    public void IndexedLookupAllocatesNothingAndHonorsHalfOpenRanges()
    {
        var entries = new HoverEntry[10000];
        var info = new HoverInfo([]);
        for (var i = 0; i < entries.Length; i++)
        {
            entries[i] = new(new(i * 3, 2), info);
        }

        var document = new HoverDocument(new("main.kimi", string.Empty), entries);
        var sum = 0;
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            sum = 0;
            for (var i = 0; i < entries.Length; i++)
            {
                sum += document.Find(i * 3);
                sum += document.Find((i * 3) + 1);
                sum += document.Find((i * 3) + 2);
            }
        }));
        Assert.Equal(99980000, sum);
        Assert.Equal(-1, document.Find(-1));
        Assert.Equal(-1, document.Find(30000));
    }

    [Theory]
    [InlineData("/// The type.\nstruct Empty\nfunc make() -> Empty => Empty.init()\n")]
    [InlineData("open struct Base\n    protected init() => ()\n/// The type.\nstruct Empty: Base\nfunc make() -> Empty => Empty.init()\n")]
    public void GeneratedConstructorDoesNotInventADeclarationLocationOrComment(string text)
    {
        var snapshot = Project(text);
        var call = At(snapshot, text.IndexOf("init()", StringComparison.Ordinal) is var at && text.StartsWith("open", StringComparison.Ordinal) ? text.LastIndexOf("init", StringComparison.Ordinal) : at);
        var declaration = Assert.Single(call.Declarations);
        Assert.Contains("init(", declaration.Header);
        Assert.Empty(declaration.Origins);
        Assert.Empty(declaration.Documentation);
        if (text.Contains(": Base", StringComparison.Ordinal))
        {
            // The synthesized base call is located at the base clause, yet the clause still shows its Type.
            Assert.Contains("struct Base", Assert.Single(At(snapshot, text.IndexOf(": Base", StringComparison.Ordinal) + 2).Declarations).Header);
        }
    }

    // SPEC 22.1: hover presents the public repeating constructor, never its internal implementation.
    [Fact]
    public void RepeatingConstructionHoverPresentsThePublicConstructor()
    {
        const string text = "func make() -> Array<i64> => Array<i64>.init(repeating: 7, count: 3)\n";
        var declaration = Assert.Single(At(Project(text), text.IndexOf("init", StringComparison.Ordinal)).Declarations);
        Assert.Contains("init(! repeating: T, count: isize)", declaration.Header, StringComparison.Ordinal);
        Assert.DoesNotContain("initRepeating", declaration.Header + string.Concat(declaration.Documentation.Select(static x => x.ToString())), StringComparison.Ordinal);
    }

    // IMPL 21.3.4: a library declaration's header shows its implementation Attributes as written, through the ordinary syntax writers.
    [Fact]
    public void ALibraryDeclarationsHeaderShowsItsImplementationAttributes()
    {
        const string text = "var xs = Array<i32>.init(capacity: 4)\nxs.append(1)\n";
        var declaration = Assert.Single(At(Project(text), text.IndexOf("append", StringComparison.Ordinal)).Declarations);
        Assert.Equal("#Lang(\"ArrayAppend\") #CallerLocation\npublic func append(self: uniq/Self, value: T)", declaration.Header);
    }

    [Fact]
    public void InvalidConstraintsNeverPublishCopyYes()
    {
        const string text = "func broken<T>(x: T)\n    T is Copy\n    T is not Copy\n    return\n";
        var compilation = Create(text);
        Assert.False(compilation.Bind().IsComplete);
        var snapshot = HoverBuilder.Create(compilation);
        Assert.Equal(ConstraintProof.Error, At(snapshot, text.IndexOf("x: T", StringComparison.Ordinal) + 3).Copy);
    }

    [Fact]
    public void RequirementEffectsRetainEveryDeclaringContractAndPremise()
    {
        const string text = "contract Reader\n    func read(self: ref/Self) -> i32\ncontract Left: Reader\n    effect Reader.read confined\ncontract Right: Reader\n    effect Reader.read confined\nfunc readBoth<T>(x: ref/T) -> i32\n    T is Left\n    T is Right\n    return x.read()\n";
        var snapshot = Project(text);
        var info = At(snapshot, text.LastIndexOf("read()", StringComparison.Ordinal));
        Assert.Contains("Requirement: Reader.read", info.Effects);
        Assert.Contains("Available bound: confined", info.Effects);
        Assert.Contains("Declared by: Left", info.Effects);
        Assert.Contains("Declared by: Right", info.Effects);
        Assert.Contains("Premise: T is Left effect confined", info.Effects);
        Assert.Contains("Premise: T is Right effect confined", info.Effects);
    }

    // SPEC 8.11.1, 8.4.3, 8.9.2 (R7-M164): `S is Q<i32>` guarantees exactly the bounds of Q<i32> and its ancestors; Q's
    // `(P<T>).value confined` under T := i32 bounds the call's Requirement Identity (P.value, P<i32>), read through the bound reference
    // from Q's own table, and P<i32> declares none, so one declaring Contract and one premise.
    [Fact]
    public void ABoundReferenceReadsItsDeclarationsEffectBounds()
    {
        const string text = "contract P<T>\n    func value(self: ref/Self, x: T) -> T\ncontract Q<T>: P<T>\n    effect (P<T>).value confined\nfunc f<S>(s: ref/S) -> i32\n    S is Q<i32>\n    return s.value(1)\n";
        var info = At(Project(text), text.LastIndexOf("value(1)", StringComparison.Ordinal));
        string[] expected = ["Call: s.value(1)", "Requirement: P.value", "Available bound: confined", "Declared by: Q", "Premise: S is Q<i32> effect confined (in f)"];
        Assert.Equal(expected, info.Effects!.Split('\n').Select(static x => x.Trim()));
    }

    // R7-C2c2 c2-3b (SPEC 8.2.3, 8.3.3): two parameters of one identity class each state the Contract; the evidence of a requirement
    // call names the premise on the conforming Type as written, whatever the order of the premises. The call's conforming Type is T
    // for a receiver of either parameter (U is read through `U is T`).
    [Theory]
    [InlineData("T", "    T is Reader\n    U is Reader\n    U is T\n")]
    [InlineData("T", "    U is Reader\n    T is Reader\n    U is T\n")]
    [InlineData("U", "    T is Reader\n    U is Reader\n    U is T\n")]
    [InlineData("U", "    U is Reader\n    T is Reader\n    U is T\n")]
    public void ARequirementsEvidenceNamesTheWrittenPremiseInEitherOrder(string receiver, string premises)
    {
        var text = $"contract Reader\n    func read(self: ref/Self) -> i32\n        effect confined\nfunc readOne<T, U>(x: ref/{receiver}) -> i32\n{premises}    return x.read()\n";
        var info = At(Project(text), text.LastIndexOf("read()", StringComparison.Ordinal));
        Assert.Contains("Available bound: confined", info.Effects);
        string[] expected = ["Premise: T is Reader effect confined (in readOne)"];
        Assert.Equal(expected, info.Effects!.Split('\n').Select(static x => x.Trim()).Where(static x => x.StartsWith("Premise:", StringComparison.Ordinal)));
    }

    // SPEC 8.11.3, 8.7.4, 4.6.1: under `T is PrimitiveInteger` the bound of a format call is the item Position declares, and its evidence
    // is the PrimitiveInteger premise that supplies Position; `T is Utf8Format` proves no Contract that bounds format, so no evidence.
    [Theory]
    [InlineData("PrimitiveInteger", true)]
    [InlineData("Utf8Format", false)]
    public void ASuppliedContractsBoundNamesItsPremise(string premise, bool confined)
    {
        var text = $"func show<T>(x: ref/T, writer: uniq/Utf8Writer) -> Result<(), BufferFull>\n    T is {premise}\n    return x.format(writer)\n";
        var info = At(Project(text), text.LastIndexOf("format(writer)", StringComparison.Ordinal));
        Assert.Contains("Requirement: Kimi.Utf8Format.format", info.Effects);
        Assert.Contains(confined ? "Available bound: confined" : "Available bound: none", info.Effects);
        string[] evidence = confined ? ["Declared by: Kimi.Position", "Premise: T is Kimi.PrimitiveInteger effect confined (in show)"] : [];
        Assert.Equal(evidence, info.Effects!.Split('\n').Select(static x => x.Trim()).Where(static x => x.StartsWith("Declared by:", StringComparison.Ordinal) || x.StartsWith("Premise:", StringComparison.Ordinal)));
    }

    [Fact]
    public void PropertyOperationsAndImplicitResultsAreExplicit()
    {
        const string text = "struct Cell\n    public var count: i32 = 0\nfunc value() => 42\n";
        var snapshot = Project(text);
        var property = Assert.Single(At(snapshot, text.IndexOf("count", StringComparison.Ordinal)).Declarations);
        Assert.Equal("Type: i32\nget: public; standard place access\nset: public; standard place access", property.Details?.Replace("\r\n", "\n", StringComparison.Ordinal));
        var function = Assert.Single(At(snapshot, text.IndexOf("value", StringComparison.Ordinal)).Declarations);
        Assert.Equal("Implicit result: ()", function.Details);
    }

    // SPEC 11.3, 11.3.1, 11.9: an accessor writes no result, so the header shows none; the details state what each takes and gives, for a requirement,
    // its implementation and a use of it alike.
    [Fact]
    public void CustomAccessorsStateTheirReceiverInputAndResult()
    {
        const string text = "struct Resource\n    public init() => ()\ncontract Replaceable\n    property item: ref/Resource\n        get()\n        set(value: Resource)\n" +
            "struct Shelf\n    Self is Replaceable\n    var held: Resource\n    public init(held: Resource) => self.held = held@move\n" +
            "    public computed item: ref/Resource\n        get() => self.held@ref\n        set(value: Resource) => self.held = value@move\nfunc put(shelf: uniq/Shelf) => shelf.item = Resource.init()\n";
        var snapshot = Project(text);
        var requirement = Property(text.IndexOf("item:", StringComparison.Ordinal));
        var implementation = Property(text.LastIndexOf("item:", StringComparison.Ordinal));
        Assert.Equal(("property item: ref/Resource\n    get()\n    set(value: Resource)", Details("default access", "Self")), requirement);
        Assert.Equal(("public computed item: ref/Resource\n    get()\n    set(value: Resource)", Details("public", "Shelf")), implementation);
        Assert.Equal(implementation, Property(text.IndexOf("item =", StringComparison.Ordinal)));

        static string Details(string access, string self)
            => $"Type: ref{{self}}/Resource\nget: {access}; receiver: ref{{self}}/{self}; result: ref{{self}}/Resource\nset: {access}; receiver: uniq{{self}}/{self}; input: Resource; result: ()";

        (string Header, string? Details) Property(int offset)
        {
            var declaration = Assert.Single(At(snapshot, offset).Declarations);
            return (declaration.Header.Replace("\r\n", "\n", StringComparison.Ordinal), declaration.Details?.Replace("\r\n", "\n", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("func copied<T>(x: T) -> T\n    T is Copy\n    return x\n", "T", "func copied<T>(x: T) -> T\n    T is Copy")]
    [InlineData("func copied<T is Copy and Owned>(x: T) -> T => x\n", "T is Copy and Owned", "func copied<T is Copy and Owned>(x: T) -> T")]
    [InlineData("struct copied<T is Copy>\n    public init() => ()\n", "T is Copy", "struct copied<T is Copy>")]
    public void ParameterSupplementRetainsItsDeclarationConstraints(string text, string slot, string declaration)
    {
        var snapshot = Project(text);
        var parameter = Assert.Single(At(snapshot, text.IndexOf("<T", StringComparison.Ordinal) + 1).Declarations);
        Assert.Equal(slot, parameter.Header);
        Assert.Contains("T is Copy", parameter.Details);
        Assert.Equal(declaration, Assert.Single(At(snapshot, text.IndexOf("copied", StringComparison.Ordinal)).Declarations).Header.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    // SPEC 8.2.3 (PLAN G202): a projection's receiver names the pair target's own Type whatever `s` admits, so it hovers as the target.
    [Theory]
    [InlineData("    s is owner\n")]
    [InlineData("")]
    public void APairTargetReceiverHoversAsItsTarget(string restriction)
    {
        var text = "contract Has\n    associate Out\nstruct EQ<s/T>\n" + restriction + "    T is Has\n    let v: T.(Has).Out\n";
        var info = At(Project(text), text.LastIndexOf("T.(", StringComparison.Ordinal));
        Assert.Equal(
            $"EQ\n\ns/T\n\nConstraints in declaration:\n{restriction.TrimStart()}T is Has\n\nType: T\nSemantics: Undetermined for T. See the declared constraints.\n\nCopy: Unknown (T)\n\n(main.kimi)",
            HoverRenderer.Render(info, false, HoverPlacement.Canonical).Body);
    }

    // SPEC 6.3.6, 23.4.11: the base call that a constructor omits is written by no token, so the constructor's Name shows the constructor, and its first parameter
    // itself (fail-before: nothing at the one or the other, since the omitted call's entry covered the signature).
    [Fact]
    public void AConstructorThatOmitsItsBaseCallShowsItself()
    {
        const string text = "open struct Root\n    public init() => ()\nstruct Twig : Root\n    public init(size: i32) => ()\nstruct Leaf : Root\n    public init() => ()\n";
        var hover = Project(text);
        var declaration = Assert.Single(At(hover, text.LastIndexOf("init", StringComparison.Ordinal)).Declarations);
        Assert.Equal(("Leaf", "public init()"), (declaration.Owner, declaration.Header));
        Assert.Equal("size: i32", At(hover, text.IndexOf("size", StringComparison.Ordinal)).Variable!.Declaration.Header);
    }

    // SPEC 14.10.1, 13.6.5: the name of a condition's term is described as a `let` is, at the `as` that declares it and at its uses.
    [Theory]
    [InlineData("dog: ", "dog.age >", "dog: objref{pet}/Dog")]
    [InlineData("kept: ", "kept.age", "kept: obj/Dog")]
    [InlineData("n =>", "n + 1", "n: i32")]
    public void ANamedTermHoversAsALocal(string name, string use, string header)
    {
        const string text = "open struct Animal\n    public init() => ()\nstruct Dog : Animal\n    public var age: i32 = 1\n    public init() : base() => ()\nfunc find(id: i32) -> Option<i32> => if id > 0 => .Some(id) else => .None\n" +
            "func f(pet: objref/Animal, own: obj/Animal) -> i32\n    if pet as dog: objref/Dog and dog.age > 0 => return dog.age\n    if own@move as kept: obj/Dog => return kept.age\n    while find(1) as n => return n + 1\n    return 0\n";
        var snapshot = Project(text);
        var declared = At(snapshot, text.IndexOf(name, StringComparison.Ordinal)).Variable!;
        Assert.Equal(header, declared.Declaration.Header);
        Assert.Equal(declared, At(snapshot, text.IndexOf(use, StringComparison.Ordinal)).Variable);
    }

    [Fact]
    public void TypeDisplayPreservesGroupingAndBoundsDepthAndRepeatedExpansion()
    {
        var c = CompilationTestHelper.BindSuccess("()");
        var types = c.Types;
        var integer = BoundType.I32;
        var tuple = types.Tuple([integer]);
        Assert.Equal("(i32,)", c.Binding.HoverTypeName(tuple));
        var function = types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [BoundType.Unit, integer]);
        var reference = types.Reference(SemanticsKind.Ref, function);
        Assert.Equal("ref/(() -> i32)", c.Binding.HoverTypeName(reference));
        var deep = integer;
        for (var i = 0; i < 128; i++)
        {
            deep = types.Tuple([deep]);
        }

        Assert.Throws<HoverLimitException>(() => c.Binding.HoverTypeName(deep));
        var repeated = integer;
        for (var i = 0; i < 24; i++)
        {
            repeated = types.Tuple([repeated, repeated]);
        }

        Assert.Throws<HoverLimitException>(() => c.Binding.HoverTypeName(repeated));
    }

    // SPEC 2.3, 18.2.1: a named alias and each use of its Name, at a path's head and as a later component, show its header with its target and
    // its own documentation.
    [Fact]
    public void ANamedAliasShowsItsHeaderItsTargetAndItsDocumentation()
    {
        const string text = "group App\n    /// Where lines go.\n    public alias Output = Kimi.Console\n    func f() -> () => Output.writeLine(\"a\")\nfunc g() -> () => App.Output.writeLine(\"b\")\n" +
            "group Data\n    /// Two numbers.\n    public alias Pair = (i32, i32)\nfunc h(x: Data.Pair) -> i32 => x.0\n";
        var snapshot = Project(text);
        foreach (var use in new[] { "Output =", "Output.writeLine(\"a\")", "Output.writeLine(\"b\")" })
        {
            var declaration = Assert.Single(At(snapshot, text.IndexOf(use, StringComparison.Ordinal)).Declarations);
            Assert.Equal(("Alias", "App", "public alias Output = Kimi.Console"), (declaration.Kind, declaration.Owner, declaration.Header));
            Assert.Equal("Where lines go.", Extract(Assert.Single(declaration.Documentation)));
        }

        var type = Assert.Single(At(snapshot, text.IndexOf("Pair)", StringComparison.Ordinal)).Declarations);
        Assert.Equal(("Alias", "Data", "public alias Pair = (i32, i32)", "Two numbers."), (type.Kind, type.Owner, type.Header, Extract(Assert.Single(type.Documentation))));
    }

    // SPEC 18.2.1 (the plan Named Alias, 4.4): below its header an alias of a Type shows that Type as every Type's Hover does, completed: at the declaration as its target stands there, at a use
    // with the bindings of the use's path. A group or a Kotonoha is no Type, and its alias shows its header alone.
    [Fact]
    public void AnAliasOfATypeShowsTheTypeThatItsTargetCompletesTo()
    {
        const string text = "contract Source\n    associate Item\nstruct Numbers\n    Self is Source\n    associate Item is i32\nstruct Reader<S>\n    S is Source\n    public alias Items = Array<S.Item>\n" +
            "struct Outer<T> {origin a}\n    public alias Id = ref{a}/T\nstruct Cell<s/T>\n    public alias Held = s/T\nalias Number = i32\nalias Size = Number\nalias Fixed = ref{static}/Size\nalias Ask = (Size) -> bool\n" +
            "alias Output = Kimi.Console\nalias K = Kimi\nfunc f(a: Size, b: ref/Reader<Numbers>.Items, c: Fixed) -> Number => a\nfunc g(x: ref/i32) -> Outer<i32>{x}.Id => x\nfunc h() -> () => K.Console.writeLine(\"a\")\n" +
            "func i() -> () => Output.writeLine(\"b\")\ncontract Reads\n    associate Part\n    func get(self: ref/Self) -> Self.Part\nstruct Book\n    Self is Reads\n    public func get(self: ref/Self) -> i32 => 1\n" +
            "alias Read = Book.Part\nfunc j(x: Read) -> () => ()\n";
        const string owner = "Semantics: owner — Direct ownership of a value.";
        const string shared = "Semantics: ref — Shared, non-owning access to a value.";
        var snapshot = Project(text);
        foreach (var (at, header, type, semantics, copy) in new (string, string, string?, string?, ConstraintProof?)[]
        {
            ("Number = ", "alias Number = i32", "i32", owner, ConstraintProof.Proven),
            ("Number\nalias Fixed", "alias Number = i32", "i32", owner, ConstraintProof.Proven),
            ("Size = ", "alias Size = Number", "i32", owner, ConstraintProof.Proven),
            ("Size, b", "alias Size = Number", "i32", owner, ConstraintProof.Proven),
            ("Number => a", "alias Number = i32", "i32", owner, ConstraintProof.Proven),
            ("Items = ", "public alias Items = Array<S.Item>", "Kimi.Array<S.Item>", owner, ConstraintProof.Refuted),
            ("Items, c", "public alias Items = Array<S.Item>", "Kimi.Array<i32>", owner, ConstraintProof.Refuted),
            ("Fixed = ", "alias Fixed = ref{static}/Size", "ref{static}/i32", shared, ConstraintProof.Proven),
            ("Fixed) ->", "alias Fixed = ref{static}/Size", "ref{static}/i32", shared, ConstraintProof.Proven),
            ("Id = ", "public alias Id = ref{a}/T", "ref{a}/T", shared, ConstraintProof.Proven),
            ("Id => x", "public alias Id = ref{a}/T", "ref{x}/i32", shared, ConstraintProof.Proven),
            ("Ask = ", "alias Ask = (Size) -> bool", "(i32,) -> bool", owner, ConstraintProof.Refuted),
            ("Read = ", "alias Read = Book.Part", "i32", owner, ConstraintProof.Proven),
            ("Read) ->", "alias Read = Book.Part", "i32", owner, ConstraintProof.Proven),
            ("Held = ", "public alias Held = s/T", "s/T", "Semantics: s — Semantics parameter.", ConstraintProof.Unknown),
            ("Output = ", "alias Output = Kimi.Console", null, null, null),
            ("Output.w", "alias Output = Kimi.Console", null, null, null),
            ("K = ", "alias K = Kimi", null, null, null),
            ("K.C", "alias K = Kimi", null, null, null),
        })
        {
            var info = At(snapshot, text.IndexOf(at, StringComparison.Ordinal));
            Assert.Equal(("Alias", header), (Assert.Single(info.Declarations).Kind, info.Declarations[0].Header));
            Assert.Equal((type is null ? null : $"Type: {type}\n{semantics}", type, copy), (info.Use, info.CopyType, info.Copy));
        }
    }

    // A target that failed (a missing Name, a circle, a generic declaration without its arguments, a refused argument), an alias that is a second declaration of its Name, and a target whose associated
    // Type nothing determines have no Type to show: the header stands alone.
    [Theory]
    [InlineData("alias Bad = Missing\n")]
    [InlineData("alias Bad = Bad\n")]
    [InlineData("alias Bad = Array\n")]
    [InlineData("alias Bad = Array<Missing>\n")]
    [InlineData("struct Bad\nalias Bad = i32\n")]
    [InlineData("struct Only<T>\n    T is Copy\nalias Bad = (Only<Array<i32>>, i32)\n")]
    [InlineData("contract Source\n    associate Item\nstruct Numbers\n    Self is Source\n    associate Item is Bad\nalias Bad = Numbers.Item\n")]
    [InlineData("contract Source\n    associate Item\n    func get(self: ref/Self) -> Self.Item\nstruct Numbers\n    Self is Source\nalias Bad = Numbers.Item\n")]
    public void AnAliasWithoutACompletedTargetShowsItsHeaderAlone(string text)
    {
        var compilation = Create(text);
        Assert.False(compilation.Bind().IsComplete);
        var info = At(HoverBuilder.Create(compilation), text.IndexOf("Bad =", StringComparison.Ordinal));
        Assert.Equal(("Alias", text[text.IndexOf("alias", StringComparison.Ordinal)..].TrimEnd()), (Assert.Single(info.Declarations).Kind, info.Declarations[0].Header));
        Assert.Equal((null, null, null), (info.Use, info.CopyType, info.Copy));
    }

    private static string Extract(HoverDocumentation documentation)
        => documentation.Text();

    private static HoverDocument Document(HoverSnapshot snapshot) => snapshot.Documents[SourceIdentity.FromPath("main.kimi")];

    private static HoverInfo At(HoverSnapshot snapshot, int offset)
    {
        var document = Document(snapshot);
        var index = document.Find(offset);
        Assert.True(index >= 0, $"Missing target at {offset}: {document.Source.SourceText.Substring(offset, Math.Min(20, document.Source.SourceText.Length - offset))}");
        return document.Entries[index].Info;
    }

    private static Compilation Create(string text)
    {
        var compilation = Compilation.CreateForTest();
        Assert.True(compilation.Prepare(TargetProfile.Windows.Target));
        compilation.CollectHover = true;
        compilation.CollectDocumentation = true;
        compilation.Kotonoha.AddSource(new("main.kimi", text));
        Assert.Empty(TestDiagnostics.Of(compilation));
        return compilation;
    }

    private static HoverSnapshot Project(string text)
    {
        var compilation = Create(text);
        Assert.True(compilation.Bind().IsComplete, string.Join('\n', compilation.Binding.Issues));
        return HoverBuilder.Create(compilation);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (HoverSnapshot Snapshot, WeakReference<Compilation> Compilation) Detached()
    {
        var compilation = Create("/// A value.\nstruct Value\nfunc use(value: ref/Value) => ()\n");
        Assert.True(compilation.Bind().IsComplete);
        return (HoverBuilder.Create(compilation), new(compilation));
    }
}
