// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class ImplementationResultOriginTest(ITestOutputHelper output)
{
    private const string Empty = "func empty<T>() -> Option<ref/T during fresh> => .None\n";

    private const string Bounded = "func choose<T>(a: ref/T, b: ref/T) -> ref/T during result\n    origin a outlives result\n    origin b outlives result\n    return a\n";

    [Theory]
    [InlineData("")]
    [InlineData(" during fresh")]
    public void SpecializationsInheritUniversallyQuantifiedResultOrigins(string annotation)
    {
        var c = MinimalEmissionTest.Analyze(Empty + "specialize func empty<i32>() -> Option<ref/i32" + annotation + "> => .None\nlet value = empty<i32>()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var implementation = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.IsSpecialization);
        Assert.Equal(OriginKind.Parameter, implementation.SymbolOf()!.Type!.Components[0].Origin!.Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" during fresh")]
    public void OverridesInheritTheSameResultOriginContract(string annotation)
    {
        var c = MinimalEmissionTest.Analyze("open struct Base<T>\n    public virtual func empty(self: objref/Self) -> Option<ref/T during fresh> => .None\nstruct Derived : Base<i32>\n    override func empty(self: objref/Self) -> Option<ref/i32" + annotation + "> => .None\n()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var implementation = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.IsOverride);
        Assert.True(c.Binding.TryGetVirtualOverride(implementation, out _));
        Assert.Equal(OriginKind.Parameter, implementation.SymbolOf()!.Type!.Components[0].Origin!.Kind);
    }

    [Fact]
    public void AnOmittedBinderRemainsVisibleInTheImplementationBody()
    {
        var c = MinimalEmissionTest.Analyze(Empty + "specialize func empty<i32>() -> Option<ref/i32>\n    let value: Option<ref/i32 during fresh> = .None\n    return value@move\nlet value = empty<i32>()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData(" during static", DiagnosticCode.UnprovenOriginContract_Kd)]
    [InlineData(" during renamed", DiagnosticCode.IncompatibleContractImplementation_Kd)]
    public void ImplementationsCannotFixOrRenameTheResultBinder(string annotation, DiagnosticCode expected)
    {
        var c = MinimalEmissionTest.Analyze(Empty + "specialize func empty<i32>() -> Option<ref/i32" + annotation + "> => .None\n()");
        Assert.Contains(c.Binding.Issues, x => x.Code == expected);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Fact]
    public void AnInheritedResultOnlyBinderKeepsItsOriginalRelations()
        => ScalarEmissionTest.EmitFixture("SpecializationResultOnlyOrigin", Bounded + "specialize func choose<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    let value: ref/i32 during result = b\n    return value\nlet a = 7\nlet b = 9\nrequire choose(a@ref, b@ref) == 9 else => $abort(\"result\")", string.Empty);

    [Fact]
    public void AnUnboundedResultBinderDoesNotAcceptAnInputLoan()
    {
        var c = MinimalEmissionTest.Analyze("func empty<T>(x: ref/T) -> Option<ref/T during fresh> => .None\nspecialize func empty<i32>(x: ref/i32) -> Option<ref/i32> => .Some(x)\n()");
        Assert.Contains(CompilationTestHelper.PublishedErrors(c), static x => x.Code == "UnprovenOriginRelation_Kd"); // R7-O1 H: A5's published record (Binding judges no body relation).
        Assert.False(c.Generate(TextWriter.Null));
    }

    private const string Pair = "open struct K<s/T>\n    s is owner or ref\n    public let y: s/T\n    public init(y: s/T) => self.y = y@move\n    public virtual func m(self: objref/Self, ";

    private const string AtOwner = ") -> ref/i32 during b => z\nstruct D : K<i32>\n    public init(y: i32) : base(y) => ()\n    override func m(self: objref/Self, ";

    private const string Special = "func m<s/T>(k: s/T, x: s/(ref/i32 during c) during b, z: ref/i32 during b) -> ref/i32 during b\n    s is owner or ref\n    return z\nspecialize func m<i32>(k: i32, x: ref/i32, z: ref/i32) -> ref/i32 => ";

    private const string Two = "struct Two {p, t}\n    public let a: ref/i32 during p\n    public let b: ref/i32 during t\n    public let n: i32\n    public init(a: ref/i32 during p, b: ref/i32 during t)\n        self.a = a\n        self.b = b\n        self.n = 0\n";

    private const string Tied = "x: ref/Two{v}, z: ref/i32 during a, y: ref/i32 during b) -> ref/i32 during a\n";

    private const string TiedOverride = Two + "open struct K\n    public init() => ()\n    public virtual func m(self: objref/Self, " + Tied + "        origin v.p == a\n        origin v.t == b\n        return z\nstruct D : K\n    public init() : base() => ()\n    override func m(self: objref/Self, x: ref/Two, z: ref/i32, y: ref/i32) -> ref/i32";

    private const string Views = "contract Src\n    associate Item\nstruct View {source}\n    public let r: ref/i32 during source\n    public init(r: ref/i32 during source) => self.r = r\nstruct S {c}\n    Self is Src\n    associate Src.Item is (View during c, View during c)\n    public let q: ref/i32 during c\n    public init(q: ref/i32 during c) => self.q = q\nstruct Q {c}\n    Self is Src\n    associate Src.Item is (View during c, i32)\n    public let q: ref/i32 during c\n    public init(q: ref/i32 during c) => self.q = q\nopen struct K\n    public init() => ()\n    public virtual func m(self: objref/Self, ";

    private const string ViewsOverride = "\nstruct D : K\n    public init() : base() => ()\n    override func m(self: objref/Self, ";

    // SPEC 8.13.2, 6.4.1: an implementation's body holds for every binding the original admits, so no two of the original's Origins are one in it:
    // not a pair layer's that the instance drops and the one below it or above it, nor two names that a clause ties to one input's slots, nor two
    // that the header writes as one: what it writes is compared with the contract, through the inherited Type of the input or result it names.
    [Theory]
    [InlineData("a layer the base drops", Pair + "x: s/(ref/i32 during c) during b, z: ref/i32 during b" + AtOwner + "x: ref/i32, z: ref/i32) -> ref/i32 => x", "UnprovenOriginRelation_Kd")]
    [InlineData("a layer the base drops, valid", Pair + "x: s/(ref/i32 during c) during b, z: ref/i32 during b" + AtOwner + "x: ref/i32, z: ref/i32) -> ref/i32 => z", null)]
    [InlineData("a layer dropped under the input's own", Pair + "x: ref/(s/i32 during b), z: ref/i32 during b" + AtOwner + "x: ref/i32, z: ref/i32) -> ref/i32 => x", "UnprovenOriginRelation_Kd")]
    [InlineData("a layer dropped under the input's own, valid", Pair + "x: ref/(s/i32 during b), z: ref/i32 during b" + AtOwner + "x: ref/i32, z: ref/i32) -> ref/i32 => z", null)]
    [InlineData("the result restated by the input", Pair + "x: s/(ref/i32 during c) during b, z: ref/i32 during b" + AtOwner + "x: ref/i32, z: ref/i32) -> ref/i32 during x => x", "UnprovenOriginContract_Kd")]
    [InlineData("a claimed relation", Pair + "x: s/(ref/i32 during c) during b, z: ref/i32 during b" + AtOwner + "x: ref/i32, z: ref/i32) -> ref/i32\n        origin x outlives z\n        return z", "UnprovenOriginContract_Kd")]
    [InlineData("a specialization", Special + "x", "Unsupported_Kd UnprovenOriginRelation_Kd")] // The limit: its retention bound at the original's abstract layer (R7-M448), a check of its own.
    [InlineData("a specialization, valid", Special + "z", null)]
    [InlineData("two tied names", TiedOverride + " => y", "UnprovenOriginRelation_Kd")]
    [InlineData("two tied names, the slot", TiedOverride + " => x.b", "UnprovenOriginRelation_Kd")]
    [InlineData("two tied names, the input's own", TiedOverride + " => x.n@ref", "UnprovenOriginRelation_Kd")]
    [InlineData("two tied names, valid", TiedOverride + " => x.a", null)]
    [InlineData("two tied names of a specialization", Two + "func m<T>(k: T, " + Tied + "    origin v.p == a\n    origin v.t == b\n    return z\nspecialize func m<i32>(k: i32, x: ref/Two, z: ref/i32, y: ref/i32) -> ref/i32 => y", "UnprovenOriginRelation_Kd")]
    [InlineData("a slot written as an input's own", Views + "x: View, y: ref/i32) -> ref/i32 during y => y" + ViewsOverride + "x: View during y, y: ref/i32) -> ref/i32 during y => x.r", "UnprovenOriginContract_Kd")]
    [InlineData("a slot written as another slot", Views + "x: View{v}, y: View) -> ref/i32 during v.source => x.r" + ViewsOverride + "x: View{v}, y: View during v.source) -> ref/i32 during v.source => y.r", "UnprovenOriginContract_Kd")]
    [InlineData("a slot written as a later one, whose Origin is a name", Views + "x: View, y: View during c) -> ref/i32 during c => y.r" + ViewsOverride + "x: View during w.source, y: View{w}) -> ref/i32 => y.r", "UnprovenOriginContract_Kd")]
    [InlineData("a claimed equality of two slots", Views + "x: View{v}, y: View) -> ref/i32 during v.source => x.r" + ViewsOverride + "x: View{v}, y: View{w}) -> ref/i32 during v.source\n        origin v.source == w.source\n        return x.r", "UnprovenOriginContract_Kd")]
    [InlineData("a projection's slot for two", Views + "x: (View, View), z: ref/i32) -> ref/i32 during z => z" + ViewsOverride + "x: S.(Src).Item, z: ref/i32) -> ref/i32 during z => z", "UnprovenOriginContract_Kd")]
    [InlineData("a slot that is an input's own", Views + "y: ref/i32, z: ref/i32, x: View during z) -> ref/i32 during z => x.r" + ViewsOverride + "y: ref/i32, z: ref/i32, x: View during y) -> ref/i32 during z => z", "UnprovenOriginContract_Kd")]
    [InlineData("a projection's slot, valid", Views + "x: (View{v}, i32)) -> ref/i32 during v.source => x.0.r" + ViewsOverride + "x: Q.(Src).Item) -> ref/i32 => x.0.r", null)]
    [InlineData("one slot written the other way round, valid", Views + "x: View{v}, y: View during v.source) -> ref/i32 during v.source => x.r" + ViewsOverride + "x: View during w.source, y: View{w}) -> ref/i32 during y.source => y.r", null)]
    [InlineData("one slot written the other way round under the original's name, valid", Views + "x: View{v}, y: View during v.source) -> ref/i32 during v.source => x.r" + ViewsOverride + "x: View during v.source, y: View{v}) -> ref/i32 during y.source => y.r", null)]
    [InlineData("a name written through a later input, valid", Views + "x: ref/i32 during c, y: ref/i32 during c) -> ref/i32 during c => x" + ViewsOverride + "x: ref/i32 during y, y: ref/i32) -> ref/i32 => y", null)]
    [InlineData("a slot written as the result's", Views + "x: View, y: ref/i32) -> View{r}\n        origin y outlives r.source\n        return View.init(y)" + ViewsOverride + "x: View during r.source, y: ref/i32) -> View{r}\n        origin y outlives r.source\n        return View.init(y)", "UnprovenOriginContract_Kd")]
    [InlineData("an input's own written as the result's slot", Views + "x: View, y: ref/i32) -> View{r}\n        origin y outlives r.source\n        return View.init(y)" + ViewsOverride + "x: View, y: ref/i32 during r.source) -> View{r} => View.init(y)", "UnprovenOriginContract_Kd")]
    [InlineData("a name written through the result, valid", Views + "x: View during c, y: ref/i32) -> View during c => x@move" + ViewsOverride + "x: View during r.source, y: ref/i32) -> View{r} => x@move", null)]
    // A result that SPEC 15.4.3 rule 1 completes from a pair input's outer Origin, on both sides (SPEC 8.1.1, 15.3.7; PLAN G2758).
    [InlineData("a pair input's Origin in both results, valid", "contract M\n    func get<q/R>(self: ref/Self, n: q/R) -> ref/i32\n        q is ref\nstruct H\n    Self is M\n    public func get<q/R>(self: ref/Self, n: q/R) -> ref/i32\n        q is ref\n        return $abort(\"no\")", null)]
    [InlineData("a pair input's Origin in both results, any case, valid", "contract M\n    func get<q/R>(self: ref/Self, n: q/R) -> ref/i32\nstruct H\n    Self is M\n    public func get<q/R>(self: ref/Self, n: q/R) -> ref/i32\n        return $abort(\"no\")", null)]
    [InlineData("a pair input's Origin against a static result", "contract M\n    func get<q/R>(self: ref/Self, n: q/R) -> ref/i32 during static\n        q is ref\nstruct H\n    Self is M\n    public func get<q/R>(self: ref/Self, n: q/R) -> ref/i32\n        q is ref\n        return $abort(\"no\")", "IncompatibleContractImplementation_Kd")]
    public void AnImplementationKeepsEachOriginOfTheOriginalApart(string name, string source, string? expected)
    {
        var c = MinimalEmissionTest.Analyze(source + "\npublic func main() => ()");
        Assert.True((expected?.Split(' ') ?? []).SequenceEqual(CompilationTestHelper.PublishedErrors(c).Select(static x => x.Code)), name + ": " + MinimalEmissionTest.Describe(c));
    }

    private const string Give = "contract Give<X>\n    func give(self: ref/Self) -> X\nopen struct K<T>\n    public init() => ()\n    public virtual func m(self: objref/Self, k: ref/T, z: ref/i32 during c, y: ref/i32 during d) -> Option<ref/i32 during ";

    private const string GiveOverride = "\n        return .None\nstruct D<U> : K<U>\n    public init() : base() => ()\n    override func m(self: objref/Self, k: ref/U, z: ref/i32, y: ref/i32) -> Option<ref/i32> => k.give()";

    // SPEC 6.4.2 (3): an override inherits the original's premises, whose Origins are its own contract's.
    [Theory]
    [InlineData("an input's name", Give + "c>\n        T is Give<Option<ref/i32 during c>>" + GiveOverride, null)]
    [InlineData("a result-only name", Give + "r>\n        T is Give<Option<ref/i32 during r>>" + GiveOverride, null)]
    [InlineData("another name", Give + "c>\n        T is Give<Option<ref/i32 during d>>" + GiveOverride, "UnprovenOriginRelation_Kd")]
    public void AnOverrideReadsItsInheritedPremisesInItsOwnOrigins(string name, string source, string? expected)
        => this.AnImplementationKeepsEachOriginOfTheOriginalApart(name, source, expected);

    [Fact]
    public void ResultOnlyOriginsExecuteThroughVirtualDispatch()
        => ScalarEmissionTest.EmitFixture("OverrideResultOnlyOrigin", "open struct Base\n    public init() => ()\n    public virtual func empty(self: objref/Self) -> (Option<ref/i32 during fresh>, i32) => (.None, 1)\nstruct Derived : Base\n    public init() => ()\n    override func empty(self: objref/Self) -> (Option<ref/i32>, i32) => (.None, 2)\nlet owner = Derived.init()@obj\nlet view = owner@objref/Base\nrequire view.empty().1 == 2 else => $abort(\"override\")", string.Empty);

    [Fact]
    public void EditingTheOriginalRevokesTheInheritedBinder()
    {
        var c = MinimalEmissionTest.Analyze(Empty + "specialize func empty<i32>() -> Option<ref/i32> => .None\nlet value = empty<i32>()");
        var functions = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Where(x => x.Name == "empty").ToArray();
        var original = functions.Single(x => !x.IsSpecialization);
        var implementation = functions.Single(x => x.IsSpecialization);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var previous = implementation.SymbolOf()!.Type!.Components[0].Origin!;
        var donor = MinimalEmissionTest.Analyze(Empty.Replace("fresh", "updated", StringComparison.Ordinal) + "()");
        var replacement = KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "empty").ReturnType!;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(original, original.ReturnType!, replacement));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        var current = implementation.SymbolOf()!.Type!.Components[0].Origin!;
        Assert.NotSame(previous, current);
        Assert.Equal("fresh", previous.Name);
        Assert.Equal("updated", current.Name);
    }

    [Fact]
    public void ResultContractFailuresRelateTheOriginalInCliAndLsp()
    {
        const string Annotation = "Option<ref/i32 during static>";
        var source = Empty + "specialize func empty<i32>() -> " + Annotation + " => .None\n()";
        var path = Path.GetFullPath("result-origin.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal("UnprovenOriginContract_Kd", error.Code);
        Assert.Equal(DiagnosticCategory.Proof, error.Category);
        Assert.Equal(new SourceSpan(source.IndexOf(Annotation, StringComparison.Ordinal), Annotation.Length), error.Span);
        Assert.Contains(error.Related!, x => x.Role == "requirement");
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("fresh", console.Text, StringComparison.Ordinal);
        Assert.Contains("static", console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(error.Display!.Range, sent.Range);
            Assert.Contains("not proven", sent.Message, StringComparison.Ordinal);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(Empty + "specialize func empty<i32>() -> Option<ref/i32> => .None\nlet value = empty<i32>()")]
    [InlineData(TiedOverride + " => x.a\n()")]
    [InlineData(Give + "c>\n        T is Give<Option<ref/i32 during c>>" + GiveOverride + "\n()")]
    public void InheritedOriginsReuseBindingStorage(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }
}
