// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Verification;
using Xunit;

namespace XunitTest;

// SPEC 10.5: a generic function reference binds its own slots from the fixed expected call signature, and its Function Item
// keeps those bound arguments (SPEC 7.7.4); calls and erasure enter the instance of the bound arguments.
public class GenericFunctionReferenceTest
{
    private const string Identity = "func identity<T>(value: T) -> T => value@move\n";
    private const string OpenedSlots = "func lend<V>(v: V) -> ref{static}/V => $abort(\"no\")\nfunc same<W>(m: W, n: W) -> i32 => 0\nfunc owned<W>(m: W, n: W) -> i32\n    W is Owned\n    return 0\nfunc both<X, Y>(f: (X, Y) -> i32, x: X, y: Y, o: Option<X>) -> (X, Y) => (x@move, y@move)\nfunc host(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ";
    private const string Show = "func show(value: i32) -> () => Console.writeLine(\"plain\")\nfunc show<T>(value: T) -> () => Console.writeLine(\"generic\")\n";
    private const string Invoke = "func invoke<F>(action: ref/F) -> ()\n    F is Callable<(i32) -> ()>\n    action(1)\n";
    private const string Apply = "func apply<F>(action: ref/F, value: i32) -> i32\n    F is Callable<(i32) -> i32>\n    return action(value)\n";
    private const string ApplyOwned = "func applyOwned<T>(action: (T) -> T, value: T) -> T => action(value@move)\n";
    private const string FirstOf = "func firstOf<T>(a: T, b: ref/i32) -> T => a@move\n";
    private const string Pick = "func pick<T>(a: T, b: T) -> T => a@move\n";
    private const string ResultOnly = "func g<T>(a: ref/i32, b: ref/i32) -> T => $abort(\"never\")\n";
    private const string ApplyTwo = "func apply<F>(action: ref/F, a: ref/i32, b: ref/i32) -> ref{a and b}/i32\n    F is Callable<(a: ref/i32, b: ref/i32) -> ref{a and b}/i32>\n    return action(a, b)\n";
    private const string Counter = "struct Counter\n    var value: i32\n\n    public init(value: i32)\n        self.value = value\n\n    public func pick<T>(self, other: T) -> T => other@move\n";
    private const string Tagged = "func tagged<T>(a: T, s: string) -> T => a@move\n";
    private const string OwnedBox = "struct Box\n    var value: string\n\n    public init(value: string)\n        self.value = value@move\n\n    public func pick<T>(self: Self, other: T) -> T => other@move\n";

    // PLAN G490: callables whose result is bound by k only, and a caller whose S gives the result p while every input is `{q}`.
    private const string Contract = "func f<T>(t: T, y: ref{origin k}/i32, z: ref{origin j}/i32) -> (T, ref{k}/i32) => (t@move, y)\n";
    private const string TwoSlots = "func f2<T, U>(t: T, u: U, y: ref{origin k}/i32, z: ref{origin j}/i32) -> (T, ref{k}/i32) => (t@move, y)\n";

    private const string ContractMethod = "struct M\n    public let n: i32\n    public init(n: i32) => self.n = n\n" +
        "    public func m<T>(self: ref/Self, t: T, y: ref{origin k}/i32, z: ref{origin j}/i32) -> (T, ref{k}/i32) => (t@move, y)\n";

    private const string GenericOwner = "struct Holder<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\n" +
        "    public func m(self: ref/Self, y: ref{origin k}/i32, z: ref{origin j}/i32) -> ref{k}/i32 => y\n";

    private const string Wrappers = "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Con<T>\n    public let g: Option<(T) -> i32>\n" +
        "    public init() => self.g = .None\nstruct Cov<T>\n    public let g: Option<T>\n    public init() => self.g = .None\n";

    private const string Unbound = "func unbound<T>(y: ref{origin k}/i32, z: ref{origin j}/i32) -> ref{k}/i32 => y\n";
    private const string Caller = "func g(a: ref{origin p}/i32, b: ref{origin q}/i32) -> i32\n    let e: ";

    // PLAN G464 (SPEC 15.6.1, 15.3.4): a written Type argument at a reference holding a Function Type is formed without the nested
    // signature, whose input is its premise and whose result was judged where written (dev: UnprovenConstraint_Kd at the reference).
    [Theory]
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc ku<U>(q: ref/i32, f: U) -> i32\n    return 0\nfunc host(s: ref/i32, h: (Option<T{s}>) -> i32) -> i32\n    let g = ku<(Option<T{s}>) -> i32>\n    return g(s, h@move)\n", "clean")] // c1r
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc ku<U>(q: ref/i32, f: U) -> i32\n    return 0\nfunc host(s: ref/i32, h: (Option<T{s}>) -> Option<T{s}>) -> i32\n    let g = ku<(Option<T{s}>) -> Option<T{s}>>\n    return g(s, h@move)\n", "clean")] // c1rr
    public void ANestedSignatureInAReferencesTypeArgumentIsNotFormedThere(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // R7-N6 (PLAN G535; SPEC 10.5, 23.1.2): every explicit Type argument of a function reference binds, so each failed one reports its own
    // record and the reference rests on the first (dev: Missing2's record lost); the twin is valid.
    [Theory]
    [InlineData("g<Missing1, Missing2>", "2*UnresolvedBinding_Kd")]
    [InlineData("g<i32, i32>", "clean")]
    public void EachExplicitTypeArgumentOfAReferenceBinds(string reference, string records)
    {
        var source = "func g<A, B>() -> i32 => 1\nfunc f() -> i32\n    let h = " + reference + "\n    return h()\npublic func main() => ()";
        Assert.Equal(reference + ": " + records, reference + ": " + DiagnosticCorpus.RecordProfile(source, "Application"));
    }

    [Theory]
    [InlineData("Erased", Identity + "let b: (i32) -> i32 = identity\nrequire b(2) == 2 else => $abort(\"erased\")", "")]
    [InlineData("Returned", Identity + "func make() -> (i32) -> i32 => identity\nlet f = make()\nrequire f(3) == 3 else => $abort(\"returned\")", "")]
    [InlineData("PreferNongeneric", Show + Invoke + "let a: (i32) -> () = show\na(1)\ninvoke(show)", "plain\nplain\n")]
    [InlineData("OnlyGeneric", Show + "let s: (bool) -> () = show\ns(true)", "generic\n")]
    [InlineData("PerCallOrigin", "func inspect<T>(value: ref/T) -> () => Console.writeLine(\"inspect\")\nlet c: (ref/i32) -> () = inspect\nlet n: i32 = 1\nc(n@ref)", "inspect\n")]
    [InlineData("CallableItem", Identity + Apply + "require apply(identity, 5) == 5 else => $abort(\"callable\")", "")]
    [InlineData("FunctionParameter", Identity + "func run(action: (i32) -> i32, value: i32) -> i32 => action(value)\nrequire run(identity, 6) == 6 else => $abort(\"parameter\")", "")]
    [InlineData("GenericBody", Identity + "func twice<U>(value: U) -> U\n    U is Copy\n    U is Owned\n    let f: (U) -> U = identity\n    return f(f(value))\nrequire twice(7) == 7 else => $abort(\"body\")", "")]
    [InlineData("NonCopyInstance", Identity + "let f: (string) -> string = identity\nlet text = f(\"text\")\nConsole.writeLine(text)", "text\n")]
    [InlineData("Constrained", "func pair<T>(value: T) -> (T, T)\n    T is Copy\n    return (value, value)\nlet f: (i32) -> (i32, i32) = pair\nlet p = f(4)\nrequire p.0 + p.1 == 8 else => $abort(\"constrained\")", "")]
    // SPEC 10.6: a per-call slot's reference wrapped in an anonymous function runs; each call of the anonymous function binds T.
    [InlineData("PerCallWrapped", "struct Node\n    public let v: i32\n    public init(v: i32)\n        self.v = v\n" + Identity + "let h: (ref/Node) -> ref/Node = func (value) => identity(value)\nlet n = Node.init(v: 4)\nrequire h(n@ref).v == 4 else => $abort(\"wrapped\")", "")]
    [InlineData("PerCallWrappedCallable", "func apply<F>(action: ref/F, x: ref/i32) -> ref{x}/i32\n    F is Callable<(ref/i32) -> ref/i32>\n    return action(x)\n" + Identity + "let x: i32 = 5\nrequire apply(func (value) => identity(value), x@ref)@follow == 5 else => $abort(\"callable\")", "")]
    [InlineData("PerCallWrappedNamed", "func both<T>(first: T ! count as second: i32) -> T => first@move\nlet g: (ref/i32, i32) -> ref/i32 = func (first, second) => both(first, count: second)\nlet n: i32 = 6\nrequire g(n@ref, 1)@follow == 6 else => $abort(\"named\")", "")]
    [InlineData("PerCallWrappedExclusive", "func second<T>(count: i32, value: T) -> T => value@move\nlet s: (i32, uniq/i32) -> uniq/i32 = func (count, value) => second(count, value)\nvar n: i32 = 7\nrequire s(1, n@uniq)@follow == 7 else => $abort(\"exclusive\")", "")]
    [InlineData("PerCallWrappedTwoInputs", FirstOf + "let f: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = func (a, b) => firstOf(a, b)\nlet x: i32 = 1\nlet y: i32 = 2\nrequire f(x@ref, y@ref)@follow == 1 else => $abort(\"two\")", "")]
    [InlineData("PerCallWrappedMember", Counter + "let f: (a: ref/Counter, b: ref/i32) -> ref{a and b}/i32 = func (p1, other) => Counter.pick(p1, other)\nlet c = Counter.init(value: 1)\nlet n: i32 = 4\nrequire f(c@ref, n@ref)@follow == 4 else => $abort(\"member\")", "")]
    [InlineData("PerCallWrappedMeet", Pick + "let f: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = func (a, b) => pick(a, b)\nlet x: i32 = 1\nlet y: i32 = 2\nrequire f(x@ref, y@ref)@follow == 1 else => $abort(\"meet\")", "")]
    [InlineData("PerCallWrappedShadowed", "func identity<T>(identity: T) -> T => identity@move\nlet h: (ref/i32) -> ref/i32 = func (p1) => identity(p1)\nlet n: i32 = 8\nrequire h(n@ref)@follow == 8 else => $abort(\"shadowed\")", "")]
    [InlineData("PerCallWrappedCallableTwoInputs", ApplyTwo + FirstOf + "let x: i32 = 5\nrequire apply(func (a, b) => firstOf(a, b), x@ref, x@ref)@follow == 5 else => $abort(\"callable\")", "")]
    [InlineData("PerCallWrappedMoved", Tagged + "let f: (ref/i32, string) -> ref/i32 = func (a, s) => tagged(a, s@move)\nlet n: i32 = 2\nrequire f(n@ref, \"x\")@follow == 2 else => $abort(\"moved\")", "")]
    [InlineData("PerCallWrappedOwnedSelf", OwnedBox + "let f: (Box, ref/i32) -> ref/i32 = func (p1, other) => Box.pick(p1@move, other)\nlet n: i32 = 4\nrequire f(Box.init(value: \"b\"), n@ref)@follow == 4 else => $abort(\"self\")", "")]
    // SPEC 15.4.4: the Origin that a written Type argument omits is solved from S by local inference when S fixes it.
    [InlineData("OmittedWrittenOrigin", Identity + "let f: (ref{static}/i32) -> ref{static}/i32 = identity<ref/i32>\nConsole.writeLine(\"ok\")", "ok\n")]
    // SPEC 10.5, 10.8: a slot bound to a Function Type holds no per-call Origin of S, since that Function Type binds its own inputs;
    // a written Function Type argument and the one in S are two spellings of one normalized Type.
    [InlineData("NestedFunctionSlot", "func first(v: ref/i32) -> ref/i32 => v\nfunc call<T>(f: T, x: ref/i32) -> i32\n    T is Callable<(ref/i32) -> ref/i32>\n    return f(x)@follow\nlet h: ((ref/i32) -> ref/i32, ref/i32) -> i32 = call\nlet k: ((ref/i32) -> ref/i32, ref/i32) -> i32 = call<(ref/i32) -> ref/i32>\nlet n: i32 = 5\nrequire h(first, n@ref) + k(first, n@ref) == 10 else => $abort(\"nested\")", "")]
    [InlineData("NestedFunctionSlotPlain", "func first(v: ref/i32) -> ref/i32 => v\nfunc call<T>(f: T) -> () => Console.writeLine(\"called\")\nlet h: ((ref/i32) -> ref/i32) -> () = call\nlet k: ((ref/i32) -> ref/i32) -> () = call<(ref/i32) -> ref/i32>\nh(first)\nk(first)", "called\ncalled\n")]
    public void GenericReferencesEnterTheirBoundInstance(string name, string source, string stdout)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("GenericReference" + name, source, stdout);
    }

    [Fact]
    public void TheItemRecordsItsBoundArguments()
    {
        var c = MinimalEmissionTest.Analyze(Identity + Apply + "let r = apply(identity, 5)");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), x => x.CallOf()?.Target.Name == "apply");
        var item = call.CallOf()!.TypeArguments[0]!;
        Assert.Equal(BoundTypeKind.FunctionItem, item.Kind);
        Assert.Same(BoundType.I32, Assert.Single(item.Components));
        Assert.Equal("function item identity<i32>", Binding.DiagnosticTypeName(item));
    }

    [Theory]
    [InlineData(Identity + "let g: (ref/i32) -> ref/i64 = identity", "expected (ref/i32) -> ref/i64, found (T) -> T")] // The structure fails before any Origin is judged.
    [InlineData(Identity + "let f: (i32, i32) -> i32 = identity", "expected (i32, i32) -> i32, found (T) -> T")] // Arity differs.
    public void InapplicableGenericReferencesAreTypeMismatches(string source, string label)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.TypeMismatch_Kd), error.Code);
        Assert.Equal(("identity", label, (string?)null), (error.Text, error.Label, error.Note)); // At the reference; Owned failures: ErasureOwnedDiagnosticTest.
    }

    // SPEC 3.8, 7.7.4, 10.8 (PLAN G511): an explicit Type argument is kept, so one that differs from the binding S gives, in a primitive
    // only, also in a Tuple element, an Option payload, a referent or a parameter's Function Type, or of a method value, is a Type
    // mismatch at the reference. At a per-call signature a different referent is this mismatch, not the per-call slot record that
    // APerCallOriginLeavesTheReferenceSlotUnsolved's Explicit row gives. Its valid twins are ReferenceSlotCounterpartsAreAccepted's.
    [Theory]
    [InlineData(Identity + "let e: (i64) -> i64 = identity<i32>", "identity<i32>")]
    [InlineData(Identity + "let e: (u32) -> u32 = identity<i32>", "identity<i32>")]
    [InlineData(Identity + "let e: (Wrapping<i32>) -> Wrapping<i32> = identity<i32>", "identity<i32>")]
    [InlineData(Identity + "let e: (string) -> string = identity<char>", "identity<char>")]
    [InlineData(Identity + "let e: ((i64, i32)) -> (i64, i32) = identity<(i32, i32)>", "identity<(i32, i32)>")]
    [InlineData(Identity + "let e: (i64?) -> i64? = identity<i32?>", "identity<i32?>")]
    [InlineData(Identity + "let e: (ref{static}/i64) -> ref{static}/i64 = identity<ref/i32>", "identity<ref/i32>")]
    [InlineData(Identity + "let e: (ref/i64) -> ref/i64 = identity<ref/i32>", "identity<ref/i32>")]
    [InlineData(Identity + "let e: ((i64) -> i64) -> (i64) -> i64 = identity<(i32) -> i32>", "identity<(i32) -> i32>")]
    [InlineData(ApplyOwned + "let e: ((i64) -> i64, i64) -> i64 = applyOwned<i32>", "applyOwned<i32>")]
    [InlineData(Counter + "let e: (ref/Counter, i64) -> i64 = Counter.pick<i32>", "Counter.pick<i32>")]
    public void AWrittenArgumentThatTheSignatureDoesNotGiveIsATypeMismatch(string source, string reference)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal((nameof(DiagnosticCode.TypeMismatch_Kd), reference), (error.Code, error.Text));
    }

    // SPEC 10.5.3, 15.4.4 (DECISIONS BU-175, R7-C8 U-D3r): a reference binds its slot to a Type of any height: OmittedWrittenOrigin
    // and the `ref/i64` row above nested in Tuples (no generic instance a level). Two walks had counts on `2f7d4a10d^`, and each count
    // put back alone fails these valid rows with its TypeMismatch_Kd: InputOrigins took a part past 64 levels for a per-call Origin,
    // and SameExceptOmittedOrigins took a written argument past 32 levels, whose omitted Origins S fills, for another Type
    // (SolveOmittedOrigins' count of 32 changes no row: reading only). The invalid twins guard SameExceptOmittedOrigins' other
    // direction. InputOrigins has none: its cut only refused, and a refused slot's per-call Origin is a direct input's own, at the
    // slot's top (APerCallOriginLeavesTheReferenceSlotUnsolved). Binding's records: past height 64 the instance collector's own
    // GenerationResourceLimit_Kd records these programs.
    [Theory]
    [InlineData(65, "i32", null, true)]
    [InlineData(130, "i32", null, true)]
    [InlineData(33, "ref{static}/i32", "ref/i32", true)]
    [InlineData(66, "ref{static}/i32", "ref/i32", true)]
    [InlineData(33, "ref{static}/i32", "ref/i64", false)]
    [InlineData(66, "ref{static}/i32", "ref/i64", false)]
    public void AReferenceBindsASlotOfAnyHeight(int depth, string terminal, string? written, bool valid)
    {
        string Nest(string inner) => new string('(', depth) + inner + string.Concat(Enumerable.Repeat(", i32)", depth));
        var reference = $"let f: ({Nest(terminal)}) -> {Nest(terminal)} = identity" + (written is null ? string.Empty : $"<{Nest(written)}>");
        var records = valid ? string.Empty : $"{nameof(DiagnosticCode.TypeMismatch_Kd)}: {reference}";
        CompilationTestHelper.AssertBindingRecordsAtLines($"reference-{depth}-{written}", Identity + reference + "\n", records);
    }

    // SPEC 10.6, 15.3.6: a slot that only a per-call Origin of the fixed expected call signature would satisfy is one
    // MissingOriginBinding_Kd at the reference, showing the slot and that parameter.
    [Theory]
    [InlineData("Initializer", "struct Node\n    public let v: i32\n    public init(v: i32)\n        self.v = v\n" + Identity + "let h: (ref/Node) -> ref/Node = identity", "identity", "1st", "ref/Node")]
    [InlineData("Return", Identity + "func make() -> (ref/i32) -> ref/i32\n    return identity", "identity", "1st", "ref/i32")]
    [InlineData("Callable", "func apply<F>(action: ref/F, x: ref/i32) -> ref{x}/i32\n    F is Callable<(ref/i32) -> ref/i32>\n    return action(x)\n" + Identity + "let x: i32 = 5\nlet r = apply(identity, x@ref)", "identity", "1st", "ref/i32")]
    [InlineData("Assignment", "func first<T>(v: ref/T) -> ref/T => v\n" + Identity + "var g: (ref/i32) -> ref/i32 = first\ng = identity", "identity", "1st", "ref/i32")]
    [InlineData("SecondParameter", "func second<T>(count: i32, value: T) -> T => value@move\nlet s: (i32, uniq/i32) -> uniq/i32 = second", "second", "2nd", "uniq/i32")]
    [InlineData("Named", "func both<T>(first: T ! count as second: i32) -> T => first@move\nlet g: (ref/i32, i32) -> ref/i32 = both", "both", "1st", "ref/i32")]
    // The elided result of S is the meet of both inputs, which the slot bound from the 1st parameter fits.
    [InlineData("TwoInputs", FirstOf + "let f: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = firstOf", "firstOf", "1st", "ref/i32")]
    [InlineData("Member", Counter + "let f: (a: ref/Counter, b: ref/i32) -> ref{a and b}/i32 = Counter.pick", "Counter.pick", "2nd", "ref/i32")]
    [InlineData("CallableTwoInputs", ApplyTwo + FirstOf + "let x: i32 = 5\nlet r = apply(firstOf, x@ref, x@ref)", "firstOf", "1st", "ref/i32")]
    // A written Type argument's omitted Origin is solved by local inference, which only the per-call Origin would satisfy.
    [InlineData("Explicit", Identity + "let f: (ref/i32) -> ref/i32 = identity<ref/i32>", "identity<ref/i32>", "1st", "ref/i32")]
    // A result Never fits every result of S (SPEC 10.7), so the per-call Origin is what the slot lacks.
    [InlineData("Never", "func die<T>(v: T) -> Never => $abort(\"die\")\nlet f: (ref/i32) -> i32 = die", "die", "1st", "ref/i32")]
    // A parameter named like the reference would shadow it inside the wrapper, so it is renamed.
    [InlineData("Shadowed", "func identity<T>(identity: T) -> T => identity@move\nlet h: (ref/i32) -> ref/i32 = identity", "identity", "1st", "ref/i32")]
    // A bare Place never moves (SPEC 3.5), so the wrapper passes a by-value parameter of S that is not Copy, an owned self too, with @move.
    [InlineData("Moved", Tagged + "let f: (ref/i32, string) -> ref/i32 = tagged", "tagged", "1st", "ref/i32")]
    [InlineData("OwnedSelf", OwnedBox + "let f: (Box, ref/i32) -> ref/i32 = Box.pick", "Box.pick", "2nd", "ref/i32")]
    public void APerCallOriginLeavesTheReferenceSlotUnsolved(string name, string source, string reference, string ordinal, string parameter)
    {
        var path = Path.GetFullPath("Hello.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var all = TestDiagnostics.Of(c);
        Assert.DoesNotContain(all, x => x.Code == nameof(DiagnosticCode.TypeMismatch_Kd));
        var error = Assert.Single(all, x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.MissingOriginBinding_Kd), error.Code);
        Assert.Equal(reference, error.Text);
        Assert.Equal($"only the {ordinal} parameter's per-call Origin would satisfy Type parameter 'T'", error.Label);
        Assert.Contains($"its {ordinal} parameter {parameter} at each call", error.Note, StringComparison.Ordinal);
        Assert.Null(error.Repairs);
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var record = Assert.Single(result.Diagnostics, x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(DiagnosticCategory.Language, record.Category);
        Assert.Equal(new[] { "declaration", "parameter" }, record.Related!.Select(static x => x.Role).Order(StringComparer.Ordinal));
        var shown = record.Related!.Single(static x => x.Role == "parameter").Span!.Value;
        Assert.Equal(parameter, TestDiagnostics.Text(c.Diagnostics, path, shown)); // The written parameter of S.
        if (name != "Initializer")
        {
            return;
        }

        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("MissingOriginBinding_Kd", console.Text, StringComparison.Ordinal);
        Assert.Contains("only the 1st parameter's per-call Origin would satisfy Type parameter 'T'", console.Text, StringComparison.Ordinal);
        var identity = Kimi.Checking.SourceIdentity.FromPath(path);
        foreach (var capability in new[] { false, true })
        {
            var sent = Assert.Single(Kimi.Lsp.DiagnosticPlacement.Place(new(Kimi.Checking.CheckOutcome.Completed, false, Kimi.Checking.TestPresence.No, result), [identity], identity, capability)[identity]);
            Assert.Equal(record.Code, sent.Code);
            Assert.Equal(record.Display!.Range, sent.Range);
        }
    }

    // SPEC 10.6, 15.3.6: a slot that only the meet of several parameters' per-call Origins would satisfy names them all and relates each
    // written parameter of S. The Callable form was accepted with that meet in the bound argument before (2026-10-05).
    [Theory]
    [InlineData("Meet", Pick + "let f: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = pick", "pick")]
    [InlineData("ResultOnly", ResultOnly + "let h: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = g", "g")]
    [InlineData("CallableResultOnly", ApplyTwo + ResultOnly + "let x: i32 = 5\nlet r = apply(g, x@ref, x@ref)", "g")]
    public void PerCallOriginsOfSeveralParametersAreNamedTogether(string name, string source, string reference)
    {
        var path = Path.GetFullPath("Hello.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.MissingOriginBinding_Kd), error.Code);
        Assert.Equal(reference, error.Text);
        Assert.Equal("only the per-call Origins of the 1st and 2nd parameters would satisfy Type parameter 'T'", error.Label);
        Assert.Contains("binds the Origins of its 1st parameter ref/i32 and 2nd parameter ref/i32 at each call", error.Note, StringComparison.Ordinal);
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var record = Assert.Single(c.Diagnostics.Finalize(rejected: true).Diagnostics, x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(DiagnosticCategory.Language, record.Category);
        Assert.Equal(new[] { "declaration", "parameter", "parameter" }, record.Related!.Select(static x => x.Role).Order(StringComparer.Ordinal));
        var spans = record.Related!.Where(static x => x.Role == "parameter").Select(static x => x.Span!.Value).ToArray();
        Assert.All(spans, x => Assert.Equal("ref/i32", TestDiagnostics.Text(c.Diagnostics, path, x))); // The written parameters of S, in order.
        Assert.True(spans[0].Start < spans[1].Start, name);
    }

    // SPEC 10.5: failed slot binding keeps TypeMismatch_Kd at the reference, the declaration's own signature against S.
    // A reached constraint failure is tested separately with its actual obligation.
    [Theory]
    [InlineData(FirstOf + "let f: (a: ref/i32, b: ref/i64) -> ref{a and b}/i32 = firstOf", "firstOf", "expected (a: ref/i32, b: ref/i64) -> ref/i32, found (T, ref/i32) -> T")]

    // A slot no position binds is no substituted signature, whether or not its contract would fit (InternalInvariant_Kd and
    // UnprovenOriginContract_Kd before PLAN G490).
    [InlineData(Unbound + Caller + "(ref{q}/i32, ref{q}/i32) -> ref{q}/i32 = unbound\n    return 0", "unbound", "expected (ref/i32, ref/i32) -> ref/i32, found (ref/i32, ref/i32) -> ref/i32")]
    [InlineData(Unbound + Caller + "(ref{q}/i32, ref{q}/i32) -> ref{p}/i32 = unbound\n    return 0", "unbound", "expected (ref/i32, ref/i32) -> ref/i32, found (ref/i32, ref/i32) -> ref/i32")]
    public void ReferenceSlotFailuresAreTypeMismatches(string source, string reference, string label)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.TypeMismatch_Kd), error.Code);
        Assert.Equal((reference, label, (string?)null), (error.Text, error.Label, error.Note));
    }

    // SPEC 10.8, 15.4.4, 15.6.1 (PLAN G379 (b)): a written Type argument is kept and agrees with S in structure alone; at each place where it
    // omits an Origin it takes S's. Its Origins are judged after the selection, as a function without slots is (ctl-*): by the contract at the
    // reference (explicit-i), beside the Item's Owned part (expl-part2-i, expl-res-i: SPEC 7.7.4, 23.1.2). The argument of a container beside
    // the function's own slots is kept alike (contfix-*). Before, explicit-i, expl-part*, expl-res-*, expl-nest-v, contfix-* and inf-res2-v
    // were TypeMismatch_Kd at the reference. Guards: expl-omit-*, ctl-*, fn-two-*, never-*, mixed-i.
    [Theory]
    [InlineData("explicit-i", "func identity<T>(v: T) -> T => v@move\nfunc host() -> i32\n    let f: (ref/i32) -> ref/i32 = identity<ref{static}/i32>\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 3:35")]
    [InlineData("explicit-v", "func identity<T>(v: T) -> T => v@move\nfunc host() -> i32\n    let f: (ref{static}/i32) -> ref{static}/i32 = identity<ref{static}/i32>\n    return 0\npublic func main() => ()\n", "")]
    // A clause over such a slot adds no record of its own: T has no Type at which `T is Owned` could be asked.
    [InlineData("keep-owned-i", "func keep<T>(value: T) -> T\n    T is Owned\n    return value@move\nlet h: (ref/i32) -> ref/i32 = keep\n", "MissingOriginBinding_Kd 4:31")]
    [InlineData("first-owned-i", "func firstOf<T>(a: T, b: ref/i32) -> T\n    T is Owned\n    return a@move\nlet f: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = firstOf\n", "MissingOriginBinding_Kd 4:55")]
    [InlineData("expl-omit-i", "func idt<T>(v: T) -> i32 => 0\nfunc host() -> i32\n    let f: (ref/i32) -> i32 = idt<ref/i32>\n    return 0\npublic func main() => ()\n", "MissingOriginBinding_Kd 3:31")]
    [InlineData("expl-omit-v", "func idt<T>(v: T) -> i32 => 0\nfunc host(p: ref/i32) -> i32\n    p outlives static\n    let f: (ref{p}/i32) -> i32 = idt<ref/i32>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("expl-part-v", "func idt<T>(v: T) -> i32 => 0\nfunc host(w: ref{origin q}/ref{origin p}/i32) -> i32\n    p outlives static\n    q outlives static\n    let f: (ref{q}/ref{p}/i32) -> i32 = idt<ref/ref{static}/i32>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("expl-part-i", "func idt<T>(v: T) -> i32 => 0\nfunc host(w: ref{origin q}/ref{origin p}/i32) -> i32\n    q outlives static\n    let f: (ref{q}/ref{p}/i32) -> i32 = idt<ref/ref{static}/i32>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("expl-part2-i", "func idt<T>(v: T) -> i32 => 0\nfunc host(w: ref{origin q}/ref{origin p}/i32) -> i32\n    let f: (ref{q}/ref{p}/i32) -> i32 = idt<ref/ref{static}/i32>\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 3:41")]
    [InlineData("expl-res-v", "func con<T>(a: ref/i32) -> Option<T> => .None\nfunc host() -> i32\n    let f: (ref/i32) -> Option<ref/i32> = con<ref{static}/i32>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("expl-res-i", "func con<T>(a: ref/i32) -> Option<T> => .None\nfunc host(p: ref/i32) -> i32\n    let f: (ref/i32) -> Option<ref{static}/i32> = con<ref{p}/i32>\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 3:51")]
    [InlineData("expl-nest-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc sk<T>(a: Sink<T>) -> i32 => 0\nfunc host() -> i32\n    let f: (Sink<ref/i32>) -> i32 = sk<ref{static}/i32>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("contfix-v", "struct Box<T>\n    public init() => ()\n    public func g<U>(a: T, b: U) -> i32 => 0\nfunc host(p: ref/i32) -> i32\n    p outlives static\n    let h: (ref{p}/i32, i32) -> i32 = Box<ref{static}/i32>.g\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("contfix-i", "struct Box<T>\n    public init() => ()\n    public func g<U>(a: T, b: U) -> i32 => 0\nfunc host(p: ref/i32) -> i32\n    let h: (ref{p}/i32, i32) -> i32 = Box<ref{static}/i32>.g\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 5:39")]
    [InlineData("inf-res2-v", "func fst<T>(a: ref/i32, b: T) -> T => b@move\nfunc host() -> i32\n    let f: (a: ref/i32, ref{static}/i32) -> ref{a}/i32 = fst<ref{static}/i32>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ctl-res-v", "func con(a: ref/i32) -> Option<ref{static}/i32> => .None\nfunc host() -> i32\n    let f: (ref/i32) -> Option<ref/i32> = con\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ctl-res-i", "func con(a: ref/i32) -> Option<ref/i32> => .None\nfunc host() -> i32\n    let f: (ref/i32) -> Option<ref{static}/i32> = con\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 3:51")]
    [InlineData("ctl-res2-v", "func fst(a: ref/i32, b: ref{static}/i32) -> ref{static}/i32 => b\nfunc host() -> i32\n    let f: (a: ref/i32, ref{static}/i32) -> ref{a}/i32 = fst\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ctl-nest-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc sk(a: Sink<ref{static}/i32>) -> i32 => 0\nfunc host() -> i32\n    let f: (Sink<ref/i32>) -> i32 = sk\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("fn-two-v", "func f<T>(a: T, b: T) -> i32 => 0\nfunc host() -> i32\n    let g: ((ref/i32) -> i32, (ref/i32) -> i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("fn-two-i", "func f<T>(a: T, b: T) -> i32 => 0\nfunc host() -> i32\n    let g: ((ref/i32) -> i32, (i32) -> i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "TypeMismatch_Kd 3:54")]
    [InlineData("never-in-i", "func f(a: i32) -> i32 => 0\nfunc host() -> i32\n    let g: (Never) -> i32 = f\n    return 0\npublic func main() => ()\n", "TypeMismatch_Kd 3:29")]
    [InlineData("never-two-v", "func run(g: (Never) -> i32, n: i32) -> i32 => 0\nfunc run(g: (i32) -> i32, n: i64) -> i32 => 1\nfunc f(a: i32) -> i32 => 0\nfunc f(a: string) -> i32 => 0\nfunc host() -> i32\n    return run(f, 1)\npublic func main() => ()\n", "")]
    [InlineData("mixed-i", "func f<T, U>(a: T, b: T, c: U) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (ref{p}/i32, ref{q}/i32, ref/i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "MissingOriginBinding_Kd 3:55")]
    public void AWrittenTypeArgumentAgreesInStructure(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1, 10.8, 15.3.6, 15.6.1 (PLAN G379 (b); the owner's O-1228 (A), O-1242 (A)): parts of S that bind one slot and differ in Origins alone drop no candidate, in either
    // order of S's parameters (ord1, ord2). No Constraint reads those Origins before the selection either: `T is not Owned` stands whatever the bindings are, so the reference
    // is ambiguous (nown-i, con-nown-*, cinown-*, x2con-*, pos-con-ord1-v), and `T is not U` is refuted for Types that differ in Origins alone, so the second `f` is selected
    // (idc-*, idq-*). Two spellings of one Function Type, which holds no Origin of the program, are one binding and Owned (two-*).
    // The selected one is judged after, at the use's Origins: at an invariant place its bindings are equal (slot-inv-eq-v) or its erasure fails by its
    // contract (one TypeMismatch_Kd before), and by nothing that the Item's argument is (SPEC 7.7.4; DECISIONS R7-M595); inf-res-i takes a per-call Origin of S.
    // Another candidate's slot is no limit of the selected one (meet-ng2-v).
    [Theory]
    [InlineData("nown-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:56")]
    [InlineData("cinown-ord1-i", "struct CI<A, B>\n    public let a: Option<A>\n    public let h: Option<(B) -> B>\n    public init()\n        self.a = .None\n        self.h = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: CI<ref{origin x}/U, ref{origin z}/U>, b: CI<ref{origin y}/V, ref{origin w}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    p outlives static\n    r outlives static\n    s outlives static\n    let g: (CI<ref{p}/i32, ref{r}/i32>, CI<ref{q}/i32, ref{s}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 15:78")]
    [InlineData("cinown-ord2-i", "struct CI<A, B>\n    public let a: Option<A>\n    public let h: Option<(B) -> B>\n    public init()\n        self.a = .None\n        self.h = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: CI<ref{origin x}/U, ref{origin z}/U>, b: CI<ref{origin y}/V, ref{origin w}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    p outlives static\n    r outlives static\n    s outlives static\n    let g: (CI<ref{q}/i32, ref{s}/i32>, CI<ref{p}/i32, ref{r}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 15:78")]
    [InlineData("cinown-v", "struct CI<A, B>\n    public let a: Option<A>\n    public let h: Option<(B) -> B>\n    public init()\n        self.a = .None\n        self.h = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: CI<ref{origin x}/U, ref{origin z}/U>, b: CI<ref{origin y}/V, ref{origin w}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    p outlives static\n    q outlives static\n    r outlives static\n    s outlives static\n    let g: (CI<ref{p}/i32, ref{r}/i32>, CI<ref{q}/i32, ref{s}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 16:78")]
    [InlineData("con-nown-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Sink<ref{origin x}/U>, b: Sink<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Sink<ref{p}/i32>, Sink<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:58")]
    [InlineData("con-nown-ord1-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Sink<ref{origin x}/U>, b: Sink<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Sink<ref{p}/i32>, Sink<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:58")]
    [InlineData("con-nown-ord2-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Sink<ref{origin x}/U>, b: Sink<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Sink<ref{q}/i32>, Sink<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:58")]
    [InlineData("slot-two-i", "func f<T>(v: (T, i32)) -> T => $abort(\"x\")\nfunc f<T>(v: (ref{origin a}/T, i32)) -> ref{static}/T\n    T is Owned\n    return $abort(\"x\")\nfunc host() -> i32\n    let g: ((ref/i32, i32)) -> ref{static}/i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 6:50")]
    [InlineData("slot-two-v", "func f<T>(v: (T, i32)) -> T => $abort(\"x\")\nfunc f<T>(v: (ref{origin a}/T, i32)) -> ref{static}/T\n    T is Owned\n    return $abort(\"x\")\nfunc host() -> i32\n    let g: ((i64, i32)) -> i64 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pend-inv-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 8:56 | UnprovenOriginContract_Kd 8:56")]
    [InlineData("pend-inv-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc f(a: Inv<ref{origin x}/i32>, b: Inv<ref{origin y}/i32>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pend-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc f(a: Inv<ref{origin x}/i32>, b: Inv<ref{origin y}/i32>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pend-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc f(a: Inv<ref{origin x}/i32>, b: Inv<ref{origin y}/i32>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Inv<ref{q}/i32>, Inv<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("slot-inv-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 6:56")]
    [InlineData("slot-inv-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32) -> i32\n    p outlives static\n    let g: (Inv<ref{p}/i32>, Inv<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("slot-inv-eq-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    q outlives static\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mix3-ord1-i", "struct SI<A, B>\n    public let g: Option<(A) -> i32>\n    public let h: Option<(B) -> B>\n    public init()\n        self.g = .None\n        self.h = .None\nfunc f<T>(a: T, b: T, c: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    let g: (SI<ref{p}/i32, ref{r}/i32>, SI<ref{q}/i32, ref{r}/i32>, SI<ref{p}/i32, ref{s}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 9:106")]
    [InlineData("mix3-ord2-i", "struct SI<A, B>\n    public let g: Option<(A) -> i32>\n    public let h: Option<(B) -> B>\n    public init()\n        self.g = .None\n        self.h = .None\nfunc f<T>(a: T, b: T, c: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    let g: (SI<ref{p}/i32, ref{r}/i32>, SI<ref{p}/i32, ref{s}/i32>, SI<ref{q}/i32, ref{r}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 9:106")]
    [InlineData("cie-i", "struct CI<A, B>\n    public let a: Option<A>\n    public let h: Option<(B) -> B>\n    public init()\n        self.a = .None\n        self.h = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(x: CI<ref{origin p}/i32, ref{origin r}/i32>, y: CI<ref{origin q}/i32, ref{origin s}/i32>) -> i32\n    p outlives static\n    r outlives static\n    return apply(f, x@move, y@move)\npublic func main() => ()\n", "UnprovenConstraint_Kd 14:18")]
    [InlineData("meet-ng2-i", "func f<T>(a: T, b: T) -> i32 => 0\nfunc f(a: Option<ref{static}/i32>, b: Option<ref{origin y}/i32>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Option<ref{p}/i32>, Option<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 4:62")]
    [InlineData("meet-ng2-v", "func f<T>(a: T, b: T) -> i32 => 0\nfunc f(a: Option<ref{origin x}/i32>, b: Option<ref{origin y}/i32>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Option<ref{p}/i32>, Option<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("inf-res-i", "func fst<T>(a: ref/i32, b: T) -> T => b@move\nfunc host() -> i32\n    let f: (ref/i32, ref/i32) -> ref{static}/i32 = fst\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 3:52")]
    [InlineData("con-ord1-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Sink<ref{p}/i32>, Sink<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("con-ord2-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Sink<ref{q}/i32>, Sink<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("con-own-ord1-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Sink<ref{p}/i32>, Sink<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("con-own-ord2-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Sink<ref{q}/i32>, Sink<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mixeq-ord1-v", "struct SI<A, B>\n    public let g: Option<(A) -> i32>\n    public let h: Option<(B) -> B>\n    public init()\n        self.g = .None\n        self.h = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    p outlives static\n    r outlives static\n    s outlives static\n    let g: (SI<ref{p}/i32, ref{r}/i32>, SI<ref{q}/i32, ref{s}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mixeq-ord2-v", "struct SI<A, B>\n    public let g: Option<(A) -> i32>\n    public let h: Option<(B) -> B>\n    public init()\n        self.g = .None\n        self.h = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    p outlives static\n    r outlives static\n    s outlives static\n    let g: (SI<ref{q}/i32, ref{s}/i32>, SI<ref{p}/i32, ref{r}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("x2con-ord1-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W, X>(a: (Sink<ref{origin x}/U>, Sink<ref{origin y}/V>), b: (Sink<ref{origin z}/W>, Sink<ref{origin w}/X>)) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: ((Sink<ref{p}/i32>, Sink<ref{q}/i32>), (Sink<ref{q}/i32>, Sink<ref{p}/i32>)) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:98")]
    [InlineData("x2con-mem-v", "struct SS<A, B>\n    public let g: Option<(A) -> i32>\n    public let h: Option<(B) -> i32>\n    public init()\n        self.g = .None\n        self.h = .None\nstruct M\n    public func f<T>(a: T, b: T) -> i32\n        T is not Owned\n        return 0\n    public func f<U, V, W, X>(a: SS<ref{origin x}/U, ref{origin y}/V>, b: SS<ref{origin z}/W, ref{origin w}/X>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (SS<ref{p}/i32, ref{q}/i32>, SS<ref{q}/i32, ref{p}/i32>) -> i32 = M.f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 14:78")]
    [InlineData("x2con-ctl-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W, X>(a: (Sink<ref{origin x}/U>, Sink<ref{origin y}/V>), b: (Sink<ref{origin z}/W>, Sink<ref{origin w}/X>)) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: ((Sink<ref{p}/i32>, Sink<ref{q}/i32>), (Sink<ref{q}/i32>, Sink<ref{p}/i32>)) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:98")]
    [InlineData("x2inv-ctl-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W, X>(a: (Inv<ref{origin x}/U>, Inv<ref{origin y}/V>), b: (Inv<ref{origin z}/W>, Inv<ref{origin w}/X>)) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: ((Inv<ref{p}/i32>, Inv<ref{q}/i32>), (Inv<ref{q}/i32>, Inv<ref{p}/i32>)) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:94")]
    [InlineData("idc-ord1-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Sink<ref{origin x}/A>, b: Sink<ref{origin y}/B>, c: Sink<ref{origin z}/C>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    q outlives p\n    let g: (Sink<ref{p}/i32>, Sink<ref{q}/i32>, Sink<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("idc-ord2-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Sink<ref{origin x}/A>, b: Sink<ref{origin y}/B>, c: Sink<ref{origin z}/C>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    q outlives p\n    let g: (Sink<ref{q}/i32>, Sink<ref{p}/i32>, Sink<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("idq-ord1-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Sink<ref{origin oa}/A>, b: Sink<ref{origin ob}/B>, c: Sink<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    let g: (Sink<ref{p}/i32>, Sink<ref{q}/i32>, Sink<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("two-nown-v", "func f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Option<U>, b: Option<V>) -> i32 => 1\nfunc host() -> i32\n    let g: (Option<(ref/i32) -> ref/i32>, Option<(ref/i32) -> ref/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("two-nown-F-v", "func apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Option<U>, b: Option<V>) -> i32 => 1\nfunc host(x: Option<(ref/i32) -> ref/i32>, y: Option<(ref/i32) -> ref/i32>) -> i32\n    return apply(f, x@move, y@move)\npublic func main() => ()\n", "")]
    [InlineData("two-spell-v", "func f<T>(a: T, b: T) -> i32 => 0\nfunc host() -> i32\n    let g: (Option<(ref/i32) -> i32>, Option<(ref/i32) -> i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pos-own-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: Sink<T>, b: Sink<T>) -> i32\n    T is Owned\n    return 0\nfunc host(q: ref/i32) -> i32\n    let g: (Sink<ref{static}/i32>, Sink<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pos-inv-eq-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    q outlives static\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pos-con-ord1-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: Sink<T>, b: Sink<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Sink<ref{origin x}/U>, b: Sink<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Sink<ref{p}/i32>, Sink<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:58")]
    public void BindingsOfOneSlotDecideNoSelection(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1, 15.3.6 (the owner's O-1183 (B), O-1228 (A), O-1242 (A)): an Origin that equalities bind to several Origins decides no selection, whether they are proven equal
    // or not and whatever the order of S's parameters: `T is not Owned` leaves both `f` (nown-*, x2inv-*, pos-inv-*, xs-own-i, reg*), and `T is not U` or `T is not Inv<V>` over
    // Types that differ in Origins alone is refuted, so the second `f` is selected (idn-*, ide-*, ct-*, xs-idn-i, idq2-*, nc3-*, meet-bound-i). Its own bindings are judged after the
    // selection: nown-one-i, one `f`, has the comparison's record and its clause's. A selected `T is Owned` is judged at the value that the names give (uniq-*, none-*), and
    // a Constraint that needs no Origin is judged as ever (copy-pq-v, other-reg-v).
    [Theory]
    [InlineData("nown-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:56")]
    [InlineData("nown-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Inv<ref{q}/i32>, Inv<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:56")]
    [InlineData("x2inv-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W, X>(a: (Inv<ref{origin x}/U>, Inv<ref{origin y}/V>), b: (Inv<ref{origin z}/W>, Inv<ref{origin w}/X>)) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: ((Inv<ref{p}/i32>, Inv<ref{q}/i32>), (Inv<ref{q}/i32>, Inv<ref{p}/i32>)) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:94")]
    [InlineData("pos-inv-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:56")]
    [InlineData("pos-inv-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Inv<ref{q}/i32>, Inv<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:56")]
    [InlineData("idn-ord1", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U, d: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D>(a: Inv<ref{origin x}/A>, b: Inv<ref{origin y}/B>, c: Inv<ref{origin z}/C>, d: Inv<ref{origin w}/D>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>, Inv<ref{r}/i32>, Inv<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("idn-ord2", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U, d: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D>(a: Inv<ref{origin x}/A>, b: Inv<ref{origin y}/B>, c: Inv<ref{origin z}/C>, d: Inv<ref{origin w}/D>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    let g: (Inv<ref{q}/i32>, Inv<ref{p}/i32>, Inv<ref{q}/i32>, Inv<ref{r}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ide-ord1", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    p outlives r\n    r outlives p\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>, Inv<ref{r}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ide-ord2", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    p outlives r\n    r outlives p\n    let g: (Inv<ref{q}/i32>, Inv<ref{p}/i32>, Inv<ref{r}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ct-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nstruct Box<V>\n    public init() => ()\n    public func f<T>(a: T, b: T) -> i32\n        T is not Inv<V>\n        return 0\n    public func f<A, B>(a: Inv<ref{origin x}/A>, b: Inv<ref{origin y}/B>) -> i32 => 1\nfunc host(x: Inv<ref{origin p}/i32>, y: Inv<ref{origin q}/i32>) -> i32\n    return apply(Box<ref{p}/i32>.f, x@move, y@move)\npublic func main() => ()\n", "")]
    [InlineData("ct-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nstruct Box<V>\n    public init() => ()\n    public func f<T>(a: T, b: T) -> i32\n        T is not Inv<V>\n        return 0\n    public func f<A, B>(a: Inv<ref{origin x}/A>, b: Inv<ref{origin y}/B>) -> i32 => 1\nfunc host(x: Inv<ref{origin p}/i32>, y: Inv<ref{origin q}/i32>) -> i32\n    return apply(Box<ref{p}/i32>.f, y@move, x@move)\npublic func main() => ()\n", "")]
    [InlineData("xs-own-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: U) -> i32\n    U is not Owned\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin x}/A>, b: Inv<ref{origin y}/B>, c: Option<ref{origin z}/C>) -> i32 => 1\nfunc host(p: ref/i32) -> i32\n    let g: (Inv<ref{static}/i32>, Inv<ref{p}/i32>, Option<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:81")]
    [InlineData("xs-idn-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, V>(a: Inv<T>, b: Inv<T>, c: U, d: V) -> i32\n    U is not V\n    return 0\nfunc f<A, B, C, D>(a: Inv<ref{origin x}/A>, b: Inv<ref{origin y}/B>, c: Option<ref{origin z}/C>, d: Option<ref{origin w}/D>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>, Option<ref{p}/i32>, Option<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("idq2-ord1-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U, d: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D>(a: Sink<ref{origin oa}/A>, b: Sink<ref{origin ob}/B>, c: Sink<ref{origin oc}/C>, d: Sink<ref{origin od}/D>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    let g: (Sink<ref{p}/i32>, Sink<ref{q}/i32>, Sink<ref{p}/i32>, Sink<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("idq2-ord2-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U, d: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D>(a: Sink<ref{origin oa}/A>, b: Sink<ref{origin ob}/B>, c: Sink<ref{origin oc}/C>, d: Sink<ref{origin od}/D>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    let g: (Sink<ref{p}/i32>, Sink<ref{q}/i32>, Sink<ref{q}/i32>, Sink<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("nc3-ord1-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: T, d: U, e: U, h: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D, E, G>(a: Sink<ref{origin oa}/A>, b: Sink<ref{origin ob}/B>, c: Sink<ref{origin oc}/C>, d: Sink<ref{origin od}/D>, e: Sink<ref{origin oe}/E>, h: Sink<ref{origin og}/G>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    p outlives r\n    let g: (Sink<ref{p}/i32>, Sink<ref{q}/i32>, Sink<ref{r}/i32>, Sink<ref{p}/i32>, Sink<ref{r}/i32>, Sink<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("meet-bound-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Sink<ref{origin oa}/A>, b: Sink<ref{origin ob}/B>, c: Sink<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Sink<ref{p}/i32>, Sink<ref{q}/i32>, Sink<ref{p and q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("reg1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W, X>(a: (Inv<ref{origin x}/U>, Inv<ref{origin y}/V>), b: (Inv<ref{origin z}/W>, Inv<ref{origin w}/X>)) -> i32 => 1\nfunc host(p: ref{static}/i32, q: ref/i32, r: ref/i32) -> i32\n    var v = p\n    var w = p\n    let g: ((Inv<ref{v}/i32>, Inv<ref{static}/i32>), (Inv<ref{r}/i32>, Inv<ref{static}/i32>)) -> i32 = f\n    v = p\n    w = p\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 11:104")]
    [InlineData("reg2-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W, X>(a: (Inv<ref{origin x}/U>, Inv<ref{origin y}/V>), b: (Inv<ref{origin z}/W>, Inv<ref{origin w}/X>)) -> i32 => 1\nfunc host(p: ref{static}/i32, q: ref/i32, r: ref/i32) -> i32\n    var v = p\n    var w = p\n    let g: ((Inv<ref{v}/i32>, Inv<ref{q}/i32>), (Inv<ref{r}/i32>, Inv<ref{w}/i32>)) -> i32 = f\n    v = p\n    w = p\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 11:94")]
    [InlineData("copy-pq-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Copy\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("other-reg-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    U is not Owned\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin x}/A>, b: Inv<ref{origin y}/B>, c: C) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>, i32) -> i32 = f\n    v = b\n    w = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("uniq-let-v", "func two<T>(a: uniq/T, b: uniq/T) -> i32\n    T is Owned\n    return 1\nfunc host(s: ref{static}/i32) -> i32\n    var x = s\n    var y = s\n    let g: (uniq/ref{x}/i32, uniq/ref{y}/i32) -> i32 = two\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("uniq-let-i", "func two<T>(a: uniq/T, b: uniq/T) -> i32\n    T is Owned\n    return 1\nfunc host(s: ref{static}/i32, q: ref/i32) -> i32\n    var x = s\n    var y = q\n    let g: (uniq/ref{x}/i32, uniq/ref{y}/i32) -> i32 = two\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 7:56")]
    [InlineData("uniq-S-v", "func apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc two<T>(a: uniq/T, b: uniq/T) -> i32\n    T is Owned\n    return 1\nfunc run(f: (uniq/ref{j}/i32, uniq/ref{k}/i32) -> i32, x: uniq/ref{origin j}/i32, y: uniq/ref{origin k}/i32) -> i32 => 0\nfunc host(s: ref{static}/i32) -> i32\n    var x = s\n    var y = s\n    return run(two, x@uniq, y@uniq)\npublic func main() => ()\n", "")]
    [InlineData("none-var-F-ord1", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc one<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is Owned\n    return 1\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc host(a: Inv<ref{static}/i32>) -> i32\n    var y = Inv<ref/i32>.init()\n    return apply(one, a@move, y@move)\npublic func main() => ()\n", "")]
    [InlineData("none-var-F-ord2", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc one<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is Owned\n    return 1\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc host(a: Inv<ref{static}/i32>) -> i32\n    var y = Inv<ref/i32>.init()\n    return apply(one, y@move, a@move)\npublic func main() => ()\n", "")]
    [InlineData("nown-one-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Inv<ref{q}/i32>, Inv<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 9:56 | UnsatisfiedConstraint_Kd 9:56")]
    public void AnOriginOfUnequalOriginsDecidesNoConstraint(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1, 10.8, 15.3.6 (PLAN G379 (b); the owner's O-1183 (B)): what the Constraints read of a slot is a function of the set of its bindings: every order of
    // S's parameters has one answer, the same records at the same place. `holder` puts them at an equality (Inv), an upper bound (Option) or a lower one (Sink); a set's
    // letters: s static, p p1, q q1 with q1 == p1, v and w `var` regions at static, m the meet (v and p1), n a region without a candidate, l one that leads on to
    // c1.s == p1. A `not` clause stands on the first of two `f`, neither better: `not Owned` asks Origins alone and drops none, so every set is ambiguous, and `T is not U`
    // is refuted for every set, since T and U differ in Origins alone (SPEC 10.1; the owner's O-1228 (A), O-1242 (A)). Any other clause stands on the one `f`.
    [Theory]
    [InlineData("Inv", "T is not Owned", "", "vs vw ns nv svw vp pq mp lp vl psv pqv")]
    [InlineData("Inv", "T is not U at p1", "pq mp np lp vp vs vw ns nv vl pqv", "")]
    [InlineData("Inv", "T is Owned", "vs vw ns", "pq")]
    [InlineData("Option", "T is not Owned", "", "vs vw ns nv vp pq mp vl np")]
    [InlineData("Option", "T is not U at p1", "vp pq mp np vl psv vs vw ns nv", "")]
    [InlineData("Sink", "T is not Owned", "", "vs ns psv vw vp pq mp lp vl nv")]
    [InlineData("Sink", "T is not U at p1", "vp pq mp np pqv vs vw ns nv psv", "")]
    [InlineData("Sink", "T is U at static", "vs", "vp pq")]
    public void TheConstraintsOfASlotReadItsBindingsAsASet(string holder, string clause, string accepted, string refused)
    {
        var wrong = new List<string>();
        foreach (var set in (accepted + " " + refused).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var records = Orders(set).Select(x => string.Join(" | ", DiagnosticCorpus.LocatedRecords(Bound(holder, x, clause)))).Distinct().ToArray();
            if (records.Length != 1 || (records[0] == string.Empty) != accepted.Split(' ').Contains(set))
            {
                wrong.Add(set + ": " + string.Join(" / ", records));
            }
        }

        Assert.Equal([], wrong);

        static IEnumerable<string> Orders(string set)
            => set.Length == 1 ? [set] : Enumerable.Range(0, set.Length).SelectMany(i => Orders(set.Remove(i, 1)).Select(x => set[i] + x));

        static string Bound(string holder, string set, string clause)
        {
            var other = clause.Split(" U at ") is [_, var at] ? at : null;
            var (type, bindings) = (clause.Split(" at ")[0], set.Select(x => $"{holder}<ref{{{Name(x)}}}/i32>").Append(other is null ? "i32" : $"Inv<ref{{{other}}}/i32>"));
            var (slots, parts) = (string.Join(", ", set.Select((_, i) => $"a{i}: {holder}<T>")), string.Join(", ", set.Select((_, i) => $"a{i}: {holder}<ref{{origin o{i}}}/A{i}>")));
            return "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\n" +
                "struct D {origin s}\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\n" +
                "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
                $"func f<T, U>({slots}, c: {(other is null ? "U" : "Inv<U>")}, n: i32) -> i32\n    {type}\n    return 0\n" +
                (clause.Contains(" not ") ? $"func f<{string.Join(", ", set.Select((_, i) => $"A{i}"))}, E, N>({parts}, c: {(other is null ? "E" : "Inv<ref{origin oc}/E>")}, n: N) -> i32\n    N is i32\n    return 1\n" : string.Empty) +
                "func host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, c: C{p1}) -> i32\n    q1 outlives p1\n    p1 outlives q1\n    var v = s\n    var w = s\n" +
                $"    var k: Option<D{{origin n}}> = .None\n    var j: Option<C{{origin x}}> = .Some(c@move)\n    let g: ({string.Join(", ", bindings)}, i32) -> i32 = f\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n";
        }

        static string Name(char entry) => entry switch { 's' => "static", 'p' => "p1", 'q' => "q1", 'm' => "v and p1", 'n' => "n", 'l' => "x", _ => entry.ToString() };
    }

    // SPEC 10.1, 10.4, 15.3.6 (PLAN G379 (b); the owner's O-1228 (A), O-1242 (A)): a region of the body that has no answer yet decides no selection, so nothing is asked again when the
    // body is bound but what the selected function owes. `T is not U` over Types that differ in Origins alone is refuted (renT-*, endC-not*, idreg-*, qsf-*, qcyc-*, ini-*); `T is U` holds
    // so, and the function is better than none with slots beside it (endC-*: ambiguous) and worse than one without (endN-*); `T is not Owned` leaves every function
    // (lost-*, meet-nown-i, enc-nown-*, qout-*: ambiguous, also as an outer selection's candidate). A clause that no Origin answers is read as ever (query*, cb-*).
    // An id's end (-v, -i) is its label under the rule before, when an Origin could choose.
    [Theory]
    [InlineData("renT-eq-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    var v = s\n    let g: (Inv<ref{v}/i32>, Inv<ref{q1}/i32>, Inv<ref{q1}/i32>) -> i32 = f\n    v = q\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("renT-eq-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    var v = s\n    let g: (Inv<ref{q1}/i32>, Inv<ref{v}/i32>, Inv<ref{q1}/i32>) -> i32 = f\n    v = q\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("renT-equ-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    var v = s\n    let g: (Inv<ref{v}/i32>, Inv<ref{q1}/i32>, Inv<ref{v}/i32>) -> i32 = f\n    v = q\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("renT-uniq-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    var v = s\n    var w = q\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    v = w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("renT-cross-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    var v = p\n    var w = q\n    let g: (Inv<ref{w}/i32>, Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    v = q\n    w = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("renT-ctl-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    var v = s\n    let g: (Inv<ref{v}/i32>, Inv<ref{q1}/i32>, Inv<ref{q1}/i32>) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("renT-ctl-ord2-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    var v = s\n    let g: (Inv<ref{q1}/i32>, Inv<ref{v}/i32>, Inv<ref{q1}/i32>) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("endC-not-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: A, b: B, c: C) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32) -> i32\n    var v = s\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{q1}/i32>.init()\n    let z = Inv<ref{q1}/i32>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main() => ()\n", "")]
    [InlineData("endC-notv-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: A, b: B, c: C) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32) -> i32\n    var v = s\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{q1}/i32>.init()\n    let z = Inv<ref{v}/i32>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main() => ()\n", "")]
    [InlineData("endN-late", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f(a: Inv<ref{origin oa}/i32>, b: Inv<ref{origin ob}/i32>, c: Inv<ref{origin oc}/i32>) -> i32 => 2\nfunc host(s: ref{origin s1}/i32, q: ref{origin q1}/i32) -> i32\n    s1 outlives q1\n    var v = s\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{q1}/i32>.init()\n    let z = Inv<ref{v}/i32>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "")]
    [InlineData("endN-q", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f(a: Inv<ref{origin oa}/i32>, b: Inv<ref{origin ob}/i32>, c: Inv<ref{origin oc}/i32>) -> i32 => 2\nfunc host(s: ref{origin s1}/i32, q: ref{origin q1}/i32) -> i32\n    s1 outlives q1\n    var v = q\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{q1}/i32>.init()\n    let z = Inv<ref{v}/i32>.init()\n    let r = apply(f, x@move, y@move, z@move)\n\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "")]
    [InlineData("endN-own", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is Owned\n    return 1\nfunc f(a: Inv<ref{origin oa}/i32>, b: Inv<ref{origin ob}/i32>, c: Inv<ref{origin oc}/i32>) -> i32 => 2\nfunc host(s: ref{origin s1}/i32, q: ref{origin q1}/i32) -> i32\n    s1 outlives q1\n    var v = s\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{q1}/i32>.init()\n    let z = Inv<ref{v}/i32>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "")]
    [InlineData("endN-named", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f(a: Inv<ref{origin oa}/i32>, b: Inv<ref{origin ob}/i32>, c: Inv<ref{origin oc}/i32>) -> i32 => 2\nfunc host(s: ref{origin s1}/i32, q: ref{origin q1}/i32) -> i32\n    s1 outlives q1\n    var v = s\n    let x = Inv<ref{q1}/i32>.init()\n    let y = Inv<ref{q1}/i32>.init()\n    let z = Inv<ref{q1}/i32>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "")]
    [InlineData("endC-late", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f<A, B, C>(a: A, b: B, c: C) -> i32 => 2\nfunc host(s: ref{origin s1}/i32, q: ref{origin q1}/i32) -> i32\n    s1 outlives q1\n    var v = s\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{q1}/i32>.init()\n    let z = Inv<ref{v}/i32>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "AmbiguousBinding_Kd 17:19")]
    [InlineData("endC-q", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f<A, B, C>(a: A, b: B, c: C) -> i32 => 2\nfunc host(s: ref{origin s1}/i32, q: ref{origin q1}/i32) -> i32\n    s1 outlives q1\n    var v = q\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{q1}/i32>.init()\n    let z = Inv<ref{v}/i32>.init()\n    let r = apply(f, x@move, y@move, z@move)\n\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "AmbiguousBinding_Kd 17:19")]
    [InlineData("endC-let", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f<A, B, C>(a: A, b: B, c: C) -> i32 => 2\nfunc host(s: ref{origin s1}/i32, q: ref{origin q1}/i32) -> i32\n    s1 outlives q1\n    let v = q\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{q1}/i32>.init()\n    let z = Inv<ref{v}/i32>.init()\n    let r = apply(f, x@move, y@move, z@move)\n\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "AmbiguousBinding_Kd 17:19")]
    [InlineData("endC-named", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f<A, B, C>(a: A, b: B, c: C) -> i32 => 2\nfunc host(s: ref{origin s1}/i32, q: ref{origin q1}/i32) -> i32\n    s1 outlives q1\n    var v = s\n    let x = Inv<ref{q1}/i32>.init()\n    let y = Inv<ref{q1}/i32>.init()\n    let z = Inv<ref{q1}/i32>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "AmbiguousBinding_Kd 17:19")]
    [InlineData("lost-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<U>) -> i32\n    T is not Owned\n    return 0\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(s: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    v = s\n    w = b\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 14:56")]
    [InlineData("lost-ord2-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 2\nfunc f<T, U>(a: Inv<T>, b: Inv<U>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(s: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    v = s\n    w = b\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 14:56")]
    [InlineData("lost-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<U>) -> i32\n    T is not Owned\n    return 0\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(s: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 14:56")]
    [InlineData("idreg-vp-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var v = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{p1}/i32>, Inv<ref{p1}/i32>) -> i32 = f\n    v = q\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("idreg-pv-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var v = p\n    let g: (Inv<ref{p1}/i32>, Inv<ref{v}/i32>, Inv<ref{p1}/i32>) -> i32 = f\n    v = q\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("meet-nown-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, c: bool, b: ref{origin b1}/i32) -> i32\n    p1 outlives static\n    var v = s\n    let x = if c => v else => p\n    let g: (Inv<ref{static}/i32>, Inv<ref{x}/i32>) -> i32 = f\n    v = b\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 12:61")]
    [InlineData("enc-nown-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(s: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let c = func () -> i32\n        let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n        return 0\n    v = s\n    w = s\n    return c()\npublic func main() => ()\n", "AmbiguousBinding_Kd 12:60")]
    [InlineData("enc-nown-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(s: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let c = func () -> i32\n        let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n        return 0\n    v = s\n    w = b\n    return c()\npublic func main() => ()\n", "AmbiguousBinding_Kd 12:60")]
    [InlineData("query2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: U) -> i32\n    U is Option<i32>\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: C) -> i32\n    C is i32\n    return 1\nfunc run<X, Y>(h: (X, Y, i32) -> i32, x: X, y: Y) -> i32 => 0\nfunc run<X, Y>(h: (X, Y, bool) -> i32, x: X, y: Y) -> i32 => 1\nfunc host(s: ref{static}/i32) -> i32\n    var v = s\n    var w = s\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{w}/i32>.init()\n    let r = run(f, x@move, y@move)\n    v = s\n    w = s\n    return r\npublic func main() => ()\n", "")]
    [InlineData("query4-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: U) -> i32\n    T is Option<i32>\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: C) -> i32\n    C is i32\n    return 1\nfunc run<X, Y>(h: (X, Y, i32) -> i32, x: X, y: Y) -> i32 => 0\nfunc run<X, Y>(h: (X, Y, bool) -> i32, x: X, y: Y) -> i32 => 1\nfunc host(s: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{w}/i32>.init()\n    let r = run(f, x@move, y@move)\n    v = s\n    w = s\n    return r\npublic func main() => ()\n", "")]
    [InlineData("query5-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: U) -> i32\n    U is Option<i32>\n    T is Owned\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: C) -> i32\n    C is i32\n    return 1\nfunc run<X, Y>(h: (X, Y, i32) -> i32, x: X, y: Y) -> i32 => 0\nfunc run<X, Y>(h: (X, Y, bool) -> i32, x: X, y: Y) -> i32 => 1\nfunc host(s: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{w}/i32>.init()\n    let r = run(f, x@move, y@move)\n    v = s\n    w = s\n    return r\npublic func main() => ()\n", "")]
    [InlineData("qout-inv-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T>(a: T, b: T, c: bool) -> i32\n    T is not Owned\n    return 0\nfunc f<A, B>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: i32) -> i32 => 1\nfunc run<X, Y>(h: (X, Y, i32) -> i32, x: X, y: Y) -> i32 => 0\nfunc run<X, Y>(h: (X, Y, bool) -> i32, x: X, y: Y) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{w}/i32>.init()\n    let r = run(f, x@move, y@move)\n    v = s\n    w = s\n    return r\npublic func main() => ()\n", "AmbiguousBinding_Kd 18:13")]
    [InlineData("qout-own-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>, c: bool) -> i32\n    T is not Owned\n    return 0\nfunc f<A, B>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: i32) -> i32 => 1\nfunc run<X, Y>(h: (X, Y, i32) -> i32, x: X, y: Y) -> i32 => 0\nfunc run<X, Y>(h: (X, Y, bool) -> i32, x: X, y: Y) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{w}/i32>.init()\n    let r = run(f, x@move, y@move)\n    v = s\n    w = b\n    return r\npublic func main() => ()\n", "AmbiguousBinding_Kd 18:13")]
    [InlineData("qout-fix-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>, c: bool) -> i32\n    T is not Owned\n    return 0\nfunc f<A, B>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: i32) -> i32 => 1\nfunc run<X, Y>(h: (X, Y, i32) -> i32, x: X, y: Y) -> i32 => 0\nfunc run<X, Y>(h: (X, Y, bool) -> i32, x: X, y: Y) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let x = Inv<ref{v}/i32>.init()\n    let y = Inv<ref{static}/i32>.init()\n    let r = run(f, x@move, y@move)\n    v = b\n    return r\npublic func main() => ()\n", "AmbiguousBinding_Kd 18:13")]
    [InlineData("qsf-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, N>(a: T, b: T, c: U, n: N) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>, n: N) -> i32\n    N is i32\n    return 1\nfunc run<X, Y, Z>(h: (X, Y, Z, i32) -> i32, x: X, y: Y, z: Z) -> i32 => 0\nfunc run<X, Y, Z>(h: (X, Y, Z, bool) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc host(s: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let a = Inv<ref{v}/i32>.init()\n    let e = Inv<ref{w}/i32>.init()\n    let d = Inv<ref{v}/i32>.init()\n    let y = run(f, a@move, e@move, d@move)\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("qsf-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, N>(a: T, b: T, c: U, n: N) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>, n: N) -> i32\n    N is i32\n    return 1\nfunc run<X, Y, Z>(h: (X, Y, Z, i32) -> i32, x: X, y: Y, z: Z) -> i32 => 0\nfunc run<X, Y, Z>(h: (X, Y, Z, bool) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc host(s: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let a = Inv<ref{w}/i32>.init()\n    let e = Inv<ref{v}/i32>.init()\n    let d = Inv<ref{v}/i32>.init()\n    let y = run(f, a@move, e@move, d@move)\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("qsf-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, N>(a: T, b: T, c: U, n: N) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>, n: N) -> i32\n    N is i32\n    return 1\nfunc run<X, Y, Z>(h: (X, Y, Z, i32) -> i32, x: X, y: Y, z: Z) -> i32 => 0\nfunc run<X, Y, Z>(h: (X, Y, Z, bool) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc host(s: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let a = Inv<ref{v}/i32>.init()\n    let e = Inv<ref{w}/i32>.init()\n    let d = Inv<ref{v}/i32>.init()\n    let y = run(f, a@move, e@move, d@move)\n    w = b\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("qcyc-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, N>(a: T, b: T, c: U, n: N) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>, n: N) -> i32\n    N is i32\n    return 1\nfunc run<X, Y, Z>(h: (X, Y, Z, i32) -> i32, x: X, y: Y, z: Z) -> i32 => 0\nfunc run<X, Y, Z>(h: (X, Y, Z, bool) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32) -> i32\n    var v = s\n    var w = v\n    v = w\n    let a = Inv<ref{v}/i32>.init()\n    let b = Inv<ref{w}/i32>.init()\n    let c = Inv<ref{v}/i32>.init()\n    let y = run(f, a@move, b@move, c@move)\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("qcyc-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, N>(a: T, b: T, c: U, n: N) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>, n: N) -> i32\n    N is i32\n    return 1\nfunc run<X, Y, Z>(h: (X, Y, Z, i32) -> i32, x: X, y: Y, z: Z) -> i32 => 0\nfunc run<X, Y, Z>(h: (X, Y, Z, bool) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32) -> i32\n    var v = s\n    var w = v\n    v = w\n    let a = Inv<ref{w}/i32>.init()\n    let b = Inv<ref{v}/i32>.init()\n    let c = Inv<ref{v}/i32>.init()\n    let y = run(f, a@move, b@move, c@move)\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("qcyc-w1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, N>(a: T, b: T, c: U, n: N) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>, n: N) -> i32\n    N is i32\n    return 1\nfunc run<X, Y, Z>(h: (X, Y, Z, i32) -> i32, x: X, y: Y, z: Z) -> i32 => 0\nfunc run<X, Y, Z>(h: (X, Y, Z, bool) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32) -> i32\n    var v = s\n    var w = v\n    v = w\n    let a = Inv<ref{v}/i32>.init()\n    let b = Inv<ref{w}/i32>.init()\n    let c = Inv<ref{w}/i32>.init()\n    let y = run(f, a@move, b@move, c@move)\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("cb-apply-v", "func call<F, X>(f: F, x: X) -> i32\n    F is Callable<(X) -> i32>\n    return 0\nfunc h(x: ref/i32) -> i32 => 0\nfunc apply<G, A, B>(g: G, a: A, b: B) -> i32\n    G is Callable<(A, B) -> i32>\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32) -> i32\n    var v = p\n    let k: (ref{v}/i32) -> i32 = h\n    let y = apply(call, k@move, v)\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("cb-ref-v", "func call<F, X>(f: F, x: X) -> i32\n    F is Callable<(X) -> i32>\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32) -> i32\n    var v = s\n    let g: ((ref{v}/i32) -> i32, ref{v}/i32) -> i32 = call\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-ann-a-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    let g: (Inv<ref{q1}/i32>, Inv<ref/i32>, Inv<ref{q1}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-let-a-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    let r = apply(f, Inv<ref{q1}/i32>.init(), Inv<ref/i32>.init(), Inv<ref{q1}/i32>.init())\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-let-b-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    let r = apply(f, Inv<ref/i32>.init(), Inv<ref{q1}/i32>.init(), Inv<ref{q1}/i32>.init())\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-let-a-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    let r = apply(f, Inv<ref{q1}/i32>.init(), Inv<ref/i32>.init(), Inv<ref{static}/i32>.init())\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-let-b-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    let r = apply(f, Inv<ref/i32>.init(), Inv<ref{q1}/i32>.init(), Inv<ref{static}/i32>.init())\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-var-a-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    var r = apply(f, Inv<ref{q1}/i32>.init(), Inv<ref/i32>.init(), Inv<ref{q1}/i32>.init())\n    r = 2\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-if-b-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    let r = if c => apply(f, Inv<ref/i32>.init(), Inv<ref{q1}/i32>.init(), Inv<ref{q1}/i32>.init()) else => 1\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-nest-a-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    let r = id(apply(f, Inv<ref{q1}/i32>.init(), Inv<ref/i32>.init(), Inv<ref{q1}/i32>.init()))\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-nest-b-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    let r = id(apply(f, Inv<ref/i32>.init(), Inv<ref{q1}/i32>.init(), Inv<ref{static}/i32>.init()))\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-lat-a-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    var r = snd(f, Inv<ref{q1}/i32>.init(), Inv<ref/i32>.init(), Inv<ref{q1}/i32>.init())\n    r = Inv<ref{q1}/i32>.init()\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-lat-a-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    var r = snd(f, Inv<ref{q1}/i32>.init(), Inv<ref/i32>.init(), Inv<ref{q1}/i32>.init())\n    r = Inv<ref{b1}/i32>.init()\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-lat-b-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    var r = fst(f, Inv<ref/i32>.init(), Inv<ref{q1}/i32>.init(), Inv<ref{q1}/i32>.init())\n    r = Inv<ref{b1}/i32>.init()\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-o-let-a-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Option<T>, b: Option<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Option<ref{origin oa}/A>, b: Option<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    let r = apply(f, Option<ref{q1}/i32>.None, Option<ref/i32>.None, Inv<ref{q1}/i32>.init())\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-o-own-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Option<T>, b: Option<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Option<ref{origin oa}/A>, b: Option<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    var x = Option<ref/i32>.None\n    var r = snd(f, Option<ref{q1}/i32>.None, x@move, Inv<ref{q1}/i32>.init())\n    r = Option<ref{b1}/i32>.None\n    x = Option<ref{b1}/i32>.None\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-o-own-ord2-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Option<T>, b: Option<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Option<ref{origin oa}/A>, b: Option<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32, c: bool) -> i32\n    var x = Option<ref/i32>.None\n    var r = fst(f, x@move, Option<ref{q1}/i32>.None, Inv<ref{q1}/i32>.init())\n    r = Option<ref{b1}/i32>.None\n    x = Option<ref{b1}/i32>.None\n    return 0\npublic func main() => ()\n", "")]
    public void ACandidateOverAnOpenRegionIsDecidedAtTheEnd(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1, 15.3.6 (the owner's O-1228 (A), O-1242 (A)): whatever a binding gives its slot, a region, a meet, a lower bound, an Origin of some Semantics cases, two regions
    // without a candidate, a local Borrow, or several of these, a selection reads none of it: `T is not U` and `T is not Inv<U>` over Types that differ in Origins alone are refuted
    // and the other function is selected, and `T is not Owned` leaves both (meet-nown-*, dup-*, out3-*, low3-own-i, mw-*-not-i, s5b-*: ambiguous). A lone or selected function owes its
    // clause at the values that the bindings have (casef-two-only-i, mw-*-own-i, s5x-id-i). An id's end is its label under the rule before.
    [Theory]
    [InlineData("idreg-vp-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var v = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{p1}/i32>, Inv<ref{p1}/i32>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("idreg-vw-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>, Inv<ref{p1}/i32>) -> i32 = f\n    v = p\n    w = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("meet-nown-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, c: bool) -> i32\n    p1 outlives static\n    var v = s\n    let x = if c => v else => p\n    let g: (Inv<ref{x}/i32>, Inv<ref{static}/i32>) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 12:61")]
    [InlineData("meet-nown-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, c: bool) -> i32\n    p1 outlives static\n    var v = s\n    let x = if c => v else => p\n    let g: (Inv<ref{static}/i32>, Inv<ref{x}/i32>) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 12:61")]
    [InlineData("mixO-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not Inv<U>\n    return 0\nfunc f<A, B, C>(a: Inv<Option<ref{origin oa}/A>>, b: Inv<Option<ref{origin ob}/B>>, c: Option<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var v = p\n    let g: (Inv<Option<ref{v}/i32>>, Inv<Option<ref{p1}/i32>>, Option<ref{v}/i32>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mixO-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not Inv<U>\n    return 0\nfunc f<A, B, C>(a: Inv<Option<ref{origin oa}/A>>, b: Inv<Option<ref{origin ob}/B>>, c: Option<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var v = p\n    let g: (Inv<Option<ref{p1}/i32>>, Inv<Option<ref{v}/i32>>, Option<ref{v}/i32>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mixO-p-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not Inv<U>\n    return 0\nfunc f<A, B, C>(a: Inv<Option<ref{origin oa}/A>>, b: Inv<Option<ref{origin ob}/B>>, c: Option<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var v = p\n    let g: (Inv<Option<ref{v}/i32>>, Inv<Option<ref{p1}/i32>>, Option<ref{p1}/i32>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("boxn-s-pv-v-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Box<P>\n    public let g: Option<(P) -> P>\n    public init() => self.g = .None\n    public func h<T>(a: T, b: T) -> i32\n        T is not P\n        return 0\n    public func h<A, B>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    p1 outlives static\n    var v = p\n    let g: (Inv<ref{p1}/i32>, Inv<ref{v}/i32>) -> i32 = Box<Inv<ref{v}/i32>>.h\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("boxn-s-vp-p-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Box<P>\n    public let g: Option<(P) -> P>\n    public init() => self.g = .None\n    public func h<T>(a: T, b: T) -> i32\n        T is not P\n        return 0\n    public func h<A, B>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    p1 outlives static\n    var v = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{p1}/i32>) -> i32 = Box<Inv<ref{p1}/i32>>.h\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("idch-1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var v = p\n    var w = v\n    let g: (Inv<ref{w}/i32>, Inv<ref{p1}/i32>, Inv<ref{p1}/i32>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("idcy-1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var v = p\n    var w = v\n    v = w\n    let g: (Inv<ref{w}/i32>, Inv<ref{p1}/i32>, Inv<ref{p1}/i32>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("casef-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: s{origin o}/W, y: Inv<s{o}/W>, z: Inv<s{o}/W>, y2: Inv<s{o}/W>) -> i32\n    s is owner or ref\n    W is Copy\n    var v = x\n    let a = wrap(v)\n    let t = apply(f, a@move, y@move, z@move)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("casef-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: s{origin o}/W, y: Inv<s{o}/W>, z: Inv<s{o}/W>, y2: Inv<s{o}/W>) -> i32\n    s is owner or ref\n    W is Copy\n    var v = x\n    let a = wrap(v)\n    let t = apply(f, y@move, a@move, z@move)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("casef-two-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: s{origin o}/W, q: s{origin p}/W, y: Inv<s{p}/W>, z: Inv<s{p}/W>, y2: Inv<s{p}/W>) -> i32\n    o outlives p\n    s is owner or ref\n    W is Copy\n    var v = x\n    v = q\n    let a = wrap(v)\n    let t = apply(f, a@move, y@move, z@move)\n    return 0\npublic func main() => ()", "")]
    [InlineData("casef-two-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: s{origin o}/W, q: s{origin p}/W, y: Inv<s{p}/W>, z: Inv<s{p}/W>, y2: Inv<s{p}/W>) -> i32\n    o outlives p\n    s is owner or ref\n    W is Copy\n    var v = x\n    v = q\n    let a = wrap(v)\n    let t = apply(f, y@move, a@move, z@move)\n    return 0\npublic func main() => ()", "")]
    [InlineData("casef-two-only-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc host<s/W>(x: s{origin o}/W, q: s{origin p}/W, y: Inv<s{p}/W>, z: Inv<s{p}/W>, y2: Inv<s{p}/W>) -> i32\n    o outlives p\n    s is owner or ref\n    W is Copy\n    var v = x\n    v = q\n    let a = wrap(v)\n    let t = apply(f, a@move, y@move, z@move)\n    return 0\npublic func main() => ()", "UnsatisfiedConstraint_Kd 18:19")]
    [InlineData("casef-prem-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: ref{origin o}/i32, q: ref{origin p}/i32, k: s{p}/ref{o}/i32, y: Inv<ref{o and p}/i32>, z: Inv<ref{o and p}/i32>) -> i32\n    s is owner or ref\n    var v = x\n    v = q\n    let a = wrap(v)\n    let t = apply(f, a@move, y@move, z@move)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("casef-prem-inner-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: ref{origin o}/i32, q: ref{origin p}/i32, k: s{p}/ref{o}/i32, y: Inv<ref{o and p}/i32>, z: Inv<ref{o and p}/i32>) -> i32\n    s is owner or ref\n    W is Copy\n    var v = x\n    v = q\n    let h = func [v, y@move, z@move] () -> i32\n        let a = wrap(v)\n        return apply(f, a@move, y@move, z@move)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("casef-part-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc pick0<s/T>(a: s{origin c}/T) -> Option<ref{c}/i32>\n    s is owner or ref\n    return .None\nfunc mt(a: Option<ref{origin a1}/i32>, b: ref{origin b1}/i32) -> Inv<ref{a1 and b1}/i32> => Inv<ref{a1 and b1}/i32>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: s{origin o}/W, q: ref{origin p}/i32, y: Inv<ref{p}/i32>, z: Inv<ref{p}/i32>) -> i32\n    o outlives p\n    s is owner or ref\n    W is Copy\n    var e = pick0(x)\n    let a = mt(e, q)\n    let t = apply(f, a@move, y@move, z@move)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("lowr-ord1-v", "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(c: C{origin p1}, p: ref{origin p2}/i32, q: ref{origin q1}/i32) -> i32\n    q1 outlives p1\n    var k: Option<C{origin x}> = .Some(c@move)\n    let e: Option<ref{x}/ref{q1}/i32> = .None\n    let g: (Inv<ref{p1}/i32>, Inv<ref{x}/i32>, Inv<ref{p1}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("lowr0-ord2-v", "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(c: C{origin p1}, p: ref{origin p2}/i32, q: ref{origin q1}/i32) -> i32\n    q1 outlives p1\n    var k: Option<C{origin x}> = .Some(c@move)\n    let g: (Inv<ref{x}/i32>, Inv<ref{p1}/i32>, Inv<ref{p1}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("dup-option-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: Option<T>, b: Inv<T>, c: Option<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W>(a: Option<ref{origin x}/U>, b: Inv<ref{origin y}/V>, c: Option<ref{origin z}/W>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    let g: (Option<ref{static}/i32>, Inv<ref{static}/i32>, Option<ref{q1}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 12:90")]
    [InlineData("dup-sink-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: Sink<T>, b: Inv<T>, c: Sink<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W>(a: Sink<ref{origin x}/U>, b: Inv<ref{origin y}/V>, c: Sink<ref{origin z}/W>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    let g: (Sink<ref{p1}/i32>, Inv<ref{p1}/i32>, Sink<ref{static}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 12:82")]
    [InlineData("out3-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T, c: T) -> i32\n    T is not Owned\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32) -> i32\n    var v = s\n    let g: (Inv<ref{static}/ref{v}/i32>, Inv<ref{static}/ref{static}/i32>, Inv<ref{p1}/ref{static}/i32>) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:115")]
    [InlineData("lowk-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nstruct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc f<T, U>(a: Sink<T>, b: Sink<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, E>(a: Sink<ref{origin oa}/A>, b: Sink<ref{origin ob}/B>, c: Inv<ref{origin oc}/E>) -> i32 => 1\nfunc host(c: C{origin q1}, p: ref{origin p1}/i32) -> i32\n    q1 outlives p1\n    var k: Option<C{origin x}> = .Some(c@move)\n    let g: (Sink<ref{x}/i32>, Sink<ref{p1}/i32>, Inv<ref{p1}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("lowm-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: Sink<T>, b: Sink<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, E>(a: Sink<ref{origin oa}/A>, b: Sink<ref{origin ob}/B>, c: Inv<ref{origin oc}/E>) -> i32 => 1\nfunc host(s: ref{static}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    let w: ref{b1}/i32 = v\n    let g: (Sink<ref{v}/i32>, Sink<ref{q1}/i32>, Inv<ref{q1}/i32>) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("lowu-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Sink<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Sink<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = s\n    let g: (Inv<ref{static}/i32>, Inv<ref{w}/i32>, Sink<ref{v}/i32>) -> i32 = f\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("low3-own-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: Sink<T>, b: Sink<T>, c: Inv<U>) -> i32\n    T is not Owned\n    return 0\nfunc f<A, B, C>(a: Sink<ref{origin oa}/A>, b: Sink<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = p\n    let g: (Sink<ref{v}/i32>, Sink<ref{w}/i32>, Inv<ref{static}/i32>) -> i32 = f\n    v = s\n    w = p\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 14:80")]
    [InlineData("low3-ids-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: Sink<T>, b: Sink<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Sink<ref{origin oa}/A>, b: Sink<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, b: ref{origin b1}/i32) -> i32\n    var v = s\n    var w = p\n    let g: (Sink<ref{v}/i32>, Sink<ref{w}/i32>, Inv<ref{static}/i32>) -> i32 = f\n    v = s\n    w = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mw-e-own-i", "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, n: i32) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var j: Option<D{origin x}> = .None\n    let g: (Inv<ref{x and static}/i32>, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 12:55")]
    [InlineData("mw-e-not-i", "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, n: i32) -> i32\n    T is not Owned\n    return 0\nfunc f<U, N>(a: Inv<U>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var j: Option<D{origin x}> = .None\n    let g: (Inv<ref{x and static}/i32>, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 15:55")]
    [InlineData("mw-e-id-i", "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A, B, N>(a: Inv<A>, c: Inv<B>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    p1 outlives static\n    var j: Option<D{origin x}> = .None\n    let g: (Inv<ref{x and p1}/i32>, Inv<ref{p1}/i32>, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mw-d-own-i", "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: Sink<T>, n: i32) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var j: Option<D{origin x}> = .None\n    let g: (Sink<ref{x and static}/i32>, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 15:56")]
    [InlineData("mw-d-not-i", "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: Sink<T>, n: i32) -> i32\n    T is not Owned\n    return 0\nfunc f<U, N>(a: Sink<U>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var j: Option<D{origin x}> = .None\n    let g: (Sink<ref{x and static}/i32>, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 18:56")]
    [InlineData("s5x-id-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc two<s/T>(a: s{origin r}/T, b: ref{r}/i32) -> Inv<ref{r}/i32>\n    s is owner or ref\n    T is Owned\n    return Inv<ref{r}/i32>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<U>) -> i32\n    T is U\n    return 0\nfunc host<s/W>(x: s{origin o}/W, q: ref{static}/i32, w: Inv<ref{static}/i32>) -> i32\n    s is owner or ref\n    W is Owned\n    let z = two(x@move, q)\n    let y = apply(f, z@move, w@move)\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 18:19")]
    [InlineData("s5b-ref-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<U>, b: Inv<V>) -> i32 => 1\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc host<s/W>(x: s{origin o}/W, y: Inv<s{static}/W>) -> i32\n    s is ref or uniq\n    W is Owned\n    var v = x@move\n    let z = wrap(v@move)\n    let y2 = apply(f, z@move, y@move)\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 17:20")]
    [InlineData("noccyc-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct D {origin s}\n    public let v: ref{s}/i32\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32) -> i32\n    var j: Option<D{origin x}> = .None\n    var k: Option<D{origin y}> = .None\n    let g: (Inv<ref{x}/i32>, Inv<ref{y}/i32>, Inv<ref{y}/i32>) -> i32 = f\n    j = k@move\n    k = j@move\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("noccyc-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct D {origin s}\n    public let v: ref{s}/i32\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32) -> i32\n    var j: Option<D{origin x}> = .None\n    var k: Option<D{origin y}> = .None\n    let g: (Inv<ref{y}/i32>, Inv<ref{x}/i32>, Inv<ref{y}/i32>) -> i32 = f\n    j = k@move\n    k = j@move\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("noccyc-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct D {origin s}\n    public let v: ref{s}/i32\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32) -> i32\n    var j: Option<D{origin x}> = .None\n    var k: Option<D{origin y}> = .None\n    let g: (Inv<ref{x}/i32>, Inv<ref{y}/i32>, Inv<ref{y}/i32>) -> i32 = f\n    j = k@move\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("eqid-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    p1 outlives q1\n    q1 outlives p1\n    let g: (Inv<ref{p1}/i32>, Inv<ref{q1}/i32>, Inv<ref{q1}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("eqid-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    p1 outlives q1\n    q1 outlives p1\n    let g: (Inv<ref{q1}/i32>, Inv<ref{p1}/i32>, Inv<ref{q1}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("noceq-ord1-v", "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var j: Option<D{origin x}> = .None\n    var k: Option<D{origin y}> = .None\n    let e0: Option<ref{y}/ref{x}/i32> = .None\n    let e1: Option<ref{x}/ref{y}/i32> = .None\n    let g: (Inv<ref{x}/i32>, Inv<ref{y}/i32>, Inv<ref{y}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("noceq-ord2-v", "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var j: Option<D{origin x}> = .None\n    var k: Option<D{origin y}> = .None\n    let e0: Option<ref{y}/ref{x}/i32> = .None\n    let e1: Option<ref{x}/ref{y}/i32> = .None\n    let g: (Inv<ref{y}/i32>, Inv<ref{x}/i32>, Inv<ref{y}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pbqr-be", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, u: ref{origin u1}/i32, c: bool) -> i32\n    p1 outlives q1\n    u1 outlives q1\n    q1 outlives u1\n    let i: i32 = 3\n    let j: i32 = 4\n    let b = i@ref\n    let d = j@ref\n    let e = if c => b else => q\n    let r = apply(f, wrap(b), wrap(e), wrap(b))\n    return r\npublic func main() => ()\n", "")]
    [InlineData("pbqr-eb", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>) -> i32 => 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32, u: ref{origin u1}/i32, c: bool) -> i32\n    p1 outlives q1\n    u1 outlives q1\n    q1 outlives u1\n    let i: i32 = 3\n    let j: i32 = 4\n    let b = i@ref\n    let d = j@ref\n    let e = if c => b else => q\n    let r = apply(f, wrap(e), wrap(b), wrap(b))\n    return r\npublic func main() => ()\n", "")]
    public void EachBindingOfASlotGivesItsValue(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1 (the owner's O-1242 (A)): `is Owned` and `is not Owned` ask Origins alone, so no candidate falls by either before the selection, on a slot that S binds one
    // Type to, on the second of two slots bound apart, or beside a `T` over two Origins as over one: `types` as given and with every `q` or `w` of `T` the other Origin
    // (`alone`). The first function takes every S and neither is better, so the reference is ambiguous, and as an argument leaves the call no candidate.
    [Theory]
    [InlineData("T T U", "U is not Owned", "Con<p>;Con<q>;Inv<v>", "Con<p>;Con<p>;Inv<v>")]
    [InlineData("T T U", "U is not Owned", "Con<v>;Con<q>;Inv<v>", "Con<v>;Con<v>;Inv<v>")]
    [InlineData("U T T", "U is not Owned", "Inv<v>;Con<v>;Con<q>", "Inv<v>;Con<v>;Con<v>")]
    [InlineData("T T U", "U is not Owned", "Inv<v>;Inv<w>;Inv<v>", "Inv<v>;Inv<v>;Inv<v>")]
    [InlineData("T T U", "U is not Owned", "Inv<Inv<v>>;Inv<Inv<w>>;Inv<Inv<v>>", "Inv<Inv<v>>;Inv<Inv<v>>;Inv<Inv<v>>")]
    [InlineData("T T U", "U is not Owned", "Con<p>;Con<q>;Inv<x>", "Con<p>;Con<p>;Inv<x>")]
    [InlineData("T T U", "U is not Owned", "Con<p>;Con<q>;Inv<q>", "Con<p>;Con<p>;Inv<q>")]
    [InlineData("T T U", "U is Owned", "Con<p>;Con<q>;Inv<v>", "Con<p>;Con<p>;Inv<v>")]
    [InlineData("T T U", "U is Owned", "Con<v>;Con<q>;Inv<q>", "Con<v>;Con<v>;Inv<q>")]
    [InlineData("T T U U", "U is not Owned", "Con<p>;Con<q>;Cov<v>;Cov<w>", "Con<p>;Con<p>;Cov<v>;Cov<w>")]
    [InlineData("T T U U", "U is not Owned", "Con<p>;Con<q>;Cov<v>;Cov<q>", "Con<p>;Con<p>;Cov<v>;Cov<q>")]
    public void ASlotBoundApartDecidesNoConstraintOfAnother(string slots, string clause, string types, string alone)
    {
        foreach (var parts in (string[])[types, alone])
        {
            Assert.Equal((parts, "f", "AmbiguousBinding_Kd"), (parts, "f", Codes(OverloadedReference(slots, clause, parts, false))));
            Assert.Equal((parts, "run(f)", "NoApplicableOverload_Kd"), (parts, "run(f)", Codes(OverloadedReference(slots, clause, parts, true))));
        }
    }

    // SPEC 10.1 (the owner's O-1228 (A)): a Constraint that names two slots, in any layer of its Type, reads Types that differ in Origins alone as one before the
    // selection, however it is written and wherever the slots stand: each `not` is refuted, so the other function is selected and owes nothing.
    [Theory]
    [InlineData("Inv<v>", "Inv<w>", "Inv<v>")]
    [InlineData("Inv<v>", "Inv<w>", "Inv<static>")]
    [InlineData("Inv<Inv<v>>", "Inv<Inv<w>>", "Inv<Inv<v>>")]
    [InlineData("Inv<v>", "Inv<w>", "Inv<q>")]
    [InlineData("Inv<Inv<v>>", "Inv<Inv<w>>", "Inv<Inv<q>>")]
    [InlineData("Inv<p>", "Inv<q>", "Inv<q>")]
    public void AConstraintReadsAllItsSlotsOneWay(string first, string second, string other)
    {
        foreach (var clause in (string[])["T is not U", "U is not T"])
        {
            foreach (var outer in (bool[])[false, true])
            {
                Assert.Equal((clause, outer, string.Empty), (clause, outer, Codes(OverloadedReference("T T U", clause, $"{first};{second};{other}", outer))));
                Assert.Equal((clause, outer, string.Empty), (clause, outer, Codes(OverloadedReference("U T T", clause, $"{other};{first};{second}", outer))));
            }
        }
    }

    // SPEC 10.1, 10.5.1 (the owner's O-1242 (A)): an outer selection of several candidates drops none by a Constraint that asks Origins alone, wherever U stands (at `v`,
    // whose candidate `static` refutes it, or at the input `p`): it stands beside `f(a: i32)` as the one without a Constraint does, whatever `T` is.
    [Theory]
    [InlineData("U is not Owned", "Inv<v>")]
    [InlineData("U is Owned", "Inv<p>")]
    [InlineData("", "Inv<v>")]
    public void AnOuterCandidateWithAnOriginConstraintStandsForASlotWithoutACommonType(string clause, string other)
        => Assert.Equal("AmbiguousBinding_Kd", Codes(OverloadedReference("T T U", clause, $"Inv<p>;Inv<static>;{other}", true)
            .Replace("func f<A, B, C>(a: Inv<ref{origin oa}/A>, b: Inv<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>)", "func f(a: i32)", StringComparison.Ordinal)
            .Replace("(a: Inv<T>, b: Inv<T>, c: Inv<U>)", "(a: T, b: T, c: U)", StringComparison.Ordinal)
            .Replace("func host(", "func run<A, B, C>(h: (i32) -> i32, a: A, b: B, c: C) -> i32 => 1\nfunc host(", StringComparison.Ordinal)));

    // The container of a member is one more slot: a region in it that waits for its answer decides no Constraint that names the function's own slot alone.
    [Theory]
    [InlineData("i32")]
    [InlineData("ref{v}/i32")]
    public void AContainerDecidesNoConstraintOfAnotherSlot(string container)
        => Assert.Equal("AmbiguousBinding_Kd", Codes(Wrappers + "struct Box<X>\n    public init() => ()\n    public func f<A, B>(a: Con<ref{origin oa}/A>, b: Con<ref{origin ob}/B>) -> i32 => 1\n" +
            "    public func f<T>(a: Con<T>, b: Con<T>) -> i32\n        T is Owned\n        return 0\nfunc host(s: ref{static}/i32, p: ref/i32, q: ref/i32) -> i32\n    var v = s\n" +
            $"    let r: (Con<ref{{p}}/i32>, Con<ref{{q}}/i32>) -> i32 = Box<{container}>.f\n    return 0\npublic func main() => ()\n"));

    // SPEC 15.3.4, 15.6.1, 7.7.4 (PLAN G379 (b)): the conditions that S's own inputs state are premises of the comparison with S alone. No Constraint that the selected function owes
    // over a slot whose bindings only they make one reads them (w3-own-ord1-i, w10-wp1-own-ord1-i), and not while a region has no answer yet (w6-reg-ord1-i, w16-gen-own-ord1-i).
    // A `T is not U` needs none of them: Types that differ in Origins alone are one while a function is chosen, so it is refuted and the other is selected (w2-cross-nU-er1-i,
    // w8-upx-ord1-i, w6-beside-not-i; SPEC 10.1, the owner's O-1228 (A)). The controls: the host proves the condition
    // (w3-own-host-v), nothing reads it (w3-free-v; w6-erase-ord1-v and three-ord1-w-v, whose Item holds nothing, SPEC 7.7.4, DECISIONS R7-M595), the argument
    // is written (w10-wst-own-ord1-v), or the region's end is `static` (w6-regs-ord1-v).
    [Theory]
    [InlineData("w3-own-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>, e: ref{origin y}/ref{origin x}/i32) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32) -> i32\n    let g: (Inv<ref{static}/i32>, Inv<ref{p1}/i32>, ref{static}/ref{p1}/i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 8:87")]
    [InlineData("w3-own-host-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>, e: ref{origin y}/ref{origin x}/i32) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32) -> i32\n    p1 outlives static\n    let g: (Inv<ref{static}/i32>, Inv<ref{p1}/i32>, ref{static}/ref{p1}/i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w2-cross-nU-er1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, e0: ref{origin eb0}/ref{origin ea0}/i32, e1: ref{origin eb1}/ref{origin ea1}/i32, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref{origin o0}/A0>, a1: Inv<ref{origin o1}/A1>, c: Inv<ref{origin oc}/C>, e0: ref{origin eb0}/ref{origin ea0}/i32, e1: ref{origin eb1}/ref{origin ea1}/i32, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    let g: (Inv<ref{p1}/i32>, Inv<ref{q1}/i32>, Inv<ref{q1}/i32>, ref{q1}/ref{p1}/i32, ref{p1}/ref{q1}/i32, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w8-upx-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: Option<T>, b: Option<T>, c: Inv<U>, e: ref{origin y}/ref{origin x}/i32, h: ref{origin w}/ref{origin z}/i32, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Option<ref{origin oa}/A>, b: Option<ref{origin ob}/B>, c: Inv<ref{origin oc}/C>, e: ref{origin y}/ref{origin x}/i32, h: ref{origin w}/ref{origin z}/i32, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    let g: (Option<ref{p1}/i32>, Option<ref{q1}/i32>, Inv<ref{q1}/i32>, ref{q1}/ref{p1}/i32, ref{p1}/ref{q1}/i32, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w6-beside-not-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, W>(a0: Inv<T>, a1: Inv<U>, a2: Inv<W>, a3: Inv<W>, e0: ref{origin y0}/ref{origin x0}/i32, e1: ref{origin y1}/ref{origin x1}/i32, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D, N>(a0: Inv<ref{origin o0}/A>, a1: Inv<ref{origin o1}/B>, a2: Inv<ref{origin o2}/C>, a3: Inv<ref{origin o3}/D>, e0: ref{origin y0}/ref{origin x0}/i32, e1: ref{origin y1}/ref{origin x1}/i32, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    let g: (Inv<ref{p1}/i32>, Inv<ref{q1}/i32>, Inv<ref{p1}/i32>, Inv<ref{q1}/i32>, ref{q1}/ref{p1}/i32, ref{p1}/ref{q1}/i32, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w6-erase-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a0: Inv<T>, a1: Inv<T>, e0: ref{origin y0}/ref{origin x0}/i32, n: i32) -> i32\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    let g: (Inv<ref{static}/i32>, Inv<ref{p1}/i32>, ref{static}/ref{p1}/i32, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w3-free-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f(a: Inv<ref{origin o1}/i32>, b: Inv<ref{origin o2}/i32>, e: ref{origin y}/ref{origin x}/i32) -> i32\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32) -> i32\n    let g: (Inv<ref{static}/i32>, Inv<ref{p1}/i32>, ref{static}/ref{p1}/i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w10-wp1-own-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>, e: ref{origin y}/ref{origin x}/i32) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    let g: (Inv<ref{static}/i32>, Inv<ref{p1}/i32>, ref{static}/ref{p1}/i32) -> i32 = f<ref{p1}/i32>\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 8:87")]
    [InlineData("w10-wst-own-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>, e: ref{origin y}/ref{origin x}/i32) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    let g: (Inv<ref{static}/i32>, Inv<ref{p1}/i32>, ref{static}/ref{p1}/i32) -> i32 = f<ref{static}/i32>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w6-reg-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a0: Inv<T>, a1: Inv<T>, e0: ref{origin y0}/ref{origin x0}/i32, n: i32) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var v = s\n    let g: (Inv<ref{static}/i32>, Inv<ref{v}/i32>, ref{static}/ref{v}/i32, i32) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 9:90")]
    [InlineData("w6-regs-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a0: Inv<T>, a1: Inv<T>, e0: ref{origin y0}/ref{origin x0}/i32, n: i32) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var v = s\n    let g: (Inv<ref{static}/i32>, Inv<ref{v}/i32>, ref{static}/ref{v}/i32, i32) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w16-gen-own-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc pass<A, B>(a: Inv<A>, b: Inv<B>, g: (Inv<A>, Inv<B>, ref{static}/B) -> i32) -> i32\n    return 0\nfunc f<T>(a: Inv<T>, b: Inv<T>, e: ref{origin y}/ref{origin x}/i32) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    return pass(Inv<ref{static}/i32>.init(), Inv<ref{p1}/i32>.init(), f)\npublic func main() => ()\n", "UnprovenConstraint_Kd 10:71")]
    [InlineData("three-ord1-w-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a0: Inv<T>, a1: Inv<T>, a2: Inv<T>, e0: ref{origin y0}/ref{origin x0}/i32, e1: ref{origin y1}/ref{origin x1}/i32, n: i32) -> i32\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32) -> i32\n    var v = s\n    var w = s\n    let g: (Inv<ref{static}/i32>, Inv<ref{v}/i32>, Inv<ref{w}/i32>, ref{static}/ref{v}/i32, ref{static}/ref{w}/i32, i32) -> i32 = f\n    v = s\n    w = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("three-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a0: Inv<T>, a1: Inv<T>, a2: Inv<T>, e0: ref{origin y0}/ref{origin x0}/i32, e1: ref{origin y1}/ref{origin x1}/i32, n: i32) -> i32\n    return 0\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32) -> i32\n    var v = s\n    var w = s\n    let g: (Inv<ref{static}/i32>, Inv<ref{v}/i32>, Inv<ref{w}/i32>, ref{static}/ref{v}/i32, ref{static}/ref{w}/i32, i32) -> i32 = f\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n", "")]
    public void WhatTheRequiredSignatureSupposesHoldsForItsComparisonAlone(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1, 15.6.5 (PLAN G379 (b); the owner's O-1228 (A)): in a nested body a `let` local's region keeps its name beside one that a later use makes one with it, and regions that
    // their own body makes one variable are one Origin. A selection reads neither: `T is not U` is refuted either way, and the other function is selected.
    [Theory]
    [InlineData("z-lv-clos-call-not-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct E {origin s}\n    public let i: Inv<ref{s}/i32>\n    public init() => self.i = Inv<ref{s}/i32>.init()\nfunc same(a: ref/E{origin u}, b: ref/E{u}) -> i32\n    return 0\nfunc over(a: ref/E{origin u}, b: ref/E{origin w}) -> i32\n    u outlives w\n    return 0\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref{origin o0}/A0>, a1: Inv<ref{origin o1}/A1>, c: Inv<ref{origin oc}/C>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    let j: E{origin x} = E.init()\n    var k: E{origin y} = E.init()\n    let c = func () -> i32\n        let g: (Inv<ref{x}/i32>, Inv<ref{y}/i32>, Inv<ref{y}/i32>, i32) -> i32 = f\n        return 0\n    let r = same(j@ref, k@ref)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("z-ll-clos-before-not-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct E {origin s}\n    public let i: Inv<ref{s}/i32>\n    public init() => self.i = Inv<ref{s}/i32>.init()\nfunc same(a: ref/E{origin u}, b: ref/E{u}) -> i32\n    return 0\nfunc over(a: ref/E{origin u}, b: ref/E{origin w}) -> i32\n    u outlives w\n    return 0\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref{origin o0}/A0>, a1: Inv<ref{origin o1}/A1>, c: Inv<ref{origin oc}/C>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    let j: E{origin x} = E.init()\n    let k: E{origin y} = E.init()\n    let r = same(j@ref, k@ref)\n    let c = func () -> i32\n        let g: (Inv<ref{x}/i32>, Inv<ref{y}/i32>, Inv<ref{y}/i32>, i32) -> i32 = f\n        return 0\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w14-latervar-clos-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct E {origin s}\n    public let i: Inv<ref{s}/i32>\n    public init() => self.i = Inv<ref{s}/i32>.init()\nfunc same(a: ref/E{origin u}, b: ref/E{u}) -> i32\n    return 0\nfunc take(a: E{origin u}, b: E{u}) -> i32\n    return 0\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref{origin o0}/A0>, a1: Inv<ref{origin o1}/A1>, c: Inv<ref{origin oc}/C>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    let j0: E{origin x0} = E.init()\n    var j1: E{origin x1} = E.init()\n    let c = func () -> i32\n        let g: (Inv<ref{x0}/i32>, Inv<ref{x1}/i32>, Inv<ref{x1}/i32>, i32) -> i32 = f\n        return 0\n    j1 = j0@move\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("z-vv-clos-call-not-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct E {origin s}\n    public let i: Inv<ref{s}/i32>\n    public init() => self.i = Inv<ref{s}/i32>.init()\nfunc same(a: ref/E{origin u}, b: ref/E{u}) -> i32\n    return 0\nfunc over(a: ref/E{origin u}, b: ref/E{origin w}) -> i32\n    u outlives w\n    return 0\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref{origin o0}/A0>, a1: Inv<ref{origin o1}/A1>, c: Inv<ref{origin oc}/C>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var j: E{origin x} = E.init()\n    var k: E{origin y} = E.init()\n    let c = func () -> i32\n        let g: (Inv<ref{x}/i32>, Inv<ref{y}/i32>, Inv<ref{y}/i32>, i32) -> i32 = f\n        return 0\n    let r = same(j@ref, k@ref)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("z-lv-own-call-not-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct E {origin s}\n    public let i: Inv<ref{s}/i32>\n    public init() => self.i = Inv<ref{s}/i32>.init()\nfunc same(a: ref/E{origin u}, b: ref/E{u}) -> i32\n    return 0\nfunc over(a: ref/E{origin u}, b: ref/E{origin w}) -> i32\n    u outlives w\n    return 0\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref{origin o0}/A0>, a1: Inv<ref{origin o1}/A1>, c: Inv<ref{origin oc}/C>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    let j: E{origin x} = E.init()\n    var k: E{origin y} = E.init()\n    let g: (Inv<ref{x}/i32>, Inv<ref{y}/i32>, Inv<ref{y}/i32>, i32) -> i32 = f\n    let r = same(j@ref, k@ref)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w14-vvl-clos-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct E {origin s}\n    public let i: Inv<ref{s}/i32>\n    public init() => self.i = Inv<ref{s}/i32>.init()\nfunc same(a: ref/E{origin u}, b: ref/E{u}) -> i32\n    return 0\nfunc take(a: E{origin u}, b: E{u}) -> i32\n    return 0\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref{origin o0}/A0>, a1: Inv<ref{origin o1}/A1>, c: Inv<ref{origin oc}/C>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref{static}/i32, p: ref{origin p1}/i32, q: ref{origin q1}/i32) -> i32\n    var j0: E{origin x0} = E.init()\n    var j1: E{origin x1} = E.init()\n    let j2: E{origin x2} = E.init()\n    let c = func () -> i32\n        let g: (Inv<ref{x0}/i32>, Inv<ref{x1}/i32>, Inv<ref{x1}/i32>, i32) -> i32 = f\n        return 0\n    let r = same(j0@ref, j1@ref)\n    let t = same(j1@ref, j2@ref)\n    return 0\npublic func main() => ()\n", "")]
    public void ALetRegionKeepsItsNameInANestedBody(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.8, 15.3.6 (PLAN G379 (b), G1128 R1.3 (h)): a covariant or contravariant place whose bindings differ is a choice of the slot, the
    // located limit of the selected function, valid or not and in either order of S's parameters (TypeMismatch_Kd at a contravariant place
    // and at an `F` before). A slot that a per-call Origin of S reaches from the result has no value yet (inf-res-v, valid).
    [Theory]
    [InlineData("slot-meet-v", "func f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    q outlives static\n    let g: (ref{p}/i32, ref{q}/i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "Unsupported_Kd 5:46")]
    [InlineData("slot-meet-i", "func f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (ref{p}/i32, ref{q}/i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "Unsupported_Kd 3:46")]
    [InlineData("con-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Sink<ref{p}/i32>, Sink<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "Unsupported_Kd 6:58")]
    [InlineData("con-own-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Sink<ref{p}/i32>, Sink<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "Unsupported_Kd 8:58")]
    [InlineData("cie-ord1-v", "struct CI<A, B>\n    public let a: Option<A>\n    public let h: Option<(B) -> B>\n    public init()\n        self.a = .None\n        self.h = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(x: CI<ref{origin p}/i32, ref{origin r}/i32>, y: CI<ref{origin q}/i32, ref{origin s}/i32>) -> i32\n    p outlives static\n    r outlives static\n    s outlives static\n    return apply(f, x@move, y@move)\npublic func main() => ()\n", "Unsupported_Kd 15:18")]
    [InlineData("cie-ord2-v", "struct CI<A, B>\n    public let a: Option<A>\n    public let h: Option<(B) -> B>\n    public init()\n        self.a = .None\n        self.h = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(x: CI<ref{origin p}/i32, ref{origin r}/i32>, y: CI<ref{origin q}/i32, ref{origin s}/i32>) -> i32\n    p outlives static\n    r outlives static\n    s outlives static\n    return apply(f, y@move, x@move)\npublic func main() => ()\n", "Unsupported_Kd 15:18")]
    [InlineData("inf-res-v", "func fst<T>(a: ref/i32, b: T) -> T => b@move\nfunc host() -> i32\n    let f: (a: ref/i32, ref{static}/i32) -> ref{a}/i32 = fst\n    return 0\npublic func main() => ()\n", "MissingOriginBinding_Kd 3:58")]
    public void AChoiceOfASlotIsTheLimitOfTheSelectedFunction(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.8, 15.3.6 (PLAN G3958): slots of a call that one evidence bound gave their Types, each opened with a region of its own, bind a reference's
    // slot once, at their meet: a part that bounds one of them further is accepted (r2o-yy-v; at the evidence's bound it would be refused) and stays in the
    // result (rrs-y-i), and a Constraint of the reference is asked of the meet (owned-y-i: `static` alone would prove it). Bounds of two evidences (apart-v)
    // stay the limit. An omitted Origin of S, which S gives for each call, is no binding of a slot at all (p-on-let-i; 10.8).
    [Theory]
    [InlineData("lit-v", "func lend<V>(v: V) -> ref{static}/V => $abort(\"no\")\nfunc f<W>(m: W) -> W => m@move\nfunc run<T>(p: (ref{static}/i32) -> T, x: T) -> () => ()\nfunc host() -> ()\n    run(f, lend(1))\npublic func main() => ()", "")]
    [InlineData("zip-bb-v", "struct Zip<X, Y>\n    public let f: (X, Y) -> i32\n    public init(f: (X, Y) -> i32) => self.f = f@move\nfunc same<W>(m: W, n: W) -> i32 => 0\nfunc host(y: ref{origin b}/i32) -> i32\n    let z: Zip<ref{b}/i32, ref{b}/i32> = Zip.init(same)\n    return z.f(y, y)\npublic func main() => ()", "")]
    [InlineData("r2o-yy-v", OpenedSlots + "i32\n    let r = both(same, lend(1), lend(1), .Some(y))\n    return 0\npublic func main() => ()", "")]
    [InlineData("rrs-y-v", OpenedSlots + "(ref{a}/i32, ref{a}/i32)\n    return both(same, x, x, .Some(x))\npublic func main() => ()", "")]
    [InlineData("rrs-y-i", OpenedSlots + "(ref{a}/i32, ref{a}/i32)\n    return both(same, x, x, .Some(y))\npublic func main() => ()", "UnprovenOriginRelation_Kd 8:12")]
    [InlineData("owned-v", OpenedSlots + "i32\n    let r = both(owned, lend(1), lend(1), .Some(lend(2)))\n    return 0\npublic func main() => ()", "")]
    [InlineData("owned-y-i", OpenedSlots + "i32\n    let r = both(owned, lend(1), lend(1), .Some(y))\n    return 0\npublic func main() => ()", "UnprovenConstraint_Kd 8:18")]
    [InlineData("apart-v", OpenedSlots + "i32\n    let r = both(same, x, y, .None)\n    return 0\npublic func main() => ()", "Unsupported_Kd 8:18")]
    [InlineData("p-on-let-i", "func on<W>(m: Option<W>, n: W) -> i32 => 0\nfunc host() -> i32\n    let h: (Option<ref/i32>, ref{static}/i32) -> i32 = on\n    return 0\npublic func main() => ()", "MissingOriginBinding_Kd 3:56")]
    public void SlotsThatOneEvidenceBoundOpensBindAReferenceOnce(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    private const string OptionFunctions = "func one<T>(o: Option<T>) -> i32 => 1\nfunc inner<T>(o: Option<ref/T>) -> i32 => 1\n";

    // SPEC 10.8 (its example `g`): no Type slot of a reference holds a per-call Origin, at the outer layer of an input or below it: the function's own layer over T
    // takes it, a written or a declared Origin does not vary.
    [Theory]
    [InlineData("own-layer-v", OptionFunctions + "func use(f: (Option<ref/i32>) -> i32) -> i32 => f(.None)\nfunc go() -> i32 => use(inner)\n", "")]
    [InlineData("slot-i", OptionFunctions + "func use(f: (Option<ref/i32>) -> i32) -> i32 => f(.None)\nfunc go() -> i32 => use(one)\n", "MissingOriginBinding_Kd: func go() -> i32 => use(one)")]
    [InlineData("local-v", OptionFunctions + "func go()\n    let h: (Option<ref/i32>) -> i32 = inner\n    let s: (Option<ref{static}/i32>) -> i32 = one\n    let n: (Option<ref{origin k}/i32>) -> i32 = one\n", "")]
    [InlineData("local-i", OptionFunctions + "func go()\n    let h: (Option<ref/i32>) -> i32 = one\n", "MissingOriginBinding_Kd: let h: (Option<ref/i32>) -> i32 = one")]
    public void NoSlotOfAReferenceHoldsAPerCallOrigin(string name, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, program + "public func main() => ()\n", records);

    // G1128 R1.3 (h) (SPEC 10.5.3, 10.8; F's G147 ruling 16): a reference has no late solve, so a slot whose bindings from S differ in
    // Origins that would be slot variables is the located Unsupported_Kd at the reference, its one record; dev's TypeMismatch_Kd (a
    // Language error on the valid forms) goes. Labels from SPEC before any run (the design review's twins): r-fr1, r-fr2, r-fr2-u and
    // r-fr3 valid; r-fr3-e invalid, which the limit also rejects. S's own per-call inputs are no slot variables, so a slot they bind keeps
    // dev's records (ReferenceSlotFailuresNameTheirCause's Origin conflicts, the per-call rows), and so does a Constraint of the met binding.
    [Theory]
    [InlineData("r-fr1", "func pick2<T>(x: T, y: T) -> i32 => 0\nfunc u(w: ref{origin a}/i32, w2: ref{origin b}/i32) -> i32\n    let f: (ref{a}/i32, ref{b}/i32) -> i32 = pick2\n    return 0", "pick2")]
    [InlineData("r-fr2-u", "func app2r<T>(g: (T) -> i32, h: (T) -> i32) -> i32 => 0\nfunc u(w: ref{origin a}/i32, w2: ref{origin b}/i32) -> i32\n    let f: ((ref{a}/i32) -> i32, (ref{b}/i32) -> i32) -> i32 = app2r\n    return 0", "app2r")]
    [InlineData("r-fr3", "func pick2r<T>(x: T, y: T) -> T => $abort(\"no\")\nfunc u(w: ref{origin a}/i32, w2: ref{origin b}/i32) -> i32\n    b outlives a\n    let f: (ref{a}/i32, ref{b}/i32) -> ref{a}/i32 = pick2r\n    return 0", "pick2r")]
    [InlineData("r-fr3-e", "func pick2r<T>(x: T, y: T) -> T => $abort(\"no\")\nfunc u(w: ref{origin a}/i32, w2: ref{origin b}/i32) -> i32\n    let f: (ref{a}/i32, ref{b}/i32) -> ref{a}/i32 = pick2r\n    return 0", "pick2r")]
    public void AReferenceSlotThatWouldTakeVariablesIsTheLimit(string name, string source, string reference)
    {
        var c = MinimalEmissionTest.Analyze(source + "\npublic func main() => ()");
        Assert.False(c.Binding.Result.IsComplete, name);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal((nameof(DiagnosticCode.Unsupported_Kd), reference), (error.Code, error.Text));
    }

    // G1128 R1.3 (h): the limit's controls, valid by SPEC (labels before any run). A slot whose Type carries no Origin takes no variables
    // (c-fr0, accepted); one covariant binding (c-fr1), two bindings of one Type (c-fr0r, c-fr2: by the shortcut theorem their solve is
    // that binding), a lower bound proven to outlive the other (r-fr2, SPEC 15.3.6: the slot is as c-fr1's; the limit before) and written
    // Type arguments, which fix the slot (c-fr2x), are accepted: an Item holds nothing, so its
    // erasure asks nothing of the argument (SPEC 7.7.4; DECISIONS R7-M595; they were UnprovenConstraint_Kd).
    [Theory]
    [InlineData("c-fr0", "func pick2<T>(x: T, y: T) -> i32 => 0\nfunc u() -> i32\n    let f: (i32, i32) -> i32 = pick2\n    return 0", "")]
    [InlineData("c-fr1", "func id1<T>(x: T) -> i32 => 0\nfunc u(w: ref{origin a}/i32) -> i32\n    let f: (ref{a}/i32) -> i32 = id1\n    return 0", "")]
    [InlineData("c-fr0r", "func pick2<T>(x: T, y: T) -> i32 => 0\nfunc u(w: ref{origin a}/i32) -> i32\n    let f: (ref{a}/i32, ref{a}/i32) -> i32 = pick2\n    return 0", "")]
    [InlineData("c-fr2", Identity + "func u(w: ref{origin a}/i32) -> i32\n    let f: (ref{a}/i32) -> ref{a}/i32 = identity\n    return 0", "")]
    [InlineData("c-fr2x", Identity + "func u(w: ref{origin a}/i32) -> i32\n    let f: (ref{a}/i32) -> ref{a}/i32 = identity<ref{a}/i32>\n    return 0", "")]
    [InlineData("r-fr2", "func app2r<T>(g: (T) -> i32, h: (T) -> i32) -> i32 => 0\nfunc u(w: ref{origin a}/i32, w2: ref{origin b}/i32) -> i32\n    a outlives b\n    let f: ((ref{a}/i32) -> i32, (ref{b}/i32) -> i32) -> i32 = app2r\n    return 0", "")]
    public void AReferenceSlotWithoutVariablesKeepsItsResult(string name, string source, string codes)
    {
        var c = MinimalEmissionTest.Analyze(source + "\npublic func main() => ()");
        c.Binding.ReportDiagnostics();
        Assert.Equal(codes, string.Join(" ", TestDiagnostics.Of(c).Where(static x => x.Severity == DiagnosticSeverity.Error).Select(static x => x.Code)));
        Assert.True(codes.Length == 0 == c.Binding.Result.IsComplete, name);
    }

    // SPEC 10.5.3, 10.7, 15.6.1 (PLAN G490): a lone candidate's record reads the signature its trial substituted, its Item over the bound
    // arguments (the written ones where given) and its container, so a reference whose slots bind and whose structure fits but whose Origin
    // contract fails is UnprovenOriginContract_Kd at the reference, as a nongeneric one is (TypeMismatch_Kd against the declaration's
    // uninstantiated signature before); a structural failure stays a Type mismatch.
    [Theory]
    [InlineData(Contract + Caller + "(i32, ref{q}/i32, ref{q}/i32) -> (i32, ref{p}/i32) = f<i32>\n    return 0", "f<i32>", "the result requires q outlives p, which is not proven")]
    [InlineData(Contract + Caller + "(i32, ref{q}/i32, ref{q}/i32) -> (i32, ref{p}/i32) = f\n    return 0", "f", "the result requires q outlives p, which is not proven")]
    [InlineData(TwoSlots + Caller + "(i32, i64, ref{q}/i32, ref{q}/i32) -> (i32, ref{p}/i32) = f2<i32, i64>\n    return 0", "f2<i32, i64>", "the result requires q outlives p, which is not proven")]
    [InlineData(ContractMethod + Caller + "(ref/M, i32, ref{q}/i32, ref{q}/i32) -> (i32, ref{p}/i32) = M.m<i32>\n    return 0", "M.m<i32>", "the result requires q outlives p, which is not proven")]
    [InlineData(GenericOwner + Caller + "(ref/Holder<i32>, ref{q}/i32, ref{q}/i32) -> ref{p}/i32 = Holder<i32>.m\n    return 0", "Holder<i32>.m", "the result requires q outlives p, which is not proven")]
    [InlineData(Contract + Caller + "(i32, ref{q}/i32) -> (i32, ref{q}/i32) = f<i32>\n    return 0", "f<i32>", "expected (i32, ref/i32) -> (i32, ref/i32), found (T, ref/i32, ref/i32) -> (T, ref/i32)", nameof(DiagnosticCode.TypeMismatch_Kd))]

    // A trial that ends before its slots bind (a written argument count that differs) leaves no substituted signature, also where the
    // signature does not mention the slot and its contract would fit (InternalInvariant_Kd before).
    [InlineData(Unbound + Caller + "(ref{q}/i32, ref{q}/i32) -> ref{q}/i32 = unbound<i32, i64>\n    return 0", "unbound<i32, i64>", "expected (ref/i32, ref/i32) -> ref/i32, found (ref/i32, ref/i32) -> ref/i32", nameof(DiagnosticCode.TypeMismatch_Kd))]

    // PLAN G515: so does a trial that ends before its comparison (written Type arguments on a non-generic candidate): the record names
    // no comparison the trial did not run (UnprovenOriginContract_Kd from a re-run of the contract proof before). Step 1 is judged in two
    // places (without S, `f<i32>` is NoApplicableOverload_Kd; a PLAN open issue), so this cell is G515's, not the step-1 record's final form.
    [InlineData("func f(y: ref{origin k}/i32, z: ref{origin j}/i32) -> ref{k}/i32 => y\n" + Caller + "(ref{q}/i32, ref{q}/i32) -> ref{p}/i32 = f<i32>\n    return 0", "f<i32>", "expected (ref/i32, ref/i32) -> ref/i32, found (ref/i32, ref/i32) -> ref/i32", nameof(DiagnosticCode.TypeMismatch_Kd))]
    public void AReferenceRecordReadsItsSubstitutedSignature(string source, string reference, string label, string code = nameof(DiagnosticCode.UnprovenOriginContract_Kd))
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal((code, reference, label), (error.Code, error.Text, error.Label));
    }

    // SPEC 10.5, 15.6.5: an input Origin of a function enclosing the reference is fixed in its body, so a slot may hold it; at a common
    // Function Type the Item holds nothing, so its erasure needs no premise on that Origin (SPEC 7.7.4: "a Function Item has none";
    // DECISIONS R7-M595; it was the Owned record). A written Type argument whose Origin is omitted takes that Origin from S by local
    // inference (SPEC 15.4.4), so it is the same reference.
    [Theory]
    [InlineData("make", "")]
    [InlineData("make<ref/i32>", "")]
    [InlineData("make", "    x outlives static\n")]
    [InlineData("make<ref/i32>", "    x outlives static\n")]
    public void AnEnclosingInputOriginIsAFixedSlotBinding(string reference, string premise)
    {
        var c = MinimalEmissionTest.Analyze("func make<T>(value: T) -> T => value@move\nfunc outer(x: ref/i32) -> i32\n" + premise + "    let h: (ref{x}/i32) -> ref{x}/i32 = " + reference + "\n    return h(x)@follow\nConsole.writeLine(\"ok\")");
        Assert.True(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Contains("define", CompilationTestHelper.WriteIr(c), StringComparison.Ordinal); // Generation accepts what check accepts.
    }

    // SPEC 10.6: a reference whose written Type arguments are `ref/i32` with an omitted Origin and `i64` for a slot (`M`) that only a
    // written argument binds is one MissingOriginBinding_Kd with no repair candidate. The same written arguments at a signature without
    // per-call Origins are a value (ExplicitTypeArgumentsSelectTheReference, Phantom).
    [Fact]
    public void APerCallSlotOfAnExplicitReferenceIsReportedAtTheReference()
    {
        var path = Path.GetFullPath("Hello.kimi");
        var c = MinimalEmissionTest.Analyze("func tag<T, M>(a: T) -> T => a@move\nlet f: (ref/i32) -> ref/i32 = tag<ref/i32, i64>", path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.MissingOriginBinding_Kd), error.Code);
        Assert.Equal("tag<ref/i32, i64>", error.Text);
        Assert.Equal("only the 1st parameter's per-call Origin would satisfy Type parameter 'T'", error.Label);
        Assert.Contains("its 1st parameter ref/i32 at each call", error.Note, StringComparison.Ordinal);
        Assert.Null(error.Repairs);
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var record = Assert.Single(result.Diagnostics, x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(DiagnosticCategory.Language, record.Category);
        Assert.Equal(new[] { "declaration", "parameter" }, record.Related!.Select(static x => x.Role).Order(StringComparer.Ordinal));
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("only the 1st parameter's per-call Origin would satisfy Type parameter 'T'", console.Text, StringComparison.Ordinal);
    }

    // SPEC 10.8: two spellings of one Function Type bind one slot.
    [Theory]
    [InlineData("func keep<T>(f: T) -> T => f@move\nlet m: ((ref/i32) -> ref/i32) -> (ref/i32) -> ref/i32 = keep")]
    [InlineData(Identity + "let e: (i64) -> i64 = identity<i64>")]
    [InlineData(Identity + "let e: (Wrapping<i32>) -> Wrapping<i32> = identity<Wrapping<i32>>")]
    [InlineData(Identity + "let e: (char) -> char = identity<char>")]
    [InlineData(Identity + "let e: ((i64, i32)) -> (i64, i32) = identity<(i64, i32)>")]
    [InlineData(Identity + "let e: (i64?) -> i64? = identity<i64?>")]
    [InlineData(Identity + "let e: (ref{static}/i64) -> ref{static}/i64 = identity<ref/i64>")]
    [InlineData(Identity + "let e: ((i64) -> i64) -> (i64) -> i64 = identity<(i64) -> i64>")]
    [InlineData(ApplyOwned + "let e: ((i64) -> i64, i64) -> i64 = applyOwned<i64>")]
    [InlineData(Counter + "let e: (ref/Counter, i64) -> i64 = Counter.pick<i64>")]
    public void ReferenceSlotCounterpartsAreAccepted(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 10.2.2 item 2 (PLAN G924, K's revision; F's rulings 74 and 88; K on the board, 11-17 10:22): at an expected `ref/U` a
    // declared result `T` is a returned value, matched against U. An anonymous function's result Type, fixed by its contextual
    // Function Type, is that expected result for its body, so `g(a, b)` binds `T = i32` and the body returns the borrow of a
    // temporary: invalid, where the earlier text bound `T = ref/i32` and accepted both (mk2_bare's move in another form; a declared
    // `ref/T` result is matched against `ref/U`, mk2_ref).
    [Theory]
    [InlineData(ResultOnly + "let h: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = func (a, b) => g(a, b)")]
    [InlineData(ApplyTwo + ResultOnly + "let x: i32 = 5\nlet r = apply(func (a, b) => g(a, b), x@ref, x@ref)")]
    public void AResultOnlySlotAtAnExpectedReferenceIsAReturnedValue(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        // R7-O1 H: the temporary's Loan conflict, which the failed node hid, beside the relation (a counted dependent, Q13).
        Assert.Equal([nameof(DiagnosticCode.ComparisonLoanConflict_Kd), nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd)], CompilationTestHelper.PublishedErrors(c).Select(static x => x.Code).Distinct());
    }

    // SPEC 10.6: the record's cause is its own; an independent error stays visible and a use of the annotated binding adds none.
    [Fact]
    public void APerCallSlotKeepsIndependentProblemsVisible()
    {
        var c = MinimalEmissionTest.Analyze(Identity + "let h: (ref/i32) -> ref/i32 = identity\nlet n: i32 = 4\nlet m = h(n@ref)\nlet z: i32 = missing\nConsole.writeLine(\"\\(m@follow)\")");
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var errors = TestDiagnostics.Of(c).Where(static x => x.Severity == DiagnosticSeverity.Error).Select(static x => $"{x.Code} {x.Text}").ToArray();
        Assert.Equal(new[] { $"{nameof(DiagnosticCode.MissingOriginBinding_Kd)} identity", $"{nameof(DiagnosticCode.UnresolvedBinding_Kd)} missing" }, errors);
    }

    // SPEC 10.5: explicit Type arguments narrow the candidates to those that take them; one remaining candidate is a value.
    [Theory]
    [InlineData("Value", Show + "let d = show<i32>\nd(3)", "generic\n")]
    [InlineData("Expected", Show + "let a: (i32) -> () = show<i32>\na(4)", "generic\n")]
    [InlineData("Callable", Identity + Apply + "require apply(identity<i32>, 5) == 5 else => $abort(\"callable\")", "")]
    [InlineData("String", Identity + "let f = identity<string>\nConsole.writeLine(f(\"text\"))", "text\n")]
    [InlineData("Qualified", "group Tools\n    public func echo<T>(value: T) -> T => value@move\nlet g = Tools.echo<i32>\nrequire g(6) == 6 else => $abort(\"qualified\")", "")]
    [InlineData("Parenthesized", Identity + "let h: (bool) -> bool = (identity<bool>)\nrequire h(true) else => $abort(\"parenthesized\")", "")]
    // SPEC 10.5, 10.8: such a reference needs no fixed call signature, so its Item signature is evidence for the outer call.
    [InlineData("OpenResult", Identity + "func run<R, F>(action: ref/F) -> R\n    F is Callable<(i32) -> R>\n    return action(1)\nlet r = run(identity<i32>)\nrequire r == 1 else => $abort(\"open\")", "")]
    [InlineData("OuterFilter", "alias One\nalias Two\n" + Identity + "internal group One\n    internal func run<F>(action: ref/F) -> i32\n        F is Callable<(i32) -> i32>\n        return 1\ninternal group Two\n    internal func run<F>(action: ref/F, extra: i32 = 0) -> i32\n        F is Callable<(i64) -> i64>\n        return 2\nrequire run(identity<i64>) == 2 else => $abort(\"filter\")", "")]
    [InlineData("OriginInput", "func first<T>(value: ref/T) -> ref/T => value\nfunc apply<F>(action: ref/F, x: ref/i32) -> ref{x}/i32\n    F is Callable<(ref/i32) -> ref/i32>\n    return action(x)\nlet x: i32 = 7\nrequire apply(first<i32>, x@ref)@follow == 7 else => $abort(\"origin\")", "")]
    [InlineData("Phantom", "func tag<T, M>(a: T) -> T => a@move\nlet f: (i32) -> i32 = tag<i32, i64>\nrequire f(3) == 3 else => $abort(\"phantom\")", "")]
    public void ExplicitTypeArgumentsSelectTheReference(string name, string source, string stdout)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("GenericReferenceExplicit" + name, source, stdout);
    }

    [Fact]
    public void AnOverloadSetWithoutASignatureIsAmbiguous()
    {
        var c = MinimalEmissionTest.Analyze(Show + "let e = show");
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(nameof(DiagnosticCode.AmbiguousBinding_Kd), error.Code);
        Assert.Equal("show", error.Text);
        Assert.Contains("without a fixed expected call signature", error.Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("let f = identity")]
    [InlineData("let o: Option<i32> = .None\nlet f = (identity)")]
    public void AGenericReferenceWithoutASignatureLeavesItsSlotUnbound(string body)
    {
        var path = Path.GetFullPath("Hello.kimi");
        var c = MinimalEmissionTest.Analyze(Identity + body, path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(nameof(DiagnosticCode.UnboundTypeArgument_Kd), error.Code);
        Assert.True(error.Text is "identity" or "(identity)", error.Text);
        Assert.Contains("'T'", error.Label, StringComparison.Ordinal);
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var record = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCategory.Language, record.Category);
        Assert.Equal("declaration", Assert.Single(record.Related!).Role);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("Generic parameter 'T' is not bound", console.Text, StringComparison.Ordinal);
        var identity = Kimi.Checking.SourceIdentity.FromPath(path);
        foreach (var capability in new[] { false, true })
        {
            var sent = Assert.Single(Kimi.Lsp.DiagnosticPlacement.Place(new(Kimi.Checking.CheckOutcome.Completed, false, Kimi.Checking.TestPresence.No, result), [identity], identity, capability)[identity]);
            Assert.Equal(record.Code, sent.Code);
            Assert.Equal(record.Display!.Range, sent.Range);
        }
    }

    [Theory]
    [InlineData(Identity + "let g = identity<i32, bool>", nameof(DiagnosticCode.NoApplicableOverload_Kd))]
    [InlineData(Show + "let u: (i32) -> () = show<i32, bool>", nameof(DiagnosticCode.NoApplicableOverload_Kd))]
    [InlineData("func pair<T>(value: T) -> (T, T)\n    T is Copy\n    return (value, value)\nlet p = pair<string>", nameof(DiagnosticCode.UnsatisfiedConstraint_Kd))]
    public void ExplicitArgumentsThatNoCandidateTakesAreRejected(string source, string code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        Assert.Equal(code, Assert.Single(TestDiagnostics.Of(c), x => x.Severity == DiagnosticSeverity.Error).Code);
    }

    // SPEC 7.7, 10.5: a value has no Type parameters, so explicit Type arguments select nothing, as at a value call.
    [Fact]
    public void ExplicitArgumentsOnAValueSelectNothing()
    {
        var c = MinimalEmissionTest.Analyze("let v = 5\nlet d = v<i32>");
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal((nameof(DiagnosticCode.NoApplicableOverload_Kd), "v<i32>"), (error.Code, error.Text));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmGenericReferenceSelectionAndEmissionAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(VerificationWorkloads.GenericFunctionReference);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // SPEC 10.8: a warm rebind of a per-call slot failure, including one of two bindings, of a contract that fails, with a per-call Origin in
    // the slot or without a slot, of a Constraint at a place without a candidate and of one owed over two regions (the owner's O-1183 (B)) and of a reference
    // slot that would take variables (G1128 R1.3 (h): the located limit) reuses the candidate buffers, the scratch bindings and the fact tables.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(Identity + "let h: (ref/i32) -> ref/i32 = identity\nlet n: i32 = 1\nlet m = h(n@ref)", nameof(DiagnosticCode.MissingOriginBinding_Kd))]
    [InlineData(FirstOf + "let f: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = firstOf", nameof(DiagnosticCode.MissingOriginBinding_Kd))]
    [InlineData(Pick + "let f: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = pick", nameof(DiagnosticCode.MissingOriginBinding_Kd))]
    [InlineData(Identity + "let h: (ref/i32) -> ref{static}/i32 = identity", nameof(DiagnosticCode.UnprovenOriginContract_Kd))]
    [InlineData("struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    p outlives static\n    let g: (Inv<ref{p}/i32>, Inv<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()", nameof(DiagnosticCode.AmbiguousBinding_Kd))]
    [InlineData("struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref{origin x}/U>, b: Inv<ref{origin y}/V>) -> i32 => 1\nfunc host(p: ref{static}/i32, b: ref{origin b1}/i32) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = f\n    v = b\n    w = p\n    return 0\npublic func main() => ()", nameof(DiagnosticCode.AmbiguousBinding_Kd))]
    [InlineData("func pick2<T>(x: T, y: T) -> i32 => 0\nfunc u(w: ref{origin a}/i32, w2: ref{origin b}/i32) -> i32\n    let f: (ref{a}/i32, ref{b}/i32) -> i32 = pick2\n    return 0\npublic func main() => ()", nameof(DiagnosticCode.Unsupported_Kd))]
    [InlineData(Tagged + "let f: (ref/i32, string) -> ref/i32 = tagged", nameof(DiagnosticCode.MissingOriginBinding_Kd))] // The @move proof.
    [InlineData("func tag<T, M>(a: T) -> T => a@move\nlet f: (ref/i32) -> ref/i32 = tag<ref/i32, i64>", nameof(DiagnosticCode.MissingOriginBinding_Kd))]
    [InlineData("func firstOf<T>(a: T, b: ref/i32) -> T\n    T is Owned\n    return a@move\nlet f: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = firstOf", nameof(DiagnosticCode.MissingOriginBinding_Kd))]
    [InlineData("func keep<T>(value: T) -> T\n    T is Owned\n    return value@move\nfunc host(p: ref/i32) -> i32\n    let h: (ref{p}/i32) -> ref{p}/i32 = keep\n    return 0\npublic func main() => ()", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
    [InlineData("func keep<T>(value: T) -> T\n    T is Owned\n    return value@move\nfunc host(p: ref/i32) -> i32\n    var v = p\n    let k = keep(v)\n    return 0\npublic func main() => ()", nameof(DiagnosticCode.UnprovenConstraint_Kd))] // A clause at an open region.
    [InlineData("func id(x: ref/i32) -> ref/i32 => x\nlet h: (ref/i32) -> ref{static}/i32 = id", nameof(DiagnosticCode.UnprovenOriginContract_Kd))] // No slot: the contract's record names its member by position (ContractMember).
    public void WarmPerCallSlotFailureAllocatesNothing(string source, string code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        var complete = false;
        Assert.Equal(0, AllocationMeasurement.Measure(() => complete |= c.Bind().IsComplete));
        Assert.False(complete);
        c.Binding.ReportDiagnostics();
        Assert.Equal(code, Assert.Single(TestDiagnostics.Of(c), x => x.Severity == DiagnosticSeverity.Error).Code);
    }

    // SPEC 15.4.4: a warm rebind that solves a written Type argument's omitted Origin from S reuses the local's inference record.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmOmittedWrittenOriginAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(Identity + "let f: (ref{static}/i32) -> ref{static}/i32 = identity<ref/i32>");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var complete = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => complete &= c.Bind().IsComplete));
        Assert.True(complete);
    }

    // Two functions `f` at one S, whose parts `types` gives by `;` (`Inv<v>`: `Inv<ref{v}/i32>`): the first takes every S, the second has `slots` in the parts' places and `clause`.
    // `outer`: S comes from the outer candidate `run`'s other arguments.
    private static string OverloadedReference(string slots, string clause, string types, bool outer)
    {
        var parts = types.Split(';');
        var names = Enumerable.Range(0, parts.Length).Select(static x => ((char)('A' + x)).ToString()).ToArray();
        var written = parts.Select(static x => Regex.Replace(x, @"<(\w+)>", "<ref{$1}/i32>")).ToArray();
        string Each(Func<string, string, string, string> part) => string.Join(", ", parts.Zip(names, slots.Split(' ')).Select(x => part(x.First, x.Second, x.Third)));
        return Wrappers + $"func f<{string.Join(", ", names)}>({Each((part, name, _) => $"{name.ToLowerInvariant()}: {Regex.Replace(part, @"<(\w+)>", $"<ref{{origin o{name.ToLowerInvariant()}}}/{name}>")}")}) -> i32 => 1\n" +
            $"func f<{string.Join(", ", slots.Split(' ').Distinct())}>({Each((part, name, slot) => $"{name.ToLowerInvariant()}: {part[..part.IndexOf('<')]}<{slot}>")}) -> i32\n    {clause}\n    return 0\n" +
            $"func run<{string.Join(", ", names)}>(h: ({string.Join(", ", names)}) -> i32, {Each((_, name, _) => $"{name.ToLowerInvariant()}: {name}")}) -> i32 => 0\n" +
            "func host(s: ref{static}/i32, p: ref/i32, q: ref/i32) -> i32\n    var v = s\n    var w = s\n    var x = s\n" +
            (outer ? string.Concat(written.Select(static (x, i) => $"    let l{i} = {x}.init()\n")) + $"    let r = run(f, {string.Join(", ", written.Select(static (_, i) => $"l{i}@move"))})\n"
                : $"    let r: ({string.Join(", ", written)}) -> i32 = f\n") +
            "    x = q\n    return 0\npublic func main() => ()\n";
    }

    private static string Codes(string program) => string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => x.Split(' ')[0]));
}
