// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 13.5.6, 15.6.3: a child reference retains its actual parent's authority.</summary>
public class StoredReferenceLoanTest(ITestOutputHelper output)
{
    private const string Borrow = "borrow that created the loan";
    private const string Retained = "later use of the value retaining the conflicting loan";

    [Theory]
    [InlineData("(value: uniq/i32)", "value@follow")]
    [InlineData(" {origin a} (value: uniq{a}/i32, other: uniq{a}/i32)", "value@follow")]
    [InlineData(" {origin a} (value: uniq{a}/i32, other: uniq{a}/i32)", "value")]
    public void ExclusiveChildrenSuspendParentValueReads(string inputs, string read)
    {
        var source = "func run" + inputs + "\n    let child = value@follow@uniq\n    let snapshot: i32 = " + read + "\n    child@follow = 99";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Problems, static x => x.Code.IsLoanConflict());
        Assert.DoesNotContain(c.Problems, static x => x.Code == DiagnosticCode.Unsupported_Kd);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("Shared", "ref", "value@follow")]
    [InlineData("Child", "uniq", "child@follow")]
    public void CompatibleReadsRemainAllowed(string name, string mode, string read)
    {
        var source = "func run(value: uniq/i32)\n    let child = value@follow@" + mode + "\n    let snapshot: i32 = " + read + "\n    require child == snapshot else => $abort(\"value\")\nvar value = 42\nrun(value@uniq)";
        ScalarEmissionTest.EmitFixture("StoredReferenceLoanRead" + name, source, string.Empty);
    }

    // Since the MIR decides acceptance (R6-check H5), each record is A5's: it relates the borrow that created the child's Loan and the
    // child's later use that retains it, as A5 publishes them (R6-check H3b T49, class 3).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ParentReadDiagnosticsIdentifyEachReadAndTheExclusiveChild(bool independent)
    {
        var source = "func run(value: uniq/i32)\n    let child = value@follow@uniq\n    let first: i32 = value\n" +
            (independent ? "    let second: i32 = value\n" : string.Empty) + "    child@follow = 99";
        var path = Path.GetFullPath("parent-read.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        Assert.True(c.Binding.Result.IsComplete);
        c.ReportAnalysis();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize();
        Assert.Equal(independent ? 2 : 1, result.Diagnostics.Length);
        foreach (var error in result.Diagnostics)
        {
            Assert.Equal("ComparisonLoanConflict_Kd", error.Code);
            Assert.Equal(DiagnosticSeverity.Error, error.Severity);
            Assert.Equal("value", source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
            Assert.Equal("This operation conflicts with an active loan", error.Message);
            Assert.Equal([("borrow", "value@follow@uniq", Borrow), ("loan", "child@follow = 99", Retained)], Related(source, error));
        }

        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("value retaining the conflicting loan", console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity];
            Assert.Equal(result.Diagnostics.Length, sent.Length);
            for (var i = 0; i < sent.Length; i++)
            {
                Assert.Equal(result.Diagnostics[i].Display!.Range, sent[i].Range);
                if (related)
                {
                    Assert.Equal(Ranges(result.Diagnostics[i]), sent[i].RelatedInformation!.Select(static x => x.Location.Range));
                }
                else
                {
                    Assert.Contains("value retaining the conflicting loan", sent[i].Message, StringComparison.Ordinal);
                }
            }
        }
    }

    [Theory]
    [InlineData("(value: uniq/i32)")]
    [InlineData(" {origin a} (value: uniq{a}/i32, other: uniq{a}/i32)")]
    public void ASharedChildSuspendsExclusiveParentAccess(string inputs)
    {
        var source = "func change(value: uniq/i32) => value@follow = 99\nfunc run" + inputs + "\n    let found = value@follow@ref\n    change(value)\n    require found == 42 else => $abort(\"value\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
        Assert.Contains(c.Problems, static x => x.Code == Kimi.DiagnosticCode.CallActivationConflict_Kd);
        Assert.DoesNotContain(c.Problems, static x => x.Code == DiagnosticCode.Unsupported_Kd);
    }

    [Theory]
    [InlineData("Implicit", "(value: uniq/i32)", "run(value@uniq)")]
    [InlineData("Named", " {origin a} (value: uniq{a}/i32, other: uniq{a}/i32)", "var other = 0\nrun(value@uniq, other@uniq)")]
    public void ParentAccessResumesAfterTheChildsLastUse(string name, string inputs, string call)
    {
        var source = "func change(value: uniq/i32) => value@follow = 99\nfunc run" + inputs + "\n    let found = value@follow@ref\n    require found == 42 else => $abort(\"value\")\n    change(value)\nvar value = 42\n" + call + "\nrequire value == 99 else => $abort(\"change\")";
        ScalarEmissionTest.EmitFixture("StoredReferenceLoanResumed" + name, source, string.Empty);
    }

    [Fact]
    public void EqualOriginNamesDoNotMergeIndependentInputCapabilities()
    {
        const string source = "func change(value: uniq/i32) => value@follow = 99\nfunc run {origin a} (left: uniq{a}/i32, right: uniq{a}/i32)\n    let found = left@follow@ref\n    change(right)\n    require found == 42 else => $abort(\"value\")\nvar left = 42\nvar right = 0\nrun(left@uniq, right@uniq)\nrequire right == 99 else => $abort(\"change\")";
        ScalarEmissionTest.EmitFixture("StoredReferenceLoanIndependent", source, string.Empty);
    }

    [Theory]
    [InlineData("let found = value@follow@ref", "value@follow = 99")]
    [InlineData("let found = value@follow@uniq", "let other = value@follow@ref\n    require other == 42 else => $abort(\"other\")")]
    [InlineData("let first = value@follow@ref\n    let found = first", "change(value)")]
    [InlineData("let first = value@follow@uniq\n    let found = first@follow@ref", "change(first)")]
    [InlineData("let found = value@follow@ref\n    let moved = value@move", "change(moved)")]
    [InlineData("let found = value@follow@ref\n    let moved = value@move", "moved@follow = 99")]
    public void ParentRestrictionsFollowAcquisitionAndCopies(string acquisition, string mutation)
    {
        var source = "func change(value: uniq/i32) => value@follow = 99\nfunc run(value: uniq/i32)\n    " + acquisition + "\n    " + mutation + "\n    require found == 42 else => $abort(\"value\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
        Assert.DoesNotContain(c.Problems, static x => x.Code == DiagnosticCode.Unsupported_Kd);
    }

    // Loan identity by base (A5 S1): Moving `value` while `found`, a child through it, is live is an error (SPEC 15.6.3).
    [Fact]
    public void AChildRetainsItsInputAfterTransferringTheParentReference()
    {
        const string source = "func change(value: uniq/i32) => value@follow = 99\nfunc run(value: uniq/i32)\n    let found = value@follow@ref\n    let moved = value@move\n    require found == 42 else => $abort(\"value\")\n    change(moved)\nvar value = 42\nrun(value@uniq)\nrequire value == 99 else => $abort(\"changed\")";
        MirTargetSide.Check(source, (DiagnosticCode.ComparisonLoanConflict_Kd, MirTargetSide.At("value@move", "value")));
    }

    [Fact]
    public void SplitIteratorValuesStillProtectTheirOwnChildren()
    {
        const string source = "var entries = [1: 42]\nvar iterator = entries.iterateUniq()\nmatch iterator.next()\n    .Some((let key, let value))\n        let child = value@follow@ref\n        value@follow = 99\n        require child == 42 and key == 1 else => $abort(\"child\")\n    .None => $abort(\"missing\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Problems, static x => x.Code.IsLoanConflict());
        Assert.DoesNotContain(c.Problems, static x => x.Code == DiagnosticCode.Unsupported_Kd);
    }

    // Each A5 record relates the borrow that created the Loan, the retaining later use and the call's own reservation (R6-check H5;
    // H3b T49, class 3).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PublicDiagnosticsIdentifyTheConflictAndRetainedReference(bool independent)
    {
        var source = "func change(value: uniq/i32) => value@follow = 99\nfunc run(value: uniq{origin a}/i32)\n    let found = value@follow@ref\n    change(value)\n" +
            (independent ? "    change(value)\n" : string.Empty) + "    require found == 42 else => $abort(\"value\")";
        var path = Path.GetFullPath("retained-loan.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        c.ReportAnalysis();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize();
        Assert.Equal(independent ? 2 : 1, result.Diagnostics.Length);
        foreach (var error in result.Diagnostics)
        {
            Assert.Equal("CallActivationConflict_Kd", error.Code);
            Assert.Equal(DiagnosticSeverity.Error, error.Severity);
            Assert.Equal("change(value)", source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
            Assert.Contains("cannot activate", error.Message, StringComparison.Ordinal);
            Assert.Equal(
                [("borrow", "value@follow@ref", Borrow), ("loan", "found == 42", Retained), ("reservation", "value", "conflicting exclusive call reservation")],
                Related(source, error));
            Assert.Equal(error.Span!.Value.Start + "change(".Length, error.Related![2].Span!.Value.Start);
        }

        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("value retaining the conflicting loan", console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity];
            Assert.Equal(result.Diagnostics.Length, sent.Length);
            for (var i = 0; i < sent.Length; i++)
            {
                Assert.Equal(result.Diagnostics[i].Display!.Range, sent[i].Range);
                Assert.Contains(result.Diagnostics[i].Message, sent[i].Message, StringComparison.Ordinal);
                if (related)
                {
                    Assert.Equal(Ranges(result.Diagnostics[i]), sent[i].RelatedInformation!.Select(static x => x.Location.Range));
                }
                else
                {
                    Assert.Contains("value retaining the conflicting loan", sent[i].Message, StringComparison.Ordinal);
                }
            }
        }

        Assert.False(c.Generate(TextWriter.Null));
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("ref")]
    [InlineData("uniq")]
    public void NamedInputBorrowAnalysisReusesItsStorage(string mode)
    {
        var c = MinimalEmissionTest.Analyze("func run(value: uniq/i32)\n    let found = value@follow@" + mode + "\n    require found == 42 else => $abort(\"value\")\n    value@follow = 99");
        Assert.True(c.Analyze().IsVerified);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Analyze()));
    }

    // A record's related locations as role, text and label, in order.
    private static IEnumerable<(string Role, string Text, string? Label)> Related(string source, CheckDiagnostic error)
        => error.Related!.Select(x => (x.Role, source.Substring(x.Span!.Value.Start, x.Span.Value.Length), x.Label));

    // A record's related ranges, as the language server sends them.
    private static IEnumerable<SourceRange> Ranges(CheckDiagnostic error)
        => error.Related!.Select(static x => x.Range!.Value);
}
