// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class SharedObjectDiagnosticTest(ITestOutputHelper output)
{
    [Theory]
    [InlineData("rc", "@objuniq")]
    [InlineData("arc", "@objuniq")]
    [InlineData("rc", "@objuniq/i32")]
    [InlineData("arc", "@objuniq/i32")]
    public void ExclusiveViewsExplainTheSharedPayloadAuthority(string mode, string operation)
    {
        var text = $"func run(value: {mode}/i32)\n    let view = value{operation}";
        var result = Report(text);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal("SharedPathAccess_Kd", error.Code);
        Assert.Equal("value", text.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Contains("shared payload access only", error.Note, StringComparison.Ordinal);
        Assert.Contains("strong count of one", error.Note, StringComparison.Ordinal);
        Assert.Null(error.Repairs);
        this.CheckOutputs(result);
    }

    // SPEC 13.5.5, 13.6.2: a counted payload grants Read only, even from a writable handle slot at strong count one.
    [Theory]
    [InlineData("let u = owner@follow@uniq", "owner@follow")]
    [InlineData("let taken = owner@follow@move", "owner@follow@move")]
    [InlineData("owner@follow = Item.init(2)", "owner@follow")]
    [InlineData("owner.value = 9", "owner.value")]
    [InlineData("owner.value += 1", "owner.value")]
    [InlineData("owner@follow.value = 9", "owner@follow.value")]
    [InlineData("let old = Kimi.Intrinsics.replace(owner@follow@uniq, with: Item.init(2))", "owner@follow")]
    [InlineData("var other = Item.init(2)\nlet old = Kimi.Intrinsics.exchange(owner@follow@uniq, with: other@move)", "owner@follow")]
    public void CountedPayloadsGrantSharedAccessOnly(string operation, string target)
    {
        foreach (var factory in new[] { "makeRc", "makeArc" })
        {
            var text = $"struct Item\n    public var value: i32\n    public init(value: i32) => self.value = value\nvar owner = Kimi.Intrinsics.{factory}(Item.init(1))\n{operation}";
            var error = Assert.Single(Report(text).Diagnostics);
            Assert.Equal("SharedPathAccess_Kd", error.Code);
            Assert.Equal(target, text.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        }
    }

    // SPEC 13.5.5, 13.6.2, 15.6.2: an `objuniq/Self` receiver of a counted payload, a generic container's included, is denied at the
    // handle as its written twin `value@objuniq` is, with the payload's authority (PLAN G453 (c); R7-M171 did so for `uniq/Self`).
    [Theory]
    [InlineData("rc", "Item", "Item")] // R7-M209, Q13 (recode): was NoApplicableOverload_Kd at value.edit()
    [InlineData("arc", "Item", "Item")] // R7-M209, Q13 (recode): was NoApplicableOverload_Kd at value.edit()
    [InlineData("rc", "Item<T>", "Item<i32>")] // R7-M209, Q13 (recode): was NoApplicableOverload_Kd at value.edit()
    [InlineData("arc", "Item<T>", "Item<i32>")] // R7-M209, Q13 (recode): was NoApplicableOverload_Kd at value.edit()
    public void ACountedPayloadDeniesAnExclusiveObjectReceiverAtItsHandle(string mode, string declaration, string receiver)
    {
        var text = $"struct {declaration}\n    public func edit(self: objuniq/Self) => ()\nfunc run(value: {mode}/{receiver}) => value.edit()";
        var result = Report(text);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal("SharedPathAccess_Kd", error.Code);
        Assert.Equal("value", text.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Contains("shared payload access only", error.Note, StringComparison.Ordinal);
        Assert.Contains("strong count of one", error.Note, StringComparison.Ordinal);
        this.CheckOutputs(result);
    }

    [Fact]
    public void CloningObjExplainsTheCountedHandleContract()
    {
        var result = Report("func run(value: obj/i32) => Kimi.Intrinsics.clone(value@ref)");
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal("NoApplicableOverload_Kd", error.Code);
        Assert.Null(error.Repairs);
        this.CheckOutputs(result);
    }

    [Fact]
    public void UserCloneNamesReportAnOrdinaryOverloadFailure()
    {
        var error = Assert.Single(Report("func clone(value: ref/i32) => ()\nfunc run(value: obj/i32) => clone(value@ref)").Diagnostics);
        Assert.Equal("NoApplicableOverload_Kd", error.Code);
    }

    // The denial names the handle and the payload's authority, never the long Type (R7-M209, Q13 (recode): was NoApplicableOverload_Kd
    // at value.edit(), its note naming arc/ and objuniq/).
    [Fact]
    public void AuthorityFactsSurviveLongTypeNames()
    {
        var name = "Payload" + new string('x', 180);
        var text = $"struct {name}\n    public func edit(self: objuniq/Self) => ()\nfunc run(value: arc/{name}) => value.edit()";
        var error = Assert.Single(Report(text).Diagnostics);
        Assert.Equal("SharedPathAccess_Kd", error.Code);
        Assert.Equal("value", text.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Contains("shared payload access only", error.Note, StringComparison.Ordinal);
        Assert.Contains("objuniq or uniq/Self authority", error.Note, StringComparison.Ordinal);
    }

    // SPEC 7.3.3, 13.5.5, 15.6.2 (PLAN G453 (d)): an `objuniq/Self` receiver reached through a shared layer or an objref view is denied
    // at its receiver Place as its written twin `r@follow@objuniq` is (R7-M209, Q13 (recode): the implicit forms were
    // NoApplicableOverload_Kd at the call). The rc handle's form is ACountedPayloadDeniesAnExclusiveObjectReceiverAtItsHandle's.
    [Theory]
    [InlineData("r: ref/(obj/Item)", "r.edit()", "r")]
    [InlineData("r: ref/(obj/Item)", "r@follow@objuniq.edit()", "r@follow")]
    [InlineData("r: objref{origin a}/Item", "r.edit()", "r")]
    public void AnExclusiveObjectReceiverOnASharedPathIsDeniedAtItsPlace(string parameter, string call, string target)
    {
        var text = $"struct Item\n    public func edit(self: objuniq/Self) => ()\nfunc run({parameter}) => {call}";
        var error = Assert.Single(Report(text).Diagnostics);
        Assert.Equal("SharedPathAccess_Kd", error.Code);
        Assert.Equal(target, text.Substring(error.Span!.Value.Start, error.Span.Value.Length));
    }

    [Theory]
    [InlineData("var owner = Kimi.Intrinsics.makeObj(7)\nlet view = owner@objuniq")]
    [InlineData("var owner = Kimi.Intrinsics.makeRc(7)\nlet slot = owner@uniq")]
    [InlineData("var owner = Kimi.Intrinsics.makeArc(7)\nlet view = owner@objref")]
    public void PayloadAuthorityDoesNotRestrictTheHandleSlot(string source)
    {
        var c = CompilationTestHelper.Parse(source);
        Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
    }

    [Fact]
    public void UnresolvedInputsAndIndependentErrorsKeepTheirOwnCauses()
    {
        var missing = Assert.Single(Report("Kimi.Intrinsics.clone(missing)").Diagnostics);
        Assert.Equal("UnresolvedBinding_Kd", missing.Code);
        var first = Assert.Single(Report("func run(value: arc/i32) => value@objuniq").Diagnostics);
        var extended = Report("\nfunc run(value: arc/i32) => value@objuniq\nlet wrong: i32 = true");
        Assert.Equal(2, extended.Diagnostics.Length);
        var same = Assert.Single(extended.Diagnostics, x => x.Code == first.Code);
        Assert.Equal(first.Note, same.Note);
        Assert.Equal(first.Span!.Value.Start + 1, same.Span!.Value.Start);
    }

    private static DiagnosticResult Report(string text)
    {
        var path = Path.GetFullPath("shared-object-diagnostic.kimi");
        var c = MinimalEmissionTest.Analyze(text, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize();
        c.Bind();
        c.Binding.ReportDiagnostics();
        Assert.Equal(result, c.Diagnostics.Finalize());
        return result;
    }

    private void CheckOutputs(DiagnosticResult result)
    {
        var error = Assert.Single(result.Diagnostics);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(Path.GetFullPath("shared-object-diagnostic.kimi"));
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(error.Display!.Range, sent.Range);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }
}
