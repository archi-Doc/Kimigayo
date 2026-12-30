// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class NamedAliasTest
{
    [Theory]
    [InlineData("Console.writeLine(\"Hello\")")]
    [InlineData("Kimi.Console.writeLine(\"Hello\")")]
    [InlineData("::Kimi.Console.writeLine(text: \"Hello\")")]
    [InlineData("alias Kimi.Console\nwriteLine(\"Hello\")")]
    [InlineData("alias ::Kimi.Console\nwriteLine(\"Hello\")")]
    [InlineData("alias O = Kimi.Console\nO.writeLine(\"Hello\")")]
    [InlineData("alias O = ::Kimi.Console\nO.writeLine(\"Hello\")")]
    [InlineData("alias K = Kimi\nK.Console.writeLine(\"Hello\")")]
    [InlineData("alias O = Kimi.Console\nalias O = ::Kimi.Console\nO.writeLine(\"Hello\")")]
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
    [InlineData("alias K = Kimi\nalias A = K.Console")]
    [InlineData("alias A = Kimi.Copy")]
    [InlineData("alias A = Kimi.Option<i32>")]
    [InlineData("alias A = Kimi.Console.writeLine")]
    [InlineData("alias A = i32")]
    [InlineData("alias A.B = Kimi.Console")]
    [InlineData("alias A = 1 + 2")]
    [InlineData("alias A =\n    Kimi.Console")]
    [InlineData("alias A\n    = Kimi.Console")]
    [InlineData("alias Kimi as K")]
    [InlineData("alias A = Kimi\nalias A = Kimi.Console")]
    [InlineData("alias A = Kimi.Console\nlet x = A")]
    [InlineData("alias A = Kimi.Console\nlet x: A")]
    [InlineData("alias A = Kimi.Console\n::A.writeLine(\"x\")")]
    [InlineData("group Kimi")]
    [InlineData("public alias A = Kimi.Console")]
    [InlineData("group G\n    alias A = Kimi.Console")]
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
    [InlineData("alias O => i32\nlet x = 1", true, "InvalidTypeFormation_Kd")]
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
    // Type arguments too. An inherited member, an associated Type (by its Contract, by its Name or as a family's application) and a Name
    // that only another alias opens are errors there: one record, at the first such component (a projection by its Contract with its
    // Name), and a use of what the alias opens rests on it. `declared` is the path that names the declaration itself. An opening and a
    // named alias read one rule; a configured one is ModuleBindingTest's. `named`: the record of a named one where it differs: its target
    // keeps its `::` (its scopes may hide a root's name), so the record shows it, as in any other Type.
    [Theory]
    [InlineData("D.G", "UnresolvedBinding_Kd D.G", "Base.G")]
    [InlineData("::D.G", "UnresolvedBinding_Kd D.G", "::Base.G", "UnresolvedBinding_Kd ::D.G")]
    [InlineData("D.Mid.G", "UnresolvedBinding_Kd D.Mid", "Base.Mid.G")]
    [InlineData("Heir.In.G", "UnresolvedBinding_Kd Heir.In", "Box<i32>.In.G")]
    [InlineData("Box<D.N>.G", "UnresolvedBinding_Kd D.N", "Box<Base.N>.G")]
    [InlineData("Box<(i32, [2 of ref{static}/D.N])>.G", "UnresolvedBinding_Kd D.N", "Box<(i32, [2 of ref{static}/Base.N])>.G")]
    [InlineData("S.(C).Item.G", "UnresolvedBinding_Kd S.(C).Item", "Base.G")]
    [InlineData("S.Item.G", "UnresolvedBinding_Kd S.Item", "Base.G")]
    [InlineData("Box<S.(C).Item>.G", "UnresolvedBinding_Kd S.(C).Item", "Box<Base>.G")]
    [InlineData("Box<S.Item>.G", "UnresolvedBinding_Kd S.Item", "Box<Base>.G")]
    [InlineData("Box<Kimi.Array<i32>.(Kimi.Iterable).IteratorType{static}>.G", "UnresolvedBinding_Kd Kimi.Array<i32>.(Kimi.Iterable).IteratorType", "Box<Kimi.ArrayIterator<i32>{static}>.G")]
    [InlineData("Box<(Kimi.Array<i32>.(Kimi.Iterable).IteratorType{static}) -> i32>.G", "UnresolvedBinding_Kd Kimi.Array<i32>.(Kimi.Iterable).IteratorType", "Box<(Kimi.ArrayIterator<i32>{static}) -> i32>.G")]
    [InlineData("Box<(Kimi.Array<i32>.(Kimi.Iterable).IteratorType{static}, i32)>.G", "UnresolvedBinding_Kd Kimi.Array<i32>.(Kimi.Iterable).IteratorType", "Box<(Kimi.ArrayIterator<i32>{static}, i32)>.G")]
    [InlineData("Shown.G", "UnresolvedBinding_Kd Shown", "Names.Shown.G")]
    [InlineData("Box<Shown>.G", "UnresolvedBinding_Kd Shown", "Box<Names.Shown>.G")]
    public void ATargetNamesDirectMembersAlone(string target, string record, string declared, string? named = null)
    {
        const string declarations = "contract C\n    associate Item\nopen struct Base\n    public group G\n        public func one() -> i32 => 1\n    public group Mid\n        public group G\n            public func one() -> i32 => 2\n    public struct N\n" +
            "struct D: Base\nstruct S\n    Self is C\n    associate C.Item is Base\nopen struct Box<T>\n    public group G\n        public func one() -> i32 => 3\n    public open struct In\n        public group G\n            public func one() -> i32 => 4\nstruct Heir: Box<i32>\n" +
            "group Names\n    public struct Shown\n        public group G\n            public func one() -> i32 => 5\n";
        Assert.Equal([record], Records(target, "one()"));
        Assert.Equal([named ?? record], Records("X = " + target, "0"));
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
    public void AliasesDoNotLeakAcrossDocumentsAndRegenerationRebindsTargets()
    {
        var c = Parse("alias A = G\nalias O = Kimi.Console\nO.writeLine(\"first\")");
        Assert.False(c.Binding.Bind(BindingMode.Provisional).IsComplete);
        c.Kotonoha.AddSource(new SourceDocument("Generated.kimi", "group G\nConsole.writeLine(\"generated\")"));
        Assert.True(c.Bind().IsComplete, Describe(c));
        c.Kotonoha.AddSource(new SourceDocument("Other.kimi", "O.writeLine(\"error\")"));
        Assert.False(c.Bind().IsComplete);
    }

    [Theory]
    [InlineData("alias A = Kimi.Console\ngroup A", true)]
    [InlineData("alias Kimi = Kimi.Console", true)]
    [InlineData("alias Kimi = Kimi", false)]
    [InlineData("alias A = A\ngroup A", false)]
    [InlineData("alias A = Kimi.Console\ngroup G\n    group A", false)]
    [InlineData("alias A = Missing\ngroup A", false)]
    [InlineData("alias A = Kimi\nalias A = Kimi.Console\ngroup A", false)]
    public void OnlyDistinctValidRootHidingWarns(string source, bool warns)
    {
        var c = Parse(source);
        c.Bind();
        c.Binding.ReportDiagnostics();
        Assert.Equal(warns, TestDiagnostics.Of(c, "Aliases.kimi").Any(x => x.Code == nameof(DiagnosticCode.HiddenNamedAlias_Kd)));
    }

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
    [InlineData("alias A = G\nalias Open\ngroup G\n    public func f() => ()\ngroup Open\n    public group A\n        public func f() => ()\nA.f()", false)]
    [InlineData("alias G = G\ngroup G\n    public func f() => ()\nG.f()", true)]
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

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmAliasResolutionAllocatesNothing()
    {
        var c = Parse("alias O = Kimi.Console\nalias O = ::Kimi.Console\nalias Kimi.Console\nO.writeLine(\"a\")\nwriteLine(\"b\")");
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
