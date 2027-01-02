// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Reflection;
using System.Text;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Csp;
using Xunit;

namespace XunitTest;

/// <summary>What the texts of the library and of a dependency say to the project that uses them (<see cref="WrittenModule"/>): which module a name means, what the project's code can
/// reach, and what the language gives. All states are in memory.</summary>
public sealed class WrittenModuleTest
{
    // A function for each way of reaching one: its letter names it in both texts.
    private const string Reached = """
        public rootgroup A.B
            public func a() -> i32 => 1
        public group C
        rootgroup C.D
            public func b() -> i32 => 1
        rootgroup E
            public func c() -> i32 => 1
        public group E
            internal func d() -> i32 => 1
            func e() -> i32 => 1
        group F
            public func f() -> i32 => 1
        public open struct S
            public init() => ()
            protected func g(self) -> i32 => 1
            protected internal func h(self) -> i32 => 1
            private protected func i(self) -> i32 => 1
        public struct T
            public init() => ()
            protected func j(self) -> i32 => 1
            public group G
                public func k() -> i32 => 1
        public enum Color
            Red
            public func l(self) -> i32 => 1
        func m() -> i32 => 1
        """;

    private const string Uses = """
        func main() => ()
        public struct User : Dep.S
            public init() : base() => ()
            func a_() -> i32 => Dep.A.B.a()
            func b_() -> i32 => Dep.C.D.b()
            func c_() -> i32 => Dep.E.c()
            func d_() -> i32 => Dep.E.d()
            func e_() -> i32 => Dep.E.e()
            func f_() -> i32 => Dep.F.f()
            func g_(self) -> i32 => self.g()
            func h_(self) -> i32 => self.h()
            func i_(self) -> i32 => self.i()
            func j_(x: Dep.T) -> i32 => x.j()
            func k_() -> i32 => Dep.T.G.k()
            func l_(x: Dep.Color) -> i32 => x.l()
            func m_() -> i32 => Dep.m()
        """;

    private static readonly string Folder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "kimi-module", "App"));

    // The project's own declaration goes first, and its first Name hides the library's, which needs no module's name (SPEC 18.2.3); a document can stand for its module.
    [Theory]
    [InlineData(null, "Option", "a.kimi:1")]
    [InlineData(null, "Option.Some", "NoDeclaration")]
    [InlineData(null, "Kimi.Option.Some", "Kimi Core.kimi")]
    [InlineData(null, "Array.append", "Kimi Array.kimi, asked")]
    [InlineData(null, "Storage.stride", "Kimi Storage.kimi, asked")]
    [InlineData(null, "Array.sort", "SeveralDeclarations of Kimi")]
    [InlineData(null, "Array.length", "GivenByTheLanguage of Kimi length: isize")]
    [InlineData(null, "Kimi . Dictionary<K,V> . capacity", "GivenByTheLanguage of Kimi capacity: isize")]
    [InlineData(null, "Kimi.Slice.capacity", "NoDeclaration of Kimi")]
    [InlineData(null, "Nix.far", "NoDeclaration")]
    [InlineData(null, "Array.push", "NoDeclaration of Kimi")]
    [InlineData(null, "Dep.G.one", "Dep dep.kimi:2")]
    [InlineData(null, "Dep.Option", "NoDeclaration of Dep")]
    [InlineData("../Dep/dep.kimi", "G.one", "Dep dep.kimi:2")]
    [InlineData("../Dep/dep.kimi", null, "Dep dep.kimi")]
    [InlineData("../Dep/Dep.kimiproj", null, "DependencyFile")]
    [InlineData("compiler://Kimi/0.0.2/Array.kimi", "Array.append", "Kimi Array.kimi")]
    [InlineData("compiler://Kimi/0.0.1/Array.kimi", null, "NotThere")]
    public void ANameMeansADeclarationOfItsModule(string? document, string? declaration, string expected)
    {
        var (_, project) = Project("struct Option\n    let own: i32 = 1\n", ("dep.kimi", "public group G\n    public func one() => 1\n"));
        var (failure, place) = project.Find(document is null ? null : document.Contains("//", StringComparison.Ordinal) ? SourceIdentity.FromPath(document) : At(document), declaration);
        var line = place?.Declaration is not { } one || place.Module.Name == "Kimi" ? string.Empty : $":{one.In.Text!.GetPosition(one.Written.Start).Line + 1}";
        var found = place is null ? $"{failure!.Reason}{(failure.Module is null ? string.Empty : " of " + failure.Module)}{(failure.Given is null ? string.Empty : " " + failure.Given)}" :
            $"{(place.Module.Name is { } module ? module + " " : string.Empty)}{Path.GetFileName(place.Document!.Value.Value)}{line}{(place.Asked is null ? string.Empty : ", asked")}";
        Assert.Equal(expected, found);
    }

    // A dependency that could not be resolved is no module without declarations.
    [Fact]
    public void AModuleThatIsNotReadSaysSo()
    {
        var (session, state) = DeclarationPlacesTest.Close(At("App.kimiproj"), new() { [At("App.kimiproj")] = "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\"} Dependencies={Dep={PackageId=\"dep\" PackageVersion=\"1\" Project=\"../Dep/Dep.kimiproj\"}}", [At("a.kimi")] = string.Empty });
        var project = Written(session, state);
        Assert.Equal([("Kimi", false), ("Dep", false)], project.Modules);
        Assert.Equal(EditReason.ModuleNotRead, project.Find(null, "Dep.G").Failure!.Reason);
        Assert.Null(project.Module("Dep"));
        Assert.Null(project.Find(null, "Array").Failure);
    }

    // What no text declares is told at the Type to which the language gives it, and a part of its Name finds the Type (SPEC 4.7, 4.9.5). What is inside is counted as far as it is reached.
    [Fact]
    public void WhatTheLanguageGivesIsToldAtItsType()
    {
        var (_, project) = Project(string.Empty);
        var kimi = project.Find("Kimi", null, null).Place!;
        var types = Entries(new(kimi, OutlineDetail.Normal, null)).Where(static x => x.Given is not null).ToDictionary(static x => x.Declaration!);
        Assert.Equal(["Kimi.Array", "Kimi.Dictionary", "Kimi.Slice"], types.Keys);
        Assert.Equal(["length: isize", "isEmpty: bool", "indices: ResolvedRange", "capacity: isize"], types["Kimi.Array"].Given!);
        Assert.Equal(["Kimi.Array", "Kimi.Dictionary"], Entries(new(kimi, OutlineDetail.Normal, "capacity")).Where(static x => x.Given is not null).Select(static x => x.Declaration));
        var array = new Outline(project.Find(null, "Kimi.Array").Place!, OutlineDetail.Normal, null);
        Assert.Equal(array.Count - 1, types["Kimi.Array"].Inside);
        Assert.InRange(array.OutOfReach, 1, array.Searched - array.Count);
    }

    // What directives exclude of a module is told by its own Conditions: the library's are those of the target alone, a dependency's its own settings (SPEC 19.2).
    [Theory]
    [InlineData("x86_64-pc-windows-msvc", "")]
    [InlineData("x86_64-unknown-linux-musl", "Kimi.Windows")]
    public void AModuleIsExcludedByItsOwnConditions(string target, string excluded)
    {
        var (session, state) = Close(string.Empty, ("dep.kimi", "#if own\npublic func f() => 1\n#if not own\npublic struct S\n#if nix\npublic struct T\n"));
        var project = session.Written(state, target, false, CancellationToken.None);
        Assert.Equal(excluded, string.Join(' ', Entries(new(project.Find("Kimi", null, null).Place!, OutlineDetail.Minimal, null)).Where(static x => x.Excluded is not null).Select(static x => x.Declaration)));
        Assert.Equal(["Dep.S False", "Dep.T True"], Entries(new(project.Find("Dep", null, null).Place!, OutlineDetail.Minimal, null)).Select(static x => $"{x.Declaration} {x.Excluded?.InError == true}"));
    }

    // SPEC 9.4.1: the access words decide the same as a check does of a use in a struct that derives.
    [Fact]
    public void ADeclarationIsReachedWhereACheckAcceptsItsUse()
    {
        var (session, state) = Close(Uses, ("dep.kimi", Reached));
        var check = session.CheckUnits(state, TargetProfile.Windows.Target, CheckMode.Product, false, TestContext.Current.CancellationToken);
        var refused = check.Document.Units[0].Diagnostics.Select(static x => Uses[..x.Span!.Value.Start].Count(static y => y == '\n')).ToHashSet();
        var accepted = Uses.Split('\n').Select(static (x, i) => (Text: x.Trim(), Line: i)).Where(x => x.Text.StartsWith("func ", StringComparison.Ordinal) && x.Text[6] == '_' && !refused.Contains(x.Line)).Select(static x => x.Text[5..6]);
        var dep = new Outline(Written(session, state).Find("Dep", null, null).Place!, OutlineDetail.Full, null);
        Assert.Equal(accepted, Entries(dep).Select(static x => (x.Declaration ?? x.Path!).Split('.')[^1]).Where(static x => x.Length == 1 && char.IsLower(x[0])));
        Assert.Equal("cghkl", string.Concat(accepted));
        Assert.Equal(11, dep.OutOfReach);
    }

    // The same of the library beside the rule of Binding itself.
    [Fact]
    public void TheLibraryReachesWhatBindingLetsAUserReach()
    {
        var c = CompilationTestHelper.BindSuccess("struct User\n    func use() => ()\n");
        var use = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "use").SymbolOf()!.Scope;
        var accessible = typeof(Binding).GetMethod("Accessible", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var (_, project) = Project("func f() => ()\n");
        var kimi = project.Find("Kimi", null, null).Place!;
        var named = kimi.In.SelectMany(static x => x.Items).ToDictionary(static x => (x.In.File.Value, x.Written.Name.Start));
        var (differences, reached) = (new List<string>(), 0);
        foreach (var node in KotoTree.WalkWithSource(c.Library.Kotonoha.RootKoto))
        {
            // No code names a drop or a specialization: they belong to what their access is.
            if (node is not (FunctionKoto { IsDestructor: true } or FunctionKoto { IsSpecialization: true }) && WrittenDeclarationsTest.NameOf(node.CodeContext.SourceDocument?.SourceText ?? string.Empty, node) is { } name && node.SymbolOf(c) is { LibraryDeclaration: not KimiDeclarationId.TestTempDirectory } &&
                named.GetValueOrDefault((node.CodeContext.SourceDocument!.Path, name.Start)) is { } one)
            {
                var allowed = true;
                for (var at = node; at is not (null or DeclarationContainerKoto { IsRoot: true }) && allowed; at = at.Parent)
                {
                    allowed = at == node || at is DeclarationContainerKoto ? (bool)accessible.Invoke(c.Binding, [at.SymbolOf(c), use, null, null, true, false])! : at is not FunctionKoto;
                }

                reached += allowed ? 1 : 0;
                if (allowed != kimi.Module.Reaches(one))
                {
                    differences.Add($"{one.Called}: {allowed}");
                }
            }
        }

        Assert.Empty(differences);
        Assert.InRange(reached, 250, named.Count - 250);
    }

    // Each name that the outline of the library gives means its declaration alone, with and without the module's name; and no struct may have an init that nobody wrote, which look would not say.
    [Fact]
    public void ANameOfTheLibraryMeansOneDeclaration()
    {
        var (_, project) = Project("func f() => ()\n");
        var outline = new Outline(project.Find("Kimi", null, null).Place!, OutlineDetail.Full, null);
        foreach (var entry in Entries(outline))
        {
            Assert.StartsWith("Kimi.", entry.Declaration, StringComparison.Ordinal);
            foreach (var name in new[] { entry.Declaration!, entry.Declaration![5..] })
            {
                var (failure, place) = project.Find(entry.Document is null ? null : SourceIdentity.FromPath(entry.Document), name);
                Assert.True(failure is null && place!.Document!.Value.Value == entry.File && place.Declaration!.In.Text!.GetPosition(place.Declaration.Written.Start).Line + 1 == entry.Line, $"{name}: {failure?.Reason}");
                Assert.Equal(name == entry.Declaration ? null : name, place.Asked);
            }
        }

        var c = CompilationTestHelper.BindSuccess("func f() => ()\n");
        var structs = KotoTree.Walk(c.Library.Kotonoha.RootKoto).OfType<StructKoto>().Where(static x => x.ImplicitConstructor is not null).Select(static x => x.Name).ToHashSet();
        Assert.DoesNotContain(Entries(outline), x => x.Signature!.Contains("struct ", StringComparison.Ordinal) && structs.Contains(x.Declaration!.Split('.')[^1]));
    }

    private static IEnumerable<OutlineEntry> Entries(Outline outline) => Enumerable.Range(0, outline.Count).Select(x => outline[x]);

    private static WrittenProject Written(Session session, Snapshot state) => session.Written(state, TargetProfile.Windows.Target, false, CancellationToken.None);

    private static (Session Session, WrittenProject Project) Project(string source, params (string File, string Text)[] dependency)
        => Close(source, dependency) is var (session, state) ? (session, Written(session, state)) : default;

    private static (Session Session, Snapshot State) Close(string source, params (string File, string Text)[] dependency)
    {
        const string library = "OutputKind=\"Library\" Targets={\"x86_64-pc-windows-msvc\" \"x86_64-unknown-linux-musl\"} ";
        var files = new Dictionary<SourceIdentity, string>(dependency.Select(static x => KeyValuePair.Create(At("../Dep/" + x.File), x.Text)))
        {
            [At("App.kimiproj")] = library + (dependency.Length == 0 ? string.Empty : "Dependencies={Dep={PackageId=\"dep\" PackageVersion=\"1\" Project=\"../Dep/Dep.kimiproj\"}}"),
            [At("a.kimi")] = source,
            [At("../Dep/Dep.kimiproj")] = library + "PackageId=\"dep\" PackageVersion=\"1\" CompileTimeSettings={own={Bool=true}}",
        };
        if (dependency.Length != 0)
        {
            var inputs = new UnitInputs(DeclarationPlacesTest.Close(At("App.kimiproj"), files).State.Read);
            var resolution = DependencyResolver.Resolve(At("App.kimiproj").Value, inputs, TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, CancellationToken.None);
            files[At(DependencyLock.PathForProject("App.kimiproj"))] = Encoding.UTF8.GetString(DependencyLock.Serialize(resolution));
        }

        return DeclarationPlacesTest.Close(At("App.kimiproj"), files);
    }

    private static SourceIdentity At(string file) => SourceIdentity.FromPath(Path.GetFullPath(Path.Combine(Folder, file)));
}
