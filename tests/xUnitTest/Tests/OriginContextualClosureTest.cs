// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 10.5, 15.6.4: a fixed expected call signature whose inputs are fresh per-call borrows types an anonymous function's
// omitted header; its inputs become the anonymous function's own inputs, and a result over them keeps the argument Loans.
public class OriginContextualClosureTest
{
    [Theory]
    [InlineData("Initializer", "let g: (ref/i32) -> ref/i32 = func (n) => n\nlet x: i32 = 5\nrequire g(x@ref) == 5 else => $abort(\"g\")")]
    [InlineData("WrittenHeader", "let g: (ref/i32) -> ref/i32 = func (n: ref/i32) -> ref/i32 => n\nlet x: i32 = 5\nrequire g(x@ref) == 5 else => $abort(\"g\")")]
    [InlineData("FreeResult", "let g: (ref/i32) -> i32 = func (n) => n@follow + 1\nlet x: i32 = 5\nrequire g(x@ref) == 6 else => $abort(\"g\")")]
    [InlineData("Exclusive", "let g: (uniq/i32) -> uniq/i32 = func (n) => n\nvar x: i32 = 5\nlet r = g(x@uniq)\nr@follow = 7\nrequire x == 7 else => $abort(\"g\")")]
    [InlineData("TwoInputs", "let g: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 = func (a, b) => a\nlet x: i32 = 5\nlet y: i32 = 6\nrequire g(x@ref, y@ref) == 5 else => $abort(\"g\")")]
    [InlineData("Assignment", "func inc(n: ref/i32) -> i32 => n@follow + 1\nvar g: (ref/i32) -> i32 = inc\ng = func (n) => n@follow + 2\nlet x: i32 = 5\nrequire g(x@ref) == 7 else => $abort(\"g\")")]
    [InlineData("Return", "func make() -> (ref/i32) -> i32\n    return func (n) => n@follow + 1\nlet g = make()\nlet x: i32 = 5\nrequire g(x@ref) == 6 else => $abort(\"g\")")]
    [InlineData("Payload", "let o: Option<(ref/i32) -> i32> = .Some(func (n) => n@follow + 1)\nlet x: i32 = 5\nmatch o\n    .Some(let g) => require g(x@ref) == 6 else => $abort(\"g\")\n    .None => $abort(\"none\")")]
    [InlineData("Arms", "let ready = true\nlet g: (ref/i32) -> i32 = if ready => func (n) => n@follow + 1 else => func (n) => n@follow\nlet x: i32 = 5\nrequire g(x@ref) == 6 else => $abort(\"g\")")]
    [InlineData("Parameter", "func call(action: (ref/i32) -> ref/i32, x: ref/i32) -> ref{x}/i32\n    return action(x)\nlet x: i32 = 5\nrequire call(func (n) => n, x@ref) == 5 else => $abort(\"g\")")]
    public void AnOriginBearingSignatureTypesTheHeader(string name, string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("OriginContextualClosure" + name, source, string.Empty);
    }

    [Theory]
    [InlineData("let g: (ref/i32) -> ref/i32 = func (n) => n\nvar x: i32 = 5\nlet r = g(x@ref)\nx = 6\nrequire r == 5 else => $abort(\"g\")")]
    [InlineData("let g: (uniq/i32) -> uniq/i32 = func (n) => n\nvar x: i32 = 5\nlet r = g(x@uniq)\nlet read = x\nr@follow = 7")]
    public void TheResultKeepsTheArgumentLoans(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Problems, x => x.Code.IsLoanConflict());
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("let g: (ref/i32) -> ref/i32 = func (n: ref/i64) => n")]
    [InlineData("let g: (ref/i32) -> ref/i32 = func (n) -> i32 => 1")]
    [InlineData("let g: (ref/i32) -> ref/i32 = func (n, m) => n")]
    public void AWrittenPartThatDiffersIsAMismatch(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(nameof(DiagnosticCode.TypeMismatch_Kd), error.Code);
    }

    // SPEC 7.7.1, 15.3.4: an Origin that a written input omits is the one that stands there in the expected signature, at each layer and slot, and new for each
    // call where no signature is expected. A signature that stands inside the header has its own (15.4.2).
    [Theory]
    [InlineData("layer-v", "func pick(p: ref/i32)\n    let same: (ref{p}/i32) -> ref{p}/i32 = func [] (x: ref/i32) -> ref{p}/i32 => x\n", "")]
    [InlineData("layer-i", "func pick(p: ref/i32)\n    let other = func [] (x: ref/i32) -> ref{p}/i32 => x\n", "UnprovenOriginRelation_Kd: let other = func [] (x: ref/i32) -> ref{p}/i32 => x")]
    [InlineData("nested-v", "func pick(p: ref/i32)\n    let same: (Option<ref{p}/i32>) -> Option<ref{p}/i32> = func [] (x: Option<ref/i32>) -> Option<ref{p}/i32> => x\n", "")]
    [InlineData("nested-i", "func pick(p: ref/i32)\n    let other = func [] (x: Option<ref/i32>) -> Option<ref{p}/i32> => x\n", "UnprovenOriginRelation_Kd: let other = func [] (x: Option<ref/i32>) -> Option<ref{p}/i32> => x")]
    [InlineData("one-of-two-v", "func pick(p: ref/i32)\n    let first: ((ref{p}/i32, ref/i32)) -> ref{p}/i32 = func [] (x: (ref/i32, ref/i32)) -> ref{p}/i32 => x.0\n", "")]
    [InlineData("one-of-two-i", "func pick(p: ref/i32)\n    let second: ((ref{p}/i32, ref/i32)) -> ref{p}/i32 = func [] (x: (ref/i32, ref/i32)) -> ref{p}/i32 => x.1\n", "UnprovenOriginRelation_Kd: let second: ((ref{p}/i32, ref/i32)) -> ref{p}/i32 = func [] (x: (ref/i32, ref/i32)) -> ref{p}/i32 => x.1")]
    [InlineData("one-typed-v", "func both(use: (Option<ref/i32>, Option<ref/i32>) -> ()) => use(.None, .None)\nfunc go() => both(func [] (a, b: Option<ref/i32>) => ())\n", "")]
    [InlineData("one-typed-i", "func both(use: (Option<ref/i32>, uniq/Array<Option<ref/i32>>) -> ()) => ()\nfunc go() => both(func [] (a, b: uniq/Array<Option<ref/i32>>) => b.append(a))\n", "UnprovenOriginRelation_Kd: func go() => both(func [] (a, b: uniq/Array<Option<ref/i32>>) => b.append(a))")]
    [InlineData("argument-v", "func each(p: ref/i32, f: (ref{p}/i32) -> Option<ref{p}/i32>) -> Option<ref{p}/i32> => f(p)\nfunc user(p: ref/i32) -> Option<ref{p}/i32> => each(p, func (x: ref/i32) => .Some(x))\n", "")]
    [InlineData("callable-v", OriginRedesignTest.TokenStruct + "func scan<F>(words: ref/Array<string>, on: F)\n    F is Callable<uniq, (Token{words}) -> ()>\n    var each = on@move\n    for word in words@follow => each@uniq(Token.init(word))\nfunc run(words: ref{origin w}/Array<string>)\n    var kept: Array<Token{w}> = []\n    scan(words, func [kept@uniq] (t: Token) => kept.append(t@move))\n", "")]
    [InlineData("no-signature-i", OriginRedesignTest.TokenStruct + "func scan<F>(words: ref/Array<string>, on: uniq/F)\n    F is Callable<uniq, (Token{words}) -> ()>\n    for word in words@follow => on(Token.init(word))\nfunc run(words: ref{origin w}/Array<string>)\n    var kept: Array<Token{w}> = []\n    var keep = func [kept@uniq] (t: Token) => kept.append(t@move)\n    scan(words, keep@uniq)\n", "UnprovenOriginRelation_Kd: var keep = func [kept@uniq] (t: Token) => kept.append(t@move)")]
    [InlineData("layer-over-it-i", "func k(a: ref/i32, w: ref/ref{origin b}/i32)\n    b outlives a\n    let f: (ref{w}/ref{b}/i32) -> i32 = func [] (p: ref/ref{a}/i32) -> i32 => p@follow@follow\n", "UnprovenOriginContract_Kd: let f: (ref{w}/ref{b}/i32) -> i32 = func [] (p: ref/ref{a}/i32) -> i32 => p@follow@follow")]
    [InlineData("caller-v", Prices + "func report(today: ref{origin a}/Prices, pick: (ref{a}/Prices) -> ref{a}/i32) => Console.writeLine(\"\\(pick(today)@follow)\")\nfunc go(today: ref/Prices) => report(today, func [] (p: ref/Prices) => p.milk@ref)\n", "")]
    [InlineData("caller-i", Prices + "func report(today: ref{origin a}/Prices, pick: (ref{a}/Prices) -> ref{static}/i32) => Console.writeLine(\"\\(pick(today)@follow)\")\nfunc go(today: ref/Prices) => report(today, func [] (p: ref/Prices) => p.milk@ref)\n", "UnprovenOriginRelation_Kd: func go(today: ref/Prices) => report(today, func [] (p: ref/Prices) => p.milk@ref)")]
    [InlineData("caller-callable-v", ReportCallable + "func go(today: ref/Prices) => report(today, func [] (p: ref/Prices) => p.milk@ref)\n", "")]
    [InlineData("caller-callable-i", ReportCallable + "func go(today: ref/Prices, other: ref/i32) => report(today, func [other] (p: ref/Prices) => other)\n", "UnprovenOriginRelation_Kd: func go(today: ref/Prices, other: ref/i32) => report(today, func [other] (p: ref/Prices) => other)")]
    [InlineData("signature-inside-v", OriginRedesignTest.TokenStruct + "func start(run: ((Token) -> ()) -> ()) => run(func [] (t) => ())\nfunc go() => start(func [] (on: (Token) -> ()) => ())\n", "")]
    [InlineData("signature-inside-i", OriginRedesignTest.TokenStruct + "func start(text: ref/string, run: ((Token{text}) -> ()) -> ()) => run(func [] (t) => ())\nfunc go(text: ref/string)\n    start(text, func [] (on) => ())\n    start(text, func [] (on: (Token) -> ()) => ())\n", "UnprovenOriginContract_Kd: start(text, func [] (on: (Token) -> ()) => ())")]
    public void AnOmittedOriginIsTheOneThatStandsThere(string name, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, program + "public func main() => ()\n", records);

    private const string Prices = "struct Prices\n    public let milk: i32\n    public init(milk: i32) => self.milk = milk\n";

    private const string ReportCallable = Prices + "func report<F>(today: ref{origin a}/Prices, pick: ref/F)\n    F is Callable<(ref{a}/Prices) -> ref{a}/i32>\n    Console.writeLine(\"\\(pick(today)@follow)\")\n";

    private const string ApplyOnce = "func apply<T, F>(x: T, f: F)\n    F is Callable<uniq, (T) -> ()>\n    var g = f@move\n    g@uniq(x@move)\n";

    private const string PickOne = "func pick<T, R, F>(x: T, f: F) -> R\n    F is Callable<ref, (T) -> R>\n    return f(x@move)\n";

    // SPEC 7.7.1, 10.8: the layers that a header writes over the place of an omitted Origin bound the call's own Origin there, as an argument's Type does, and a
    // result over the header's Origin is over that one: at T, at an Origin of the callee's, in a tuple, whichever argument comes first.
    [Theory]
    [InlineData("at-T-v", ApplyOnce + "func add(kept: uniq/Array<ref{origin c}/string>, row: ref/Array<ref{origin s}/string>)\n    s outlives c\n    apply(row[0]@ref, func [kept] (p: ref/ref{c}/string) => kept.append(p@follow))\n", "")]
    [InlineData("at-T-i", ApplyOnce + "func add(kept: uniq/Array<ref{origin c}/string>, row: ref/Array<ref{origin s}/string>)\n    apply(row[0]@ref, func [kept] (p: ref/ref{c}/string) => kept.append(p@follow))\n", "UnprovenConstraint_Kd: apply(row[0]@ref, func [kept] (p: ref/ref{c}/string) => kept.append(p@follow))")]
    [InlineData("slot-v", OriginRedesignTest.TokenStruct + ApplyOnce + "func add(kept: uniq/Array<ref{origin c}/string>, t: ref/Token{origin s})\n    s outlives c\n    apply(t, func [kept] (p: ref/Token{c}) => kept.append(p.word))\n", "")]
    [InlineData("slot-i", OriginRedesignTest.TokenStruct + ApplyOnce + "func add(kept: uniq/Array<ref{origin c}/string>, t: ref/Token{origin s}, z: ref/Token{origin r})\n    s outlives c\n    apply(z, func [kept] (p: ref/Token{c}) => kept.append(p.word))\n", "UnprovenConstraint_Kd: apply(z, func [kept] (p: ref/Token{c}) => kept.append(p.word))")]
    [InlineData("callee-origin-v", "func each<T, F>(items: ref{origin i}/Array<T>, f: F)\n    F is Callable<uniq, (ref{i}/T) -> ()>\n    var g = f@move\n    for x in items@follow => g@uniq(x)\nfunc add(kept: uniq/Array<ref{origin c}/string>, row: ref/Array<ref{origin s}/string>)\n    s outlives c\n    each(row, func [kept] (p: ref/ref{c}/string) => kept.append(p@follow))\n", "")]
    [InlineData("exclusive-i", ApplyOnce + "func add(kept: uniq/Array<ref{origin c}/string>, row: uniq/ref{origin s}/string)\n    s outlives c\n    apply(row@move, func [kept] (p: uniq/ref{c}/string) => kept.append(p@follow))\n", "UnprovenConstraint_Kd: apply(row@move, func [kept] (p: uniq/ref{c}/string) => kept.append(p@follow))")]
    [InlineData("tuple-v", ApplyOnce + "func add(kept: uniq/Array<ref{origin c}/string>, row: ref/Array<ref{origin s}/string>)\n    s outlives c\n    apply((row[0]@ref, 1), func [kept] (p: (ref/ref{c}/string, i32)) => kept.append(p.0@follow))\n", "")]
    [InlineData("header-first-v", "func apply<T, F>(f: F, x: T)\n    F is Callable<uniq, (T) -> ()>\n    var g = f@move\n    g@uniq(x@move)\nfunc add(kept: uniq/Array<ref{origin c}/string>, row: ref/Array<ref{origin s}/string>)\n    s outlives c\n    apply(func [kept] (p: ref/ref{c}/string) => kept.append(p@follow), row[0]@ref)\n", "")]
    [InlineData("result-v", PickOne + "func k(w: ref/ref{origin b}/string, at: ref{origin a}/string) -> ref{a}/string\n    b outlives a\n    return pick(w, func [] (p: ref/ref{a}/string) -> ref{a}/string => p@follow)\n", "")]
    [InlineData("result-place-v", PickOne + "func k(w: ref{origin o}/ref{origin b}/string, at: ref{origin a}/string) -> ref{o and a}/ref{a}/string\n    b outlives a\n    return pick(w, func [] (p: ref/ref{a}/string) => p)\n", "")]
    [InlineData("result-place-i", PickOne + "struct Row {origin i}\n    public let word: ref{i}/string\n    public let n: i32\n    public init(word: ref{i}/string, n: i32)\n        self.word = word\n        self.n = n\nfunc k(t: ref{origin o}/Row{origin b}, at: ref{origin a}/string) -> ref{o}/i32\n    b outlives a\n    return pick(t, func [] (p: ref/Row{a}) -> ref{p}/i32 => p.n@ref)\n", "UnprovenConstraint_Kd: return pick(t, func [] (p: ref/Row{a}) -> ref{p}/i32 => p.n@ref)")]
    [InlineData("later-argument-v", "func s<F, R>(f: F, g: (ref{origin x}/i32) -> R, r: uniq/Option<R>, p: ref{x}/i32, n: Option<ref{x}/F> = .None) => ()\nfunc k(p: ref{origin e}/i32, o: ref{origin b}/i32, r: uniq/Option<ref{e and b}/i32>) => s(func [o] (v: i32) => v + o@follow, func (w: ref/i32) -> ref/i32 => w, p: p, r: r)\n", "")]
    [InlineData("later-argument-i", "func s<F, R>(f: F, g: (ref{origin x}/i32) -> R, r: uniq/Option<R>, p: ref{x}/i32, n: Option<ref{x}/F> = .None) => ()\nfunc k(p: ref{origin e}/i32, o: ref{origin b}/i32, r: uniq/Option<ref{e}/i32>) => s(func [o] (v: i32) => v + o@follow, func (w: ref/i32) -> ref/i32 => w, p: p, r: r)\n", "UnprovenOriginRelation_Kd: func k(p: ref{origin e}/i32, o: ref{origin b}/i32, r: uniq/Option<ref{e}/i32>) => s(func [o] (v: i32) => v + o@follow, func (w: ref/i32) -> ref/i32 => w, p: p, r: r)")]
    [InlineData("two-headers-i", "func two<T, R>(f: (T) -> (), g: (T) -> R, a: T, b: T) -> R\n    f(a@move)\n    return g(b@move)\nfunc k(at: ref{origin c}/string, row: ref{origin r}/ref{origin s}/string) -> ref{r}/ref{s}/string\n    s outlives c\n    return two(func [] (p: ref/ref{c}/string) => (), func [] (p: ref/ref{s}/string) -> ref{p}/ref{s}/string => p, row, row)\n", "UnprovenOriginRelation_Kd: return two(func [] (p: ref/ref{c}/string) => (), func [] (p: ref/ref{s}/string) -> ref{p}/ref{s}/string => p, row, row)")]
    public void AHeadersLayersBoundTheCallsOrigin(string name, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, program + "public func main() => ()\n", records);

    [Fact]
    public void WhatAHeaderKeepsAtTheCallsOriginLives()
    {
        const string Source = OriginRedesignTest.TokenStruct + ApplyOnce + PickOne + """
            func each<T, F>(items: ref{origin i}/Array<T>, f: F)
                F is Callable<uniq, (ref{i}/T) -> ()>
                var g = f@move
                for x in items@follow => g@uniq(x)
            func word(kept: uniq/Array<ref{origin c}/string>, t: ref/Token{origin s})
                s outlives c
                apply(t, func [kept] (p: ref/Token{c}) => kept.append(p.word))
            func first(kept: uniq/Array<ref{origin c}/string>, row: ref/Array<ref{origin s}/string>)
                s outlives c
                apply(row[0]@ref, func [kept] (p: ref/ref{c}/string) => kept.append(p@follow))
            func every(kept: uniq/Array<ref{origin c}/string>, row: ref/Array<ref{origin s}/string>)
                s outlives c
                each(row, func [kept] (p: ref/ref{c}/string) => kept.append(p@follow))
            func inner(w: ref/ref{origin b}/string, at: ref{origin a}/string) -> ref{a}/string
                b outlives a
                return pick(w, func [] (p: ref/ref{a}/string) -> ref{a}/string => p@follow)
            func scan<F>(words: ref/Array<string>, on: F)
                F is Callable<uniq, (Token{words}) -> ()>
                var g = on@move
                for word in words@follow => g@uniq(Token.init(word))
            func tokens(words: ref{origin w}/Array<string>)
                var kept: Array<Token{w}> = []
                scan(words, func [kept@uniq] (t: Token) => kept.append(t@move))
                Console.writeLine("\(kept[0].word@follow) \(kept[1].word@follow)")
            public func main()
                let a = "a \(1)"
                let b = "b \(2)"
                var kept: Array<ref/string> = []
                do
                    let t = Token.init(a@ref)
                    word(kept@uniq, t@ref)
                    let row: Array<ref/string> = [b@ref, a@ref]
                    first(kept@uniq, row@ref)
                    every(kept@uniq, row@ref)
                for k in kept@ref => Console.writeLine(k@follow)
                let r = a@ref
                Console.writeLine(inner(r@ref, b@ref))
                let words: Array<string> = ["x \(1)", "y \(2)"]
                tokens(words@ref)
            """;
        ScalarEmissionTest.EmitFixture("OriginContextualClosureBounds", Source, "a 1\nb 2\nb 2\na 1\na 1\nx 1 y 2\n");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmOriginContextualClosuresAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("let g: (ref/i32) -> ref/i32 = func (n) => n\nlet h: (uniq/i32) -> uniq/i32 = func (n) => n\nvar x: i32 = 5\nlet r = h(x@uniq)\nr@follow = g(r)@follow + 1");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }
}
