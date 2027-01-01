// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.RegularExpressions;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 8.15 Semantics cases: the outer Origin <c>o</c> of a pair binder (SPEC 8.1.1), the complete Type every pair
/// layer takes in one admitted case, the bare-acquisition plan per case (SPEC 8.14) and the binders in scope of a body.</summary>
public class PairCaseTypeTest
{
    private const string Box = "struct Box<E>\n    public var item: E\n    public init(item: E) => self.item = item@move\n";

    private const string Node = "struct Node\n    public var n: i32\n    public init(n: i32) => self.n = n\n";

    private const string NeedInt = "func needInt<U>(x: U) -> i32\n    U is PrimitiveInteger\n    return 0\n";

    private const string Main = "public func main() => ()\n";

    private const string Cards = "struct Card\n    public var n: i32\n    public init(n: i32) => self.n = n\nfunc edit(x: uniq/Card) => x.n += 1\nfunc look(x: ref/Card) -> i32 => x.n\n" +
        "func hand(x: obj/Card) -> i32 => x.n\nfunc same<X>(x: X, y: X) => ()\nfunc keep<X>(x: X) => ()\n";

    private const string Slot = "struct F<s/T> {origin a}\n    s is ref\n    public let v: s{a}/T\n    public init(v: s{a}/T) => self.v = v@move\n";

    private const string Need = "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\n";

    private const string Call = "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n";

    [Fact]
    public void CaseTypeFormsTheCompleteTypeOfEachCase()
    {
        var c = Parse(Box + "func f<s/T>(value: s/T, shared: ref/Box<s/T>, applied: s/Box<T>) -> ()\n    s is owner or uniq\n    ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Function(c, "f");
        var target = f.SymbolOf()!.Schema!.GenericSlots[0].Symbol;
        var whole = target.WholeType!;
        var projection = target.Type!;
        var o = c.Binding.PairOuterOrigin(target);
        ReadOnlySpan<PairCase> uniq = [new(target, SemanticsKind.Uniq)];
        ReadOnlySpan<PairCase> owner = [new(target, SemanticsKind.Owner)];

        var exclusive = c.Binding.CaseType(whole, uniq);
        Assert.Equal(BoundTypeKind.Semantics, exclusive.Kind);
        Assert.Equal(SemanticsKind.Uniq, exclusive.Semantics);
        Assert.Same(projection, exclusive.Components[0]);
        Assert.Same(o, exclusive.Origin);
        Assert.Same(exclusive, c.Binding.CaseType(whole, uniq));
        Assert.Same(projection, c.Binding.CaseType(whole, owner));

        var shared = f.Parameters[1].Type.TypeOf()!;
        var sharedUniq = c.Binding.CaseType(shared, uniq);
        Assert.Equal(SemanticsKind.Ref, sharedUniq.Semantics);
        Assert.Same(shared.Origin, sharedUniq.Origin);
        Assert.Same(exclusive, sharedUniq.Components[0].Components[0]);
        Assert.Same(projection, c.Binding.CaseType(shared, owner).Components[0].Components[0]);

        var applied = f.Parameters[2].Type.TypeOf()!;
        Assert.Equal(BoundTypeKind.SemanticsApplication, applied.Kind);
        var appliedUniq = c.Binding.CaseType(applied, uniq);
        Assert.Equal(SemanticsKind.Uniq, appliedUniq.Semantics);
        Assert.Same(applied.Components[0], appliedUniq.Components[0]);
        Assert.Same(applied.Origin, appliedUniq.Origin); // The application's own conditional slot, never W's outer Origin.
        Assert.Same(applied.Components[0], c.Binding.CaseType(applied, owner));

        Assert.Same(BoundType.I32, c.Binding.CaseType(BoundType.I32, uniq));
        Assert.Same(projection, c.Binding.CaseType(projection, uniq));
    }

    // SPEC 8.15.2 (DECISIONS R4-M246, R7-M208; PLAN G4202): a pair slot holds its binder's whole Type. In the owner case `T` alone says no case, so
    // the argument stays as formed, an Item's as a Struct's (fail-before: the Item's was `T`, whose own direct target is another Type); in the uniq
    // case an Item's is the case's Type, and a Struct's stays as its storage was formed. A plain slot's is the case's in each.
    [Theory]
    [InlineData("two<s/T, s/T>", false)]
    [InlineData("Two<s/T, s/T>.make", true)]
    [InlineData("Two<s/T, s/T>.make()", true)]
    public void APairSlotsArgumentStaysAsFormed(string value, bool stored)
    {
        var c = Parse($"struct Two<h/V, W>\n    public init() => ()\n    public func make() -> Two<h/V, W> => Two<h/V, W>.init()\nfunc two<h/V, W>(a: h/V, b: W) -> () => ()\n" +
            $"func f<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    let v = {value}\n    ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var target = Function(c, "f").SymbolOf()!.Schema!.GenericSlots[0].Symbol;
        var type = KotoTree.Walk(Function(c, "f")).OfType<VariableKoto>().Single(static x => x.NameKoto.IdentifierName == "v").SymbolOf()!.Type!;
        foreach (var semantics in new[] { SemanticsKind.Owner, SemanticsKind.Uniq })
        {
            ReadOnlySpan<PairCase> cases = [new(target, semantics)];
            var formed = c.Binding.CaseType(type, cases);
            Assert.Same(formed, c.Binding.CaseType(formed, cases));
            var (whole, instance) = type.Components.Count == 1 ? (type.Components[0], formed.Components[0]) : (type, formed); // A member's Item: its declaring Type.
            Assert.True(whole.Components[0].IsPairLayer);
            Assert.Same(stored || semantics == SemanticsKind.Owner ? whole.Components[0] : c.Binding.CaseType(whole.Components[0], cases), instance.Components[0]);
            Assert.Same(c.Binding.CaseType(whole.Components[1], cases), instance.Components[1]);
        }
    }

    [Fact]
    public void NestedPairLayersFormInnerFirst()
    {
        var c = Parse("func g<s/T, t/U>(value: s/(t/U)) -> ()\n    s is value or valueborrow\n    t is valueborrow\n    ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var g = Function(c, "g");
        var outer = g.SymbolOf()!.Schema!.GenericSlots[0].Symbol;
        var inner = g.SymbolOf()!.Schema!.GenericSlots[1].Symbol;
        var type = g.Parameters[0].Type.TypeOf()!;
        ReadOnlySpan<PairCase> cases = [new(outer, SemanticsKind.Ref), new(inner, SemanticsKind.Uniq)];
        var formed = c.Binding.CaseType(type, cases);
        Assert.Equal(SemanticsKind.Ref, formed.Semantics);
        Assert.Same(type.Origin, formed.Origin);
        Assert.Equal(SemanticsKind.Uniq, formed.Components[0].Semantics);
        Assert.Same(inner.Type, formed.Components[0].Components[0]);
        ReadOnlySpan<PairCase> owners = [new(outer, SemanticsKind.Owner), new(inner, SemanticsKind.Owner)];
        Assert.Same(inner.Type, c.Binding.CaseType(type, owners));
    }

    [Fact]
    public void PairOuterOriginIsOneFixedAtomPerBinder()
    {
        var c = Parse("func f<s/T>(value: s/T, other: s/T) -> ()\n    s is owner or uniq\n    ()\nfunc g<s/T>(value: s{origin a}/T) -> ()\n    s is ref or uniq\n    ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var f = Function(c, "f");
        var g = Function(c, "g");
        var ft = f.SymbolOf()!.Schema!.GenericSlots[0].Symbol;
        var gt = g.SymbolOf()!.Schema!.GenericSlots[0].Symbol;
        var o = c.Binding.PairOuterOrigin(ft);
        Assert.Equal(OriginKind.Parameter, o.Kind);
        Assert.Same(f, o.Binder);
        Assert.Same(ft.Declaration, o.Occurrence);
        Assert.True(o.Slot < 0);
        Assert.NotSame(o, c.Binding.PairOuterOrigin(gt));
        Assert.Same(o, c.Binding.OuterOrigin(ft.WholeType!));
        Assert.Same(o, c.Binding.OuterOrigin(f.Parameters[1].Type.TypeOf()!));
        Assert.Null(ft.WholeType!.Origin);

        // An annotated occurrence is a pair layer whose slot is the annotation (SPEC 8.1.2).
        var annotated = g.Parameters[0].Type.TypeOf()!;
        Assert.True(Binding.TryPairLayer(annotated, out var whole, out var target));
        Assert.Same(gt.WholeType, whole);
        Assert.Same(gt.Type, target);
        Assert.Same(g.SymbolOf()!.Schema!.Origins[0].Origin, c.Binding.OuterOrigin(annotated));

        Assert.True(c.Bind().IsComplete);
        Assert.Same(o, c.Binding.PairOuterOrigin(Function(c, "f").SymbolOf()!.Schema!.GenericSlots[0].Symbol));
    }

    [Theory]
    [InlineData("s is owner or uniq\n    T is Copy", SemanticsMask.None, SemanticsMask.Uniq)]
    [InlineData("s is owner or uniq", SemanticsMask.Owner, SemanticsMask.Uniq)]
    [InlineData("s is ref or uniq", SemanticsMask.None, SemanticsMask.Uniq)]
    [InlineData("s is uniq", SemanticsMask.None, SemanticsMask.Uniq)]
    [InlineData("s is value or valueborrow\n    T is Copy", SemanticsMask.None, SemanticsMask.Uniq)]
    [InlineData("s is owner or rc\n    T is Copy", SemanticsMask.Rc, SemanticsMask.None)]
    [InlineData("s is objref or objuniq", SemanticsMask.None, SemanticsMask.ObjUniq)]
    [InlineData("s is uniq or objuniq", SemanticsMask.None, SemanticsMask.Uniq | SemanticsMask.ObjUniq, true)]
    public void BareAcquisitionPlansEachAdmittedCase(string premises, SemanticsMask failing, SemanticsMask reborrow, bool family = false)
    {
        // A family row plans the body local `y = p@s`, an adaptation family (SPEC 13.5.5; PLAN G755): each case is its complete child;
        // its uniq case borrows the handle's slot, so no application has its cases (PLAN G759).
        var c = Parse(family
            ? Node + $"func f<s/T>(value: s/T, o: obj/Node) -> ()\n    {premises}\n    var p = o@move\n    let y = p@s\n    ()"
            : $"func f<s/T>(value: s/T) -> ()\n    {premises}\n    ()");
        c.Bind();
        var f = Function(c, "f");
        Koto node = family ? KotoTree.Walk(f).OfType<VariableKoto>().Single(static x => x.NameKoto.IdentifierName == "y") : f.Parameters[0].Type;
        var type = family ? node.SymbolOf()!.Type! : f.Parameters[0].Type.TypeOf()!;
        Assert.Equal(family, type.Kind == BoundTypeKind.SemanticsAdaptation);
        Assert.Equal(failing, c.Binding.BareAcquisition(type, node, out var reborrowed));
        Assert.Equal(reborrow, reborrowed);
        Assert.Equal(SemanticsMask.None, c.Binding.BareAcquisition(BoundType.I32, node, out var none));
        Assert.Equal(SemanticsMask.None, none);
    }

    [Fact]
    public void PairBindersListsTheScopeChainOuterFirst()
    {
        var c = Parse("struct Holder<h/H>\n    h is value or valueborrow\n    public var item: h/H\n    public init(item: h/H) => self.item = item@move\n" +
            "    public func peek<s/T, u/V>(self: ref/Self, value: s/T, other: u/V) -> ()\n        s is owner or uniq\n        u is owner or rc\n        let k = func [value] () => ()\n        ()\n");
        c.Bind();
        var peek = Function(c, "peek");
        var binders = new List<PairBinder>();
        PairBinder.Collect(c.Binding, peek, binders);
        Assert.Equal(3, binders.Count);
        Assert.Equal("H", binders[0].Target.Name);
        Assert.Equal(SemanticsMask.Owner | SemanticsMask.ValueBorrow, binders[0].Admitted);
        Assert.Equal("T", binders[1].Target.Name);
        Assert.Equal(SemanticsMask.Owner | SemanticsMask.Uniq, binders[1].Admitted);
        Assert.Equal("V", binders[2].Target.Name);
        Assert.Equal(SemanticsMask.Owner | SemanticsMask.Rc, binders[2].Admitted);
        Assert.Equal(12, PairBinder.CaseProduct(binders));

        // The numbers (SPEC 8.15.2, 15.6.5): the binders that mix a borrow with another Semantics in their declaring scopes, outer first.
        Assert.Equal([BorrowPattern.Of(0), BorrowPattern.Of(1), BorrowPattern.None], binders.Select(static x => x.Bit));

        // Those that mix `owner` with a Semantics that is neither it nor a borrow have one too (3.5.2: such a pair's Copy may rest on `owner` alone): a binder's rank is its bit in both words.
        Assert.Equal([BorrowPattern.None, BorrowPattern.None, BorrowPattern.OtherOf(2)], binders.Select(static x => x.Other));

        var closure = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => x.IsAnonymous);
        PairBinder.Collect(c.Binding, closure, binders);
        Assert.Equal(3, binders.Count);
        Assert.Equal("H", binders[0].Target.Name);
        Assert.Equal("T", binders[1].Target.Name);
        Assert.Equal([BorrowPattern.Of(0), BorrowPattern.Of(1), BorrowPattern.None], binders.Select(static x => x.Bit));
        Assert.Equal([BorrowPattern.None, BorrowPattern.None, BorrowPattern.OtherOf(2)], binders.Select(static x => x.Other));
    }

    // SPEC 8.15.2: the product of the binders' cases, saturated; a scope without a binder has one case.
    [Fact]
    public void CaseProductSaturates()
    {
        var all = new PairBinder(null!, SemanticsMask.All, BorrowPattern.None, BorrowPattern.None);
        Assert.Equal(1, PairBinder.CaseProduct([]));
        Assert.Equal(18, PairBinder.CaseProduct([all, all with { Admitted = SemanticsMask.Owner | SemanticsMask.Ref }]));
        Assert.Equal(long.MaxValue, PairBinder.CaseProduct([.. Enumerable.Repeat(all, 30)]));
    }

    // SPEC 8.3.4, 8.15.2: a body always has cases. Where the premises empty a pair binder's set, the binder lists the nine Semantics
    // (BodyCases), while a reader that asks a requirement on them reads the empty set (AdmittedSemantics).
    [Theory]
    [InlineData("    s is owner\n    s is ref\n", SemanticsMask.None, SemanticsMask.All)]
    [InlineData("    s is owner or ref\n", SemanticsMask.Owner | SemanticsMask.Ref, SemanticsMask.Owner | SemanticsMask.Ref)]
    [InlineData("", SemanticsMask.All, SemanticsMask.All)]
    public void ABodyAlwaysHasCases(string premises, SemanticsMask admitted, SemanticsMask cases)
    {
        var c = Parse("func f<s/T>(x: s/T) -> ()\n" + premises + "    ()\n");
        c.Bind();
        var f = Function(c, "f");
        var binders = new List<PairBinder>();
        PairBinder.Collect(c.Binding, f, binders);
        var binder = Assert.Single(binders);
        Assert.Equal(cases, binder.Admitted);
        Assert.Equal(admitted, c.Binding.AdmittedSemantics(binder.Target.WholeType!, c.Binding.ConstraintScope(f)));
    }

    // SPEC 8.15.2 (RS-1): Next walks each borrow pattern within a given one once, from None up in ascending order, then None again.
    [Fact]
    public void NextWalksEachPatternWithinOnceAscending()
    {
        var within = BorrowPattern.Of(0) | BorrowPattern.Of(2);
        var (seen, pattern) = (new List<BorrowPattern>(), BorrowPattern.None);
        do
        {
            seen.Add(pattern);
        }
        while (!(pattern = pattern.Next(within)).IsNone);
        Assert.Equal([BorrowPattern.None, BorrowPattern.Of(0), BorrowPattern.Of(2), within], seen);
    }

    // SPEC 8.1.1, 15.6.1: in the admitted borrow cases a pair layer is a borrow of its target within its outer-Origin slot, so the
    // target's Origins outlive that slot by well-formedness; a premise `a outlives b` follows from `v: s{origin b}/Box<ref{origin a}/i32>`.
    [Fact]
    public void PairLayerWellFormednessProvesACalleePremise()
    {
        var c = Parse(Box + "func wrap(p: ref{origin y}/Box<ref{origin x}/i32>) -> ref{x}/i32\n    return p.item\n" +
            "func f<s/T>(v: s{origin b}/Box<ref{origin a}/i32>) -> ref{a}/i32\n    s is ref or uniq\n    return wrap(v@follow@ref)\n");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    // SPEC 8.15.2, 8.14, 3.2.1 (the owner's O-417 (a)): a Constraint `U is Copy` over a pair application is judged once over every case
    // its binder admits: Copy in every case is proven (cp-or, cp-r; cp-or was Unknown before the engine judged the cases), a
    // case that does not Copy leaves the requirement unproven (cp-ou, cases that differ) or refuted (cp-u, the one case). SPEC 8.7.2-
    // 8.7.4, 8.3.4, 10.1: the same for PrimitiveInteger, Sealed and ObjectPayload, refuted in every case where no case is an `owner`
    // integer (rv-prim; with `ref` alone `t` is ref/i32, whose value is read as at the twin's call, 8.2.3: rv-prim-r), and where the owner case's target is an open struct (pz-sl-or) or opts out (pz-op-or), so the lone
    // candidate is inapplicable (each was Unknown before the engine judged the cases: UnprovenConstraint_Kd); cases that differ stay
    // unproven (pz-pi-or).
    [Theory]
    [InlineData("cp-or", "func needCopy<U>(x: U) -> i32\n    U is Copy\n    return 0\nfunc k<s/T>(marker: s/T) -> i32\n    s is owner or ref\n    var a: i32 = 1\n    let t = a@s\n    return needCopy(t)\n", "")]
    [InlineData("cp-r", "func needCopy<U>(x: U) -> i32\n    U is Copy\n    return 0\nfunc k<s/T>(marker: s/T) -> i32\n    s is ref\n    var a: i32 = 1\n    let t = a@s\n    return needCopy(t)\n", "")]
    [InlineData("cp-ou", "func needCopy<U>(x: U) -> i32\n    U is Copy\n    return 0\nfunc k<s/T>(marker: s/T) -> i32\n    s is owner or uniq\n    var a: i32 = 1\n    let t = a@s\n    return needCopy(t)\n", "UnprovenConstraint_Kd needCopy(t)")]
    [InlineData("cp-u", "func needCopy<U>(x: U) -> i32\n    U is Copy\n    return 0\nfunc k<s/T>(marker: s/T) -> i32\n    s is uniq\n    var a: i32 = 1\n    let t = a@s\n    return needCopy(t)\n", "NoApplicableOverload_Kd needCopy(t)")]
    [InlineData("rv-prim", NeedInt + "func k<s/T>(marker: s/T) -> i32\n    s is ref or uniq\n    var a: i32 = 1\n    let t = a@s\n    return needInt(t)\n", "NoApplicableOverload_Kd needInt(t)")]
    [InlineData("rv-prim-r", NeedInt + "func k<s/T>(marker: s/T) -> i32\n    s is ref\n    var a: i32 = 1\n    let t = a@s\n    return needInt(t)\n", "")]
    [InlineData("pz-pi-or", NeedInt + "func k<s/T>(marker: s/T) -> i32\n    s is owner or ref\n    var a: i32 = 1\n    let t = a@s\n    return needInt(t)\n", "UnprovenConstraint_Kd needInt(t)")]
    [InlineData("pz-sl-or", "open struct Base\n    Self is Copy\n    public let number: i32 = 7\n    public init() => ()\nfunc needSealed<U>(x: U) -> i32\n    U is Sealed\n    return 0\nfunc k<s/T>(marker: s/T) -> i32\n    s is owner or ref\n    var a = Base.init()\n    let t = a@s\n    return needSealed(t)\n", "NoApplicableOverload_Kd needSealed(t)")]
    [InlineData("pz-op-or", "struct Parser\n    Self is not ObjectPayload\n    Self is Copy\n    public let number: i32 = 7\n    public init() => ()\nfunc needPayload<U>(x: U) -> i32\n    U is ObjectPayload\n    return 0\nfunc k<s/T>(marker: s/T) -> i32\n    s is owner or ref\n    var a = Parser.init()\n    let t = a@s\n    return needPayload(t)\n", "NoApplicableOverload_Kd needPayload(t)")]
    public void AnIntrinsicRequirementOnAPairIsJudgedOverEveryCase(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);

    // SPEC 8.15.2, 15.6.5 (PLAN G1943, DECISIONS R7-M348): a pair binder is numbered among the binders of its chain that mix a borrow
    // with another Semantics in their declaring scopes (PairBinder.Bit), so one-case binders before it change nothing (a -64 row is its
    // -63 or index-0 twin's verdict, one line lower). Only a binder with no number, the 65th or later to mix, is the located limit at that
    // binder in a body in its scope (CheckCaseBound), whatever the body asks: alone where every definition is within the case bound
    // (res-n-v), beside OwnershipCaseLimit_Kd where one is past it (res-v). Without it a bound of a local region under its slot would hold in
    // every case. A declaration with no body in the binder's scope has no limit. Nor does A5 read a binder as another (MirCases.Borrows;
    // wrap-*: s is the first). `«z»`, or `«z1»` after a binder, and `«is»` stand for `count` pair binders that each admit only `ref` (one
    // Semantics case, 8.3.4) and their clauses; `«os»` for those clauses admitting `owner or ref` (each binder mixes) and `«rs»` for a
    // member's clauses narrowing them to `ref`.
    [Theory]
    [InlineData(63, Need + "func f<«z»s/T>(q: ref/i32) -> i32\n«is»    s is owner or ref\n    q outlives static\n    let b: (Option<D{origin y}>, Option<s{y}/ref{q}/i32>) = (.None, .None)\n    need(b@move)\n    return 0\n", "UnprovenConstraint_Kd 73:5")] // q3c-i-63: I, guard: y has no bound where s is owner, so no candidate, and `Owned` is unproven (R7-M290)
    [InlineData(64, Need + "func f<«z»s/T>(q: ref/i32) -> i32\n«is»    s is owner or ref\n    q outlives static\n    let b: (Option<D{origin y}>, Option<s{y}/ref{q}/i32>) = (.None, .None)\n    need(b@move)\n    return 0\n", "UnprovenConstraint_Kd 74:5")] // q3c-i-64: I: q3c-i-63's record (R7-M290's limit before)
    [InlineData(63, "func f<«z»s/T>(x: ref/i32, p: ref/i32, y: ref/i32) -> i32\n«is»    s is owner or ref\n    x outlives p\n    var b: ref/i32 = y\n    var a: ref/i32 = p\n    a = b\n    let w: Option<s{b}/ref{a}/i32> = .None\n    let d = func [b@move] (z: ref{x}/i32) -> ref{b}/i32 => z\n    return 0\n", "UnprovenOriginRelation_Kd 71:60")] // q3-i-63: I, guard
    [InlineData(64, "func f<«z»s/T>(x: ref/i32, p: ref/i32, y: ref/i32) -> i32\n«is»    s is owner or ref\n    x outlives p\n    var b: ref/i32 = y\n    var a: ref/i32 = p\n    a = b\n    let w: Option<s{b}/ref{a}/i32> = .None\n    let d = func [b@move] (z: ref{x}/i32) -> ref{b}/i32 => z\n    return 0\n", "UnprovenOriginRelation_Kd 72:60")] // q3-i-64 (= c64-i): I: q3-i-63's record at the Closure's `=> z` (the limit before)
    [InlineData(63, Need + "func f<«z»s/T>(q: ref/i32, r: ref/i32) -> i32\n«is»    s is owner or ref\n    r outlives static\n    var h: Option<D{origin x}> = .None\n    let k: Option<s{x}/ref{q}/i32> = .None\n    let k2: Option<ref{x}/ref{r}/i32> = .None\n    need(h@move)\n    return 0\n", "UnprovenConstraint_Kd 75:5")] // q12b-i-63: I, guard
    [InlineData(64, Need + "func f<«z»s/T>(q: ref/i32, r: ref/i32) -> i32\n«is»    s is owner or ref\n    r outlives static\n    var h: Option<D{origin x}> = .None\n    let k: Option<s{x}/ref{q}/i32> = .None\n    let k2: Option<ref{x}/ref{r}/i32> = .None\n    need(h@move)\n    return 0\n", "UnprovenConstraint_Kd 76:5")] // q12b-i-64: I: its record alone
    [InlineData(64, Need + "func f<«z»s/T>(q: ref/i32, r: ref/i32, w: Option<s{static}/ref{q}/i32>) -> i32\n«is»    s is owner or ref\n    r outlives static\n    var h: Option<D{origin x}> = .None\n    let k: Option<s{x}/ref{q}/i32> = .None\n    let k2: Option<ref{x}/ref{r}/i32> = .None\n    need(h@move)\n    return 0\n", "")] // q12b-wf-v-64: V, rejected before (the limit and its dependent records)
    [InlineData(63, "func f<«z»s/T>(b: ref{origin c}/Option<s{origin a}/T>, x: ref{a}/i32) -> i32\n«is»    s is owner or ref\n    let e: Option<s{c}/ref{a}/i32> = .None\n    return 0\n", "")] // q5-cv-63: V, guard
    [InlineData(64, "func f<«z»s/T>(b: ref{origin c}/Option<s{origin a}/T>, x: ref{a}/i32) -> i32\n«is»    s is owner or ref\n    let e: Option<s{c}/ref{a}/i32> = .None\n    return 0\n", "")] // q5-cv-64: V, rejected before: as q12b-wf-v-64
    [InlineData(64, "func f<«z»s/T>(b: ref{origin c}/Option<s{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32\n«is»    s is owner or ref\n    a outlives c\n    return x\n", "")] // q5-v-64: V, rejected before (the limit)
    [InlineData(61, Call + "func f<«z»s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n«is»    s is owner or ref\n    t is owner or ref\n    hq.s outlives t0\n    var xk: C{origin x} = hr@move\n    var yk: C{origin y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s{x}/ref{y}/i32> = .None\n    let e2: Option<ref{w}/ref{y}/i32> = .None\n    let e3: Option<t{w}/ref{x}/i32> = .None\n    let d = func [yk@move] () -> i32\n        return 0\n    return 0\n", "")] // rc2-nv-61: V, guard
    [InlineData(62, Call + "func f<«z»s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n«is»    s is owner or ref\n    t is owner or ref\n    hq.s outlives t0\n    var xk: C{origin x} = hr@move\n    var yk: C{origin y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s{x}/ref{y}/i32> = .None\n    let e2: Option<ref{w}/ref{y}/i32> = .None\n    let e3: Option<t{w}/ref{x}/i32> = .None\n    let d = func [yk@move] () -> i32\n        return 0\n    return 0\n", "")] // rc2-nv-62: V, guard: t is the 64th
    [InlineData(63, Call + "func f<«z»s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n«is»    s is owner or ref\n    t is owner or ref\n    hq.s outlives t0\n    var xk: C{origin x} = hr@move\n    var yk: C{origin y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s{x}/ref{y}/i32> = .None\n    let e2: Option<ref{w}/ref{y}/i32> = .None\n    let e3: Option<t{w}/ref{x}/i32> = .None\n    let d = func [yk@move] () -> i32\n        return 0\n    return 0\n", "")] // rc2-nv-63: V, rejected before: t is the 65th binder, the 2nd that mixes
    [InlineData(62, Call + "func f<«z»s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n«is»    s is owner or ref\n    t is owner or ref\n    hq.s outlives t0\n    var xk: C{origin x} = hr@move\n    var yk: C{origin y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s{x}/ref{y}/i32> = .None\n    let e2: Option<ref{w}/ref{y}/i32> = .None\n    let e3: Option<t{w}/ref{x}/i32> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<t{t0}/ref{y}/i32> = .None\n        return 0\n    return 0\n", "")] // rc2-tv-62: V, accepted as at 61, where the oracle's own bit shows that the answer needs no limited case
    [InlineData(62, Call + "func f<«z»s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n«is»    s is owner or ref\n    t is owner or ref\n    var xk: C{origin x} = hr@move\n    var yk: C{origin y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s{x}/ref{y}/i32> = .None\n    let e2: Option<ref{w}/ref{y}/i32> = .None\n    let e3: Option<t{w}/ref{x}/i32> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<t{t0}/ref{y}/i32> = .None\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd 76:24")] // rc2-ti-62 (RS-7f c1b-2, SPEC 23.1.2: the relations of one use in two Semantics cases are one record; DECISIONS Q13, counted): I: nothing orders hq.s before t0; one failure in its case forms, as rc2-ti (RS-6b c2a, M's rs-6b rulings 13.2 and 16.2: consented)
    [InlineData(63, "func f<s/T«z1»>(b: ref{origin c}/Option<s{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32\n«is»    s is owner or ref\n    return x\n", "UnprovenOriginRelation_Kd 66:12")] // wrap-i-63: I, guard: `a outlives c` is unproven where s is owner
    [InlineData(64, "func f<s/T«z1»>(b: ref{origin c}/Option<s{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32\n«is»    s is owner or ref\n    return x\n", "UnprovenOriginRelation_Kd 67:12")] // wrap-i-64: I, fail-first: accepted, the 65th binder's `ref` read as s's
    [InlineData(63, "func f<s/T«z1»>(b: ref{origin c}/Option<s{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32\n«is»    s is owner or ref\n    a outlives c\n    return x\n", "")] // wrap-v-63: V, guard
    [InlineData(64, "func f<s/T«z1»>(b: ref{origin c}/Option<s{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32\n«is»    s is owner or ref\n    a outlives c\n    return x\n", "")] // wrap-v-64: V, guard: the 65th binder does not mix, so no limit
    [InlineData(64, Need + "func f<«z»U>(q0: ref/i32) -> i32\n«is»    if true\n        func g<s/T>(q: ref/i32) -> i32\n            s is owner or ref\n            q outlives static\n            let b: (Option<D{origin y}>, Option<s{y}/ref{q}/i32>) = (.None, .None)\n            need(b@move)\n            return 0\n        return 1\n    return 0\n", "UnprovenConstraint_Kd 76:13")] // nest2-i-64: I: a nested function's own binder, q3c's record at g's `need`
    [InlineData(64, "func f<«z»s/T>(p: ref/i32, q: ref/i32) -> ref{q}/i32\n«is»    s is owner or ref\n    let u: i32 = true\n    return p\n", "TypeMismatch_Kd 67:18 | UnprovenOriginRelation_Kd 68:12")] // ind-i-64: I: the body's independent records, without the limit
    [InlineData(63, Need + "struct N\n    public func need<T>(t: T) -> ()\n        T is Owned\nstruct H<«z»s/S> {origin q}\n«is»    s is owner or ref\n    q outlives static\n    public var n: i32 = if true\n        let b: (Option<D{origin y}>, Option<s{y}/ref{q}/i32>) = (.None, .None)\n        N.need(b@move)\n        yield 0\n    else => 0\n", "UnprovenConstraint_Kd 77:9")] // init-i-63: I, guard: as q3c-i-63 in a Field's initializer
    [InlineData(64, Need + "struct N\n    public func need<T>(t: T) -> ()\n        T is Owned\nstruct H<«z»s/S> {origin q}\n«is»    s is owner or ref\n    q outlives static\n    public var n: i32 = if true\n        let b: (Option<D{origin y}>, Option<s{y}/ref{q}/i32>) = (.None, .None)\n        N.need(b@move)\n        yield 0\n    else => 0\n", "UnprovenConstraint_Kd 78:9")] // init-i-64: I: init-i-63's record
    [InlineData(64, "struct H<«z»s/S>\n«is»    s is owner or ref\n    public var n: i32\n", "")] // init-v-64: V, guard: no body in the binder's scope, so no limit (DECISIONS BU-44)
    [InlineData(64, "open struct B\n    public var n: i32 = 0\nstruct S<«z»s/T> : B\n«is»    s is owner or ref\n", "")] // lim-base: V, rejected before: an implicit constructor's base call
    [InlineData(64, "struct S<«z»s/T>\n«is»    s is owner or ref\n", "")] // lim-struct: V, guard: the implicit constructor without a base has no code of its own
    [InlineData(64, "struct S<«z»U>\n«is»    public func m<s/T>(x: s/T) -> i32\n        s is owner or ref\n        return 0\n", "")] // lim-method: V, rejected before: a method's list continues its struct's
    [InlineData(64, "struct S<«z»s/T>\n«is»    s is owner or ref\n    public func m(x: ref/i32) -> i32\n        s is ref\n        return 0\n", "")] // lim-method-narrow: V, rejected before: the method's clause changes no number
    [InlineData(64, "contract C<«z»U>\n«is»    func m<s/T>(self: ref/Self, x: s/T) -> i32\n        s is owner or ref\n", "")] // lim-requirement: V, guard: a definition without parts
    [InlineData(64, "struct H<«z»s/S, u/U> {origin a, origin b}\n«is»    s is owner or ref\n    u is owner or ref\n    public let p: ref{a}/i32\n    public let r: ref{b}/i32\n    public var n: i32 = if true\n        let t: Option<u{a}/ref{b}/i32> = Option.None\n        yield 0\n    else => 0\n    public init(p: ref{a}/i32, r: ref{b}/i32)\n        s is ref\n        self.p = p\n        self.r = r\n", "UnprovenOriginRelation_Kd 71:23")] // h64-i: I, fail-first: H's record (where u is ref, t needs `b outlives a`), the constructor's `s is ref` moving no number
    [InlineData(64, "struct H<«z»s/S, u/U> {origin a, origin b}\n«is»    s is owner or ref\n    u is owner or ref\n    b outlives a\n    public let p: ref{a}/i32\n    public let r: ref{b}/i32\n    public var n: i32 = if true\n        let t: Option<u{a}/ref{b}/i32> = Option.None\n        yield 0\n    else => 0\n    public init(p: ref{a}/i32, r: ref{b}/i32)\n        s is ref\n        self.p = p\n        self.r = r\n", "")] // h64-v: V, rejected before (the limit at s and u)
    [InlineData(64, "contract K<W>\nfunc f<«z»y/Y, s/S, T>(t: T, e: Option<s{origin p}/ref{origin q}/i32>) -> ()\n    T is K<Option<s{p}/ref{q}/i32>>\n    y is ref\n«is»    s is owner or ref\n", "")] // k64-v: V, rejected before: e gives `q outlives p` where s is ref, whatever the clause order
    [InlineData(64, "contract K<W>\nfunc f<«z»y/Y, s/S, T>(t: T, e: Option<ref{origin q}/i32>, g: Option<ref{origin p}/i32>) -> ()\n    T is K<Option<s{p}/ref{q}/i32>>\n    y is ref\n«is»    s is owner or ref\n", "")] // k64-i: V (owner O-789 (P), O-877 (4)): the where clause's Type is f's premise, owed at each use; the body row below reads that premise in s's cases
    [InlineData(64, "contract K<W>\nfunc f<«z»y/Y, s/S, T>(t: T, e: Option<ref{origin q}/i32>, g: Option<ref{origin p}/i32>) -> ()\n    T is K<Option<s{p}/ref{q}/i32>>\n    y is ref\n«is»    s is owner or ref\n    let k: Option<ref{p}/ref{q}/i32> = .None\n", "UnprovenOriginRelation_Kd 70:19")] // k64-body-i: I: the premise gives `q outlives p` only where s is ref, so the binder's number decides the owner case's record
    [InlineData(0, "contract K<W>\nfunc f<z/Z, T>(t: T, q: ref/i32, p: ref/i32) -> ()\n    T is K<Option<z{p}/ref{q}/i32>>\n    z is owner\n", "")] // r-K0o-v: V, fail-first: a clause's Type over a binder narrowed to `owner` after it has no layer to check (no Condition before clause binding ends)
    [InlineData(0, "contract K<W>\nstruct S<z/Z, X> {origin q, origin p}\n    X is K<Option<z{p}/ref{q}/i32>>\n    z is owner\n    public let v: i32\n    public init(v: i32) => self.v = v\n", "")] // sk0o-v: V, fail-first: r-K0o-v's on a Type
    [InlineData(64, "struct S<A, «z»B, C0>\n«is»    public func m<s/T>(b: ref{origin c}/Option<s{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32\n        s is owner or ref\n        a outlives c\n        return x\n", "")] // m64-v: V, rejected before: a method's own binder behind its Type's one-case binders
    [InlineData(64, "struct S<«z»C0>\n«is»    public func f<s/T>(x: ref/i32, p: ref/i32, y: ref/i32) -> i32\n        s is owner or ref\n        x outlives p\n        x outlives y\n        var b: ref/i32 = y\n        var a: ref/i32 = p\n        a = b\n        let w: Option<s{b}/ref{a}/i32> = .None\n        let d = func [b@move] (z: ref{x}/i32) -> ref{b}/i32 => z\n        return 0\n", "")] // cm64-v: V, rejected before: a Closure in a method, s the 65th binder of the chain and the 1st that mixes
    [InlineData(100, "func f<t/U«z1», u/V, s/T>(b: ref{origin c}/Option<s{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32\n«is»    t is owner or ref\n    u is owner or ref\n    s is owner or ref or uniq\n    return x\n", "UnprovenOriginRelation_Kd 105:12")] // il3-i: I: three binders that mix (numbers 0, 1, 2) around 100 one-case ones; `a outlives c` unproven where s is owner
    [InlineData(64, "struct S<«z»m64/M64>\n«os»    m64 is owner or ref\n    public func g() -> i32\n«rs»        return 0\n", "OwnershipCaseLimit_Kd 1:1 | Unsupported_Kd 1:566")] // res-v: V, Resource: the Type's 2^65 cases, and m64, the 65th to mix, has no number (the residue beside a Resource record)
    [InlineData(64, "struct S<«z»C0>\n«os»    public let v: i32\n    public init(v: i32)\n«rs»        self.v = v\n    public func f<s/T>(b: ref{origin c}/Option<s{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32\n«rs»        s is owner or ref\n        a outlives c\n        return x\n", "Unsupported_Kd 133:19")] // res-n-v: V named (PLAN G1943): every definition within the case bound, the method's own s the 65th to mix: the limit alone
    [InlineData(63, "struct S<«z»C0>\n«o3»    public let v: i32\n    public init(v: i32)\n«rs»        self.v = v\n    public func f<s/T>(x: Option<s/T>) -> i32\n«rs»        s is owner or raw\n        return 0\n", "")] // num63-v: V, guard: 63 binders of three kinds have the first 63 numbers, one each, s the 64th (`owner or raw`: is it `owner`?)
    [InlineData(64, "struct S<«z»C0>\n«o3»    public let v: i32\n    public init(v: i32)\n«rs»        self.v = v\n    public func f<s/T>(x: Option<s/T>) -> i32\n«rs»        s is owner or raw\n        return 0\n", "Unsupported_Kd 133:19")] // num64-v: V named (PLAN G1943): s is the 65th that needs a number and has none; every definition is within the case bound
    public void ABinderIsNumberedAmongThoseThatMixInTheirDeclaringScopes(int count, string source, string records)
        => Assert.Equal(records, Records(source
            .Replace("«z»", string.Concat(Enumerable.Range(0, count).Select(static i => $"z{i}/Z{i}, ")), StringComparison.Ordinal)
            .Replace("«z1»", string.Concat(Enumerable.Range(0, count).Select(static i => $", z{i}/Z{i}")), StringComparison.Ordinal)
            .Replace("«is»", string.Concat(Enumerable.Range(0, count).Select(static i => $"    z{i} is ref\n")), StringComparison.Ordinal)
            .Replace("«os»", string.Concat(Enumerable.Range(0, count).Select(static i => $"    z{i} is owner or ref\n")), StringComparison.Ordinal)
            .Replace("«o3»", string.Concat(Enumerable.Range(0, count).Select(static i => $"    z{i} is owner or ref or raw\n")), StringComparison.Ordinal)
            .Replace("«rs»", string.Concat(Enumerable.Range(0, count).Select(static i => $"        z{i} is ref\n")), StringComparison.Ordinal)));

    // SPEC 8.3.4, 8.15.2, 15.6.5 (DECISIONS RS-1b, R7-M348): a binder's number is taken in its declaring scope after clause binding ends,
    // never in a reader's scope or during clause binding: a clause of an inner scope (H: the constructor's `s is ref`) or a later clause of
    // the same one (K: `z is ref` after a Type the clause before it forms) changes which binders mix there, and such a number would differ
    // between two readers of one row.
    [Theory]
    [InlineData("struct H<s/S, u/U> {origin a, origin b}\n    s is owner or ref\n    u is owner or ref\n    public let p: ref{a}/i32\n    public let r: ref{b}/i32\n    public var n: i32 = if true\n        let t: Option<u{a}/ref{b}/i32> = Option.None\n        yield 0\n    else => 0\n    public init(p: ref{a}/i32, r: ref{b}/i32)\n        s is ref\n        self.p = p\n        self.r = r\n", "UnprovenOriginRelation_Kd 7:23")] // H-i: I: t needs `b outlives a` where u is ref
    [InlineData("struct H<s/S, u/U> {origin a, origin b}\n    s is owner or ref\n    u is owner or ref\n    b outlives a\n    public let p: ref{a}/i32\n    public let r: ref{b}/i32\n    public var n: i32 = if true\n        let t: Option<u{a}/ref{b}/i32> = Option.None\n        yield 0\n    else => 0\n    public init(p: ref{a}/i32, r: ref{b}/i32)\n        s is ref\n        self.p = p\n        self.r = r\n", "")] // H-v: V
    [InlineData("contract K<W>\nfunc f<z/Z, s/S, T>(t: T, e: Option<s{origin p}/ref{origin q}/i32>) -> ()\n    T is K<Option<s{p}/ref{q}/i32>>\n    z is ref\n    s is owner or ref\n", "")] // K-v: V: e gives `q outlives p` where s is ref
    [InlineData("contract K<W>\nfunc f<z/Z, s/S, T>(t: T, e: Option<ref{origin q}/i32>, g: Option<ref{origin p}/i32>) -> ()\n    T is K<Option<s{p}/ref{q}/i32>>\n    z is ref\n    s is owner or ref\n", "")] // K-i: V (owner O-789 (P), O-877 (4)): the where clause's Type is f's premise, owed at each use; the body row below reads that premise in s's cases
    [InlineData("contract K<W>\nfunc f<z/Z, s/S, T>(t: T, e: Option<ref{origin q}/i32>, g: Option<ref{origin p}/i32>) -> ()\n    T is K<Option<s{p}/ref{q}/i32>>\n    z is ref\n    s is owner or ref\n    let k: Option<ref{p}/ref{q}/i32> = .None\n", "UnprovenOriginRelation_Kd 6:19")] // K-body-i: I: the premise gives `q outlives p` only where s is ref, so the binder's number decides the owner case's record
    [InlineData("contract K<W>\nfunc f<z/Z, s/S, T>(t: T, e: Option<ref{origin q}/i32>, g: Option<ref{origin p}/i32>) -> ()\n    T is K<Option<s{p}/ref{q}/i32>>\n    z is ref\n    s is owner or ref\n    let k: Option<s{p}/ref{q}/i32> = .None\n", "")] // K-body-v: V: the local's Type is the premise's in each case
    [InlineData("func f<s2/U, s/T>(x: ref/i32, y: ref/i32) -> i32\n    s2 is ref\n    s is owner or ref\n    var b: ref/i32 = y\n    let w: Option<s{b}/ref{x}/i32> = .None\n    let d = func [b@move] (z: ref{x}/i32) -> ref{b}/i32 => z\n    return 0\n", "UnprovenOriginRelation_Kd 6:60")] // q3b-i: I: `x outlives y` where s is owner
    [InlineData("func f<s2/U, s/T>(x: ref/i32, y: ref/i32) -> i32\n    s2 is ref\n    s is owner or ref\n    x outlives y\n    var b: ref/i32 = y\n    let w: Option<s{b}/ref{x}/i32> = .None\n    let d = func [b@move] (z: ref{x}/i32) -> ref{b}/i32 => z\n    return 0\n", "")] // q3b-v: V
    [InlineData("struct H<s2/U>\n    s2 is owner or ref\n    public func m<s/T>(x: ref/i32, y: ref/i32) -> i32\n        s is owner or ref\n        var b: ref/i32 = y\n        let w: Option<s{b}/ref{x}/i32> = .None\n        let d = func [b@move] (z: ref{x}/i32) -> ref{b}/i32 => z\n        return 0\n", "UnprovenOriginRelation_Kd 7:64")] // q3b-m-i: I: as q3b-i, the numbers of two scopes
    [InlineData("struct H<s2/U>\n    s2 is owner or ref\n    public func m<s/T>(x: ref/i32, y: ref/i32) -> i32\n        s is owner or ref\n        x outlives y\n        var b: ref/i32 = y\n        let w: Option<s{b}/ref{x}/i32> = .None\n        let d = func [b@move] (z: ref{x}/i32) -> ref{b}/i32 => z\n        return 0\n", "")] // q3b-m-v: V
    public void ABinderKeepsItsNumberWhateverAnInnerOrLaterClauseAdmits(string source, string records)
        => Assert.Equal(records, Records(source));

    // SPEC 15.4.3, 8.3, 8.8.1, 8.3.2 (DECISIONS R7-M372): a result default formed during clause binding (a Callable signature, a Contract's
    // Type argument, a Type requirement, an associated Type, a header an Origin's name demands) reads settled admitted sets: its binders'
    // Semantics premises, `when` lists included, are bound before any other clause, whatever the order. A set whose slot exists in every
    // case or in none is settled; a mixing one only where no Contract premise or Contract scope on its chain can narrow it later (W),
    // else the default is the located limit (DECISIONS R7-M640, Q39).
    [Theory]
    [InlineData("func g<s2/U, V, F>(d: s2/U, v: V, f: F) -> i32\n    s2 is ref or uniq\n    F is Callable<owner, (s2/Option<U>, V) -> ref/i32>\n    return 0\n", "")] // fp-g-v: V, fail-first (CheckFaulted_Kd before): a Callable signature's result default over s2's all-borrow cases (E1)
    [InlineData("func g<s/U, F>(d: s/U, f: F) -> i32\n    s is ref or uniq\n    F is Callable<owner, (s/U) -> ref/i32>\n    return 0\n", "")] // sw-orig-v: V, fail-first: the original s/U (E1)
    [InlineData("func g<s/U, F>(d: s/U, f: F) -> i32\n    s is ref or uniq\n    F is Callable<owner, (s/U) -> Option<ref/i32>>\n    return 0\n", "")] // sw-agg-v: V, fail-first: an aggregate result slot (E1)
    [InlineData("func g<s/U, F>(d: s/U, f: F) -> i32\n    s is owner or ref\n    F is Callable<owner, (s/U) -> ref/i32>\n    return 0\n", "")] // sw-oo-v: V, fail-first: a mixing binder, settled under W (Callable is intrinsic)
    [InlineData("func g<s/U, F>(d: s/U, f: F) -> i32\n    F is Callable<owner, (s/U) -> ref/i32>\n    return 0\n", "")] // sw-free-v: V, fail-first: no clause on s, all nine cases, settled under W
    [InlineData("func g<s/U, F>(d: s/U, f: F) -> i32\n    s is uniq\n    F is Callable<owner, (s/U) -> uniq/i32>\n    return 0\n", "")] // sw-ex-v: V, fail-first: an exclusive result over s's one borrow case
    [InlineData("func g<s/U, F>(d: s/U, f: F) -> i32\n    F is Callable<owner, (s/U) -> uniq/i32>\n    s is uniq\n    return 0\n", "")] // sw-order-v: V, fail-first: s is uniq written after the clause that reads it (SPEC 7.5)
    [InlineData("struct Holder<s/T, F>\n    s is ref or uniq\n    F is Callable<owner, (s/T) -> ref/i32>\n    let f: F\n", "")] // sw-st-v: V, fail-first: a struct's clause over its own binder
    [InlineData("struct Box<s/T>\n    s is ref or uniq\n    let n: i32\n    func apply<F>(self: ref/Self, f: F) -> i32\n        F is Callable<owner, (s/T) -> ref/i32>\n        return 0\n", "")] // sw-m-v: V, fail-first: a method's clause over its struct's binder
    [InlineData("contract Apply\n    func apply<s/U, F>(self: ref/Self, d: s/U, f: F) -> i32\n        s is ref or uniq\n        F is Callable<owner, (s/U) -> ref/i32>\n", "")] // sw-ct-v: V, fail-first: a Contract requirement's clause (every case, so W does not apply)
    [InlineData("contract Holds<X>\n    func get(self: ref/Self) -> i32\nfunc h<s/U, T>(d: s/U, t: ref/T) -> i32\n    s is ref or uniq\n    T is Holds<(s/U) -> ref/i32>\n    return 0\n", "")] // sw-carg-v: V, fail-first: a Contract's Type argument (E2)
    [InlineData("func g<s/U, F>(d: s/U, f: F) -> i32\n    s is ref or uniq\n    F is (s/U) -> ref/i32\n    return 0\n", "")] // sw-teq-v: V, fail-first: a Type requirement (E3)
    [InlineData("contract HasItem\n    associate Item\n\ncontract Marker\n\nstruct Holder<s/T>\n    s is ref or uniq\n    Self is HasItem when T is Marker\n        associate HasItem.Item is (s/T) -> ref/i32\n    let n: i32\n", "")] // sw-assoc2-v: V, fail-first: a conditional conformance's associated Type (E4)
    [InlineData("contract C\n    func size(self: ref/Self) -> i32\n\nstruct H<s/T>\n    s is owner or uniq\n    let n: i32\n    Self is C when s is uniq\n        public func size(self: ref/Self) -> i32\n            return self.n\n        public func apply<F>(self: ref/Self, f: F) -> i32\n            F is Callable<owner, (s/T) -> uniq/i32>\n            return self.n\n", "")] // tw-when-v: V, fail-first: a conditional block member reads the conformance scope, where `when s is uniq` narrows s
    [InlineData("contract C\n\nstruct H<s/T, F>\n    s is owner or uniq\n    Self is C when F is Callable<owner, (s/T) -> uniq/i32>, s is uniq\n    let f: F\n", "")] // tw-wcall-v: V, fail-first: a `when` Callable atom written before the Semantics atom that narrows its binder
    [InlineData("func g<s/U, F>(d: s/U, f: F) -> ref/i32\n    s is owner\n    F is Callable<owner, (s/U) -> ref/i32>\n    return f@move(d@move)\n", "")] // tw-own-use2-v: V, fail-first: no borrow case, so S's result is static, as the body's use needs
    [InlineData("struct View<T> {origin source}\n    let data: ref{source}/T\n\ncontract K<W>\n\nfunc g<s/U, X>(d: s/U, x: Option<ref{origin v}/i32>, y: X) -> ref/i32\n    s is ref or uniq\n    X is K<View<i32>{v}>\n    return $abort(\"no\")\n", "")] // e5-one-v: V: an Origin named in a Constraint demands g's header during clause binding (E5)
    [InlineData("contract Peek<s/T, U>\n    s is valueborrow\n\nfunc g<s2/V, U, X, F>(d: s2/V, x: X, f: F) -> i32\n    s2 is uniq\n    X is Peek<s2/V, U>\n    F is Callable<owner, (s2/V) -> uniq/i32>\n    return 0\n", "")] // tw-peek-cl-v: V, fail-first: every case is settled whatever a Contract premise supplies later
    [InlineData("contract C\n\nstruct Holder<s/T, F>\n    s is owner or ref\n    Self is C\n    F is Callable<owner, (s/T) -> ref/i32>\n    let f: F\n", "")] // tw-sconf-v: V, fail-first: a conformance declaration names a declared Contract but is no premise, so W holds (no NamesContract row)
    [InlineData("func g<s/U, F>(d: s/U, f: F) -> i32\n    s is owner or uniq\n    F is Callable<owner, (s/U) -> uniq/i32>\n    return 0\n", "MissingOriginBinding_Kd 3:35")] // sw-ex-i: I, fail-first: the owner case has no direct borrowed input for the exclusive result (SPEC 15.4.3 rule 2)
    [InlineData("func g<s/U, F>(d: s/U, f: F) -> i32\n    s is Copy\n    F is Callable<owner, (s/U) -> uniq/i32>\n    return 0\n", "InvalidConstraint_Kd 2:10 | MissingOriginBinding_Kd 3:35")] // tw-fail-i: I, fail-first: a failed clause is no Semantics premise, so s admits the owner case (an independent record, SPEC 23.1.2)
    [InlineData("contract Peek<s/T, U>\n    s is ref or uniq\n\ncontract Child<s/T, U>: Peek<s/T, U>\n    func apply<F>(self: ref/Self, f: F) -> i32\n        F is Callable<owner, (s/T) -> uniq/i32>\n", "Unsupported_Kd 6:39")] // tw-inh-v: V, W's limit: a Contract scope's inherited Constraints arrive after the sweep (SPEC 8.4.3)
    [InlineData("contract K\n\nstruct Box<s/T, X>\n    s is owner or ref\n    X is Copy and K\n    let n: i32\n    func apply<F>(self: ref/Self, f: F) -> i32\n        F is Callable<owner, (s/T) -> ref/i32>\n        return 0\n", "Unsupported_Kd 8:39")] // tw-and-m-v: V, W's limit: Box's clause names the declared Contract K under `and` (Copy is intrinsic), a NamesContract row on the method's chain
    [InlineData("contract Peek<s/T, U>\n    s is valueborrow\n\nfunc g<s2/V, U, X, F>(d: s2/V, x: X, f: F) -> i32\n    X is Peek<s2/V, U>\n    F is Callable<owner, (s2/V) -> uniq/i32>\n    return 0\n", "Unsupported_Kd 6:36")] // tw-peek-cl-i: V (O-784 (A)), W's limit: a Contract premise in g's own list may supply after the sweep; g's record rests on it (G2196)
    [InlineData("contract Peek<s/T, U>\n    s is ref or uniq\n\ncontract Child<W>: Peek<W, i32>\n\nfunc g<s2/V, X, F>(d: s2/V, x: X, f: F) -> i32\n    X is Child<s2/V>\n    F is Callable<owner, (s2/V) -> uniq/i32>\n    return 0\n", "Unsupported_Kd 8:36")] // tw-child-w: V (O-784 (A)), W's limit: a child Contract supplies its parent's input condition through its argument
    [InlineData("contract K\n\nfunc g<s/U, X, F>(d: s/U, x: X, f: F) -> i32\n    s is owner or ref\n    X is Copy and K\n    F is Callable<owner, (s/U) -> ref/i32>\n    return 0\n", "Unsupported_Kd 6:35")] // tw-and-v: V, W's limit: tw-and-m-v's clause in g's own list; g's record rests on it (G2196)
    [InlineData("contract M<P>\n\nstruct H<s/T> {origin a, origin b}\n    s is owner or ref\n    Self is M<s{a}/ref{b}/i32> when s is owner\n    let p: ref{a}/i32\n    let q: ref{b}/i32\n", "")] // tw-whead-v: V, guard: a conformance head's layer rows are formed after its `when` list
    [InlineData("contract M<P>\n\nstruct H<s/T> {origin a, origin b}\n    s is owner or ref\n    Self is M<s{a}/ref{b}/i32> when s is ref\n    let p: ref{a}/i32\n    let q: ref{b}/i32\n", "")] // tw-whead-u: V (SPEC 8.6.1, the owner's O-820 (B')): the slot exists in the ref case, and the conformance publishes its `b outlives a`, owed at each use
    [InlineData("contract Peek<s/T, U>\n    s is valueborrow\n\nfunc g<s2/V, U, X>(d: s2/V, x: X, f: (s2/V) -> uniq/i32) -> i32\n    X is Peek<s2/V, U>\n    return 0\n", "")] // tw-peek-hdr-i: V (O-784 (A)), guard: Peek's input condition, supplied by the premise, narrows s2 for the header
    [InlineData("contract Peek<s/T, U>\n    s is valueborrow\n\ncontract K<W>\n\nfunc f<z/Z, s2/V, U, X, T>(t: T, x: X, e: Option<s2{origin p}/ref{origin q}/i32>) -> ()\n    T is K<Option<s2{p}/ref{q}/i32>>\n    z is owner or ref\n    X is Peek<s2/V, U>\n", "")] // tw-peek-k-v: V (O-784 (A)), guard: a binder's number is taken after the supply
    public void AClauseTimeResultDefaultReadsSettledAdmittedSets(string source, string records)
        => Assert.Equal(records, Records(source));

    // SPEC 8.1.1, 8.15.1, 6.5.1, 23.1.1 (PLAN G2158): an argument `s/V` whose split differs by s's case is the located limit at a slot whose
    // declaration reads the split, wherever its header keeps the reading Type: a Field, an enum payload (6.5.1: checked like a Field) or a
    // conditional conformance's condition (8.8.1). A default is read by the call that omits it, which evaluates it under its own substitution
    // (7.2.3). A required clause, a result, a parameter and a Function Item read it too: the native leaks on dev are rows here.
    [Theory]
    [InlineData("enum Box<s2/U>\n    s2 is owner or ref\n    A(U)\n    B\nfunc k<s/T>(z: s/T, x: Box<s{origin c}/ref{origin a}/ref{origin b}/i32>) -> ref{b}/i32\n    s is owner or ref\n    return match x@move\n        .A(let o) => o@follow\n        .B => $abort(\"no\")\n", "Unsupported_Kd 5:24")] // tcp-rd-i: I, fail-first: an enum payload is Box's only reader
    [InlineData("enum Box<s2/U>\n    s2 is owner or ref\n    A(U)\n    B\nfunc k<s/T>(z: s/T, u: ref{origin a}/ref{origin b}/i32) -> i32\n    s is owner or ref\n    let x: Box<s/ref{a}/ref{b}/i32> = .A(u)\n    return 4\n", "Unsupported_Kd 7:12 | Unsupported_Kd 7:39")] // tc-con-i: I, fail-first: the same payload, read by a construction
    [InlineData("struct Box<s2/U>\n    s2 is owner or ref\n    public let o: U\n    public init(v: U) => self.o = v@move\nfunc k<s/T>(z: s/T, x: Box<s{origin c}/ref{origin a}/ref{origin b}/i32>) -> ref{b}/i32\n    s is owner or ref\n    return x.o@follow\n", "Unsupported_Kd 5:24")] // tcf-rd-i: I, guard: the same Type as a Field
    [InlineData("struct Box<s2/U>\n    s2 is owner or ref\n    public let n: i32\n    Self is Copy when U is Copy\n    public init() => self.n = 4\nfunc k<s/T>(z: s/T, b: Box<s{origin c}/ref{origin a}/string>) -> i32\n    s is owner or ref\n    let c = b\n    let d = b\n    return c.n + d.n\n", "Unsupported_Kd 6:24 | Unsupported_Kd 8:9 | Unsupported_Kd 9:9")] // cc-cp-i: I, fail-first: a conditional conformance's condition is the only reader
    [InlineData("enum D<t/X> {origin r}\n    t is ref or uniq\n    A(Option<t{r}/X>)\n    B\nfunc mk<s2/U>(d: s2/U, x: ref{origin w}/i32) -> D<s2/U>{w}\n    s2 is ref or uniq\n    return $abort(\"no\")\nfunc wr<Z>(z: ref/Z) -> i32 => 0\nfunc k<s/T>(p: ref{origin e}/i32, d: s/ref{e}/i32) -> i32\n    s is owner or uniq\n    let h = mk(d@move, p)\n    return wr(h@ref)\n", "Unsupported_Kd 11:9 | Unsupported_Kd 11:13")] // cn-enum-v: V, the limit until the owner's case is a view of its own, fail-first: a payload applies the binder
    [InlineData("enum Box<s2/U>\n    s2 is owner or ref\n    A(s2/U)\n    B\nfunc k<s/T>(z: s/T, x: Box<s{origin c}/ref{origin a}/ref{origin b}/i32>) -> i32\n    s is owner or ref\n    return match x@move\n        .A(let o) => 4\n        .B => 5\n", "")] // V, guard: a payload takes the argument whole
    [InlineData("enum Box<s2/U>\n    s2 is owner or ref\n    A(U)\n    B\nfunc k<s/T>(z: s/T, x: Box<s{origin c}/ref{origin a}/ref{origin b}/i32>) -> ref{a}/ref{b}/i32\n    s is ref\n    return match x@move\n        .A(let o) => o\n        .B => $abort(\"no\")\n", "")] // V, guard: one case, one split
    [InlineData("func kind<X>() -> i32 => 0\nfunc g<s2/U>(w: s2/U, n: i32 = kind<U>()) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/ref{origin a}/string) -> i32\n    s is owner or ref\n    return g(w@move)\n", "Unsupported_Kd 7:12")] // df-size-v: V, the limit until the owner's case is a view of its own, guard: a default names the target (its caller's copy gave the ref case's value)
    [InlineData("func kind<X>() -> i32 => 0\nfunc size<s3/X>(x: ref/(s3/X), m: i32 = kind<X>()) -> i32\n    s3 is owner or ref\n    return m\nfunc g<s2/U>(w: s2/U, n: i32 = size(w@ref)) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/ref{origin a}/string) -> i32\n    s is owner or ref\n    return g(w@move)\n", "Unsupported_Kd 10:12")] // df-nest-v: V, the limit, fail-first: a call in the default omits a default that names its own target; the call alone states its solved arguments
    [InlineData("func kind<X>() -> i32 => 0\nfunc g<s2/U>(w: s2/U, n: i32 = label q: do\n    let m = kind<U>()\n    exit to q m\n) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/ref{origin a}/string) -> i32\n    s is owner or ref\n    return g(w@move)\n", "Unsupported_Kd 10:12")] // df-do-v: V, the limit, fail-first: a local's initializer in the default
    [InlineData("func kind<X>() -> i32 => 0\nfunc g<s2/U>(w: s2/U, n: i32 = [\"a\": kind<U>()][\"a\"]) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/ref{origin a}/string) -> i32\n    s is owner or ref\n    return g(w@move)\n", "Unsupported_Kd 7:12")] // dx-dict-v: V, the limit, fail-first: a Dictionary literal's entry in the default
    [InlineData("func kind<X>() -> i32 => 0\nfunc kindw<s3/X>(x: ref/(s3/X)) -> i32\n    s3 is owner or ref\n    return kind<X>()\nfunc g<s2/U>(w: s2/U, n: i32 = kindw(w@ref)) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/ref{origin a}/string) -> i32\n    s is owner or ref\n    return g(w@move)\n", "")] // df-body-v: V, guard: the default's callee reads its target in its body alone, an instance of its own
    [InlineData("func kind<X>() -> i32 => 0\nfunc whole<s3/X>(x: ref/(s3/X), m: i32 = 4) -> i32\n    s3 is owner or ref\n    return m\nfunc g<s2/U>(w: s2/U, n: i32 = whole(w@ref)) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/ref{origin a}/string) -> i32\n    s is owner or ref\n    return g(w@move)\n", "")] // dx-whole-v: V, guard: the default's callee takes the argument whole and its own default reads nothing
    [InlineData("group Fn\n    public func kind<X>() -> i32 => 0\nstruct Box<s2/U>\n    s2 is owner or ref\n    public let m: i32 = Fn.kind<U>()\nfunc k<s/T>(z: s/T, x: Box<s{origin c}/ref{origin a}/string>) -> i32\n    s is owner or ref\n    return x.m\n", "")] // dx-field-v: V, guard: a Field's initializer is built in its constructor's own instance
    [InlineData("func kind<X>() -> i32 => 0\nfunc g<s2/U>(w: s2/U, n: i32 = kind<U>()) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/ref{origin a}/string) -> i32\n    s is owner or ref\n    return g(w@move, 5)\n", "")] // dx-given-v: V: the call gives the argument, so it evaluates no default
    [InlineData("group Fn\n    public func kind<X>() -> i32 => 0\nstruct D<s2/U>\n    s2 is owner or ref\n    public init() => ()\n    public func m(self: ref/Self, n: i32 = Fn.kind<U>()) -> i32 => n\n    public func other(self: ref/Self) -> i32 => 4\nfunc k<s/T>(z: s/T) -> i32\n    s is owner or ref\n    return D<s{static}/ref{static}/string>.init().other()\n", "")] // dg-hold-v: V: no call omits m's default
    [InlineData("group Fn\n    public func kind<X>() -> i32 => 0\nstruct D<s2/U>\n    s2 is owner or ref\n    public init() => ()\n    public func m(self: ref/Self, n: i32 = Fn.kind<U>()) -> i32 => n\n    public func other(self: ref/Self) -> i32 => 4\nfunc k<s/T>(z: s/T) -> i32\n    s is owner or ref\n    return D<s{static}/ref{static}/string>.init().m()\n", "Unsupported_Kd 10:12")] // dn-heldomit-v: V, the limit: the call omits it, and it names its declaring Type's slot
    [InlineData("func kind<X>() -> i32 => 0\nfunc g<s2/U>(w: s2/U, n: i32 = label q: do\n    func b(n: i32 = kind<U>()) -> i32 => n\n    exit to q b()\n) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/ref{origin a}/string) -> i32\n    s is owner or ref\n    return g(w@move)\n", "Unsupported_Kd 10:12")] // dx-locdef-v: V, the limit: the default omits a default of its local function, which names g's slot
    [InlineData("struct R<s2/U>\n    s2 is owner or ref\n    public var f0: Option<obj/F<s2/U>>\n    public var f1: Option<obj/N<s2/U>>\n    public var f2: Option<U>\nstruct F<s2/U>\n    s2 is owner or ref\n    public var f0: Option<obj/R<s2/U>>\n    public var f1: Option<obj/N<s2/U>>\nstruct N<s2/U>\n    s2 is owner or ref\n    public var f0: Option<obj/O<s2/U>>\n    public var f1: Option<obj/N<s2/U>>\nstruct O<s2/U>\n    s2 is owner or ref\n    public var f0: Option<obj/N<s2/U>>\n    public var f1: Option<s2/U>\nfunc kR<s/T>(z: s/T, x: R<s{origin c}/ref{origin a}/string>) -> i32\n    s is owner or ref\n    return 4\nfunc kF<s/T>(z: s/T, x: F<s{origin c}/ref{origin a}/string>) -> i32\n    s is owner or ref\n    return 4\nfunc kN<s/T>(z: s/T, x: N<s{origin c}/ref{origin a}/string>) -> i32\n    s is owner or ref\n    return 4\nfunc kO<s/T>(z: s/T, x: O<s{origin c}/ref{origin a}/string>) -> i32\n    s is owner or ref\n    return 4\n", "Unsupported_Kd 18:25 | Unsupported_Kd 21:25")] // cyc3-v: V, the limit at kR and kF alone: F rests on R while R is open, and R reads after it asked F
    [InlineData("func g<s2/U>(b: ref{origin q}/i32, w: s2/U) -> i32\n    s2 is owner or ref\n    U is Copy\n    let d: U = w@follow\n    return 11\nfunc k<s/T>(z: s/T, p: ref/i32, w: s/ref{origin a}/string) -> i32\n    s is owner or ref\n    let r = g<s/ref{a}/string>(p, w@move)\n    return r\n", "Unsupported_Kd 8:13")] // c-raf: I, a native double free on dev: a required clause `U is Copy` reads U (PLAN G2158)
    [InlineData("func g<s2/U>(w: s2/U) -> U\n    s2 is owner or ref\n    U is Copy\n    return w@follow\nfunc k<s/T>(z: s/T, w: s/ref{origin a}/ref{origin b}/i32) -> ref{a}/ref{b}/i32\n    s is owner or ref\n    let r = g<s/ref{a}/ref{b}/i32>(w@move)\n    return r\n", "Unsupported_Kd 7:13")] // tc-ret-i: I, a native crash on dev: a result `-> U`
    [InlineData("func g<s2/U>(w: s2/U, u: U) -> Option<U>\n    s2 is owner or ref\n    U is Copy\n    return .Some(w@follow)\nfunc k<s/T>(z: s/T, w: s/ref{origin a}/ref{origin b}/i32, u: ref{a}/ref{b}/i32) -> Option<ref{a}/ref{b}/i32>\n    s is owner or ref\n    let r = g<s/ref{a}/ref{b}/i32>(w@move, u)\n    return r\n", "Unsupported_Kd 7:13")] // lay-par-i: I: a parameter `u: U` and the result `Option<U>`
    [InlineData("struct Box<s2/U>\n    s2 is owner or ref\n    U is Copy\n    public let o: U\n    public init(v: s2/U) => self.o = v@follow\nfunc k<s/T>(z: s/T, w: s/ref{origin a}/ref{origin b}/i32) -> ref{a}/ref{b}/i32\n    s is owner or ref\n    let x = Box<s/ref{a}/ref{b}/i32>.init(w@move)\n    return x.o\n", "Unsupported_Kd 8:9 | Unsupported_Kd 8:13")] // tc-fld-i: I: a Field `o: U` (the Type and its constructor)
    [InlineData("func g<s2/U>(w: s2/U) -> U\n    s2 is owner or ref\n    U is Copy\n    return w@follow\nfunc k<s/T>(z: s/T, w: s/ref{origin a}/ref{origin b}/i32) -> ref{a}/ref{b}/i32\n    s is owner or ref\n    let f = g<s/ref{a}/ref{b}/i32>\n    let r = f(w@move)\n    return r\n", "Unsupported_Kd 7:9 | Unsupported_Kd 7:13")] // tc-fref3-i: I: a Function Item of g, then its call
    [InlineData("func g<s2/U>(b: ref{origin q}/i32, w: s2/U) -> i32\n    s2 is owner or ref or uniq\n    U is Copy\n    let d: U = w@follow\n    return 11\nfunc k<s/T>(z: s/T, p: ref/i32, w: s/ref{origin a}/string) -> i32\n    s is owner or uniq\n    let r = g<s/ref{a}/string>(p, w@move)\n    return r\n", "Unsupported_Kd 8:13")] // m-uq-i: I: a binder `owner or uniq`
    [InlineData("func g<s2/U>(b: ref{origin q}/i32, w: s2/U) -> i32\n    s2 is owner or ref\n    U is Copy\n    let d: U = w@follow\n    return 11\nfunc k<s/T, t/Y>(z: s/T, x: t/Y, p: ref/i32, w: s/t{origin b}/ref{origin a}/string) -> i32\n    s is owner or ref\n    t is owner or ref\n    let r = g<s/t{b}/ref{a}/string>(p, w@move)\n    return r\n", "Unsupported_Kd 9:13")] // m-nest2-i: I: a nested application `s/(t/(..))`
    [InlineData("struct F<s/T> {origin a}\n    s is owner or ref\n    public let v: s{a}/T\n    public init(v: s{a}/T) => self.v = v@move\nfunc mk<t/Y>(w: t{origin b}/ref{origin c}/i32, k: t/Y, q: ref{b}/i32) -> F<t{b}/ref{c}/i32>{b}\n    t is owner or ref\n    return F<t{b}/ref{c}/i32>.init(w@move)\nfunc leak(q: ref/i32) -> ref{q}/i32\n    let short: i32 = 7\n    return mk<i32>(short@ref, 1, q).v\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\n", "Unsupported_Kd 5:74")] // mk-con-i: I, a native read of dead storage on dev: a pair layer `s{a}/T` of a Field
    [InlineData("struct Cell<s2/U>\n    public let v: s2/U\n    public init(v: s2/U) => self.v = v@move\nfunc k<s/T, V>(z: s/T, value: s/V) -> i32\n    s is owner or ref\n    let c = Cell<s/V>.init(value@move)\n    return 1\n", "")] // ord-v: V: Cell takes its slot whole
    [InlineData("contract Has\n    associate Item\nstruct Box<s2/U>\n    s2 is owner or ref\n    Self is Has\n    associate Has.Item is U\n    public let o: Option<U>\n    public init() => self.o = .None\nfunc k<s/T>(z: s/T) -> i32\n    s is ref\n    let b = Box<s/(ref/i32)>.init()\n    return 4\n", "")] // bare-refonly-v: V: the argument's binder admits ref alone, so no split varies
    [InlineData("struct Box<W>\n    public let o: Option<W>\n    public init() => self.o = .None\nfunc k<s/T>(z: s/T) -> i32\n    s is owner or ref\n    let b = Box<s/(ref/i32)>.init()\n    return 4\n", "")] // bare-whole-v: V: a plain slot that holds its argument whole
    public void ACaseDependentSplitIsLimitedWhereTheDeclarationReadsIt(string source, string records)
        => Assert.Equal(records, Records(source));

    // PLAN G2158: a query whether a declaration reads its slot's split walks each declaration once, so a ring of 64, each holding the next,
    // costs 64 walks; a walk per path meets 2^64 of them (a hang the runner's timeout reports).
    [Theory]
    [InlineData("", "")] // V: no declaration of the ring reads the split
    [InlineData("    public let r: Option<U>\n", "Unsupported_Kd 194:24")] // I: the last one does
    public void ARingOfDeclarationsIsWalkedOnce(string last, string records)
    {
        const int Size = 64;
        var source = new StringBuilder();
        for (var i = 0; i < Size; i++)
        {
            source.Append($"struct L{i}<s2/U>\n    s2 is owner or ref\n    public var next: Option<obj/L{(i + 1) % Size}<s2/U>>\n");
        }

        source.Append(last).Append("func k<s/T>(z: s/T, x: L0<s{origin c}/ref{origin a}/string>) -> i32\n    s is owner or ref\n    return 4\n");
        Assert.Equal(records, Records(source.ToString()));
    }

    // SPEC 8.1.1, 8.2.3 Structure, 13.5.5 (PLAN G2467): a layer `t/V` whose binder admits owner alone where a Type is written or read is V there, so
    // each program answers as its twin that writes V: a pair slot splits V, never the layer over it. The clause stands wherever one may.
    [Theory]
    [InlineData(Slot + "func get<t/Y>(p: F<t/(ref{origin c}/i32)>, k: t/Y) -> ref{c}/i32\n    t is owner\n    return p.v@move\n", "UnprovenOriginRelation_Kd 7:12")] // I, a native use of a dead place on dev: the Origin that v takes is p.a, not c
    [InlineData(Slot + "func get<t/Y>(p: F<t/(ref{origin c}/i32)>, k: t/Y) -> ref{p.a}/i32\n    t is owner\n    return p.v@move\n", "")] // V
    [InlineData(Slot + "struct L<U>\n    U is Copy\nfunc get<t/Y, X>(p: F<t/(ref{origin c}/i32)>, k: t/Y, x: X) -> ref{c}/i32\n    X is Copy\n    t is owner\n    return p.v@move\n", "UnprovenOriginRelation_Kd 10:12")] // I: the clause stands after another
    [InlineData(Slot + "struct S<t/Y>\n    public let k: t/Y\n    public init(k: t/Y) => self.k = k@move\n    public func get(self: ref/Self, p: F<t/(ref{origin c}/i32)>) -> ref{c}/i32\n        t is owner\n        return p.v@move\n", "UnprovenOriginRelation_Kd 10:16")] // I: a member's own clause
    [InlineData(Slot + "contract Reads\nstruct S<t/Y>\n    public let k: t/Y\n    public init(k: t/Y) => self.k = k@move\n    Self is Reads when t is owner\n        public func get(self: ref/Self, p: F<t/(ref{origin c}/i32)>) -> ref{c}/i32 => p.v@move\n", "UnprovenOriginRelation_Kd 10:87")] // I: a when block's condition
    [InlineData(Slot + "open struct B<t/Y>\n    public let k: t/Y\n    public init(k: t/Y) => self.k = k@move\n    public virtual func m(self: objref/Self, p: F<t/(ref{origin c}/i32)>, r: ref{c}/i32) -> ref{c}/i32\n        t is owner\n        return r\nopen struct D<t/Y>: B<t/Y>\n    public init(k: t/Y) : base(k@move) => ()\n    override func m(self: objref/Self, p: F<t/(ref{c}/i32)>, r: ref{c}/i32) -> ref{c}/i32 => p.v@move\n", "UnprovenOriginRelation_Kd 13:94")] // I: the clause that an override inherits
    [InlineData(Slot + "func get<t/Y>(p: F<t/(ref{origin c}/i32)>, k: t/Y) -> ref{c}/i32\n    Missing is Copy\n    t is owner\n    return p.v@move\n", "UnresolvedBinding_Kd 6:5 | UnprovenOriginRelation_Kd 8:12")] // I: beside a clause that fails
    [InlineData("func get<t/Y>(p: Option<t/(i32)>, k: t/Y) -> Option<i32>\n    t is owner\n    return p\n", "")] // V: a plain slot
    [InlineData("func get<t/Y>(x: i32, k: t/Y) -> i64\n    t is owner\n    return x@t/(i64)\n", "")] // V: a conversion's target
    [InlineData("func get<t/Y>(x: bool, k: t/Y) -> i64\n    t is owner\n    return x@t/(i64)\n", "TypeMismatch_Kd 3:12")] // I
    [InlineData("func g<t/Y>(m: t/Y, n: t/(i64)) -> i32\n    t is owner\n    return 0\nfunc call(y: ref/i64) -> ()\n    let v = g(1, y)\n", "")] // V: `n` is i64 and reads `y` by value, evidence owner for `t` (SPEC 10.8)
    [InlineData("func g<t/Y>(m: t/Y, n: t/(i64)) -> i32\n    t is owner\n    return 0\nfunc call(r: ref/i32) -> ()\n    let v = g(r, 6)\n", "NoApplicableOverload_Kd 5:13")] // I: `m` gives ref for `t`
    [InlineData("func g<t/Y>(n: t/(i64)) -> i32\n    t is owner\n    return 0\nfunc call(y: ref/i64) -> ()\n    let v = g(y)\n", "UnboundTypeArgument_Kd 5:13")] // I: nothing does
    public void AnOwnerLayerIsItsTarget(string source, string records)
    {
        Assert.Equal(records, Records(source));
        Assert.Equal(DiagnosticCorpus.RecordProfile(source + Main), DiagnosticCorpus.RecordProfile(source.Replace("t/(", "(", StringComparison.Ordinal) + Main));
    }

    // SPEC 8.1.1, 8.2.3's pair row, 13.5.1 (PLAN G1696): a layer `s/U`, and the original `s/T`, whose binder admits one Semantics k is `k/U` wherever a Type is
    // written or read, so each program answers as its twin that writes k: arguments, items, annotations, targets, Origins, results, implementations.
    [Theory]
    [InlineData("uniq", "func f<s/T>(item: s/Card, like: ref/(s/T))\n    s is uniq\n    edit(item)\n", "")] // V
    [InlineData("obj", "func f<s/T>(item: s/Card, like: ref/(s/T)) -> i32\n    s is obj\n    return hand(item@move)\n", "")] // V
    [InlineData("uniq", "func f<s/T>(items: Array<s/Card>, like: ref/(s/T))\n    s is uniq\n    for item in items@move\n        edit(item)\n", "")] // V: an item
    [InlineData("ref", "func f<s/T>(item: s/Card, like: ref/(s/T))\n    s is ref\n    edit(item)\n", "NoApplicableOverload_Kd 11:5")] // I: ref/Card
    [InlineData("uniq", "func f<s/T>(x: s/T, y: s/T)\n    s is uniq\n    same(x, y)\n", "")] // V: the binding itself
    [InlineData("ref", "func f<s/T>(x: s/T, y: s/Card)\n    s is ref\n    T is Card\n    same(x, y)\n", "")] // V
    [InlineData("ref", "func f<s/T>(x: s/T, y: s/Card)\n    s is ref\n    same(x, y)\n", "NoApplicableOverload_Kd 11:5")] // I
    [InlineData("uniq", "func f<s/T>(card: uniq/Card, like: ref/(s/T))\n    s is uniq\n    edit(card@follow@s)\n", "")] // V: `@s` is `@uniq`
    [InlineData("uniq", "func f<s/T>(card: uniq/Card, like: ref/(s/T))\n    s is uniq\n    edit(card@follow@s/Card)\n", "")] // V: a typed borrow
    [InlineData("uniq", "func f<s/T>(like: ref/(s/T)) -> i32\n    s is uniq\n    var card = Card.init(1)\n    let x: s/Card = card@s/Card\n    edit(x)\n    return card.n\n", "")] // V
    [InlineData("ref", "func f<s/T>(q: ref/Card, like: ref/(s/T)) -> i32\n    s is ref\n    let x: s/Card = q\n    return look(x)\n", "")] // V
    [InlineData("objref", "func f<s/T>(q: objref/Card, like: ref/(s/T)) -> s{q}/Card\n    s is objref\n    return q\n", "")] // V: the Origin of the layer
    [InlineData("objref", "func f<s/T>(q: objref/Card, like: ref/(s/T)) -> s{q}/Card\n    s is objref\n    return q@s\n", "")] // V
    [InlineData("objref", "func f<s/T>(k: ref/i32, q: s{k}/Card, like: ref/(s/T)) -> objref{k}/Card\n    s is objref\n    return q@objref/Card\n", "")] // V
    [InlineData("objref", "func f<s/T>(k: ref/i32, q: objref/Card, like: ref/(s/T)) -> s{k}/Card\n    s is objref\n    return q@s\n", "UnprovenOriginRelation_Kd 11:12")] // I: q outlives no k
    [InlineData("uniq", "contract Taker\n    func take<s/T>(self: ref/Self, x: s/Card, like: ref/(s/T)) -> i32\n        s is uniq\nstruct Hand\n    Self is Taker\n    public init() => ()\n    public func take<s/T>(self: ref/Self, x: uniq/Card, like: ref/(s/T)) -> i32\n        s is uniq\n        return x.n\n", "")] // V: an implementation may write either
    [InlineData("uniq", "contract Taker\n    func take<s/T>(self: ref/Self, x: s/Card, like: ref/(s/T)) -> i32\n        s is uniq\nstruct Hand\n    Self is Taker\n    public init() => ()\n    public func take<s/T>(self: ref/Self, x: s/Card, like: ref/(s/T)) -> i32\n        return 1\n", "")] // V: the clause at the requirement alone
    [InlineData("uniq", "contract Taker\n    func take<s/T>(self: ref/Self, x: s/Card, like: ref/(s/T)) -> i32\n        s is uniq\nstruct Hand\n    Self is Taker\n    public init() => ()\n    public func take<s/T>(self: ref/Self, x: ref/Card, like: ref/(s/T)) -> i32\n        s is uniq\n        return 1\n", "MissingContractImplementation_Kd 13:5")] // I
    [InlineData("uniq", "func f<s/T>(item: s/Card, like: ref/(s/T), n: i32)\n    s is uniq\n    edit(item)\n    if n > 0 => f(item, like, n - 1)\n", "")] // V: it calls itself
    [InlineData("uniq", "func two<X, Y>(x: X, y: Y) -> (X, Y) => (x@move, y@move)\nfunc f<s/T>(a: s{origin q}/Card, b: s{q}/Card, like: ref/(s/T))\n    s is uniq\n    match two<s{q}/Card, s{q}/Card>(a@move, b@move)\n        (let x, let y)\n            edit(x)\n            edit(y)\n", "")] // V: one Type for two parameters
    [InlineData("uniq", "func f<s/T>(item: s/Card, like: ref/(s/T))\n    s is uniq\n    var g = func [item@move] () => edit(item)\n    g()\n", "")] // V
    [InlineData("obj", "func see<X>(x: ref/X) -> i32 => 1\nfunc f<s/T>(item: s/Card, like: ref/(s/T)) -> i32\n    s is obj\n    return see(item)\n", "NoApplicableOverload_Kd 12:12")] // I: 10.2, a handle is never borrowed implicitly
    [InlineData("uniq", "func f<s/T>(item: s/Card, like: ref/(s/T))\n    s is uniq\n    let a = item@move\n    let b = item@move\n    edit(a)\n    edit(b)\n", "MovedPlace_Kd 12:13")] // I
    [InlineData("uniq", "func f<s/T>(item: s/Card, like: ref/(s/T))\n    s is uniq\n    keep<s/Card>(item@move)\n", "MissingOriginBinding_Kd 11:10")] // I: a Type argument omits no Origin
    [InlineData("uniq", "func f<s/T>(x: s/T) -> s/Card\n    s is uniq\n    return $abort(\"no\")\n", "")] // V: a result omits the input's
    [InlineData("ref", "contract Picker\n    func pick<s/T>(self: ref/Self, v: T, p: uniq/ref{origin z}/i32) -> Option<s{z}/T>\n        s is ref\nstruct Hand\n    Self is Picker\n    public init() => ()\n    public func pick<s/T>(self: ref/Self, v: T, p: uniq/ref{origin z}/i32) -> Option<s{z}/T>\n        s is ref\n        return .None\n", "")] // V: what the result needs is the requirement's own
    [InlineData("ref", "contract Picker\n    func pick<s/T>(self: ref/Self, v: s{origin z}/T, w: s{origin y}/T) -> s{z}/T\n        s is ref\nstruct Hand\n    Self is Picker\n    public init() => ()\n    public func pick<s/T>(self: ref/Self, v: s{origin z}/T, w: s{origin y}/T) -> s{y}/T\n        s is ref\n        return w\n", "IncompatibleContractImplementation_Kd 13:5")] // I: the other input's
    [InlineData("ref", "func f<s/T>(item: s/Card, like: ref/(s/T)) -> i32\n    s is ref\n    func inner(z: s/Card) -> i32 => look(z)\n    return inner(item)\n", "")] // V: a layer of an enclosing binder at a call
    [InlineData("uniq", "func f<s/T>(item: s/Card, like: ref/(s/T))\n    s is uniq\n    func inner(z: s/Card) => edit(z)\n    var card = Card.init(1)\n    inner(card@uniq)\n", "")] // V
    [InlineData("ref", "func f<s/T>(like: ref/(s/T), g: (x: s/Card, y: ref/Card) -> ref{x}/Card, item: s/Card) -> i32\n    s is ref\n    return look(g(item, item))\n", "")] // V: a Name of a Function Type reaches the layer
    public void ALayerOfOneSemanticsIsThatType(string semantics, string source, string records)
    {
        Assert.Equal(records, Records(Cards + source));
        var clause = semantics.StartsWith("obj", StringComparison.Ordinal) ? "T is ObjectPayload" : "//";
        var twin = Regex.Replace(source.Replace("<s/T>", "<T>", StringComparison.Ordinal).Replace($"s is {semantics}\n", $"{clause}\n", StringComparison.Ordinal), @"\bs(?=[/{])|(?<=@)s\b", semantics);
        Assert.Equal(Lines(records), Lines(Records(Cards + twin)));

        static string Lines(string records) => Regex.Replace(records, @":\d+", string.Empty);
    }

    // SPEC 8.1.2, 10.8, 13.5.5, 15.6.4 step 3: a callee's layer formed under such a pair of the caller is its target too, for every reader of the call: the
    // evidence, the parameter that an argument fits, the slot below the layer, and the relations that the layer's Type stores.
    [Theory]
    [InlineData("func g<s/T>(m: s/T, n: s/i64) -> i32 => 0\nfunc call<t/U>(y: t/i64, u: t/U) -> ()\n    t is owner\n    let v = g(1, y)\n", "")] // V: a-own-v
    [InlineData("func g<s/T>(m: s/T, n: s/i64) -> i32 => 0\nfunc call<t/U>(y: t/i64, u: t/U) -> ()\n    t is ref\n    let v = g(1, y)\n", "")] // V: a-ref-v
    [InlineData("func h<s/T>(m: s/i64, n: s/T) -> i32 => 0\nfunc call<t/U>(y: t/i64, u: t/U) -> ()\n    t is owner\n    let v = h(1, y)\n", "")] // V: k-own-v
    [InlineData("func g<s/T>(m: s/T, n: s/i64) -> i32 => 0\nfunc call<t/U>(y: t/i64, u: t/U, z: i64) -> ()\n    t is owner\n    let v = g(z, y)\n", "")] // V: t-typed-own-v
    [InlineData("func call<t/U>(y: t/i64, u: t/U) -> ()\n    t is owner\n    let a: t/i64 = 1\n", "")] // V: d-let-own-v
    [InlineData("func call<t/U>(y: t/i64, u: t/U) -> ()\n    t is ref\n    let a: t/i64 = 1\n", "")] // V: d-let-ref-v
    [InlineData("func g<s/T>(m: s/T, n: s/i64) -> i32 => 0\nfunc call<t/U>(y: t/i64, u: t/U) -> ()\n    t is uniq\n    let v = g(1, y)\n", "NoApplicableOverload_Kd 4:13")] // I: a-uniq-i
    [InlineData("func h<s/T>(m: s/i64, n: s/T) -> i32 => 0\nfunc call<t/U>(y: t/i64, u: t/U) -> ()\n    t is owner\n    let v = h(1.5, y)\n", "NoApplicableOverload_Kd 4:13")] // I: k-own-flt-i
    [InlineData("func g2<s/T>(m: s/T, k: s/T, n: s/i64) -> i32 => 0\nfunc call<t/U>(y: t/i64, u: t/U, w: t/bool) -> ()\n    t is owner\n    let v = g2(1, w, y)\n", "NoApplicableOverload_Kd 4:13")] // I: c-own-bool-i
    [InlineData("func g<s/T>(m: s/T, n: s/i64) -> i32 => 0\nfunc call<t/U>(y: t/i64, u: t/U, z: ref/i64) -> ()\n    t is uniq\n    let v = g(z, y)\n", "NoApplicableOverload_Kd 4:13")] // I: t-typed-uniq-i
    [InlineData("func far<s/T>(p: s{origin pOrigin}/i32, k: s{origin kOrigin}/T) -> s{pOrigin and kOrigin}/i32\n    s is owner or uniq\n    return p@move\nfunc two<t/Y>(p: t/(i32), k: t/Y) -> t/(i32)\n    t is owner\n    return far(p, k@move)\n", "")] // V
    [InlineData("func far<s/T>(p: s{origin pOrigin}/i32, k: s{origin kOrigin}/T) -> s{pOrigin and kOrigin}/i32\n    s is owner or uniq\n    return p@move\nfunc two<t/Y>(p: t/(bool), k: t/Y) -> i32\n    t is owner\n    return far(p, k@move)\n", "NoApplicableOverload_Kd 6:12")] // I
    [InlineData("func far<s/T>(p: s{origin pOrigin}/i32, k: s{origin kOrigin}/T) -> s{pOrigin and kOrigin}/i32\n    s is owner or uniq\n    return p@move\nfunc two<t/Y>(k: t/Y) -> t/(i32)\n    t is owner\n    return far(7, k@move)\n", "")] // V: a literal
    [InlineData("func far<s/T>(p: s{origin pOrigin}/i32, k: s{origin kOrigin}/T) -> s{pOrigin and kOrigin}/i32\n    s is owner or uniq\n    return p@move\nfunc two<t/Y>(p: t/(i32), k: t/Y) -> i32\n    t is owner\n    let g: (t/(i32), t/Y) -> t/(i32) = far\n    return g(p, k@move)\n", "")] // V: a function reference
    [InlineData("func far<s/T, U>(a: s/T, b: Option<s{origin o}/U>, c: U) -> i32\n    s is owner or ref\n    return 3\nfunc two<t/Y>(a: t/Y, b: Option<t/(i32)>, c: i32) -> i32\n    t is owner\n    return far(a@move, b, c)\n", "")] // V: below another Type, and the slot under it
    [InlineData("func far<s/T, U>(a: s/T, b: s/U, c: ref/U) -> i32\n    s is owner or uniq\n    return 3\nfunc two<t/Y>(a: t/Y, b: t/Y, c: ref/Y) -> i32\n    t is owner\n    return far(a@move, b@move, c)\n", "")] // V: an original of the binding's own pair gives U its target
    [InlineData("struct G<t/Y> {origin h}\n    t is owner or ref\n    public let y: t{h}/Y\n    public init(y: t{h}/Y) => self.y = y@move\n    public func far(self: ref/Self, p: Option<t{h}/i32>) -> i32 => 3\n    public func two(self: ref/Self, p: Option<t{h}/(i32)>) -> i32\n        t is owner\n        return self.far(p)\n", "")] // V: a member under its own clause
    [InlineData("struct S<s/T> {origin h}\n    s is owner or ref\n    public let k: s{h}/T\n    public init(k: s{h}/T) => self.k = k@move\n    public func m<U>(self: ref/Self, x: s{origin b}/U) -> s{b}/U => x@move\nfunc get<t/Y>(o: ref/S<t/Y>, x: t/(ref{origin c}/i32)) -> ref{c}/i32\n    t is owner\n    return o.m(x)\n", "")] // V: a binder that the container fixes
    [InlineData("struct S<s/T> {origin h}\n    s is owner or ref\n    public let k: s{h}/T\n    public init(k: s{h}/T) => self.k = k@move\n    public func m<U>(self: ref/Self, x: s{origin b}/U) -> s{b}/U => x@move\nfunc get<t/Y>(o: ref/S<t/Y>, x: t/(ref{origin c}/i32)) -> ref{static}/i32\n    t is owner\n    return o.m(x)\n", "UnprovenOriginRelation_Kd 8:12")] // I: the borrow goes through the layer
    [InlineData("func k<s/T>(z: ref{origin a}/i32, t: s/T, w: raw/ref{origin b}/s{origin c}/ref{a}/i32, y: ref{b}/i32) -> ref{b}/i32\n    s is owner or uniq\n    return z\nfunc f<t/Y>(x: ref{origin a}/i32, v: t/Y, y: ref{origin b}/i32) -> ref{b}/i32\n    t is owner\n    return k(x, v@move, null, y)\n", "UnprovenOriginRelation_Kd 6:12")] // I: w stores ref{a}/i32 below its layer b
    [InlineData("func k<s/T>(z: ref{origin a}/i32, t: s/T, w: raw/ref{origin b}/s{origin c}/ref{a}/i32, y: ref{b}/i32) -> ref{b}/i32\n    s is owner or uniq\n    return z\nfunc f<t/Y>(x: ref{origin a}/i32, v: t/Y, y: ref{origin b}/i32) -> ref{b}/i32\n    t is owner\n    a outlives b\n    return k(x, v@move, null, y)\n", "")] // V
    public void ACalleesLayerIsReadInTheCallersScope(string source, string records)
        => this.AnOwnerLayerIsItsTarget(source, records);

    // SPEC 8.1.1, 8.5.1, 8.6.1, 8.8.2, 13.5.5: a layer that the declaration's head keeps, its binder open there, is its target where a narrower scope admits
    // owner alone: the reference of a conformance in the premises of its own path, a `when` block's or a supplied one, before a requirement takes it apart
    // or an associated Type's clause names it, and a premise in a member or a block with the clause. The identity keeps the reference as the head reads it.
    [Theory]
    [InlineData("contract Get<u/V>\n    u is owner or ref\n    func get(self: ref/Self, o: ref{origin a}/i32) -> u{a}/V\nstruct S<t/Y> {origin c}\n    t is owner or ref\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Get<t{static}/(ref{c}/i32)> when t is owner\n        public func get(self: ref/Self, o: ref{origin a}/i32) -> ref{c}/i32 => self.r\n", "IncompatibleContractImplementation_Kd 8:5")] // I, harm natively: `u` is ref in the requirement, so the borrow that is given is `a`, not c
    [InlineData("contract Get<u/V>\n    u is owner or ref\n    func get(self: ref/Self, o: ref{origin a}/i32) -> u{a}/V\nstruct S<t/Y> {origin c}\n    t is owner or ref\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Get<t{static}/(ref{c}/i32)> when t is owner\n        public func get(self: ref/Self, o: ref{origin a}/i32) -> ref{a}/i32 => o\n", "")] // V
    [InlineData("contract Get<u/V>\n    u is owner or ref\n    func get(self: ref/Self, o: ref{origin a}/i32) -> u{a}/V\nstruct S<t/Y> {origin c}\n    t is value or valueborrow\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Get<t{static}/(ref{c}/i32)> when t is owner\n        public func get(self: ref/Self, o: ref{origin a}/i32) -> ref{c}/i32 => self.r\n", "IncompatibleContractImplementation_Kd 8:5")] // I: a clause of a family
    [InlineData("contract Get<u/V>\n    u is owner or ref\n    func get(self: ref/Self, o: ref{origin a}/i32) -> u{a}/V\nstruct S<t/Y> {origin c}\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Get<t{static}/(ref{c}/i32)> when t is owner\n        public func get(self: ref/Self, o: ref{origin a}/i32) -> ref{c}/i32 => self.r\n", "IncompatibleContractImplementation_Kd 7:5")] // I: no clause
    [InlineData("contract Get<u/V>\n    u is owner or ref\n    func get(self: ref/Self, o: ref{origin a}/i32) -> u{a}/V\nstruct S<t/Y> {origin c}\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Get<t{static}/(ref{c}/i32)> when t is owner\n        public func get(self: ref/Self, o: ref{origin a}/i32) -> ref{a}/i32 => o\n", "")] // V
    [InlineData("contract Get<u/V>\n    u is owner or ref\n    func get(self: ref/Self, o: ref{origin a}/i32) -> u{a}/V\ncontract Sub<w/Z>: Get<w/Z>\n    w is owner or ref\n    func tag(self: ref/Self) -> i32\nstruct S<t/Y> {origin c}\n    t is owner or ref\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Sub<t{static}/(ref{c}/i32)> when t is owner\n        public func get(self: ref/Self, o: ref{origin a}/i32) -> ref{c}/i32 => self.r\n        public func tag(self: ref/Self) -> i32 => 1\n", "IncompatibleContractImplementation_Kd 11:5")] // I: a parent that takes the pair
    [InlineData("contract Set<u/V>\n    u is owner or ref\n    func set(self: uniq/Self, o: u{origin a}/V) -> ()\nstruct S<t/Y> {origin c}\n    t is owner or ref\n    public var r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Set<t{static}/(ref{c}/i32)> when t is owner\n        public func set(self: uniq/Self, o: ref{c}/i32) -> () => self.r = o\n", "IncompatibleContractImplementation_Kd 8:5")] // I: an input
    [InlineData("contract Has<u/V>\n    u is owner or ref\n    func look(self: ref/Self) -> u{static}/V\nstruct S<t/Y> {origin c}\n    t is owner or ref\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Has<t{static}/(ref{c}/i32)> when t is owner\n        public func look(self: ref/Self) -> ref{c}/i32 => self.r\n", "IncompatibleContractImplementation_Kd 8:5")] // I: an Origin that the requirement names
    [InlineData("contract Has<u/V>\n    u is owner or ref\n    func look(self: ref{origin a}/Self) -> u{a}/V\nstruct S<t/Y> {origin c}\n    t is owner or ref\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Has<t{static}/(ref{c}/i32)> when t is owner\n        public func look(self: ref/Self) -> ref{c}/i32 => self.r\n", "")] // V: c outlives the borrow of an S{c}
    [InlineData("contract Has<u/V>\n    u is owner or ref\n    property item: u{static}/V has get\nstruct S<t/Y> {origin c}\n    t is owner or ref\n    public let item: ref{c}/i32\n    public init(r: ref{c}/i32) => self.item = r\n    Self is Has<t{static}/(ref{c}/i32)> when t is owner\n", "IncompatibleContractImplementation_Kd 8:5")] // I: a Property requirement is read there too
    [InlineData("contract Get<u/V>\n    u is owner or ref\n    func get(self: ref/Self, o: ref{origin a}/i32) -> u{a}/V\ncontract Only<w/Z>\n    w is owner\nstruct S<t/Y, X> {origin c}\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Get<t{static}/(ref{c}/i32)> when X is Only<t/Y>\n        public func get(self: ref/Self, o: ref{origin a}/i32) -> ref{c}/i32 => self.r\n", "IncompatibleContractImplementation_Kd 9:5")] // I: the condition supplies the clause
    [InlineData("contract Get<u/V>\n    u is owner or ref\n    func get(self: ref/Self, o: ref{origin a}/i32) -> u{a}/V\ncontract Only<w/Z>\n    w is owner\nstruct S<t/Y, X> {origin c}\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Get<t{static}/(ref{c}/i32)> when X is Only<t/Y>\n        public func get(self: ref/Self, o: ref{origin a}/i32) -> ref{a}/i32 => o\n", "")] // V
    [InlineData("contract Get<u/V>\n    u is owner or ref\n    func get(self: ref/Self, o: ref{origin a}/i32) -> u{a}/V\ncontract Only<w/Z>\n    w is owner\nstruct S<t/Y, X> {origin c}\n    X is Only<t/Y>\n    Self is Get<t{static}/(ref{c}/i32)>\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    public func get(self: ref/Self, o: ref{origin a}/i32) -> ref{c}/i32 => self.r\n", "IncompatibleContractImplementation_Kd 8:5")] // I: a premise of the declaration supplies it
    [InlineData("contract Get<u/V>\n    u is owner or ref\n    func get(self: ref/Self) -> i32\nstruct S<t/Y>\n    public init() => ()\n    Self is Get<t{static}/(i32)> when t is owner\n    Self is Get<t{static}/(i32)> when t is ref\n    public func get(self: ref/Self) -> i32 => 1\n", "DuplicateBinding_Kd 7:5")] // I: a condition makes no two identities of one reference (8.6.1, 8.9.1)
    [InlineData("contract Eat<V>\n    func eat(self: ref/Self, v: V) -> i32\nstruct H<t/Y, P>\n    t is owner or ref\n    P is Eat<t{static}/(i32)>\n    public init() => ()\n    public func take(self: ref/Self, p: ref/P) -> i32\n        t is owner\n        return p.eat(3)\n", "")] // V: a premise of the declaration in a member with a clause
    [InlineData("contract Eat<V>\n    func eat(self: ref/Self, v: V) -> i32\nstruct H<t/Y, P>\n    P is Eat<t{static}/(i32)>\n    public init() => ()\n    public func take(self: ref/Self) -> i32\n        t is owner\n        return 1\n", "")] // V: which proves the well-formedness of Self too
    [InlineData("contract Eat<V>\n    func eat(self: ref/Self, v: V) -> i32\ncontract M<P>\n    func m(self: ref/Self, p: ref/P) -> i32\nstruct H<t/Y, P>\n    t is owner or ref\n    P is Eat<t{static}/(i32)>\n    public init() => ()\n    Self is M<P> when t is owner\n        public func m(self: ref/Self, p: ref/P) -> i32 => p.eat(4)\n", "")] // V: in a when block
    [InlineData("contract Eat<V>\n    func eat(self: ref/Self, v: V) -> i32\ngroup G\n    public func low<Q>(q: ref/Q) -> i32\n        Q is not Eat<i32>\n        return 3\nstruct H<t/Y, P>\n    t is owner or ref\n    P is not Eat<t{static}/(i32)>\n    public init() => ()\n    public func take(self: ref/Self, p: ref/P) -> i32\n        t is owner\n        return G.low(p)\n", "")] // V: a negated one
    [InlineData("contract Eat<V>\n    func eat(self: ref/Self, v: V) -> i32\ngroup G\n    public func low<Q>(q: ref/Q) -> i32\n        Q is not Eat<i64>\n        return 3\nstruct H<t/Y, P>\n    t is owner or ref\n    P is not Eat<t{static}/(i32)>\n    public init() => ()\n    public func take(self: ref/Self, p: ref/P) -> i32\n        t is owner\n        return G.low(p)\n", "UnprovenConstraint_Kd 13:16")] // I
    [InlineData("struct H<t/Y, P>\n    t is owner or ref\n    P is Addable<t{static}/(i32)>\n    public init() => ()\n    public func take(self: ref/Self, p: ref/P, n: i32) -> P.(Addable<i32>).Output\n        t is owner\n        return p + n\n", "")] // V: an operator by it
    [InlineData("contract Bag<V>\n    associate Item\n    func bag(self: ref/Self) -> Self.Item\nstruct S<t/Y>\n    t is owner or ref\n    public init() => ()\n    Self is Bag<t{static}/(i32)> when t is owner\n        associate Bag<t{static}/(i32)>.Item is i64\n        public func bag(self: ref/Self) -> i64 => 4\n", "")] // V: the conformance that a clause of the block names (8.5.1)
    [InlineData("contract Bag<V>\n    associate Item\n    func bag(self: ref/Self) -> Self.Item\nstruct S<t/Y>\n    public init() => ()\n    Self is Bag<t{static}/(i32)> when t is owner\n        associate Bag<i32>.Item is i64\n        public func bag(self: ref/Self) -> i64 => 4\n", "")] // V: by its target
    [InlineData("contract Bag<V>\n    associate Item\n    func bag(self: ref/Self) -> Self.Item\ncontract Sub<V>: Bag<V>\n    func sub(self: ref/Self) -> i32\nstruct S<t/Y>\n    t is owner or ref\n    public init() => ()\n    Self is Sub<t{static}/(i32)> when t is owner\n        associate Bag<t{static}/(i32)>.Item is i64\n        public func bag(self: ref/Self) -> i64 => 4\n        public func sub(self: ref/Self) -> i32 => 4\n", "")] // V: a parent's
    [InlineData("contract Bag<V>\n    associate Item\n    func bag(self: ref/Self) -> Self.Item\nstruct S<t/Y>\n    t is owner or ref\n    public init() => ()\n    Self is Bag<t{static}/(i32)> when t is owner\n        associate Bag<i64>.Item is i64\n        public func bag(self: ref/Self) -> i64 => 4\n", "InvalidAssociatedType_Kd 8:19")] // I: no conformance
    [InlineData("contract Only<w/Z>\n    w is owner\nopen struct E<Q>\n    public init() => ()\n    public func e(self: ref/Self) -> Q => $abort(\"no\")\nopen struct F<s2/T2>: E<T2>\n    s2 is owner or ref\n    public init() : base() => ()\nstruct H<t/Y, X> {origin c}: F<t{static}/(ref{c}/i32)>\n    X is Only<t/Y>\n    public init(w: ref{c}/i32) : base() => ()\n    public func take(self: ref/Self) -> ref{c}/i32 => self.e()\n", "ComparisonLoanConflict_Kd 12:55 | UnsatisfiedOriginRelation_Kd 12:55")] // I (PLAN G4046): a base's argument, before the base's own base takes it apart
    [InlineData("contract Only<w/Z>\n    w is owner\nopen struct E<Q>\n    public init() => ()\n    public func e(self: ref/Self) -> Q => $abort(\"no\")\nopen struct F<s2/T2>: E<T2>\n    s2 is owner or ref\n    public init() : base() => ()\nstruct H<t/Y, X> {origin c}: F<t{static}/(ref{c}/i32)>\n    X is Only<t/Y>\n    public init(w: ref{c}/i32) : base() => ()\n    public func take(self: ref/Self) -> i32 => self.e()\n", "")] // V
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\nopen struct F<s2/T2>\n    s2 is owner or ref\n    public init() => ()\n    Self is Part<T2>\n    public func part(self: ref/Self) -> T2 => $abort(\"no\")\nstruct H<t/Y, X> {origin c}: F<t{static}/(ref{c}/i32)>\n    X is Only<t/Y>\n    public init(w: ref{c}/i32) : base() => ()\nfunc ask<P>(p: ref/P) -> i32\n    P is Part<i32>\n    return p.part()\nfunc go<t/Y, X>(h: ref/H<t/Y, X>{static}) -> i32\n    X is Only<t/Y>\n    return ask(h)\n", "")] // V: before a conformance of the base is inherited
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\nopen struct F<s2/T2>\n    s2 is owner or ref\n    public init() => ()\n    Self is Part<T2>\n    public func part(self: ref/Self) -> T2 => $abort(\"no\")\nstruct H<t/Y, X> {origin c}: F<t{static}/(ref{c}/i32)>\n    X is Only<t/Y>\n    public init(w: ref{c}/i32) : base() => ()\nstruct W\n    public init() => ()\n    Self is Only<bool>\nfunc ask<P>(p: ref/P) -> i32\n    P is Part<i32>\n    return p.part()\nfunc go(h: ref/H<bool, W>{static}) -> i32 => ask(h)\n", "")] // V
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\nopen struct F<s2/T2>\n    s2 is owner or ref\n    public init() => ()\n    Self is Part<T2>\n    public func part(self: ref/Self) -> T2 => $abort(\"no\")\nstruct H<t/Y, X> {origin c}: F<t{static}/(ref{c}/i32)>\n    X is Only<t/Y>\n    public init(w: ref{c}/i32) : base() => ()\nstruct W\n    public init() => ()\n    Self is Only<bool>\nfunc ask<P>(p: ref/P) -> ref{static}/i32\n    P is Part<ref{static}/i32>\n    return p.part()\nfunc go(h: ref/H<bool, W>{static}) -> ref{static}/i32 => ask(h)\n", "NoApplicableOverload_Kd 19:58")] // I
    public void ALayerOfTheHeadIsReadInANarrowerScope(string source, string records)
    {
        Assert.Equal(records, Records(source));
        Assert.Equal(DiagnosticCorpus.RecordProfile(source + Main), DiagnosticCorpus.RecordProfile(source.Replace("t{static}/(", "(", StringComparison.Ordinal) + Main));
    }

    // SPEC 8.4.3, 8.6.1 (PLAN G4046): where a parent takes such a layer apart (`contract Sub<w/Z>: Part<Z>`), the conformance has one parent as the Type's head reads its
    // identity and another in its path's scope, and no one identity states both: a limit at the clause, for valid programs (V) and invalid ones (I) alike. So has a Contract
    // whose own parent holds the layer (PLAN G4124): a limit at the Contract, at one below it and at the clause of each Type that conforms.
    [Theory]
    [InlineData("contract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w/Z>: Part<Z>\n    w is owner or ref\n    func tag(self: ref/Self) -> i32\nstruct S<s/T> {origin c}\n    s is owner or ref\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Sub<s{static}/(ref{c}/i32)> when s is owner\n        public func part(self: ref/Self) -> ref{c}/i32 => self.r\n        public func tag(self: ref/Self) -> i32 => 1\n", "Unsupported_Kd 10:5")] // I
    [InlineData("contract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w/Z>: Part<Z>\n    w is owner or ref\n    func tag(self: ref/Self) -> i32\nstruct S<s/T> {origin c}\n    s is owner or ref\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Sub<s{static}/(ref{c}/i32)> when s is owner\n        public func part(self: ref/Self) -> i32 => 7\n        public func tag(self: ref/Self) -> i32 => 1\n", "Unsupported_Kd 10:5")] // V
    [InlineData("contract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w/Z>: Part<Z>\n    w is owner or ref\n    func tag(self: ref/Self) -> i32\nstruct S<s/T> {origin c}\n    s is owner or ref\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Sub<s{static}/(ref{c}/i32)> when s is owner\n        public func part(self: ref/Self) -> ref{c}/i32 => self.r\n        public func tag(self: ref/Self) -> i32 => 1\nfunc ask<P>(p: ref/P) -> i32\n    P is Sub<ref{static}/i32>\n    return p.part()\nfunc go(s: ref/S<bool>{static}) -> i32 => ask(s)\n", "Unsupported_Kd 10:5")] // I: an internal error before, at the call
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w/Z>: Part<Z>\n    w is owner or ref\n    func tag(self: ref/Self) -> i32\nstruct S<s/T, X> {origin c}\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Sub<s{static}/(ref{c}/i32)> when X is Only<s/T>\n        public func part(self: ref/Self) -> ref{c}/i32 => self.r\n        public func tag(self: ref/Self) -> i32 => 1\n", "Unsupported_Kd 11:5")] // I: a supplied premise
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w/Z>: Part<Z>\n    w is owner or ref\n    func tag(self: ref/Self) -> i32\nstruct S<s/T, X> {origin c}\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Sub<s{static}/(ref{c}/i32)> when X is Only<s/T>\n        public func part(self: ref/Self) -> i32 => 7\n        public func tag(self: ref/Self) -> i32 => 1\n", "Unsupported_Kd 11:5")] // V
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w/Z>: Part<Z>\n    w is owner or ref\n    func tag(self: ref/Self) -> i32\nstruct S<s/T, X> {origin c}\n    X is Only<s/T>\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Sub<s{static}/(ref{c}/i32)>\n    public func part(self: ref/Self) -> ref{c}/i32 => self.r\n    public func tag(self: ref/Self) -> i32 => 1\n", "Unsupported_Kd 12:5")] // I: the declaration's own
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w/Z>: Part<Z>\n    w is owner or ref\n    func tag(self: ref/Self) -> i32\nstruct S<s/T, X> {origin c}\n    X is Only<s/T>\n    public let r: ref{c}/i32\n    public init(r: ref{c}/i32) => self.r = r\n    Self is Sub<s{static}/(ref{c}/i32)>\n    public func part(self: ref/Self) -> i32 => 7\n    public func tag(self: ref/Self) -> i32 => 1\n", "Unsupported_Kd 12:5")] // V
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w2/Z>: Part<Z>\n    w2 is owner or ref\ncontract D<t/Y>: Sub<t{static}/ref{static}/i32>\n    t is owner\nfunc ask<P, t/Y>(p: ref/P, k: ref/Y) -> ref{static}/i32\n    t is owner\n    P is D<t/Y>\n    return p.part()\nstruct Tag\n    Self is Only<bool>\n    public init() => ()\nstruct W\n    Self is D<bool>\n    public init() => ()\n    public func part(self: ref/Self) -> i32 => 7\nfunc go()\n    let w = W.init()\n    let b = true\n    let r = ask<W, bool>(w@ref, b@ref)\n    Console.writeLine(\"got \\(r@follow)\")\n", "Unsupported_Kd 7:1 | Unsupported_Kd 17:5")] // I: a Contract's own parent; this and the next four were an internal error
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w2/Z>: Part<Z>\n    w2 is owner or ref\ncontract D<t/Y>: Sub<t{static}/ref{static}/i32>\n    t is owner\nfunc ask<P, t/Y>(p: ref/P, k: ref/Y) -> i32\n    t is owner\n    P is D<t/Y>\n    return p.part()\nstruct Tag\n    Self is Only<bool>\n    public init() => ()\nstruct W\n    Self is D<bool>\n    public init() => ()\n    public func part(self: ref/Self) -> i32 => 7\nfunc go()\n    let w = W.init()\n    let b = true\n    let r = ask<W, bool>(w@ref, b@ref)\n    Console.writeLine(\"got \\(r)\")\n", "Unsupported_Kd 7:1 | Unsupported_Kd 17:5")] // V
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w2/Z>: Part<Z>\n    w2 is owner or ref\ncontract D<t/Y, X>: Sub<t{static}/ref{static}/i32>\n    X is Only<t/Y>\nstruct Tag\n    Self is Only<bool>\n    public init() => ()\nstruct W\n    Self is D<bool, Tag>\n    public init() => ()\n    public func part(self: ref/Self) -> i32 => 7\n", "Unsupported_Kd 7:1 | Unsupported_Kd 13:5")] // V: a supplied premise
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w2/Z>: Part<Z>\n    w2 is owner or ref\ncontract D<t/Y>: Sub<t{static}/ref{static}/i32>\n    t is owner\ncontract E<t/Y>: D<t/Y>\n    t is owner\nstruct W\n    Self is E<bool>\n    public init() => ()\n    public func part(self: ref/Self) -> i32 => 7\n", "Unsupported_Kd 7:1 | Unsupported_Kd 9:1 | Unsupported_Kd 12:5")] // V: a Contract below it
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w2/Z>: Part<Z>\n    w2 is owner or ref\ncontract D<t/Y>: Sub<t{static}/ref{static}/i32>\n    t is owner\nopen struct W\n    Self is D<bool>\n    public init() => ()\n    public func part(self: ref/Self) -> i32 => 7\nstruct X : W\n    public init(): base() => ()\nfunc need<T>(t: ref/T) -> i32\n    T is Part<i32>\n    return t.part()\nfunc f(x: ref/X) -> i32 => need(x)\n", "Unsupported_Kd 7:1 | Unsupported_Kd 10:5 | NoApplicableOverload_Kd 18:28")] // V: an heir of the conforming struct
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w2/Z>: Part<Z>\n    w2 is owner or ref\ncontract D<t/Y>: Sub<t{static}/ref{static}/i32>\n    t is owner\nfunc ask<P, t/Y>(p: ref/P, k: ref/Y) -> ref{static}/i32\n    t is owner\n    P is D<t/Y>\n    return p.part()\n", "Unsupported_Kd 7:1")] // I: no Type conforms
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w2/Z>: Part<Z>\n    w2 is owner or ref\ncontract D<t/Y>: Sub<t{static}/ref{static}/i32>\n    t is owner\nfunc ask<P, t/Y>(p: ref/P, k: ref/Y) -> i32\n    t is owner\n    P is D<t/Y>\n    return p.part()\n", "Unsupported_Kd 7:1")] // V
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w2/Z>: Part<Z>\n    w2 is owner or ref\ncontract D<t/Y, X>: Sub<t{static}/ref{static}/i32>\n    X is Only<t/Y>\nfunc ask<P, t/Y, X>(p: ref/P, k: ref/Y) -> ref{static}/i32\n    X is Only<t/Y>\n    P is D<t/Y, X>\n    return p.part()\n", "Unsupported_Kd 7:1")] // I: a supplied premise
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w2/Z>: Part<Z>\n    w2 is owner or ref\ncontract D<t/Y, X>: Sub<t{static}/ref{static}/i32>\n    X is Only<t/Y>\nfunc ask<P, t/Y, X>(p: ref/P, k: ref/Y) -> i32\n    X is Only<t/Y>\n    P is D<t/Y, X>\n    return p.part()\n", "Unsupported_Kd 7:1")] // V
    [InlineData("contract Only<w/Z>\n    w is owner\ncontract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w2/Z>: Part<Z>\n    w2 is owner or ref\ncontract D<t/Y>: Sub<t{static}/i32>\n    t is owner\nstruct W\n    Self is D<bool>\n    public init() => ()\n    public func part(self: ref/Self) -> i32 => 7\n", "")] // V, no limit: the target is an owner Type, which no split takes apart
    [InlineData("contract Get<u/V>\n    u is owner or ref\n    func get(self: ref/Self) -> u{static}/V\ncontract Sub<w/Z>: Get<w/Z>\n    w is owner or ref\ncontract D<t/Y>: Sub<t{static}/ref{static}/i32>\n    t is owner\nfunc ask<P, t/Y>(p: ref/P, k: ref/Y) -> i32\n    t is owner\n    P is D<t/Y>\n    return 1\n", "")] // V: the parent takes the reference whole
    [InlineData("contract Part<V>\n    func part(self: ref/Self) -> V\ncontract D<t/Y>: Part<t{static}/ref{static}/i32>\n    t is owner\nstruct W\n    Self is D<bool>\n    public init() => ()\n    public func part(self: ref/Self) -> ref{static}/i32 => $abort(\"no\")\n", "")] // V: no parent above the parent
    [InlineData("contract Part<V>\n    func part(self: ref/Self) -> V\ncontract Sub<w2/Z>: Part<Z>\n    w2 is owner or ref\ncontract D<t/Y>: Sub<t/Y>\n    t is owner or ref\nstruct W\n    Self is D<bool>\n    public init() => ()\n    public func part(self: ref/Self) -> bool => true\n", "")] // V: the binder admits more
    public void AParentThatTakesANarrowerLayerApartIsALimit(string source, string records) => Assert.Equal(records, string.Join(" | ", Records(source).Split(" | ").Where(static x => !x.StartsWith("DeclarationOrder", StringComparison.Ordinal))));

    // SPEC 7.4.4, 10.8 (DECISIONS Q102, Q170), 13.5.5: what a parameter `s/U` of a pair that admits one Semantics matches is evidence of it for `s`.
    [Theory]
    [InlineData("func f<s/T>(n: s/i64, t: s/T) -> i64\n    s is owner\n    return n\nfunc call() -> i64 => f(3@i64, 5@i32)\n", "")] // V
    [InlineData("func f<s/T>(n: s/i64, t: T) -> i64\n    s is owner\n    return n\nfunc call() -> i64 => f(3@i64, 5@i32)\n", "UnboundTypeArgument_Kd 4:23")] // V, refused as PLAN G1453 states: `T` alone binds nothing from `5`; `s` is bound by `3`
    [InlineData("group G\n    public func f<s/T>(n: s/i64, t: s/T) -> i64\n        s is owner\n        return n\n    public func f<s/T>(n: s/i64, t: s/T, z: i32) -> i64\n        s is owner or uniq\n        return 9\nfunc call() -> i64 => G.f(3@i64, 5@i32)\n", "")] // V: the acquisition of `n` in the two is correlated by `s`, which `3` binds
    [InlineData("func f<s/T>(n: s/i64, t: s/T) -> i64\n    s is ref\n    return n\nfunc call(x: i64, y: ref/i32) -> i64 => f(x, y)\n", "")] // V: `x` is lent at ref/i64, as at the twin's call (10.2)
    [InlineData("func f<s/T>(n: s/i64, t: s/T) -> i64\n    s is ref\n    return n\nfunc call(x: bool, y: ref/i32) -> i64 => f(x, y)\n", "NoApplicableOverload_Kd 4:42")] // I
    [InlineData("func f<s/T>(t: s/T, n: s/i64) -> i64\n    s is ref\n    return n\nfunc call(x: i64, y: ref/i32) -> i64 => f(y, x)\n", "")] // V: in either order
    [InlineData("func f<s/T>(n: s/i64, t: s/T) -> i64\n    s is ref\n    return n\nfunc call(y: ref/i32) -> i64 => f(3, y)\n", "")] // V: a temporary is lent
    [InlineData("func f<s/T, V>(n: s/V, t: s/T, w: V) -> i64\n    s is ref\n    return 1\nfunc call(x: i64, y: ref/i32) -> i64 => f(x, y, 4@i64)\n", "")] // V: a slot that the inference solves
    [InlineData("func f<s/T>(n: s/i64, t: s/T) -> i64\n    s is ref\n    return n\nfunc call(x: i64, y: i32) -> i64 => f(x, y)\n", "NoApplicableOverload_Kd 4:37")] // I: the original takes `y` as it is (10.8), an owner beside ref
    public void WhatALayerOfOneSemanticsMatchesIsEvidenceOfIt(string source, string records)
        => Assert.Equal(records, Records(source));

    // SPEC 7.5, 8.6.3, 9.1 (DECISIONS Q101), 13.5.5: two Signatures are the same as written, so functions that differ in their clauses alone are duplicates and
    // a weaker clause still implements a requirement, or once each declaration reads the layers that it admits as one Semantics as that Type.
    [Theory]
    [InlineData("group G\n    public func g<t/Y>(x: Option<t/i32>, k: t/Y) -> i32\n        t is owner\n        return 1\n    public func g<u/Z>(x: Option<u{static}/i32>, k: u/Z) -> i32\n        u is owner or ref\n        return 2\n", "DuplicateBinding_Kd 5:17")] // I
    [InlineData("group G\n    public func g<t/Y>(x: Option<t{static}/i32>, k: t/Y) -> i32\n        t is owner or ref\n        return 1\n    public func g<u/Z>(x: Option<u/i32>, k: u/Z) -> i32\n        u is owner\n        return 2\n", "DuplicateBinding_Kd 5:17")] // I
    [InlineData("group G\n    public func g<t/Y>(x: Option<t/i32>, k: t/Y) -> i32\n        t is owner\n        return 1\n    public func g<u/Z>(x: Option<u{static}/i32>, k: u/Z) -> i32\n        u is ref\n        return 2\n", "DuplicateBinding_Kd 5:17")] // I
    [InlineData("group G\n    public func g<t/Y>(x: Option<t/i32>, k: t/Y) -> i32\n        t is owner\n        return 1\n    public func g<u/Z>(x: Option<i32>, k: u/Z) -> i32\n        u is owner\n        return 2\n", "DuplicateBinding_Kd 5:17")] // I: one Type (13.5.5)
    [InlineData("group G\n    public func g<t/Y>(x: Option<t/i32>, k: t/Y) -> i32\n        t is owner\n        return 1\n    public func g<u/Z>(x: Option<u{static}/i64>, k: u/Z) -> i32\n        u is owner or ref\n        return 2\n", "")] // V
    [InlineData("group G\n    public func g<t/Y>(x: Option<t{static}/i32>, k: t/Y) -> i32\n        t is owner or ref\n        return 1\n    public func g<u/Z>(x: Option<i32>, k: u/Z) -> i32\n        u is owner or ref\n        return 2\n", "")] // V: where the binder is ref the two differ
    [InlineData("contract C\n    func m<t/Y>(self: ref/Self, a: t/i32, k: t/Y) -> i32\n        t is owner\nstruct S\n    Self is C\n    public func m<u/Z>(self: ref/Self, a: u/i32, k: u/Z) -> i32\n        u is owner or ref\n        return 1\n", "")] // V: the requirement proves the weaker clause
    [InlineData("contract C\n    func m<t/Y>(self: ref/Self, a: t/i32, k: t/Y) -> i32\n        t is owner\nstruct S\n    Self is C\n    public func m<u/Z>(self: ref/Self, a: i32, k: u/Z) -> i32\n        u is owner\n        return 1\n", "")] // V: one Type
    [InlineData("contract C\n    func m<t/Y>(self: ref/Self, a: t/i32, k: t/Y) -> i32\n        t is owner\nstruct S\n    Self is C\n    public func m<u/Z>(self: ref/Self, a: u/i64, k: u/Z) -> i32\n        u is owner or ref\n        return 1\n", "MissingContractImplementation_Kd 5:5")] // I
    [InlineData("contract C\n    func m<t/Y>(self: ref/Self, a: t/i32, k: t/Y) -> i32\n        t is owner or ref\nstruct S\n    Self is C\n    public func m<u/Z>(self: ref/Self, a: u/i32, k: u/Z) -> i32\n        u is owner\n        return 1\n", "IncompatibleContractImplementation_Kd 5:5")] // I: the clause is not proven
    [InlineData("group G\n    public func g<t/Y>(x: Option<t/i32>, y: Option<i32>, k: t/Y) -> i32\n        t is owner\n        return 1\n    public func g<u/Z>(x: Option<i32>, y: Option<u{static}/i32>, k: u/Z) -> i32\n        u is ref\n        return 2\n", "")] // V: neither as written nor as each reads itself
    [InlineData("group G\n    public func g<t/Y>(x: Option<t/i32>, y: Option<t/i64>, k: t/Y) -> i32\n        t is owner\n        return 1\n    public func g<u/Z>(x: Option<u{static}/i32>, y: Option<i64>, k: u/Z) -> i32\n        u is ref\n        return 2\n", "")] // V: one parameter is the same as written, the other as each reads itself, and no comparison is of both
    [InlineData("group G\n    public func g<t/Y>(x: Option<t/i32>, y: Option<i32>, k: t/Y) -> i32\n        t is owner\n        return 1\n    public func g<u/Z>(x: Option<i32>, y: Option<u/i32>, k: u/Z) -> i32\n        u is owner\n        return 2\n", "DuplicateBinding_Kd 5:17")] // I: one list of Types
    [InlineData("contract C\n    func m<t/Y>(self: ref/Self, a: Option<t/i32>, b: Option<i32>, k: t/Y) -> i32\n        t is owner\nstruct S\n    Self is C\n    public func m<u/Z>(self: ref/Self, a: Option<i32>, b: Option<u{static}/i32>, k: u/Z) -> i32\n        u is owner or ref\n        return 1\n", "MissingContractImplementation_Kd 5:5")] // I: neither as written nor as each reads itself
    [InlineData("contract A\n    func m<t/Y>(self: ref/Self, a: Option<t/i32>, k: t/Y) -> i32\n        t is owner\ncontract B: A\n    func m<u/Z>(self: ref/Self, b: Option<u{static}/i32>, k: u/Z) -> i32\n        u is owner or ref\n", "InvalidConstraint_Kd 4:1")] // I: two requirements of one Signature differ in a label (8.4.2)
    [InlineData("contract A\n    func m<t/Y>(self: ref/Self, a: Option<t/i32>, b: Option<i32>, k: t/Y) -> i32\n        t is owner\ncontract B: A\n    func m<u/Z>(self: ref/Self, b: Option<i32>, c: Option<u{static}/i32>, k: u/Z) -> i32\n        u is ref\n", "")] // V: two Signatures
    [InlineData("group G\n    public func g<t/Y>(x: t/i32, k: t/Y) -> i32\n        t is owner\n        return 1\n    public func g<u/Z>(x: u{static}/i32, k: u/Z, z: i32) -> i32\n        u is ref\n        return 2\n", "")] // V: `x` acquires by one binder in both (7.4)
    [InlineData("group G\n    public func g<t/Y>(x: i32, k: t/Y) -> i32\n        t is owner\n        return 1\n    public func g<u/Z>(x: u{static}/i32, k: u/Z, z: i32) -> i32\n        u is ref\n        return 2\n", "ParameterShapeMismatch_Kd 5:27")] // I: by a value and by a reference
    [InlineData("group G\n    public func g<t/Y>(x: t/i32, k: t/Y) -> i32\n        t is uniq\n        return 1\n    public func g<u/Z>(x: u/i32, k: u/Z) -> i32\n        u is ref\n        return 2\n", "DuplicateBinding_Kd 5:17")] // I
    [InlineData("group G\n    public func g<t/Y>(x: Option<t{static}/i32>, k: t/Y) -> i32\n        t is ref\n        return 1\n    public func g<u/Z>(x: Option<ref{static}/i32>, k: u/Z) -> i32\n        u is ref\n        return 2\n", "DuplicateBinding_Kd 5:17")] // I: one Type (PLAN G1696)
    [InlineData("group G\n    public func g<t/Y>(x: t/i32, k: t/Y) -> i32\n        t is ref\n        return 1\n    public func g<u/Z>(x: ref/i32, k: u/Z) -> i32\n        u is ref\n        return 2\n", "DuplicateBinding_Kd 5:17")] // I: one Type
    [InlineData("group G\n    public func g<t/Y>(x: Option<t{static}/i32>, k: t/Y) -> i32\n        t is ref\n        return 1\n    public func g<u/Z>(x: Option<i32>, k: u/Z) -> i32\n        u is ref\n        return 2\n", "")] // V
    [InlineData("contract C\n    func m<t/Y>(self: ref/Self, a: t{origin z}/i32, k: t/Y) -> t{z}/i32\n        t is ref\nstruct S\n    Self is C\n    public func m<u/Z>(self: ref/Self, a: ref{origin z}/i32, k: u/Z) -> ref{z}/i32\n        u is ref\n        return a\n", "")] // V: one Type
    [InlineData("contract C\n    func m<t/Y>(self: ref/Self, a: t/Y, p: uniq/ref{origin z}/i32) -> Option<t{z}/Y>\n        t is ref\nstruct S\n    Self is C\n    public func m<u/Z>(self: ref/Self, a: u/Z, p: uniq/ref{origin z}/i32) -> Option<u{z}/Z>\n        u is owner or ref\n        return .None\n", "")] // V: the weaker clause, and in the comparison the binder is the requirement's
    public void AClauseOnABinderMakesNoSignature(string source, string records)
        => Assert.Equal(records, Records(source));

    // SPEC 8.1.1, 13.5.5: a clause that is edited reads the Type again: with `t is owner` the slot holds ref/i32, with `t is owner or ref` the layer.
    [Theory]
    [InlineData("t is owner or ref", "t is owner", BoundTypeKind.Semantics)]
    [InlineData("t is owner", "t is owner or ref", BoundTypeKind.SemanticsApplication)]
    public void AnEditedClauseReadsTheTypeAgain(string before, string after, BoundTypeKind part)
    {
        const string Source = "func get<t/Y>(p: Option<t{static}/(ref{static}/i32)>, k: t/Y) -> i32\n    CLAUSE\n    return 1\n";
        var c = Parse(Source.Replace("CLAUSE", before, StringComparison.Ordinal) + Main);
        Assert.True(c.Bind().IsComplete, Describe(c));
        var function = Function(c, "get");
        Assert.NotEqual(part, function.Parameters[0].Type.TypeOf()!.Components[0].Kind);
        var donor = Function(Parse(Source.Replace("CLAUSE", after, StringComparison.Ordinal) + Main), "get");
        var clause = ParseTestHelper.Detach(donor.TypeConstraints[0], new CodeBlockKoto(donor.CodeContext));
        Assert.True(KotoHelper.Replace(function, function.TypeConstraints[0], clause));
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(part, function.Parameters[0].Type.TypeOf()!.Components[0].Kind);
    }

    private static string Records(string source)
        => string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + Main).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2))));

    private static Compilation Parse(string source)
        => CompilationTestHelper.ParseSuccess(source, "cases.kimi");

    private static FunctionKoto Function(Compilation c, string name)
        => Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => !x.IsAnonymous && x.Name == name);

    private static string Describe(Compilation c) => string.Join("; ", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
