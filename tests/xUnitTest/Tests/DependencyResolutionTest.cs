// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public sealed class DependencyResolutionTest : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-graph-" + Guid.NewGuid().ToString("N"));

    public DependencyResolutionTest() => Directory.CreateDirectory(this.directory);

    public void Dispose() => Directory.Delete(this.directory, true);

    [Fact]
    public void DiamondAndReferenceAliasesShareOneIdentity()
    {
        this.Write("Leaf", "leaf");
        this.Write("Left", "left", Edge("Shared", "Leaf", "leaf"));
        this.Write("Right", "right", Edge("Other", "Leaf", "leaf"));
        var root = this.Write("Root", "root", Edge("Left", "Left", "left") + Edge("Right", "Right", "right") + Edge("Again", "Left", "left"));
        var result = Resolve(root);
        Assert.True(result.Product.IsResolved, Describe(result.Product));
        Assert.True(result.Test.IsResolved, Describe(result.Test));
        Assert.Equal(4, result.Product.Nodes.Length);
        var rootNode = result.Product.Nodes[0];
        Assert.Equal(rootNode.Edges["Left"], rootNode.Edges["Again"]);
        Assert.False(rootNode.Edges.ContainsKey("Shared"));
        foreach (var node in result.Product.Nodes)
        {
            Assert.Same(node.Input, result.Test.Nodes.Single(x => x.Key == node.Key).Input);
        }
    }

    [Theory]
    [InlineData("Missing", "missing", "1", "InvalidProjectInput")]
    [InlineData("Leaf", "other", "1", "IdentityMismatch")]
    [InlineData("Leaf", "leaf", "V1", "IdentityMismatch")]
    public void RequestedIdentityMustMatchTheLoadedProject(string folder, string id, string version, string reason)
    {
        this.Write("Leaf", "leaf");
        var root = this.Write("Root", "root", Edge("Use", folder, id, version));
        var result = Resolve(root);
        Assert.Equal(reason, Failure(result.Product).Code);
        Assert.Equal("ProductUnresolved", Failure(result.Test).Code);
    }

    [Theory]
    [InlineData("OutputKind=\"Application\"", "NotLibrary")]
    [InlineData("Targets={\"x86_64-unknown-linux-gnu\"}", "TargetMismatch")]
    [InlineData("LangVersion=\"future\"", "LanguageMismatch")]
    [InlineData("LangVersion=\"0.0.1\"", "LanguageMismatch")]
    public void EveryDependencyUsesTheRequiredEnvironment(string settings, string reason)
    {
        this.Write("Leaf", "leaf", settings: settings);
        var root = this.Write("Root", "root", Edge("Use", "Leaf", "leaf"));
        Assert.Equal(reason, Failure(Resolve(root).Product).Code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelfAndIndirectCyclesAreRejected(bool self)
    {
        this.Write("A", "a", self ? Edge("SelfReference", "A", "a") : Edge("Next", "B", "b"));
        this.Write("B", "b", Edge("Back", "A", "a"));
        var root = this.Write("Root", "root", Edge("Start", "A", "a"));
        var result = Resolve(root);
        Assert.Equal("Cycle", Failure(result.Product).Code);
        Assert.Contains("root -> Start", Failure(result.Product).Message);
        Assert.Contains(self ? "a@1 -> a@1" : "b@1 -> a@1 -> b@1", Failure(result.Product).Message);
    }

    [Fact]
    public void ReferenceBackToRootReportsItsPath()
    {
        var root = this.Write("Root", "root", Edge("Again", "Root", "root"));
        var result = Resolve(root);
        Assert.Equal("Cycle", Failure(result.Product).Code);
        Assert.Contains("root -> Again", Failure(result.Product).Message);
    }

    [Fact]
    public void TwoVersionsRemainDistinct()
    {
        this.Write("V1", "library");
        this.Write("V2", "library", version: "2");
        var root = this.Write("Root", "root", Edge("Old", "V1", "library") + Edge("New", "V2", "library", "2"));
        var result = Resolve(root);
        Assert.True(result.Product.IsResolved, Describe(result.Product));
        Assert.Equal(3, result.Product.Nodes.Length);
        Assert.NotEqual(result.Product.Nodes[0].Edges["Old"], result.Product.Nodes[0].Edges["New"]);
    }

    [Theory]
    [InlineData("source")]
    [InlineData("setting")]
    [InlineData("edge")]
    public void SameReleaseConflictsIdentifyBothPaths(string change)
    {
        this.Write("A", "library", source: "first");
        this.Write("B", "library", dependencies: change == "edge" ? Edge("Extra", "Leaf", "leaf") : string.Empty, settings: change == "setting" ? "CompileTimeSettings={Feature={Bool=true}}" : string.Empty, source: change == "source" ? "second" : "first");
        var root = this.Write("Root", "root", Edge("First", "A", "library") + Edge("Second", "B", "library"));
        var result = Resolve(root);
        Assert.Equal("ConflictingInput", Failure(result.Product).Code);
        Assert.Contains("root -> First", Failure(result.Product).Message);
        Assert.Contains("root -> Second", Failure(result.Product).Message);
    }

    [Fact]
    public void EquivalentRelocatedInputsMergeAndStillCheckTheirChildren()
    {
        this.Write("Leaf1", "leaf", source: "same");
        this.Write("Leaf2", "leaf", source: "same");
        this.Write("A", "library", Edge("Child", "Leaf1", "leaf"), source: "same");
        this.Write("B", "library", Edge("Child", "Leaf2", "leaf"), settings: "Optimization=\"O0\" OutputPath=\"elsewhere.ll\"", source: "same");
        var root = this.Write("Root", "root", Edge("First", "A", "library") + Edge("Second", "B", "library"));
        Assert.True(Resolve(root).Product.IsResolved);
        File.WriteAllText(Path.Combine(this.directory, "Leaf2", "main.kimi"), "changed");
        Assert.Equal("ConflictingInput", Failure(Resolve(root).Product).Code);
    }

    // SPEC 18.4.2 (DECISIONS R9-M33): two inputs of one release have one content. With no decided difference (configuration, listing,
    // or the bytes of a pair both read), a pair holding a failed read leaves the comparison undecided: a failure naming the project
    // files, never the source. A decided difference at a later pair is the conflict. Fail-before: each row was B's load failure
    // (InvalidProjectInput), its note naming B's main.kimi.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnreadSourceLeavesASameReleaseComparisonUndecided(bool differs)
    {
        this.Write("A", "library", source: "same");
        var b = this.Write("B", "library", source: "same");
        if (differs)
        {
            File.WriteAllText(Path.Combine(this.directory, "A", "x.kimi"), "first");
            File.WriteAllText(Path.Combine(this.directory, "B", "x.kimi"), "second");
        }

        var root = this.Write("Root", "root", Edge("First", "A", "library") + Edge("Second", "B", "library"));
        ResolutionFailure failure;
        using (new FileStream(Path.Combine(this.directory, "B", "main.kimi"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            failure = Failure(Resolve(root).Product);
        }

        Assert.Equal(differs ? "ConflictingInput" : "InvalidProjectInput", failure.Code);
        if (!differs)
        {
            Assert.Contains("Inputs for library@1 cannot be compared: ", failure.Message, StringComparison.Ordinal);
            Assert.EndsWith($"; a source of '{b}' could not be read.", failure.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("main.kimi", failure.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TestOnlyFailureDoesNotInvalidateProductResolution()
    {
        var root = this.Write("Root", "root", settings: "TestDependencies={Missing={PackageId=\"missing\" PackageVersion=\"1\" Project=\"missing.kimiproj\"}}");
        var result = Resolve(root);
        Assert.True(result.Product.IsResolved);
        Assert.Equal("InvalidProjectInput", Failure(result.Test).Code);
    }

    [Fact]
    public void DependencyTestsDoNotPropagate()
    {
        this.Write("Leaf", "leaf", settings: "TestDependencies={Missing={PackageId=\"missing\" PackageVersion=\"1\" Project=\"missing.kimiproj\"}}");
        var root = this.Write("Root", "root", Edge("Leaf", "Leaf", "leaf"));
        var result = Resolve(root);
        Assert.True(result.Product.IsResolved, Describe(result.Product));
        Assert.True(result.Test.IsResolved, Describe(result.Test));
    }

    [Fact]
    public void TestReferencesCannotReassignProductNames()
    {
        this.Write("A", "a");
        this.Write("B", "b");
        var root = this.Write("Root", "root", Edge("Use", "A", "a"), settings: "TestDependencies={" + Edge("Use", "B", "b") + "}");
        var result = Resolve(root);
        Assert.True(result.Product.IsResolved);
        Assert.Equal("ReferenceReassignment", Failure(result.Test).Code);
    }

    [Fact]
    public void PackageInputsStayExplicitlyUnsupported()
    {
        var root = this.Write("Root", "root", "Use={PackageId=\"library\" PackageVersion=\"1\" Package=\"library.kimipkg\"}");
        Assert.Equal("UnsupportedPackage", Failure(Resolve(root).Product).Code);
    }

    [Fact]
    public void ProductSnapshotsExcludeTestsAndRetainTheReadBytes()
    {
        var root = this.Write("Root", "root", settings: "TestSources={\"test.kimi\"}", source: "original");
        File.WriteAllBytes(Path.Combine(this.directory, "Root", "test.kimi"), [0xff]);
        var result = Resolve(root);
        Assert.True(result.Product.IsResolved, Describe(result.Product));
        var source = Assert.Single(result.Product.Nodes[0].Input.Sources);
        File.WriteAllText(Path.Combine(this.directory, "Root", "main.kimi"), "changed");
        Assert.Equal("original", System.Text.Encoding.UTF8.GetString(source.Content!.GetBytes()));
        Assert.Equal("main.kimi", source.LogicalPath);
    }

    [Fact]
    public void DeepGraphsUseAnIterativeTraversal()
    {
        const int Count = 128;
        for (var i = 0; i < Count; i++)
        {
            this.Write("N" + i, "n" + i, i + 1 < Count ? Edge("Next", "N" + (i + 1), "n" + (i + 1)) : string.Empty);
        }

        var result = Resolve(Path.Combine(this.directory, "N0", "N0.kimiproj"));
        Assert.True(result.Product.IsResolved, Describe(result.Product));
        Assert.Equal(Count, result.Product.Nodes.Length);
    }

    [Fact]
    public void ProductOnlyResolutionDoesNotOpenTestDependencyInputs()
    {
        var root = this.Write("Root", "root", settings: "TestDependencies={Tests={PackageId=\"tests\" PackageVersion=\"1\" Project=\"../Tests/Tests.kimiproj\"}}");
        var tests = this.Write("Tests", "tests");
        using var exclusive = new FileStream(tests, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var result = DependencyResolver.Resolve(root, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken, includeTests: false);
        Assert.True(result.Product.IsResolved);
        Assert.Equal("NotRequested", Failure(result.Test).Code);
    }

    // SPEC 23.1.2: each independent failure of a graph is reported, each of a dependency's configuration failures included; the
    // references of a dependency that failed depend on it and are left out.
    [Fact]
    public void EachIndependentGraphFailureIsReported()
    {
        this.Write("Leaf", "leaf");
        this.Write("App", "app", Edge("Gone", "Missing", "missing"), settings: "OutputKind=\"Application\"");
        this.Write("Bad", "bad", settings: "Alias={\" \"} PackageSources={{PackageId=\"a\"}}");
        var edges = Edge("App", "App", "app") + Edge("Bad", "Bad", "bad") + Edge("Missing", "Missing", "missing") + Edge("Wrong", "Leaf", "other");
        var root = this.Write("Root", "root", edges);
        var result = Resolve(root);
        Assert.Equal(
            ["IdentityMismatch", "InvalidConfiguration", "InvalidConfiguration", "InvalidProjectInput", "NotLibrary"],
            result.Product.Failures!.Select(static x => x.Code).Order(StringComparer.Ordinal));
        Assert.Equal("ProductUnresolved", Failure(result.Test).Code);
    }

    // SPEC 23.1.2 (DECISIONS R9-M33): a node whose source cannot be read is still created, so its references are walked and their
    // failures reported. Fail-before: Leaf's load failed at its source and its reference to App was never walked (InvalidProjectInput).
    [Fact]
    public void AnUnreadSourceDoesNotStopItsNodesReferences()
    {
        this.Write("App", "app", settings: "OutputKind=\"Application\"");
        this.Write("Leaf", "leaf", Edge("Bad", "App", "app"));
        var root = this.Write("Root", "root", Edge("Leaf", "Leaf", "leaf"));
        using (new FileStream(Path.Combine(this.directory, "Leaf", "main.kimi"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(["NotLibrary"], Resolve(root).Product.Failures!.Select(static x => x.Code));
        }
    }

    // SPEC 23.1.2: a project that fails to load is one failure, however many references reach it.
    [Fact]
    public void AFailedProjectReachedTwiceIsReportedOnce()
    {
        this.Write("Bad", "bad", settings: "Alias={\" \"}");
        var root = this.Write("Root", "root", Edge("One", "Bad", "bad") + Edge("Two", "Bad", "bad"));
        Assert.Equal("InvalidConfiguration", Failure(Resolve(root).Product).Code);
    }

    // A dependency's configuration failure fails its load, each note at its file (SPEC 23.1.2): a removed setting (Tatara B6b5), a key
    // that is not a name (IMPL 20.1; PLAN G1010) and an ill-typed value (IMPL 20.2; PLAN G1363), never a reader exception.
    [Theory]
    [InlineData("LlvmBin=\"C:/llvm/bin\"", "LlvmBin was removed: Kimi carries its toolchain. Remove the LlvmBin setting.")]
    [InlineData("2=\"a\"", "A setting name in the project file must be a name.")]
    [InlineData("Targets=5", "Targets has an ill-typed value.")]
    public void ADependencysConfigurationFailureFailsItsLoad(string settings, params string[] notes)
    {
        var leaf = this.Write("Leaf", "leaf", settings: settings);
        var partition = Resolve(this.Write("Root", "root", Edge("Leaf", "Leaf", "leaf"))).Product;
        Assert.Equal(
            notes.Select(x => ("InvalidConfiguration", $"Invalid project configuration '{leaf}': {x}")),
            (partition.Failures ?? []).Select(static x => (x.Code, x.Message)));
    }

    // A dependency's text that does not parse is its configuration's failure, the root's form (R9-M12's parse; PLAN G1363).
    [Fact]
    public void ADependencysTextThatDoesNotParseFailsItsConfiguration()
    {
        var leaf = this.Write("Leaf", "leaf", settings: "Alias=" + new string('{', 200) + new string('}', 200));
        var failure = Failure(Resolve(this.Write("Root", "root", Edge("Leaf", "Leaf", "leaf"))).Product);
        Assert.Equal("InvalidConfiguration", failure.Code);
        Assert.StartsWith($"Invalid project configuration '{leaf}': ", failure.Message, StringComparison.Ordinal);
    }

    // SPEC 23.1.2 (PLAN G1010): a dependency's project file read is that input's failure, never the compiler's fault; a source read's
    // failure is carried in its node (DECISIONS R9-M33).
    [Fact]
    public void ADependencysProjectFileReadIsItsInputFailure()
    {
        this.Write("Leaf", "leaf", source: "func one() -> i32 => 1\n");
        var root = this.Write("Root", "root", Edge("Leaf", "Leaf", "leaf"));
        using (new FileStream(Path.Combine(this.directory, "Leaf", "Leaf.kimiproj"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal("InvalidProjectInput", Failure(Resolve(root).Product).Code);
        }
    }

    // SPEC 23.2.1, IMPL 20.5 (DECISIONS R9-M33; the owner's O-635 (A)): a source read is a check's input, not resolution's, so a
    // dependency's unreadable source leaves its partition resolved, product or test, and restore's verdict (the product) holds; the
    // node carries the read's failure in place of content, which the check reports at its path
    // (CheckServiceTest.ADependencysUnreadableSourceIsReportedAtItsPath). Fail-before: the partition holding Leaf was unresolved
    // (InvalidProjectInput), and with it the product in the product row.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASourceReadFailureIsCarriedInItsNode(bool test)
    {
        this.Write("Leaf", "leaf", source: "func one() -> i32 => 1\n");
        var reference = Edge("Leaf", "Leaf", "leaf");
        var root = this.Write("Root", "root", test ? string.Empty : reference, test ? "TestDependencies={" + reference + "}" : string.Empty);
        DependencyResolution result;
        using (new FileStream(Path.Combine(this.directory, "Leaf", "main.kimi"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = Resolve(root);
        }

        Assert.True(result.Product.IsResolved, Describe(result.Product));
        var partition = test ? result.Test : result.Product;
        Assert.True(partition.IsResolved, Describe(partition));
        var source = Assert.Single(Assert.Single(partition.Nodes, static x => x.Key == "leaf@1").Input.Sources);
        Assert.Equal("main.kimi", source.LogicalPath);
        Assert.Null(source.Content);
        Assert.IsAssignableFrom<IOException>(source.Failure);
    }

    // IMPL 20.3 (PLAN G1364): restore's root target is the project's selection. No target configured, several without --Target, or a
    // --Target the root does not configure is the product partition's one TargetSelection failure with the selection's note, and nothing
    // else resolves; the sole target resolves. Fail-before: none and several were "Dependency resolution requires one configured target
    // or an explicit --Target.", and an unconfigured --Target was the root's and its dependency's TargetMismatch.
    [Theory]
    [InlineData("", "", null)]
    [InlineData("Targets={}", "", "At least one compilation target must be configured.")]
    [InlineData("Targets={\"x86_64-pc-windows-msvc\", \"x86_64-unknown-linux-musl\"}", "", "One of the configured targets must be selected.")]
    [InlineData("", "x86_64-unknown-linux-musl", "The selected target is not configured in this project.")]
    public void TheRootsTargetIsItsSelection(string settings, string target, string? note)
    {
        this.Write("Leaf", "leaf");
        var root = this.Write("Root", "root", Edge("Leaf", "Leaf", "leaf"), settings);
        var product = DependencyResolver.Resolve(root, TestInputs.Disk(), target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken).Product;
        (string Code, string Message)[] failures = note is null ? [] : [("TargetSelection", note)];
        Assert.Equal(note is null, product.IsResolved);
        Assert.Equal(failures, (product.Failures ?? []).Select(static x => (x.Code, x.Message)));
    }

    private static ResolutionFailure Failure(DependencyPartition partition)
        => Assert.Single(partition.Failures ?? []);

    private static string Describe(DependencyPartition partition)
        => string.Join("; ", (partition.Failures ?? []).Select(static x => x.Message));

    private static DependencyResolution Resolve(string path)
        => DependencyResolver.Resolve(path, TestInputs.Disk(), TargetProfile.Windows.Target, Compilation.CurrentLanguageVersion, TestContext.Current.CancellationToken);

    private static string Edge(string name, string folder, string id, string version = "1")
        => $"{name}={{PackageId=\"{id}\" PackageVersion=\"{version}\" Project=\"../{folder}/{folder}.kimiproj\"}} ";

    private string Write(string name, string id, string dependencies = "", string settings = "", string source = "", string version = "1")
    {
        var folder = Path.Combine(this.directory, name);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".kimiproj");
        File.WriteAllText(path, $"{Default("OutputKind", "\"Library\"")}PackageId=\"{id}\" PackageVersion=\"{version}\" {Default("Targets", $"{{\"{TargetProfile.Windows.Target}\"}}")}Dependencies={{{dependencies}}} {settings}");
        File.WriteAllText(Path.Combine(folder, "main.kimi"), source);
        return path;

        // A row's setting replaces the helper's default (IMPL 20.2: a setting written twice is an error).
        string Default(string key, string value) => settings.Contains(key + "=", StringComparison.Ordinal) ? string.Empty : $"{key}={value} ";
    }
}
