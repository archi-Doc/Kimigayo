// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using System.Text.RegularExpressions;
using Kimi.Build;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public class LibraryEmissionTest
{
    // The Library sources test-library.ps1 emits through the CLI and checks natively, its tests/library-sources.json: each name and source.
    public static TheoryData<string, string> HarnessSources
    {
        get
        {
            var path = DiagnosticCorpus.RepositoryPath("src", "backend", "windows-x64", "tests", "library-sources.json");
            using var sources = JsonDocument.Parse(File.ReadAllBytes(path));
            var rows = new TheoryData<string, string>();
            foreach (var entry in sources.RootElement.EnumerateArray())
            {
                rows.Add(entry.GetProperty("name").GetString()!, entry.GetProperty("source").GetString()!);
            }

            return rows;
        }
    }

    // A Library's module from the generation entry exports no definition but the runtime's memory functions, which every module defines
    // (IMPL 21.4.7; the Tatara plan's decision 24, B7r4), and has no OS entry (DECISIONS R5-M12's class S assertion on the old generator's
    // module, rewritten at G3), for each source the harness emits.
    [Theory]
    [MemberData(nameof(HarnessSources))]
    public void EmitsInspectionWithoutAnOsEntry(string name, string source)
    {
        var c = Analyze(source);
        Assert.True(c.Binding.Startup.IsComplete, name);
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var ir = CompilationTestHelper.WriteIr(c);
        Assert.Matches(@"(?m)^define internal ", ir);
        Assert.Equal(TargetProfile.MemorySymbols, Regex.Matches(ir, @"(?m)^define (?!internal )[^@]*@([\w.]+)\(").Select(static x => x.Groups[1].Value));
        Assert.DoesNotContain("@__kimi_start", ir);
        Assert.DoesNotContain("@__kimi_entry_body", ir);
        Assert.Contains("@_fltused = global i32 0, align 4", ir);
    }

    [Theory]
    [InlineData("()")]
    [InlineData("let pending: i32")]
    [InlineData("Console.writeLine(\"runtime\")")]
    [InlineData("func unused() => missing()")]
    [InlineData("func unused()\n    let text = \"moved\"\n    let taken = text@move\n    Console.writeLine(text)")]
    [InlineData("public group Api\n    public func keep<T>(value: T) -> T => value")]
    [InlineData("struct C<T>\n    public group G\n        public var pair: (i32, i32) = (1, 2)")]
    public void InvalidOrUnsupportedLibraryCannotWrite(string source)
    {
        var c = Analyze(source);
        using var writer = new StringWriter();
        Assert.False(c.Generate(writer));
        Assert.Empty(writer.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManifestUsesTheVerifiedOutputKind(bool testBuild)
    {
        var c = Analyze(testBuild ? "#Test\nfunc sample() => $expect(true)" : "public func main(x: i32) -> i32 => x", testBuild);
        var directory = Path.Combine(Path.GetTempPath(), "kimi-library-" + Guid.NewGuid().ToString("N"));
        c.Project.Directory = directory;
        try
        {
            Assert.True(EmissionArtifacts.Publish(c, null), MinimalEmissionTest.Describe(c));
            var paths = ArtifactPaths.Create(c.Project, TargetProfile.Windows);
            using var manifest = JsonDocument.Parse(File.ReadAllBytes(paths.Manifest));
            var root = manifest.RootElement;
            Assert.Equal(testBuild ? "Application" : "Library", root.GetProperty("outputKind").GetString());
            Assert.Equal(testBuild ? TargetProfile.Windows.EntrySymbol : null, root.GetProperty("entry").GetString());
            Assert.Equal(testBuild ? TargetProfile.Windows.Subsystem : null, root.GetProperty("subsystem").GetString());
            Assert.Equal(ArtifactFiles.Hash(paths.Ir), root.GetProperty("irSha256").GetString());
            Assert.False(File.Exists(paths.Record));
            if (testBuild)
            {
                NativeToolchain.ValidateManifest(root);
            }
            else
            {
                Assert.Throws<InvalidDataException>(() => NativeToolchain.ValidateManifest(root));
            }
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    private static Compilation Analyze(string source, bool testBuild = false)
    {
        var c = Compilation.CreateForTest();
        c.Project.ProjectFile.OutputKind = OutputKind.Library;
        c.IsTestBuild = testBuild;
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Library.kimi", source));
        c.Bind();
        if (testBuild)
        {
            c.Binding.CheckTestStartup();
        }
        else
        {
            c.Binding.CheckStartup(OutputKind.Library);
        }

        // A test build's catalog is discovered after acceptance, as `Compilation.Check` discovers it: MIR code generation reads the discovery of the
        // version it generates (DECISIONS R5-M136).
        if (c.Analyze().IsVerified && testBuild)
        {
            c.Tests.Discover(c);
        }

        return c;
    }
}
