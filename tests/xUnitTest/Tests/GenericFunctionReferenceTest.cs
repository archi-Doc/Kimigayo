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
    private const string Show = "func show(value: i32) -> () => Console.writeLine(\"plain\")\nfunc show<T>(value: T) -> () => Console.writeLine(\"generic\")\n";
    private const string Invoke = "func invoke<F>(action: ref/F) -> ()\n    F is Callable<(i32) -> ()>\n    action(1)\n";
    private const string Apply = "func apply<F>(action: ref/F, value: i32) -> i32\n    F is Callable<(i32) -> i32>\n    return action(value)\n";
    private const string ApplyOwned = "func applyOwned<T>(action: (T) -> T, value: T) -> T => action(value@move)\n";
    private const string FirstOf = "func firstOf<T>(a: T, b: ref/i32) -> T => a@move\n";
    private const string Pick = "func pick<T>(a: T, b: T) -> T => a@move\n";
    private const string ResultOnly = "func g<T>(a: ref/i32, b: ref/i32) -> T => $abort(\"never\")\n";
    private const string ApplyTwo = "func apply<F>(action: ref/F, a: ref/i32, b: ref/i32) -> ref/i32 during (a and b)\n    F is Callable<(ref/i32, ref/i32) -> ref/i32>\n    return action(a, b)\n";
    private const string Counter = "struct Counter\n    var value: i32\n\n    public init(value: i32)\n        self.value = value\n\n    public func pick<T>(self, other: T) -> T => other@move\n";
    private const string Tagged = "func tagged<T>(a: T, s: string) -> T => a@move\n";
    private const string OwnedBox = "struct Box\n    var value: string\n\n    public init(value: string)\n        self.value = value@move\n\n    public func pick<T>(self: Self, other: T) -> T => other@move\n";

    // PLAN G490: callables whose result is bound by k only, and a caller whose S gives the result p while every input is during q.
    private const string Contract = "func f<T>(t: T, y: ref/i32 during k, z: ref/i32 during j) -> (T, ref/i32 during k) => (t@move, y)\n";
    private const string TwoSlots = "func f2<T, U>(t: T, u: U, y: ref/i32 during k, z: ref/i32 during j) -> (T, ref/i32 during k) => (t@move, y)\n";

    private const string ContractMethod = "struct M\n    public let n: i32\n    public init(n: i32) => self.n = n\n" +
        "    public func m<T>(self: ref/Self, t: T, y: ref/i32 during k, z: ref/i32 during j) -> (T, ref/i32 during k) => (t@move, y)\n";

    private const string GenericOwner = "struct Holder<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\n" +
        "    public func m(self: ref/Self, y: ref/i32 during k, z: ref/i32 during j) -> ref/i32 during k => y\n";

    private const string Wrappers = "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Con<T>\n    public let g: Option<(T) -> i32>\n" +
        "    public init() => self.g = .None\nstruct Cov<T>\n    public let g: Option<T>\n    public init() => self.g = .None\n";

    private const string Unbound = "func unbound<T>(y: ref/i32 during k, z: ref/i32 during j) -> ref/i32 during k => y\n";
    private const string Caller = "func g(a: ref/i32 during p, b: ref/i32 during q) -> i32\n    let e: ";

    // PLAN G464 (SPEC 15.6.1, 15.3.4): a written Type argument at a reference holding a Function Type is formed without the nested
    // signature, whose input is its premise and whose result was judged where written (dev: UnprovenConstraint_Kd at the reference).
    [Theory]
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\nfunc ku<U>(q: ref/i32, f: U) -> i32\n    return 0\nfunc host(s: ref/i32, h: (Option<T during s>) -> i32) -> i32\n    let g = ku<(Option<T during s>) -> i32>\n    return g(s, h@move)\n", "clean")] // c1r
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\nfunc ku<U>(q: ref/i32, f: U) -> i32\n    return 0\nfunc host(s: ref/i32, h: (Option<T during s>) -> Option<T during s>) -> i32\n    let g = ku<(Option<T during s>) -> Option<T during s>>\n    return g(s, h@move)\n", "clean")] // c1rr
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
    [InlineData("PerCallWrappedCallable", "func apply<F>(action: ref/F, x: ref/i32) -> ref/i32 during x\n    F is Callable<(ref/i32) -> ref/i32>\n    return action(x)\n" + Identity + "let x: i32 = 5\nrequire apply(func (value) => identity(value), x@ref)@follow == 5 else => $abort(\"callable\")", "")]
    [InlineData("PerCallWrappedNamed", "func both<T>(first: T ! count => second: i32) -> T => first@move\nlet g: (ref/i32, i32) -> ref/i32 = func (first, second) => both(first, count: second)\nlet n: i32 = 6\nrequire g(n@ref, 1)@follow == 6 else => $abort(\"named\")", "")]
    [InlineData("PerCallWrappedExclusive", "func second<T>(count: i32, value: T) -> T => value@move\nlet s: (i32, uniq/i32) -> uniq/i32 = func (count, value) => second(count, value)\nvar n: i32 = 7\nrequire s(1, n@uniq)@follow == 7 else => $abort(\"exclusive\")", "")]
    [InlineData("PerCallWrappedTwoInputs", FirstOf + "let f: (ref/i32, ref/i32) -> ref/i32 = func (a, b) => firstOf(a, b)\nlet x: i32 = 1\nlet y: i32 = 2\nrequire f(x@ref, y@ref)@follow == 1 else => $abort(\"two\")", "")]
    [InlineData("PerCallWrappedMember", Counter + "let f: (ref/Counter, ref/i32) -> ref/i32 = func (p1, other) => Counter.pick(p1, other)\nlet c = Counter.init(value: 1)\nlet n: i32 = 4\nrequire f(c@ref, n@ref)@follow == 4 else => $abort(\"member\")", "")]
    [InlineData("PerCallWrappedMeet", Pick + "let f: (ref/i32, ref/i32) -> ref/i32 = func (a, b) => pick(a, b)\nlet x: i32 = 1\nlet y: i32 = 2\nrequire f(x@ref, y@ref)@follow == 1 else => $abort(\"meet\")", "")]
    [InlineData("PerCallWrappedShadowed", "func identity<T>(identity: T) -> T => identity@move\nlet h: (ref/i32) -> ref/i32 = func (p1) => identity(p1)\nlet n: i32 = 8\nrequire h(n@ref)@follow == 8 else => $abort(\"shadowed\")", "")]
    [InlineData("PerCallWrappedCallableTwoInputs", ApplyTwo + FirstOf + "let x: i32 = 5\nrequire apply(func (a, b) => firstOf(a, b), x@ref, x@ref)@follow == 5 else => $abort(\"callable\")", "")]
    [InlineData("PerCallWrappedMoved", Tagged + "let f: (ref/i32, string) -> ref/i32 = func (a, s) => tagged(a, s@move)\nlet n: i32 = 2\nrequire f(n@ref, \"x\")@follow == 2 else => $abort(\"moved\")", "")]
    [InlineData("PerCallWrappedOwnedSelf", OwnedBox + "let f: (Box, ref/i32) -> ref/i32 = func (p1, other) => Box.pick(p1@move, other)\nlet n: i32 = 4\nrequire f(Box.init(value: \"b\"), n@ref)@follow == 4 else => $abort(\"self\")", "")]
    // SPEC 15.4.4: the Origin that a written Type argument omits is solved from S by local inference when S fixes it.
    [InlineData("OmittedWrittenOrigin", Identity + "let f: (ref/i32 during static) -> ref/i32 during static = identity<ref/i32>\nConsole.writeLine(\"ok\")", "ok\n")]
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
    [InlineData(Identity + "let e: (ref/i64 during static) -> ref/i64 during static = identity<ref/i32>", "identity<ref/i32>")]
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
    [InlineData(33, "ref/i32 during static", "ref/i32", true)]
    [InlineData(66, "ref/i32 during static", "ref/i32", true)]
    [InlineData(33, "ref/i32 during static", "ref/i64", false)]
    [InlineData(66, "ref/i32 during static", "ref/i64", false)]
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
    [InlineData("Callable", "func apply<F>(action: ref/F, x: ref/i32) -> ref/i32 during x\n    F is Callable<(ref/i32) -> ref/i32>\n    return action(x)\n" + Identity + "let x: i32 = 5\nlet r = apply(identity, x@ref)", "identity", "1st", "ref/i32")]
    [InlineData("Assignment", "func first<T>(v: ref/T) -> ref/T => v\n" + Identity + "var g: (ref/i32) -> ref/i32 = first\ng = identity", "identity", "1st", "ref/i32")]
    [InlineData("SecondParameter", "func second<T>(count: i32, value: T) -> T => value@move\nlet s: (i32, uniq/i32) -> uniq/i32 = second", "second", "2nd", "uniq/i32")]
    [InlineData("Named", "func both<T>(first: T ! count => second: i32) -> T => first@move\nlet g: (ref/i32, i32) -> ref/i32 = both", "both", "1st", "ref/i32")]
    // The elided result of S is the meet of both inputs, which the slot bound from the 1st parameter fits.
    [InlineData("TwoInputs", FirstOf + "let f: (ref/i32, ref/i32) -> ref/i32 = firstOf", "firstOf", "1st", "ref/i32")]
    [InlineData("Member", Counter + "let f: (ref/Counter, ref/i32) -> ref/i32 = Counter.pick", "Counter.pick", "2nd", "ref/i32")]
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
            var sent = Assert.Single(Kimi.Lsp.WorkspaceCheck.Place(new(Kimi.Checking.CheckOutcome.Completed, false, Kimi.Checking.TestPresence.No, result), [identity], identity, capability)[identity]);
            Assert.Equal(record.Code, sent.Code);
            Assert.Equal(record.Display!.Range, sent.Range);
        }
    }

    // SPEC 10.6, 15.3.6: a slot that only the meet of several parameters' per-call Origins would satisfy names them all and relates each
    // written parameter of S. The Callable form was accepted with that meet in the bound argument before (2026-10-05).
    [Theory]
    [InlineData("Meet", Pick + "let f: (ref/i32, ref/i32) -> ref/i32 = pick", "pick")]
    [InlineData("ResultOnly", ResultOnly + "let h: (ref/i32, ref/i32) -> ref/i32 = g", "g")]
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
    [InlineData(FirstOf + "let f: (ref/i32, ref/i64) -> ref/i32 = firstOf", "firstOf", "expected (ref/i32, ref/i64) -> ref/i32, found (T, ref/i32) -> T")]

    // A slot no position binds is no substituted signature, whether or not its contract would fit (InternalInvariant_Kd and
    // UnprovenOriginContract_Kd before PLAN G490).
    [InlineData(Unbound + Caller + "(ref/i32 during q, ref/i32 during q) -> ref/i32 during q = unbound\n    return 0", "unbound", "expected (ref/i32, ref/i32) -> ref/i32, found (ref/i32, ref/i32) -> ref/i32")]
    [InlineData(Unbound + Caller + "(ref/i32 during q, ref/i32 during q) -> ref/i32 during p = unbound\n    return 0", "unbound", "expected (ref/i32, ref/i32) -> ref/i32, found (ref/i32, ref/i32) -> ref/i32")]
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
    [InlineData("explicit-i", "func identity<T>(v: T) -> T => v@move\nfunc host() -> i32\n    let f: (ref/i32) -> ref/i32 = identity<ref/i32 during static>\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 3:35")]
    [InlineData("explicit-v", "func identity<T>(v: T) -> T => v@move\nfunc host() -> i32\n    let f: (ref/i32 during static) -> ref/i32 during static = identity<ref/i32 during static>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("expl-omit-i", "func idt<T>(v: T) -> i32 => 0\nfunc host() -> i32\n    let f: (ref/i32) -> i32 = idt<ref/i32>\n    return 0\npublic func main() => ()\n", "MissingOriginBinding_Kd 3:31")]
    [InlineData("expl-omit-v", "func idt<T>(v: T) -> i32 => 0\nfunc host(p: ref/i32) -> i32\n    origin p outlives static\n    let f: (ref/i32 during p) -> i32 = idt<ref/i32>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("expl-part-v", "func idt<T>(v: T) -> i32 => 0\nfunc host(w: ref/(ref/i32 during p) during q) -> i32\n    origin p outlives static\n    origin q outlives static\n    let f: (ref/(ref/i32 during p) during q) -> i32 = idt<ref/(ref/i32 during static)>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("expl-part-i", "func idt<T>(v: T) -> i32 => 0\nfunc host(w: ref/(ref/i32 during p) during q) -> i32\n    origin q outlives static\n    let f: (ref/(ref/i32 during p) during q) -> i32 = idt<ref/(ref/i32 during static)>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("expl-part2-i", "func idt<T>(v: T) -> i32 => 0\nfunc host(w: ref/(ref/i32 during p) during q) -> i32\n    let f: (ref/(ref/i32 during p) during q) -> i32 = idt<ref/(ref/i32 during static)>\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 3:55 | UnprovenOriginContract_Kd 3:55")]
    [InlineData("expl-res-v", "func con<T>(a: ref/i32) -> Option<T> => .None\nfunc host() -> i32\n    let f: (ref/i32) -> Option<ref/i32> = con<ref/i32 during static>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("expl-res-i", "func con<T>(a: ref/i32) -> Option<T> => .None\nfunc host(p: ref/i32) -> i32\n    let f: (ref/i32) -> Option<ref/i32 during static> = con<ref/i32 during p>\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 3:57 | UnprovenOriginContract_Kd 3:57")]
    [InlineData("expl-nest-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc sk<T>(a: Sink<T>) -> i32 => 0\nfunc host() -> i32\n    let f: (Sink<ref/i32>) -> i32 = sk<ref/i32 during static>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("contfix-v", "struct Box<T>\n    public init() => ()\n    public func g<U>(a: T, b: U) -> i32 => 0\nfunc host(p: ref/i32) -> i32\n    origin p outlives static\n    let h: (ref/i32 during p, i32) -> i32 = Box<ref/i32 during static>.g\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("contfix-i", "struct Box<T>\n    public init() => ()\n    public func g<U>(a: T, b: U) -> i32 => 0\nfunc host(p: ref/i32) -> i32\n    let h: (ref/i32 during p, i32) -> i32 = Box<ref/i32 during static>.g\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 5:45")]
    [InlineData("inf-res2-v", "func fst<T>(a: ref/i32, b: T) -> T => b@move\nfunc host() -> i32\n    let f: (ref/i32, ref/i32 during static) -> ref/i32 = fst<ref/i32 during static>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ctl-res-v", "func con(a: ref/i32) -> Option<ref/i32 during static> => .None\nfunc host() -> i32\n    let f: (ref/i32) -> Option<ref/i32> = con\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ctl-res-i", "func con(a: ref/i32) -> Option<ref/i32> => .None\nfunc host() -> i32\n    let f: (ref/i32) -> Option<ref/i32 during static> = con\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 3:57")]
    [InlineData("ctl-res2-v", "func fst(a: ref/i32, b: ref/i32 during static) -> ref/i32 during static => b\nfunc host() -> i32\n    let f: (ref/i32, ref/i32 during static) -> ref/i32 = fst\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ctl-nest-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc sk(a: Sink<ref/i32 during static>) -> i32 => 0\nfunc host() -> i32\n    let f: (Sink<ref/i32>) -> i32 = sk\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("fn-two-v", "func f<T>(a: T, b: T) -> i32 => 0\nfunc host() -> i32\n    let g: ((ref/i32) -> i32, (ref/i32) -> i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("fn-two-i", "func f<T>(a: T, b: T) -> i32 => 0\nfunc host() -> i32\n    let g: ((ref/i32) -> i32, (i32) -> i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "TypeMismatch_Kd 3:54")]
    [InlineData("never-in-i", "func f(a: i32) -> i32 => 0\nfunc host() -> i32\n    let g: (Never) -> i32 = f\n    return 0\npublic func main() => ()\n", "TypeMismatch_Kd 3:29")]
    [InlineData("never-two-v", "func run(g: (Never) -> i32, n: i32) -> i32 => 0\nfunc run(g: (i32) -> i32, n: i64) -> i32 => 1\nfunc f(a: i32) -> i32 => 0\nfunc f(a: string) -> i32 => 0\nfunc host() -> i32\n    return run(f, 1)\npublic func main() => ()\n", "")]
    [InlineData("mixed-i", "func f<T, U>(a: T, b: T, c: U) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (ref/i32 during p, ref/i32 during q, ref/i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "MissingOriginBinding_Kd 3:67")]
    public void AWrittenTypeArgumentAgreesInStructure(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1, 10.8, 15.3.6, 15.6.1 (PLAN G379 (b)): parts of S that bind one slot and differ in Origins alone drop no candidate, in either
    // order of S's parameters (ord1, ord2). Each Origin of the slot takes its candidate over all of them, at the polarity they are recorded at
    // (pos-*), and the Constraints are proven once over it: refuted, the candidate drops (con-nown-ord*, x2con-*), Unknown, it does not
    // (nown-i, con-nown-i, cinown-ord*: accepted with the second `f` before; idc-*, idq-*: a lower bound that no candidate is, or not the one
    // `T is not U` names, was read as the slot's). Two spellings of one Function Type are one binding (two-*).
    // The selected one is judged after: at an invariant place its bindings are equal (slot-inv-eq-v) or its erasure fails, by an Item that is
    // not Owned and by its contract, two records (SPEC 7.7.4, 23.1.2; one TypeMismatch_Kd before); inf-res-i takes a per-call Origin of S.
    // Another candidate's slot is no limit of the selected one (meet-ng2-v).
    [Theory]
    [InlineData("nown-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:68")]
    [InlineData("cinown-ord1-i", "struct CI<A, B>\n    public let a: Option<A>\n    public let h: Option<(B) -> B>\n    public init()\n        self.a = .None\n        self.h = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: CI<ref/U during x, ref/U during z>, b: CI<ref/V during y, ref/V during w>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    origin p outlives static\n    origin r outlives static\n    origin s outlives static\n    let g: (CI<ref/i32 during p, ref/i32 during r>, CI<ref/i32 during q, ref/i32 during s>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 15:102")]
    [InlineData("cinown-ord2-i", "struct CI<A, B>\n    public let a: Option<A>\n    public let h: Option<(B) -> B>\n    public init()\n        self.a = .None\n        self.h = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: CI<ref/U during x, ref/U during z>, b: CI<ref/V during y, ref/V during w>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    origin p outlives static\n    origin r outlives static\n    origin s outlives static\n    let g: (CI<ref/i32 during q, ref/i32 during s>, CI<ref/i32 during p, ref/i32 during r>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 15:102")]
    [InlineData("cinown-v", "struct CI<A, B>\n    public let a: Option<A>\n    public let h: Option<(B) -> B>\n    public init()\n        self.a = .None\n        self.h = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: CI<ref/U during x, ref/U during z>, b: CI<ref/V during y, ref/V during w>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    origin p outlives static\n    origin q outlives static\n    origin r outlives static\n    origin s outlives static\n    let g: (CI<ref/i32 during p, ref/i32 during r>, CI<ref/i32 during q, ref/i32 during s>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("con-nown-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Sink<ref/U during x>, b: Sink<ref/V during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Sink<ref/i32 during p>, Sink<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:70")]
    [InlineData("con-nown-ord1-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Sink<ref/U during x>, b: Sink<ref/V during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Sink<ref/i32 during p>, Sink<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("con-nown-ord2-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Sink<ref/U during x>, b: Sink<ref/V during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Sink<ref/i32 during q>, Sink<ref/i32 during p>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("slot-two-i", "func f<T>(v: (T, i32)) -> T => $abort(\"x\")\nfunc f<T>(v: (ref/T during a, i32)) -> ref/T during static\n    T is Owned\n    return $abort(\"x\")\nfunc host() -> i32\n    let g: ((ref/i32, i32)) -> ref/i32 during static = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 6:56")]
    [InlineData("slot-two-v", "func f<T>(v: (T, i32)) -> T => $abort(\"x\")\nfunc f<T>(v: (ref/T during a, i32)) -> ref/T during static\n    T is Owned\n    return $abort(\"x\")\nfunc host() -> i32\n    let g: ((i64, i32)) -> i64 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pend-inv-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 8:68 | UnprovenOriginContract_Kd 8:68")]
    [InlineData("pend-inv-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc f(a: Inv<ref/i32 during x>, b: Inv<ref/i32 during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pend-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc f(a: Inv<ref/i32 during x>, b: Inv<ref/i32 during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pend-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc f(a: Inv<ref/i32 during x>, b: Inv<ref/i32 during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Inv<ref/i32 during q>, Inv<ref/i32 during p>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("slot-inv-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 6:68 | UnprovenOriginContract_Kd 6:68")]
    [InlineData("slot-inv-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32) -> i32\n    origin p outlives static\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during p>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("slot-inv-eq-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    origin q outlives static\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mix3-ord1-i", "struct SI<A, B>\n    public let g: Option<(A) -> i32>\n    public let h: Option<(B) -> B>\n    public init()\n        self.g = .None\n        self.h = .None\nfunc f<T>(a: T, b: T, c: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    let g: (SI<ref/i32 during p, ref/i32 during r>, SI<ref/i32 during q, ref/i32 during r>, SI<ref/i32 during p, ref/i32 during s>) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 9:142 | UnprovenOriginContract_Kd 9:142")]
    [InlineData("mix3-ord2-i", "struct SI<A, B>\n    public let g: Option<(A) -> i32>\n    public let h: Option<(B) -> B>\n    public init()\n        self.g = .None\n        self.h = .None\nfunc f<T>(a: T, b: T, c: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    let g: (SI<ref/i32 during p, ref/i32 during r>, SI<ref/i32 during p, ref/i32 during s>, SI<ref/i32 during q, ref/i32 during r>) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 9:142 | UnprovenOriginContract_Kd 9:142")]
    [InlineData("cie-i", "struct CI<A, B>\n    public let a: Option<A>\n    public let h: Option<(B) -> B>\n    public init()\n        self.a = .None\n        self.h = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(x: CI<ref/i32 during p, ref/i32 during r>, y: CI<ref/i32 during q, ref/i32 during s>) -> i32\n    origin p outlives static\n    origin r outlives static\n    return apply(f, x@move, y@move)\npublic func main() => ()\n", "UnprovenConstraint_Kd 14:18")]
    [InlineData("meet-ng2-i", "func f<T>(a: T, b: T) -> i32 => 0\nfunc f(a: Option<ref/i32 during static>, b: Option<ref/i32 during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Option<ref/i32 during p>, Option<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 4:74")]
    [InlineData("meet-ng2-v", "func f<T>(a: T, b: T) -> i32 => 0\nfunc f(a: Option<ref/i32 during x>, b: Option<ref/i32 during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Option<ref/i32 during p>, Option<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("inf-res-i", "func fst<T>(a: ref/i32, b: T) -> T => b@move\nfunc host() -> i32\n    let f: (ref/i32, ref/i32) -> ref/i32 during static = fst\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 3:58")]
    [InlineData("con-ord1-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Sink<ref/i32 during p>, Sink<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("con-ord2-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Sink<ref/i32 during q>, Sink<ref/i32 during p>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("con-own-ord1-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Sink<ref/i32 during p>, Sink<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("con-own-ord2-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Sink<ref/i32 during q>, Sink<ref/i32 during p>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mixeq-ord1-v", "struct SI<A, B>\n    public let g: Option<(A) -> i32>\n    public let h: Option<(B) -> B>\n    public init()\n        self.g = .None\n        self.h = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    origin p outlives static\n    origin r outlives static\n    origin s outlives static\n    let g: (SI<ref/i32 during p, ref/i32 during r>, SI<ref/i32 during q, ref/i32 during s>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mixeq-ord2-v", "struct SI<A, B>\n    public let g: Option<(A) -> i32>\n    public let h: Option<(B) -> B>\n    public init()\n        self.g = .None\n        self.h = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/i32) -> i32\n    origin p outlives static\n    origin r outlives static\n    origin s outlives static\n    let g: (SI<ref/i32 during q, ref/i32 during s>, SI<ref/i32 during p, ref/i32 during r>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("x2con-ord1-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W, X>(a: (Sink<ref/U during x>, Sink<ref/V during y>), b: (Sink<ref/W during z>, Sink<ref/X during w>)) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: ((Sink<ref/i32 during p>, Sink<ref/i32 during q>), (Sink<ref/i32 during q>, Sink<ref/i32 during p>)) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("x2con-mem-v", "struct SS<A, B>\n    public let g: Option<(A) -> i32>\n    public let h: Option<(B) -> i32>\n    public init()\n        self.g = .None\n        self.h = .None\nstruct M\n    public func f<T>(a: T, b: T) -> i32\n        T is not Owned\n        return 0\n    public func f<U, V, W, X>(a: SS<ref/U during x, ref/V during y>, b: SS<ref/W during z, ref/X during w>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (SS<ref/i32 during p, ref/i32 during q>, SS<ref/i32 during q, ref/i32 during p>) -> i32 = M.f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("x2con-ctl-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W, X>(a: (Sink<ref/U during x>, Sink<ref/V during y>), b: (Sink<ref/W during z>, Sink<ref/X during w>)) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: ((Sink<ref/i32 during p>, Sink<ref/i32 during q>), (Sink<ref/i32 during q>, Sink<ref/i32 during p>)) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:122")]
    [InlineData("x2inv-ctl-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W, X>(a: (Inv<ref/U during x>, Inv<ref/V during y>), b: (Inv<ref/W during z>, Inv<ref/X during w>)) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: ((Inv<ref/i32 during p>, Inv<ref/i32 during q>), (Inv<ref/i32 during q>, Inv<ref/i32 during p>)) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:118")]
    [InlineData("idc-ord1-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Sink<ref/A during x>, b: Sink<ref/B during y>, c: Sink<ref/C during z>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin q outlives p\n    let g: (Sink<ref/i32 during p>, Sink<ref/i32 during q>, Sink<ref/i32 during p>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:94")]
    [InlineData("idc-ord2-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Sink<ref/A during x>, b: Sink<ref/B during y>, c: Sink<ref/C during z>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin q outlives p\n    let g: (Sink<ref/i32 during q>, Sink<ref/i32 during p>, Sink<ref/i32 during p>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:94")]
    [InlineData("idq-ord1-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Sink<ref/A during oa>, b: Sink<ref/B during ob>, c: Sink<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    let g: (Sink<ref/i32 during p>, Sink<ref/i32 during q>, Sink<ref/i32 during p>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:94")]
    [InlineData("two-nown-v", "func f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Option<U>, b: Option<V>) -> i32 => 1\nfunc host() -> i32\n    let g: (Option<(ref/i32) -> ref/i32>, Option<(ref/i32) -> ref/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("two-nown-F-v", "func apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Option<U>, b: Option<V>) -> i32 => 1\nfunc host(x: Option<(ref/i32) -> ref/i32>, y: Option<(ref/i32) -> ref/i32>) -> i32\n    return apply(f, x@move, y@move)\npublic func main() => ()\n", "")]
    [InlineData("two-spell-v", "func f<T>(a: T, b: T) -> i32 => 0\nfunc host() -> i32\n    let g: (Option<(ref/i32) -> i32>, Option<(ref/i32) -> i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pos-own-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: Sink<T>, b: Sink<T>) -> i32\n    T is Owned\n    return 0\nfunc host(q: ref/i32) -> i32\n    let g: (Sink<ref/i32 during static>, Sink<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pos-inv-eq-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    origin q outlives static\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pos-con-ord1-v", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: Sink<T>, b: Sink<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Sink<ref/U during x>, b: Sink<ref/V during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Sink<ref/i32 during p>, Sink<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    public void BindingsOfOneSlotDecideNoSelection(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1, 15.3.6 (the owner's O-1183 (B)): an Origin that equalities bind to several Origins not proven equal is equal to none of them while a Constraint
    // of its candidate is judged, whatever the order of S's parameters: `T is not Owned` and `T is not U` are Unknown, and the first `f` stays beside
    // the second (accepted before; xs-*, idq2-*, nc3-*, meet-bound-i are invalid under any reading; idq2-*, nc3-*, meet-bound-i: a lower bound that
    // outlives no other is no candidate either; nown-one-i: one `f`, refused as before, its Constraint now Unknown beside the unproven p == q). Where a region of the
    // body has no answer yet, the candidate is refused at the end instead (reg1-v, reg2-ord1-v; ACandidateOverAnOpenRegionIsDecidedAtTheEnd), unless its names decide it
    // (uniq-*, none-*). A Constraint that needs no such value is judged as ever (copy-pq-v, other-reg-v).
    [Theory]
    [InlineData("nown-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:68")]
    [InlineData("nown-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Inv<ref/i32 during q>, Inv<ref/i32 during p>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:68")]
    [InlineData("x2inv-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W, X>(a: (Inv<ref/U during x>, Inv<ref/V during y>), b: (Inv<ref/W during z>, Inv<ref/X during w>)) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: ((Inv<ref/i32 during p>, Inv<ref/i32 during q>), (Inv<ref/i32 during q>, Inv<ref/i32 during p>)) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:118")]
    [InlineData("pos-inv-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:68")]
    [InlineData("pos-inv-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Inv<ref/i32 during q>, Inv<ref/i32 during p>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:68")]
    [InlineData("idn-ord1", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U, d: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D>(a: Inv<ref/A during x>, b: Inv<ref/B during y>, c: Inv<ref/C during z>, d: Inv<ref/D during w>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>, Inv<ref/i32 during r>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:114")]
    [InlineData("idn-ord2", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U, d: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D>(a: Inv<ref/A during x>, b: Inv<ref/B during y>, c: Inv<ref/C during z>, d: Inv<ref/D during w>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    let g: (Inv<ref/i32 during q>, Inv<ref/i32 during p>, Inv<ref/i32 during q>, Inv<ref/i32 during r>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:114")]
    [InlineData("ide-ord1", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    origin p outlives r\n    origin r outlives p\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>, Inv<ref/i32 during r>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 11:91")]
    [InlineData("ide-ord2", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    origin p outlives r\n    origin r outlives p\n    let g: (Inv<ref/i32 during q>, Inv<ref/i32 during p>, Inv<ref/i32 during r>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 11:91")]
    [InlineData("ct-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nstruct Box<V>\n    public init() => ()\n    public func f<T>(a: T, b: T) -> i32\n        T is not Inv<V>\n        return 0\n    public func f<A, B>(a: Inv<ref/A during x>, b: Inv<ref/B during y>) -> i32 => 1\nfunc host(x: Inv<ref/i32 during p>, y: Inv<ref/i32 during q>) -> i32\n    return apply(Box<ref/i32 during p>.f, x@move, y@move)\npublic func main() => ()\n", "AmbiguousBinding_Kd 14:18")]
    [InlineData("ct-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nstruct Box<V>\n    public init() => ()\n    public func f<T>(a: T, b: T) -> i32\n        T is not Inv<V>\n        return 0\n    public func f<A, B>(a: Inv<ref/A during x>, b: Inv<ref/B during y>) -> i32 => 1\nfunc host(x: Inv<ref/i32 during p>, y: Inv<ref/i32 during q>) -> i32\n    return apply(Box<ref/i32 during p>.f, y@move, x@move)\npublic func main() => ()\n", "AmbiguousBinding_Kd 14:18")]
    [InlineData("xs-own-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: U) -> i32\n    U is not Owned\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during x>, b: Inv<ref/B during y>, c: Option<ref/C during z>) -> i32 => 1\nfunc host(p: ref/i32) -> i32\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during p>, Option<ref/i32 during p>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:99")]
    [InlineData("xs-idn-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, V>(a: Inv<T>, b: Inv<T>, c: U, d: V) -> i32\n    U is not V\n    return 0\nfunc f<A, B, C, D>(a: Inv<ref/A during x>, b: Inv<ref/B during y>, c: Option<ref/C during z>, d: Option<ref/D during w>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>, Option<ref/i32 during p>, Option<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:120")]
    [InlineData("idq2-ord1-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U, d: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D>(a: Sink<ref/A during oa>, b: Sink<ref/B during ob>, c: Sink<ref/C during oc>, d: Sink<ref/D during od>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    let g: (Sink<ref/i32 during p>, Sink<ref/i32 during q>, Sink<ref/i32 during p>, Sink<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:118")]
    [InlineData("idq2-ord2-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U, d: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D>(a: Sink<ref/A during oa>, b: Sink<ref/B during ob>, c: Sink<ref/C during oc>, d: Sink<ref/D during od>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    let g: (Sink<ref/i32 during p>, Sink<ref/i32 during q>, Sink<ref/i32 during q>, Sink<ref/i32 during p>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:118")]
    [InlineData("nc3-ord1-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: T, d: U, e: U, h: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D, E, G>(a: Sink<ref/A during oa>, b: Sink<ref/B during ob>, c: Sink<ref/C during oc>, d: Sink<ref/D during od>, e: Sink<ref/E during oe>, h: Sink<ref/G during og>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n    origin p outlives r\n    let g: (Sink<ref/i32 during p>, Sink<ref/i32 during q>, Sink<ref/i32 during r>, Sink<ref/i32 during p>, Sink<ref/i32 during r>, Sink<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:166")]
    [InlineData("meet-bound-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Sink<ref/A during oa>, b: Sink<ref/B during ob>, c: Sink<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Sink<ref/i32 during p>, Sink<ref/i32 during q>, Sink<ref/i32 during (p and q)>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:102")]
    [InlineData("reg1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W, X>(a: (Inv<ref/U during x>, Inv<ref/V during y>), b: (Inv<ref/W during z>, Inv<ref/X during w>)) -> i32 => 1\nfunc host(p: ref/i32 during static, q: ref/i32, r: ref/i32) -> i32\n    var v = p\n    var w = p\n    let g: ((Inv<ref/i32 during v>, Inv<ref/i32 during static>), (Inv<ref/i32 during r>, Inv<ref/i32 during static>)) -> i32 = f\n    v = p\n    w = p\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 11:128")]
    [InlineData("reg2-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W, X>(a: (Inv<ref/U during x>, Inv<ref/V during y>), b: (Inv<ref/W during z>, Inv<ref/X during w>)) -> i32 => 1\nfunc host(p: ref/i32 during static, q: ref/i32, r: ref/i32) -> i32\n    var v = p\n    var w = p\n    let g: ((Inv<ref/i32 during v>, Inv<ref/i32 during q>), (Inv<ref/i32 during r>, Inv<ref/i32 during w>)) -> i32 = f\n    v = p\n    w = p\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 11:118")]
    [InlineData("copy-pq-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Copy\n    return 0\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("other-reg-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    U is not Owned\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during x>, b: Inv<ref/B during y>, c: C) -> i32 => 1\nfunc host(p: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during w>, i32) -> i32 = f\n    v = b\n    w = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("uniq-let-v", "func two<T>(a: uniq/T, b: uniq/T) -> i32\n    T is Owned\n    return 1\nfunc host(s: ref/i32 during static) -> i32\n    var x = s\n    var y = s\n    let g: (uniq/(ref/i32 during x), uniq/(ref/i32 during y)) -> i32 = two\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("uniq-let-i", "func two<T>(a: uniq/T, b: uniq/T) -> i32\n    T is Owned\n    return 1\nfunc host(s: ref/i32 during static, q: ref/i32) -> i32\n    var x = s\n    var y = q\n    let g: (uniq/(ref/i32 during x), uniq/(ref/i32 during y)) -> i32 = two\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 7:72")]
    [InlineData("uniq-S-v", "func apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc two<T>(a: uniq/T, b: uniq/T) -> i32\n    T is Owned\n    return 1\nfunc run(f: (uniq/(ref/i32 during j), uniq/(ref/i32 during k)) -> i32, x: uniq/(ref/i32 during j), y: uniq/(ref/i32 during k)) -> i32 => 0\nfunc host(s: ref/i32 during static) -> i32\n    var x = s\n    var y = s\n    return run(two, x@uniq, y@uniq)\npublic func main() => ()\n", "")]
    [InlineData("none-var-F-ord1", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc one<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is Owned\n    return 1\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc host(a: Inv<ref/i32 during static>) -> i32\n    var y = Inv<ref/i32>.init()\n    return apply(one, a@move, y@move)\npublic func main() => ()\n", "")]
    [InlineData("none-var-F-ord2", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc one<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is Owned\n    return 1\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc host(a: Inv<ref/i32 during static>) -> i32\n    var y = Inv<ref/i32>.init()\n    return apply(one, y@move, a@move)\npublic func main() => ()\n", "")]
    [InlineData("nown-one-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Inv<ref/i32 during q>, Inv<ref/i32 during p>) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 9:68 | UnprovenOriginContract_Kd 9:68")]
    public void AnOriginOfUnequalOriginsDecidesNoConstraint(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1, 10.8, 15.3.6 (PLAN G379 (b); the owner's O-1183 (B)): what the Constraints read of a slot is a function of the set of its bindings: every order of
    // S's parameters has one answer, the same records at the same place. `holder` puts them at an equality (Inv), an upper bound (Option) or a lower one (Sink); a set's
    // letters: s static, p p1, q q1 with q1 == p1, v and w `var` regions at static, m the meet (v and p1), n a region without a candidate, l one that leads on to
    // c1.s == p1. A `not` clause drops the first of two `f` where it is refuted; any other stands on the one `f`.
    [Theory]
    [InlineData("Inv", "T is not Owned", "vs vw ns nv svw", "vp pq mp lp vl psv pqv")]
    [InlineData("Inv", "T is not U at p1", "pq mp np lp", "vp vs vw ns nv vl pqv")]
    [InlineData("Inv", "T is Owned", "vs vw ns", "pq")]
    [InlineData("Option", "T is not Owned", "vs vw ns nv", "vp pq mp vl np")]
    [InlineData("Option", "T is not U at p1", "vp pq mp np vl psv", "vs vw ns nv")]
    [InlineData("Sink", "T is not Owned", "vs ns psv", "vw vp pq mp lp vl nv")]
    [InlineData("Sink", "T is not U at p1", "vp pq mp np pqv", "vs vw ns nv psv")]
    [InlineData("Sink", "T is U at static", "vs", "vp pq")]
    public void TheConstraintsOfASlotReadItsBindingsAsASet(string holder, string clause, string accepted, string refused)
    {
        var wrong = new List<string>();
        foreach (var set in (accepted + " / " + refused).Split(' '))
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
            var (type, bindings) = (clause.Split(" at ")[0], set.Select(x => $"{holder}<ref/i32 during {Name(x)}>").Append(other is null ? "i32" : $"Inv<ref/i32 during {other}>"));
            var (slots, parts) = (string.Join(", ", set.Select((_, i) => $"a{i}: {holder}<T>")), string.Join(", ", set.Select((_, i) => $"a{i}: {holder}<ref/A{i} during o{i}>")));
            return "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\n" +
                "struct D {s}\n    public let r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\n" +
                "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
                $"func f<T, U>({slots}, c: {(other is null ? "U" : "Inv<U>")}, n: i32) -> i32\n    {type}\n    return 0\n" +
                (clause.Contains(" not ") ? $"func f<{string.Join(", ", set.Select((_, i) => $"A{i}"))}, E, N>({parts}, c: {(other is null ? "E" : "Inv<ref/E during oc>")}, n: N) -> i32\n    N is i32\n    return 1\n" : string.Empty) +
                "func host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, c: C{c1}) -> i32\n    origin q1 == p1\n    origin c1.s == p1\n    var v = s\n    var w = s\n" +
                $"    var k: Option<D{{n}}> = .None\n    var j: Option<C{{x}}> = .Some(c@move)\n    let g: ({string.Join(", ", bindings)}, i32) -> i32 = f\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n";
        }

        static string Name(char entry) => entry switch { 's' => "static", 'p' => "p1", 'q' => "q1", 'm' => "(v and p1)", 'n' => "n.s", 'l' => "x.s", _ => entry.ToString() };
    }

    // SPEC 10.1, 10.4, 15.3.6 (PLAN G379 (b); the owner's O-1183 (B)): a candidate that S binds one slot apart in is decided by what its bindings are once every region of
    // the body has its answer. Until then it applies where its clauses hold over the names, and else falls and is owed whole (JudgeRefutation), each such candidate by itself
    // (lost-*): refuted at the end, it stays dropped (renT-*-v, endC-not*-v, enc-nown-v); applying there, it is no better than another with slots (10.4), so the
    // reference is refused (renT-ctl-*, endC-late, endC-q; endC-let, endC-named are ambiguous at once), but one without a slot is better whatever the clause says
    // (endN-*). An outer selection owes nothing, and a candidate falls there as where no common Type of the bindings holds the clause (query*, qout-*, qsf-*, qcyc-*). An
    // Origin that a local's open initializer still infers waits like a region without an answer (ini-*). A candidate whose slots have one binding each reads its names
    // as ever (cb-*).
    [Theory]
    [InlineData("renT-eq-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    var v = s\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during q1>, Inv<ref/i32 during q1>) -> i32 = f\n    v = q\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("renT-eq-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    var v = s\n    let g: (Inv<ref/i32 during q1>, Inv<ref/i32 during v>, Inv<ref/i32 during q1>) -> i32 = f\n    v = q\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("renT-equ-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    var v = s\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during q1>, Inv<ref/i32 during v>) -> i32 = f\n    v = q\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("renT-uniq-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    var v = s\n    var w = q\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during w>, Inv<ref/i32 during w>) -> i32 = f\n    v = w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("renT-cross-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    var v = p\n    var w = q\n    let g: (Inv<ref/i32 during w>, Inv<ref/i32 during v>, Inv<ref/i32 during w>) -> i32 = f\n    v = q\n    w = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("renT-ctl-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    var v = s\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during q1>, Inv<ref/i32 during q1>) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 13:93")]
    [InlineData("renT-ctl-ord2-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    var v = s\n    let g: (Inv<ref/i32 during q1>, Inv<ref/i32 during v>, Inv<ref/i32 during q1>) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 13:93")]
    [InlineData("endC-not-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: A, b: B, c: C) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1) -> i32\n    var v = s\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during q1>.init()\n    let z = Inv<ref/i32 during q1>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main() => ()\n", "")]
    [InlineData("endC-notv-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: A, b: B, c: C) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1) -> i32\n    var v = s\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during q1>.init()\n    let z = Inv<ref/i32 during v>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main() => ()\n", "")]
    [InlineData("endN-late", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f(a: Inv<ref/i32 during oa>, b: Inv<ref/i32 during ob>, c: Inv<ref/i32 during oc>) -> i32 => 2\nfunc host(s: ref/i32 during s1, q: ref/i32 during q1) -> i32\n    origin s1 outlives q1\n    var v = s\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during q1>.init()\n    let z = Inv<ref/i32 during v>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "")]
    [InlineData("endN-q", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f(a: Inv<ref/i32 during oa>, b: Inv<ref/i32 during ob>, c: Inv<ref/i32 during oc>) -> i32 => 2\nfunc host(s: ref/i32 during s1, q: ref/i32 during q1) -> i32\n    origin s1 outlives q1\n    var v = q\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during q1>.init()\n    let z = Inv<ref/i32 during v>.init()\n    let r = apply(f, x@move, y@move, z@move)\n\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "")]
    [InlineData("endN-own", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is Owned\n    return 1\nfunc f(a: Inv<ref/i32 during oa>, b: Inv<ref/i32 during ob>, c: Inv<ref/i32 during oc>) -> i32 => 2\nfunc host(s: ref/i32 during s1, q: ref/i32 during q1) -> i32\n    origin s1 outlives q1\n    var v = s\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during q1>.init()\n    let z = Inv<ref/i32 during v>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "")]
    [InlineData("endN-named", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f(a: Inv<ref/i32 during oa>, b: Inv<ref/i32 during ob>, c: Inv<ref/i32 during oc>) -> i32 => 2\nfunc host(s: ref/i32 during s1, q: ref/i32 during q1) -> i32\n    origin s1 outlives q1\n    var v = s\n    let x = Inv<ref/i32 during q1>.init()\n    let y = Inv<ref/i32 during q1>.init()\n    let z = Inv<ref/i32 during q1>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "")]
    [InlineData("endC-late", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f<A, B, C>(a: A, b: B, c: C) -> i32 => 2\nfunc host(s: ref/i32 during s1, q: ref/i32 during q1) -> i32\n    origin s1 outlives q1\n    var v = s\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during q1>.init()\n    let z = Inv<ref/i32 during v>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "Unsupported_Kd 17:19")]
    [InlineData("endC-q", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f<A, B, C>(a: A, b: B, c: C) -> i32 => 2\nfunc host(s: ref/i32 during s1, q: ref/i32 during q1) -> i32\n    origin s1 outlives q1\n    var v = q\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during q1>.init()\n    let z = Inv<ref/i32 during v>.init()\n    let r = apply(f, x@move, y@move, z@move)\n\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "Unsupported_Kd 17:19")]
    [InlineData("endC-let", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f<A, B, C>(a: A, b: B, c: C) -> i32 => 2\nfunc host(s: ref/i32 during s1, q: ref/i32 during q1) -> i32\n    origin s1 outlives q1\n    let v = q\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during q1>.init()\n    let z = Inv<ref/i32 during v>.init()\n    let r = apply(f, x@move, y@move, z@move)\n\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "AmbiguousBinding_Kd 17:19")]
    [InlineData("endC-named", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return f(x@move, y@move, z@move)\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is U\n    return 1\nfunc f<A, B, C>(a: A, b: B, c: C) -> i32 => 2\nfunc host(s: ref/i32 during s1, q: ref/i32 during q1) -> i32\n    origin s1 outlives q1\n    var v = s\n    let x = Inv<ref/i32 during q1>.init()\n    let y = Inv<ref/i32 during q1>.init()\n    let z = Inv<ref/i32 during q1>.init()\n    let r = apply(f, x@move, y@move, z@move)\n    v = q\n    return r\npublic func main()\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(host(a@ref, b@ref))\")\n", "AmbiguousBinding_Kd 17:19")]
    [InlineData("lost-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<U>) -> i32\n    T is not Owned\n    return 0\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(s: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during w>) -> i32 = f\n    v = s\n    w = b\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 14:68")]
    [InlineData("lost-ord2-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 2\nfunc f<T, U>(a: Inv<T>, b: Inv<U>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(s: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during w>) -> i32 = f\n    v = s\n    w = b\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 14:68")]
    [InlineData("lost-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<U>) -> i32\n    T is not Owned\n    return 0\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(s: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during w>) -> i32 = f\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("idreg-vp-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var v = p\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during p1>, Inv<ref/i32 during p1>) -> i32 = f\n    v = q\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 10:93")]
    [InlineData("idreg-pv-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var v = p\n    let g: (Inv<ref/i32 during p1>, Inv<ref/i32 during v>, Inv<ref/i32 during p1>) -> i32 = f\n    v = q\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 10:93")]
    [InlineData("meet-nown-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, c: bool, b: ref/i32 during b1) -> i32\n    origin p1 outlives static\n    var v = s\n    let x = if c => v else => p\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during x>) -> i32 = f\n    v = b\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 12:73")]
    [InlineData("enc-nown-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(s: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let c = func () -> i32\n        let g: (Inv<ref/i32 during v>, Inv<ref/i32 during w>) -> i32 = f\n        return 0\n    v = s\n    w = s\n    return c()\npublic func main() => ()\n", "")]
    [InlineData("enc-nown-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(s: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let c = func () -> i32\n        let g: (Inv<ref/i32 during v>, Inv<ref/i32 during w>) -> i32 = f\n        return 0\n    v = s\n    w = b\n    return c()\npublic func main() => ()\n", "UnprovenConstraint_Kd 12:72")]
    [InlineData("query2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: U) -> i32\n    U is Option<i32>\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: C) -> i32\n    C is i32\n    return 1\nfunc run<X, Y>(h: (X, Y, i32) -> i32, x: X, y: Y) -> i32 => 0\nfunc run<X, Y>(h: (X, Y, bool) -> i32, x: X, y: Y) -> i32 => 1\nfunc host(s: ref/i32 during static) -> i32\n    var v = s\n    var w = s\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during w>.init()\n    let r = run(f, x@move, y@move)\n    v = s\n    w = s\n    return r\npublic func main() => ()\n", "")]
    [InlineData("query4-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: U) -> i32\n    T is Option<i32>\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: C) -> i32\n    C is i32\n    return 1\nfunc run<X, Y>(h: (X, Y, i32) -> i32, x: X, y: Y) -> i32 => 0\nfunc run<X, Y>(h: (X, Y, bool) -> i32, x: X, y: Y) -> i32 => 1\nfunc host(s: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during w>.init()\n    let r = run(f, x@move, y@move)\n    v = s\n    w = s\n    return r\npublic func main() => ()\n", "")]
    [InlineData("query5-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: U) -> i32\n    U is Option<i32>\n    T is Owned\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: C) -> i32\n    C is i32\n    return 1\nfunc run<X, Y>(h: (X, Y, i32) -> i32, x: X, y: Y) -> i32 => 0\nfunc run<X, Y>(h: (X, Y, bool) -> i32, x: X, y: Y) -> i32 => 1\nfunc host(s: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during w>.init()\n    let r = run(f, x@move, y@move)\n    v = s\n    w = s\n    return r\npublic func main() => ()\n", "")]
    [InlineData("qout-inv-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T>(a: T, b: T, c: bool) -> i32\n    T is not Owned\n    return 0\nfunc f<A, B>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: i32) -> i32 => 1\nfunc run<X, Y>(h: (X, Y, i32) -> i32, x: X, y: Y) -> i32 => 0\nfunc run<X, Y>(h: (X, Y, bool) -> i32, x: X, y: Y) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during w>.init()\n    let r = run(f, x@move, y@move)\n    v = s\n    w = s\n    return r\npublic func main() => ()\n", "")]
    [InlineData("qout-own-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>, c: bool) -> i32\n    T is not Owned\n    return 0\nfunc f<A, B>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: i32) -> i32 => 1\nfunc run<X, Y>(h: (X, Y, i32) -> i32, x: X, y: Y) -> i32 => 0\nfunc run<X, Y>(h: (X, Y, bool) -> i32, x: X, y: Y) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during w>.init()\n    let r = run(f, x@move, y@move)\n    v = s\n    w = b\n    return r\npublic func main() => ()\n", "AmbiguousBinding_Kd 18:13")]
    [InlineData("qout-fix-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>, c: bool) -> i32\n    T is not Owned\n    return 0\nfunc f<A, B>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: i32) -> i32 => 1\nfunc run<X, Y>(h: (X, Y, i32) -> i32, x: X, y: Y) -> i32 => 0\nfunc run<X, Y>(h: (X, Y, bool) -> i32, x: X, y: Y) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let x = Inv<ref/i32 during v>.init()\n    let y = Inv<ref/i32 during static>.init()\n    let r = run(f, x@move, y@move)\n    v = b\n    return r\npublic func main() => ()\n", "AmbiguousBinding_Kd 18:13")]
    [InlineData("qsf-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, N>(a: T, b: T, c: U, n: N) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>, n: N) -> i32\n    N is i32\n    return 1\nfunc run<X, Y, Z>(h: (X, Y, Z, i32) -> i32, x: X, y: Y, z: Z) -> i32 => 0\nfunc run<X, Y, Z>(h: (X, Y, Z, bool) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc host(s: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let a = Inv<ref/i32 during v>.init()\n    let e = Inv<ref/i32 during w>.init()\n    let d = Inv<ref/i32 during v>.init()\n    let y = run(f, a@move, e@move, d@move)\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("qsf-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, N>(a: T, b: T, c: U, n: N) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>, n: N) -> i32\n    N is i32\n    return 1\nfunc run<X, Y, Z>(h: (X, Y, Z, i32) -> i32, x: X, y: Y, z: Z) -> i32 => 0\nfunc run<X, Y, Z>(h: (X, Y, Z, bool) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc host(s: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let a = Inv<ref/i32 during w>.init()\n    let e = Inv<ref/i32 during v>.init()\n    let d = Inv<ref/i32 during v>.init()\n    let y = run(f, a@move, e@move, d@move)\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("qsf-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, N>(a: T, b: T, c: U, n: N) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>, n: N) -> i32\n    N is i32\n    return 1\nfunc run<X, Y, Z>(h: (X, Y, Z, i32) -> i32, x: X, y: Y, z: Z) -> i32 => 0\nfunc run<X, Y, Z>(h: (X, Y, Z, bool) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc host(s: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let a = Inv<ref/i32 during v>.init()\n    let e = Inv<ref/i32 during w>.init()\n    let d = Inv<ref/i32 during v>.init()\n    let y = run(f, a@move, e@move, d@move)\n    w = b\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 18:17")]
    [InlineData("qcyc-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, N>(a: T, b: T, c: U, n: N) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>, n: N) -> i32\n    N is i32\n    return 1\nfunc run<X, Y, Z>(h: (X, Y, Z, i32) -> i32, x: X, y: Y, z: Z) -> i32 => 0\nfunc run<X, Y, Z>(h: (X, Y, Z, bool) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1) -> i32\n    var v = s\n    var w = v\n    v = w\n    let a = Inv<ref/i32 during v>.init()\n    let b = Inv<ref/i32 during w>.init()\n    let c = Inv<ref/i32 during v>.init()\n    let y = run(f, a@move, b@move, c@move)\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("qcyc-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, N>(a: T, b: T, c: U, n: N) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>, n: N) -> i32\n    N is i32\n    return 1\nfunc run<X, Y, Z>(h: (X, Y, Z, i32) -> i32, x: X, y: Y, z: Z) -> i32 => 0\nfunc run<X, Y, Z>(h: (X, Y, Z, bool) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1) -> i32\n    var v = s\n    var w = v\n    v = w\n    let a = Inv<ref/i32 during w>.init()\n    let b = Inv<ref/i32 during v>.init()\n    let c = Inv<ref/i32 during v>.init()\n    let y = run(f, a@move, b@move, c@move)\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("qcyc-w1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, N>(a: T, b: T, c: U, n: N) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>, n: N) -> i32\n    N is i32\n    return 1\nfunc run<X, Y, Z>(h: (X, Y, Z, i32) -> i32, x: X, y: Y, z: Z) -> i32 => 0\nfunc run<X, Y, Z>(h: (X, Y, Z, bool) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1) -> i32\n    var v = s\n    var w = v\n    v = w\n    let a = Inv<ref/i32 during v>.init()\n    let b = Inv<ref/i32 during w>.init()\n    let c = Inv<ref/i32 during w>.init()\n    let y = run(f, a@move, b@move, c@move)\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("cb-apply-v", "func call<F, X>(f: F, x: X) -> i32\n    F is Callable<(X) -> i32>\n    return 0\nfunc h(x: ref/i32) -> i32 => 0\nfunc apply<G, A, B>(g: G, a: A, b: B) -> i32\n    G is Callable<(A, B) -> i32>\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1) -> i32\n    var v = p\n    let k: (ref/i32 during v) -> i32 = h\n    let y = apply(call, k@move, v)\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("cb-ref-v", "func call<F, X>(f: F, x: X) -> i32\n    F is Callable<(X) -> i32>\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1) -> i32\n    var v = s\n    let g: ((ref/i32 during v) -> i32, ref/i32 during v) -> i32 = call\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-ann-a-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    let g: (Inv<ref/i32 during q1>, Inv<ref/i32>, Inv<ref/i32 during q1>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-let-a-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    let r = apply(f, Inv<ref/i32 during q1>.init(), Inv<ref/i32>.init(), Inv<ref/i32 during q1>.init())\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-let-b-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    let r = apply(f, Inv<ref/i32>.init(), Inv<ref/i32 during q1>.init(), Inv<ref/i32 during q1>.init())\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-let-a-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    let r = apply(f, Inv<ref/i32 during q1>.init(), Inv<ref/i32>.init(), Inv<ref/i32 during static>.init())\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 16:19")]
    [InlineData("ini-i-let-b-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    let r = apply(f, Inv<ref/i32>.init(), Inv<ref/i32 during q1>.init(), Inv<ref/i32 during static>.init())\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 16:19")]
    [InlineData("ini-i-var-a-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    var r = apply(f, Inv<ref/i32 during q1>.init(), Inv<ref/i32>.init(), Inv<ref/i32 during q1>.init())\n    r = 2\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-if-b-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    let r = if c => apply(f, Inv<ref/i32>.init(), Inv<ref/i32 during q1>.init(), Inv<ref/i32 during q1>.init()) else => 1\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-nest-a-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    let r = id(apply(f, Inv<ref/i32 during q1>.init(), Inv<ref/i32>.init(), Inv<ref/i32 during q1>.init()))\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-nest-b-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    let r = id(apply(f, Inv<ref/i32>.init(), Inv<ref/i32 during q1>.init(), Inv<ref/i32 during static>.init()))\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 16:22")]
    [InlineData("ini-i-lat-a-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    var r = snd(f, Inv<ref/i32 during q1>.init(), Inv<ref/i32>.init(), Inv<ref/i32 during q1>.init())\n    r = Inv<ref/i32 during q1>.init()\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-i-lat-a-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    var r = snd(f, Inv<ref/i32 during q1>.init(), Inv<ref/i32>.init(), Inv<ref/i32 during q1>.init())\n    r = Inv<ref/i32 during b1>.init()\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 16:17")]
    [InlineData("ini-i-lat-b-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    var r = fst(f, Inv<ref/i32>.init(), Inv<ref/i32 during q1>.init(), Inv<ref/i32 during q1>.init())\n    r = Inv<ref/i32 during b1>.init()\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 16:17")]
    [InlineData("ini-o-let-a-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Option<T>, b: Option<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Option<ref/A during oa>, b: Option<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    let r = apply(f, Option<ref/i32 during q1>.None, Option<ref/i32>.None, Inv<ref/i32 during q1>.init())\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ini-o-own-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Option<T>, b: Option<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Option<ref/A during oa>, b: Option<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    var x = Option<ref/i32>.None\n    var r = snd(f, Option<ref/i32 during q1>.None, x@move, Inv<ref/i32 during q1>.init())\n    r = Option<ref/i32 during b1>.None\n    x = Option<ref/i32 during b1>.None\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 17:17")]
    [InlineData("ini-o-own-ord2-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc fst<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> X => x@move\nfunc snd<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> Y => y@move\nfunc id(x: i32) -> i32 => x\nfunc f<T, U>(a: Option<T>, b: Option<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Option<ref/A during oa>, b: Option<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1, c: bool) -> i32\n    var x = Option<ref/i32>.None\n    var r = fst(f, x@move, Option<ref/i32 during q1>.None, Inv<ref/i32 during q1>.init())\n    r = Option<ref/i32 during b1>.None\n    x = Option<ref/i32 during b1>.None\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 17:17")]
    public void ACandidateOverAnOpenRegionIsDecidedAtTheEnd(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 15.3.6 ("What a bound gives", "No candidate"), 15.6.5: what each binding gives its slot: a region its value, on both sides of a comparison (idreg-*, idch-*, idcy-*,
    // mixO-*) and in the container (boxn-*); a meet its operands' where each has one, else its own name (meet-nown-*, mw-*); at a lower bound a region nothing, and no value
    // where it leads on (lowr*, lowk-*, lowm-*, low3-*, lowu-i); an Origin of some Semantics cases no value for the others, its sources there read as one (casef-*, s5x-*, s5b-*); two regions
    // without a candidate one name where each outlives the other (noccyc-*); Origins proven equal one name in every slot (eqid-*, noceq-*); a local Borrow beside a
    // meet with it its own (pbqr-*). Every part of S is a binding, one of the same Type included (dup-*, out3-*).
    [Theory]
    [InlineData("idreg-vp-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var v = p\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during p1>, Inv<ref/i32 during p1>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("idreg-vw-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during w>, Inv<ref/i32 during p1>) -> i32 = f\n    v = p\n    w = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("meet-nown-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, c: bool) -> i32\n    origin p1 outlives static\n    var v = s\n    let x = if c => v else => p\n    let g: (Inv<ref/i32 during x>, Inv<ref/i32 during static>) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("meet-nown-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, c: bool) -> i32\n    origin p1 outlives static\n    var v = s\n    let x = if c => v else => p\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during x>) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mixO-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not Inv<U>\n    return 0\nfunc f<A, B, C>(a: Inv<Option<ref/A during oa>>, b: Inv<Option<ref/B during ob>>, c: Option<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var v = p\n    let g: (Inv<Option<ref/i32 during v>>, Inv<Option<ref/i32 during p1>>, Option<ref/i32 during v>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mixO-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not Inv<U>\n    return 0\nfunc f<A, B, C>(a: Inv<Option<ref/A during oa>>, b: Inv<Option<ref/B during ob>>, c: Option<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var v = p\n    let g: (Inv<Option<ref/i32 during p1>>, Inv<Option<ref/i32 during v>>, Option<ref/i32 during v>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mixO-p-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not Inv<U>\n    return 0\nfunc f<A, B, C>(a: Inv<Option<ref/A during oa>>, b: Inv<Option<ref/B during ob>>, c: Option<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var v = p\n    let g: (Inv<Option<ref/i32 during v>>, Inv<Option<ref/i32 during p1>>, Option<ref/i32 during p1>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("boxn-s-pv-v-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Box<P>\n    public let g: Option<(P) -> P>\n    public init() => self.g = .None\n    public func h<T>(a: T, b: T) -> i32\n        T is not P\n        return 0\n    public func h<A, B>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    origin p1 outlives static\n    var v = p\n    let g: (Inv<ref/i32 during p1>, Inv<ref/i32 during v>) -> i32 = Box<Inv<ref/i32 during v>>.h\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("boxn-s-vp-p-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Box<P>\n    public let g: Option<(P) -> P>\n    public init() => self.g = .None\n    public func h<T>(a: T, b: T) -> i32\n        T is not P\n        return 0\n    public func h<A, B>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    origin p1 outlives static\n    var v = p\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during p1>) -> i32 = Box<Inv<ref/i32 during p1>>.h\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("idch-1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var v = p\n    var w = v\n    let g: (Inv<ref/i32 during w>, Inv<ref/i32 during p1>, Inv<ref/i32 during p1>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("idcy-1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var v = p\n    var w = v\n    v = w\n    let g: (Inv<ref/i32 during w>, Inv<ref/i32 during p1>, Inv<ref/i32 during p1>) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("casef-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: s/W during o, y: Inv<s/W during o>, z: Inv<s/W during o>, y2: Inv<s/W during o>) -> i32\n    s is owner or ref\n    W is Copy\n    var v = x\n    let a = wrap(v)\n    let t = apply(f, a@move, y@move, z@move)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("casef-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: s/W during o, y: Inv<s/W during o>, z: Inv<s/W during o>, y2: Inv<s/W during o>) -> i32\n    s is owner or ref\n    W is Copy\n    var v = x\n    let a = wrap(v)\n    let t = apply(f, y@move, a@move, z@move)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("casef-two-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: s/W during o, q: s/W during p, y: Inv<s/W during p>, z: Inv<s/W during p>, y2: Inv<s/W during p>) -> i32\n    origin o outlives p\n    s is owner or ref\n    W is Copy\n    var v = x\n    v = q\n    let a = wrap(v)\n    let t = apply(f, a@move, y@move, z@move)\n    return 0\npublic func main() => ()", "")]
    [InlineData("casef-two-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: s/W during o, q: s/W during p, y: Inv<s/W during p>, z: Inv<s/W during p>, y2: Inv<s/W during p>) -> i32\n    origin o outlives p\n    s is owner or ref\n    W is Copy\n    var v = x\n    v = q\n    let a = wrap(v)\n    let t = apply(f, y@move, a@move, z@move)\n    return 0\npublic func main() => ()", "")]
    [InlineData("casef-two-only-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc host<s/W>(x: s/W during o, q: s/W during p, y: Inv<s/W during p>, z: Inv<s/W during p>, y2: Inv<s/W during p>) -> i32\n    origin o outlives p\n    s is owner or ref\n    W is Copy\n    var v = x\n    v = q\n    let a = wrap(v)\n    let t = apply(f, a@move, y@move, z@move)\n    return 0\npublic func main() => ()", "UnprovenConstraint_Kd 18:19")]
    [InlineData("casef-prem-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: ref/i32 during o, q: ref/i32 during p, k: s/(ref/i32 during o) during p, y: Inv<ref/i32 during (o and p)>, z: Inv<ref/i32 during (o and p)>) -> i32\n    s is owner or ref\n    var v = x\n    v = q\n    let a = wrap(v)\n    let t = apply(f, a@move, y@move, z@move)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("casef-prem-inner-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: ref/i32 during o, q: ref/i32 during p, k: s/(ref/i32 during o) during p, y: Inv<ref/i32 during (o and p)>, z: Inv<ref/i32 during (o and p)>) -> i32\n    s is owner or ref\n    W is Copy\n    var v = x\n    v = q\n    let h = func [v, y@move, z@move] () -> i32\n        let a = wrap(v)\n        return apply(f, a@move, y@move, z@move)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("casef-part-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y, Z>(f: F, x: X, y: Y, z: Z) -> i32\n    F is Callable<(X, Y, Z) -> i32>\n    return 0\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc pick0<s/T>(a: s/T during c) -> Option<ref/i32 during c>\n    s is owner or ref\n    return .None\nfunc mt(a: Option<ref/i32 during a1>, b: ref/i32 during b1) -> Inv<ref/i32 during (a1 and b1)> => Inv<ref/i32 during (a1 and b1)>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<A>, b: Inv<B>, c: Inv<C>) -> i32 => 1\nfunc host<s/W>(x: s/W during o, q: ref/i32 during p, y: Inv<ref/i32 during p>, z: Inv<ref/i32 during p>) -> i32\n    origin o outlives p\n    s is owner or ref\n    W is Copy\n    var e = pick0(x)\n    let a = mt(e, q)\n    let t = apply(f, a@move, y@move, z@move)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("lowr-ord1-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(c: C{p1}, p: ref/i32 during p2, q: ref/i32 during q1) -> i32\n    origin q1 outlives p1.s\n    var k: Option<C{x}> = .Some(c@move)\n    let e: Option<ref/(ref/i32 during q1) during x.s> = .None\n    let g: (Inv<ref/i32 during p1.s>, Inv<ref/i32 during x.s>, Inv<ref/i32 during p1.s>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("lowr0-ord2-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(c: C{p1}, p: ref/i32 during p2, q: ref/i32 during q1) -> i32\n    origin q1 outlives p1.s\n    var k: Option<C{x}> = .Some(c@move)\n    let g: (Inv<ref/i32 during x.s>, Inv<ref/i32 during p1.s>, Inv<ref/i32 during p1.s>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("dup-option-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: Option<T>, b: Inv<T>, c: Option<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W>(a: Option<ref/U during x>, b: Inv<ref/V during y>, c: Option<ref/W during z>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    let g: (Option<ref/i32 during static>, Inv<ref/i32 during static>, Option<ref/i32 during q1>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("dup-sink-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: Sink<T>, b: Inv<T>, c: Sink<T>) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V, W>(a: Sink<ref/U during x>, b: Inv<ref/V during y>, c: Sink<ref/W during z>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    let g: (Sink<ref/i32 during p1>, Inv<ref/i32 during p1>, Sink<ref/i32 during static>) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 12:100")]
    [InlineData("out3-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T, c: T) -> i32\n    T is not Owned\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1) -> i32\n    var v = s\n    let g: (Inv<ref/(ref/i32 during v) during static>, Inv<ref/(ref/i32 during static) during static>, Inv<ref/(ref/i32 during static) during p1>) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 10:157")]
    [InlineData("lowk-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<T, U>(a: Sink<T>, b: Sink<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, E>(a: Sink<ref/A during oa>, b: Sink<ref/B during ob>, c: Inv<ref/E during oc>) -> i32 => 1\nfunc host(c: C{q1}, p: ref/i32 during p1) -> i32\n    origin q1.s outlives p1\n    var k: Option<C{x}> = .Some(c@move)\n    let g: (Sink<ref/i32 during x.s>, Sink<ref/i32 during p1>, Inv<ref/i32 during p1>) -> i32 = f\n    return 0\npublic func main() => ()\n", "Unsupported_Kd 17:97")]
    [InlineData("lowm-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: Sink<T>, b: Sink<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, E>(a: Sink<ref/A during oa>, b: Sink<ref/B during ob>, c: Inv<ref/E during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32 during q1, b: ref/i32 during b1) -> i32\n    var v = s\n    let w: ref/i32 during b1 = v\n    let g: (Sink<ref/i32 during v>, Sink<ref/i32 during q1>, Inv<ref/i32 during q1>) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "Unsupported_Kd 14:95")]
    [InlineData("lowu-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Sink<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Sink<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = s\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during w>, Sink<ref/i32 during v>) -> i32 = f\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 14:97")]
    [InlineData("low3-own-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: Sink<T>, b: Sink<T>, c: Inv<U>) -> i32\n    T is not Owned\n    return 0\nfunc f<A, B, C>(a: Sink<ref/A during oa>, b: Sink<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = p\n    let g: (Sink<ref/i32 during v>, Sink<ref/i32 during w>, Inv<ref/i32 during static>) -> i32 = f\n    v = s\n    w = p\n    return 0\npublic func main() => ()\n", "Unsupported_Kd 14:98")]
    [InlineData("low3-ids-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let f: Option<(T) -> ()>\n    public init() => self.f = .None\nfunc f<T, U>(a: Sink<T>, b: Sink<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Sink<ref/A during oa>, b: Sink<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, b: ref/i32 during b1) -> i32\n    var v = s\n    var w = p\n    let g: (Sink<ref/i32 during v>, Sink<ref/i32 during w>, Inv<ref/i32 during static>) -> i32 = f\n    v = s\n    w = p\n    return 0\npublic func main() => ()\n", "Unsupported_Kd 14:98")]
    [InlineData("mw-e-own-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, n: i32) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var j: Option<D{x}> = .None\n    let g: (Inv<ref/i32 during (x.s and static)>, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 12:65")]
    [InlineData("mw-e-not-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, n: i32) -> i32\n    T is not Owned\n    return 0\nfunc f<U, N>(a: Inv<U>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var j: Option<D{x}> = .None\n    let g: (Inv<ref/i32 during (x.s and static)>, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 15:65")]
    [InlineData("mw-e-id-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A, B, N>(a: Inv<A>, c: Inv<B>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    origin p1 outlives static\n    var j: Option<D{x}> = .None\n    let g: (Inv<ref/i32 during (x.s and p1)>, Inv<ref/i32 during p1>, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 16:85")]
    [InlineData("mw-d-own-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: Sink<T>, n: i32) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var j: Option<D{x}> = .None\n    let g: (Sink<ref/i32 during (x.s and static)>, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 15:66")]
    [InlineData("mw-d-not-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: Sink<T>, n: i32) -> i32\n    T is not Owned\n    return 0\nfunc f<U, N>(a: Sink<U>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var j: Option<D{x}> = .None\n    let g: (Sink<ref/i32 during (x.s and static)>, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 18:66")]
    [InlineData("s5x-id-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc two<s/T>(a: s/T during r, b: ref/i32 during r) -> Inv<ref/i32 during r>\n    s is owner or ref\n    T is Owned\n    return Inv<ref/i32 during r>.init()\nfunc f<T, U>(a: Inv<T>, b: Inv<U>) -> i32\n    T is U\n    return 0\nfunc host<s/W>(x: s/W during o, q: ref/i32 during static, w: Inv<ref/i32 during static>) -> i32\n    s is owner or ref\n    W is Owned\n    let z = two(x@move, q)\n    let y = apply(f, z@move, w@move)\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 18:19")]
    [InlineData("s5b-ref-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc f<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 2\nfunc f<U, V>(a: Inv<U>, b: Inv<V>) -> i32 => 1\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc host<s/W>(x: s/W during o, y: Inv<s/W during static>) -> i32\n    s is ref or uniq\n    W is Owned\n    var v = x@move\n    let z = wrap(v@move)\n    let y2 = apply(f, z@move, y@move)\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 17:20")]
    [InlineData("noccyc-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct D {s}\n    public let v: ref/i32 during s\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1) -> i32\n    var j: Option<D{x}> = .None\n    var k: Option<D{y}> = .None\n    let g: (Inv<ref/i32 during x.s>, Inv<ref/i32 during y.s>, Inv<ref/i32 during y.s>) -> i32 = f\n    j = k@move\n    k = j@move\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("noccyc-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct D {s}\n    public let v: ref/i32 during s\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1) -> i32\n    var j: Option<D{x}> = .None\n    var k: Option<D{y}> = .None\n    let g: (Inv<ref/i32 during y.s>, Inv<ref/i32 during x.s>, Inv<ref/i32 during y.s>) -> i32 = f\n    j = k@move\n    k = j@move\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("noccyc-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct D {s}\n    public let v: ref/i32 during s\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1) -> i32\n    var j: Option<D{x}> = .None\n    var k: Option<D{y}> = .None\n    let g: (Inv<ref/i32 during x.s>, Inv<ref/i32 during y.s>, Inv<ref/i32 during y.s>) -> i32 = f\n    j = k@move\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 13:97")]
    [InlineData("eqid-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    origin p1 outlives q1\n    origin q1 outlives p1\n    let g: (Inv<ref/i32 during p1>, Inv<ref/i32 during q1>, Inv<ref/i32 during q1>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("eqid-ord2-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    origin p1 outlives q1\n    origin q1 outlives p1\n    let g: (Inv<ref/i32 during q1>, Inv<ref/i32 during p1>, Inv<ref/i32 during q1>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("noceq-ord1-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var j: Option<D{x}> = .None\n    var k: Option<D{y}> = .None\n        origin x.s == y.s\n    let g: (Inv<ref/i32 during x.s>, Inv<ref/i32 during y.s>, Inv<ref/i32 during y.s>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("noceq-ord2-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: T, b: T, c: U) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var j: Option<D{x}> = .None\n    var k: Option<D{y}> = .None\n        origin x.s == y.s\n    let g: (Inv<ref/i32 during y.s>, Inv<ref/i32 during x.s>, Inv<ref/i32 during y.s>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pbqr-be", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, u: ref/i32 during u1, c: bool) -> i32\n    origin p1 outlives q1\n    origin u1 == q1\n    let i: i32 = 3\n    let j: i32 = 4\n    let b = i@ref\n    let d = j@ref\n    let e = if c => b else => q\n    let r = apply(f, wrap(b), wrap(e), wrap(b))\n    return r\npublic func main() => ()\n", "")]
    [InlineData("pbqr-eb", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc wrap<T>(x: T) -> Inv<T> => Inv<T>.init()\nfunc apply<X, Y, Z>(g: (X, Y, Z) -> i32, x: X, y: Y, z: Z) -> i32 => 1\nfunc f<T, U>(a: Inv<T>, b: Inv<T>, c: Inv<U>) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>) -> i32 => 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1, u: ref/i32 during u1, c: bool) -> i32\n    origin p1 outlives q1\n    origin u1 == q1\n    let i: i32 = 3\n    let j: i32 = 4\n    let b = i@ref\n    let d = j@ref\n    let e = if c => b else => q\n    let r = apply(f, wrap(e), wrap(b), wrap(b))\n    return r\npublic func main() => ()\n", "")]
    public void EachBindingOfASlotGivesItsValue(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1, 15.3.6 (PLAN G379 (b)): a Constraint of a candidate is judged by the slots that it names, so one on a slot that S binds one Type to, or on the second of
    // two slots bound apart, answers beside a `T` over two Origins as beside a `T` over one: `types` as given and with every `q` or `w` of `T` the other Origin
    // (`alone`). The first function takes every S, so the program is valid where the clause refutes the second one; `v` and `w` keep `static`, `x` leads on.
    [Theory]
    [InlineData("T T U", "U is not Owned", "Con<p>;Con<q>;Inv<v>", "Con<p>;Con<p>;Inv<v>", "")]
    [InlineData("T T U", "U is not Owned", "Con<v>;Con<q>;Inv<v>", "Con<v>;Con<v>;Inv<v>", "")]
    [InlineData("U T T", "U is not Owned", "Inv<v>;Con<v>;Con<q>", "Inv<v>;Con<v>;Con<v>", "")]
    [InlineData("T T U", "U is not Owned", "Inv<v>;Inv<w>;Inv<v>", "Inv<v>;Inv<v>;Inv<v>", "")]
    [InlineData("T T U", "U is not Owned", "Inv<Inv<v>>;Inv<Inv<w>>;Inv<Inv<v>>", "Inv<Inv<v>>;Inv<Inv<v>>;Inv<Inv<v>>", "")]
    [InlineData("T T U", "U is not Owned", "Con<p>;Con<q>;Inv<x>", "Con<p>;Con<p>;Inv<x>", "UnprovenConstraint_Kd")]
    [InlineData("T T U", "U is not Owned", "Con<p>;Con<q>;Inv<q>", "Con<p>;Con<p>;Inv<q>", "AmbiguousBinding_Kd")]
    [InlineData("T T U", "U is Owned", "Con<p>;Con<q>;Inv<v>", "Con<p>;Con<p>;Inv<v>", "AmbiguousBinding_Kd")]
    [InlineData("T T U", "U is Owned", "Con<v>;Con<q>;Inv<q>", "Con<v>;Con<v>;Inv<q>", "AmbiguousBinding_Kd")]
    [InlineData("T T U U", "U is not Owned", "Con<p>;Con<q>;Cov<v>;Cov<w>", "Con<p>;Con<p>;Cov<v>;Cov<w>", "")]
    [InlineData("T T U U", "U is not Owned", "Con<p>;Con<q>;Cov<v>;Cov<q>", "Con<p>;Con<p>;Cov<v>;Cov<q>", "UnprovenConstraint_Kd")]
    public void ASlotBoundApartDecidesNoConstraintOfAnother(string slots, string clause, string types, string alone, string records)
    {
        foreach (var parts in (string[])[types, alone])
        {
            Assert.Equal((parts, "f", records), (parts, "f", Codes(OverloadedReference(slots, clause, parts, false))));
            Assert.Equal((parts, "run(f)", records), (parts, "run(f)", Codes(OverloadedReference(slots, clause, parts, true))));
        }
    }

    // The same rule for a Constraint that names two slots, one bound apart, in any layer of its Type: both are read one way, so it answers alike however it is written, wherever the
    // slots stand, and is no answer where the values may be one (`q`; two inputs without a candidate).
    [Theory]
    [InlineData("Inv<v>", "Inv<w>", "Inv<v>", "")]
    [InlineData("Inv<v>", "Inv<w>", "Inv<static>", "")]
    [InlineData("Inv<Inv<v>>", "Inv<Inv<w>>", "Inv<Inv<v>>", "")]
    [InlineData("Inv<v>", "Inv<w>", "Inv<q>", "UnprovenConstraint_Kd")]
    [InlineData("Inv<Inv<v>>", "Inv<Inv<w>>", "Inv<Inv<q>>", "UnprovenConstraint_Kd")]
    [InlineData("Inv<p>", "Inv<q>", "Inv<q>", "AmbiguousBinding_Kd")]
    public void AConstraintReadsAllItsSlotsOneWay(string first, string second, string other, string records)
    {
        foreach (var clause in (string[])["T is not U", "U is not T"])
        {
            foreach (var outer in (bool[])[false, true])
            {
                Assert.Equal((clause, outer, records), (clause, outer, Codes(OverloadedReference("T T U", clause, $"{first};{second};{other}", outer))));
                Assert.Equal((clause, outer, records), (clause, outer, Codes(OverloadedReference("U T T", clause, $"{other};{first};{second}", outer))));
            }
        }
    }

    // SPEC 10.5.1, 15.2.3 (PLAN G379): an outer selection of several candidates owes nothing yet, so there a candidate whose Constraint waits for the value of a slot that it
    // names (U at `v`, whose candidate `static` refutes it) falls where another slot has no common Type. One without a Constraint, or whose Constraint has no answer
    // at any time (U at the input `p`), stands beside `f(a: i32)`, whatever `T` is.
    [Theory]
    [InlineData("U is not Owned", "Inv<v>", "")]
    [InlineData("U is Owned", "Inv<p>", "AmbiguousBinding_Kd")]
    [InlineData("", "Inv<v>", "AmbiguousBinding_Kd")]
    public void AnOuterCandidateWhoseConstraintWaitsFallsForASlotWithoutACommonType(string clause, string other, string records)
        => Assert.Equal(records, Codes(OverloadedReference("T T U", clause, $"Inv<p>;Inv<static>;{other}", true)
            .Replace("func f<A, B, C>(a: Inv<ref/A during oa>, b: Inv<ref/B during ob>, c: Inv<ref/C during oc>)", "func f(a: i32)", StringComparison.Ordinal)
            .Replace("(a: Inv<T>, b: Inv<T>, c: Inv<U>)", "(a: T, b: T, c: U)", StringComparison.Ordinal)
            .Replace("func host(", "func run<A, B, C>(h: (i32) -> i32, a: A, b: B, c: C) -> i32 => 1\nfunc host(", StringComparison.Ordinal)));

    // The container of a member is one more slot: a region in it that waits for its answer decides no Constraint that names the function's own slot alone.
    [Theory]
    [InlineData("i32")]
    [InlineData("ref/i32 during v")]
    public void AContainerDecidesNoConstraintOfAnotherSlot(string container)
        => Assert.Equal("AmbiguousBinding_Kd", Codes(Wrappers + "struct Box<X>\n    public init() => ()\n    public func f<A, B>(a: Con<ref/A during oa>, b: Con<ref/B during ob>) -> i32 => 1\n" +
            "    public func f<T>(a: Con<T>, b: Con<T>) -> i32\n        T is Owned\n        return 0\nfunc host(s: ref/i32 during static, p: ref/i32, q: ref/i32) -> i32\n    var v = s\n" +
            $"    let r: (Con<ref/i32 during p>, Con<ref/i32 during q>) -> i32 = Box<{container}>.f\n    return 0\npublic func main() => ()\n"));

    // SPEC 15.3.4, 15.6.1, 7.7.4 (PLAN G379 (b)): the conditions that S's own inputs state are premises of the comparison with S alone. No Constraint over a slot whose
    // bindings only they make one reads them (w3-own-ord1-i, w2-cross-nU-er1-i, w10-wp1-own-ord1-i), no name of another slot (w8-upx-ord1-i, w6-beside-not-i), not the environment
    // of the erased Item (w6-erase-ord1-i), and not while a region has no answer yet (w6-reg-ord1-i, w16-gen-own-ord1-i). The controls: the host proves the condition
    // (w3-own-host-v), nothing reads it (w3-free-v), the argument is written (w10-wst-own-ord1-v), or the region's end is `static` (w6-regs-ord1-v).
    [Theory]
    [InlineData("w3-own-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>, e: ref/(ref/i32 during x) during y) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1) -> i32\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during p1>, ref/(ref/i32 during p1) during static) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 8:113")]
    [InlineData("w3-own-host-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>, e: ref/(ref/i32 during x) during y) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1) -> i32\n    origin p1 outlives static\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during p1>, ref/(ref/i32 during p1) during static) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w2-cross-nU-er1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, e0: ref/(ref/i32 during ea0) during eb0, e1: ref/(ref/i32 during ea1) during eb1, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref/A0 during o0>, a1: Inv<ref/A1 during o1>, c: Inv<ref/C during oc>, e0: ref/(ref/i32 during ea0) during eb0, e1: ref/(ref/i32 during ea1) during eb1, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    let g: (Inv<ref/i32 during p1>, Inv<ref/i32 during q1>, Inv<ref/i32 during q1>, ref/(ref/i32 during p1) during q1, ref/(ref/i32 during q1) during p1, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 11:169")]
    [InlineData("w8-upx-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T, U>(a: Option<T>, b: Option<T>, c: Inv<U>, e: ref/(ref/i32 during x) during y, h: ref/(ref/i32 during z) during w, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, N>(a: Option<ref/A during oa>, b: Option<ref/B during ob>, c: Inv<ref/C during oc>, e: ref/(ref/i32 during x) during y, h: ref/(ref/i32 during z) during w, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    let g: (Option<ref/i32 during p1>, Option<ref/i32 during q1>, Inv<ref/i32 during q1>, ref/(ref/i32 during p1) during q1, ref/(ref/i32 during q1) during p1, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 14:175")]
    [InlineData("w6-beside-not-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U, W>(a0: Inv<T>, a1: Inv<U>, a2: Inv<W>, a3: Inv<W>, e0: ref/(ref/i32 during x0) during y0, e1: ref/(ref/i32 during x1) during y1, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A, B, C, D, N>(a0: Inv<ref/A during o0>, a1: Inv<ref/B during o1>, a2: Inv<ref/C during o2>, a3: Inv<ref/D during o3>, e0: ref/(ref/i32 during x0) during y0, e1: ref/(ref/i32 during x1) during y1, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    let g: (Inv<ref/i32 during p1>, Inv<ref/i32 during q1>, Inv<ref/i32 during p1>, Inv<ref/i32 during q1>, ref/(ref/i32 during p1) during q1, ref/(ref/i32 during q1) during p1, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 11:193")]
    [InlineData("w6-erase-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a0: Inv<T>, a1: Inv<T>, e0: ref/(ref/i32 during x0) during y0, n: i32) -> i32\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during p1>, ref/(ref/i32 during p1) during static, i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 7:118")]
    [InlineData("w3-free-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f(a: Inv<ref/i32 during o1>, b: Inv<ref/i32 during o2>, e: ref/(ref/i32 during x) during y) -> i32\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1) -> i32\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during p1>, ref/(ref/i32 during p1) during static) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w10-wp1-own-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>, e: ref/(ref/i32 during x) during y) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during p1>, ref/(ref/i32 during p1) during static) -> i32 = f<ref/i32 during p1>\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 8:113")]
    [InlineData("w10-wst-own-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: Inv<T>, b: Inv<T>, e: ref/(ref/i32 during x) during y) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during p1>, ref/(ref/i32 during p1) during static) -> i32 = f<ref/i32 during static>\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w6-reg-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a0: Inv<T>, a1: Inv<T>, e0: ref/(ref/i32 during x0) during y0, n: i32) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var v = s\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during v>, ref/(ref/i32 during v) during static, i32) -> i32 = f\n    v = p\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 9:116")]
    [InlineData("w6-regs-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a0: Inv<T>, a1: Inv<T>, e0: ref/(ref/i32 during x0) during y0, n: i32) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var v = s\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during v>, ref/(ref/i32 during v) during static, i32) -> i32 = f\n    v = s\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w16-gen-own-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc pass<A, B>(a: Inv<A>, b: Inv<B>, g: (Inv<A>, Inv<B>, ref/B during static) -> i32) -> i32\n    return 0\nfunc f<T>(a: Inv<T>, b: Inv<T>, e: ref/(ref/i32 during x) during y) -> i32\n    T is Owned\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    return pass(Inv<ref/i32 during static>.init(), Inv<ref/i32 during p1>.init(), f)\npublic func main() => ()\n", "UnprovenConstraint_Kd 10:83")]
    [InlineData("three-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a0: Inv<T>, a1: Inv<T>, a2: Inv<T>, e0: ref/(ref/i32 during x0) during y0, e1: ref/(ref/i32 during x1) during y1, n: i32) -> i32\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1) -> i32\n    var v = s\n    var w = s\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during v>, Inv<ref/i32 during w>, ref/(ref/i32 during v) during static, ref/(ref/i32 during w) during static, i32) -> i32 = f\n    v = s\n    w = p\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 9:177")]
    [InlineData("three-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a0: Inv<T>, a1: Inv<T>, a2: Inv<T>, e0: ref/(ref/i32 during x0) during y0, e1: ref/(ref/i32 during x1) during y1, n: i32) -> i32\n    return 0\nfunc host(s: ref/i32 during static, p: ref/i32 during p1) -> i32\n    var v = s\n    var w = s\n    let g: (Inv<ref/i32 during static>, Inv<ref/i32 during v>, Inv<ref/i32 during w>, ref/(ref/i32 during v) during static, ref/(ref/i32 during w) during static, i32) -> i32 = f\n    v = s\n    w = s\n    return 0\npublic func main() => ()\n", "")]
    public void WhatTheRequiredSignatureSupposesHoldsForItsComparisonAlone(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 15.6.5 (PLAN G379 (b)): in a nested body, regions that their own body makes one variable are one Origin, except a `let` local's that only a later use makes one
    // with another; in their own body they are one (z-lv-own-call-not-ord1-v).
    [Theory]
    [InlineData("z-lv-clos-call-not-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct E {s}\n    public let i: Inv<ref/i32 during s>\n    public init() => self.i = Inv<ref/i32 during s>.init()\nfunc same(a: ref/E{u}, b: ref/E{w}) -> i32\n    origin u.s == w.s\n    return 0\nfunc over(a: ref/E{u}, b: ref/E{w}) -> i32\n    origin u.s outlives w.s\n    return 0\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref/A0 during o0>, a1: Inv<ref/A1 during o1>, c: Inv<ref/C during oc>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    let j: E{x} = E.init()\n    var k: E{y} = E.init()\n    let c = func () -> i32\n        let g: (Inv<ref/i32 during x.s>, Inv<ref/i32 during y.s>, Inv<ref/i32 during y.s>, i32) -> i32 = f\n        return 0\n    let r = same(j@ref, k@ref)\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 23:106")]
    [InlineData("z-ll-clos-before-not-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct E {s}\n    public let i: Inv<ref/i32 during s>\n    public init() => self.i = Inv<ref/i32 during s>.init()\nfunc same(a: ref/E{u}, b: ref/E{w}) -> i32\n    origin u.s == w.s\n    return 0\nfunc over(a: ref/E{u}, b: ref/E{w}) -> i32\n    origin u.s outlives w.s\n    return 0\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref/A0 during o0>, a1: Inv<ref/A1 during o1>, c: Inv<ref/C during oc>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    let j: E{x} = E.init()\n    let k: E{y} = E.init()\n    let r = same(j@ref, k@ref)\n    let c = func () -> i32\n        let g: (Inv<ref/i32 during x.s>, Inv<ref/i32 during y.s>, Inv<ref/i32 during y.s>, i32) -> i32 = f\n        return 0\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 24:106")]
    [InlineData("w14-latervar-clos-ord1-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct E {s}\n    public let i: Inv<ref/i32 during s>\n    public init() => self.i = Inv<ref/i32 during s>.init()\nfunc same(a: ref/E{u}, b: ref/E{w}) -> i32\n    origin u.s == w.s\n    return 0\nfunc take(a: E{u}, b: E{w}) -> i32\n    origin u.s == w.s\n    return 0\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref/A0 during o0>, a1: Inv<ref/A1 during o1>, c: Inv<ref/C during oc>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    let j0: E{x0} = E.init()\n    var j1: E{x1} = E.init()\n    let c = func () -> i32\n        let g: (Inv<ref/i32 during x0.s>, Inv<ref/i32 during x1.s>, Inv<ref/i32 during x1.s>, i32) -> i32 = f\n        return 0\n    j1 = j0@move\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 23:109")]
    [InlineData("z-vv-clos-call-not-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct E {s}\n    public let i: Inv<ref/i32 during s>\n    public init() => self.i = Inv<ref/i32 during s>.init()\nfunc same(a: ref/E{u}, b: ref/E{w}) -> i32\n    origin u.s == w.s\n    return 0\nfunc over(a: ref/E{u}, b: ref/E{w}) -> i32\n    origin u.s outlives w.s\n    return 0\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref/A0 during o0>, a1: Inv<ref/A1 during o1>, c: Inv<ref/C during oc>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var j: E{x} = E.init()\n    var k: E{y} = E.init()\n    let c = func () -> i32\n        let g: (Inv<ref/i32 during x.s>, Inv<ref/i32 during y.s>, Inv<ref/i32 during y.s>, i32) -> i32 = f\n        return 0\n    let r = same(j@ref, k@ref)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("z-lv-own-call-not-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct E {s}\n    public let i: Inv<ref/i32 during s>\n    public init() => self.i = Inv<ref/i32 during s>.init()\nfunc same(a: ref/E{u}, b: ref/E{w}) -> i32\n    origin u.s == w.s\n    return 0\nfunc over(a: ref/E{u}, b: ref/E{w}) -> i32\n    origin u.s outlives w.s\n    return 0\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref/A0 during o0>, a1: Inv<ref/A1 during o1>, c: Inv<ref/C during oc>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    let j: E{x} = E.init()\n    var k: E{y} = E.init()\n    let g: (Inv<ref/i32 during x.s>, Inv<ref/i32 during y.s>, Inv<ref/i32 during y.s>, i32) -> i32 = f\n    let r = same(j@ref, k@ref)\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("w14-vvl-clos-ord1-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nstruct E {s}\n    public let i: Inv<ref/i32 during s>\n    public init() => self.i = Inv<ref/i32 during s>.init()\nfunc same(a: ref/E{u}, b: ref/E{w}) -> i32\n    origin u.s == w.s\n    return 0\nfunc take(a: E{u}, b: E{w}) -> i32\n    origin u.s == w.s\n    return 0\nfunc f<T, U>(a0: Inv<T>, a1: Inv<T>, c: Inv<U>, n: i32) -> i32\n    T is not U\n    return 0\nfunc f<A0, A1, C, N>(a0: Inv<ref/A0 during o0>, a1: Inv<ref/A1 during o1>, c: Inv<ref/C during oc>, n: N) -> i32\n    N is i32\n    return 1\nfunc host(s: ref/i32 during static, p: ref/i32 during p1, q: ref/i32 during q1) -> i32\n    var j0: E{x0} = E.init()\n    var j1: E{x1} = E.init()\n    let j2: E{x2} = E.init()\n    let c = func () -> i32\n        let g: (Inv<ref/i32 during x0.s>, Inv<ref/i32 during x1.s>, Inv<ref/i32 during x1.s>, i32) -> i32 = f\n        return 0\n    let r = same(j0@ref, j1@ref)\n    let t = same(j1@ref, j2@ref)\n    return 0\npublic func main() => ()\n", "")]
    public void ALetRegionKeepsItsNameInANestedBody(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.8, 15.3.6 (PLAN G379 (b), G1128 R1.3 (h)): a covariant or contravariant place whose bindings differ is a choice of the slot, the
    // located limit of the selected function, valid or not and in either order of S's parameters (TypeMismatch_Kd at a contravariant place
    // and at an `F` before). A slot that a per-call Origin of S reaches from the result has no value yet (inf-res-v, valid: PLAN G2974).
    [Theory]
    [InlineData("slot-meet-v", "func f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    origin q outlives static\n    let g: (ref/i32 during p, ref/i32 during q) -> i32 = f\n    return 0\npublic func main() => ()\n", "Unsupported_Kd 5:58")]
    [InlineData("slot-meet-i", "func f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (ref/i32 during p, ref/i32 during q) -> i32 = f\n    return 0\npublic func main() => ()\n", "Unsupported_Kd 3:58")]
    [InlineData("con-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Sink<ref/i32 during p>, Sink<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "Unsupported_Kd 6:70")]
    [InlineData("con-own-i", "struct Sink<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Sink<ref/i32 during p>, Sink<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "Unsupported_Kd 8:70")]
    [InlineData("cie-ord1-v", "struct CI<A, B>\n    public let a: Option<A>\n    public let h: Option<(B) -> B>\n    public init()\n        self.a = .None\n        self.h = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(x: CI<ref/i32 during p, ref/i32 during r>, y: CI<ref/i32 during q, ref/i32 during s>) -> i32\n    origin p outlives static\n    origin r outlives static\n    origin s outlives static\n    return apply(f, x@move, y@move)\npublic func main() => ()\n", "Unsupported_Kd 15:18")]
    [InlineData("cie-ord2-v", "struct CI<A, B>\n    public let a: Option<A>\n    public let h: Option<(B) -> B>\n    public init()\n        self.a = .None\n        self.h = .None\nfunc apply<F, X, Y>(f: F, x: X, y: Y) -> i32\n    F is Callable<(X, Y) -> i32>\n    return 0\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc host(x: CI<ref/i32 during p, ref/i32 during r>, y: CI<ref/i32 during q, ref/i32 during s>) -> i32\n    origin p outlives static\n    origin r outlives static\n    origin s outlives static\n    return apply(f, y@move, x@move)\npublic func main() => ()\n", "Unsupported_Kd 15:18")]
    [InlineData("inf-res-v", "func fst<T>(a: ref/i32, b: T) -> T => b@move\nfunc host() -> i32\n    let f: (ref/i32, ref/i32 during static) -> ref/i32 = fst\n    return 0\npublic func main() => ()\n", "MissingOriginBinding_Kd 3:58")]
    public void AChoiceOfASlotIsTheLimitOfTheSelectedFunction(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // G1128 R1.3 (h) (SPEC 10.5.3, 10.8; F's G147 ruling 16): a reference has no late solve, so a slot whose bindings from S differ in
    // Origins that would be slot variables is the located Unsupported_Kd at the reference, its one record; dev's TypeMismatch_Kd (a
    // Language error on the valid forms) goes. Labels from SPEC before any run (the design review's twins): r-fr1, r-fr2, r-fr2-u and
    // r-fr3 valid; r-fr3-e invalid, which the limit also rejects. S's own per-call inputs are no slot variables, so a slot they bind keeps
    // dev's records (ReferenceSlotFailuresNameTheirCause's Origin conflicts, the per-call rows), and so does a Constraint of the met binding.
    [Theory]
    [InlineData("r-fr1", "func pick2<T>(x: T, y: T) -> i32 => 0\nfunc u(w: ref/i32 during a, w2: ref/i32 during b) -> i32\n    let f: (ref/i32 during a, ref/i32 during b) -> i32 = pick2\n    return 0", "pick2")]
    [InlineData("r-fr2-u", "func app2r<T>(g: (T) -> i32, h: (T) -> i32) -> i32 => 0\nfunc u(w: ref/i32 during a, w2: ref/i32 during b) -> i32\n    let f: ((ref/i32 during a) -> i32, (ref/i32 during b) -> i32) -> i32 = app2r\n    return 0", "app2r")]
    [InlineData("r-fr3", "func pick2r<T>(x: T, y: T) -> T => $abort(\"no\")\nfunc u(w: ref/i32 during a, w2: ref/i32 during b) -> i32\n    origin b outlives a\n    let f: (ref/i32 during a, ref/i32 during b) -> ref/i32 during a = pick2r\n    return 0", "pick2r")]
    [InlineData("r-fr3-e", "func pick2r<T>(x: T, y: T) -> T => $abort(\"no\")\nfunc u(w: ref/i32 during a, w2: ref/i32 during b) -> i32\n    let f: (ref/i32 during a, ref/i32 during b) -> ref/i32 during a = pick2r\n    return 0", "pick2r")]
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
    // Type arguments, which fix the slot (c-fr2x), keep dev's result, no limit. Dev's UnprovenConstraint_Kd
    // on these valid programs is its own (with one binding too, c-fr1), not G1128's: reported to F.
    [Theory]
    [InlineData("c-fr0", "func pick2<T>(x: T, y: T) -> i32 => 0\nfunc u() -> i32\n    let f: (i32, i32) -> i32 = pick2\n    return 0", "")]
    [InlineData("c-fr1", "func id1<T>(x: T) -> i32 => 0\nfunc u(w: ref/i32 during a) -> i32\n    let f: (ref/i32 during a) -> i32 = id1\n    return 0", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
    [InlineData("c-fr0r", "func pick2<T>(x: T, y: T) -> i32 => 0\nfunc u(w: ref/i32 during a) -> i32\n    let f: (ref/i32 during a, ref/i32 during a) -> i32 = pick2\n    return 0", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
    [InlineData("c-fr2", Identity + "func u(w: ref/i32 during a) -> i32\n    let f: (ref/i32 during a) -> ref/i32 during a = identity\n    return 0", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
    [InlineData("c-fr2x", Identity + "func u(w: ref/i32 during a) -> i32\n    let f: (ref/i32 during a) -> ref/i32 during a = identity<ref/i32 during a>\n    return 0", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
    [InlineData("r-fr2", "func app2r<T>(g: (T) -> i32, h: (T) -> i32) -> i32 => 0\nfunc u(w: ref/i32 during a, w2: ref/i32 during b) -> i32\n    origin a outlives b\n    let f: ((ref/i32 during a) -> i32, (ref/i32 during b) -> i32) -> i32 = app2r\n    return 0", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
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
    [InlineData(Contract + Caller + "(i32, ref/i32 during q, ref/i32 during q) -> (i32, ref/i32 during p) = f<i32>\n    return 0", "f<i32>", "the result requires q outlives p, which is not proven")]
    [InlineData(Contract + Caller + "(i32, ref/i32 during q, ref/i32 during q) -> (i32, ref/i32 during p) = f\n    return 0", "f", "the result requires q outlives p, which is not proven")]
    [InlineData(TwoSlots + Caller + "(i32, i64, ref/i32 during q, ref/i32 during q) -> (i32, ref/i32 during p) = f2<i32, i64>\n    return 0", "f2<i32, i64>", "the result requires q outlives p, which is not proven")]
    [InlineData(ContractMethod + Caller + "(ref/M, i32, ref/i32 during q, ref/i32 during q) -> (i32, ref/i32 during p) = M.m<i32>\n    return 0", "M.m<i32>", "the result requires q outlives p, which is not proven")]
    [InlineData(GenericOwner + Caller + "(ref/Holder<i32>, ref/i32 during q, ref/i32 during q) -> ref/i32 during p = Holder<i32>.m\n    return 0", "Holder<i32>.m", "the result requires q outlives p, which is not proven")]
    [InlineData(Contract + Caller + "(i32, ref/i32 during q) -> (i32, ref/i32 during q) = f<i32>\n    return 0", "f<i32>", "expected (i32, ref/i32) -> (i32, ref/i32), found (T, ref/i32, ref/i32) -> (T, ref/i32)", nameof(DiagnosticCode.TypeMismatch_Kd))]

    // A trial that ends before its slots bind (a written argument count that differs) leaves no substituted signature, also where the
    // signature does not mention the slot and its contract would fit (InternalInvariant_Kd before).
    [InlineData(Unbound + Caller + "(ref/i32 during q, ref/i32 during q) -> ref/i32 during q = unbound<i32, i64>\n    return 0", "unbound<i32, i64>", "expected (ref/i32, ref/i32) -> ref/i32, found (ref/i32, ref/i32) -> ref/i32", nameof(DiagnosticCode.TypeMismatch_Kd))]

    // PLAN G515: so does a trial that ends before its comparison (written Type arguments on a non-generic candidate): the record names
    // no comparison the trial did not run (UnprovenOriginContract_Kd from a re-run of the contract proof before). Step 1 is judged in two
    // places (without S, `f<i32>` is NoApplicableOverload_Kd; a PLAN open issue), so this cell is G515's, not the step-1 record's final form.
    [InlineData("func f(y: ref/i32 during k, z: ref/i32 during j) -> ref/i32 during k => y\n" + Caller + "(ref/i32 during q, ref/i32 during q) -> ref/i32 during p = f<i32>\n    return 0", "f<i32>", "expected (ref/i32, ref/i32) -> ref/i32, found (ref/i32, ref/i32) -> ref/i32", nameof(DiagnosticCode.TypeMismatch_Kd))]
    public void AReferenceRecordReadsItsSubstitutedSignature(string source, string reference, string label, string code = nameof(DiagnosticCode.UnprovenOriginContract_Kd))
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal((code, reference, label), (error.Code, error.Text, error.Label));
    }

    // SPEC 10.5, 15.6.5: an input Origin of a function enclosing the reference is fixed in its body, so a slot may hold it; at a common
    // Function Type the Item is then judged by the Owned condition (SPEC 7.7.4, 15.2.3), which a premise can prove. A written Type
    // argument whose Origin is omitted takes that Origin from S by local inference (SPEC 15.4.4), so it reaches the same condition.
    [Theory]
    [InlineData("make")]
    [InlineData("make<ref/i32>")]
    public void AnEnclosingInputOriginIsAFixedSlotBinding(string reference)
    {
        const string Make = "func make<T>(value: T) -> T => value@move\n";
        var c = MinimalEmissionTest.Analyze(Make + "func outer(x: ref/i32) -> i32\n    let h: (ref/i32 during x) -> ref/i32 during x = " + reference + "\n    return h(x)@follow");
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.UnprovenConstraint_Kd), error.Code);
        Assert.Equal(reference, error.Text);
        Assert.Contains("Owned bound generic arguments", error.Note, StringComparison.Ordinal);

        var proven = MinimalEmissionTest.Analyze(Make + "func outer(x: ref/i32) -> i32\n    origin x outlives static\n    let h: (ref/i32 during x) -> ref/i32 during x = " + reference + "\n    return h(x)@follow\nConsole.writeLine(\"ok\")");
        Assert.True(proven.Binding.Result.IsComplete && proven.Analyze().IsVerified, MinimalEmissionTest.Describe(proven));
        Assert.Contains("define", CompilationTestHelper.WriteIr(proven), StringComparison.Ordinal); // Generation accepts what check accepts.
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
    [InlineData(Identity + "let e: (ref/i64 during static) -> ref/i64 during static = identity<ref/i64>")]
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
    [InlineData(ResultOnly + "let h: (ref/i32, ref/i32) -> ref/i32 = func (a, b) => g(a, b)")]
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
    [InlineData("OuterFilter", Identity + "func run<F>(action: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    return 1\nfunc run<F>(action: ref/F, extra: i32 = 0) -> i32\n    F is Callable<(i64) -> i64>\n    return 2\nrequire run(identity<i64>) == 2 else => $abort(\"filter\")", "")]
    [InlineData("OriginInput", "func first<T>(value: ref/T) -> ref/T => value\nfunc apply<F>(action: ref/F, x: ref/i32) -> ref/i32 during x\n    F is Callable<(ref/i32) -> ref/i32>\n    return action(x)\nlet x: i32 = 7\nrequire apply(first<i32>, x@ref)@follow == 7 else => $abort(\"origin\")", "")]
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
            var sent = Assert.Single(Kimi.Lsp.WorkspaceCheck.Place(new(Kimi.Checking.CheckOutcome.Completed, false, Kimi.Checking.TestPresence.No, result), [identity], identity, capability)[identity]);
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
    [InlineData(FirstOf + "let f: (ref/i32, ref/i32) -> ref/i32 = firstOf", nameof(DiagnosticCode.MissingOriginBinding_Kd))]
    [InlineData(Pick + "let f: (ref/i32, ref/i32) -> ref/i32 = pick", nameof(DiagnosticCode.MissingOriginBinding_Kd))]
    [InlineData(Identity + "let h: (ref/i32) -> ref/i32 during static = identity", nameof(DiagnosticCode.UnprovenOriginContract_Kd))]
    [InlineData("struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()", nameof(DiagnosticCode.AmbiguousBinding_Kd))]
    [InlineData("struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32\n    T is not Owned\n    return 0\nfunc f<U, V>(a: Inv<ref/U during x>, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(p: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = p\n    var w = p\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during w>) -> i32 = f\n    v = b\n    w = p\n    return 0\npublic func main() => ()", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
    [InlineData("func pick2<T>(x: T, y: T) -> i32 => 0\nfunc u(w: ref/i32 during a, w2: ref/i32 during b) -> i32\n    let f: (ref/i32 during a, ref/i32 during b) -> i32 = pick2\n    return 0\npublic func main() => ()", nameof(DiagnosticCode.Unsupported_Kd))]
    [InlineData(Tagged + "let f: (ref/i32, string) -> ref/i32 = tagged", nameof(DiagnosticCode.MissingOriginBinding_Kd))] // The @move proof.
    [InlineData("func tag<T, M>(a: T) -> T => a@move\nlet f: (ref/i32) -> ref/i32 = tag<ref/i32, i64>", nameof(DiagnosticCode.MissingOriginBinding_Kd))]
    [InlineData("func firstOf<T>(a: T, b: ref/i32) -> T\n    T is Owned\n    return a@move\nlet f: (ref/i32, ref/i32) -> ref/i32 = firstOf", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
    [InlineData("func id(x: ref/i32) -> ref/i32 => x\nlet h: (ref/i32) -> ref/i32 during static = id", nameof(DiagnosticCode.UnprovenOriginContract_Kd))] // No slot: the contract's record names its member by position (ContractMember).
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
        var c = MinimalEmissionTest.Analyze(Identity + "let f: (ref/i32 during static) -> ref/i32 during static = identity<ref/i32>");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var complete = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => complete &= c.Bind().IsComplete));
        Assert.True(complete);
    }

    // Two functions `f` at one S, whose parts `types` gives by `;` (`Inv<v>`: `Inv<ref/i32 during v>`): the first takes every S, the second has `slots` in the parts' places and `clause`.
    // `outer`: S comes from the outer candidate `run`'s other arguments.
    private static string OverloadedReference(string slots, string clause, string types, bool outer)
    {
        var parts = types.Split(';');
        var names = Enumerable.Range(0, parts.Length).Select(static x => ((char)('A' + x)).ToString()).ToArray();
        var written = parts.Select(static x => Regex.Replace(x, @"<(\w+)>", "<ref/i32 during $1>")).ToArray();
        string Each(Func<string, string, string, string> part) => string.Join(", ", parts.Zip(names, slots.Split(' ')).Select(x => part(x.First, x.Second, x.Third)));
        return Wrappers + $"func f<{string.Join(", ", names)}>({Each((part, name, _) => $"{name.ToLowerInvariant()}: {Regex.Replace(part, @"<(\w+)>", $"<ref/{name} during o{name.ToLowerInvariant()}>")}")}) -> i32 => 1\n" +
            $"func f<{string.Join(", ", slots.Split(' ').Distinct())}>({Each((part, name, slot) => $"{name.ToLowerInvariant()}: {part[..part.IndexOf('<')]}<{slot}>")}) -> i32\n    {clause}\n    return 0\n" +
            $"func run<{string.Join(", ", names)}>(h: ({string.Join(", ", names)}) -> i32, {Each((_, name, _) => $"{name.ToLowerInvariant()}: {name}")}) -> i32 => 0\n" +
            "func host(s: ref/i32 during static, p: ref/i32, q: ref/i32) -> i32\n    var v = s\n    var w = s\n    var x = s\n" +
            (outer ? string.Concat(written.Select(static (x, i) => $"    let l{i} = {x}.init()\n")) + $"    let r = run(f, {string.Join(", ", written.Select(static (_, i) => $"l{i}@move"))})\n"
                : $"    let r: ({string.Join(", ", written)}) -> i32 = f\n") +
            "    x = q\n    return 0\npublic func main() => ()\n";
    }

    private static string Codes(string program) => string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => x.Split(' ')[0]));
}
