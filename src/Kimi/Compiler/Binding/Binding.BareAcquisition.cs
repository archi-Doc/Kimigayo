// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Bare acquisition (SPEC 3.5, 3.5.1, 10.2, 14.2.2): a position without a fixed expected Type acquires its operand by bare acquisition.
// - Responsibility: the positions that do (IsBareAcquisitionPosition, a discarded node among them: Discards) and the Reborrow of a Place
//   storing an exclusive reference there, recorded as the node's one adaptation, exactly as an annotation of the same complete Type would
//   record it: at once (StoredReborrow), or, at a position whose Type is decided later (AtClassifiedPosition), where the Place is only
//   named (BareType), once its decider keeps the reference (RefusesReborrow); the Reborrow by the Place's per-case plan, a pair layer's
//   included, is ReborrowedType's, which a nested capture entry and G721's interim row read too (Binding.Captures).
// - Inputs: the node, its bound Type, its Place (IsBarePlace), its position and Discard Context (IsValueContext), the common
//   adaptation (ExpectedAdaptation), which names the Reborrow, and the reach of the Place (its containment walk under a case assignment).
// - Outputs: the recorded adaptation and its Type, the Reborrow's Type or the stored Type, none where the acquisition is refused (a
//   stored `uniq` or `objuniq` reached through a shared path, recorded at the Place when it is taken by ExpectedAdaptation, so H1
//   finds the node failed; R7-M95 E4a-4); the Type a named Place supplies, with no record; and ReborrowLimit (no one Type carries the
//   Reborrow: Possible by the Type and plan, Shortened by this reach), whose Shortened Reborrow at a selected input is that input's located
//   limit (BareReborrowLimit, read by JudgeSelectedInput); the bare entries of pair layers per Semantics case are Binding.PairCases'; how a
//   consumer takes each child is the Adjust rule's (Binding.Hir.Adjust.cs).
// - Invariants: a position with a fixed expected Type adapts by the common adaptation instead, and Reborrows a fitting Place that stores
//   an exclusive reference by the same predicate (StoresExclusiveReference). A named Place has one operation, its decided Type's: its
//   decider takes the Reborrow here or the value read by its late adaptation (Binding.ResultPropagation; a whole's part is bound again
//   with its whole), and none where no Type is decided for it. The plan is BareAcquisition's, evaluated again per owner
//   case, with no second plan; the reach is the one containment walk, run only where a layer is named; no warm allocation. A pair layer's
//   Reborrow Type is supplied by this rule alone, so a selected Reborrow that supplies one is this rule's, with no census of producers
//   (any other Reborrow supplies a reference: a method receiver's `uniq/Self`, an accessor receiver's acquired reference). An accessor's
//   value input is no selected-input point only while BindPropertyCall's Origin-bearing input limit stands (it passes a Value at the
//   input Type); the unit that lifts that limit routes the input through AdaptInput and JudgeSelectedInput.
// - Prohibitions: no consumer decides by its own position test whether a bare acquisition Reborrows; no family row (OuterOrigin has
//   none); no branch per form.
public sealed partial class Binding
{
    // How far ReborrowedType's limit holds: the Type and plan allow no one Type for the Reborrow (Possible), and this reach shortens the
    // target (Shortened).
    private enum ReborrowLimit : byte
    {
        None,
        Possible,
        Shortened,
    }

    // SPEC 3.5, 3.5.1, 10.2: the positions without a fixed expected Type that acquire any Place operand by bare acquisition, each
    // aggregate element separately: a Tuple's or array's element and a Dictionary literal's key and value (PLAN G256). Arguments,
    // assignment sources and results take their expected Type from the declaration and adapt there instead. A result source
    // (SPEC 14.9.1, 14.9.2) without a fixed Target Result Type is one: an anonymous function's expression body without a written or
    // expected result Type, a jump's operand, and a selection's or `do`'s body when its value is used (ResultTarget); the join's
    // common Type is chosen from the Types its sources supply here. A discarded node (Discards) is acquired as at a value position.
    private static bool IsBareAcquisitionPosition(Koto node)
    {
        var target = Grouped(node);
        return target.Parent switch
        {
            VariableKoto variable => ReferenceEquals(variable.InitializerKoto, target),
            TupleLiteralKoto or ArrayLiteralKoto or DictionaryLiteralKoto => true,
            FunctionKoto { IsAnonymous: true } function => ReferenceEquals(function.ExpressionBody, target),
            JumpKoto jump => ReferenceEquals(jump.Expression, target),
            _ => Discards(target) || (ResultTarget(target) is IfKoto or MatchKoto or BlockExpressionKoto && IsValueContext(target)),
        };
    }

    // SPEC 14.2.2, 14.2.4: whether a container or an explicit discard discards the value of `target`, the node it takes (Grouped): an
    // explicit discard's operand, or a node in Discard Context (a standalone expression, an indented body's direct expression, a
    // discarding single-item body). IsBareAcquisitionPosition and the HIR publisher's discarded Type (PlanRow.DiscardedType) read it.
    private static bool Discards(Koto target)
        => target.Parent is DiscardKoto discard ? ReferenceEquals(discard.Operand, target) : !IsValueContext(target);

    // The outermost group around `node`, the node its consumer takes (DECISIONS R4-M145): IsBareAcquisitionPosition, ClosureEffects'
    // TakenByCase and the HIR publisher's discard rows read this one rule.
    private static Koto Grouped(Koto node)
    {
        while (IsGroup(node.Parent))
        {
            node = node.Parent!;
        }

        return node;
    }

    // Whether a node passes its operand to its consumer as it is: parentheses, and a label, which wraps only a control-flow construct
    // (SPEC 14.4; the parser's label rule), never a Place. HirOp.Group is wider: an identity or transfer conversion, which acquires its
    // operand, is no such group.
    private static bool IsGroup(Koto? node) => node is ParenthesizedKoto or LabeledKoto;

    // SPEC 3.5.1: a stored `uniq/T` or `objuniq/T`, the bare Reborrow rule's first row (ReborrowedType), whose shape StoresExclusiveReference
    // reads: one definition.
    private static bool StoresConcreteExclusive(BoundType stored)
        => stored is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Uniq or SemanticsKind.ObjUniq, Components.Count: 1 };

    // SPEC 3.5.1, 10.2.2, 8.14: whether a node is a bare Place whose bare acquisition may Reborrow in its own Semantics, at a bare
    // acquisition position (StoredReborrow) and at a fixed expected Type it fits alike: one storing `uniq/T` or `objuniq/T`, or a pair layer
    // of any form (TryAdaptationSelector), whose per-case plan the adaptation reads once (ReborrowedType). The Type is tested before the
    // Place: every bound node asks, and few store either.
    private bool StoresExclusiveReference(in ArgumentPart node, BoundType actual)
        => (StoresConcreteExclusive(actual) || TryAdaptationSelector(actual, out _)) && ErasedFunctionType(node) is null && this.IsBarePlace(node);

    // SPEC 15.6.3, 15.8.2, 8.15.2: the meet of the safe borrow layers that reach a Place under a case assignment (the cases its walk's pair
    // steps read; empty for every case), `static` when none (the one containment walk, ρ for a root reached in a Closure body included), for
    // the Reborrow of an exclusive reference that the Place stores.
    private BoundOrigin ReachOf(Koto place, ReadOnlySpan<PairCase> cases)
        => this.ContainedOrigin(place, new() { Use = PlaceUse.Exclusive, Met = BoundOrigin.Static, Dereferenced = true, Cases = cases }) ?? BoundOrigin.Static;

    // SPEC 3.5.1, 8.14, 8.15.2, 7.7.2, 8.1.2, 15.6.3 (DECISIONS BU-27 and its G254b amendment): the Type of the same-Semantics Reborrow that
    // a bare acquisition of a Place storing `stored` makes by its per-case plan under `cases` (empty at the Place; inside, the owner cases of
    // the pair layers above), null where it names none (no Reborrow, an incomplete plan, a family). Each layer it Reborrows has its Origin
    // met with the reach (Shortened): `reach`, a nested capture entry's enclosing receiver (EnvironmentContainment) in every case, else the
    // layers that reach the Place `node` under `cases` (ReachOf; the merged walk would meet slots only a Copy case has):
    // - a stored `uniq/T` or `objuniq/T` whose plan Reborrows (the caller's BareAcquire): its Origin;
    // - a pair layer whose plan (BareAcquisition) Reborrows the layer itself in an exclusive admitted case: its outer-Origin slot; and where
    //   its owner case's target, one not the pair's own (AppliesToOther), Reborrows, that target replaced by its own Reborrow Type under
    //   `cases` extended by the owner case (BareAcquisition's recursion, in nested scratch); the stored Type where nothing is shortened;
    // - the limit: an owner case Reborrowing its target under a binder that also admits an invariant Semantics (InvariantAdmitted, SPEC
    //   15.3.5), whose case keeps that target exactly, so no one Type carries the Reborrow once a reach shortens the target: `limit` is
    //   Possible whatever the reach (a fact of the Type and plan, which G721's row (1) reads: Binding.Captures) and Shortened where this
    //   reach shortens the target, which is then not replaced (the Type with the layer's own Reborrow, so every case's verdict but the
    //   owner case's stands), the selected input's located limit (BareReborrowLimit). Interim: its removal condition is a per-case
    //   Reborrow Type (PLAN G254c).
    // A family names no layer (OuterOrigin has no family row; PLAN G254's family limit).
    private BoundType? ReborrowedType(BoundType stored, Koto node, BoundOrigin? reach, ReadOnlySpan<PairCase> cases, out ReborrowLimit limit)
    {
        limit = ReborrowLimit.None;
        if (StoresConcreteExclusive(stored))
        {
            return this.Shortened(stored, stored.Origin!, reach ?? this.ReachOf(node, cases));
        }

        if (!TryAdaptationSelector(stored, out _))
        {
            return null;
        }

        var mask = PairCase.Cases(cases, stored.Symbol!, SemanticsMask.All);
        if ((this.BareAcquisition(stored, node, cases, out var reborrow) & mask) != SemanticsMask.None || (reborrow & mask) == SemanticsMask.None)
        {
            return null;
        }

        var result = (reborrow & mask & (SemanticsMask.Uniq | SemanticsMask.ObjUniq)) != 0 && this.OuterOrigin(stored) is { } slot
            ? this.Shortened(stored, slot, reach ?? this.ReachOf(node, cases)) : null;
        if ((reborrow & mask & SemanticsMask.Owner) == 0 || stored.Kind != BoundTypeKind.SemanticsApplication)
        {
            return result; // The original `s/T` and a family name no target.
        }

        if (!this.AppliesToOther(stored, this.ConstraintScope(node)))
        {
            return result ?? stored; // The whole `W`, an owner Type in its owner case (8.1.1): no layer of it is Reborrowed there.
        }

        var target = stored.Components[0];
        this.termWalks++; // One owner-case level of the rule (TermWalkWork).

        var scratch = this.caseScratch.Rent(cases.Length + 1);
        BoundType? inner;
        try
        {
            var extended = scratch.AsSpan(0, cases.Length + 1);
            cases.CopyTo(extended);
            extended[^1] = new(stored.Symbol!, SemanticsKind.Owner);
            inner = this.ReborrowedType(target, node, reach, extended, out limit);
        }
        finally
        {
            this.caseScratch.Return(scratch, clearArray: true);
        }

        var outer = result ?? stored;
        var invariant = inner is not null && PairCase.Of(cases, stored.Symbol!) is null && this.InvariantAdmitted(stored, node, default);
        if (inner is null || ReferenceEquals(inner, target))
        {
            limit = invariant && limit == ReborrowLimit.None ? ReborrowLimit.Possible : limit;
            return inner is null ? result : outer;
        }

        limit = invariant ? ReborrowLimit.Shortened : limit;
        return invariant ? outer : this.types.Rebuild(outer, [inner], outer.Origin, (BoundOrigin[])outer.OriginArguments);
    }

    // SPEC 23.1.1, 8.15.2 (PLAN G254c): whether `supplied`, the Type a selected Reborrow of `place` supplies, is the bare Reborrow rule's
    // whose reach shortens an owner case's target beside an invariant case (ReborrowedType's Shortened limit), asked on `read`, the Type
    // the operation adapted, contracted as AdaptInput contracts it. Only this rule supplies a pair layer's Reborrow; any other Reborrow (a
    // receiver's, SPEC 7.3; a concrete reference's; an object view's) supplies a reference or nothing, so it never is. A stored `uniq/T`
    // or `objuniq/T` supplies a reference and never limits.
    private bool BareReborrowLimit(Koto place, BoundType? read, BoundType? supplied)
    {
        if (supplied is null || read is null || !TryAdaptationSelector(supplied, out _) || !this.AppliesToOther(read, this.ConstraintScope(place)))
        {
            return false;
        }

        _ = this.ReborrowedType(this.ContractType(read, this.ConstraintScope(place)), place, null, [], out var limit);
        return limit == ReborrowLimit.Shortened;
    }

    // A Reborrowed layer's Origin met with `reach`, as each case's Reborrow of its concrete reference is. A pair slot exists only in the
    // borrow cases (PairSlotCondition), and a case that Copies keeps the met slot, which no verdict of it needs longer (SPEC 8.15.2). The
    // stored Type itself when `reach` shortens nothing (the original `s/T` states its `o` implicitly, OuterOrigin).
    private BoundType Shortened(BoundType stored, BoundOrigin layer, BoundOrigin reach)
        => this.Meet(layer, reach) is var met && ReferenceEquals(met, layer) ? stored : this.WithOrigins(stored, met, (BoundOrigin[])stored.OriginArguments);

    // SPEC 3.5.1, 10.2: whether the bare acquisition of a node storing `stored` may Reborrow it: a Place storing an exclusive reference at a
    // position without a fixed expected Type.
    private bool ReborrowsBare(Koto node, [NotNullWhen(true)] BoundType? stored)
        => stored is not null && this.StoresExclusiveReference(node, stored) && IsBareAcquisitionPosition(node);

    // SPEC 3.5.1: the bare acquisition of a Place storing an exclusive reference Reborrows it in its own Semantics, exactly as an
    // annotation of the same complete Type would. Returns the Type the node delivers: the Reborrow's, none where its acquisition is
    // refused (recorded at the Place), or its own where it is acquired otherwise. SPEC 10.2, 14.9.2 steps 2-3: at a position whose Type is
    // decided later (AtClassifiedPosition) the Place's one operation is its decided Type's, so it is only named (BareType); a Place that is
    // an operand has its own Type (SPEC 13.4).
    private BoundType? StoredReborrow(Koto node, BoundType? actual)
        => this.ReborrowsBare(node, actual) && (this.IsAskedOperand(node) || !this.AtClassifiedPosition(node)) ? this.ExpectedAdaptation(node, actual, actual, this.ConstraintScope(node)) : this.BareType(node, actual);

    // SPEC 14.9.2 step 2 (DECISIONS BU-27): the Type a node storing `stored` supplies before its operation is taken, with nothing recorded:
    // an erased node's Function Type, the Reborrow's (its stored Type where that is refused), which a join's common Type takes from each
    // such source, else the stored Type.
    private BoundType? BareType(Koto node, BoundType? stored)
        => this.ReborrowsBare(node, stored) ? this.ExpectedAdaptation(node, stored, stored, this.ConstraintScope(node), recordPair: false) : HirTables.ErasedType(node) ?? stored;

    // SPEC 3.5.1, 10.2.2, 14.9.2 step 3: a named source at the Type decided for its position: where that Type keeps the exclusive reference
    // its Place stores, the Reborrow is taken now. True where it is refused, the Place's own record, on which the forms that deliver it rest.
    private bool RefusesReborrow(Koto source, BoundType type)
    {
        var place = PartCore(source);
        if (HirTables.TypeOf(place) is not { } stored || !this.ReborrowsBare(place, stored) || this.adaptations.ContainsKey(place) ||
            !this.SameStructuralPart(stored, type) || this.ExpectedAdaptation(place, stored, stored, this.ConstraintScope(place)) is not null)
        {
            return false;
        }

        this.RestOnFailedCore(source);
        return true;
    }
}
