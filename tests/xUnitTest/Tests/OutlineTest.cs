// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Csp;
using Xunit;

namespace XunitTest;

/// <summary>What the texts of a project say without a check (<see cref="Outline"/>, <see cref="WrittenProject"/>; settled design 5.8): each fact of an entry by itself,
/// then over the stored programs beside the tree and the names of edits. All states are in memory.</summary>
public sealed class OutlineTest
{
    private const string Two = "struct Box<T>\n    T.Item is Copy\n    let a: T\n";

    private static readonly string Folder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "kimi-outline", "App"));

    // A document's declarations with their members. A row: lines, name (`@` where it needs the document, `?` where none decides), marks, | comment | Attributes | signature
    // {clauses}. `+2`: two declarations inside that are not listed, or two more lines.
    [Theory]
    [InlineData("/// Far.\n#if windows\n/// F's.\nfunc f() => ()\n/// Nobody's.\n\nfunc g() => ()\n    /// Deeper.\nfunc h() => ()", "2-4 f document-local | F's. | func f()", "5-7 g document-local | Nobody's. | func g()", "9 h document-local | func h()")] // SPEC 2.3.
    [InlineData("func f() => 1\n#if linux\nfunc f() => 2\nfunc g() => 3", "1 ? f() document-local | func f()", "2-3 ? f() document-local excluded by #if linux 2 | func f()", "4 g document-local | func g()")]
    [InlineData("#switch\n    #case linux\n        func f() => 1\n    #case windowz\n        func g() => 2\n    #case _\n        func h() => 3", "3 f document-local excluded by #case linux 2! | func f()", "5 g document-local excluded by #case windowz 4! | func g()", "7 h document-local excluded by #case _ 6! | func h()")]
    [InlineData("#switch\n    #case windows\n        func f() => 1\n    #case _\n        func h() => 3", "3 f document-local | func f()", "5 h document-local excluded by #case _ 4 | func h()")]
    [InlineData("#switch\n    #case linux\n        func f() => 1", "3 f document-local excluded by #case linux 2! | func f()")] // No arm is True: its own Condition is False.
    [InlineData("#switch\n    func f() => 1\n    #case _\n        func g() => 1", "2 f document-local guessed | func f()", "4 g document-local excluded by #case _ 3! | func g()")]
    [InlineData("#if (os == \"linux\" and\n    debug)\nfunc f() => 1", "1-3 f document-local excluded by #if (os == \"linux\" and debug) 1 | func f()")]
    [InlineData("// Nothing.\n")]
    [InlineData("")]
    [InlineData("\uFEFFfunc f() => ()", "1 f document-local | func f()")]
    [InlineData("struct S\n    let a: i32 = 1\nstruct T\n    init() => ()\nstruct U\nenum E\n    R", "1-2 S private no-init | struct S", "2 S.a private | let a: i32 = 1", "3-4 T private | struct T", "4 T.init private | init()", "5 U private no-init | struct U", "6-7 E private | enum E", "7 E.R | R")] // SPEC 6.3.6.
    [InlineData("struct S\n    let a: i32 = 1\nstruct S\n    init() => ()", "1-2 ? S private | struct S", "2 S.a private | let a: i32 = 1", "3-4 ? S private | struct S", "4 S.init private | init()")] // The other part has it (SPEC 6.1.2).
    [InlineData("#if not linux\nstruct S\n    let a: i32 = 1\n#if linux\nstruct S\n    init() => ()", "1-3 ? S private no-init | struct S", "3 S.a private | let a: i32 = 1", "4-6 ? S private excluded by #if linux 4 | struct S", "6 S.init private excluded by #if linux 4 | init()")] // An excluded one is no part.
    [InlineData("struct S<T>\n    let a: i32 = 1\nstruct S<A, B>\n    init() => ()", "1-2 S<T> private no-init | struct S<T>", "2 S.a private | let a: i32 = 1", "3-4 S<A, B> private | struct S<A, B>", "4 S.init private | init()")] // Two Types.
    [InlineData("enum E\n    /// r's\n    Red\n    Green(i32, string)\n    public func f(self) => ()", "1-5 E private | enum E", "2-3 E.Red | r's | Red", "4 E.Green | Green(i32, string)", "5 E.f | public func f(self)")]
    [InlineData("struct S<T>\n    Self is Stream when T is Copy\n        associate Item is T\n    Self is Show when T is Equatable\n        associate Item is i32", "1-5 S private no-init | struct S<T> {Self is Stream when T is Copy; Self is Show when T is Equatable}", "3 ? S<T>.Item under Self is Stream when T is Copy | associate Item is T", "5 ? S<T>.Item under Self is Show when T is Equatable | associate Item is i32")] // SPEC 8.8.1.
    [InlineData("struct S\n    public var x: i32\n        get\n        private set", "1-4 S private no-init | struct S", "2-4 S.x | public var x: i32 {get; private set}")]
    [InlineData("struct S\n    #Test private func f(\n        self,\n        x: i32\n    ) -> i32 => 1\n    #Test\n    func g() => ()", "1-7 S private no-init | struct S", "2-5 S.f | #Test | private func f(/    self,/    x: i32/) -> i32", "6-7 S.g private | #Test | func g()")]
    [InlineData("struct S\n    private #Test func f() => ()", "1-2 S private no-init | struct S", "2 S.f private | func f()")] // An Error, and its word all the same.
    [InlineData("struct S\n    private #Test func privateKey() => ()", "1-2 S private no-init | struct S", "2 S.privateKey private | func privateKey()")]
    [InlineData("group G\n    public let table: [2 of i32] = [\n        1,\n        2,\n    ]\n    func f(\n        a: i32,\n    ) => ()", "1-8 G private | group G", "2-5 G.table | public let table: [2 of i32] = [+3", "6-8 G.f private | func f(/    a: i32,/)")]
    [InlineData("struct S<T>\n    Self is Show when T is Equatable\n        func show(self)\n            func inner() => 1\n            g()", "1-5 S private no-init | struct S<T> {Self is Show when T is Equatable}", "3-5 S.show private under Self is Show when T is Equatable +1 | func show(self)")]
    [InlineData("pubic func total(x: i32) => 1\nfunc total(x: i64) => 2\nfunc g(x: i32) => 1", "2 total(i64) document-local | func total(x: i64)", "3 g document-local | func g(x: i32)")] // The unread one may be a total.
    [InlineData("contract C\n    property x: i32 has get\n    func f<T>(self, x: T)\n        T.Item is Copy\n        effect confined", "1-5 C private | contract C", "2 C.x | property x: i32 has get", "3-5 C.f | func f<T>(self, x: T) {T.Item is Copy; effect confined}")]
    [InlineData("group G\n    func Total() => 1\n    func total() => 2\n    func f(a: i32) => ()\n    func f(a: i64) => ()", "1-5 G private | group G", "2 G.Total private | func Total()", "3 G.total private | func total()", "4 G.f(i32) private | func f(a: i32)", "5 G.f(i64) private | func f(a: i64)")]
    [InlineData("group G\n    struct S\n        let a: i32\n        func f() => ()\n    group H\n        func g() => ()", "1-6 G private | group G", "2-4 G.S private +2 | struct S", "5-6 G.H private +1 | group H")]
    [InlineData("func f() => (\nfunc g(x i32) => ()\n    1\nfunc h() => 3\nvar", "1 f document-local | func f()", "2 g document-local guessed | func g(x i32)", "4 h document-local | func h()")]
    [InlineData("func f(a: i32, b) => 1\nfunc h() => 3", "1 f document-local guessed | func f(a: i32, b)", "2 h document-local | func h()")]
    [InlineData("func f() -> i32 {\n    let a = 1\n    return a\n}\nfunc g() => 1", "1-4 f document-local guessed | func f() -> i32 {+3", "5 g document-local | func g()")] // In braces the body is read as a part of the header.
    [InlineData("rootgroup A.B\n    internal func f() => ()\npublic alias T = A.B", "1-2 A.B | rootgroup A.B", "2 A.B.f | internal func f()", "3 T | public alias T = A.B")]
    [InlineData("open struct S\n    protected internal func f() => ()", "1-2 S private no-init | open struct S", "2 S.f | protected internal func f()")]
    public void AnEntrySaysWhatItsTextSays(string text, params string[] expected)
    {
        var (_, place) = Of(text);
        Assert.Equal(expected, Rows(new(place, OutlineDetail.Normal, null)));
    }

    // How much is told: minimal has no comment, normal the first line of each and one level less than full, which has all of them.
    [Fact]
    public void DetailSaysHowMuchIsTold()
    {
        const string text = "/// One.\n///\n///   Two.\ngroup G\n    /// S's.\n    struct S\n        let a: i32 = 0";
        var (_, place) = Of(text);
        Assert.Equal(["1-7 G private | group G", "5-7 G.S private +1 | struct S"], Rows(new(place, OutlineDetail.Minimal, null)));
        Assert.Equal(["1-7 G private | One.+2 | group G", "5-7 G.S private +1 | S's. | struct S"], Rows(new(place, OutlineDetail.Normal, null)));
        Assert.Equal(["1-7 G private | One.//  Two. | group G", "5-7 G.S private no-init | S's. | struct S", "7 G.S.a private | let a: i32 = 0"], Rows(new(place, OutlineDetail.Full, null)));
    }

    // A local function has an entry at the level on which it stands, under the premise of what is around it.
    [Fact]
    public void ALocalFunctionStandsUnderItsPremise()
    {
        var (_, place) = Of("struct S<T>\n    Self is Show when T is Equatable\n        func show(self)\n            func inner() => 1\n            g()");
        Assert.Equal("4 S.show.inner under Self is Show when T is Equatable | func inner()", Rows(new(place, OutlineDetail.Full, null)).Last());
    }

    // Every source of the project with its outermost declarations, those of the tests marked, and what could not be read; a container in three documents is three entries, each
    // with its own clauses and the name that means it.
    [Fact]
    public void TheProjectHasItsSources()
    {
        var project = Project("TestSources={\"../far.kimi\" \"t.kimi\"}", ("a.kimi", Two), ("b.kimi", "struct Box<T>\n    let b: T\n"), ("c.kimi", "struct Box<T>\n    let c: T\nfunc ("), ("d.kimi", "?"), ("e.kimi", "!"), ("t.kimi", "func works() => ()\n"), ("../far.kimi", "func far() => ()\n"));
        var (failure, place) = project.Find(null, null);
        Assert.Null(failure);
        Assert.Equal(
            [
                "a.kimi: 1", "1-3 @Box private +1 | struct Box<T> {T.Item is Copy}", "b.kimi: 1", "1-2 @Box private +1 | struct Box<T>", "c.kimi: 1 errors", "1-2 @Box private +1 | struct Box<T>", "d.kimi: NotUtf8", "e.kimi: NotRead",
                "t.kimi: 1 tests", "1 works document-local | func works()", "far.kimi: 1 tests", "1 far document-local | func far()",
            ],
            Rows(new(place!, OutlineDetail.Normal, null)));
        (failure, _) = project.Find(null, "Box");
        Assert.Equal((EditReason.SeveralDeclarations, 3), (failure!.Reason, failure.Places!.Length));
        Assert.Equal("2 Box.b private | let b: T", Assert.Single(Rows(Outline(project, "b.kimi", "Box", null)).Skip(1)));
    }

    // A Name is looked for at every level of the place, by its letters as they are.
    [Theory]
    [InlineData(null, null, "Tot", 7, "2-4 G.Total private +2 | struct Total")]
    [InlineData(null, null, "tot", 7, "3 G.Total.total private | let total: i32")]
    [InlineData(null, null, "nix", 7)]
    [InlineData("a.kimi", null, "ot", 5, "2-4 G.Total private +2 | struct Total", "3 G.Total.total private | let total: i32", "4 G.Total.other private | let other: i32")]
    [InlineData("a.kimi", "G.Total", "o", 3, "2-4 G.Total private +2 | struct Total", "3 G.Total.total private | let total: i32", "4 G.Total.other private | let other: i32")]
    [InlineData(null, null, "B.C", 7, "5 B.C | rootgroup B.C")]
    [InlineData("b.kimi", null, "f", 1, "1 f document-local guessed | func f(a)")]
    public void ANameIsLookedForAtEveryLevel(string? document, string? declaration, string name, int searched, params string[] expected)
    {
        var project = Project(string.Empty, ("a.kimi", "group G\n    struct Total\n        let total: i32\n        let other: i32\nrootgroup B.C\n"), ("b.kimi", "func f(a) => 1\n"), ("c.kimi", "?"), ("d.kimi", "func far() => ()"));
        var outline = Outline(project, document, declaration, name);
        Assert.Equal(searched, outline.Searched);
        Assert.Equal(expected, Rows(outline));
    }

    // The lines of a place are whole, and what of them is excluded is said with its directive.
    [Theory]
    [InlineData("p.kimi", null, "Whole", null, 1, "A|B|#if linux|func f()|    g()||func h()", "4-5 by #if linux 3")]
    [InlineData("p.kimi", "f", "Whole", null, 3, "#if linux|func f()|    g()", "4-5 by #if linux 3")]
    [InlineData("p.kimi", "f", "Signature", null, 4, "func f()", "4-5 by #if linux 3")]
    [InlineData("p.kimi", "f", "Body", null, 5, "    g()", "4-5 by #if linux 3")]
    [InlineData("p.kimi", null, "Whole", "B\n#if", 2, "B|#if linux", "")]
    [InlineData("p.kimi", "f", "Body", "g", 5, "    g()", "4-5 by #if linux 3")]
    [InlineData("p.kimi", "h", "Whole", null, 7, "func h()", "")]
    public void TheTextOfAPlaceIsItsWholeLines(string document, string? declaration, string part, string? quotation, int line, string lines, string excluded)
    {
        var (project, _) = Of("A\nB\n#if linux\nfunc f()\n    g()\n\nfunc h()\n");
        var (failure, place) = project.Find(At(document), declaration);
        Assert.Null(failure);
        (failure, var text) = place!.Module.Text(place, Enum.Parse<DeclarationPart>(part), quotation);
        Assert.Null(failure);
        Assert.Equal((line, lines), (text!.Line, string.Join('|', text.Lines)));
        Assert.Equal(excluded, string.Join("; ", text.Excluded.Select(static x => $"{x.Line}-{x.EndLine} by {x.By.Directive} {x.By.Line}")));
    }

    // Without the values of the Conditions, which a target gives, no word is said of what they exclude.
    [Fact]
    public void WithoutATargetNothingIsSaidToBeExcluded()
    {
        var project = Project("Targets={}", ("a.kimi", "#if linux\nfunc f() => 1\n"));
        Assert.False(project.Own.KnowsConditions);
        Assert.Equal(["1-2 f document-local | func f()"], Rows(Outline(project, "a.kimi", null, null)));
        Assert.Equal(EditReason.ProjectNotLoaded, Project("Targets={", ("a.kimi", string.Empty)).Unknown);
        Assert.Equal(EditReason.ConfigurationRefused, Project("TestSources={\"t.kimi\" \"t.kimi\"}", ("a.kimi", string.Empty)).Unknown);
    }

    // A long signature is shown whole, of a variable the first line and of a long comment as much as an entry may have, and the rest is counted.
    [Fact]
    public void WhatIsTooLongIsCounted()
    {
        var comment = string.Concat(Enumerable.Range(0, 200).Select(static i => $"/// Line {i:000} of a comment that says a lot of a function.\n"));
        var (_, place) = Of($"{comment}func f(\n{string.Concat(Enumerable.Range(0, 8).Select(static i => $"    a{i}: i32,\n"))}) => ()\ngroup G\n    let table: [900 of i32] = [\n{string.Concat(Enumerable.Repeat("        1, 2, 3, 4, 5, 6, 7, 8, 9,\n", 300))}    ]\n    let text: string = \"{new string('t', 3_000)}\"\n");
        var (f, table) = (new Outline(place, OutlineDetail.Full, null)[0], new Outline(place, OutlineDetail.Full, null)[2]);
        Assert.Equal(10, f.Signature!.Split('\n').Length);
        Assert.Null(f.SignatureLinesLeftOut);
        Assert.Equal(200, f.Comment!.Split('\n').Length + f.CommentLinesLeftOut);
        Assert.InRange(f.Comment.Length, 5_900, 6_000);
        Assert.Equal(302, table.Signature!.Split('\n').Length + table.SignatureLinesLeftOut);
        Assert.Equal("let table: [900 of i32] = [", table.Signature);
        Assert.InRange(new Outline(place, OutlineDetail.Full, null)[3].Signature!.Length, 900, 1_000);
        Assert.Equal(199, new Outline(place, OutlineDetail.Normal, null)[0].CommentLinesLeftOut);
    }

    // Over every eighth stored program, and one that has an entry of each kind whichever those are; the other ones by AllStoredPrograms.
    [Fact]
    public void StoredProgramsAreOutlined() => Sweep(8);

    [Fact(Explicit = true)]
    public void AllStoredPrograms() => Sweep(1);

    // The entries of a text are the named records of it, in their order, and hold the tree's names; one is excluded where the tree of the same target does not hold its node. The
    // name of an entry means this declaration and no other, for a question and for an edit; an entry without one has a twin that is written alike.
    private static void Sweep(int step)
    {
        const string EachKind = "struct S<T>\n    Self is Stream when T is Copy\n        associate Item is T\n    Self is Show when T is Equatable\n        associate Item is i32\n#if linux\nfunc f() => 1\n";
        var (programs, counts) = (WrittenDeclarationsTest.Programs().Where((_, i) => i % step == 0).Append((Name: "each kind", Source: EachKind)).ToArray(), new int[4]);
        var differences = programs.AsParallel().SelectMany(x => Differences(x.Source, counts).Select(y => $"{x.Name}: {y}")).Order(StringComparer.Ordinal).ToArray();
        TestContext.Current.SendDiagnosticMessage($"{programs.Length} programs: {string.Join(", ", new[] { "entries", "without a name", "excluded", "with a premise" }.Zip(counts))}");
        Assert.True(differences.Length == 0, $"{differences.Length}\n{string.Join('\n', differences.Take(40))}");
        Assert.True(counts[0] > 4_000 / step && Array.TrueForAll(counts, static x => x > 0), string.Join(", ", counts));
    }

    private static List<string> Differences(string source, int[] counts)
    {
        var differences = new List<string>();
        var (session, state) = Close(At("p.kimi"), new() { [At("p.kimi")] = source });
        var project = session.Written(state, TargetProfile.Windows.Target, false, CancellationToken.None);
        var outline = new Outline(project.Find(null, null).Place!, OutlineDetail.Full, null);
        var text = state.StateOf(state.Input)!.Content!.Text!;
        var written = WrittenDeclarations.Of(Kimigayo.CreateSilent(), new(string.Empty, text)).Items.Where(static x => x.Name.Length != 0).ToArray();
        Check(outline.Count == written.Length + 1 && outline[0].Declarations == written.Count(x => !written.Any(y => y != x && y.Start <= x.Start && x.End <= y.End)), $"{outline.Count - 1} entries for {written.Length} declarations");

        // The tree of a check with the same values: what stands in it, and what only its source slots hold.
        var compilation = new Compilation(Kimigayo.CreateSilent(), new Project(Kimigayo.CreateSilent()));
        Assert.True(compilation.Prepare(TargetProfile.Windows.Target));
        compilation.Kotonoha.AddSource(new("p.kimi", text));
        var selected = KotoTree.Walk(compilation.Kotonoha.RootKoto).ToHashSet(ReferenceEqualityComparer.Instance);
        var nodes = KotoTree.WalkWithSource(compilation.Kotonoha.RootKoto).Where(static x => x is not DeclarationContainerKoto).Select(x => (Node: x, Name: WrittenDeclarationsTest.NameOf(text, x))).Where(static x => x.Name is not null).ToLookup(static x => x.Name!.Value.Start, static x => x.Node);
        for (var i = 0; i < written.Length; i++)
        {
            var (entry, record) = (outline[i + 1], written[i]);
            var called = $"{text.Substring(record.Name.Start, record.Name.Length)} at {record.Header}";
            Interlocked.Increment(ref counts[0]);
            Check((entry.SignatureLinesLeftOut is null ? Same(entry.Signature!, text[record.Header..record.SignatureEnd]) : text[record.Header..].StartsWith(entry.Signature!, StringComparison.Ordinal)) && (entry.Clauses?.Length ?? 0) == record.Clauses.Length && (entry.Attributes?.Length ?? 0) == record.Attributes.Length && entry.Comment is null == (record.Comment.Length == 0), $"{called}: another text");
            Check(record.Clauses.Zip(entry.Clauses ?? []).All(x => Same(x.Second, text[x.First.Start..x.First.End])), $"{called}: another clause");
            if (nodes[record.Name.Start].FirstOrDefault() is { } node)
            {
                _ = entry.Excluded is null ? 0 : Interlocked.Increment(ref counts[2]);
                Check(entry.Excluded is null == selected.Contains(node), $"{called}: {(entry.Excluded is null ? "not " : string.Empty)}excluded");

                // The head of the conditional block that holds the node, selected or not.
                var head = node;
                for (; head is not null && head is not DeclarationContainerKoto && head.Akind != KotoKind.ConditionalConformance; head = head.Parent)
                {
                }

                var premise = head is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance } block ? text[block.Span.Start..block.Operands[1].Span.End] : null;
                _ = entry.Premise is null ? 0 : Interlocked.Increment(ref counts[3]);
                Check(entry.Excluded is not null || (premise is null ? entry.Premise is null : entry.Premise is not null && Same($"{entry.Premise}", premise)), $"{called}: under {entry.Premise}");
            }

            if (entry.Declaration is null)
            {
                Interlocked.Increment(ref counts[1]);
                Check(Enumerable.Range(1, written.Length).Any(x => x != i + 1 && outline[x] is var other && other.Path == entry.Path && other.Declaration is null), $"{called}: no name for it alone");
                continue;
            }

            // A question and an edit mean it.
            var (failure, place) = project.Find(entry.Document is null ? null : At("p.kimi"), entry.Declaration);
            Check(place?.Declaration!.Written.Header == record.Header, $"{called}: {entry.Declaration} means {failure?.Reason.ToString() ?? place!.Declaration!.Called}");
            var (changes, _) = session.Prepare(state, [new DocumentEdit.Declared(state.Input, entry.Declaration, DeclarationPart.Signature, null, "x")]);
            Check(changes.Failures is [{ Reason: EditReason.EndUnsure or EditReason.PartGuessed, Places: [var shown] }] || (changes.Changes is [{ Edits: [var edit] }] && edit.Start == record.Header && edit.End == record.SignatureEnd), $"{called}: an edit of {entry.Declaration} means another");
        }

        return differences;

        void Check(bool holds, string difference)
        {
            if (!holds)
            {
                differences.Add(difference);
            }
        }

        static bool Same(string shown, string text)
        {
            var (one, other) = (Words(shown), Words(text));
            return one == other || (shown.Length > 900 && other.StartsWith(one[..800], StringComparison.Ordinal));
        }

        static string Words(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static IEnumerable<string> Rows(Outline outline) => Enumerable.Range(0, outline.Count).Select(x => Row(outline[x]));

    private static string Row(OutlineEntry x)
    {
        if (x.Line is null)
        {
            return $"{Path.GetFileName(x.File)}: " + string.Join(' ', new[] { x.Declarations?.ToString(), x.Unread?.ToString(), x.SyntaxErrors is null ? null : "errors", x.ForTests is null ? null : "tests" }.Where(static y => y is not null));
        }

        var marks = new[]
        {
            x.Access,
            x.Premise is null ? null : $"under {x.Premise}",
            x.Inside is null ? null : $"+{x.Inside}",
            x.NoInit is null ? null : "no-init",
            x.Excluded is null ? null : $"excluded by {x.Excluded.Directive} {x.Excluded.Line}{(x.Excluded.InError is null ? string.Empty : "!")}",
            x.Guessed is null ? null : "guessed",
        };
        var texts = new[] { x.Comment + (x.CommentLinesLeftOut is null ? string.Empty : $"+{x.CommentLinesLeftOut}"), string.Join(' ', x.Attributes ?? []), x.Signature + (x.SignatureLinesLeftOut is null ? string.Empty : $"+{x.SignatureLinesLeftOut}") + (x.Clauses is null ? string.Empty : $" {{{string.Join("; ", x.Clauses)}}}") };
        return string.Join(" | ", texts.Where(static y => y.Length != 0).Prepend(string.Join(' ', marks.Where(static y => y is not null).Prepend($"{(x.Line == x.EndLine ? $"{x.Line}" : $"{x.Line}-{x.EndLine}")} {(x.Document is null ? string.Empty : "@")}{x.Declaration ?? "? " + x.Path}")))).Replace('\n', '/');
    }

    private static Outline Outline(WrittenProject project, string? document, string? declaration, string? name)
    {
        var (failure, place) = project.Find(document is null ? null : At(document), declaration);
        Assert.Null(failure);
        return new(place!, OutlineDetail.Normal, name);
    }

    private static SourceIdentity At(string file) => SourceIdentity.FromPath(Path.GetFullPath(Path.Combine(Folder, file)));

    private static (WrittenProject Project, WrittenPlace Place) Of(string text)
    {
        var (session, state) = Close(At("p.kimi"), new() { [At("p.kimi")] = text });
        var project = session.Written(state, TargetProfile.Windows.Target, false, CancellationToken.None);
        return (project, project.Find(At("p.kimi"), null).Place!);
    }

    private static WrittenProject Project(string settings, params (string File, string Text)[] sources)
    {
        var (session, state) = Close(At("App.kimiproj"), new(sources.Select(static x => KeyValuePair.Create(At(x.File), x.Text))) { [At("App.kimiproj")] = $"OutputKind=\"Library\" {(settings.StartsWith("Targets", StringComparison.Ordinal) ? string.Empty : $"Targets={{\"{TargetProfile.Windows.Target}\"}} ")}{settings}" });
        return session.Written(state, settings.StartsWith("Targets", StringComparison.Ordinal) ? string.Empty : TargetProfile.Windows.Target, false, CancellationToken.None);
    }

    // "?" is a document that is no UTF-8, "!" one that cannot be read.
    private static (Session Session, Snapshot State) Close(SourceIdentity input, Dictionary<SourceIdentity, string> files) => DeclarationPlacesTest.Close(input, files);
}
