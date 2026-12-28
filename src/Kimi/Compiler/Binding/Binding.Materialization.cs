// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Materialization (SPEC 3.6, 10.2 row 2, 12.3.1, 14.9.2; PLAN G585, G924 rule B; the owner's O-201 (1) (a), (2) (a), O-333 R2 (a) and
// R6 (b)): the owner temporary that a value at a `ref/U` position is, materialized once and shared-borrowed.
// - Responsibility: the one rule of every position (an argument's fit, BindAndAdaptNode at any expected Type, the evidence walk, a value
//   call's solve) deciding whether a part at `ref/U` is such a temporary, and of which Type: U, the part's expected Type there
//   (ExpectedTypeOf).
// - Inputs: the part, the position's Type and the part's scope (a join's survey); the sources of a join its call classifies (ResultContext).
// - Outputs: Materialization, U, or null where the part is no such temporary; TemporaryBorrow, the Type of its one shared borrow;
//   HoldsOwnerValue, whether a part is or holds an owner value (SPEC 3.4.1), which ThroughSources, TargetAt, WaitedTypeAt, a join argument's
//   class (FitComposite) and the borrow of an owned handle (IsOwnerValue) read;
//   BorrowsOneValue, whether an owner value at a Type is such a temporary, also of a candidate's class (CheckedClass); TargetAt, the
//   Type a join at a `ref/U` or `objref/U` is decided at (BeginResult, DecideWaiting) and its sources are fitted at (FitsJoin);
//   WaitedTypeAt, the Type of a waiting source where that is none (BindWaited, FitsPosition); OneValueAt, whether it is one value there,
//   which TargetAt reads for a declared position and DecideResult for the Target Result Type that a join found itself; ValuePosition, the
//   position of such a join, a nested one's its outer join's (BeginResult, DecideWaiting).
// - Invariants: a value is an owner value of a literal form: a Tuple literal with elements, an array literal or fill, a mixed range or
//   a Dictionary literal (IsAggregateArgument), an untyped literal, a literal-only expression (12.3) or an operation whose operands all
//   wait (BindOperands: they take U, whose value is its own; 12.3.1); or a value join, an unbound
//   selection, `do` or `loop` with such a source at any depth (its survey's OneValue) or one its call classifies (PartKind.Join) that is one
//   value at its position (OneValueAt), whose value is its selected source's, every source fitted to U (one temporary at the
//   join's position; a temporary inside a source stays the source's, 14.2.1). At U a common Function Type, a join is
//   none where a source is itself to be erased (HoldsErasedSource): an erased value is not then borrowed (7.7.4). A join of Places and
//   borrow values only is no value: each source is fitted at the position's Type (FitsJoin), a typed join's as one its call classifies
//   (ThroughSources). The part is fitted to U as at an expected U, so a misfit is its own
//   record at U; a call's fit tests it (FitLiteral, FitComposite). A form that delivers its operand (a label, an expression body) passes
//   the position to it. A call or a construction is no part of this list: its own binding lowers its expected result at `ref/U` (SPEC
//   10.2.2 item 2, 10.8.1: TryCandidateCore by OwnerResult, the one test of "no borrow value" for a result, SPEC 3.4.1; a Case
//   construction, always an owner value, in the enum binder), and the common adaptation's row 2 borrows its value.
// - Prohibitions: no fit, binding or record here; no second copy of the form list.
public sealed partial class Binding
{
    // SPEC 3.4.1, 10.2.2 item 2: whether a result of this Type is an owner value, no borrow value: its outer Semantics is not `ref`,
    // `uniq`, `objref` or `objuniq`, nor a pair binder's, which may be one (a pair layer in each representation, IsPairLayer: SPEC 10.3
    // step 2's "nor a Semantics parameter"). An owned handle and `raw/T` are owner values.
    private static bool OwnerResult(BoundType result)
        => !result.IsPairLayer && (result is not { Kind: BoundTypeKind.Semantics } || !(IsBorrow(result.Semantics) || result.Semantics == SemanticsKind.Parameter));

    // SPEC 10.2 row 2, 3.6, 14.9.2 step 3: the shared borrow of the owner temporary of `temporary` (U) that `part` is, at the part's own
    // Place Origin (the temporary lives for its position, never extended): the adapted Type of the argument operation that borrows it,
    // a literal's (FitLiteral) or an aggregate's or a value join's (FitComposite), which the selected call's fit relates to its
    // parameter (JudgeCallFit) and HIR publishes as the Borrow.
    private BoundType TemporaryBorrow(Koto part, BoundType temporary)
        => this.types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Ref, [temporary], origin: this.PlaceOrigin(part));

    // SPEC 10.2 row 2: the Type U of the owner temporary that a value at `type` is, U at `ref/U` where U is no borrow value
    // (ExpectedTypeOf); null at any other Type.
    private BoundType? TemporaryAt(BoundType? type) => this.ExpectedTypeOf(type) is { } referent && !ReferenceEquals(referent, type) ? referent : null;

    // The Type U of the owner temporary that `part` at `type` is (the contract above); null at any other Type or part.
    private BoundType? Materialization(Koto part, BoundType? type, BindingScope scope)
    {
        var core = KotoHelper.UnwrapParentheses(part);
        var position = type is null ? null : this.BelowOwnerLayers(type, scope);
        if (this.TemporaryAt(position) is not { } referent || DeliveredOperand(core) is not null)
        {
            return null;
        }

        // The survey (SurveyResult) decides a join with a literal source before it binds, beside TargetAt, which decides a declared one after.
        // Only an argument's join that its call does not classify needs it (`read(do => 3)`): it goes once each is PartKind.Join.
        return IsAggregateArgument(core) || IsUnfittedLiteral(core) || (IsOperation(core) && this.IsCheckedCall(core)) || (ControlFlowExpression(core) is { } join &&
            (this.KindOf(core) == PartKind.Join ? this.OneValueAt(join, position!) : HirTables.TypeOf(core) is null && this.SurveyResult(join, scope).OneValue))
            ? this.BelowOwnerLayers(referent, scope) : null;
    }

    // SPEC 14.9.2 step 3, 3.4.1: whether a part at `position` is or, for a join, holds among its sources other than Never at any depth an
    // owner value (neither a Place nor a borrow value, OwnerResult; of a part that waits, a literal form, a callable, or what its own check at
    // the position returns: CheckedAt; an omitted operand and a structural end, which have no node, are Unit: 14.9.1): such a join is one value; one of Places
    // and borrow values only is none.
    private bool HoldsOwnerValue(Koto part, BoundType position)
    {
        if (!DeliversResult(part) || !this.resultContexts.TryGetValue(part, out var context))
        {
            return HirTables.TypeOf(part) is { } type ? !this.IsBarePlace(part) && OwnerResult(type)
                : IsAggregateArgument(part) || IsUnfittedLiteral(part) || this.IsWaitingCallable(part) ||
                    (this.KindOf(part) is var kind and (PartKind.Call or PartKind.Case) && this.CheckedAt(part, kind, position, this.ConstraintScope(part)).OwnsResult == true);
        }

        var holds = false;
        for (var i = 0; !holds && i < context.Sources.Count; i++)
        {
            holds = DeliveredSource(context, i) is { } source ? this.HoldsOwnerValue(PartCore(source), position) : context.SourceNodes[i] is null && context.Sources[i] is not null;
        }

        return holds;
    }

    // SPEC 14.9.2 step 3, 10.2: whether a join at this Type is decided over its sources: a `ref/U` where an owner value is a temporary
    // (TemporaryAt), or an `objref/U`.
    private bool BorrowsOneValue(BoundType? position) => position is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.ObjRef } || this.TemporaryAt(position) is not null;

    // SPEC 14.9.2 step 3: the position at which a join may be one value (BorrowsOneValue): of the Type it is bound at, or, bound at none, of the
    // join it is a source of ("directly or through a nested selection, `do` or `loop`"), declared or found; null for any other.
    private BoundType? ValuePosition(Koto join, BoundType? expected)
    {
        var position = expected ?? (this.PositionTarget(join, out _) is { } outer && this.resultContexts.TryGetValue(outer, out var above) ? above.Position : null);
        return DeliversResult(join) && this.BorrowsOneValue(position) ? position : null;
    }

    // SPEC 14.9.2 step 3, 10.2: the Target Result Type a join takes at its position, once its sources that need no Type are bound: where it
    // borrows one value (BorrowsOneValue), a source is an owner value and none is itself erased at U (HoldsErasedSource), U, at `objref/U` none
    // (its sources' common Type, step 2), whose one value the common adaptation then borrows (BindAndAdaptNode); else the position's Type,
    // source by source.
    private BoundType? TargetAt(Koto join, BoundType? position)
        => position is not null && this.OneValueAt(join, position) ? this.TemporaryAt(position) : position;

    // SPEC 14.9.2 step 3, 10.2: whether a join is one value of a position of this Type: a source is an owner value, and none is itself
    // erased at U. The position is a declared one (TargetAt) or the Target Result Type that step 2 found (DecideResult).
    private bool OneValueAt(Koto join, BoundType position)
        => this.BorrowsOneValue(position) && DeliversResult(join) && this.HoldsOwnerValue(join, position) &&
            (this.TemporaryAt(position) is not { } referent || !this.HoldsErasedSource(join, referent));

    // SPEC 14.9.2 steps 2 and 3, 3.5: the Type at which a waiting source of a join without a Target Result Type is checked by a candidate's fit
    // (FitsPosition) and bound (BindWaited): `typed`, the common Type of the typed ones, or without one the Type that the sources take alone
    // (step 3, PlaceAlone). None where there is none, and where the source is taken by bare acquisition beside a borrow value of that Type:
    // an owner value of a join that `position`, an `objref/U`, borrows as one value, whose sources have a common Type of their own. One
    // whose consumer has an operation of its own on it has no position (DecideResult).
    private BoundType? WaitedTypeAt(Koto source, BoundType? position, BoundType? typed)
        => position is not null && this.BorrowsOneValue(typed) && this.HoldsOwnerValue(PartCore(source), typed!) ? null : typed;

    // SPEC 14.9.2 step 3, 7.7.4: whether a part of a join, one its call classifies or a declared one (TargetAt), is to be erased at U
    // (`referent`), a common Function Type: a Function Item or concrete Closure, typed or still waiting for its call, or, for a join, whether
    // one of its sources other than Never is.
    private bool HoldsErasedSource(Koto part, BoundType referent)
    {
        if (!DeliversResult(part) || !this.resultContexts.TryGetValue(part, out var context))
        {
            return HirTables.TypeOf(part) is { } type ? IsErasure(type, referent) : referent.Kind == BoundTypeKind.Function && this.IsWaitingCallable(part);
        }

        var holds = false;
        for (var i = 0; !holds && i < context.Sources.Count; i++)
        {
            holds = DeliveredSource(context, i) is { } source && this.HoldsErasedSource(PartCore(source), referent);
        }

        return holds;
    }
}
