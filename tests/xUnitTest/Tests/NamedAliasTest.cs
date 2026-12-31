// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class NamedAliasTest
{
    private const string Other = "struct Other<U>\n    public group G\n        public struct N\n            public var u: i32\n        public func size(value: U) -> i32 => 1\n";

    private const string Family = "struct Family<T>\n    public group Helpers\n        public alias Sizes = Other<T>.G\n        public alias Own = Near\n        public group Near\n            public func take(value: T) -> i32 => 2\n";

    private const string Widgets = "group Widgets\n    public open struct Window\n        public func size() -> i32 => 3\n";

    // A signature that infers `Made` from the Type it writes, which a projection stands in (Binding.AsWritten).
    private const string Written = "contract Source\n    associate Item\ncontract Maker\n    associate Made\n    func make(self: ref/Self) -> Made\nstruct Numbers\n    Self is Source\n    associate Item is i32\n" +
        "struct Table<T>\n    public group Rows\n        public struct Row\n            public init() => ()\nopen struct Cache<K>\n    public alias Lines = Table<K>.Rows\n    public alias Again = Lines\n" +
        "    public group Mid\n        public alias Lines = Table<(K, K)>.Rows\nstruct Heir<J> : Cache<J>\nstruct Reader\n    Self is Maker\n    public init() => ()\n    public func make(self: ref/Self) -> ";

    private const string Projected = "struct Other<U>\n    public group G\n        public struct N\n            public init() => ()\nstruct Outer<T>\n    public alias H = Other<T>.G\ncontract C\n    associate Item\nstruct S\n    Self is C\n" +
        "    associate C.Item is Outer<i32>\nfunc f(value: ref/S.(C).Item.H.N) -> i32 => 1\nfunc g() -> i32 => f(";

    private const string Same = ".init()\nfunc same(value: Table<i32>.Rows.Row) -> i32 => 1\nfunc f() -> i32 => same(Reader.init().make())\n";

    [Theory]
    [InlineData("Console.writeLine(\"Hello\")")]
    [InlineData("Kimi.Console.writeLine(\"Hello\")")]
    [InlineData("::Kimi.Console.writeLine(text: \"Hello\")")]
    [InlineData("alias Kimi.Console\nwriteLine(\"Hello\")")]
    [InlineData("alias ::Kimi.Console\nwriteLine(\"Hello\")")]
    [InlineData("alias O = Kimi.Console\nO.writeLine(\"Hello\")")]
    [InlineData("alias O = ::Kimi.Console\nO.writeLine(\"Hello\")")]
    [InlineData("alias K = Kimi\nK.Console.writeLine(\"Hello\")")]
    [InlineData("alias K = Kimi\nalias O = K.Console\nO.writeLine(\"Hello\")")]
    [InlineData("public alias O = Kimi.Console\n::O.writeLine(\"Hello\")")]
    [InlineData("O.writeLine(\"Hello\")\nalias O = Kimi.Console")]
    [InlineData("group G\n    public alias O = Kimi.Console\nG.O.writeLine(\"Hello\")")]
    public void AliasesPreserveOutputIdentityAndEmission(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        Assert.All(
            KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Where(x => x.CallOf() is not null),
            x => Assert.Same(c.Library.WriteLine, x.CallOf()!.Target));
        using var writer = new StringWriter();
        Assert.True(c.Generate(writer), MinimalEmissionTest.Describe(c));
        Assert.Contains("call void @__kimi_stdout(", writer.ToString()); // The string overload's body reaches WriteStdout's routine.
    }

    [Theory]
    [InlineData("writeLine(\"x\")")]
    [InlineData("Kimi.writeLine(\"x\")")]
    [InlineData("Core.writeLine(\"x\")")]
    [InlineData("alias A = Kimi.Console\nwriteLine(\"x\")")]
    [InlineData("alias A = Kimi.Copy")]
    [InlineData("alias A = Kimi.Console.writeLine")]
    [InlineData("alias A.B = Kimi.Console")]
    [InlineData("alias A = 1 + 2")]
    [InlineData("alias A =\n    Kimi.Console")]
    [InlineData("alias A\n    = Kimi.Console")]
    [InlineData("alias Kimi as K")]
    [InlineData("alias A = Kimi\nalias A = Kimi.Console")]
    [InlineData("alias A = Kimi.Console\nlet x = A")]
    [InlineData("alias A = Kimi.Console\nlet x: A")]
    [InlineData("alias A = Kimi.Console\nalias A = ::Kimi.Console")]
    [InlineData("group G\n    alias A = Kimi.Console\nG.A.writeLine(\"x\")")]
    [InlineData("group Kimi")]
    public void InvalidAliasesAndRemovedNamesAreRejected(string source)
    {
        var c = Parse(source);
        var result = c.Bind();
        Assert.True(TestDiagnostics.Of(c, "Aliases.kimi").Any(x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error) || !result.IsComplete, source);
    }

    // SPEC F.6.1: a named alias stands at the root, in a group and in a struct, at any place among the items, and is written as it is read:
    // its access word and its target's `::` included. An opening one may follow it (DECISIONS Q109).
    [Theory]
    [InlineData("public alias Output = Kimi.Console", "Output public Kimi.Console")]
    [InlineData("alias Output = Kimi.Console\nalias Kimi.Time", "Output  Kimi.Console")]
    [InlineData("group G\n    public func f() => ()\n    internal alias Output = ::Kimi.Console", "Output internal ::Kimi.Console")]
    [InlineData("open struct S<T>\n    var x: T\n    protected internal alias Output = Other<T>.G", "Output protected internal Other<T>.G")]
    [InlineData("group G\n    #if true\n        alias Output = Kimi.Console", "Output  Kimi.Console")]
    [InlineData("()\nalias alias = Kimi.Console", "alias  Kimi.Console")]
    public void ANamedAliasIsWrittenAsItIsRead(string source, string expected)
    {
        var tree = ParseTestHelper.ParseSuccess(source);
        Assert.Equal([expected], Aliases(tree));
        Assert.Equal([expected], Aliases(ParseTestHelper.ParseSuccess(ParseTestHelper.Unparse(tree))));

        static string[] Aliases(Kotonoha tree)
            => [.. KotoTree.Walk(tree.RootKoto).OfType<AliasKoto>().Where(static x => x.Name is not null).Select(static x => $"{x.Name} {x.Modifier.ToText()} {x.TargetSyntax}")];
    }

    // SPEC 18.2.1: `=` precedes a named alias's target. The former arrow is one record beside the target's own, and the candidate is
    // offered only where a target stands on the arrow's line; a wrong target under `=` has its own record alone.
    [Theory]
    [InlineData("alias O => Kimi.Console\nO.writeLine(\"x\")", true)]
    [InlineData("alias O=>::Kimi.Console\nO.writeLine(\"x\")", true)]
    [InlineData("alias O => Kimi.Copy\nlet x = 1", true, "InvalidTypeFormation_Kd")]
    [InlineData("alias O => Missing\nlet x = 1", true, "UnresolvedBinding_Kd")]
    [InlineData("alias O\n    => Kimi.Console\nO.writeLine(\"x\")", false)]
    [InlineData("alias O =>\n    Kimi.Console", false, "MissingSyntax_Kd")]
    [InlineData("alias O =>", false, "MissingSyntax_Kd")]
    [InlineData("let x = 1\nalias O => Kimi.Console", true)]
    public void TheFormerArrowIsOneRecord(string source, bool repaired, params string[] others)
    {
        var check = DiagnosticCorpus.Check(source);
        var arrow = Assert.Single(check.Diagnostics, x => x.Span == new SourceSpan(source.IndexOf("=>", StringComparison.Ordinal), 2));
        Assert.Equal("MisplacedSyntax_Kd", arrow.Code);
        Assert.Equal(DiagnosticRequirement.SyntaxOf(SyntaxForm.NamingArrow).Name, Assert.Single(arrow.Reason!, static x => x.Kind == DiagnosticValueKind.Requirement).Value);
        Assert.Equal(others, check.Diagnostics.Where(x => x != arrow).Select(static x => x.Code));
        Assert.Equal(repaired, arrow.Repairs is not null);
        if (repaired)
        {
            var edited = UnnecessaryUnsafeBlockTest.Apply(source, Assert.Single(arrow.Repairs!).Edits);
            Assert.Contains("alias O = ", edited, StringComparison.Ordinal);
            Assert.Equal(others, DiagnosticCorpus.Check(edited).Diagnostics.Select(static x => x.Code));
        }
    }

    // SPEC 18.2.1 (the owner's O-1292): each component of a target after the first is a direct member of the one before it, in the target's
    // Type arguments too. An inherited member and, for an opening one, an associated Type (by its Contract, by its Name or as a family's
    // application; DECISIONS Q107) and a Name that only another alias opens are errors there: one record, at the first such component (a projection by its
    // Contract with its Name), and a use of what the alias opens rests on it. `declared` is the path that names the declaration itself. An
    // opening and a named alias read one rule; a configured one is ModuleBindingTest's. `named`: the records of a named one where they
    // differ: its target resolves in its scope with its document's openings, and keeps its `::`, which the record shows as in any other Type.
    [Theory]
    [InlineData("D.G", "UnresolvedBinding_Kd D.G", "Base.G")]
    [InlineData("::D.G", "UnresolvedBinding_Kd D.G", "::Base.G", "UnresolvedBinding_Kd ::D.G")]
    [InlineData("D.Mid.G", "UnresolvedBinding_Kd D.Mid", "Base.Mid.G")]
    [InlineData("Heir.In.G", "UnresolvedBinding_Kd Heir.In", "Box<i32>.In.G")]
    [InlineData("Box<D.N>.G", "UnresolvedBinding_Kd D.N", "Box<Base.N>.G")]
    [InlineData("Box<(i32, [2 of ref{static}/D.N])>.G", "UnresolvedBinding_Kd D.N", "Box<(i32, [2 of ref{static}/Base.N])>.G")]
    [InlineData("S.(C).Item.G", "UnresolvedBinding_Kd S.(C).Item", "Base.G", "")]
    [InlineData("S.Item.G", "UnresolvedBinding_Kd S.Item", "Base.G", "")]
    [InlineData("Box<S.(C).Item>.G", "UnresolvedBinding_Kd S.(C).Item", "Box<Base>.G", "")]
    [InlineData("Box<S.Item>.G", "UnresolvedBinding_Kd S.Item", "Box<Base>.G", "")]
    [InlineData("Box<Kimi.Array<i32>.(Kimi.Iterable).IteratorType{static}>.G", "UnresolvedBinding_Kd Kimi.Array<i32>.(Kimi.Iterable).IteratorType", "Box<Kimi.ArrayIterator<i32>{static}>.G", "")]
    [InlineData("Box<(Kimi.Array<i32>.(Kimi.Iterable).IteratorType{static}) -> i32>.G", "UnresolvedBinding_Kd Kimi.Array<i32>.(Kimi.Iterable).IteratorType", "Box<(Kimi.ArrayIterator<i32>{static}) -> i32>.G", "")]
    [InlineData("Box<(Kimi.Array<i32>.(Kimi.Iterable).IteratorType{static}, i32)>.G", "UnresolvedBinding_Kd Kimi.Array<i32>.(Kimi.Iterable).IteratorType", "Box<(Kimi.ArrayIterator<i32>{static}, i32)>.G", "")]
    [InlineData("Shown.G", "UnresolvedBinding_Kd Shown", "Names.Shown.G", "")]
    [InlineData("Box<Shown>.G", "UnresolvedBinding_Kd Shown", "Box<Names.Shown>.G", "")]
    public void ATargetNamesDirectMembersAlone(string target, string record, string declared, string? named = null)
    {
        const string declarations = "contract C\n    associate Item\nopen struct Base\n    public group G\n        public func one() -> i32 => 1\n    public group Mid\n        public group G\n            public func one() -> i32 => 2\n    public struct N\n" +
            "struct D: Base\nstruct S\n    Self is C\n    associate C.Item is Base\nopen struct Box<T>\n    public group G\n        public func one() -> i32 => 3\n    public open struct In\n        public group G\n            public func one() -> i32 => 4\nstruct Heir: Box<i32>\n" +
            "group Names\n    public struct Shown\n        public group G\n            public func one() -> i32 => 5\n";
        Assert.Equal([record], Records(target, "one()"));
        Assert.Equal(named is "" ? [] : [named ?? record], Records("X = " + target, "0"));
        Assert.Empty(Records(declared, "one()"));
        Assert.Empty(Records("X = " + declared, "X.one()"));

        static string[] Records(string alias, string use)
        {
            var c = Parse("alias Names\nalias " + alias + "\n" + declarations + "public func main() -> ()\n    let x = " + use + "\n");
            var complete = c.Bind().IsComplete;
            string[] found = [.. c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")];
            Assert.Equal(found.Length == 0, complete);
            return found;
        }
    }

    // SPEC 18.2.1, 18.2.2 (O-1292): a Constraint is checked after the target is found and decides no lookup. `S is Base0`, which Box<S>
    // needs, comes from S's own clause, whose Contract the alias opens; the same program with the path written out is its twin.
    [Theory]
    [InlineData("alias Box<S>.G\n", "C", "where()")]
    [InlineData("", "Box<S>.G.C", "Box<S>.G.where()")]
    public void ATargetsConstraintIsCheckedAfterItsLookup(string alias, string contract, string use)
    {
        var c = Parse(alias + "contract Base0\nstruct Box<T>\n    T is Base0\n    public group G\n        public func where() -> string => \"G\"\n        public contract C: Base0\nstruct S\n    Self is " + contract + "\n    public init() => ()\npublic func main() -> ()\n    Console.writeLine(" + use + ")\n");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    // SPEC 23.1.2: a projection that a target may not name (O-1292) hides no other failure written in it.
    [Fact]
    public void ARefusedProjectionKeepsTheFailureWrittenInIt()
    {
        var c = Parse("alias Box<Box<Nope>.(C).Item>.G\ncontract C\n    associate Item\nstruct Box<T>\n    Self is C\n    associate C.Item is T\n    public group G\n");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(["UnresolvedBinding_Kd Box<Nope>.(C).Item", "UnresolvedBinding_Kd Nope"], c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}").Order(StringComparer.Ordinal));
    }

    // SPEC 18.2.1's example (O-1292), its aliases in both orders: Button inherits the Sizes that Control declares, and Board.rim, which a
    // length of the last target names, is a member that this same alias opens: the length has no value, and `width` closes the circle.
    // Board.side is read where it is declared.
    [Theory]
    [InlineData("alias Control.Sizes\nalias Button.Sizes\nalias Grid<[Board.side of u8]>.Tools\nalias Grid<[Board.rim of u8]>.Cells\n")]
    [InlineData("alias Grid<[Board.rim of u8]>.Cells\nalias Grid<[Board.side of u8]>.Tools\nalias Button.Sizes\nalias Control.Sizes\n")]
    public void TheTargetsOfTheSpecificationsExampleAreJudgedInEveryOrder(string aliases)
    {
        var c = Parse(aliases + "\npublic open struct Control\n    public group Sizes\n\npublic struct Button : Control\n\ngroup Board\n    public let side: isize = 8\n    public let rim: isize = width\n\n" +
            "struct Grid<T>\n    public group Tools\n    public group Cells\n        public let width: isize = 8\n");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(["CyclicBinding_Kd width", "InvalidTypeFormation_Kd Board.rim", "UnresolvedBinding_Kd Button.Sizes"], c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}").Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "Kimi" }, false)]
    [InlineData(new[] { "Kimi.Console" }, true)]
    [InlineData(new[] { "::Kimi.Console", "Kimi", "::Kimi" }, true)]
    public void AdditionalDefaultsOpenConsoleOnlyWhenRequested(string[] additions, bool bareVisible)
    {
        var c = Compilation.CreateForTest();
        c.Project.ProjectFile.Alias = additions;
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Defaults.kimi", "writeLine(\"x\")"));
        Assert.Equal(bareVisible, c.Bind().IsComplete);
        Assert.Equal(additions, c.Project.ProjectFile.Alias);
    }

    [Fact]
    public void ARootAliasIsTheProjectsAndRegenerationRebindsTargets()
    {
        var c = Parse("alias A = G\nalias O = Kimi.Console\nO.writeLine(\"first\")");
        Assert.False(c.Binding.Bind(BindingMode.Provisional).IsComplete);
        c.Kotonoha.AddSource(new SourceDocument("Generated.kimi", "group G\nConsole.writeLine(\"generated\")"));
        Assert.True(c.Bind().IsComplete, Describe(c));
        c.Kotonoha.AddSource(new SourceDocument("Other.kimi", "O.writeLine(\"other\")"));
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    // SPEC 9.2, 9.4 to 9.6, 18.2.1: a named alias is found where its scope is searched, as every declaration of the Type namespace is, and has the
    // roles of its target: a group's or a Kotonoha's. An opening target reads none.
    [Theory]
    [InlineData("struct-v", "struct App\n    alias Output = Kimi.Console\n    public func run() -> () => Output.writeLine(\"x\")\n", "")]
    [InlineData("chain-v", "func f() -> () => Out.writeLine(\"x\")\nalias Out = K.Console\nalias K = Kimi\n", "")]
    [InlineData("nearer-v", "alias Output = Kimi.Time\ngroup App\n    alias Output = Kimi.Console\n    func f() -> () => Output.writeLine(\"x\")\n", "")]
    [InlineData("root-path-v", "alias Output = Kimi.Console\ngroup App\n    alias Output = Kimi.Time\n    func f() -> () => ::Output.writeLine(\"x\")\n", "")]
    [InlineData("root-target-v", "group A\n    group Console\n    public alias Output = ::Kimi.Console\nfunc f() -> () => A.Output.writeLine(\"x\")\n", "")]
    [InlineData("outside-i", "group App\n    alias Output = Kimi.Console\nfunc f() -> () => App.Output.writeLine(\"x\")\n", "InaccessibleBinding_Kd: func f() -> () => App.Output.writeLine(\"x\")")]
    [InlineData("inherited-v", "open struct Page\n    public alias Output = Kimi.Console\nstruct Cover : Page\nfunc f() -> () => Cover.Output.writeLine(\"x\")\n", "")]
    [InlineData("inherited-bare-i", "open struct Page\n    public alias Output = Kimi.Console\nstruct Cover : Page\n    func f() -> () => Output.writeLine(\"x\")\n", "QualificationRequired_Kd: func f() -> () => Output.writeLine(\"x\")")]
    [InlineData("protected-v", "open struct Page\n    protected alias Output = Kimi.Console\nstruct Cover : Page\n    func f() -> () => Page.Output.writeLine(\"x\")\n    func g() -> () => Cover.Output.writeLine(\"x\")\n", "")]
    [InlineData("protected-i", "open struct Page\n    protected alias Output = Kimi.Console\nfunc f() -> () => Page.Output.writeLine(\"x\")\n", "InaccessibleBinding_Kd: func f() -> () => Page.Output.writeLine(\"x\")")]
    [InlineData("group-is-no-core-v", "struct Point\n    public var x: i32\ngroup G\n    alias Point = Kimi.Console\n    func f(p: Point) -> i32 => p.x\n    func g() -> () => Point.writeLine(\"x\")\n", "")]
    [InlineData("no-fallback-i", "alias Console = Log\ngroup Log\n    public func line(level: i32) -> () => ()\nfunc f() -> () => Console.writeLine(\"x\")\n", "UnresolvedBinding_Kd: func f() -> () => Console.writeLine(\"x\")")]
    [InlineData("opened-v", "alias Left\ngroup Left\n    public alias Output = Kimi.Console\nfunc f() -> () => Output.writeLine(\"x\")\n", "")]
    [InlineData("opened-two-i", "alias Left\nalias Right\ngroup Left\n    public alias Output = Kimi.Console\ngroup Right\n    public alias Output = Kimi.Console\nfunc f() -> () => Output.writeLine(\"x\")\n", "AmbiguousBinding_Kd: func f() -> () => Output.writeLine(\"x\")")]
    [InlineData("opening-reads-none-i", "alias K.Console\nalias K = Kimi\nfunc f() -> () => writeLine(\"x\")\n", "UnresolvedBinding_Kd: alias K.Console")]
    [InlineData("beside-an-opened-one-v", "alias Family<i32>.Helpers\nalias H = Family<i32>.Helpers\nstruct Other<U>\n    public group G\n        public struct N\n            public var u: i32\n        public func size(value: U) -> i32 => 1\nstruct Family<T>\n    public group Helpers\n        public alias Sizes = Other<T>.G\n        public alias Own = Near\n        public group Near\n            public func take(value: T) -> i32 => 2\nfunc f() -> i32 => H.Own.take(1) + Own.take(1)\n", "")]
    [InlineData("root-own-name-v", "group Shapes\n    public group Flat\n        public func one() -> i32 => 1\ngroup App\n    alias Shapes = ::Shapes.Flat\n    func f() -> i32 => Shapes.one() + ::Shapes.Flat.one()\n", "")]
    public void ANamedAliasIsFoundAsADeclarationOfItsScope(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(form, program + "public func main() => ()\n", records);

    // SPEC 9.7.1: an alias stands for its target with the bindings of the path through which it was found: a written qualifier's, a base
    // layer's, an opened container's, or its own scope's parameters.
    [Theory]
    [InlineData("own-parameter-v", Other + "struct Outer<T>\n    public alias H = Other<T>.G\nfunc f() -> i32 => Outer<i32>.H.size(1)\n", "")]
    [InlineData("own-parameter-i", Other + "struct Outer<T>\n    public alias H = Other<T>.G\nfunc f() -> i32 => Outer<i32>.H.size(\"a\")\n", "NoApplicableOverload_Kd: func f() -> i32 => Outer<i32>.H.size(\"a\")")]
    [InlineData("own-group-v", "struct Outer<T>\n    public group G\n        public func size(value: T) -> i32 => 1\n    public alias H = G\nfunc f() -> i32 => Outer<i32>.H.size(1)\n", "")]
    [InlineData("one-name-twice-i", "struct Box<K, V>\n    public group G\n        public func pair(a: K, b: V) -> i32 => 1\nstruct Outer<T>\n    public alias H = Box<T, T>.G\nfunc f() -> i32 => Outer<i32>.H.pair(1, 2)\nfunc g() -> i32 => Outer<i32>.H.pair(1, \"a\")\n", "NoApplicableOverload_Kd: func g() -> i32 => Outer<i32>.H.pair(1, \"a\")")]
    [InlineData("own-body-i", Other + "struct Node<T>\n    alias H = Other<T>.G\n    alias Deep = Other<Node<T>>.G\n    func one(value: T) -> i32 => H.size(value@move)\n    func two(value: Node<T>) -> i32 => Deep.size(value@move)\n    func three(value: Node<T>) -> i32 => H.size(value@move)\n", "NoApplicableOverload_Kd: func three(value: Node<T>) -> i32 => H.size(value@move)")]
    [InlineData("through-an-opening-v", "alias Family<i32>.Helpers\nstruct Other<U>\n    public group G\n        public struct N\n            public var u: i32\n        public func size(value: U) -> i32 => 1\nstruct Family<T>\n    public group Helpers\n        public alias Sizes = Other<T>.G\n        public alias Own = Near\n        public group Near\n            public func take(value: T) -> i32 => 2\nfunc f() -> i32 => Sizes.size(1) + Own.take(1)\nfunc g(value: Sizes.N) -> i32 => value.u\nfunc h(value: Other<i32>.G.N) -> i32 => g(value@move)\n", "")]
    [InlineData("through-an-opening-i", "alias Family<i32>.Helpers\nstruct Other<U>\n    public group G\n        public struct N\n            public var u: i32\n        public func size(value: U) -> i32 => 1\nstruct Family<T>\n    public group Helpers\n        public alias Sizes = Other<T>.G\n        public alias Own = Near\n        public group Near\n            public func take(value: T) -> i32 => 2\nfunc f() -> i32 => Sizes.size(\"a\")\nfunc g() -> i32 => Own.take(\"a\")\n", "NoApplicableOverload_Kd: func f() -> i32 => Sizes.size(\"a\") | NoApplicableOverload_Kd: func g() -> i32 => Own.take(\"a\")")]
    [InlineData("through-two-openings-i", "alias Family<i32>.Helpers\nalias Family<string>.Helpers\nstruct Other<U>\n    public group G\n        public struct N\n            public var u: i32\n        public func size(value: U) -> i32 => 1\nstruct Family<T>\n    public group Helpers\n        public alias Sizes = Other<T>.G\n        public alias Own = Near\n        public group Near\n            public func take(value: T) -> i32 => 2\nfunc f() -> i32 => Sizes.size(1)\n", "AmbiguousBinding_Kd: func f() -> i32 => Sizes.size(1)")]
    [InlineData("through-one-opening-twice-v", "alias Family<i32>.Helpers\nalias ::Family<i32>.Helpers\nstruct Other<U>\n    public group G\n        public struct N\n            public var u: i32\n        public func size(value: U) -> i32 => 1\nstruct Family<T>\n    public group Helpers\n        public alias Sizes = Other<T>.G\n        public alias Own = Near\n        public group Near\n            public func take(value: T) -> i32 => 2\nfunc f() -> i32 => Sizes.size(1)\n", "")]
    [InlineData("base-layer-v", Other + "open struct Base<T>\n    public alias H = Other<T>.G\nopen struct Mid<U> : Base<(U, U)>\nstruct D<V> : Mid<V>\nfunc f() -> i32 => D<i32>.H.size((1, 2))\n", "")]
    [InlineData("base-layer-i", Other + "open struct Base<T>\n    public alias H = Other<T>.G\nstruct D : Base<i32>\nfunc f() -> i32 => D.H.size(\"a\")\n", "NoApplicableOverload_Kd: func f() -> i32 => D.H.size(\"a\")")]
    [InlineData("chain-v", "struct Outer<T>\n    public group Mid\n        public group G\n            public func size(value: T) -> i32 => 1\n    alias B = Mid\n    public alias A = B.G\nalias M = Outer<string>.Mid\nalias N = M.G\nfunc f() -> i32 => Outer<i32>.A.size(1) + ::N.size(\"a\")\n", "")]
    [InlineData("origin-v", "struct Holder<T> {origin data}\n    var x: ref{data}/T\n    group G\n        public func one(value: ref{data}/T) -> i32 => 1\n    alias H = G\n    func f(value: ref{data}/T) -> i32 => H.one(value)\n", "")]
    [InlineData("written-v", Written + "Cache<Numbers.Item>.Lines.Row => Cache<i32>.Lines.Row" + Same, "")]
    [InlineData("written-without-v", Written + "Table<Numbers.Item>.Rows.Row => Table<i32>.Rows.Row" + Same, "")]
    [InlineData("written-chain-v", Written + "Cache<Numbers.Item>.Again.Row => Cache<i32>.Lines.Row" + Same, "")]
    [InlineData("written-layer-v", Written + "Heir<Numbers.Item>.Lines.Row => Heir<i32>.Lines.Row" + Same, "")]
    [InlineData("written-between-i", Written + "Cache<Numbers.Item>.Mid.Lines.Row => Cache<i32>.Mid.Lines.Row" + Same, "NoApplicableOverload_Kd: func f() -> i32 => same(Reader.init().make())")]
    [InlineData("after-projection-v", Projected + "Other<i32>.G.N.init()@ref)\n", "")]
    [InlineData("after-projection-i", Projected + "Other<string>.G.N.init()@ref)\n", "NoApplicableOverload_Kd: func g() -> i32 => f(Other<string>.G.N.init()@ref)")]
    public void AnAliasHasTheBindingsOfItsPath(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(form, program + "public func main() => ()\n", records);

    // SPEC 6.2.2, 9.4.1, 9.5 (DECISIONS Q108): a base clause may name an alias of its own struct. It is found by names alone, before any base
    // layer is asked; the alias itself is judged by them. For access the clause stands outside the struct's body.
    [Theory]
    [InlineData("own-v", Widgets + "struct Main : Kit.Window\n    internal alias Kit = Widgets\nfunc f() -> i32 => Main.size()\n", "")]
    [InlineData("own-path-v", Widgets + "struct Main : Main.Kit.Window\n    internal alias Kit = Widgets\nfunc f() -> i32 => Main.size()\n", "")]
    [InlineData("own-chain-v", Widgets + "struct Main : Kit.Window\n    internal alias Kit = Near\n    alias Near = Widgets\nfunc f() -> i32 => Main.size()\n", "")]
    [InlineData("own-private-i", Widgets + "struct Main : Kit.Window\n    alias Kit = Widgets\n", "UnresolvedBinding_Kd: struct Main : Kit.Window")]
    [InlineData("own-private-path-i", Widgets + "struct Main : Main.Kit.Window\n    alias Kit = Widgets\n", "InaccessibleBinding_Kd: struct Main : Main.Kit.Window")]
    [InlineData("own-private-argument-i", Widgets + "open struct Box<T>\nstruct Main : Box<Kit.Window>\n    alias Kit = Widgets\n", "UnresolvedBinding_Kd: struct Main : Box<Kit.Window>")]
    [InlineData("own-stopped-i", "group Widgets\n    public open struct Window\n        public group Widgets\n        public func size() -> i32 => 3\nstruct Main : Kit.Window\n    internal alias Kit = Widgets\n", "QualificationRequired_Kd: internal alias Kit = Widgets")]
    [InlineData("later-private-i", Widgets + "group Toolkit\n    alias Kit = Widgets\nstruct Main : Toolkit.Kit.Window\n", "InaccessibleBinding_Kd: struct Main : Toolkit.Kit.Window")]
    [InlineData("later-internal-v", Widgets + "group Toolkit\n    internal alias Kit = Widgets\nstruct Main : Toolkit.Kit.Window\nfunc f() -> i32 => Main.size()\n", "")]
    [InlineData("circle-i", "struct A : K.X\nalias K = L\nalias L = K\n", "CyclicBinding_Kd: *")]
    public void ABaseClauseNamesAnAlias(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(form, program + "public func main() => ()\n", records);

    // SPEC 9.1, 9.4.4, 9.7.1, 18.4.1, 23.1.2: what an alias itself fails has one record, and a use that needs its target rests on it.
    [Theory]
    [InlineData("two-equal-i", "alias O = Kimi.Console\nalias O = Kimi.Console\nfunc f() -> () => O.writeLine(\"x\")\n", "DuplicateBinding_Kd: alias O = Kimi.Console")]
    [InlineData("two-other-i", "alias O = Kimi.Console\nalias O = Kimi.Time\nfunc f() -> () => O.writeLine(\"x\")\nfunc g(value: O.Duration) -> () => ()\n", "DuplicateBinding_Kd: *")]
    [InlineData("one-missing-i", "alias O = Kimi.Console\nalias O = Missing.A\nfunc f() -> () => O.writeLine(\"x\")\n", "DuplicateBinding_Kd: * | UnresolvedBinding_Kd: alias O = Missing.A")]
    [InlineData("beside-a-group-i", "alias G = G\ngroup G\n    public func f() -> () => ()\nfunc g() -> () => G.f()\n", "DuplicateBinding_Kd: *")]
    [InlineData("beside-another-arity-i", "alias Box = Kimi.Console\nstruct Box<T>\nfunc f(value: Box<i32>) -> () => Box.writeLine(\"x\")\n", "DuplicateBinding_Kd: *")]
    [InlineData("ancestor-group-i", "open struct Page\n    public alias Output = Kimi.Console\nstruct Cover : Page\n    group Output\n", "DuplicateBinding_Kd: group Output")]
    [InlineData("ancestor-alias-i", "open struct Page\n    public group Output\nstruct Cover : Page\n    alias Output = Kimi.Console\n", "DuplicateBinding_Kd: alias Output = Kimi.Console")]
    [InlineData("ancestor-private-v", "open struct Page\n    alias Output = Kimi.Console\nstruct Cover : Page\n    alias Output = Kimi.Console\n    func f() -> () => Output.writeLine(\"x\")\n", "")]
    [InlineData("self-i", "alias A = A\nfunc f() -> () => A.x()\n", "CyclicBinding_Kd: alias A = A")]
    [InlineData("circle-i", "alias A = B\nalias B = A.X\nfunc f() -> () => A.x()\nfunc g() -> () => B.x()\n", "CyclicBinding_Kd: *")]
    [InlineData("own-argument-i", "struct Box<T>\n    public group G\n        public struct N\nalias A = Box<A.N>.G\nfunc f(value: A.N) -> () => ()\n", "CyclicBinding_Kd: alias A = Box<A.N>.G")]
    [InlineData("missing-i", "alias Console = Missing.Console\nfunc f() -> () => Console.line(1)\nfunc g(value: Console.Nope) -> () => ()\n", "UnresolvedBinding_Kd: alias Console = Missing.Console")]
    [InlineData("missing-root-path-i", "alias Bad = Missing.Deep\nfunc f() -> () => ::Bad.f()\nfunc g(value: ::Bad.Part) -> () => ()\n", "UnresolvedBinding_Kd: alias Bad = Missing.Deep")]
    [InlineData("inaccessible-i", "group A\n    group Hidden\n        public func one() -> i32 => 1\nalias H = A.Hidden\nfunc f() -> i32 => H.one()\n", "InaccessibleBinding_Kd: alias H = A.Hidden")]
    [InlineData("missing-member-i", "alias O = Kimi.Console\nfunc f() -> () => O.nope()\nfunc g(value: O.Nope) -> () => ()\n", "UnresolvedBinding_Kd: func f() -> () => O.nope() | UnresolvedBinding_Kd: func g(value: O.Nope) -> () => ()")]
    [InlineData("wider-i", "group App\n    group Hidden\n    public alias Shown = Hidden\n", "InaccessibleBinding_Kd: public alias Shown = Hidden")]
    [InlineData("wider-argument-i", Other + "struct Hidden\npublic alias H = Other<Hidden>.G\n", "InaccessibleBinding_Kd: public alias H = Other<Hidden>.G")]
    [InlineData("between-v", "alias Near = Kimi.Console\npublic alias Out = Near\nfunc f() -> () => Out.writeLine(\"x\")\n", "")]
    [InlineData("grouped-type-i", "alias H = (G)\ngroup G\n    public func one() -> i32 => 1\nfunc f() -> i32 => H.one()\n", "InvalidTypeFormation_Kd: alias H = (G)")]
    public void AnAliasHasItsOwnRecord(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(form, program + "public func main() => ()\n", records);

    [Fact]
    public void OrdinaryCoreGroupAndExplicitStagesKeepTheirMeaning()
    {
        var c = Parse("alias Core\ngroup Core\n    public func writeLine(text: string) => ()\nwriteLine(\"user\")\n::Kimi.Console.writeLine(\"library\")");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var calls = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().ToArray();
        Assert.NotSame(c.Library.WriteLine, calls[0].CallOf()!.Target);
        Assert.Same(c.Library.WriteLine, calls[1].CallOf()!.Target);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MandatoryDefaultsShareTheAdditionalStage(bool explicitKimi)
    {
        var c = Compilation.CreateForTest();
        c.Project.ProjectFile.Alias = ["Extras"];
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Aliases.kimi", (explicitKimi ? "alias Kimi\n" : string.Empty) + "group Extras\n    public group Console\nConsole.writeLine(\"x\")"));
        Assert.Equal(explicitKimi, c.Bind().IsComplete);
    }

    [Theory]
    [InlineData("alias A = Kimi.Console\ngroup A\nA.writeLine(\"x\")", false)]
    [InlineData("alias A = G\ngroup G\n    private func f() => ()\nA.f()", false)]
    [InlineData("alias A = G\ngroup G\n    public func f() => ()\nA.f()", true)]
    [InlineData("alias A = G\nalias Open\ngroup G\n    public func f() => ()\ngroup Open\n    public group A\n        public func f() => ()\nA.f()", true)]
    [InlineData("alias G = G\ngroup G\n    public func f() => ()\nG.f()", false)]
    [InlineData("#if false\nalias A = Missing\nalias A = Kimi.Console\nA.writeLine(\"x\")", true)]
    [InlineData("alias O = Kimi.Console\nstruct S\n    public func writeLine(self: ref/Self, text: string) => ()\nfunc call(O: ref/S) => O.writeLine(\"x\")", false)]
    public void LookupRetainsAccessStagesAndBothNamespaces(string source, bool valid)
    {
        var c = Parse(source);
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    [Fact]
    public void FunctionValueBindingAndSourceReloadRetainTheOriginalDeclaration()
    {
        var c = Parse("alias O = ::Kimi.Console\nlet f: (ref/string) -> () = O.writeLine\nf(\"x\")");
        for (var pass = 0; pass < 2; pass++)
        {
            Assert.True(c.Bind().IsComplete, Describe(c));
            Assert.Contains(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MemberAccessKoto>(), x => ReferenceEquals(x.SymbolOf(), c.Library.WriteLine));
            Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), x => x.ValueCallOf() is not null);
            c.Kotonoha.OnDeserialized(c);
        }
    }

    // A group and a Kotonoha; then Types: a chain, a diamond (B and C meet in D), a deep target, an Origin, a Function Type, a member behind a path that binds arguments, and a projection.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("alias K = Kimi\nalias O = K.Console\nalias Kimi.Console\nO.writeLine(\"a\")\nwriteLine(\"b\")")]
    [InlineData(
        "alias A = i32\nalias B = (A, A)\nalias C = [2 of A]\nalias D = (B, C)\nalias Deep = Array<Option<(D, Array<Option<(B, [4 of D])>>)>>\nalias Fixed = ref{static}/D\nalias Ask = (D) -> B\n" +
        "contract Source\n    associate Item\nstruct Numbers\n    Self is Source\n    associate Item is D\nstruct Reader<S>\n    S is Source\n    public alias Items = Array<S.Item>\nalias Part = Reader<Numbers>.Items\n" +
        "func f(a: ref/Deep, b: Fixed, c: ref/Reader<Numbers>.Items, d: ref/Part, ask: Ask) -> D => ((1, 2), [3, 4])\nlet n: A = 1\nlet o = Option<D>.None")]
    public void WarmAliasResolutionAllocatesNothing(string source)
    {
        var c = Parse(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
    }

    [Fact]
    public void NativeOutputKeepsUtf8LabelsAndCleanup()
    {
        ScalarEmissionTest.EmitFixture("NamedAliasesOutput", "alias O = Kimi.Console\nalias ::Kimi.Console\nlet message = \"Hello 日本語\"\nO.writeLine(text: message)\nwriteLine(\"\")\n::Kimi.Console.writeLine(\"done\")", "Hello 日本語\n\ndone\n");
    }

    [Fact]
    public void EffectiveDefaultsAreNormalizedWithoutChangingSavedAdditions()
    {
        Assert.Equal(Compilation.EffectiveAliases([]), Compilation.EffectiveAliases(["Kimi", "::Kimi", "Kimi"]));
        var empty = Tinyhand.TinyhandSerializer.Serialize(new ProjectFile());
        var explicitKimi = Tinyhand.TinyhandSerializer.Serialize(new ProjectFile { Alias = ["Kimi"] });
        Assert.False(empty.AsSpan().SequenceEqual(explicitKimi));
        var saved = Tinyhand.TinyhandSerializer.Serialize(new ProjectFile { Alias = ["Kimi.Console"] });
        var restored = Tinyhand.TinyhandSerializer.Deserialize<ProjectFile>(saved)!;
        Assert.Equal(new[] { "Kimi.Console" }, restored.Alias);
        Assert.Equal(new[] { "Kimi", "Kimi.Console" }, Compilation.EffectiveAliases(restored.Alias));
    }

    [Fact]
    public void MigratedExamplesAndMilestonesRetainValidSyntax()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        var count = 0;
        foreach (var folder in new[] { "docs/examples", "tests/milestones" })
        {
            var previousCount = count;
            foreach (var path in Directory.EnumerateFiles(Path.Combine(root, folder), "*.kimi", SearchOption.AllDirectories))
            {
                if (Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar).Contains("bin"))
                {
                    continue;
                }

                var c = Compilation.CreateForTest();
                Assert.True(c.Prepare(TargetProfile.Windows.Target));
                c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, File.ReadAllText(path));
                Assert.True(TestDiagnostics.Of(c).Length == 0, path + ": " + string.Join("; ", TestDiagnostics.Of(c).Select(x => x.Message)));
                count++;
            }

            Assert.True(count > previousCount, folder + " contains no source examples.");
        }
    }

    private static Compilation Parse(string source)
        => CompilationTestHelper.Parse(source, "Aliases.kimi");

    private static string Describe(Compilation c)
        => string.Join("; ", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
