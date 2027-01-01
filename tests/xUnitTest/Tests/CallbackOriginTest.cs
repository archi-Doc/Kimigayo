// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 10.8, 15.3.4, 15.3.6: an Origin that a callback's signature quantifies is new for each call of the callback, so no Type that a call infers names it. Such a
// result would outlive the callee's local that the callback was given.
public class CallbackOriginTest
{
    private const string Keep = "Keep<ref/i32>.(Holder).Item";
    private const string KeepOfP = "Keep<ref{p}/i32>.(Holder).Item";

    private const string Library = """
        contract Holder
            associate Item
        struct Keep<T>
            Self is Holder
            associate Holder.Item is T
            let value: T
            public init(value: T) => self.value = value@move
        struct Row<T, U>
            Self is Holder
            associate Holder.Item is Keep<T>.(Holder).Item
            let value: (T, U)
            public init(value: (T, U)) => self.value = value@move
        struct View {origin s}
            Self is Holder
            associate Holder.Item is ref{s}/i32
            let at: ref{s}/i32
            public init(at: ref{s}/i32) => self.at = at
        struct Run<T>
            public alias Step = (Keep<ref/i32>.(Holder).Item) -> T
            public let f: Step
            public init(f: Step) => self.f = f@move
        struct RunAt<T> {origin p}
            public let f: (Keep<ref{p}/i32>.(Holder).Item) -> T
            public init(f: (Keep<ref{p}/i32>.(Holder).Item) -> T) => self.f = f@move
        struct Tool
            public init() => ()
            public func with<T>(self: ref/Self, f: (Keep<ref/i32>.(Holder).Item) -> T) -> T
                let n: i32 = 5
                return f(n)
            public func at<T>(self: ref/Self, p: ref/i32, f: (Keep<ref{p}/i32>.(Holder).Item) -> T) -> T => f(p)
        func same(x: ref/i32) -> ref{x}/i32 => x
        func some(x: ref/i32) -> Option<ref{x}/i32> => .Some(x)
        func both(x: ref/i32) -> (ref{x}/i32, i32) => (x, 1)
        func give<U>(x: ref/U) -> ref{x}/U => x
        func value(x: ref/i32) -> i32 => x@follow

        """;

    // A projection, or a pair whose Semantics is `owner`, puts an Origin that the input omits inside a Type at the input's outer layer. It is the callback's own all the
    // same, however it came there. Over an Origin that is one for the call of `apply`, the twin, the result is good.
    [Theory]
    [InlineData(Keep, KeepOfP, "same")]
    [InlineData(Keep, KeepOfP, "some")]
    [InlineData(Keep, KeepOfP, "both")]
    [InlineData(Keep, KeepOfP, "give<i32>")]
    [InlineData(Keep, KeepOfP, "stored")]
    [InlineData("View.(Holder).Item", "View{p}.(Holder).Item", "same")]
    [InlineData("Row<ref/i32, i32>.(Holder).Item", "Row<ref{p}/i32, i32>.(Holder).Item", "same")]
    [InlineData("Keep<" + Keep + ">.(Holder).Item", "Keep<" + KeepOfP + ">.(Holder).Item", "same")]
    [InlineData("ref/i32", "ref{p}/i32", "same")]
    public void ACallbacksOwnOriginEntersNoInferredType(string input, string fixedInput, string callback)
    {
        const string Run = "\nfunc run(q: ref/i32)\n    let stored = func [] (x: ref/i32) -> ref{x}/i32 => x\n";
        Assert.Equal(
            [$"MissingOriginBinding_Kd apply({callback})"],
            Records($"func apply<T>(f: ({input}) -> T) -> T\n    let n: i32 = 5\n    return f(n)" + Run + $"    let r = apply({callback})\n"));
        Assert.Empty(Records($"func apply<T>(p: ref/i32, f: ({fixedInput}) -> T) -> T => f(p)" + Run + $"    let r = apply(q, {callback})\n"));
        Assert.Empty(Records($"func apply<T>(f: ({input}) -> T) -> T\n    let n: i32 = 5\n    return f(n)" + Run + "    let r = apply(value)\n"));
    }

    // The ways in which a call infers the Type: a Constraint, a method, a constructor through an alias, a second input beside it, a second slot, a pair, the callee's own Origin.
    [Theory]
    [InlineData("func apply<F, T>(f: ref/F) -> T\n    F is Callable<(" + Keep + ") -> T>\n    let n: i32 = 5\n    return f(n)", "apply(same)", "func apply<F, T>(p: ref/i32, f: ref/F) -> T\n    F is Callable<(" + KeepOfP + ") -> T>\n    return f(p)", "apply(q, same)")]
    [InlineData("", "Tool.init().with(same)", "", "Tool.init().at(q, same)")]
    [InlineData("", "Run.init(same)", "", "RunAt.init(same)")]
    [InlineData("func apply<T>(f: (ref/i32, " + Keep + ") -> T) -> T\n    let n: i32 = 5\n    return f(n, n)", "apply(second)", "func apply<T>(p: ref/i32, f: (ref/i32, " + KeepOfP + ") -> T) -> T\n    let n: i32 = 5\n    return f(n, p)", "apply(q, second)")]
    [InlineData("func apply<T, U>(f: (" + Keep + ") -> T, g: (" + Keep + ") -> U) -> (U, T)\n    let n: i32 = 5\n    return (g(n), f(n))", "apply(value, same)", "func apply<T, U>(p: ref/i32, f: (" + KeepOfP + ") -> T, g: (" + KeepOfP + ") -> U) -> (U, T) => (g(p), f(p))", "apply(q, value, same)")]
    [InlineData("func apply<s/T>(f: (" + Keep + ") -> s/T) -> s/T\n    s is ref or owner\n    let n: i32 = 5\n    return f(n)", "apply(same)", "func apply<s/T>(p: ref/i32, f: (" + KeepOfP + ") -> s/T) -> s/T\n    s is ref or owner\n    return f(p)", "apply(q, same)")]
    [InlineData("func apply<s/U, T>(u: s/U, f: (s/ref/i32) -> T) -> T\n    s is owner\n    let n: i32 = 5\n    return f(n@ref)", "apply(1, same)", "func apply<s/U, T>(p: ref/i32, u: s/U, f: (s/ref{p}/i32) -> T) -> T\n    s is owner\n    return f(p)", "apply(q, 1, same)")]
    [InlineData("func apply<T>(f: (" + Keep + ") -> T, g: (T) -> i32) -> i32\n    let n: i32 = 5\n    return g(f(n))", "apply(same, value)", "func apply<T>(p: ref/i32, f: (" + KeepOfP + ") -> T, g: (T) -> i32) -> i32 => g(f(p))", "apply(q, same, value)")]
    public void NoWayOfInferenceTakesACallbacksOwnOrigin(string callee, string call, string fixedCallee, string fixedCall)
    {
        const string Run = "\nfunc second(x: ref/i32, y: ref/i32) -> ref{y}/i32 => y\nfunc run(q: ref/i32)\n    let r = ";
        Assert.Equal([$"MissingOriginBinding_Kd {call}"], Records(callee + Run + call + "\n"));
        Assert.Empty(Records(fixedCallee + Run + fixedCall + "\n"));
    }

    // SPEC 15.3.4: a header, an input's Name or a meet ties inputs of the callback to one Origin, which is new for each call all the same. The twin has an Origin that is one for
    // the call of `apply` there, p's.
    [Theory]
    [InlineData("{origin a} (ref{a}/i32, ref{a}/i32)", "(ref{p}/i32, ref{p}/i32)", "f(n, n)", "first")]
    [InlineData("{origin a} (ref{a}/i32, ref{a}/i32)", "(ref{p}/i32, ref{p}/i32)", "f(n, n)", "less")]
    [InlineData("{origin a} (ref{a}/i32, ref{a}/i32)", "(ref{p}/i32, ref{p}/i32)", "f(n, n)", "stored")]
    [InlineData("(x: ref/i32, y: ref{x}/i32)", "(ref{p}/i32, y: ref{p}/i32)", "f(n, n)", "first")]
    [InlineData("(x: ref/i32, y: ref{x}/i32)", "(ref{p}/i32, y: ref{p}/i32)", "f(n, n)", "less")]
    [InlineData("(x: ref/i32, y: ref/i32, z: ref{x and y}/i32)", "(x: ref/i32, y: ref/i32, z: ref{p}/i32)", "f(n, n, n)", "third")]
    [InlineData("{origin a, origin b} (ref{a}/i32, ref{b}/i32, ref{a and b}/i32)", "(ref/i32, ref/i32, ref{p}/i32)", "f(n, n, n)", "third")]
    [InlineData("{origin a} (ref/Array<ref{a}/i32>, ref{a}/i32)", "(ref/Array<ref/i32>, ref{p}/i32)", "f([n@ref], n)", "element")]
    public void AnOriginThatTiesInputsEntersNoInferredType(string inputs, string fixedInputs, string call, string callback)
    {
        const string Run = "\nfunc first(x: ref/i32, y: ref/i32) -> ref{x}/i32 => x\nfunc less(x: ref/i32, y: ref/i32) -> ref{x and y}/i32 => if x@follow < y@follow => x else => y\n" +
            "func third(x: ref/i32, y: ref/i32, z: ref/i32) -> ref{z}/i32 => z\nfunc element(x: ref/Array<ref/i32>, y: ref/i32) -> ref{y}/i32 => y\n" +
            "func run(q: ref/i32)\n    let stored = func [] (x: ref/i32, y: ref/i32) -> ref{x}/i32 => x\n";
        foreach (var (generic, form) in new[] { ("T", "f: {0} -> T"), ("F, T", "f: ref/F") })
        {
            var clause = generic == "T" ? string.Empty : "\n    F is Callable<{0} -> T>";
            Assert.Equal(
                [$"MissingOriginBinding_Kd apply({callback})"],
                Records($"func apply<{generic}>({form.Replace("{0}", inputs)}) -> T{clause.Replace("{0}", inputs)}\n    let n: i32 = 5\n    return {call}" + Run + $"    let r = apply({callback})\n"));
            Assert.Empty(Records($"func apply<{generic}>(p: ref/i32, {form.Replace("{0}", fixedInputs)}) -> T{clause.Replace("{0}", fixedInputs)}\n    return {call.Replace("n@ref", "p").Replace("n", "p")}" + Run + $"    let r = apply(q, {callback})\n"));
        }
    }

    // Each record's code and text.
    private static IEnumerable<string> Records(string source)
        => DiagnosticCorpus.Check(Library + source + "\npublic func main() => ()\n").Diagnostics.Select(x => $"{x.Code} {(Library + source).AsSpan(x.Span!.Value.Start, x.Span.Value.Length)}");
}
