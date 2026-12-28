// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class AggregateArgumentInferenceTest
{
    [Theory]
    [InlineData("func use(value: (u8, bool)) => ()\nuse((255, true))")]
    [InlineData("func use(value: ([1 of u8], bool)) => ()\nuse(([255], true))")]
    [InlineData("func use<T>(value: (T, bool), evidence: T) => ()\nlet n: u8 = 2\nuse((255, true), n)")]
    [InlineData("func use<T>(value: [1 of (T, bool)]) => ()\nlet n: u8 = 2\nuse([(n, true)])")]
    [InlineData("func use<length N, T>(value: ([N of T], bool)) => ()\nlet n: u8 = 2\nuse(([255, n], true))")]
    [InlineData("func use<T>(value: (T, T)) => ()\nlet n: u8 = 2\nuse((255, n))")]
    [InlineData("func use<T>(value: (T, T)) => ()\nlet n: u8 = 2\nuse((n, 255))")]
    [InlineData("func use<T>(first: T, second: T) => ()\nlet n: u8 = 2\nuse((255, true), (n, true))")]
    [InlineData("func use<T>(first: T, second: T) => ()\nlet n: u8 = 2\nuse((n, true), (255, true))")]
    [InlineData("func use<length N, T>(value: ([N of T], bool)) => ()\nuse<0, u8>(([], true))")]
    [InlineData("func use(value: (ref{origin a}/i32, bool)) => ()\nfunc forward(x: ref{origin b}/i32) => use((x, true))")]
    [InlineData("func use(value: [1 of (ref{origin a}/i32, bool)]) => ()\nfunc forward(x: ref{origin b}/i32) => use([(x, true)])")]
    public void CollectsStructuralEvidenceBeforeDefaulting(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.NotNull(Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>()).CallOf());
    }

    [Theory]
    [InlineData("func use(value: (i32, bool)) => ()\nfunc use(value: (i64, bool)) => ()\nuse((1, true))")]
    [InlineData("func use(value: (i64, bool)) => ()\nfunc use(value: (i32, bool)) => ()\nuse((1, true))")]
    public void LiteralDefaultsCannotSelectAnAggregateOverload(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(BindingRequirement.Ambiguous, call.FailureOf());
        Assert.Null(call.CallOf());
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("func use<T>(value: T) => ()\nuse((1, true))")]
    [InlineData("func use<T>(value: T) => ()\nuse(((1, true), (2.0,)))")]
    [InlineData("func use(value: ref/(i32, bool)) => ()\nuse((1, true))")]
    [InlineData("func use<T>(value: ref/T) => ()\nuse((1, true))")]
    [InlineData("func use(value: ()) => ()\nuse(())")]
    [InlineData("func use(value: (u8, bool)) => ()\nuse((1 + 2, true))")] // SPEC 12.3: a literal-only element fits u8.
    public void PreservesIndependentTupleInferenceAndTemporaryBorrows(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("func use(value: (u8, bool)) => ()\nuse((256, true))")]
    [InlineData("func use(value: (u8, bool)) => ()\nuse((-1, true))")]
    [InlineData("func use(value: (u8, bool)) => ()\nlet n: i32 = 1\nuse((n, true))")]
    [InlineData("func use(value: ([1 of u8], bool)) => ()\nuse(([1, 2], true))")]
    [InlineData("func use<length N>(value: ([N of i32], [N of i32])) => ()\nuse(([1], [1, 2]))")]
    [InlineData("func use(value: (i32, bool)) => ()\nuse((1, true, 2))")]
    [InlineData("func use(value: uniq/(i32, bool)) => ()\nuse((1, true))")]
    public void RejectsInvalidAggregateCandidates(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(BindingRequirement.NoApplicableCandidate, call.FailureOf());
        Assert.Null(call.CallOf());
        Assert.False(c.Generate(TextWriter.Null));
    }

    // SPEC 10.5.1, 10.2, 10.8: an element of a Tuple or array literal argument is a parameter position: a nested call that waits for the
    // decided Type, a value read, an erased function item or Closure, a written header as evidence, an anonymous function completed with
    // the decided Type or with its F's signature, and a reference that needs S.
    [Theory]
    [InlineData("func identity<T>(value: T) -> T => value@move\nfunc g(x: (i64, i64)) => ()\nlet a: i64 = 2\ng((identity(1), a))")]
    [InlineData("func identity<T>(value: T) -> T => value@move\nfunc ga(x: [2 of i64]) => ()\nlet a: i64 = 2\nga([identity(1), a])")]
    [InlineData("func identity<T>(value: T) -> T => value@move\nfunc makeValue() -> i64 => 1\nfunc pair<T>(first: T, rest: (T, T)) -> () => ()\npair(1, (makeValue(), identity(2)))")]
    [InlineData("func g(x: (i64, i64)) => ()\nlet a: i64 = 2\nlet b: i64 = 3\nlet r = b@ref\ng((r, a))")]
    [InlineData("func dbl(v: i64) -> i64 => v * 2\nfunc gf(x: (i64, (i64) -> i64)) => ()\nlet a: i64 = 2\ngf((a, dbl))")]
    [InlineData("func gf(x: (i64, (i64) -> i64)) => ()\nlet a: i64 = 2\nlet cl = func (v: i64) -> i64 => v\ngf((a, cl))")]
    [InlineData("func pair<T>(first: T, rest: (T, (T) -> T)) => ()\nlet a: i64 = 2\npair(1, (a, func (v: i64) -> i64 => v))")]
    [InlineData("func gf(x: (i64, (i64) -> i64)) => ()\nlet a: i64 = 2\ngf((a, func (v) => v))")]
    [InlineData("func gg<T>(x: (T, (T) -> T)) => ()\nlet a: i64 = 2\ngg((a, func (v) => v))")]
    [InlineData("func foo<F>(x: (i64, F)) -> ()\n    F is Callable<(i64) -> i64>\n    return\nlet a: i64 = 2\nfoo((a, func (v) => v))")]
    [InlineData("func identity<T>(value: T) -> T => value@move\nfunc gf(x: (i64, (i64) -> i64)) => ()\nlet a: i64 = 2\ngf((a, identity))")]
    public void ElementsArePositionsOfTheirParameter(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    // SPEC 10.8, 10.5.1: an element's evidence and fit are its position's: a written header that disagrees with the other evidence, and
    // a nested call that is typed on its own and does not fit, leave no applicable candidate.
    [Theory]
    [InlineData("func pair<T>(first: T, rest: (T, (T) -> T)) => ()\nlet a: i64 = 2\npair(1, (a, func (v: i32) -> i32 => v))", "pair")]
    [InlineData("func identity<T>(value: T) -> T => value@move\nfunc g(x: (i64, i64)) => ()\nlet a: i64 = 2\ng((identity(true), a))", "g")]
    public void ElementsRejectWhatTheirPositionRejects(string source, string callee)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), x => x.Method!.ToString() == callee);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(BindingRequirement.NoApplicableCandidate, call.FailureOf());
    }

    [Theory]
    [InlineData("Byte", "func use(value: (u8, bool)) -> u8 => value.0\nif use((255, true)) == 255 => Console.writeLine(\"ok\")")]
    [InlineData("Nested", "func use(value: ([1 of u8], (bool, string))) => Console.writeLine(value.1.1)\nuse(([255], (true, \"ok\")))")]
    [InlineData("Range", "func use(value: (i8, bool)) => Console.writeLine(\"wrong\")\nfunc use(value: (u8, bool)) => Console.writeLine(\"ok\")\nuse((255, true))")]
    [InlineData("Borrow", "func use(value: ref/(u8, bool)) -> u8 => value.0\nif use((255, true)) == 255 => Console.writeLine(\"ok\")")]
    [InlineData("Float", "func use(value: (f32, bool)) -> f32 => value.0\nif use((1.5, true)) == 1.5 => Console.writeLine(\"ok\")")]
    public void EmitsCandidateFittedTuples(string name, string source)
        => ScalarEmissionTest.EmitFixture("AggregateArgument" + name, source, "ok\n");

    [Fact]
    public void AcquiresNamedArgumentsAndTupleElementsInSourceOrder()
        => ScalarEmissionTest.EmitFixture("AggregateArgumentOrder", "func mark(label: string) -> u8\n    Console.writeLine(label)\n    return 1\nfunc use(first: (u8, u8), second: (u8, u8)) => Console.writeLine(\"body\")\nuse(second: (mark(\"one\"), mark(\"two\")), first: (mark(\"three\"), 255))", "one\ntwo\nthree\nbody\n");

    [Fact]
    public void SelectedOwnedTupleHasOneCleanupResponsibility()
    {
        const string Source = "func use(value: (u8, string)) => ()\nfunc use(value: (i8, string)) => ()\nuse((255, \"owned\"))";
        var ir = ScalarEmissionTest.EmitFixture("AggregateArgumentCleanup", Source, string.Empty);
        StringEmissionTest.WriteAuditedFixture("AggregateArgumentCleanup", ir, string.Empty, "owned=1", order: [0]);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmAggregateCandidateInferenceAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("func use<length N, T>(value: ([N of T], bool)) => ()\nlet n: u8 = 2\nuse(([255, n], true))");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Aggregate argument inference failed.");
            }
        }));
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("func identity<T>(value: T) -> T => value@move\nfunc g(x: (i64, i64)) => ()\nlet a: i64 = 2\ng((identity(1), a))")]
    [InlineData("func gg<T>(x: (T, (T) -> T)) => ()\nlet a: i64 = 2\ngg((a, func (v) => v))")]
    public void WarmElementPositionBindingAllocatesNothing(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Bind().IsComplete);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid);
    }

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records), the verdict from SPEC. A marker other
    // than guard names the unit or PLAN row that the row came with; an Explicit row is Explicit until its PLAN row closes and its unit removes the marker.
    [Theory]
    // SPEC 12, 10.2, 4.3.1 (PLAN G361): each element fits the expected element Type on its own, so the record is the misfitting element's, whatever
    // precedes it.
    [InlineData("E3", "q12", "func k(x: i32, y: i64) -> i32\n    let a: Array<i64> = [\n        x,\n        y\n    ]\n    return 0\n", "TypeMismatch_Kd: x,")]
    [InlineData("E3", "q12f", "func k(x: i32, y: i64) -> i32\n    let a: [2 of i64] = [\n        x,\n        y\n    ]\n    return 0\n", "TypeMismatch_Kd: x,")]
    [InlineData("guard", "q12r", "func k(x: i32, y: i64) -> i32\n    let a: Array<i64> = [\n        y,\n        x\n    ]\n    return 0\n", "TypeMismatch_Kd: x")]
    [InlineData("E3", "q12two", "func k(x: i32, y: i64) -> i32\n    let a: Array<i64> = [\n        x,\n        y,\n        x\n    ]\n    return 0\n", "TypeMismatch_Kd: x, | TypeMismatch_Kd: x")]
    [InlineData("guard", "q12ok", "func k(y: i64) -> i32\n    let a: Array<i64> = [\n        1,\n        y\n    ]\n    return 0\n", "")]
    // SPEC 10.2, 4.3.1: each element is checked on the Type its adaptation at the element Type gave: a read of a reference, and the
    // Origins a local's omitted ones are inferred from (15.3.6), which the elements keep.
    [InlineData("guard", "g361g1", "func k(n: ref/i32) -> i32\n    let a: Array<i32> = [\n        n,\n        1\n    ]\n    return 0\n", "")]
    [InlineData("guard", "g361g2", "func k(p: ref/i32, q: ref/i32) -> i32\n    let a: Array<ref/i32> = [\n        p,\n        q\n    ]\n    return 0\n", "")]
    // SPEC 7.7.4, 15.2.3: at a common Function element Type a Function Item is erased; a Closure whose environment is not Owned is the
    // erasure's Owned record and one whose signature does not fit its Type mismatch, each recorded once at the element.
    [InlineData("guard", "e1fi", "func one() -> i32 => 1\nfunc two() -> i32 => 2\nfunc k() -> i32\n    let a: Array<() -> i32> = [\n        one,\n        two\n    ]\n    return 0\n", "")]
    [InlineData("guard", "e1ow", "func k() -> i32\n    let n = 7\n    let a: Array<() -> i32> = [\n        func [n@ref] () => n + 1\n    ]\n    return 0\n", "UnsatisfiedConstraint_Kd: func [n@ref] () => n + 1")]
    [InlineData("guard", "e1ar", "func k() -> i32\n    let a: Array<() -> i32> = [\n        func (x: i32) -> i32 => x\n    ]\n    return 0\n", "TypeMismatch_Kd: func (x: i32) -> i32 => x")]
    [InlineData("E3", "e1ac", "func k() -> i32\n    let c = func (x: i32) -> i32 => x\n    let a: Array<() -> i32> = [\n        c@move\n    ]\n    return 0\n", "TypeMismatch_Kd: c@move")]
    public void AnElementsMisfitIsRecordedAtThatElement(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);
}
