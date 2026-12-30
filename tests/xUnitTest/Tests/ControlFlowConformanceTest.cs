// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

/// <summary>Checks front-end control-flow behavior against the SPEC 2.1 and 14 examples and boundaries.</summary>
public class ControlFlowConformanceTest
{
    [Theory]
    [InlineData("func f() -> i32 => compute()\n    .max()")]
    [InlineData("let v = run(func (i: i32) => i)\n    .count()")]
    [InlineData("let v = if a => b else => c\n    .d()")]
    [InlineData("let v = items.map(func (i: i32) => i)\n    .count()")]
    [InlineData("func f() => items\n    .map(func (i: i32) => i)\n    .sum()")]
    [InlineData("for (k, v) in dict => use(k)\nlet y = 1")]
    [InlineData("consume(\n    match mode\n        .Fast => 1\n        _\n            prepare()\n            yield 2\n)")]
    [InlineData("for item in filtered(\n    source,\n    predicate\n) => process(item)")]
    [InlineData("print(if ready => 1\n    else => 2)")]
    [InlineData("if a => b()\n\nelse => c()")]
    [InlineData("if a\n    b()\n// comment\nelse\n    c()")]
    [InlineData("require ready\nelse => return")]
    [InlineData("func f(a: bool) -> i32 => match a\n    true => 1\n    false => 2")]
    [InlineData("for x in xs => if a => b()")]
    [InlineData("require a else => if b => return")]
    [InlineData("match x\n    .A => if b => 1 else => 2\n    _ => ()")]
    [InlineData("let open = 1\nlet y = open + 1")]
    [InlineData("func open() => ()\nopen()")]
    [InlineData("let open = [1]\nopen[0] = 2")]
    [InlineData("func f()\n    unsafe\n        work()\n    defer\n        work()")]
    [InlineData("let v = x.block")]
    [InlineData("consume(value: label lbl: do => 1)")]
    [InlineData("let v = [1, label lbl: do => 2]")]
    [InlineData("let v = [k: label lbl: do => 1]")]
    [InlineData("exit to outer 1")]
    [InlineData("return label lbl: do => 1")]
    [InlineData("consume(lbl: do => 1)")]
    [InlineData("let v = if a => (if b => 1 else => 2) else => 3")]
    [InlineData("if (if a => b else => c) => work()")]
    [InlineData("if (unsafe => *p) => work()")]
    [InlineData("let v = if a => unsafe => b else => c")]
    [InlineData("func run() => if ready => work()")]
    [InlineData("label outer: for row in rows\n    for cell in row\n        if skipRow(cell) => continue to outer\n        if done(cell) => exit to outer")]
    [InlineData("let r = label choice: if enabled\n    for item in items[..]\n        if accepts(item) => yield to choice score(item)\n    yield -1\nelse => 0")]
    [InlineData("let x = compute()\n    .next()")]
    public void AcceptsSpecifiedLayout(string source)
    {
        var c = Compilation.CreateForTest();
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, source);
        Assert.True(TestDiagnostics.Of(c).Length == 0, source + "\n" + string.Join("\n", TestDiagnostics.Of(c).Select(x => x.Message)));
    }

    [Theory]
    [InlineData("if label lbl: do => true => ()")]
    [InlineData("if label x: if a => b else => c => ()")]
    [InlineData("while label lbl: do => true => ()")]
    [InlineData("while unsafe => *p => ()")]
    [InlineData("for x in unsafe => xs => ()")]
    [InlineData("for x in label lbl: do => xs => ()")]
    [InlineData("require label lbl: do => true else => return")]
    [InlineData("match label lbl: do => 1\n    _ => ()")]
    [InlineData("match v\n    .A if label lbl: do => true => ()\n    _ => ()")]
    [InlineData("let v = consume(do\n    1)")]
    [InlineData("let v = [do\n    1]")]
    [InlineData("if a => loop\n    work()")]
    [InlineData("match x\n    #if true\n        _ => ()")]
    [InlineData("let v = x.do")]
    [InlineData("func do() => ()")]
    [InlineData("require ready\n    else => return")]
    [InlineData("if a => for x in xs => if b => c()")]
    [InlineData("yield to lbl:\n    1")]
    [InlineData("exit to\n    outer")]
    [InlineData("defer\n    // comment\nwork()")]
    [InlineData("unsafe\n    // comment\nwork()")]
    public void RejectsInvalidLayout(string source)
    {
        var c = Compilation.CreateForTest();
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, source);
        Assert.NotEmpty(TestDiagnostics.Of(c));
    }

    [Theory]
    [InlineData("let value: i32 = if true\n    #switch\n        #case false\n            yield 1\n        #case _\n            yield 2\nelse => 0")]
    [InlineData("func f() -> i32\n    loop\n        if true => return 1")]
    [InlineData("func a() -> bool => true\nif true => a() else => ()")]
    [InlineData("let unit: () = if true => ()")]
    [InlineData("func f()\n    defer\n        exit ()")]
    [InlineData("let r = if true\n    require true else => yield 0\n    yield 1\nelse => 0")]
    [InlineData("func f()\n    defer\n        require true else => exit\n        ()")]
    [InlineData("let v = label choice: if true => yield to choice 1 else => 2")]
    [InlineData("func big() -> i64 => 1\nlet v = if true => 1 else => big()")]
    [InlineData("func big() -> i64 => 1\nlet v = if true => big() else => 1")]
    [InlineData("let v = if true\n    loop => yield 1\nelse => 2")]
    [InlineData("func f()\n    label lbl: match true\n        true\n            yield to lbl\n        false => ()")]
    [InlineData("func f()\n    label walk: loop\n        do\n            exit to walk\n        ()")]
    [InlineData("func f()\n    require true else => loop => ()")]
    [InlineData("func f()\n    while true => exit ()")]
    [InlineData("func f(left: i32, right: i32)\n    left == right")]
    [InlineData("func f(flag: bool) -> i32 => match flag\n    true => 1\n    false => 2")]
    [InlineData("func f() -> i32\n    return if true\n        yield 1\n    else => 2")]
    public void AcceptsSpecifiedResults(string source)
    {
        var c = Parse(source);
        Assert.True(c.Bind().IsComplete, source + "\n" + string.Join("\n", c.Binding.Issues.Select(x => x.Code + ": " + x.Node)));
        Assert.True(c.Analyze().IsVerified, source + "\n" + MinimalEmissionTest.Describe(c));
        Assert.Empty(CompilationTestHelper.BindingErrors(c));
    }

    [Theory]
    [InlineData("let v = if true\n    if true => yield 1\n    yield 2\nelse => 3")]
    [InlineData("func f()\n    if true\n        yield")]
    [InlineData("func f()\n    match true\n        true\n            yield\n        false => ()")]
    [InlineData("func f()\n    label lbl: match true\n        true => yield to lbl 1\n        false => ()")]
    [InlineData("func f()\n    exit to nowhere")]
    [InlineData("func f()\n    label lbl: if true => exit to lbl")]
    [InlineData("func f()\n    label outer: loop\n        defer => exit to outer")]
    [InlineData("func f()\n    defer => continue")]
    [InlineData("func f() -> i32\n    return 1\n    return \"x\"")]
    [InlineData("let v = if true => 1 else => \"x\"")]
    [InlineData("func f(flag: bool) -> i32\n    flag and (return 1)")]
    [InlineData("func f()\n    require true else => ()")]
    [InlineData("func f()\n    require true else\n        loop => exit")]
    [InlineData("func f()\n    require true else => while true => ()")]
    [InlineData("func f()\n    loop => exit 1")]
    [InlineData("func f()\n    label choice: if true\n        yield to choice 1\n    else => ()")]
    [InlineData("func f()\n    label a: loop\n        label a: loop => exit to a")]
    [InlineData("func f()\n    label a: loop => exit\n    exit to a")]
    [InlineData("func f()\n    label a: while (do\n        exit to a\n    ) => ()")]
    [InlineData("func f() -> i32 => if true => 1")]
    [InlineData("func f()\n    while true => exit 1")]
    [InlineData("func f()\n    defer => exit 1")]
    [InlineData("func f()\n    do => exit")]
    [InlineData("func f()\n    loop\n        do\n            exit\n        ()")]
    [InlineData("func f() => return 1")]
    [InlineData("func f()\n    label lbl: do => exit to lbl 1")]
    [InlineData("func f()\n    label lbl: loop\n        exit to lbl 1")]
    [InlineData("let v = label lbl: loop\n    exit to lbl 1\n    exit to lbl \"x\"")]
    [InlineData("let x = if true => 1")]
    [InlineData("let x: i32 = if true => ()")]
    [InlineData("let x: i32 = if true\n    1")]
    [InlineData("let x = if true\n    1\nelse => 2")]
    [InlineData("let x = if true\n    1\nelse\n    yield 2")]
    [InlineData("func f() -> i32\n    if false\n        return \"text\"\n    return 1")]
    [InlineData("func f()\n    if false\n        return \"text\"\n    return 1")]
    [InlineData("loop\n    if false\n        exit\n    exit 1")]
    [InlineData("let x: i32 = loop\n    if false\n        exit \"text\"")]
    [InlineData("let x = if false => \"text\"\nelse => 1")]
    [InlineData("for x in [1, 2]\n    if false\n        exit 1")]
    [InlineData("let x = match true\n    true => 1")]
    [InlineData("func f() -> i32\n    return loop\n        if false\n            exit \"text\"")]
    [InlineData("func f() -> i32\n    return 1\n    1 + \"text\"")]
    [InlineData("let x: Never = loop\n    if false\n        exit 1")]
    [InlineData("func f() -> i8\n    if false\n        return 128\n    return 1")]
    [InlineData("loop\n    if false\n        exit loop\n            exit \"text\"\n    exit 1")]
    public void RejectsInvalidResultsAndTargets(string source)
    {
        var c = Parse(source);
        c.Bind();
        c.Analyze();
        Assert.NotEmpty(CompilationTestHelper.PublishedErrors(c));
    }

    // SPEC 14.3, 14.5.2: an unlabeled exit ends the do around it where the result of that do is used, at each value position, in both
    // Body forms, labeled or not. Fail-before: InvalidJumpTarget_Kd at the exit, or the loop around the do took it.
    [Theory]
    [InlineData("func f(value: i32) -> i32\n    let size = do\n        if value > 100 => exit 100\n        exit value\n    return size")]
    [InlineData("func f()\n    let unit: () = label a: do => exit\n    _ = unit")]
    [InlineData("func f(ready: bool) -> i32\n    return label a: do\n        if ready => exit 42\n        exit 0")]
    [InlineData("func take(x: i32) => ()\nfunc f() => take(do => exit 3)")]
    [InlineData("func f() -> i32 => do => exit 1")]
    [InlineData("func f(c: bool) -> i32\n    let v = if c => do => exit 1 else => 2\n    return v")]
    [InlineData("func f(n: i32) -> i32 => match n\n    0 => do => exit 1\n    _ => 2")]
    [InlineData("func f(x: i32 = do => exit 3) -> i32 => x")]
    [InlineData("func f(c: bool)\n    _ = do\n        if c => exit 1\n        exit 2")]
    [InlineData("func f()\n    let g = func () => do => exit\n    g()")]
    [InlineData("func f(c: bool)\n    while (do => exit c)\n        exit")]
    [InlineData("func f(c: bool, n: i32) -> i32 => match n\n    0 if (do => exit c) => 1\n    _ => 2")]
    [InlineData("func findPositive(values: ref/Array<i32>) -> i32\n    return label search: do\n        for value in values\n            if value > 0 => exit to search value\n        exit 0")]
    public void AnUnlabeledExitEndsAUsedDo(string source)
        => CompilationTestHelper.AssertRecordsAtLines(source, source + "\npublic func main() => ()\n", string.Empty);

    // SPEC 14.5.2: the innermost iteration or do takes an unlabeled exit, with its path and its result source, and the search never goes on.
    // A discarded do refuses it, a do whose result is used ends there, and the code after both and the loop around are judged with the new
    // target; the last program was accepted before too, where its loop ended. A continue passes every do.
    [Theory]
    [InlineData("func f()\n    loop\n        do\n            if stop() => exit\n            work()", "DiscardedTransferTarget_Kd: if stop() => exit")]
    [InlineData("func f()\n    loop\n        let p: i32\n        let s: () = do\n            if stop() => exit\n            p = 1\n        use(p)", "UninitializedPlace_Kd: use(p)")]
    [InlineData("func f() -> i32\n    let x: i32 = loop\n        let s: i32 = do\n            if stop() => exit 1\n            exit 2\n    return x", "UninitializedPlace_Kd: return x")]
    [InlineData("func f(items: ref/Array<i32>)\n    for item in items\n        let k = if item > 3 => 1 else => do => exit\n        use(k)", "TypeMismatch_Kd: let k = if item > 3 => 1 else => do => exit | NoApplicableOverload_Kd: use(k)")]
    [InlineData("func f()\n    var n = 1\n    var m = 2\n    let w = loop\n        let v = label b: do\n            if stop() => exit n@ref\n            exit to b m@ref\n        n = 3\n        read(v)\n    read(w)", "ComparisonLoanConflict_Kd: n = 3 | UninitializedPlace_Kd: read(w)")]
    [InlineData("func f()\n    let y = loop\n        _ = do\n            if stop() => exit some()\n            return\n        exit .None\n    _ = y", "UnresolvedBinding_Kd: exit .None")]
    [InlineData("func f(ready: bool) -> i32\n    return do\n        if ready => exit 42\n        ()", "TypeMismatch_Kd: return do")]
    [InlineData("func f(values: ref/Array<i32>) -> i32\n    return do\n        for value in values\n            if value > 0 => exit value\n        exit 0", "TypeMismatch_Kd: for value in values | TypeMismatch_Kd: if value > 0 => exit value")]
    [InlineData("func f() -> i32\n    let x: i32 = loop\n        do\n            if stop() => exit 1\n            work()\n    return x", "DiscardedTransferTarget_Kd: if stop() => exit 1 | UninitializedPlace_Kd: return x")]
    [InlineData("func f()\n    _ = do\n        let g = func () => exit\n        g()\n        exit", "InvalidJumpTarget_Kd: let g = func () => exit")]
    [InlineData("func f() -> i32\n    let v = do => exit 42\n    return v", "")]
    [InlineData("func f(items: ref/Array<i32>)\n    for item in items\n        let v: i32 = do\n            if item < 0 => exit 0\n            exit item\n        use(v)", "")]
    [InlineData("func show(x: i32) -> i32 => 1\nfunc show(x: i64) -> string => \"wide\"\nfunc f() -> string\n    return loop\n        let v = label b: do\n            if stop() => exit big()\n            exit to b 1\n        exit show(v)", "")]
    [InlineData("func f(items: ref/Array<i32>)\n    for item in items\n        let v: i32 = do\n            if item < 0 => continue\n            exit item\n        use(v)", "")]
    [InlineData("func f(items: ref/Array<i32>)\n    for item in items\n        do\n            if item < 0 => continue\n            use(item)", "")]
    [InlineData("func f()\n    loop\n        _ = do\n            if stop() => exit\n            work()", "")]
    public void AnUnlabeledExitGoesToTheInnermostIterationOrDo(string source, string records)
    {
        const string Declarations = "func stop() -> bool => true\nfunc work() => ()\nfunc use(x: i32) => ()\nfunc read(x: ref/i32) => ()\nfunc big() -> i64 => 1\nfunc some() -> i32? => .Some(1)\n";
        CompilationTestHelper.AssertRecordsAtLines(source, Declarations + source + "\npublic func main() => ()\n", records);
    }

    [Theory]
    [InlineData("func f(a: i32)\n    (a, 1)", true)]
    [InlineData("func g() -> i32 => 1\nfunc f(a: i32)\n    (a, g())", false)]
    [InlineData("enum Direction\n    Self is Copy\n    North\n    South\nfunc f()\n    Direction.North", true)]
    [InlineData("enum Kind\n    North\nfunc f()\n    Kind.North", false)]
    public void EffectFreeDiscardCoversTuplesAndCopyCases(string source, bool warns)
    {
        var c = Parse(source);
        Assert.True(c.Bind().IsComplete, source + "\n" + string.Join("\n", c.Binding.Issues.Select(x => x.Code + ": " + x.Node)));
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Equal(warns, CompilationTestHelper.BindingWarnings(c).Any(warning => warning.Message.Contains("effect-free")));
    }

    private static Compilation Parse(string source)
    {
        var c = Compilation.CreateForTest();
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, source);
        Assert.True(TestDiagnostics.Of(c).Length == 0, source + "\n" + string.Join("\n", TestDiagnostics.Of(c).Select(x => x.Message)));
        return c;
    }
}
