// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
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

    // A conformance whose associated Type is formed under a condition (a outlives b), and a call that rests on it.
    private const string Keeps =
        "contract Keeper<O>\n    associate Kept\n    func none(self: ref/Self) -> Self.Kept\n    func give(self: ref/Self, w: Self.Kept) -> O\nstruct Pr {a, b}\n    Self is Keeper<ref/i32 during b>\n    associate Kept is Option<ref/(ref/i32 during a) during b>\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n    public func none(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n    public func give(self: ref/Self, w: Option<ref/(ref/i32 during a) during b>) -> ref/i32 during b => self.x\nfunc go<T, O>(x: ref/T, y: O) -> O\n    T is Keeper<O>\n    return x.give(x.none())\n";

    // An operator whose operand is adapted by a fit: the right operand's Type holds T, which the call reads from the left operand's Type argument.
    private const string Sum =
        "struct CG<T>\n    T is Copy\n    Self is Copy\n    Self is Addable<(T, i32)>\n    associate Output is T\n    public let x: T\n    public init(x: T) => self.x = x\n    public func added(self: ref/Self, right: ref/(T, i32)) -> T => right.0\n";

    private const string Need = "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\n";

    private const string Call = "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n";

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
        var c = Parse("func f<s/T>(value: s/T, other: s/T) -> ()\n    s is owner or uniq\n    ()\nfunc g<s/T>(value: s/T during a) -> ()\n    s is ref or uniq\n    ()");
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
        Assert.True(binders[0].Resolved);
        Assert.Equal("T", binders[1].Target.Name);
        Assert.Equal(SemanticsMask.Owner | SemanticsMask.Uniq, binders[1].Admitted);
        Assert.True(binders[1].Resolved);
        Assert.Equal("V", binders[2].Target.Name);
        Assert.Equal(SemanticsMask.Owner | SemanticsMask.Rc, binders[2].Admitted);
        Assert.True(binders[2].Resolved);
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

    // SPEC 8.3.4, 8.15 (PLAN G750, C-285): a binder that admits no case makes the product 0, read before any division, even after the
    // product saturated; the product of the others saturates as before.
    [Fact]
    public void CaseProductIsZeroWhenABinderAdmitsNoCase()
    {
        var none = new PairBinder(null!, SemanticsMask.None, BorrowPattern.None, BorrowPattern.None);
        var all = none with { Admitted = SemanticsMask.All };
        Assert.Equal(0, PairBinder.CaseProduct([all, none, all]));
        Assert.Equal(0, PairBinder.CaseProduct([.. Enumerable.Repeat(all, 30), none]));
        Assert.Equal(long.MaxValue, PairBinder.CaseProduct([.. Enumerable.Repeat(all, 30)]));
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
    // target's Origins outlive that slot by well-formedness; a callee premise `a outlives b` is proven from `v: s/Box<ref/i32 during a> during b`.
    [Fact]
    public void PairLayerWellFormednessProvesACalleePremise()
    {
        var c = Parse(Box + "func wrap(p: ref/Box<ref/i32 during x> during y) -> ref/i32 during x\n    return p.item\n" +
            "func f<s/T>(v: s/Box<ref/i32 during a> during b) -> ref/i32 during a\n    s is ref or uniq\n    return wrap(v@follow@ref)\n");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    // SPEC 8.15.2, 8.14, 3.2.1 (the owner's O-417 (a)): a Constraint `U is Copy` over a pair application is judged once over every case
    // its binder admits: Copy in every case is proven (cp-or, cp-r; cp-or was Unknown before the engine judged the cases), a
    // case that does not Copy leaves the requirement unproven (cp-ou, cases that differ) or refuted (cp-u, the one case). SPEC 8.7.2-
    // 8.7.4, 8.3.4, 10.1: the same for PrimitiveInteger, Sealed and ObjectPayload, refuted in every case where no case is an `owner`
    // integer (rv-prim, rv-prim-r), and where the owner case's target is an open struct (pz-sl-or) or opts out (pz-op-or), so the lone
    // candidate is inapplicable (each was Unknown before the engine judged the cases: UnprovenConstraint_Kd); cases that differ stay
    // unproven (pz-pi-or).
    [Theory]
    [InlineData("cp-or", "func needCopy<U>(x: U) -> i32\n    U is Copy\n    return 0\nfunc k<s/T>(marker: s/T) -> i32\n    s is owner or ref\n    var a: i32 = 1\n    let t = a@s\n    return needCopy(t)\n", "")]
    [InlineData("cp-r", "func needCopy<U>(x: U) -> i32\n    U is Copy\n    return 0\nfunc k<s/T>(marker: s/T) -> i32\n    s is ref\n    var a: i32 = 1\n    let t = a@s\n    return needCopy(t)\n", "")]
    [InlineData("cp-ou", "func needCopy<U>(x: U) -> i32\n    U is Copy\n    return 0\nfunc k<s/T>(marker: s/T) -> i32\n    s is owner or uniq\n    var a: i32 = 1\n    let t = a@s\n    return needCopy(t)\n", "UnprovenConstraint_Kd needCopy(t)")]
    [InlineData("cp-u", "func needCopy<U>(x: U) -> i32\n    U is Copy\n    return 0\nfunc k<s/T>(marker: s/T) -> i32\n    s is uniq\n    var a: i32 = 1\n    let t = a@s\n    return needCopy(t)\n", "NoApplicableOverload_Kd needCopy(t)")]
    [InlineData("rv-prim", NeedInt + "func k<s/T>(marker: s/T) -> i32\n    s is ref or uniq\n    var a: i32 = 1\n    let t = a@s\n    return needInt(t)\n", "NoApplicableOverload_Kd needInt(t)")]
    [InlineData("rv-prim-r", NeedInt + "func k<s/T>(marker: s/T) -> i32\n    s is ref\n    var a: i32 = 1\n    let t = a@s\n    return needInt(t)\n", "NoApplicableOverload_Kd needInt(t)")]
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
    // wrap-*: s is the first). `{z}`, or `{z1}` after a binder, and `{is}` stand for `count` pair binders that each admit only `ref` (one
    // Semantics case, 8.3.4) and their clauses; `{os}` for those clauses admitting `owner or ref` (each binder mixes) and `{rs}` for a
    // member's clauses narrowing them to `ref`.
    [Theory]
    [InlineData(63, Need + "func f<{z}s/T>(q: ref/i32) -> i32\n{is}    s is owner or ref\n    origin q outlives static\n    let b: (Option<D{y}>, Option<s/(ref/i32 during q) during y.s>) = (.None, .None)\n    need(b@move)\n    return 0\n", "UnprovenConstraint_Kd 73:5")] // q3c-i-63: I, guard: y.s has no bound where s is owner, so no candidate, and `Owned` is unproven (R7-M290)
    [InlineData(64, Need + "func f<{z}s/T>(q: ref/i32) -> i32\n{is}    s is owner or ref\n    origin q outlives static\n    let b: (Option<D{y}>, Option<s/(ref/i32 during q) during y.s>) = (.None, .None)\n    need(b@move)\n    return 0\n", "UnprovenConstraint_Kd 74:5")] // q3c-i-64: I: q3c-i-63's record (R7-M290's limit before)
    [InlineData(63, "func f<{z}s/T>(x: ref/i32, p: ref/i32, y: ref/i32) -> i32\n{is}    s is owner or ref\n    origin x outlives p\n    var b: ref/i32 = y\n    var a: ref/i32 = p\n    a = b\n    let w: Option<s/(ref/i32 during a) during b> = .None\n    let d = func [b@move] (z: ref/i32 during x) -> ref/i32 during b => z\n    return 0\n", "UnprovenOriginRelation_Kd 71:72")] // q3-i-63: I, guard
    [InlineData(64, "func f<{z}s/T>(x: ref/i32, p: ref/i32, y: ref/i32) -> i32\n{is}    s is owner or ref\n    origin x outlives p\n    var b: ref/i32 = y\n    var a: ref/i32 = p\n    a = b\n    let w: Option<s/(ref/i32 during a) during b> = .None\n    let d = func [b@move] (z: ref/i32 during x) -> ref/i32 during b => z\n    return 0\n", "UnprovenOriginRelation_Kd 72:72")] // q3-i-64 (= c64-i): I: q3-i-63's record at the Closure's `=> z` (the limit before)
    [InlineData(63, Need + "func f<{z}s/T>(q: ref/i32, r: ref/i32) -> i32\n{is}    s is owner or ref\n    origin r outlives static\n    var h: Option<D{x}> = .None\n    let k: Option<s/(ref/i32 during q) during x.s> = .None\n    let k2: Option<ref/(ref/i32 during r) during x.s> = .None\n    need(h@move)\n    return 0\n", "UnprovenConstraint_Kd 75:5")] // q12b-i-63: I, guard
    [InlineData(64, Need + "func f<{z}s/T>(q: ref/i32, r: ref/i32) -> i32\n{is}    s is owner or ref\n    origin r outlives static\n    var h: Option<D{x}> = .None\n    let k: Option<s/(ref/i32 during q) during x.s> = .None\n    let k2: Option<ref/(ref/i32 during r) during x.s> = .None\n    need(h@move)\n    return 0\n", "UnprovenConstraint_Kd 76:5")] // q12b-i-64: I: its record alone
    [InlineData(64, Need + "func f<{z}s/T>(q: ref/i32, r: ref/i32, w: Option<s/(ref/i32 during q) during static>) -> i32\n{is}    s is owner or ref\n    origin r outlives static\n    var h: Option<D{x}> = .None\n    let k: Option<s/(ref/i32 during q) during x.s> = .None\n    let k2: Option<ref/(ref/i32 during r) during x.s> = .None\n    need(h@move)\n    return 0\n", "")] // q12b-wf-v-64: V, rejected before (the limit and its dependent records)
    [InlineData(63, "func f<{z}s/T>(b: ref/Option<s/T during a> during c, x: ref/i32 during a) -> i32\n{is}    s is owner or ref\n    let e: Option<s/(ref/i32 during a) during c> = .None\n    return 0\n", "")] // q5-cv-63: V, guard
    [InlineData(64, "func f<{z}s/T>(b: ref/Option<s/T during a> during c, x: ref/i32 during a) -> i32\n{is}    s is owner or ref\n    let e: Option<s/(ref/i32 during a) during c> = .None\n    return 0\n", "")] // q5-cv-64: V, rejected before: as q12b-wf-v-64
    [InlineData(64, "func f<{z}s/T>(b: ref/Option<s/T during a> during c, x: ref/i32 during a) -> ref/i32 during c\n{is}    s is owner or ref\n    origin a outlives c\n    return x\n", "")] // q5-v-64: V, rejected before (the limit)
    [InlineData(61, Call + "func f<{z}s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n{is}    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        return 0\n    return 0\n", "")] // rc2-nv-61: V, guard
    [InlineData(62, Call + "func f<{z}s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n{is}    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        return 0\n    return 0\n", "")] // rc2-nv-62: V, guard: t is the 64th
    [InlineData(63, Call + "func f<{z}s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n{is}    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        return 0\n    return 0\n", "")] // rc2-nv-63: V, rejected before: t is the 65th binder, the 2nd that mixes
    [InlineData(62, Call + "func f<{z}s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n{is}    s is owner or ref\n    t is owner or ref\n    origin hq.s outlives t0\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<t/(ref/i32 during y.s) during t0> = .None\n        return 0\n    return 0\n", "")] // rc2-tv-62: V, accepted as at 61, where the oracle's own bit shows that the answer needs no limited case
    [InlineData(62, Call + "func f<{z}s/T, t/U>(t0: ref/i32, hr: C, hq: C, z0: ref/i32) -> i32\n{is}    s is owner or ref\n    t is owner or ref\n    var xk: C{x} = hr@move\n    var yk: C{y} = hq@move\n    var w: ref/i32 = z0\n    let e1: Option<s/(ref/i32 during y.s) during x.s> = .None\n    let e2: Option<ref/(ref/i32 during y.s) during w> = .None\n    let e3: Option<t/(ref/i32 during x.s) during w> = .None\n    let d = func [yk@move] () -> i32\n        let e4: Option<t/(ref/i32 during y.s) during t0> = .None\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd 76:24")] // rc2-ti-62 (RS-7f c1b-2, SPEC 23.1.2: the relations of one use in two Semantics cases are one record; DECISIONS Q13, counted): I: nothing orders hq.s before t0; one failure in its case forms, as rc2-ti (RS-6b c2a, M's rs-6b rulings 13.2 and 16.2: consented)
    [InlineData(63, "func f<s/T{z1}>(b: ref/Option<s/T during a> during c, x: ref/i32 during a) -> ref/i32 during c\n{is}    s is owner or ref\n    return x\n", "UnprovenOriginRelation_Kd 66:12")] // wrap-i-63: I, guard: `a outlives c` is unproven where s is owner
    [InlineData(64, "func f<s/T{z1}>(b: ref/Option<s/T during a> during c, x: ref/i32 during a) -> ref/i32 during c\n{is}    s is owner or ref\n    return x\n", "UnprovenOriginRelation_Kd 67:12")] // wrap-i-64: I, fail-first: accepted, the 65th binder's `ref` read as s's
    [InlineData(63, "func f<s/T{z1}>(b: ref/Option<s/T during a> during c, x: ref/i32 during a) -> ref/i32 during c\n{is}    s is owner or ref\n    origin a outlives c\n    return x\n", "")] // wrap-v-63: V, guard
    [InlineData(64, "func f<s/T{z1}>(b: ref/Option<s/T during a> during c, x: ref/i32 during a) -> ref/i32 during c\n{is}    s is owner or ref\n    origin a outlives c\n    return x\n", "")] // wrap-v-64: V, guard: the 65th binder does not mix, so no limit
    [InlineData(64, Need + "func f<{z}U>(q0: ref/i32) -> i32\n{is}    if true\n        func g<s/T>(q: ref/i32) -> i32\n            s is owner or ref\n            origin q outlives static\n            let b: (Option<D{y}>, Option<s/(ref/i32 during q) during y.s>) = (.None, .None)\n            need(b@move)\n            return 0\n        return 1\n    return 0\n", "UnprovenConstraint_Kd 76:13")] // nest2-i-64: I: a nested function's own binder, q3c's record at g's `need`
    [InlineData(64, "func f<{z}s/T>(p: ref/i32, q: ref/i32) -> ref/i32 during q\n{is}    s is owner or ref\n    let u: i32 = true\n    return p\n", "TypeMismatch_Kd 67:18 | UnprovenOriginRelation_Kd 68:12")] // ind-i-64: I: the body's independent records, without the limit
    [InlineData(63, Need + "struct N\n    public func need<T>(t: T) -> ()\n        T is Owned\nstruct H<{z}s/S> {q}\n{is}    s is owner or ref\n    origin q outlives static\n    public var n: i32 = if true\n        let b: (Option<D{y}>, Option<s/(ref/i32 during q) during y.s>) = (.None, .None)\n        N.need(b@move)\n        yield 0\n    else => 0\n", "UnprovenConstraint_Kd 77:9")] // init-i-63: I, guard: as q3c-i-63 in a Field's initializer
    [InlineData(64, Need + "struct N\n    public func need<T>(t: T) -> ()\n        T is Owned\nstruct H<{z}s/S> {q}\n{is}    s is owner or ref\n    origin q outlives static\n    public var n: i32 = if true\n        let b: (Option<D{y}>, Option<s/(ref/i32 during q) during y.s>) = (.None, .None)\n        N.need(b@move)\n        yield 0\n    else => 0\n", "UnprovenConstraint_Kd 78:9")] // init-i-64: I: init-i-63's record
    [InlineData(64, "struct H<{z}s/S>\n{is}    s is owner or ref\n    public var n: i32\n", "")] // init-v-64: V, guard: no body in the binder's scope, so no limit (DECISIONS BU-44)
    [InlineData(64, "open struct B\n    public var n: i32 = 0\nstruct S<{z}s/T> : B\n{is}    s is owner or ref\n", "")] // lim-base: V, rejected before: an implicit constructor's base call
    [InlineData(64, "struct S<{z}s/T>\n{is}    s is owner or ref\n", "")] // lim-struct: V, guard: the implicit constructor without a base has no code of its own
    [InlineData(64, "struct S<{z}U>\n{is}    public func m<s/T>(x: s/T) -> i32\n        s is owner or ref\n        return 0\n", "")] // lim-method: V, rejected before: a method's list continues its struct's
    [InlineData(64, "struct S<{z}s/T>\n{is}    s is owner or ref\n    public func m(x: ref/i32) -> i32\n        s is ref\n        return 0\n", "")] // lim-method-narrow: V, rejected before: the method's clause changes no number
    [InlineData(64, "contract C<{z}U>\n{is}    func m<s/T>(self: ref/Self, x: s/T) -> i32\n        s is owner or ref\n", "")] // lim-requirement: V, guard: a definition without parts
    [InlineData(64, "struct H<{z}s/S, u/U> {a, b}\n{is}    s is owner or ref\n    u is owner or ref\n    public let p: ref/i32 during a\n    public let r: ref/i32 during b\n    public var n: i32 = if true\n        let t: Option<u/(ref/i32 during b) during a> = Option.None\n        yield 0\n    else => 0\n    public init(p: ref/i32 during a, r: ref/i32 during b)\n        s is ref\n        self.p = p\n        self.r = r\n", "UnprovenOriginRelation_Kd 71:23")] // h64-i: I, fail-first: H's record (where u is ref, t needs `b outlives a`), the constructor's `s is ref` moving no number
    [InlineData(64, "struct H<{z}s/S, u/U> {a, b}\n{is}    s is owner or ref\n    u is owner or ref\n    origin b outlives a\n    public let p: ref/i32 during a\n    public let r: ref/i32 during b\n    public var n: i32 = if true\n        let t: Option<u/(ref/i32 during b) during a> = Option.None\n        yield 0\n    else => 0\n    public init(p: ref/i32 during a, r: ref/i32 during b)\n        s is ref\n        self.p = p\n        self.r = r\n", "")] // h64-v: V, rejected before (the limit at s and u)
    [InlineData(64, "contract K<W>\nfunc f<{z}y/Y, s/S, T>(t: T, e: Option<s/(ref/i32 during q) during p>) -> ()\n    T is K<Option<s/(ref/i32 during q) during p>>\n    y is ref\n{is}    s is owner or ref\n", "")] // k64-v: V, rejected before: e gives `q outlives p` where s is ref, whatever the clause order
    [InlineData(64, "contract K<W>\nfunc f<{z}y/Y, s/S, T>(t: T, e: Option<ref/i32 during q>, g: Option<ref/i32 during p>) -> ()\n    T is K<Option<s/(ref/i32 during q) during p>>\n    y is ref\n{is}    s is owner or ref\n", "")] // k64-i: V (owner O-789 (P), O-877 (4)): the where clause's Type is f's premise, owed at each use; the body row below reads that premise in s's cases
    [InlineData(64, "contract K<W>\nfunc f<{z}y/Y, s/S, T>(t: T, e: Option<ref/i32 during q>, g: Option<ref/i32 during p>) -> ()\n    T is K<Option<s/(ref/i32 during q) during p>>\n    y is ref\n{is}    s is owner or ref\n    let k: Option<ref/(ref/i32 during q) during p> = .None\n", "UnprovenOriginRelation_Kd 70:19")] // k64-body-i: I: the premise gives `q outlives p` only where s is ref, so the binder's number decides the owner case's record
    [InlineData(0, "contract K<W>\nfunc f<z/Z, T>(t: T, q: ref/i32, p: ref/i32) -> ()\n    T is K<Option<z/(ref/i32 during q) during p>>\n    z is owner\n", "")] // r-K0o-v: V, fail-first: a clause's Type over a binder narrowed to `owner` after it has no layer to check (no Condition before clause binding ends)
    [InlineData(0, "contract K<W>\nstruct S<z/Z, X> {q, p}\n    X is K<Option<z/(ref/i32 during q) during p>>\n    z is owner\n    public let v: i32\n    public init(v: i32) => self.v = v\n", "")] // sk0o-v: V, fail-first: r-K0o-v's on a Type
    [InlineData(64, "struct S<A, {z}B, C0>\n{is}    public func m<s/T>(b: ref/Option<s/T during a> during c, x: ref/i32 during a) -> ref/i32 during c\n        s is owner or ref\n        origin a outlives c\n        return x\n", "")] // m64-v: V, rejected before: a method's own binder behind its Type's one-case binders
    [InlineData(64, "struct S<{z}C0>\n{is}    public func f<s/T>(x: ref/i32, p: ref/i32, y: ref/i32) -> i32\n        s is owner or ref\n        origin x outlives p\n        origin x outlives y\n        var b: ref/i32 = y\n        var a: ref/i32 = p\n        a = b\n        let w: Option<s/(ref/i32 during a) during b> = .None\n        let d = func [b@move] (z: ref/i32 during x) -> ref/i32 during b => z\n        return 0\n", "")] // cm64-v: V, rejected before: a Closure in a method, s the 65th binder of the chain and the 1st that mixes
    [InlineData(100, "func f<t/U{z1}, u/V, s/T>(b: ref/Option<s/T during a> during c, x: ref/i32 during a) -> ref/i32 during c\n{is}    t is owner or ref\n    u is owner or ref\n    s is owner or ref or uniq\n    return x\n", "UnprovenOriginRelation_Kd 105:12")] // il3-i: I: three binders that mix (numbers 0, 1, 2) around 100 one-case ones; `a outlives c` unproven where s is owner
    [InlineData(64, "struct S<{z}m64/M64>\n{os}    m64 is owner or ref\n    public func g() -> i32\n{rs}        return 0\n", "OwnershipCaseLimit_Kd 1:1 | Unsupported_Kd 1:566")] // res-v: V, Resource: the Type's 2^65 cases, and m64, the 65th to mix, has no number (the residue beside a Resource record)
    [InlineData(64, "struct S<{z}C0>\n{os}    public let v: i32\n    public init(v: i32)\n{rs}        self.v = v\n    public func f<s/T>(b: ref/Option<s/T during a> during c, x: ref/i32 during a) -> ref/i32 during c\n{rs}        s is owner or ref\n        origin a outlives c\n        return x\n", "Unsupported_Kd 133:19")] // res-n-v: V named (PLAN G1943): every definition within the case bound, the method's own s the 65th to mix: the limit alone
    [InlineData(63, "struct S<{z}C0>\n{o3}    public let v: i32\n    public init(v: i32)\n{rs}        self.v = v\n    public func f<s/T>(x: Option<s/T>) -> i32\n{rs}        s is owner or raw\n        return 0\n", "")] // num63-v: V, guard: 63 binders of three kinds have the first 63 numbers, one each, s the 64th (`owner or raw`: is it `owner`?)
    [InlineData(64, "struct S<{z}C0>\n{o3}    public let v: i32\n    public init(v: i32)\n{rs}        self.v = v\n    public func f<s/T>(x: Option<s/T>) -> i32\n{rs}        s is owner or raw\n        return 0\n", "Unsupported_Kd 133:19")] // num64-v: V named (PLAN G1943): s is the 65th that needs a number and has none; every definition is within the case bound
    public void ABinderIsNumberedAmongThoseThatMixInTheirDeclaringScopes(int count, string source, string records)
        => Assert.Equal(records, Records(source
            .Replace("{z}", string.Concat(Enumerable.Range(0, count).Select(static i => $"z{i}/Z{i}, ")), StringComparison.Ordinal)
            .Replace("{z1}", string.Concat(Enumerable.Range(0, count).Select(static i => $", z{i}/Z{i}")), StringComparison.Ordinal)
            .Replace("{is}", string.Concat(Enumerable.Range(0, count).Select(static i => $"    z{i} is ref\n")), StringComparison.Ordinal)
            .Replace("{os}", string.Concat(Enumerable.Range(0, count).Select(static i => $"    z{i} is owner or ref\n")), StringComparison.Ordinal)
            .Replace("{o3}", string.Concat(Enumerable.Range(0, count).Select(static i => $"    z{i} is owner or ref or raw\n")), StringComparison.Ordinal)
            .Replace("{rs}", string.Concat(Enumerable.Range(0, count).Select(static i => $"        z{i} is ref\n")), StringComparison.Ordinal)));

    // SPEC 8.3.4, 8.15.2, 15.6.5 (DECISIONS RS-1b, R7-M348): a binder's number is taken in its declaring scope after clause binding ends,
    // never in a reader's scope or during clause binding: a clause of an inner scope (H: the constructor's `s is ref`) or a later clause of
    // the same one (K: `z is ref` after a Type the clause before it forms) changes which binders mix there, and such a number would differ
    // between two readers of one row.
    [Theory]
    [InlineData("struct H<s/S, u/U> {a, b}\n    s is owner or ref\n    u is owner or ref\n    public let p: ref/i32 during a\n    public let r: ref/i32 during b\n    public var n: i32 = if true\n        let t: Option<u/(ref/i32 during b) during a> = Option.None\n        yield 0\n    else => 0\n    public init(p: ref/i32 during a, r: ref/i32 during b)\n        s is ref\n        self.p = p\n        self.r = r\n", "UnprovenOriginRelation_Kd 7:23")] // H-i: I: t needs `b outlives a` where u is ref
    [InlineData("struct H<s/S, u/U> {a, b}\n    s is owner or ref\n    u is owner or ref\n    origin b outlives a\n    public let p: ref/i32 during a\n    public let r: ref/i32 during b\n    public var n: i32 = if true\n        let t: Option<u/(ref/i32 during b) during a> = Option.None\n        yield 0\n    else => 0\n    public init(p: ref/i32 during a, r: ref/i32 during b)\n        s is ref\n        self.p = p\n        self.r = r\n", "")] // H-v: V
    [InlineData("contract K<W>\nfunc f<z/Z, s/S, T>(t: T, e: Option<s/(ref/i32 during q) during p>) -> ()\n    T is K<Option<s/(ref/i32 during q) during p>>\n    z is ref\n    s is owner or ref\n", "")] // K-v: V: e gives `q outlives p` where s is ref
    [InlineData("contract K<W>\nfunc f<z/Z, s/S, T>(t: T, e: Option<ref/i32 during q>, g: Option<ref/i32 during p>) -> ()\n    T is K<Option<s/(ref/i32 during q) during p>>\n    z is ref\n    s is owner or ref\n", "")] // K-i: V (owner O-789 (P), O-877 (4)): the where clause's Type is f's premise, owed at each use; the body row below reads that premise in s's cases
    [InlineData("contract K<W>\nfunc f<z/Z, s/S, T>(t: T, e: Option<ref/i32 during q>, g: Option<ref/i32 during p>) -> ()\n    T is K<Option<s/(ref/i32 during q) during p>>\n    z is ref\n    s is owner or ref\n    let k: Option<ref/(ref/i32 during q) during p> = .None\n", "UnprovenOriginRelation_Kd 6:19")] // K-body-i: I: the premise gives `q outlives p` only where s is ref, so the binder's number decides the owner case's record
    [InlineData("contract K<W>\nfunc f<z/Z, s/S, T>(t: T, e: Option<ref/i32 during q>, g: Option<ref/i32 during p>) -> ()\n    T is K<Option<s/(ref/i32 during q) during p>>\n    z is ref\n    s is owner or ref\n    let k: Option<s/(ref/i32 during q) during p> = .None\n", "")] // K-body-v: V: the local's Type is the premise's in each case
    [InlineData("func f<s2/U, s/T>(x: ref/i32, y: ref/i32) -> i32\n    s2 is ref\n    s is owner or ref\n    var b: ref/i32 = y\n    let w: Option<s/(ref/i32 during x) during b> = .None\n    let d = func [b@move] (z: ref/i32 during x) -> ref/i32 during b => z\n    return 0\n", "UnprovenOriginRelation_Kd 6:72")] // q3b-i: I: `x outlives y` where s is owner
    [InlineData("func f<s2/U, s/T>(x: ref/i32, y: ref/i32) -> i32\n    s2 is ref\n    s is owner or ref\n    origin x outlives y\n    var b: ref/i32 = y\n    let w: Option<s/(ref/i32 during x) during b> = .None\n    let d = func [b@move] (z: ref/i32 during x) -> ref/i32 during b => z\n    return 0\n", "")] // q3b-v: V
    [InlineData("struct H<s2/U>\n    s2 is owner or ref\n    public func m<s/T>(x: ref/i32, y: ref/i32) -> i32\n        s is owner or ref\n        var b: ref/i32 = y\n        let w: Option<s/(ref/i32 during x) during b> = .None\n        let d = func [b@move] (z: ref/i32 during x) -> ref/i32 during b => z\n        return 0\n", "UnprovenOriginRelation_Kd 7:76")] // q3b-m-i: I: as q3b-i, the numbers of two scopes
    [InlineData("struct H<s2/U>\n    s2 is owner or ref\n    public func m<s/T>(x: ref/i32, y: ref/i32) -> i32\n        s is owner or ref\n        origin x outlives y\n        var b: ref/i32 = y\n        let w: Option<s/(ref/i32 during x) during b> = .None\n        let d = func [b@move] (z: ref/i32 during x) -> ref/i32 during b => z\n        return 0\n", "")] // q3b-m-v: V
    public void ABinderKeepsItsNumberWhateverAnInnerOrLaterClauseAdmits(string source, string records)
        => Assert.Equal(records, Records(source));

    // SPEC 15.4.3, 8.3, 8.8.1, 8.3.2 (DECISIONS R7-M372): a result default formed during clause binding (a Callable signature, a Contract's
    // Type argument, a Type requirement, an associated Type, a header a binding set demands) reads settled admitted sets: its binders'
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
    [InlineData("struct View<T> {source}\n    let data: ref/T during source\n\ncontract K<W>\n\nfunc g<s/U, X>(d: s/U, x: ref/i32, y: X) -> ref/i32\n    s is ref or uniq\n    X is K<View<i32>{v}>\n    return x\n", "")] // tw-e5-v: V, fail-first: a binding set named in a Constraint demands g's header during clause binding (E5)
    [InlineData("contract Peek<s/T, U>\n    s is valueborrow\n\nfunc g<s2/V, U, X, F>(d: s2/V, x: X, f: F) -> i32\n    s2 is uniq\n    X is Peek<s2/V, U>\n    F is Callable<owner, (s2/V) -> uniq/i32>\n    return 0\n", "")] // tw-peek-cl-v: V, fail-first: every case is settled whatever a Contract premise supplies later
    [InlineData("contract C\n\nstruct Holder<s/T, F>\n    s is owner or ref\n    Self is C\n    F is Callable<owner, (s/T) -> ref/i32>\n    let f: F\n", "")] // tw-sconf-v: V, fail-first: a conformance declaration names a declared Contract but is no premise, so W holds (no NamesContract row)
    [InlineData("func g<s/U, F>(d: s/U, f: F) -> i32\n    s is owner or uniq\n    F is Callable<owner, (s/U) -> uniq/i32>\n    return 0\n", "MissingOriginBinding_Kd 3:35")] // sw-ex-i: I, fail-first: the owner case has no direct borrowed input for the exclusive result (SPEC 15.4.3 rule 2)
    [InlineData("func g<s/U, F>(d: s/U, f: F) -> i32\n    s is Copy\n    F is Callable<owner, (s/U) -> uniq/i32>\n    return 0\n", "InvalidConstraint_Kd 2:10 | MissingOriginBinding_Kd 3:35")] // tw-fail-i: I, fail-first: a failed clause is no Semantics premise, so s admits the owner case (an independent record, SPEC 23.1.2)
    [InlineData("contract Peek<s/T, U>\n    s is ref or uniq\n\ncontract Child<s/T, U>: Peek<s/T, U>\n    func apply<F>(self: ref/Self, f: F) -> i32\n        F is Callable<owner, (s/T) -> uniq/i32>\n", "Unsupported_Kd 6:39")] // tw-inh-v: V, W's limit: a Contract scope's inherited Constraints arrive after the sweep (SPEC 8.4.3)
    [InlineData("contract K\n\nstruct Box<s/T, X>\n    s is owner or ref\n    X is Copy and K\n    let n: i32\n    func apply<F>(self: ref/Self, f: F) -> i32\n        F is Callable<owner, (s/T) -> ref/i32>\n        return 0\n", "Unsupported_Kd 8:39")] // tw-and-m-v: V, W's limit: Box's clause names the declared Contract K under `and` (Copy is intrinsic), a NamesContract row on the method's chain
    [InlineData("contract Peek<s/T, U>\n    s is valueborrow\n\nfunc g<s2/V, U, X, F>(d: s2/V, x: X, f: F) -> i32\n    X is Peek<s2/V, U>\n    F is Callable<owner, (s2/V) -> uniq/i32>\n    return 0\n", "Unsupported_Kd 6:36")] // tw-peek-cl-i: V (O-784 (A)), W's limit: a Contract premise in g's own list may supply after the sweep; g's record rests on it (G2196)
    [InlineData("contract Peek<s/T, U>\n    s is ref or uniq\n\ncontract Child<W>: Peek<W, i32>\n\nfunc g<s2/V, X, F>(d: s2/V, x: X, f: F) -> i32\n    X is Child<s2/V>\n    F is Callable<owner, (s2/V) -> uniq/i32>\n    return 0\n", "Unsupported_Kd 8:36")] // tw-child-w: V (O-784 (A)), W's limit: a child Contract supplies its parent's input condition through its argument
    [InlineData("contract K\n\nfunc g<s/U, X, F>(d: s/U, x: X, f: F) -> i32\n    s is owner or ref\n    X is Copy and K\n    F is Callable<owner, (s/U) -> ref/i32>\n    return 0\n", "Unsupported_Kd 6:35")] // tw-and-v: V, W's limit: tw-and-m-v's clause in g's own list; g's record rests on it (G2196)
    [InlineData("contract M<P>\n\nstruct H<s/T> {a, b}\n    s is owner or ref\n    Self is M<s/(ref/i32 during b) during a> when s is owner\n    let p: ref/i32 during a\n    let q: ref/i32 during b\n", "")] // tw-whead-v: V, guard: a conformance head's layer rows are formed after its `when` list
    [InlineData("contract M<P>\n\nstruct H<s/T> {a, b}\n    s is owner or ref\n    Self is M<s/(ref/i32 during b) during a> when s is ref\n    let p: ref/i32 during a\n    let q: ref/i32 during b\n", "")] // tw-whead-u: V (SPEC 8.6.1, the owner's O-820 (B')): the slot exists in the ref case, and the conformance publishes its `b outlives a`, owed at each use
    [InlineData("contract Peek<s/T, U>\n    s is valueborrow\n\nfunc g<s2/V, U, X>(d: s2/V, x: X, f: (s2/V) -> uniq/i32) -> i32\n    X is Peek<s2/V, U>\n    return 0\n", "")] // tw-peek-hdr-i: V (O-784 (A)), guard: Peek's input condition, supplied by the premise, narrows s2 for the header
    [InlineData("contract Peek<s/T, U>\n    s is valueborrow\n\ncontract K<W>\n\nfunc f<z/Z, s2/V, U, X, T>(t: T, x: X, e: Option<s2/(ref/i32 during q) during p>) -> ()\n    T is K<Option<s2/(ref/i32 during q) during p>>\n    z is owner or ref\n    X is Peek<s2/V, U>\n", "")] // tw-peek-k-v: V (O-784 (A)), guard: a binder's number is taken after the supply
    public void AClauseTimeResultDefaultReadsSettledAdmittedSets(string source, string records)
        => Assert.Equal(records, Records(source));

    // SPEC 8.1.1, 8.15.1, 6.5.1, 23.1.1 (PLAN G2158): an argument `s/V` whose split differs by s's case is the located limit at a slot whose
    // declaration reads the split, wherever its header keeps the reading Type: a Field, an enum payload (6.5.1: checked like a Field) or a
    // conditional conformance's condition (8.8.1). A default is read by the call that omits it, which evaluates it under its own substitution
    // (7.2.3). A required clause, a result, a parameter and a Function Item read it too: the native leaks on dev are rows here.
    [Theory]
    [InlineData("enum Box<s2/U>\n    s2 is owner or ref\n    A(U)\n    B\nfunc k<s/T>(z: s/T, x: Box<s/(ref/(ref/i32 during b) during a) during c>) -> ref/i32 during b\n    s is owner or ref\n    return match x@move\n        .A(let o) => o@follow\n        .B => $abort(\"no\")\n", "Unsupported_Kd 5:24")] // tcp-rd-i: I, fail-first: an enum payload is Box's only reader
    [InlineData("enum Box<s2/U>\n    s2 is owner or ref\n    A(U)\n    B\nfunc k<s/T>(z: s/T, u: ref/(ref/i32 during b) during a) -> i32\n    s is owner or ref\n    let x: Box<s/(ref/(ref/i32 during b) during a)> = .A(u)\n    return 4\n", "Unsupported_Kd 7:12 | Unsupported_Kd 7:55")] // tc-con-i: I, fail-first: the same payload, read by a construction
    [InlineData("struct Box<s2/U>\n    s2 is owner or ref\n    public let o: U\n    public init(v: U) => self.o = v@move\nfunc k<s/T>(z: s/T, x: Box<s/(ref/(ref/i32 during b) during a) during c>) -> ref/i32 during b\n    s is owner or ref\n    return x.o@follow\n", "Unsupported_Kd 5:24")] // tcf-rd-i: I, guard: the same Type as a Field
    [InlineData("struct Box<s2/U>\n    s2 is owner or ref\n    public let n: i32\n    Self is Copy when U is Copy\n    public init() => self.n = 4\nfunc k<s/T>(z: s/T, b: Box<s/(ref/string during a) during c>) -> i32\n    s is owner or ref\n    let c = b\n    let d = b\n    return c.n + d.n\n", "Unsupported_Kd 6:24 | Unsupported_Kd 8:9 | Unsupported_Kd 9:9")] // cc-cp-i: I, fail-first: a conditional conformance's condition is the only reader
    [InlineData("enum D<t/X> {r}\n    t is ref or uniq\n    A(Option<t/X during r>)\n    B\nfunc mk<s2/U>(d: s2/U, x: ref/i32 during w) -> D<s2/U>{c}\n    origin c.r == w\n    s2 is ref or uniq\n    return $abort(\"no\")\nfunc wr<Z>(z: ref/Z) -> i32 => 0\nfunc k<s/T>(p: ref/i32 during e, d: s/(ref/i32 during e)) -> i32\n    s is owner or uniq\n    let h = mk(d@move, p)\n    return wr(h@ref)\n", "Unsupported_Kd 12:9 | Unsupported_Kd 12:13")] // cn-enum-v: V, the limit until the owner's case is a view of its own, fail-first: a payload applies the binder
    [InlineData("enum Box<s2/U>\n    s2 is owner or ref\n    A(s2/U)\n    B\nfunc k<s/T>(z: s/T, x: Box<s/(ref/(ref/i32 during b) during a) during c>) -> i32\n    s is owner or ref\n    return match x@move\n        .A(let o) => 4\n        .B => 5\n", "")] // V, guard: a payload takes the argument whole
    [InlineData("enum Box<s2/U>\n    s2 is owner or ref\n    A(U)\n    B\nfunc k<s/T>(z: s/T, x: Box<s/(ref/(ref/i32 during b) during a) during c>) -> ref/(ref/i32 during b) during a\n    s is ref\n    return match x@move\n        .A(let o) => o\n        .B => $abort(\"no\")\n", "")] // V, guard: one case, one split
    [InlineData("func kind<X>() -> i32 => 0\nfunc g<s2/U>(w: s2/U, n: i32 = kind<U>()) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/(ref/string during a)) -> i32\n    s is owner or ref\n    return g(w@move)\n", "Unsupported_Kd 7:12")] // df-size-v: V, the limit until the owner's case is a view of its own, guard: a default names the target (its caller's copy gave the ref case's value)
    [InlineData("func kind<X>() -> i32 => 0\nfunc size<s3/X>(x: ref/(s3/X), m: i32 = kind<X>()) -> i32\n    s3 is owner or ref\n    return m\nfunc g<s2/U>(w: s2/U, n: i32 = size(w@ref)) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/(ref/string during a)) -> i32\n    s is owner or ref\n    return g(w@move)\n", "Unsupported_Kd 10:12")] // df-nest-v: V, the limit, fail-first: a call in the default omits a default that names its own target; the call alone states its solved arguments
    [InlineData("func kind<X>() -> i32 => 0\nfunc g<s2/U>(w: s2/U, n: i32 = label q: do\n    let m = kind<U>()\n    exit to q m\n) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/(ref/string during a)) -> i32\n    s is owner or ref\n    return g(w@move)\n", "Unsupported_Kd 10:12")] // df-do-v: V, the limit, fail-first: a local's initializer in the default
    [InlineData("func kind<X>() -> i32 => 0\nfunc g<s2/U>(w: s2/U, n: i32 = [\"a\": kind<U>()][\"a\"]) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/(ref/string during a)) -> i32\n    s is owner or ref\n    return g(w@move)\n", "Unsupported_Kd 7:12")] // dx-dict-v: V, the limit, fail-first: a Dictionary literal's entry in the default
    [InlineData("func kind<X>() -> i32 => 0\nfunc kindw<s3/X>(x: ref/(s3/X)) -> i32\n    s3 is owner or ref\n    return kind<X>()\nfunc g<s2/U>(w: s2/U, n: i32 = kindw(w@ref)) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/(ref/string during a)) -> i32\n    s is owner or ref\n    return g(w@move)\n", "")] // df-body-v: V, guard: the default's callee reads its target in its body alone, an instance of its own
    [InlineData("func kind<X>() -> i32 => 0\nfunc whole<s3/X>(x: ref/(s3/X), m: i32 = 4) -> i32\n    s3 is owner or ref\n    return m\nfunc g<s2/U>(w: s2/U, n: i32 = whole(w@ref)) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/(ref/string during a)) -> i32\n    s is owner or ref\n    return g(w@move)\n", "")] // dx-whole-v: V, guard: the default's callee takes the argument whole and its own default reads nothing
    [InlineData("group Fn\n    public func kind<X>() -> i32 => 0\nstruct Box<s2/U>\n    s2 is owner or ref\n    public let m: i32 = Fn.kind<U>()\nfunc k<s/T>(z: s/T, x: Box<s/(ref/string during a) during c>) -> i32\n    s is owner or ref\n    return x.m\n", "")] // dx-field-v: V, guard: a Field's initializer is built in its constructor's own instance
    [InlineData("func kind<X>() -> i32 => 0\nfunc g<s2/U>(w: s2/U, n: i32 = kind<U>()) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/(ref/string during a)) -> i32\n    s is owner or ref\n    return g(w@move, 5)\n", "")] // dx-given-v: V: the call gives the argument, so it evaluates no default
    [InlineData("group Fn\n    public func kind<X>() -> i32 => 0\nstruct D<s2/U>\n    s2 is owner or ref\n    public init() => ()\n    public func m(self: ref/Self, n: i32 = Fn.kind<U>()) -> i32 => n\n    public func other(self: ref/Self) -> i32 => 4\nfunc k<s/T>(z: s/T) -> i32\n    s is owner or ref\n    return D<s/(ref/string during static) during static>.init().other()\n", "")] // dg-hold-v: V: no call omits m's default
    [InlineData("group Fn\n    public func kind<X>() -> i32 => 0\nstruct D<s2/U>\n    s2 is owner or ref\n    public init() => ()\n    public func m(self: ref/Self, n: i32 = Fn.kind<U>()) -> i32 => n\n    public func other(self: ref/Self) -> i32 => 4\nfunc k<s/T>(z: s/T) -> i32\n    s is owner or ref\n    return D<s/(ref/string during static) during static>.init().m()\n", "Unsupported_Kd 10:12")] // dn-heldomit-v: V, the limit: the call omits it, and it names its declaring Type's slot
    [InlineData("func kind<X>() -> i32 => 0\nfunc g<s2/U>(w: s2/U, n: i32 = label q: do\n    func b(n: i32 = kind<U>()) -> i32 => n\n    exit to q b()\n) -> i32\n    s2 is owner or ref\n    return n\nfunc k<s/T>(z: s/T, w: s/(ref/string during a)) -> i32\n    s is owner or ref\n    return g(w@move)\n", "Unsupported_Kd 10:12")] // dx-locdef-v: V, the limit: the default omits a default of its local function, which names g's slot
    [InlineData("struct R<s2/U>\n    s2 is owner or ref\n    public var f0: Option<obj/F<s2/U>>\n    public var f1: Option<obj/N<s2/U>>\n    public var f2: Option<U>\nstruct F<s2/U>\n    s2 is owner or ref\n    public var f0: Option<obj/R<s2/U>>\n    public var f1: Option<obj/N<s2/U>>\nstruct N<s2/U>\n    s2 is owner or ref\n    public var f0: Option<obj/O<s2/U>>\n    public var f1: Option<obj/N<s2/U>>\nstruct O<s2/U>\n    s2 is owner or ref\n    public var f0: Option<obj/N<s2/U>>\n    public var f1: Option<s2/U>\nfunc kR<s/T>(z: s/T, x: R<s/(ref/string during a) during c>) -> i32\n    s is owner or ref\n    return 4\nfunc kF<s/T>(z: s/T, x: F<s/(ref/string during a) during c>) -> i32\n    s is owner or ref\n    return 4\nfunc kN<s/T>(z: s/T, x: N<s/(ref/string during a) during c>) -> i32\n    s is owner or ref\n    return 4\nfunc kO<s/T>(z: s/T, x: O<s/(ref/string during a) during c>) -> i32\n    s is owner or ref\n    return 4\n", "Unsupported_Kd 18:25 | Unsupported_Kd 21:25")] // cyc3-v: V, the limit at kR and kF alone: F rests on R while R is open, and R reads after it asked F
    [InlineData("func g<s2/U>(b: ref/i32 during q, w: s2/U) -> i32\n    s2 is owner or ref\n    U is Copy\n    let d: U = w@follow\n    return 11\nfunc k<s/T>(z: s/T, p: ref/i32, w: s/(ref/string during a)) -> i32\n    s is owner or ref\n    let r = g<s/(ref/string during a)>(p, w@move)\n    return r\n", "Unsupported_Kd 8:13")] // c-raf: I, a native double free on dev: a required clause `U is Copy` reads U (PLAN G2158)
    [InlineData("func g<s2/U>(w: s2/U) -> U\n    s2 is owner or ref\n    U is Copy\n    return w@follow\nfunc k<s/T>(z: s/T, w: s/(ref/(ref/i32 during b) during a)) -> ref/(ref/i32 during b) during a\n    s is owner or ref\n    let r = g<s/(ref/(ref/i32 during b) during a)>(w@move)\n    return r\n", "Unsupported_Kd 7:13")] // tc-ret-i: I, a native crash on dev: a result `-> U`
    [InlineData("func g<s2/U>(w: s2/U, u: U) -> Option<U>\n    s2 is owner or ref\n    U is Copy\n    return .Some(w@follow)\nfunc k<s/T>(z: s/T, w: s/(ref/(ref/i32 during b) during a), u: ref/(ref/i32 during b) during a) -> Option<ref/(ref/i32 during b) during a>\n    s is owner or ref\n    let r = g<s/(ref/(ref/i32 during b) during a)>(w@move, u)\n    return r\n", "Unsupported_Kd 7:13")] // lay-par-i: I: a parameter `u: U` and the result `Option<U>`
    [InlineData("struct Box<s2/U>\n    s2 is owner or ref\n    U is Copy\n    public let o: U\n    public init(v: s2/U) => self.o = v@follow\nfunc k<s/T>(z: s/T, w: s/(ref/(ref/i32 during b) during a)) -> ref/(ref/i32 during b) during a\n    s is owner or ref\n    let x = Box<s/(ref/(ref/i32 during b) during a)>.init(w@move)\n    return x.o\n", "Unsupported_Kd 8:9 | Unsupported_Kd 8:13")] // tc-fld-i: I: a Field `o: U` (the Type and its constructor)
    [InlineData("func g<s2/U>(w: s2/U) -> U\n    s2 is owner or ref\n    U is Copy\n    return w@follow\nfunc k<s/T>(z: s/T, w: s/(ref/(ref/i32 during b) during a)) -> ref/(ref/i32 during b) during a\n    s is owner or ref\n    let f = g<s/(ref/(ref/i32 during b) during a)>\n    let r = f(w@move)\n    return r\n", "Unsupported_Kd 7:9 | Unsupported_Kd 7:13")] // tc-fref3-i: I: a Function Item of g, then its call
    [InlineData("func g<s2/U>(b: ref/i32 during q, w: s2/U) -> i32\n    s2 is owner or ref or uniq\n    U is Copy\n    let d: U = w@follow\n    return 11\nfunc k<s/T>(z: s/T, p: ref/i32, w: s/(ref/string during a)) -> i32\n    s is owner or uniq\n    let r = g<s/(ref/string during a)>(p, w@move)\n    return r\n", "Unsupported_Kd 8:13")] // m-uq-i: I: a binder `owner or uniq`
    [InlineData("func g<s2/U>(b: ref/i32 during q, w: s2/U) -> i32\n    s2 is owner or ref\n    U is Copy\n    let d: U = w@follow\n    return 11\nfunc k<s/T, t/Y>(z: s/T, x: t/Y, p: ref/i32, w: s/(t/(ref/string during a) during b)) -> i32\n    s is owner or ref\n    t is owner or ref\n    let r = g<s/(t/(ref/string during a) during b)>(p, w@move)\n    return r\n", "Unsupported_Kd 9:13")] // m-nest2-i: I: a nested application `s/(t/(..))`
    [InlineData("struct F<s/T> {a}\n    s is owner or ref\n    public let v: s/T during a\n    public init(v: s/T during a) => self.v = v@move\nfunc mk<t/Y>(w: t/(ref/i32 during c) during b, k: t/Y, q: ref/i32 during b) -> F<t/(ref/i32 during c) during b>{r}\n    origin r.a == b\n    t is owner or ref\n    return F<t/(ref/i32 during c) during b>.init(w@move)\nfunc leak(q: ref/i32) -> ref/i32 during q\n    let short: i32 = 7\n    return mk<i32>(short@ref, 1, q).v\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\n", "Unsupported_Kd 5:80")] // mk-con-i: I, a native read of dead storage on dev: a pair layer `s/T during a` of a Field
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

        source.Append(last).Append("func k<s/T>(z: s/T, x: L0<s/(ref/string during a) during c>) -> i32\n    s is owner or ref\n    return 4\n");
        Assert.Equal(records, Records(source.ToString()));
    }

    // SPEC 8.2.3 Structure, 8.3.1, 8.3.2 (PLAN G2467): a proposition and the premises that prove it are read in one scope, a pair layer in
    // their Types too: under `t is owner` the premise `X is C<t/i64>` of a declaration around it states `X is C<i64>`.
    [Theory]
    [InlineData("cn-app-nop-v", "contract C<A>\n    func c(self: ref/Self, o: Option<A>) -> i32\nstruct G<t/Y, X>\n    t is owner or ref\n    X is C<t/i64 during static>\n    public let y: t/Y\n    public let x: X\n    public init(y: t/Y, x: X)\n        self.y = y@move\n        self.x = x@move\n    public func go(self: ref/Self) -> i32\n        t is owner\n        return 1\n", "clean")] // V: `Self` keeps the struct's own premise
    [InlineData("cn-when-v", "contract Put<s/T>\n    s is owner or ref\n    func put(self: ref/Self, x: s/T) -> i64\nstruct G<t/Y, X>\n    t is owner or ref\n    X is Put<t/(ref/i32 during static) during static>\n    public let y: t/Y\n    public let x: X\n    public init(y: t/Y, x: X)\n        self.y = y@move\n        self.x = x@move\n    Self is Z when t is owner\n        public func z(self: ref/Self) -> i32 => 1\ncontract Z\n    func z(self: ref/Self) -> i32\n", "clean")] // V: a conditional conformance's member (Put takes its slot whole: one it read split would be at the G2158 limit)
    [InlineData("cn-app-call-v", "contract C<A>\n    func c(self: ref/Self, o: Option<A>) -> i32\ngroup M\n    public func need<T>(x: ref/T, o: Option<i64>) -> i32\n        T is C<i64>\n        return x.c(o@move)\nstruct G<t/Y, X>\n    t is owner or ref\n    X is C<t/i64 during static>\n    public let y: t/Y\n    public let x: X\n    public init(y: t/Y, x: X)\n        self.y = y@move\n        self.x = x@move\n    public func go(self: ref/Self) -> i32\n        t is owner\n        return M.need(self.x@ref, .Some(5))\n", "clean")] // V, fail-first
    [InlineData("cn-app-call-i", "contract C<A>\n    func c(self: ref/Self, o: Option<A>) -> i32\ngroup M\n    public func need<T>(x: ref/T, o: Option<i64>) -> i32\n        T is C<i64>\n        return x.c(o@move)\n    public func needr<T>(x: ref/T, o: Option<ref/i64 during static>) -> i32\n        T is C<ref/i64 during static>\n        return x.c(o@move)\nstruct G<t/Y, X>\n    t is owner or ref\n    X is C<t/i64 during static>\n    public let y: t/Y\n    public let x: X\n    public init(y: t/Y, x: X)\n        self.y = y@move\n        self.x = x@move\n    public func go(self: ref/Self) -> i32\n        t is owner\n        return M.needr(self.x@ref, .None)\n", "1*UnprovenConstraint_Kd")] // I
    [InlineData("pa-mix-v", "contract P<A>\n    func h(self: ref/Self, o: Option<A>) -> i32\ncontract Q<t/Y>: P<t/i64 during static>\n    t is owner or ref\n    func q(self: ref/Self, x: t/Y) -> i32\nfunc need<T>(x: ref/T) -> i32\n    T is P<i64>\n    return 1\nfunc g<T, v/W>(x: ref/T, w: v/W) -> i32\n    v is owner\n    T is Q<v/W>\n    return need(x)\n", "clean")] // V, fail-first: a parent Contract's premise
    [InlineData("pa-mix-i", "contract P<A>\n    func h(self: ref/Self, o: Option<A>) -> i32\ncontract Q<t/Y>: P<t/i64 during static>\n    t is owner or ref\n    func q(self: ref/Self, x: t/Y) -> i32\nfunc need<T>(x: ref/T) -> i32\n    T is P<ref/i64 during static>\n    return 1\nfunc g<T, v/W>(x: ref/T, w: v/W) -> i32\n    v is owner\n    T is Q<v/W>\n    return need(x)\n", "1*UnprovenConstraint_Kd")] // I
    [InlineData("hc-i", "contract C<A>\n    func c(self: ref/Self, o: Option<A>) -> i64\ngroup M\n    public func need<T>(x: ref/T, o: Option<i64>) -> i64\n        T is C<i64>\n        return x.c(o@move)\nstruct G<t/Y, X>\n    t is owner or ref\n    X is C<t/i64 during static>\n    public let y: t/Y\n    public let x: X\n    public init(y: t/Y, x: X)\n        self.y = y@move\n        self.x = x@move\n    public func go(self: ref/Self) -> i64\n        t is owner\n        return M.need(self.x@ref, .Some(31))\n    public func gr(self: ref/Self, h: ref/G<ref/i32 during static, X>) -> i64\n        t is owner\n        return M.need(h.x@ref, .Some(31))\n", "1*UnprovenConstraint_Kd")] // I: `G<ref/i32, X>` needs `X is C<ref/i64>`; fail-first: dev adds two records at the valid uses
    [InlineData("par2-own", "contract P<A>\n    func h(self: ref/Self) -> A\ncontract C<t/Y>: P<t/i32>\n    t is owner\n    func q(self: ref/Self, x: t/Y) -> i32\nfunc need<T>(x: ref/T) -> i32\n    T is P<i32>\n    return x.h()\nfunc g<T, v/W>(x: ref/T, w: v/W) -> i32\n    v is owner\n    T is C<v/W>\n    return need(x)\n", "clean")] // V, fail-first
    public void AProofReadsAPairLayerInItsScope(string id, string program, string records)
        => Assert.Equal((id, records), (id, DiagnosticCorpus.RecordProfile(program)));

    // SPEC 8.1.1, 8.2.3 (the owner's O-777): a layer `t/V` whose binder's own declaration admits owner alone meets any Type as V does, so a
    // program gives the records of the one that writes V (each `t/(...)` and `u/(...)` over another Type left out, its Origin `@` with it),
    // but where it follows or takes past the layer (13.5.5, PairFollowTest.AnOwnerLayerIsFollowed).
    [Theory]
    [InlineData("func f<t/Y>(x: t/(ref/i32 during c)@, w: ref/i32 during b, k: t/Y) -> (ref/i32 during b)\n    t is owner\n    return x\n", false)] // 8.1.1: owner has no outer Origin, so b annotates nothing
    [InlineData("func f<t/Y>(x: t/(ref/i32 during c)@, w: ref/i32 during b, k: t/Y) -> (ref/i32 during c)\n    t is owner\n    return x\n", true)]
    [InlineData("func f<t/Y>(x: t/(Slice<i32> during d)@, w: ref/i32 during b, k: t/Y) -> (Slice<i32> during b)\n    t is owner\n    return x\n", false)] // the Slice's own Origin
    [InlineData("func f<t/Y>(x: t/(Slice<i32> during d)@, w: ref/i32 during b, k: t/Y) -> (Slice<i32> during d)\n    t is owner\n    return x\n", true)]
    [InlineData("struct View<T> {s}\n    public let v: ref/T during s\n    public init(v: ref/T during s) => self.v = v\nfunc f<t/Y>(x: t/(View<i32> during d)@, w: ref/i32 during b, k: t/Y) -> (ref/i32 during b)\n    t is owner\n    return x.v\n", false)] // the schema's one slot
    [InlineData("struct View<T> {s}\n    public let v: ref/T during s\n    public init(v: ref/T during s) => self.v = v\nfunc f<t/Y>(x: t/(View<i32> during d)@, w: ref/i32 during b, k: t/Y) -> (ref/i32 during d)\n    t is owner\n    return x.v\n", true)]
    [InlineData("func f<t/Y, u/Z>(x: t/(u/i32 during d)@, w: ref/i32 during b, k: t/Y, j: u/Z) -> (u/i32 during b)\n    t is owner\n    u is owner or ref\n    return x\n", false)] // an inner binder keeps its slot
    [InlineData("func f<t/Y, u/Z>(x: t/(u/i32 during d)@, w: ref/i32 during b, k: t/Y, j: u/Z) -> (u/i32 during d)\n    t is owner\n    u is owner or ref\n    return x\n", true)]
    [InlineData("contract C\n    func r<t/Y>(self: ref/Self, x: t/(ref/i32 during c), w: ref/i32 during d, k: t/Y) -> ref/i32 during c\n        t is owner\nstruct S\n    Self is C\n    public init() => ()\n    public func r<u/Z>(self: ref/Self, x: u/(ref/i32 during c), w: ref/i32 during d, k: u/Z) -> ref/i32 during d\n        u is owner\n        return w\n", false)] // 8.6.3, 15.3.7: the comparison solves the inner Origin
    [InlineData("contract C\n    func r<t/Y>(self: ref/Self, x: t/(ref/i32 during c), w: ref/i32 during d, k: t/Y) -> ref/i32 during d\n        t is owner\nstruct S\n    Self is C\n    public init() => ()\n    public func r<u/Z>(self: ref/Self, x: u/(ref/i32 during c), w: ref/i32 during d, k: u/Z) -> ref/i32 during d\n        u is owner\n        return w\n", true)]
    [InlineData("contract C\n    func r<t/Y>(self: ref/Self, x: ref/i32 during c, w: ref/i32 during d, k: t/Y) -> t/(ref/i32 during c)\n        t is owner\nstruct S\n    Self is C\n    public init() => ()\n    public func r<u/Z>(self: ref/Self, x: ref/i32 during c, w: ref/i32 during d, k: u/Z) -> u/(ref/i32 during d)\n        u is owner\n        return w\n", false)] // the result layer
    [InlineData("contract C\n    func r<t/Y>(self: ref/Self, x: ref/i32 during c, w: ref/i32 during d, k: t/Y) -> t/(ref/i32 during c)\n        t is owner\nstruct S\n    Self is C\n    public init() => ()\n    public func r<u/Z>(self: ref/Self, x: ref/i32 during c, w: ref/i32 during d, k: u/Z) -> u/(ref/i32 during c)\n        u is owner\n        return x\n", true)]
    [InlineData("struct F\n    public init() => ()\n    public func g<t/Y>(x: t/(ref/i32 during c), k: t/Y, n: i32) -> i32\n        t is owner\n        return 1\n    public func g<t/Y>(x: i32, k: t/Y, n: string) -> i32\n        t is owner\n        return 2\n", false)] // 7.4.1: the layer's target is Shared, i32 ByValue
    [InlineData("struct F\n    public init() => ()\n    public func g<t/Y>(x: t/(ref/i32 during c), k: t/Y, n: i32) -> i32\n        t is owner\n        return 1\n    public func g<t/Y>(x: ref/(ref/i32 during c), k: t/Y, n: string) -> i32\n        t is owner\n        return 2\n", true)]
    [InlineData("func f<t/Y>(x: t/(i32), k: t/Y) -> i32\n    t is owner\n    var i: t/(i32) = 2\n    i += x\n    i <<= 1\n    return i\n", true)] // a local and an update
    [InlineData("func f<t/Y>(x: t/(ref/i32 during c)@, w: ref/i32 during b, k: t/Y, e: bool) -> (ref/i32 during c)\n    t is owner\n    return if e => x else => w\n", false)] // a join
    [InlineData("func f<t/Y>(x: t/(ref/i32 during c)@, w: ref/i32 during b, k: t/Y, e: bool) -> (ref/i32 during c)\n    t is owner\n    origin b outlives c\n    return if e => x else => w\n", true)]
    [InlineData("func put(p: uniq/i32) -> i32 => 1\nfunc f<t/Y>(x: uniq/(t/(i32)), k: t/Y) -> i32\n    t is owner\n    return put(x)\n", true)] // an argument below a reference
    [InlineData("func f<t/Y>(k: t/Y) -> i32\n    t is owner\n    let n: i32 = 1\n    let o: Option<t/(i32)> = .Some(n)\n    return 1\n", true)] // a plain slot binds the layer, and its part meets V
    [InlineData(Keeps + "func steal<t/Z>(k: t/Z, p: ref/(t/(Pr{h})), y: ref/i32 during h.b) -> ref/i32 during h.b\n    t is owner\n    return go(p, y)\n", false)] // what the evidence of a conformance owes the caller: a Type below the layer owes its own conditions
    [InlineData(Keeps + "func steal<t/Z>(k: t/Z, p: ref/(t/(Pr{h})), y: ref/i32 during h.b) -> ref/i32 during h.b\n    t is owner\n    origin h.a outlives h.b\n    return go(p, y)\n", true)]
    [InlineData(Keeps + "func body<t/Z>(k: t/Z) -> i32\n    t is owner\n    var n: i32 = 1\n    var a: i32 = 2\n    let m = n@ref\n    let p: t/(Pr) = Pr.init(a@ref, m)\n    let r = go(p@ref, m)\n    a = 5\n    return r@follow\n", false)] // and the Loans that a result keeps by it
    [InlineData(Keeps + "func body<t/Z>(k: t/Z) -> i32\n    t is owner\n    var n: i32 = 1\n    var a: i32 = 2\n    let m = n@ref\n    let p: t/(Pr) = Pr.init(a@ref, m)\n    let r = go(p@ref, m)\n    a = 5\n    return 1\n", true)]
    [InlineData(Sum + "func f<t/Z>(k: t/Z, v: ref/CG<t/(ref/i32 during s)>, n: ref/i32 during c) -> ref/i32 during s\n    t is owner\n    return v + (n, 2)\n", false)] // an operator's operand: the relation of n's Origin is owed, for the flat argument too (Q-1589)
    [InlineData(Sum + "func f<t/Z>(k: t/Z, v: ref/CG<t/(ref/i32 during s)>, n: ref/i32 during c) -> ref/i32 during s\n    t is owner\n    origin c outlives s\n    return v + (n, 2)\n", true)]
    [InlineData("func rd(x: ref/i32) -> i32 => x@follow\nfunc keep(x: ref/i32 during p) -> ref/i32 during p => x\nstruct Mo<F, X, R>\n    F is Callable<(X) -> R>\n    X is Copy\n    R is Copy\n    public let f: F\n    public let x: Option<X>\n    public let r: Option<R>\n    public init(f: F, x: Option<X>, r: Option<R>)\n        self.f = f@move\n        self.x = x\n        self.r = r\n    public func run(self: ref/Self, x: X) -> R => self.f(x)\nfunc body<t/Z>(k: t/Z) -> i32\n    t is owner\n    var n: i32 = 1\n    var a: i32 = 2\n    let p = n@ref\n    let h: (t/(ref/i32 during p)) -> t/(ref/i32 during p) = keep\n    let e: Option<t/(ref/i32 during p)> = .Some(p)\n    let v = Mo.init(h@move, e, e)\n    let r = v.run(a@ref)\n    let z = rd(r)\n    a = 5\n    return z\n", false)] // a limit stays the limit: a call's relation walk publishes no pair, so the record reads the two in one form (RecordMismatch)
    public void AnOwnerLayerMeetsTypesAsItsTarget(string source, bool valid)
    {
        var target = source.Replace(")@", ")", StringComparison.Ordinal).Replace("t/(", "(", StringComparison.Ordinal).Replace("u/(", "(", StringComparison.Ordinal).Replace("-> u/i32\n", "-> i32\n", StringComparison.Ordinal);
        Assert.NotEqual(source, target);
        var records = DiagnosticCorpus.RecordProfile(target + Main, "Application");
        Assert.Equal(valid, records == "clean");
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(source.Replace(")@", ") during b", StringComparison.Ordinal) + Main, "Application"));
    }

    // SPEC 9.1: a Signature keeps every Semantics layer as written, and no Constraint or instantiation simplifies one: an owner layer
    // distinguishes two declarations of one scope, two requirements and a requirement from an implementation, and a clause on its binder
    // does not. SPEC 8.6.3: the layer of a Type's own pair is substituted before identification, on both sides.
    [Theory]
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\nstruct F\n    public init() => ()\n    public func g<t/Y>(x: Cell<t/i32>, k: t/Y) -> i32\n        t is owner\n        return 1\n    public func g<u/Z>(x: Cell<u/i32>, k: u/Z) -> i32\n        u is owner or ref\n        return 1\n", false)] // 7.5: they differ in Constraints alone
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\nstruct F\n    public init() => ()\n    public func g<t/Y>(x: Cell<t/i32>, k: t/Y) -> i32\n        t is owner\n        return 1\n    public func g<u/Z>(x: Cell<i32>, k: u/Z) -> i32\n        u is owner\n        return 1\n", true)] // 9.1: every Semantics layer is kept
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract C\n    func r<t/Y>(self: ref/Self, a: Cell<t/i32>, k: t/Y) -> i32\n        t is owner\n    func r<u/Z>(self: ref/Self, b: Cell<i32>, k: u/Z) -> i32\n        u is owner\n", true)]
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract C<t/Y>\n    t is owner\n    func r(self: ref/Self, a: Cell<t/i32>) -> i32\n    func r(self: ref/Self, b: Cell<i32>) -> i32\n", true)] // the Contract's own clause simplifies none
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract P\n    func r<t/Y>(self: ref/Self, a: Cell<t/i32>, k: t/Y) -> i32\n        t is owner\ncontract C: P\n    func r<u/Z>(self: ref/Self, b: Cell<u/i32>, k: u/Z) -> i32\n        u is owner or ref\n", false)] // 8.4.3: an inherited requirement
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract P\n    func r<t/Y>(self: ref/Self, a: Cell<t/i32>, k: t/Y) -> i32\n        t is owner\ncontract C: P\n    func r<u/Z>(self: ref/Self, b: Cell<i32>, k: u/Z) -> i32\n        u is owner\n", true)]
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract C\n    func r<t/Y>(self: ref/Self, x: Cell<t/i32>, k: t/Y) -> i32\n        t is owner\nstruct S\n    Self is C\n    public init() => ()\n    public func r<u/Z>(self: ref/Self, x: Cell<i32>, k: u/Z) -> i32\n        u is owner\n        return 1\n", false)] // 8.6.3: no implementation has the layer
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract C\n    func r<t/Y>(self: ref/Self, x: Cell<t/i32>, k: t/Y) -> i32\n        t is owner\nstruct S\n    Self is C\n    public init() => ()\n    public func r<u/Z>(self: ref/Self, x: Cell<u/i32 during c>, k: u/Z) -> i32\n        u is owner or ref\n        return 1\n", true)]
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract Peek<s/T>\n    s is owner\ncontract C<t/Y, X>\n    X is Peek<t/Y>\n    func r(self: ref/Self, a: Cell<t/i32>) -> i32\n    func r(self: ref/Self, b: Cell<i32>) -> i32\n", true)] // 8.3.2: nor does a supply
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract Peek<s/T>\n    s is owner\ncontract C<t/Y, X>\n    X is Peek<t/Y>\n    func r(self: ref/Self, a: Cell<t/i32>) -> i32\n    func r(self: ref/Self, b: Cell<t/i32>) -> i32\n", false)]
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract P<s/Y>\n    s is owner\n    func r(self: ref/Self, a: Cell<s/i32>) -> i32\ncontract C<t/Z>: P<t/Z>\n    t is owner\n    func r(self: ref/Self, b: Cell<i32>) -> i32\n", true)] // 8.4.3: the parent's layer is the pair's that the reference names
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract P<s/Y>\n    s is owner\n    func r(self: ref/Self, a: Cell<s/i32>) -> i32\ncontract C<t/Z>: P<t/Z>\n    t is owner\n    func r(self: ref/Self, b: Cell<t/i32>) -> i32\n", false)]
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract P<s/Y>\n    s is owner\n    func r(self: ref/Self, a: Cell<s/i32>) -> i32\ncontract C: P<i32>\n    func r(self: ref/Self, b: Cell<i32>) -> i32\n", false)] // the reference binds s to owner
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract C\n    func m(self: ref/Self, x: Cell<i32>) -> i32\nstruct S<t/Y>\n    t is owner\n    Self is C\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func m(self: ref/Self, x: Cell<t/i32>) -> i32 => 1\n", true)] // 8.6.3: a Type's own pair is substituted before identification
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract C<A>\n    func m(self: ref/Self, x: A) -> i32\nstruct S<t/Y>\n    t is owner\n    Self is C<Cell<t/i32>>\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func m(self: ref/Self, x: Cell<t/i32>) -> i32 => 1\n", true)]
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract C\n    associate A\n    func m(self: ref/Self, x: Self.A) -> i32\nstruct S<t/Y>\n    t is owner\n    Self is C\n    associate A is Cell<t/i32>\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func m(self: ref/Self, x: Cell<t/i32>) -> i32 => 1\n", true)]
    [InlineData("struct Cell<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\ncontract C<s/Z>\n    s is owner\n    func m(self: ref/Self, x: Cell<s/i32>) -> i32\nstruct S<t/Y>\n    t is owner\n    Self is C<t/Y>\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func m(self: ref/Self, x: Cell<t/i32>) -> i32 => 1\n", true)]
    public void ASignatureKeepsAnOwnerLayer(string source, bool valid)
        => Assert.Equal(valid, DiagnosticCorpus.RecordProfile(source + Main, "Application") == "clean");

    private static string Records(string source)
        => string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + Main).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2))));

    private static Compilation Parse(string source)
        => CompilationTestHelper.ParseSuccess(source, "cases.kimi");

    private static FunctionKoto Function(Compilation c, string name)
        => Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => !x.IsAnonymous && x.Name == name);

    // The pair binder `t` of the declaration `name`.
    private static BindingSymbol Binder(Compilation c, string name)
        => Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<GenericParameterKoto>(), x => x.SemanticsParameter == "t" && x.SymbolOf()!.Scope.Owner.SymbolOf()!.Name == name).SymbolOf()!;

    private static string Describe(Compilation c) => string.Join("; ", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
