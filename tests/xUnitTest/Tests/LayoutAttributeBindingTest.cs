// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public partial class LayoutAttributeBindingTest
{
    [Theory]
    [InlineData("#Layout(\"bad\")\nstruct S", "InvalidLayoutAttribute_Kd")]
    [InlineData("#Layout(\"Kimigayo\")\n#Layout(\"Kimigayo\")\nstruct S", "InvalidLayoutAttribute_Kd")]
    [InlineData("#Layout(\"C\")\nstruct S\n    var x: i32\n#Layout(\"Kimigayo\")\nstruct S", "ConflictingLayout_Kd")]
    public void FailedLayoutSpecificationsInvalidateThroughTheirAttribute(string source, string code)
    {
        foreach (var testBuild in new[] { false, true })
        {
            var c = CompilationTestHelper.ParseSuccess(source);
            c.IsTestBuild = testBuild;
            var type = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
            for (var pass = 0; pass < 2; pass++)
            {
                Assert.False(c.Bind().IsComplete);
                Assert.Equal(BindingState.Invalid, type.StateOf());
                Assert.Equal(BindingRequirement.None, type.FailureOf());
                var marker = Assert.IsType<AttributeKoto>(c.SyntaxOf(Assert.Single(c.Binding.FailureCauses(type)!).Subject));
                Assert.Equal(BindingState.Invalid, marker.StateOf());
                Assert.False(type.SymbolOf()!.Adt!.IsCLayout);
                var error = Assert.Single(CompilationTestHelper.BindingErrors(c));
                Assert.Equal(code, error.Code);
                Assert.Equal(marker.Span, error.Span);
            }
        }
    }

    // SPEC 6.7.1, 23.1.2: a C-layout struct whose stored Fields lie in two fragments fails the split requirement, independent of a syntax
    // error in the split Field's initializer (fixing either leaves the other), so both are reported: the Field's own record, held before
    // its frame read the initializer's recovery, does not rest on it (PLAN G1141's q1a); the struct rests on the split Field with no
    // record of its own (rule W; G1141-in B1, DECISIONS Q13 class 4: InvalidTypeFormation_Kd at `struct P` -1 in q1a and r1). Twins:
    // the split alone (r1) and the syntax error alone (q1d).
    [Theory]
    [InlineData("q1a", "#Layout(\"C\")\nstruct P\n    var a: i32 = 0\n\nstruct P\n    var b: i32 = 1 +\n\nfunc use(p: P) -> i32 => 0\n\npublic func main() => ()\n", "SplitCLayoutStorage_Kd: var b: i32 = 1 + | MissingSyntax_Kd: var b: i32 = 1 +")]
    [InlineData("r1", "#Layout(\"C\")\nstruct P\n    var a: i32 = 0\n\nstruct P\n    var b: i32 = 0\n\nfunc use(p: P) -> i32 => 0\n\npublic func main() => ()\n", "SplitCLayoutStorage_Kd: var b: i32 = 0")]
    [InlineData("q1d", "#Layout(\"C\")\nstruct P\n    var a: i32 = 0\n    var b: i32 = 1 +\n\nfunc use(p: P) -> i32 => 0\n\npublic func main() => ()\n", "MissingSyntax_Kd: var b: i32 = 1 +")]
    public void ASplitCLayoutStructIsReportedBesideItsFieldsSyntaxError(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 6.7.1, 23.1.2: fragments that specify different modes conflict, independently of a fragment's second Layout and of a Layout
    // without a string, and each is reported, the conflict too where its specification also repeats its fragment's Layout. Twins: equal
    // modes keep the repetition and the operand alone (q2w); one Layout per fragment keeps the conflict alone (q2u). The split check under
    // the conflict reads the C mode, and its records rest on it (`...`).
    [Theory]
    [InlineData("q2v", "#Layout(\"Kimigayo\")\nstruct P\n    var a: i32 = 0\n\n#Layout(\"C\")\n#Layout(1)\nstruct P\n    var b: i32 = 0\n\npublic func main() => ()\n", "ConflictingLayout_Kd: #Layout(\"C\") | InvalidLayoutAttribute_Kd: #Layout(\"C\") | InvalidLayoutAttribute_Kd: #Layout(1) | ...")]
    [InlineData("q2w", "#Layout(\"Kimigayo\")\nstruct P\n    var a: i32 = 0\n\n#Layout(\"Kimigayo\")\n#Layout(1)\nstruct P\n    var b: i32 = 0\n\npublic func main() => ()\n", "InvalidLayoutAttribute_Kd: #Layout(\"Kimigayo\") | InvalidLayoutAttribute_Kd: #Layout(1)")]
    [InlineData("q2u", "#Layout(\"C\")\nstruct P\n    var a: i32 = 0\n\n#Layout(\"Kimigayo\")\nstruct P\n    var b: i32 = 0\n\npublic func main() => ()\n", "ConflictingLayout_Kd: #Layout(\"Kimigayo\")")]
    public void ALayoutConflictIsReportedBesideARepeatedLayout(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // A conflicting Layout invalidates its target through its Attribute (InvalidateAttributeTarget) beside a failed Origin clause, which
    // fails only itself (SPEC 15.3.3, 23.1.2; H11b-0 B1): the struct holds no failure of its own and rests on the conflicting Attribute,
    // both records stay, and removing the conflicting Attribute leaves the Origin record alone.
    [Fact]
    public void ALayoutConflictBesideAFailedOriginClauseKeepsBothRecords()
    {
        var c = CompilationTestHelper.ParseSuccess("#Layout(\"C\")\nstruct S {origin a}\n    missing outlives a\n#Layout(\"Kimigayo\")\nstruct S {origin a}");
        var type = c.Kotonoha.RootKoto.NestedContainers.Single();
        for (var pass = 0; pass < 2; pass++)
        {
            Assert.False(c.Bind().IsComplete);
            Assert.Equal(BindingState.Invalid, type.StateOf());
            Assert.Equal(BindingRequirement.None, type.FailureOf());
            var conflicting = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<AttributeKoto>().Single(static x => x.FailureOf() != BindingRequirement.None);
            var key = Assert.Single(c.Binding.FailureCauses(type)!);
            Assert.Equal(conflicting.KeyIn(c.StoreOf(conflicting), Kimi.Diagnostics.DiagnosticRequirement.Binding(conflicting.FailureOf())), key);
            var codes = CompilationTestHelper.BindingErrors(c).Select(x => x.Code).Order(StringComparer.Ordinal);
            Assert.Equal(["ConflictingLayout_Kd", "MissingOriginBinding_Kd"], codes);
        }

        Assert.True(type.RemoveAttribute(Assert.IsType<AttributeKoto>(type.AttributeChain)));
        Assert.False(c.Bind().IsComplete);
        Assert.Equal("MissingOriginBinding_Kd", Assert.Single(CompilationTestHelper.BindingErrors(c)).Code);
    }

    [Theory]
    [InlineData("#Layout(\"C\")\nstruct S\n    var a: i32\n    var b: u8")]
    [InlineData("#Layout(\"Kimigayo\",)\nstruct S")]
    [InlineData("struct S\n    var a: i32\n#Layout(\"C\")\nstruct S")]
    [InlineData("#Layout(\"C\")\nstruct S\n    var a: i32\n#Layout(\"C\")\nstruct S")]
    [InlineData("struct S\n    var a: i32\n#Layout(\"C\")\nstruct S\n    func method() => ()")]
    [InlineData("#Layout(\"Kimigayo\")\nstruct S\n    var a: i32\nstruct S\n    var b: i32")]
    [InlineData("#Layout(\"C\")\nstruct S<T>\n    var a: T")]
    [InlineData("#Layout(\"Kimigayo\")\nopen struct B\n#Layout(\"Kimigayo\")\nstruct S: B")]
    [InlineData("#Layout(\"Kimigayo\")\nstruct S<T>\n#Layout(\"Kimigayo\")\nstruct S<T>")]
    [InlineData("#Layout(\"C\")\nstruct S\n    var a: i32\nstruct S\n    computed value: i32\n        get(self: ref/Self) => 1")]
    [InlineData("#if false\n    #Layout(\"bad\")\n    struct S\n#Layout(\"C\")\nstruct S\n    var a: i32")]
    [InlineData("#Layout(\"C\")\nstruct S\n    var a: i32\n#if false\n    struct S\n        var b: i32")]
    public void ValidSelectedLayoutsBind(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, string.Join("; ", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}")));
        Assert.True(c.Bind().IsComplete);
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    // SPEC 6.7.1, 8.15.3 (DECISIONS R4-M134 Q8): a declaration whose C layout is unavailable, open, derived, empty or storing a zero-sized
    // Field, and a written instance storing one are no Binding error; the error is at each by-value use (LayoutAttributeBindingTest.
    // CLayoutUses.cs), which Layout judges.
    [Theory]
    [InlineData("#Layout(\"C\")\nstruct S")]
    [InlineData("#Layout(\"C\")\nstruct S\n    group Shared\n        var count: i32 = 0")]
    [InlineData("#Layout(\"C\")\nopen struct S\n    var n: i32")]
    [InlineData("open struct B\n    var n: i32\n#Layout(\"C\")\nstruct S: B\n    var m: i32")]
    [InlineData("#Layout(\"C\")\nstruct S\n    var n: i32\n    var empty: ()")]
    [InlineData("#Layout(\"C\")\nstruct S\n    var empty: [0 of i32]")]
    [InlineData("#Layout(\"C\")\nstruct S\n    var empty: [2 of ()]")]
    [InlineData("struct E\n#Layout(\"C\")\nstruct S\n    var n: i32\n    var e: E")]
    [InlineData("#Layout(\"C\")\nstruct P<T>\n    var n: i32\n    var value: T\nfunc f(p: P<()>) => ()")]
    [InlineData("#Layout(\"C\")\nstruct P<T>\n    var n: i32\n    var value: T\nfunc f() -> i32\n    var p: raw/P<[0 of i32]> = null\n    return 0")]
    [InlineData("struct E\n#Layout(\"C\")\nstruct P<T>\n    var n: i32\n    var value: T\nfunc f(p: raw/P<E>) => ()")]
    public void AnUnavailableCLayoutIsNoBindingError(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        for (var pass = 0; pass < 2; pass++)
        {
            Assert.True(c.Binding.Result.IsComplete, string.Join("; ", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}")));
            Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidCLayout_Kd);
            c.Bind();
        }
    }

    // SPEC 6.3.2-6.3.6, 8.15.3 (DECISIONS BU-48): a constructor's construction receiver is no use, for a written and a synthesized
    // constructor alike (6.3.6: the synthesized one behaves as `init() => ()`): the caller's construction expression is, so an unused
    // empty C struct with a written init is accepted, a called constructor is a record at the let that holds its value, and a Field
    // initializer that constructs one is a record at its construction expression in the implicit constructor that runs it (6.3.3). Any
    // other value of the struct's Type in its own constructor stays a use. A function's result is a record at its result Type
    // occurrence and a parameter's at its own (settled (a); `keep`'s two, settled (b)). On default, mir and sel. SPEC 16.3.1 (BU-48,
    // amended by G283): a destructor's receiver is like the construction receiver, so an uncalled drop is no use, nor is a Field read
    // through its self or the destruction of its layer's parts (a Field or base with its own drop, also over the size limit); any other
    // value of the struct's Type in it stays a use, and a construction is the use, not the drop.
    public static TheoryData<string, string, string> ReceiverRows => new()
    {
        { "drop-unused", "#Layout(\"C\")\nstruct S\n    drop => ()\nlet zz = 1\n", string.Empty },
        { "drop-part", "#Layout(\"C\")\nstruct C\n    var n: i32\n    var u: ()\n    drop => ()\nstruct D\n    var c: C\n    drop => ()\nlet zz = 1\n", string.Empty },
        { "drop-base", "#Layout(\"C\")\nopen struct O\n    var n: i32\n    drop => ()\nstruct D: O\n    var m: i32\n    drop => ()\nlet zz = 1\n", string.Empty },
        {
            "drop-part-limit",
            "struct Big\n    var a: [300000000 of i64]\n    drop => ()\nstruct D\n    var b: Big\n    drop => ()\nlet zz = 1\n",
            string.Empty
        },
        {
            "drop-base-constructed",
            "#Layout(\"C\")\nopen struct O\n    public var n: i32\n    public init() => self.n = 1\n    drop => ()\n" +
                "struct D: O\n    public var m: i32\n    public init() => self.m = 2\n    drop => ()\nlet d = D.init()\n",
            "InvalidCLayout_Kd let d = D.init()"
        },
        { "drop-field", "#Layout(\"C\")\nopen struct S\n    var n: i32\n    drop\n        let k = self.n\nlet zz = 1\n", string.Empty },
        { "drop-other", "#Layout(\"C\")\nstruct S\n    var n: i32\n    var u: ()\n    drop\n        var other: S\nlet zz = 1\n", "InvalidCLayout_Kd var other: S" },
        { "drop-constructed", "#Layout(\"C\")\nstruct S\n    drop => ()\nlet s = S.init()\n", "InvalidCLayout_Kd let s = S.init()" },
        { "init-unused", "#Layout(\"C\")\nstruct S\n    public init() => ()\nlet zz = 1\n", string.Empty },
        { "init-called", "#Layout(\"C\")\nstruct S\nlet s = S.init()\n", "InvalidCLayout_Kd let s = S.init()" },
        { "init-written-called", "#Layout(\"C\")\nstruct S\n    public init() => ()\nlet s = S.init()\n", "InvalidCLayout_Kd let s = S.init()" },
        { "field-initializer", GenericInit + "struct H\n    var k: i32 = P.init(1, ()).n\nlet zz = 1\n", "InvalidCLayout_Kd P.init(1, ())" },
        {
            "receiver-only",
            "#Layout(\"C\")\nstruct S\n    var n: i32\n    var u: ()\n    public init(n: i32)\n" +
                "        self.n = n\n        self.u = ()\n        var other: S\nlet zz = 1\n",
            "InvalidCLayout_Kd var other: S"
        },
        { "result", "#Layout(\"C\")\nstruct S\nfunc make() -> S => $abort(\"x\")\nlet zz = 1\n", "InvalidCLayout_Kd S => $abort(\"x\")" },
        {
            "keep",
            "#Layout(\"C\")\nstruct Tagged\n    var tag: u8\n    var nothing: ()\nfunc keep(value: Tagged) -> Tagged => value@move\nlet zz = 1\n",
            "InvalidCLayout_Kd Tagged) ->|InvalidCLayout_Kd Tagged => value@move"
        },
    };

    [Theory]
    [MemberData(nameof(ReceiverRows))]
    public void AReceiverIsNoUseItsConstructionIs(string form, string source, string records)
        => AssertUses(form, source, records);

    // SPEC 8.15.3, 5.2.3 (BU-48 amended by G283): a pointee reached through a receiver's raw pointer Field is not the receiver's storage, so
    // replacing it in a drop or init destroys it in place as a use, as in a free function: two records at the assignment, its in-place
    // destruction's and its new value's (fail-before at d829c06c3: the destruction's lost in drop and init).
    [Theory]
    [InlineData("drop")]
    [InlineData("init")]
    [InlineData("function")]
    public void APointeeThroughAReceiversRawFieldIsNoPartOfItsStorage(string form)
    {
        var (holder, body, target) = form switch
        {
            "drop" => ("struct H\n    public var p: raw/E\n    public var q: raw/E\n", "    drop\n", "*self.p"),
            "init" => ("struct H\n    public var p: raw/E\n    public var q: raw/E\n", "    public init(p: raw/E, q: raw/E)\n        unsafe => self.p = p\n        unsafe => self.q = q\n", "*self.p"),
            _ => (string.Empty, "func f(p: raw/E, q: raw/E)\n", "*p"),
        };
        var indent = form == "function" ? "    " : "        ";
        var statement = $"{target} = ({target.Replace('p', 'q')})@move";
        var c = Check("#Layout(\"C\")\nstruct E\n    drop => ()\n" + holder + body + indent + "unsafe\n" + indent + "    " + statement + "\nlet zz = 1\n");
        Assert.Equal(
            [$"InvalidCLayout_Kd {target}", $"InvalidCLayout_Kd {statement}"],
            Errors(c).Select(static x => $"{x.Code} {(x.Text ?? string.Empty).Split('\n')[0]}").Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("#Layout(\"C\")\nstruct S\n    group Shared\n        var count: i32 = 0\n    var n: i32")]
    [InlineData("#Layout(\"C\")\nstruct S<T>\n    var n: i32\n    var value: T")]
    public void CLayoutFormationAllowsStaticAndDependentFields(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, string.Join("; ", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}")));
        Assert.True(c.Bind().IsComplete);
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Theory]
    [InlineData("#Layout\nstruct S")]
    [InlineData("#Layout()\nstruct S")]
    [InlineData("#Layout(\"c\")\nstruct S")]
    [InlineData("#Layout(\"C\", \"C\")\nstruct S")]
    [InlineData("#Layout(mode: \"C\")\nstruct S")]
    [InlineData("#Layout((\"C\"))\nstruct S")]
    [InlineData("#Layout(Unknown)\nstruct S")]
    [InlineData("#Layout(\"\\(Unknown)\")\nstruct S")]
    [InlineData("#Layout(\"C\")\n#Layout(\"C\")\nstruct S")]
    [InlineData("#Layout(\"C\")\ngroup G")]
    [InlineData("#Layout(\"C\")\nfunc f() => ()")]
    [InlineData("func f(#Layout(\"C\") value: i32) => ()")]
    [InlineData("struct S\n    #Layout(\"C\")\n    var a: i32")]
    [InlineData("#Layout(\"C\")\nenum E\n    A")]
    [InlineData("#Layout(\"C\")\n#Test\nfunc test() => Missing.api()")]
    [InlineData("#Test\n#Layout(\"C\")\nfunc test() => Missing.api()")]
    [InlineData("struct S\n#Layout(\"bad\")\nstruct S")]
    [InlineData("#Layout(\"C\")\nstruct S\n#Layout(\"Kimigayo\")\nstruct S")]
    [InlineData("#Layout(\"C\")\nstruct S\n    var a: i32\nstruct S\n    var b: i32")]
    public void InvalidSelectedLayoutsFail(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code is DiagnosticCode.InvalidLayoutAttribute_Kd or DiagnosticCode.ConflictingLayout_Kd or DiagnosticCode.SplitCLayoutStorage_Kd);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.UnresolvedBinding_Kd);
        Assert.False(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    // DIAGNOSTICS.md §4.4: an attribute before a statement is misplaced syntax. It attaches to nothing, so the parser's Error is the
    // only one and the statement is checked on its own; Binding does not judge the Layout target again.
    [Fact]
    public void ALayoutAttributeOnAStatementIsMisplacedSyntax()
    {
        var c = MinimalEmissionTest.Analyze("#Test\nfunc test()\n    #Layout(\"C\")\n    let value = 1\n    ()");
        var error = Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.MisplacedSyntax_Kd), error.Code);
        Assert.Equal("#Layout(\"C\")", error.Text);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidLayoutAttribute_Kd);
    }

    // SPEC 6.7, 6.4.1, 8.13.2, 16.3 and F.6.2: no Contract item, constructor, specialization, override or drop takes an attribute. The
    // parser reports each one written before such a declaration and keeps it in no node (DECISIONS R9-M3), so its record is the only
    // one, its Name is never looked up, and the declaration stays valid for its conformance, dispatch and uses (G557: `#Test` before a
    // requirement or an override crashed Binding).
    [Theory]
    [InlineData("#Test", "contract C\n    {A}\n    func g(self: ref/Self) -> i32\nstruct W\n    Self is C\n    public func g(self: ref/Self) -> i32 => 1")]
    [InlineData("#Foo", "contract C\n    {A}\n    func g(self: ref/Self) -> i32\nstruct W\n    Self is C\n    public func g(self: ref/Self) -> i32 => 1")]
    [InlineData("#LibraryImport(\"codec\", \"symbol\")", "contract C\n    {A}\n    unsafe func required() -> i32")]
    [InlineData("#Layout(\"C\")", "contract C\n    {A}\n    func g(self: ref/Self) -> i32")]
    [InlineData("#Test", "contract Counted\n    {A}\n    property count: i32 has get\nstruct W\n    Self is Counted\n    public let count: i32 = 1\nfunc use<T>(t: ref/T) -> i32\n    T is Counted\n    return t.count")]
    [InlineData("#Layout(\"C\")", "contract Counted\n    {A}\n    property count: i32 has get\nstruct W\n    Self is Counted\n    public let count: i32 = 1")]
    [InlineData("#Test", "struct S\n    {A}\n    drop => ()")]
    [InlineData("#LibraryImport(\"codec\", \"d\")", "struct S\n    {A}\n    drop => ()")]
    [InlineData("#Test", "struct S\n    var v: i32\n    {A}\n    public init()\n        self.v = 1")]
    [InlineData("#Test", "func classify<T>(value: T) -> i32 => 0\n{A}\nspecialize func classify<i32>(value: i32) -> i32 => 1\nfunc use() -> i32 => classify(5)")]
    [InlineData("#Test", "open struct Base\n    public virtual func score(self: objref/Self, bonus: i32 = 1) -> i32\n        effect confined\n        return bonus\nstruct Derived : Base\n    {A}\n    override func score(self: objref/Self, bonus: i32) -> i32\n        return base.score(bonus) + 10\nfunc use() -> i32\n    let d = Derived.init()@obj\n    return d.score()")]
    [InlineData("#Layout(\"C\")", "open struct Base\n    public virtual func score(self: objref/Self, bonus: i32 = 1) -> i32\n        effect confined\n        return bonus\nstruct Derived : Base\n    {A}\n    override func score(self: objref/Self, bonus: i32) -> i32\n        return base.score(bonus) + 10")]
    public void AnAttributeBeforeADeclarationThatTakesNoneIsInNoNode(string attribute, string source)
    {
        var c = MinimalEmissionTest.Analyze(source.Replace("{A}", attribute, StringComparison.Ordinal));
        var error = Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.MisplacedSyntax_Kd), error.Code);
        Assert.Equal(attribute, error.Text);
        Assert.Empty(c.Binding.Issues);
        Assert.True(c.Binding.Result.IsComplete);
        Assert.Empty(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<AttributeKoto>());
    }

    // SPEC 19.4 checks Attribute placement in excluded syntax too, and 6.4.1 gives an override no attribute: G557 newly rejects these
    // invalid programs, which dev accepted (x1, x23, x37: in `#if false`; x25, x32: an override outside a derived struct, read as a test
    // and never judged). The attribute's record rejects each; the misplaced override keeps its own, independent record, the parser's
    // (SPEC 6.4.1 as a source check, PLAN G1511 c1).
    [Theory]
    [InlineData("open struct Base\n    public virtual func score(self: objref/Self, bonus: i32 = 1) -> i32\n        effect confined\n        return bonus\nstruct Derived : Base\n    #if false\n        #Test\n        override func score(self: objref/Self, bonus: i32) -> i32\n            return base.score(bonus) + 10", false)]
    [InlineData("open struct Base\n    public virtual func score(self: objref/Self) -> i32\n        return 1\nstruct Derived : Base\n    #Test\n    #if false\n    override func score(self: objref/Self) -> i32\n        return 2", false)]
    [InlineData("group G\n    public open struct Base\n        public virtual func score(self: objref/Self) -> i32\n            return 1\n    #if false\n    struct Derived : Base\n        #Test\n        override func score(self: objref/Self) -> i32\n            return 2", false)]
    [InlineData("#Test\noverride func f() => ()", true)]
    [InlineData("group G\n    #Test\n    override func t() => ()", true)]
    public void AnAttributeBeforeAnOverrideRejectsTheProgram(string source, bool misplacedOverride)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var errors = TestDiagnostics.Of(c).Where(static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error).ToArray();
        var error = Assert.Single(errors, static x => x.Code == nameof(DiagnosticCode.MisplacedSyntax_Kd));
        Assert.Equal("#Test", error.Text);
        Assert.Equal(misplacedOverride, errors.Any(static x => x.Code == nameof(DiagnosticCode.InvalidVirtualDeclaration_Kd)));
        Assert.Equal(misplacedOverride ? 2 : 1, errors.Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SourceOrderAndCanonicalWritingPreserveMergedLayouts(bool storageFirst)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        var storage = new SourceDocument("z-storage.kimi", "#Layout(\"C\")\nstruct S\n    var a: i32\n    var b: u8");
        var methods = new SourceDocument("a-methods.kimi", "#Layout(\"C\")\nstruct S\n    func method() => ()");
        c.Kotonoha.AddSource(storageFirst ? storage : methods);
        c.Kotonoha.AddSource(storageFirst ? methods : storage);
        Assert.True(c.Bind().IsComplete);
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
        var builder = default(IndentedStringBuilder);
        try
        {
            c.Kotonoha.RootKoto.UnparseAll(ref builder);
            var text = builder.ToString();
            Assert.True(MinimalEmissionTest.Analyze(text).Binding.Result.IsComplete, text);
            Assert.True(text.IndexOf("var a", StringComparison.Ordinal) < text.IndexOf("var b", StringComparison.Ordinal));
        }
        finally
        {
            builder.Dispose();
        }
    }

    [Theory]
    [InlineData("#Layout(\"Kimigayo\")\nstruct S", DiagnosticCode.ConflictingLayout_Kd)]
    [InlineData("struct S\n    var b: u8", DiagnosticCode.SplitCLayoutStorage_Kd)]
    [InlineData("#Layout(\"bad\")\nstruct S", DiagnosticCode.InvalidLayoutAttribute_Kd)]
    [InlineData("#Unknown\nstruct S", DiagnosticCode.UnresolvedBinding_Kd)]
    public void AddedFragmentsInvalidatePreviouslyValidBinding(string source, DiagnosticCode expected)
    {
        var c = MinimalEmissionTest.Analyze("#Layout(\"C\")\nstruct S\n    var a: i32");
        Assert.True(c.Binding.Result.IsComplete);
        c.Kotonoha.AddSource(new SourceDocument("later.kimi", source));
        Assert.False(c.Bind().IsComplete);
        var issue = Assert.Single(c.Binding.Issues, x => x.Code == expected);
        Assert.Equal("later.kimi", issue.Node.CodeContext.SourceDocument?.Path);
        Assert.False(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Fact]
    public void RemovingConflictingAttributeClearsItsBindingFailure()
    {
        var c = MinimalEmissionTest.Analyze("#Layout(\"C\")\nstruct S\n    var a: i32\n#Layout(\"Kimigayo\")\nstruct S");
        Assert.False(c.Binding.Result.IsComplete);
        var container = Assert.Single(c.Kotonoha.RootKoto.NestedContainers);
        Assert.True(container.RemoveAttribute(Assert.IsType<AttributeKoto>(container.AttributeChain)));
        Assert.True(c.Bind().IsComplete);
        Assert.True(c.Binding.CheckBound().IsComplete);
    }

    // AdtDef.IsCLayout: true exactly for a struct that selected C layout validly and whose layout is available at the declaration;
    // AdtDef.CLayoutUnavailable: true exactly for a valid selection on an open, derived or empty struct (SPEC 6.7.1), a fact Layout reads
    // (DECISIONS R4-M134 Q8); both written for every struct in every pass.
    [Theory]
    [InlineData("#Layout(\"C\")\nstruct S\n    var a: i32", true, false)]
    [InlineData("#Layout(\"C\")\nstruct S<T>\n    var n: i32\n    var value: T", true, false)]
    [InlineData("#Layout(\"Kimigayo\")\nstruct S\n    var a: i32", false, false)]
    [InlineData("struct S\n    var a: i32", false, false)]
    [InlineData("#Layout(\"C\")\nopen struct S\n    var a: i32", false, true)]
    [InlineData("open struct B\n    var n: i32\n#Layout(\"C\")\nstruct S: B\n    var a: i32", false, true)]
    [InlineData("#Layout(\"C\")\nstruct S\n    group Shared\n        var a: i32 = 0", false, true)]
    [InlineData("#Layout(\"C\")\nstruct S\n    var a: i32\n#Layout(\"Kimigayo\")\nstruct S", false, false)]
    [InlineData("#Layout(\"C\")\n#Layout(\"C\")\nstruct S", false, false)]
    public void CLayoutFactMarksValidatedCLayoutStructs(string source, bool expected, bool unavailable)
    {
        var c = MinimalEmissionTest.Analyze(source + "\nstruct Other\n    var b: i32");
        var s = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
        Assert.Equal([expected, false], c.Kotonoha.RootKoto.NestedContainers.Where(x => x.Name is "S" or "Other").Select(IsCLayout));
        Assert.Equal(unavailable, s.SymbolOf()!.Adt!.CLayoutUnavailable);
    }

    [Fact]
    public void CLayoutFactFollowsEditedAttributes()
    {
        var c = MinimalEmissionTest.Analyze("#Layout(\"C\")\nstruct S\n    var a: i32\n#Layout(\"Kimigayo\")\nstruct S");
        var container = Assert.Single(c.Kotonoha.RootKoto.NestedContainers);
        Assert.False(IsCLayout(container));
        foreach (var mode in (string[])["Kimigayo", "C"])
        {
            var attribute = container.AttributeChain;
            while (attribute!.LayoutMode != mode)
            {
                attribute = attribute.AttributeChain;
            }

            Assert.True(container.RemoveAttribute(attribute));
            Assert.True(c.Bind().IsComplete);
            Assert.Equal(mode == "Kimigayo", IsCLayout(container));
        }
    }

    [Theory]
    [InlineData("C")]
    [InlineData("Kimigayo")]
    public void LayoutValidationDoesNotCertifyNominalGeneration(string mode)
    {
        var c = MinimalEmissionTest.Analyze($"#Layout(\"{mode}\")\nstruct S\n    var a: i32\nfunc main() => ()");
        Assert.True(c.Binding.Result.IsComplete);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmLayoutBindingAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("#Layout(\"C\")\nstruct S\n    var a: i32\n#Layout(\"C\")\nstruct S\n    func method() => ()");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Layout Binding failed.");
            }
        }));
    }

    private static bool IsCLayout(DeclarationContainerKoto container) => container.SymbolOf()!.Adt!.IsCLayout;
}
