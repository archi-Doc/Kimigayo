// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 7.2.3: existing external shared dependencies may be copied, but no new Loan of a pending argument may escape.
public class BorrowedDefaultTest
{
    private const string Nested = "func same {origin a} (x: ref{a}/i32, y: ref{a}/i32 = x) -> ref{a}/i32 => y\nfunc f {origin o, origin p} (a: ref{o}/i32, b: ref{p}/i32, y: ref{o}/i32 = same(a), z: ref{p}/i32 = same(b)) -> i32 => y@follow + z@follow\nlet n = 3\nlet m = 7\nrequire f(n@ref, m@ref) == 10 and f(m@ref, n@ref) == 10 else => $abort(\"origins\")";

    [Theory]
    [InlineData("Shared", "func f {origin a} (x: ref{a}/i32, y: ref{a}/i32 = x) -> i32 => y@follow\nlet n = 7\nrequire f(n@ref) == 7 else => $abort(\"shared\")")]
    [InlineData("SharedString", "func f {origin a} (x: ref{a}/string, y: ref{a}/string = x) => Console.writeLine(y)\nlet text = \"external\"\nf(text@ref)", "external\n")]
    [InlineData("Returned", "func f {origin a} (x: ref{a}/i32, y: ref{a}/i32 = x) -> ref{a}/i32 => y\nlet n = 7\nlet r = f(n@ref)\nrequire r@follow == 7 else => $abort(\"returned\")")]
    [InlineData("Call", "func same(x: ref/i32) -> ref{x}/i32 => x\nfunc f {origin a} (x: ref{a}/i32, y: ref{a}/i32 = same(x)) -> i32 => y@follow\nlet n = 7\nrequire f(n@ref) == 7 else => $abort(\"call\")")]
    [InlineData("Tuple", "func f {origin a} (x: ref{a}/i32, y: (ref{a}/i32, i32) = (x, 2)) -> i32 => y.0@follow + y.1\nlet n = 7\nrequire f(n@ref) == 9 else => $abort(\"tuple\")")]
    [InlineData("EarlierDefault", "func f {origin a} (x: ref{a}/i32, y: ref{a}/i32 = x, z: ref{a}/i32 = y) -> i32 => z@follow\nlet n = 7\nrequire f(n@ref) == 7 else => $abort(\"earlier\")")]
    [InlineData("Nested", Nested)]
    [InlineData("TupleInput", "func f {origin a} (x: (ref{a}/i32, i32), y: ref{a}/i32 = x.0) -> i32 => y@follow\nlet n = 7\nrequire f((n@ref, 2)) == 7 else => $abort(\"tuple input\")")]
    [InlineData("Array", "func f {origin a} (x: ref{a}/i32, y: [2 of ref{a}/i32] = [x, x]) -> i32 => y[1]@follow\nlet n = 7\nrequire f(n@ref) == 7 else => $abort(\"array\")")]
    [InlineData("Struct", "struct Box {origin a}\n    public let value: ref{a}/i32\n    public init(value: ref{a}/i32) => self.value = value\nfunc f {origin a} (x: ref{a}/i32, y: Box{a} = Box.init(x)) -> i32\n    return y.value@follow\nlet n = 7\nrequire f(n@ref) == 7 else => $abort(\"struct\")")]
    [InlineData("LastUse", "func f {origin a} (x: ref{a}/i32, y: ref{a}/i32 = x) -> ref{a}/i32 => y\nvar n = 7\nlet r = f(n@ref)\nlet copied = r@follow\nn = 9\nrequire copied == 7 and n == 9 else => $abort(\"last use\")")]
    public void ExistingExternalReferencesCanBeCopied(string name, string source, string output = "")
        => ScalarEmissionTest.EmitFixture("BorrowedDefault" + name, source, output);

    [Theory]
    [InlineData("func f {origin a} (x: uniq{a}/i32, y: ref{a}/i32 = x) => ()\npublic func main() => ()")]
    public void NewPreparedLoansAreRejectedAtTheirDeclaration(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
        Assert.DoesNotContain(c.Problems, issue => issue.Code == DiagnosticCode.Unsupported_Kd);
        Assert.False(c.Generate(TextWriter.Null));
    }

    // SPEC 7.2.3, 15.6.5, 23.1.2: one failure at `x@ref`, the result keeping a new Borrow of a preceding parameter whose fit
    // `ref{a}/i32` is Refuted (one edit repairs both requirements), so the relation is its one record and the default's
    // DefaultArgumentBorrow_Kd is derived from it (Z19, the owner's O-496 (a); it was published beside the relation since R7-O1 H, the
    // Middle's class (iii) of 11-19).
    [Fact]
    public void APreparedSlotsBorrowCannotFitAnExternalOrigin()
    {
        const string Source = "func f(x: i32, y: ref/i32 = x@ref) => ()\npublic func main() => ()";
        Assert.Equal(
            [(nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "x@ref")],
            DiagnosticCorpus.Check(Source).Diagnostics.Select(static x => (x.Code, Source.Substring(x.Span!.Value.Start, x.Span.Value.Length))));
    }

    // Since the MIR decides acceptance (R6-check H5), the record is A5's: it relates the borrow that created the Loan and the later use
    // of the copy that retains it (H3b T49, class 3).
    [Fact]
    public void CopiedExternalLoansRemainLiveAfterTheCall()
    {
        const string Source = "func f {origin a} (x: ref{a}/i32, y: ref{a}/i32 = x) -> ref{a}/i32 => y\nvar n = 7\nlet r = f(n@ref)\nn = 9\n_ = r@follow";
        var path = Path.GetFullPath("borrowed-default.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        c.ReportAnalysis();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize();
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), error.Code);
        Assert.Equal("n = 9", Source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Equal(
            [("borrow", "n@ref", "borrow that created the loan"), ("loan", "r@follow", "later use of the value retaining the conflicting loan")],
            error.Related!.Select(static x => (x.Role, Source.Substring(x.Span!.Value.Start, x.Span.Value.Length), x.Label)));
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains(error.Message, console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal((error.Display!.Range, error.Code), (sent.Range, sent.Code));
            Assert.Contains(error.Message, sent.Message, StringComparison.Ordinal);
        }
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ReferenceDefaultsAllocateNoRuntimeStorage()
        => NativeAllocationAudit.WriteFixture("BorrowedDefaultNoAllocation", Nested, 0, 0, 0);

    [Collection<AllocationIsolationCollection>]
    [Trait("Purpose", "Allocation")]
    public class AllocationTests
    {
        [Fact]
        public void WarmReferenceDefaultsAllocateNothing()
        {
            var c = MinimalEmissionTest.Analyze(Nested);
            Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
            var valid = true;
            Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
            Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
            Assert.True(valid);
        }
    }
}
