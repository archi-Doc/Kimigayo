// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 7.7.2, 7.7.3, 8.14, 8.15: a bare capture entry of a pair binding whose every admitted case Copies or Reborrows binds as a
// bare entry, which each Semantics case acquires as the binding's case Type does; a case without a plan is the entry's own
// TransferRequired_Kd naming that case; a bare use that Reborrows in some case makes the closure's receiver Exclusive.
public sealed class ConditionalCaptureTest
{
    // A struct whose method takes an exclusive receiver (ClosureEnvironmentOriginTest reads it too).
    internal const string NodeMe = "struct Node\n    public var n: i32\n    public init(n: i32) => self.n = n\n" +
        "    public func me(self: uniq/Self) -> uniq/i32 during self => self.n@uniq\n";

    private const string Main = "public func main() -> ()\n    var n: i32 = 1\n    f(n)\n";
    private const string Tag = "contract Iter<T>\n    associate Tag\n";
    private const string Pair = "func f<s/T>(x: s/i32 during a, p: s/(i32, i32), q: uniq/(s/i32 during a), m: s/T) -> i32\n";
    private const string NodeHead = "struct Node\n    public var n: i32\n    public init(n: i32) => self.n = n\nfunc f<s/T>(m: s/T, o: obj/Node) -> i32\n";
    private const string ObjectView = NodeHead + "    s is objref or objuniq\n    var p = o@move\n    let y = p@s\n"; // `s/Node` (G759).
    private const string UniqFamily = NodeHead + "    s is uniq or objuniq\n    var p = o@move\n    let y = p@s\n"; // A family.
    private const string OwnerUniqLayer = "func f<s/T>(m: s/T, x: s/(uniq/i32 during b) during a) -> i32\n    s is owner or uniq\n"; // PLAN G1355's limit.

    // SPEC 7.7.2, 8.14, 3.5.2 (DECISIONS BU-184): an entry of a pair target or a projection acquires as its initialization would in each
    // case: Copy where Copy is proven, otherwise the entry's TransferRequired_Kd; `@move` transfers it, and a later Move is MovedPlace_Kd.
    [Theory]
    [InlineData("func f<s/T>(m: s/T, t: T) -> i32\n    s is owner or ref\n    T is Copy\n    let g = func [t] () => ()\n    g()\n    return 0\n", "")]
    [InlineData("func f<s/T>(m: s/T, t: T) -> i32\n    s is owner or ref\n    let g = func [t] () => ()\n    g()\n    return 0\n", "TransferRequired_Kd")]
    [InlineData("func f<s/T>(m: s/T, t: T) -> i32\n    s is owner or ref\n    let g = func [t@move] () => ()\n    g()\n    return 0\n", "")]
    [InlineData("func f<s/T>(m: s/T, t: T) -> i32\n    s is owner or ref\n    let g = func [t@move] () => ()\n    let u = t@move\n    g()\n    return 0\n", "MovedPlace_Kd")]
    [InlineData(Tag + "func f<T>(t: T.Tag) -> i32\n    T is Iter<i32>\n    T.Tag is Copy\n    let g = func [t] () => ()\n    g()\n    return 0\n", "")]
    [InlineData(Tag + "func f<T>(t: T.Tag) -> i32\n    T is Iter<i32>\n    let g = func [t] () => ()\n    g()\n    return 0\n", "TransferRequired_Kd")]
    [InlineData(Tag + "func f<T>(t: T.Tag) -> i32\n    T is Iter<i32>\n    let g = func [t@move] () => ()\n    g()\n    return 0\n", "")]
    public void AnEntryOfAPairTargetOrAProjectionAcquiresAsItsInitialization(string function, string codes)
        => Assert.Equal(codes, Codes(function));

    // SPEC 7.7.2, 8.14 (DECISIONS BU-184 on G755's one plan): a pair layer whose bare acquisition Copies in every admitted case is captured
    // as its initialization would be: a bare entry and an omitted list Copy; a case with no plan is the entry's TransferRequired_Kd.
    [Theory]
    [InlineData(Pair + "    s is owner or ref\n    let g = func [p] () -> i32 => 0\n    return g()\n", "")]
    [InlineData(Pair + "    s is owner or ref\n    let g = func [x] () -> i32 => x + 0\n    let h = g\n    return h() + g()\n", "")]
    [InlineData(Pair + "    s is ref\n    let g = func () -> i32 => x + 0\n    return g()\n", "")]
    [InlineData(Pair + "    s is owner or ref\n    let g = func () -> i32 => x + 0\n    return g()\n", "")]
    [InlineData("func f<s/T>(x: s/string, m: s/T) -> i32\n    s is owner or ref\n    let g = func [x] () -> i32 => 0\n    return g()\n", "TransferRequired_Kd")]
    public void APairLayerThatNeverReborrowsIsCaptured(string function, string codes)
        => Assert.Equal(codes, Codes(function));

    // SPEC 7.7.2, 8.14, 15.8.2 (DECISIONS BU-184 amended by G254b, BU-27): a pair layer other than the original `s/T` whose bare
    // acquisition Reborrows in some admitted case is captured as its initialization would be, its body's uses named by the bare Reborrow
    // rule: valid uses are accepted, a Reborrow stored or returned past the call receiver is `UnprovenOriginRelation_Kd` as its concrete
    // twin's (r23, r24; rcv-pair, a receiver's), an omitted list's or bare entry's case without a plan is `TransferRequired_Kd` (SPEC 7.7.2:
    // an omitted list Copies; c3-str-bare), and `[x@move]` moves (c3-str). The object view `p@s` (an application since G759) is captured.
    [Theory]
    [InlineData(Pair + "    s is owner or uniq\n    var g = func [x] () -> i32 => x + 0\n    return g()\n", "")]
    [InlineData(Pair + "    s is owner or uniq\n    let g = func [x@move] () -> i32 => x + 0\n    return g()\n", "")]
    [InlineData(Pair + "    s is owner or uniq\n    let g = func [x@ref] () -> i32 => 0\n    return g()\n", "")]
    [InlineData(Pair + "    s is owner or uniq\n    var g = func [var x] () -> i32\n        x@follow += 1\n        return 0\n    return g()\n", "")]
    [InlineData(Pair + "    s is ref or uniq\n    var g = func [x] () -> s/i32 during a => x\n    return 0\n", "UnprovenOriginRelation_Kd")]
    [InlineData(Pair + "    s is ref or uniq\n    var g = func [x, q@move] () -> i32\n        q@follow = x\n        return 0\n    return g()\n", "UnprovenOriginRelation_Kd")]
    [InlineData(Pair + "    s is owner or uniq\n    let g = func () -> i32 => x + 0\n    return g()\n", "TransferRequired_Kd")]
    [InlineData(ObjectView + "    let g = func [y] () -> i32 => 1\n    return g()\n", "")]
    [InlineData(ObjectView + "    let g = func [y@move] () -> i32 => 1\n    return g()\n", "")]
    [InlineData("func f<s/T>(x: s/string during a, m: s/T) -> i32\n    s is owner or uniq\n    let g = func [x@move] () -> i32 => 0\n    return g()\n", "")]
    [InlineData("func f<s/T>(x: s/string during a, m: s/T) -> i32\n    s is owner or uniq\n    let g = func [x] () -> i32 => 0\n    return g()\n", "TransferRequired_Kd")]
    [InlineData(NodeMe + "func f<s/T>(m: s/T, y: s/Node during a, q: uniq/(uniq/i32 during a)) -> i32\n    s is uniq\n    var g = func [y, q@move] () -> i32\n        q@follow = y.me()\n        return 0\n    return g()\n", "UnprovenOriginRelation_Kd")]
    [InlineData(NodeMe + "func f<s/T>(m: s/T, y: s/Node during a) -> i32\n    s is uniq\n    var g = func [y] () -> i32\n        let k = y.me()\n        k@follow = 1\n        return 0\n    return g()\n", "")]
    public void ACapturedPairLayerIsAcquiredAsItsInitializationWouldBe(string function, string codes)
        => Assert.Equal(codes, Codes(function));

    // Interim (DECISIONS BU-184 amended by G254b): until the bare Reborrow rule names an adaptation family (PLAN G254's family limit) and
    // carries its limit (PLAN G1355), a family `p@s` whose bare acquisition Reborrows in some admitted case, or a layer whose owner case
    // Reborrows its target beside an invariant case, is not captured: a located Unsupported_Kd at a written entry, since a body's bare use
    // of it would Reborrow uncontained in the call receiver.
    [Fact]
    public void AReborrowingFamilyIsUnsupportedUntilTheFamilyRow()
        => Assert.Equal("Unsupported_Kd", Codes(UniqFamily + "    let g = func [y] () -> i32 => 1\n    return g()\n"));

    // SPEC 7.7.2, 23.1.2 (DECISIONS BU-184 as amended): an omitted list needs Copy, asked of a layer of the interim row above as of any other
    // binding: one TransferRequired_Kd at the literal for each that it captures and nothing proves Copy; a premise that states it (8.3.2)
    // proves it. A written entry of a Closure inside it keeps its own limit.
    [Theory]
    [InlineData("func keep<U>(u: U) -> i32 => 0\nfunc f<s/T, W>(m: s/T, t: W, w: ref/i32 during b, x: ref/i32 during a) -> i32\n    s is owner or raw\n    W is s/(uniq/i32 during b) during a\n    W is Copy\n    let g = func () -> i32 => keep(t@ref)\n    return g()\n", "")]
    [InlineData(UniqFamily + "    let g = func () -> ()\n        let k = y@ref\n        _ = k\n    g()\n    return 0\n", "TransferRequired_Kd")]
    [InlineData(UniqFamily + "    let g = func () -> ()\n        let h = func [y@move] () => ()\n        h()\n    g()\n    return 0\n", "TransferRequired_Kd Unsupported_Kd")]
    [InlineData(OwnerUniqLayer + "    let g = func () -> ()\n        let k = x@ref\n        _ = k\n    g()\n    return 0\n", "TransferRequired_Kd")]
    [InlineData(OwnerUniqLayer + "    let g = func () -> ()\n        let h = func () -> ()\n            let k = x@ref\n            _ = k\n        h()\n    g()\n    return 0\n", "TransferRequired_Kd TransferRequired_Kd")]
    [InlineData(OwnerUniqLayer + "    let g = func () -> i32 => 0\n    let h = func [x@move] () => ()\n    return g()\n", "Unsupported_Kd")]
    public void AnOmittedListAsksALayerThatNoEntryHoldsForCopy(string function, string codes)
        => Assert.Equal(codes, string.Join(" ", TestDiagnostics.Of(MinimalEmissionTest.Check(function + "()")).Select(static x => x.Code).Order(StringComparer.Ordinal)));

    // SPEC 7.7.2, 8.2.3 (PLAN G3389; DECISIONS BU-184 as amended): an entry initializes its binding as `let v = v` would, and identical Types are
    // one Type, so a captured v of the Type X, written as X, as a Type parameter, as a projection, as a projection through another parameter and
    // as a pair's target, has X's records: a Copy (3.5.2), the Reborrow of an exclusive reference (3.5.1), a Move and what is refused after it, the
    // containment of a nested entry's Reborrow in the outer call's receiver (15.8.2), and the interim limit of a layer (above).
    [Theory]
    [InlineData("i32", "    let c = func [v] () -> i32 => v\n    let d = c\n    return c() + d() + v\n", "")]
    [InlineData("i32", "    let c = func () -> i32 => v\n    return c() + c()\n", "")]
    [InlineData("Res", "    let c = func [v@move] () -> i32 => v.n\n    return c() + c()\n", "")]
    [InlineData("Res", "    let c = func [v] () -> i32 => v.n\n    return c()\n", "TransferRequired_Kd")]
    [InlineData("Res", "    let c = func () -> i32 => v.n\n    return c()\n", "TransferRequired_Kd")]
    [InlineData("Res", "    let c = func [v@move] () -> i32 => v.n\n    let d = c@move\n    return c() + d()\n", "MovedPlace_Kd")]
    [InlineData("ref/i32 during a", "    let c = func [v] () -> ref/i32 during a => v\n    return c()@follow\n", "")]
    [InlineData("ref/i32 during a", "    let c = func [v] () -> ref/i32 during b => v\n    return c()@follow\n", "UnprovenOriginRelation_Kd")]
    [InlineData("uniq/i32 during a", "    var c = func [v] () => v@follow += 1\n    c()\n    c()\n    return v@follow\n", "")]
    [InlineData("uniq/i32 during a", "    let c = func () -> i32 => v@follow + 0\n    return c()\n", "TransferRequired_Kd")]
    [InlineData("uniq/i32 during a", "    let c = func [v@move] () => v@follow += 1\n    c()\n    return 0\n", "InvalidAssignment_Kd")]
    [InlineData("uniq/i32 during a", "    var c = func [v] () -> i32 => v@follow + 0\n    v@follow = 5\n    return c()\n", "ComparisonLoanConflict_Kd")]
    [InlineData("uniq/i32 during a", "    var c = func [v@move] () -> uniq/i32 during a => v\n    c()@follow = 1\n    return 0\n", "UnprovenOriginRelation_Kd")]
    [InlineData("uniq/i32 during a", "    var c = func [v@move] () => func [v] () => v@follow += 1\n    var p = c()\n    var q = c()\n    p()\n    q()\n    p()\n    return 0\n", "ComparisonLoanConflict_Kd")]
    [InlineData("s/i32 during a", "    var c = func [v] () -> i32 => v + 0\n    return c() + c()\n", "")]
    [InlineData("s/i32 during a", "    let c = func () -> i32 => v + 0\n    return c()\n", "TransferRequired_Kd")]
    [InlineData("s/(uniq/i32 during b) during a", "    let c = func [v] () -> i32 => 1\n    return c()\n", "Unsupported_Kd")]
    [InlineData("s/(uniq/i32 during b) during a", "    let c = func () -> i32\n        let y = v@ref\n        _ = y\n        return 1\n    return c()\n", "TransferRequired_Kd")]
    public void ACapturedTypeIsTheOneThatPremisesGiveIt(string type, string body, string codes)
    {
        const string Declarations = "contract K\n    associate A\nstruct Res\n    public var n: i32\n    public init(n: i32) => self.n = n\n";
        const string Inputs = "m: s/S, w: ref/i32 during a, x: ref/i32 during b";
        const string Cases = ") -> i32\n    s is owner or uniq\n";
        foreach (var function in new[]
        {
            $"<s/S>({Inputs}, v: {type}{Cases}",
            $"<s/S, T>({Inputs}, v: T{Cases}    T is {type}\n",
            $"<s/S, T>({Inputs}, v: T.(K).A{Cases}    T is K\n    T.(K).A is {type}\n",
            $"<s/S, T, U>({Inputs}, u: ref/U, v: T.(K).A{Cases}    T is K\n    T.(K).A is U\n    U is {type}\n",
            $"<s/S, r/T>({Inputs}, u: r/T, v: T{Cases}    r is ref\n    T is {type}\n",
        })
        {
            Assert.Equal((function, codes), (function, Codes($"{Declarations}func f{function}{body}")));
        }
    }

    // SPEC 8.2.3 (PLAN G3389): an identity that concerns another Type gives a captured one nothing: it is captured as without the identity.
    // SPEC 8.2.3 Premise errors, 23.1.2: a captured Type of contradictory identities rests on their record; the entry adds none.
    [Theory]
    [InlineData("func f<s/T, V>(m: s/T, t: T, v: V) -> i32\n    s is owner or ref\n    T is Copy\n    V is i32\n    let g = func [t] () => ()\n    g()\n    return 0\n", "")]
    [InlineData(Tag + "func f<T, V>(t: T.Tag, v: V) -> i32\n    T is Iter<i32>\n    T.Tag is Copy\n    V is i32\n    let g = func [t] () => ()\n    g()\n    return 0\n", "")]
    [InlineData(Tag + "func f<T, V>(t: T.Tag, v: V) -> i32\n    T is Iter<i32>\n    V is i32\n    let g = func [t@move] () => ()\n    g()\n    return 0\n", "")]
    [InlineData(Tag + "func f<T, V>(t: T.Tag, v: V) -> i32\n    T is Iter<i32>\n    V is i32\n    let g = func [t] () => ()\n    g()\n    return 0\n", "TransferRequired_Kd")]
    [InlineData(Tag + "func f<T, V>(t: T.Tag, v: V) -> i32\n    T is Iter<i32>\n    V is T.Tag\n    V is i32 or bool\n    let g = func [t] () => ()\n    g()\n    return 0\n", "TransferRequired_Kd")]
    [InlineData("func f<T>(t: T) -> i32\n    T is string\n    T is i32\n    let g = func [t] () => ()\n    g()\n    return 0\n", "InvalidConstraint_Kd")]
    [InlineData(Tag + "func f<T>(t: T.Tag) -> i32\n    T is Iter<i32>\n    T.Tag is string\n    T.Tag is i32\n    let g = func [t] () => ()\n    g()\n    return 0\n", "InvalidConstraint_Kd")]
    public void AnIdentityThatDoesNotFixACapturedTypeGivesItNothing(string function, string codes)
        => Assert.Equal(codes, Codes(function));

    // SPEC 7.7.2, 8.3.3 Limits, 23.1.2 (Q-1612): a capture whose Copy proof reads a table cut at the closure's limit is that limit's one
    // record, at the literal; an entry that owes no Copy reaches no limit. W is Copy where the Item is `u8`, which rests on n bindings of
    // one conformance (PLAN G3285: a chain of premises, the first form of this row, is a finite list now and is decided).
    [Theory]
    [InlineData("<U>(x: W<U>) -> i32\n    U is Pz<{0}>\n", "func () -> i32", nameof(DiagnosticCode.AnalysisLimit_Kd))]
    [InlineData("<U>(x: W<U>) -> i32\n    U is Pz<{0}>\n", "func [x] () -> i32", nameof(DiagnosticCode.AnalysisLimit_Kd))]
    [InlineData("(x: W<Pz<{0}>>) -> i32\n", "func () -> i32", nameof(DiagnosticCode.AnalysisLimit_Kd))]
    [InlineData("(x: W<Pz<{0}>>) -> i32\n", "func [x] () -> i32", nameof(DiagnosticCode.AnalysisLimit_Kd))]
    [InlineData("<U>(x: W<U>) -> i32\n    U is Pz<{0}>\n", "func [x@move] () -> i32", null)]
    [InlineData("<U>(x: W<U>) -> i32\n    U is Pz<{0}>\n", "func [x@ref] () -> i32", null)]
    public void ACaptureOverACutReadingIsTheLimits(string header, string literal, string? code)
    {
        Assert.Empty(Errors(4, out _));
        var errors = Errors(34, out var source);
        Assert.Equal(code is null ? [] : [(code, source.IndexOf(literal, StringComparison.Ordinal))], errors);

        (string Code, int Start)[] Errors(int n, out string source)
        {
            source = "contract C\n    associate X\ncontract HasItem\n    associate Item\nstruct L\n    Self is C\n    associate C.X is i32\n" +
                "struct B<A>\n    A is C\n    Self is C\n    associate C.X is A.(C).X\n" +
                "struct Pz<D>\n    D is C\n    Self is HasItem when D.(C).X is i32\n        associate HasItem.Item is u8\n" +
                "struct W<E>\n    Self is Copy when E is HasItem, E.(HasItem).Item is u8\n    public init() => ()\n" +
                $"func c{header.Replace("{0}", string.Concat(Enumerable.Repeat("B<", n)) + "L" + new string('>', n), StringComparison.Ordinal)}" +
                $"    let g = {literal}\n        let k = x@ref\n        return 0\n    return g()\npublic func main() -> ()\n    Console.writeLine(\"p\")\n";
            return [.. DiagnosticCorpus.Check(source).Diagnostics.Where(static x => x.Severity == DiagnosticSeverity.Error).Select(static x => (x.Code, x.Span!.Value.Start))];
        }
    }

    // SPEC 7.7.2, 8.2.3, 3.5.1 (PLAN G3389): the environment of a captured projection that premises make `uniq/i32` stores the reference:
    // the entry's Reborrow (a nested one contained in the outer call) writes through it, in generated code too.
    [Fact]
    public void ACapturedProjectionStoresWhatItsPremisesMakeIt()
    {
        const string Source = "contract K\n    associate A\nstruct Src{p}\n    Self is K\n    associate K.A is uniq/i32 during p\n    public let z: ref/i32 during p\n    public init(z: ref/i32 during p) => self.z = z\n" +
            "func f<T>(t: ref/T, w: ref/i32 during a, v: T.(K).A) -> i32\n    T is K\n    T.(K).A is uniq/i32 during a\n    var c = func [v] () -> i32\n        var d = func [v] () => v@follow += 1\n        d()\n        return v@follow\n    return c() + c() + v@follow\n" +
            "func go(x: ref/i32, y: uniq/i32 during x) -> i32\n    let s: Src during x = Src.init(x)\n    return f<Src during x>(s@ref, x, y@move)\n" +
            "public func main()\n    let m: i32 = 3\n    var n: i32 = 10\n    require go(m@ref, n@uniq) == 35 and n == 12 else => $abort(\"capture\")\n";
        ScalarEmissionTest.EmitFixture("ConditionalCaptureProjectedUniq", Source, string.Empty);
    }

    [Fact]
    public void ABareEntryOfAPairBindingBindsAsBare()
    {
        var source = "func f<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n    var h = func [value] () -> ()\n        _ = value@follow\n    h()\n    h()\n" + Main;
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var closure = Closure(c);
        var capture = Assert.Single(closure.Captures);
        Assert.Equal(CaptureAcquisition.Bare, capture.Environment.CaptureAcquisition);
        Assert.Equal(SemanticsKind.Ref, closure.Receiver); // Reading through the capture is Shared in every case.
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 23.1.2 (DECISIONS R7-M150): the body is bound beside the failed entry, whose binding keeps the source's Type as
    // `let value = value` would; its discard's TransferRequired is its own.
    [Fact]
    public void ACaseWithoutAPlanIsTheEntrysTransferRequired()
    {
        var source = "func f<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    var h = func [value] () -> ()\n        _ = value@follow\n    h()\n" + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics.Where(static x => x.Severity == DiagnosticSeverity.Error)
            .OrderBy(static x => x.Span!.Value.Start).ToArray();
        Assert.Equal(
            [(nameof(DiagnosticCode.TransferRequired_Kd), "value"), (nameof(DiagnosticCode.TransferRequired_Kd), "value@follow")],
            errors.Select(x => (x.Code, source.Substring(x.Span!.Value.Start, x.Span.Value.Length))));
        var error = errors[0];
        Assert.Contains("in the Semantics case s = owner (SPEC 8.14)", error.Note, StringComparison.Ordinal);
        Assert.Contains(error.Repairs!, static x => x.Title.Contains("@move", StringComparison.Ordinal));
    }

    // A bare acquisition of the captured pair binding Reborrows in the uniq case, so the closure is Exclusive: a `var` closure
    // runs in every instance, and a `let` closure is rejected as its concrete uniq counterpart is.
    [Fact]
    public void ABareUseThatReborrowsInSomeCaseMakesTheClosureExclusive()
    {
        const string Body = "func f<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n    {0} h = func [value] () -> ()\n        let local = value\n        _ = local\n    h()\n    h()\n" + Main;
        var c = MinimalEmissionTest.Analyze(Body.Replace("{0}", "var", StringComparison.Ordinal));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(SemanticsKind.Uniq, Closure(c).Receiver);
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));

        var errors = DiagnosticCorpus.Check(Body.Replace("{0}", "let", StringComparison.Ordinal)).Diagnostics;
        Assert.NotEmpty(errors);
        Assert.All(errors, static x => Assert.Equal((nameof(DiagnosticCode.InvalidAssignment_Kd), DiagnosticSeverity.Error), (x.Code, x.Severity)));
    }

    // The distinct error codes of a program, in order.
    private static string Codes(string function)
        => string.Join(" ", DiagnosticCorpus.Check(function + "public func main() -> ()\n    Console.writeLine(\"p\")\n").Diagnostics
            .Where(static x => x.Severity == DiagnosticSeverity.Error).Select(static x => x.Code).Distinct().Order(StringComparer.Ordinal));

    private static ClosureDef Closure(Compilation c)
        => Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), static x => x.IsAnonymous).ClosureOf()!;
}
