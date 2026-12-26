// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class StaticOriginElisionTest(ITestOutputHelper output)
{
    private const string KeptBody = "group G\n    public let kept: Option<ref/i32 during static> = label w: do\n        let n = 5\n";

    private const string KeptMatch = "group G\n    public var kept: Option<ref/i32 during static> = .None\nfunc use<T>(value: ref/T) => ()\nfunc f()\n    match G.kept\n        .Some(let r)\n";

    private const string KeptNest = "contract Sink\n    func put(self: uniq/Self) -> i32\n        effect confined\n" +
        "struct Nest<T>\n    public let n: i32 = 1\n    public let v: Option<T> = .None\n    public let next: Option<ref/Nest<(T, T)> during static> = .None\n    public init() => ()\n" +
        "struct S\n    Self is Sink\n    public init() => ()\n    public func put(self: uniq/Self) -> i32 => G.kept.n\n";

    // SPEC 15.4.2, 15.4.3 rule 4, 11.8: an omitted shared Origin or slot of a static's Type is `static` whatever it stands for, a slot only a
    // stored Function Type's `uniq` layer states included (SPEC 15.2.4: a signature stores nothing; PLAN G1456), and the static binds.
    [Theory]
    [InlineData("ref/i32", "")]
    [InlineData("(ref/i32)", "")]
    [InlineData("ref/i32 during static", "")]
    [InlineData("objref/Cell", "struct Cell\n")]
    [InlineData("View", "struct View {source}\n    public let value: ref/i32 during source\n")]
    [InlineData("Empty", "struct Empty {source}\n")]
    [InlineData("Sink", "struct Sink {source}\n    public let call: (uniq/i32 during source) -> i32\n")]
    public void AnOmittedSharedOriginOfAStaticIsStatic(string type, string declarations)
    {
        var source = declarations + "group Values\n    public let view: " + type + " = make()\n    func make() -> " + type + " => $abort(\"unused\")\nlet present = 1";
        var c = MinimalEmissionTest.Analyze(source);
        var field = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<PropertyKoto>().Single(static x => x.SymbolOf()?.Name == "view");
        Assert.NotNull(field.TypeOf());
        var origin = field.TypeOf()!.Origin ?? Assert.Single(field.TypeOf()!.OriginArguments);
        Assert.Same(BoundOrigin.Static, origin);
        Assert.Equal(ConstraintProof.Proven, c.Binding.ProveOwned(field.TypeOf()!, field));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 15.4.1 (1), 15.3.1 (O-1260 (A)): an input's annotation that names a slot of the result fixes that slot, alone or in another input's Type, so the slot takes no meet of
    // the inputs: a value of another input does not fill it (wrap-i), and the result lends what the annotated input lends (pairuse-i). Fail-before: CheckFaulted_Kd, wrap-i accepted.
    [Theory]
    [InlineData("pair-v", "func pair(p: ref/i32 during h.a, q: ref/i32 during h.b) -> Pair{h} => Pair.init(p, q)\npublic func main() => ()\n", "")]
    [InlineData("pairuse-i", "func pair(p: ref/i32 during h.a, q: ref/i32 during h.b) -> Pair{h} => Pair.init(p, q)\npublic func main()\n    var m: i32 = 1\n    let n: i32 = 2\n    let r = pair(m@ref, n@ref)\n    m = 5\n    let s = r.x@follow + r.y@follow\n", "ComparisonLoanConflict_Kd: m = 5")]
    [InlineData("oneuse-v", "func one(p: ref/i32 during h.a) -> One{h} => One.init(p)\npublic func main()\n    let n: i32 = 1\n    let o = one(n@ref)\n    let s = o.x@follow\n", "")]
    [InlineData("through-v", "struct Maker\n    public init() => ()\n    public func make(self: ref/Self, p: ref/i32 during h.a) -> One{h} => One.init(p)\nfunc through(p: ref/i32) -> ref/i32 during p\n    let m = Maker.init()\n    return m.make(p).x\npublic func main() => ()\n", "")]
    [InlineData("wrap-i", "func wrap(q: ref/i32, p: Option<ref/i32 during h.a>) -> One{h} => One.init(q)\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: func wrap(q: ref/i32, p: Option<ref/i32 during h.a>) -> One{h} => One.init(q)")]
    [InlineData("wrap-v", "func wrap(q: ref/i32, p: Option<ref/i32 during h.a>) -> One{h}\n    origin q outlives h.a\n    return One.init(q)\npublic func main() => ()\n", "")]
    public void AnInputsAnnotationFixesTheResultsSlot(string form, string program, string records)
    {
        const string Structs = "struct One {a}\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n" +
            "struct Pair {a, b}\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n";
        CompilationTestHelper.AssertRecordsAtLines(form, Structs + program, records);
    }

    // SPEC 11.8, 15.6.5, 13.4, 8.11.2 (PLAN G1765): a static that stores a Borrow is judged as every other static, in its initializer's body (a
    // local's Borrow, given or through a call that elides it), at a write of the storage a Pattern's Borrow holds, and at a `confined` read of a
    // Type that is not Transferable; the declaration has no record of its own.
    [Theory]
    [InlineData("body-v", KeptBody + "        exit to w .None\n", "")]
    [InlineData("body-i", KeptBody + "        exit to w .Some(n@ref)\n", "UnsatisfiedOriginRelation_Kd: exit to w .Some(n@ref)")]
    [InlineData("elided-i", KeptBody + "        exit to w wrap(n@ref)\n    func wrap(x: ref/i32) -> Option<ref/i32 during x> => .Some(x)\n", "UnsatisfiedOriginRelation_Kd: exit to w wrap(n@ref)")]
    [InlineData("write-v", KeptMatch + "            use(r)\n            G.kept = .None\n        .None => ()\n", "")]
    [InlineData("write-i", KeptMatch + "            G.kept = .None\n            use(r)\n        .None => ()\n", "ComparisonLoanConflict_Kd: G.kept = .None")]
    [InlineData("confined-v", KeptNest + "group G\n    public let kept: Nest<i32> = Nest<i32>.init()\n", "")]
    [InlineData("confined-i", KeptNest + "group G\n    public let kept: Nest<raw/i32> = Nest<raw/i32>.init()\n", "IncompatibleContractImplementation_Kd: Self is Sink")]
    public void AStaticThatStoresABorrowIsJudgedInItsBodiesAndUses(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    // SPEC 15.4.2, 15.2.3: an omitted exclusive layer has no default in static storage; a slot's is `static` whatever its Type stores behind
    // it. The missing initializer is a record of its own (SPEC 11.8, 23.1.2).
    [Theory]
    [InlineData("uniq/i32", "", "MissingOriginBinding_Kd", "MissingSyntax_Kd")]
    [InlineData("View", "struct View {source}\n    public let value: uniq/i32 during source\n", "MissingSyntax_Kd")]
    public void AnOmittedExclusiveLayerOfAStaticHasNoDefault(string type, string declarations, params string[] codes)
    {
        var c = MinimalEmissionTest.Analyze(declarations + "group Values\n    public var view: " + type + "\nlet present = 1");
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        Assert.Equal(codes, TestDiagnostics.Of(c).Select(static x => x.Code));
    }

    // SPEC 15.2.3 (the owner's O-724): no value of an exclusive layer at `static` exists, and its Type is an error only where the layer
    // itself spells `during static`, parentheses aside, at whatever place the Type is written; not where a name, a substitution or SPEC
    // 15.4.3 rule 2 gives it `static`: there a value's fit is the guard (an exclusive borrow of a parameter or a local named at `static`).
    [Theory]
    [InlineData("func f(x: uniq/i32 during (static)) => ()", "InvalidOriginBinding_Kd: uniq/i32 during (static)")]
    [InlineData("func f<F>(g: F)\n    F is Callable<(uniq/i32 during static) -> i32>\n    ()", "InvalidOriginBinding_Kd: uniq/i32 during static")]
    [InlineData("struct S\n    public let n: i32\n    public func f(self: uniq/Self during static) => ()", "InvalidTypeFormation_Kd: f(self: uniq/Self during static) => () | InvalidOriginBinding_Kd: uniq/Self during static")]
    [InlineData("func g<T>(x: i32) -> i32 => 0\nspecialize func g<uniq/i32 during static>(x: i32) -> i32 => 1", "InvalidOriginBinding_Kd: uniq/i32 during static")]
    [InlineData("struct S\n    let x: Option<Loan<uniq/i32 during static>>", "InvalidOriginBinding_Kd: uniq/i32 during static")]
    [InlineData("func f(v: ref/i32 during static, x: uniq/i32 during v) -> i32 => 0", "")]
    [InlineData("func f(v: ref/i32 during static, x: uniq/i32) -> uniq/i32 during v => x@move", "UnprovenOriginRelation_Kd: x@move")]
    [InlineData("func f(v: ref/i32 during static)\n    var n = 1\n    let r: uniq/i32 during v = n@uniq", "UnsatisfiedOriginRelation_Kd: n@uniq")]
    [InlineData("struct S {o}\n    public let r: ref/i32 during o\nfunc f(c: S during static, x: uniq/i32 during c.o) -> i32 => 0", "")]
    [InlineData("func f(x: ref/i32 during static) -> uniq/i32 => $abort(\"u\")", "")]
    [InlineData("contract Fam\n    associate P(a)\nstruct S\n    Self is Fam\n    associate Fam.P(a) is uniq/i32 during a\nfunc f(x: S.(Fam).P(static)) => ()", "")]
    [InlineData("contract Len\n    associate Item(step) for uniq/Self during step\nfunc f<J>(x: J, y: J.(Len).Item(static))\n    J is Len\n    J is Owned\n    ()", "")]
    public void AnExclusiveLayerAtStaticIsRejectedByItsSpellingAlone(string declarations, string records)
        => Assert.Equal(records, string.Join(" | ", RawPointerSyntaxTest.Records(declarations)));

    private const string Table = "struct Table\n    public let item: i32\n    public init() => self.item = 5\n";

    private const string View = "struct View {source}\n    public let value: ref/i32 during source\n    public init(value: ref/i32 during source) => self.value = value\n";

    private const string Finder = "contract Finder\n    func find(self: ref/Self, key: ref/i32) -> ref/i32\n";

    // SPEC 15.4.3 rule 1 (O-1113, question 2 (A)): a borrowed receiver, an object's too (object-v), at any position (last-v) gives every
    // omitted layer and slot (slots-v) of a method's result its outer Origin alone, so the caller may change the other argument while it
    // uses the result (find-v), the body may not give that argument back unless the result writes it (give), and a requirement's omission
    // means the same (req). `self: Self` and `rc/Self` are no borrow: rule 2's meet, whose Loan the result carries. SPEC's place, an
    // exclusive receiver, is in MirBorrowsTest (spec-heldplace), an accessor's result in AccessorReceiverBindingTest (acc_ok).
    [Theory]
    [InlineData("find-v", Table + "    public func find(self: ref/Self, name: ref/string) -> ref/i32 => self.item@ref\nfunc use() -> i32\n    let t = Table.init()\n    var name = \"a\"\n    let r = t.find(name@ref)\n    name = \"b\"\n    return r@follow\n", "")]
    [InlineData("give-i", Table + "    public func give(self: ref/Self, other: ref/i32) -> ref/i32\n        return other\n", "UnprovenOriginRelation_Kd: return other")]
    [InlineData("give-written-v", Table + "    public func give(self: ref/Self, other: ref/i32) -> ref/i32 during (self and other)\n        return other\n", "")]
    [InlineData("last-v", Table + "    public func find(key: ref/i32, self) -> ref/i32 => self.item@ref\nfunc use() -> i32\n    let t = Table.init()\n    var key = 1\n    let r = t.find(key@ref)\n    key = 2\n    return r@follow\n", "")]
    [InlineData("object-v", Table + "    public func find(self: objref/Self, key: ref/i32) -> ref/i32 => self.item@ref\nfunc use() -> i32\n    let t = Table.init()@obj\n    var key = 1\n    let r = t.find(key@ref)\n    key = 2\n    return r@follow\n", "")]
    [InlineData("slots-v", View + Table + "    public func view(self: ref/Self, key: ref/i32) -> (View, Option<ref/i32>) => (View.init(self.item@ref), .Some(self.item@ref))\nfunc use() -> i32\n    let t = Table.init()\n    var key = 1\n    let r = t.view(key@ref)\n    key = 2\n    return r.0.value@follow\n", "")]
    [InlineData("req-v", Finder + "struct Table\n    Self is Finder\n    public let item: i32\n    public init() => self.item = 5\n    public func find(self: ref/Self, key: ref/i32) -> ref/i32 => self.item@ref\nfunc use<T>(t: ref/T) -> i32\n    T is Finder\n    var key = 1\n    let r = t.find(key@ref)\n    key = 2\n    return r@follow\n", "")]
    [InlineData("req-wide-i", Finder + "struct Table\n    Self is Finder\n    public init() => ()\n    public func find(self: ref/Self, key: ref/i32) -> ref/i32 during (self and key) => key\n", "IncompatibleContractImplementation_Kd: Self is Finder")]
    [InlineData("own-i", Table + "    public func give(self: Self, other: ref/i32) -> ref/i32 => other\nfunc use() -> i32\n    let t = Table.init()\n    var n = 1\n    let r = t@move.give(n@ref)\n    n = 2\n    return r@follow\n", "ComparisonLoanConflict_Kd: n = 2")]
    [InlineData("rc-i", Table + "    public func give(self: rc/Self, other: ref/i32) -> ref/i32 => other\nfunc use() -> i32\n    let t = Table.init()@rc\n    var n = 1\n    let r = t@move.give(n@ref)\n    n = 2\n    return r@follow\n", "ComparisonLoanConflict_Kd: n = 2")]
    public void ABorrowedReceiverAloneGivesAnOmittedResultOrigin(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("ref", true)]
    [InlineData("uniq", false)]
    [InlineData("raw", true)]
    public void WarmStaticOriginChecksReuseStorage(string semantics, bool valid)
    {
        var source = "group Values\n    public let value: " + semantics + "/i32 = make()\n    func make() -> " + semantics + "/i32 during static => $abort(\"unused\")\nlet present = 1";
        if (semantics == "raw")
        {
            source = source.Replace(" during static", string.Empty, StringComparison.Ordinal);
        }

        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        Assert.Equal(valid, c.Binding.Result.IsComplete);
    }

    [Fact]
    public void ReplacingTheStoredTypeRemovesTheObsoleteFailure()
    {
        const string Source = "group Values\n    public let view: uniq/i32 = $abort(\"unused\")\nlet present = 1";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.False(c.Binding.Result.IsComplete);
        var group = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<GroupKoto>().Single();
        var old = KotoTree.Walk(group).OfType<PropertyKoto>().Single();
        var donor = CompilationTestHelper.ParseSuccess("group Values\n    public let view: i32 = 7");
        var replacement = KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<PropertyKoto>().Single();
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(group, old, replacement));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        c.Binding.ReportDiagnostics();
        Assert.Empty(TestDiagnostics.Of(c));
    }

    [Fact]
    public void EqualInvalidTypesAtIndependentAnnotationsRemainSeparateFailures()
    {
        const string Source = "func make() -> uniq/i32 during static => $abort(\"unused\")\nlet value: uniq/i32 during static = make()\nlet wrong: i32 = true";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        Assert.Equal(["InvalidOriginBinding_Kd", "InvalidOriginBinding_Kd", "TypeMismatch_Kd"], TestDiagnostics.Of(c).Select(static x => x.Code));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PublicDiagnosticsDistinguishTheLanguageRuleFromTheImplementationLimit(bool exclusive)
    {
        var field = exclusive ? "public var view: uniq/i32 during static" : "public let half: i128 = make(4)\n    func make(x: i128) -> i128 => x / 2";
        var source = "group Values\n    " + field + "\nlet wrong: i32 = true";
        var path = Path.GetFullPath("static-origin-elision.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        c.Binding.ReportDiagnostics();
        c.ReportAnalysis();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var code = exclusive ? "InvalidOriginBinding_Kd" : "Unsupported_Kd";
        string[] codes = exclusive ? [code, "MissingSyntax_Kd", "TypeMismatch_Kd"] : [code, "TypeMismatch_Kd"]; // The exclusive field has no initializer (SPEC 11.8).
        Assert.Equal(codes, result.Diagnostics.Select(static x => x.Code));
        var record = result.Diagnostics[0];
        Assert.Equal(exclusive ? DiagnosticCategory.Language : DiagnosticCategory.Unsupported, record.Category);
        var at = exclusive ? "uniq/i32 during static" : "x / 2";
        Assert.Equal(new SourceSpan(source.IndexOf(at, StringComparison.Ordinal), at.Length), record.Span);
        Assert.Equal((null, null, null), (record.Reason, record.Note, record.Label));
        Assert.Empty(record.Repairs ?? []);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var records = WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity];
            Assert.Equal(code, records[0].Code);
            Assert.Equal(record.Display!.Range!.Value, records[0].Range);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(records));
        }
    }
}
