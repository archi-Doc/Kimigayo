// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class VirtualOverrideConditionTest(ITestOutputHelper output)
{
    private const string Helper = "group Operations\n    public func duplicate<V>(value: ref/V) -> V\n        V is Copy\n        return value@follow\n";
    private const string First = "contract First\n    associate Element\nopen struct Base<T>\n    public virtual func read(self: objref/Self, value: i32) -> T.(First).Element\n        T is First\n        $abort(\"unused\")\n";
    private const string Choose = "open struct Base<T>\n    public virtual func choose(self: objref/Self, value: ref{origin source}/i32) -> ref{source}/i32\n        T is Copy\n        return value\n";
    private const string Read = "open struct Base<T>\n    public virtual func read(self: objref/Self, value: i32) -> i32\n        T is Copy\n        return value\n";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOverrideBodyInheritsTheOriginalConditionalPremise(bool block)
    {
        var original = block
            ? "contract Marker\nopen struct Base<T>\n    Self is Marker when T is Copy\n        public virtual func copy(self: objref/Self, value: ref/T) -> T => Operations.duplicate(value)\n"
            : "open struct Base<T>\n    public virtual func copy(self: objref/Self, value: ref/T) -> T\n        T is Copy\n        return Operations.duplicate(value)\n";
        var c = MinimalEmissionTest.Analyze(Helper + original + "struct Derived<U> : Base<U>\n    override func copy(self: objref/Self, value: ref/U) -> U => Operations.duplicate(value)\n()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AContainingConditionMustFollowFromTheOriginalContract(bool inherited)
    {
        var condition = inherited ? "        T is Copy\n" : string.Empty;
        var c = MinimalEmissionTest.Analyze("contract Marker\nopen struct Base<T>\n    public virtual func read(self: objref/Self) -> i32\n" + condition + "        return 1\nstruct Derived<U> : Base<U>\n    Self is Marker when U is Copy\n        override func read(self: objref/Self) -> i32 => 2\n()");
        if (inherited)
        {
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        }
        else
        {
            c.Binding.ReportDiagnostics();
            Assert.Contains(TestDiagnostics.Of(c), x => x.Code == "UnprovenOverrideCondition_Kd");
        }
    }

    // O-639 (e) U6 c2 (SPEC 6.4.3, 8.2.3, 8.3.1, 8.3.2 Exact assumption; u6p-cond, labelled from SPEC first,
    // `artifacts\units\o639-e\twins\u6\LABELS.md`): a Block's written condition `U is Iter<Box<i32>.(HasItem).Item>` is `U is Iter<i32>`,
    // which the original's premise proves in the override's premises.
    [Fact]
    public void AContainingConditionsCompletedProjectionFollowsFromTheOriginalContract()
    {
        var c = MinimalEmissionTest.Analyze("contract Marker\ncontract HasItem\n    associate Item\ncontract Iter<P>\nstruct Box<A>\n    Self is HasItem\n    associate HasItem.Item is A\n    public init() => ()\nopen struct Base<T>\n    public init() => ()\n    public virtual func read(self: objref/Self) -> i32\n        T is Iter<i32>\n        return 1\nstruct Derived<U> : Base<U>\n    public init() => ()\n    Self is Marker when U is Iter<Box<i32>.(HasItem).Item>\n        override func read(self: objref/Self) -> i32 => 2\npublic func main() => ()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void EnclosingDerivedConstraintsCanEstablishTheCondition()
    {
        var c = MinimalEmissionTest.Analyze("contract Marker\nopen struct Base<T>\n    public virtual func read(self: objref/Self) -> i32 => 1\nstruct Derived<U> : Base<U>\n    U is Copy\n    Self is Marker when U is Copy\n        override func read(self: objref/Self) -> i32 => 2\n()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void InheritedPremisesFollowTheCompleteBoundBasePath()
    {
        var c = MinimalEmissionTest.Analyze(Helper + "open struct Base<T>\n    public virtual func copy(self: objref/Self, value: ref/T) -> T\n        T is Copy\n        return Operations.duplicate(value)\nopen struct Middle<V> : Base<V>\nstruct Derived<U> : Middle<U>\n    override func copy(self: objref/Self, value: ref/U) -> U => Operations.duplicate(value)\n()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void DifferentConditionsDoNotAllowDuplicateImplementations()
    {
        var c = MinimalEmissionTest.Analyze("contract Marker\ncontract Another\nopen struct Base<T>\n    public virtual func read(self: objref/Self) -> i32 => 1\nstruct Derived<U> : Base<U>\n    Self is Marker when U is Copy\n        override func read(self: objref/Self) -> i32 => 2\n    Self is Another when U is Owned\n        override func read(self: objref/Self) -> i32 => 3\n()");
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.DuplicateOverride_Kd);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.UnprovenOverrideCondition_Kd);
    }

    // SPEC 6.4.3 (the owner's O-370): an override of a slot whose substituted condition is Refuted (`string is Copy`) is one declaration
    // error at the override, not a contradictory premise of its body. R7-E2 E2-5a (the Front's B2, B's ruling (b); probe s4, labelled
    // from SPEC first): a result the slot forms through that refuted premise (`Plain.(First).Element` under `Plain is First`) rests on it,
    // so the result check, whose input is the override's own failed premise, adds no record beside it (rule W; R7-E5 c2-decl,
    // HoldsFailedPremise); s4t, where Plain conforms, is valid.
    [Theory]
    // O-639 (e) U6 c2 (SPEC 6.4.3, 8.2.3, 8.3.2; u6p-inh, labelled from SPEC first, `artifacts\units\o639-e\twins\u6\LABELS.md`): the
    // original's premise `T.(HasItem).Item is E`, substituted through the base path `Base<Box<Thing>>`, is `Thing is E` as the override's
    // premises read it, Refuted: one declaration error at the override.
    [InlineData("u6p-inh", "contract E\ncontract HasItem\n    associate Item\nstruct Box<A>\n    Self is HasItem\n    associate HasItem.Item is A\n    public init() => ()\nstruct Thing\n    public init() => ()\nopen struct Base<T>\n    public init() => ()\n    public virtual func mark(self: objref/Self) -> i32\n        T is HasItem\n        T.(HasItem).Item is E\n        return 5\nstruct Plain : Base<Box<Thing>>\n    public init() => ()\n    override func mark(self: objref/Self) -> i32\n        return 1", "InvalidConstraint_Kd")]
    [InlineData("o370", "open struct Base<T>\n    public virtual func read(self: objref/Self) -> i32\n        T is Copy\n        return 1\nstruct Derived : Base<string>\n    override func read(self: objref/Self) -> i32 => 2", "InvalidConstraint_Kd")]
    [InlineData("s4", First + "struct Plain\nstruct Derived : Base<Plain>\n    override func read(self: objref/Self, value: i32) -> i32 => 1", "InvalidConstraint_Kd")]
    [InlineData("s4t", First + "struct Plain\n    Self is First\n    associate First.Element is i32\nstruct Derived : Base<Plain>\n    override func read(self: objref/Self, value: i32) -> i32 => 1", "")]
    public void AClosedInapplicableSlotsOverrideIsOneDeclarationError(string form, string program, string codes)
    {
        var c = MinimalEmissionTest.Analyze(program + "\n()");
        Assert.True(codes == string.Join(" ", c.Binding.Issues.Select(static x => x.Code.ToString()).Order(StringComparer.Ordinal)), $"{form}: {MinimalEmissionTest.Describe(c)}");
    }

    // PLAN G2196 (SPEC 6.4.3, 23.1.2; twins `artifacts\units\g2187-c2\p2`, labelled from SPEC first): the override's inherited premises
    // record by JudgeFacts' rule. A premise failed on its missing-information part (`(Nope)`) rests on it, and `T is not Copy`, Refuted for
    // `i32`, is the override's own declaration error whatever the order of the two (ovr-i; dev recorded only the first, ovrr-i).
    [Theory]
    [InlineData("ovr-i", "open struct Base<T, F>\n    public virtual func read(self: objref/Self) -> i32\n        F is Callable<owner, (Nope) -> i32>\n        T is not Copy\n        return 1\nstruct Derived : Base<i32, i32>\n    override func read(self: objref/Self) -> i32 => 2")]
    [InlineData("ovrr-i", "open struct Base<T, F>\n    public virtual func read(self: objref/Self) -> i32\n        T is not Copy\n        F is Callable<owner, (Nope) -> i32>\n        return 1\nstruct Derived : Base<i32, i32>\n    override func read(self: objref/Self) -> i32 => 2")]
    public void AnOverridesInheritedPremisesRecordWhateverTheirOrder(string form, string program)
        => CompilationTestHelper.AssertBindingRecordsAtLines(form, program + "\npublic func main() => ()", "UnresolvedBinding_Kd: F is Callable<owner, (Nope) -> i32> | InvalidConstraint_Kd: override func read(self: objref/Self) -> i32 => 2");

    // R7-E2 E2-5a (B's O8 and C3, M1; labelled from SPEC first): an override of a slot whose substituted condition is Refuted (x1) or
    // Error (s5n: `contract Bad: Missing`) also breaking the slot's external names (6.4.2's third step) fails two independent requirements:
    // the names are the two declarations' own, so each is its own record at the override (SPEC 6.4.3, 23.1.2; dev kept the first only).
    // A result mismatch beside such a premise records nothing (R7-E5 c2-decl: the premise failed, a same-node input; a
    // declared result the comparison did not read, s1x below, is the kept limit until c4-node; the s4 form, where the slot's result is
    // formed through the failed premise, is the row above). Twins: the same contract break where the
    // condition holds (`i32 is Copy`) gives its one record; the condition alone is the row above.
    [Theory]
    [InlineData("x1", "", "Copy", "string", "renamed: i32) -> i32 => renamed", "InvalidConstraint_Kd: * | OverrideContractMismatch_Kd: *")]
    [InlineData("x1t", "", "Copy", "i32", "renamed: i32) -> i32 => renamed", "OverrideContractMismatch_Kd: *")]
    [InlineData("s5n", "contract Bad: Missing\nstruct Plain\n", "Bad", "Plain", "renamed: i32) -> i32 => renamed", "UnresolvedBinding_Kd: contract Bad: Missing | InvalidConstraint_Kd: override func read(self: objref/Self, renamed: i32) -> i32 => renamed | OverrideContractMismatch_Kd: override func read(self: objref/Self, renamed: i32) -> i32 => renamed")]
    public void AnInapplicableSlotsOverrideThatBreaksItsContractKeepsBothRecords(string form, string prelude, string premise, string argument, string tail, string records)
        => CompilationTestHelper.AssertBindingRecordsAtLines(form, $"{prelude}open struct Base<T>\n    public virtual func read(self: objref/Self, value: i32) -> i32\n        T is {premise}\n        return value\nstruct Derived : Base<{argument}>\n    override func read(self: objref/Self, {tail}\npublic func main() => ()", records);

    // SPEC 6.4.1's table, 6.4.2 (3), 23.1.2 (R7-E5 c2-decl, rule W; twins `artifacts\units\r7-e5\c2decl-probes`, labelled from SPEC first):
    // the result comparison and the Origin completion record beside the override's other failures and over no failed premise of the
    // override. Counted by code, since one line holds the override's records: a renamed name beside a changed result (x2n) or beside
    // Origin names that nothing binds (s3o) keeps its record; the result mismatch is never followed by an "Origin binders" record (x2t, s4o beside
    // its unproven containing condition), nor by an Origin record when the result is another Type (x2o: its Origins pair with nothing);
    // over a refuted premise the kept limit (s3r, s1x) records only the premise's declaration error.
    [Theory]
    [InlineData("s3o", Choose + "struct Derived : Base<i32>\n    override func choose(self: objref/Self, renamed: ref{other}/i32) -> ref{other}/i32 => renamed", "2*MissingOriginBinding_Kd 1*OverrideContractMismatch_Kd")] // SPEC 15.3.4, 8.13.2: a restating header names no binder of its own, so nothing binds `other`.
    [InlineData("s3v", Choose + "struct Derived : Base<i32>\n    override func choose(self: objref/Self, value: ref{source}/i32) -> ref{source}/i32 => value", "clean")]
    [InlineData("s3r", Choose + "struct Derived : Base<string>\n    override func choose(self: objref/Self, value: ref{other}/i32) -> ref{other}/i32 => value", "1*InvalidConstraint_Kd")]
    [InlineData("x2t", Read + "struct Derived : Base<i32>\n    override func read(self: objref/Self, value: i32) -> i64 => 2", "1*OverrideContractMismatch_Kd")]
    [InlineData("x2n", Read + "struct Derived : Base<i32>\n    override func read(self: objref/Self, renamed: i32) -> i64 => 2", "2*OverrideContractMismatch_Kd")]
    [InlineData("s1x", Read + "struct Derived : Base<string>\n    override func read(self: objref/Self, value: i32) -> i64 => 2", "1*InvalidConstraint_Kd")]
    [InlineData("s4o", "contract Marker\nopen struct Base<T>\n    public virtual func read(self: objref/Self, value: i32) -> i32 => value\nstruct Derived<U> : Base<U>\n    Self is Marker when U is Copy\n        override func read(self: objref/Self, value: i32) -> i64 => 2", "1*OverrideContractMismatch_Kd 1*UnprovenOverrideCondition_Kd")]
    [InlineData("x2o", "struct Duo<A, B>\n    public let first: A\n    public let second: B\nstruct Flip<B, A>\n    public let second: B\n    public let first: A\nopen struct Base<T>\n    public virtual func pick(self: objref/Self, a: ref{origin x}/i32, b: ref{origin y}/i32) -> Duo<ref{x}/i32, ref{y}/i32>\n        T is Copy\n        $abort(\"unused\")\nstruct Derived : Base<i32>\n    override func pick(self: objref/Self, a: ref{x}/i32, b: ref{y}/i32) -> Flip<ref{y}/i32, ref{x}/i32> => $abort(\"unused\")", "1*OverrideContractMismatch_Kd")]
    public void AnOverridesSignatureRecordsBesideItsOtherFailures(string form, string program, string records)
        => Assert.Equal($"{form}: {records}", $"{form}: {DiagnosticCorpus.RecordProfile(program + "\npublic func main() => ()\n")}");

    // PLAN G1141 (G1141-B3; SPEC 6.4.3, 23.1.2; labels `artifacts\units\g1141\probes\LABELS.md`, `design-b3-probes\LABELS.md`): an override's
    // containing condition is judged whatever else failed the override, since no other check's failure is an input of its proof: beside a
    // renamed parameter (o5) or a refuted slot premise the condition does not read (o5r1, o5r2, dup2's first override). A second override of
    // one slot is an override as the first is (SPEC 6.4.2 step 3): its condition (o4, dup2) and its contract (dup4) are judged beside its
    // DuplicateOverride_Kd, and its body reads the slot's premise (dupb); its own refuted premise (dup2's second) stands beside it.
    // An override over an incomplete slot signature inherits its premises (SPEC 6.4.2 step 3; inc
    // and incr faulted on dev, CheckFaulted_Kd): its condition and its refuted premise are judged (incr, incs).
    [Theory]
    [InlineData("o5", "contract Marker\nopen struct Base<T>\n    public virtual func f(self: objref/Self, value: i32) -> i32 => value\nstruct Derived<U> : Base<U>\n    Self is Marker when U is Copy\n        override func f(self: objref/Self, renamed: i32) -> i32 => renamed", "UnprovenOverrideCondition_Kd: Self is Marker when U is Copy | OverrideContractMismatch_Kd: *")]
    [InlineData("o5r1", "contract Marker\nopen struct Base<T>\n    public virtual func f(self: objref/Self, value: i32) -> i32\n        T is Copy\n        return value\nstruct Derived<U> : Base<string>\n    Self is Marker when U is Copy\n        override func f(self: objref/Self, renamed: i32) -> i32 => renamed", "UnprovenOverrideCondition_Kd: Self is Marker when U is Copy | InvalidConstraint_Kd: * | OverrideContractMismatch_Kd: *")]
    [InlineData("o5r2", "contract Marker\nopen struct Base<T>\n    public virtual func f(self: objref/Self, value: i32) -> i32\n        T is Copy\n        return value\nstruct Derived<U> : Base<string>\n    Self is Marker when U is Copy\n        override func f(self: objref/Self, value: i32) -> i32 => value", "UnprovenOverrideCondition_Kd: Self is Marker when U is Copy | InvalidConstraint_Kd: *")]
    [InlineData("dup2", "contract Marker\ncontract Another\nopen struct Base<T>\n    public virtual func read(self: objref/Self) -> i32\n        T is Copy\n        return 1\nstruct Derived<U> : Base<string>\n    Self is Marker when U is Copy\n        override func read(self: objref/Self) -> i32 => 2\n    Self is Another when U is Owned\n        override func read(self: objref/Self) -> i32 => 3", "UnprovenOverrideCondition_Kd: Self is Marker when U is Copy | InvalidConstraint_Kd: override func read(self: objref/Self) -> i32 => 2 | UnprovenOverrideCondition_Kd: Self is Another when U is Owned | DuplicateOverride_Kd: override func read(self: objref/Self) -> i32 => 3 | InvalidConstraint_Kd: override func read(self: objref/Self) -> i32 => 3")]
    [InlineData("o4", "contract Marker\ncontract Another\nopen struct Base<T>\n    public virtual func read(self: objref/Self) -> i32 => 1\nstruct Derived<U> : Base<U>\n    Self is Marker when U is Copy\n        override func read(self: objref/Self) -> i32 => 2\n    Self is Another when U is Owned\n        override func read(self: objref/Self) -> i32 => 3", "UnprovenOverrideCondition_Kd: Self is Marker when U is Copy | UnprovenOverrideCondition_Kd: Self is Another when U is Owned | DuplicateOverride_Kd: override func read(self: objref/Self) -> i32 => 3")]
    [InlineData("dup4", "contract Marker\ncontract Another\nopen struct Base<T>\n    public virtual func f(self: objref/Self, value: i32) -> i32\n        T is Copy\n        return value\nstruct Derived<U> : Base<U>\n    Self is Marker when U is Copy\n        override func f(self: objref/Self, value: i32) -> i32 => value\n    Self is Another when U is Copy\n        override func f(self: objref/Self, renamed: i32) -> i32 => renamed", "DuplicateOverride_Kd: * | OverrideContractMismatch_Kd: *")]
    [InlineData("dupb", Helper + "open struct Base<T>\n    public virtual func copy(self: objref/Self, value: ref/T) -> T\n        T is Copy\n        return Operations.duplicate(value)\nstruct Derived<U> : Base<U>\n    override func copy(self: objref/Self, value: ref/U) -> U => Operations.duplicate(value)\n    override func copy(self: objref/Self, value: ref/U) -> U => Operations.duplicate(value)", "DuplicateOverride_Kd: *")]
    [InlineData("inc", "contract Marker\nopen struct Base<T>\n    public virtual func read(self: objref/Self) -> Missing => 1\nstruct Derived<U> : Base<U>\n    Self is Marker when U is Copy\n        override func read(self: objref/Self) -> i32 => 2", "UnresolvedBinding_Kd: * | UnprovenOverrideCondition_Kd: Self is Marker when U is Copy")]
    [InlineData("incr", "contract Marker\nopen struct Base<T>\n    public virtual func f(self: objref/Self, value: i32) -> Missing\n        T is Copy\n        return value\nstruct Derived<U> : Base<string>\n    Self is Marker when U is Copy\n        override func f(self: objref/Self, value: i32) -> i32 => value", "UnresolvedBinding_Kd: * | UnprovenOverrideCondition_Kd: Self is Marker when U is Copy | InvalidConstraint_Kd: override func f(self: objref/Self, value: i32) -> i32 => value")]
    [InlineData("incs", "contract Marker\nopen struct Base<T>\n    public virtual func f(self: objref/Self, value: i32) -> Missing\n        T is Copy and Marker\n        return value\nstruct Derived<U> : Base<U>\n    U is not Copy\n    override func f(self: objref/Self, value: i32) -> i32 => value", "UnresolvedBinding_Kd: * | InvalidConstraint_Kd: override func f(self: objref/Self, value: i32) -> i32 => value")]
    public void AnOverridesConditionIsJudgedBesideItsOtherFailures(string form, string program, string records)
        => CompilationTestHelper.AssertBindingRecordsAtLines(form, program + "\npublic func main() => ()", records);

    // PLAN G1141 (G1141-B3; SPEC 8.2.3, 23.1.2): a containing condition whose proof read a failed input publishes no condition record. The
    // same-node form: its Error proof read the override's own refuted inherited premise (o5r3, same1, dup3's first override), whose record
    // stands, so the check records nothing. The block form: a condition its block holds Failed by the block's own premise error (and2's And)
    // or over a failed Contract (cpy1's `Copyy`, cfail's `contract Marker: Missing`) names the block, and its record derives. dup3's duplicate
    // has its slot's refuted premise too, a same-node input of its condition: no condition record there either.
    // and2's override f reports no view of
    // the block's failed premise (8:23; SPEC 8.2.3, G2202): the block's record (7:5) is where the premises first meet; the `Self` in f's
    // signature (8:38) is a use of it, which rests (DECISIONS R7-M63 "its uses rest"; G2200f). Counted codes, as the row above: no
    // UnprovenOverrideCondition_Kd and no InternalInvariant_Kd.
    [Theory]
    [InlineData("o5r3", "contract Marker\ncontract Other\nopen struct Base<T>\n    public virtual func f(self: objref/Self, value: i32) -> i32\n        T is Copy and Marker\n        return value\nstruct Derived<U> : Base<U>\n    U is not Copy\n    Self is Other when U is Copy\n        override func f(self: objref/Self, value: i32) -> i32 => value", "InvalidConstraint_Kd InvalidConstraint_Kd")]
    [InlineData("same1", "contract Marker\ncontract Other\nopen struct Base<T>\n    public virtual func f(self: objref/Self, value: i32) -> i32\n        T is Copy and Marker\n        return value\nstruct Derived<U> : Base<U>\n    U is not Copy\n    Self is Other when U is Marker\n        override func f(self: objref/Self, value: i32) -> i32 => value", "InvalidConstraint_Kd")]
    [InlineData("dup3", "contract Marker\ncontract Other\ncontract Another\nopen struct Base<T>\n    public virtual func f(self: objref/Self, value: i32) -> i32\n        T is Copy and Marker\n        return value\nstruct Derived<U> : Base<U>\n    U is not Copy\n    Self is Other when U is Marker\n        override func f(self: objref/Self, value: i32) -> i32 => value\n    Self is Another when U is Marker\n        override func f(self: objref/Self, value: i32) -> i32 => value", "DuplicateOverride_Kd InvalidConstraint_Kd InvalidConstraint_Kd")]
    [InlineData("and2", "contract Marker\ncontract Other\nopen struct Base<T>\n    public virtual func f(self: objref/Self, value: i32) -> i32 => value\nstruct Derived<U> : Base<U>\n    U is not Copy\n    Self is Other when U is Copy and Marker\n        override func f(self: objref/Self, value: i32) -> i32 => value", "InvalidConstraint_Kd")]
    [InlineData("cpy1", "contract Marker\nopen struct Base<T>\n    public virtual func f(self: objref/Self, value: i32) -> i32 => value\nstruct Derived<U> : Base<U>\n    Self is Marker when U is Copyy\n        override func f(self: objref/Self, value: i32) -> i32 => value", "UnresolvedBinding_Kd")]
    [InlineData("cfail", "contract Marker: Missing\ncontract Other\nopen struct Base<T>\n    public virtual func f(self: objref/Self, value: i32) -> i32 => value\nstruct Derived<U> : Base<U>\n    Self is Other when U is Marker\n        override func f(self: objref/Self, value: i32) -> i32 => value", "UnresolvedBinding_Kd")]
    public void AConditionOverAFailedInputPublishesNoConditionRecord(string form, string program, string codes)
    {
        var c = MinimalEmissionTest.Analyze(program + "\npublic func main() => ()");
        Assert.True(codes == string.Join(" ", c.Binding.Issues.Select(static x => x.Code.ToString()).Order(StringComparer.Ordinal)), $"{form}: {MinimalEmissionTest.Describe(c)}");
    }

    [Fact]
    public void EditingAnOriginalPremiseRevokesTheInheritedProof()
    {
        const string Source = "contract Marker\nopen struct Base<T>\n    public virtual func read(self: objref/Self) -> i32\n        T is Copy\n        return 1\nstruct Derived<U> : Base<U>\n    Self is Marker when U is Copy\n        override func read(self: objref/Self) -> i32 => 2\n()";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var donor = MinimalEmissionTest.Analyze(Source.Replace("T is Copy", "T is Owned", StringComparison.Ordinal));
        var original = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.IsVirtual);
        var changed = KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.IsVirtual);
        var replacement = ParseTestHelper.Detach(changed.TypeConstraints[0], new CodeBlockKoto(original.CodeContext));
        Assert.True(KotoHelper.Replace(original, original.TypeConstraints[0], replacement));
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.UnprovenOverrideCondition_Kd);
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(c.Diagnostics.Finalize().Diagnostics, x => x.Code == "UnprovenOverrideCondition_Kd");
        Assert.Equal(new DiagnosticValue("proof", DiagnosticValueKind.Enumeration, "Unknown"), record.Reason![2]);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void InheritedPremisesReuseTheirStorage()
    {
        var c = MinimalEmissionTest.Analyze(Helper + "contract Marker\nopen struct Base<T>\n    public virtual func copy(self: objref/Self, value: ref/T) -> T\n        T is Copy\n        return Operations.duplicate(value)\nstruct Derived<U> : Base<U>\n    Self is Marker when U is Copy\n        override func copy(self: objref/Self, value: ref/U) -> U => Operations.duplicate(value)\n()");
        var complete = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => complete &= c.Bind().IsComplete));
        Assert.True(complete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConditionDiagnosticsIdentifyTheUnprovenClauseInCliAndLsp(bool refuted)
    {
        const string Source = "contract Marker\nopen struct Base<T>\n    public virtual func read(self: objref/Self) -> i32 => 1\nstruct Derived<U> : Base<U>\n    Self is Marker when U is Copy\n        override func read(self: objref/Self) -> i32 => 2\nlet independent = missing";
        var source = refuted ? Source.Replace("struct Derived<U> : Base<U>\n", "struct Derived<U> : Base<U>\n    U is not Copy\n", StringComparison.Ordinal) : Source;
        var path = Path.GetFullPath("virtual-override-condition.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        c.Binding.ReportDiagnostics();
        if (refuted)
        {
            // R7-C3 C3-1b (F's C2 ruling 297 (b), DECISIONS Q13): Derived's `U is not Copy` against the block's condition `U is Copy` is the
            // block's own premise error (SPEC 8.2.3, 8.8.1; as O-296 (a)'s l2): InvalidConstraint_Kd at the conditional, and dev's
            // UnprovenOverrideCondition_Kd at `U is Copy` rests on it.
            Assert.DoesNotContain(TestDiagnostics.Of(c), x => x.Code == "UnprovenOverrideCondition_Kd");
            Assert.Contains(TestDiagnostics.Of(c), x => x.Code == "InvalidConstraint_Kd" && x.Text is { } text && text.StartsWith("Self is Marker when U is Copy", StringComparison.Ordinal));
            Assert.Contains(TestDiagnostics.Of(c), x => x.Code == "UnresolvedBinding_Kd" && x.Text == "missing");
            return;
        }

        var shown = Assert.Single(TestDiagnostics.Of(c), x => x.Code == "UnprovenOverrideCondition_Kd");
        Assert.Equal("U is Copy", shown.Text);
        Assert.Contains(TestDiagnostics.Of(c), x => x.Code == "UnresolvedBinding_Kd" && x.Text == "missing");
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize();
        var record = Assert.Single(result.Diagnostics, x => x.Code == shown.Code);
        Assert.Equal(DiagnosticCategory.Proof, record.Category);
        Assert.Equal(
            [new("condition", DiagnosticValueKind.Text, "U is Copy"), new("cause", DiagnosticValueKind.Enumeration, "Condition"), new("proof", DiagnosticValueKind.Enumeration, "Unknown")],
            record.Reason!);
        Assert.Contains(record.Related!, x => x.Role == "declaration" && x.Label == "original virtual slot");
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        Assert.Contains("original virtual slot", console.Text, StringComparison.Ordinal);
        // D3, Q13 M3: the removed Note restated the clause and its Unknown proof (the record's reason above); the CLI shows the clause as the
        // label. A Refuted override condition now meets the block's premise error first (ruling 297 (b)); no row pins its Refuted CLI/LSP record.
        Assert.Contains("^^^^^^^^^ U is Copy", console.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("is not implied", console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity], x => x.Code == record.Code);
            Assert.Equal(record.Display!.Range, sent.Range);
            Assert.Contains(record.Label!, sent.Message, StringComparison.Ordinal); // The clause, in the LSP message too.
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }
}
