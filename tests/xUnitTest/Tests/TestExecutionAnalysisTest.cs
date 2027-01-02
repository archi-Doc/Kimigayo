// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Reflection;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Testing;
using Xunit;

namespace XunitTest;

public class TestExecutionAnalysisTest
{
    [Theory]
    [InlineData("#Test\nfunc sample()\n    $expect(true)\n    $require(false, message: \"failed\")")]
    [InlineData("#Test\nfunc sample()\n    $expect(1 == 2, message: \"failed\")\n    $expect(true)")]
    [InlineData("$abort(\"startup\")\n#Test\nfunc sample()\n    $expect(true)")]
    [InlineData("#Test\nfunc sample()\n    Console.writeLine(Test.tempDirectory())\n    $expect(true)")]
    public void TestBodiesAreVerifiedWithoutSelectingProductStartup(string source)
    {
        var c = Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        c.Tests.Discover(c);
        Assert.Single(c.Tests.Cases);
        Assert.NotEmpty(c.Tests.Sites);
        Assert.Equal(StartupKind.Test, c.Binding.Startup.Kind);
        Assert.Null(c.Binding.Startup.Symbol);
        var output = new StringWriter();
        Assert.True(c.Generate(output), MinimalEmissionTest.Describe(c));
        Assert.Contains("@__kimi_test_observe", output.ToString());
    }

    [Theory]
    [InlineData("#Test\nfunc sample() => Missing.call()")]
    [InlineData("Missing.startup()\n#Test\nfunc sample() => ()")]
    [InlineData("#Test\nfunc sample()\n    $expect(1)")]
    [InlineData("#Test\nfunc sample()\n    $require(true, message: 1)")]
    [InlineData("#Test\nfunc sample()\n    let x: Missing = \"m\"\n    $expect(true, message: x)")] // PLAN G1073: a failed slot's message.
    [InlineData("func ordinary()\n    $expect(true)\n#Test\nfunc sample() => ()")]
    [InlineData("func ordinary() -> string => Test.tempDirectory()\n#Test\nfunc sample() => ()")] // SPEC 22.1: only in test-only bodies.
    [InlineData("#Test\nfunc sample() => ()\n#Test\nfunc another() => sample()")]
    public void InvalidUnselectedBodiesStillFail(string source)
        => Assert.False(Analyze(source).Binding.Result.IsComplete);

    // SPEC 22.1's Test row (Binding.Access reads Test.tempDirectory by its lang item): outside a test build no body is test-only, so
    // main's use is the one record, at the use; the invalid side of TestBodiesAreVerifiedWithoutSelectingProductStartup's row.
    [Fact]
    public void TempDirectoryOutsideATestBuildIsInaccessible()
    {
        const string source = "public func main()\n    Console.writeLine(Test.tempDirectory())";
        var record = Assert.Single(TestDiagnostics.Of(MinimalEmissionTest.Check(source)));
        Assert.Equal(("InaccessibleBinding_Kd", "Test.tempDirectory"), (record.Code, record.Text));
        Assert.Equal(source.IndexOf("Test.", StringComparison.Ordinal), record.Span.Start); // 2:23
    }

    [Theory]
    [InlineData("$expect(true)")]
    [InlineData("defer => $expect(false)")]
    [InlineData("$require(true, message: (label message: do => exit to message \"message\"))")]
    [InlineData("$expect(true, message: (do => exit \"message\"))")]
    [InlineData("$expect((if true => return else => false))")]
    [InlineData("$expect((do => return))")]
    [InlineData("$expect(false, message: $abort(\"message\"))")]
    [InlineData("$expect(false, message: (label message: do\n        $expect(false)\n        exit to message \"message\"\n    ))")]
    [InlineData("let f = func () -> ()\n        $expect(true)\n    f()")]
    [InlineData("func local()\n        $expect(true)\n    local()")]
    public void VerificationPreservesBodiesAndTransfers(string body)
    {
        var c = Analyze("#Test\nfunc sample()\n    " + body);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        c.Tests.Discover(c);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("$expect(true, message: (do => return))")]
    [InlineData("_ = do\n        $expect(true, message: (exit))\n        exit")]
    [InlineData("$expect(true,)")]
    [InlineData("$expect(condition: true)")]
    [InlineData("$expect(true, \"message\")")]
    [InlineData("let value = $expect(true)")]
    [InlineData("$expect(true")]
    public void VerificationRejectsInvalidSyntaxAndEscapingMessages(string body)
    {
        var c = Analyze("#Test\nfunc sample()\n    " + body);
        Assert.True(c.Diagnostics.HasSyntaxErrors(c.Kotonoha) || !c.Binding.Result.IsComplete);
    }

    // SPEC 17.3, 17.6.3 (DECISIONS R7-M227): a `try` in a message transfers out of it, its failure path returning from the
    // enclosing Closure (KotoHelper.TransfersControl answers for the try itself), so the verification's one record is
    // InvalidTestDefinition_Kd at it, as on dev; R7-P11e's twin rv-msg-i (artifacts/units/r7p11/p11e-twins-r1).
    [Fact]
    public void ATryInAMessageTransfersOutOfIt()
    {
        const string Source = "func name() -> string? => .Some(\"n\")\n#Test\nfunc t()\n    let f = func () -> Option<i32>\n        $expect(true, message: try name())\n        return .Some(1)\n    _ = f()";
        var c = Analyze(Source);
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal("InvalidTestDefinition_Kd", record.Code);
        Assert.Equal(Source.IndexOf("$expect", StringComparison.Ordinal), record.Span.Start); // 5:9
    }

    // SPEC 14.5.2, 17.6.3: an exit refused by a discarded do inside a message leaves neither, so its record is the one record.
    [Fact]
    public void ADiscardedDoInAMessageKeepsItsExit()
    {
        const string Source = "#Test\nfunc t()\n    $expect(true, message: (do\n        do => exit\n        exit \"m\"\n    ))";
        var c = Analyze(Source);
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(("DiscardedTransferTarget_Kd", Source.IndexOf("exit", StringComparison.Ordinal)), (record.Code, record.Span.Start)); // 4:15
    }

    // SPEC 14.5.2, 17.6.3 (PLAN G3894): a transfer that leaves a verification's message goes to no construct, so it is no result of the
    // construct around the message and completes nothing: the verification's record is the one record. Beside each stands the same
    // transfer with its target inside the message.
    [Theory]
    [InlineData("loop\n        $expect(true, message: (exit))", "$expect(true, message: (loop => exit \"m\"))")]
    [InlineData("take(loop\n        $expect(true, message: (exit 1))\n    )", "$expect(true, message: (loop\n        exit \"m\"\n    ))")]
    [InlineData("_ = label a: do\n        $expect(true, message: (exit to a 1))\n        return", "$expect(true, message: (label a: do => exit to a \"m\"))")]
    [InlineData("_ = do\n        $expect(true, message: (exit 1))\n        return", "$expect(true, message: (do => exit \"m\"))")]
    [InlineData("_ = do\n        $expect(true, message: (if c() => (exit 1) else => \"m\"))\n        return", "$expect(true, message: (do\n        if c() => exit \"a\"\n        exit \"b\"\n    ))")]
    [InlineData("_ = if c()\n        $expect(true, message: (yield 1))\n        return\n    else\n        return", "$expect(true, message: (if c()\n        yield \"a\"\n    else => \"b\"))")]
    [InlineData("let f = func ()\n        $expect(true, message: (return 1))\n        return \"x\"\n    _ = f()", "$expect(true, message: (func () -> string\n        return \"m\"\n    )())")]
    [InlineData("let f = func () -> Option<i32>\n        $expect(true, message: try name())\n        return .Some(1)\n    _ = f()", "$expect(true, message: (match (func () -> string? => .Some(try name()))()\n        .Some(let s) => s@move\n        .None => \"m\"\n    ))")]
    [InlineData("while c()\n        $expect(true, message: (continue))", "$expect(true, message: (do\n        while c()\n            continue\n        exit \"m\"\n    ))")]
    public void ATransferOutOfAMessageGoesToNoConstruct(string leaving, string inside)
    {
        const string Head = "func name() -> string? => .Some(\"n\")\nfunc c() -> bool => true\nfunc take(x: i32) => ()\n#Test\nfunc t()\n    ";
        var record = Assert.Single(CompilationTestHelper.PublishedErrors(Analyze(Head + leaving)));
        Assert.Equal(("InvalidTestDefinition_Kd", (Head + leaving).IndexOf("$expect", StringComparison.Ordinal)), (record.Code, record.Span.Start));

        var valid = Analyze(Head + inside);
        Assert.Empty(CompilationTestHelper.PublishedErrors(valid));
        valid.Tests.Discover(valid);
        Assert.True(valid.Generate(TextWriter.Null), MinimalEmissionTest.Describe(valid));
    }

    // SPEC 17.6.3: a message inside a message: a transfer is the record of each verification whose message it leaves.
    [Theory]
    [InlineData("exit to a \"x\"", 1)]
    [InlineData("return", 2)]
    public void ATransferIsTheRecordOfEachMessageItLeaves(string transfer, int left)
    {
        var source = "#Test\nfunc t()\n    $expect(true, message: (label a: do\n        $expect(true, message: (" + transfer + "))\n        exit to a \"m\"\n    ))";
        int[] places = [source.LastIndexOf("$expect", StringComparison.Ordinal), source.IndexOf("$expect", StringComparison.Ordinal)];
        Assert.Equal(
            places.Take(left).Order().Select(static x => ("InvalidTestDefinition_Kd", x)),
            CompilationTestHelper.PublishedErrors(Analyze(source)).Select(static x => (x.Code, x.Span.Start)).Order());
    }

    [Theory]
    [InlineData("expect", false)]
    [InlineData("require", true)]
    public void LazyMessageMoveOnlyReachesExpectContinuation(string operation, bool verified)
    {
        var c = Analyze("#Test\nfunc sample()\n    let text = \"message\"\n    $" + operation + "(true, message: text@move)\n    Console.writeLine(text)");
        Assert.True(c.Binding.Result.IsComplete);
        Assert.Equal(verified, c.Analysis.IsVerified);
    }

    [Fact]
    public void TestOnlyGenericHelperUsesSharedLowering()
    {
        var c = Compilation.CreateForTest();
        c.IsTestBuild = true;
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Helpers.kimi", "func helper<T>(x: T)\n    $expect(false, message: \"shared\")\n    $require(true)\n#Test\nfunc sample() => helper(1)", isTestOnly: true));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        c.Binding.CheckTestStartup();
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        c.Tests.Discover(c);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("func product() => G.helper()", false)]
    [InlineData("#Test\nfunc sample() => G.helper()", true)]
    [InlineData("group G\n    func product() => helper()", false)]
    [InlineData("group G\n    #Test\n    func sample() => helper()", true)]
    public void TestSourcesDoNotBecomeProductDependencies(string source, bool valid)
    {
        var c = Compilation.CreateForTest();
        c.IsTestBuild = true;
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Product.kimi", source));
        c.Kotonoha.AddSource(new SourceDocument("Helpers.kimi", "group G\n    public func helper() => ()", isTestOnly: true));
        Assert.Equal(valid, c.Bind().IsComplete);
    }

    [Fact]
    public void ModeChangesInvalidatePriorCertificates()
    {
        var c = Analyze("Console.writeLine(\"product\")\n#Test\nfunc sample() => $expect(true)");
        Assert.True(c.Analysis.IsVerified);
        c.IsTestBuild = false;
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(c.Analysis.IsVerified);
        Assert.True(c.Bind().IsComplete);
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.True(c.Analyze().IsVerified);
        var output = new StringWriter();
        Assert.True(c.Generate(output), MinimalEmissionTest.Describe(c));
        Assert.DoesNotContain("__kimi_test_observe", output.ToString());
    }

    // R7-D2 c's named move (c9): the indexer's walk resets an excluded test's subtree, its leading attribute chain included (SPEC 6.7.2,
    // 18.6: outside a test build a test body is checked only for syntax), so a warm Test-to-Product rebind leaves the marker's and the
    // body's rows as a cold Product build has them. On dev the Product pass kept the Test pass's rows (the marker Resolved, `v` Resolved
    // `i32`); no Hover change was observed. Valid in both builds.
    [Fact]
    public void AProductRebindResetsTheExcludedTestsSubtreeRows()
    {
        const string Source = "Console.writeLine(\"p\")\n#Test\nfunc t()\n    let v = 1\n    $expect(v == 1)";
        var c = Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.StartsWith("Resolved", SubtreeRows(c)[0], StringComparison.Ordinal);
        Assert.Contains(SubtreeRows(c), static x => x.StartsWith("Resolved i32", StringComparison.Ordinal));
        c.IsTestBuild = false;
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        var cold = MinimalEmissionTest.Analyze(Source, "Tests.kimi");
        Assert.Equal(SubtreeRows(cold), SubtreeRows(c));
        Assert.DoesNotContain(SubtreeRows(c), static x => x.StartsWith("Resolved", StringComparison.Ordinal));
    }

    // A warm rebind checks a message's transfers without allocating (PLAN G609: 384 B a literal message, 1,920 B a call's).
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("$expect(1 == 1, message: \"ok\")")]
    [InlineData("$expect(1 == 1, message: text())")]
    public void WarmMessageChecksAllocateNothing(string body)
    {
        var c = Analyze("func text() -> string => \"ok\"\n#Test\nfunc sample()\n    " + body);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
    }

    // Who keeps a case's outcome keeps no compilation with it: of Kimi's own types outside Testing, nothing but SourceRef, two numbers, is
    // reachable from it. Fail-before: TestCase's symbol and TestSite's syntax, and through them the compilation.
    [Fact]
    public void AnOutcomeReachesNoPartOfItsCompilation()
    {
        var c = Analyze("#Test\nfunc sample() => $expect(1 == 2, message: \"failed\")");
        c.Tests.Discover(c);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var types = new HashSet<Type>();
        Visit(new TestOutcome(c.Tests.Cases[0], c.Tests));
        Assert.Contains(typeof(TestSite), types);
        Assert.Equal([typeof(SourceRef)], types.Where(static x => x.Assembly == typeof(Compilation).Assembly && x.Namespace != typeof(TestOutcome).Namespace));

        void Visit(object? value)
        {
            if (value is null or string or Type or Delegate || value.GetType() is { IsPrimitive: true } || (!value.GetType().IsValueType && !seen.Add(value)))
            {
                return;
            }

            types.Add(value.GetType());
            if (value is Array array)
            {
                foreach (var item in array)
                {
                    Visit(item);
                }
            }

            for (var type = value.GetType(); type is not null; type = type.BaseType)
            {
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    Visit(field.GetValue(value));
                }
            }
        }
    }

    internal static Compilation Analyze(string source, string path = "Tests.kimi")
    {
        var c = Compilation.CreateForTest();
        c.IsTestBuild = true;
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument(path, source));
        c.Bind();
        c.Binding.CheckTestStartup();
        c.Analyze();
        return c;
    }

    // The state and Type of each node of the test function `t`'s leading attribute chain (its marker first) and body, in walk order.
    private static string[] SubtreeRows(Compilation c)
    {
        var test = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "t");
        return KotoTree.Walk(test.AttributeChain!).Concat(KotoTree.Walk(test.Body!)).Select(static x => $"{HirTables.State(x)} {HirTables.TypeOf(x)} {x}").ToArray();
    }
}
