// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class BaseInputFormationBindingTest
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NormalizedBaseCannotHideInvalidQualifier(bool reverseOrder)
    {
        const string middle = "open struct Generic<T>\nopen struct Middle: Generic<Source<string>.(Origin).Item>\n";
        const string child = "struct S: Middle\n    Self is C\n";
        var c = MinimalEmissionTest.Analyze(Prefix + "contract C\n" + (reverseOrder ? child + middle : middle + child));
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(BindingState.Invalid, Type(c).StateOf());
        Assert.False(Definition(c).IsVerified);
        Assert.False(c.Bind().IsComplete);
        Assert.False(Definition(c).IsVerified);
        var restored = CompilationTestHelper.Reload(c);
        Assert.False(restored.Bind().IsComplete);
        Assert.Equal(BindingState.Invalid, Type(restored).StateOf());
        Assert.False(Definition(restored).IsVerified);
    }

    [Theory]
    [InlineData("Source<string>.(Origin).Item", false)]
    [InlineData("(Source<string>.(Origin).Item, i32)", false)]
    [InlineData("[2 of Source<string>.(Origin).Item]", false)]
    [InlineData("Source<i32>.(Origin).Item", true)]
    [InlineData("(Source<i32>.(Origin).Item, i32)", true)]
    [InlineData("[2 of Source<i32>.(Origin).Item]", true)]
    public void NestedBaseProjectionArgumentsRetainValidity(string argument, bool valid)
    {
        var c = MinimalEmissionTest.Analyze(Prefix + "open struct Generic<T>\ncontract C\nstruct S: Generic<" + argument + ">\n    Self is C");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        Assert.Equal(valid, Definition(c).IsVerified);
    }

    [Theory]
    [InlineData("open struct Generic<T>\nstruct S: Generic<Source<i32>.(Origin).Item>\n    Self is C")]
    [InlineData("open struct Generic<T>\nstruct S<U>: Generic<Source<U>.(Origin).Item>\n    U is i32\n    Self is C")]
    public void ValidBaseInputsUseDeclarationEvidence(string declaration)
    {
        var c = MinimalEmissionTest.Analyze(Prefix + "contract C\n" + declaration);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(Definition(c).IsVerified);
        var restored = CompilationTestHelper.Reload(c);
        Assert.True(restored.Bind().IsComplete);
        Assert.True(Definition(restored).IsVerified);
    }

    [Fact]
    public void ReplacingBaseQualifierRestoresSameCertificate()
    {
        const string source = Prefix + "contract C\nopen struct Generic<T>\nstruct S: Generic<Source<i32>.(Origin).Item>\n    Self is C";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete);
        var definition = Definition(c);
        var structure = Type(c);
        var original = structure.Bases[0];
        var donor = MinimalEmissionTest.Analyze(source.Replace("Source<i32>", "Source<string>", StringComparison.Ordinal));
        var replacement = Type(donor).Bases[0];
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(structure, original, replacement));
        Assert.False(c.Bind().IsComplete);
        Assert.False(definition.IsVerified);
        Assert.True(KotoHelper.Replace(structure, replacement, original));
        Assert.True(c.Bind().IsComplete);
        Assert.Same(definition, Definition(c));
        Assert.True(definition.IsVerified);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmBaseInputChecksAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(Prefix + "contract C\nopen struct Generic<T>\nstruct S: Generic<Source<i32>.(Origin).Item>\n    Self is C");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Base input formation failed.");
            }
        }));
    }

    // SPEC 9.5: a clause bound inside another struct's clause: a Name in U's, W, stops at the W that D inherits from Q, whose clause
    // reads D.U.X; without that member it is the outer W. The declarations in the reverse order have the same records.
    [Theory]
    [InlineData(ThroughW + "open struct Q<T>\n    public struct W2\n    public init() => ()\nstruct D: Q<D.U.X>\n" + ThroughU)]
    [InlineData(ThroughW + "open struct Q<T>\n    public struct W\n    public init() => ()\nstruct D: Q<D.U.X>\n" + ThroughU, "QualificationRequired_Kd")]
    public void AClauseBoundInsideAnotherReadsItsBase(string source, params string[] codes)
    {
        Assert.Equal(codes, Codes(source));
        Assert.Equal(codes, Codes(string.Join('\n', Regex.Split(source.TrimEnd('\n'), "\n(?! )").Reverse())));

        static IEnumerable<string> Codes(string source) => DiagnosticCorpus.LocatedRecords(source + "\npublic func main() => ()\n").Select(static x => x.Split(' ')[0]).Order();
    }

    // SPEC 9.5, 9.6, 18.2.1 (the owner's O-1292; O-1171 (A) before): an alias's target is found by directly declared names alone, so a member
    // that a struct inherits is missing there, whatever opens the struct's base: an alias of the document, of another one or a default, or a
    // chain of two bases. It is one record at the path up to that member, and a use or a base clause that finds its Name only through the
    // alias rests on it. `inherited` lists each such path with the path of its declaration, which the second half writes in its place;
    // `records` is that program's. There the opened members take part in the lookup of the bases: two of one Name in stage 5 are ambiguous,
    // one stands before a default alias's (a second Q). The row without a path is the row before it without its alias.
    [Theory]
    [InlineData("alias D.G\nalias Names\n" + Opened + OpenedD + One, "", "", "D.G Names.Q.G")]
    [InlineData("alias D.G\n" + One, "alias Names\n" + Opened + OpenedD, "", "D.G Names.Q.G")]
    [InlineData("alias D.G\n" + Opened + OpenedD + One, "", "Names", "D.G Names.Q.G")]
    [InlineData(Opened + OpenedD + One, "", "Names D.G", "D.G Names.Q.G")]
    [InlineData("alias E.H\nalias D.G\nalias Names\n" + Opened + OpenedR + OpenedD + OpenedE + One, "", "", "E.H Names.Q.G.R.H, D.G Names.Q.G")]
    [InlineData("alias D.G\n" + OpenedE, "alias E.H\nalias Names\n" + Opened + OpenedR + OpenedD, "", "E.H Names.Q.G.R.H, D.G Names.Q.G")]
    [InlineData("alias D.G\nalias Names\n" + Opened + OpenedQ + OpenedD + One, "", "", "D.G Names.Q.G", "AmbiguousBinding_Kd Q")]
    [InlineData("alias D.G\nalias Names\n" + Opened + OpenedQ + "        public init() => ()\nopen struct E: Q\n    public init(): base() => ()\nstruct D: E\n    public init(): base() => ()\n" + One, "", "", "D.G Names.Q.G", "AmbiguousBinding_Kd Q")]
    [InlineData("alias D.G\n" + OpenedE, "alias E.H\nalias Names\n" + Opened + OpenedR + "                    public open struct Q\n                        public init() => ()\n" + OpenedD, "", "E.H Names.Q.G.R.H, D.G Names.Q.G", "AmbiguousBinding_Kd Q")]
    [InlineData("alias D.G\n" + Opened + OpenedQ + OpenedD + One, "", "Names", "D.G Names.Q.G")]
    [InlineData("alias D.G\nalias E.H\n" + Opened + OpenedR + "        public init() => ()\n    public open struct R\n        public group H\n            public open struct Q\n                public group G\n                public init() => ()\n" + OpenedD + OpenedE, "", "Names", "D.G Names.Q.G, E.H Names.R.H")]
    [InlineData("alias D.G\n" + Opened + OpenedHeir + OpenedD + One, "", "Names", "D.G Names.Q.G")]
    [InlineData("alias D.G\nalias E.H\n" + "group Names\n    public open struct Q\n        public init() => ()\n    public open struct P\n        public group H\n            public open struct Q\n                public group G\n                    public func one() -> i32 => 1\n                public init() => ()\n" + OpenedD + "struct E: P\n    public init(): base() => ()\n" + One, "", "Names", "E.H Names.P.H, D.G Names.P.H.Q.G")]
    public void AnAliasTargetIsADeclaredMember(string source, string other, string defaultAliases, string inherited, params string[] records)
    {
        var paths = inherited.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(static x => x.Split(' ')).ToArray();
        Assert.Equal(paths.Select(static x => "UnresolvedBinding_Kd " + x[0]).Order(StringComparer.Ordinal), Bound(source, other, defaultAliases));
        Assert.Equal(records, Bound(Declared(source), Declared(other), Declared(defaultAliases)));

        string Declared(string text) => paths.Aggregate(text, static (x, path) => x.Replace(path[0], path[1], StringComparison.Ordinal));

        static string[] Bound(string source, string other, string defaultAliases)
        {
            var c = Compilation.CreateForTest();
            c.Project.ProjectFile.Alias = defaultAliases.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.True(c.Prepare(TargetProfile.Windows.Target));
            c.Kotonoha.AddSource(new SourceDocument("Main.kimi", source));
            c.Kotonoha.AddSource(new SourceDocument("Other.kimi", other));
            var complete = c.Bind().IsComplete;
            string[] found = [.. c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}").Order(StringComparer.Ordinal)];
            Assert.Equal(found.Length == 0, complete);
            return found;
        }
    }

    // SPEC 9.4.2, 9.6: T derives from Q, so Q's own protected N is reached, not R's private one: in T's own Constraint (rx1) and in a
    // struct nested in T (rx1b).
    [Theory]
    [InlineData("contract K<T>\ncontract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q: R\n    protected open struct N\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public func far(self) -> i32 => 2\n        public init() => ()\n    public init() => ()\n    struct T: Q\n        Self is K<Q.N>\n        public init(): base() => ()", "T")]
    [InlineData("contract K<T>\ncontract HasBase\n    associate Parent\nstruct Source\n    Self is HasBase\n    associate HasBase.Parent is Q\nopen struct Q: R\n    protected open struct N\n        public init() => ()\n    public init() => ()\nopen struct R\n    private open struct N\n        public func far(self) -> i32 => 2\n        public init() => ()\n    public init() => ()\n    struct T: Q\n        public init(): base() => ()\n        struct U\n            Self is K<Q.N>", "U")]
    public void AConstraintInADerivedStructSelectsTheNearDeclaration(string source, string owner)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var clause = Assert.IsType<IsKoto>(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().Single(x => x.Name == owner).ConstraintNodes.Single());
        var argument = Assert.IsType<GenericsKoto>(clause.Right).TypeArguments.Single();
        Assert.Equal("Q", ((DeclarationContainerKoto)argument.TypeOf()!.Symbol!.Scope.Owner).Name);
    }

    private const string ThroughW = "open struct W\n    public open struct X\n        public init() => ()\n    public init() => ()\n";

    private const string ThroughU = "    public init(): base() => ()\n    public struct U: W\n        public init(): base() => ()";

    private const string Maker = "contract Maker\n    associate Made\n    func make(self: ref/Self) -> Self.Made\nopen struct Q\n    public struct N\n    public init() => ()\n";

    private const string Oz = "            public open struct Oz\n                public init() => ()\n";

    private const string Opened = "group Names\n    public open struct Q\n        public group G\n            public func one() -> i32 => 1\n";

    private const string OpenedQ = "            public open struct Q\n                public init() => ()\n";

    private const string OpenedHeir = "            public open struct Q: Names.Q\n                public init(): base() => ()\n";

    private const string OpenedR = "            public open struct R\n                public init() => ()\n                public group H\n                    public func two() -> i32 => 2\n";

    private const string OpenedD = "        public init() => ()\nstruct D: Q\n    public init(): base() => ()\n";

    private const string OpenedE = "struct E: R\n    public init(): base() => ()\n";

    private const string One = "public func main() -> ()\n    let x = one()\n";

    private const string Prefix = "open struct Base\ncontract Origin\n    associate Item\nstruct Source<T>\n    T is i32\n    Self is Origin\n    associate Origin.Item is Base\n";

    private static StructKoto Type(Compilation c)
        => Assert.IsType<StructKoto>(c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S"));

    private static BoundConformance Definition(Compilation c)
    {
        var contract = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "C");
        return Assert.IsType<BoundConformance>(c.Binding.GetConformanceDefinition(Type(c).TypeOf()!, contract.SymbolOf()!));
    }
}
