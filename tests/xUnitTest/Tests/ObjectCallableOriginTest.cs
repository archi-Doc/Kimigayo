// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class ObjectCallableOriginTest
{
    // SPEC 15.6.4, 15.8.2: `apply`'s result is `{value}`, so it carries the Loan of `n` alone.
    [Theory]
    [InlineData("ref")]
    [InlineData("uniq")]
    [InlineData("objref")]
    [InlineData("objuniq")]
    public void BorrowSignaturesSharePerCallOriginInstantiation(string mode)
    {
        var source = Program(mode, "{value}");
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("ObjectCallableOrigin" + mode, source, string.Empty);
    }

    // SPEC 15.6, 3.6 (DECISIONS Q34, superseding R4-M154): where its result names the meet of `f` and `value`, the result has the Loans of both,
    // so `direct` keeps the Loan on the Function Item temporary `identity`, which ends with its statement. `erased` is a local of the whole body and
    // adds no record. The omission over the two lenders is an error since Q-1848 (15.4.3 (2)).
    [Theory]
    [InlineData("ref")]
    [InlineData("uniq")]
    [InlineData("objref")]
    [InlineData("objuniq")]
    public void AResultAtTheMeetKeepsTheBorrowedCalleesTemporary(string mode)
    {
        var c = MinimalEmissionTest.Analyze(Program(mode, "{f and value}"));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        MirTargetSide.Check(c, (DiagnosticCode.ComparisonLoanConflict_Kd, MirTargetSide.At("apply(identity, n@", "identity")));
    }

    // SPEC 7.3, 7.7.3, 13.5.5: a direct call through an object handle or view, or of its written payload follow, acquires the
    // complete payload through the same checked borrow as h@follow@ref (Shared) or h@follow@uniq (Exclusive).
    [Theory]
    [InlineData("RcItem", "func seven() -> i32 => 7\nlet h = seven@rc\nrequire h() == 7 else => $abort(\"item\")")]
    [InlineData("RcClosure", "let h = (func [] () -> i32 => 7)@rc\nrequire h() == 7 and (h)() == 7 else => $abort(\"closure\")")]
    [InlineData("RcCapture", "let n: i32 = 4\nlet h = (func [n] () -> i32 => n + 1)@rc\nlet other = h@clone\nrequire h() == 5 and other() == 5 else => $abort(\"capture\")")]
    [InlineData("ArcCommon", "let n: i32 = 4\nlet f: () -> i32 = func [n] () -> i32 => n + 5\nlet h = f@move@arc\nrequire h() == 9 else => $abort(\"common\")")]
    [InlineData("ObjrefParameter", "func call(v: objref/(() -> i32)) -> i32 => v()\nlet f: () -> i32 = func [] () -> i32 => 9\nlet h = f@move@rc\nlet g: () -> i32 = func [] () -> i32 => 9\nlet a = g@move@arc\nrequire call(h@objref) == 9 and call(a@objref) == 9 else => $abort(\"objref\")")]
    [InlineData("ObjrefLocal", "let n: i32 = 7\nlet h = (func [n] () -> i32 => n)@arc\nlet v = h@objref\nrequire v() == 7 else => $abort(\"view\")")]
    [InlineData("ObjExclusive", "let count = 0\nvar next = func [var count] () -> i32\n    count += 1\n    return count\nvar h = next@move@obj\nlet a = h()\nrequire a == 1 and h() == 2 else => $abort(\"exclusive\")")]
    [InlineData("ObjuniqExclusive", "let count = 0\nvar next = func [var count] () -> i32\n    count += 1\n    return count\nvar h = next@move@obj\nlet u = h@objuniq\nlet a = u()\nrequire a == 1 and u() == 2 else => $abort(\"objuniq\")")]
    [InlineData("ObjuniqView", "let count = 0\nvar next = func [var count] () -> i32\n    count += 1\n    return count\nvar h = next@move@obj\nlet a = (h@objuniq)()\nrequire a == 1 and (h@objuniq)() == 2 else => $abort(\"objuniq view\")")]
    [InlineData("ObjrefView", "let n: i32 = 7\nlet h = (func [n] () -> i32 => n)@rc\nrequire (h@objref)() == 7 else => $abort(\"objref view\")")]
    [InlineData("Field", "struct Holder\n    public var callback: rc/(() -> i32)\n    public init(callback: rc/(() -> i32)) => self.callback = callback@move\nlet n: i32 = 4\nlet f: () -> i32 = func [n] () -> i32 => n + 3\nlet holder = Holder.init(f@move@rc)\nrequire holder.callback() == 7 else => $abort(\"field\")")]
    [InlineData("WrittenFollow", "let n: i32 = 4\nlet f: () -> i32 = func [n] () -> i32 => n + 5\nlet g = f@move@arc\nlet h = (func [n] () -> i32 => n + 1)@rc\nlet count = 0\nvar next = func [var count] () -> i32\n    count += 1\n    return count\nvar o = next@move@obj\nlet first = o@follow()\nrequire g@follow() == 9 and h@follow() == 5 and first == 1 and o@follow() == 2 else => $abort(\"follow\")")]
    [InlineData("GenericSealed", "func call<F>(v: objref/F) -> i32\n    F is Callable<() -> i32> and ObjectPayload and Sealed\n    return v()\nlet n: i32 = 4\nlet h = (func [n] () -> i32 => n + 3)@rc\nlet f: () -> i32 = func [n] () -> i32 => n + 5\nlet g = f@move@arc\nrequire call(h@objref) == 7 and call(g@objref) == 9 else => $abort(\"generic\")")]
    [InlineData("UnsealedShared", "func call<F>(v: objref/F) -> i32\n    F is Callable<() -> i32> and ObjectPayload\n    return v()\nlet n: i32 = 4\nlet h = (func [n] () -> i32 => n + 3)@rc\nrequire call(h@objref) == 7 else => $abort(\"unsealed\")")]
    [InlineData("GenericUniqObjuniq", "func call<F>(v: objuniq/F) -> i32\n    F is Callable<uniq, () -> i32> and ObjectPayload and Sealed\n    return v()\nlet count = 0\nvar next = func [var count] () -> i32\n    count += 1\n    return count\nvar h = next@move@obj\nrequire call(h@objuniq) == 1 and call(h@objuniq) == 2 else => $abort(\"generic uniq\")")]
    [InlineData("CapturedHandle", "let n: i32 = 4\nlet h = (func [n] () -> i32 => n + 3)@rc\nlet outer = func [h@move] () -> i32 => h() + 1\nrequire outer() == 8 and outer() == 8 else => $abort(\"captured\")")]
    [InlineData("TemporaryCallees", "let n: i32 = 4\nfunc seven() -> i32 => 7\nlet count = 0\nvar next = func [var count] () -> i32\n    count += 1\n    return count\nrequire (func [n] () -> i32 => n + 3)@rc() == 7 and seven@rc() == 7 and ((func [n] () -> i32 => n + 1)@rc@follow@ref)() == 5 and next@move@obj@follow() == 1 else => $abort(\"callee\")")]
    [InlineData("GroupedFollow", "let n: i32 = 4\nlet f: () -> i32 = func [n] () -> i32 => n + 5\nlet g = f@move@arc\nlet h = (func [n] () -> i32 => n + 1)@rc\nlet count = 0\nvar next = func [var count] () -> i32\n    count += 1\n    return count\nvar o = next@move@obj\nlet first = (o@follow)()\nrequire (g@follow)() == 9 and ((g@follow))() == 9 and (h@follow)() == 5 and first == 1 and ((o@follow))() == 2 else => $abort(\"group\")")]
    public void CallablePayloadsCallThroughObjectCallees(string name, string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("ObjectCallablePayload" + name, source, string.Empty);
    }

    // SPEC 13.5.3, 15.6.2: a written `@follow` in a group is the callee that it is without the group: the call reads the handle after its arguments.
    [Theory]
    [InlineData("func f(g: obj/((i32) -> i32)) -> i32\n    return {0}(eat(g@move))\n", "ComparisonLoanConflict_Kd: return {0}(eat(g@move))")]
    [InlineData("func f(g: obj/((i32) -> i32)) -> i32\n    let h = g@move\n    return {0}(1)\n", "MovedPlace_Kd: return {0}(1)")]
    public void AGroupedPayloadCalleeIsJudgedAsItIsWithoutTheGroup(string body, string record)
    {
        foreach (var callee in new[] { "g@follow", "(g@follow)", "((g@follow))" })
        {
            var source = "func eat(g: obj/((i32) -> i32)) -> i32 => 1\n" + body.Replace("{0}", callee, StringComparison.Ordinal) + "public func main() => ()\n";
            CompilationTestHelper.AssertRecordsAtLines(callee, source, record.Replace("{0}", callee, StringComparison.Ordinal));
        }
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmPayloadCallPlansAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("let n: i32 = 4\nlet h = (func [n] () -> i32 => n + 1)@rc\nlet v = h@objref\nrequire h() == 5 and v() == 5 and h@follow() == 5 else => $abort(\"call\")");
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        bool verified = true, written = true, bound = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => verified &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => written &= c.Generate(TextWriter.Null)));
        Assert.Equal(0, AllocationMeasurement.Measure(() => bound &= c.Bind().IsComplete));
        Assert.Equal((true, true, true), (verified, written, bound));
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("objref")]
    [InlineData("objuniq")]
    public void WarmContractAndCallChecksReuseStorage(string mode)
    {
        var c = MinimalEmissionTest.Analyze(Program(mode, "{value}"));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
    }

    // `result` states the Origin of apply's result, or nothing where it is omitted.
    private static string Program(string mode, string result)
        => "func identity(value: " + mode + "/i32) -> " + mode + "/i32 => value\nfunc apply<F>(f: ref/F, value: " + mode + "/i32) -> " + mode + result + "/i32\n    F is Callable<(" + mode + "/i32) -> " + mode + "/i32>\n    return f(value)\nvar n = 3" + (mode.StartsWith("obj", StringComparison.Ordinal) ? "@obj" : string.Empty) + "\nlet direct = apply(identity, n@" + mode + ")\nrequire direct@follow == 3 else => $abort(\"item\")\nlet erased: (" + mode + "/i32) -> " + mode + "/i32 = identity\nlet indirect = erased(n@" + mode + ")\nrequire indirect@follow == 3 else => $abort(\"erased\")";
}
