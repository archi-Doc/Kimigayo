// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 7.7.2, 7.7.3, 8.10, 23.1.2: a capture list and a closure argument explain their own failures at the written entry or with the
// receivers involved, and the checks that rest on a rejected capture report nothing more.
public class CaptureDiagnosticTest
{
    private const string Inspect = "func inspect(text: ref/string) -> i32 => 3\n";

    private const string Holder = "struct Holder {a}\n    public let item: ref/i32 during a\n\n    public init(item: ref/i32 during a) => self.item = item\n\n    public func twice(value: ref/i32 during a) -> i32 => value@follow * 2\n";

    private const string Apply = "func apply<F>(f: uniq/F) -> string\n    F is Callable<uniq, () -> string>\n    return f()\n";

    private const string Run = "func run<F>(f: ref/F) -> i32\n    F is Callable<() -> i32>\n    return f()\n";

    private const string Count = "let start = 0\nvar count = func [var start] () -> i32\n    start += 1\n    return start\n";

    private const string Refuted = "run requires F is Callable<() -> i32>; this condition is refuted for closure () -> string";

    // An Exclusive Closure of result Never, which leaves the slot T of the Callable Constraint's signature unbound (SPEC 10.8).
    private const string Halt = "func stop() -> Never => $abort(\"s\")\nvar t = 0\nlet c = func [var t] (n: i32) -> Never\n    t = t + n\n    stop()\n";

    private const string HaltRefuted = "run requires F is Callable<(i32) -> T>; this condition is refuted for closure (i32) -> Never";

    private const string Text = "let start = 0\nvar text = func [var start] () -> string\n    start += 1\n    return \"a\"\n";

    private const string Main = "\npublic func main() => ()";

    private const string StructOfT = "struct S<T>\n    var v: i32\n";

    // A Non-Copy struct without Fields, a Non-Copy struct with a Copy Field and a fixed common Function parameter.
    private const string Boxes = "struct Bx<T>\n    T is i32\nstruct By\n    public var x: i32 = 1\nfunc ap(f: () -> ()) -> () => ()\n";

    // A method whose own premise validates the projection it captures; the capture is Unsupported for its own reason.
    private const string ValidatedCapture = "    public func good(self: ref/Self, t: T.(Iter<i32>).Tag) -> ()\n        T is Iter<i32>\n        let c = func [t@move] () -> () => ()\n        return";

    // A function whose parameter x, a pair layer whose owner case Reborrows its target beside an invariant case, a capture entry holds only as a
    // located limit (SPEC 23.1.1; Captures' interim row, PLAN G1355).
    private const string LimitedLayer = "func f<s/T>(m: s/T, x: s/(uniq/i32 during b) during a, w: ref/i32 during a, z: ref/i32 during b) -> i32\n    s is owner or uniq\n";

    // SPEC 7.7.2: a capture name that a later entry, or a parameter, repeats is one DuplicateBinding_Kd at the later name, with the
    // entry it repeats related; it was located at the whole closure. A later call of the closure rests on it.
    [Theory]
    [InlineData("let x: i32 = 1\nlet f = func [x] (x: i32) => x\nrequire f(2) == 2 else => $abort(\"f\")", "func [x] (", "The capture entry x and the parameter x would both declare x in the anonymous function's body; a parameter cannot repeat a capture name (SPEC 7.7.2)")]
    [InlineData("let x: i32 = 1\nlet g = func [x, x] () => x\nrequire g() == 1 else => $abort(\"g\")", "func [x, ", "The capture list names x twice; each entry declares its own environment binding, so a name is captured once (SPEC 7.7.2)")]
    public void ARepeatedCaptureNameIsLocatedAtTheLaterName(string source, string later, string note)
    {
        var output = DiagnosticCorpus.Check(source);
        var error = Assert.Single(output.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.DuplicateBinding_Kd), error.Code);
        Assert.Equal(new SourceSpan(source.IndexOf(later, StringComparison.Ordinal) + later.Length, 1), error.Span);
        Assert.Equal("'x' is declared again", error.Label);
        Assert.Equal(note, error.Note);
        var related = Assert.Single(error.Related!);
        Assert.Equal(("declaration", "capture entry", source.IndexOf("func [", StringComparison.Ordinal) + 6), (related.Role, related.Label, related.Span!.Value.Start));
    }

    // PLAN G765: a list's repeats are records whose facts the report keeps in reused storage, so a warm rebind of a list that repeats
    // an entry or a parameter allocates nothing (SPEC 7.7.2).
    [Theory]
    [Trait("Purpose", "Allocation")]
    [InlineData("public func main() -> ()\n    let x: i32 = 1\n    let g = func [x, x] () => x\n    require g() == 1 else => $abort(\"g\")\n")]
    [InlineData("public func main() -> ()\n    let x: i32 = 1\n    let f = func [x] (x: i32) => x\n    require f(2) == 2 else => $abort(\"f\")\n")]
    public void AWarmRepeatedCaptureReusesItsFacts(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var rejected = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => rejected &= !c.Bind().IsComplete));
        Assert.True(rejected);
        Assert.Equal([nameof(DiagnosticCode.DuplicateBinding_Kd)], c.Binding.Issues.Select(static x => x.Code.ToString()));
    }

    // The repeated capture reaches the command rendering and both language-server placements at the later entry.
    [Fact]
    public void ARepeatedCaptureNameIsPublished()
    {
        const string Source = "let x: i32 = 1\nlet g = func [x, x] () => x\nrequire g() == 1 else => $abort(\"g\")";
        var path = Path.GetFullPath("capture-repeat.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("The capture list names x twice", console.Text, StringComparison.Ordinal);
        Assert.Contains("capture entry", console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal((error.Code, error.Display!.Range), (sent.Code, sent.Range));
        }
    }

    // Each repeated name of one list is its own record, in source order.
    [Fact]
    public void EveryRepeatedCaptureNameIsReported()
    {
        const string Source = "let x: i32 = 1\nlet h = func [x, x] (x: i32) => x";
        var output = DiagnosticCorpus.Check(Source);
        var entry = Source.IndexOf("[x, x]", StringComparison.Ordinal);
        Assert.Equal(
            [(nameof(DiagnosticCode.DuplicateBinding_Kd), entry + 4), (nameof(DiagnosticCode.DuplicateBinding_Kd), Source.IndexOf("(x:", StringComparison.Ordinal) + 1)],
            output.Diagnostics.Select(x => (x.Code, x.Span!.Value.Start)).ToArray());
        Assert.All(output.Diagnostics, x => Assert.Equal(entry + 1, Assert.Single(x.Related!).Span!.Value.Start));
    }

    // SPEC 7.7.2, 23.1.2: the other entries of a list that repeats a name are still bound, so an entry that fails on its own is
    // reported beside the repeat exactly as in a list without one (the repeat returned before them and hid it): an unresolved name, a
    // bare Non-Copy entry and an exclusive slot borrow of a let binding, each at its entry (DECISIONS R7-M150). A list whose other
    // entries are valid reports only the repeat, and a list without a repeat reports nothing.
    [Theory]
    [InlineData("let x: i32 = 1\nlet h = func [x, w, x] () => x\nrequire h() == 1 else => $abort(\"h\")", nameof(DiagnosticCode.InvalidCaptureBinding_Kd), "w", "[x, w, ")]
    [InlineData("let h = func [zz, zz] () => 1\nrequire h() == 1 else => $abort(\"h\")", nameof(DiagnosticCode.InvalidCaptureBinding_Kd), "[zz", "[zz, ")]
    [InlineData("let x: i32 = 1\nlet text = \"abc\"\nlet h = func [text, x, text] () => x\nrequire h() == 1 else => $abort(\"h\")", nameof(DiagnosticCode.TransferRequired_Kd), "[text", "[text, x, ")]
    [InlineData("let x: i32 = 1\nlet h = func [x@uniq, x] () => 1\nrequire h() == 1 else => $abort(\"h\")", nameof(DiagnosticCode.InvalidAssignment_Kd), "[x@uniq", "[x@uniq, ")]
    public void ARepeatKeepsTheOtherEntriesChecked(string source, string code, string entry, string beforeRepeat)
    {
        var output = DiagnosticCorpus.Check(source);
        var located = entry[0] == '[' ? (Start: source.IndexOf(entry, StringComparison.Ordinal) + 1, Text: entry[1..]) : (Start: source.IndexOf(entry, StringComparison.Ordinal), Text: entry);
        var repeat = source.IndexOf(beforeRepeat, StringComparison.Ordinal) + beforeRepeat.Length;
        var name = source[repeat..source.IndexOf(']', repeat)];
        Assert.Equal(
            [(code, located.Start, located.Text), (nameof(DiagnosticCode.DuplicateBinding_Kd), repeat, name)],
            output.Diagnostics.Select(x => (x.Code, x.Span!.Value.Start, source.Substring(x.Span!.Value.Start, x.Span!.Value.Length))).ToArray());
        Assert.Equal($"'{name}' is declared again", output.Diagnostics[1].Label);
        var alone = Assert.Single(DiagnosticCorpus.Check(source.Remove(repeat - 2, name.Length + 2)).Diagnostics);
        Assert.Equal((code, located.Start, output.Diagnostics[0].Note), (alone.Code, alone.Span!.Value.Start, alone.Note));
        Assert.Empty(DiagnosticCorpus.Check("let x: i32 = 1\nlet y: i32 = 2\nlet h = func [x, y] () => x + y\nrequire h() == 3 else => $abort(\"h\")").Diagnostics);
    }

    // SPEC 7.7.2, 23.1.1, 23.1.2 (PLAN G1129): a repeated name, or a parameter that repeats an entry, is its own record beside another
    // entry's located limit, in either order of the entries (the limit took the Closure's one slot first and hid the repeat). The limit
    // is x's interim row (LimitedLayer, F ruling 32; the original `s/T` is captured and reaches none); a body reads k in its own
    // statement and adds only the filed row's `x + 0`, so no failure the rows do not test (F ruling 33).
    [Theory]
    [InlineData("    let k: i32 = 1\n    var g = func [x, k, k] () -> i32 => x + 0\n    return g()\n", "[x, k, ", "func [x, ")]
    [InlineData("    let k: i32 = 1\n    var g = func [x, k] (k: i32) -> i32\n        _ = k\n        return x + 0\n    return g(1)\n", "] (", "func [x, ")]
    [InlineData("    let k: i32 = 1\n    var g = func [k, x, k] () -> i32\n        _ = k\n        return x + 0\n    return g()\n", "[k, x, ", "func [")]
    public void ARepeatStandsBesideAnEntrysLimit(string body, string beforeRepeat, string beforeEntry)
    {
        var source = LimitedLayer + body + "public func main() -> ()\n    Console.writeLine(\"p\")\n";
        var output = DiagnosticCorpus.Check(source);
        Assert.Equal(
            [(nameof(DiagnosticCode.Unsupported_Kd), "x"), (nameof(DiagnosticCode.DuplicateBinding_Kd), "k")],
            output.Diagnostics.Select(x => (x.Code, source.Substring(x.Span!.Value.Start, x.Span!.Value.Length))).ToArray());
        var repeat = output.Diagnostics[1];
        Assert.Equal(source.IndexOf(beforeRepeat, StringComparison.Ordinal) + beforeRepeat.Length, repeat.Span!.Value.Start);
        Assert.Equal("'k' is declared again", repeat.Label);
        var related = Assert.Single(repeat.Related!);
        Assert.Equal(("declaration", "capture entry", source.IndexOf(beforeEntry, StringComparison.Ordinal) + beforeEntry.Length), (related.Role, related.Label, related.Span!.Value.Start));
    }

    // SPEC 7.7.2, 14.9.2, 23.1.2 (R7-E5 b2-else): a repeated name and a conflict of the literal's own returns are two failures of one
    // literal, one read from the list and one from the returns' Types, as where the conflict is an inner join's.
    [Fact]
    public void ARepeatStandsBesideAConflictOfTheReturns()
    {
        const string Source = "let c = true\nlet a: i32 = 1\nlet g = func [c, a, a] ()\n    if c => return a\n    return c";
        Assert.Equal(
            [(nameof(DiagnosticCode.TypeMismatch_Kd), Source.IndexOf("func [", StringComparison.Ordinal)), (nameof(DiagnosticCode.DuplicateBinding_Kd), Source.IndexOf("a] (", StringComparison.Ordinal))],
            DiagnosticCorpus.Check(Source).Diagnostics.Select(static x => (x.Code, x.Span!.Value.Start)).ToArray());
    }

    // The entry's record and the repeat reach the command rendering and both language-server placements as two records.
    [Fact]
    public void ARepeatAndAnotherEntryArePublished()
    {
        const string Source = "let x: i32 = 1\nlet h = func [x, w, x] () => x\nrequire h() == 1 else => $abort(\"h\")";
        var path = Path.GetFullPath("capture-repeat-entry.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        Assert.Equal([nameof(DiagnosticCode.InvalidCaptureBinding_Kd), nameof(DiagnosticCode.DuplicateBinding_Kd)], result.Diagnostics.Select(static x => x.Code).ToArray());
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("InvalidCaptureBinding_Kd", console.Text, StringComparison.Ordinal);
        Assert.Contains("The capture list names x twice", console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity].ToArray();
            Assert.Equal(result.Diagnostics.Length, sent.Length);
            for (var i = 0; i < sent.Length; i++)
            {
                Assert.Equal((result.Diagnostics[i].Code, result.Diagnostics[i].Display!.Range), (sent[i].Code, sent[i].Range));
            }
        }
    }

    // A closure whose body failed is bound again where it is called; its own capture entries are not repeats of themselves (it was a
    // DuplicateBinding_Kd at the closure beside the body's located limit).
    [Fact]
    public void AClosureBoundAgainKeepsItsCaptures()
    {
        const string Source = Holder + "func run(n: ref/i32) -> i32\n    let f = func [n] () => Holder.twice(n)\n    return f()\nlet n = 3\nrequire run(n@ref) == 6 else => $abort(\"run\")";
        var output = DiagnosticCorpus.Check(Source);
        var error = Assert.Single(output.Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.Unsupported_Kd), "Holder"), (error.Code, Source.Substring(error.Span!.Value.Start, error.Span!.Value.Length)));
    }

    // SPEC 7.7.2, 23.1.2: an omitted capture list captures only by Copy, so the rejected capture of a Non-Copy binding is read as
    // that Copy and moves nothing; a later use of the binding reports only its own problems (it was a MovedPlace_Kd cascade), while an
    // independent Move still is. H5 restored the independent MovedPlace_Kd (PD29): the MIR's record is published on a program whose
    // Binding is incomplete (R6-check H1; DECISIONS R5-M184; H3b T51, class 4).
    [Theory]
    [InlineData("", new[] { nameof(DiagnosticCode.TransferRequired_Kd) })]
    [InlineData("    let moved = text@move\n    Console.writeLine(moved)\n", new[] { nameof(DiagnosticCode.TransferRequired_Kd), nameof(DiagnosticCode.MovedPlace_Kd) })]
    public void ARejectedOmittedCaptureMovesNothing(string between, string[] codes)
    {
        var source = Inspect + "public func main() -> ()\n    let text = \"abc\"\n    let outer = func () -> i32\n        let inner = func [text@move] () => inspect(text@ref)\n        return inner()\n    Console.writeLine(\"\\(outer@move())\")\n" + between + "    Console.writeLine(text)\n";
        var output = DiagnosticCorpus.Check(source);
        Assert.Equal(codes, output.Diagnostics.Select(static x => x.Code));
        Assert.Equal("The omitted capture list captures text only by Copy; it never infers a Move, a borrow or a Reborrow", output.Diagnostics[0].Note);
        if (codes.Length == 2)
        {
            Assert.Equal(source.LastIndexOf("(text)", StringComparison.Ordinal) + 1, output.Diagnostics[1].Span!.Value.Start);
        }
    }

    // SPEC 7.7.2, 7.7.4, 23.1.2 (PLAN G2103): a literal whose omitted list cannot Copy a capture fails its creation and has no Type, as a
    // failed written entry's does (R7-M150). A reader of it, whether a fit at a fixed Function Type or a binding that holds it, rests (it
    // was a TypeMismatch_Kd at the literal, or a NoApplicableOverload_Kd at the call through `h`). A valid literal's own erasure failure
    // stays its record.
    [Theory]
    [InlineData("argument", "func s1(value: Bx<i32>) -> ()\n    ap(func ()\n        let q = value\n        return ()\n    )\n", "TransferRequired_Kd: ap(func () | TransferRequired_Kd: let q = value")]
    [InlineData("let", "func s1(value: Bx<i32>) -> ()\n    let f: () -> () = func ()\n        let q = value\n        return ()\n", "TransferRequired_Kd: let f: () -> () = func () | TransferRequired_Kd: let q = value")]
    [InlineData("binding", "func s1(value: Bx<i32>) -> ()\n    let h = func ()\n        let q = value\n        return ()\n    ap(h@move)\n", "TransferRequired_Kd: let h = func () | TransferRequired_Kd: let q = value")]
    [InlineData("return", "func s1(value: Bx<i32>) -> () -> ()\n    return func ()\n        let q = value\n        return ()\n", "TransferRequired_Kd: return func () | TransferRequired_Kd: let q = value")]
    [InlineData("written", "func s1(value: Bx<i32>) -> ()\n    ap(func [value@move] ()\n        let q = value@move\n        return ()\n    )\n", "TypeMismatch_Kd: ap(func [value@move] ()")]
    [InlineData("shared", "func s1(value: By) -> ()\n    ap(func ()\n        let q = value.x\n        return ()\n    )\n", "TransferRequired_Kd: ap(func ()")]
    public void AFailedOmittedCaptureLeavesTheLiteralWithNoType(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Boxes + program + "()", records);

    // SPEC 7.7.2, 23.1.2 (PLAN G260): an omitted list captures no binding whose Type failed, and the use rests on the binding's
    // declaration, as a written entry does: a local's failed initializer, a loop's failed iterable, a parameter's failed Type, also
    // through an enclosing omitted list. A use that an explicit list does not hold stays its own error. Each twin writes `valid`. A
    // written entry of a parameter whose Type failed rests on that Type (PLAN G293; it rested on the function, an unresolved link
    // published as PrerequisiteUnavailable_Kd at the binding).
    [Theory]
    [InlineData("func g() -> i32\n    let z = MISSING\n    let w = func () -> i32 => z\n    return w()", "missing", "1", "", "")]
    [InlineData("func g() -> i32\n    for i in MISSING\n        let w = func () => i\n        _ = w()\n    return 0", "missing", "0..3", "", "")]
    [InlineData("func g(p: MISSING) -> i32\n    let w = func () -> i32 => p\n    return w()", "Missing", "i32", "", "")]
    [InlineData("func g() -> i32\n    let z = MISSING\n    let w = func () -> i32\n        let u = func () -> i32 => z\n        return u()\n    return w()", "missing", "1", "", "")]
    [InlineData("func g() -> i32\n    let z = MISSING\n    let y = 1\n    let w = func [y] () -> i32 => z\n    return w()", "missing", "1", " | InvalidCaptureBinding_Kd z", "InvalidCaptureBinding_Kd z")]
    [InlineData("func g(p: MISSING) -> i32\n    let w = func [p] () -> i32 => 1\n    return w()", "Missing", "i32", "", "")]
    public void AnOmittedListCapturesNoBindingWhoseTypeFailed(string source, string failed, string valid, string other, string twin)
    {
        Assert.Equal($"UnresolvedBinding_Kd {failed}{other}", Records(source.Replace("MISSING", failed, StringComparison.Ordinal) + Main));
        Assert.Equal(twin, Records(source.Replace("MISSING", valid, StringComparison.Ordinal) + Main));
    }

    // SPEC 7.7.2, 23.1.2 (PLAN G267, R7-P10-B): a written entry is refused by what it names, never by its source's Type: an entry an
    // enclosing explicit list does not forward (Nested Closures) and an entry naming a named function (not a capture) are each their own
    // InvalidCaptureBinding_Kd at the entry (Capture's record point; DECISIONS R7-M150) beside the source's failed Type (they were hidden
    // by it). Each twin differs in its condition: the enclosing list also names `z`, or the entry names a local; its entry rests on the
    // source's failure. MISSING takes the failed form, then the valid one.
    [Theory]
    [InlineData("func g() -> i32\n    let z = MISSING\n    let y = 1\n    let w = func [y] () -> i32\n        let u = func [z] () -> i32 => 1\n        return u()\n    return w()", "missing", "1", " | InvalidCaptureBinding_Kd z", "InvalidCaptureBinding_Kd z")]
    [InlineData("func g() -> i32\n    let z = MISSING\n    let y = 1\n    let w = func [y, z] () -> i32\n        let u = func [z] () -> i32 => 1\n        return u()\n    return w()", "missing", "1", "", "")]
    [InlineData("func f() -> MISSING\n    return 1\n\nfunc g() -> i32\n    let w = func [f] () -> i32 => 1\n    return w()", "Missing", "i32", " | InvalidCaptureBinding_Kd f", "InvalidCaptureBinding_Kd f")]
    [InlineData("func g() -> i32\n    let f = MISSING\n    let w = func [f] () -> i32 => 1\n    return w()", "missing", "1", "", "")]
    public void AWrittenEntryIsRefusedWhateverItsSourcesType(string source, string failed, string valid, string other, string twin)
    {
        Assert.Equal($"UnresolvedBinding_Kd {failed}{other}", Records(source.Replace("MISSING", failed, StringComparison.Ordinal) + Main));
        Assert.Equal(twin, Records(source.Replace("MISSING", valid, StringComparison.Ordinal) + Main));
    }

    // SPEC 7.7.2 (Nested Closures), 15.1.5, 15.8.2 (PLAN G1602): an inner entry acquires the enclosing environment binding that holds
    // its name, whether an explicit list declares it or an omitted list forwards it, whatever the source's mutability or the order of
    // the omitted list's uses (an earlier `_ = n`): `x@uniq` of a `let`-like one is InvalidAssignment_Kd at each such entry, of a `var`
    // one or of the source itself it is valid, and an `x@ref` the omitted list returns depends on the outer call's receiver as its
    // explicit twin's does, whatever the source's mutability.
    [Theory]
    [InlineData("    var o = func () -> ()\n        var i = func [n@uniq] () => n@follow += 1\n        i()\n    o()", "InvalidAssignment_Kd n@uniq")]
    [InlineData("    var o = func [n] () -> ()\n        var i = func [n@uniq] () => n@follow += 1\n        i()\n    o()", "InvalidAssignment_Kd n@uniq")]
    [InlineData("    var o = func () -> ()\n        _ = n\n        var i = func [n@uniq] () => n@follow += 1\n        i()\n    o()", "InvalidAssignment_Kd n@uniq")]
    [InlineData("    var o = func () -> ()\n        var i = func [n@uniq] () => n@follow += 1\n        i()\n        var j = func [n@uniq] () => n@follow += 1\n        j()\n    o()", "InvalidAssignment_Kd n@uniq | InvalidAssignment_Kd n@uniq")]
    [InlineData("    var o = func () -> ()\n        var m = func () -> ()\n            var i = func [n@uniq] () => n@follow += 1\n            i()\n        m()\n    o()", "InvalidAssignment_Kd n@uniq")]
    [InlineData("    var o = func () -> ()\n        var m = func [var n] () -> ()\n            var i = func [n@uniq] () => n@follow += 1\n            i()\n        m()\n    o()", "")]
    [InlineData("    let o = func () => func [n@ref] () -> i32 => n@follow\n    let a = o()\n    n = 2\n    _ = a()", "")]
    [InlineData("    var o = func () => func [n@ref] () -> i32 => n@follow\n    let a = o()\n    let u = o@uniq\n    _ = a()", "ComparisonLoanConflict_Kd o@uniq")]
    [InlineData("    var o = func [var n] () -> ()\n        var m = func () => func [n@ref] () -> i32 => n@follow\n        let a = m()\n        n = 2\n        let u = m@uniq\n        _ = a()\n    o()", "ComparisonLoanConflict_Kd m@uniq")]
    public void AnInnerEntryAcquiresTheEnclosingEnvironmentBinding(string body, string records)
        => Assert.Equal(records, Records("func g() -> ()\n    var n: i32 = 1\n" + body + Main));

    // SPEC 7.7.2, 15.2.3, 15.6.1 (PLAN G2245): a bare entry acquires as `let c = c` would in the body that evaluates the literal, and an
    // omitted list's capture is Copy there, so C's condition (T is Owned) rests on that body's premises: an input of the literal that
    // gives `a outlives static` proves nothing of its captures, and proves the Copies of its own body (body) and of the entries that
    // body evaluates (inner entry). Each row is valid with `premise` at the mark. The first two were InternalInvariant_Kd.
    [Theory]
    [InlineData("entry", "func k(x: ref/i32 during a) -> i32\n§    let c = C<ref/i32 during a>.init(x)\n    let f = func [c] (p: Option<ref/(ref/i32 during a) during static>) -> i32 => 0\n    return 0", "    origin a outlives static\n", "TransferRequired_Kd c")]
    [InlineData("omitted", "func k(x: ref/i32 during a) -> i32\n§    let c = C<ref/i32 during a>.init(x)\n    let f = func (p: Option<ref/(ref/i32 during a) during static>) -> i32 => peek(c@ref)\n    return 0", "    origin a outlives static\n", "TransferRequired_Kd func (p: Option<ref/(ref/i32 during a) during static>) -> i32 => peek(c@ref)")]
    [InlineData("inner entry", "func k(x: ref/i32 during a) -> i32\n    let c = C<ref/i32 during a>.init(x)\n    let f = func [c@move] (n: i32§) -> i32\n        let g = func [c] () -> i32 => 0\n        let h = func [c] () -> i32 => 0\n        return 0\n    return 0", ", p: Option<ref/(ref/i32 during a) during static>", "TransferRequired_Kd c | TransferRequired_Kd c")]
    [InlineData("body", "func k(x: ref/i32 during a) -> i32\n    let c = C<ref/i32 during a>.init(x)\n    let f = func [c@move] (n: i32§) -> i32\n        let g = c\n        let h = c\n        return 0\n    return 0", ", p: Option<ref/(ref/i32 during a) during static>", "TransferRequired_Kd c | TransferRequired_Kd c")]
    [InlineData("value", "func k(x: ref/i32 during a) -> i32\n§    let c = C<ref/i32 during a>.init(x)\n    let f = func [c@move] (p: Option<ref/(ref/i32 during a) during static>) -> i32 => 0\n    let g = f\n    let h = f\n    return 0", "    origin a outlives static\n", "TransferRequired_Kd f | TransferRequired_Kd f")]
    public void ACapturesCopyReadsThePremisesOfTheBodyThatEvaluatesTheLiteral(string form, string program, string premise, string records)
    {
        const string C = "struct C<T>\n    Self is Copy when T is Owned\n    public let n: i32\n    public init(v: T) => self.n = 0\nfunc peek<T>(c: ref/C<T>) -> i32 => 0\n";
        Assert.Equal((form, records), (form, Records(C + program.Replace("§", string.Empty, StringComparison.Ordinal) + Main)));
        Assert.Equal((form, string.Empty), (form, Records(C + program.Replace("§", premise, StringComparison.Ordinal) + Main)));
    }

    // SPEC 15.3.6, 8.3.3 (PLAN G2297): the capture's Copy rests on the region of a call's result, whose source is the `var` b: every bound
    // of b counts, a later line's too (`b = n@ref`), so the creation is judged again once the body is bound; an erasure of the Closure keeps
    // its own Owned record, which stays where the entry moves c (SPEC 15.2.3), and a use above it, bound already, adds nothing, through
    // parentheses too. Each row is valid where the later line stores p again.
    [Theory]
    [InlineData("entry", "    let f = func [c] () -> i32 => 0\n", "TransferRequired_Kd c")]
    [InlineData("omitted", "    let f = func () -> i32 => peek(c@ref)\n", "TransferRequired_Kd func () -> i32 => peek(c@ref)")]
    [InlineData("erased", "    let f: () -> i32 = func [c] () -> i32 => 0\n", "UnsatisfiedConstraint_Kd func [c] () -> i32 => 0 | TransferRequired_Kd c")]
    [InlineData("two", "    let f = func [c] () -> i32 => 0\n    let g = func [c] () -> i32 => 0\n", "TransferRequired_Kd c | TransferRequired_Kd c")]
    [InlineData("argument", "    _ = take(func [c] () -> i32 => 0)\n", "UnsatisfiedConstraint_Kd func [c] () -> i32 => 0 | TransferRequired_Kd c")]
    [InlineData("grouped argument", "    _ = take((func [c] () -> i32 => 0))\n", "UnsatisfiedConstraint_Kd func [c] () -> i32 => 0 | TransferRequired_Kd c")]
    [InlineData("grouped callee", "    _ = (func [c] () -> i32 => 0)()\n", "TransferRequired_Kd c")]
    public void ACapturesCopyIsJudgedAgainOnceItsBodyIsBound(string form, string closure, string records)
    {
        const string Head = "struct C<T>\n    Self is Copy when T is Owned\n    public let n: i32\n    public init(v: T) => self.n = 0\nfunc peek<T>(c: ref/C<T>) -> i32 => 0\n" +
            "func take(f: () -> i32) -> i32 => f()\nfunc id2(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var b = p\n    let t = id2(.Some(b))\n    let c = C<ref/i32 during t>.init(t)\n";
        Assert.Equal((form, records), (form, Records(Head + closure + "    b = n@ref\n    return 0" + Main)));
        Assert.Equal((form, string.Empty), (form, Records(Head + closure + "    b = p\n    return 0" + Main)));
    }

    // SPEC 15.2.3, 8.3.3 (PLAN G834-a3-2): the same where the Type argument is a Closure that names t's region in its signature alone, so no
    // Type there states an Origin (MayNameOrigin); without the later judgment the Copy failed in the lowering (InternalInvariant_Kd).
    [Theory]
    [InlineData("no environment", "[]")]
    [InlineData("an environment", "[n]")]
    public void ACapturesCopyRestsOnTheRegionAHeldClosuresSignatureNames(string form, string captures)
    {
        const string Head = "struct C<T>\n    Self is Copy when T is Owned\n    public let n: i32\n    public init(v: T) => self.n = 0\n" +
            "func id2(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var b = p\n    let t = id2(.Some(b))\n    let g = func ";
        const string Capture = " (x: ref/i32 during t) -> i32 => 0\n    let c = C.init(g)\n    let f = func [c] () -> i32 => 0\n    b = ";
        Assert.Equal((form, "TransferRequired_Kd c"), (form, Records(Head + captures + Capture + "n@ref\n    return 0" + Main)));
    }

    // SPEC 7.7.2, 23.1.2 (PLAN G1602): an enclosing omitted list that captures a non-Copy source forms its environment binding, and
    // only its creation fails (TransferRequired_Kd at the literal), so the inner `[n@uniq]` of that `let`-like binding is its own
    // InvalidAssignment_Kd, as under an explicit `[n]`; where no environment can hold the name (a contextual `self`, never captured
    // implicitly), the inner entry's refusal is the only record.
    [Theory]
    [InlineData("func g() -> ()\n    var n: string = \"a\"\n    var o = func () -> ()\n        var i = func [n@uniq] () => n@follow = \"b\"\n        i()\n    o()", "TransferRequired_Kd func () -> ()\n        var i = func [n@uniq] () => n@follow = \"b\"\n        i() | InvalidAssignment_Kd n@uniq")]
    [InlineData("struct S\n    var v: i32\n    public func f(self: uniq/Self) -> ()\n        var o = func () -> ()\n            var i = func [self@uniq] () -> () => ()\n            i()\n        o()", "InvalidCaptureBinding_Kd self@uniq")]
    public void AnInnerEntryUnderAFailedEnclosingCaptureIsJudgedOnWhatItFormed(string source, string records)
        => Assert.Equal(records, Records(source + Main));

    // SPEC 7.7.2, 9.3, 23.1.2 (DECISIONS R7-M150, BU-265): every entry of a written list is judged at its own node and the body is bound
    // whatever an entry's verdict: a failed entry's record beside a body local's own (t13); an entry over a failed source rests on it,
    // and so do the body's value uses of it (n1); an inner literal under an enclosing literal whose entry failed judges its own entries
    // and binds its body (n2-i, n2-ii). A source pending at an early demand (a nested header naming the entry, over a `for` or a
    // Pattern binding) leaves the list unformed with nothing recorded, and the literal's own binding forms it (t12h, p-pending-pattern-h).
    [Theory]
    [InlineData("func f() -> i32\n    let g = func [nope] () -> i32\n        let y = missing3\n        return 1\n    return g()\n", "InvalidCaptureBinding_Kd nope | UnresolvedBinding_Kd missing3")]
    [InlineData("func f() -> i32\n    let a = missing\n    let g = func [a] () -> i32\n        let y = a + 1\n        return y\n    return g()\n", "UnresolvedBinding_Kd missing")]
    [InlineData("func f() -> i32\n    let b: i32 = 2\n    let g = func [nope, b] () -> i32\n        let h = func [nope2, b] () -> i32 => b + missing5\n        return h()\n    return g()\n", "InvalidCaptureBinding_Kd nope | InvalidCaptureBinding_Kd nope2 | UnresolvedBinding_Kd missing5")]
    [InlineData("func f() -> i32\n    let b: i32 = 2\n    let g = func [nope, b] () -> i32\n        let h = func [b] () -> i32 => b + missing6\n        return h()\n    return g()\n", "InvalidCaptureBinding_Kd nope | UnresolvedBinding_Kd missing6")]
    [InlineData("func f() -> i32\n    let xs: Array<i32> = [1, 2]\n    var total: i32 = 0\n    for item in xs\n        let k = item\n        let c = func [k] () -> i32\n            func h(v: ref/i32 during k) -> i32 => v@follow\n            return h(k)\n        total = total + c()\n    return total\n", "")]
    [InlineData("func f() -> i32\n    let t = (1, 2)\n    match t\n        (let a, _)\n            let k = a\n            let c = func [k] () -> i32\n                func h(v: ref/i32 during k) -> i32 => v@follow\n                return h(k)\n            return c()\n    return 0\n", "")]
    public void EveryEntryIsJudgedAndTheBodyIsBound(string source, string records)
        => Assert.Equal(records, Records(source + Main));

    // SPEC 23.1.2, 7.7.2 (DECISIONS BU-184, which supersedes BU-61's capture reader): a projection whose use's conformance check rejects it
    // names no Type, and Binding keeps it as the binding's Type (R5-M155). A capture holds any Type, so a capture of such a projection, or
    // of a valid one, adds no record of its own: `[t@move]` and every carrier (an annotated local, `let u = t`, a primitive, Tuple or Type
    // parameter subject) publish only the rejection, and a valid projection's capture is accepted (a located Unsupported_Kd at the entry
    // before G721), in a list after or before another entry, in another closure, under a sibling's or a Field's rejection of the same
    // projection, or under the method's own premise or a conditional block's. A bare `[t]` acquires as `let u = t` would (below).
    // HOLE takes `bad`, then `good`.
    // R6-check H1 (DECISIONS BU-84, Q13): a bare move these bodies also hold (`let u = t`, `= y`, `return a`, `self.v` through `ref/Self`)
    // is Binding's TransferRequired_Kd, a record added on each rejected program and counted in the commit.
    [Theory]
    [InlineData("func f(t: HOLE) -> ()\n    let c = func [t@move] () -> () => ()\n    return", "B.(Iter<u8>).Tag", "B.(Iter<i32>).Tag", "UnsatisfiedConstraint_Kd B.(Iter<u8>).Tag", "")]
    [InlineData("func f(t: HOLE) -> ()\n    let c = func [t] () -> () => ()\n    return", "B.(Iter<u8>).Tag", "B.(Iter<i32>).Tag", "UnsatisfiedConstraint_Kd B.(Iter<u8>).Tag | TransferRequired_Kd t", "")]
    [InlineData("func f() -> ()\n    let t: HOLE = true\n    let c = func [t@move] () -> () => ()\n    return", "B.(Iter<u8>).Tag", "B.(Iter<i32>).Tag", "UnsatisfiedConstraint_Kd B.(Iter<u8>).Tag | TypeMismatch_Kd true", "")]
    [InlineData("func f(t: HOLE) -> ()\n    let u = t\n    let c = func [u@move] () -> () => ()\n    return", "B.(Iter<u8>).Tag", "B.(Iter<i32>).Tag", "UnsatisfiedConstraint_Kd B.(Iter<u8>).Tag | TransferRequired_Kd t", "")]
    [InlineData("func f(t: HOLE) -> ()\n    let c = func [t@move] () -> () => ()\n    return", "i32.(Iter<i32>).Tag", "B.(Iter<i32>).Tag", "UnsatisfiedConstraint_Kd i32.(Iter<i32>).Tag", "")]
    [InlineData("func f(t: HOLE) -> ()\n    let c = func [t@move] () -> () => ()\n    return", "(i32, u8).(Iter<i32>).Tag", "B.(Iter<i32>).Tag", "UnsatisfiedConstraint_Kd (i32, u8).(Iter<i32>).Tag", "")]
    [InlineData("func f<T>(t: HOLE) -> ()\n    T is Iter<i32>\n    let c = func [t@move] () -> () => ()\n    return", "T.(Iter<u8>).Tag", "T.(Iter<i32>).Tag", "UnprovenConstraint_Kd T.(Iter<u8>).Tag", "")]
    [InlineData("func f<T>(t: HOLE, x: T.Tag) -> ()\n    T is Iter<i32>\n    let c = func [x@move, t@move] () -> () => ()\n    return", "B.(Iter<u8>).Tag", "B.(Iter<i32>).Tag", "UnsatisfiedConstraint_Kd B.(Iter<u8>).Tag", "")]
    [InlineData("func f<T>(t: HOLE, x: T.Tag) -> ()\n    T is Iter<i32>\n    let c = func [t@move] () -> () => ()\n    let d = func [x@move] () -> () => ()\n    return", "B.(Iter<u8>).Tag", "B.(Iter<i32>).Tag", "UnsatisfiedConstraint_Kd B.(Iter<u8>).Tag", "")]
    [InlineData("func f<T>(y: T.Tag) -> ()\n    T is Iter<i32>\n    let x: T.Tag = HOLE\n    let c = func [x@move] () -> () => ()\n    return", "1", "y", "TypeMismatch_Kd 1", "TransferRequired_Kd y")]
    [InlineData("func f<T>(y: T.Tag) -> ()\n    T is Iter<i32>\n    let x: T.Tag = HOLE\n    let c = func [x@move] () -> () => ()\n    return", "missing", "y", "UnresolvedBinding_Kd missing", "TransferRequired_Kd y")]
    [InlineData("func h<T>(a: T.Tag) -> T.Tag\n    T is Iter<i32>\n    return a\nfunc f<T>(y: T.Tag) -> ()\n    T is Iter<i32>\n    let x: T.Tag = HOLE\n    let c = func [x@move] () -> () => ()\n    return", "h<T>(y, y)", "h<T>(y@move)", "TransferRequired_Kd a | NoApplicableOverload_Kd h<T>(y, y)", "TransferRequired_Kd a")]
    [InlineData("func f<T>(y: T.Tag) -> ()\n    T is Iter<i32>\n    let x: T.Tag = HOLE\n    let c = func [x@move] () -> () => ()\n    return", "y.missing", "y", "UnresolvedBinding_Kd y.missing", "TransferRequired_Kd y")]
    [InlineData(StructOfT + "HOLE" + ValidatedCapture, "    public func bad(self: ref/Self, t: T.(Iter<i32>).Tag) -> ()\n        return\n", "", "UnprovenConstraint_Kd T.(Iter<i32>).Tag", "")]
    [InlineData(StructOfT + ValidatedCapture + "\nHOLE", "    public func bad(self: ref/Self, t: T.(Iter<i32>).Tag) -> ()\n        return", "", "UnprovenConstraint_Kd T.(Iter<i32>).Tag", "")]
    [InlineData(StructOfT + "HOLE" + ValidatedCapture, "    public func bad(self: ref/Self) -> T.(Iter<i32>).Tag\n        return self.bad()\n", "", "UnprovenConstraint_Kd T.(Iter<i32>).Tag", "")]
    [InlineData("struct S<T>\nHOLE" + ValidatedCapture, "    var v: T.(Iter<i32>).Tag\n", "    var v: i32\n", "UnprovenConstraint_Kd T.(Iter<i32>).Tag", "")]
    [InlineData("struct S<T>\nHOLE    var v: T.(Iter<i32>).Tag\n    public func good(self: ref/Self) -> ()\n        T is Iter<i32>\n        let t = self.v\n        let c = func [t@move] () -> () => ()\n        return", "", "    T is Iter<i32>\n", "UnprovenConstraint_Kd T.(Iter<i32>).Tag | TransferRequired_Kd self.v", "TransferRequired_Kd self.v")]
    [InlineData("struct S<T>\nHOLE    var v: T.(Iter<i32>).Tag\n    public func good(self: ref/Self) -> ()\n        T is Iter<i32>\n        let t: T.(Iter<i32>).Tag = self.v\n        let c = func [t@move] () -> () => ()\n        return", "", "    T is Iter<i32>\n", "UnprovenConstraint_Kd T.(Iter<i32>).Tag | TransferRequired_Kd self.v", "TransferRequired_Kd self.v")]
    [InlineData("struct S<T>\n    T is Iter<i32>\n    var v: T.(Iter<i32>).Tag\n    public func good(self: ref/Self) -> ()\nHOLE        let t = self.v\n        let c = func [t@move] () -> () => ()\n        return", "", "        T is Iter<i32>\n", "TransferRequired_Kd self.v", "TransferRequired_Kd self.v")]
    [InlineData("contract Named\n    func name(self: ref/Self) -> string\nstruct S<T>\nHOLE    var w: T.(Iter<i32>).Tag\n    Self is Named when T is Iter<i32>\n        public func name(self: ref/Self) -> string => \"s\"\n        public func good(self: ref/Self) -> ()\n            let t = self.w\n            let c = func [t@move] () -> () => ()\n            return", "", "    T is Iter<i32>\n", "UnprovenConstraint_Kd T.(Iter<i32>).Tag | TransferRequired_Kd self.w", "TransferRequired_Kd self.w")]
    public void ACaptureOfAProjectionAddsNoRecordOfItsOwn(string body, string bad, string good, string records, string twin)
    {
        const string Tag = "contract Iter<T>\n    associate Tag\nstruct B\n    Self is Iter<i32>\n    associate Tag is bool\n";
        Assert.Equal(records, Records(Tag + body.Replace("HOLE", bad, StringComparison.Ordinal) + Main));
        Assert.Equal(twin, Records(Tag + body.Replace("HOLE", good, StringComparison.Ordinal) + Main));
    }

    // SPEC 7.7.3, 8.10: a closure argument whose minimum call receiver its Callable Constraint does not permit names both receivers in
    // the rejected candidate's label and the Note of NoApplicableOverload_Kd; before, the
    // record named only the count.
    [Theory]
    [InlineData(Apply + "let text = \"abc\"\nvar take = func [text@move] () => text@move\nConsole.writeLine(apply(take@uniq))", "apply(take@uniq)", "apply: closure requires owner; Callable requires uniq", "The closure argument of f needs a Consuming call, and the Callable Constraint of F permits Shared and Exclusive calls only (SPEC 7.7.3, 8.10)")]
    [InlineData(Run + Count + "Console.writeLine(\"\\(run(count@ref))\")", "run(count@ref)", "run: closure requires uniq; Callable requires ref", "The closure argument of f needs an Exclusive call, and the Callable Constraint of F permits Shared calls only (SPEC 7.7.3, 8.10)")]
    [InlineData("func run<T, F>(f: F) -> i32\n    F is Callable<(i32) -> T>\n    return 1\n" + Halt + "Console.writeLine(\"\\(run(c@move))\")", "run(c@move)", "run: closure requires uniq; Callable requires ref", "The closure argument of f needs an Exclusive call, and the Callable Constraint of F permits Shared calls only (SPEC 7.7.3, 8.10)")]
    public void AClosureReceiverMismatchNamesBothReceivers(string source, string text, string label, string note)
    {
        var output = DiagnosticCorpus.Check(source);
        var error = Assert.Single(output.Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.NoApplicableOverload_Kd), text), (error.Code, source.Substring(error.Span!.Value.Start, error.Span!.Value.Length)));
        Assert.Equal(label, Assert.Single(error.Related!).Label);
        Assert.Equal($"{label}. {note}", error.Note);
    }

    // The receivers are named only for a candidate that applies once the closure's receiver is permitted. A candidate that fails for
    // another reason keeps its own label: a missing argument, an argument of another Type, or a Callable Constraint its call signature
    // refutes, whose Note stays the Constraint's (the receiver Note displaced it). S `() -> i32` holds no slot, so the signature is no
    // evidence (SPEC 10.8; PLAN G2824: the step-3 misfit's "callable signature is () -> string" labels and Note before), and the
    // candidate missing `n` is refused before its Constraints. A common Function parameter has no Callable Constraint (its conversion
    // condition is SPEC 7.7.4), so no Callable receiver is claimed for it (it named one). A receiver refused while S keeps T unbound
    // refutes F's own clause (SPEC 10.8), named beside G's, which is only Unknown for Q, and beside a second such receiver.
    [Theory]
    [InlineData(Run + "func run<F>(f: ref/F, n: i32) -> i32\n    F is Callable<() -> i32>\n    return f() + n\n" + Count + "Console.writeLine(\"\\(run(count@ref))\")", "run(count@ref)", new[] { "run: closure requires uniq; Callable requires ref", "run" }, "run: closure requires uniq; Callable requires ref. The closure argument of f needs an Exclusive call, and the Callable Constraint of F permits Shared calls only (SPEC 7.7.3, 8.10)")]
    [InlineData("func run<F>(f: ref/F, n: i32) -> i32\n    F is Callable<() -> i32>\n    return f() + n\n" + Count + "Console.writeLine(\"\\(run(count@ref, true))\")", "run(count@ref, true)", new[] { "run" }, null)]
    [InlineData(Run + "func run<F>(f: ref/F, n: i32) -> i32\n    F is Callable<() -> i32>\n    return f() + n\n" + Text + "Console.writeLine(\"\\(run(text@ref))\")", "run(text@ref)", new[] { Refuted, "run", Refuted }, Refuted)]
    [InlineData("func stop() -> Never => $abort(\"s\")\nfunc run<T, F, G>(g: F, h: G) -> i32\n    F is Callable<(i32) -> T>\n    G is Callable<(bool) -> i32>\n    return 1\nfunc use<Q>(q: Q) -> i32\n    Q is Callable<(i64) -> i32>\n    var u = 0\n    let e = func [var u] (n: i32) -> Never\n        u = u + n\n        stop()\n    return run(e@move, q@move)" + Main, "run(e@move, q@move)", new[] { HaltRefuted, HaltRefuted }, HaltRefuted)]
    [InlineData("func run<T, F, G>(g: F, h: G) -> i32\n    F is Callable<(i32) -> T>\n    G is Callable<(i32) -> T>\n    return 1\n" + Halt + "let d = func [var t] (n: i32) -> Never\n    t = t + n\n    stop()\nConsole.writeLine(\"\\(run(c@move, d@move))\")", "run(c@move, d@move)", new[] { HaltRefuted, HaltRefuted }, HaltRefuted)]
    public void AClosureReceiverIsNamedOnlyWhereItIsTheFailure(string source, string text, string[] labels, string? note)
    {
        var output = DiagnosticCorpus.Check(source);
        var error = Assert.Single(output.Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.NoApplicableOverload_Kd), text), (error.Code, source.Substring(error.Span!.Value.Start, error.Span!.Value.Length)));
        Assert.Equal(labels, error.Related!.Select(static x => x.Label).ToArray());
        Assert.Equal(note, error.Note);
    }

    // SPEC 7.7.4, 10.1 (O-1228 (A)): an erased argument's environment (`y@ref`) fails by an Origin, which selection does not read, so the lone
    // candidate is selected and the failure is the argument's own record, which names the capture. The clause of G that the selected call owes
    // is its own record beside it (SPEC 23.1.2).
    [Fact]
    public void AnErasedArgumentsEnvironmentIsItsOwnRecord()
    {
        const string Source = "func run<G>(g: (i32) -> i32, h: G) -> i32\n    G is Callable<(bool) -> i32>\n    return 1\nfunc use<Q>(q: Q, y: i32) -> i32\n    Q is Callable<(i64) -> i32>\n    let e = func [y@ref] (n: i32) -> i32 => n\n    return run(e@move, q@move)" + Main;
        var errors = DiagnosticCorpus.Check(Source).Diagnostics;
        Assert.Equal([nameof(DiagnosticCode.UnprovenConstraint_Kd), nameof(DiagnosticCode.UnsatisfiedConstraint_Kd)], errors.Select(static x => x.Code));
        Assert.Equal("Call run requires G is Callable<(bool) -> i32>; this condition cannot be proven for Q", errors[0].Note);
        var error = errors[1];
        Assert.Equal((nameof(DiagnosticCode.UnsatisfiedConstraint_Kd), "e@move"), (error.Code, Source.Substring(error.Span!.Value.Start, error.Span!.Value.Length)));
        Assert.Contains("the capture y depends on the borrow y@ref, which is not static", error.Note, StringComparison.Ordinal);
    }

    // SPEC 7.7.4, 10.1, 10.2 (G379 (a) Revision 3): an erasure's receiver condition decides its row, so an Exclusive-receiver Closure
    // leaves the lone candidate inapplicable: NoApplicableOverload_Kd at the call, without a Callable Constraint.
    [Fact]
    public void ACommonFunctionReceiverFailureLeavesTheLoneCandidateInapplicable()
    {
        const string Source = "func pass(f: () -> i32) -> i32 => f()\n" + Count + "Console.writeLine(\"\\(pass(count@move))\")";
        var error = Assert.Single(DiagnosticCorpus.Check(Source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.NoApplicableOverload_Kd), error.Code);
        Assert.Equal("pass(count@move)", Source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.DoesNotContain("Callable Constraint", error.Note ?? string.Empty, StringComparison.Ordinal);
    }

    // The receivers reach the command rendering and both language-server placements.
    [Fact]
    public void AClosureReceiverMismatchIsPublished()
    {
        const string Source = Run + "let start = 0\nvar count = func [var start] () -> i32\n    start += 1\n    return start\nConsole.writeLine(\"\\(run(count@ref))\")";
        var path = Path.GetFullPath("capture-receiver.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("run: closure requires uniq; Callable requires ref", console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(error.Code, sent.Code);
            Assert.Contains("closure requires uniq; Callable requires ref", sent.Message, StringComparison.Ordinal);
        }
    }

    // The counterparts run: a moved capture forwarded through an explicit list, a Consuming closure passed by value to Callable<owner,
    // ...>, and an Exclusive closure passed with @uniq to Callable<uniq, ...>.
    [Theory]
    [InlineData("Forwarded", Inspect + "let text = \"abc\"\nlet outer = func [text@move] () -> i32\n    let inner = func [text@move] () => inspect(text@ref)\n    return inner@move()\nrequire outer@move() == 3 else => $abort(\"outer\")", "")]
    [InlineData("Receivers", "func apply<F>(f: F) -> string\n    F is Callable<owner, () -> string>\n    return f@move()\nfunc count<F>(f: uniq/F) -> i32\n    F is Callable<uniq, () -> i32>\n    return f()\nlet text = \"abc\"\nlet take = func [text@move] () => text@move\nConsole.writeLine(apply(take@move))\nlet start = 0\nvar step = func [var start] () -> i32\n    start += 1\n    return start\nlet first = count(step@uniq)\nlet second = count(step@uniq)\nrequire first == 1 and second == 2 else => $abort(\"count\")", "abc\n")]
    public void PermittedCapturesAndReceiversRun(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture("CaptureDiagnostic" + name, source, stdout);

    // Each record as its code and the source text it is located at.
    private static string Records(string source)
        => string.Join(" | ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {(x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty)}"));
}
