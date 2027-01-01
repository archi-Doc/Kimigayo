// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class OriginSyntaxRevisionTest
{
    private const string View = "struct View<T> {origin source}\n    let value: ref{source}/T\nstruct Array<T>\n    let item: T\n";

    [Fact]
    public void EmbeddedLibraryUsesCurrentOriginSyntax()
    {
        var c = MinimalEmissionTest.Analyze("let value = 1");
        Assert.True(c.Bind().IsComplete, string.Join("\n", TestDiagnostics.Of(c).Select(x => $"{x.Path}:{x.Span}: {x.Message}")));
    }

    [Theory]
    [InlineData("View<i32>")]
    [InlineData("(View<i32>)")]
    [InlineData("owner/View<i32>")]
    [InlineData("Array<View<i32>>")]
    [InlineData("(View<i32>, View<i32>)")]
    [InlineData("ref/View<i32>")]
    [InlineData("[2 of View<i32>]")]
    public void AggregateInputOmissionIsIndependentAndStable(string input)
    {
        var c = MinimalEmissionTest.Analyze(View + $"func inspect(left: {input}, right: {input}) => ()");
        Assert.True(c.Binding.Result.IsComplete, string.Join("\n", c.Binding.Issues));
        var function = ParseTestHelper.GetChildren(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single();
        var left = Origins(function.Parameters[0].Type.TypeOf()!).Where(x => x.Kind == OriginKind.Input).ToArray();
        var right = Origins(function.Parameters[1].Type.TypeOf()!).Where(x => x.Kind == OriginKind.Input).ToArray();
        Assert.NotEmpty(left);
        Assert.DoesNotContain(left, right.Contains);
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(left, Origins(function.Parameters[0].Type.TypeOf()!).Where(x => x.Kind == OriginKind.Input));
    }

    [Theory]
    [InlineData("func identity(value: View<i32>) -> View<i32> => value", false)]
    [InlineData("func identity(value: View<i32>) -> View<i32>{value.source}\n    return value@move", true)]
    [InlineData("func identity {origin v} (value: View<i32>{v}, other: View<i32>{v}) -> View<i32>{v}\n    return value@move", true)]
    [InlineData("func inspect(callback: (View<i32>) -> ()) => ()", true)]
    [InlineData("func inspect(callback: (View<i32>{value.source}) -> (), value: View<i32>)\n    ()", true)]
    [InlineData("func inspect(value: ref/ref/i32) => ()", true)]
    [InlineData("func inspect {origin a} (value: ref/ref{a}/i32, other: ref{a}/i32) => ()", true)]
    [InlineData("func empty<T>(value: T) -> View<i32> => $abort(\"unreachable\")", false)]
    [InlineData("func empty<T is Owned>(value: T) -> View<i32>\n    $abort(\"unreachable\")", true)]
    [InlineData("func empty(value: i32) -> View<i32> => $abort(\"unreachable\")", true)]
    public void OmissionKeepsSignatureBoundariesAndResultContracts(string declaration, bool valid)
    {
        var c = MinimalEmissionTest.Analyze(View + declaration);
        Assert.Equal(valid, c.Binding.Result.IsComplete);
    }

    [Theory]
    [InlineData("func f {}() => ()")]
    [InlineData("func f origin a() => ()")]
    [InlineData("func f {a}(value: ref/i32 from a) => ()")]
    public void RejectsOldAndWrongRoleSyntax(string declaration)
        => Assert.NotEmpty(TestDiagnostics.Of(ParseTestHelper.Parse(View + declaration)));

    [Theory]
    [InlineData("struct S\n    init(! value: ref/i32) => ()")]
    [InlineData("struct S\n    computed item: i32\n        get(self: ref/Self) => 1")]
    [InlineData("struct Pair {origin a, origin b}\n    let first: ref{a}/i32\n    let second: ref{b}/i32\nfunc f(value: Pair, source: ref/i32)\n    value.a outlives source\n    source outlives value.a\n    ()")]
    [InlineData("struct Outer {origin a}\n    public struct Inner {origin b}\nfunc f(value: Outer{static}.Inner{static})\n    ()")]
    [InlineData("func f<s/T, U>(first: s/T, second: s/U)\n    s is ref\n    ()\nlet value: i32 = 1\nf(value@ref, value@ref)")]
    [InlineData("func f<s/T, U>(first: s/T, second: s/U)\n    s is owner\n    ()\nf<i32, i32>(1, 2)")]
    [InlineData("func f<s/T, U> {origin firstOrigin} (first: s{firstOrigin}/T, second: s/U) -> s{firstOrigin and second}/U\n    s is ref\n    return second")]
    [InlineData("func f<s/T, U> {origin firstOrigin} (first: s{firstOrigin}/T, second: s/U) -> s{firstOrigin and second}/U\n    s is uniq\n    return second")]
    [InlineData("func f<s/T, U>(first: s/T, second: s/U)\n    s is ref\n    let local: s/U = second")]
    [InlineData("func origin(from: i32) -> i32 => from")]
    public void NewDeclarationAndApplicationFormsBind(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, string.Join("\n", c.Binding.Issues));
        Assert.False(c.Diagnostics.HasSyntaxErrors(c.Kotonoha));
        Assert.True(c.Bind().IsComplete);
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);

        var builder = default(IndentedStringBuilder);
        try
        {
            c.Kotonoha.RootKoto.UnparseAll(ref builder);
            var written = MinimalEmissionTest.Analyze(builder.ToString());
            Assert.True(written.Binding.Result.IsComplete, builder.ToString());
        }
        finally
        {
            builder.Dispose();
        }
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void ContractComparisonUsesQuantificationNotSpelling(bool requiredStatic, bool implementationStatic, bool valid)
    {
        var required = requiredStatic ? "\n        value.source outlives static\n        static outlives value.source" : string.Empty;
        var implementation = implementationStatic ? "\n        value.source outlives static\n        static outlives value.source" : string.Empty;
        var source = View + $"contract C\n    func inspect(self, value: View<i32>) -> (){required}\nstruct S\n    Self is C\n    public func inspect(self, value: View<i32>) -> (){implementation}\n        ()";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Diagnostics.HasSyntaxErrors(c.Kotonoha));
        Assert.Equal(valid, c.Binding.Result.IsComplete);
    }

    [Fact]
    public void SpecializationInheritsTheOriginalResultOrigin()
    {
        var c = MinimalEmissionTest.Analyze(View + "group G\n    func identity<T> {origin result} (value: View<T>) -> View<T>{result}\n        result outlives value.source\n        value.source outlives result\n        return value@move\n    specialize func identity<i32>(value: View<i32>) -> View<i32> => value@move");
        Assert.True(c.Binding.Result.IsComplete, string.Join("\n", c.Binding.Issues));
        var functions = ParseTestHelper.GetChildren(c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "G")).OfType<FunctionKoto>().ToArray();
        Assert.Equal(Origins(functions[0].Parameters[0].Type.TypeOf()!).Select(x => x.Slot), Origins(functions[1].Parameters[0].Type.TypeOf()!).Select(x => x.Slot));
        Assert.True(c.Bind().IsComplete);
    }

    [Theory]
    [InlineData("func inspect(value: View<i32>) => ()\nlet f: (View<i32>{static}) -> () = inspect", true)]
    [InlineData("func inspect(value: ref{static}/i32) => ()\nlet f: (ref/i32) -> () = inspect", false)]
    [InlineData("func inspect(value: ref/i32) => ()\nlet f: (ref{static}/i32) -> () = inspect", true)]
    [InlineData("func inspect() -> i32 => 1\nlet f: (i32) -> i32 = inspect", false)]
    [InlineData("func inspect(value: i32) -> i32 => value\nlet f: (i32) -> bool = inspect", false)]
    public void FunctionReferencesCheckCompleteOriginContracts(string source, bool valid)
    {
        var compilation = MinimalEmissionTest.Analyze(View + source);
        Assert.Equal(valid, compilation.Binding.Result.IsComplete);
        Assert.Equal(valid, CompilationTestHelper.Reload(compilation).Bind().IsComplete);
    }

    [Fact]
    public void SpecializationWithAnAnonymousAggregateOriginExecutes()
    {
        const string Source = "struct Counter\n    public var value: i32 = 7\nstruct View<T> {origin source}\n    public let value: ref{source}/T\n    public init(value: ref{source}/T) => self.value = value\nfunc read<T>(view: ref/View<T>) -> i32 => 1\nspecialize func read<Counter>(view: ref/View<Counter>) -> i32 => view.value.value\nlet counter = Counter.init()\nlet view = View<Counter>.init(counter@ref)\nif read(view@ref) != 7 => $abort(\"specialization\")\n";
        var compilation = MinimalEmissionTest.Analyze(Source);
        Assert.True(compilation.Analysis.IsVerified, string.Join("\n", compilation.Binding.Obligations) + "\n" + MinimalEmissionTest.Describe(compilation));
        ScalarEmissionTest.EmitFixture("AnonymousOriginSpecialization", Source, string.Empty);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AnonymousAggregateBorrowExecutesAndKeepsItsLoan()
    {
        const string Source = "struct Counter\n    public var value: i32 = 7\nstruct View {origin source}\n    public let counter: ref{source}/Counter\n    public init(counter: ref{source}/Counter) => self.counter = counter\nfunc read(view: ref/View) -> i32 => view.counter.value\nvar counter = Counter.init()\nlet view = View.init(counter@ref)\nif read(view@ref) != 7 => $abort(\"bad value\")\n";
        var valid = MinimalEmissionTest.Analyze(Source);
        Assert.True(valid.Analysis.IsVerified, string.Join("\n", valid.Binding.Obligations) + "\n" + MinimalEmissionTest.Describe(valid));
        ScalarEmissionTest.EmitFixture("AnonymousAggregateOrigin", Source, string.Empty);
        valid = CompilationTestHelper.Reload(valid);
        for (var i = 0; i < 3; i++)
        {
            Assert.True(valid.Bind().IsComplete);
            valid.Binding.CheckStartup(OutputKind.Application);
            Assert.True(valid.Analyze().IsVerified);
            Assert.True(valid.Generate(TextWriter.Null), MinimalEmissionTest.Describe(valid));
        }

        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            valid.Analyze();
            valid.Generate(TextWriter.Null);
        }));
        var invalid = MinimalEmissionTest.Analyze(Source.Replace("if read", "counter.value = 8\nif read", StringComparison.Ordinal));
        Assert.False(invalid.Generate(TextWriter.Null));
    }

    private static IEnumerable<BoundOrigin> Origins(BoundType type)
    {
        if (type.Origin is { } origin)
        {
            yield return origin;
        }

        foreach (var argument in type.OriginArguments)
        {
            yield return argument;
        }

        foreach (var component in type.Components)
        {
            foreach (var nested in Origins(component))
            {
                yield return nested;
            }
        }
    }
}
