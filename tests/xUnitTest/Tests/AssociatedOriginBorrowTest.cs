// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class AssociatedOriginBorrowTest
{
    private const string SharedFamily = "contract C\n    associate Item{origin a} is ref{a}/i32\nstruct S\n    Self is C\nfunc f(x: ref{origin source}/i32) -> S.(C).Item{source} => x\n";

    [Theory]
    [InlineData("contract C\n    associate Item{origin a} is ref{a}/i32\nstruct S\n    Self is C")]
    [InlineData("contract C\n    associate Item{origin a}\nstruct S\n    Self is C\n    associate C.Item{origin b} is ref{b}/i32")]
    public void BorrowFamilySubstitutesApplicationOrigin(string declarations)
    {
        var c = MinimalEmissionTest.Analyze(declarations + "\nfunc f(x: ref{origin source}/i32) -> S.(C).Item{source} => x");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var f = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "f");
        Assert.Same(f.Parameters[0].Type.TypeOf(), f.ReturnType!.TypeOf());
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("a and b")]
    public void GenericFixedFamilySubstitutesOriginExpressions(string argument)
    {
        var c = MinimalEmissionTest.Analyze("contract C\n    associate Item{origin step} is ref{step}/i32\nfunc f<T>(x: ref{origin a}/i32, y: ref{origin b}/i32) -> T.(C).Item{" + argument + "}\n    T is C\n    return x");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void EmitsSharedBorrow()
        => ScalarEmissionTest.EmitFixture("AssociatedOriginShared", SharedFamily + "var value = 7\nlet borrowed = f(value@ref)\nrequire borrowed == 7 else => $abort(\"shared\")\nConsole.writeLine(\"shared\")", "shared\n");

    [Fact]
    public void BorrowedResultKeepsSourceLoan()
    {
        var c = MinimalEmissionTest.Analyze(SharedFamily + "var value = 7\nlet borrowed = f(value@ref)\nvalue = 9\nlet observed: i32 = borrowed");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
        Assert.NotEmpty(c.Problems);
        using var writer = new StringWriter();
        Assert.False(c.Generate(writer));
        Assert.Empty(writer.ToString());
    }

    [Fact]
    public void ApplicationCannotExtendInputLifetime()
    {
        var c = MinimalEmissionTest.Analyze(SharedFamily.Replace("Item{source}", "Item{static}", StringComparison.Ordinal));
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified); // R7-O1 H: the analysis rejects it (A5's record; Binding judges no body relation, F-H1-5).
    }

    [Fact]
    public void EmitsExclusiveBorrow()
    {
        const string source = "contract C\n    associate Item{origin a} is uniq{a}/i32\nstruct S\n    Self is C\nfunc f(x: uniq{origin a}/i32) -> S.Item{a} => x@move\nvar value = 7\nlet borrowed = f(value@uniq)\nborrowed@follow = 9\nrequire value == 9 else => $abort(\"exclusive\")\nConsole.writeLine(\"exclusive\")";
        ScalarEmissionTest.EmitFixture("AssociatedOriginExclusive", source, "exclusive\n");
    }

    [Fact]
    public void EmitsTwoOriginTuple()
    {
        const string source = "contract C\n    associate Item{origin a, origin b}\nstruct S\n    Self is C\n    associate C.Item{origin left, origin right} is (ref{left}/i32, ref{right}/i32)\nfunc f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.Item{a, b} => (x, y)\nlet x = 7\nlet y = 9\nlet pair = f(x@ref, y@ref)\nrequire pair.0 == 7 and pair.1 == 9 else => $abort(\"tuple\")\nConsole.writeLine(\"tuple\")";
        ScalarEmissionTest.EmitFixture("AssociatedOriginTuple", source, "tuple\n");
    }

    [Fact]
    public void EmitsBorrowedFixedArray()
    {
        const string source = "contract C\n    associate Item{origin a} is [1 of ref{a}/i32]\nstruct S\n    Self is C\nfunc f(x: [1 of ref{origin a}/i32]) -> S.Item{a} => x\nlet value = 7\nlet input: [1 of ref/i32] = [value@ref]\nlet result = f(input)\nrequire result[0] == 7 else => $abort(\"array\")\nConsole.writeLine(\"array\")";
        ScalarEmissionTest.EmitFixture("AssociatedOriginArray", source, "array\n");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" is ref{step}/i32")]
    public void EmitsGenericBorrowRequirement(string definition)
    {
        var source = "contract C\n    associate Item{origin step}" + definition + "\n    func borrow(self: ref/Self, value: ref{origin a}/i32) -> Self.Item{a}\nstruct S\n    Self is C\n    associate C.Item{origin b} is ref{b}/i32\n    public init() => ()\n    public func borrow(self: ref/Self, value: ref{origin source}/i32) -> ref{source}/i32 => value\nfunc relay<T>(source: ref/T, value: ref{origin a}/i32) -> T.(C).Item{a}\n    T is C\n    return source.borrow(value)\nlet source = S.init()\nvar value = 7\nlet borrowed = relay(source@ref, value@ref)\nrequire borrowed == 7 else => $abort(\"generic borrow\")\nConsole.writeLine(\"generic borrow\")";
        ScalarEmissionTest.EmitFixture("AssociatedOriginGenericBorrow" + (definition.Length == 0 ? "Open" : "Fixed"), source, "generic borrow\n");
    }

    [Theory]
    [InlineData("contract C\n    associate Item{origin a} is ref{a}/i32\nstruct S\n    Self is C\n    associate C.Item{origin b} is uniq{b}/i32")]
    public void IncompatibleDefinitionsAreRejected(string source)
    {
        ParseTestHelper.ParseSuccess(source);
        Assert.False(MinimalEmissionTest.Analyze(source).Binding.Result.IsComplete);
    }

    [Fact]
    public void EditingApplicationRevokesAndRestoresTheOriginCertificate()
    {
        var c = MinimalEmissionTest.Analyze(SharedFamily + "let value = 7\nlet result = f(value@ref)");
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var application = AppliedProjection(c.Kotonoha);
        var original = application.OriginEntries!.Items.Single().Value;
        var donor = ParseTestHelper.ParseSuccess(SharedFamily.Replace("Item{source}", "Item{static}", StringComparison.Ordinal));
        var replacement = AppliedProjection(donor).OriginEntries!.Items.Single().Value;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(application, original, replacement));
        using var writer = new StringWriter();
        Assert.False(c.Generate(writer));
        Assert.Empty(writer.ToString());
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        c.Analyze();
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified); // R7-O1 H: the analysis rejects it (A5's record; Binding judges no body relation, F-H1-5).
        Assert.True(KotoHelper.Replace(application, replacement, original));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void EditingAConstraintSubjectReplacesItsOrigin()
    {
        const string Source = "contract C\n    associate Item{origin a} is ref{a}/i32\nfunc f<T>(x: T, y: ref{origin source}/i32) -> i32\n    T is C\n    T.(C).Item{source} is Copy\n    return 0";
        var subject = AppliedProjection(ParseTestHelper.ParseSuccess(Source));
        var original = subject.OriginEntries!.Items.Single().Value;
        var replacement = AppliedProjection(ParseTestHelper.ParseSuccess(Source.Replace("Item{source}", "Item{static}", StringComparison.Ordinal))).OriginEntries!.Items.Single().Value;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(subject, original, replacement));
        Assert.Equal("T.(C).Item{static}", subject.ToString());
        Assert.True(KotoHelper.Replace(subject, replacement, original));
        Assert.Equal("T.(C).Item{source}", subject.ToString());
    }

    private static TypeSemanticsKoto AppliedProjection(Kotonoha source)
        => KotoTree.Walk(source.RootKoto).OfType<TypeSemanticsKoto>().Single(static x => x.Type is MemberAccessKoto && x.OriginEntries is not null);
}
