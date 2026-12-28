// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Linq;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 3.3.2, 15.3.1: trailing braces after a named Type bind the only slot of a one-slot schema, as a name declared
/// there with an equality relation does. They add no borrow layer; several slots, no slots and unknown schemas are rejected.</summary>
public class SingleSlotBindingTest
{
    private const string View = "struct V<T> {origin source}\n    public let value: ref{source}/T\n    public init(value: ref{source}/T) => self.value = value\n";
    private const string Pair = "struct P {origin left, origin right}\n    public let first: ref{left}/i32\n    public let second: ref{right}/i32\n";

    [Theory]
    [InlineData("func identity(x: V<i32>{origin a}) -> V<i32>{a} => x@move")]
    [InlineData("func identity(x: V<i32>) -> V<i32>{x.source} => x@move")]
    [InlineData("func wrap(x: ref{origin a}/i32) -> V<i32>{a} => V<i32>.init(x)")]
    [InlineData("func maybe(x: V<i32>) -> V<i32>{x.source}? => .Some(x@move)")]
    [InlineData("func tail(values: Slice<i32>{origin source}) -> Slice<i32>{source} => values[1..]")]
    [InlineData("struct W {origin s}\n    let value: V<i32>{s}")]
    [InlineData("struct Outer {origin s}\n    struct Inner\n        let value: V<i32>{s}")]
    [InlineData("func f(x: ref/i32)\n    let v: V<i32>{x} = V<i32>.init(x)")]
    [InlineData("func nested(x: ref{origin a}/V<i32>{origin b}) -> ref{a}/V<i32> => x@follow@ref")]
    [InlineData("func f(x: ref/i32) -> i32\n    let g = func [] (v: Slice<i32>{x}) -> Slice<i32>{x} => v@move\n    return 0")]
    [InlineData(Cursor + "func f(x: ref/i32) -> i32\n    let g = func [] (c: Cursor{x}) -> Cursor{x} => c@move\n    return 0")]
    [InlineData("struct Holder<s/T> {origin a}\n    s is owner or uniq\n    let item: s{a}/T\nfunc cached(h: Holder<i32>{static}) => ()")]
    [InlineData(Cursor + "func g(y: ref/i32) -> Cursor{y}.Item => $abort(\"u\")")]
    public void BindsTheOnlySlot(string source)
    {
        var c = MinimalEmissionTest.Analyze(View + source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void TheBoundSlotIsTheWrittenOrigin()
    {
        var c = MinimalEmissionTest.Analyze(View + "func identity(x: V<i32>{origin a}) -> V<i32>{a} => x@move");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var function = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "identity");
        var input = function.Parameters[0].Type.TypeOf()!;
        var result = function.ReturnType!.TypeOf()!;
        Assert.Same(Assert.Single(input.OriginArguments), Assert.Single(result.OriginArguments));
        Assert.Equal(SemanticsKind.Owner, result.Semantics);
    }

    [Theory]
    [InlineData(Pair + "func f(x: P{origin a}) => ()")]
    [InlineData("struct Plain\nfunc f(x: Plain{origin a}) => ()")]
    [InlineData("func f<T>(x: T{origin a}) => ()")]
    [InlineData("func f<T>(x: Option<ref{origin b}/T>{origin a}) => ()")]
    [InlineData(Projection + "func f(x: ref/i32) -> Pack.Item{static} => $abort(\"u\")")]
    [InlineData(Projection + "func f(x: ref/i32) -> Option<Pack.Item{static}> => .None")]
    [InlineData(Cursor + "func g(y: ref/i32) -> Cursor{y}.Item{y} => $abort(\"u\")")]
    [InlineData(PackOf + "raw/i32\nfunc f(x: ref/i32) -> Pack.Item{x} => $abort(\"u\")")]
    [InlineData(PackOf + "Slice<i32>{static}\nfunc f(x: ref/i32) -> Pack.Item{static} => $abort(\"u\")")]
    public void RejectsOtherSchemas(string source)
    {
        var c = MinimalEmissionTest.Analyze(View + source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidOriginBinding_Kd);
    }

    private const string PackOf = "contract Holder\n    associate Item\nstruct Pack\n    Self is Holder\n    associate Item is ";
    private const string Projection = PackOf + "ref{static}/i32\n";
    private const string Cursor = "contract Holder\n    associate Item\nstruct Cursor {origin at}\n    Self is Holder\n    associate Item is ref{at}/i32\n" +
        "    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n";

    // SPEC 3.3.2, 15.3.4, 23.1.2: a slot binding with no target records InvalidOriginBinding_Kd at the annotated Type, beside its atom's
    // own failure at the atom: a body annotation's `q` is no introduced name, and `self` names nothing outside a raw layer (SPEC 5.7).
    [Theory]
    [InlineData("func g<T>(v: T)\n    let z: T{q} = $abort(\"u\")\n", "T{q}", "q")]
    [InlineData(Pair + "func h(x: ref/i32)\n    let z: P{q} = $abort(\"u\")\n", "P{q}", "q")]
    [InlineData(PackOf + "raw/i32\nstruct Buf\n    let p: Pack.Item{self}\n", "Pack.Item{self}", "self")]
    public void ANoTargetBindingRecordsBesideItsAtom(string declarations, string use, string atom)
    {
        var source = declarations + "public func main() => ()\n";
        var records = DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code}: {(x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty)}");
        Assert.Equal([$"{nameof(DiagnosticCode.InvalidOriginBinding_Kd)}: {use}", $"{nameof(DiagnosticCode.MissingOriginBinding_Kd)}: {atom}"], records);
    }

    // SPEC 3.3.2, 8.5.1 (R7-E4 E4c, TypeOrigins' written Origin over a Type that carries its own): an associated-Type projection keeps
    // its Origin and declares no slot, so written Origin braces have no target: one InvalidOriginBinding_Kd at the use, a fact-less record.
    // An unbound `q` in the signature introduces a universally quantified Origin, also when it appears only in the result (15.3.4), so
    // `{q}` has the same one failure. The projection written alone is valid.
    [Theory]
    [InlineData("-> Pack.Item{x}", "Pack.Item{x}")]
    [InlineData("-> Pack.Item{origin q}", "Pack.Item{origin q}")]
    [InlineData("-> Pack.Item", null)]
    public void AProjectionThatCarriesItsOwnOriginGivesWrittenBracesNoTarget(string result, string? use)
    {
        var source = Projection + "func f(x: ref/i32) " + result + " => $abort(\"u\")\npublic func main() => ()\n";
        var records = DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code}: {(x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty)}");
        Assert.Equal(use is null ? [] : [$"{nameof(DiagnosticCode.InvalidOriginBinding_Kd)}: {use}"], records);
    }

    private const string ExecutionSource =
        "struct View {origin source}\n    public let value: ref{source}/i32\n    public init(value: ref{source}/i32) => self.value = value\n" +
        "func make(value: ref{origin a}/i32) -> View{a} => View.init(value)\n" +
        "func tail(values: Slice<i32>{origin source}) -> Slice<i32>{source} => values[1..]\n" +
        "let n: i32 = 5\nlet v = make(n@ref)\nlet numbers: Array<i32> = [1, 2, 3]\nlet rest = tail(numbers[..])\n" +
        "require v.value == 5 and rest.length == 2 and rest[0] == 2 else => $abort(\"slot\")\nConsole.writeLine(\"ok\")";

    [Fact]
    public void SlotBoundValuesExecute()
        => ScalarEmissionTest.EmitFixture("SingleSlotBinding", ExecutionSource, "ok\n");
}
