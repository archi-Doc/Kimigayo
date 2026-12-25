// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>SPEC 8.1.1, 8.5.4: a family may borrow the target `T` of a pair `s/T` stored in `Self`; the formation condition
/// `for ref/Self during a` proves the stored pair's dependencies, and so the target's, outlive `a`.</summary>
public class AssociatedPairFormationTest
{
    private const string HasOut = "contract Has\n    associate Out\n";

    private const string HasX = "contract P\n    associate X\n";

    private const string PairSource = "contract Src\n    associate Item\nstruct S\n    Self is Src\n    associate Src.Item is i32\nstruct W<s/T>\n    T is Src\n    let b: T.Item\n";

    private const string Holder =
        "struct Holder<s/T>\n    s is value or valueborrow\n    Self is Peek\n    associate Peek.Item(a) is ref/T during a\n    var item: s/T\n" +
        "    public init(item: s/T) => self.item = item@move\n    public func peek(self: ref/Self during a) -> ref/T during a\n        return self.item@follow@ref\n";

    private const string Formed = "contract Peek\n    associate Item(a) for ref/Self during a\n    func peek(self: ref/Self during a) -> Self.Item(a)\n";

    private const string Uses =
        "func peekOf<C>(c: ref/C during b) -> C.(Peek).Item(b)\n    C is Peek\n    return c.peek()\n" +
        "let h = Holder<i32>.init(7)\nrequire h.peek() == 7 and peekOf(h@ref) == 7 else => $abort(\"peek\")\nConsole.writeLine(\"ok\")";

    private const string BorrowUses =
        "func peekOf<C>(c: ref/C during b) -> C.(Peek).Item(b)\n    C is Peek\n    return c.peek()\n" +
        "let n: i32 = 7\nvar m: i32 = 8\nlet h = Holder<ref/i32>.init(n@ref)\nlet u = Holder<uniq/i32>.init(m@uniq)\n" +
        "require h.peek() == 7 and peekOf(h@ref) == 7 and u.peek() == 8 and peekOf(u@ref) == 8 else => $abort(\"peek\")\nConsole.writeLine(\"ok\")";

    [Fact]
    public void PairTargetFamilyExecutes()
        => ScalarEmissionTest.EmitFixture("AssociatedPairTarget", Formed + Holder + Uses, "ok\n");

    // The family over a borrowed target: the stored reference's own Origin outlives the borrow of the Holder.
    [Fact]
    public void PairTargetFamilyExecutesForBorrowInstances()
        => ScalarEmissionTest.EmitFixture("AssociatedPairTargetBorrows", Formed + Holder + BorrowUses, "ok\n");

    // Without the formation condition nothing proves that the stored target outlives `a`.
    [Fact]
    public void PairTargetFamilyNeedsItsFormationCondition()
    {
        var c = MinimalEmissionTest.Analyze("contract Peek\n    associate Item(a)\n    func peek(self: ref/Self during a) -> Self.Item(a)\n" + Holder + "()");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == Kimi.DiagnosticCode.InvalidOriginBinding_Kd);
    }

    // SPEC 8.1.2, 8.5: a family over a pair layer, annotated or applied, is a conditional borrow of its target: `s/U during a` and
    // `s/T during a` return the stored application and the stored `W` in owner and ref instances alike (A.15). Each header slot is
    // anchored by a Field in every instance, and the ref instance is inferred, since a written Type argument cannot bind its own
    // omitted Origin yet (PLAN G10).
    [Fact]
    public void PairLayerFamiliesExecute()
    {
        const string Source = Formed + "contract Pick\n    associate Item(a) for ref/Self during a\n    func pick(self: ref/Self during a) -> Self.Item(a)\n" +
            "struct Pair<s/T, U> {x}\n    s is owner or ref\n    T is Copy\n    U is Copy\n" +
            "    Self is Peek\n    associate Peek.Item(a) is s/U during a\n    Self is Pick\n    associate Pick.Item(a) is s/T during a\n" +
            "    public let anchor: ref/i32 during x\n    public let first: s/T during x\n    public let other: s/U during x\n" +
            "    public init(anchor: ref/i32 during x, first: s/T during x, other: s/U during x)\n" +
            "        self.anchor = anchor\n        self.first = first@move\n        self.other = other@move\n" +
            "    public func peek(self: ref/Self during a) -> s/U during a\n        return self.other\n" +
            "    public func pick(self: ref/Self during a) -> s/T during a\n        return self.first\n" +
            "func peekOf<C>(c: ref/C during b) -> C.(Peek).Item(b)\n    C is Peek\n    return c.peek()\n" +
            "func pickOf<C>(c: ref/C during b) -> C.(Pick).Item(b)\n    C is Pick\n    return c.pick()\n" +
            "let k: i32 = 9\nlet y: i64 = 7\nlet h = Pair.init(k@ref, k@ref, y@ref)\nlet g = Pair<i32, i64>.init(k@ref, 5, 6)\n" +
            "Console.writeLine(\"\\(peekOf(h@ref)) \\(peekOf(g@ref)) \\(pickOf(h@ref)) \\(pickOf(g@ref))\")";
        ScalarEmissionTest.EmitFixture("AssociatedPairLayers", Source, "7 6 9 5\n");
    }

    // SPEC 8.1.2, 8.5, 23.1.2: pair-layer families are formed like borrows whose slot exists in the binder's borrow cases. A missing
    // formation condition and a slot that the target's Origins do not provably outlive, `static` included, are each one record, as for
    // the concrete twin; a binder admitting an object Semantics stays Unsupported, beside its own unproven Object Target.
    [Theory]
    [InlineData(Formed + "struct H<s/T>\n    s is owner or ref\n    T is Copy\n    Self is Peek\n    associate Peek.Item(a) is s/T during a\n    var item: s/T\n    public init(item: s/T) => self.item = item@move\n    public func peek(self: ref/Self during a) -> s/T during a\n        return self.item\n", new string[0])]
    [InlineData("contract Peek\n    associate Item(a) for ref/Self during a\nstruct H<s/T, U>\n    s is value or valueborrow\n    Self is Peek\n    associate Peek.Item(a) is Option<s/U during a>\n    var item: s/T\n    var other: U\n", new string[0])]
    [InlineData("contract Peek<s/T, U>\n    s is value or valueborrow\n    associate Item(a) is s/U during a\n", new string[0])]
    [InlineData("contract Peek<s/T, U>\n    s is value or valueborrow\n    associate Item(a) for s/U during a\n", new string[0])]
    // M's o757 ruling 33 Q2 (R4, superseding 32.1): one failure, `U outlives a` unproven, recorded twice, the specification's step
    // (InvalidOriginBinding_Kd) and its owned-atom row (UnprovenOriginRelation_Kd, the Proof record at the specification's Type), as dev
    // records the concrete form; the copy leaves for the whole family in its own unit (PLAN G2192).
    [InlineData("contract Peek\n    associate Item(a)\nstruct H<s/T, U>\n    s is value or valueborrow\n    Self is Peek\n    associate Peek.Item(a) is s/U during a\n    var item: s/T\n", new[] { "InvalidOriginBinding_Kd", "UnprovenOriginRelation_Kd" })]
    [InlineData("contract Peek\n    associate Item(a)\nstruct H<s/T>\n    s is value or valueborrow\n    Self is Peek\n    associate Peek.Item(a) is s/T during a\n    var item: s/T\n", new[] { "InvalidOriginBinding_Kd", "UnprovenOriginRelation_Kd" })]
    // M's o757 ruling 31 (reading F; owner question O-782), O-774 (A), as O-820 (B') places it; SPEC 8.6.1, 8.5.4: the uniq case's
    // `U outlives static` names no Origin parameter of the family, so it is the conformance's condition, never H's formation: owed at each
    // use of the conformance and assumed by the specification's proof of 8.5.4's conditions. Valid.
    [InlineData("contract Peek\n    associate Item(a) for ref/Self during a\nstruct H<s/T, U>\n    s is owner or uniq\n    Self is Peek\n    associate Peek.Item(a) is s/U during static\n    var item: s/T\n", new string[0])]
    [InlineData("contract Peek\n    associate Item(a) for ref/Self during a\nstruct H<s/T, U>\n    s is owner or uniq\n    U is Owned\n    Self is Peek\n    associate Peek.Item(a) is s/U during static\n    var item: s/T\n", new string[0])]
    // M's o757 ruling 31, O-774 (A); SPEC 15.3.2 / 15.3.3: the Field `other` publishes `U outlives b` as H's formation, a premise in H's
    // own frame, the specification's included; the domain gives the conditions naming `a`. Valid.
    [InlineData("contract Peek\n    associate Item(a) for ref/Self during a\nstruct H<s/T, U> {b}\n    s is owner or ref\n    Self is Peek\n    associate Peek.Item(a) is s/(ref/U during b) during a\n    var item: s/T\n    var other: ref/U during b\n", new string[0])]
    [InlineData("contract Peek\n    associate Item(a) for ref/Self during a\nstruct H<s/T, U>\n    s is owner or obj\n    Self is Peek\n    associate Peek.Item(a) is s/U during a\n    var item: s/T\n", new[] { "UnprovenConstraint_Kd", "Unsupported_Kd" })]
    public void PairLayerFamiliesAreFormedLikeBorrows(string source, string[] codes)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(codes.Order(), c.Binding.Issues.Select(static x => x.Code.ToString()).Order());
    }

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records), the verdict from SPEC. A marker other
    // than guard names the unit or PLAN row that the row came with; an Explicit row is Explicit until its PLAN row closes and its unit removes the marker.
    [Theory]
    // SPEC 8.2.1, 8.1.1, 8.5.2, 9.2: a pair target is a clause's subject and a projection's base; only a standalone value Type use is restricted, so a
    // premise on it proves its projection whatever `s` admits.
    [InlineData("C6", "g202", HasOut + "struct EQ<s/T>\n    T is Has\n    let v: T.(Has).Out\n", "")]
    [InlineData("guard", "g202o", HasOut + "struct EQ<s/T>\n    s is owner\n    T is Has\n    let v: T.(Has).Out\n", "")]
    [InlineData("C6", "g202-subject", HasOut + "struct EC<s/T>\n    T is Has\n    T.(Has).Out is Copy\n    let v: i32\n", "")]
    [InlineData("C6", "g202-param", HasOut + "func f<s/T>(x: s/T, y: T.(Has).Out)\n    T is Has\n    ()\n", "")]
    [InlineData("C6", "g202-origin", HasOut + "struct EQo<s/T> {a}\n    T is Has\n    let v: ref/T.(Has).Out during a\n", "")]
    [InlineData("C6", "g327-rc", PairSource + "struct D\n    let w: W<rc/S>\n", "")]
    [InlineData("C6", "g327-own", PairSource + "struct D\n    let w: W<S>\n", "")]

    // SPEC 8.1.1: a standalone value-Type use of the pair target keeps its role, where `s` may admit an object Semantics.
    [InlineData("guard", "g202-standalone", HasOut + "struct EN<s/T>\n    T is Has\n    let v: Option<T>\n", "UnprovenConstraint_Kd: let v: Option<T>")]
    [InlineData("guard", "g202-lose", "func lose<s/T>(x: s/T)\n    let empty: Option<T> = .None\n", "UnprovenConstraint_Kd: let empty: Option<T> = .None")]

    // SPEC 8.6.4: a Type function is called through the Type; its qualifier forms no value of Type T, so no role applies.
    [InlineData("guard", "g202-typecall", "contract Mk\n    func make() -> i32\nfunc f<s/T>(x: s/T) -> i32\n    T is Mk\n    return T.make()\n", "")]

    // SPEC 8.1.3: a pair target has no Type slot, so a receiver writing Type arguments forms no Type and keeps its own record (C6B-F7).
    [InlineData("guard", "g202-targs", HasOut + "struct EG<s/T>\n    T is Has\n    let v: T<i32>.(Has).Out\n", "InvalidTypeFormation_Kd: let v: T<i32>.(Has).Out")]
    [InlineData("guard", "g202-targs-body", HasOut + "func f<s/T>(x: s/T) -> ()\n    s is owner\n    T is Has\n    let z: Option<T<i32>.(Has).Out> = .None\n    ()\n", "InvalidTypeFormation_Kd: let z: Option<T<i32>.(Has).Out> = .None")]

    // SPEC 8.3.2 Closed world, 10.6: a target with no path to the Contract is Refuted at the use, and the declaration stays valid.
    [InlineData("C6", "g327-bad", PairSource + "struct N\n    let x: i32\nstruct D\n    let w: W<rc/N>\n", "UnsatisfiedConstraint_Kd: let w: W<rc/N>")]
    public void APremiseOnAPairTargetProvesItsProjection(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 8.1.1, 8.5.1 (R7-C2 c3-3 b1b): an associated Type denotes a complete Type, so a pair applied to it has the value role with no
    // premise on it, where every admitted case of `s` is owner, raw, ref or uniq (the valid rows without ObjectPayload were
    // UnprovenConstraint_Kd at the application). An object case still needs its Object Target (8.7.3).
    [Theory]
    [InlineData("a5-noid-v", HasX + "func f<s/A, T>(x: s/A, y: s/T.(P).X) -> i32\n    s is owner or raw\n    T is P\n    return 0\n", "")]
    [InlineData("a5-noid-ref-v", HasX + "func f<s/A, T>(x: s/A, y: s/T.(P).X) -> i32\n    s is owner or ref\n    T is P\n    return 0\n", "")]
    [InlineData("a5-noid-obj-i", HasX + "func f<s/A, T>(x: s/A, y: s/T.(P).X) -> i32\n    s is owner or obj\n    T is P\n    return 0\n", "UnprovenConstraint_Kd: func f<s/A, T>(x: s/A, y: s/T.(P).X) -> i32")]
    [InlineData("a5-noid-objp-v", HasX + "func f<s/A, T>(x: s/A, y: s/T.(P).X) -> i32\n    s is owner or obj\n    T is P\n    T.(P).X is ObjectPayload\n    return 0\n", "")]
    [InlineData("a5-tr-v", HasX + "func f<s/A, T, V>(x: s/A, y: s/T.(P).X) -> i32\n    s is owner or raw\n    T is P\n    T.(P).X is V\n    V is raw/i32\n    return 0\n", "")]
    public void AnAssociatedTypeHasTheValueRoleOfItsKind(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [c3-3 b1b]", program + "()", records);
}
