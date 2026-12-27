// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public partial class OriginRedesignTest
{
    private const string RegionPrelude = "contract Source\n    associate Item\ncontract Marker\ncontract Shown\nstruct Cursor {origin at}\n    Self is Source\n" +
        "    associate Item is ref{at}/i32\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n" +
        "struct View<T> {origin source}\n    let data: ref{source}/T\n    public init(data: ref{source}/T) => self.data = data\n" +
        "public func main() => ()\n";

    // PLAN G457 (R1) d_decl_ok: a method called on another value of its Type in its own body.
    private const string MethodOnAnotherValue = "struct W {origin x}\n    public let r: ref{x}/i32\n    public init(r: ref{x}/i32) => self.r = r\n    public func m(self: ref/Self, y: ref{origin k}/i32, z: ref{origin j}/i32) -> ref{x}/i32\n        let w: W{k} = W.init(y)\n        let p: ref{k}/i32 = w.m(z, z)\n        return self.r";

    // PLAN G457 (R1) (b): a member's Item formed in that member's own body on another occurrence of its Type. `G<U>.put2<i32>` there is
    // T := U (the body's own U) and put2's U := i32 in one substitution, so the Item's `self` is `ref/G<U>`.
    private const string ItemInItsOwnBody = "struct G<T>\n    public var n: i32 = 0\n    public func put2<U>(self: ref/Self, u: ref/U, gi: ref/G<i32>, gu: ref/G<U>, n: ref/i32)\n";
    private const string ItemAtInt = "(ref/G<i32>, ref/i32, ref/G<i32>, ref/G<i32>, ref/i32) -> ()";
    private const string ItemAtOwn = "(ref/G<U>, ref/i32, ref/G<i32>, ref/G<i32>, ref/i32) -> ()";
    private const string ItemWithLength = "struct G<T>\n    public var n: i32 = 0\n    public func put3<U, length N>(self: ref/Self, u: ref/U, a: ref/[N of U], gi: ref/G<i32>, gu: ref/G<U>, n: ref/i32, a2: ref/[2 of i32])\n        let g = G<U>.put3<i32, 2>\n";
    private const string ItemInNestedType = "struct O<T>\n    public struct G\n        public var n: i32 = 0\n        public func put2<U>(self: ref/Self, u: ref/U, gi: ref/O<i32>.G, gu: ref/O<U>.G, n: ref/i32)\n            let g = O<U>.G.put2<i32>\n";
    private const string ItemOfOriginType = "struct H<T> {origin a}\n    let v: ref{a}/i32\n    public func put2<U>(self: ref/Self, u: ref/U, hi: ref/H<i32>, hu: ref/H<U>, n: ref/i32)\n        let g = H<U>.put2<i32>\n";

    [Theory]
    [InlineData("struct V<T> {origin source}\n    struct Inner\n        let value: ref{source}/T")]
    [InlineData("func identity<T>(x: ref{origin s}/T) -> ref{s}/T => x")]
    [InlineData("func identity(x: V<i32>) -> V<i32>{x.source}\n    return x@move")]
    [InlineData("struct W {origin s}\n    let value: V<i32>{s}\n")]
    [InlineData("func identity(x: V<i32>{origin v}) -> V<i32>{v}\n    return x@move")]
    [InlineData("var pending: V<i32>{static}")]
    [InlineData("func identity(x: V<i32>) -> V<i32>{x.source}\n    let value: V<i32> = x@move\n    return value@move")]
    [InlineData("func identity(x: ref/V<i32>) -> ref{x.source}/i32 => x.value")]
    [InlineData("func identity(x: V<i32>{origin v}) -> V<i32>{origin r}\n    origin v == r\n    return x@move")]
    [InlineData("func shorten(x: V<i32>) -> V<i32>{origin r}\n    origin x.source outlives r\n    return x@move\nfunc use(x: V<i32>)\n    let y = shorten(x@move)")]
    [InlineData("func shorten(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{b}/i32\n    origin a outlives b\n    return x")]
    [InlineData("func same(x: V<i32>, y: V<i32>)\n    origin x.source == y.source\n    ()\nfunc use(x: V<i32>, y: V<i32>) => same(x@move, y@move)")]
    [InlineData("func bounded(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    origin a outlives b\n    ()\nfunc use(x: ref/i32, y: ref/i32) => bounded(x, y)")]
    [InlineData("func forward(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{b}/i32\n    origin a outlives b\n    let result: ref{b}/i32 = x\n    return result")]
    [InlineData("func composite(x: ref{origin a}/i32, y: ref{origin b}/i32, z: ref{origin c}/i32) -> ref{b and c}/i32\n    origin a outlives b and c\n    return x")]
    [InlineData("func call(callback: (ref/i32) -> V<i32>) => ()")]
    [InlineData("func call(callback: (V<i32>{value.source}) -> (), value: V<i32>)\n    ()")]
    [InlineData("func f(x: ref/i32)\n    var pending: V<i32>\n        origin pending.source == x")]
    [InlineData("struct Bound {origin a, origin b}\n    origin a outlives b\n    let source: ref{a}/i32\n    let view: V<i32>{a}\n        origin a outlives b")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    origin a outlives b\n    origin b outlives a\n    ()")]
    [InlineData("func f<F>(x: V<i32>, callback: F)\n    F is Callable<(V<i32>{x.source}) -> ()>\n    ()")]
    [InlineData("func f(x: uniq/ref{origin a}/i32, y: ref{origin b}/i32) -> uniq/ref{b}/i32\n    origin a outlives b\n    origin b outlives a\n    return x")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{b}/i32\n    origin (a) outlives b\n    return x")]
    [InlineData("struct S {origin source}\n    let value: ref{source}/i32\n    let source: i32\n    func f(x: V<i32>) -> ref{source}/i32 => $abort(\"unused\")")]
    [InlineData("func identity<T>(x: T) -> T => x@move\nfunc f(x: V<i32>)\n    let y = identity<V<i32>{x.source}>(x@move)\n")]
    [InlineData("func f(x: ref/V<i32>)\n    let y = x@follow@ref/V<i32>{x.source}\n")]
    [InlineData("func f<F>(x: ref{origin a}/i32, callback: F)\n    F is Callable<(ref{a}/i32) -> ()>\n    ()")]
    public void CompletesDeclarationOriginContracts(string source)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        var prefix = source.StartsWith("struct V", StringComparison.Ordinal) ? string.Empty : "struct V<T> {origin source}\n    public let value: ref{source}/T\n";
        c.Kotonoha.AddSource(new SourceDocument("redesign.kimi", prefix + source));
        Assert.Empty(TestDiagnostics.Of(c));
        for (var pass = 0; pass < 2; pass++)
        {
            Assert.True(c.Bind().IsComplete, string.Join("\n", c.Binding.Issues.Select(x => $"{x.Node.CodeContext.SourceDocument?.Path}: {x.Node}: {x.Node.FailureOf()}")));
        }
    }

    [Theory]
    [InlineData("struct Wrong\n    let a: ref{source}/i32\n    let b: ref{souce}/i32")]
    [InlineData("struct Wrong\n    let a: ref{source}/i32")]
    [InlineData("struct Wrong {origin source}\n    let a: ref{souce}/i32")]
    [InlineData("func f(x: V<i32>{origin v}, y: V<i32>{origin v}) => ()")]
    [InlineData("func f(x: V<i32>{origin x}) => ()")]
    [InlineData("func f(callback: (ref{fresh}/i32) -> ()) => ()")]
    [InlineData("func f(x: ref/i32)\n    var pending: V<i32>{origin p}\n        origin p outlives x")]
    [InlineData("struct Wrong {origin a, origin b}\n    let item: V<i32>{a}\n        origin a outlives b")]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32, z: ref{origin c}/i32) -> ref{b}/i32\n    origin a outlives b and c\n    return x")]
    [InlineData("func f(x: ref/i32)\n    let a: V<i32>{origin v} = $abort(\"a\")\n        origin v == x\n    let b: V<i32>{origin v} = $abort(\"b\")")]
    [InlineData("struct Marker {origin a}\nfunc shorten(x: Marker) -> Marker{origin r}\n    origin x.a outlives r\n    return x")]
    [InlineData("func f(x: V<i32>, y: V<i32>)\n    var pending: V<i32>{origin p}\n        origin x.source outlives p")]
    [InlineData("func f(x: ref{origin a}/i32)\n    let a = 1\n    var pending: ref{a}/i32")]
    public void RejectsInvalidOriginDeclarations(string source)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("invalid.kimi", "struct V<T> {origin source}\n    let value: ref{source}/T\n" + source));
        Assert.Empty(TestDiagnostics.Of(c));
        c.Project.ProjectFile.OutputKind = OutputKind.Library;
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Library);
        c.Analyze();
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified); // R7-O1 H: the analysis rejects it (A5's record; Binding judges no body relation, F-H1-5).
    }

    [Theory]
    [InlineData("struct Marker")]
    [InlineData("struct V<T> {origin source}\n    let item: ref{source}/T")]
    [InlineData("func f<T>(x: ref{origin s}/T) -> ref{s}/T\n    origin s outlives s\n    return x")]
    [InlineData("struct W<T> {origin s}\n    let item: View<T>{s}\n        origin s outlives s")]
    [InlineData("var pending: View<i32>{origin p}\n    origin p == static")]
    [InlineData("let view: View<i32> = make()\n    origin view.source == static")]
    [InlineData("enum E<T> {origin s}\n    Some(View<T>{s})\n        origin s outlives s\n    None")]
    [InlineData("struct S<T> {origin s}\n    associate C.Element is View<T>{s}\n        origin s outlives s")]
    [InlineData("alias Helpers => Family{static}.Helpers")]
    [InlineData("contract C\n    func f<T>(self, x: View<T>) -> View<T>{x.source}\n        origin x.source outlives static")]
    [InlineData("struct S {origin s}\n    computed value: ref{s}/i32\n        get(self: ref/Self) -> ref{s}/i32\n            origin s outlives self\n            return getValue()")]
    public void DeclarationRelationsRoundTrip(string source)
    {
        var tree = ParseTestHelper.Parse(source);
        Assert.Empty(TestDiagnostics.Of(tree));
        var builder = default(IndentedStringBuilder);
        try
        {
            tree.RootKoto.UnparseAll(ref builder);
            var written = builder.ToString();
            var reloaded = ParseTestHelper.Parse(written);
            Assert.True(TestDiagnostics.Of(reloaded).Length == 0, written + "\n" + string.Join("\n", TestDiagnostics.Of(reloaded).Select(x => x.Message)));
            if (source.Contains("    origin ", StringComparison.Ordinal))
            {
                Assert.Contains("    origin ", written, StringComparison.Ordinal);
            }

            if (source.Contains("{}", StringComparison.Ordinal))
            {
                Assert.Contains("{}", written, StringComparison.Ordinal);
            }
        }
        finally
        {
            builder.Dispose();
        }
    }

    [Theory]
    [InlineData("Implicit", "func read(x: ref{origin s}/Cell) -> i32 => x.value\nlet value = Cell.init()\nif read(value@ref) != 21 => $abort(\"origin\")")]
    [InlineData("Equality", "func read(x: ref{origin a}/Cell, y: ref{origin b}/Cell) -> i32\n    origin a == b\n    return x.value + y.value\nlet a = Cell.init()\nlet b = Cell.init()\nif read(a@ref, b@ref) != 42 => $abort(\"origin\")")]
    [InlineData("Relation", "func read(x: ref{origin a}/Cell, y: ref{origin b}/Cell) -> i32\n    origin a outlives b\n    return x.value + y.value\nlet a = Cell.init()\nlet b = Cell.init()\nif read(a@ref, b@ref) != 42 => $abort(\"origin\")")]
    public void OriginContractsReachCheckedEmission(string name, string source)
    {
        source = "struct Cell\n    public let value: i32 = 21\n" + source;
        var compilation = MinimalEmissionTest.Analyze(source);
        Assert.True(compilation.Binding.Result.IsComplete, string.Join("\n", compilation.Binding.Issues));
        ScalarEmissionTest.EmitFixture("OriginRedesign" + name, source, string.Empty);
    }

    [Theory]
    [InlineData("first@uniq, second@uniq", true)]
    [InlineData("first@uniq, first@uniq", false)]
    public void EqualOriginsRetainDistinctExclusiveLoans(string arguments, bool valid)
    {
        var source = "struct Cell\n    public var value: i32 = 0\n" +
            "func update(x: uniq{origin a}/Cell, y: uniq{origin b}/Cell)\n    origin a == b\n    x.value = 1\n    y.value = 2\n" +
            $"var first = Cell.init()\nvar second = Cell.init()\nupdate({arguments})";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, string.Join("\n", c.Binding.Issues));
        Assert.True(valid == c.Analysis.IsVerified, string.Join('\n', c.Problems));
        Assert.Equal(valid, c.Generate(TextWriter.Null));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmRelationsAndCallsKeepAllocationsBounded()
    {
        var c = MinimalEmissionTest.Analyze("struct Cell\n    public var value: i32 = 0\n" +
            "func update(x: uniq{origin a}/Cell, y: uniq{origin b}/Cell)\n    origin a == b\n    x.value = 1\n    y.value = 2\n" +
            "var first = Cell.init()\nvar second = Cell.init()\nupdate(first@uniq, second@uniq)");
        Assert.True(c.Generate(TextWriter.Null));
        var bindingBytes = AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Origin relation Binding failed.");
            }
        });
        c.Binding.CheckStartup(OutputKind.Application);
        var ownershipBytes = AllocationMeasurement.Measure(() => c.Analyze());
        var emissionBytes = AllocationMeasurement.Measure(() => c.Generate(TextWriter.Null));
        // Binding retains a bounded 288 bytes per measured warm pass.
        Assert.True(
            bindingBytes <= AllocationMeasurement.MeasuredOperations * 288 && ownershipBytes == 0 && emissionBytes == 0,
            $"Binding: {bindingBytes}; ownership: {ownershipBytes}; emission: {emissionBytes}");
    }

    // SPEC 15.3.4: an Origin declared in a Constraint is its declaration's, in any order: a Constraint beside it, a relation and a payload name it,
    // and a declaration in a nested signature belongs to the declaration that holds the Constraint, at any depth.
    [Theory]
    [InlineData("func f<F, T>(g: ref/F, t: ref/T, x: View<i32>{origin xs}) -> i32\n    T is ref{a}/i32\n    F is Callable<(View<i32>{origin a}) -> ()>\n    origin a == xs\n    return 0", "")]
    [InlineData("func f<F, T>(g: ref/F, t: ref/T, x: View<i32>{origin xs}) -> i32\n    T is Source\n    T.(Source).Item is ref{a}/i32\n    F is Callable<(Option<(View<i32>{origin a}) -> ()>) -> ()>\n    origin a == xs\n    return 0", "")]
    [InlineData("enum Choice<T> {origin h}\n    origin s == h\n    T is Source\n    T.(Source).Item is Cursor{origin s}.Item\n    One(ref{s}/i32)\n    Two", "")]
    [InlineData("enum Choice<T> {origin h}\n    origin s == h\n    T is Source\n    T.(Source).Item is Cursor{origin s}\n    One(ref{s}/i32)\n    Two", "")]
    public void ConstraintSetsAreTheirDeclarations(string declaration, string codes)
        => Assert.Equal(codes, string.Join(' ', ContextualCaptureTest.PublishedRecords(RegionPrelude + declaration + "\n").Select(static x => x.Code)));

    // SPEC 15.3.4: a declaration in a Constraint that no relation fixes is quantified, a fixed Origin that no caller substitutes in the body
    // (OriginKind.ConstraintSet): a borrow of a local never flows into it, a local from its parameter keeps it, and a uniq parameter over it is
    // valid. The first row is valid (one quantified declaration proves another), and refused until PLAN G3706.
    [Theory]
    [InlineData("func f<T>(v: ref/T) -> i32\n    T is Source\n    T.(Source).Item is Cursor{origin k}.Item\n    return 0\nfunc g<U>(u: ref/U) -> i32\n    U is Source\n    U.(Source).Item is Cursor{origin m}.Item\n    return f(u)", "UnprovenConstraint_Kd")]
    [InlineData("func f<T>(v: ref/T) -> i32\n    T is Source\n    T.(Source).Item is Cursor{origin k}\n    return 0\nfunc g<U>(u: ref/U) -> i32\n    U is Source\n    U.(Source).Item is Cursor{origin m}\n    return f(u)", "UnprovenConstraint_Kd")]
    [InlineData("func f<T>(v: ref/T) -> i32\n    T is Source\n    T.(Source).Item is Cursor{origin k}.Item\n    var a = 1\n    let z: ref{k}/i32 = a@ref\n    return 0", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("func f<T>(v: ref/T) -> i32\n    T is Source\n    T.(Source).Item is Cursor{origin k}\n    var a = 1\n    let z: ref{k}/i32 = a@ref\n    return 0", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("func f<T>(v: ref/T, y: ref{k}/i32) -> ref{k}/i32\n    T is Source\n    T.(Source).Item is Cursor{origin k}.Item\n    let z = y\n    return z", "")]
    [InlineData("func f<T>(v: ref/T, y: ref{k}/i32) -> ref{k}/i32\n    T is Source\n    T.(Source).Item is Cursor{origin k}\n    let z = y\n    return z", "")]
    [InlineData("func f<T>(v: ref/T, y: uniq{k}/i32) -> i32\n    T is Source\n    T.(Source).Item is Cursor{origin k}.Item\n    y@follow += 1\n    return 0", "")]
    [InlineData("func f<T>(v: ref/T, y: uniq{k}/i32) -> i32\n    T is Source\n    T.(Source).Item is Cursor{origin k}\n    y@follow += 1\n    return 0", "")]
    [InlineData("func f<F>(g: ref/F) -> i32\n    F is Callable<(View<i32>{a}) -> ()>\n    return 0", "MissingOriginBinding_Kd")]
    [InlineData("struct Plain\n    Self is Source\n    associate Item is i32\nfunc f<T>(v: ref/T, y: ref{k}/i32) -> i32\n    T is Source\n    T.(Source).Item is not Cursor{origin k}.Item\n    return 0\nfunc g(p: ref/Plain, s: ref{static}/i32) -> i32 => f(p, s)", "")] // SPEC 8.3.2, 8.3.3: Item is i32, never the borrow that Cursor{origin k}.Item is at any `k`, so the negation holds
    public void AnUnrelatedSetIsAFixedOrigin(string declaration, string codes)
        => Assert.Equal(codes, string.Join(' ', ContextualCaptureTest.PublishedRecords(RegionPrelude + declaration + "\n").Select(static x => x.Code).Order(StringComparer.Ordinal)));

    // SPEC 6.2.2, 15.3.1, 9.7.2 (PLAN G425): a Type occurrence's Constraints hold under its whole substitution, its Origin arguments
    // included: a base clause (single-slot, set and concrete), a Field, a parameter, an enum Type, a method's own clause over its
    // declaring Type's slot and a conditional conformance's condition. A premise naming another Origin, an elided slot (`during` on
    // `ref`, SPEC 3.3.2) and the declaration's own slot standing for another occurrence's prove nothing. The substitution is simultaneous:
    // a Type argument naming the declaration's own slots (`Box<Cursor during h> during x` inside `Box<T>{h}`, swapped slots) keeps them,
    // in a clause, a nested Type, an inherited conformance, a Callable's effect bound and a Field's Type alike.
    [Theory]
    [InlineData("open struct Base<T> {origin h}\n    T is Source\n    T.(Source).Item is ref{h}/i32\n    public let w: ref{h}/i32\nstruct Derived<T> {origin d} : Base<T>{d}\n    T is Source\n    T.(Source).Item is ref{d}/i32\n    public func again(self: ref/Self) -> ref{d}/i32 => self.w", "")]
    [InlineData("open struct Base<T> {origin h}\n    T is Source\n    T.(Source).Item is ref{h}/i32\nstruct Derived<T> {origin d} : Base<T>{d}\n    T is Source\n    T.(Source).Item is ref{d}/i32", "")]
    [InlineData("open struct Base<T> {origin h}\n    T is Source\n    T.(Source).Item is ref{h}/i32\n    public let w: ref{h}/i32\nstruct Derived {origin d} : Base<Cursor{d}>{d}", "")]
    [InlineData("struct Box<T> {origin h}\n    T is Source\n    T.(Source).Item is ref{h}/i32\n    public let w: ref{h}/i32\nstruct Holder<T> {origin d}\n    T is Source\n    T.(Source).Item is ref{d}/i32\n    public let b: Box<T>{d}", "")]
    [InlineData("open struct Base<T> {origin h}\n    T is Source\n    T.(Source).Item is ref{h}/i32\nfunc f<T>(b: ref/Base<T>{origin d}) -> i32\n    T is Source\n    T.(Source).Item is ref{d}/i32\n    return 0", "")]
    [InlineData("enum E<T> {origin h}\n    T is Source\n    T.(Source).Item is ref{h}/i32\n    One(ref{h}/i32)\nfunc g<V>(e: ref/E<V>{origin m}) -> i32\n    V is Source\n    V.(Source).Item is ref{m}/i32\n    return 0", "")]
    [InlineData("struct Box<T> {origin h}\n    public let w: ref{h}/i32\n    public func get<U>(self: ref/Self, u: ref/U) -> i32\n        U is Source\n        U.(Source).Item is ref{h}/i32\n        return 0\nfunc g<V>(b: ref/Box<i32>{origin m}, v: ref/V) -> i32\n    V is Source\n    V.(Source).Item is ref{m}/i32\n    return b.get(v)", "")]
    [InlineData("struct Box<T> {origin h}\n    public let w: ref{h}/i32\n    Self is Marker when T is Source, T.(Source).Item is ref{h}/i32\nfunc need<M>(m: ref/M) -> i32\n    M is Marker\n    return 0\nfunc g<V>(b: ref/Box<V>{origin m}) -> i32\n    V is Source\n    V.(Source).Item is ref{m}/i32\n    return need(b)", "")]
    [InlineData("open struct Base<T> {origin h}\n    T is Source\n    T.(Source).Item is ref{h}/i32\nstruct Derived<T> {origin d} : Base<T>{d}\n    T is Source", "UnprovenConstraint_Kd")]
    [InlineData("open struct Base<T> {origin h}\n    T is Source\n    T.(Source).Item is ref{h}/i32\nstruct Derived<T> {origin d, origin e} : Base<T>{d}\n    T is Source\n    T.(Source).Item is ref{e}/i32", "UnprovenConstraint_Kd")] // R7-C3 C3-1b (F's C2 ruling 301, DECISIONS Q13): one failure, the unproven agreement of `during e` with `during d`, stays reported at the base clause; Derived's second record of it goes
    [InlineData("struct Box<T> {origin h}\n    T is Source\n    T.(Source).Item is ref{h}/i32\n    public let w: ref{h}/i32\nstruct Holder<T> {origin d, origin e}\n    T is Source\n    T.(Source).Item is ref{d}/i32\n    public let b: Box<T>{e}", "UnprovenConstraint_Kd UnprovenConstraint_Kd")] // the Field name `b` carries its written Type: its restating record goes (G1278-A, Q13; F's G1278-3)
    [InlineData("open struct Base<T> {origin h}\n    T is Source\n    T.(Source).Item is ref{h}/i32\nfunc f<T>(b: ref{origin d}/Base<T>) -> i32\n    T is Source\n    T.(Source).Item is ref{d}/i32\n    return 0", "UnprovenConstraint_Kd")]
    [InlineData("struct Box<T> {origin h}\n    T is Source\n    T.(Source).Item is ref{h}/i32\n    public let w: ref{h}/i32\n    public func other(self: ref/Self, b: ref/Box<T>{origin x}) -> i32 => 0", "UnprovenConstraint_Kd")] // R7-V1c (F's V1c ruling 3, SPEC 8.3.1, DECISIONS Q13): the parenthesized parameter Type and the Type it holds are one written occurrence, one record (ee393bf26: one at each)
    [InlineData("struct Box<T> {origin h}\n    public let w: ref{h}/i32\n    public func get<U>(self: ref/Self, u: ref/U) -> i32\n        U is Source\n        U.(Source).Item is ref{h}/i32\n        return 0\nfunc g<V>(b: ref/Box<i32>{origin m}, v: ref/V, z: ref{origin n}/i32) -> i32\n    V is Source\n    V.(Source).Item is ref{n}/i32\n    return b.get(v)", "UnprovenConstraint_Kd")]
    [InlineData("struct Box<T> {origin h}\n    public let w: ref{h}/i32\n    Self is Marker when T is Source, T.(Source).Item is ref{h}/i32\nfunc need<M>(m: ref/M) -> i32\n    M is Marker\n    return 0\nfunc g<V>(b: ref/Box<V>{origin m}, z: ref{origin n}/i32) -> i32\n    V is Source\n    V.(Source).Item is ref{n}/i32\n    return need(b)", "UnprovenConstraint_Kd")]
    [InlineData("struct P2<T> {origin h, origin k}\n    T is Source\n    T.(Source).Item is ref{h}/i32\n    public let w: ref{h}/i32\n    public let v: ref{k}/i32\n    public func other(self: ref/Self, b: ref/P2<Cursor{k}>{h: k, k: h}) -> i32\n        return 0", "")]
    [InlineData("struct Box2<T> {origin h}\n    public let t: ref{h}/T\n    public func get(self: ref/Self, b: ref/Box2<Cursor{h}>{origin x}) -> ref{x}/Cursor{h} => b.t", "")]
    [InlineData("open struct Base<T> {origin h}\n    public let w: ref{h}/i32\n    Self is Marker when T is Source, T.(Source).Item is ref{h}/i32\nstruct Derived<T> {origin d} : Base<T>{d}\nfunc need<M>(m: ref/M) -> i32\n    M is Marker\n    return 0\nfunc g<V>(b: ref/Derived<V>{origin m}) -> i32\n    V is Source\n    V.(Source).Item is ref{m}/i32\n    return need(b)", "")]
    [InlineData("struct Outer<T> {origin o}\n    T is Source\n    T.(Source).Item is ref{o}/i32\n    public let w: ref{o}/i32\n    public struct Inner\n        public let v: ref{o}/i32\nfunc g<V>(x: ref/(Outer<V>{origin m}.Inner)) -> i32\n    V is Source\n    V.(Source).Item is ref{m}/i32\n    return 0", "")]
    [InlineData("struct Box<T> {origin h}\n    T is Source\n    T.(Source).Item is ref{h}/i32\n    public let w: ref{h}/i32\n    public func other(self: ref/Self, b: ref/Box<Cursor{h}>{origin x}) -> i32 => 0", "UnprovenConstraint_Kd")] // R7-V1c (F's V1c ruling 3, SPEC 8.3.1, DECISIONS Q13): the parenthesized parameter Type and the Type it holds are one written occurrence, one record (ee393bf26: one at each)
    [InlineData("struct P2<T> {origin h, origin k}\n    T is Source\n    T.(Source).Item is ref{h}/i32\n    public let w: ref{h}/i32\n    public let v: ref{k}/i32\n    public func other(self: ref/Self, b: ref/P2<Cursor{h}>{h: k, k: h}) -> i32\n        return 0", "UnprovenConstraint_Kd")] // R7-V1c (F's V1c ruling 3, SPEC 8.3.1, DECISIONS Q13): the parenthesized parameter Type and the Type it holds are one written occurrence, one record (ee393bf26: one at each)
    [InlineData("struct Box2<T> {origin h}\n    public let t: ref{h}/T\n    public func get(self: ref/Self, b: ref/Box2<Cursor{h}>{origin x}) -> ref{x}/Cursor{x} => b.t", "")] // V: b's Type `Box2<Cursor during h> during x` publishes `h outlives x` (Box2's Field), a premise of get proven at each use (O-757 (A), ruling 9.1; SPEC 15.6.1; owner O-877 (4)); the use row below owes it
    [InlineData("struct Box2<T> {origin h}\n    public let t: ref{h}/T\n    public func get(self: ref/Self, b: ref/Box2<Cursor{h}>{origin x}) -> ref{x}/Cursor{x} => b.t\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    let u: Option<Box2<Cursor{p}>{q}> = .None\n    return 0", "UnprovenOriginRelation_Kd")] // the use forms Box2 at Origins nothing relates: `p outlives q` unproven
    [InlineData("struct Holder<F> {origin h}\n    F is Callable<(Cursor{h}) -> i32>\n        effect confined\n    public let w: ref{h}/i32\nfunc g<G>(x: ref/Holder<G>{origin m}) -> i32\n    G is Callable<(Cursor{m}) -> i32>\n        effect confined\n    return 0", "")]
    [InlineData("struct Holder<F> {origin h}\n    F is Callable<(Cursor{h}) -> i32>\n        effect confined\n    public let w: ref{h}/i32\nfunc g<G>(x: ref/Holder<G>{origin m}) -> i32\n    G is Callable<(Cursor{m}) -> i32>\n    return 0", "UnsatisfiedEffectBound_Kd")]
    public void ATypeOccurrenceProvesItsConstraintsUnderItsOriginArguments(string declaration, string codes)
        => Assert.Equal(codes, string.Join(' ', ContextualCaptureTest.PublishedRecords(RegionPrelude + declaration + "\n").Select(static x => x.Code).Order(StringComparer.Ordinal)));

    // SPEC 10.1 step 5, 15.6.1, 15.6.4 (PLAN G707, G417): a call's Constraints hold under its whole substitution, its solved Origin
    // images included, as its signature does: a function's, a method's, a requirement's and a constructor's clause, two Origins, a
    // projection and a conformance clause, a clause beside a waiting anonymous argument and a bounded Callable clause's effect use. An
    // image the clause's other side does not equal proves nothing, the callee's own Origin in its own body included.
    [Theory]
    [InlineData("func f<U>(u: U, r: ref{origin b}/i32)\n    U is ref{b}/i32\n    return\nfunc use(x: ref/i32) => f(x, x)", "")]
    [InlineData("struct S\n    public func put<U>(self: ref/Self, u: U, r: ref{origin b}/i32)\n        U is ref{b}/i32\n        return\nfunc use(s: ref/S, x: ref/i32) => s.put(x, x)", "")]
    [InlineData("contract Put<T>\n    func put<U>(self: ref/Self, u: U, r: ref{origin a}/T)\n        U is ref{a}/T\nfunc use<C>(c: ref/C, x: ref/i32)\n    C is Put<i32>\n    c.put(x, x)", "")]
    [InlineData("func f<U, W>(u: U, w: W, r: ref{origin b}/i32, q: ref{origin c}/i32)\n    U is ref{b}/i32\n    W is ref{c}/i32\n    return\nfunc use(x: ref/i32, y: ref/i32) => f(x, y, x, y)", "")]
    [InlineData("func f<T>(v: ref/T, y: ref{origin k}/i32)\n    T is Source\n    T.(Source).Item is ref{k}/i32\n    return\nfunc use<U>(u: ref/U, z: ref{origin m}/i32)\n    U is Source\n    U.(Source).Item is ref{m}/i32\n    f(u, z)", "")]
    [InlineData("contract Keep<X>\nfunc f<U>(u: U, r: ref{origin b}/i32)\n    U is Keep<ref{b}/i32>\n    return\nfunc use<W>(w: W, x: ref{origin p}/i32)\n    W is Keep<ref{p}/i32>\n    f(w@move, x)", "")]
    [InlineData("struct Box<U>\n    public var n: i32 = 0\n    public init(u: U, r: ref{origin b}/i32)\n        U is ref{b}/i32\n        return\nfunc use(x: ref{origin p}/i32)\n    let b = Box<ref{p}/i32>.init(x, x)", "")]
    [InlineData("func f<U, F>(u: U, r: ref{origin b}/i32, action: F)\n    U is ref{b}/i32\n    F is Callable<(i32) -> i32>\n    return\nfunc use(x: ref/i32) => f(x, x, func (v) => v)", "")]
    [InlineData("func f<F>(action: ref/F, y: ref{origin k}/i32) -> i32\n    F is Callable<(Cursor{k}) -> i32>\n        effect confined\n    return 0\nfunc g<G>(a: ref/G, x: ref{origin m}/i32) -> i32\n    G is Callable<(Cursor{m}) -> i32>\n        effect confined\n    return f(a, x)", "")]
    [InlineData("func f<U>(u: U, r: ref{origin b}/i32)\n    U is ref{b}/i32\n    f<U>(u@move, r)", "")]
    [InlineData("func f<T>(x: ref{origin a}/i32, y: T) -> i32\n    T is ref{a}/i32\n    return 1\nfunc use() -> i32\n    let v = 4\n    return f(v@ref, v@ref)", "UnprovenConstraint_Kd")] // ort, V (SPEC 8.2.3, 15.6.5): each Borrow of v is its own finite Origin, so the identity compares two body-formed Origins, unproven until PLAN G1459 (O-548 (A), ruling G922-37; f(v@ref, w@ref)'s record)
    [InlineData("func f<U>(u: U, r: ref{origin b}/i32)\n    U is ref{b}/i32\n    return\nfunc use(x: ref/i32, y: ref/i32) => f(x, y)", "UnprovenConstraint_Kd")]
    [InlineData("func f<U>(u: U, r: ref{origin b}/i32)\n    U is ref{static}/i32\n    return\nfunc use(x: ref{origin p}/i32) => f(x, x)", "UnprovenConstraint_Kd")]
    [InlineData("struct S\n    public func put<U>(self: ref/Self, u: U, r: ref{origin b}/i32)\n        U is ref{b}/i32\n        return\nfunc use(s: ref/S, x: ref/i32, y: ref/i32) => s.put(x, y)", "UnprovenConstraint_Kd")]
    [InlineData("contract Put<T>\n    func put<U>(self: ref/Self, u: U, r: ref{origin a}/T)\n        U is ref{a}/T\nfunc use<C>(c: ref/C, x: ref/i32, y: ref/i32)\n    C is Put<i32>\n    c.put(x, y)", "UnprovenConstraint_Kd")]
    [InlineData("func f<U, W>(u: U, w: W, r: ref{origin b}/i32, q: ref{origin c}/i32)\n    U is ref{b}/i32\n    W is ref{c}/i32\n    return\nfunc use(x: ref/i32, y: ref/i32) => f(x, y, y, x)", "UnprovenConstraint_Kd")]
    [InlineData("func f<T>(v: ref/T, y: ref{origin k}/i32)\n    T is Source\n    T.(Source).Item is ref{k}/i32\n    return\nfunc use<U>(u: ref/U, z: ref{origin m}/i32, w: ref{origin n}/i32)\n    U is Source\n    U.(Source).Item is ref{m}/i32\n    f(u, w)", "UnprovenConstraint_Kd")]
    [InlineData("contract Keep<X>\nfunc f<U>(u: U, r: ref{origin b}/i32)\n    U is Keep<ref{b}/i32>\n    return\nfunc use<W>(w: W, x: ref{origin p}/i32, y: ref{origin q}/i32)\n    W is Keep<ref{p}/i32>\n    f(w@move, y)", "UnprovenConstraint_Kd")]
    [InlineData("struct Box<U>\n    public var n: i32 = 0\n    public init(u: U, r: ref{origin b}/i32)\n        U is ref{b}/i32\n        return\nfunc use(x: ref{origin p}/i32, y: ref{origin q}/i32)\n    let b = Box<ref{q}/i32>.init(y, x)", "UnprovenConstraint_Kd")]
    [InlineData("func f<U, F>(u: U, r: ref{origin b}/i32, action: F)\n    U is ref{b}/i32\n    F is Callable<(i32) -> i32>\n    return\nfunc use(x: ref/i32, y: ref/i32) => f(x, y, func (v) => v)", "UnprovenConstraint_Kd")]
    [InlineData("func f<F>(action: ref/F, y: ref{origin k}/i32) -> i32\n    F is Callable<(Cursor{k}) -> i32>\n        effect confined\n    return 0\nfunc g<G>(a: ref/G, x: ref{origin m}/i32) -> i32\n    G is Callable<(Cursor{m}) -> i32>\n    return f(a, x)", "UnsatisfiedEffectBound_Kd")]
    [InlineData("func f<U>(u: U, r: ref{origin b}/i32, q: ref{origin c}/i32)\n    U is ref{b}/i32\n    f<U>(u@move, q, r)", "UnprovenConstraint_Kd")]
    public void ACallProvesItsConstraintsUnderItsOriginImages(string declaration, string codes)
        => Assert.Equal(codes, string.Join(' ', ContextualCaptureTest.PublishedRecords(RegionPrelude + declaration + "\n").Select(static x => x.Code).Order(StringComparer.Ordinal)));

    // SPEC 15.6.4 steps 1 to 3, 10.1 step 5, 15.3.7 (PLAN G707, G700, G457 (R1)): a call's substitution is one value over both binders,
    // the Type declaring the callee and the callee, read by its signature, its Constraints, its declared Origin relations and a witness
    // comparison alike: a clause naming a parameter's elided Origin (In), the declaring Type's slot on another value of that Type (Sd, So),
    // a method called on another value in its own body (d_decl, Oq), an implementation's clause under the comparison's solved Origins (O2)
    // and a constructor's clause over its structure's slots (D). No image is read again as the callee's or the declaring Type's: a
    // clause over the declaring Type's Type slot (Gp, Gt), over both its Type and Origin slots (Hb) and over a parameter's elided Origin
    // beside them (Hi) takes each slot's image once. SPEC 10.5, 9.7.2, 7.7.4 (PLAN G457 (R1) (b)): a Function Item's signature is read
    // under the same one value, so an Item formed in its own member's body keeps the body's own slot (fr2): called, at an annotated
    // Function Type (its erasure asks nothing of U: fr2-ann, fr2-annv), with its slot inferred there, beside a length slot and through a
    // nested declaring occurrence; an Origin-carrying declaring Type is a located limit (fr2-he).
    [Theory]
    [InlineData("func f<U>(u: U, r: ref/i32)\n    U is ref{r}/i32\n    return\nfunc use(x: ref/i32) => f(x, x)", "")] // In1 V
    [InlineData("struct S\n    public func put<U>(self: ref/Self, u: U, r: ref/i32)\n        U is ref{r}/i32\n        return\nfunc use(s: ref/S, x: ref/i32) => s.put(x, x)", "")] // In1m V
    [InlineData("func f<U>(u: U, r: ref/i32)\n    U is ref{r}/i32\n    return\nfunc use(x: ref/i32, y: ref/i32) => f(x, y)", "UnprovenConstraint_Kd")] // In1i I
    [InlineData("func f<U>(u: U, r: ref/i32, q: ref/i32)\n    U is ref{r}/i32\n    f<U>(u@move, q, r)", "UnprovenConstraint_Kd")] // In1r I
    [InlineData("struct H {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func put<U>(self: ref/Self, u: U, q: ref{origin b}/i32)\n        U is ref{b}/i32\n        return\n    public func go(self: ref/Self, other: ref/H{origin o}, x: ref{a}/i32, y: ref{o}/i32)\n        other.put(y, y)", "")] // Sd1v V
    [InlineData("struct H {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func put<U>(self: ref/Self, u: U, q: ref{origin b}/i32)\n        U is ref{b}/i32\n        return\n    public func go(self: ref/Self, other: ref/H{origin o}, x: ref{a}/i32, y: ref{o}/i32)\n        other.put(x, y)", "UnprovenConstraint_Kd")] // Sd1i I
    [InlineData("struct H {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func put<U>(self: ref/Self, u: U, q: ref{origin b}/i32)\n        U is ref{b}/i32\n        return\n    public func go(self: ref/Self, other: ref/H{origin o}, x: ref{a}/i32, y: ref{o}/i32)\n        other.put(y, x)", "UnprovenConstraint_Kd")] // Sd2i I
    [InlineData("struct H {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func put2<U>(self: ref/Self, u: U)\n        U is ref{a}/i32\n        return\n    public func go(self: ref/Self, other: ref/H{origin o}, x: ref{a}/i32, y: ref{o}/i32)\n        other.put2(x)", "UnprovenConstraint_Kd")] // Sdp I
    [InlineData("struct H {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func put2<U>(self: ref/Self, u: U)\n        U is ref{a}/i32\n        return\n    public func go(self: ref/Self, other: ref/H{origin o}, x: ref{a}/i32, y: ref{o}/i32)\n        other.put2(y)", "")] // Sdpv V
    [InlineData("struct H {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func put<U>(self: ref/Self, u: U, q: ref{origin b}/i32)\n        U is ref{b}/i32\n        return\nfunc use(other: ref/H{origin o}, y: ref{o}/i32) => other.put(y, y)", "")] // So1v V
    [InlineData("struct H {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func put<U>(self: ref/Self, u: U, q: ref{origin b}/i32)\n        U is ref{b}/i32\n        return\nfunc use(other: ref/H{origin o}, x: ref{origin p}/i32, y: ref{o}/i32) => other.put(x, y)", "UnprovenConstraint_Kd")] // So1i I
    [InlineData(MethodOnAnotherValue, "")] // d_decl_ok V
    [InlineData("struct W {origin x}\n    public let r: ref{x}/i32\n    public init(r: ref{x}/i32) => self.r = r\n    public func m(self: ref/Self, y: ref{origin k}/i32, z: ref{origin j}/i32) -> ref{x}/i32\n        let w: W{k} = W.init(y)\n        let p: ref{j}/i32 = w.m(z, z)\n        return self.r", "UnprovenOriginRelation_Kd")] // d_decl_bad I
    [InlineData("contract Put\n    func put<U>(self: uniq/Self, u: U, r: ref{origin a}/i32)\n        U is ref{a}/i32\nstruct S\n    Self is Put\n    public func put<U>(self: uniq/Self, u: U, r: ref{origin b}/i32)\n        U is ref{b}/i32\n        return", "")] // O2 V
    [InlineData("contract Keep<X>\ncontract Put\n    func put<U>(self: uniq/Self, u: U, r: ref{origin a}/i32, q: ref{origin c}/i32)\n        U is Keep<ref{a}/i32>\nstruct S\n    Self is Put\n    public func put<U>(self: uniq/Self, u: U, r: ref{origin b}/i32, q: ref{origin d}/i32)\n        U is Keep<ref{d}/i32>\n        return", "UnprovenConstraint_Kd")] // O2ki I
    [InlineData("contract Put\n    func put<U>(self: uniq/Self, u: U, r: ref/i32)\n        U is ref{r}/i32\nstruct S\n    Self is Put\n    public func put<U>(self: uniq/Self, u: U, r: ref/i32)\n        U is ref{r}/i32\n        return", "")] // O2in V
    [InlineData("contract Put\n    func put<U>(self: uniq/Self, u: U, r: ref/i32, q: ref/i32)\n        U is ref{r}/i32\nstruct S\n    Self is Put\n    public func put<U>(self: uniq/Self, u: U, r: ref/i32, q: ref/i32)\n        U is ref{q}/i32\n        return", "UnprovenConstraint_Kd")] // O2ini I
    [InlineData("contract Put\n    func put<U>(self: uniq/Self, u: U, r: ref{origin a}/i32)\n        U is ref{a}/i32\nstruct S {origin x}\n    public let k: ref{x}/i32\n    public init(k: ref{x}/i32) => self.k = k\n    Self is Put\n    public func put<U>(self: uniq/Self, u: U, r: ref{origin b}/i32)\n        U is ref{b}/i32\n        return", "DeclarationOrderWarning_Kd")] // O2d V
    [InlineData("contract Put\n    func put<U>(self: uniq/Self, u: U, r: ref{origin a}/i32)\n        U is ref{a}/i32\nstruct S {origin x}\n    public let k: ref{x}/i32\n    public init(k: ref{x}/i32) => self.k = k\n    Self is Put\n    public func put<U>(self: uniq/Self, u: U, r: ref{origin b}/i32)\n        U is ref{x}/i32\n        return", "DeclarationOrderWarning_Kd UnprovenConstraint_Kd")] // O2di I
    [InlineData("struct W {origin x}\n    public let r: ref{x}/i32\n    public init(r: ref{x}/i32) => self.r = r\n    public func m(self: ref/Self, y: ref{origin k}/i32, c: uniq/ref{origin q}/i32, z: ref{q}/i32)\n        origin x outlives q\n        let w: W{k} = W.init(y)\n        w.m(z, c, z)", "UnprovenOriginRelation_Kd")] // Oq1i I
    [InlineData("struct W {origin x}\n    public let r: ref{x}/i32\n    public init(r: ref{x}/i32) => self.r = r\n    public func m(self: ref/Self, y: ref{origin k}/i32, c: uniq/ref{origin q}/i32, z: ref{q}/i32)\n        origin x outlives q\n        origin k outlives q\n        let w: W{k} = W.init(y)\n        w.m(z, c, z)", "")] // Oq1v V
    [InlineData("struct Box<U>\n    public var n: i32 = 0\n    public init(u: U)\n        U is i32\n        return\nfunc use(x: ref{origin p}/i32)\n    let b = Box<i32>.init(1)", "")] // D1 V
    [InlineData("struct Box<U>\n    public var n: i32 = 0\n    public init(u: U)\n        U is i32\n        return\nfunc use(x: ref{origin p}/i32)\n    let b = Box.init(1)", "")] // D8 V
    [InlineData("struct Box<X>\n    public var n: i32 = 0\nstruct G<T>\n    public var n: i32 = 0\n    public func put2<U>(self: ref/Self, u: ref/U)\n        U is Box<T>\n        return\n    public func go(self: ref/Self, other: ref/G<i32>, x: ref/Box<T>, y: ref/Box<i32>)\n        other.put2(x)", "UnprovenConstraint_Kd")] // Gp1i I
    [InlineData("struct Box<X>\n    public var n: i32 = 0\nstruct G<T>\n    public var n: i32 = 0\n    public func put2<U>(self: ref/Self, u: ref/U)\n        U is Box<T>\n        return\n    public func go(self: ref/Self, other: ref/G<i32>, x: ref/Box<T>, y: ref/Box<i32>)\n        other.put2(y)", "")] // Gp1v V
    [InlineData("struct Box<X>\n    public var n: i32 = 0\nstruct G<T>\n    public var n: i32 = 0\n    public func put2<U>(self: ref/Self, u: ref/U)\n        U is Box<T>\n        return\n    public func go(self: ref/Self)\n        let g = G<i32>.put2<Box<T>>", "UnprovenConstraint_Kd")] // Fg1i I (a function reference, C5)
    [InlineData("struct Box<X>\n    public var n: i32 = 0\nstruct G<T>\n    public var n: i32 = 0\n    public func put2<U>(self: ref/Self, u: ref/U)\n        U is Box<T>\n        return\n    public func go(self: ref/Self)\n        let g = G<i32>.put2<Box<i32>>", "")] // Fg1v V
    [InlineData("struct G<T>\n    public var n: i32 = 0\n    public func put<U>(self: ref/Self, u: U, q: ref{origin b}/T)\n        U is ref{b}/T\n        return\n    public func go(self: ref/Self, other: ref/G<i32>, x: ref/T, y: ref/i32)\n        other.put(x, y)", "UnprovenConstraint_Kd")] // Gt1i I
    [InlineData("struct G<T>\n    public var n: i32 = 0\n    public func put<U>(self: ref/Self, u: U, q: ref{origin b}/T)\n        U is ref{b}/T\n        return\n    public func go(self: ref/Self, other: ref/G<i32>, x: ref/T, y: ref/i32)\n        other.put(y, y)", "")] // Gt1v V
    [InlineData("struct G<T>\n    public var n: i32 = 0\n    public func put<U>(self: ref/Self, u: U, q: ref{origin b}/T)\n        U is ref{b}/T\n        return\n    public func go(self: ref/Self, other: ref/G<i32>, x: ref/T, y: ref/i32)\n        self.put(x, x)", "")] // Gt2v V
    [InlineData("struct Two<X, Y>\n    public var n: i32 = 0\nstruct H<T> {origin a}\n    public let r: ref{a}/T\n    public init(r: ref{a}/T) => self.r = r\n    public func m<U>(self: ref/Self, u: ref/U, q: ref{origin b}/i32)\n        U is Two<ref{a}/T, ref{b}/i32>\n        return\nfunc use(h: ref/H<i32>{origin o}, t: ref/Two<ref{o}/i32, ref{origin p}/i32>, q: ref{p}/i32) => h.m(t, q)", "")] // Hb1v V
    [InlineData("struct Two<X, Y>\n    public var n: i32 = 0\nstruct H<T> {origin a}\n    public let r: ref{a}/T\n    public init(r: ref{a}/T) => self.r = r\n    public func m<U>(self: ref/Self, u: ref/U, q: ref{origin b}/i32)\n        U is Two<ref{a}/T, ref{b}/i32>\n        return\nfunc use(h: ref/H<i32>{origin o}, t: ref/Two<ref{o}/i32, ref{origin p}/i32>, q: ref{p}/i32, q2: ref{origin p2}/i32) => h.m(t, q2)", "UnprovenConstraint_Kd")] // Hb1i I
    [InlineData("struct Two<X, Y>\n    public var n: i32 = 0\nstruct H<T> {origin a}\n    public let r: ref{a}/T\n    public init(r: ref{a}/T) => self.r = r\n    public func m<U>(self: ref/Self, u: ref/U, q: ref{origin b}/i32)\n        U is Two<ref{a}/T, ref{b}/i32>\n        return\n    public func go(self: ref/Self, other: ref/H<i32>{origin o}, t: ref/Two<ref{a}/T, ref{origin p}/i32>, s: ref/Two<ref{o}/i32, ref{p}/i32>, q: ref{p}/i32)\n        other.m(t, q)", "UnprovenConstraint_Kd")] // Hb3i I
    [InlineData("struct Two<X, Y>\n    public var n: i32 = 0\nstruct H<T> {origin a}\n    public let r: ref{a}/T\n    public init(r: ref{a}/T) => self.r = r\n    public func m<U>(self: ref/Self, u: ref/U, q: ref{origin b}/i32)\n        U is Two<ref{a}/T, ref{b}/i32>\n        return\n    public func go(self: ref/Self, other: ref/H<i32>{origin o}, t: ref/Two<ref{a}/T, ref{origin p}/i32>, s: ref/Two<ref{o}/i32, ref{p}/i32>, q: ref{p}/i32)\n        self.m(t, q)", "")] // Hb3v V
    [InlineData("struct Two<X, Y>\n    public var n: i32 = 0\nstruct H<T> {origin a}\n    public let r: ref{a}/T\n    public init(r: ref{a}/T) => self.r = r\n    public func m<U>(self: ref/Self, u: ref/U, q: ref{origin b}/i32)\n        U is Two<ref{a}/T, ref{b}/i32>\n        return\n    public func go(self: ref/Self, other: ref/H<i32>{origin o}, t: ref/Two<ref{a}/T, ref{origin p}/i32>, s: ref/Two<ref{o}/i32, ref{p}/i32>, q: ref{p}/i32)\n        other.m(s, q)", "")] // Hb4v V
    [InlineData("struct H {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func put<U>(self: ref/Self, u: U, w: ref/i32)\n        U is ref{w}/i32\n        return\n    public func go(self: ref/Self, other: ref/H{origin o}, x: ref{a}/i32, y: ref{o}/i32)\n        other.put(x, y)", "UnprovenConstraint_Kd")] // Hi1i I
    [InlineData("struct H {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func put<U>(self: ref/Self, u: U, w: ref/i32)\n        U is ref{w}/i32\n        return\n    public func go(self: ref/Self, other: ref/H{origin o}, x: ref{a}/i32, y: ref{o}/i32)\n        other.put(y, y)", "")] // Hi1v V
    [InlineData("struct H {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func put<U>(self: ref/Self, u: U, w: ref/i32)\n        U is ref{w}/i32\n        return\n    public func go(self: ref/Self, other: ref/H{origin o}, x: ref{a}/i32, y: ref{o}/i32)\n        self.put(x, x)", "")] // Hi2v V
    [InlineData("contract Put\n    func put<U>(self: uniq/Self, u: U, r: ref{origin a}/i32)\n        U is ref{a}/i32\nstruct S\n    Self is Put\n    public func put<U>(self: uniq/Self, u: U, r: ref/i32)\n        U is ref{r}/i32\n        return", "")] // O2inm V
    [InlineData("contract Put\n    func put<U>(self: uniq/Self, u: U, r: ref{origin a}/i32, q: ref{origin c}/i32)\n        U is ref{a}/i32\nstruct S\n    Self is Put\n    public func put<U>(self: uniq/Self, u: U, r: ref/i32, q: ref/i32)\n        U is ref{q}/i32\n        return", "UnprovenConstraint_Kd")] // O2inmi I
    [InlineData(ItemInItsOwnBody + "        let g = G<U>.put2<i32>\n        g(gi, n, gi, gi, n)", "NoApplicableOverload_Kd")] // fr2i I
    [InlineData(ItemInItsOwnBody + "        let g = G<U>.put2<i32>\n        g(gu, n, gi, gi, n)", "")] // fr2v V
    [InlineData(ItemInItsOwnBody + "        U is Owned\n        let g: " + ItemAtInt + " = G<U>.put2<i32>\n        g(gi, n, gi, gi, n)", "TypeMismatch_Kd")] // fr2-anno I
    [InlineData(ItemInItsOwnBody + "        U is Owned\n        let g: " + ItemAtOwn + " = G<U>.put2<i32>\n        g(gu, n, gi, gi, n)", "")] // fr2-annov V
    [InlineData(ItemInItsOwnBody + "        let g: " + ItemAtInt + " = G<U>.put2<i32>\n        g(gi, n, gi, gi, n)", "TypeMismatch_Kd")] // fr2-ann I (and U not Owned)
    [InlineData(ItemInItsOwnBody + "        let g: " + ItemAtOwn + " = G<U>.put2<i32>\n        g(gu, n, gi, gi, n)", "")] // fr2-annv V (U not Owned)
    [InlineData(ItemInItsOwnBody + "        U is Owned\n        let g: " + ItemAtInt + " = G<U>.put2\n        g(gi, n, gi, gi, n)", "TypeMismatch_Kd")] // fr2-inf I
    [InlineData(ItemInItsOwnBody + "        U is Owned\n        let g: " + ItemAtOwn + " = G<U>.put2\n        g(gu, n, gi, gi, n)", "")] // fr2-infv V
    [InlineData(ItemInItsOwnBody + "        return\n    public func go<U>(self: ref/Self, gi: ref/G<i32>, gu: ref/G<U>, n: ref/i32)\n        let g = G<U>.put2<i32>\n        g(gi, n, gi, gi, n)", "NoApplicableOverload_Kd")] // fr2-go I (another method's own U)
    [InlineData(ItemInItsOwnBody + "        return\n    public func go<U>(self: ref/Self, gi: ref/G<i32>, gu: ref/G<U>, n: ref/i32)\n        let g = G<U>.put2<i32>\n        g(gu, n, gi, gi, n)", "")] // fr2-gov V
    [InlineData(ItemWithLength + "        g(gi, n, a2, gi, gi, n, a2)", "NoApplicableOverload_Kd")] // fr2-len I
    [InlineData(ItemWithLength + "        g(gu, n, a2, gi, gi, n, a2)", "")] // fr2-lenv V
    [InlineData(ItemInNestedType + "            g(gi, n, gi, gi, n)", "NoApplicableOverload_Kd")] // fr2-nest I
    [InlineData(ItemInNestedType + "            g(gu, n, gi, gi, n)", "")] // fr2-nestv V
    [InlineData(ItemOfOriginType + "        g(hi, n, hi, hi, n)", "Unsupported_Kd")] // fr2-he I (a located limit)
    [InlineData(ItemOfOriginType + "        g(hu, n, hi, hi, n)", "Unsupported_Kd")] // fr2-hev V (a located limit)
    public void ACallIsJudgedUnderItsOneSubstitution(string declaration, string codes)
        => Assert.Equal(codes, string.Join(' ', ContextualCaptureTest.PublishedRecords(RegionPrelude + declaration + "\n").Select(static x => x.Code).Order(StringComparer.Ordinal)));

    // The same call through MIR (PLAN G707): MIR reads the call's interned substitution (Subst), column for column the value Binding
    // judged it under, and builds the body without a finding.
    [Fact]
    public void ACallUnderItsOneSubstitutionBuildsMir()
    {
        var c = MirBuildTest.Compile(RegionPrelude + MethodOnAnotherValue + "\n");
        Assert.True(c.Binding.Result.IsComplete);
        Assert.Empty(c.BuildMir().Findings);
    }

    // SPEC 8.2.1, 15.3.4: an Origin is declared once in a `when` list.
    [Theory]
    [InlineData("struct W<T> {origin w}\n    public let v: i32\n    Self is Source when T is Cursor{origin k}.Item, T is Cursor{origin k}.Item\n        associate Item is i32", true)]
    public void ASetRepeatsOnlyAcrossInvisibleDeclarations(string declaration, bool duplicate)
        => Assert.Equal(duplicate, ContextualCaptureTest.PublishedRecords(RegionPrelude + declaration + "\n").Any(static x => x.Code == nameof(DiagnosticCode.DuplicateBinding_Kd)));

    // SPEC 23.1.2: binding a header for its Origins keeps the header's records its own, so an invalid parameter Type and an independent
    // failure of the Constraint that triggered it each keep their record.
    [Fact]
    public void AHeaderBoundForItsSetsKeepsItsOwnRecords()
    {
        var source = RegionPrelude + "func f<T>(value: ref/T, y: ref{origin k}/i32, w: Missing) -> i32\n    T is Source\n" +
            "    T.(Source).Item is Cursor{k}.Nope\n    return 0\n";
        var lines = ContextualCaptureTest.PublishedRecords(source).Select(x => source[..x.Span.Start].Count(static c => c == '\n')).ToArray();
        var header = source[..source.IndexOf("w: Missing", StringComparison.Ordinal)].Count(static c => c == '\n');
        var constraint = source[..source.IndexOf(".Nope", StringComparison.Ordinal)].Count(static c => c == '\n');
        Assert.Contains(header, lines);
        Assert.Contains(constraint, lines);
    }

    // SPEC 5.7, 15.3.2: a raw layer's `self` names the holding value on an inline layer of storage (a Field's or payload's Type, or a
    // Tuple or fixed-array element of one), read from the one storage predicate (StorageType), and nothing elsewhere in storage: a
    // Field's Type argument or Function Type, a payload's Function Type and a base clause all get InvalidOriginBinding_Kd.
    [Theory]
    [InlineData("struct S\n    public let p: raw{own}/i32", "")]
    [InlineData("struct S\n    public let p: (raw{own}/i32, i32)", "")]
    [InlineData("enum E\n    One(raw{own}/i32)\n    Two", "")]
    [InlineData("open struct Box<T>\n    public let v: i32\nstruct S\n    public let p: Box<raw{own}/i32>", "InvalidOriginBinding_Kd")]
    [InlineData("enum E\n    One((raw{own}/i32) -> ())\n    Two", "InvalidOriginBinding_Kd")]
    [InlineData("struct S\n    public let f: (raw{own}/i32) -> ()", "InvalidOriginBinding_Kd")]
    [InlineData("open struct Box<T>\n    public let v: i32\nstruct D : Box<raw{own}/i32>\n    public let w: i32", "InvalidOriginBinding_Kd")]
    public void RawSelfNamesOnlyInlineStorage(string declaration, string codes)
    {
        var records = ContextualCaptureTest.PublishedRecords(RegionPrelude + declaration + "\n").Select(static x => x.Code).ToArray();
        Assert.Equal(codes, string.Join(' ', records.Where(static x => x is nameof(DiagnosticCode.InvalidOriginBinding_Kd) or nameof(DiagnosticCode.MissingOriginBinding_Kd))));
    }
}
