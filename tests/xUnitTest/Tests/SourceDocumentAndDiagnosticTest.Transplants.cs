// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public partial class SourceDocumentAndDiagnosticTest
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MovingARecoveryImportsItsCauseWithoutUnrelatedDonorErrors(bool recoveryIsRoot)
    {
        var donor = CompilationTestHelper.Parse("let value = 1 +\nlet unrelated = 2 +", "donor.kimi");
        var errors = TestDiagnostics.Of(donor);
        Assert.Equal(2, errors.Length);
        var field = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<FieldKoto>(), node => node.NameKoto.IdentifierName == "value");
        var binary = Assert.IsType<BinaryKoto>(field.InitializerKoto);
        Koto moved = recoveryIsRoot ? Assert.IsType<ErrorKoto>(binary.Right) : binary;
        var recipient = CompilationTestHelper.ParseSuccess("let value = 0", "recipient.kimi");
        var target = Assert.Single(KotoTree.Walk(recipient.Kotonoha.RootKoto).OfType<FieldKoto>());
        ParseTestHelper.Detach(moved, new CodeBlockKoto(moved.CodeContext));
        Assert.True(KotoHelper.Replace(target, target.InitializerKoto!, moved));
        Assert.Equal(errors[0], Assert.Single(TestDiagnostics.Of(recipient)));
        Assert.Equal(errors, TestDiagnostics.Of(donor));
        Assert.False(recipient.Bind().IsComplete);
        recipient.Binding.ReportDiagnostics();
        Assert.Equal(errors[0], Assert.Single(TestDiagnostics.Of(recipient)));
    }

    [Fact]
    public void MovingAPartKeepsTheBreakOfItsList()
    {
        var donor = CompilationTestHelper.Parse("let x = g(1 2)", "donor.kimi");
        var recipient = CompilationTestHelper.ParseSuccess("let x = 3", "recipient.kimi");
        var moved = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<InvocationKoto>()).ArgumentNodes[0];
        Assert.True(moved.CodeContext.BreaksList(moved));
        ParseTestHelper.Detach(moved, new CodeBlockKoto(moved.CodeContext));
        var target = Assert.Single(KotoTree.Walk(recipient.Kotonoha.RootKoto).OfType<FieldKoto>());
        Assert.True(KotoHelper.Replace(target, target.InitializerKoto!, moved));
        Assert.True(moved.CodeContext.BreaksList(moved));
    }

    [Fact]
    public void MovingAContextRecordedRecoveryKeepsTheKnownPrerequisite()
    {
        const string Header = "func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n";
        var donor = CompilationTestHelper.Parse(Header + "    origin a = b\n    ()\nlet unrelated = 2 +", "donor.kimi");
        var recipient = CompilationTestHelper.ParseSuccess(Header + "    origin a outlives b\n    ()", "recipient.kimi");
        var from = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<FunctionKoto>(), node => node.Name == "f");
        var to = Assert.Single(KotoTree.Walk(recipient.Kotonoha.RootKoto).OfType<FunctionKoto>(), node => node.Name == "f");
        var moved = Assert.Single(OriginClauses.Get(from));
        var old = Assert.Single(OriginClauses.Get(to));
        Assert.NotNull(moved.CodeContext.RecoveryCause(moved));
        var expected = Assert.Single(TestDiagnostics.Of(donor), diagnostic => diagnostic.Code == "OriginRelationOperator_Kd");
        var reader = new TokenReader(moved.CodeContext, string.Empty, []);
        var placeholder = new OriginRelationKoto(
            ref reader,
            moved.Span,
            new IdentifierNameKoto(moved, "a"),
            new IdentifierNameKoto(moved, "b"),
            false);
        ParseTestHelper.Detach(moved, placeholder);
        Assert.True(KotoHelper.Replace(to, old, moved));
        Assert.NotNull(moved.CodeContext.RecoveryCause(moved));
        Assert.False(recipient.Bind().IsComplete);
        recipient.Binding.ReportDiagnostics();
        Assert.Equal(expected, Assert.Single(TestDiagnostics.Of(recipient)));
    }

    [Fact]
    public void SameModuleAttachmentRetainsACustomDiagnosticDestination()
    {
        var c = CompilationTestHelper.ParseSuccess("func original() => ()");
        var owner = new DiagnosticOwner();
        var custom = owner.GetOrAddCollection("custom.kimi");
        c.Kotonoha.CreateCodeContext(custom).Parse(c.Kotonoha.RootKoto, new SourceDocument("custom.kimi", "func changed() => missing"));
        var original = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), node => node.Name == "original");
        var changed = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), node => node.Name == "changed");
        var call = Assert.IsType<IdentifierNameKoto>(changed.ExpressionBody);
        var context = call.CodeContext;
        ParseTestHelper.Detach(changed, new CodeBlockKoto(changed.CodeContext));
        Assert.True(KotoHelper.Replace(original.Parent!, original, changed));
        Assert.Same(context, call.CodeContext);
        Assert.Same(owner, call.DiagnosticCollection!.Owner);
        Assert.False(c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        Assert.Contains(owner.Finalize().Diagnostics, diagnostic => diagnostic.Code == "UnresolvedBinding_Kd");
        Assert.Empty(TestDiagnostics.Of(c));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARecoveredRootTransfersItsCauseToTheActualCustomDiagnosticOwner(bool sameCompilation)
    {
        var recipient = Compilation.CreateForTest();
        Assert.True(recipient.Prepare(TargetProfile.Windows.Target));
        var owner = new DiagnosticOwner();
        recipient.Kotonoha.CreateCodeContext(owner.GetOrAddCollection("custom.kimi"))
            .Parse(recipient.Kotonoha.RootKoto, new SourceDocument("custom.kimi", "let target = 0"));
        var donor = sameCompilation ? recipient : CompilationTestHelper.ParseSuccess(string.Empty);
        donor.Kotonoha.AddSource(new SourceDocument("donor.kimi", "let value = 1 +"));
        var expected = Assert.Single(TestDiagnostics.Of(donor));
        var error = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<ErrorKoto>());
        var target = Assert.Single(
            KotoTree.Walk(recipient.Kotonoha.RootKoto).OfType<FieldKoto>(),
            node => node.NameKoto.IdentifierName == "target");
        ParseTestHelper.Detach(error, new CodeBlockKoto(error.CodeContext));
        Assert.True(KotoHelper.Replace(target, target.InitializerKoto!, error));
        Assert.Same(owner, error.DiagnosticCollection!.Owner);
        var diagnostics = owner.Finalize();
        var imported = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(expected.Code, imported.Code);
        Assert.Equal(expected.Path, diagnostics.Sources[imported.Source].Path);
        Assert.Equal(expected.Span, imported.Span);
        Assert.True(Binding.IsRecovery(error, out var cause));
        Assert.Equal(error.Cause, cause);
        _ = SourceRef.Of(error); // The recipient is not bound: its recorder numbers the subject, as Binding's does (DECISIONS R7-M152).
        error.ReportDerived(DiagnosticRequirement.Binding(BindingRequirement.MissingType), [cause]);
        Assert.Equal(imported, Assert.Single(owner.Finalize().Diagnostics));
    }

    [Fact]
    public void AForeignAttributeHeadDoesNotMoveTheRetainedRecipientTailThroughTheDonor()
    {
        var recipient = CompilationTestHelper.Parse("#Top\n#Bottom(1 +)\nfunc original() => ()", "recipient.kimi");
        var donor = CompilationTestHelper.ParseSuccess("#New\nfunc changed() => ()", "donor.kimi");
        var original = Assert.Single(KotoTree.Walk(recipient.Kotonoha.RootKoto).OfType<FunctionKoto>(), node => node.Name == "original");
        var changed = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<FunctionKoto>(), node => node.Name == "changed");
        var oldHead = Assert.IsType<AttributeKoto>(original.AttributeChain);
        var tail = Assert.IsType<AttributeKoto>(oldHead.AttributeChain);
        var context = tail.CodeContext;
        var recipientDiagnostics = TestDiagnostics.Of(recipient);
        var donorDiagnostics = TestDiagnostics.Of(donor);
        Assert.NotEmpty(recipientDiagnostics);
        var moved = Assert.IsType<AttributeKoto>(changed.AttributeChain);
        var reader = new TokenReader(moved.CodeContext, string.Empty, []);
        ParseTestHelper.Detach(moved, new AttributeKoto(ref reader, moved.Span, new IdentifierNameKoto(moved, "Placeholder")));
        Assert.True(KotoHelper.Replace(original, oldHead, moved));
        Assert.Same(tail, moved.AttributeChain);
        Assert.Same(context, tail.CodeContext);
        Assert.All(KotoTree.Walk(tail), node => Assert.Same(recipient.Kotonoha, node.Kotonoha));
        Assert.Equal(recipientDiagnostics, TestDiagnostics.Of(recipient));
        Assert.Equal(donorDiagnostics, TestDiagnostics.Of(donor));
    }

    // Root provenance replacement carries a malformed char literal's key: c (V) takes the literal of a custom owner's
    // `let changed = 'ab'` (I, InvalidCharLiteral_Kd: a char literal holds one scalar) and holds its lexical Error, imported.
    [Fact]
    public void SameModuleAttachmentImportsAMalformedCharLiteralsError()
    {
        var c = CompilationTestHelper.ParseSuccess("let value = 'a'");
        var owner = new DiagnosticOwner();
        c.Kotonoha.CreateCodeContext(owner.GetOrAddCollection("custom.kimi")).Parse(c.Kotonoha.RootKoto, new SourceDocument("custom.kimi", "let changed = 'ab'"));
        var fields = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FieldKoto>().ToArray();
        var value = Assert.Single(fields, node => node.NameKoto.IdentifierName == "value");
        var changed = Assert.Single(fields, node => node.NameKoto.IdentifierName == "changed");
        var literal = Assert.IsType<CharLiteralKoto>(changed.InitializerKoto);
        var expected = Assert.Single(owner.Finalize().Diagnostics);
        Assert.Equal("InvalidCharLiteral_Kd", expected.Code);
        ParseTestHelper.Detach(literal, new CodeBlockKoto(literal.CodeContext));
        Assert.True(KotoHelper.Replace(value, value.InitializerKoto!, literal));
        Assert.NotSame(owner, literal.DiagnosticCollection!.Owner);
        var imported = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(expected.Code, imported.Code);
        Assert.True(c.Bind().IsComplete); // A malformed literal keeps its Type; it lacks only its value (CharLiteralKoto.Value).
        c.Binding.ReportDiagnostics();
        Assert.Equal(imported, Assert.Single(TestDiagnostics.Of(c)));
        Assert.Contains(owner.Finalize().Diagnostics, diagnostic => diagnostic.Code == expected.Code);
    }

    // Root provenance replacement carries a virtual admission's key: a custom owner's `virtual func changed() => ()` (I,
    // InvalidVirtualDeclaration_Kd: SPEC 6.4.1, not a struct function) replaces c's root function; c holds the parser's record,
    // imported, and no PrerequisiteUnavailable_Kd, and the custom owner keeps its own (AST2).
    [Fact]
    public void SameModuleAttachmentImportsAVirtualDeclarationsRecord()
    {
        var c = CompilationTestHelper.ParseSuccess("func original() => ()");
        var owner = new DiagnosticOwner();
        c.Kotonoha.CreateCodeContext(owner.GetOrAddCollection("custom.kimi")).Parse(c.Kotonoha.RootKoto, new SourceDocument("custom.kimi", "virtual func changed() => ()"));
        var original = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), node => node.Name == "original");
        var changed = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), node => node.Name == "changed");
        var expected = Assert.Single(owner.Finalize().Diagnostics);
        Assert.Equal("InvalidVirtualDeclaration_Kd", expected.Code);
        ParseTestHelper.Detach(changed, new CodeBlockKoto(changed.CodeContext));
        Assert.True(KotoHelper.Replace(original.Parent!, original, changed));
        var imported = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(expected.Code, imported.Code);
        Assert.False(c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        Assert.Equal(imported, Assert.Single(TestDiagnostics.Of(c)));
        Assert.Contains(owner.Finalize().Diagnostics, diagnostic => diagnostic.Code == expected.Code);
    }

    // Relocation carries a held placement Error's key: a specialization in a body (I, MisplacedSyntax_Kd: SPEC 8.13.1, F.6) moves
    // with its function into another compilation, whose store then holds the placement's record and nothing derived from it.
    [Fact]
    public void MovingAMisplacedSpecializationImportsItsPlacementError()
    {
        var donor = CompilationTestHelper.Parse("func host()\n    specialize func id<i32>(x: i32) -> i32 => x\n    ()", "donor.kimi");
        var expected = Assert.Single(TestDiagnostics.Of(donor));
        Assert.Equal("MisplacedSyntax_Kd", expected.Code);
        var host = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<FunctionKoto>(), node => node.Name == "host");
        Assert.NotNull(Assert.Single(KotoTree.Walk(host).OfType<FunctionKoto>(), node => node.IsSpecialization).Placement);
        AssertMovedRecord(donor, host, expected);
    }

    // Relocation carries an effect item's key: an effect clause in a plain function's leading region (I, InvalidEffectBound_Kd:
    // SPEC 8.11.1, 7.5, F.3) moves with its function into another compilation, whose store then holds the item's record.
    [Fact]
    public void MovingAMisplacedEffectItemImportsItsRecord()
    {
        var donor = CompilationTestHelper.Parse("func host()\n    effect confined\n    ()", "donor.kimi");
        var expected = Assert.Single(TestDiagnostics.Of(donor));
        Assert.Equal("InvalidEffectBound_Kd", expected.Code);
        var host = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<FunctionKoto>(), node => node.Name == "host");
        Assert.NotNull(Assert.Single(host.EffectBounds).Misplacement);
        AssertMovedRecord(donor, host, expected);
    }

    // Moves a donor's root function over a recipient's: the recipient holds the donor's record, imported, before and after Binding.
    private static void AssertMovedRecord(Compilation donor, FunctionKoto moved, TestDiagnostic expected)
    {
        var recipient = CompilationTestHelper.ParseSuccess("func original() => ()", "recipient.kimi");
        var original = Assert.Single(KotoTree.Walk(recipient.Kotonoha.RootKoto).OfType<FunctionKoto>(), node => node.Name == "original");
        ParseTestHelper.Detach(moved, new CodeBlockKoto(moved.CodeContext));
        Assert.True(KotoHelper.Replace(original.Parent!, original, moved));
        Assert.Equal(expected, Assert.Single(TestDiagnostics.Of(recipient)));
        Assert.Equal(expected, Assert.Single(TestDiagnostics.Of(donor)));
        Assert.False(recipient.Bind().IsComplete);
        recipient.Binding.ReportDiagnostics();
        Assert.Equal(expected, Assert.Single(TestDiagnostics.Of(recipient)));
    }
}
