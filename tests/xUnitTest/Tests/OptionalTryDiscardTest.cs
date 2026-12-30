// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Tinyhand;
using Xunit;

namespace XunitTest;

public partial class OptionalTryDiscardTest
{
    [Theory]
    [InlineData("let value: i32? = .None")]
    [InlineData("let value: i32?? = .Some(.None)")]
    [InlineData("let value: ((i32) -> i32)? = .None")]
    [InlineData("_ = 3")]
    [InlineData("_ = if true => 1 else => 2")]
    [InlineData("let items: [2 of i32] = [1, 2]\nfor _ in items => ()")]
    public void AcceptsNewForms(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        Assert.True(c.Analysis.IsVerified, Describe(c));
    }

    [Theory]
    [InlineData("let _: i32 = 1")]
    [InlineData("func f(_: i32) => ()")]
    [InlineData("let f = func (_: i32) => ()")]
    [InlineData("let x = (_ = 1)")]
    [InlineData("_ += 1")]
    [InlineData("let x = 1@ref?")]
    [InlineData("let x: (i32)? -> i32")]
    public void RejectsSyntaxOutsideDedicatedPositions(string source)
    {
        var parsed = ParseTestHelper.Parse(source);
        Assert.NotEmpty(TestDiagnostics.Of(parsed));
    }

    [Theory]
    [InlineData("Option", "func source() -> i32? => .Some(7)\nfunc run() -> i32? => .Some((try source()) + 1)\nmatch run()\n    .Some(let n) => require n == 8 else => $abort(\"value\")\n    .None => $abort(\"none\")")]
    [InlineData("None", "func source() -> i32? => .None\nfunc run() -> bool?\n    let n = try source()\n    $abort(\"continued\")\nmatch run()\n    .Some(_) => $abort(\"some\")\n    .None => ()")]
    [InlineData("Result", "func source() -> Result<i32, i32> => .Err(9)\nfunc run() -> Result<bool, i32>\n    let n = try source()\n    return .Ok(n == 1)\nmatch run()\n    .Ok(_) => $abort(\"ok\")\n    .Err(let n) => require n == 9 else => $abort(\"error\")")]
    [InlineData("Read", "func source(n: ref/i32) -> Result<i32, ref{n}/i32> => if n@follow > 5 => .Err(n) else => .Ok(1)\nfunc run(n: ref/i32) -> Result<bool, i32> => .Ok((try source(n)) == 1)\nlet few = 3\nlet many = 9\nmatch run(few@ref)\n    .Ok(let b) => require b else => $abort(\"value\")\n    .Err(_) => $abort(\"few\")\nmatch run(many@ref)\n    .Ok(_) => $abort(\"many\")\n    .Err(let n) => require n == 9 else => $abort(\"error\")")]
    [InlineData("Discard", "func source() -> Result<i32, i32> => .Ok(1)\nfunc run() -> Result<(), i32>\n    _ = try source()\n    return .Ok(())\n_ = run()\n_ = \"destroy\"")]
    public void ExecutesBothPaths(string name, string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, Describe(c));
        ScalarEmissionTest.EmitFixture("OptionalTry" + name, source + "\nConsole.writeLine(\"ok\")", "ok\n");
    }

    // SPEC 3.6, 17.3, 16.2.1 (PLAN G3608): a try opens no scope of temporaries: its operand's live to the end of the outermost expression
    // around it, on both paths, so what the payload lends lives as long; the Subject keeps none of them.
    [Theory]
    [InlineData("Argument", "func run() -> Result<i32, string> => .Ok(two(try Mark.init(\"op\").ok(), say(\"say\")))\n", "say\nend op\nok 2\n")]
    [InlineData("Payload", "func run() -> Result<i32, string> => .Ok(two(take(try Mark.init(\"op\").make(\"payload\"), 1), say(\"say\")))\n", "in take\nend payload\nsay\nend op\nok 2\n")]
    [InlineData("Failure", "func run() -> Result<i32, string>\n    defer => Console.writeLine(\"deferred\")\n    return .Ok(take(Mark.init(\"1\"), try Mark.init(\"2\").bad()))\n", "end 2\nend 1\ndeferred\nerr bad\n")]
    [InlineData("Two", "func run() -> Result<i32, string> => .Ok(two(try Mark.init(\"a\").ok(), try Mark.init(\"b\").ok()))\n", "end b\nend a\nok 2\n")]
    [InlineData("And", "func both(first: bool) -> Result<bool, string>\n    let k = first and (try Mark.init(\"op\").yes()) and so(\"say\")\n    return .Ok(k)\nfunc run() -> Result<i32, string>\n    Console.writeLine(if try both(true) => \"1\" else => \"0\")\n    Console.writeLine(if try both(false) => \"1\" else => \"0\")\n    return .Ok(1)\n", "say\nend op\n1\n0\nok 1\n")]
    [InlineData("Overwrite", "func run() -> Result<i32, string>\n    var mark = Mark.init(\"old\")\n    mark = try Mark.init(\"op\").make(\"payload\")\n    Console.writeLine(\"next\")\n    return .Ok(1)\n", "end old\nend op\nnext\nend payload\nok 1\n")]
    [InlineData("Match", "func run() -> Result<i32, string>\n    match try Mark.init(\"op\").text()\n        \"op\" => Console.writeLine(\"word\")\n        _ => Console.writeLine(\"other\")\n    Console.writeLine(\"next\")\n    return .Ok(1)\n", "word\nend op\nnext\nok 1\n")]
    [InlineData("For", "func run() -> Result<i32, string>\n    for n in try Bag.init().list() => Console.writeLine(\"\\(n)\")\n    Console.writeLine(\"next\")\n    return .Ok(1)\n", "1\n2\nend bag\nnext\nok 1\n")]
    [InlineData("Lent", "func run() -> Result<i32, string>\n    show(try Mark.init(\"a page of text\").text())\n    return .Ok(1)\n", "a page of text\nend a page of text\nok 1\n")]
    public void OperandsTemporariesEndWithTheOutermostExpression(string name, string run, string expected)
    {
        const string Marks =
            "struct Mark\n    let name: string\n    public init(name: string) => self.name = name@move\n" +
            "    drop => Console.writeLine(\"end \\(self.name)\")\n    public func ok(self: ref/Self) -> Result<i32, string> => .Ok(1)\n" +
            "    public func bad(self: ref/Self) -> Result<i32, string> => .Err(\"bad\")\n" +
            "    public func yes(self: ref/Self) -> Result<bool, string> => .Ok(true)\n" +
            "    public func make(self: ref/Self, name: string) -> Result<Mark, string> => .Ok(Mark.init(name@move))\n" +
            "    public func text(self: ref/Self) -> Result<ref{self}/string, string> => .Ok(self.name@ref)\nstruct Bag\n" +
            "    let items: Array<i32>\n    public init() => self.items = [1, 2]\n    drop => Console.writeLine(\"end bag\")\n" +
            "    public func list(self: ref/Self) -> Result<ref{self}/Array<i32>, string> => .Ok(self.items@ref)\n" +
            "func say(text: string) -> i32\n    Console.writeLine(text)\n    return 1\n" +
            "func so(text: string) -> bool => say(text@move) == 1\nfunc show(text: ref/string) => Console.writeLine(text)\n" +
            "func two(a: i32, b: i32) -> i32 => a + b\nfunc take(mark: Mark, n: i32) -> i32\n    Console.writeLine(\"in take\")\n" +
            "    return n\n";
        const string Main = "public func main()\n    match run()\n        .Ok(let n) => Console.writeLine(\"ok \\(n)\")\n        .Err(let e) => Console.writeLine(\"err \\(e)\")\n";
        EmitChecked("OptionalTryOperand" + name, Marks + run + Main, expected);
    }

    // SPEC 3.6, 15.6.6: the operand's temporary, whose drop reads the borrow it holds, is alive where the same expression borrows anew.
    [Theory]
    [InlineData("    return .Ok(two(try Hold.init(list@ref).first(), grow(list@uniq)))", "CallActivationConflict_Kd@10:53")]
    [InlineData("    let k = try Hold.init(list@ref).first()\n    return .Ok(two(k, grow(list@uniq)))", "")]
    public void OperandsTemporaryHoldsItsLoanToTheEndOfTheExpression(string statement, string records)
    {
        const string Hold =
            "struct Hold {origin o}\n    let list: ref{o}/Array<i32>\n    public init(list: ref{o}/Array<i32>) => self.list = list\n" +
            "    drop => Console.writeLine(\"end\")\n    public func first(self: ref/Self) -> Result<i32, string> => .Ok(self.list[0])\n" +
            "func grow(list: uniq/Array<i32>) -> i32 => 7\nfunc two(a: i32, b: i32) -> i32 => a + b\nfunc run() -> Result<i32, string>\n" +
            "    var list: Array<i32> = [1, 2]\n";
        Assert.Equal(records, LocalOriginClauseTest.Records(Hold + statement, "Library"));
    }

    [Theory]
    [InlineData("func run() -> i32? => .Some(try 1)")]
    [InlineData("func run() -> i32? => .Some(try .None)")]
    [InlineData("func source() -> Result<(), i32> => .Ok(())\nfunc run() -> Result<(), i32> => try source()")]
    public void RejectsInvalidPropagation(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified);
    }

    // SPEC 17.3, 23.1.2 (DECISIONS R7-M227; R7-P11e's twins, artifacts/units/r7p11/p11e-twins*): one record per failed check of the
    // try plan, at the try's span: the target's Type (InvalidTryReturn_Kd), the error's fit (TypeMismatch_Kd), the payload's use
    // (TryPayloadMismatch_Kd), a missing target the lint walk's InvalidJumpTarget_Kd as for a written `return` there, an erasure of the
    // error its own record, where the error and the value are one Type too; a check reading a failed input of the same try records
    // nothing (rule W). A valid form has none.
    [Theory]
    [InlineData("ret-i", "Library", "func source() -> i32? => .None\nfunc run() -> i32 => try source()", "InvalidTryReturn_Kd@2:22")]
    [InlineData("oper-i", "Library", "func count() -> i32 => 1\nfunc run() -> Result<(), string>\n    let n = try count()\n    return .Ok(())", "InvalidTry_Kd@3:13")]
    [InlineData("rangepos-i", "Library", "func b() -> Option<bool> => .Some(true)\nfunc run() -> Option<i32>\n    let r = 0..try b()\n    return .None", "TryPayloadMismatch_Kd@3:16")] // A range boundary's Type satisfies Position (SPEC 4.6.2).
    [InlineData("prem-opt", "Library", "func f<T>(x: Option<T>) -> i32\n    T is Option<i32>\n    T is Option<string>\n    let g = func [x@move] () -> Option<string> => try x@move\n    return 0", "InvalidConstraint_Kd@3:5")] // The premises make i32 and string one Type: one error, never again at a use (SPEC 8.2.3).
    [InlineData("tg-bool", "Library", "func f<T>(x: Option<T>) -> i32\n    T is Option<i32>\n    T is Option<string>\n    let g = func [x@move] () -> bool => try x@move\n    return 0", "InvalidConstraint_Kd@3:5|InvalidTryReturn_Kd@4:41")] // The return target is refused whatever T is, so it does not rest on the premises (SPEC 23.1.2).
    [InlineData("rq-if", "Library", "contract ZC\n    associate X\nstruct ZBad\n    Self is ZC\n    associate ZC.X is ZNope\n    public init() => ()\nstruct S<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc f(x: Option<S<ZBad.(ZC).X>>) -> Option<i32>\n    if try x@move => ()\n    return .None", "UnresolvedBinding_Kd@5:23|TryPayloadMismatch_Kd@11:8")] // S<X> is no bool whatever the failed X is (SPEC 23.1.2).
    [InlineData("rh-Sexp", "Library", "contract ZC\n    associate X\nstruct ZBad\n    Self is ZC\n    associate ZC.X is ZNope\n    public init() => ()\nstruct S<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc f(x: Option<string>) -> S<ZBad.(ZC).X> => try x@move", "UnresolvedBinding_Kd@5:23|InvalidTryReturn_Kd@10:48|TryPayloadMismatch_Kd@10:48")] // Nor is a string an S<X>.
    [InlineData("both-i", "Library", "func source() -> i32? => .Some(1)\nfunc run() -> bool => try source()", "InvalidTryReturn_Kd@2:23|TryPayloadMismatch_Kd@2:23")]
    [InlineData("optres-i", "Library", "func source() -> i32? => .Some(1)\nfunc run() -> Result<i32, i32> => .Ok(try source())", "InvalidTryReturn_Kd@2:39")]
    [InlineData("lambda-i", "Library", "func getOpt() -> Option<i32> => .Some(1)\nfunc run()\n    let f = func () => try getOpt()", "InvalidTryReturn_Kd@3:24")]
    [InlineData("t7-i", "Library", "func mo() -> Option<i64> => .None\nfunc run(x: i64)\n    let g = func (q: bool)\n        let v = try mo()\n        if q => return x\n        return \"s\"", "TypeMismatch_Kd@3:13")]
    [InlineData("t8-i", "Library", "func mo() -> Option<i64> => .None\nfunc run()\n    let g = func ()\n        let v = try mo()\n        return zz", "UnresolvedBinding_Kd@5:16")]
    [InlineData("t9-i", "Library", "func mo() -> Option<i64> => .None\nfunc pk(v: i64) => ()\nfunc pk(v: bool) => ()\nfunc run()\n    pk(func (q: bool) => try mo())", "NoApplicableOverload_Kd@5:5")] // No call is selected, so no result is decided and the try records nothing (R7-M297).
    [InlineData("t9n-i", "Library", "func mo() -> Option<i64> => .None\nfunc pk(v: i64) => ()\nfunc pk(v: bool) => ()\nfunc run()\n    pk(func (q: bool) => try nosuch())", "NoApplicableOverload_Kd@5:5|UnresolvedBinding_Kd@5:30")]
    [InlineData("td1-i", "Library", "func mo() -> Option<i64> => .None\nfunc rn(a: (bool) -> Option<i64>, b: i32) => ()\nfunc run()\n    rn(func (q: bool) => .Some(try mo()), zz)", "UnresolvedBinding_Kd@4:43")]
    [InlineData("ra4-i", "Library", "func mo() -> Option<i64> => .None\nfunc run(x: i64)\n    let g = func () -> Zz\n        let v = try mo()\n        return x", "UnresolvedBinding_Kd@3:24")]
    [InlineData("ra4b-i", "Library", "func mo() -> Option<i64> => .None\nfunc run()\n    let g = func () -> Zz\n        let v = try mo()\n        return 1", "UnresolvedBinding_Kd@3:24")]
    [InlineData("ra10-i", "Library", "func mo() -> Option<i64> => .None\nfunc ro() -> Result<i64, string> => .Err(\"a\")\nfunc run(t: (Option<i64>, i32))\n    let g = func ()\n        let v = try mo()\n        let k = try ro()\n        return t.0", "InvalidTryReturn_Kd@6:17")]
    [InlineData("ra16-i", "Library", "func ro() -> Result<i64, string> => .Err(\"a\")\nfunc run(t: (Result<i64, i32>, i32))\n    let g = func ()\n        let v = try ro()\n        return t.0", "TypeMismatch_Kd@4:17")]
    [InlineData("t10i-i", "Library", "func me(v: ref{origin a}/i64) -> Result<i64, ref{a}/i64> => .Err(v)\nfunc run(n: ref/i64)\n    let g = func [n] ()\n        let l: i64 = 1\n        let v = try me(l@ref)\n        return me(n)", "UnsatisfiedOriginRelation_Kd@5:17")]
    [InlineData("sc1-i", "Library", "func me(v: ref{origin a}/i64) -> Result<i64, ref{a}/i64> => .Err(v)\nfunc run(n: ref/i64)\n    let g = func [n] ()\n        let l: i64 = 1\n        var a = me(n)\n        let v = try me(l@ref)\n        return a", "UnsatisfiedOriginRelation_Kd@7:16")]
    // w1: the error's Origin reaches the published result although the try is no source, so the caller's write conflicts with its Loan.
    [InlineData("w1-i", "Library", "func me(v: ref{origin a}/i64) -> Result<i64, ref{a}/i64> => .Err(v)\nfunc f(c: bool) -> ()\n    var p: i64 = 1\n    let s: i64 = 2\n    let n = s@ref\n    let m = p@ref\n    let g = func [n, m] (q: bool)\n        var a = me(n)\n        let v = try me(m)\n        return a\n    let r = g(c)\n    p = 3\n    let z = r", "ComparisonLoanConflict_Kd@12:5")]
    [InlineData("w3-i", "Library", "func id<T>(v: T) -> T => v@move\nfunc fail<E>(error: E) -> Result<i32, E> => .Err(error@move)\nfunc f(text: string) -> ()\n    let g = func [text@ref] (r: Result<i64, () -> ()>)\n        let k = func [text] () => ()\n        let v = try fail(k@move)\n        return id(r@move)\n    let w: Result<i64, () -> ()> = g(.Ok(1))", "UnprovenConstraint_Kd@6:17")]
    [InlineData("w2-v", "Library", "func id<T>(v: T) -> T => v@move\nfunc fail<E>(error: E) -> Result<i32, E> => .Err(error@move)\nfunc f(c: bool) -> ()\n    let g = func (r: Result<i64, () -> ()>)\n        let k = func () => ()\n        let v = try fail(k@move)\n        return id(r@move)\n    let w: Result<i64, () -> ()> = g(.Ok(1))", "")]
    [InlineData("defer-i", "Library", "func source() -> i32? => .Some(1)\nfunc run() -> i32?\n    defer => _ = try source()\n    return .None", "InvalidJumpTarget_Kd@3:18")]
    [InlineData("main-i", "Application", "func source() -> i32? => .Some(1)\nlet x = try source()", "InvalidJumpTarget_Kd@2:9")]
    [InlineData("errfit-i", "Library", "func source() -> Result<i32, string> => .Err(\"bad\")\nfunc run() -> Result<i32, i32> => .Ok(try source())", "TypeMismatch_Kd@2:39")]
    [InlineData("mainfn-i", "Application", "func source() -> i32? => .Some(1)\npublic func main()\n    let x = try source()", "InvalidTryReturn_Kd@3:13")]
    [InlineData("deflt-i", "Library", "func source() -> i32? => .Some(1)\nfunc run(x: i32 = try source()) -> i32? => .Some(x)", "InvalidJumpTarget_Kd@2:19")]
    [InlineData("resopt-i", "Library", "func source() -> Result<i32, i32> => .Ok(1)\nfunc run() -> i32? => .Some(try source())", "InvalidTryReturn_Kd@2:29")]
    [InlineData("unreach-i", "Library", "func source() -> i32? => .Some(1)\nfunc run() -> i32\n    return 1\n    let x = try source()", "InvalidTryReturn_Kd@4:13")]
    [InlineData("errfit2-i", "Library", "func source() -> Result<bool, string> => .Ok(true)\nfunc run() -> Result<i32, i32>\n    let b = try source()\n    return .Ok(1)", "TypeMismatch_Kd@3:13")]
    [InlineData("rv-nest-i", "Library", "func source() -> Result<Option<i32>, string> => .Ok(.Some(1))\nfunc run() -> Result<i32, string> => .Ok(try try source())", "InvalidTryReturn_Kd@2:42")]
    [InlineData("rv-badret-i", "Library", "func source() -> i32? => .Some(1)\nfunc run() -> Missing => try source()", "UnresolvedBinding_Kd@2:15")]
    [InlineData("rv-clolit-i", "Library", "func getOpt() -> Option<i32> => .Some(1)\nfunc run()\n    let f = func ()\n        let x = try getOpt()\n        return 1", "InvalidTryReturn_Kd@4:17")]
    [InlineData("errread-v", "Library", "func source(n: ref/i32) -> Result<i32, ref{n}/i32> => .Err(n)\nfunc run(n: ref/i32) -> Result<i32, i32> => .Ok(try source(n))", "")] // PLAN G1983: the value read of a read Type (SPEC 3.5.3).
    [InlineData("errread-gen-v", "Library", "func source<T>(n: uniq/T) -> Result<i32, uniq{n}/T> => .Err(n)\nfunc run<T>(n: uniq/T) -> Result<i32, T>\n    T is PrimitiveInteger\n    return .Ok(try source(n))", "")]
    [InlineData("errread-clo-v", "Library", "func source(n: ref/i32) -> Result<i32, ref{n}/i32> => .Err(n)\nfunc go(job: () -> Result<i32, i32>) => ()\nfunc run()\n    let n = 1\n    go(func () => .Ok(try source(n@ref)))", "")]
    [InlineData("errread-wide-i", "Library", "func source(n: ref/i32) -> Result<i32, ref{n}/i32> => .Err(n)\nfunc run(n: ref/i32) -> Result<i32, i64> => .Ok(try source(n))", "TypeMismatch_Kd@2:49")]
    [InlineData("errread-text-i", "Library", "func source(n: ref/string) -> Result<i32, ref{n}/string> => .Err(n)\nfunc run(n: ref/string) -> Result<i32, string> => .Ok(try source(n))", "TypeMismatch_Kd@2:55")]
    [InlineData("errborrow-i", "Library", "func fail() -> Result<i32, string> => .Err(\"e\")\nfunc run() -> Result<i32, ref/string> => .Ok(try fail())", "TypeMismatch_Kd@2:46")]
    [InlineData("errerase-both-i", "Library", "func fail<E>(error: E) -> Result<i32, E> => .Err(error@move)\nfunc run(text: string) -> Result<string, () -> ()>\n    let c = func [text@ref] () => ()\n    return .Ok(try fail(c@move))", "TypeMismatch_Kd@4:12|UnsatisfiedConstraint_Kd@4:16")]
    [InlineData("errcond-both-i", "Library", "func leak1(q: ref/i32) -> Option<ref{static}/ref{q}/i32>\n    return .None\nfunc fail<E>(error: E) -> Result<i32, E> => .Err(error@move)\nfunc run() -> Result<string, (ref/i32) -> Option<ref{static}/ref{static}/i32>> => .Ok(try fail(leak1))", "TypeMismatch_Kd@4:83|UnprovenOriginContract_Kd@4:87")]
    [InlineData("same-def-i", "Library", "func same<X>(x: X) -> Result<X, X> => .Err(x@move)\nfunc run(p: ref{static}/i32) -> Result<i32, () -> i32>\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> i32 => r@follow\n    let f = try same(c@move)\n    r = n@ref\n    return .Ok(f())", "UnsatisfiedConstraint_Kd@6:13")]
    [InlineData("same-ret-def-i", "Library", "func same<X>(x: X) -> Result<X, X> => .Err(x@move)\nfunc run(p: ref{static}/i32) -> Result<() -> i32, () -> i32>\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> i32 => r@follow\n    let v: Result<() -> i32, () -> i32> = .Ok(try same(c@move))\n    r = n@ref\n    return v@move", "UnsatisfiedConstraint_Kd@6:47")] // The value's fit and the error's ask one proposition (c's environment is Owned) at one node: one record (G1782).
    [InlineData("same-ret-two-i", "Library", "func same<X>(x: X) -> Result<X, X> => .Err(x@move)\nfunc run(p: ref{static}/i32) -> Result<() -> i32, (i32) -> i32>\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> i32 => r@follow\n    let v: Result<() -> i32, (i32) -> i32> = .Ok(try same(c@move))\n    r = n@ref\n    return v@move", "TypeMismatch_Kd@6:50|UnsatisfiedConstraint_Kd@6:50")] // Two propositions, the value's environment and the error's own Type: both records.
    [InlineData("toplam-v", "Application", "func getOpt() -> Option<i32> => .Some(1)\nlet f = func () -> Option<i32> => .Some(try getOpt())", "")]
    [InlineData("errsame-v", "Library", "func source() -> Result<i32, string> => .Ok(1)\nfunc run() -> Result<bool, string>\n    let n = try source()\n    return .Ok(n == 1)", "")]
    [InlineData("closure-v", "Library", "func getOpt() -> Option<i32> => .Some(1)\nfunc run() -> i32\n    let g = func () -> Option<bool> => .Some((try getOpt()) == 1)\n    return 0", "")]
    [InlineData("errerase-v", "Library", "func fail<E>(error: E) -> Result<i32, E> => .Err(error@move)\nfunc run() -> Result<i32, () -> ()>\n    let c = func () => ()\n    return .Ok(try fail(c@move))", "")]
    [InlineData("same-v", "Library", "func same<X>(x: X) -> Result<X, X> => .Err(x@move)\nfunc run() -> Result<i32, () -> ()>\n    let c = func () => ()\n    let f = try same(c@move)\n    f()\n    return .Ok(1)", "")]
    [InlineData("same-ret-v", "Library", "func same<X>(x: X) -> Result<X, X> => .Err(x@move)\nfunc run() -> Result<() -> (), () -> ()>\n    let c = func () => ()\n    return .Ok(try same(c@move))", "")]
    [InlineData("same-def-v", "Library", "func same<X>(x: X) -> Result<X, X> => .Err(x@move)\nfunc run(p: ref{static}/i32) -> Result<i32, () -> i32>\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> i32 => r@follow\n    let f = try same(c@move)\n    r = p\n    return .Ok(f())", "")]
    [InlineData("rv-defclo-v", "Library", "func source() -> i32? => .Some(1)\nfunc run() -> i32?\n    defer\n        let g = func () -> i32? => .Some((try source()) + 1)\n        _ = g()\n    return .None", "")]
    public void RecordsEachFailedCheckOfThePlanOnce(string name, string kind, string source, string records)
    {
        var actual = LocalOriginClauseTest.Records(source, kind);
        Assert.True(records == actual, $"{name}: {actual}");
    }

    // SPEC 17.3, 7.2.3 (the owner's O-563 (a); R7-E5 b1-2): each check of a try, and a default's Move of a preceding argument, records its own
    // requirement with its one code; the error's fit is an ordinary Type mismatch. Compared in the order of the requirements, not of the records.
    [Theory]
    [InlineData("func count() -> i32 => 1\nfunc run() -> Result<(), string>\n    let n = try count()\n    return .Ok(())", "TryOperand InvalidTry_Kd")]
    [InlineData("func source() -> i32? => .Some(1)\nfunc run() -> bool => try source()", "TryReturnTarget InvalidTryReturn_Kd|TryPayload TryPayloadMismatch_Kd")]
    [InlineData("func source() -> Result<i32, string> => .Err(\"bad\")\nfunc run() -> Result<i32, i32> => .Ok(try source())", "TypeMismatch TypeMismatch_Kd")]
    [InlineData("func fail<E>(error: E) -> Result<i32, E> => .Err(error@move)\nfunc run(c: ref/i32) -> Result<string, () -> ()> => try fail(func [c] () => ())", "UnprovenConstraint UnprovenConstraint_Kd|TryPayload TryPayloadMismatch_Kd")] // Two independent failures at one try, in no order the specification gives.
    [InlineData("func g(x: string, y: string = x) => ()", "DefaultArgumentMove DefaultArgumentMove_Kd")]
    public void EachCheckRecordsItsOwnRequirement(string source, string records)
        => Assert.Equal(records, string.Join("|", MinimalEmissionTest.Analyze(source, output: OutputKind.Library).Binding.Issues.OrderBy(static x => x.Failure).Select(static x => $"{x.Failure} {x.Code}")));

    // SPEC 17.3 Inference, 23.1.2 (PLAN G1761; R7-I2 g's twins, artifacts/units/r7-i2g): in an anonymous function that infers its result, a
    // try's failure return supplies no candidate and is checked against the result the body decides, as a written `return .None` is (t1c),
    // an error that is a captured borrow (t10v) or enters a region of the body (sc3, sc5) included.
    [Theory]
    [InlineData("t1k", "func mo() -> Option<i64> => .None\nfunc so(v: i64) -> Option<i64> => .Some(v)\nfunc f(c: bool, t: (Option<i64>, i32))\n    let g = func [t] (q: bool)\n        let v = try mo()\n        return if q => so(v) else => t.0\n    let w: Option<i64> = g(c)\nf(true, (.Some(2), 0))")]
    [InlineData("t1b", "func mo() -> Option<i64> => .None\nfunc f(c: bool, t: (Option<i64>, i32))\n    let g = func [t] (q: bool)\n        let v = try mo()\n        return t.0\n    let w: Option<i64> = g(c)\nf(true, (.Some(2), 0))")]
    [InlineData("t1c", "func f(c: bool, t: (Option<i64>, i32))\n    let g = func [t] (q: bool)\n        if q => return .None\n        return t.0\n    let w: Option<i64> = g(c)\nf(true, (.Some(2), 0))")]
    [InlineData("t6", "func mo() -> Option<i64> => .None\nlet g = func ()\n    let v = try mo()\n    return Option.Some(v)\nlet w: Option<i64> = g()")]
    [InlineData("ra6", "func mo() -> Option<i64> => .None\nfunc f(c: bool, t: (Option<i64>, i32))\n    let g = func [t] (q: bool)\n        loop\n            let v = try mo()\n            if q => return t.0\n    let w: Option<i64> = g(c)\nf(true, (.Some(2), 0))")]
    [InlineData("ra12", "func mo() -> Option<i64> => .None\nfunc id<T>(v: T) -> T => v@move\nfunc f(c: bool, t: (Option<i64>, i32))\n    let g = func [t] (q: bool)\n        let v = id(try mo())\n        return t.0\n    let w: Option<i64> = g(c)\nf(true, (.Some(2), 0))")]
    [InlineData("t10v", "func me(v: ref{origin a}/i64) -> Result<i64, ref{a}/i64> => .Err(v)\nfunc f(c: bool, n: ref/i64, m: ref/i64)\n    let g = func [n, m] (q: bool)\n        let v = try me(n)\n        return me(n)\n    let r = g(c)\nlet x: i64 = 1\nlet y: i64 = 2\nf(true, x@ref, y@ref)")]
    [InlineData("sc3", "func me(v: ref{origin a}/i64) -> Result<i64, ref{a}/i64> => .Err(v)\nfunc f(c: bool, n: ref/i64, m: ref/i64)\n    let g = func [n, m] (q: bool)\n        var a = me(n)\n        let v = try me(m)\n        return a\n    let r = g(c)\nlet x: i64 = 1\nlet y: i64 = 2\nf(true, x@ref, y@ref)")]
    [InlineData("sc5", "func me(v: ref{origin a}/i64) -> Result<i64, ref{a}/i64> => .Err(v)\nfunc f(c: bool, n: ref/i64, m: ref/i64)\n    let g = func [n, m] (q: bool)\n        var a = me(n)\n        var b = me(m)\n        if q => return a\n        let v = try me(n)\n        return b\n    let r = g(c)\nlet x: i64 = 1\nlet y: i64 = 2\nf(true, x@ref, y@ref)")]
    public void AFailureReturnWaitsForTheInferredResult(string name, string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, name + ": " + Describe(c));
        Assert.NotEmpty(CompilationTestHelper.WriteIr(c));
    }

    [Theory]
    [InlineData("try source()", true)]
    [InlineData("_ = try source()", false)]
    [InlineData("source()", true)]
    [InlineData("_ = source()", false)]
    public void WarnsOnlyForImplicitDiscard(string statement, bool warning)
    {
        var c = MinimalEmissionTest.Analyze("func source() -> Result<i32, i32> => .Ok(1)\nfunc run() -> Result<(), i32>\n    " + statement + "\n    return .Ok(())");
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        Assert.Equal(warning, CompilationTestHelper.BindingWarnings(c).Length != 0);
    }

    [Theory]
    [InlineData("ref{static}/i32?", "Option<ref{static}/i32>")]
    [InlineData("ref{static}/(i32?)", "ref{static}/Option<i32>")]
    [InlineData("i32??", "Option<Option<i32>>")]
    [InlineData("(i32) -> i32?", "(i32) -> Option<i32>")]
    [InlineData("((i32) -> i32)?", "Option<(i32) -> i32>")]
    [InlineData("[2 of i32?]?", "Option<[2 of Option<i32>]>")]
    public void OptionalSpellingHasIdenticalType(string abbreviated, string complete)
    {
        var c = MinimalEmissionTest.Analyze($"func first(value: {abbreviated}) => ()\nfunc second(value: {complete}) => ()");
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        var functions = Descendants(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Where(x => !x.IsGenerated).ToArray();
        Assert.Same(functions[0].Parameters[0].Type.TypeOf(), functions[1].Parameters[0].Type.TypeOf());
    }

    [Theory]
    [InlineData("Nested", "func source() -> i32?? => .Some(.Some(8))\nfunc run() -> i32? => .Some(try try source())\nmatch run()\n    .Some(8) => ()\n    _ => $abort(\"nested\")")]
    [InlineData("SingleLayer", "func source() -> i32?? => .Some(.None)\nfunc run() -> bool?\n    let inner = try source()\n    let isNone = match inner\n        .None => true\n        .Some(_) => false\n    return .Some(isNone)\nmatch run()\n    .Some(true) => ()\n    _ => $abort(\"flattened\")")]
    [InlineData("Borrow", "struct S\n    public var n: i32\n    public init(n: i32) => self.n = n\nfunc wrap(x: ref/S) -> ref{x}/S? => .Some(x)\nfunc run(x: ref/S) -> i32?\n    let r = try wrap(x)\n    return .Some(r.n)\nlet s = S.init(8)\nmatch run(s)\n    .Some(8) => ()\n    _ => $abort(\"borrow\")")]
    [InlineData("Lambda", "func source() -> i32? => .Some(8)\nlet f = func () -> i32? => .Some(try source())\nmatch f()\n    .Some(8) => ()\n    _ => $abort(\"lambda\")")]
    [InlineData("Generic", "func unwrap<T>(x: T?) -> T? => .Some(try x@move)\nmatch unwrap<i32>(.Some(8))\n    .Some(8) => ()\n    _ => $abort(\"generic\")\n_ = unwrap<string>(.Some(\"owned\"))")]
    public void ExecutesCombinations(string name, string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, Describe(c));
        ScalarEmissionTest.EmitFixture("OptionalTry" + name, source + "\nConsole.writeLine(\"ok\")", "ok\n");
    }

    // SPEC 17.5: one warning per discarded value, the highest applicable: unintended Unit inference, then a discarded Result, then
    // a discarded try success.
    [Theory]
    [InlineData("try source()", "()", null)]
    [InlineData("source()", "()", "DiscardedResult_Kd")]
    [InlineData("(try source())", "i32", "UnusedTrySuccess_Kd")]
    [InlineData("if true => try source()", "i32", "UnusedTrySuccess_Kd")]
    [InlineData("try source()", "Result<(), i32>", "DiscardedResult_Kd")]
    [InlineData("let x = try source()", "i32", null)]
    [InlineData("_ = do\n        source()", "i32", "DiscardedTail_Kd")]
    public void WarningPriorityIsLocalToDiscard(string statement, string payload, string? code)
    {
        var value = payload == "()" ? "()" : payload.StartsWith("Result", StringComparison.Ordinal) ? ".Ok(())" : "1";
        var c = MinimalEmissionTest.Analyze($"func source() -> Result<{payload}, i32> => .Ok({value})\nfunc run() -> Result<(), i32>\n    {statement}\n    return .Ok(())");
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        var warnings = CompilationTestHelper.BindingWarnings(c);
        if (code is null)
        {
            Assert.Empty(warnings);
        }
        else
        {
            Assert.Equal(code, Assert.Single(warnings).Code);
        }
    }

    [Fact]
    public void ExplicitDiscardDestroysAtStatementEnd()
        => ScalarEmissionTest.EmitFixture("OptionalTryDiscardCleanup", "struct Token\n    drop => Console.writeLine(\"destroy\")\n_ = Token.init()\nConsole.writeLine(\"after\")", "destroy\nafter\n");

    [Fact]
    public void FailureCleansAcquiredArgumentsBeforeFunctionLocals()
        => EmitChecked("OptionalTryFailureCleanup", "struct Token\n    let id: i32\n    public init(id: i32) => self.id = id\n    drop\n        if self.id == 1 => Console.writeLine(\"local\")\n        if self.id == 2 => Console.writeLine(\"argument\")\n        if self.id == 3 => Console.writeLine(\"late\")\nfunc fail() -> Result<i32, string> => .Err(\"error\")\nfunc skipped(a: Token, b: i32, c: Token) => $abort(\"called\")\nfunc run() -> Result<(), string>\n    let local = Token.init(1)\n    defer => Console.writeLine(\"defer\")\n    skipped(Token.init(2), try fail(), Token.init(3))\n    return .Ok(())\nmatch run()\n    .Ok(_) => $abort(\"ok\")\n    .Err(let e) => Console.writeLine(e)", "argument\ndefer\nlocal\nerror\n");

    [Theory]
    [InlineData("Partial", "(key, _)", "sum += key", 4)]
    [InlineData("Repeated", "(_, _)", "sum += 1", 2)]
    [InlineData("Whole", "_", "sum += 1", 2)]
    [InlineData("Named", "pair", "sum += pair.0", 4)]
    public void UnnamedIterationPreservesShape(string name, string binding, string body, int total)
        => EmitChecked("OptionalTryFor" + name, $"let pairs: [2 of (i32, i32)] = [(1, 2), (3, 4)]\nvar sum = 0\nfor {binding} in pairs@move => {body}\nrequire sum == {total} else => $abort(\"iteration\")", string.Empty);

    [Fact]
    public void RebindingRetainsCurrentTryArms()
    {
        var c = MinimalEmissionTest.Analyze("func run(x: i32?) -> i32? => .Some(try x)\n_ = run(.Some(1))");
        for (var i = 0; i < 3; i++)
        {
            Assert.True(c.Bind().IsComplete, Describe(c));
            c.Binding.CheckStartup(OutputKind.Application);
            Assert.True(c.Analyze().IsVerified, Describe(c));
            Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        }
    }

    [Theory]
    [InlineData("func run(x: i32??) -> i32? => .Some(try try x)")]
    [InlineData("let x: ref{static}/(i32?)? = .None")]
    [InlineData("let x: [1 of i32?] = [.None]\n_ = x")]
    [InlineData("for (key, _) in pairs => _ = key\nfor (_, _) in pairs => ()")]
    [InlineData("if true => _ = prepare() else => _ = prepare()")]
    [InlineData("let _value = 1_000\nfunc tryGet() -> i32 => _value")]
    [InlineData("#switch\n    #case _\n        let items: [2 of _] = [1, 2]\n        _ = items")]
    public void SyntaxSurvivesWritingAndSerialization(string source)
    {
        var tree = ParseTestHelper.Parse(source);
        ParseTestHelper.AssertValid(tree);
        var output = tree.RootKoto.ToString();
        ParseTestHelper.AssertValid(ParseTestHelper.Parse(output));
        Assert.DoesNotContain("$try.", output);
        var restored = TinyhandSerializer.Deserialize<Kotonoha>(TinyhandSerializer.Serialize(tree))!;
        restored.OnDeserialized(Compilation.CreateForTest());
        ParseTestHelper.AssertValid(restored);
        Assert.Equal(output, restored.RootKoto.ToString());
        Assert.All(Descendants(restored.RootKoto), n => Assert.All(n.Children(), child => Assert.Same(n, child.Parent)));
    }

    [Theory]
    [InlineData("let _value: i32 = 3\n_ = _value", true)]
    [InlineData("func make<T>() -> T? => .None\nfunc run() -> i32?\n    let x: i32 = try make()\n    return .Some(x)", false)]
    [InlineData("func make<T>() -> T? => .None\nfunc run() -> i32?\n    let x: i32 = try make<i32>()\n    return .Some(x)", true)]
    [InlineData("func make() -> string? => .Some(\"owned\")\nfunc run() -> ()?\n    let saved = make()\n    _ = try saved@move\n    _ = saved@move\n    return .Some(())", false)]
    [InlineData("func run(x: ref/(i32?)) -> i32? => .Some(try x)", false)]
    [InlineData("func run<T>(x: T) -> i32? => .Some(try x)", false)]
    [InlineData("func run() -> i32?\n    return .Some(1)\n    _ = try 1", false)]
    [InlineData("let value: i32? = null", false)]
    [InlineData("let x = 1\n_ = x@i32?", false)]
    [InlineData("func run(x: i32?) -> i32? => .Some(try (x))", true)]
    [InlineData("enum Option<T>\n    Other\nlet x: i32? = .Some(1)", true)]
    [InlineData("enum Option<T>\n    Some(T)\n    None\nfunc run(x: Option<i32>) -> Option<i32> => .Some(try x)", false)]
    [InlineData("let pairs: [1 of (i32, i32)] = [(1, 2)]\nfor (x, x) in pairs => ()", false)]
    [InlineData("let pairs: [1 of (i32, i32)] = [(1, 2)]\nfor (_, _, _) in pairs => ()", false)]
    public void PreservesInferenceOwnershipAndBindingRules(string source, bool valid)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(valid, c.Binding.Result.IsComplete && c.Analysis.IsVerified && !c.Diagnostics.HasErrors);
    }

    [Theory]
    [InlineData("func try() => ()")]
    [InlineData("let x = _")]
    [InlineData("let f = func [_]() => ()")]
    [InlineData("let x: i32?{a}")]
    [InlineData("let x = i32?.Some(1)")]
    [InlineData("let x = try\nlet y = 1")]
    [InlineData("_ =")]
    [InlineData("let x = value is Dog?")]
    [InlineData("let x = value@ref{a}/T")]
    [InlineData("let x = value@ref/ref{a}/T")]
    public void RejectsReservedAndIncompleteForms(string source)
        => Assert.NotEmpty(TestDiagnostics.Of(ParseTestHelper.Parse(source)));

    [Fact]
    public void GenericWarningsAreIssuedAtDefinitionOnce()
    {
        var c = MinimalEmissionTest.Analyze("func process<T>(x: Result<T, i32>) -> Result<(), i32>\n    try x@move\n    return .Ok(())\n_ = process<()>(.Ok(()))\n_ = process<i32>(.Ok(1))");
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, Describe(c));
        var warning = Assert.Single(CompilationTestHelper.BindingWarnings(c));
        Assert.Equal("UnusedTrySuccess_Kd", warning.Code);
        Assert.Equal("try x@move", warning.Text);
    }

    // The MIR's verdict on the program is ANeverSuccessPayloadInitializesTheTryValue's first row (DECISIONS R4-M175).
    [Fact]
    public void NeverSuccessStillChecksFailureAndHasNoDiscardWarning()
    {
        var c = MinimalEmissionTest.Analyze("func source() -> Result<Never, i32> => .Err(1)\nfunc run() -> Result<(), i32>\n    try source()");
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        Assert.Empty(CompilationTestHelper.BindingWarnings(c));
    }

    // SPEC 17.3, 14.8.1, 14.10.3 (DECISIONS R4-M175): a Never success payload is valid: the try's Pattern binding is no Never form, so it
    // initializes `$try.value` from the payload, whose Move is the Never form (fail-before: UninitializedPlace_Kd at the try, or at `x`).
    // The twin reads a local the try does not initialize: one record, at `.Err(n)` (fail-before: also at the try).
    [Theory]
    [InlineData("func source() -> Result<Never, i32> => .Err(1)\nfunc run() -> Result<(), i32>\n    try source()\n", "")]
    [InlineData("func source() -> Option<Never> => .None\nfunc run() -> Option<()>\n    try source()\n", "")]
    [InlineData("func source() -> Result<Never, i32> => .Err(1)\nfunc run() -> Result<(), i32>\n    let x = try source()\n    return .Ok(())\n", "")]
    [InlineData("func source() -> Result<Never, i32> => .Err(1)\nfunc run() -> Result<(), i32>\n    let n: i32\n    try source()\n    return .Err(n)\n", "UninitializedPlace_Kd .Err(n)")]
    public void ANeverSuccessPayloadInitializesTheTryValue(string source, string records)
    {
        var c = MinimalEmissionTest.Analyze(source, output: OutputKind.Library);
        Assert.Empty(c.Binding.Issues);
        Assert.Equal(records, MinimalEmissionTest.Problems(c));
    }

    [Fact]
    public void TryDiagnosticExplainsTheNormalPayload()
    {
        var c = MinimalEmissionTest.Analyze("func save() -> Result<(), i32> => .Ok(())\nfunc run() -> Result<(), i32> => try save()");
        c.Binding.CheckBound();
        c.Binding.ReportDiagnostics();
        Assert.Contains(TestDiagnostics.Of(c, "Hello.kimi"), d => d.Code == "TryPayloadMismatch_Kd" && d.Explanation.Contains("without try", StringComparison.Ordinal));
    }

    [Fact]
    public void ExplicitWholeResultDiscardCleansError()
        => EmitChecked("OptionalTryIgnoreError", "struct Error\n    drop => Console.writeLine(\"error destroyed\")\nfunc source() -> Result<(), Error> => .Err(Error.init())\n_ = source()\nConsole.writeLine(\"after\")", "error destroyed\nafter\n");

    [Fact]
    public void SuccessMoveDestroysOnlyTheSecuredValue()
        => EmitChecked("OptionalTryMoveCleanup", "struct Token\n    drop => Console.writeLine(\"destroy\")\nfunc run(x: Token?) -> Token? => .Some(try x@move)\n_ = run(.Some(Token.init()))\nConsole.writeLine(\"after\")", "destroy\nafter\n");

    [Theory]
    [InlineData("try source()")]
    [InlineData("_ = try source()")]
    public void BothDiscardFormsDestroySuccessAtStatementEnd(string statement)
        => EmitChecked(statement[0] == '_' ? "OptionalTryExplicitPayloadCleanup" : "OptionalTryImplicitPayloadCleanup", $"struct Token\n    drop => Console.writeLine(\"destroy\")\nfunc source() -> Token? => .Some(Token.init())\nfunc run() -> ()?\n    {statement}\n    Console.writeLine(\"after\")\n    return .Some(())\n_ = run()", "destroy\nafter\n");

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmTryBindingAndFlowReuseStorage()
    {
        var c = MinimalEmissionTest.Analyze("func run(x: i32?) -> i32? => .Some(try x)");
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        var valid = c.Analyze().IsVerified;
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Bind();
            valid &= c.Analyze().IsVerified;
        }));
        Assert.True(c.Binding.Result.IsComplete && valid, Describe(c));
    }

    [Fact]
    public void DiscardedTryKeepsItsSuccessType()
    {
        var c = MinimalEmissionTest.Analyze("func run(x: i32?) -> ()?\n    try x\n    return .Some(())");
        var propagation = Assert.Single(Descendants(c.Kotonoha.RootKoto).OfType<TryKoto>());
        Assert.True(c.Analysis.IsVerified, Describe(c));
        Assert.Same(BoundType.I32, propagation.TypeOf());
    }

    [Fact]
    public void ExecutesDocumentedExample()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../docs/examples/OptionalTryDiscard/OptionalTryDiscard.kimi"));
        EmitChecked("OptionalTryExample", File.ReadAllText(path), "ready\nnot ready\none layer\n");
    }

    [Theory]
    [InlineData("Optional", "(ref{a}/S?)")]
    [InlineData("GroupedOptional", "ref{a}/S?")]
    [InlineData("Expanded", "Option<ref{a}/S>")]
    public void OptionalAdaptationRetainsExistingPayloadOrigins(string name, string target)
        => EmitChecked("OptionalTryAdaptation" + name, $"struct S\n    public var n: i32 = 8\nfunc identity(x: ref{{origin a}}/S?) -> ref{{a}}/S? => x@{target}\nfunc wrap(x: ref/S) -> ref{{x}}/S? => .Some(x)\nlet s = S.init()\nmatch identity(wrap(s))@move\n    .Some(let r) => require r.n == 8 else => $abort(\"payload\")\n    .None => $abort(\"none\")", string.Empty);

    [Fact]
    public void OptionalIdentityAcquisitionMovesOwnedPayload()
    {
        // SPEC 13.5.3: Identity Acquisition never transfers a Non-Copy Place; the transferred temporary is acquired instead.
        const string Declaration = "struct Token\n    drop => Console.writeLine(\"destroy\")\nlet x: Token? = .Some(Token.init())\n";
        var rejected = MinimalEmissionTest.Analyze(Declaration + "_ = x@Token?");
        Assert.False(rejected.Binding.Result.IsComplete);
        Assert.Contains(rejected.Binding.Issues, x => x.Code == DiagnosticCode.TransferRequired_Kd);
        EmitChecked("OptionalTryIdentityMove", Declaration + "_ = x@move@Token?", "destroy\n");
    }

    private static void EmitChecked(string name, string source, string expected)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, Describe(c));
        ScalarEmissionTest.EmitFixture(name, source, expected);
    }

    private static IEnumerable<Koto> Descendants(Koto node)
    {
        yield return node;
        foreach (var child in node.Children())
        {
            foreach (var nested in Descendants(child))
            {
                yield return nested;
            }
        }
    }

    private static string Describe(Compilation c)
        => MinimalEmissionTest.Describe(c) + "\n" + string.Join("\n", c.Binding.Issues.Select(x => x.Node.GetType().Name + ":" + x.Node.FailureOf() + ":" + x.Node)) +
            "\n" + string.Join("\n", TestDiagnostics.Of(c, "Hello.kimi").Select(x => x.Message));
}
