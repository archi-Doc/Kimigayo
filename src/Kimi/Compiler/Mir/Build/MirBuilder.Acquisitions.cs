// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

// Acquisitions (SPEC 3.5, 10.2, 13.5.6, 15.1.5): a node's Place formed and taken (Formed; a take by case, Take, MirBuilder.Cases.cs), a
// Place as its consumer's acquisition and adaptation take it (Acquire), by the pair layer's case (ByCase), and the one borrow rule (Ref,
// Lent), each formed in a temp or the place given (Temporary, Borrow); a Place in an Opaque temp is lent by none (Unlent; DECISIONS R4-M149).
internal sealed partial class MirBuilder
{
    // The body's Opaque temps (DECISIONS R4-M149): the temps the builder holds an Opaque value in for a consumer, the derived value of a
    // node Binding rejected (Value) and an unsupported or derived form's value (Unsupported); a place a consumer gave is none.
    private readonly HashSet<int> opaqueTemps = [];

    // A3 E13 (4): how a call's input is acquired (OperandAt decides it once): not a reserving input, reserved where it is acquired only
    // (a pair layer exclusive by case, with no preparation path; MirCases.Reserves), or a prepared input, which reserves (Reserved).
    private enum InputTake : byte
    {
        None,
        ByCase,
        Prepared,
    }

    // SPEC 3.5, 4.7.4: a take of a node, its Place formed (a temporary's value held, Value) and taken as Acquire takes it, into the place
    // given where the acquisition forms its value there: a take formed again reads the nodes an expansion located (Located), so its
    // Place's receivers and keys are evaluated once, and acquires into the place its first forming gave.
    private MirOperand Formed(Koto node, HirAdjust adjust, BoundType? expected, InputTake take, MirPlace? into)
    {
        var input = take == InputTake.Prepared;
        var place = adjust.Acquire == HirAcquire.Temporary ? this.Value(node, input: input) : this.Place(node, input);
        return this.Acquire(adjust, place, expected, take != InputTake.None, node, into);
    }

    // A Place as an acquisition and an adaptation take it: Copied, moved, acquired by its pair layer's case (ByCase; a PairAcquire is the
    // whole rvalue of an Assign to the local given or a temp) or, a stored exclusive reference, Reborrowed in its own mode (SPEC 15.1.5).
    // SPEC 10.2: adapted, the Scalar its reference layers end in, Copied; a Closure or
    // function item erased to its Function Type; else a reference, of the expected Type or the one its mode forms, to the Place itself (a
    // shared or exclusive borrow), to the referent its layers reach (ReferenceRead), to an object handle's payload or to the base the
    // expected Type names. An implicit exclusive borrow of a call's input is two-phase: reserved here, activated at the Call (SPEC 15.6.7).
    // SPEC 3.8, 14.10.3 (DECISIONS R4-M62, R5-M38, R4-M175): any acquisition takes the Never value as it is, which fits any operand
    // position; a named Place of Type Never that a Never form acquires with no adaptation, a Copy or a Move, is acquired so into a fresh
    // Never temp and gives that Never value, so whatever takes it places nothing, and the read does not complete (SPEC 14.9.3): its
    // block ends there, and what follows is built where only the checks reach (NeverRead); an adapted one (a borrow), or one a node that
    // is no Never form acquires (a Pattern binding, a capture), is built as Binding publishes it.
    private MirOperand Acquire(HirAdjust adjust, MirPlace place, BoundType? expected, bool input, Koto node, MirPlace? into = null)
    {
        if (this.IsNeverValue(place))
        {
            return MirOperand.Move(place);
        }

        if (adjust.Adaptation != HirAdaptation.None || !IsNeverForm(node) || !this.IsNever(place))
        {
            return this.Acquired(adjust, place, expected, input, node, into);
        }

        return this.NeverRead(adjust, place, expected, input, node);
    }

    // SPEC 3.8, 14.9.3 (DECISIONS R4-M62, R4-M175): a read of a named Place of Type Never, a Copy or a Move with no adaptation, into a
    // fresh Never temp, which gives that Never value: whatever takes it places nothing, and the read does not complete, so its block
    // ends there and what follows is built where only the checks reach (Diverge). A Never form's acquisition (Acquire) and a try's
    // error read (MirBuilder.Try: no node of its own is a Never form) take it.
    private MirOperand NeverRead(HirAdjust adjust, MirPlace place, BoundType? expected, bool input, Koto node)
    {
        var value = this.Hold(BoundType.Never, node);
        var acquired = this.body.AddOperand(this.Acquired(adjust, place, expected, input, node));
        this.body.Push(this.current, MirStatement.Assign(value, MirRvalue.Use(acquired), this.Info(node)));
        this.Diverge(node);
        return MirOperand.Move(this.Made(value));
    }

    // A Place other than the Never value as an acquisition and an adaptation take it (Acquire).
    private MirOperand Acquired(HirAdjust adjust, MirPlace place, BoundType? expected, bool input, Koto node, MirPlace? into = null)
    {
        var adaptation = adjust.Adaptation;
        var type = this.body.TypeOf(place);
        var target = expected?.Components is [var referent] ? referent : null;
        switch (adaptation)
        {
            case HirAdaptation.None when adjust.Acquire == HirAcquire.ByCase:
                // SPEC 8.14, 15.6.3 (DECISIONS BU-27; PLAN G254): of the Type its consumer expects where that is the stored one but
                // for Origins (MirTypes.Agree; no identity premise, BU-72), Binding's name for the by-case Reborrow (its met slot), as
                // Reborrowed types a stored `uniq`'s; else of the stored Type, as a Copy-only plan or a consumer without one takes it.
                var named = expected is not null && MirTypes.Agree(compilation.Types, expected, type) ? expected : type;
                if (this.ByCase(place, named, input, node) is not { } formed)
                {
                    return MirOperand.Copy(place);
                }

                // A PairAcquire, a marked Use, goes only into the whole Place of a local; a Reborrow into any place of its Type.
                var destination = formed.Kind == MirRvalueKind.Use && into is not { Projection: 0, Root: >= 0 } ? null : into;
                return this.Temporary(named, formed, node, destination);
            case HirAdaptation.None:
                return adjust.Acquire switch
                {
                    HirAcquire.Reborrow => this.Reborrowed(place, type, expected, input, node, into),
                    HirAcquire.Copy => MirOperand.Copy(place),
                    _ => MirOperand.Move(place),
                };
            case HirAdaptation.ReferentRead:
                return MirOperand.Copy(this.FollowTo(place, expected));
            case HirAdaptation.Erasure: // SPEC 7.7.4: of the value its ordinary acquisition gives.
                var source = this.Acquire(adjust with { Adaptation = HirAdaptation.None }, place, null, input, node);
                return this.Temporary(
                    expected!,
                    MirRvalue.Cast(MirCastKind.Erasure, this.body.AddOperand(source), expected!) with { Proven = true },
                    node,
                    into);
            case HirAdaptation.ReferenceRead:
                place = this.FollowTo(place, target);
                break;
            case HirAdaptation.PayloadProjection: // The handle's or view's own layer: a Deref, or a pair layer's PairLayer (TyCtxt.Layer).
                place = this.FollowLayers(place, 1);
                break;
        }

        var reference = expected ?? this.Reference(adaptation == HirAdaptation.ExclusiveBorrow ? SemanticsKind.Uniq : SemanticsKind.Ref, place);
        return this.Temporary(reference, this.Ref(place, reference, input, node), node, into);
    }

    // SPEC 15.1.5, 15.6.3 (DECISIONS BU-27): a stored exclusive reference Reborrowed in its own mode, of the Type its consumer expects,
    // which is Binding's name for the Reborrow (a receiver's, an argument's or a payload's AdaptedType, a Subject's borrow, a destination's
    // Type) and a same-mode reference to the stored referent, which it names as the body's premises make it (SPEC 8.2.3: MirTypes.Agrees);
    // as Acquired types every other borrow by `expected`; of the stored Type where the consumer gives none, a delivery into a failed slot
    // (DECISIONS R7-M64: built, its fit unjudged; SPEC 23.1.2), as ByCase's. Any other expected Type is a broken contract:
    // InternalInvariant_Kd, the value a derived Opaque of the stored Type in an Opaque temp, whose site names only the Place's root, built
    // already (R5-M63, R5-M84).
    private MirOperand Reborrowed(MirPlace place, BoundType? stored, BoundType? expected, bool input, Koto node, MirPlace? into)
    {
        expected ??= stored;
        if (expected is not { Kind: BoundTypeKind.Semantics, Components: [var named] } || expected.Semantics != stored?.Semantics ||
            stored.Components is not [var referent] || !MirTypes.Agrees(compilation.Types, this.body, named, referent))
        {
            var temp = this.OpaqueTemp(stored, node);
            this.SiteUses(place);
            this.Invariant(node, temp, Completes(node));
            return MirOperand.Move(temp);
        }

        return this.Temporary(expected, this.Ref(place, expected, input, node), node, into);
    }

    // SPEC 8.14, 15.1.5: the rvalue a Place's acquisition by its pair layer's case forms where its Type decides the case: a PairAcquire
    // marked with the Reborrow its exclusive case makes (A3 E13 (4)) where the Type keeps a binder of the body, else a Reborrow of a Type
    // that is exclusive; none where the acquisition Copies the Place. Acquire and a default's copy (Inline) take it.
    private MirRvalue? ByCase(MirPlace place, BoundType? type, bool input, Koto node)
    {
        if (MirCases.Binder(this.body, type) is var binder and >= 0)
        {
            return this.Unlent(place, type) ??
                MirRvalue.Acquire(this.body.AddOperand(MirOperand.PairAcquire(binder, place)), input ? MirRefKind.TwoPhaseUniq : MirRefKind.Uniq);
        }

        return MirTypes.IsExclusive(type) ? this.Ref(place, type, input, node) : null;
    }

    // SPEC 13.5.6, 5.4: a reference of a Type to a Place, the one rule of every borrow: of the Place it lends (Lent), in its Type's mode
    // (MirTypes.RefKind; an exclusive reservation, a call's input or an update's destination, is two-phase); none of an Opaque temp.
    // SPEC 3.4.2, 6.4.5 (DECISIONS R7-M459): an object borrow lends the object, whichever view of it the reference is. A base view is the
    // borrow of the whole payload, upcast (SPEC 13.6.1), so its Loan covers the derived Fields that the view's holder reaches.
    private MirRvalue Ref(MirPlace place, BoundType? reference, bool input, Koto node)
    {
        if (this.Unlent(place, reference) is { } derived)
        {
            return derived;
        }

        var lent = this.Lent(place, reference, out var depth);
        if (depth == 0 || !reference!.IsObjectBorrow)
        {
            return MirRvalue.Ref(MirTypes.RefKind(reference, input), this.Base(lent, depth), reference);
        }

        var whole = compilation.Types.Reference(reference.Semantics, this.body.TypeOf(lent)!, reference.Origin);
        var borrowed = this.Temporary(whole, this.Ref(lent, whole, input, node), node);
        return MirRvalue.Cast(MirCastKind.Upcast, this.body.AddOperand(borrowed), reference) with { Proven = true };
    }

    // SPEC 13.6.5, 13.6.1: the object of a handle that a checked cast has tested, taken in the View it has there, as its Adjust acquires it, whose
    // View the Cast then changes: an upcast where the target is a base, else the View that the test proved.
    private MirOperand Tested(HirAdjust adjust, MirPlace handle, BoundType result, Koto node, MirPlace into)
    {
        if (this.IsNever(handle))
        {
            return this.Acquire(adjust, handle, result, input: false, node);
        }

        var view = this.body.TypeOf(handle)!.Components[0];
        var depth = MirTypes.BaseDepth(compilation.Types, this.body, view, result.Components[0]);
        var taken = this.Acquire(adjust, handle, compilation.Types.Reference(result.Semantics, view, result.Origin), input: false, node, depth == 0 ? into : null);
        if (depth == 0)
        {
            return taken;
        }

        var kind = depth > 0 ? MirCastKind.Upcast : MirCastKind.ObjectDowncast;
        return this.Temporary(result, MirRvalue.Cast(kind, this.body.AddOperand(taken), result) with { Proven = true }, node, into);
    }

    // SPEC 23.1.2, 3.6 (DECISIONS R4-M149): an Opaque temp is no storage, so an rvalue of a Type that would lend a Place in one (a Ref, a
    // pair-case acquisition, a case adaptation, a view's Storage) is its consumer's derived value instead (DerivedValue); null for a Place
    // in other storage.
    private MirRvalue? Unlent(MirPlace place, BoundType? type) => this.opaqueTemps.Contains(place.Root) ? this.DerivedValue(place, type) : null;

    // SPEC 13.5.6, 6.2.2: the Place a reference of a Type to a Place lends: the Place's layer whose Type is the reference's referent (an
    // object borrow's payload, a reborrow's referent), or the layer with a base that is (a base view; depth, its Base steps, else 0), as
    // the body's premises make it (MirTypes.Agrees).
    private MirPlace Lent(MirPlace place, BoundType? reference, out int depth)
    {
        var referent = reference?.Components is [var target] ? target : null;
        place = referent is null ? place : this.FollowTo(place, referent);
        depth = Math.Max(0, MirTypes.BaseDepth(compilation.Types, this.body, this.body.TypeOf(place), referent));
        return place;
    }

    // The base of a struct Place `depth` Base steps up, itself at none.
    private MirPlace Base(MirPlace place, int depth)
        => depth == 0 ? place : this.body.Project(compilation.Types, place, MirProjectionKind.Base, depth);

    // An rvalue in a new temp of its Type, or in the place given where that has its Type, moved.
    private MirOperand Temporary(BoundType? type, in MirRvalue rvalue, Koto node, MirPlace? into = null)
    {
        var temp = this.Temp(type, node, into);
        this.Set(temp, rvalue, node);
        return MirOperand.Move(temp);
    }

    // A borrow of a Place in a new temp of the reference a Semantics kind forms to it (uniq: exclusive; ref, objref: shared), moved: a
    // synthesized call's input, so an exclusive one is two-phase (SPEC 15.6.7).
    private MirOperand Borrow(SemanticsKind semantics, MirPlace place, Koto node)
    {
        var view = this.Reference(semantics, place);
        var temp = this.Temp(view, node);
        this.Set(temp, this.Ref(place, view, input: true, node), node);
        return MirOperand.Move(temp);
    }

    // SPEC 13.5.6: the reference a Semantics kind forms to a Place's Type; none to a Place of no Type (a failed slot, which no location
    // borrows, or a projection not admitted: MirValidator reports either, PLAN G1073), so no Type is formed from an unknown one.
    private BoundType? Reference(SemanticsKind semantics, MirPlace place)
        => this.body.TypeOf(place) is { } referent ? compilation.Types.Reference(semantics, referent) : null;
}
