// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public partial class AssociatedOriginBindingTest
{
    // A projection base S has one slot `s`; `Item` is `ref{s}/i32`. In the rows `#` spells the projection (`.` or `.(Src).`) and
    // `$` the qualifier of SO's projection (`.` or `.(Outer).`).
    private const string Source = "contract Src\n    associate Item\n    func read(self: ref/Self) -> Self.Item\n";
    private const string Base = Source + "struct S {origin s}\n    Self is Src\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func read(self: ref/Self) -> ref{s}/i32 => self.v\n";
    private const string Pair = Base + "struct C {origin s}\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\n";
    private const string Generic = Source + "struct G<T> {origin s}\n    Self is Src\n    public let v: ref{s}/T\n    public init(v: ref{s}/T) => self.v = v\n    public func read(self: ref/Self) -> ref{s}/T => self.v\n";
    private const string Nested = Base + "contract Outer\n    associate X\n    func x(self: ref/Self) -> Self.X\nstruct SO {origin s}\n    Self is Outer\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func x(self: ref/Self) -> S{s} => S.init(self.v)\n";
    private const string Specified = Source + "struct S {origin s}\n    Self is Src\n    associate Item is ref{s}/i32\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func read(self: ref/Self) -> ref{s}/i32 => self.v\n";
    private const string Unused = Source + "struct S {origin s}\n    Self is Src\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func read(self: ref/Self) -> i32 => 1\n";
    private const string Own = Source + "struct S {origin s}\n    Self is Src\n    public let v: ref{s}/i32\n";
    private const string OwnRest = "    public init(v: ref{s}/i32)\n        self.v = v\n        self.w = v\n    public func read(self: ref/Self) -> ref{s}/i32 => self.v\n";
    private const string OwnPick = Own + "    public init(v: ref{s}/i32) => self.v = v\n    public func read(self: ref/Self) -> ref{s}/i32 => self.v\n" +
        "    public func pick(self: ref/Self, x: S#Item) -> ref{s}/i32 => self.v\n";

    private const string Lens = "contract Lens\n    associate View{origin a}\n    associate Plain\nstruct W {origin w}\n    Self is Lens\n    associate View{origin a} is ref{a}/i32\n" +
        "    associate Plain is i32\n    public let c: ref{w}/i32\n";

    public static TheoryData<string, bool> ValidBases => Spellings(
        Base + "func f(a: ref/i32) -> ref{a}/i32\n    let w: S#Item = a\n    return w\n",
        Pair + "func f(a: ref/i32) -> ref{a}/i32\n    let w: (S#Item, C{a}) = (a, C.init(a))\n    return w.1.r\n",
        Base + "func g(x: S#Item) -> S#Item => x\nfunc f(a: ref/i32) -> ref{a}/i32 => g(a)\n",
        Base + "func g(x: ref/i32) -> S#Item => x\nfunc f(a: ref/i32) -> ref{a}/i32 => g(a)\n",
        Base + "func f(a: ref/i32) -> i32\n    let h = func [] (x: S#Item) -> i32 => 0\n    return h(a)\n",
        Generic + "func f(a: ref/i32) -> ref{a}/i32\n    let w: G<i32>#Item = a\n    return w\n",
        Nested + "func f(a: ref/i32) -> ref{a}/i32\n    let w: SO$X#Item = a\n    return w\n",
        Specified + "func f(a: ref/i32) -> ref{a}/i32\n    let w: S#Item = a\n    return w\n",
        OwnPick + "func f(a: ref/i32) -> i32\n    let l = 5\n    let s = S.init(a)\n    let r = s.pick(l@ref)\n    return 0\n",
        Own + "    public let w: Self#Item\n" + OwnRest + "func f(a: ref/i32) -> ref{a}/i32\n    let s = S.init(a)\n    return s.w\n");

    public static TheoryData<string, bool, string, string> RejectedBases => Spellings(
        (Base + "struct K {origin k}\n    public let w: S#Item\n    public init(v: ref{k}/i32) => self.w = v\n", nameof(Kimi.DiagnosticCode.MissingOriginBinding_Kd), "S"),
        (Base + "enum E {origin k}\n    Has(S#Item)\n    Empty\n", nameof(Kimi.DiagnosticCode.MissingOriginBinding_Kd), "S"),
        (Own + "    public let w: S#Item\n" + OwnRest, nameof(Kimi.DiagnosticCode.MissingOriginBinding_Kd), "S"),
        (Unused + "struct K {origin k}\n    public let w: S#Item\n    public init() => self.w = 1\n", nameof(Kimi.DiagnosticCode.MissingOriginBinding_Kd), "S"),
        (Base + "func f(a: ref/i32) -> i32\n    var w: S#Item\n    w = a\n    return 0\n", nameof(Kimi.DiagnosticCode.MissingOriginBinding_Kd), "S"),
        (Base + "func f(a: ref/i32) -> ref{a}/i32\n    let l = 5\n    let w: S#Item = l@ref\n    return w\n", nameof(Kimi.DiagnosticCode.UnsatisfiedOriginRelation_Kd), "w"), // A5's record at the value (R7-O1 H).
        (Base + "func g(x: S#Item, y: ref/i32) -> ref{y}/i32 => x\n", nameof(Kimi.DiagnosticCode.UnprovenOriginRelation_Kd), "x"));

    [Theory]
    [InlineData("contract C\n    associate Item{origin a} is i32\nstruct S\n    Self is C")]
    [InlineData("contract C\n    associate Item{origin a}\nstruct S\n    Self is C\n    associate C.Item{_} is i32")]
    public void ConstantFamilyNormalizesAtApplication(string declarations)
    {
        var c = MinimalEmissionTest.Analyze(declarations + "\nfunc f(x: ref{origin source}/i32) -> S.(C).Item{source} => 42");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var function = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "f");
        Assert.Same(BoundType.I32, function.ReturnType!.TypeOf());
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("S.Item")]
    [InlineData("S.Item{source, source}")]
    [InlineData("S.Item{missing}")]
    [InlineData("S.Item(_)")]
    [InlineData("S{source}")]
    [InlineData("S.C.Item{source}")]
    public void InvalidApplicationsDoNotBind(string result)
    {
        var c = MinimalEmissionTest.Analyze("contract C\n    associate Item{origin a} is i32\nstruct S\n    Self is C\nfunc f(x: ref{origin source}/i32) -> " + result + " => 42");
        Assert.False(c.Binding.Result.IsComplete);
        using var writer = new StringWriter();
        Assert.False(c.Generate(writer));
        Assert.Empty(writer.ToString());
    }

    // SPEC F.5, 8.5.4, 15.3.1: Origin braces follow a bound qualifier's projection as they follow a plain one, so each use binds with
    // `W{x}` exactly as with `W`: the valid ones without records, an invalid one with the plain spelling's record (G459).
    [Theory]
    [InlineData("func f(y: ref{origin x}/i32) -> i32\n    let v: HEAD.View{x} = y\n    return 0\n", "")]
    [InlineData("func f(y: ref{origin x}/i32) -> i32\n    let v: HEAD.(Lens).View{x} = y\n    return 0\n", "")]
    [InlineData("func f(y: ref{origin x}/i32) -> HEAD.View{x} => y\n", "")]
    [InlineData("func f(y: ref{origin x}/i32, v: HEAD.View{x}) -> i32 => 0\n", "")]
    [InlineData("func f(y: ref{origin x}/i32) -> i32\n    let v: HEAD.View = y\n    return 0\n", "InvalidAssociatedType_Kd")]
    [InlineData("func f(y: ref{origin x}/i32) -> i32\n    let v: HEAD.View{x, x} = y\n    return 0\n", "InvalidOriginBinding_Kd")]
    [InlineData("func f(y: ref{origin x}/i32) -> i32\n    let v: HEAD.Plain{x} = 1\n    return 0\n", "InvalidOriginBinding_Kd")]
    [InlineData("func f(y: ref{origin x}/i32, z: ref{origin q}/i32) -> i32\n    let v: HEAD.View{x} = z\n    return 0\n", "UnprovenOriginRelation_Kd")]
    public void ABoundQualifierAppliesTheFamilyAsAPlainHeadDoes(string use, string codes)
    {
        foreach (var head in (string[])["W", "W{x}"])
        {
            var records = ContextualCaptureTest.PublishedRecords(Lens + use.Replace("HEAD", head, StringComparison.Ordinal) + "public func main() => ()\n");
            Assert.True(codes == string.Join(' ', records.Select(static x => x.Code)), $"{head}: {string.Join(' ', records.Select(static x => $"{x.Code}@{x.Span.Start}"))}");
        }
    }

    // SPEC 23.1.2, 8.5.4 (PLAN G747, G324): an associated Type application binds its target and every Origin argument; it reports its own
    // failure (no family, an arity mismatch) beside the arguments' records and otherwise rests on its first failed part (`U.L` of
    // `U.L.Item` is an ordinary path, 8.5.2; its twin names the projection).
    [Theory]
    [InlineData("func g(p: Q.Item{static})\n    ()\n", "UnresolvedBinding_Kd")]
    [InlineData("func g()\n    let p: Q.Item{static}? = .None\n    ()\n", "UnresolvedBinding_Kd")]
    [InlineData("func g<U>(p: U.L.Item{static})\n    U is L\n    ()\n", "UnresolvedBinding_Kd")]
    [InlineData("func g<U>(p: U.(L).Item{static})\n    U is L\n    ()\n", "")]
    [InlineData("func g(p: Q.Item{missing})\n    ()\n", "UnresolvedBinding_Kd MissingOriginBinding_Kd")]
    [InlineData("func g() -> S.Nope{missing} => 1\n", "UnresolvedBinding_Kd MissingOriginBinding_Kd")]
    [InlineData("func g() -> S.Item{missing, static} => 1\n", "InvalidOriginBinding_Kd MissingOriginBinding_Kd")]
    [InlineData("func g() -> S.Pair{m1, m2} => 1\n", "MissingOriginBinding_Kd MissingOriginBinding_Kd")]
    [InlineData("func g() -> S.Pair{static, static} => 1\n", "")]
    public void AnApplicationRestsOnItsFirstFailedPart(string use, string codes)
    {
        const string declarations = "contract C\n    associate Item{origin a} is i32\ncontract C2\n    associate Pair{origin a, origin b} is i32\ncontract L\n    associate Item{origin step}\nstruct S\n    Self is C\n    Self is C2\n";
        var records = ContextualCaptureTest.PublishedRecords(declarations + use + "public func main() => ()\n");
        Assert.True(codes == string.Join(' ', records.Select(static x => x.Code)), string.Join(' ', records.Select(static x => $"{x.Code}@{x.Span.Start}")));
    }

    // SPEC 23.1.2, 8.5.4: the list belongs to the name it is written for. A list that does not fit the name (a Type that is no family, a wrong
    // count) and a name that fails (it does not exist, a missing conformance) are one record there, and each Origin that fails is its own.
    [Theory]
    [InlineData("T{a}", "InvalidOriginBinding_Kd T{a}")]
    [InlineData("Cursor{a, a}", "InvalidOriginBinding_Kd Cursor{a, a}")]
    [InlineData("Option<i32>{a}", "InvalidOriginBinding_Kd Option<i32>{a}")]
    [InlineData("T.(Source).Item{a}", "InvalidOriginBinding_Kd T.(Source).Item{a}")]
    [InlineData("T.(L).View{a, a}", "InvalidOriginBinding_Kd T.(L).View{a, a}")]
    [InlineData("T.(L).View{bad.q}", "InvalidOriginBinding_Kd bad.q")]
    [InlineData("T.(L).View{bad.q, a}", "InvalidOriginBinding_Kd T.(L).View{bad.q, a} | InvalidOriginBinding_Kd bad.q")]
    [InlineData("i32{bad.q}", "InvalidOriginBinding_Kd i32{bad.q} | InvalidOriginBinding_Kd bad.q")]
    [InlineData("T.(L).Nope{a}", "UnresolvedBinding_Kd T.(L).Nope")]
    [InlineData("T.Nope{a}", "UnresolvedBinding_Kd T.Nope")]
    [InlineData("T.(L).Nope{bad.q}", "UnresolvedBinding_Kd T.(L).Nope | InvalidOriginBinding_Kd bad.q")]
    [InlineData("T.(Nosuch).View{bad.q}", "UnresolvedBinding_Kd T.(Nosuch) | InvalidOriginBinding_Kd bad.q")]
    [InlineData("U.(L).View{bad.q}", "UnprovenConstraint_Kd U.(L).View | InvalidOriginBinding_Kd bad.q")]
    [InlineData("Nosuch{bad.q}", "UnresolvedBinding_Kd Nosuch{bad.q} | InvalidOriginBinding_Kd bad.q")]
    [InlineData("ref{bad.q}/Nosuch", "InvalidOriginBinding_Kd bad.q | UnresolvedBinding_Kd Nosuch")]
    [InlineData("raw{a}/i32", "InvalidOriginBinding_Kd raw{a}/i32")]
    [InlineData("raw{a}/Nosuch", "InvalidOriginBinding_Kd raw{a}/Nosuch | UnresolvedBinding_Kd Nosuch")]
    [InlineData("T.(L).View", "InvalidAssociatedType_Kd T.(L).View")]
    [InlineData("Option<T.(L).View>", "InvalidAssociatedType_Kd T.(L).View")]
    [InlineData("T.(L).View{a}", "")]
    [InlineData("Option<T.(L).View{a}>", "")]
    public void ANameAndItsOriginsFailApart(string type, string records)
        => Assert.Equal(records, Unplaced(Families + $"func f<T, U>(x: ref{{origin a}}/i32, y: {type}) -> i32\n    T is L\n    T is Source\n    return 0\n"));

    // SPEC 5.7, 23.1.2: a raw layer in storage states `own` alone, whatever its operand's own failure.
    [Theory]
    [InlineData("raw{o}/Nosuch", "InvalidOriginBinding_Kd raw{o}/Nosuch | UnresolvedBinding_Kd Nosuch")]
    [InlineData("raw{own}/Nosuch", "UnresolvedBinding_Kd Nosuch")]
    public void ARawLayersOriginFailsApartFromItsOperand(string type, string records)
        => Assert.Equal(records, Unplaced($"struct H {{origin o}}\n    public let v: {type}\n    public let w: ref{{o}}/i32\n"));

    // SPEC 23.1.2 (PLAN G2183): an Origin that reads an input whose Type failed, the input's own included, is dependent on that Type, so
    // the records of the failed Types stand alone, whether the Type that the Origin is written for exists or not.
    [Theory]
    [InlineData("x: Cursor{x.at}", "CyclicBinding_Kd")]
    [InlineData("x: Nosuch{x.at}", "CyclicBinding_Kd UnresolvedBinding_Kd")]
    [InlineData("x: Nosuch{y.at}, y: Cursor{x.at}", "CyclicBinding_Kd CyclicBinding_Kd UnresolvedBinding_Kd")]
    [InlineData("x: Cursor{y.at}, y: Nosuch2", "UnresolvedBinding_Kd")]
    [InlineData("x: Nosuch{y.at}, y: Nosuch2", "UnresolvedBinding_Kd UnresolvedBinding_Kd")]
    [InlineData("y: Nosuch2, x: Nosuch{y.at}", "UnresolvedBinding_Kd UnresolvedBinding_Kd")]
    public void AnOriginOfAFailedTypeRestsOnItsRecord(string inputs, string codes)
        => Assert.Equal(codes, Codes(Families + $"func f({inputs}) -> i32 => 0\n"));

    [Theory]
    [InlineData("contract C\n    associate Item{origin a, origin a}")]
    [InlineData("contract C\n    associate Item{origin a}\nstruct S\n    Self is C\n    associate C.Item is i32")]
    [InlineData("contract C\n    associate Item\nstruct S\n    Self is C\n    associate C.Item{_} is i32")]
    [InlineData("contract C\n    associate Item{origin a}\n    func f(self: ref/Self) -> Self.Item{a}")]
    [InlineData("contract C\n    associate Item{origin a} is i32\nstruct S\n    Self is C\n    associate C.Item{_, _} is i32")]
    public void InvalidBindersAndSpecificationsDoNotBind(string source)
        => Assert.False(MinimalEmissionTest.Analyze(source).Binding.Result.IsComplete);

    // SPEC 2.3, F.8, 8.5.4: `_`, `static` and `b.c` are no Names, so a binder written with one as an Origin parameter is a syntax error, its
    // one record, also with an attached clause, a conformance (G686) or a use of the family; the named twin is valid (PLAN G614). The
    // clause's failed condition reaches a Contract's own premises, a refinement's and a function's `where` as a supplied Error premise,
    // judged before or after the clause's declaration: the judgment reads the clause, so its record rests on the syntax record (23.1.2).
    [Theory]
    [InlineData("contract L<E>\n    associate View{origin a, _} is ref{a}/E\nstruct S\n    Self is L<i32>\n", "ExpectedSyntax_Kd")]
    [InlineData("contract L<E>\n    associate View{origin a} is ref{a}/E\nstruct S\n    Self is L<i32>\n", "")]
    [InlineData("contract L<E>\n    associate View{origin a, _} is ref{a}/E\n        a outlives static\n        static outlives a\n", "ExpectedSyntax_Kd")]
    [InlineData("contract L<E>\n    associate View{origin a, static} is ref{a}/E\n        a outlives static\n        static outlives a\n", "ExpectedSyntax_Kd")]
    [InlineData("contract L<E>\n    associate View{origin a, b.c} is ref{a}/E\n        a outlives static\n        static outlives a\n", "ExpectedSyntax_Kd")]
    [InlineData("contract L<E>\n    associate View{origin a, origin b, _} is ref{a}/E\n        b outlives a\n", "ExpectedSyntax_Kd")]
    [InlineData("contract L<E>\n    associate View{origin a, _} is ref{a}/E\n        a outlives static\n        static outlives a\nfunc use<T>(v: T.(L<i32>).View{static, static}) -> i32\n    T is L<i32>\n    return 0\n", "ExpectedSyntax_Kd")]
    [InlineData("contract L<E>\n    associate View{origin a, origin b} is ref{a}/E\n        a outlives static\n        static outlives a\nfunc use<T>(v: T.(L<i32>).View{static, static}) -> i32\n    T is L<i32>\n    return 0\n", "")]
    [InlineData("contract L<E>\n    associate View{origin a, _} is ref{a}/E\nfunc use<T>(v: T) -> i32\n    T is L<i32>\n    return 0\n", "ExpectedSyntax_Kd")]
    [InlineData("func use<T>(v: T) -> i32\n    T is L<i32>\n    return 0\ncontract L<E>\n    associate View{origin a, _} is ref{a}/E\n", "ExpectedSyntax_Kd")]
    [InlineData("contract A\n    associate View{origin a, _} is ref{a}/i32\ncontract L : A\nstruct S\n    Self is L\n", "ExpectedSyntax_Kd")]
    [InlineData("contract L : A\ncontract A\n    associate View{origin a, _} is ref{a}/i32\nstruct S\n    Self is L\n", "ExpectedSyntax_Kd")]
    public void RejectedOriginParameterIsTheBindersOneRecord(string source, string codes)
    {
        var records = ContextualCaptureTest.PublishedRecords(source + "public func main() => ()\n");
        Assert.True(codes == string.Join(' ', records.Select(static x => x.Code)), string.Join(' ', records.Select(static x => $"{x.Code}@{x.Span.Start}")));
    }

    [Fact]
    public void EmitsConstantFamily()
    {
        const string source = "contract C\n    associate Item{origin a} is i32\nstruct S\n    Self is C\nfunc f(x: ref{origin source}/i32) -> S.(C).Item{source} => 42\nlet value = 1\nrequire f(value@ref) == 42 else => $abort(\"family\")\nConsole.writeLine(\"42\")";
        ScalarEmissionTest.EmitFixture("AssociatedOriginConstant", source, "42\n");
    }

    [Theory]
    [InlineData("Self.Item{a}")]
    [InlineData("Self.(C).Item{a}")]
    [InlineData("Item{a}")]
    public void MethodOriginsAreSeparateFromAssociatedBinders(string result)
    {
        var c = MinimalEmissionTest.Analyze("contract C\n    associate Item{origin a} is i32\n    func f(self: ref{origin a}/Self) -> " + result + "\nstruct S\n    Self is C\n    public func f(self: ref{origin b}/Self) -> i32 => 42");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var binder = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<OriginApplicationKoto>().Single().ArgumentNodes.Single().OriginOf();
        var parameters = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<TypeSemanticsKoto>().Where(static x => x.ToString().EndsWith("Item{a}", StringComparison.Ordinal)).Select(static x => x.OriginExpression!.OriginOf()).ToArray();
        Assert.NotNull(Assert.Single(parameters));
        Assert.NotSame(parameters[0], binder);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("a and b")]
    [InlineData("static")]
    public void GenericConstantFamilyAcceptsExistingOrigins(string argument)
    {
        var c = MinimalEmissionTest.Analyze("contract C\n    associate Item{origin step} is i32\nfunc f<T>(x: ref{origin a}/T, y: ref{origin b}/T) -> T.(C).Item{" + argument + "}\n    T is C\n    return 42");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void SerializedFamilyRetainsBindingAndWarmIdentity()
    {
        var c = MinimalEmissionTest.Analyze("contract C\n    associate Item{origin a} is i32\nstruct S\n    Self is C\nfunc f(x: ref{origin a}/i32) -> S.Item{a} => 42");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var restored = Compilation.CreateForTest();
        Assert.True(restored.Prepare(TargetProfile.Windows.Target));
        var tree = restored.Kotonoha;
        Tinyhand.TinyhandSerializer.DeserializeObject(Tinyhand.TinyhandSerializer.Serialize(c.Kotonoha), ref tree);
        Assert.NotNull(tree);
        tree.OnDeserialized(restored);
        Assert.True(restored.Bind().IsComplete, MinimalEmissionTest.Describe(restored));
        Assert.True(restored.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => restored.Bind()));
    }

    [Theory]
    [InlineData("contract C\n    associate Item{origin a}\n    func a(self: ref/Self)")]
    [InlineData("contract C<a>\n    associate Item{origin a}")]
    public void UnrelatedNamespacesDoNotHideOriginParameters(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void EnclosingOriginCannotBeHidden()
    {
        const string source = "struct Outer {origin a}\n    contract C\n        associate Item{origin a}";
        ParseTestHelper.ParseSuccess(source);
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code.ToString() == "DuplicateBinding_Kd");
    }

    [Fact]
    public void EmitsGenericRequirementReturningAppliedFamily()
    {
        const string source = "contract C\n    associate Item{origin a} is i32\n    func get(self: ref{origin a}/Self) -> Self.Item{a}\nstruct S\n    Self is C\n    public init() => ()\n    public func get(self: ref{origin b}/Self) -> i32 => 42\nfunc read<T>(x: ref{origin a}/T) -> T.(C).Item{a}\n    T is C\n    return x.get()\nlet value = S.init()\nrequire read(value@ref) == 42 else => $abort(\"generic family\")\nConsole.writeLine(\"generic family\")";
        ScalarEmissionTest.EmitFixture("AssociatedOriginGeneric", source, "generic family\n");
    }

    // SPEC 8.5: a universal family capability holds at every application, so a Copy of T.Item{b} is proven from it.
    [Fact]
    public void UniversalFamilyCapabilityHoldsAtEveryApplication()
    {
        const string source = "contract C\n    associate Item{origin step} is Copy\n    func get(self: ref{origin step}/Self) -> Self.Item{step}\n" +
            "func twice<T>(x: ref{origin b}/T) -> (T.(C).Item{b}, T.(C).Item{b})\n    T is C\n    let v = x.get()\n    return (v, v)";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n    a outlives b")]
    [InlineData("\n    T.Item{a} is i32")]
    public void UnknownFamilyDoesNotAssumeCovarianceOrUniversalIdentity(string condition)
    {
        var source = "contract C\n    associate Item{origin step}\nfunc f<T>(x: ref{origin a}/i32, y: ref{origin b}/i32, value: T.Item{a}) -> T.Item{b}\n    T is C" + condition + "\n    return value@move";
        ParseTestHelper.ParseSuccess(source);
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified); // R7-O1 H: the analysis rejects it (A5's record; Binding judges no body relation, F-H1-5).
    }

    // SPEC 15.4.2, 8.5.1, 8.5.2: a projection base is a written Type occurrence, so the projection's position completes the base's
    // omitted slot before the projection is normalized: a local infers it, an input makes it universal, a result takes the defaults and
    // an anonymous function's input is a body variable. Both spellings are accepted, with no located limit.
    [Theory]
    [MemberData(nameof(ValidBases))]
    public void AProjectionBaseIsCompletedByTheProjectionsPosition(string source, bool qualified)
    {
        _ = qualified;
        Assert.Empty(ContextualCaptureTest.PublishedRecords(source));
    }

    // SPEC 15.4.2, 15.3.2: a Field, payload or local without an initializer must state the base's slot (`S{k}.Item`), also inside S and
    // when the projection does not use it; a projection whose base is completed keeps the other
    // rules' errors. Each is one Binding error, at the base or the rule's site.
    [Theory]
    [MemberData(nameof(RejectedBases))]
    public void AProjectionBaseIsRejectedWhereItsPositionNeedsExplicitInformation(string source, bool qualified, string code, string at)
    {
        _ = qualified;
        var c = MinimalEmissionTest.Analyze(source);
        var issue = Assert.Single(CompilationTestHelper.PublishedErrors(c)); // R7-O1 H: A5's published record (Binding judges no body relation).
        Assert.Equal((code, at), (issue.Code, issue.Text!.Split('\n')[0]));
    }

    // SPEC 15.4.4: the local publishes the Origin its initializer infers for the base's slot, the input of f, never S's declared slot.
    [Fact]
    public void AProjectionLocalPublishesItsInferredOrigin()
    {
        var c = MinimalEmissionTest.Analyze(Base + "func f(a: ref/i32) -> i32\n    let w: S.Item = a\n    return 0\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var f = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        var local = KotoTree.Walk(f).OfType<VariableKoto>().Single();
        var region = local.NameKoto.TypeOf()!.Origin!; // The `let` local's slot is its region, whose value is f's input (PLAN G492-a (ii)).
        Assert.Same(local, region.Binder);
        Assert.Same(f, c.Binding.RegionValueAtUse(region, local, RegionCases.Every).Binder);
    }

    // SPEC 8.2.3, 8.6: two writings of one Function Type are one Type to a requirement, a Contract's argument, a condition and a base; one conformance of them is
    // written once, and a condition that a Type quantifying otherwise does not meet gives no conformance.
    [Theory]
    [InlineData("requirement-v", OriginRedesignTest.TokenStruct + "contract Source\n    func visit(self: ref/Self, on: (Token) -> ())\nstruct Words\n    Self is Source\n    let words: Array<string>\n    public init(words: Array<string>) => self.words = words@move\n    public func visit(self: ref/Self, on: (Token) -> ())\n        for word in self.words => on(Token.init(word))\nfunc run<S>(source: ref/S, on: (Token) -> ())\n    S is Source\n    source.visit(on@move)\nfunc go(words: ref/Words) => run(words, func [] (t) => ())\n", "")]
    [InlineData("argument-v", OriginRedesignTest.TokenStruct + "contract Sink<H>\n    func take(self: ref/Self, on: H)\nstruct Hub\n    Self is Sink<(Token) -> ()>\n    public init() => ()\n    public func take(self: ref/Self, on: (Token) -> ()) => ()\nfunc feed<S>(s: ref/S)\n    S is Sink<(Token) -> ()>\n    s.take(func [] (t) => ())\nfunc go(hub: ref/Hub) => feed(hub)\n", "")]
    [InlineData("twice-i", OriginRedesignTest.TokenStruct + "contract Sink<H>\n    func take(self: ref/Self, on: H)\nstruct Hub\n    Self is Sink<(Token) -> ()>\n    Self is Sink<(Token) -> ()>\n    public init() => ()\n    public func take(self: ref/Self, on: (Token) -> ()) => ()\n", "DuplicateBinding_Kd: Self is Sink<(Token) -> ()>")]
    [InlineData("condition-i", NormalizedConstraintProofBindingTest.SlotSubjects + "contract Named\n    func num(self: ref/Self) -> i32\nstruct W<T>\n    public init() => ()\n    Self is Named when T is ((ref{static}/i32) -> i32) -> i32\n        public func num(self: ref/Self) -> i32 => 4096\nfunc show<T>(t: ref/T) -> i32\n    T is Named\n    return t.num()\nfunc go(w: ref/W<(SlotIn.(K).A) -> i32>) -> i32 => show(w)\n", "NoApplicableOverload_Kd: func go(w: ref/W<(SlotIn.(K).A) -> i32>) -> i32 => show(w)")]
    [InlineData("base-v", OriginRedesignTest.TokenStruct + "open struct Source<H>\n    public let on: H\n    public init(on: H) => self.on = on@move\nstruct Keys : Source<(Token) -> ()>\n    public init(on: (Token) -> ()) : base(on@move) => ()\nfunc send(s: objref/Source<(Token) -> ()>, text: ref/string) => s.on(Token.init(text))\nfunc go(text: ref/string)\n    let keys = Keys.init(func [] (t) => ())@obj@move@obj/Source<(Token) -> ()>\n    send(keys@objref, text)\n", "")]
    [InlineData("base-contract-v", OriginRedesignTest.TokenStruct + "contract Sends<H>\n    func send(self: ref/Self, to: H)\nopen struct Net\n    Self is Sends<(Token) -> ()>\n    public init() => ()\n    public func send(self: ref/Self, to: (Token) -> ()) => ()\nstruct Wifi : Net\n    public init() : base() => ()\nfunc go<S>(s: ref/S)\n    S is Sends<(Token) -> ()>\n    s.send(func [] (t: Token) => ())\nfunc run(net: ref/Wifi) => go(net)\n", "")]
    public void TwoWritingsOfACallbackAreOneTypeToAContract(string name, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, program + "public func main() => ()\n", records);

    private static TheoryData<string, bool> Spellings(params string[] sources)
    {
        var data = new TheoryData<string, bool>();
        foreach (var source in sources)
        {
            foreach (var qualified in new[] { false, true })
            {
                data.Add(Spell(source, qualified), qualified);
            }
        }

        return data;
    }

    private static TheoryData<string, bool, string, string> Spellings(params (string Source, string Code, string At)[] rows)
    {
        var data = new TheoryData<string, bool, string, string>();
        foreach (var row in rows)
        {
            foreach (var qualified in new[] { false, true })
            {
                data.Add(Spell(row.Source, qualified), qualified, row.Code, row.At);
            }
        }

        return data;
    }

    private static string Spell(string source, bool qualified)
        => source.Replace("#", qualified ? ".(Src)." : ".", StringComparison.Ordinal).Replace("$", qualified ? ".(Outer)." : ".", StringComparison.Ordinal) + "public func main() => ()\n";
}
