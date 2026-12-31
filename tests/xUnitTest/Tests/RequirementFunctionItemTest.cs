// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class RequirementFunctionItemTest
{
    private const string RefiningPA = "contract PA: Addable<Self>\n    Self.(Addable<Self>).Output is Self\n";

    private const string Source = """
        struct Counter
            Self is Addable<i32>
            associate Output is i32
            public let value: i32 = 40
            public func added(self: ref/Self, right: ref/i32) -> i32 => self.value + right
            drop => ()
        func apply<F, T>(operation: ref/F, left: ref/T, right: ref/i32) -> i32
            F is Callable<(ref/T, ref/i32) -> i32>
            return operation(left, right)
        func use<T>(left: ref/T, right: ref/i32) -> i32
            T is Addable<i32> and Owned
            T.(Addable<i32>).Output is i32
            let operation = T.added
            let erased: (ref/T, ref/i32) -> i32 = operation
            require operation(left, right) == erased(left, right) else => $abort("erased")
            require apply(operation, left, right) == apply(T.added, left, right) else => $abort("callable")
            return operation(left, right)
        let value = Counter.init()
        require use(value, 2) == 42 and use(40, 2) == 42 else => $abort("requirement")
        require value.value == 40 else => $abort("noncopy")
        """;

    [Fact]
    public void StoredCallableAndErasedRequirementsUseTheirSelectedWitness()
        => ScalarEmissionTest.EmitFixture("RequirementItemArithmetic", Source, string.Empty);

    [Fact]
    public void NumericLeftAndUnaryItemsPreserveTheirArgumentOrderAndArity()
    {
        const string Program = """
            struct Offset
                Self is LeftSubtractable<i32> and Negatable
                associate LeftSubtractable<i32>.Output is i32
                associate Negatable.Output is i32
                public let value: i32 = 2
                public func subtractedFrom(left: ref/i32, self: ref/Self) -> i32 => left - self.value
                public func negated(self: ref/Self) -> i32 => -self.value
            func apply<F, T>(operation: ref/F, left: ref/i32, right: ref/T) -> i32
                F is Callable<(ref/i32, ref/T) -> i32>
                return operation(left, right)
            func negate<F, T>(operation: ref/F, value: ref/T) -> i32
                F is Callable<(ref/T) -> i32>
                return operation(value)
            func use<T>(value: ref/T)
                T is LeftSubtractable<i32> and Negatable and Owned
                T.(LeftSubtractable<i32>).Output is i32
                T.(Negatable).Output is i32
                let subtract = T.subtractedFrom
                let negative = T.negated
                let erased: (ref/i32, ref/T) -> i32 = subtract
                let erasedNegative: (ref/T) -> i32 = negative
                require subtract(44, value) == 42 and erased(44, value) == 42 else => $abort("order")
                require apply(subtract, 44, value) == 42 else => $abort("callable")
                require negative(value) == -2 and erasedNegative(value) == -2 else => $abort("unary")
                require negate(negative, value) == -2 else => $abort("unary callable")
            let value = Offset.init()
            use(value)
            """;
        ScalarEmissionTest.EmitFixture("RequirementItemLeftUnary", Program, string.Empty);
    }

    [Fact]
    public void NonArithmeticRequirementsUseTheSameItemRoute()
    {
        const string Program = "contract Readable\n    func read(self: ref/Self) -> i32\nstruct Value\n    Self is Readable\n    public func read(self: ref/Self) -> i32 => 42\nfunc read<T>(value: ref/T) -> i32\n    T is Readable\n    let operation = T.read\n    return operation(value)\nlet value = Value.init()\nrequire read(value) == 42 else => $abort(\"read\")";
        ScalarEmissionTest.EmitFixture("RequirementItemOrdinary", Program, string.Empty);
    }

    [Fact]
    public void BuiltinScalarAndCompositeComparisonsUseTheirExistingWitnesses()
    {
        const string Program = "func equal<T>(left: ref/T, right: ref/T) -> bool\n    T is Equatable\n    let operation = T.equals\n    return operation(left, right)\nfunc compare<T>(left: ref/T, right: ref/T) -> i32\n    T is Comparable and Owned\n    let operation: (ref/T, ref/T) -> i32 = T.compare\n    return operation(left, right)\nrequire equal(42, 42) and equal((), ()) else => $abort(\"scalar\")\nrequire equal(\"a\", \"a\") else => $abort(\"string\")\nrequire equal((1, \"a\"), (1, \"a\")) else => $abort(\"tuple\")\nrequire compare(1, 2) < 0 else => $abort(\"scalar order\")\nrequire compare(\"b\", \"a\") > 0 else => $abort(\"string order\")\nrequire compare((1, 2), (1, 3)) < 0 else => $abort(\"tuple order\")";
        ScalarEmissionTest.EmitFixture("RequirementItemComparison", Program, string.Empty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NumericItemChecksUseTheInvocationLocation(bool erased)
    {
        var program = "func add<T>(left: ref/T, right: ref/T) -> T\n    T is Addable<T> and Owned\n    T.(Addable<T>).Output is T\n    let operation" + (erased ? ": (ref/T, ref/T) -> T" : string.Empty) + " = T.added\n    return operation(left, right)\nlet value = add(2147483647, 1)";
        ScalarEmissionTest.EmitFixture("RequirementItemAbort" + erased, program, string.Empty, 1, "Hello.kimi:5:12: abort KIMI_E_INT_OVERFLOW: Integer overflow\n");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ConfinedUsesPublishedPremisesAndIsLostOnErasure(bool bounded, bool erased)
    {
        var c = MinimalEmissionTest.Analyze(ConfinedProgram(bounded, erased));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(bounded && !erased, c.Analysis.IsVerified);
        if (!bounded || erased)
        {
            Assert.Equal(DiagnosticCode.UnsatisfiedEffectBound_Kd, Assert.Single(c.Problems).Code);
        }
    }

    [Fact]
    public void ChangedPremisesRevokeTheStoredItemGuarantee()
    {
        var c = MinimalEmissionTest.Analyze(ConfinedProgram(true, false));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var donor = MinimalEmissionTest.Analyze(ConfinedProgram(false, false), "donor.kimi");
        var original = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), f => f.Name.ToString() == "use");
        var changed = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<FunctionKoto>(), f => f.Name.ToString() == "use");
        ParseTestHelper.Detach(changed, new CodeBlockKoto(changed.CodeContext));
        Assert.True(KotoHelper.Replace(original.Parent!, original, changed));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analyze().IsVerified);
        Assert.Equal(DiagnosticCode.UnsatisfiedEffectBound_Kd, Assert.Single(c.Problems).Code);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmItemSignaturesAndWitnessContextsReuseStorage()
    {
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid);
    }

    [Fact]
    public void ExpectedSignatureSelectsTheBoundContractBeforeErasure()
    {
        const string Program = "struct Value\n    Self is Addable<i32> and Addable<i64>\n    associate Addable<i32>.Output is i32\n    associate Addable<i64>.Output is i64\n    public func added(self: ref/Self, right: ref/i32) -> i32 => right + 40\n    public func added(self: ref/Self, right: ref/i64) -> i64 => right + 41\nfunc use<T>(value: ref/T) -> i32\n    T is Addable<i32> and Addable<i64> and Owned\n    T.(Addable<i32>).Output is i32\n    T.(Addable<i64>).Output is i64\n    let operation: (ref/T, ref/i32) -> i32 = T.added\n    return operation(value, 2)\nlet value = Value.init()\nrequire use(value) == 42 else => $abort(\"selected contract\")";
        ScalarEmissionTest.EmitFixture("RequirementItemSelection", Program, string.Empty);
    }

    [Fact]
    public void AmbiguousRequirementsRetainBothSignaturesInCliAndLsp()
    {
        const string Program = "func use<T>()\n    T is Addable<i32> and Addable<i64>\n    T.(Addable<i32>).Output is i32\n    T.(Addable<i64>).Output is i64\n    let operation = T.added\npublic func main() => ()";
        var check = DiagnosticCorpus.Check(Program);
        var record = Assert.Single(check.Diagnostics);
        Assert.Equal("AmbiguousBinding_Kd", record.Code);
        Assert.Contains(record.Related!, r => r.Label!.Contains("i32", StringComparison.Ordinal));
        Assert.Contains(record.Related!, r => r.Label!.Contains("i64", StringComparison.Ordinal));
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(new DiagnosticResult(check.Diagnostics, check.Sources), string.Empty);
        Assert.Contains("T.added", console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(check.Sources[record.Source].Path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(check, [identity], identity, related)[identity]);
            Assert.Equal(record.Code, sent.Code);
            Assert.Contains("i32", sent.Message, StringComparison.Ordinal);
            Assert.Contains("i64", sent.Message, StringComparison.Ordinal);
        }
    }

    // SPEC 23.1.2 (DECISIONS Q13 rule W), 7.3, 7.7.4, 10.1, 10.7: a requirement whose own parameter Type failed where it is written (8.3:
    // `Box<string>` with `T is i32` refuted, 5:34) is compared as written wherever a requirement Item is fitted or erased, since none of
    // those readers reads the requirement's signature verdict: the failed part is a wildcard of a function-group reference alone, which
    // reads its candidate's verdict. So the Item's records are as without the rule: no applicable requirement (rq1, 9:42), the valid
    // one selected beside the failed one (rq2), the erasure's mismatch (rq3, 10:39), and through a conforming instance (rq1c: the
    // implementation's own failed Type, 9:41, and 13:42), never an internal error. Each valid twin is accepted. A name that is not found gives the
    // parameter no Type at all, and the Item no signature: the reference and its call rest on the name's record (rq4, rq4call; PLAN G2428).
    [Theory]
    [InlineData("rq1", "contract Readable\n    func read(self: ref/Self, x: Box<string>) -> i32\n\nfunc host<T>(value: ref/T) -> i32\n    T is Readable and Owned\n    let operation: (ref/T, i32) -> i32 = T.read\n    return 0\n\npublic func main() => ()\n", "UnsatisfiedConstraint_Kd 5:34 | NoApplicableOverload_Kd 9:42")]
    [InlineData("rq1ok", "contract Readable\n    func read(self: ref/Self, x: i32) -> i32\n\nfunc host<T>(value: ref/T) -> i32\n    T is Readable and Owned\n    let operation: (ref/T, i32) -> i32 = T.read\n    return 0\n\npublic func main() => ()\n", "")]
    [InlineData("rq2", "contract Readable\n    func read(self: ref/Self, x: Box<string>) -> i32\ncontract Viewable\n    func read(self: ref/Self, x: i32) -> i32\n\nfunc host<T>(value: ref/T) -> i32\n    T is Readable and Viewable and Owned\n    let operation: (ref/T, i32) -> i32 = T.read\n    return 0\n\npublic func main() => ()\n", "UnsatisfiedConstraint_Kd 5:34")]
    [InlineData("rq2ok", "contract Readable\n    func read(self: ref/Self, x: bool) -> i32\ncontract Viewable\n    func read(self: ref/Self, x: i32) -> i32\n\nfunc host<T>(value: ref/T) -> i32\n    T is Readable and Viewable and Owned\n    let operation: (ref/T, i32) -> i32 = T.read\n    return 0\n\npublic func main() => ()\n", "")]
    [InlineData("rq3", "contract Readable\n    func read(self: ref/Self, x: Box<string>) -> i32\n\nfunc host<T>(value: ref/T) -> i32\n    T is Readable and Owned\n    let operation = T.read\n    let erased: (ref/T, i32) -> i32 = operation\n    return 0\n\npublic func main() => ()\n", "UnsatisfiedConstraint_Kd 5:34 | TypeMismatch_Kd 10:39")]
    [InlineData("rq3ok", "contract Readable\n    func read(self: ref/Self, x: i32) -> i32\n\nfunc host<T>(value: ref/T) -> i32\n    T is Readable and Owned\n    let operation = T.read\n    let erased: (ref/T, i32) -> i32 = operation\n    return 0\n\npublic func main() => ()\n", "")]
    [InlineData("rq1c", "contract Readable\n    func read(self: ref/Self, x: Box<string>) -> i32\n\nstruct Value\n    Self is Readable\n    public func read(self: ref/Self, x: Box<string>) -> i32 => 42\n\nfunc host<T>(value: ref/T) -> i32\n    T is Readable and Owned\n    let operation: (ref/T, i32) -> i32 = T.read\n    return operation(value, 1)\n\npublic func main()\n    let value = Value.init()\n    require host(value) == 42 else => $abort(\"read\")\n", "UnsatisfiedConstraint_Kd 5:34 | UnsatisfiedConstraint_Kd 9:41 | NoApplicableOverload_Kd 13:42")]
    [InlineData("rq4", "contract Readable\n    func read(self: ref/Self, x: Missing) -> i32\n\nfunc host<T>(value: ref/T) -> i32\n    T is Readable\n    let operation = T.read\n    return 0\n\npublic func main() => ()\n", "UnresolvedBinding_Kd 5:34")]
    [InlineData("rq4call", "contract Readable\n    func read(self: ref/Self, x: Missing) -> i32\n\nfunc host<T>(value: ref/T) -> i32\n    T is Readable\n    let operation = T.read\n    return operation(value, 1)\n\npublic func main() => ()\n", "UnresolvedBinding_Kd 5:34")]
    public void ARequirementsFailedPartIsComparedAsWritten(string id, string program, string records)
    {
        var located = DiagnosticCorpus.LocatedRecords("struct Box<T>\n    T is i32\n\n" + program);
        Assert.Equal((id, records), (id, string.Join(" | ", located.Select(static x => string.Join(' ', x.Split(' ').Take(2))))));
    }

    // SPEC 10.4, 10.5.3, 15.6.1, 15.3.7 (PLAN G379 (b)): an Origin part of a requirement's signature never decides whether it applies. Of two
    // members that fit S in structure neither is selected (req-two-i; req-two-arg-i, at an argument; req-two-F-i, at an `F`: each accepted
    // before, by the member whose Origins fit), one of another structure leaves the other (their valid twins), and the one that applies is
    // judged after its selection, by its erasure (req-one-i; req-region-i, req-region2-i over a region of the body, which its analysis judges:
    // NoApplicableOverload_Kd before) or, at an `F`, by its Callable proof (req-late-F-i, tr-req-i, the second with a region of the body inside T).
    [Theory]
    [InlineData("req-two-i", "contract A\n    func pick(x: ref/i32) -> ref/i32\ncontract B\n    func pick(x: ref/i32) -> ref{static}/i32\nfunc g<T>(v: ref/T) -> i32\n    T is A and B and Owned\n    let f: (ref/i32) -> ref{static}/i32 = T.pick\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 7:43")]
    [InlineData("req-two-v", "contract A\n    func pick(x: ref/i64) -> ref{static}/i32\ncontract B\n    func pick(x: ref/i32) -> ref{static}/i32\nfunc g<T>(v: ref/T) -> i32\n    T is A and B and Owned\n    let f: (ref/i32) -> ref{static}/i32 = T.pick\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("req-two-arg-i", "contract A\n    func pick(x: ref/i32) -> ref/i32\ncontract B\n    func pick(x: ref/i32) -> ref{static}/i32\nfunc use(f: (ref/i32) -> ref{static}/i32) -> i32 => 0\nfunc g<T>(v: ref/T) -> i32\n    T is A and B and Owned\n    return use(T.pick)\npublic func main() => ()\n", "AmbiguousBinding_Kd 8:16")]
    [InlineData("req-two-arg-v", "contract A\n    func pick(x: ref/i64) -> ref{static}/i32\ncontract B\n    func pick(x: ref/i32) -> ref{static}/i32\nfunc use(f: (ref/i32) -> ref{static}/i32) -> i32 => 0\nfunc g<T>(v: ref/T) -> i32\n    T is A and B and Owned\n    return use(T.pick)\npublic func main() => ()\n", "")]
    [InlineData("req-two-F-i", "contract A\n    func pick(x: ref{static}/i32) -> i32\ncontract B\n    func pick(x: ref/i32) -> i32\nfunc apply<F>(f: F) -> i32\n    F is Callable<(ref/i32) -> i32>\n    return 0\nfunc g<T>(v: ref/T) -> i32\n    T is A and B and Owned\n    return apply(T.pick)\npublic func main() => ()\n", "AmbiguousBinding_Kd 10:18")]
    [InlineData("req-two-F-v", "contract A\n    func pick(x: ref/i64) -> i32\ncontract B\n    func pick(x: ref/i32) -> i32\nfunc apply<F>(f: F) -> i32\n    F is Callable<(ref/i32) -> i32>\n    return 0\nfunc g<T>(v: ref/T) -> i32\n    T is A and B and Owned\n    return apply(T.pick)\npublic func main() => ()\n", "")]
    [InlineData("req-one-i", "contract A\n    func pick(x: ref/i32) -> ref/i32\nfunc g<T>(v: ref/T) -> i32\n    T is A and Owned\n    let f: (ref/i32) -> ref{static}/i32 = T.pick\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 5:43")]
    [InlineData("req-one-v", "contract B\n    func pick(x: ref/i32) -> ref{static}/i32\nfunc g<T>(v: ref/T) -> i32\n    T is B and Owned\n    let f: (ref/i32) -> ref{static}/i32 = T.pick\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("req-region-i", "contract A\n    func pick(x: ref/i32) -> ref/i32\nfunc g<T>(v: ref/T, p: ref/i32) -> i32\n    T is A and Owned\n    var b = p\n    let f: (ref{b}/i32) -> ref{static}/i32 = T.pick\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 6:46")]
    [InlineData("req-region-v", "contract A\n    func pick(x: ref/i32) -> ref/i32\nfunc g<T>(v: ref/T, p: ref/i32) -> i32\n    T is A and Owned\n    var b = p\n    let f: (ref{b}/i32) -> ref{b}/i32 = T.pick\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("req-region2-i", "contract A\n    func pick(x: ref/i32) -> ref/i32\nfunc g<T>(v: ref/T, p: ref/i32, q: ref/i32) -> i32\n    T is A and Owned\n    var b = p\n    b = q\n    let f: (ref{b}/i32) -> ref{p}/i32 = T.pick\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 7:41")]
    [InlineData("req-region2-v", "contract A\n    func pick(x: ref/i32) -> ref/i32\nfunc g<T>(v: ref/T, p: ref/i32, q: ref/i32) -> i32\n    T is A and Owned\n    var b = p\n    b = q\n    let f: (ref{p}/i32) -> ref{b}/i32 = T.pick\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("req-late-F-i", "contract A\n    func pick(x: ref/i64) -> i32\ncontract B\n    func pick(x: ref{static}/i32) -> i32\nfunc apply<F>(f: F) -> i32\n    F is Callable<(ref/i32) -> i32>\n    return 0\nfunc g<T>(v: ref/T) -> i32\n    T is A and B and Owned\n    return apply(T.pick)\npublic func main() => ()\n", "UnprovenConstraint_Kd 10:18")]
    [InlineData("tr-req-i", "contract A\n    func pick(x: ref/i64) -> i32\ncontract B\n    func pick(x: ref{static}/i32) -> i32\nfunc apply<F, T>(f: F, x: T) -> i32\n    F is Callable<(T) -> i32>\n    return 0\nfunc g<T>(v: ref/T) -> i32\n    T is A and B and Owned\n    let n: i32 = 1\n    return apply(T.pick, n@ref)\npublic func main() => ()\n", "UnprovenConstraint_Kd 11:18")]
    [InlineData("tr-req-v", "contract A\n    func pick(x: ref/i64) -> i32\ncontract B\n    func pick(x: ref/i32) -> i32\nfunc apply<F, T>(f: F, x: T) -> i32\n    F is Callable<(T) -> i32>\n    return 0\nfunc g<T>(v: ref/T) -> i32\n    T is A and B and Owned\n    let n: i32 = 1\n    return apply(T.pick, n@ref)\npublic func main() => ()\n", "")]
    public void ARequirementsOriginNeverDecidesASelection(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 8.4.3, 8.9, 8.9.2, 8.6.4, 10.5 (PLAN G1804; DECISIONS R7-M30): conformance to a refining Contract entails each ancestor with Self
    // the conforming Type, and paths to one ancestor declaration with equal bindings give one requirement, so `T.added` under `T is PA`
    // (`contract PA: Addable<Self>`) is `Addable<T>`'s one `added`, at any depth (b1-deep), with or without an Output clause (b1-noout).
    // A descendant's table, which keys the inherited `added` as `Addable<Self>`, gives no second candidate (each was AmbiguousBinding_Kd
    // with two). One declaration under two bindings (b1-args-i) and two declarations of one name (b1-other-i) stay two candidates, so a
    // reference without an expected call signature is ambiguous among two, as its primary label counts (each had a third, the descendant's key).
    // PrimitiveInteger refines `Addable<Self>` (SPEC 8.7.4), so under `T is PrimitiveInteger` alone `T.added` is that row's one `added` (s1-fn).
    [Theory]
    [InlineData("s1-fn", "func sumPair<T>(left: ref/T, right: ref/T) -> T\n    T is PrimitiveInteger\n    let add = T.added\n    return add(left, right)\n", "", "")]
    [InlineData("s1-fn-pi", "contract PI: Copy, Owned, Addable<Self>, Subtractable<Self>, Multipliable<Self>, Dividable<Self>, RemainderProvider<Self>\n    Self.(Addable<Self>).Output is Self\n    Self.(Subtractable<Self>).Output is Self\n    Self.(Multipliable<Self>).Output is Self\n    Self.(Dividable<Self>).Output is Self\n    Self.(RemainderProvider<Self>).Output is Self\nfunc sumPair<T>(left: ref/T, right: ref/T) -> T\n    T is PI\n    let add = T.added\n    return add(left, right)\n", "", "")]
    [InlineData("b1-deep", RefiningPA + "contract PB: PA\nfunc sumPair<T>(left: ref/T, right: ref/T) -> T\n    T is PB\n    let add = T.added\n    return add(left, right)\n", "", "")]
    [InlineData("b1-noout", "contract PA: Addable<Self>\nfunc pick<T>(left: ref/T, right: ref/T)\n    T is PA\n    let add = T.added\n    ()\n", "", "")]
    [InlineData("b1-args-i", RefiningPA + "func sumPair<T>(left: ref/T, right: ref/T) -> T\n    T is PA\n    T is Addable<i32>\n    T.(Addable<i32>).Output is T\n    let add = T.added\n    return add(left, right)\n", "AmbiguousBinding_Kd 7:15 T.added, added: callable signature (ref/T, ref/T) -> T.Output, added: callable signature (ref/T, ref/i32) -> T.Output", "no unique best candidate among 2 candidates")]
    [InlineData("b1-other-i", RefiningPA + "contract Other\n    func added(self: ref/Self, right: ref/Self) -> Self\nfunc sumPair<T>(left: ref/T, right: ref/T) -> T\n    T is PA\n    T is Other\n    let add = T.added\n    return add(left, right)\n", "AmbiguousBinding_Kd 8:15 T.added, added: callable signature (ref/T, ref/T) -> T, added: callable signature (ref/T, ref/T) -> T.Output", "no unique best candidate among 2 candidates")]
    public void ARequirementReachedThroughRefiningPathsIsOneCandidate(string id, string program, string records, string labels)
    {
        var source = program + "public func main() => ()\n";
        var located = string.Join(" | ", DiagnosticCorpus.LocatedRecords(source));
        Assert.Equal((id, records, labels), (id, located, string.Join(" | ", DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Label))));
    }

    // SPEC 7.3, 10.5 (PLAN G244; DECISIONS BU-34): Binding.ItemComponent's layout. A requirement Item holds no own Type argument and its
    // Components are its Self and Contract reference only; a generic requirement's Item, explicit or not, is a located Unsupported_Kd, so no
    // requirement Item holds a pair slot's argument.
    [Fact]
    public void ARequirementItemHoldsItsSelfAndContractReferenceOnly()
    {
        const string Program = "contract Getter\n    func read(self: ref/Self) -> i32\n    func get<s/U>(self: ref/Self, value: s/U) -> s/U\nfunc use<T>(value: ref/T) -> i32\n    T is Getter\n    let explicit = T.get<raw/i32>\n    let unfixed = T.get\n    let operation = T.read\n    return operation(value)\npublic func main() => ()";
        var c = MinimalEmissionTest.Analyze(Program);
        var item = KotoTree.Walk(c.Kotonoha.RootKoto).Select(static x => x.TypeOf()).First(static x => x is { Kind: BoundTypeKind.FunctionItem })!;
        var function = (FunctionKoto)item.Symbol!.Declaration;
        Assert.Equal(("read", 0), (function.Name.ToString(), Binding.ItemComponent(function, function.GenericArguments.Count)));
        Assert.Equal(["T", "Getter"], item.Components.Select(Binding.DiagnosticTypeName));
        Assert.Equal(
            [(DiagnosticCode.Unsupported_Kd, "T.get<raw/i32>"), (DiagnosticCode.Unsupported_Kd, "T.get")],
            c.Binding.Issues.Select(static x => (x.Code, x.Node.ToString())));
    }

    private static string ConfinedProgram(bool bounded, bool erased)
        => "contract ConfinedAdd<E>: Addable<E>\n    effect (Addable<E>).added confined\nfunc accept<F, T>(operation: ref/F)\n    F is Callable<(ref/T, ref/T) -> T>\n        effect confined\n    ()\nfunc use<T>()\n    T is " + (bounded ? "ConfinedAdd<T>" : "Addable<T>") + "\n" +
            "    T is Owned\n    T.(Addable<T>).Output is T\n    let operation" + (erased ? ": (ref/T, ref/T) -> T" : string.Empty) + " = T.added\n    accept(operation)\npublic func main() => ()";
}
