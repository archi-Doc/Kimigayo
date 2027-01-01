// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Verification;
using Xunit;

namespace XunitTest;

// PLAN G76: the blocking review cases, with expectations from SPEC 10.4, 10.5, 10.7 and 23.1.2.
public partial class ApplicabilityChainRegressionTest
{
    private const string ControlFlowDeclarations =
        "func identity<T>(value: T) -> T => value@move\nfunc keep<T>(value: T) -> T => value@move\nfunc stop() -> Never => $abort(\"stop\")\n" +
        "func take(value: i64) -> () => ()\nfunc choose(value: i32) -> () => ()\nfunc choose(value: i64) -> () => ()\n" +
        "func h(value: i8) -> () => ()\nfunc h(value: i64) -> () => ()\nfunc g(value: (i64, i64)) -> () => ()\nlet c = true\nlet x: i64 = 2\n" +
        "func both<T>(value: (T, T)) -> () => ()\nfunc first<T>(value: (T, i64)) -> () => ()\nfunc tuples(value: (i32, i32)) -> () => ()\n" +
        "func tuples(value: (i64, i64)) -> () => ()\nfunc takeArray(value: Array<i64>) -> () => ()\nfunc takeDict(value: Dictionary<string, (i64, i64)>) -> () => ()\n" +
        "func takeDictI(value: Dictionary<string, i64>) -> () => ()\nfunc takeFill(value: [2 of i64]) -> () => ()\n" +
        "func applyArg<F>(value: (F, i64)) -> ()\n    F is Callable<(i64) -> i64>\n    return ()\n" +
        "func applyOne<F>(value: F) -> ()\n    F is Callable<(i64) -> i64>\n    return ()\n" +
        "func takeF(value: (i64) -> i64) -> () => ()\nfunc takeFn(value: (() -> i64, i64)) -> () => ()\nfunc takeT(value: (i64, i64)) -> () => ()\n" +
        "func process<length N>(values: [N of i64]) -> () => ()\nlet r = x@ref\n" +
        "func takeD<T>(value: Dictionary<string, T>) -> () => ()\nfunc takeA<T>(value: Array<T>) -> () => ()\nfunc takeCI(value: (char, i64)) -> () => ()\n";

    // PLAN G924 (the owner's O-408 (a)): the declarations of the rows on the order of the own Types after selection.
    private const string OwnTypeDeclarations =
        "func identity<T>(value: T) -> T => value@move\nfunc mkNone<T>() -> Option<T> => .None\nfunc mkT<T>(x: T, w: Option<T>) -> i32 => 0\n" +
        "func mkZero<T>() -> T => $abort(\"zero\")\nfunc consume<T>(x: Array<T>) -> i32 => 0\nfunc h<T>(x: T, f: (T) -> i32) -> i32 => 0\n" +
        "func show(x: i32) -> i32 => 0\nfunc show(x: string) -> i32 => 1\nfunc f<T>(a: T, b: Array<T>) -> i32 => 0\n" +
        "func stop() -> Never => $abort(\"stop\")\nfunc make<T>(action: () -> T) -> T => action()\nenum W<T>\n    Make(T, Option<T>)\n    Empty\n" +
        "func mkP<A, B>(x: A, w: Option<B>) -> i32 => 0\nenum P<A, B>\n    Make(A, Option<B>)\n    Empty\n";

    private const string OnePlace =
        "struct Cell<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc cell<T>(v: T) -> obj/Cell<T> => Cell<T>.init(v@move)@obj\n" +
        "func none<T>(v: Option<T>) -> obj/Cell<T> => $abort(\"none\")\nfunc stop() -> Never => $abort(\"stop\")\nfunc identity<T>(v: T) -> T => v@move\n" +
        "func same<T>(v: T) -> T => v@move\nfunc wrap<T>(v: T) -> Wrapping<T>\n    T is PrimitiveInteger\n    return $abort(\"wrap\")\n" +
        "func lent<T>(v: T) -> ref{static}/T => $abort(\"lent\")\nfunc lend<T>(v: T, q: ref/i64) -> ref{q}/T => $abort(\"lend\")\n" +
        "func pair<T>(v: T, q: ref/i64) -> (T, ref{q}/i64) => $abort(\"pair\")\nfunc first<T>(a: T, b: T) -> T => a@move\n" +
        "func under<s/T, X>(a: s/T, b: s{origin c}/(ref{c}/X)) -> i32\n    s is owner or ref\n    return 0\n" +
        "func seeAny<T>(x: objref/Cell<T>) -> i32 => 1\nfunc seeNever(x: objref/Cell<Never>) -> i32 => 1\nfunc t(c: bool, d: bool, q: ref/i64) -> i32\n";

    private const string WrapOpt = "func wrapOpt<T>(o: Option<T>) -> Option<T> => o@move\n";

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void ResultOnlyItemOriginsFitFixedEvidence(bool callable, bool reversed, bool stored)
    {
        var parameters = callable ? "f: ref/F" : "f: () -> T";
        parameters = reversed ? "other: T, " + parameters : parameters + ", other: T";
        var declaration = callable
            ? $"func make<T, F>({parameters}) -> T\n    F is Callable<() -> T>\n    return other@move\n"
            : $"func make<T>({parameters}) -> T => other@move\n";
        var item = stored ? "c" : "constant";
        var arguments = reversed ? $"local@ref, {item}" : $"{item}, local@ref";
        var source = "func constant() -> ref{origin s}/i32 => $abort(\"never\")\n" + declaration +
            "let local: i32 = 7\n" + (stored ? "let c = constant\n" : string.Empty) +
            $"let r = make({arguments})\nrequire r@follow == 7 else => $abort(\"fixed result\")";
        ScalarEmissionTest.EmitFixture($"ApplicabilityChainResult{callable}{reversed}{stored}", source, string.Empty);
    }

    [Theory]
    [InlineData("Forward", "func callIt(p: ref/i32, f: () -> ref{p}/i32) -> i32 => 2\nfunc g(p: ref/i32) -> i32 => callIt(p, constant)\n")]
    [InlineData("Reverse", "func callIt(f: () -> ref{p}/i32, p: ref/i32) -> i32 => 2\nfunc g(p: ref/i32) -> i32 => callIt(constant, p)\n")]
    [InlineData("Enclosing", "func make<T>(f: () -> T, other: T) -> T => other@move\nfunc g(p: ref/i32) -> i32 => make(constant, p)@follow\n")]
    [InlineData("Static", "func callIt(f: () -> ref{static}/i32) -> i32 => 2\nfunc g(p: ref/i32) -> i32 => callIt(constant)\n")]
    public void ResultOnlyOriginsFitPublishedParameters(string name, string declarations)
        => ScalarEmissionTest.EmitFixture("ApplicabilityChainPublished" + name, "func constant() -> ref{origin s}/i32 => $abort(\"never\")\n" + declarations + "let local: i32 = 2\nrequire g(local@ref) == 2 else => $abort(\"published result\")", string.Empty);

    [Theory]
    [InlineData("Direct", "func keep(o: Option<i32>) -> i32 => 1\nrequire keep(make()) == 1 else => $abort(\"nested\")")]
    [InlineData("Local", "func keep(o: Option<i32>) -> i32 => 1\nlet k = keep(make())\nrequire k == 1 else => $abort(\"nested\")")]
    [InlineData("Parenthesized", "func keep(o: Option<i32>) -> i32 => 1\nrequire keep((make())) == 1 else => $abort(\"nested\")")]
    [InlineData("Ranked", "func keep(o: Option<i32>, tag: i32) -> i32 => 1\nfunc keep(o: Option<i64>, tag: i64) -> i32 => 2\nrequire keep(make(), 1@i32) == 1 else => $abort(\"nested\")")]
    [InlineData("Named", "func keep(tag: i32, o: Option<i32>) -> i32 => 1\nrequire keep(o: make(), tag: 1) == 1 else => $abort(\"nested\")")]
    [InlineData("Constructor", "struct K\n    public let o: Option<i32>\n    public init(o: Option<i32>) => self.o = o\nlet k = K.init(make())\nmatch k.o\n    .None => ()\n    .Some(let n) => $abort(\"nested\")")]
    [InlineData("Generic", "func keep<T>(o: Option<T>, value: T) -> T => value@move\nrequire keep(make(), 3@i64) == 3 else => $abort(\"nested\")")]
    [InlineData("Deep", "func also<T>(o: Option<T>) -> Option<T> => o@move\nfunc keep(o: Option<i64>) -> i32 => 1\nrequire keep(also(make())) == 1 else => $abort(\"nested\")")]
    [InlineData("Value", "func keep(o: Option<i64>) -> i32 => 1\nlet k: (Option<i64>) -> i32 = keep\nrequire k(make()) == 1 else => $abort(\"nested\")")]
    [InlineData("LiteralInner", "func identity<T>(value: T) -> T => value@move\nfunc take(value: i64) -> i32 => 1\nrequire take(identity(1)) == 1 else => $abort(\"nested\")")]
    [InlineData("LiteralExpected", "func identity<T>(value: T) -> T => value@move\nlet x: i64 = identity(identity(1))\nrequire x == 1 else => $abort(\"nested\")")]
    [InlineData("LiteralOperands", "func identity<T>(value: T) -> T => value@move\nrequire identity(1) + identity(2) == 3 else => $abort(\"operands\")")]
    [InlineData("OverloadedInner", "func inner(x: i32) -> Option<i32> => .Some(x)\nfunc inner(x: i64) -> Option<i64> => .Some(x)\nfunc keep(o: Option<i64>) -> i32 => 1\nrequire keep(inner(1)) == 1 else => $abort(\"nested\")")]
    public void ADeterminedOuterCandidateSuppliesTheNestedExpectation(string name, string body)
        => ScalarEmissionTest.EmitFixture("ApplicabilityChainNested" + name, "func make<T>() -> Option<T> => .None\n" + body, string.Empty);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AFailedCandidateSignatureExplainsTheDependentCall(bool reversed, bool differentTag)
    {
        const string Broken = "func f(x: Option<ref{nosuch.at}/i32>, y: i32) -> i32 => 1\n"; // An Origin that names nothing.
        var valid = $"func f(x: Option<ref{{static}}/i32>, y: {(differentTag ? "i64" : "i32")}) -> i32 => 3\n";
        var source = (reversed ? valid + Broken : Broken + valid) +
            "func g(p: ref/i32) -> i32 => f(.Some(p), 1)\npublic func main() -> () => ()\n";
        var result = DiagnosticCorpus.Check(source);
        Assert.False(result.Accepted);
        Assert.Equal(nameof(DiagnosticCode.InvalidOriginBinding_Kd), Assert.Single(result.Diagnostics).Code);
        var repaired = source.Replace(Broken, string.Empty, StringComparison.Ordinal).Replace("g(p: ref/i32)", "g(p: ref{static}/i32)", StringComparison.Ordinal);
        Assert.True(DiagnosticCorpus.Check(repaired).Accepted);
    }

    // SPEC 14.9.2 step 2 (PLAN G1723; g586h6): a join whose Tuple places are formed part by part runs at the formed Type, the checked
    // call bound at place 0's i32 and the reference value-read at place 1's.
    [Fact]
    public void AJoinFormedPlaceByPlaceRuns()
        => ScalarEmissionTest.EmitFixture(
            "ApplicabilityChainJoinPlaces",
            "func identity<T>(v: T) -> T => v@move\nfunc pick(c: bool, y: i32) -> i32\n    var u: i32 = 1\n    let j = if c => (identity(1), u@ref) else => (2, y)\n    return j.0 + j.1\nrequire pick(true, 7) == 2 and pick(false, 7) == 9 else => $abort(\"places\")",
            string.Empty);

    [Fact]
    public void APerCallResultDoesNotMakeTheGenericCandidateBetter()
        => ScalarEmissionTest.EmitFixture("ApplicabilityChainRank", "func make<T>(action: (ref/i32) -> T) -> i32 => 1\nfunc make(action: (ref/i32) -> ref/i32) -> i32 => 2\nfunc pick(n: ref/i32) -> ref{n}/i32 => n\nrequire make(pick) == 2 else => $abort(\"rank\")", string.Empty);

    // `U is Owned` gives the nested result `ref/U` its well-formedness (SPEC 15.3.4 Nested signatures, 15.6.1; M's ruling 45.3), so the
    // ambiguity is the one record. Written without it, the call also records UnprovenOriginRelation_Kd at `ref/U` (O-757 C1; DECISIONS Q13,
    // added and counted; owner O-877).
    [Fact]
    public void EqualGenericStructuresRemainAmbiguous()
    {
        const string Make = "func make<T>(action: (ref/i32) -> T) -> i32 => 1\n";
        const string Call = "func pick(n: ref/i32) -> ref{n}/i32 => n\npublic func main() -> ()\n    let r = make(pick)\n";
        const string Source = Make + "func make<U>(action: (ref/i32) -> ref/U) -> i32\n    U is Owned\n    return 2\n" + Call;
        var error = Assert.Single(DiagnosticCorpus.Check(Source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.AmbiguousBinding_Kd), error.Code);
        Assert.Equal("make(pick)", Source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Equal(2, error.Related!.Length);
        const string Bare = Make + "func make<U>(action: (ref/i32) -> ref/U) -> i32 => 2\n" + Call;
        Assert.Equal(
            [$"{nameof(DiagnosticCode.UnprovenOriginRelation_Kd)} ref/U", $"{nameof(DiagnosticCode.AmbiguousBinding_Kd)} make(pick)"],
            DiagnosticCorpus.Check(Bare).Diagnostics.Select(x => $"{x.Code} {Bare.Substring(x.Span!.Value.Start, x.Span.Value.Length)}"));
    }

    // SPEC 10.5, 10.5.1: no Cartesian search, no evidence from a waiting result, and no fallback after the chosen expectation fails; a
    // nested call whose result only a literal default would type, or with another applicable candidate, waits.
    [Theory]
    [InlineData("func make<T>() -> Option<T> => .None\nlet value = make()", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "make()")]
    [InlineData("func make<T>() -> Option<T> => .None\nfunc keep<T>(o: Option<T>) => ()\nkeep(make())", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "make()")]
    [InlineData("func make<T>() -> Option<T> => .None\nfunc keep(o: Option<i32>) => ()\nfunc keep(o: Option<i64>) => ()\nkeep(make())", nameof(DiagnosticCode.AmbiguousBinding_Kd), "keep(make())")]
    [InlineData("func make<T>() -> Option<T>\n    T is PrimitiveInteger\n    return .None\nfunc keep(o: Option<string>, tag: i32) => ()\nfunc keep(o: Option<i32>, tag: i64) => ()\nkeep(make(), 1@i32)", nameof(DiagnosticCode.NoApplicableOverload_Kd), "keep(make(), 1@i32)")]
    [InlineData("func make<T>(value: i32) -> Option<T> => .None\nfunc keep(o: Option<i32>) => ()\nkeep(make(missing))", nameof(DiagnosticCode.UnresolvedBinding_Kd), "missing")]

    // SPEC 10.5.1, 4.3.1, 10.8 (PLAN G924, the owner's O-408 (a) and O-679 (B); K's G924 SPEC revision 11): the invalid twins of
    // LiteralDefaultsBindBeforeANestedCallTakesItsOwnType. A nested call at a place no literal reaches takes its own Type (`[1: mkZero()]`), and one a literal's default reaches is checked against it
    // (`[1, id(2.0)]`, as at a join); conflicting evidence; a Never part and an anonymous function's body are no evidence (10.5.2's own
    // example).
    [InlineData(OwnTypeDeclarations + "let a = [1: mkZero()]", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "mkZero()")]
    [InlineData(OwnTypeDeclarations + "func id<T>(v: T) -> T => v@move\nlet a = [1, id(2.0)]", nameof(DiagnosticCode.NoApplicableOverload_Kd), "id(2.0)")]
    [InlineData(OwnTypeDeclarations + "let r = mkT(1@i32, mkNone<i64>())", nameof(DiagnosticCode.NoApplicableOverload_Kd), "mkT(1@i32, mkNone<i64>())")]
    [InlineData(OwnTypeDeclarations + "let s = identity(stop())", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "identity(stop())")]
    [InlineData(OwnTypeDeclarations + "let o = make(func () => 2)", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "make(func () => 2)")]

    // SPEC 10.5.1, 23.1.2 (PLAN G924, ruling 113 B1): nested calls take their own Types in one step, and the one that fails records the
    // error; the selected candidate's re-check and completion read that failed leaf (PartFailed: rule W) and add no record of their own.
    // The failing part's slot is one that nothing binds: over one slot, `identity(1)` types `mkNone()` (the owner's O-1112 question 4 (A);
    // PLAN G2977: LiteralDefaultsBindBeforeANestedCallTakesItsOwnType).
    [InlineData(OwnTypeDeclarations + "let r = mkP(identity(1), mkNone())", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "mkNone()")]
    [InlineData(OwnTypeDeclarations + "let r = mkP(identity(1), Option.None)", nameof(DiagnosticCode.UnresolvedBinding_Kd), "Option.None")]
    [InlineData(OwnTypeDeclarations + "let w = P.Make(identity(1), mkNone())", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "mkNone()")]
    [InlineData(OwnTypeDeclarations + "func mkP2<A, B>(x: A, w: (Option<B>, i32)) -> i32 => 0\nlet r = mkP2(identity(1), (mkNone(), 2))", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "mkNone()")]

    // SPEC 10.5.1, 23.1.2 (PLAN G924, ruling 115 B2): a nested call whose own Type fails only because a part below it failed rests on
    // that part's record at any depth, inside a Tuple too; its failure is final, and the re-check adds no record.
    [InlineData(OwnTypeDeclarations + WrapOpt + "let r = mkP(identity(1), wrapOpt(mkNone()))", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "mkNone()")]
    [InlineData(OwnTypeDeclarations + WrapOpt + "let r = mkP(identity(1), wrapOpt(wrapOpt(mkNone())))", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "mkNone()")]
    [InlineData(OwnTypeDeclarations + WrapOpt + "func mkP2<A, B>(x: A, w: (Option<B>, i32)) -> i32 => 0\nlet r = mkP2(identity(1), (wrapOpt(mkNone()), 2))", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "mkNone()")]
    public void NestedInferenceHasOneBoundary(string source, string code, string at)
    {
        var check = DiagnosticCorpus.Check(source);
        Assert.False(check.Accepted);
        var error = Assert.Single(check.Diagnostics);
        Assert.Equal((code, at), (error.Code, source.Substring(error.Span!.Value.Start, error.Span.Value.Length)));
        if (code == nameof(DiagnosticCode.UnboundTypeArgument_Kd))
        {
            Assert.Equal("Generic parameter 'T' is not bound", error.Label);
            Assert.Null(error.Note); // R7-E3 E3b-1 (Q13 M3): the record relates the slot (its Type parameter) and composes no Note.
        }
    }

    // SPEC 10.2.1, 10.5.1 (PLAN G924, the owner's O-341 (a)): after selection a nested call at a slot no evidence binds takes its own
    // Type, resolved with no expected result (its own literals defaulting), and that Type binds the slot, as a literal's default does;
    // a failed resolution is its own record, on which the outer call rests (keep(make()) above).
    [Theory]
    [InlineData("func identity<T>(value: T) -> T => value@move\nlet x = identity(identity(1))")]
    [InlineData("struct Box<T>\n    public let value: T\n    public init(value: T) => self.value = value@move\nfunc makeBox<T>(value: T) -> Box<T> => Box.init(value@move)\nfunc outer<T>(value: Box<T>) => ()\nouter(makeBox(1))")]
    [InlineData("alias One\nalias Two\nstruct Box<T>\n    public let value: T\n    public init(value: T) => self.value = value@move\ninternal group One\n    internal func mk() -> Box<i32> => Box.init(1@i32)\ninternal group Two\n    internal func mk(seed: i32 = 0) -> Box<i64> => Box.init(2@i64)\nfunc outer<T>(value: Box<T>) => ()\nouter(mk())")]
    [InlineData("struct Box<T>\n    public let value: T\n    public init(value: T) => self.value = value@move\nlet a = Box.init(Box.init(42))")]
    public void ANestedCallAtAnUnboundSlotTakesItsOwnType(string source)
        => Assert.True(DiagnosticCorpus.Check(source).Accepted);

    // SPEC 10.5.1 (PLAN G924, the owner's O-408 (a); K's G924 SPEC revision 11): after selection the untyped literals and literal-only
    // expressions at positions that hold an unbound slot take their defaults first, also inside an array literal that no slot takes
    // whole (`consume([1, mkZero()])`); then each waiting nested call, a construction included, at a position whose slot is still
    // unbound takes its own Type (`identity(1)`), and every other part (an anonymous function, a function reference that needs S, a
    // leading-dot Case, an empty literal) is checked at the Type now fixed. `mkT(1, .None)` and `mkT(n, mkNone())` are controls; the
    // five rows `h(1, func (p) => 0)`, `h(identity(1), func (p) => 0)`, `h(identity(1), show)`, `mkT(identity(1), .None)` and
    // `f(identity(1), [])` held before O-408 (a) too: coverage of "every other part is checked at the Type now fixed", not failing rows.
    // With no slot, the same order holds at every place, a whole's included (SPEC 4.3.1 bullet 3, 14.9.2 step 3; the owner's O-679 (B)):
    // the place's literals' defaults apply first and reach its nested calls, so `[1, mkZero()]` takes i32 at its element place as at the
    // join, and so do a join's Tuple place, a join inside a literal and a Dictionary's value and key places.
    // The invalid twins are NestedInferenceHasOneBoundary's O-408 and O-679 rows.
    [Theory]
    [InlineData(OwnTypeDeclarations + "let r = mkT(1, mkNone())")]
    [InlineData(OwnTypeDeclarations + "let r = mkT(1, Option.None)")]
    [InlineData(OwnTypeDeclarations + "let w = W.Make(1, mkNone())")]
    [InlineData(OwnTypeDeclarations + "let r = mkT(1, .None)")]
    [InlineData(OwnTypeDeclarations + "let n: i64 = 2\nlet r = mkT(n, mkNone())")]
    [InlineData(OwnTypeDeclarations + "let r = mkT(1 + 1, mkNone())")]
    [InlineData(OwnTypeDeclarations + "let r = mkT(-(1), mkNone())")]
    [InlineData(OwnTypeDeclarations + "let r = consume([1, mkZero()])")]
    [InlineData(OwnTypeDeclarations + "let r = h(1, func (p) => 0)")]
    [InlineData(OwnTypeDeclarations + "let r = h(identity(1), func (p) => 0)")]
    [InlineData(OwnTypeDeclarations + "let r = h(identity(1), show)")]
    [InlineData(OwnTypeDeclarations + "let r = mkT(identity(1), .None)")]
    [InlineData(OwnTypeDeclarations + "let r = f(identity(1), [])")]
    [InlineData(OwnTypeDeclarations + "let a = [1, mkZero()]")]
    [InlineData(OwnTypeDeclarations + "let a = identity([1, mkZero()])")]
    [InlineData(OwnTypeDeclarations + "let c = true\nlet j = if c => (1, 0) else => (mkZero(), 0)")]
    [InlineData(OwnTypeDeclarations + "let a = [(1, 0), (mkZero(), 0)]")]
    [InlineData(OwnTypeDeclarations + "let c = true\nlet a = [if c => 1 else => mkZero()]")]
    [InlineData(OwnTypeDeclarations + "let a = [2: 1, 3: mkZero()]")]
    [InlineData(OwnTypeDeclarations + "let a = [mkZero(): 1, 2: 3]")]

    // SPEC 10.5.1, 10.2.1 (the owner's O-1112 question 4 (A); PLAN G2977): a nested call that takes a Type alone, the literals inside it
    // defaulting, takes it first, whatever the order, and that Type reaches the one that takes none (`mkZero()`, an ambiguous `over(1)`).
    [InlineData(OwnTypeDeclarations + "let r = mkT(identity(1), mkNone())")]
    [InlineData(OwnTypeDeclarations + "let r = mkT(identity(1), Option.None)")]
    [InlineData(OwnTypeDeclarations + "let w = W.Make(identity(1), mkNone())")]
    [InlineData(OwnTypeDeclarations + "func mkT2<T>(x: T, w: (Option<T>, i32)) -> i32 => 0\nlet r = mkT2(identity(1), (mkNone(), 2))")]
    [InlineData(OwnTypeDeclarations + WrapOpt + "let r = mkT(identity(1), wrapOpt(mkNone()))")]
    [InlineData(OwnTypeDeclarations + WrapOpt + "let r = mkT(identity(1), wrapOpt(wrapOpt(mkNone())))")]
    [InlineData(OwnTypeDeclarations + WrapOpt + "func mkT2<T>(x: T, w: (Option<T>, i32)) -> i32 => 0\nlet r = mkT2(identity(1), (wrapOpt(mkNone()), 2))")]
    [InlineData(OwnTypeDeclarations + "let r = consume([identity(1), mkZero()])")]
    [InlineData(OwnTypeDeclarations + "let r = consume([mkZero(), identity(1)])")]
    [InlineData(OwnTypeDeclarations + "func same<T>(first: T, second: T) -> T => first@move\nlet k: i32 = same(mkZero(), identity(1))")]
    [InlineData(OwnTypeDeclarations + "func same<T>(first: T, second: T) -> T => first@move\nlet k: i32 = same(identity(1), mkZero())")]
    [InlineData(OwnTypeDeclarations + "let c = true\nlet k: i32 = identity(if c => mkZero() else => identity(1))")]
    [InlineData(OwnTypeDeclarations + "func pairUp<A, B>(x: A, y: (A, B), z: B) -> i32 => 0\nlet r = pairUp(mkZero(), (identity(1), identity(\"s\")), mkZero())")]
    [InlineData(OwnTypeDeclarations + "func app<T>(x: T, g: (T) -> T, y: T) -> i32 => 0\nlet r = app(mkZero(), func (x) => x, identity(1))")]
    [InlineData(OwnTypeDeclarations + "func same<T>(first: T, second: T) -> T => first@move\nfunc over(value: i32) -> i32 => value\nfunc over(value: i64) -> i64 => value\nlet k: i32 = same(identity(1), over(1))")]

    // A call takes a Type alone only where it checks there: `Array<i32>` is no Copy, so the other argument types `cp([1])` (SPEC 10.5.1).
    [InlineData(OwnTypeDeclarations + "func same<T>(first: T, second: T) -> T => first@move\nfunc cp<T>(value: T) -> T\n    T is Copy\n    return value\nlet k: [1 of i32] = same(identity(identity(cp([1]))), identity([1 of 5]))")]
    public void LiteralDefaultsBindBeforeANestedCallTakesItsOwnType(string source)
        => Assert.True(DiagnosticCorpus.Check(source).Accepted);

    // SPEC 10.5.1 (the owner's O-1112 question 4 (A); PLAN G2977): the invalid twins of LiteralDefaultsBindBeforeANestedCallTakesItsOwnType's
    // last rows: a slot that no nested call binds alone, and two Types for one slot.
    [Theory]
    [InlineData("two", OwnTypeDeclarations + "func two<A, B>(x: A, y: (A, B)) -> i32 => 0\nfunc half<A, B>(y: B) -> (A, B) => $abort(\"half\")\nlet r = two(identity(1), half(\"s\"))", "UnboundTypeArgument_Kd: let r = two(identity(1), half(\"s\"))")]
    [InlineData("none", OwnTypeDeclarations + "let r = consume([mkZero(), mkZero()])", "UnboundTypeArgument_Kd: let r = consume([mkZero(), mkZero()])")]
    [InlineData("meet", OwnTypeDeclarations + "func same<T>(first: T, second: T) -> T => first@move\nlet k = same(identity(1), identity(\"s\"))", "NoApplicableOverload_Kd: let k = same(identity(1), identity(\"s\"))")]
    [InlineData("over", OwnTypeDeclarations + "func same<T>(first: T, second: T) -> T => first@move\nfunc over(value: i32) -> i32 => value\nfunc over(value: i64) -> i64 => value\nlet k = same(identity(1.5), over(1))", "NoApplicableOverload_Kd: let k = same(identity(1.5), over(1))")]
    [InlineData("fit", OwnTypeDeclarations + "let a = [identity(99999999999999999999)]", "InvalidNumericLiteral_Kd: let a = [identity(99999999999999999999)]")]
    public void ASlotThatNoNestedCallBindsAloneIsAnError(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 4.3.1 Places, 14.9.2 step 3, 10.5.1 (PLAN G3354, G3702, G1874): the parts of one place take one Type at a slot that nothing binds, as they do
    // behind a `let`: the literals that the slot takes whole, from every argument, and the sources of a selection at one position. A literal's
    // default or the Type that one call takes alone reaches every other part, whatever the order; where that Type names an Origin, or two calls
    // have it in different reference layers over one read Type, those calls alone give it; a literal beside one such call takes its read Type,
    // as it does beside a typed part. Two Types, and two arguments at one slot that are no whole, are an error.
    [Theory]
    [InlineData("list", "let r = identity([same(if d => 5 else => 6), wrap(5)])", "")]
    [InlineData("list-last", "let r = identity([wrap(5), same(if d => 5 else => 6)])", "")]
    [InlineData("list-calls", "let r = identity([same(5), wrap(5)])", "")]
    [InlineData("list-lists", "let r = identity([same(if d => [5, 6] else => [7, 8]), same([2 of 5])])", "")]
    [InlineData("list-beside-call", "let r = identity([[5, 6], same([wrap(5), wrap(6)])])", "")]
    [InlineData("list-read", "let r = identity([lent(5), 6])", "")]
    [InlineData("list-types", "let r = identity([same(if d => 5 else => 6), same(\"a\")])", "NoApplicableOverload_Kd: let r = identity([same(if d => 5 else => 6), same(\"a\")])")]
    [InlineData("sources", "let r = identity(if c => [same(if d => 5 else => 6)] else => [wrap(5)])", "")]
    [InlineData("sources-tuple", "let r = identity(if c => (wrap(5), 2) else => (same(if d => 5 else => 6), 1))", "")]
    [InlineData("sources-types", "let r = identity(if c => [same(5)] else => [same(\"a\")])", "NoApplicableOverload_Kd: let r = identity(if c => [same(5)] else => [same(\"a\")])")]
    [InlineData("arguments", "let r = first([same(if d => 5 else => 6)], [wrap(5)])", "")]
    [InlineData("arguments-last", "let r = first([wrap(5)], [same(5)])", "")]
    [InlineData("arguments-tuple", "let r = first((same(5), 1), (wrap(5), 2))", "")]
    [InlineData("arguments-types", "let r = first([same(5)], [same(\"a\")])", "NoApplicableOverload_Kd: let r = first([same(5)], [same(\"a\")])")]
    [InlineData("arguments-no-whole", "let r = first(same(if d => 5 else => 6), wrap(5))", "NoApplicableOverload_Kd: let r = first(same(if d => 5 else => 6), wrap(5))")]
    [InlineData("selection", "let r = identity(if c => cell(if d => 5 else => 6) else => cell(wrap(5)))", "")]
    [InlineData("selection-lists", "let r = identity(if c => [5, 6] else => same([wrap(5), wrap(6)]))", "")]
    [InlineData("selection-object", "let r = seeAny(if c => cell(5) else => cell(wrap(5)))", "")]
    [InlineData("selection-object-types", "let r = seeAny(if c => cell(5) else => cell(\"a\"))", "NoApplicableOverload_Kd: let r = seeAny(if c => cell(5) else => cell(\"a\"))")]
    [InlineData("selection-borrow", "let r = under(7, if c => 5 else => wrap(6))", "")]
    [InlineData("selection-borrow-last", "let r = under(7, if c => wrap(6) else => 5)", "")]
    [InlineData("selection-borrow-types", "let r = under(7, if c => 5 else => same(\"a\"))", "TypeMismatch_Kd: let r = under(7, if c => 5 else => same(\"a\"))")]
    [InlineData("selection-beside-literal", "let r = first(5, if c => 5 else => wrap(6))", "NoApplicableOverload_Kd: let r = first(5, if c => 5 else => wrap(6))")]
    [InlineData("never-tuple", "let r = identity(if c => (stop(), 1) else => (same(5), 2))", "")]
    [InlineData("never", "let r = seeAny(if c => cell(stop()) else => cell(5))", "")]
    [InlineData("never-alone", "let r = seeNever(if c => cell(stop()) else => none(.None))", "NoApplicableOverload_Kd: let r = seeNever(if c => cell(stop()) else => none(.None))")]
    [InlineData("never-sources", "let r = seeNever(if c => cell(if d => stop() else => stop()) else => none(.None))", "NoApplicableOverload_Kd: let r = seeNever(if c => cell(if d => stop() else => stop()) else => none(.None))")]
    [InlineData("origin-list", "let r = identity([lent(same(if d => 5 else => 6)), lent(wrap(5))])", "")]
    [InlineData("origin-list-let", "let r = [lent(same(if d => 5 else => 6)), lent(wrap(5))]", "")]
    [InlineData("origin-list-types", "let r = identity([lent(same(if d => 5 else => 6)), lent(same(\"a\"))])", "NoApplicableOverload_Kd: let r = identity([lent(same(if d => 5 else => 6)), lent(same(\"a\"))])")]
    [InlineData("origin-list-last", "let r = identity([lent(wrap(5)), lent(same(5))])", "")]
    [InlineData("origin-list-last-let", "let r = [lent(wrap(5)), lent(same(5))]", "")]
    [InlineData("origin-list-last-types", "let r = identity([lent(same(\"a\")), lent(same(5))])", "NoApplicableOverload_Kd: let r = identity([lent(same(\"a\")), lent(same(5))])")]
    [InlineData("origin-selection", "let r = identity(if c => lent(same(if d => 5 else => 6)) else => lent(wrap(5)))", "")]
    [InlineData("origin-selection-let", "let r = if c => lent(same(if d => 5 else => 6)) else => lent(wrap(5))", "")]
    [InlineData("origin-selection-types", "let r = identity(if c => lent(same(if d => 5 else => 6)) else => lent(same(\"a\")))", "NoApplicableOverload_Kd: let r = identity(if c => lent(same(if d => 5 else => 6)) else => lent(same(\"a\")))")]
    [InlineData("origin-lists", "let r = identity(if c => [lent(same(if d => 5 else => 6))] else => [lent(wrap(5))])", "")]
    [InlineData("origin-lists-let", "let r = if c => [lent(same(if d => 5 else => 6))] else => [lent(wrap(5))]", "")]
    [InlineData("origin-lists-types", "let r = identity(if c => [lent(same(if d => 5 else => 6))] else => [lent(same(\"a\"))])", "NoApplicableOverload_Kd: let r = identity(if c => [lent(same(if d => 5 else => 6))] else => [lent(same(\"a\"))])")]
    [InlineData("origin-arguments", "let r = first([lent(same(if d => 5 else => 6))], [lent(wrap(5))])", "")]
    [InlineData("origin-arguments-types", "let r = first([lent(same(if d => 5 else => 6))], [lent(same(\"a\"))])", "NoApplicableOverload_Kd: let r = first([lent(same(if d => 5 else => 6))], [lent(same(\"a\"))])")]
    [InlineData("neighbour", "let r = identity(if c => (wrap(5), q) else => pair(same(if d => 5 else => 6), q))", "")]
    [InlineData("neighbour-let", "let r = if c => (wrap(5), q) else => pair(same(if d => 5 else => 6), q)", "")]
    [InlineData("neighbour-types", "let r = identity(if c => (wrap(5), q) else => pair(same(\"a\"), q))", "NoApplicableOverload_Kd: let r = identity(if c => (wrap(5), q) else => pair(same(\"a\"), q))")]
    [InlineData("neighbour-list", "let r = identity([pair(same(if d => 5 else => 6), q), (wrap(5), q)])", "")]
    [InlineData("neighbour-list-let", "let r = [pair(same(if d => 5 else => 6), q), (wrap(5), q)]", "")]
    [InlineData("neighbour-list-types", "let r = identity([pair(same(\"a\"), q), (wrap(5), q)])", "NoApplicableOverload_Kd: let r = identity([pair(same(\"a\"), q), (wrap(5), q)])")]
    [InlineData("neighbour-origins", "let r = identity(if c => (lent(wrap(5)), q) else => pair(lend(wrap(5), q), q))", "")]
    [InlineData("neighbour-origins-let", "let r = if c => (lent(wrap(5)), q) else => pair(lend(wrap(5), q), q)", "")]
    [InlineData("neighbour-origins-types", "let r = identity(if c => (lent(wrap(5)), q) else => pair(lend(same(\"a\"), q), q))", "NoApplicableOverload_Kd: let r = identity(if c => (lent(wrap(5)), q) else => pair(lend(same(\"a\"), q), q))")]
    [InlineData("layers", "let r = identity([lent(wrap(5)), wrap(5), same(if d => 5 else => 6)])", "")]
    [InlineData("layers-let", "let r = [lent(wrap(5)), wrap(5), same(if d => 5 else => 6)]", "")]
    [InlineData("layers-types", "let r = identity([lent(wrap(5)), wrap(5), same(\"a\")])", "NoApplicableOverload_Kd: let r = identity([lent(wrap(5)), wrap(5), same(\"a\")])")]
    [InlineData("layers-last", "let r = identity([same(if d => 5 else => 6), lent(lent(wrap(5))), lent(wrap(5))])", "")]
    [InlineData("layers-last-let", "let r = [same(if d => 5 else => 6), lent(lent(wrap(5))), lent(wrap(5))]", "")]
    [InlineData("layers-last-types", "let r = identity([same(\"a\"), lent(lent(wrap(5))), lent(wrap(5))])", "NoApplicableOverload_Kd: let r = identity([same(\"a\"), lent(lent(wrap(5))), lent(wrap(5))])")]
    [InlineData("layers-selection", "let r = identity(if c => lent(lent(wrap(5))) else => (if d => lent(wrap(5)) else => same(if d => 5 else => 6)))", "")]
    [InlineData("layers-selection-let", "let r = if c => lent(lent(wrap(5))) else => (if d => lent(wrap(5)) else => same(if d => 5 else => 6))", "")]
    [InlineData("layers-selection-types", "let r = identity(if c => lent(lent(wrap(5))) else => (if d => lent(wrap(5)) else => same(\"a\")))", "NoApplicableOverload_Kd: let r = identity(if c => lent(lent(wrap(5))) else => (if d => lent(wrap(5)) else => same(\"a\")))")]
    [InlineData("layers-literal", "let r = identity([5, lent(lent(wrap(5)))])", "")]
    [InlineData("layers-literal-let", "let r = [5, lent(lent(wrap(5)))]", "")]
    [InlineData("layers-literal-types", "let r = identity([2.5, lent(lent(wrap(5)))])", "NoApplicableOverload_Kd: let r = identity([2.5, lent(lent(wrap(5)))])")]
    [InlineData("layers-literal-arguments", "let r = first([lent(lent(wrap(5)))], [5])", "")]
    [InlineData("layers-literal-selection", "let r = identity(if c => (lent(lent(wrap(5))), 1) else => (5, 2))", "")]
    [InlineData("component-origins", "let r = identity([(lent(same(if d => 5 else => 6)), 1), (lent(wrap(5)), 2)])", "")]
    [InlineData("component-origins-let", "let r = [(lent(same(if d => 5 else => 6)), 1), (lent(wrap(5)), 2)]", "")]
    [InlineData("component-origins-types", "let r = identity([(lent(same(if d => 5 else => 6)), 1), (lent(same(\"a\")), 2)])", "NoApplicableOverload_Kd: let r = identity([(lent(same(if d => 5 else => 6)), 1), (lent(same(\"a\")), 2)])")]
    public void ThePartsOfOnePlaceTakeOneTypeAtASlot(string form, string statement, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, OnePlace + "    " + statement + "\n    return 0\n()", records);

    // SPEC 10.5.1, 10.2.2 item 1 (PLAN G3702; the owner's O-1288): what the arguments of one step bind to one slot agrees, or the call is
    // refused with its one record, whatever the order of the arguments: the literals' defaults first, at which every call checks, then the
    // calls' own Types, none checked at another's. The sources of one argument are one binding, and so are the literals that the slot takes
    // whole, from every argument. The Type that such a call takes alone, which its neighbour `make()` in a list needs, follows the same rule.
    [Theory]
    [InlineData("calls", "same(5)", "same(6)", true)]
    [InlineData("calls-selection", "same(if d => 5 else => 6)", "same(6)", true)]
    [InlineData("wrapped", "wrap(5)", "wrap(6)", true)]
    [InlineData("borrows", "lent(5)", "lent(6)", true)]
    [InlineData("literal", "same(5)", "6", true)]
    [InlineData("literal-borrow", "lent(5)", "6", true)]
    [InlineData("literal-selection", "if c => same(5) else => lent(5)", "6", true)]
    [InlineData("typed", "lent(5)", "k", true)]
    [InlineData("lists", "[same(5)]", "[lent(5)]", true)]
    [InlineData("list-literal", "[5]", "[lent(5)]", true)]
    [InlineData("sources", "if c => same(5) else => lent(5)", "same(6)", true)]
    [InlineData("call-wrapped", "same(5)", "wrap(5)", false)]
    [InlineData("selection-wrapped", "same(if d => 5 else => 6)", "wrap(5)", false)]
    [InlineData("call-borrow", "same(5)", "lent(5)", false)]
    [InlineData("selection-borrow", "same(if d => 5 else => 6)", "lent(5)", false)]
    [InlineData("wrapped-borrow", "wrap(5)", "lent(wrap(5))", false)]
    [InlineData("literal-wrapped", "wrap(same(if d => 5 else => 6))", "5", false)]
    [InlineData("sources-borrow", "if c => same(5) else => wrap(5)", "lent(wrap(5))", false)]
    [InlineData("sources-borrow-call", "if c => same(5) else => lent(5)", "lent(5)", false)]
    [InlineData("single-source", "(do => lent(5))", "if c => same(5) else => lent(5)", false)]
    [InlineData("tuples", "(same(5), 1)", "lent((5, 1))", false)]
    public void TheOwnTypesOfOneSlotAgreeInEveryOrder(string form, string left, string right, bool valid)
    {
        var typed = "func make<T>() -> T => $abort(\"make\")\n" + OnePlace.Replace("d: bool,", "d: bool, k: i32,");
        foreach (var arguments in new[] { $"{left}, {right}", $"{right}, {left}" })
        {
            var alone = $"let r = first({arguments})";
            var listed = $"let r = identity([first({arguments}), make()])";
            CompilationTestHelper.AssertRecordsAtLines(form, typed + $"    {alone}\n    return 0\n()", valid ? string.Empty : $"NoApplicableOverload_Kd: {alone}");
            if (form != "borrows")
            {
                CompilationTestHelper.AssertRecordsAtLines(form, typed + $"    {listed}\n    return 0\n()", valid ? string.Empty : $"NoApplicableOverload_Kd: {listed} | UnboundTypeArgument_Kd: {listed}");
            }
        }
    }

    // As above with three arguments: the literal's default binds the slot first, so that every call checks there; two calls that agree carry
    // no third.
    [Theory]
    [InlineData("literal", "same(5)", "6", "lent(5)", true)]
    [InlineData("calls", "same(5)", "same(6)", "same(7)", true)]
    [InlineData("borrow", "same(5)", "lent(5)", "same(6)", false)]
    [InlineData("literal-wrapped", "5", "wrap(same(if d => 5 else => 6))", "same(6)", false)]
    [InlineData("sources", "if c => same(5) else => wrap(5)", "wrap(6)", "same(5)", false)]
    public void TheOwnTypesOfThreeArgumentsAgreeInEveryOrder(string form, string first, string second, string third, bool valid)
    {
        string[] parts = [first, second, third];
        foreach (var (a, b, c) in new[] { (0, 1, 2), (0, 2, 1), (1, 0, 2), (1, 2, 0), (2, 0, 1), (2, 1, 0) })
        {
            var statement = $"let r = three({parts[a]}, {parts[b]}, {parts[c]})";
            CompilationTestHelper.AssertRecordsAtLines(form, "func three<T>(a: T, b: T, c: T) -> i32 => 1\n" + OnePlace + $"    {statement}\n    return 0\n()", valid ? string.Empty : $"NoApplicableOverload_Kd: {statement}");
        }
    }

    // SPEC 8.1.1, 10.8, 10.2.2 item 1: the evidence at a pair's bare target and the target of the pair's own binding agree whatever the order
    // of the declaration (each order of the three parameters, the first argument always the original's): typed arguments, then literals,
    // then the calls' own Types, which meet at an open target alone. A literal at the original fits a target that is fixed already.
    [Theory]
    [InlineData("own-typed", "same(5)", "k", "lent(5)", true)]
    [InlineData("own-literal", "same(5)", "5", "lent(5)", true)]
    [InlineData("literal-target", "5", "l", "6", true)]
    [InlineData("borrow", "r", "k", "5", true)]
    [InlineData("borrow-own", "lent(5)", "k", "same(5)", true)]
    [InlineData("typed-borrow", "k", "k", "r", false)]
    [InlineData("typed-reference", "r", "r", "r", false)]
    [InlineData("literal-borrow", "5", "r", "r", false)]
    [InlineData("literal-misfit", "1.5", "k", "k", false)]
    [InlineData("own-borrow", "same(5)", "lent(5)", "lent(5)", false)]
    [InlineData("wrapped-literal", "wrap(5)", "5", "5", false)]
    [InlineData("borrow-wrapped-literal", "lent(wrap(5))", "5", "lent(wrap(5))", false)]
    public void TheEvidenceAtAPairsTargetAgreesInEveryOrder(string form, string original, string second, string third, bool valid)
    {
        string[] parameters = ["a: s/T", "b: T", "c: T"];
        string[] parts = [original, second, third];
        var typed = OnePlace.Replace("d: bool,", "d: bool, k: i32, l: i64, r: ref/i32,");
        foreach (var (a, b, c) in new[] { (0, 1, 2), (0, 2, 1), (1, 0, 2), (1, 2, 0), (2, 0, 1), (2, 1, 0) })
        {
            var statement = $"let z = split({parts[a]}, {parts[b]}, {parts[c]})";
            var declaration = $"func split<s/T>({parameters[a]}, {parameters[b]}, {parameters[c]}) -> i32\n    s is owner or ref\n    return 1\n";
            CompilationTestHelper.AssertRecordsAtLines(form, declaration + typed + $"    {statement}\n    return 0\n()", valid ? string.Empty : $"NoApplicableOverload_Kd: {statement}");
        }
    }

    // SPEC 10.2.2 item 1: a bare target of a read Type takes the terminal referent, as a slot does, so a reference beside the pair is value-read
    // in every order of the declaration; no other parameter takes it, and a referent of another Type agrees with nothing.
    [Theory]
    [InlineData("literal", "5, r", true, false)]
    [InlineData("own", "same(5), r", true, false)]
    [InlineData("own-reference", "lent(5), r", true, false)]
    [InlineData("typed", "k, r", true, false)]
    [InlineData("references", "r, r", true, false)]
    [InlineData("value", "r, k", true, true)]
    [InlineData("misfit", "l, r", false, false)]
    [InlineData("misfit-reference", "r, q", false, false)]
    public void AReadTypeAtAPairsTargetTakesTheReferentInEveryOrder(string form, string arguments, bool read, bool other)
    {
        var parts = arguments.Split(", ");
        foreach (var (constraint, valid) in new[] { ("    T is PrimitiveInteger\n", read), (string.Empty, other) })
        {
            foreach (var (parameters, statement) in new[] { ("a: s/T, b: T", $"let z = split({parts[0]}, {parts[1]})"), ("b: T, a: s/T", $"let z = split({parts[1]}, {parts[0]})") })
            {
                var declaration = $"func split<s/T>({parameters}) -> i32\n    s is owner or ref\n{constraint}    return 1\n";
                var typed = OnePlace.Replace("d: bool,", "d: bool, k: i32, l: i64, r: ref/i32,");
                CompilationTestHelper.AssertRecordsAtLines(form + constraint, declaration + typed + $"    {statement}\n    return 0\n()", valid ? string.Empty : $"NoApplicableOverload_Kd: {statement}");
            }
        }
    }

    // SPEC 10.8: a literal at the original stands at the layer that the binder's sources form over its target, so where another argument
    // gives `s = ref` it is a borrowed temporary there, in every order of the declaration; it still fits the target alone. A literal of several
    // parts does as a number does, its parts at the places of the target (4.3.1), and so does one at `s/V`, whose V it binds.
    [Theory]
    [InlineData("typed", "5, k, r", true)]
    [InlineData("other-target", "5, l, r", true)]
    [InlineData("literals", "5, 5, r", true)]
    [InlineData("owner", "5, k, l", true)]
    [InlineData("misfit", "1.5, k, r", false)]
    [InlineData("reference-target", "5, r, r", false)]
    [InlineData("typed-reference", "r, k, r", true)]
    [InlineData("typed-owner", "k, k, r", false)]
    [InlineData("other-semantics", "r, k, l", false)]
    [InlineData("pair", "(5,6), t, r", true)]
    [InlineData("pair-part", "(k,6), t, r", true)]
    [InlineData("pair-of-parts", "(k,k), t, r", true)]
    [InlineData("pair-literals", "(5,6), (5,6), r", true)]
    [InlineData("pair-owner", "(5,6), t, k", true)]
    [InlineData("pair-width", "(l,6), t, r", false)]
    [InlineData("pair-length", "(5,6,7), t, r", false)]
    [InlineData("pair-stored", "t, t, r", false)]
    [InlineData("row", "[5,6], f, r", true)]
    [InlineData("row-length", "[5,6,7], f, r", false)]
    [InlineData("application", "r, k, (5,6)", true)]
    [InlineData("application-owner", "5, l, [5,6]", true)]
    [InlineData("application-of-parts", "r, k, (k,k)", true)]
    [InlineData("application-stored", "r, k, t", false)]
    public void ALiteralAtAnOriginalStandsAtTheLayerThatAnotherArgumentGives(string form, string arguments, bool valid)
    {
        string[] parameters = ["a: s/T", "b: T", "c: s/V"];
        var parts = arguments.Split(", ");
        var typed = OnePlace.Replace("d: bool,", "d: bool, k: i32, l: i64, r: ref/i32, t: (i32, i32), f: [2 of i32],");
        foreach (var (a, b, c) in new[] { (0, 1, 2), (0, 2, 1), (1, 0, 2), (1, 2, 0), (2, 0, 1), (2, 1, 0) })
        {
            var statement = $"let z = split({parts[a]}, {parts[b]}, {parts[c]})";
            var declaration = $"func split<s/T, V>({parameters[a]}, {parameters[b]}, {parameters[c]}) -> i32\n    s is owner or ref\n    return 1\n";
            CompilationTestHelper.AssertRecordsAtLines(form, declaration + typed + $"    {statement}\n    return 0\n()", valid ? string.Empty : $"NoApplicableOverload_Kd: {statement}");
        }
    }

    // SPEC 10.8 (Semantics): where nothing else fixes the target, of `s/T` or of `s/V`, a literal gives it, and is no evidence of `s`, whether its parts
    // have Types of their own or take their defaults: under `s = ref` it is a temporary. A stored value is evidence of both.
    [Theory]
    [InlineData("waiting", "(5, 6)", "")]
    [InlineData("waiting-part", "(k, 6)", "")]
    [InlineData("waiting-row", "[5, 6]", "")]
    [InlineData("split-range", "0..k", "")]
    [InlineData("parts", "(k, k)", "")]
    [InlineData("parts-of-a-row", "[k, k]", "")]
    [InlineData("parts-in-a-choice", "if c => (k, k) else => (5, 6)", "")]
    [InlineData("stored", "t", "NoApplicableOverload_Kd: ")]
    [InlineData("empty", "[]", "UnboundTypeArgument_Kd: ")]
    public void ALiteralAtAnOpenPairLayerGivesItsTargetAlone(string form, string literal, string record)
    {
        var typed = "func look<s/T, V>(a: s/T, b: s/V) -> i32\n    s is owner or ref\n    return 1\n" + OnePlace.Replace("d: bool,", "d: bool, k: i32, r: ref/i32, t: (i32, i32),");
        foreach (var statement in new[] { $"let z = look({literal}, r)", $"let z = look(r, {literal})" })
        {
            CompilationTestHelper.AssertRecordsAtLines(form, typed + $"    {statement}\n    return 0\n()", record.Length == 0 ? record : record + statement);
        }
    }

    // SPEC 10.8 (Semantics), 10.2.2 item 2: where no other argument tells `s`, a literal with a typed part at every place makes it `owner`, so that two
    // functions are compared there; for any other the expected result comes first, and what is lent so ends with the statement (3.6).
    [Theory]
    [InlineData("(5, 6)", false)]
    [InlineData("(k, 6)", false)]
    [InlineData("(k, k)", true)]
    public void ALiteralOfTypedPartsAloneMakesAPairLayerAnOwner(string literal, bool owner)
    {
        const string Declarations = "func tag<s/T>(x: s/T) -> Option<s/T>\n    s is owner or ref\n    return .Some(x@move)\nfunc read<T>(x: ref/T) -> i32 => 1\n" +
            "func pick<s/T, X>(a: s/T, k: Array<X>, x: X) -> i32\n    s is owner or ref\n    return 1\nfunc pick<s/T, X>(a: s/T, k: Array<i32>, x: X, z: i32 = 0) -> i32\n    s is owner or ref\n    return 2\n" +
            "func t(k: i32) -> i32\n    let row = [k]\n";
        string lent = $"let z: Option<ref/(i32, i32)> = tag({literal})", picked = $"let z = pick({literal}, row@move, k)";
        Check(lent, owner ? $"NoApplicableOverload_Kd: {lent}" : string.Empty);
        Check($"{lent}\n    _ = read(z@ref)", owner ? $"NoApplicableOverload_Kd: {lent}" : $"ComparisonLoanConflict_Kd: {lent}");
        Check($"let z: Option<(i32, i32)> = tag({literal})\n    _ = read(z@ref)", string.Empty);
        Check(picked, owner ? string.Empty : $"AmbiguousBinding_Kd: {picked}");

        void Check(string statements, string records) => CompilationTestHelper.AssertRecordsAtLines(literal, Declarations + $"    {statements}\n    return 0\n()", records);
    }

    // SPEC 10.2.2 item 1, 10.5.1 paragraph 2, 4.3.1 Places (PLAN G2077): at `ref/T` a lent value binds T, and a list, Tuple or empty literal beside it is
    // checked at that T: a temporary, lent for the call, in every order and in every literal that holds both. What the call gives back ends with the
    // temporary (3.6), and the Origins of T are those of both (10.8 Solving).
    [Theory]
    [InlineData("list", "let z = rows([lent, [1, 2]])", "")]
    [InlineData("list-first", "let z = rows([[1, 2], lent])", "")]
    [InlineData("list-between", "let z = rows([lent, [1], lent, [m, 2]])", "")]
    [InlineData("list-empty", "let z = rows([lent, []])", "")]
    [InlineData("list-of-parts", "let z = rows([lent, [m, m]])", "")]
    [InlineData("list-choice", "let z = rows([lent, if c => [1] else => [2, 3]])", "")]
    [InlineData("list-width", "let z = rows([lent, [1, n]])", "NoApplicableOverload_Kd: let z = rows([lent, [1, n]])")]
    [InlineData("list-string", "let z = rows([lent, [\"a\"]])", "NoApplicableOverload_Kd: let z = rows([lent, [\"a\"]])")]
    [InlineData("list-pair", "let z = rows([lent, (1, 2)])", "NoApplicableOverload_Kd: let z = rows([lent, (1, 2)])")]
    [InlineData("array", "let z = read(last([pair, (1, 2)]))", "")]
    [InlineData("array-kept", "let z = last([pair, (1, 2)])\n    _ = read(z)", "ComparisonLoanConflict_Kd: let z = last([pair, (1, 2)])")]
    [InlineData("dictionary", "let z = named([\"a\": pair, \"b\": (1, 2)])", "")]
    [InlineData("dictionary-length", "let z = named([\"a\": pair, \"b\": (1, 2, 3)])", "NoApplicableOverload_Kd: let z = named([\"a\": pair, \"b\": (1, 2, 3)])")]
    [InlineData("origin", "var v = 1\n    let z = part([held, (v@ref, 2)])\n    _ = read(z@ref)\n    v = 2", "")]
    [InlineData("origin-written", "var v = 1\n    let z = part([held, (v@ref, 2)])\n    v = 2\n    _ = read(z@ref)", "ComparisonLoanConflict_Kd: v = 2")]
    [InlineData("origin-first-written", "var v = 1\n    let z = part([(v@ref, 2), held])\n    v = 2\n    _ = read(z@ref)", "ComparisonLoanConflict_Kd: v = 2")]
    [InlineData("origin-original", "var v = 1\n    let z = both(held, (v@ref, 2))\n    _ = read(z@ref)\n    v = 2", "")]
    [InlineData("origin-original-written", "var v = 1\n    let z = both(held, (v@ref, 2))\n    v = 2\n    _ = read(z@ref)", "ComparisonLoanConflict_Kd: v = 2")]
    public void ALiteralBesideALentValueOfItsTypeIsLentAtTheTypeThatItBinds(string form, string statements, string records)
    {
        const string Declarations = "func rows<T>(x: Array<ref/T>) -> i32 => 1\nfunc last<T>(x: [2 of ref{origin a}/T]) -> ref{a}/T => x[1]\nfunc named<T>(x: Dictionary<string, ref/T>) -> i32 => 1\n" +
            "func part<T>(x: [2 of ref/T]) -> Option<T> => .None\nfunc both<s/T>(a: s/T, b: s/T) -> Option<T>\n    s is owner or ref\n    return .None\nfunc read<T>(x: ref/T) -> i32 => 1\n";
        CompilationTestHelper.AssertRecordsAtLines(form, Declarations + $"func t(c: bool, m: i32, n: i64, lent: ref/Array<i32>, pair: ref/(i32, i32), held: ref/(ref/i32, i32)) -> i32\n    {statements}\n    return 0\n()", records);
    }

    // SPEC 10.2 Temporaries, 3.6: the temporary that such a literal lends ends with its statement, so a result that keeps the layer is
    // refused where it is used later; the place of a reference goes on.
    [Theory]
    [InlineData("literal", "let z = keep(5, k, j)", true)]
    [InlineData("pair", "let z = keep((5, 6), t, j)", true)]
    [InlineData("application", "let z = give(j, (5, 6))", true)]
    [InlineData("reference", "let z = keep(r, k, j)", false)]
    public void TheTemporaryOfALiteralAtAnOriginalEndsWithItsStatement(string form, string statement, bool ended)
    {
        const string Declarations = "func keep<s/T, V>(a: s/T, b: T, c: s/V) -> s/T\n    s is owner or ref\n    return a@move\n" +
            "func give<s/T, V>(a: s/T, b: s{origin o}/V) -> s{o}/V\n    s is owner or ref\n    return b@move\nfunc look<W>(v: ref/W) -> i32 => 1\n";
        var typed = OnePlace.Replace("d: bool,", "d: bool, k: i32, r: ref/i32, j: ref/u8, t: (i32, i32),");
        CompilationTestHelper.AssertRecordsAtLines(form, Declarations + typed + $"    {statement}\n    return look(z)\n()", ended ? $"ComparisonLoanConflict_Kd: {statement}" : string.Empty);
    }

    // SPEC 10.8 (O-1326): a typed argument at a layer that other evidence forms, `y: s/U` over another pair's target, is evidence for
    // `U` like any other, so a `ref/i64` there and an `i64` at `U` disagree in every order of the declaration, whatever `s` admits. A literal is
    // none: it fits the target that stands, a reference too where the layer is `s/V` over a slot of its own.
    [Theory]
    [InlineData("reference", "s/W, t/U", "a: s/W", "b: s/U", "c: t/U", "k, q, l", "owner or ref", false)]
    [InlineData("reference-owner", "s/W, t/U", "a: s/W", "b: s/U", "c: t/U", "k, q, l", "owner", false)]
    [InlineData("reference-followed", "s/W, t/U", "a: s/W", "b: s/U", "c: t/U", "k, q@follow, l", "owner or ref", true)]
    [InlineData("value", "s/W, t/U", "a: s/W", "b: s/U", "c: t/U", "k, l, l", "owner or ref", true)]
    [InlineData("literal", "s/W, t/U", "a: s/W", "b: s/U", "c: t/U", "k, 5, l", "owner or ref", true)]
    [InlineData("literal-reference", "s/T, V", "a: s/T", "b: s/V", "c: V", "k, 5, r", "owner or ref", true)]
    public void ATypedArgumentAtAFormedLayerIsEvidenceInEveryOrder(string form, string slots, string first, string second, string third, string arguments, string semantics, bool valid)
    {
        string[] parameters = [first, second, third];
        var parts = arguments.Split(", ");
        foreach (var (a, b, c) in new[] { (0, 1, 2), (0, 2, 1), (1, 0, 2), (1, 2, 0), (2, 0, 1), (2, 1, 0) })
        {
            var statement = $"let z = total({parts[a]}, {parts[b]}, {parts[c]})";
            var program = $"func total<{slots}>({parameters[a]}, {parameters[b]}, {parameters[c]}) -> i32\n    s is {semantics}\n" + (slots.Contains("t/", StringComparison.Ordinal) ? "    t is owner\n" : string.Empty) +
                $"    return 1\nfunc use(k: i32, l: i64, r: ref/i32, q: ref/i64) -> i32\n    {statement}\n    return 0\n()";
            CompilationTestHelper.AssertRecordsAtLines(form, program, valid ? string.Empty : $"NoApplicableOverload_Kd: {statement}");
        }
    }

    // The Type that such a call takes alone, which its neighbour `make()` needs, is told by the same evidence: a literal, a call, and an
    // array literal, which is evidence at the original and is checked at the bare target.
    [Theory]
    [InlineData("literal", "same(5)", "6")]
    [InlineData("calls", "same(5)", "same(6)")]
    [InlineData("lists", "[same(5)]", "[5]")]
    public void ACallOverAPairTellsItsTypeAloneInEveryOrder(string form, string original, string target)
    {
        const string Declarations = "func split<s/T>(a: s/T, b: T) -> T\n    s is owner or ref\n    $abort(\"split\")\n" +
            "func turned<s/T>(b: T, a: s/T) -> T\n    s is owner or ref\n    $abort(\"turned\")\nfunc make<T>() -> T => $abort(\"make\")\n";
        CompilationTestHelper.AssertRecordsAtLines(form, Declarations + OnePlace + $"    let y = [split({original}, {target}), make()]\n    let z = [turned({target}, {original}), make()]\n    return 0\n()", string.Empty);
    }

    // SPEC 10.5.1 (PLAN G924, rulings 113 B1 and 115 B2): the valid twins of NestedInferenceHasOneBoundary's B1 and B2 rows generate: a
    // nested call or Case checked at the Type the defaults or an own Type fixed is completed there; completion skips only a part that failed.
    [Fact]
    public void ANestedPartCheckedAtTheFixedTypeGenerates()
    {
        const string Source = OwnTypeDeclarations + WrapOpt + "func mkT2<T>(x: T, w: (Option<T>, i32)) -> i32 => 0\nlet w = W.Make(1, mkNone())\n" +
            "require mkT(1, mkNone()) + mkT(identity(1), .None) + mkT2(1, (mkNone(), 2)) + mkT(1, wrapOpt(mkNone())) == 0 else => $abort(\"own\")";
        ScalarEmissionTest.EmitFixture("ApplicabilityChainOwnTypes", Source, string.Empty);
    }

    // SPEC 10.5.1, 14.9.2 (owner decision (1)): a control-flow argument that is no Literal is bound under the argument probe, which
    // reaches its result sources: literals beside only Never or waiting sources, or a waiting source call, make it Waiting, checked
    // against the selected candidate's Type; a typed source makes it independently typable.
    [Theory]
    [InlineData("take(if c => 1 else => stop())")]
    [InlineData("take(if c => identity(1) else => 2)")]
    [InlineData("take(if c => identity(1) else => identity(2))")]
    [InlineData("take(if c => 1 else => x)")]
    [InlineData("let k: i64 = keep(if c => identity(1) else => x)")]
    public void AControlFlowArgumentIsClassifiedByItsResultSources(string use)
    {
        var c = MinimalEmissionTest.Analyze(ControlFlowDeclarations + use);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    // SPEC 10.5.1 (the owner, 2026-10-26; DECISIONS BU-43): a control-flow argument is Literal when every result source other than Never
    // is a literal, Never supplying nothing at any position, and its default applies after selection; a join of Tuple or array results
    // that supplies no candidate is classified position by position, as a Tuple argument's elements are: a typed position is evidence at
    // its common Type, a literal one takes its default after selection, one Never in every source is none, and the selected candidate's
    // Type completes it. A join of Dictionary results is typed as a whole, as a Dictionary literal argument is.
    [Theory]
    [InlineData("keep(if c => (x, stop()) else => (stop(), x))", "(i64, i64)")]
    [InlineData("keep(if c => (x, stop()) else => (stop(), 5))", "(i64, i32)")]
    [InlineData("keep(if c => (x, stop()) else => (x, 5))", "(i64, i32)")]
    [InlineData("keep(if c => (5, 6) else => (7, 8))", "(i32, i32)")]
    [InlineData("keep(if c => [1, 2] else => [stop()])", "Array<i32>")]
    [InlineData("let o = Option.Some(if c => (5, 6) else => (7, 8))", "(i32, i32)")]
    [InlineData("g(if c => (x, stop()) else => (stop(), 5))", "(i64, i64)")]
    [InlineData("g(if c => (x, stop()) else => (x, 5))", "(i64, i64)")]
    [InlineData("g(if c => (5, 6) else => (7, 8))", "(i64, i64)")]
    [InlineData("g(if c => (x, stop()) else => (x, stop()))", "(i64, i64)")]
    [InlineData("takeArray(if c => [1, 2] else => [stop()])", "Array<i64>")]
    [InlineData("takeFill(if c => [2 of 5] else => [2 of stop()])", "[2 of i64]")]
    [InlineData("takeT(if c => (r, stop()) else => (x, stop()))", "(i64, i64)")]
    [InlineData("takeFn(if c => (func [x] () => x, stop()) else => (stop(), x))", "(() -> i64, i64)")]
    [InlineData("process(if c => [x, stop()] else => [stop(), x])", "[2 of i64]")]
    [InlineData("both(if c => (x, stop()) else => (stop(), 5))", "(i64, i64)")]
    [InlineData("both(if c => (x, stop()) else => (x, stop()))", "(i64, i64)")]
    [InlineData("first(if c => (5, stop()) else => (6, x))", "(i32, i64)")]
    [InlineData("keep((if c => (5, 6) else => (7, 8), x))", "(i32, i32)")]
    [InlineData("keep(if c => 5 else => stop())", "i32")]
    [InlineData("h(if c => 200 else => stop())", "i64")]
    [InlineData("keep(if c => [\"k\": (x, stop())] else => [\"k\": (stop(), x)])", "Dictionary<string, (i64, i64)>")]
    [InlineData("takeDict(if c => [\"k\": (x, stop())] else => [\"k\": (stop(), x)])", "Dictionary<string, (i64, i64)>")]
    [InlineData("keep(if c => [\"k\": 5] else => [\"k\": stop()])", "Dictionary<string, i32>")]
    [InlineData("first(if c => ([\"k\": 5], x) else => ([\"k\": stop()], x))", "(Dictionary<string, i32>, i64)")]
    public void AControlFlowArgumentsResultsAreClassifiedByPosition(string use, string type)
    {
        var c = MinimalEmissionTest.Analyze(ControlFlowDeclarations + use);
        Assert.Empty(c.Binding.Issues);
        var join = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IfKoto>().Last();
        Assert.Equal(type, TyCtxt.Name(join.TypeOf()!));
    }

    // SPEC 10.2.2 item 2 (PLAN G924 addendum): at an expected `ref/U` a returned value that is no borrow value is matched against U,
    // a returned `ref/T` against `ref/U`. A bare slot that no evidence binds is a returned value: `identity(1)` at `ref/i64` is
    // `identity<i64>`, its result the one temporary; an argument's Type stays established (`n: ref/i64` binds T = ref/i64).
    [Theory]
    [InlineData("kb1(identity(1))", "i64")]
    [InlineData("kb1(identity(m))", "i64")]
    [InlineData("kb1(identity(n))", "ref/i64")]
    public void ABareSlotResultAtAReferenceIsMatchedAgainstItsReferent(string use, string type)
    {
        var c = MinimalEmissionTest.Analyze("func identity<T>(value: T) -> T => value@move\nfunc kb1(x: ref/i64) -> i32 => 0\nfunc w(n: ref/i64, m: i64) -> i32 => " + use + "\n()");
        Assert.Empty(c.Binding.Issues);
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single(x => x.Method is IdentifierNameKoto { IdentifierName: "identity" });
        Assert.Equal(type, TyCtxt.Name(call.CallOf()!.TypeArguments[0]!));
    }

    // SPEC 10.5.1, 10.5.4 (DECISIONS BU-43): an anonymous function among a control-flow argument's results waits for the call, which
    // completes it as it completes a waiting argument at its position: at F it binds F, else it is checked against the selected
    // candidate's Type. A source holding it beside typed parts, also through a nested selection, waits with it and then takes the Type
    // its join forms part by part (SPEC 14.9.2 steps 2-3), a value read included. A Dictionary literal's keys and values are its parts
    // at their positions, as a Tuple's elements are (SPEC 10.5.1, 12.4.3; PLAN G980, BU-43 C1 deleted), so the same rule decides a join
    // of Dictionary literals with no function among its results (takeDictI; its misfit twin r6 is AControlFlowArgumentRanksAsItsKind's).
    [Theory]
    [InlineData("applyArg(if c => (func [] (v) => v, stop()) else => (stop(), x))")]
    [InlineData("applyOne(if c => func [] (v) => v else => stop())")]
    [InlineData("applyOne(if c => func [] (v: i64) -> i64 => v else => stop())")]
    [InlineData("applyOne(if c => (if c => func [] (v) => v else => stop()) else => stop())")]
    [InlineData("applyOne(if c => (if c => func [] (v: i64) -> i64 => v else => stop()) else => stop())")]
    [InlineData("keep(if c => func [] (v: i64) -> i64 => v else => stop())")]
    [InlineData("takeF(if c => func [] (v) => v else => stop())")]
    [InlineData("takeF(if c => func [] (v) => v else => func [] (w) => w)")]
    [InlineData("takeF(if c => func [] (v: i64) -> i64 => v else => func [] (w: i64) -> i64 => w)")]
    [InlineData("takeFn(if c => (func [x] () => x, x) else => (func [x] () => x + 1, x))")]
    [InlineData("first(if c => (func [] (v: i64) -> i64 => v, x) else => (stop(), stop()))")]
    [InlineData("first(if c => (func [] (v: i64) -> i64 => v, x) else => (stop(), x))")]
    [InlineData("first(if c => (func [x] () -> i64 => x, x) else => (stop(), x))")]
    [InlineData("first(if c => (func [] (v: i64) -> i64 => v, r) else => (stop(), x))")]
    [InlineData("first(if c => (func [] (v: i64) -> i64 => v, if c => x else => stop()) else => (stop(), x))")]
    [InlineData("first(if c => (if c => (func [] (v: i64) -> i64 => v, x) else => (stop(), x)) else => (stop(), x))")]
    [InlineData("applyArg(if c => (func [] (v) => v, x) else => (stop(), x))")]
    [InlineData("applyArg(if c => (func [] (v: i64) -> i64 => v, x) else => (stop(), x))")]
    [InlineData("takeD(if c => [\"k\": func [] (v: i64) -> i64 => v] else => stop())")]
    [InlineData("takeD([\"k\": func [] (v: i64) -> i64 => v])")]
    [InlineData("takeA(if c => [func [] (v: i64) -> i64 => v] else => stop())")]
    [InlineData("takeDictI(if c => [\"k\": 5] else => [\"k\": stop()])")] // G980 (SPEC 10.5.1, 14.9.2): the join's value position, part by part: `5` fits i64; stop() is Never.
    [InlineData("first(if c => (if c => (func [] (v: i64) -> i64 => v, x) else => (stop(), 5)) else => (stop(), 5))")]
    public void AnAnonymousFunctionAmongAControlFlowArgumentsResultsWaitsForTheCall(string use)
    {
        var c = MinimalEmissionTest.Analyze(ControlFlowDeclarations + use);
        Assert.Empty(c.Binding.Issues);
        Assert.All(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IfKoto>(), join => Assert.NotNull(join.TypeOf())); // Each join is decided.
    }

    // SPEC 10.5.1, 10.4: a Literal or waiting control-flow argument is no evidence and ranks equally at every candidate it fits; the
    // Literal fits a candidate only when every source does. Its results classified by position (the owner, 2026-10-26), a join ranks as
    // the Tuple argument of those positions does, a position Never in every source giving no Type at a slot that takes the whole. At an
    // open position a formed source that misfits a closed part (first's i64, a function at applyArg's Tuple) makes the one candidate
    // inapplicable, so the call's NoApplicableOverload_Kd is the one record (SPEC 14.9.2 step 1, 10.5.1; PLAN G814-5, Q13 class 4).
    [Theory]
    [InlineData("choose(if c => 1 else => 2)", nameof(DiagnosticCode.AmbiguousBinding_Kd), "choose(if c => 1 else => 2)")]
    [InlineData("h(if c => 100 else => stop())", nameof(DiagnosticCode.AmbiguousBinding_Kd), "h(if c => 100 else => stop())")]
    [InlineData("g((if c => 1 else => 2.0, x))", nameof(DiagnosticCode.NoApplicableOverload_Kd), "g((if c => 1 else => 2.0, x))")]
    [InlineData("tuples(if c => (5, 6) else => (7, 8))", nameof(DiagnosticCode.AmbiguousBinding_Kd), "tuples(if c => (5, 6) else => (7, 8))")]
    [InlineData("tuples(if c => (stop(), 5) else => (6, stop()))", nameof(DiagnosticCode.AmbiguousBinding_Kd), "tuples(if c => (stop(), 5) else => (6, stop()))")]
    [InlineData("keep(if c => (x, stop()) else => (x, stop()))", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "keep(if c => (x, stop()) else => (x, stop()))")]
    [InlineData("keep(if c => (5, stop()) else => (6, stop()))", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "keep(if c => (5, stop()) else => (6, stop()))")]
    [InlineData("takeDictI(if c => [\"k\": 5] else => [\"k\": 2.5])", nameof(DiagnosticCode.NoApplicableOverload_Kd), "takeDictI(if c => [\"k\": 5] else => [\"k\": 2.5])")] // G980 r6: 2.5 misfits i64 at the value's position.
    [InlineData("applyArg(if c => (func [] (v: bool) => v, stop()) else => (stop(), x))", nameof(DiagnosticCode.NoApplicableOverload_Kd), "applyArg(if c => (func [] (v: bool) => v, stop()) else => (stop(), x))")]
    [InlineData("takeF(if c => func [] (v: bool) => v else => stop())", nameof(DiagnosticCode.NoApplicableOverload_Kd), "takeF(if c => func [] (v: bool) => v else => stop())")]
    [InlineData("applyArg(if c => func [] (v) => v else => stop())", nameof(DiagnosticCode.NoApplicableOverload_Kd), "applyArg(if c => func [] (v) => v else => stop())")]
    [InlineData("applyArg(func [] (v) => v)", nameof(DiagnosticCode.NoApplicableOverload_Kd), "applyArg(func [] (v) => v)")] // PLAN G2824 (SPEC 10.5.1, 10.8): checked at its open Type `(F°, i64)`, the literal fits no Tuple, so the one candidate is inapplicable (UnboundTypeArgument_Kd before: the literal was held unchecked)
    [InlineData("takeT(if c => (r, stop()) else => (true, stop()))", nameof(DiagnosticCode.NoApplicableOverload_Kd), "takeT(if c => (r, stop()) else => (true, stop()))")]
    [InlineData("process(if c => [x, stop()] else => [stop(), x, x])", nameof(DiagnosticCode.NoApplicableOverload_Kd), "process(if c => [x, stop()] else => [stop(), x, x])")]
    [InlineData("first(if c => (func [] (v: i64) -> i64 => v, x) else => (func [] (w: i64) -> i64 => w, x))", nameof(DiagnosticCode.TypeMismatch_Kd), "if c => (func [] (v: i64) -> i64 => v, x) else => (func [] (w: i64) -> i64 => w, x)")]
    [InlineData("applyArg(if c => (func [] (v) => v, x) else => (func [] (w) => w, x))", nameof(DiagnosticCode.TypeMismatch_Kd), "if c => (func [] (v) => v, x) else => (func [] (w) => w, x)")]
    [InlineData("first(if c => (func [] (v: i64) -> i64 => v, x) else => (stop(), true))", nameof(DiagnosticCode.NoApplicableOverload_Kd), "first(if c => (func [] (v: i64) -> i64 => v, x) else => (stop(), true))")]
    [InlineData("first(if c => (func [] (v: i64) -> i64 => v, r) else => (stop(), true))", nameof(DiagnosticCode.NoApplicableOverload_Kd), "first(if c => (func [] (v: i64) -> i64 => v, r) else => (stop(), true))")]
    [InlineData("applyArg(if c => (func [] (v: bool) => v, x) else => (stop(), x))", nameof(DiagnosticCode.NoApplicableOverload_Kd), "applyArg(if c => (func [] (v: bool) => v, x) else => (stop(), x))")]
    [InlineData("keep(if c => (func [] (v: i64) -> i64 => v, x) else => (stop(), x))", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "keep(if c => (func [] (v: i64) -> i64 => v, x) else => (stop(), x))")]
    [InlineData("keep((func [] (v: i64) -> i64 => v, x))", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "keep((func [] (v: i64) -> i64 => v, x))")]
    [InlineData("first(if c => (if c => (5, x) else => (stop(), true)) else => (stop(), x))", nameof(DiagnosticCode.NoApplicableOverload_Kd), "first(if c => (if c => (5, x) else => (stop(), true)) else => (stop(), x))")]
    [InlineData("first(if c => (if c => (func [] (v: i64) -> i64 => v, x) else => (stop(), true)) else => (stop(), x))", nameof(DiagnosticCode.NoApplicableOverload_Kd), "first(if c => (if c => (func [] (v: i64) -> i64 => v, x) else => (stop(), true)) else => (stop(), x))")]
    [InlineData("first(if c => (func [] (v: i64) -> i64 => v, 5) else => (func [] (w: i64) -> i64 => w, 2.5))", nameof(DiagnosticCode.NoApplicableOverload_Kd), "first(if c => (func [] (v: i64) -> i64 => v, 5) else => (func [] (w: i64) -> i64 => w, 2.5))")]
    [InlineData("takeD(if c => (if c => [\"k\": missing] else => [\"k\": stop()]) else => [\"k\": x])", nameof(DiagnosticCode.UnresolvedBinding_Kd), "missing")]
    [InlineData("applyArg(([\"k\": func [] (v) => v], x))", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "applyArg(([\"k\": func [] (v) => v], x))")] // G980-3 u3 (from `v`): the closure waits for the call and rests on its record (its Dictionary is held at the atom F°, the place rule).
    [InlineData("applyArg(if c => ([\"k\": func [] (v: i64) -> i64 => v], x) else => (stop(), x))", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "applyArg(if c => ([\"k\": func [] (v: i64) -> i64 => v], x) else => (stop(), x))")] // G980 A3 (SPEC 10.8; F's ruling 19 P1 (a)): the closure fills no slot.
    [InlineData("first(if c => ([\"k\": func [] (v: i64) -> i64 => v], x) else => (stop(), x))", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "first(if c => ([\"k\": func [] (v: i64) -> i64 => v], x) else => (stop(), x))")] // G980 A4 (SPEC 10.8; F's ruling 19 P1 (a)), as its Tuple twin keep(...).
    public void AControlFlowArgumentRanksAsItsKind(string use, string code, string at)
    {
        var source = ControlFlowDeclarations + use + "\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((code, at), (error.Code, source.Substring(error.Span!.Value.Start, error.Span.Value.Length)));
    }

    // SPEC 23.1.2 (DECISIONS BU-43, BU-79): a held join's own conflict among its typed parts is its one record (`at`), as above: the
    // enclosing control-flow argument rests on it, and the call on that argument (R7-E5 c4-node: each end without a Type names its read).
    [Theory]
    [InlineData("first(if c => (if c => (func [] (v: i64) -> i64 => v, 5) else => (func [] (w: i64) -> i64 => w, 6)) else => (stop(), x))", "if c => (func [] (v: i64) -> i64 => v, 5) else => (func [] (w: i64) -> i64 => w, 6)")]
    [InlineData("first(if c => (if c => (func [] (v: i64) -> i64 => v, x) else => (func [] (w: i64) -> i64 => w, x)) else => (stop(), x))", "if c => (func [] (v: i64) -> i64 => v, x) else => (func [] (w: i64) -> i64 => w, x)")]
    [InlineData("applyArg(if c => (if c => (func [] (v) => v, x) else => (func [] (w) => w, x)) else => (stop(), x))", "if c => (func [] (v) => v, x) else => (func [] (w) => w, x)")]
    [InlineData("first(if c => (if c => (func [] (v: i64) -> i64 => v, x) else => (func [] (w: i64) -> i64 => w, stop())) else => (stop(), x))", "if c => (func [] (v: i64) -> i64 => v, x) else => (func [] (w: i64) -> i64 => w, stop())")]
    [InlineData("first(if c => ((if c => func [] (v: i64) -> i64 => v else => func [] (w: i64) -> i64 => w), x) else => (stop(), x))", "if c => func [] (v: i64) -> i64 => v else => func [] (w: i64) -> i64 => w")]
    [InlineData("first(if c => (if c => (if c => (func [] (v: i64) -> i64 => v, x) else => (func [] (w: i64) -> i64 => w, x)) else => (stop(), x)) else => (stop(), x))", "if c => (func [] (v: i64) -> i64 => v, x) else => (func [] (w: i64) -> i64 => w, x)")]
    public void AHeldJoinsOwnConflictIsReportedAlone(string use, string at)
    {
        var source = ControlFlowDeclarations + use + "\n";
        var shown = DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, source.Substring(x.Span!.Value.Start, x.Span.Value.Length)));
        Assert.Equal([(nameof(DiagnosticCode.TypeMismatch_Kd), at)], shown);
    }

    // The same ranking for a closure position whose result mismatches (`true`), and, as an independent failure (SPEC 23.1.2; M's Q13
    // call on PLAN G442), A1's record where takeFn receives the join's value: no path reaches the call, and the first arm leaves its
    // Never part unplaced (SPEC 14.10.3, 15.1.3; the owner's O-99 (a)).
    [Fact]
    public void AControlFlowArgumentRanksAsItsKindBesideItsUnplacedPart()
    {
        const string use = "takeFn(if c => (func [x] () => true, stop()) else => (stop(), x))";
        var source = ControlFlowDeclarations + use + "\n";
        Assert.Equal(
            [(nameof(DiagnosticCode.UninitializedPlace_Kd), use), (nameof(DiagnosticCode.TypeMismatch_Kd), "true")],
            DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, source.Substring(x.Span!.Value.Start, x.Span.Value.Length))));
    }

    // SPEC 23.1.2 (DECISIONS BU-79, rule W, and its G455 amendment): a failed part is a wildcard and no evidence, and beside an
    // unbound failed part the call's outcomes that read its Type, F unbound here, rest on it, so the part's own record (`missing`)
    // is the one record, as `identity(undefinedName)`'s below. A Tuple's, an array's and a Dictionary's part rest F alike (SPEC 10.5.1;
    // PLAN G980, F's ruling G980-3, which replaced the Dictionary closure rows, now waiting for the call, with these).
    [Theory]
    [InlineData("applyArg((missing, x))")]
    [InlineData("applyArg(([missing], x))")]
    [InlineData("applyArg(([\"k\": missing], x))")]
    public void AFailedPartIsAWildcardAndTheCallsInferenceRestsOnIt(string use)
    {
        var source = ControlFlowDeclarations + use + "\n";
        var shown = DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Code + " " + source.Substring(x.Span!.Value.Start, x.Span.Value.Length));
        Assert.Equal(["UnresolvedBinding_Kd missing"], shown);
    }

    // SPEC 10.1, 10.5.4, 23.1.2 (F's ruling 90, which revises ruling 49 (a); PLAN R1e): an unselected call's anonymous function stays
    // unbound, so a later attempt of the call reads what the first read; its omitted parameter Type, which the call's slot would supply,
    // rests on the call's record (rule W), so `v` gives none. An independent failure in its body (`missing`) is reported beside the
    // call's record: the body is checked once in the pass, unpublished (Binding.Closures' CheckUnselectedClosure; F's ruling R1E-6). A
    // failure that reads `v`, whose Type no selection gave, rests on that input (`v.missing`: none, SPEC 23.1.2). A Dictionary value's
    // anonymous function is such a part, as a Tuple element's is (SPEC 10.5.1, 10.8; PLAN G980, F's ruling G980-3).
    [Theory]
    [InlineData("keep((func [] (v) => missing, x))", "UnboundTypeArgument_Kd keep((func [] (v) => missing, x))", "UnresolvedBinding_Kd missing")]
    [InlineData("keep((func [] (v) => v, x))", "UnboundTypeArgument_Kd keep((func [] (v) => v, x))")]
    [InlineData("keep((func [] (v) => v.missing, x))", "UnboundTypeArgument_Kd keep((func [] (v) => v.missing, x))")]
    [InlineData("applyArg(([\"k\": func [] (v) => missing], x))", "UnboundTypeArgument_Kd applyArg(([\"k\": func [] (v) => missing], x))", "UnresolvedBinding_Kd missing")] // b-u3m, the owner's O-566 (a): G980's Dictionary form, restored by R1e.
    [InlineData("applyArg(if c => ([\"k\": func [] (v) => v], x) else => (stop(), x))", "UnboundTypeArgument_Kd applyArg(if c => ([\"k\": func [] (v) => v], x) else => (stop(), x))")] // G980-3 u1: a Dictionary value waits for the call (SPEC 10.8), so `v`'s former record goes.
    [InlineData("applyArg(if c => ([\"k\": func [] (v) => v], 2.5) else => (stop(), 2.5))", "NoApplicableOverload_Kd applyArg(if c => ([\"k\": func [] (v) => v], 2.5) else => (stop(), 2.5))")] // G980-3 u2: as u1; 2.5 misfits i64 (PLAN G814-5).
    public void AnUnselectedCallsClosureStaysUnbound(string use, params string[] records)
    {
        var source = ControlFlowDeclarations + use + "\n";
        var shown = DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Code + " " + source.Substring(x.Span!.Value.Start, x.Span.Value.Length)).Order();
        Assert.Equal(records.Order(), shown);
    }

    // SPEC 23.1.2, 10.4 (U1.6h-3'): a join of Tuple results fits `take(i64)` whatever its failed part is, so the call's
    // NoApplicableOverload_Kd is independent and stands beside `missing`'s record (formerly `missing`'s alone, a dependent suppression);
    // its twin with `x` for `missing` gives the call's record alone.
    [Theory]
    [InlineData("take(if c => ((if c => missing else => x), stop()) else => (stop(), x))", new[] { nameof(DiagnosticCode.NoApplicableOverload_Kd), nameof(DiagnosticCode.UnresolvedBinding_Kd) })]
    [InlineData("take(if c => ((if c => x else => x), stop()) else => (stop(), x))", new[] { nameof(DiagnosticCode.NoApplicableOverload_Kd) })]
    public void ATupleJoinFitsNoScalarParameterWhateverItsFailedPartIs(string use, string[] codes)
    {
        var source = ControlFlowDeclarations + use + "\n";
        Assert.Equal(codes, DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code).Order());
    }

    // SPEC 23.1.2 (DECISIONS BU-43): an unreadable character literal in a call's join is bound as `char`, so the call keeps its own record
    // beside the lexer's, as its Tuple twin does.
    [Theory]
    [InlineData("takeCI(if c => ('ab', stop()) else => (stop(), true))")]
    [InlineData("takeCI(('ab', true))")]
    public void AnUnreadableLiteralInAJoinKeepsItsCallsRecord(string use)
    {
        var source = ControlFlowDeclarations + use + "\n";
        Assert.Contains(DiagnosticCorpus.Check(source).Diagnostics, static x => x.Code == nameof(DiagnosticCode.NoApplicableOverload_Kd));
    }

    // SPEC 23.1.2 (DECISIONS BU-43): in a call's join, a defaults conflict of a nested join is reported beside an independent failure of
    // the enclosing join, as outside a call; since K's SPEC 10.5.1 checks each source at the candidate's Type (PLAN G924 AF-3b, design
    // R2.1), `2.5` at `i64` makes `takeT` inapplicable, so that record is the call's NoApplicableOverload_Kd beside `missing`'s.
    [Fact]
    public void AWaitingJoinsOwnConflictInACallIsReportedBesideAnotherFailure()
    {
        var source = ControlFlowDeclarations + "takeT(if c => (if c => (5, x) else => (2.5, stop())) else => (missing, x))\n";
        var codes = DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code).Order();
        Assert.Equal([nameof(DiagnosticCode.NoApplicableOverload_Kd), nameof(DiagnosticCode.UnresolvedBinding_Kd)], codes);
    }

    // SPEC 23.1.2 (DECISIONS BU-43, BU-79): at a call that selects none, a held join's own Conflict is its one record, and the enclosing
    // join rests on it (its own verdict over a failed child). Under rule W (the owner, 2026-11-02) a waited source of the failed join is
    // linked to nothing: U1.6h-3' fix (a)'s links are superseded. A source bound before the join decides, `["k": stop()]`, rests on
    // nothing.
    [Fact]
    public void AHeldJoinsOwnConflictIsItsCallsOneRecord()
    {
        var c = CompilationTestHelper.ParseSuccess(ControlFlowDeclarations +
            "first(if c => (if c => (func [] (v: i64) -> i64 => v, x) else => (func [] (w: i64) -> i64 => w, x)) else => (stop(), x))\n");
        c.Binding.Bind(BindingMode.Final);
        var joins = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IfKoto>().ToArray();
        Assert.Same(joins[1], Assert.Single(c.Binding.Issues).Node);
        var source = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<TupleLiteralKoto>().First(x => x.Elements[0] is FunctionKoto).Parent!; // The expression body.
        Assert.DoesNotContain(c.Binding.FailureCauses(source) ?? [], x => x.Subject == SourceRef.Written(joins[1]));
        Assert.Same(joins[1], c.SyntaxOf(Assert.Single(c.Binding.FailureCauses(joins[0])!).Subject));
        var dictionaries = MinimalEmissionTest.Analyze(ControlFlowDeclarations +
            "takeD(if c => (if c => [\"k\": missing] else => [\"k\": stop()]) else => [\"k\": x])\n");
        var dictionary = KotoTree.Walk(dictionaries.Kotonoha.RootKoto).OfType<DictionaryLiteralKoto>().Single(x => x.ToString() == "[\"k\": stop()]");
        Assert.Null(dictionaries.Binding.FailureCauses(dictionary));
    }

    // SPEC 23.1.2, 10.1: a call that selects no candidate, or whose selected candidate fails, still binds its Literal and waiting
    // control-flow parts on their own, so their own problems are reported beside the call's record, once; nothing is selected again.
    [Theory]
    [InlineData("choose(if ready => 1 else => 0)", nameof(DiagnosticCode.AmbiguousBinding_Kd), "choose(if ready => 1 else => 0)")]
    [InlineData("missingCall(if ready => 1 else => 0)", nameof(DiagnosticCode.UnresolvedBinding_Kd), "missingCall")]
    [InlineData("choose(identity(if ready => 1 else => 0))", nameof(DiagnosticCode.AmbiguousBinding_Kd), "choose(identity(if ready => 1 else => 0))")]
    [InlineData("pair((if ready => 1 else => 2, 3))", nameof(DiagnosticCode.AmbiguousBinding_Kd), "pair((if ready => 1 else => 2, 3))")]
    public void AFailedCallStillReportsItsPartsOwnProblems(string use, string code, string at)
    {
        var source = ControlFlowDeclarations + "func pair(value: (i32, i32)) -> () => ()\nfunc pair(value: (i64, i64)) -> () => ()\n" + use + "\n";
        var found = DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, source.Substring(x.Span!.Value.Start, x.Span.Value.Length)));
        Assert.Equal([(code, at), (nameof(DiagnosticCode.UnresolvedBinding_Kd), "ready")], found);
    }

    // SPEC 23.1.2, 10.1 (DECISIONS U4b, PLAN G421): a call or Case construction that stops before some of its parts (a value call's
    // failed callee, explicit Type arguments, arity or label, an earlier failed argument; a construction's earlier failed payload) binds
    // each of them on its own, a nested call that defers there included, outside its selection: its own problems are reported, and
    // the call's own record (a payload callee's located Unsupported_Kd) rests on none of them, nor on a part its completion already
    // reached (a contextual Case's payload, a control-flow part, a Tuple element). A named or method call prepares every argument
    // first. Each row: Binding's errors.
    [Theory]
    [InlineData("func call(r: ref/(rc/((ref/i32) -> ()))) -> () => r@follow(undefinedName)\n", "Unsupported_Kd r@follow; UnresolvedBinding_Kd undefinedName")]
    [InlineData("func call(r: ref/(rc/((ref/i32) -> ()))) -> () => r@follow(1 + true)\n", "Unsupported_Kd r@follow; NonNumericOperand_Kd 1 + true")]
    [InlineData("func call(r: ref/(rc/((ref/i32) -> ())), p: ref/i32) -> () => r@follow(p)\n", "Unsupported_Kd r@follow")]
    [InlineData("func call(r: ref/(rc/((Option<i32>) -> ()))) -> () => r@follow(.Some(undefinedName))\n", "Unsupported_Kd r@follow; UnresolvedBinding_Kd undefinedName")]
    [InlineData("func call(c: bool, r: ref/(rc/((i32) -> ()))) -> () => r@follow(if c => undefinedName else => 1)\n", "Unsupported_Kd r@follow; UnresolvedBinding_Kd undefinedName")]
    [InlineData("func call(r: ref/(rc/((Option<i32>) -> i32))) -> i32\n    let v = r@follow(.Some(undefinedName))\n    return v + 1\n", "Unsupported_Kd r@follow; UnresolvedBinding_Kd undefinedName")]
    [InlineData("func call(r: ref/(rc/(((i32, i32)) -> ()))) -> () => r@follow((undefinedName, 1))\n", "Unsupported_Kd r@follow; UnresolvedBinding_Kd undefinedName")]
    [InlineData("func f() -> ()\n    let t: string = \"a\"\n    let c = func [t@move] (w: ref/i32) -> ()\n        let u = t@move\n        return\n    c(undefinedName)\n", "TransferRequired_Kd c; UnresolvedBinding_Kd undefinedName")]
    [InlineData("func f(g: (i32, i32) -> ()) -> ()\n    g(undefinedName)\n", "NoApplicableOverload_Kd g(undefinedName); UnresolvedBinding_Kd undefinedName")]
    [InlineData("func f(g: (i32, i32) -> ()) -> ()\n    g(undefinedName, 1 + true)\n", "UnresolvedBinding_Kd undefinedName; NonNumericOperand_Kd 1 + true")]
    [InlineData("func f(g: (i32) -> ()) -> ()\n    g(v: 1 + true)\n", "NoApplicableOverload_Kd g(v: 1 + true); NonNumericOperand_Kd 1 + true")]
    [InlineData("func f(g: (i32) -> ()) -> ()\n    g<i32>(1 + true)\n", "NoApplicableOverload_Kd g<i32>(1 + true); NonNumericOperand_Kd 1 + true")]
    [InlineData("func f(g: (i32, i32) -> ()) -> ()\n    g(1 + true, undefinedName)\n", "NonNumericOperand_Kd 1 + true; UnresolvedBinding_Kd undefinedName")]
    [InlineData("enum E\n    A(i32, i32)\nfunc f() -> E\n    return .A(1 + true, undefinedName)\n", "NonNumericOperand_Kd 1 + true; UnresolvedBinding_Kd undefinedName")]
    [InlineData("enum E\n    A(i32, i32)\nfunc f() -> E\n    return E.A(true, undefinedName)\n", "TypeMismatch_Kd E.A(true, undefinedName); UnresolvedBinding_Kd undefinedName")]
    [InlineData("enum E\n    A(i32)\nfunc f() -> E\n    return E.A<i32>(1 + true)\n", "NotCallable_Kd E.A<i32>(1 + true); NonNumericOperand_Kd 1 + true")]
    [InlineData("func wrap<T>(v: Option<i32>) -> T => $abort(\"x\")\nfunc f(g: (i32, i32) -> ()) -> ()\n    g(undefinedName, wrap(.Some(undefinedName2)))\n", "UnresolvedBinding_Kd undefinedName; UnresolvedBinding_Kd undefinedName2")]
    [InlineData("func wrap<T>(v: Option<i32>) -> T => $abort(\"x\")\nfunc take(v: i32, w: i32) -> () => ()\nfunc f() -> ()\n    take(undefinedName, wrap(.Some(undefinedName2)))\n", "UnresolvedBinding_Kd undefinedName; UnresolvedBinding_Kd undefinedName2")]
    [InlineData("func take(v: i32, w: i32) -> () => ()\nfunc f() -> ()\n    take(undefinedName, 1 + true)\n", "UnresolvedBinding_Kd undefinedName; NonNumericOperand_Kd 1 + true")]
    [InlineData("struct H\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func m(self: ref/Self, v: i32, w: i32) -> () => ()\nfunc f(h: ref/H) -> ()\n    h.m(undefinedName, 1 + true)\n", "UnresolvedBinding_Kd undefinedName; NonNumericOperand_Kd 1 + true")]
    public void AStoppedCallBindsTheRestOfItsPartsOnTheirOwn(string source, string errors)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        c.Bind();
        Assert.Equal(errors, string.Join("; ", CompilationTestHelper.BindingErrors(c).Select(x => $"{x.Code} {source.Substring(x.Span.Start, x.Span.Length)}")));
    }

    // SPEC 10.1, 10.1.1, 7.4.4, 23.1.2 (DECISIONS BU-79's G455 amendment, PLAN G500): beside an unprepared argument (an unbound failed
    // part) a named, method, constructor or constraint-based value call runs only the checks SPEC 10.1 makes before inference, which
    // read no argument's Type: the acquisition-shape contracts (7.4.4), the explicit Type arguments' own records, and NoApplicable when
    // no candidate passes step 1 (the explicit Type arguments' count and kinds) and step 2 (argument matching, 10.1.1's `!` boundary
    // included). Every other outcome rests on the part, in either argument order (the rows after `pair<3, Undefined>(5)`); the records
    // lost so are PLAN G500's. Step 1 judges every kind before a failed Type argument rests (`pair<Undefined, 3>(5)`, no unprepared
    // argument). A plain value call judges MapValueCallArguments before any part (PLAN G494 unit 2), so `g(undefinedName, v: 1)`
    // reports its NoApplicable as `g(v: 1, undefinedName)` does. Each row: Binding's errors.
    [Theory]
    [InlineData("func take(v: i32, w: i32) -> () => ()\nfunc f() -> ()\n    take(undefinedName)\n", "NoApplicableOverload_Kd take(undefinedName); UnresolvedBinding_Kd undefinedName")]
    [InlineData("func take1(v: i32) -> () => ()\nfunc f() -> ()\n    take1(undefinedName, 2)\n", "NoApplicableOverload_Kd take1(undefinedName, 2); UnresolvedBinding_Kd undefinedName")]
    [InlineData("func take1(v: i32) -> () => ()\nfunc f() -> ()\n    take1(1, undefinedName)\n", "NoApplicableOverload_Kd take1(1, undefinedName); UnresolvedBinding_Kd undefinedName")]
    [InlineData("func take(v: i32, w: i32) -> () => ()\nfunc f() -> ()\n    take(w: undefinedName)\n", "NoApplicableOverload_Kd take(w: undefinedName); UnresolvedBinding_Kd undefinedName")]
    [InlineData("func takeD(v: i32, w: i32, z: i32 = 0) -> () => ()\nfunc f() -> ()\n    takeD(undefinedName)\n", "NoApplicableOverload_Kd takeD(undefinedName); UnresolvedBinding_Kd undefinedName")]
    [InlineData("func takeG<T>(v: T, w: T) -> () => ()\nfunc f() -> ()\n    takeG(undefinedName)\n", "NoApplicableOverload_Kd takeG(undefinedName); UnresolvedBinding_Kd undefinedName")]
    [InlineData("struct H\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func m(self: ref/Self, v: i32, w: i32) -> () => ()\nfunc f(h: ref/H) -> ()\n    h.m(undefinedName)\n", "NoApplicableOverload_Kd h.m(undefinedName); UnresolvedBinding_Kd undefinedName")]
    [InlineData("func take(v: i32, w: i32) -> () => ()\nfunc take(v: i64, w: i64, x: i64) -> () => ()\nfunc f() -> ()\n    take(undefinedName)\n", "NoApplicableOverload_Kd take(undefinedName); UnresolvedBinding_Kd undefinedName")]
    [InlineData("func other(v: i32) -> i32 => v\nfunc take(v: i32, w: i32) -> () => ()\nfunc f() -> ()\n    take(other(true))\n", "NoApplicableOverload_Kd take(other(true)); NoApplicableOverload_Kd other(true)")]
    [InlineData("func take(v: (i32, i32), w: i32) -> () => ()\nfunc f() -> ()\n    take((undefinedName, 1))\n", "NoApplicableOverload_Kd take((undefinedName, 1)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("func both<F>(action: ref/F) -> i32\n    F is Callable<(i32, i32) -> i32>\n    F is Callable<(i64, i64) -> i32>\n    return action(undefinedName)\n", "NoApplicableOverload_Kd action(undefinedName); UnresolvedBinding_Kd undefinedName")]
    [InlineData("struct P\n    public var a: i32\n    public var b: i32\n    public init(a: i32, b: i32)\n        self.a = a\n        self.b = b\nfunc k() -> P\n    return P.init(undefinedName)\n", "NoApplicableOverload_Kd P.init(undefinedName); UnresolvedBinding_Kd undefinedName")]
    [InlineData("struct C<T>\n    public init(value: (T, i32), code: i32) => ()\n    public init(value: ref/(i64, T), name: string) => ()\nfunc k() -> ()\n    let c = C.init(undefinedName, 0)\n", "UnprovenAcquisitionCorrelation_Kd C.init(undefinedName, 0); UnresolvedBinding_Kd undefinedName")]
    [InlineData("struct C<T>\n    public init(value: (T, i32), code: i32) => ()\n    public init(value: ref/(i64, T), name: string) => ()\nfunc k() -> ()\n    let c = C.init(undefinedName)\n", "UnprovenAcquisitionCorrelation_Kd C.init(undefinedName); UnresolvedBinding_Kd undefinedName")]
    [InlineData("func takeG<T>(v: T, w: T) -> () => ()\nfunc f() -> ()\n    takeG<Undefined>(undefinedName)\n", "UnresolvedBinding_Kd Undefined; UnresolvedBinding_Kd undefinedName")]
    [InlineData("func takeG<T>(v: T, w: T) -> () => ()\nfunc f() -> ()\n    takeG<i32, i32>(undefinedName, 1)\n", "NoApplicableOverload_Kd takeG<i32, i32>(undefinedName, 1); UnresolvedBinding_Kd undefinedName")]
    [InlineData("func takeG<T>(v: T, w: T) -> () => ()\nfunc f() -> ()\n    takeG<3>(undefinedName, 1)\n", "NoApplicableOverload_Kd takeG<3>(undefinedName, 1); UnresolvedBinding_Kd undefinedName")]
    [InlineData("func pair<T, U>(v: T) -> () => ()\nfunc f() -> ()\n    pair<Undefined, 3>(5)\n", "NoApplicableOverload_Kd pair<Undefined, 3>(5); UnresolvedBinding_Kd Undefined")]
    [InlineData("struct Item\n    public var value: i32\n    public init(value: i32) => self.value = value\nfunc put<T>(target: uniq/T ! with as value: T) -> () => ()\nvar owner = Item.init(1)@rc\nvar other = Item.init(2)\nput(owner@follow@uniq, other@uniq)\n", "NoApplicableOverload_Kd put(owner@follow@uniq, other@uniq); SharedPathAccess_Kd owner@follow")]
    [InlineData("func pair<T, U>(v: T) -> () => ()\nfunc f() -> ()\n    pair<3, Undefined>(5)\n", "NoApplicableOverload_Kd pair<3, Undefined>(5); UnresolvedBinding_Kd Undefined")]
    [InlineData("func takeD2(v: i32, w: i32 = 0) -> () => ()\nfunc f() -> ()\n    takeD2(undefinedName)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("func take(v: i32, w: i32) -> () => ()\nfunc take(v: bool) -> () => ()\nfunc f() -> ()\n    take(undefinedName)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("func both<F>(action: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    F is Callable<(bool, bool) -> i32>\n    return action(undefinedName)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("func take(v: i32) -> () => ()\nfunc take(v: i64) -> () => ()\nfunc f() -> ()\n    take(undefinedName)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("func identity<T>(v: T) -> T => v@move\nfunc f() -> ()\n    _ = identity(undefinedName)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("func both<F>(action: ref/F) -> i32\n    F is Callable<(i32, i32) -> i32>\n    F is Callable<(i64, i64) -> i32>\n    return action(true, undefinedName)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("func both<F>(action: ref/F) -> i32\n    F is Callable<(i32, i32) -> i32>\n    F is Callable<(i64, i64) -> i32>\n    return action(undefinedName, true)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("func take(v: i32, w: i32) -> () => ()\nfunc f() -> ()\n    take(true, undefinedName)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("func f(g: (i32, i32) -> ()) -> ()\n    g(undefinedName, v: 1)\n", "NoApplicableOverload_Kd g(undefinedName, v: 1); UnresolvedBinding_Kd undefinedName")]
    public void ACallBesideAFailedPartReportsWhatReadsNoArgumentType(string source, string errors)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        c.Bind();
        Assert.Equal(errors, string.Join("; ", CompilationTestHelper.BindingErrors(c).Select(x => $"{x.Code} {source.Substring(x.Span.Start, x.Span.Length)}")));
    }

    // SPEC 23.1.2 (PLAN G421): as above, a part with a syntax error that the completion reaches is no prerequisite of the stopped call,
    // so the call's own record stays direct beside the syntax error. Each row: the published errors.
    [Theory]
    [InlineData("func call(r: ref/(rc/((Option<i32>) -> ()))) -> () => r@follow(.Some(1 +))\n", "Unsupported_Kd r@follow; ExpectedSyntax_Kd )")]
    [InlineData("func call(c: bool, r: ref/(rc/((i32) -> ()))) -> () => r@follow(if c => 1 + else => 1)\n", "Unsupported_Kd r@follow; ExpectedSyntax_Kd else")]
    [InlineData("func f(g: (i32, i32) -> ()) -> ()\n    g(v: 1, undefinedName)\n", "NoApplicableOverload_Kd g(v: 1, undefinedName); MisplacedSyntax_Kd undefinedName")]
    public void AStoppedCallsRecordRestsOnNoRecoveredPart(string source, string errors)
    {
        var c = CompilationTestHelper.Parse(source);
        c.Bind();
        Assert.Equal(errors, string.Join("; ", CompilationTestHelper.BindingErrors(c).Select(x => $"{x.Code} {source.Substring(x.Span.Start, x.Span.Length)}")));
    }

    // SPEC 10.5.1, 10.2.1 (the owner, 2026-10-26): a literal position of a join argument takes its first literal's default after
    // selection, which each of its literals must fit: the misfit is the literal's own record, as for a scalar control-flow argument.
    [Theory]
    [InlineData("keep(if c => 1 else => 2.5)")]
    [InlineData("keep(if c => (1, stop()) else => (2.5, x))")]
    public void ALiteralPositionsDefaultIsCheckedAtEachLiteral(string use)
    {
        var source = ControlFlowDeclarations + use + "\n";
        var errors = DiagnosticCorpus.Check(source).Diagnostics.Where(static x => x.Code != nameof(DiagnosticCode.PrerequisiteUnavailable_Kd));
        var error = Assert.Single(errors);
        Assert.Equal((nameof(DiagnosticCode.TypeMismatch_Kd), "2.5"), (error.Code, source.Substring(error.Span!.Value.Start, error.Span.Value.Length)));
    }

    [Fact]
    public void AResultOnlyOriginKeepsItsInvariantOccurrencesCorrelated()
    {
        const string Source = "func constant() -> (uniq{origin a}/ref{origin s}/i32, uniq{origin b}/ref{s}/i32) => $abort(\"never\")\n" +
            "func reject(x: ref/i32, y: ref/i32) -> ()\n    let c = constant\n    let f: () -> (uniq{x}/ref{x}/i32, uniq{y}/ref{y}/i32) = c\npublic func main() -> () => ()";
        var rejected = DiagnosticCorpus.Check(Source);
        Assert.False(rejected.Accepted);
        var error = Assert.Single(rejected.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnprovenOriginContract_Kd), error.Code);
        // A comparison's solve judges no bound (PLAN G492-a (iii)), but `s`'s own equality fails: its partners `x` and `y` are not proven
        // equal, so `s` is not solved and the comparison's record is that equality, the solve's published fact (G1128 R1.3 (i), G147
        // ruling 43 (4)), never `b`'s relation over `s`'s held value; in either member order.
        Assert.Equal("the result requires x == y, which is not proven", error.Label);
        Assert.True(DiagnosticCorpus.Check(Source.Replace("{y}", "{x}", StringComparison.Ordinal)).Accepted);
        var swapped = DiagnosticCorpus.Check(Source.Replace(
            "(uniq{x}/ref{x}/i32, uniq{y}/ref{y}/i32)", "(uniq{y}/ref{y}/i32, uniq{x}/ref{x}/i32)", StringComparison.Ordinal));
        Assert.Equal("the result requires y == x, which is not proven", Assert.Single(swapped.Diagnostics).Label);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANamedUniversalIsInstantiatedAtTheRequiredInput(bool callable)
    {
        var declaration = callable ? "func run<T, F>(value: T, f: ref/F) -> T\n    F is Callable<(T) -> T>\n    return f(value@move)\n"
            : "func run<T>(value: T, f: (T) -> T) -> T => f(value@move)\n";
        ScalarEmissionTest.EmitFixture("ApplicabilityChainNamed" + callable, "func pick(n: ref{origin a}/i32) -> ref{a}/i32 => n\n" + declaration + "let local: i32 = 7\nrequire run(local@ref, pick)@follow == 7 else => $abort(\"named\")", string.Empty);
    }

    [Fact]
    public void ANestedExpectationCanBindTheWholeResultSlot()
        => Assert.True(DiagnosticCorpus.Check("func make<T>() -> T => $abort(\"never\")\nfunc keep(n: i64) -> i64 => n\nfunc caller() -> i64 => keep(make())\npublic func main() -> () => ()").Accepted);

    [Fact]
    public void TheFailedDeclarationRecordReachesEveryOutputAndKeepsIndependentErrors()
    {
        const string Source = "func f(x: Option<ref{nosuch.at}/i32>, y: i32) -> i32 => 1\nfunc f(x: Option<ref{static}/i32>, y: i32) -> i32 => 3\n" +
            "func g(p: ref/i32) -> i32 => f(.Some(p), 1)\npublic func main() -> ()\n    let x = missing";
        var check = DiagnosticCorpus.Check(Source);
        Assert.Equal([nameof(DiagnosticCode.InvalidOriginBinding_Kd), nameof(DiagnosticCode.UnresolvedBinding_Kd)], check.Diagnostics.Select(x => x.Code));
        var declaration = check.Diagnostics[0];
        Assert.Equal("nosuch.at", Source.Substring(declaration.Span!.Value.Start, declaration.Span.Value.Length));
        var result = new DiagnosticResult(check.Diagnostics, check.Sources);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("InvalidOriginBinding_Kd", console.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("UnprovenConstraint_Kd", console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(check.Sources[declaration.Source].Path);
        foreach (var related in new[] { false, true })
        {
            var sent = DiagnosticPlacement.Place(check, [identity], identity, related)[identity];
            Assert.Equal(check.Diagnostics.Select(x => (x.Code, x.Display!.Range!.Value)), sent.Select(x => (x.Code, x.Range)));
        }

        var json = System.Text.Json.JsonSerializer.Serialize(result, DiagnosticJsonContext.Default.DiagnosticResult);
        Assert.Equal(result, System.Text.Json.JsonSerializer.Deserialize(json, DiagnosticJsonContext.Default.DiagnosticResult));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmNestedInferenceAndUniversalErasureAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(VerificationWorkloads.NestedInferenceAndUniversalErasure);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // PLAN G765: a failed selection's rejected candidates are rows reused between passes, so a warm rebind of the rejected call allocates
    // nothing: no applicable candidate (one, two), an ambiguous call (SPEC 10.4), an unfixed and a mismatched function reference (SPEC
    // 10.5), and a call whose recovered argument list rejects every candidate without a record of its own (SPEC 23.1.2).
    [Theory]
    [Trait("Purpose", "Allocation")]
    [InlineData("func f(x: i32) -> i32 => x\npublic func main() -> ()\n    let y = f(true)\n", "NoApplicableOverload_Kd")]
    [InlineData("func f(x: i32) -> i32 => x\nfunc f(x: i64) -> i64 => x\npublic func main() -> ()\n    let y = f(true)\n", "NoApplicableOverload_Kd")]
    [InlineData("func choose(value: i32) -> () => ()\nfunc choose(value: i64) -> () => ()\npublic func main() -> ()\n    choose(1)\n", "AmbiguousBinding_Kd")]
    [InlineData("func f(x: i32) -> i32 => x\nfunc f(x: i64) -> i64 => x\npublic func main() -> ()\n    let g = f\n", "AmbiguousBinding_Kd")]
    [InlineData("func f(x: i32) -> i32 => x\nfunc f(x: i64) -> i64 => x\npublic func main() -> ()\n    let g: (bool) -> i32 = f\n", "NoApplicableOverload_Kd")]
    [InlineData("func f(a: i32, b: i32) -> i32 => a\npublic func main()\n    var y = f(1,, 2)\n", null)]
    // R7-E3 E3b-1 (the Front's R4), PLAN G1386: a refuted clause over a retained implementation reads the conformance its proof selected (SPEC 8.6.2).
    [InlineData("contract C\n    func same(self: ref/Self, other: ref/Self) -> bool\nopen struct Base\n    Self is C\n    public init() => ()\n    public func same(self: ref/Self, other: ref/Self) -> bool => true\nstruct Derived: Base\n    public init() : base() => ()\nfunc use<T>(value: ref/T)\n    T is C\n    ()\nlet value = Derived.init()\nuse(value)", "NoApplicableOverload_Kd")]
    // PLAN G763 (R7-E3 E3b-1, D-1161): a rejected closure call with an omitted result (UnboundCallSlotTest's OmittedResult) records its
    // unbound slot as facts, no Note text formed at the check (G499 X1), so its warm rebind allocates nothing (SPEC 10.5, 10.8).
    [InlineData("func run<R, F>(action: ref/F) -> R\n    F is Callable<(i32) -> R>\n    return action(1)\npublic func main() -> ()\n    let r = run(func (n) => n + 1)\n", "UnboundTypeArgument_Kd")]
    // R7-C3 C3b-3 (TypeIdentityTest's x2): an ambiguous index key records the members its selection weighed through the same scratch (SPEC 4.7.1).
    [InlineData("struct M<S>\n    Self is Indexable<S>\n    Self is Indexable<i32>\n    associate Indexable<S>.Element is i32\n    associate Indexable<i32>.Element is i64\n    var small: i32\n    var large: i64\n    public init(small: i32, large: i64)\n        self.small = small\n        self.large = large\n    public func index(self, key: ref/S) -> ref{self}/i32 => self.small@ref\n    public func index(self, key: ref/i32) -> ref{self}/i64 => self.large@ref\nlet m = M<i32>.init(3, 4)\nlet k: i32 = 1\nlet b = m[k]\n()", "DuplicateBinding_Kd | AmbiguousBinding_Kd")]
    public void WarmRejectedSelectionsReuseTheirCandidateFacts(string source, string? codes)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var rejected = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => rejected &= !c.Bind().IsComplete));
        Assert.True(rejected);
        Assert.Equal(codes?.Split(" | ") ?? [], c.Binding.Issues.Select(static x => x.Code.ToString()));
    }

    // PLAN G924 (the owner's O-408 (a); the review's N4): the own Types after selection, step by step (OwnTypeSteps: the literals'
    // defaults, then a waiting nested call's own Type), and the completion at the Type they fix allocate nothing in a warm rebind.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("let r = mkT(1, mkNone())")]
    [InlineData("let w = W.Make(1, mkNone())")]
    [InlineData("let r = mkT(identity(1), .None)")]
    public void WarmOwnTypeStepsAllocateNothing(string body)
    {
        var c = MinimalEmissionTest.Analyze(OwnTypeDeclarations + body);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // PLAN G729: a joined position of two references at `ref{a}/i32` (two Origins, one region covering both) allocates nothing in a
    // warm rebind (the adapted parts' scratch, SlotSolution.InferAdaptedParts).
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmJoinedBorrowPositionAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(JoinPositions + "    let q = pick(if c => (n, 1) else => (m, 2))\n    return q\n()");
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }
}
