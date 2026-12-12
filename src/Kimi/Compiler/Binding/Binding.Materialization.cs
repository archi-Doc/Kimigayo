// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Materialization (SPEC 3.6, 10.2 row 2, 12.3.1, 14.9.2; PLAN G585, G924 rule B; the owner's O-201 (1) (a), (2) (a), O-333 R2 (a) and
// R6 (b)): the owner temporary that a value at a `ref/U` position is, materialized once and shared-borrowed.
// - Responsibility: the one rule of every position (an argument's fit, BindAndAdaptNode at any expected Type, the evidence walk, a value
//   call's solve) deciding whether a part at `ref/U` is such a temporary, and of which Type: U, the part's expected Type there
//   (ExpectedTypeOf).
// - Inputs: the part, the position's Type and the part's scope (a join's survey); the sources of a join its call classifies (ResultContext).
// - Outputs: Materialization, U, or null where the part is no such temporary; TemporaryBorrow, the Type of its one shared borrow.
// - Invariants: a value is an owner value of a literal form: a Tuple literal with elements, an array literal or fill, a mixed range or
//   a Dictionary literal (IsAggregateArgument), an untyped literal or a literal-only expression (12.3); or a value join, an unbound
//   selection, `do` or `loop` with such a source at any depth (its survey's OneValue) or one its call classifies (PartKind.Join) with
//   any owner value or waiting result (HoldsOwnerValue), whose value is its selected source's, every source fitted to U (one temporary at
//   the join's position; a temporary inside a source stays the source's, 14.2.1). A join of Places and references only is no value, and
//   one with a source to be erased at U, a common Function Type, is no such temporary: an erased value is not then borrowed (7.7.4). The
//   part is fitted to U as at an expected U, so a misfit is its own record at U; a call's fit tests it (FitLiteral, FitComposite). A
//   form that delivers its operand (a label, an expression body) passes the position to it. A call or a construction is no part of
//   this list: its own binding lowers its expected result at `ref/U` (SPEC 10.2.2 item 2, 10.8.1: TryCandidateCore by OwnerResult,
//   the one test of "no borrow value" for a result, SPEC 3.4.1; a Case construction, always an owner value, in the enum binder), and
//   the common adaptation's row 2 borrows its value.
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

    // The Type U of the owner temporary that `part` at `type` is (the contract above); null at any other Type or part.
    private BoundType? Materialization(Koto part, BoundType? type, BindingScope scope)
    {
        var core = KotoHelper.UnwrapParentheses(part);
        if (this.ExpectedTypeOf(type) is not { } referent || ReferenceEquals(referent, type) || DeliveredOperand(core) is not null)
        {
            return null;
        }

        return IsAggregateArgument(core) || IsUnfittedLiteral(core) || (ControlFlowExpression(core) is { } join &&
            (this.KindOf(core) == PartKind.Join ? this.HoldsOwnerValue(join, referent) == true : HirTables.TypeOf(core) is null && this.SurveyResult(join, scope).OneValue))
            ? referent : null;
    }

    // SPEC 14.9.2 step 3, 3.4.1: whether a part of a join its call classifies is an owner value, neither a Place nor a borrow value, or, for
    // a join, one of its sources other than Never is. One without a Type, which awaits its call or failed (23.1.2), counts as one. Null
    // where a source is itself to be erased at U (`referent`), a Function Item or concrete Closure, typed or waiting, at a common Function
    // Type (7.7.4): the join is then no temporary of U, and the source's own fit at `ref/U` refuses it.
    private bool? HoldsOwnerValue(Koto part, BoundType referent)
    {
        if (!DeliversResult(part) || !this.resultContexts.TryGetValue(part, out var context))
        {
            var type = HirTables.TypeOf(part);
            return (type is null ? referent.Kind == BoundTypeKind.Function && this.IsWaitingCallable(part) : IsErasure(type, referent)) ? null
                : type is null || (OwnerResult(type) && !this.IsPlace(part));
        }

        bool? holds = false;
        for (var i = 0; holds is not null && i < context.Sources.Count; i++)
        {
            if (DeliveredSource(context, i) is { } source)
            {
                holds = this.HoldsOwnerValue(PartCore(source), referent) is { } owner ? holds | owner : null;
            }
        }

        return holds;
    }
}
