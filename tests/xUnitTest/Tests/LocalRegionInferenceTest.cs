// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public partial class LocalRegionInferenceTest(ITestOutputHelper output)
{
    // inv_low: three slots a projection drops (no fit, no position), bounded by the relations of the local's Type alone, each the
    // well-formedness of two borrow layers in a projected argument: `k over w`, `w over l`, `p over l`, `l over q`. Its premise follows.
    internal const string InvLow = LocalOriginClauseTest.Dropped +
        "struct H<T>\n    Self is Src\n    public var v: Option<T>\n    public init() => self.v = .None\n    public func read(self: ref/Self) -> i32 => 1\n" +
        "func f(p: ref/i32, q: ref/i32) -> i32\n";

    internal const string InvLowBody = "    let t: (H<ref{origin w}/ref{origin k}/i32>.Item, H<ref{origin l}/ref{w}/i32>.Item, H<ref{l}/ref{p}/i32>.Item, " +
        "H<ref{q}/ref{l}/i32>.Item) = (1, 2, 3, 4)\n    return t.0\n";

    // sib_call: inv_low's relations in a callee's header, whose result gives three slots their values. Its premise follows.
    private const string SibCall = Callback +
        "struct N {origin s}\nfunc mk {origin w, origin k, origin l} (p: ref/i32, q: C) -> (Option<N{w}>, Option<N{k}>, Option<N{l}>)\n    k outlives w\n    w outlives l\n" +
        "    p outlives l\n    l outlives q.s\n    return $abort(\"no\")\nfunc f(p: ref/i32, q: C) -> i32\n";

    private const string SibCallBody = "    let t: (Option<N{origin w}>, Option<N{origin k}>, Option<N{origin l}>) = mk(p, q@move)\n    return 0\n";

    // A stored function's input makes `s` contravariant.
    private const string Callback = "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n\n";

    // A local's contravariant slot with two lower bounds proven in neither direction, the two initializers' `a` and `b`, which the call's
    // argument `c` outlives.
    private const string NoPrincipal = Callback + "func f(a: ref/i32, b: ref/i32, c: ref/i32, g: (ref{a}/i32) -> i32, h: (ref{b}/i32) -> i32) -> i32\n    c outlives a\n" +
        "    c outlives b\n    let k: (C{origin x}, C{x}) = (C.init(g@move), C.init(h@move))\n    return k.0.call(c)\npublic func main() => ()\n";

    // The principal candidate `c` of a contravariant slot comes from a relation of the local's Type; `local@ref` does not outlive it.
    private const string Principal = Callback + OverType + "func f(a: ref/i32, b: ref/i32, c: ref/i32, g: (ref{a}/i32) -> i32) -> i32\n    c outlives a\n" +
        "    c outlives b\n    let h0 = C.init(g@move)\n    let h: (C{origin x}, BOUNDS) = (h0@move, .None, .None)\n    let local: i32 = 5\n    return h.0.call(local@ref)\n" +
        "public func main() => ()\n";

    // A list node, two nodes that each omit their argument's Origin, y's Borrow in the inner one.
    private const string Node = "func see<T>(t: ref/T) => ()\nstruct B<T>\n    public let p: Option<obj/B<T>>\n    public let q: T\n    public init(p: Option<obj/B<T>>, q: T)\n" +
        "        self.p = p@move\n        self.q = q@move\npublic func main()\n    let x: i32 = 7\n    var y: i32 = 7\n" +
        "    let a = B<ref/i32>.init(.Some(B<ref/i32>.init(.None, y@ref)@obj), x@ref)\n";

    // Three structs that hold their argument behind `obj/`, so at an invariant position.
    private const string CyclicObject = "func see<T>(t: ref/T) => ()\nstruct B<T>\n    public let q: T\n    public init(q: T) => self.q = q@move\n" +
        "struct A<T>\n    public let b: obj/B<T>\n    public init(b: obj/B<T>) => self.b = b@move\n" +
        "struct C<T>\n    public let a: obj/A<T>\n    public let b: obj/B<T>\n    public init(a: obj/A<T>, b: obj/B<T>)\n        self.a = a@move\n        self.b = b@move\n";

    // A Closure appends a call-local borrow to the `var` capture of a local whose element Origin has no candidate.
    private const string Capture = "func leak() -> i32\n    LOCAL\n    var f = func [var arr@move] () -> i32\n        let local: i32 = 1\n        STORE\n        return 0\n" +
        "    return f@uniq()\npublic func main() => ()\n";

    // A block-local borrow stored into a value that names a `let` local's region, outside any Closure (BU's review of 2a0-3b, round 3).
    private const string Moved = "func leak() -> i32\n    LOCAL\n    var w = arr@move\n    if true\n        let local: i32 = 1\n        STORE\n    return w[0]@follow\n" +
        "public func main() => ()\n";

    // PLAN G65's h2: a Closure stores a call-local borrow into its `var` capture of a `let` local whose two qualifier slots bind each other.
    private const string H2 = "func leak() -> i32\n    let o = Option<Array<ref/i32>>.Some(Array<ref/i32>.init(capacity: 0))\n" +
        "    var f = func [var o@move] (n: i32) -> i32\nREAD        let local: i32 = n\n        var inner: Array<ref/i32> = []\n" +
        "        inner.append(local@ref)\n        o = .Some(inner@move)\n        return 0\n    let first = f@uniq(41)\n    return first + f@uniq(7)\n" +
        "public func main() => ()\n";

    // h2b: the next call reads the stored borrow in place.
    private const string H2bRead = "        match o\n            .Some(let a)\n                if a.length > 0\n                    let old: i32 = a[0]@follow\n" +
        "                    return old\n            _ => return 0\n";

    // The S3 demo (audit-origins 5): a local Function input bounded through a relation of the local's Type by another inferred slot.
    private const string S3Demo = S3Signature + "    var kSlot: Option<Ink{origin k}> = .None\n    let pair: (View<T>{origin w}, (View<T>{k}) -> (), Option<Over{a: k, b: w}>) = (x@move, sink@move, .None)\n" +
        "    return pair.0@move\npublic func main() => ()\n" + LocalOriginClauseTest.InkType;

    // The S3 demo's View, with an init for the rows that build one, and its signature with its premise (R7-O2 A4-L's sibling rows).
    private const string S3View = OverType + "struct View<T> {origin source}\n    public let data: ref{source}/T\n";

    private const string S3ViewInit = S3View + "    public init(data: ref{source}/T) => self.data = data\n";

    private const string S3Signature = S3View +
        "func demo<T> {origin s} (x: View<T>, anchor: ref{s}/i32, sink: (View<T>{s}) -> ()) -> View<T>{x.source}\n    x.source outlives s\n";

    // s3_sib: the S3 demo with a third sibling m that bounds k, which w reads; the result's Origin follows.
    private const string S3Sib = S3View + "func demo<T> {origin s} (x: View<T>, y: View<T>, anchor: ref{s}/i32, sink: (View<T>{s}) -> ()) -> View<T>{";

    private const string S3SibBody = "\n    x.source outlives s\n    y.source outlives s\n" +
        "    let pair: (View<T>{origin w}, (View<T>{k}) -> (), View<T>{origin m}, Option<Over{a: origin k, b: w}>, Option<Over{a: m, b: k}>) = " +
        "(x@move, sink@move, y@move, .None, .None)\n    return pair.0@move\n";

    // sib_rev: a Type whose second slot outlives its first, so a local's xS reads its sibling xT; the result's Origin follows.
    private const string SibRev = "struct V2 {origin s, origin t}\n    t outlives s\n    public let a: ref{s}/i32\n    public let b: ref{t}/i32\n" +
        "    public init(a: ref{s}/i32, b: ref{t}/i32)\n        self.a = a\n        self.b = b\nfunc f(p: ref/i32, q: ref/i32) -> ref{";

    private const string SibRevBody = "\n    q outlives p\n    let h: V2{s: origin xS, t: origin xT} = V2.init(p, q)\n    return h.a\n";

    // rb_let: an annotated `let` in a Closure body, which Bind binds again once the generic call classifies the Closure; its premise
    // follows.
    private const string RbLet = LocalOriginClauseTest.Holder + "func apply<F is Callable<() -> i32>>(f: F) -> i32\n    return f()\n" +
        "func g(a: ref/i32, b: ref/i32) -> i32\n";

    private const string RbLetBody = "    let n = apply(func [a, b] () -> i32\n        var r = a\n        let h: H{origin x} = H.init(r)\n" +
        "        let k: ref{b}/i32 = h.item\n        return k@follow\n    )\n    return n\n";

    [Theory]
    [InlineData("Reassign", "let first = 0\nvar view = first@ref\nlet second = 5\nview = second@ref\nrequire view@follow == 5 else => $abort(\"view\")")]
    [InlineData("BothUses", "let first = 0\nvar view = first@ref\nrequire view@follow == 0 else => $abort(\"before\")\nlet second = 5\nview = second@ref\nrequire view@follow == 5 else => $abort(\"after\")")]
    [InlineData("EndedLoan", "var first = 0\nvar view = first@ref\nlet second = 5\nview = second@ref\nfirst = 9\nrequire view@follow == 5 and first == 9 else => $abort(\"ended\")")]
    [InlineData("Annotation", "let first = 0\nvar view: ref/i32 = first@ref\nlet second = 5\nview = second@ref\nrequire view@follow == 5 else => $abort(\"view\")")]
    [InlineData("Inputs", "func pick(a: ref/i32, b: ref/i32) -> ref{a and b}/i32\n    var view = a\n    view = b\n    return view\nlet first = 1\nlet second = 5\nrequire pick(first@ref, second@ref)@follow == 5 else => $abort(\"inputs\")")]
    public void UsesOneLocalTypeAndTheCurrentValue(string name, string source)
        => ScalarEmissionTest.EmitFixture("LocalRegion" + name, source, string.Empty);

    [Theory]
    [InlineData("Branch", "let a = 1\nlet b = 2\nvar view = a@ref\nif a == 1\n    view = b@ref\nelse\n    view = a@ref\nrequire view@follow == 2 else => $abort(\"branch\")")]
    [InlineData("Loop", "let a = 1\nlet b = 2\nvar view = a@ref\nvar n = 0\nwhile n < 3\n    require view@follow >= 1 else => $abort(\"before\")\n    view = b@ref\n    n += 1\nrequire view@follow == 2 else => $abort(\"loop\")")]
    [InlineData("CopyEnds", "var a = 1\nlet b = 2\nvar view = a@ref\nlet saved = view\nview = b@ref\nrequire saved@follow == 1 else => $abort(\"saved\")\na = 3\nrequire view@follow == 2 else => $abort(\"current\")")]
    [InlineData("Uniq", "var a = 1\nvar b = 2\nvar view = a@uniq\nview = b@uniq\na = 3\nview@follow = 5\nrequire b == 5 and a == 3 else => $abort(\"uniq\")")]
    public void FollowsControlFlowAndEndsOnlyUnusedLoans(string name, string source)
        => ScalarEmissionTest.EmitFixture("LocalRegion" + name, source, string.Empty);

    [Theory]
    [InlineData("var a = 1\nvar b = 2\nvar view = a@ref\nif a == 1\n    view = b@ref\na = 3\nrequire view@follow == 2 else => $abort(\"branch\")", "a = 3")]
    [InlineData("var a = 1\nvar b = 2\nvar view = a@ref\nvar n = 0\nwhile n < 3\n    b = 3\n    require view@follow >= 1 else => $abort(\"old\")\n    view = b@ref\n    require view@follow == 3 else => $abort(\"loop\")\n    n += 1\nrequire view@follow == 3 else => $abort(\"after\")", "b = 3")]
    public void KeepsEveryLoanReachingAJoin(string source, string location)
    {
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Contains(errors, x => x.Code == nameof(DiagnosticCode.ComparisonLoanConflict_Kd) && source.Substring(x.Span!.Value.Start, x.Span.Value.Length) == location);
        Assert.DoesNotContain(errors, x => x.Category == DiagnosticCategory.Unsupported);
    }

    [Theory]
    [InlineData("var first = 0\nvar view = first@ref\nlet saved = view\nlet second = 5\nview = second@ref\nfirst = 9\nrequire saved@follow == 0 else => $abort(\"saved\")", "first = 9")]
    [InlineData("var first = 0\nvar view = first@ref\nvar second = 5\nview = second@ref\nsecond = 9\nrequire view@follow == 5 else => $abort(\"view\")", "second = 9")]
    public void AssignmentKeepsEveryLiveHolder(string source, string location)
    {
        var errors = DiagnosticCorpus.Check(source).Diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error).ToArray();
        var error = Assert.Single(errors);
        Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), error.Code);
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.Equal(location, source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.NotEmpty(error.Related!);
    }

    [Theory]
    [InlineData("")]
    [InlineData("    loop => ()\n")]
    public void FiniteToInferredToFixedIsRefutedEvenAfterNoncompletion(string continuation)
    {
        var source = "func bad(input: ref/i32) -> ref{input}/i32\n    var view = input\n    let local = 5\n    view = local@ref\n" + continuation + "    return view\npublic func main() => ()";
        var errors = DiagnosticCorpus.Check(source).Diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error).ToArray();
        var error = Assert.Single(errors);
        Assert.Equal(nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), error.Code);
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.Contains("outlives", error.Label, StringComparison.Ordinal);
        Assert.Contains(error.Related!, x => x.Role == "origin");
    }

    [Fact]
    public void FixedInputRelationsStillNeedAPremise()
    {
        const string Source = "func bad(a: ref/i32, b: ref/i32) -> ref{a}/i32\n    var view = a\n    view = b\n    return view\npublic func main() => ()";
        var error = Assert.Single(DiagnosticCorpus.Check(Source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), error.Code);
        Assert.Equal(DiagnosticCategory.Proof, error.Category);
        Assert.Contains("b outlives a", error.Label, StringComparison.Ordinal);
    }

    [Fact]
    public void FiniteChainHasTheSameEvidenceInEveryOutput()
    {
        const string Source = "func bad(input: ref/i32) -> ref{input}/i32\n    var view = input\n    let local = 5\n    view = local@ref\n    return view\npublic func main() => ()";
        var check = DiagnosticCorpus.Check(Source);
        var record = Assert.Single(check.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), record.Code);
        Assert.Equal("view", Source.Substring(record.Span!.Value.Start, record.Span.Value.Length));
        Assert.Equal("requires the borrow local@ref outlives input, which is false", record.Label);
        Assert.Contains(record.Related!, x => Source.Substring(x.Span!.Value.Start, x.Span.Value.Length) == "local@ref");
        var result = new DiagnosticResult(check.Diagnostics, check.Sources);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        Assert.Contains("local@ref", console.Text, StringComparison.Ordinal);
        Assert.Contains(" = origin:", console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(check.Sources[record.Source].Path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(check, [identity], identity, related)[identity]);
            Assert.Equal((record.Code, record.Display!.Range), (sent.Code, sent.Range));
        }

        var json = JsonSerializer.Serialize(result, DiagnosticJsonContext.Default.DiagnosticResult);
        Assert.Equal(result, JsonSerializer.Deserialize(json, DiagnosticJsonContext.Default.DiagnosticResult));
    }

    // SPEC 23.1, 15.4.4 (DECISIONS R4-M133; PLAN G492-a (ii)): a record shows and relates the Borrow at the operand that supplies its end
    // when that Borrow, or the value it is stored through, reads a `let` local's region in the local's own body, where the region is its
    // value: a Reborrow through `let rr`, a `let` slice's element Borrow stored into a `var`, and a call whose Closure captured a `let`
    // array, which holds no Borrow at the operand, so the end is shown there. Each showed the `let` initializer's Borrow instead. us1v
    // (the owner's O-385 (a)): a comparison's bound `z outlives x` is stored in the region graph as the comparison read it, the slot z,
    // and read as stored, so the Borrow n@ref that z's value bound brought in is shown and related (it was read back as z's value and
    // matched at the comparison, where no Borrow is: "the borrow n" related at the call).
    [Theory]
    [InlineData("func f(p: ref/i32) -> ref{p}/i32\n    var local: i32 = 1\n    var r = local@uniq\n    let rr = r@uniq\n    return rr@follow@follow@ref\n", "rr@follow@follow@ref", "the borrow rr@follow@follow@ref outlives p", "rr@follow@follow@ref")]
    [InlineData("func f(x: ref/i32) -> ref{x}/i32\n    let values = [1, 2, 3]\n    let s = values[0..2]\n    var view = x\n    view = s[0]@ref\n    return view\n", "view", "the borrow s[0]@ref outlives x", "s[0]@ref")]
    [InlineData("func bad() -> ref{static}/i32\n    let n = 7\n    let values: [1 of ref/i32] = [n@ref]\n    let f = func [values] () => values[0]\n    return f()\n", "f()", "the borrow n outlives static", "f()")]
    [InlineData("func h(w: ref/i64, v: ref/i64) -> ref{v}/i64\n    w outlives v\n    return w\nfunc outer(p: ref/i64) -> ref{p}/i64\n    let n: i64 = 1\n    let z = n@ref\n    var x = p\n    let f: (ref{z}/i64, ref{x}/i64) -> ref{x}/i64 = h\n    return f(z, x)\n", "f(z, x)", "the borrow n@ref outlives p", "n@ref")]
    public void ARecordShowsTheOperandsBorrowThroughALetRegion(string function, string at, string relation, string related)
    {
        var source = function + "public func main() => ()\n";
        var label = $"requires {relation}, which is false";
        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics, x => Text(x.Span) == at && x.Label == label);
        Assert.Equal(nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), record.Code);
        Assert.Contains(record.Related!, x => x.Role == "origin" && Text(x.Span) == related);

        string Text(SourceSpan? span) => span is { } value ? source.Substring(value.Start, value.Length) : string.Empty;
    }

    // The owner's O-385 (a) (PLAN G492-a (ii), revision 4; DECISIONS R4-M133 as amended): the local-region graph stores a comparison's
    // bound as the comparison read it, the slot, and its readers take a parent as stored. Two comparisons give `w outlives z` and `z
    // outlives x` over three `let` regions, so x's region reaches w's source, the Borrow n@ref, through z's region: sib2 (Exclusive
    // layers, which also need the Middle's O-375 Q2 (a) solve) and its one-direction form over `idf`. Each read the stored slot of z
    // back as z's value `p`, so x's sources were `p` alone. The rows are the `var` forms (sib2v, chainv): under the owner's O-400 (b)
    // the `let` forms' comparisons are the located limit (only the region reading decides them), which leaves no Compared row and so
    // stores no bound (OriginPremiseCatalogTest.StoredReadingRows' sib2 and chain rows pin that limit).
    [Theory]
    [InlineData("sib2v", null)]
    [InlineData("chainv", "func idf(w: ref/i64) -> ref{w}/i64 => w\nfunc outer(p: ref/i64) -> i32\n    let n: i64 = 1\n    var w = n@ref\n    var z = p\n    var x = p\n    let f1: (ref{w}/i64) -> ref{z}/i64 = idf\n    let f2: (ref{z}/i64) -> ref{x}/i64 = idf\n    return 0\n")]
    public void AComparedRegionsSourcesReachThroughTheStoredSlot(string row, string? body)
    {
        var c = MirBuildTest.Compile((body ?? OriginPremiseCatalogTest.StoredReadingRows.Single(x => x.Data.Item1 == row).Data.Item2) + MainDeclaration);
        var outer = Assert.Single(c.BuildMir().Bodies.ToArray(), static x => x.Key.Decl?.Name == "outer");
        var (x, w) = (Region("x"), Region("w"));
        var borrow = Assert.Single(c.Binding.LocalRegionSources(w).ToArray(), static s => s.Origin.Kind is not (OriginKind.Input or OriginKind.Parameter)).Origin;
        var sources = c.Binding.LocalRegionSources(x).ToArray().Select(static s => s.Origin).ToArray();
        Assert.True(sources.Contains(borrow), $"{row}: {sources.Length} sources of x, {string.Join(", ", sources.Select(static s => s.Kind))}");

        BoundOrigin Region(string name) => Assert.Single(outer.Locals.ToArray(), l => l.Name == name).Type!.Origin!;
    }

    // SPEC 15.3.6: a body variable of a local whose row has no candidate is a local region of the local, never invented as static, so each
    // program is valid (DECISIONS R4-M112): an initializer's call qualifier slot outside the local's Type, a variable
    // bounded only by variables, and a contravariant slot with no principal lower bound, whose bounds hold through the region's one
    // source, the call's argument.
    [Theory]
    [InlineData("func f() -> isize\n    let n = Array<ref/i32>.init(capacity: 0).length\n    return n\npublic func main() => ()")]
    [InlineData("func inspect<T>(value: T) -> i32 => 0\npublic func main()\n    let a: Option<ref/i32> = .None\n    let b: Option<ref/i32> = a\n    let n = inspect(b@move)")]
    [InlineData(NoPrincipal)]
    public void AVariableWithNoCandidateIsALocalRegion(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var verified = c.Bind().IsComplete && c.Binding.CheckStartup(OutputKind.Application).IsComplete && c.Analyze() is { IsVerified: true, ErrorCount: 0 };
        Assert.True(verified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 15.3.6 ("Variables connected by a cycle of `outlives` relations are equal and solved as one"; PLAN G2654): the Origins that an initializer
    // omits bound each other at an invariant position, so each is the meet of their other bounds, here x's Borrow, whose Loan the local then holds;
    // the proof of a meet that named its own variable had no end. Each program has the records `code` names.
    [Theory]
    [InlineData(Node + "    see(a@ref)\n    y = 8\n", null)]
    [InlineData(Node + "    y = 8\n    see(a@ref)\n", "ComparisonLoanConflict_Kd")]
    [InlineData(CyclicObject + "public func main()\n    var x: i32 = 7\n    let a = A<ref/i32>.init(B<ref/i32>.init(x@ref)@obj)\n    see(a@ref)\n    x = 8\n", null)]
    [InlineData(CyclicObject + "public func main()\n    var x: i32 = 7\n    let a = A<ref/i32>.init(B<ref/i32>.init(x@ref)@obj)\n    x = 8\n    see(a@ref)\n", "ComparisonLoanConflict_Kd")]
    [InlineData(
        CyclicObject + "public func main()\n    let x: i32 = 7\n    var y: i32 = 7\n    let a = C<ref/i32>.init(A<ref/i32>.init(B<ref/i32>.init(x@ref)@obj)@obj, B<ref/i32>.init(y@ref)@obj)\n    y = 8\n    see(a@ref)\n",
        "ComparisonLoanConflict_Kd")]
    [InlineData(
        "struct A<T>\n    public let next: Option<obj/B<T>>\n    public init(next: Option<obj/B<T>>) => self.next = next@move\n" +
        "struct B<T>\n    public let prev: Option<obj/A<T>>\n    public let q: T\n    public init(prev: Option<obj/A<T>>, q: T)\n        self.prev = prev@move\n        self.q = q@move\n" +
        "public func main()\n    let x: i32 = 7\n    let a = A<ref/i32>.init(.Some(B<ref/i32>.init(.None, x@ref)@obj))\n",
        null)]
    [InlineData(
        "func see<T>(t: ref/T) => ()\nstruct N<T>\n    public let p: Option<obj/N<T>>\n    public let q: Option<T>\n    public init(p: Option<obj/N<T>>, q: Option<T>)\n" +
        "        self.p = p@move\n        self.q = q@move\npublic func main()\n    var y: i32 = 8\n    var a = N<ref/i32>.init(.Some(N<ref/i32>.init(.None, .None)@obj), .None)\n" +
        "    let w = N<ref/i32>.init(.Some(N<ref/i32>.init(.None, .Some(y@ref))@obj), .None)\n    a = w@move\n    y = 9\n    see(a@ref)\n",
        "ComparisonLoanConflict_Kd")]
    [InlineData(
        "func see<T>(t: ref/T) => ()\nstruct K<T> {origin c}\n    public let p: Option<obj/K<T>{c}>\n    public let q: T\n    public let cell: uniq{c}/T\n" +
        "    public init(p: Option<obj/K<T>{c}>, q: T, cell: uniq{c}/T)\n        self.p = p@move\n        self.q = q@move\n        self.cell = cell@move\n" +
        "func f {origin c} (h: uniq/ref{c}/i32, z: ref{c}/i32, w: ref/i32) -> ()\n    let k = K<ref/i32>.init(.None, w, h)\n    see(k@ref)\npublic func main() => ()\n",
        "UnprovenOriginRelation_Kd")]
    public void OmittedOriginsThatBoundEachOtherAreSolvedAsOne(string source, string? code)
        => Assert.Equal(code is null ? [] : [code], DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code));

    // SPEC 15.3.6, 15.4.4, 15.6.5 (BU's review of 2a0-3b, B1; PLAN G225; DECISIONS R4-M112, BU-28): a call-local borrow stored through a
    // `var` capture of a `let` local's region (an initializer qualifier's slot, a written slot bound only to itself, a store through a
    // call) is Refuted at the store, since the Closure body fixes its captures' Origins (G227); before G227 the region followed it past
    // the call to a Loan conflict.
    [Theory]
    [InlineData("let arr = Array<ref/i32>.init(capacity: 0)", "arr.append(local@ref)")]
    [InlineData("let arr: Array<ref/i32> = []", "arr.append(local@ref)")]
    [InlineData("let arr = Array<ref/i32>.init(capacity: 0)", "keep(arr@uniq, local@ref)")]
    public void AStoreIntoARegionWithNoCandidateIsFollowed(string local, string store)
    {
        var source = "func keep {origin s} (slot: uniq/Array<ref{s}/i32>, v: ref{s}/i32) => slot@follow.append(v)\n" +
            Capture.Replace("LOCAL", local, StringComparison.Ordinal).Replace("STORE", store, StringComparison.Ordinal);
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), error.Code);
        Assert.StartsWith("local@ref", source[error.Span!.Value.Start..], StringComparison.Ordinal);
    }

    // SPEC 15.3.6, 15.4.4, 15.6.5: the region records the Loans later stored into it, so a block-local borrow stored into a value that
    // names it is followed past the block (BU's review of 2a0-3b, B1 and N18; PLAN G225): an initializer qualifier's slot and a written slot
    // bound only to itself, stored by a method and through a call. Dev rejects these with UnprovenConstraint_Kd at the local.
    [Theory]
    [InlineData("let arr = Array<ref/i32>.init(capacity: 0)", "w.append(local@ref)")]
    [InlineData("let arr: Array<ref/i32> = []", "w.append(local@ref)")]
    [InlineData("let arr = Array<ref/i32>.init(capacity: 0)", "keep(w@uniq, local@ref)")]
    public void AStoreIntoAMovedRegionIsFollowedPastItsBlock(string local, string store)
    {
        var source = "func keep {origin s} (slot: uniq/Array<ref{s}/i32>, v: ref{s}/i32) => slot@follow.append(v)\n" +
            Moved.Replace("LOCAL", local, StringComparison.Ordinal).Replace("STORE", store, StringComparison.Ordinal);
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), error.Code);
        Assert.StartsWith("let local", source[error.Span!.Value.Start..], StringComparison.Ordinal);
    }

    // SPEC 15.6.5 (DECISIONS R4-M112, BU-28): PLAN G65's h2, a `let` local's region captured `[var o@move]` and assigned a call-local
    // borrow, is Refuted at the store whether or not a later call reads it (h2b), since the Closure body fixes its captures' Origins
    // (G227); it was accepted, then pinned as a recorded difference, before G227. It is the one record: the failed relation passes no Loan,
    // so `o` does not carry `local`'s (SPEC 15.6.5; rule R, PLAN G3008).
    [Theory]
    [InlineData("")]
    [InlineData(H2bRead)]
    public void ACallLocalBorrowStoredIntoACapturedRegionIsRefutedAtTheStore(string read)
    {
        var source = H2.Replace("READ", read, StringComparison.Ordinal);
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), error.Code);
        Assert.StartsWith("inner@move", source[error.Span!.Value.Start..], StringComparison.Ordinal);
    }

    // SPEC 15.3.6: the principal lower bound is chosen after every bound is seen, whatever the order of the relations, so both orders keep the one
    // record at the borrow that does not outlive it (BU's review of 2a0-3b, B2).
    [Theory]
    [InlineData("Option<Over{a: x, b: b}>, Option<Over{a: x, b: c}>")]
    [InlineData("Option<Over{a: x, b: c}>, Option<Over{a: x, b: b}>")]
    public void ARelationOrderKeepsThePrincipalCandidate(string bounds)
    {
        var source = Principal.Replace("BOUNDS", bounds, StringComparison.Ordinal);
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "local@ref"), (error.Code, source.Substring(error.Span!.Value.Start, error.Span.Value.Length)));
    }

    // SPEC 15.3.6, 15.6.5: the region's source must outlive each of its bounds; without the premise for the second initializer's
    // bound, its row is the relation record at the initializers (H11b D5, R7-O1 H), never MissingOriginBinding_Kd at the local.
    [Fact]
    public void ARegionsSourceMustOutliveEachBound()
    {
        var source = NoPrincipal.Replace("    c outlives b\n", string.Empty, StringComparison.Ordinal);
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "(C.init(g@move), C.init(h@move))"), (error.Code, source.Substring(error.Span!.Value.Start, error.Span.Value.Length)));
    }

    // Pinned: outside a local an omitted Origin keeps its record, a Field's (SPEC 15.3.6) and an expression statement's call qualifier's
    // (PLAN G10).
    [Theory]
    [InlineData("struct S\n    public let r: ref/i32\npublic func main() => ()", nameof(DiagnosticCode.MissingOriginBinding_Kd), "ref/i32")]
    [InlineData("public func main()\n    let n = 0\n    Array<ref/i32>.init(capacity: 0).length", nameof(DiagnosticCode.MissingOriginBinding_Kd), "ref/i32")]
    public void AnOriginOutsideTheRegionRulesKeepsItsRecord(string source, string code, string at)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(code, error.Code);
        Assert.StartsWith(at, source[error.Span!.Value.Start..], StringComparison.Ordinal);
    }

    // The S3 demo, a local Function input bounded through a relation of the local's Type by another inferred slot (R4-M112's pinned limit until G492-a (iii)):
    // the Function value's comparison needs `k outlives s`, a region at the longer end, which is the body's row (SPEC 15.6.1 under
    // the owner's O-261 Q2 (a)); R_k has no source and `x.source -> w -> x.source` holds, so the program is valid (SPEC 15.6.5).
    [Fact]
    public void TheS3DemosComparisonIsItsBodysRow() => Assert.Empty(DiagnosticCorpus.Check(S3Demo).Diagnostics);

    // C4: I under the owner's O-771 (I) (O-757 C1; SPEC 15.6.1, 15.3.2, 15.3.7): the S3 demo without its premise, `let` and `var`.
    // View's published formation makes the Function input's well-formedness `OwnedOrigins(T) outlives s`, a relation with both ends
    // fixed, so the comparison judges it from premises alone, never through the body's `k outlives s` chain, and no premise gives
    // it: one record at the comparison. The body's own rows are as before: k's candidate is s, w stays that variable, and the
    // comparison row and the return's `k outlives x.source` are chains with an inferred end, no record (O-544 (b), O-646 R2; R7-O2
    // A4-L). It was V before O-757 (A).
    [Theory]
    [InlineData("let")]
    [InlineData("var")]
    public void TheS3DemoWithoutItsPremiseIsInvalid(string keyword)
    {
        var source = S3Demo.Replace("    x.source outlives s\n", string.Empty, StringComparison.Ordinal).Replace("let pair", keyword + " pair", StringComparison.Ordinal);
        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnprovenOriginContract_Kd), record.Code);
        Assert.Equal("the 1st parameter's well-formedness requires the omitted Origin of T outlives s, which is not proven", record.Label);
    }

    // SPEC 15.3.6, 15.4.4 (R7-O2 A4-L): an annotated `let` local's omitted slots are regions whose values its declaration fixes, each
    // the candidate of its own row over the declaration's bounds, a sibling region read as its candidate in turn, and one that reads
    // back staying that variable, neither a proven lower bound nor one a contravariant candidate must be proven to outlive
    // (FixDeclaredRegions; the owner's O-544 (b); D-1641). Each row's records by code, labelled from SPEC before any run.
    [Theory]
    // s3_swap: V, as the S3 demo with its components swapped; the slot order changes nothing (15.3.6).
    [InlineData(S3Signature + "    var kSlot: Option<Ink{origin k}> = .None\n    let pair: ((View<T>{k}) -> (), View<T>{origin w}, Option<Over{a: k, b: w}>) = (sink@move, x@move, .None)\n    return pair.1@move\n" + LocalOriginClauseTest.InkType, "clean")]
    // s3_sib: V, 15.3.6: w's upper bounds are x.source (the fit) and the Function input's k (the Type's relation), which stays that region; k
    // is bounded by m, whose candidate is y.source; x.source and y.source outlive s by both premises. s3_sib_bad: I, the result
    // `{x.source}` needs the chain y.source, m, k, w to reach x.source, which nothing proves (15.6.5 Unknown): one record at the
    // return.
    [InlineData(S3Sib + "s}" + S3SibBody, "clean")]
    [InlineData(S3Sib + "x.source}" + S3SibBody, "1*UnprovenOriginRelation_Kd")]
    // sib_rev: V, 15.3.6 with D-993: xS's upper bounds are p (the fit) and its sibling xT (the Type's relation), read as xT's
    // candidate q, so xS is p and q, which outlives p. sib_rev_bad: I, h.a's Origin is at most p, and nothing proves p outlives q
    // (15.6.5 Unknown).
    [InlineData(SibRev + "p}/i32" + SibRevBody, "clean")]
    [InlineData(SibRev + "q}/i32" + SibRevBody, "1*UnprovenOriginRelation_Kd")]
    // C5's s3_ref: V, 15.3.6 with D-1641 under O-544 (b) and O-646 R2: as C4, k's candidate is s, unread in demo's body, and w is l@ref's
    // Borrow and k; no edge enters k, an inferred region (15.6.5), so no chain passes it to a fixed end: no record (o544 ruling 2).
    [InlineData(S3ViewInit + "func demo {origin s} (anchor: ref{s}/i32, sink: (View<i32>{s}) -> ()) -> i32\n    let l = 5\n    let pair: (View<i32>{origin w}, (View<i32>{k}) -> (), Option<Over{a: origin k, b: w}>) = (View<i32>.init(l@ref), sink@move, .None)\n    return pair.0.data@follow\n", "clean")]
    // C5's cl_cut: I, 15.3.6 with 15.6.5 Refuted: the sibling relation replaced by one on another local's `var` region, k is at least s by
    // its fit and at most v's region, which holds l@ref.
    [InlineData(S3ViewInit + "func demo {origin s} (anchor: ref{s}/i32, sink: (View<i32>{s}) -> ()) -> i32\n    let l = 5\n    var v = View<i32>.init(l@ref)\n    var kSlot: Option<Ink{origin k}> = .None\n    let pair: (View<i32>{origin w}, (View<i32>{k}) -> (), Option<Over{a: v.source, b: k}>) = (View<i32>.init(anchor), sink@move, .None)\n    return pair.0.data@follow + v.data@follow\n" + LocalOriginClauseTest.InkType, "1*UnsatisfiedOriginRelation_Kd")]
    // F's B1: V, 15.3.6: a `var` region is an atom of a `let` region's bound, so s's invariant slot is r's region itself, never a value
    // naming s's own region.
    [InlineData("func f(x: i32) -> i32\n    var r = x@ref\n    let s: uniq/(ref/i32) = r@uniq\n    return s@follow@follow\n", "clean")]
    // rb_let: V, 15.4.4 with 15.3.6: h's slot candidate is r's `var` region of the Closure body, an atom (F's B1) whose source is the
    // captured a, and the premise proves a outlives b at k's fit; the classified Closure's body, bound again, reads the published value
    // (the Middle's answer 1). I: without the premise, 15.6.5 Unknown: one record, at `h.item`.
    [InlineData(RbLet + "    a outlives b\n" + RbLetBody, "clean")]
    [InlineData(RbLet + RbLetBody, "1*UnprovenOriginRelation_Kd")]
    // inv_low: V, 15.3.6: the slots are at no position, and their relations are own relations of the local, which give no candidate: w, k
    // and l are local regions, and `p over l over q` asks p outlives q, the premise. I: without it, 15.6.5 Unknown: one record.
    [InlineData(InvLow + "    p outlives q\n" + InvLowBody, "clean")]
    [InlineData(InvLow + InvLowBody, "1*UnprovenOriginRelation_Kd")]
    // sib_call: V, 15.3.6: each slot has the candidate that mk's result gives it: w, k and l are all p, though mk declares only `k over w over l`
    // and `p over l`. `l over q.s` asks p outlives q.s, the premise. I: without it, 15.6.5 Unknown: one record, at the call.
    [InlineData(SibCall + "    p outlives q.s\n" + SibCallBody, "clean")]
    [InlineData(SibCall + SibCallBody, "1*UnprovenOriginRelation_Kd")]
    public void ALetDeclarationsSiblingRegionsAreEachTheirOwnVariable(string source, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source + "public func main() => ()\n", "Application"));

    // SPEC 15.4.2, 15.6.5 (PLAN G758): a `var` local's pair slot, the original's `o` or an annotation, is a region of the local as a
    // concrete layer's Origin is, in every pair set; a written original keeps `o` (qb7) and a `let` local is not opened (qb8). Each row's
    // records by code, its concrete twin beside it. Dev gave UnprovenOriginRelation_Kd on the clean qb1, k01, k02, k03v and e2v rows, and
    // at k03's valid reassignment, whose true record is the parent's Loan conflict (SPEC 3.5.1).
    [Theory]
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> ()\n    s is uniq\n    var local = value\n    local = other\n    _ = local\n", "clean")] // qb1-PU
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> ()\n    s is ref or uniq\n    var local = value\n    local = other\n    _ = local\n", "clean")] // qb1-PRU
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> ()\n    s is owner or uniq\n    T is Copy\n    var local = value\n    local = other\n    _ = local\n", "clean")] // qb1-POU
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> ()\n    s is ref\n    var local = value\n    local = other\n    _ = local\n", "clean")] // qb1-PR
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> ()\n    s is owner or ref\n    T is Copy\n    var local = value\n    local = other\n    _ = local\n", "clean")] // qb1-POR
    [InlineData("func f<T>(value: uniq/T, other: uniq/T) -> ()\n    var local = value\n    local = other\n    _ = local\n", "clean")] // qb1-cu
    [InlineData("func f<s/T> {origin a} (value: s{a}/T, h: uniq/s{a}/T) -> ()\n    s is uniq\n    var local = value\n    local = h@follow\n    _ = local\n", "clean")] // qb3-PU
    [InlineData("func f<s/T> {origin a} (value: s{a}/T, g: uniq/uniq/s{a}/T) -> ()\n    s is ref or uniq\n    var local = value\n    local = g@follow@follow\n    _ = local\n", "clean")] // qb4-PRU
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> ()\n    s is ref or uniq\n    var local: s/T = value\n    local = other\n    _ = local\n", "1*UnprovenOriginRelation_Kd")] // qb7-ann-PRU
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> ()\n    s is ref or uniq\n    let local = value\n    _ = local\n    _ = other\n", "clean")] // qb8-let-PRU
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> s{a}/T\n    s is uniq\n    var local = other\n    local = value\n    return local\n", "1*UnprovenOriginRelation_Kd")] // esc-PU
    [InlineData("func f<T>(value: uniq/T, other: uniq/T) -> uniq{other}/T\n    var local = other\n    local = value\n    return local\n", "1*UnprovenOriginRelation_Kd")] // esc-cu
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T, q: uniq/s{a}/T) -> ()\n    s is uniq\n    var local = other\n    local = value\n    q@follow = local\n", "1*UnprovenOriginRelation_Kd")] // esc2-PU
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> s{a}/T\n    s is ref or uniq\n    var local = value\n    local = other\n    return local\n", "1*UnprovenOriginRelation_Kd")] // esc3-PRU
    [InlineData("func f<s/T>(value: s/T, x: T) -> ()\n    s is uniq\n    T is Copy\n    var local = value\n    let c = local\n    local@follow = x\n    _ = c\n", "1*ComparisonLoanConflict_Kd")] // wb2-PU
    [InlineData("func f<s/T>(value: s/T, other: s/T, x: T) -> ()\n    s is uniq\n    T is Copy\n    var local = value\n    local = other\n    other@follow = x\n    _ = local\n", "1*ComparisonLoanConflict_Kd")] // wb3-PU
    [InlineData("func f<s/T>(value: s/T, other: s/T, x: T) -> ()\n    s is uniq\n    T is Copy\n    var local = value\n    local = other\n    _ = local\n    other@follow = x\n", "clean")] // wb3-ok-PU
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> i32\n    s is owner or ref\n    T is Copy\n    var local = value\n    local = other\n    let k = local\n    return 0\n", "clean")] // k01-por-reassign-copy
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> i32\n    s is ref\n    var local = value\n    var go = true\n    while go\n        local = other\n        go = false\n    _ = local\n    return 0\n", "clean")] // k02-pr-loop-reassign
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> i32\n    s is uniq\n    var local = value\n    local = other\n    let k = other\n    _ = local\n    _ = k\n    return 0\n", "1*ComparisonLoanConflict_Kd")] // k03-pu-parent-use-live
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> i32\n    s is uniq\n    var local = value\n    local = other\n    _ = local\n    let k = other\n    _ = k\n    return 0\n", "clean")] // k03v-pu-parent-use-after
    [InlineData("func f<s/T>(value: s/T) -> s/T\n    s is ref or uniq\n    var local = value\n    return local\n", "clean")] // k10-pru-var-return
    [InlineData("func f(value: uniq/i32) -> uniq{value}/i32\n    var local = value\n    return local\n", "clean")] // k10c-concrete-var-return
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> s/T\n    s is ref or uniq\n    var local = value\n    local = other\n    return local\n", "1*UnprovenOriginRelation_Kd")] // k11-pru-reassign-return
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> s/T\n    s is ref\n    var local = value\n    var g = func [local@uniq] (y: s{a}/T) => local@follow = y\n    g(other)\n    return local\n", "1*UnprovenOriginRelation_Kd")] // e1-closure-store-escape
    [InlineData("func f(value: ref/i32, other: ref/i32) -> ref{value}/i32\n    var local = value\n    var g = func [local@uniq] (y: ref{other}/i32) => local@follow = y\n    g(other)\n    return local\n", "1*UnprovenOriginRelation_Kd")] // e1c-concrete
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> s/T\n    s is ref\n    var local = value\n    let r = local@uniq\n    r@follow = other\n    return local\n", "1*UnprovenOriginRelation_Kd")] // e2-alias-write-escape
    [InlineData("func f(value: ref/i32, other: ref/i32) -> ref{value}/i32\n    var local = value\n    let r = local@uniq\n    r@follow = other\n    return local\n", "1*UnprovenOriginRelation_Kd")] // e2c-concrete
    [InlineData("func f<s/T> {origin a} (value: s/T, other: s{a}/T) -> i32\n    s is ref\n    var local = value\n    let r = local@uniq\n    r@follow = other\n    _ = local\n    return 0\n", "clean")] // e2v-alias-write-local
    public void AVarPairLocalsSlotIsALocalRegion(string source, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source + "public func main() => ()\n", "Application"));

    // A region at the shorter end (R7-O2 A1, lifting PLAN G572's recorded limit, DECISIONS BU-127; the owner's O-174 (a), PLAN G758): with
    // the slot a region, a Closure writing `o` into its `[var last]` capture of a `var` pair local (r18) and BU-127's i1 read the carried
    // region at its value, as their concrete twins do (SPEC 15.6.5's Closure sentence). Each was rejected with UnprovenOriginRelation_Kd.
    [Theory]
    [InlineData("func f<s/T>(x: s/T) -> ()\n    s is ref\n    var last = x\n    var c = func [var last] (value: s/T) -> ()\n        last = value\n    c(x)\n", "clean")] // m-t1-r18-PR
    [InlineData("func f<s/T>(x: s/T) -> ()\n    s is owner or ref\n    T is Copy\n    var last = x\n    var c = func [var last] (value: s/T) -> ()\n        last = value\n    c(x)\n", "clean")] // m-t1-r18-POR
    [InlineData("func f<s/T>(x: s/T) -> ()\n    s is ref\n    var r = x\n    var outer = func [var r] ()\n        let u = r@uniq\n        let h: uniq/(s/T) = u\n        _ = h@follow\n    outer()\n", "clean")] // m-t12-i1-PR
    [InlineData("func f(x: ref/i32) -> ()\n    var last = x\n    var c = func [var last] (value: ref{x}/i32) -> ()\n        last = value\n    c(x)\n", "clean")] // m-t1-r18-cr
    [InlineData("func see(p: ref/i32) => ()\nfunc f(p: ref/i32)\n    var r = p\n    var outer = func [var r] ()\n        let u = r@uniq\n        let h: uniq/ref{p}/i32 = u\n        see(h@follow)\n    outer()\n", "clean")] // m-t12-i1-cr
    public void AVarPairLocalsRegionAtTheShorterEndReadsAsItsValue(string source, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source + "public func main() => ()\n", "Application"));

    [Fact]
    [Trait("Purpose", "Allocation")]
    public void WarmConstraintsLoansAndEmissionReuseStorage()
    {
        const string Source = "var a = 1\nlet b = 2\nvar view = a@ref\nlet saved = view\nview = b@ref\nrequire saved@follow == 1 else => $abort(\"saved\")\na = 3\nrequire view@follow == 2 else => $abort(\"current\")";
        var c = MinimalEmissionTest.Analyze(Source);
        var expected = CompilationTestHelper.WriteIr(c);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
        Assert.Equal(expected, CompilationTestHelper.WriteIr(c));
    }

    // C6: a warm re-bind that closes a reading cycle of two regions, h's slot x and m's `var` region v, as one set (FixWaiting's set and its
    // candidates; R7-O2 A4-L, review C6), allocates nothing.
    [Fact]
    [Trait("Purpose", "Allocation")]
    public void AWarmRebindOfAReadingCycleDoesNotAllocate()
    {
        var c = MinimalEmissionTest.Analyze(Callback + "func f<s/T>(z: ref/i32) -> i32\n    s is owner or ref\n    var m: Option<ref{origin v}/i32> = .None\n" +
            "    let g: Option<s{v}/ref{z}/i32> = .None\n    let c0: Option<C{v}> = .None\n    let h: Option<C{origin x}> = c0@move\n    return 0\npublic func main() => ()\n");
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // SPEC 15.3.6 ("a bound that is another variable stays that variable, whose own candidate is read in turn"), 15.4.4: mk's p has h below it, so z is k. Where s is an owner, x0 has e, a copy of the `var`
    // b0 whose region has no bound, and hc: e gives nothing, and x0 is c, which best keeps. Labels, blind: .92 (1225-m-xw) / .78 (-rc).
    [Theory]
    [InlineData("name-v", "struct Hook {origin input}\n    let call: (ref{input}/i32) -> i32\nfunc mk {origin p} (b: Hook) -> ref{p}/i32\n    p outlives b.input\n    return $abort(\"no\")\nfunc f(g: Hook, o: ref/i32) -> ref{o}/i32\n    g.input outlives o\n    let z = mk(g@move)\n    return z\n", "", "")]
    [InlineData("name-i", CallOriginRelationTest.PickNewest + "    var b0: Option<ref/i32> = .None\n    let e = b0\n    let t = pick(wa@move, e, hc@move)\n" + CallOriginRelationTest.ReadNewest, "", "UnprovenOriginRelation_Kd: let u: Option<ref{r}/i32> = .Some(best)")]
    public void ACallReadsALocalsRegionByItsName(string form, string program, string given, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", given, StringComparison.Ordinal) + MainDeclaration, records);
}
