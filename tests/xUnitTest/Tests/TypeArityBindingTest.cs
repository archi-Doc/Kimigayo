// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class TypeArityBindingTest
{
    private const string Contract = "contract C<T>\n    func get(self) -> i32\n";
    private const string TwoGeneric = "enum A<T>\n    B(T)\nenum A<T, U>\n    B(T)\n";
    private const string TwoGenericSwapped = "enum A<T, U>\n    B(T)\nenum A<T>\n    B(T)\n";
    private const string TwoGenericP = "enum P<T>\n    A\nenum P<T, U>\n    A\n";
    private const string OuterAlias = "alias Outer<i32>\nstruct Outer<O>\n    public enum E<T>\n        A(O, T)\n        N\n";

    [Theory]
    [InlineData("struct Box\nstruct Box<T>")]
    [InlineData("struct Box<T>\nstruct Box")]
    [InlineData("struct Box<T, U>\nstruct Box\nstruct Box<T>")]
    [InlineData("struct Box<T>\nstruct Box\nstruct Box<T>\nstruct Box")]
    public void ExplicitAritiesSelectDistinctDeclarations(string declarations)
    {
        var c = Parse(declarations + "\nfunc plain(x: Box) => ()\nfunc generic(x: Box<i32>) => ()");
        Assert.Empty(TestDiagnostics.Of(c));
        Assert.True(c.Bind().IsComplete, Describe(c));
        var functions = c.Kotonoha.GeneratedFunction!.Body!.Items.OfType<FunctionKoto>().ToArray();
        var plain = functions.Single(x => x.Name == "plain").Parameters[0].Type.TypeOf()!;
        var generic = functions.Single(x => x.Name == "generic").Parameters[0].Type.TypeOf()!;
        Assert.NotSame(plain.Symbol, generic.Symbol);
        Assert.Empty(Assert.IsType<StructKoto>(plain.Symbol!.Declaration).GenericParameterNodes);
        Assert.Single(Assert.IsType<StructKoto>(generic.Symbol!.Declaration).GenericParameterNodes);
    }

    [Theory]
    [InlineData("G.Box", "G.Box<i32>")]
    [InlineData("::G.Box", "::G.Box<i32>")]
    [InlineData("Box", "Box<i32>")]
    public void QualifiedRootedAndImportedTypesSelectArity(string plain, string generic)
    {
        var c = Parse($"alias G\ngroup G\n    public struct Box\n    public struct Box<T>\nfunc f(x: {plain}, y: {generic}) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void ImportStageSelectsArityBeforeDeclaringAmbiguity()
    {
        var c = Parse("alias A\nalias B\ngroup A\n    public struct Box\ngroup B\n    public struct Box<T>\nfunc f(x: Box, y: Box<i32>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void NearerWrongArityBlocksOuterDeclaration()
    {
        var c = Parse("struct Box<T>\ngroup G\n    struct Box<T, U>\n    func f(x: Box<i32>) => ()");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidTypeFormation_Kd);
    }

    [Theory]
    [InlineData("struct Box\nstruct Box<T, U>\nstruct Box<T>", "func f(x: Box<i32, u8>) => ()")]
    [InlineData("enum Box\n    A\nenum Box<T>\n    B(T)", "func f(x: Box, y: Box<i32>) => ()")]
    [InlineData("struct Box\n    public func value() -> i32 => 1\nstruct Box<T>\n    public func value() -> i64 => 2", "func f() -> i32 => Box.value()\nfunc g() -> i64 => Box<i32>.value()")]
    [InlineData("open struct Base\n    public func value() -> i64 => 1\nopen struct Base<T>\n    public func value() -> i32 => 2\nstruct Derived: Base<i32>", "func f() -> i32 => Derived.value()")]
    [InlineData("#Layout(\"C\")\nstruct Box\n    var a: i32\n#Layout(\"Kimigayo\")\nstruct Box<T>\n    var a: i32\nstruct Box<T>\n    var b: i32", "func f(x: Box, y: Box<i32>) => ()")]
    [InlineData("struct Box<T>\n#if false\n    struct Box<T>\n        var a: Missing\nstruct Box", "func f(x: Box, y: Box<i32>) => ()")]
    public void AritySelectionPreservesRelatedSemantics(string declarations, string use)
    {
        var c = Parse(declarations + "\n" + use);
        Assert.Empty(TestDiagnostics.Of(c));
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Theory]
    [InlineData("group Box\nstruct Box<T>", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("struct Box<T>\ngroup Box", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("struct Box\nenum Box<T>\n    A", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("struct Box<T>\nstruct Box\nstruct Box<U>", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("enum Box<T>\n    A\nenum Box\n    B\nenum Box<T>\n    C", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("struct Box\nstruct Box<T>\nfunc f(x: Box<i32, u8>) => ()", DiagnosticCode.InvalidTypeFormation_Kd)]
    [InlineData("struct Box<T>\nstruct Box<T, U>\nfunc f(x: Box) => ()", DiagnosticCode.InvalidTypeFormation_Kd)]
    [InlineData("alias A\nalias B\ngroup A\n    public struct Box<T>\ngroup B\n    public struct Box<T>\nfunc f(x: Box<i32>) => ()", DiagnosticCode.AmbiguousBinding_Kd)]
    [InlineData("struct Box<T>\ngroup G\n    struct Box<T, U>\n    func f(x: Box<i32>) => ()", DiagnosticCode.InvalidTypeFormation_Kd)]
    public void InvalidAritiesAndDeclarationsRemainErrors(string source, DiagnosticCode expected)
    {
        var c = Parse(source);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == expected);
        var restored = CompilationTestHelper.Reload(c);
        Assert.False(restored.Bind().IsComplete);
        Assert.Contains(restored.Binding.Issues, x => x.Code == expected);
    }

    // SPEC 9.7, 8.4, 23.1.2 (PLAN G513): explicit Type arguments resolve in the use-site context, so a head or arity that forms no
    // application, a Type's or a Contract reference's (a parent's and a clause's included), keeps its arguments' own failures; a
    // Contract without parameters takes no written arguments. The arity-only guard keeps one record; the valid twins bind.
    [Theory]
    [InlineData("struct T<U>\nfunc f(b: T<i32, Missing>) => ()", "InvalidTypeFormation_Kd T<i32, Missing>|UnresolvedBinding_Kd Missing")]
    [InlineData("struct T<U, V>\nfunc f(b: T<Missing>) => ()", "InvalidTypeFormation_Kd T<Missing>|UnresolvedBinding_Kd Missing")]
    [InlineData("group H\n    struct P\nstruct T<U>\nfunc f(b: T<i32, H.P>) => ()", "InaccessibleBinding_Kd H.P|InvalidTypeFormation_Kd T<i32, H.P>")]
    [InlineData("group H\nstruct T<U>\nfunc f(b: T<i32, H>) => ()", "InvalidTypeFormation_Kd T<i32, H>|UnresolvedBinding_Kd H")]
    [InlineData("struct T<U>\nfunc f(b: T<i32, Option<Missing>>) => ()", "InvalidTypeFormation_Kd T<i32, Option<Missing>>|UnresolvedBinding_Kd Missing")]
    [InlineData("enum E<T>\n    A(T)\nfunc f(e: E<i32, Missing>) => ()", "InvalidTypeFormation_Kd E<i32, Missing>|UnresolvedBinding_Kd Missing")]
    [InlineData("struct T<U>\nfunc f<X>(b: T<X, Missing>) => ()", "InvalidTypeFormation_Kd T<X, Missing>|UnresolvedBinding_Kd Missing")]
    [InlineData("struct T<U>\nfunc f(b: ::T<i32, Missing>) => ()", "InvalidTypeFormation_Kd T<i32, Missing>|UnresolvedBinding_Kd Missing")]
    [InlineData("func f(b: Nope<Missing>) => ()", "UnresolvedBinding_Kd Missing|UnresolvedBinding_Kd Nope")]
    [InlineData("func f<X>(b: X<Missing>) => ()", "InvalidTypeFormation_Kd X<Missing>|UnresolvedBinding_Kd Missing")]
    [InlineData(Contract + "func f(b: C<Missing>) => ()", "UnresolvedBinding_Kd C|UnresolvedBinding_Kd Missing")] // SPEC 9.2: Core has no Contract.
    [InlineData(Contract + "func f<X>(x: X)\n    X is C<i32, Missing>\n    return", "InvalidConstraint_Kd func f<X>(x: X)\n    X is C<i32, Missing>\n    return|TypeMismatch_Kd C<i32, Missing>|UnresolvedBinding_Kd Missing")]
    [InlineData("contract C<T, U>\n    func get(self) -> i32\nfunc f<X>(x: X)\n    X is C<Missing>\n    return", "InvalidConstraint_Kd func f<X>(x: X)\n    X is C<Missing>\n    return|TypeMismatch_Kd C<Missing>|UnresolvedBinding_Kd Missing")]
    [InlineData("contract D\n    func get(self) -> i32\nfunc f<X>(x: X)\n    X is D<i32>\n    return", "InvalidConstraint_Kd func f<X>(x: X)\n    X is D<i32>\n    return|TypeMismatch_Kd D<i32>")]
    [InlineData("contract D\n    func get(self) -> i32\nfunc f<X>(x: X)\n    X is D<Missing>\n    return", "InvalidConstraint_Kd func f<X>(x: X)\n    X is D<Missing>\n    return|TypeMismatch_Kd D<Missing>|UnresolvedBinding_Kd Missing")]
    [InlineData(Contract + "struct S\n    Self is C<i32, Missing>\n    public func get(self) -> i32 => 1", "TypeMismatch_Kd C<i32, Missing>|UnresolvedBinding_Kd Missing")] // R7-E5 c2-0: both InvalidConstraint_Kd rest on Missing (R7-M62), derived issues.
    [InlineData(Contract + "contract D : C<i32, Missing>\n    func put(self) -> i32", "InvalidConstraint_Kd contract D|TypeMismatch_Kd C<i32, Missing>|UnresolvedBinding_Kd Missing")] // R7-E5 c2-org W3: the parent rests on its reference's own records.
    [InlineData("struct T<U>\nfunc f(b: T<i32, bool>) => ()", "InvalidTypeFormation_Kd T<i32, bool>")]
    [InlineData("struct T<U>\nfunc f(b: T<i32>) => ()", "")]
    [InlineData(Contract + "func f<X>(x: X)\n    X is C<i32>\n    return", "")]
    [InlineData("contract D\n    func get(self) -> i32\nfunc f<X>(x: X)\n    X is D\n    return", "")]
    [InlineData(Contract + "contract D : C<i32>\n    func put(self) -> i32", "")]
    public void AFailedHeadOrArityKeepsItsArgumentsOwnFailures(string source, string records)
        => AssertRecords(source, records);

    // SPEC 9.7 ¶2, 9.6, F.10.3, 23.1.2 (R7-M159; PLAN G1545, G1546): an omitted own list before a Case reference, in an expression, a
    // Pattern, a nested, inherited or rooted path or through an alias import, selects the zero-own-arity references, else the single
    // generic one; several are ambiguous whatever the declaration order, the expected Type or the arguments. A Case Pattern keeps its
    // record beside its qualifier's (R7-M145), a value whose own path succeeds is the sole success (9.6 ¶2), and a non-Case member
    // stays ¶1's exact zero. A member that is a Case of some candidate of the stage makes the stage ¶2's (O-568 (a)), where a
    // zero-own-arity candidate still decides first.
    [Theory]
    [InlineData(TwoGeneric + "func f() -> ()\n    let x = ::A.B(1)", "AmbiguousBinding_Kd A")]
    [InlineData(TwoGeneric + "func f() -> ()\n    let x = A.B(1)", "AmbiguousBinding_Kd A")]
    [InlineData(TwoGenericSwapped + "func f() -> ()\n    let x = A.B(1)", "AmbiguousBinding_Kd A")]
    [InlineData(TwoGeneric + "func f() -> ()\n    let x: A<i32, i64> = A.B(1)", "AmbiguousBinding_Kd A")]
    [InlineData("enum A<T>\n    B(T)\nenum A<T, U>\n    B(T, U)\nfunc f() -> ()\n    let x = A.B(1, 2)", "AmbiguousBinding_Kd A")]
    [InlineData("enum A<T>\n    B(T)\n    C\nenum A<T, U>\n    B(T)\n    C\nfunc f() -> ()\n    let x: A<i32> = A.C", "AmbiguousBinding_Kd A")]
    [InlineData("enum A<T>\n    C\n    func m(self: ref/Self) -> i32 => 0\nenum A<T, U>\n    C\n    func m(self: ref/Self) -> i32 => 0\nfunc f() -> ()\n    let y = A.C.m()", "AmbiguousBinding_Kd A")]
    [InlineData("group G\n    public enum A<T>\n        B(T)\n    public enum A<T, U>\n        B(T)\nfunc f() -> ()\n    let x = G.A.B(1)", "AmbiguousBinding_Kd G.A")]
    [InlineData("open struct Base\n    public enum A<T>\n        B(T)\n    public enum A<T, U>\n        B(T)\nstruct Derived : Base\nfunc f() -> ()\n    let x = Derived.A.B(1)", "AmbiguousBinding_Kd Derived.A")]
    [InlineData(TwoGenericP + "func g() -> P<i32, i32> => P.A", "AmbiguousBinding_Kd P")]
    [InlineData("group G\n    public enum P<T>\n        A\n    public enum P<T, U>\n        A\nfunc g() -> G.P<i32, i32> => G.P.A", "AmbiguousBinding_Kd G.P")]
    [InlineData(TwoGeneric + "func g(a: A<i32>) -> i32\n    return match a\n        A.B(let x) => x", "AmbiguousBinding_Kd A|InvalidPattern_Kd A.B(let x)")]
    [InlineData(TwoGenericSwapped + "func g(a: A<i32>) -> i32\n    return match a\n        A.B(let x) => x", "AmbiguousBinding_Kd A|InvalidPattern_Kd A.B(let x)")]
    [InlineData(TwoGenericP + "func g(o: P<i32, i32>) => match o\n    P.A => ()\n    _ => ()", "AmbiguousBinding_Kd P|InvalidPattern_Kd P.A")]
    [InlineData(TwoGenericP + "func g(o: Option<P<i32, i32>>) => match o\n    .Some(P.A) => ()\n    _ => ()", "AmbiguousBinding_Kd P|InvalidPattern_Kd P.A")]
    [InlineData("group G\n    public enum P<T>\n        A\n    public enum P<T, U>\n        A\nfunc g(o: G.P<i32, i32>) => match o\n    G.P.A => ()\n    _ => ()", "AmbiguousBinding_Kd G.P|InvalidPattern_Kd G.P.A")]
    [InlineData(TwoGenericP + "func g(o: P<i32, i32>) => match o\n    ::P.A => ()\n    _ => ()", "AmbiguousBinding_Kd P|InvalidPattern_Kd ::P.A")]
    [InlineData("struct S<T>\nstruct S<T, U>\nenum E\n    A\nfunc g(a: E) => match a\n    S.A => ()\n    _ => ()", "AmbiguousBinding_Kd S|InvalidPattern_Kd S.A")]
    [InlineData(TwoGeneric + "func g(a: A<i32>) -> i32\n    return match a\n        A.Zz(let x) => x\n        _ => 0", "AmbiguousBinding_Kd A|InvalidPattern_Kd A.Zz(let x)")]
    [InlineData(OuterAlias + "func g() -> Outer<i32>.E<i64> => E.A(1, 2@i64)", "")]
    [InlineData(OuterAlias + "func g(e: Outer<i32>.E<i64>) => match e\n    E.N => ()\n    _ => ()", "")]
    [InlineData(TwoGeneric + "struct V\n    public var B: i32 = 0\nfunc f(A: V) -> i32 => A.B", "")]
    [InlineData(TwoGeneric + "struct V\n    public func B(self, x: i32) -> i32 => x\nfunc f(A: V) -> i32 => A.B(1)", "")]
    [InlineData(TwoGeneric + "struct V\n    public func B(x: i32) -> i32 => x\nfunc f(A: V) -> i32 => A.B(1)", "AmbiguousBinding_Kd A")] // PLAN G1557 (O-569 (a)): the value path fails at the Type function B (SPEC 9.6 ¶2), so the Type path's record stays, as with a value that has no B (the next rows); G1545-6 item 1's NoApplicableOverload_Kd was the value path's admitted B.
    [InlineData(TwoGeneric + "struct W\n    public var C: i32 = 0\nfunc f(A: W) -> ()\n    let x = A.B(1)", "AmbiguousBinding_Kd A")]
    [InlineData(TwoGeneric + "struct W\n    var A: i32 = 0\n    func m(self) -> ()\n        let x = A.B(1)", "AmbiguousBinding_Kd A")]
    [InlineData(TwoGeneric + "func f() -> ()\n    let x = A<i32>.B(1)", "")]
    [InlineData("enum A\n    B(i32)\nenum A<T>\n    B(T)\nfunc f() -> ()\n    let x = A.B(1)", "")]
    [InlineData("enum A<T>\n    B(T)\nfunc f() -> ()\n    let x = A.B(1)", "")]
    [InlineData("enum A<T>\n    B(T)\nfunc g(a: A<i32>) -> i32\n    return match a\n        A.B(let x) => x", "")]
    [InlineData("group G\n    public enum A<T>\n        B(T)\nfunc f() -> ()\n    let x = G.A.B(1)", "")]
    [InlineData(OuterAlias + "func g() -> Outer<i32>.E<i64> => E<i64>.A(1, 2@i64)", "")]
    [InlineData(TwoGeneric + "func g(a: A) -> ()\n    ()", "InvalidTypeFormation_Kd A")]
    [InlineData("enum A<T>\n    B(T)\n    public func f() -> i32 => 0\nenum A<T, U>\n    B(T)\n    public func f() -> i32 => 0\nfunc h() -> ()\n    let x = A.f()", "InvalidTypeFormation_Kd A")]
    [InlineData("struct S<T>\n    func f() -> i32 => 0\nstruct S<T, U>\n    func f() -> i32 => 0\nfunc h() -> ()\n    let x = S.f()", "InvalidTypeFormation_Kd S")]
    [InlineData("enum A<T, U>\n    B(T, U)\nenum A<T>\n    C(T)\nfunc f() -> ()\n    let x = A.B(1, 2)", "AmbiguousBinding_Kd A")]
    [InlineData("enum A<T>\n    C(T)\nenum A<T, U>\n    B(T, U)\nfunc f() -> ()\n    let x = A.B(1, 2)", "AmbiguousBinding_Kd A")]
    [InlineData("alias G\nalias H\ngroup G\n    public enum A<T, U>\n        B(T, U)\ngroup H\n    public enum A<T>\n        C(T)\nfunc f() -> ()\n    let x = A.B(1, 2)", "AmbiguousBinding_Kd A")]
    [InlineData("enum A\n    C\nenum A<T>\n    B(T)\nfunc f() -> ()\n    let x = A.B(1)", "UnresolvedBinding_Kd A.B")]
    public void AnOmittedListBeforeACaseSelectsByParagraphTwo(string source, string records)
        => AssertRecords(source, records);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SourceOrderReloadAndCanonicalWritingRetainEveryArity(bool reverse)
    {
        var c = Parse(string.Empty);
        var first = new SourceDocument("one.kimi", "struct Box\n    var a: i32\nstruct Box<T>\n    var a: i64");
        var second = new SourceDocument("two.kimi", "struct Box<T>\n    var b: u8\nstruct Box\n    var b: u16\nfunc f(x: Box, y: Box<i32>) => ()");
        c.Kotonoha.AddSource(reverse ? second : first);
        c.Kotonoha.AddSource(reverse ? first : second);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(2, c.Kotonoha.RootKoto.NestedContainers.Count);
        Assert.All(c.Kotonoha.RootKoto.NestedContainers, x => Assert.Equal(2, x.Members.Count));
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
        var builder = default(IndentedStringBuilder);
        try
        {
            c.Kotonoha.RootKoto.UnparseAll(ref builder);
            var written = Parse(builder.ToString());
            Assert.True(written.Bind().IsComplete, Describe(written));
            Assert.Equal(2, written.Kotonoha.RootKoto.NestedContainers.Count);
        }
        finally
        {
            builder.Dispose();
        }
    }

    // SPEC 9.7.1 (R7-E2 E2-3a): an arity record states the declared and written counts (its problem's Count facts, the catalog's
    // declared and written Evidence) with the declaration as its related location; another formation record states neither (all or none).
    [Theory]
    [InlineData("struct Box<T>\nfunc f(x: Box<i32, u8>) => ()", "1 2")]
    [InlineData("struct Box<T, U>\nfunc f(x: Box<i32>) => ()", "2 1")]
    [InlineData("struct Outer<T>\n    public struct Inner\nfunc f(x: Outer.Inner) => ()", "1 0")]
    [InlineData("func f<X>(b: X<i32>) => ()", "")]
    public void AnArityRecordStatesItsCounts(string source, string counts)
    {
        var record = Assert.Single(DiagnosticCorpus.Check(source + "\npublic func main() => ()\n").Diagnostics, static x => x.Code == nameof(DiagnosticCode.InvalidTypeFormation_Kd));
        Assert.Equal(counts, string.Join(' ', record.Reason?.Select(static x => x.Value) ?? []));
        Assert.Equal(counts.Length != 0, record.Related?.Any(static x => x.Role == "declaration") == true);
    }

    [Fact]
    public void ReplacingAnArityRebuildsFragmentLookupWithoutLosingItsSibling()
    {
        var c = Parse("struct Box\nstruct Box<T>\nstruct Box<T, U>");
        Assert.True(c.Bind().IsComplete);
        var root = c.Kotonoha.RootKoto;
        var original = root.NestedContainers.Single(x => x.GenericParameterNodes.Count == 1);
        var replacement = Assert.Single(Parse("struct Box<T>\n    var a: i32").Kotonoha.RootKoto.NestedContainers);
        ParseTestHelper.Detach(replacement, new GroupKoto(replacement.CodeContext, default, default));
        Assert.True(KotoHelper.Replace(root, original, replacement));
        c.Kotonoha.AddSource(new SourceDocument("later.kimi", "struct Box<T>\n    var b: i32\nfunc f(x: Box, y: Box<i32>, z: Box<i32, u8>) => ()"));
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(3, root.NestedContainers.Count);
        Assert.Equal(2, replacement.Members.Count);
        var duplicate = Assert.Single(Parse("struct Box").Kotonoha.RootKoto.NestedContainers);
        ParseTestHelper.Detach(duplicate, new GroupKoto(duplicate.CodeContext, default, default));
        Assert.False(KotoHelper.Replace(root, replacement, duplicate));
        Assert.True(c.Bind().IsComplete);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmArityBindingAllocatesNothing()
    {
        var c = Parse("alias A\nalias B\ngroup A\n    public struct Box\ngroup B\n    public struct Box<T>\nfunc f(x: Box, y: Box<i32>) => ()");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Type arity Binding failed.");
            }
        }));
    }

    // A warm rebind of a wrong arity or a missing Name keeps failure Binding allocation-free (DECISIONS G89-2; PLAN G609: 384 B, the
    // unapplied arguments' boxed enumerator).
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("let o: Option<i32, i32> = .None")]
    [InlineData("let o: Missing<i32> = 1")]
    public void WarmUnappliedArgumentsAllocateNothing(string source)
    {
        var c = Parse(source);
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // The located records, `Code Node` in ordinal order; none means the program binds.
    private static void AssertRecords(string source, string records)
    {
        var c = Parse(source);
        Assert.Equal(records.Length == 0, c.Bind().IsComplete);
        Assert.Equal(records, string.Join('|', c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}").Order(StringComparer.Ordinal)));
    }

    private static Compilation Parse(string source)
        => CompilationTestHelper.Parse(source, "arity.kimi");

    private static string Describe(Compilation c) => string.Join("; ", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
