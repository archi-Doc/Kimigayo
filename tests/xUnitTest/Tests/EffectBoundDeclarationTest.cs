// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// SPEC 8.11.1: effect items declare bounds of their Contract; an invalid item is InvalidEffectBound_Kd
// at the item, with the cause as its Reason and the target requirement as a related location.
public class EffectBoundDeclarationTest
{
    private const string Source = "contract Source\n    associate Item\n    func take(self: uniq/Self) -> Option<Self.Item>\n    func size(self: ref/Self) -> isize\n    func size(self: ref/Self, extra: isize) -> isize\n";

    private const string Main = "public func main() => ()\n";

    // A Contract nested in a struct without Type parameters, and a child of it by its path.
    private const string QuietPath = "struct A\n    public contract K\n        func take(self: ref/Self) -> i32\ncontract Z: A.K\n";

    // An effect specification anywhere but among a Contract's items (SPEC 8.11.1, F.6; PLAN G219).
    private const string Misplaced = "an effect specification outside a Contract's items";

    // Its whole Note: a SPEC fact that holds at every position, never what the position takes (bu25 review R1: a clause is
    // rejected too under `F is Copy`, a combined requirement or a Contract-wide clause).
    private const string MisplacedNote = "An effect specification is a Contract item and bounds a requirement the Contract inherits";

    // DECISIONS G223: a literal's item is bound on every path (p8); one in a conditional conformance's block is its own record alone,
    // and the block stays valid.
    private const string Literal = "func f() -> i32\n    let g = func () -> i32\n        effect confined\n        return 1\n    return g()\n";

    private const string Conditional = "contract Same\n    func same(self: ref/Self) -> bool\n" +
        "struct Box<T>\n    public var item: T\n    Self is Same when T is Copy\n        public func same(self: ref/Self) -> bool => true\n        effect confined\n";

    // SPEC F.6: a conformance condition takes no effect list, so an item that starts the block is the block's, even under a Callable premise.
    private const string ConditionalFirst = "contract Same\n    func same(self: ref/Self) -> bool\n" +
        "struct Box<F>\n    public var item: F\n    Self is Same when F is Callable<() -> i32>\n        effect confined\n        public func same(self: ref/Self) -> bool => true\n";

    private const string Slot = "open struct Base\n    public virtual func score(self: objref/Self) -> i32\n        effect confined\n";

    private const string Override = "open struct Base\n    public virtual func score(self: objref/Self) -> i32 => 1\n" +
        "struct Derived : Base\n    override func score(self: objref/Self) -> i32\n        ";

    private const string Generic = "contract P<T>\n    func value(self: ref/Self, x: T) -> T\n";

    private const string Nested = "struct Outer<T>\n    public contract C\n        func f(self: ref/Self) -> i32\n";

    // The NotReference Note's path part, for a generic Contract and for a Contract in a generic Container alike (SPEC 9.7.1).
    private const string NotReference = ": every generic Contract or Container on its path is named with its Type arguments (SPEC 8.5.1, 9.7.1)";

    [Fact]
    public void AcceptsClausesAndSpecifications()
    {
        // The Iterator pattern: an inherited lending requirement whose item the child fixes as step-independent.
        const string Declarations = "contract StableSource: Source\n    effect Source.take confined\n" +
            "contract View\n    func read(self: ref/Self) -> ref/i32\n        effect confined\n" +
            "contract Lending\n    associate LentItem{origin step} for uniq{step}/Self\n    func next(self: uniq{origin step}/Self) -> Option<Self.LentItem{step}>\n" +
            "contract Stepping: Lending\n    associate Item\n    associate Lending.LentItem{_} is Item\n    effect Lending.next confined\n" +
            "contract Indexed<K>\n    func at(self: ref/Self, key: K) -> i32\ncontract StrictIndexed: Indexed<i32>\n    effect (Indexed<i32>).at confined\n" +
            "contract Settled: StableSource\n    effect Source.take confined\n" +
            "contract Grouped: Source\n    effect (Source).take confined\ncontract Rooted: Source\n    effect (::Source).take confined\n";
        var c = MinimalEmissionTest.Analyze(Source + Declarations + Main);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 8.11.1, 8.11.3, 4.6.1, 4.6.3: Position and PositionRange bound the inherited Utf8Format.format with confined, so a premise
    // proving either makes that bound available to a requirement call on T, as does `T is PrimitiveInteger`, which supplies Position
    // (SPEC 8.7.4); Utf8Format itself declares no bound.
    [Theory]
    [InlineData("PrimitiveInteger", true)]
    [InlineData("Position", true)]
    [InlineData("PositionRange", true)]
    [InlineData("Utf8Format", false)]
    public void APositionPremiseBoundsFormat(string premise, bool confined)
    {
        var c = MinimalEmissionTest.Analyze($"func use<T>(value: T) -> i32\n    T is {premise}\n    return 1\n" + Main);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var use = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), static x => x.Name == "use");
        var format = (FunctionKoto)c.Library.GetSymbol(KimiDeclarationId.Utf8Format)!.Contract!.OwnRequirement()!.Declaration;
        Assert.Equal(confined, c.Binding.AvailableEffectBounds(format, use.Parameters[0].Type.TypeOf(), c.Binding.ConstraintScope(use)));
    }

    [Theory]
    [InlineData("contract Bounded: Source\n    effect Source.take confined\n    effect Source.take confined\n", "effect Source.take confined", "take already has confined", "Bounded already declares confined")]
    [InlineData("contract Bounded: Source\n    effect Source.size confined\n", "effect Source.size confined", "size names 2 function requirements of Source", "exactly one")]
    [InlineData("contract Bounded: Source\n    effect Source.missing confined\n", "effect Source.missing confined", "Source has no function requirement missing", null)]
    [InlineData("contract Other\n    func run(self: ref/Self) -> ()\ncontract Bounded: Source\n    effect Other.run confined\n", "effect Other.run confined", "Other is not an ancestor of Bounded", null)]
    [InlineData("contract Bounded: Source\n    func own(self: ref/Self) -> ()\n    effect Bounded.own confined\n", "effect Bounded.own confined", "Bounded is this Contract", "effect clause")]
    [InlineData("struct Plain\ncontract Bounded: Source\n    effect Plain.take confined\n", "effect Plain.take confined", "Plain names no Contract", null)]

    // A selector without the Type arguments of a generic Contract or Container on its path names no bound ancestor, whether one or two
    // are available (SPEC 8.4.3, 8.11.1, 9.7.1; the owner's O-145 (a); PLAN G705).
    [InlineData(Generic + "contract Bounded: P<i32>\n    effect P.value confined\n", "effect P.value confined", "P is not a reference to P", "This does not form a reference to P" + NotReference)]
    [InlineData(Generic + "contract Bounded: P<i32>, P<i64>\n    effect P.value confined\n", "effect P.value confined", "P is not a reference to P", "This does not form a reference to P" + NotReference)]
    [InlineData(Nested + "contract Bounded: Outer<i32>.C\n    effect Outer.C.f confined\n", "effect Outer.C.f confined", "Outer.C is not a reference to C", "This does not form a reference to C" + NotReference)]
    [InlineData("contract Bounded\n    func own(self: ref/Self) -> ()\n    effect confined\n", "effect confined", "an effect clause outside a requirement", "Constraint region")]
    [InlineData("contract Bounded: Source\n    func own(self: ref/Self) -> ()\n        effect Source.take confined\n", "effect Source.take confined", Misplaced, MisplacedNote)]
    [InlineData("func check<F>(f: F) -> ()\n    F is Callable<() -> i32>\n        effect Source.take confined\n    return\n", "effect Source.take confined", Misplaced, MisplacedNote)]
    [InlineData("func check<F>(f: F) -> ()\n    F is Copy\n        effect Source.take confined\n    return\n", "effect Source.take confined", Misplaced, MisplacedNote)]
    [InlineData("open struct Base\n    public virtual func score(self: objref/Self) -> i32\n        effect Source.take confined\n        return 1\n", "effect Source.take confined", Misplaced, MisplacedNote)]
    [InlineData("struct S\n    effect confined\n", "effect confined", "an effect item outside a Contract, original virtual function or Callable Constraint", "S declares no bound of its own")]
    [InlineData("func f() -> ()\n    effect confined\n", "effect confined", "an effect item outside a Contract, original virtual function or Callable Constraint", "the function f declares no bound of its own")]
    [InlineData(Override + "effect confined\n        return 2\n", "effect confined", "an effect item outside a Contract, original virtual function or Callable Constraint", "the function score declares no bound")]
    [InlineData(Override + "effect Source.take confined\n        return 2\n", "effect Source.take confined", "an effect item outside a Contract, original virtual function or Callable Constraint", "the function score declares no bound")]
    [InlineData(Literal, "effect confined", "an effect item outside a Contract, original virtual function or Callable Constraint", "a function literal declares no bound of its own")]
    [InlineData(Conditional, "effect confined", "an effect item outside a Contract, original virtual function or Callable Constraint", "a conditional conformance declares no bound of its own")]
    [InlineData(ConditionalFirst, "effect confined", "an effect item outside a Contract, original virtual function or Callable Constraint", "a conditional conformance declares no bound of its own")]
    [InlineData("enum E\n    A\n    effect confined\n    B\n", "effect confined", "an effect item outside a Contract, original virtual function or Callable Constraint", "E declares no bound of its own")]
    [InlineData(Slot + "        effect confined\n        return 1\n", "effect confined", "score already has confined", "An original virtual function declares confined for its slot at most once")]
    public void RejectsInvalidEffectItems(string declarations, string text, string cause, string? note)
    {
        var c = MinimalEmissionTest.Analyze(Source + declarations + Main);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error);
        Assert.Equal(nameof(DiagnosticCode.InvalidEffectBound_Kd), error.Code);
        Assert.Equal(text, error.Text);
        Assert.Equal(cause, error.Label);
        if (cause == Misplaced)
        {
            Assert.Equal(note, error.Note);
        }
        else if (note is not null)
        {
            Assert.Contains(note, error.Note);
        }
    }

    // SPEC 23.1.2: a ContractSelector's reference (F.6.2) reads the selector alone, never the item's position, so a misplaced item's
    // selector is judged on its own and its fault is the item's second record, beside the misplacement (PLAN G769); a misplaced item
    // with a valid selector keeps one record (RejectsInvalidEffectItems). A syntax Error among the selector's Type arguments is the
    // parser's record; the item's misplacement never rests on it in any position, and a selector that fails only in that argument is no
    // fault of the item, which rests on it (`selector` null; DECISIONS R7-M150, rule W).
    [Theory]
    [InlineData("struct Plain\nenum E\n    A\n    effect (Plain).take confined\n", "an effect item outside a Contract, original virtual function or Callable Constraint", "(Plain) names no Contract")]
    [InlineData(Override + "effect Missing.take confined\n        return 2\n", "an effect item outside a Contract, original virtual function or Callable Constraint", "Missing names no Contract")]
    [InlineData(Generic + "struct S\n    effect (P).value confined\n", "an effect item outside a Contract, original virtual function or Callable Constraint", "(P) is not a reference to P")]
    [InlineData(Generic + "struct S\n    effect (P<>).value confined\n", "an effect item outside a Contract, original virtual function or Callable Constraint", null, true)]
    [InlineData(Generic + "enum E\n    A\n    effect (P<>).value confined\n", "an effect item outside a Contract, original virtual function or Callable Constraint", null, true)]
    [InlineData(Generic + "contract Q: P<i32>\n    func own(self: ref/Self) -> ()\n        effect (P<>).value confined\n", Misplaced, null, true)]
    [InlineData(Generic + "contract Same\n    func same(self: ref/Self) -> bool\nstruct Box<T>\n    public var item: T\n    Self is Same when T is Copy\n        public func same(self: ref/Self) -> bool => true\n        effect (P<>).value confined\n", "an effect item outside a Contract, original virtual function or Callable Constraint", null, true)]
    [InlineData(Generic + "func check<F>(f: F) -> ()\n    F is Callable<() -> i32>\n        effect (P<>).value confined\n    return\n", Misplaced, null, true)]
    public void JudgesAMisplacedItemsSelectorOnItsOwn(string declarations, string position, string? selector, bool syntaxError = false)
    {
        var c = MinimalEmissionTest.Analyze(Source + declarations + Main);
        c.Binding.ReportDiagnostics();
        var errors = TestDiagnostics.Of(c).Where(static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error).ToArray();
        string[] labels = selector is null ? [position] : [position, selector];
        Assert.Equal(labels, errors.Where(static x => x.Code == nameof(DiagnosticCode.InvalidEffectBound_Kd)).Select(static x => x.Label).ToArray());
        string[] parser = syntaxError ? [nameof(DiagnosticCode.ExpectedSyntax_Kd)] : [];
        Assert.Equal(parser, errors.Where(static x => x.Code != nameof(DiagnosticCode.InvalidEffectBound_Kd)).Select(static x => x.Code).ToArray());
    }

    // SPEC 9.7, 8.11.1, 23.1.2 (DECISIONS R7-M150; PLAN G533): a selector's written Type arguments bind whatever its head and the item's
    // position, each reporting its own failure. A selector that fails only in its arguments is no fault of the item, which rests on the
    // first failed one (f03, two arguments); the arity and a head naming no Contract stay the item's own records (e01, f01, `Nope`), and
    // a misplaced item keeps its placement record. Its twins: a valid selector, misplaced and in place. A path's segment is read as a head is
    // (SPEC 9.7.1): a Type argument that it does not take, also a Function Type with its own Origins, and one that names nothing.
    [Theory]
    [InlineData("contract Take<T>\n    func take(self: ref/Self)\ncontract QuietTake: Take<i32>\n    effect Take<Missing>.take confined\n", new[] { "UnresolvedBinding_Kd Missing" })]
    [InlineData("contract Take<U, V>\n    func take(self: ref/Self)\ncontract QuietTake: Take<i32, i32>\n    effect Take<Missing1, Missing2>.take confined\n", new[] { "UnresolvedBinding_Kd Missing1", "UnresolvedBinding_Kd Missing2" })]
    [InlineData("contract Take<T>\n    func take(self: ref/Self)\ncontract QuietTake: Take<i32>\n    effect Take<i32, Missing>.take confined\n", new[] { "InvalidEffectBound_Kd effect Take<i32, Missing>.take confined", "UnresolvedBinding_Kd Missing" })]
    [InlineData("struct S<U>\ncontract Take\n    func take(self: ref/Self)\ncontract QuietTake: Take\n    effect S<Missing>.take confined\n", new[] { "InvalidEffectBound_Kd effect S<Missing>.take confined", "UnresolvedBinding_Kd Missing" })]
    [InlineData("contract Take<T>\n    func take(self: ref/Self)\ncontract QuietTake: Take<i32>\n    effect Nope<Missing>.take confined\n", new[] { "InvalidEffectBound_Kd effect Nope<Missing>.take confined", "UnresolvedBinding_Kd Missing" })]
    [InlineData("contract Take<T>\n    func take(self: ref/Self)\nstruct S\n    effect Take<Missing>.take confined\n", new[] { "InvalidEffectBound_Kd effect Take<Missing>.take confined", "UnresolvedBinding_Kd Missing" })]
    [InlineData("contract Take<T>\n    func take(self: ref/Self)\nstruct S\n    effect Take<i32>.take confined\n", new[] { "InvalidEffectBound_Kd effect Take<i32>.take confined" })]
    [InlineData("contract Take<T>\n    func take(self: ref/Self)\ncontract QuietTake: Take<i32>\n    effect Take<i32>.take confined\n", new string[0])]
    [InlineData(QuietPath + "    effect A.K.take confined\n", new string[0])]
    [InlineData(QuietPath + "    effect (A.K).take confined\n", new string[0])]
    [InlineData(QuietPath + "    effect A<Nosuch>.K.take confined\n", new[] { "InvalidEffectBound_Kd effect A<Nosuch>.K.take confined", "UnresolvedBinding_Kd Nosuch" })]
    [InlineData(QuietPath + "    effect A<i32>.K.take confined\n", new[] { "InvalidEffectBound_Kd effect A<i32>.K.take confined" })]
    [InlineData(QuietPath + "    effect (A<i32>.K).take confined\n", new[] { "InvalidEffectBound_Kd effect (A<i32>.K).take confined" })]
    [InlineData("group G\n    public contract K\n        func take(self: ref/Self) -> i32\ncontract Z: G.K\n    effect G<i32>.K.take confined\n", new[] { "InvalidEffectBound_Kd effect G<i32>.K.take confined" })]
    [InlineData(QuietPath + "    effect A<{origin a} (ref/Array<ref{a}/i32>) -> ref{a}/i32>.K.take confined\n", new[] { "InvalidEffectBound_Kd effect A<{origin a} (ref/Array<ref{a}/i32>) -> ref{a}/i32>.K.take confined" })]
    [InlineData("struct B<T>\n    public contract K\n        func take(self: ref/Self) -> i32\ncontract Z: B<{origin a} (ref/Array<ref{a}/i32>) -> ref{a}/i32>.K\n    effect B<{origin b} (ref/Array<ref{b}/i32>) -> ref{b}/i32>.K.take confined\n", new string[0])]
    public void BindsTheSelectorsTypeArgumentsOnEveryPath(string declarations, string[] records)
    {
        var c = MinimalEmissionTest.Analyze(Source + declarations + Main);
        c.Binding.ReportDiagnostics();
        var errors = TestDiagnostics.Of(c).Where(static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error);
        Assert.Equal(records, errors.Select(static x => $"{x.Code} {x.Text}").Order(StringComparer.Ordinal).ToArray());
    }

    // SPEC F.6.2 (PB3, F's ruling 16): a ContractSelector's group holds a ContractReference, a ContainerPath, so a group or a Semantics
    // prefix inside it is Parsing's record at the reference (ContractReference), in a Contract and in a misplaced item alike; no reader of
    // the selector judges it again (Binding's "names no Contract" on base), and a misplaced item keeps its own misplacement record.
    [Theory]
    [InlineData("contract Bounded: Source\n    effect ((Source)).take confined\n", "(Source)", null)]
    [InlineData("contract Bounded: Source\n    effect (((::Source))).take confined\n", "((::Source))", null)]
    [InlineData(Generic + "contract Bounded: P<i32>\n    effect ((P<i32>)).value confined\n", "(P<i32>)", null)]
    [InlineData("struct S\n    effect ((Source)).take confined\n", "(Source)", "an effect item outside a Contract, original virtual function or Callable Constraint")]
    [InlineData("contract Bounded: Source\n    func own(self: ref/Self) -> ()\n        effect ((Source)).take confined\n", "(Source)", Misplaced)]
    [InlineData("func check<F>(f: F) -> ()\n    F is Callable<() -> i32>\n        effect (ref/Source).take confined\n    return\n", "ref/Source", Misplaced)]
    public void ASelectorGroupHoldingNoContractReferenceIsParsingsRecord(string declarations, string reference, string? position)
    {
        var c = MinimalEmissionTest.Analyze(Source + declarations + Main);
        c.Binding.ReportDiagnostics();
        var errors = TestDiagnostics.Of(c).Where(static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error).ToArray();
        string[] positions = position is null ? [] : [position];
        Assert.Equal(positions, errors.Where(static x => x.Code == nameof(DiagnosticCode.InvalidEffectBound_Kd)).Select(static x => x.Label).ToArray());
        var record = Assert.Single(errors, static x => x.Code != nameof(DiagnosticCode.InvalidEffectBound_Kd));
        Assert.Equal(nameof(DiagnosticCode.ExpectedSyntax_Kd), record.Code);
        Assert.Contains("Expected contract reference", record.Message, StringComparison.Ordinal);
        Assert.Equal(reference, record.Text);
    }

    // SPEC 8.11.1, 9.5: a selector's names are looked up in every pass, so an ancestor or a Type argument declared in a source appended
    // after a pass is found on the rebind, as a fresh compilation finds it, and a misplaced item's selector loses its own record (PLAN G799).
    [Theory]
    [InlineData("public contract Q: Take\n    effect Take.take confined\n", "public contract Take\n    func take(self: ref/Self)\n")]
    [InlineData("public contract Take<U>\n    func take(self: ref/Self)\npublic contract Q: Take<M>\n    effect Take<M>.take confined\n", "public struct M\n")]
    [InlineData("public struct S\n    effect Take.take confined\n", "public contract Take\n    func take(self: ref/Self)\n", "an effect item outside a Contract, original virtual function or Callable Constraint")]
    public void RebindLooksTheSelectorUpAgainAfterAnAppend(string declarations, string appended, string? cause = null)
    {
        var c = CompilationTestHelper.Parse(declarations, "Hello.kimi");
        Assert.False(c.Bind().IsComplete);
        c.Kotonoha.AddSource(new SourceDocument("Appended.kimi", appended));
        Assert.Equal(cause is null, c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        string[] causes = cause is null ? [] : [cause];
        Assert.Equal(causes, TestDiagnostics.Of(c).Where(static x => x.Code == nameof(DiagnosticCode.InvalidEffectBound_Kd)).Select(static x => x.Label).ToArray());
    }

    // SPEC 8.11.1, 8.11.4: a rejected item relates the declaration it bounds, by its kind (a function requirement, an original
    // virtual slot or the Constraint of a Callable effect list; DECISIONS G223), and a duplicate the earlier bound in every position;
    // restating an ancestor's bound is valid (AcceptsClausesAndSpecifications).
    [Theory]
    [InlineData("contract StableSource: Source\n    effect Source.take confined\n    effect Source.take confined\n", "requirement", "the bounded requirement", true)]
    [InlineData(Slot + "        effect confined\n        return 1\n", "declaration", "the original virtual slot", true)]
    [InlineData("func check<F>(f: F) -> ()\n    F is Callable<() -> i32>\n        effect confined\n        effect confined\n    return\n", "constraint", "the Constraint of the effect list", true)]
    [InlineData("func check<F>(f: F) -> ()\n    F is Copy\n        effect confined\n    return\n", "constraint", "the Constraint of the effect list", false)]
    public void RelatesTheBoundedDeclarationAndTheEarlierBound(string declarations, string role, string label, bool duplicate)
    {
        var result = DiagnosticCorpus.Check(Source + declarations + Main);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.InvalidEffectBound_Kd), error.Code);
        Assert.EndsWith("under a single Callable Constraint, or in the leading region of an original virtual function for its slot", error.Message);
        string[] roles = duplicate ? ["bound", role] : [role];
        Assert.Equal(roles, error.Related!.Select(static x => x.Role).ToArray());
        Assert.Equal(label, error.Related![^1].Label);
    }

    // SPEC 8.11.1, 23.3 (R7-E2 E2-3b c6, M4 by code): a rejection whose cause names a Contract relates that Contract's declaration (role
    // "contract"): the selector's ancestor that lacks the Name or holds it twice, the Contract the item is no ancestor reference of or
    // that is not its ancestor; a cause that names none relates none (the selector names no Contract, or is the Contract itself).
    [Theory]
    [InlineData("contract Bounded: Source\n    effect Source.missing confined\n", "Source")]
    [InlineData("contract Bounded: Source\n    effect Source.size confined\n", "Source")]
    [InlineData("contract Other\n    func run(self: ref/Self) -> ()\ncontract Bounded: Source\n    effect Other.run confined\n", "Bounded")]
    [InlineData(Generic + "contract Bounded: P<i32>\n    effect P.value confined\n", "P")]
    [InlineData("struct Plain\ncontract Bounded: Source\n    effect Plain.take confined\n", null)]
    [InlineData("contract Bounded: Source\n    func own(self: ref/Self) -> ()\n    effect Bounded.own confined\n", null)]
    public void RelatesTheContractTheCauseNames(string declarations, string? contract)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(Source + declarations + Main).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.InvalidEffectBound_Kd), error.Code);
        var related = (error.Related ?? []).Where(static x => x.Role == "contract").Select(static x => x.Label).ToArray();
        Assert.Equal(contract is null ? [] : [$"the Contract {contract}"], related);
    }

    // SPEC 23.1.2, DIAGNOSTICS 4.3 (R7-E2 E2-3b c6; PLAN G1511): a misplaced item whose selector also fails on its own holds two problems,
    // the place the parser's record (Parser.ParseEffectItem) and the selector's Binding's one direct issue of the item; a misplaced item
    // with a valid selector holds the parser's alone.
    [Theory]
    [InlineData("struct Plain\nenum E\n    A\n    effect (Plain).take confined\n", 2)]
    [InlineData("enum E\n    A\n    effect (Source).take confined\n", 1)]
    public void AMisplacedItemsSelectorIsItsSecondProblem(string declarations, int problems)
    {
        var c = MinimalEmissionTest.Analyze(Source + declarations + Main);
        Assert.Equal(problems - 1, c.Binding.Issues.Count(static x => x.Node is EffectBoundKoto));
        Assert.DoesNotContain(c.Binding.DerivedIssues, static x => x.Node is EffectBoundKoto);
        c.Binding.ReportDiagnostics();
        Assert.Equal(problems, TestDiagnostics.Of(c).Count(static x => x.Code == nameof(DiagnosticCode.InvalidEffectBound_Kd)));
    }

    // Warm rebinding of valid and rejected effect items reuses every table and the rejection store.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmRebindOfEffectDeclarationsDoesNotAllocate()
    {
        const string Declarations = "contract StableSource: Source\n    effect Source.take confined\n" +
            "contract Doubled: Source\n    effect Source.size confined\n" +
            "open struct Base\n    public virtual func score(self: objref/Self) -> i32\n        effect Source.take confined\n        return 1\n";
        var c = MinimalEmissionTest.Analyze(Source + Declarations + Main);
        Assert.False(c.Binding.Result.IsComplete);
        var allocated = AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(0, allocated);
    }
}
