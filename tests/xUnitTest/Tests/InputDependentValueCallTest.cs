// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Verification;
using Xunit;

namespace XunitTest;

// SPEC 10.7, 15.6.4: a value call whose result depends on its per-call inputs takes the arguments' Origins into that result,
// as an ordinary call does; the result retains the argument Loans and an exclusive result reborrows its argument.
public class InputDependentValueCallTest
{
    private const string Box = "struct Box<T>\n    var item: T\n\n    public init(item: T)\n        self.item = item@move\n\n" +
        "    public func get(self) -> ref/T during self => self.item@ref\n";

    private const string Pick = "func pick(a: ref/i32, b: ref/i32) -> ref/i32 => a\n";

    private const string Bump = "func bump(value: uniq/i32) -> uniq/i32 => value\n";

    [Theory]
    [InlineData("Item", Box + "let box = Box<i32>.init(item: 5)\nlet get = Box<i32>.get\nlet r = get(box@ref)\nrequire r == 5 else => $abort(\"item\")")]
    [InlineData("Closure", "let f = func (n: ref/i32) => n\nlet n = 7\nlet r = f(n@ref)\nrequire r == 7 else => $abort(\"closure\")")]
    [InlineData("TwoInputs", Pick + "let p = pick\nlet x = 1\nlet y = 2\nlet r = p(x@ref, y@ref)\nrequire r == 1 else => $abort(\"pick\")")]
    [InlineData("ErasedShared", Box + "let box = Box<i32>.init(item: 8)\nlet g: (ref/Box<i32>) -> ref/i32 = Box<i32>.get\nlet r = g(box@ref)\nrequire r == 8 else => $abort(\"erased\")")]
    [InlineData("ErasedClosure", "let f = func (n: ref/i32) => n\nlet g: (ref/i32) -> ref/i32 = f\nlet n = 7\nrequire g(n@ref) == 7 else => $abort(\"erased closure\")")]
    [InlineData("ErasedTwoInputs", Pick + "let p: (ref/i32, ref/i32) -> ref/i32 = pick\nlet x = 3\nlet y = 4\nrequire p(x@ref, y@ref) == 3 else => $abort(\"erased pick\")")]
    [InlineData("ExclusiveChain", Bump + "var k: i32 = 1\nlet b = bump\nlet d = b(k@uniq)\nlet e = b(d)\ne@follow = 4\nd@follow = 5\nrequire k == 5 else => $abort(\"chain\")")]
    [InlineData("ErasedExclusive", Bump + "var k: i32 = 1\nlet b: (uniq/i32) -> uniq/i32 = bump\nlet d = b(k@uniq)\nd@follow = 6\nrequire k == 6 else => $abort(\"erased exclusive\")")]
    [InlineData("AfterLastUse", Box + "var box = Box<i32>.init(item: 5)\nlet get = Box<i32>.get\nlet r = get(box@ref)\nrequire r == 5 else => $abort(\"read\")\nbox = Box<i32>.init(item: 6)\nrequire box.get() == 6 else => $abort(\"replaced\")")]
    public void ResultsTakeTheArgumentOrigins(string name, string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("InputDependentCall" + name, source, string.Empty);
    }

    [Theory]
    [InlineData(Box + "var box = Box<i32>.init(item: 5)\nlet get = Box<i32>.get\nlet r = get(box@ref)\nbox = Box<i32>.init(item: 6)\nrequire r == 5 else => $abort(\"read\")")]
    [InlineData("let f = func (n: ref/i32) => n\nvar n = 7\nlet m = f(n@ref)\nn = 8\nrequire m == 7 else => $abort(\"read\")")]
    [InlineData(Pick + "let p = pick\nlet x = 1\nvar y = 2\nlet r = p(x@ref, y@ref)\ny = 3\nrequire r == 1 else => $abort(\"read\")")]
    [InlineData(Box + "var box = Box<i32>.init(item: 8)\nlet g: (ref/Box<i32>) -> ref/i32 = Box<i32>.get\nlet r = g(box@ref)\nbox = Box<i32>.init(item: 9)\nrequire r == 8 else => $abort(\"read\")")]
    [InlineData(Bump + "var k: i32 = 1\nlet b = bump\nlet c = b(k@uniq)\nlet read = k\nc@follow = 2")]
    [InlineData(Bump + "var k: i32 = 1\nlet b = bump\nlet d = b(k@uniq)\nlet e = b(d)\nd@follow = 5\ne@follow = 4")]
    public void TheResultRetainsTheArgumentLoans(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Problems, x => x.Code.IsLoanConflict());
        Assert.DoesNotContain(c.Problems, x => x.Code == DiagnosticCode.Unsupported_Kd);
        Assert.False(c.Generate(TextWriter.Null));
    }

    private const string None = "func none() -> Option<ref/i32> => .None\nfunc noneOf(x: i32) -> Option<ref/i32> => .None\n";

    private const string IsNone = "\nmatch r\n    .Some(let item) => $abort(\"some\")\n    .None => ()";

    // SPEC 15.4.3, 15.6.4: a result whose Origins are all static substitutes nothing, whatever the per-call inputs. In the Callable row
    // `apply(none)` borrows the Function Item temporary `none` for `f: ref/F` and SPEC 15.4.3 (1) binds the result to `f`, but the result
    // can hold neither `f`'s value nor a borrow formed through it (`none`'s item has no parts), so it keeps only `f`'s Content (the
    // owner's 「SPEC 15.6.4 の読み (iii) と (β)」, DECISIONS R4-M154) and `match r` keeps no Loan on the temporary SPEC 3.6 ends: valid,
    // as the MIR decides (R6-check H5, DECISIONS R5-M185; dev's A5 rejected it, a class (a) row of R4-M136).
    [Theory]
    [InlineData("Item", None + "let e = none\nlet r = e()" + IsNone)]
    [InlineData("Erased", None + "let e: () -> Option<ref/i32> = none\nlet r = e()" + IsNone)]
    [InlineData("ErasedInput", None + "let e: (i32) -> Option<ref/i32> = noneOf\nlet r = e(1)" + IsNone)]
    [InlineData("Callable", None + "func apply<F>(f: ref/F) -> Option<ref/i32>\n    F is Callable<() -> Option<ref/i32>>\n    return f()\nlet r = apply(none)" + IsNone)]
    public void StaticResultsNeedNoSubstitution(string name, string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("InputDependentCallStatic" + name, source, string.Empty);
    }

    [Theory]
    [InlineData("func apply<F>(f: ref/F) -> i32\n    F is Callable<() -> ref/i32>\n    let r = f()\n    return r\nlet n = 7\nlet view = n@ref\nlet f = func [view] () => view\nlet v = apply(f@ref)")]
    [InlineData("let n = 7\nlet view = n@ref\nlet f = func [view] () => view\nlet g: () -> ref/i32 = f")]
    public void ALocalResultIsNoStaticResult(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analyze().IsVerified && c.Generate(TextWriter.Null));
    }

    [Fact]
    public void TheCallResultIsOverTheArgumentPlace()
    {
        var c = MinimalEmissionTest.Analyze(Box + "let box = Box<i32>.init(item: 5)\nlet get = Box<i32>.get\nlet r = get(box@ref)");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<Kimi.Compiler.Parsing.InvocationKoto>(), x => x.ValueCallOf() is not null);
        var origin = call.TypeOf()!.Origin!;
        Assert.Equal(OriginKind.Projection, origin.Kind);
    }

    private const string SwapClosure = "    var c = func [var start] (n: ref/i32 during x) -> ref/i32 during x\n        let old = start\n        start = n\n        return old\n";

    // The capture's slot is written `during x`, so the Closure body holds by identity (PLAN G492-a (ii)); SwapOmitted leaves it to the
    // `let` local's own region, which the capture carries at its candidate x (R7-O2 A1).
    private const string Swap = "func pass(x: ref/i32) -> ref/i32 during x\n    let start: ref/i32 during x = x\n" + SwapClosure;

    private const string SwapOmitted = "func pass(x: ref/i32) -> ref/i32 during x\n    let start: ref/i32 = x\n" + SwapClosure;

    // SPEC 8.10, 15.6.4: an input or result written over a fixed Origin of the calling body, here an input of the enclosing function,
    // is no per-call input of the callee: the argument is fitted to it as written and the result keeps it, whatever slot it occupies.
    [Theory]
    [InlineData("TupleInput", "func use(x: ref/i32) -> i32\n    let c = func (pair: (ref/i32 during x, i32)) => pair.0@follow + pair.1\n    return c((x, 1))\nlet n: i32 = 2\nrequire use(n@ref) == 3 else => $abort(\"tuple\")")]
    [InlineData("OptionInput", "func use(x: ref/i32) -> i32\n    let d = func (o: Option<ref/i32 during x>) -> i32\n        match o\n            .Some(let r) => return r@follow\n            .None => return 0\n    return d(.Some(x))\nlet n: i32 = 2\nrequire use(n@ref) == 2 else => $abort(\"option\")")]
    [InlineData("Coincident", "func use(x: ref/i32) -> i32\n    let c = func (n: ref/i32 during x) => n@follow\n    return c(x)\nlet a: i32 = 3\nrequire use(a@ref) == 3 else => $abort(\"coincident\")")]
    [InlineData("FixedResult", Swap + "    let r = c(x)\n    return c(r)\nlet a: i32 = 3\nrequire pass(a@ref)@follow == 3 else => $abort(\"fixed result\")")]
    [InlineData("CopyCaptureResult", "func use(x: ref/i32) -> i32\n    let b = 5\n    let rb = b@ref\n    let f = func [rb] (n: ref/i32 during x) => rb\n    let r = f(x)\n    return r@follow + x@follow\nlet n: i32 = 2\nrequire use(n@ref) == 7 else => $abort(\"capture\")")]
    [InlineData("FunctionValueHoldsNoLoan", "func bump(n: uniq/i32) -> uniq/i32 => n\nfunc apply(x: uniq/i32, f: (uniq/i32 during x) -> uniq/i32 during x) -> i32\n    let r = f(x)\n    r@follow = 4\n    return x@follow\nvar p: i32 = 1\nrequire apply(p@uniq, bump) == 4 else => $abort(\"apply\")")]
    [InlineData("NestedFunction", "func use(x: ref/i32) -> i32\n    func helper(b: ref/i32 during x, h: (ref/i32 during x, i32)) -> ref/i32 during x => b\n    let r = helper(x, (x, 1))\n    return r@follow\nlet n: i32 = 2\nrequire use(n@ref) == 2 else => $abort(\"nested\")")]
    public void FixedInputsAreOrdinaryArguments(string name, string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("FixedInputCall" + name, source, string.Empty);
    }

    // A fixed input is fitted as written; a finite local cannot satisfy an enclosing fixed Origin. Each row: the records in result
    // order, by code and text. Where the callee keeps the argument, A5 also records the local's end at its declaration (the MIR's
    // records, H5; counted by code, Q13). PLAN G492-a (ii): a capture written `during x` (Swap) or `during r` (hp1a) keeps the argument
    // in that region, so the block local's end is recorded. Unwritten (hp1 and SwapOmitted's two rows, the last three), the captured
    // `let` local's slot is its own region, which `[var start]` carries: in the Closure body a fixed Origin equal to its SPEC 15.3.6
    // candidate (15.6.5's Closure sentence; the owner's O-443 (a), superseding O-261 Q1 (a) in part; R7-O2 A1). SwapOmitted's start is
    // bounded by x, so the store and the return hold and its two rows are Swap's: the first keeps the Loan conflict and the Refuted
    // argument, the second is the accepted fixture "FixedResult" with the annotation omitted. hp1's start is bounded by r's value, the
    // borrow x@ref, and c's signature names r's region, which nothing carries there but which, a `let` local's region with a candidate, is
    // a fixed Origin equal to it in c (15.6.5; the owner's O-948 (3)), so the store and the return hold and the Loan conflict is hp1's one
    // record (PLAN G2514: the blind label; two UnprovenOriginRelation_Kd in c before).
    [Theory]
    [InlineData(Swap + "    if x@follow > 0\n        let local: i32 = 5\n        c(local@ref)\n    return c(x)\n", "ComparisonLoanConflict_Kd let local: i32 = 5|UnsatisfiedOriginRelation_Kd local@ref")]
    [InlineData("func use(y: i32, x: ref/i32) -> ref/i32 during x\n    let start: ref/i32 during x = x\n    var c = func [var start] (n: ref/i32 during x) -> ref/i32 during x\n        let old = start\n        start = n\n        return old\n    if x@follow > y\n        let local: i32 = 5\n        c(local@ref)\n    return c(x)\n", "ComparisonLoanConflict_Kd let local: i32 = 5|UnsatisfiedOriginRelation_Kd local@ref")]
    [InlineData("func use(x: ref/i32) -> i32\n    let c = func (n: ref/i32 during x) => n@follow\n    let local: i32 = 5\n    return c(local@ref)\n", "UnsatisfiedOriginRelation_Kd local@ref")]
    [InlineData("func use() -> i32\n    let x: i32 = 4\n    let r = x@ref\n    let start: ref/i32 during r = r\n    var c = func [var start] (n: ref/i32 during r) -> ref/i32 during r\n        let old = start\n        start = n\n        return old\n    if x > 0\n        let y: i32 = 5\n        c(y@ref)\n    let z = c(r)\n    return z@follow\n", "ComparisonLoanConflict_Kd let y: i32 = 5")]
    [InlineData("func use() -> i32\n    let x: i32 = 4\n    let r = x@ref\n    let start = r\n    var c = func [var start] (n: ref/i32 during r) -> ref/i32 during r\n        let old = start\n        start = n\n        return old\n    if x > 0\n        let y: i32 = 5\n        c(y@ref)\n    let z = c(r)\n    return z@follow\n", "ComparisonLoanConflict_Kd let y: i32 = 5")] // hp1
    [InlineData(SwapOmitted + "    if x@follow > 0\n        let local: i32 = 5\n        c(local@ref)\n    return c(x)\n", "ComparisonLoanConflict_Kd let local: i32 = 5|UnsatisfiedOriginRelation_Kd local@ref")]
    [InlineData(SwapOmitted + "    let r = c(x)\n    return c(r)\n", "")]
    public void AFixedInputIsNoPerCallInput(string body, string records)
    {
        var source = body + "public func main() => ()\n";
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal(records, string.Join("|", errors.Select(x => $"{x.Code} {(x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty)}")));
    }

    // G65: the original fixed-input reproductions now use ordinary retention and conflict diagnostics; an invalid row's conflict is at
    // the statement or initializer that accesses `z` (`conflict`, the MIR's span, H5).
    [Theory]
    [InlineData("func use(x: ref/i32, z: uniq/i32) -> i32\n    origin z outlives x\n    let c = func (b: uniq/i32 during x) -> uniq/i32 during x => b\n    let r = c(z)\n    r@follow = 1\n    return z@follow\n", true)]
    [InlineData("func use(x: ref/i32, z: uniq/i32) -> i32\n    origin z outlives x\n    func helper(b: uniq/i32 during x) -> uniq/i32 during x => b\n    let r = helper(z)\n    let view = z@follow@ref\n    r@follow = view@follow + 40\n    return view@follow\n", false, "z@follow@ref")]
    [InlineData("func use(z: uniq/i32, x: ref/i32) -> i32\n    origin z outlives x\n    func helper(h: uniq/(ref/i32 during x), b: ref/i32 during x) -> i32\n        h@follow = b\n        return 0\n    var holder: ref/i32 during x = x\n    helper(holder@uniq, z@follow@ref)\n    z@follow = 41\n    return holder@follow\n", false, "z@follow = 41")]
    public void FixedInputsPreserveTheirActualLoans(string body, bool valid, string conflict = "")
    {
        var source = body + "\npublic func main() => ()";
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        if (valid)
        {
            Assert.Empty(errors);
        }
        else
        {
            var error = Assert.Single(errors);
            Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), error.Code);
            Assert.Equal(conflict, source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        }
    }

    // SPEC 15.6.4 (H3b T30): G65's reproduction whose store through the Closure's capture `holder@uniq` keeps the direct Loan naming its
    // own target past layer 1. It is valid, but the MIR rejects it by the SPEC's letter with one record at `return holder@follow`'s
    // operand, not at the store. H5's (e) list (the owner, 2026-11-03, 「推奨どおり」, board O-1): PLAN G148 (2), GXS adopted with its
    // extension, restores the acceptance and moves the row back to FixedInputsPreserveTheirActualLoans as valid. Since the A5 landing the
    // storage end of holder also conflicts, a record added on a program rejected anyway (DECISIONS Q13), as in FixedOriginRetentionTest's
    // ClosureStoresOfTheActualArgumentAreRefusedPendingGxs.
    [Fact]
    public void AFixedInputStoredThroughACaptureIsRefusedPendingGxs()
    {
        var source = "func use(z: uniq/i32, x: ref/i32) -> i32\n    origin z outlives x\n    var holder: ref/i32 during x = x\n    var c = func [holder@uniq] (b: ref/i32 during x) -> i32\n        holder@follow = b\n        return 0\n    c(z@follow@ref)\n    return holder@follow\n" + "\npublic func main() => ()";
        var (end, at) = (MirTargetSide.At("var holder: ref/i32 during x = x").Resolve(source), MirTargetSide.At("return holder@follow", "holder@follow").Resolve(source));
        Assert.Equal(
            [(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), end.Start, end.Length), (nameof(DiagnosticCode.ComparisonLoanConflict_Kd), at.Start, at.Length)],
            DiagnosticCorpus.Check(source).Diagnostics.Select(static x => (x.Code, x.Span!.Value.Start, x.Span.Value.Length)));
    }

    // SPEC 15.6.4: a value call through a Function Type whose result is written over an input of the enclosing function binds as an
    // ordinary call with that fixed result, and a result returned through it keeps the caller's Loan.
    [Fact]
    public void AFixedResultKeepsItsLoans()
    {
        var c = MinimalEmissionTest.Analyze("func apply(x: ref/i32, f: ref/((i32) -> ref/i32 during x)) -> ref/i32 during x\n    return f(1)\n");
        Assert.True(c.Binding.Result.IsComplete && c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        c = MinimalEmissionTest.Analyze(Swap + "    return c(x)\nvar a: i32 = 3\nlet r = pass(a@ref)\na = 4\nrequire r@follow == 3 else => $abort(\"read\")");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Problems, x => x.Code.IsLoanConflict());
        Assert.DoesNotContain(c.Problems, x => x.Code == DiagnosticCode.Unsupported_Kd);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmFixedInputValueCallsAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(VerificationWorkloads.FixedInputValueCall);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmInputDependentValueCallsAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(VerificationWorkloads.InputDependentValueCall);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }
}
