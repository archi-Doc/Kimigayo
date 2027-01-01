// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 15.3.4, F.5: the Origin header of a Function Type, of a `Callable`'s signature and of an anonymous function, and the Names of a Function Type's inputs. What such a signature
// asks of its taker is in InputPremiseTest, what its calls give in CallbackOriginTest; a named callable's header in OriginHeaderTest.
public class NestedHeaderTest
{
    private const string View = "struct View {origin s}\n    public let at: ref{s}/i32\n    public init(at: ref{s}/i32) => self.at = at\n";
    private const string Main = "\npublic func main() => ()\n";
    private const string Names = ", first declaration";

    // Where a Type stands a header may begin it, Names may stand on each input or some, and both say Origins wherever the signature is.
    [Theory]
    [InlineData("func f(g: {origin a} (ref{a}/i32, ref{a}/i32) -> ref{a}/i32, n: ref/i32) -> ref{n}/i32 => g(n, n)")]
    [InlineData("func f(g: (i32, p: ref/i32, ref/i32) -> ref{p}/i32, n: ref/i32, m: ref/i32) -> ref{n}/i32 => g(1, n, m)")]
    [InlineData("func f(g: (owner: ref/i32, group: ref/i32) -> ref{owner}/i32, n: ref/i32, m: ref/i32) -> ref{n}/i32 => g(n, m)")]
    [InlineData("func f(g: (count: i32, price: ref/i32) -> i32) -> i32 => g(1, 2)")]
    [InlineData("func f(g: {origin a,} (ref{a}/i32, q: ref{a}/i32,) -> ()) => ()")]
    [InlineData("func f(g: {origin a} () -> Option<ref{a}/i32>) => ()")]
    [InlineData(View + "func f(g: (p: View, q: ref{p.s}/i32) -> ref{p.s}/i32, v: View) -> ref{v.s}/i32\n    let at = v.at\n    return g(v@move, at)")]
    [InlineData("func f(g: (p: ref/i32, q: ref/i32) -> {origin a} (ref{a}/i32, ref{a}/i32) -> ref{a}/i32) => ()")]
    [InlineData("func f(g: {origin a} (ref{a}/i32, ref{a}/i32, (ref{a}/i32) -> ref{a}/i32) -> ()) => ()")]
    [InlineData("func f(g: (p: ref/i32, (q: ref/i32) -> ref{p}/i32) -> ()) => ()")]
    [InlineData("func f(p: ref/i32, g: (p: ref/i32, q: ref/i32) -> ref{p}/i32) => ()")]
    [InlineData("func f {origin a} (x: ref{a}/i32, y: ref{a}/i32, g: (a: ref/i32, q: ref/i32) -> ref{a}/i32) => ()")]
    [InlineData("alias Step = {origin a} (ref{a}/i32, ref{a}/i32) -> ref{a}/i32\nfunc f(g: Array<Step>, h: Option<(p: ref/i32, q: ref/i32) -> ref{q}/i32>, i: ref/({origin a} (ref{a}/i32, ref{a}/i32) -> i32)) => ()")]
    [InlineData("func f<F>(g: F, n: ref/i32) -> ref{n}/i32\n    F is {origin a} (ref{a}/i32, ref{a}/i32) -> ref{a}/i32\n    return g(n, n)")]
    [InlineData("contract C\n    associate Fn\nstruct S\n    Self is C\n    associate C.Fn is {origin b} (ref{b}/i32, ref{b}/i32) -> ref{b}/i32\nstruct R\n    Self is C\n    associate C.Fn is (x: ref/i32, y: ref/i32) -> ref{y}/i32")]
    [InlineData("func f<F>(g: ref/F, n: ref/i32, m: ref/i32) -> ref{n}/i32\n    F is Callable<(x: ref/i32, y: ref/i32) -> ref{x}/i32>\n    return g(n, m)")]
    [InlineData("func f(n: ref/i32) -> i32\n    let g = func [] {origin a} (p: ref{a}/i32, q: ref{a}/i32) -> i32\n        let z: ref{a}/i32 = q\n        let w = func [] (u: ref{a}/i32) -> i32 => u@follow\n        return w(z)\n    return g(n, n)")]
    [InlineData("func f(n: ref/i32) -> i32\n    let g = func {origin a} (p: ref{a}/i32, q: ref{a}/i32) -> ref{a}/i32 => if n@follow > 0 => p else => q\n    return g(n, n)@follow")]
    public void AHeaderAndNamesStandWhereASignatureDoes(string source) => Assert.Equal(string.Empty, Records(source));

    [Theory]
    [InlineData("func f(g: (p: ref/i32, p: ref/i32) -> ref{p}/i32) => ()", "DuplicateBinding_Kd 1:24 p" + Names)]
    [InlineData("func f(g: (p: i32, q: i32, p: i32) -> i32) => ()", "DuplicateBinding_Kd 1:28 p" + Names)]
    [InlineData("func f(g: {origin a, origin a} (ref{a}/i32, ref{a}/i32) -> ()) => ()", "DuplicateBinding_Kd 1:29 a" + Names)]
    [InlineData("func f(g: {origin p} (p: ref{p}/i32, q: ref{p}/i32) -> ()) => ()", "DuplicateBinding_Kd 1:19 p" + Names)]
    [InlineData("func f {origin a} (x: ref{a}/i32, y: ref{a}/i32, g: {origin a} (ref{a}/i32, ref{a}/i32) -> ()) => ()", "DuplicateBinding_Kd 1:61 a, Origin slot")]
    [InlineData("func f(a: i32, g: {origin a} (ref{a}/i32, ref{a}/i32) -> ()) => ()", "DuplicateBinding_Kd 1:27 a" + Names)]
    [InlineData("func f()\n    let a = 1\n    let g: Option<{origin a} (ref{a}/i32, ref{a}/i32) -> ()> = .None", "DuplicateBinding_Kd 3:27 a" + Names)]
    [InlineData("func f(g: {origin a} (ref{a}/i32, ref{a}/i32, {origin a} (ref{a}/i32, ref{a}/i32) -> ()) -> ()) => ()", "DuplicateBinding_Kd 1:55 a" + Names)]
    [InlineData("func f(g: (p: ref/i32, {origin p} (ref{p}/i32, ref{p}/i32) -> ()) -> ()) => ()", "DuplicateBinding_Kd 1:32 p" + Names)]
    [InlineData("func f {origin a} (x: ref{a}/i32, y: ref{a}/i32)\n    let g = func [] {origin a} (p: ref{a}/i32, q: ref{a}/i32) -> i32 => 0", "DuplicateBinding_Kd 2:29 a, Origin slot")]
    [InlineData("func f(a: i32)\n    let g = func [] {origin a} (p: ref{a}/i32, q: ref{a}/i32) -> i32 => 0", "DuplicateBinding_Kd 2:29 a" + Names)]
    [InlineData("func f(g: {origin a} (ref{a}/i32, ref{a}/i32) -> (), h: Option<ref{a}/i32>) => ()", "MissingOriginBinding_Kd 1:68 a")]
    [InlineData("func f(g: (p: ref/i32) -> (), h: Option<ref{p}/i32>) => ()", "MissingOriginBinding_Kd 1:45 p")]
    [InlineData("func f(g: (p: ref/i32) -> ref{q}/i32) => ()", "MissingOriginBinding_Kd 1:31 q")]
    [InlineData("func f(g: (p: Nosuch, q: ref{p}/i32) -> ()) => ()", "UnresolvedBinding_Kd 1:15 Nosuch")]
    [InlineData("func f(g: (p: i32, q: ref{p}/i32) -> ()) => ()", "InvalidOriginBinding_Kd 1:27 p")]
    [InlineData("func f(x: ref/i32)\n    let g = func [] {origin a} (p: ref{a}/i32, q: ref{a}/i32) -> i32\n        func h(z: ref{a}/i32) -> i32 => 0\n        return h(p)", "InvalidOriginBinding_Kd 3:23 a, ")]
    [InlineData("func f(a: i32, g: {origin a, origin b} () -> (Option<ref{a}/i32>, Option<ref{b}/i32>)) => ()\nfunc h(g: {origin c} () -> (Option<ref{c}/i32>, Option<ref{c}/i32>)) => f(1, g@move)", "DuplicateBinding_Kd 1:27 a" + Names)]
    [InlineData("func mk() -> (Option<ref{origin s}/i32>, Option<ref{s}/i32>) => (.None, .None)\nfunc f(a: i32, k: ref/i32)\n    let g: () -> (Option<ref{k}/i32>, Option<ref{origin a}/i32>) = mk", "DuplicateBinding_Kd 3:57 a" + Names)]
    [InlineData("func f(g: (x: i32, y: i32) -> i32) -> i32 => g(x: 1, y: 2)", "NoApplicableOverload_Kd 1:46 g(x: 1, y: 2)")]
    public void ANameIsOneAndEndsWithItsSignature(string source, string records) => Assert.Equal(records, Records(source));

    // An input whose Type leads back to it has no Origin: one Error at each Type of the circle that the demand comes back to.
    [Theory]
    [InlineData("func f(g: (x: ref/ref{x}/i32) -> ()) => ()", "CyclicBinding_Kd 1:11 (x: ref/ref{x}/i32)")]
    [InlineData("func f() => ()\nfunc g() -> i32\n    let h = func [] (x: ref/ref{x}/i32) -> i32 => 0\n    return 0", "CyclicBinding_Kd 3:25 ref/ref{x}/i32")]
    [InlineData("func f() => ()\nfunc g() -> i32\n    let h = func [] (x: ref{x}/i32) -> i32 => 0\n    return 0", "CyclicBinding_Kd 3:25 ref{x}/i32")]
    [InlineData("func f(g: (x: ref{y}/i32, y: ref{x}/i32) -> ()) => ()", "CyclicBinding_Kd 1:15 ref{y}/i32 | CyclicBinding_Kd 1:30 ref{x}/i32")]
    [InlineData("func f() => ()\nfunc g() -> i32\n    let h = func [] (x: ref{y}/i32, y: ref{x}/i32) -> i32 => 0\n    return 0", "CyclicBinding_Kd 3:25 ref{y}/i32 | CyclicBinding_Kd 3:40 ref{x}/i32")]
    public void NamesFormNoCircle(string source, string records) => Assert.Equal(records, Records(source));

    // 15.3.4 (Superfluous declarations), as for a named callable (OriginHeaderTest). `text` is the program after the repair; null where none is offered, as for an input that has no Name yet.
    [Theory]
    [InlineData("func f(g: {origin a} (x: ref{a}/i32, y: ref/i32) -> ref{a}/i32) => ()", "1:19 the Name x says this Origin: {x}", "func f(g: (x: ref/i32, y: ref/i32) -> ref{x}/i32) => ()")]
    [InlineData("func f(g: {origin a} (ref{a}/i32, ref/i32) -> ref{a}/i32) => ()", "1:19 a Name of its one input says this Origin: give the input a Name", null)]
    [InlineData(View + "func f(g: {origin a} (x: ref/View{a}) -> ref{a}/i32) => ()", "4:19 the Name x says this Origin: {x.s}", View + "func f(g: (x: ref/View) -> ref{x.s}/i32) => ()")]
    [InlineData("func f(g: {origin a} (ref/Array<ref{a}/i32>) -> i32) => ()", "1:19 an omitted Origin is new for each call too", "func f(g: (ref/Array<ref/i32>) -> i32) => ()")]
    [InlineData("func f(g: {origin a} (i32) -> i32) => ()", "1:19 a stands in no input and not in the result", null)]
    [InlineData("func f<F>(g: F)\n    F is Callable<{origin a} (x: ref{a}/i32) -> ref{a}/i32>", "2:27 the Name x says this Origin: {x}", "func f<F>(g: F)\n    F is Callable<(x: ref/i32) -> ref{x}/i32>")]
    [InlineData("func f()\n    let g = func [] {origin a} (x: ref{a}/i32) -> ref{a}/i32 => x", "2:29 the Name x says this Origin: {x}", "func f()\n    let g = func [] (x: ref/i32) -> ref{x}/i32 => x")]
    [InlineData("func f()\n    let g = func [] {origin a} (x: ref/Array<ref{a}/i32>) -> isize => x.length", "2:29 an omitted Origin is new for each call too", "func f()\n    let g = func [] (x: ref/Array<ref/i32>) -> isize => x.length")]
    public void ANameThatTheSignatureDoesNotNeedIsAnError(string source, string record, string? text)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(source + Main).Diagnostics);
        var start = error.Span!.Value.Start;
        Assert.Equal((nameof(DiagnosticCode.InvalidOriginBinding_Kd), record), (error.Code, $"{source.AsSpan(0, start).Count('\n') + 1}:{start - source.LastIndexOf('\n', start)} {error.Label}"));
        if (text is null)
        {
            Assert.Null(error.Repairs);
            return;
        }

        Assert.Equal(text + Main, UnnecessaryUnsafeBlockTest.Apply(source + Main, Assert.Single(error.Repairs!).Edits));
        Assert.Equal(string.Empty, Records(text));
    }

    [Theory]
    [InlineData("func f(g: {origin a} ((ref{a}/i32) -> ref{a}/i32) -> ()) => ()")]
    [InlineData("func f(g: {origin a} (ref/Array<ref{a}/i32>) -> ref{a}/i32) => ()")]
    [InlineData("func f(g: {origin a, origin b} (Option<ref{a and b}/i32>) -> i32) => ()")]
    [InlineData("func f()\n    let g = func [] {origin a} (x: ref/Array<ref{a}/i32>) -> i32\n        let y: ref{a}/i32 = x[0]@follow\n        return y@follow")]
    public void ANameThatNothingElseSaysStands(string source) => Assert.Equal(string.Empty, Records(source));

    // SPEC F.5: a header or Names begin a Function Type and nothing else.
    [Theory]
    [InlineData("func f(g: {origin a} (ref{a}/i32, ref{a}/i32)) => ()", "ExpectedSyntax_Kd 1:46 )")]
    [InlineData("func f(g: (x: i32, y: i32)) => ()", "ExpectedSyntax_Kd 1:27 )")]
    [InlineData("func f(g: {a} (ref{a}/i32) -> ()) => ()", "ExpectedSyntax_Kd 1:12 a")]
    public void AHeaderNeedsAnArrow(string source, string records) => Assert.Equal(records, Records(source));

    // The text of a signature is written as it stands, and Hover shows its Origins by their Names.
    [Theory]
    [InlineData("{origin a} (ref{a}/i32, ref{a}/i32) -> ref{a}/i32", "{origin a} (ref{a}/i32, ref{a}/i32) -> ref{a}/i32")]
    [InlineData("(x: ref/i32, y: ref/i32) -> ref{x}/i32", "(x: ref{x}/i32, y: ref{y}/i32) -> ref{x}/i32")]
    [InlineData("(i32, p: ref/i32) -> ref{p}/i32", "(i32, p: ref{p}/i32) -> ref{p}/i32")]
    [InlineData("(p: View) -> ref{p.s}/i32", "(p: View{p.s}) -> ref{p.s}/i32")]
    [InlineData("{origin a} () -> (p: ref{a}/i32, q: ref/i32) -> ()", "{origin a} () -> (p: ref{a}/i32, q: ref{q}/i32) -> ()")]
    [InlineData("(count: i32, price: i32) -> i32", "(i32, i32) -> i32")] // Names are no part of a Type.
    public void ASignatureShowsItsNames(string type, string shown)
    {
        var c = MinimalEmissionTest.Analyze(View + $"func f(g: {type}) => ()" + Main);
        Assert.True(c.Binding.Result.IsComplete, type + "\n" + MinimalEmissionTest.Describe(c));
        var function = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        Assert.Equal(type, function.Parameters[0].Type.ToString());
        Assert.Equal(shown, c.Binding.HoverTypeName(function.Parameters[0].Type.TypeOf()!));
    }

    // SPEC 7.7.1, 10.7: a literal under its own header has the expected result as its inputs read it, and is compared then, wherever an expected signature (%S) meets it (%F).
    [Theory]
    [InlineData("func f()\n    let g: %S = %F")]
    [InlineData("func run(g: %S) => ()\nfunc f() => run(%F)")]
    [InlineData("func run(g: %S) => ()\nfunc run(g: (i32) -> i32) => ()\nfunc f() => run(%F)")]
    [InlineData("func run<F>(g: F)\n    F is Callable<%S>\n    let h = g@move\nfunc f() => run(%F)")]
    [InlineData("func run(g: %S = %F) => ()")]
    [InlineData("func run(g: (i32) -> (%S)) => ()\nfunc f() => run(func [] (i: i32) => %F)")]
    [InlineData("func f() -> (%S) => %F")]
    [InlineData("struct S\n    public let g: %S\n    public init(g: %S) => self.g = g@move\nfunc f() -> S => S.init(%F)")]
    [InlineData("func f()\n    let g: Array<%S> = [%F]")]
    [InlineData("func f(c: bool)\n    let g: %S = if c => %F else => func [] (x, y) => x")]
    public void AnExpectedResultIsReadUnderTheLiteralsHeader(string source)
    {
        Assert.Equal(string.Empty, At("{origin a} (ref{a}/i32, ref{a}/i32) -> ref{a}/i32"));
        Assert.Matches(@"^UnprovenOriginRelation_Kd \d+:\d+ y$", At("(x: ref/i32, y: ref/i32) -> ref{x}/i32"));

        string At(string signature) => Records(source.Replace("%S", signature, StringComparison.Ordinal).Replace("%F", "func [] {origin e} (x: ref{e}/i32, y: ref{e}/i32) => y", StringComparison.Ordinal));
    }

    // What an Origin of the header is given at all its places decides: one tied beyond the expected inputs gives no result there, a fixed one stands beside it.
    [Theory]
    [InlineData("let g: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = func [] {origin e} (x: ref{e}/i32, y: ref{e}/i32) => y", "")]
    [InlineData("let g: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = func [] (x: ref{y}/i32, y: ref/i32) => x", "")]
    [InlineData("let g: (ref{p}/i32, ref{p}/i32) -> ref{p}/i32 = func [] {origin e} (x: ref{e}/i32, y: ref{e}/i32) => y", "")]
    [InlineData("let g: (ref{p}/i32, ref{q}/i32) -> ref{p}/i32 = func [] {origin e} (x: ref{e}/i32, y: ref{e}/i32) => y", "UnprovenOriginRelation_Kd 2:106 y")]
    [InlineData("let g: {origin a} (ref{a}/i32, ref{a}/i32) -> Option<ref{a}/i32> = func [] {origin e} (x: ref{e}/i32, y: ref{e}/i32) => .None", "")]
    [InlineData("let g: {origin a} (Array<ref{a}/i32>, ref{a}/i32) -> Array<ref{a}/i32> = func [] {origin e} (x: Array<ref{e}/i32>, y: ref{e}/i32) => x@move", "")]
    [InlineData("let g: {origin a} (ref{a}/i32, ref{a}/i32, ref{a}/i32) -> ref{a}/i32 = func [] {origin e} (x: ref{e}/i32, y: ref{e}/i32, z) => if x@follow > 0 => y else => z", "")]
    [InlineData("let g: {origin a} (x: ref/i32, ref{a}/i32, ref{a}/i32) -> ref{a}/i32 = func [] {origin e} (x: ref{e}/i32, y: ref{e}/i32, z: ref/i32) => z", "")]
    [InlineData("let g: {origin a} (x: ref/i32, ref{a}/i32, ref{a}/i32) -> ref{a}/i32 = func [] {origin e} (x: ref{e}/i32, y: ref{e}/i32, z: ref/i32) => y", "UnprovenOriginRelation_Kd 2:141 y")]
    public void AnOriginOfTheHeaderHasWhatItsPlacesHave(string body, string records) => Assert.Equal(records, Records("func f(p: ref/i32, q: ref/i32)\n    " + body));

    // SPEC 10.5.1, 15.3.6: an argument without a Type of its own bounds the Origin that it shares with another input, as at a named function.
    [Theory]
    [InlineData("g: {origin a} (ref/Array<ref{a}/i32>, ref{a}/i32) -> ref{a}/i32", "g([p], q)")]
    [InlineData("g: {origin a} (ref{a}/i32, ref/Array<ref{a}/i32>) -> ref{a}/i32", "g(q, [p])")]
    [InlineData("g: (x: ref/i32, xs: ref/Array<ref{x}/i32>) -> ref{x}/i32", "g(q, [p, q])")]
    [InlineData("g: {origin a} (ref/Array<ref{a}/i32>, ref/Array<ref{a}/i32>) -> ref{a}/i32", "g([p], [q])")]
    public void AnArgumentThatWaitsBoundsTheSharedOrigin(string input, string call)
    {
        Assert.Equal(string.Empty, Records($"func f({input}, p: ref/i32, q: ref/i32) -> ref{{p and q}}/i32 => {call}"));
        Assert.NotEqual(string.Empty, Records($"func f({input}, p: ref/i32, q: ref/i32) -> ref{{q}}/i32 => {call}"));
    }

    private static string Records(string source) => string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + Main));
}
