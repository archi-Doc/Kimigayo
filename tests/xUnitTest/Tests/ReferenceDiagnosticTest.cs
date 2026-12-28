// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 9.7.1, 10.5, 23.1.1: a container outside constructor inference needs its Type arguments, with counts on invalid formation; a
// reference form that is not yet implemented is one located Unsupported record, also when a later use reads its binding.
public class ReferenceDiagnosticTest
{
    private const string Box = "struct Box<T>\n    public var value: T\n\n    public init(value: T) => self.value = value@move\n\n    public func size(self: ref/Self) -> isize => 1\n";

    private const string Holder = "struct Holder {origin a}\n    public let item: ref{a}/i32\n\n    public init(item: ref{a}/i32) => self.item = item\n\n    public func peek(self: ref/Self) -> i32 => self.item@follow\n";

    private const string Helpers = Holder + "\n    public func zero() -> i32 => 0\n\n    public func twice(value: ref{a}/i32) -> i32 => value@follow * 2\n";

    private const string View = "struct View<T> {origin source}\n    public let item: ref{source}/T\n\n    public init(item: ref{source}/T) => self.item = item\n\n    public func zero() -> i32 => 0\n\n    public func twice(value: ref{source}/i32) -> i32 => value@follow * 2\n";

    private const string Pin = "struct Pin {origin a}\n    public let item: ref{a}/i32\n\n    public init(item: ref{a}/i32) => self.item = item\n\n    public func first<T>(value: ref{a}/T) -> i32 => 5\n";

    private const string Outer = "struct Outer<T>\n    public struct Inner {origin a}\n        public let item: ref{a}/i32\n\n        public init(item: ref{a}/i32) => self.item = item\n\n        public func twice(value: ref{a}/i32) -> i32 => value@follow * 2\n";

    private const string Viewed = "let s = [1, 2, 3]\nlet view = s[0..]\n";

    // A container whose member names no slot in its parameters.
    private const string Tag = "struct Tag {origin a}\n    public func add(k: i32) -> i32 => k + 1\n";

    // A container with one slot, whose methods see the slot x.
    private const string Slotted = "struct S {origin x}\n    public let item: ref{x}/i32\n\n    public init(item: ref{x}/i32) => self.item = item\n\n";

    private const string RunTail = "let n = 3\nlet h = Holder.init(n@ref)\nrequire run(h@ref) == 3 else => $abort(\"run\")";

    // SPEC 9.7.1 (R7-E2 E2-3a, D3): the record states the declared and written counts as its Reason (the arity problem's Count facts) and
    // the declaration as its related location; no Note.
    [Theory]
    [InlineData(Box + "let s = Box.size", "Box", 1, 0)]
    [InlineData(Box + "let b: Box = Box<i32>.init(4)", "Box", 1, 0)]
    [InlineData(Box + "let b: Box<i32, bool> = Box<i32>.init(4)", "Box<i32, bool>", 1, 2)]
    public void AContainerWithoutItsTypeArgumentsCannotFormAType(string source, string text, int declared, int written)
    {
        var path = Path.GetFullPath("Hello.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(nameof(DiagnosticCode.InvalidTypeFormation_Kd), error.Code);
        Assert.Equal(text, error.Text);
        Assert.Null(error.Note);
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var record = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCategory.Language, record.Category);
        Assert.Equal("declaration", Assert.Single(record.Related!).Role);
        Assert.Equal(new DiagnosticValue[] { new("declared", DiagnosticValueKind.Number, $"{declared}"), new("written", DiagnosticValueKind.Number, $"{written}") }, record.Reason!);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains(nameof(DiagnosticCode.InvalidTypeFormation_Kd), console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        foreach (var capability in new[] { false, true })
        {
            var sent = Assert.Single(WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, capability)[identity]);
            Assert.Equal(record.Code, sent.Code);
            Assert.Equal(record.Display!.Range, sent.Range);
        }
    }

    [Theory]
    [InlineData("Box.init(4)")]
    [InlineData("Box<i32>.init(4)")]
    public void AConstructionTargetCanOmitItsOwnArguments(string expression)
        => Assert.Empty(DiagnosticCorpus.Check(Box + "let b = " + expression).Diagnostics);

    [Theory]
    [InlineData(Holder + "let n = 3\nlet h = Holder.init(n@ref)\nlet p = Holder.peek\nrequire p(h@ref) == 3 else => $abort(\"p\")", "Holder.peek")]
    public void AnUnimplementedReferenceIsOneLocatedUnsupportedRecord(string source, string text)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(nameof(DiagnosticCode.Unsupported_Kd), error.Code);
        Assert.Equal(text, error.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARequirementReferenceCanBeStoredAndCalled(bool called)
    {
        var source = "func order<T>(a: ref/T, b: ref/T) -> i32\n    T is Comparable\n    let c = T.compare\n    return " + (called ? "c(a, b)" : "0") + "\n()";
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
    }

    [Fact]
    public void ErasingARequirementAsksNothingOfItsSignatureTypes()
    {
        // SPEC 7.7.4: a Function Item has no environment, so its erasure asks nothing; as the callable itself it is Owned only by its signature (15.2.3).
        const string Source = "func need<F>(f: F) -> i32\n    F is Owned\n    return 0\nfunc order<T>(a: ref/T, b: ref/T) -> i32\n    T is Comparable\n    let c: (ref/T, ref/T) -> i32 = T.compare\n    return c(a, b)\n()";
        Assert.Empty(DiagnosticCorpus.Check(Source).Diagnostics);
        var asked = Source.Replace("return c(a, b)", "return need(T.compare)", StringComparison.Ordinal);
        var error = Assert.Single(DiagnosticCorpus.Check(asked).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnprovenConstraint_Kd), error.Code);
        Assert.Equal("need(T.compare)", asked.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Empty(DiagnosticCorpus.Check(asked.Replace("T is Comparable", "T is Comparable and Owned", StringComparison.Ordinal)).Diagnostics);
    }

    // SPEC 15.4.4, 9.7.2, 23.1.1: an Origin slot that a called member's expression qualifier omits, or names by an Origin that no
    // clause relates, is inferred from the call. Binding infers it only in a local initializer, for a called function that is neither
    // generic nor a member of a generic Type, from an argument lent at a parameter's own borrow Origin, so any other such call is one
    // location-only Unsupported_Kd at the qualifier. These were NoApplicableOverload_Kd, MissingOriginBinding_Kd or UnprovenConstraint_Kd
    // (N27a). A Slice qualifier, whose slot is the Type's own Origin, was NoApplicableOverload_Kd outside an initializer and passed the
    // check inside one, as did a generic Type or member there, and then failed generation (GenerationFailed_Kd). A parenthesized callee is
    // a call qualifier too (it was MissingOriginBinding_Kd).
    [Theory]
    [InlineData(Holder + "func run(h: ref/Holder) -> i32\n    let direct = Holder.peek(h)\n    return direct\nlet n = 3\nlet h = Holder.init(n@ref)\nrequire run(h@ref) == 3 else => $abort(\"run\")", "Holder")]
    [InlineData(Holder + "let n = 3\nlet h = Holder.init(n@ref)\nlet e = Holder.peek(h@ref)\nrequire e == 3 else => $abort(\"e\")", "Holder")]
    [InlineData(Holder + "let n = 3\nlet h = Holder.init(n@ref)\nrequire Holder.peek(h@ref) == 3 else => $abort(\"e\")", "Holder")]
    [InlineData(Holder + "func run(h: ref/Holder) -> i32 => Holder.peek(h)\nlet n = 3\nlet h = Holder.init(n@ref)\nrequire run(h@ref) == 3 else => $abort(\"run\")", "Holder")]
    [InlineData(Helpers + "let z = Holder.zero()\nrequire z == 0 else => $abort(\"z\")", "Holder")]
    [InlineData(Helpers + "let n = 3\nrequire Holder.twice(n@ref) == 6 else => $abort(\"t\")", "Holder")]
    [InlineData(Helpers + "let n = 3\nlet v = 1\nlet q = 2\nrequire Holder.twice(n@ref) == 6 else => $abort(\"t\")", "Holder")]
    [InlineData(Helpers + "func run(n: ref/i32) -> i32\n    let f = func [n] () => Holder.twice(n)\n    return 6\nlet n = 3\nrequire run(n@ref) == 6 else => $abort(\"t\")", "Holder")]
    [InlineData(Viewed + "require Slice<i32>.contains(view, 3@ref) else => $abort(\"d\")", "Slice<i32>")]
    [InlineData(Viewed + "let c = Slice<i32>.contains(view, 2@ref)\nrequire c else => $abort(\"c\")", "Slice<i32>")]
    [InlineData("func count(view: Slice<i32>) -> i32\n    var total = 0\n    for item in Slice<i32>.iterate(view@ref)\n        total += item@follow\n    return total\nlet s = [1, 2, 3]\nrequire count(s[0..]) == 6 else => $abort(\"d\")", "Slice<i32>")]
    [InlineData(View + "require View<i32>.zero() == 0 else => $abort(\"z\")", "View<i32>")]
    [InlineData(View + "let n = 3\nlet t = View<i32>.twice(n@ref)\nrequire t == 6 else => $abort(\"t\")", "View<i32>")]
    [InlineData(Pin + "let n = 3\nlet t = Pin.first(n@ref)\nrequire t == 5 else => $abort(\"t\")", "Pin")]
    [InlineData(Outer + "let n = 3\nlet t = Outer<i32>.Inner.twice(n@ref)\nrequire t == 6 else => $abort(\"t\")", "Outer<i32>.Inner")]
    [InlineData(Helpers + "let n = 3\nlet h = Holder.init(n@ref)\nrequire Holder.peek(h@ref) == 3 else => $abort(\"e\")", "Holder")]
    [InlineData(Helpers + "let n = 3\nrequire (Holder.twice)(n@ref) == 6 else => $abort(\"t\")", "Holder")]
    [InlineData(Helpers + "func generic<T>(x: T, n: ref/i32) -> i32\n    return Holder.twice(n)\nlet n = 3\nrequire generic(true, n@ref) == 6 else => $abort(\"g\")", "Holder")]
    [InlineData(Helpers + "let n = 3\nlet t = Holder.twice(n@ref)\nrequire t == 6 else => $abort(\"t\")", "Holder")]
    [InlineData(Helpers + "let n = 3\nlet t = (Holder.twice)(n@ref)\nrequire t == 6 else => $abort(\"t\")", "Holder")]
    public void AnOpenQualifierSlotIsOneLocatedLimitAtTheQualifier(string source, string text)
    {
        var output = DiagnosticCorpus.Check(source);
        var error = Assert.Single(output.Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.Unsupported_Kd), text), (error.Code, error.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty));
        Assert.Equal((DiagnosticCategory.Unsupported, null, null), (error.Category, error.Note, error.Related));
    }

    // The limit leaves independent problems of the call visible: an unresolved argument keeps its own record, a missing member is
    // UnresolvedBinding_Kd without a limit, and an independent error elsewhere stays.
    [Fact]
    public void AnOpenQualifierSlotKeepsIndependentProblems()
    {
        const string Source = Holder + "let n = 3\nlet h = Holder.init(n@ref)\nlet e = Holder.peek(missing)\nlet g = Holder.peeek(h@ref)\nlet k: bool = 5";
        var output = DiagnosticCorpus.Check(Source);
        Assert.Equal(
            [(nameof(DiagnosticCode.Unsupported_Kd), "Holder"), (nameof(DiagnosticCode.UnresolvedBinding_Kd), "missing"), (nameof(DiagnosticCode.UnresolvedBinding_Kd), "Holder.peeek"), (nameof(DiagnosticCode.TypeMismatch_Kd), "5")],
            output.Diagnostics.Select(x => (x.Code, x.Span is { } span ? Source.Substring(span.Start, span.Length) : string.Empty)).ToArray());
    }

    // The limit is the same public record in the CLI rendering, the JSON output and both language-server placements.
    [Fact]
    public void AnOpenQualifierSlotIsPublishedAtTheQualifier()
    {
        const string Source = Holder + "let n = 3\nlet h = Holder.init(n@ref)\nlet e = Holder.peek(h@ref)\nrequire e == 3 else => $abort(\"e\")";
        var path = Path.GetFullPath("Hello.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal((nameof(DiagnosticCode.Unsupported_Kd), "Holder"), (error.Code, error.Text));
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var record = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCategory.Unsupported, record.Category);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("This form is outside the implemented subset", console.Text, StringComparison.Ordinal);
        var json = JsonSerializer.Serialize(result, DiagnosticJsonContext.Default.DiagnosticResult);
        Assert.Contains("\"code\":\"Unsupported_Kd\"", json, StringComparison.Ordinal);
        Assert.Contains("\"category\":\"Unsupported\"", json, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        foreach (var capability in new[] { false, true })
        {
            var sent = Assert.Single(WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, capability)[identity]);
            Assert.Equal(record.Code, sent.Code);
            Assert.Equal(record.Display!.Range, sent.Range);
        }
    }

    // SPEC 15.3.4, 23.1.2: braces on a qualifier reference and never declare, so a name that nothing declares is one
    // MissingOriginBinding_Kd at the name. The call and the reference that rest on the failed qualifier report nothing more.
    [Fact]
    public void AReusedSetOnAQualifierIsOnlyTheDuplicate()
    {
        const string Source = Holder + "func run(h: ref/Holder) -> i32\n    let direct = Holder{nosuch}.peek(h)\n    let p = Holder{nosuch}.peek\n    return direct + p(h)\nlet n = 3\nlet h = Holder.init(n@ref)\nrequire run(h@ref) == 6 else => $abort(\"run\")";
        var output = DiagnosticCorpus.Check(Source);
        const string Name = "nosuch";
        Assert.Equal(
            [(nameof(DiagnosticCode.MissingOriginBinding_Kd), Source.IndexOf(Name, StringComparison.Ordinal), Name.Length), (nameof(DiagnosticCode.MissingOriginBinding_Kd), Source.LastIndexOf(Name, StringComparison.Ordinal), Name.Length)],
            output.Diagnostics.Select(static x => (x.Code, x.Span!.Value.Start, x.Span.Value.Length)));
    }

    // SPEC 15.3.2, 15.3.4: a declaration that repeats the name of the container's own slot is one DuplicateBinding_Kd at its Name and
    // relates the slot's header declaration; the use of the name beside it resolves to the slot and has no record of its own. The slot's
    // Name in the braces and a new related Origin both leave no diagnostic.
    [Fact]
    public void AReusedSlotNameRelatesTheSlot()
    {
        const string Head = "struct Holder {origin a}\n    public let item: ref{a}/i32\n\n    public init(item: ref{a}/i32) => self.item = item\n\n";
        const string Tail = "let n = 3\nrequire n == 3 else => $abort(\"n\")";
        const string Source = Head + "    public func make(value: ref{a}/i32) -> Holder{origin a} => Holder.init(value)\n" + Tail;
        var error = Assert.Single(DiagnosticCorpus.Check(Source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.DuplicateBinding_Kd), new SourceSpan(Source.LastIndexOf("a} => ", StringComparison.Ordinal), 1)), (error.Code, error.Span!.Value));
        Assert.Equal("'a' is declared again", error.Label);
        var related = Assert.Single(error.Related!);
        Assert.Equal(("declaration", "Origin slot", new SourceSpan(Source.IndexOf("{origin a}", StringComparison.Ordinal) + 8, 1)), (related.Role, related.Label, related.Span!.Value));
        Assert.Empty(DiagnosticCorpus.Check(Head + "    public func make(value: ref{a}/i32) -> Holder{a} => Holder.init(value)\n" + Tail).Diagnostics);
        Assert.Empty(DiagnosticCorpus.Check(Head + "    public func make(value: ref{a}/i32) -> Holder{origin a2}\n        origin a2 == a\n        return Holder.init(value)\n" + Tail).Diagnostics);
    }

    // SPEC 15.3.1, 15.3.2 (R7-E5 b2-set; PLAN G1375): a signature's second declared Origin of one name relates the first, which it repeats; the first
    // relates the container's slot it reuses.
    [Fact]
    public void ARepeatedOriginRelatesTheOneItRepeats()
    {
        const string Source = "struct Holder {origin a}\n    public let item: ref{a}/i32\n\n    public init(item: ref{a}/i32) => self.item = item\n\n" +
            "    public func pair(x: ref/Holder{origin a}, y: ref/Holder{origin a}) -> i32 => 0\n\nlet n = 3\nrequire n == 3 else => $abort(\"n\")";
        var x = Source.IndexOf("Holder{origin a}", StringComparison.Ordinal) + 14;
        var y = Source.LastIndexOf("Holder{origin a}", StringComparison.Ordinal) + 14;
        var slot = Source.IndexOf("{origin a}", StringComparison.Ordinal) + 8;
        var errors = DiagnosticCorpus.Check(Source).Diagnostics;
        Assert.Equal(
            new[] { $"DuplicateBinding_Kd {x} declaration Origin slot {slot}", $"DuplicateBinding_Kd {y} declaration first declaration {x}" },
            errors.OrderBy(static e => e.Span!.Value.Start).Select(static e => $"{e.Code} {e.Span!.Value.Start} {Assert.Single(e.Related!).Role} {e.Related![0].Label} {e.Related![0].Span!.Value.Start}"));
    }

    // SPEC 15.3.1, 15.3.4, 7.2.3 (R7-E5 b2-set; PLAN G1375, DECISIONS BU-298): a set reusing a parameter's name, in the body or in a default
    // before that later parameter, relates the parameter's name, not its function.
    [Theory]
    [InlineData("func f(z: ref/i32) -> i32\n    let c: Cursor{origin z} = Cursor.init(z)\n    return 0\n")]
    [InlineData("func f(a: ref/i32, k: i32 = label w: do\n    let c: Cursor{origin z} = Cursor.init(a)\n    exit to w 0\n, z: ref/i32) -> i32 => k\n")]
    public void AReusedParameterNameRelatesTheParameter(string function)
    {
        var source = "struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n\n" + function + "let n = 3\nrequire n == 3 else => $abort(\"n\")";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.DuplicateBinding_Kd), "z"), (error.Code, source.Substring(error.Span!.Value.Start, error.Span!.Value.Length)));
        var related = Assert.Single(error.Related!);
        Assert.Equal(("declaration", "first declaration", new SourceSpan(source.IndexOf("z:", StringComparison.Ordinal), 1)), (related.Role, related.Label, related.Span!.Value));
    }

    // SPEC 15.3.1, 15.3.4, 7.7.2 (R7-E5 b2-set; PLAN G1375): an omitted capture list declares no name, so a set reusing a captured variable's
    // name relates the variable, whether the body reads it before the set or after.
    [Theory]
    [InlineData("        let j = k\n        let c: Cursor{origin k} = Cursor.init(x)\n        return j\n")]
    [InlineData("        let c: Cursor{origin k} = Cursor.init(x)\n        return k\n")]
    public void AReusedNameOfAnUnwrittenCaptureRelatesTheVariable(string body)
    {
        var source = "struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n\n" +
            "func run(a: ref/i32) -> i32\n    let k = 2\n    let f = func (x: ref/i32) -> i32\n" + body + "    return f(a)\nlet n = 3\nrequire n == 3 else => $abort(\"n\")";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.DuplicateBinding_Kd), "k"), (error.Code, source.Substring(error.Span!.Value.Start, error.Span!.Value.Length)));
        var related = Assert.Single(error.Related!);
        Assert.Equal(("declaration", "first declaration", source.IndexOf("let k", StringComparison.Ordinal)), (related.Role, related.Label, related.Span!.Value.Start));
    }

    // SPEC 15.3.3, 7.3: a Field initializer, a parameter default, a base initializer and an anonymous function in either keep the limit
    // at the qualifier.
    [Theory]
    [InlineData("struct S\n    public var v: i32 = Holder.zero()\n\n    public init() => self.v = 1\n", "Holder")]
    [InlineData("struct S\n    public var v: i32 = Holder.twice(5@ref)\n\n    public init() => self.v = 1\n", "Holder")]
    [InlineData("struct S\n    public var v: i32 = Holder.peek(Holder.init(5@ref)@ref)\n\n    public init() => self.v = 1\n", "Holder")]
    [InlineData(Tag + "struct S\n    public var v: i32 = Tag.add(4)\n\n    public init() => self.v = 1\n", "Tag")]
    [InlineData("struct S\n    public var g: () -> i32 = func () => Holder.zero()\n\n    public init() => ()\n", "Holder")]
    [InlineData("func f(k: i32 = Holder.zero()) -> i32 => k\n", "Holder")]
    [InlineData("func f(n: ref/i32, k: i32 = Holder.twice(n)) -> i32 => k\n", "Holder")]
    [InlineData("func f(h: ref/Holder, k: i32 = Holder.peek(h)) -> i32 => k\n", "Holder")]
    [InlineData("func f(g: () -> i32 = func () => Holder.zero()) -> i32 => g()\n", "Holder")]
    [InlineData("public open struct Named\n    public let k: i32\n\n    protected init(k: i32)\n        self.k = k\n\npublic struct Entry : Named\n    public let number: i32\n\n    public init(number: i32) : base(Holder.zero())\n        self.number = number\n", "Holder")]
    public void AnOpenQualifierSlotOutsideABodyIsOneLocatedLimit(string declarations, string text)
    {
        var source = Helpers + declarations + "let n = 3\nrequire n == 3 else => $abort(\"n\")";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.Unsupported_Kd), source.IndexOf(text + ".", Helpers.Length, StringComparison.Ordinal), text.Length), (error.Code, error.Span!.Value.Start, error.Span!.Value.Length));
    }

    [Fact]
    public void AStaticQualifierSlotDefaultsWithoutAnUnnecessaryRepair()
    {
        const string Source = Helpers + "group G\n    public let v: i32 = Holder.zero()\nrequire G.v == 0 else => $abort(\"static qualifier\")";
        Assert.Empty(DiagnosticCorpus.Check(Source).Diagnostics);
        ScalarEmissionTest.EmitFixture("ReferenceStaticQualifier", Source, string.Empty);
    }

    [Fact]
    public void AStaticQualifierDoesNotExtendATemporaryBorrow()
    {
        const string Source = Helpers + "group G\n    public let v: i32 = Holder.twice(5@ref)\nlet present = 1";
        var record = Assert.Single(DiagnosticCorpus.Check(Source).Diagnostics);
        Assert.Equal("UnsatisfiedOriginRelation_Kd", record.Code);
        Assert.Equal(new SourceSpan(Source.IndexOf("5@ref", StringComparison.Ordinal), 5), record.Span);
        Assert.Equal(DiagnosticCategory.Language, record.Category);
        Assert.Empty(record.Repairs ?? []);
    }

    // SPEC 15.3.3: a set related on a Field's declaration runs, on an instance Field and a group's Field, related to static and to the
    // container's slot, and so does a local declaration in an anonymous function's body inside a Field initializer.
    [Fact]
    public void AQualifierSlotRelatedOnAFieldRuns()
    {
        const string Stored = "struct S\n    public var v: i32 = Holder{static}.zero()\n    public var u: i32 = Holder{static}.zero()\n    public var g: () -> i32 = func () -> i32\n        let t = Holder{static}.zero()\n        return t + 4\n\n    public init() => ()\n";
        const string Slot = "struct T {origin x}\n    public let item: ref{x}/i32\n    public var v: i32 = Holder{x}.zero()\n\n    public init(item: ref{x}/i32) => self.item = item\n";
        const string Static = "group G\n    public let v: i32 = Holder{static}.zero()\n";
        const string Body = "let n = 3\nlet s = S.init()\nlet t = T.init(n@ref)\nlet gv = G.v\nrequire s.v == 0 and s.u == 0 and s.g() == 4 and t.v == 0 and t.item@follow == 3 and gv == 0 else => $abort(\"stored\")";
        ScalarEmissionTest.EmitFixture("OriginQualifierStored", Helpers + Stored + Slot + Static + Body, string.Empty);
    }

    // SPEC 15.3.3: the Field forms that relate a set run for a member whose parameters omit the slot, related to static and to the
    // container's slot.
    [Fact]
    public void AFieldQualifierWhoseParametersOmitTheSlotRuns()
    {
        const string Stored = "struct S\n    public var v: i32 = Tag{static}.add(4)\n    public var u: i32 = Tag{static}.add(5)\n\n    public init() => ()\n";
        const string Slot = "struct T {origin x}\n    public let item: ref{x}/i32\n    public var v: i32 = Tag{x}.add(6)\n\n    public init(item: ref{x}/i32) => self.item = item\n";
        const string Body = "let n = 3\nlet s = S.init()\nlet t = T.init(n@ref)\nrequire s.v == 5 and s.u == 6 and t.v == 7 and t.item@follow == 3 else => $abort(\"stored\")";
        Assert.Empty(DiagnosticCorpus.Check(Tag + Stored + Slot + Body).Diagnostics);
        ScalarEmissionTest.EmitFixture("OriginQualifierStoredArguments", Tag + Stored + Slot + Body, string.Empty);
    }

    // SPEC 15.3.1, 23.1.2: a name that failed as a repeat declares nothing, and a name that resolves to it, in a clause attached to
    // the same declaration, in a later declaration or as `{a}` beside it, rests on its DuplicateBinding_Kd. Resolving the name to
    // the outer declaration it repeats instead reported relations the program never wrote (UnprovenOriginRelation_Kd "requires
    // h.a == static", InvalidOriginBinding_Kd at a Field's clause).
    [Theory]
    [InlineData(Holder + "func run(h: ref/Holder{origin x}, g: ref/Holder{origin y}) -> i32\n    let k: ref/Holder{origin y} = h\n        origin y == x\n    return k.peek()\nlet n = 3\nlet h = Holder.init(n@ref)\nrequire run(h@ref, h@ref) == 3 else => $abort(\"run\")", "y} = h")]
    [InlineData(Holder + "func run(h: ref/Holder{origin x}) -> i32\n    let k: ref/Holder{origin x} = h\n    let j: ref{x}/i32 = k.item\n    return j@follow\n" + RunTail, "x} = h")]
    [InlineData(Holder + "struct Box {origin a}\n    public let item: ref{a}/i32\n\n    public init(item: ref{a}/i32) => self.item = item\n\n    public func make(value: ref{a}/i32) -> Holder{origin a}\n        origin a == a\n        return Holder.init(value)\nlet n = 3\nrequire n == 3 else => $abort(\"n\")", "a}\n        origin a ==")]
    public void ARepeatedOriginRestsItsUsesOnTheDuplicate(string source, string set)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.DuplicateBinding_Kd), new SourceSpan(source.IndexOf(set, StringComparison.Ordinal), 1)), (error.Code, error.Span!.Value));
    }

    // SPEC 23.1.2: a problem that does not rest on the repeated name stays visible beside the repeat, as in the program without the repeat: a
    // relation that a clause and the initializer give whatever the name is, an unresolved Origin name, a slot name the declared Type does not have,
    // and an independent Type mismatch.
    [Theory]
    [InlineData("origin x == static\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "h\n        origin x")]
    [InlineData("origin x == nosuch\n", nameof(DiagnosticCode.MissingOriginBinding_Kd), "nosuch")]
    [InlineData("origin h.b == static\n", nameof(DiagnosticCode.InvalidOriginBinding_Kd), "b == static")]
    [InlineData("origin x == x\n    let m: bool = 3\n", nameof(DiagnosticCode.TypeMismatch_Kd), "3\n    return")]
    public void ARepeatedOriginKeepsIndependentProblems(string clause, string code, string at)
    {
        var source = Holder + "func run(h: ref/Holder{origin x}) -> i32\n    let k: ref/Holder{origin x} = h\n        " + clause + "    return k.peek()\n" + RunTail;
        var output = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal(2, output.Length);
        Assert.Equal((nameof(DiagnosticCode.DuplicateBinding_Kd), source.IndexOf("x} = h", StringComparison.Ordinal)), (output[0].Code, output[0].Span!.Value.Start));
        Assert.Equal((code, source.IndexOf(at, StringComparison.Ordinal)), (output[1].Code, output[1].Span!.Value.Start));
        var written = source.Replace("{origin x} = h", "{origin x2} = h", StringComparison.Ordinal).Replace("        origin x ", "        origin x2 ", StringComparison.Ordinal);
        var alone = Assert.Single(DiagnosticCorpus.Check(written).Diagnostics);
        Assert.Equal((code, written.IndexOf(at, StringComparison.Ordinal)), (alone.Code, alone.Span!.Value.Start));
    }

    // SPEC 15.3.1: a reused set is one DuplicateBinding_Kd at the set in every position that writes one, relating the first declaration.
    [Theory]
    [InlineData(Holder + "func run(h: ref/Holder{origin x}) -> i32\n    let f: (ref/Holder{origin x}) -> i32 = func (g) => g.peek()\n    return f(h)\n" + RunTail, "x}) -> i32 =")]
    [InlineData(Holder + "func run(h: ref/Holder{origin x}) -> i32\n    let k: ref/Holder{origin x} = h\n    return k.peek()\n" + RunTail, "x} = h")]
    [InlineData(Holder + "func run(h: ref/Holder{origin x}) -> i32\n    let t: (ref/Holder{origin x}, i32) = (h, 1)\n    return t.0.peek()\n" + RunTail, "x}, i32")]
    [InlineData(Holder + Slotted + "    public func get(self: ref/Self) -> i32\n        let j = Holder.init(self.item)\n        let k: ref/Holder{origin x} = j@ref\n        return k.peek()\nlet n = 3\nlet s = S.init(n@ref)\nrequire s.get() == 3 else => $abort(\"s\")", "x} = j")]
    [InlineData(Holder + Slotted + "    public func get(self: ref/Self, h: ref/Holder{origin x}) -> i32 => h.peek()\nlet n = 3\nrequire n == 3 else => $abort(\"n\")", "x}) -> i32 => h")]
    [InlineData(Holder + Slotted + "    public func make(self: ref/Self) -> Holder{origin x} => Holder.init(self.item)\nlet n = 3\nrequire n == 3 else => $abort(\"n\")", "x} =>")]
    [InlineData(Holder + "contract Peeks\n    func get(self: ref/Self, h: ref/Holder{origin x}, g: ref/Holder{origin x}) -> i32\nlet n = 3\nrequire n == 3 else => $abort(\"n\")", "x}) -> i32\n")]
    public void AReusedSetIsADuplicateInEveryPosition(string source, string set)
    {
        var start = source.IndexOf(set, StringComparison.Ordinal);
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics, x => x.Code == nameof(DiagnosticCode.DuplicateBinding_Kd) && x.Span!.Value.Start == start);
        Assert.Equal("declaration", Assert.Single(error.Related!).Role);
    }

    // A new set related to the reused one checks clean in each position, and the grouped and Case forms run (native fixture
    // OriginSetRepeatForms).
    [Theory]
    [InlineData(Holder + "func run(h: ref/Holder{origin x}) -> i32\n    let k: ref/Holder{origin x2} = h\n        origin x2 == x\n    return k.peek()\n" + RunTail)]
    [InlineData(Holder + "func run(h: ref/Holder{origin x}) -> i32\n    let t: (ref/Holder{origin x2}, i32) = (h, 1)\n        origin x2 == x\n    return t.0.peek()\n" + RunTail)]
    [InlineData(Holder + "func run(h: ref/Holder{origin x}, g: ref/Holder) -> i32\n    let k: ref/Holder{origin y2} = h\n        origin y2 == x\n    return k.peek()\nlet n = 3\nlet h = Holder.init(n@ref)\nrequire run(h@ref, h@ref) == 3 else => $abort(\"run\")")]
    [InlineData(Holder + Slotted + "    public func get(self: ref/Self) -> i32\n        let j = Holder.init(self.item)\n        let k: ref/Holder{origin x2} = j@ref\n            origin x2 == x\n        return k.peek()\nlet n = 3\nlet s = S.init(n@ref)\nrequire s.get() == 3 else => $abort(\"s\")")]
    [InlineData(Holder + Slotted + "    public func get(self: ref/Self, h: ref/Holder{x}) -> i32\n        return h.peek()\nlet n = 3\nrequire n == 3 else => $abort(\"n\")")]
    [InlineData(Holder + Slotted + "    public func make(self: ref/Self) -> Holder{x}\n        return Holder.init(self.item)\nlet n = 3\nrequire n == 3 else => $abort(\"n\")")]
    [InlineData(Holder + "contract Peeks\n    func get(self: ref/Self, h: ref/Holder{origin x}, g: ref/Holder{x}) -> i32\nlet n = 3\nrequire n == 3 else => $abort(\"n\")")]
    public void ANewRelatedSetChecksCleanInEveryPosition(string source)
    {
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
    }

    [Fact]
    public void TheGroupedAndCaseFormsOfAReusedSetRun()
    {
        const string Source = Holder + "struct S {origin x}\n    public let item: ref{x}/i32\n\n    public init(item: ref{x}/i32) => self.item = item\n\n" +
            "    public func local(self: ref/Self) -> i32\n        let j = Holder.init(self.item)\n        let k: ref/Holder{x} = j@ref\n        return k.peek()\n\n" +
            "    public func lent(self: ref/Self, h: ref/Holder{x}) -> i32 => h.peek()\n\n" +
            "    public func make(self: ref/Self) -> Holder{x} => Holder.init(self.item)\n\n" +
            "    public func pair(self: ref/Self) -> i32\n        let t: ((Holder{x}), i32) = (Holder.init(self.item), 1)\n        return t.0.peek() + t.1\n" +
            "enum E {origin x}\n    Has(Holder{x})\n    Empty\nenum F {origin x}\n    Has(Holder{x})\n    Empty\n" +
            "struct W {origin x}\n    public let item: ref{x}/i32\n    public let h: Holder{x}\n\n    public init(item: ref{x}/i32)\n        self.item = item\n        self.h = Holder.init(item)\n" +
            "let n = 3\nlet s = S.init(n@ref)\nlet j = Holder.init(n@ref)\nlet e = E.Has(Holder.init(n@ref))\nlet f = F.Has(Holder.init(n@ref))\nlet w = W.init(n@ref)\n" +
            "let r = match e\n    .Has(let k) => k.peek()\n    .Empty => 0\nlet q = match f\n    .Has(let k) => k.peek()\n    .Empty => 0\n" +
            "require s.local() == 3 and s.lent(j@ref) == 3 and s.make().peek() == 3 and s.pair() == 4 and r == 3 and q == 3 and w.h.peek() == 3 else => $abort(\"forms\")";
        ScalarEmissionTest.EmitFixture("OriginSetRepeatForms", Source, string.Empty);
    }

    // The counterparts run: a set related by a clause and a slot that a clause relates to static.
    [Theory]
    [InlineData("Related", Holder + "func run(h: ref/Holder{origin x}) -> i32\n    let viaMethod = h.peek()\n    let d2 = Holder{x}.peek(h)\n    return viaMethod + d2\nlet n = 3\nlet h = Holder.init(n@ref)\nrequire run(h@ref) == 6 else => $abort(\"run\")")]
    [InlineData("Local", Helpers + "let n = 3\nlet h = Holder.init(n@ref)\nlet e = Holder{h.a}.peek(h@ref)\nlet z = Holder{static}.zero()\nrequire e == 3 and z == 0 else => $abort(\"local\")")]
    public void ARelatedOrLentQualifierSlotRuns(string name, string source)
        => ScalarEmissionTest.EmitFixture("OriginQualifier" + name, source, string.Empty);

    // The written generic and Slice forms run: a receiver call, a Slice set related to the value's slot, generic Type,
    // generic member and nested sets related to a parameter's Origin, a borrow named by a local, and static.
    [Fact]
    public void ARelatedGenericOrSliceQualifierSlotRuns()
    {
        const string Related = "func related(v: ref{origin x}/i32) -> i32\n    let u = View<i32>{x}.twice(v)\n    let g = Pin{x}.first(v)\n    let o = Outer<i32>.Inner{x}.twice(v)\n    return u + g + o\n";
        const string Body = Viewed + "let a = view.contains(2@ref)\nlet c = Slice<i32>{view.source}.contains(view, 2@ref)\nlet n = 3\nlet r = n@ref\nlet w = View<i32>{r}.twice(r)\nlet z = View<i32>{static}.zero()\nrequire a and c and w == 6 and z == 0 and related(n@ref) == 17 else => $abort(\"generic\")";
        ScalarEmissionTest.EmitFixture("OriginQualifierGeneric", View + Pin + Outer + Related + Body, string.Empty);
    }

    // SPEC 15.3.1: like a value, an Origin that a local declares is visible only to the declarations after it, so a
    // function's is not a repeat of a later top-level local's of the same name (it was a DuplicateBinding_Kd on the
    // function's); an earlier local's still is.
    [Fact]
    public void ALaterLocalSetIsNotARepeat()
    {
        const string Run = "func run(h: ref/Holder) -> i32\n    let d: ref/Holder{origin p} = h\n    return d.peek()\n";
        const string Body = "let n = 3\nlet h = Holder.init(n@ref)\nlet e: ref/Holder{origin p} = h@ref\nrequire run(h@ref) == 3 and e.peek() == 3 else => $abort(\"run\")";
        Assert.Empty(DiagnosticCorpus.Check(Holder + Run + Body).Diagnostics);
        const string Repeated = Holder + "let n = 3\nlet h = Holder.init(n@ref)\nlet e: ref/Holder{origin p} = h@ref\nlet f: ref/Holder{origin p} = h@ref\nrequire e.peek() == f.peek() else => $abort(\"run\")";
        var error = Assert.Single(DiagnosticCorpus.Check(Repeated).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.DuplicateBinding_Kd), Repeated.LastIndexOf("p} =", StringComparison.Ordinal)), (error.Code, error.Span!.Value.Start));
        Assert.Equal(Repeated.IndexOf("p} =", StringComparison.Ordinal), Assert.Single(error.Related!).Span!.Value.Start);
    }

    [Fact]
    public void ACallThroughTheRequirementStaysSupported()
    {
        const string Source = "func order<T>(a: ref/T, b: ref/T) -> i32\n    T is Comparable\n    return T.compare(a, b)\nlet x = 1\nlet y = 2\nrequire order(x@ref, y@ref) < 0 else => $abort(\"order\")";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
    }
}
