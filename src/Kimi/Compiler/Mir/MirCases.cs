// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the Semantics-case views of a MIR body.
// Input: the body's pair binders, its Place Types (formed by the body's scope, MirBody.AddLocal and MirBody.Selects) and TyCtxt. Output:
// case Types, projection, acquisition, adaptation and case branch views, a decider's decision; a pair layer's binder and whether a call's
// input of a Type is reserved.
// Case order is stable; views share the body and reuse their storage.
// Must not copy the body per case or re-bind source syntax.

using System.Numerics;
using SemanticsKind = Kimi.Compiler.Parsing.SemanticsKind;

namespace Kimi.Compiler.Mir;

/// <summary>The Semantics cases of a MIR body (plan 5.6.1, SPEC 8.15) as views of the one body, which is never copied per case: a view
/// gives each pair binder of <see cref="MirBody.Binders"/> one of its admitted Semantics, and under it a Type is its case Type
/// (<see cref="Type"/>), a PairLayer step the Place itself or the referent of its case's reference or handle (<see cref="Layer"/>), a
/// PairAcquire a Copy or a Reborrow (<see cref="Reborrows"/>), an Adapt the operation its case selects (<see cref="Adapt"/>) and a
/// CaseSwitch the side its decider selects (<see cref="Branch"/>), the only case-dependent forms. The analyses that depend on the case (R4:
/// A1, A4's local facts, A5) run once per view. Views are numbered with the last binder advancing fastest, each through its admitted
/// set in SemanticsMask order, so view i is its case bit i. The selected view is kept in reused
/// storage, so selecting views allocates nothing once it has held the widest body's binders.</summary>
/// <param name="types">The Type context of the bodies, which interns the case Types.</param>
internal sealed class MirCases(TyCtxt types)
{
    private PairCase[] view = [];
    private PairCase[] qualified = []; // The view's cases of the binders that qualify (Compared), as long as the view's storage.
    private int width;

    /// <summary>Gets the body of the selected view.</summary>
    internal MirBody Body { get; private set; } = null!;

    /// <summary>Gets the selected view's cases, the case of each binder by the binder's index (<see cref="Select"/>), none once
    /// deselected: the data <see cref="TyCtxt.CaseType"/> and a direct call's contract (TyCtxt.Retains) read a view by.</summary>
    internal ReadOnlySpan<PairCase> View => this.view.AsSpan(0, this.width);

    /// <summary>Gets the number of views of a body: the product of its binders' admitted sets (<see cref="PairBinder.CaseProduct"/>), 1
    /// without a binder, up to <see cref="PairBinder.CaseBound"/>: Binding decides the cases once per definition and publishes no part
    /// of a definition beyond the bound (SPEC 8.15, 23.1.1), and <see cref="MirValidator"/> checks it.</summary>
    /// <param name="body">The body.</param>
    /// <returns>The number of views, saturated at the largest count.</returns>
    internal static long Count(MirBody body) => PairBinder.CaseProduct(body.Binders);

    /// <summary>Gets every view of a body, the one form of "every view" of its problems and verdicts (<see cref="MirProblem"/>'s views):
    /// bits 0 to <see cref="Count"/> less one. The shift is defined: <see cref="MirValidator"/> bounds the count by
    /// <see cref="PairBinder.CaseBound"/> (64).</summary>
    /// <param name="body">The validated body.</param>
    /// <returns>The views, bit i for view i.</returns>
    internal static ulong Every(MirBody body) => ulong.MaxValue >> (64 - (int)Count(body));

    /// <summary>Gets the index in a body's <see cref="MirBody.Binders"/> of the binder a pair layer Type names (TyCtxt.PairBinder).</summary>
    /// <param name="body">The body.</param>
    /// <param name="type">The Type.</param>
    /// <returns>The binder's index; -1 for another Type.</returns>
    internal static int Binder(MirBody body, BoundType? type)
    {
        var target = TyCtxt.PairBinder(type);
        var binder = body.Binders.Count - 1;
        while (binder >= 0 && !ReferenceEquals(body.Binders[binder].Target, target))
        {
            binder--;
        }

        return binder;
    }

    /// <summary>Gets whether a call's input of a Type is reserved where it is acquired (SPEC 15.6.7): an exclusive reference, or a pair
    /// layer of one of the body's binders, exclusive only by its case (A3 E13 (4)).</summary>
    /// <param name="body">The body.</param>
    /// <param name="type">The input's Type.</param>
    /// <returns>Whether the input is reserved.</returns>
    internal static bool Reserves(MirBody body, BoundType? type) => MirTypes.IsExclusive(type) || Binder(body, type) >= 0;

    /// <summary>Gets the source Type of an Adapt as its body states it: its source token's (the constant of its second operand), which each
    /// reader closes, under a view (<see cref="Adapt"/>) or in an item's instance, before <see cref="Operation"/>.</summary>
    /// <param name="body">The Adapt's body.</param>
    /// <param name="adapt">An Adapt of the body.</param>
    /// <returns>The source token's Type.</returns>
    internal static BoundType AdaptSource(MirBody body, in MirRvalue adapt) => body.Consts[body.Operands[adapt.Start + 1].Arg].Type;

    /// <summary>Gets the operation an Adapt selects between its two Types, each closed by its reader (SPEC 8.14, 13.5.3): the one Binding
    /// selects (<see cref="TyCtxt.Adaptation"/>), as a shorthand where the Adapt's bit says so.</summary>
    /// <param name="types">The Type context whose Binding selects.</param>
    /// <param name="source">The closed source Type (<see cref="AdaptSource"/>).</param>
    /// <param name="target">The closed target Type.</param>
    /// <param name="adapt">The Adapt.</param>
    /// <returns>The operation; None where none is selected.</returns>
    internal static ConversionBinding Operation(TyCtxt types, BoundType source, BoundType target, in MirRvalue adapt)
        => types.Adaptation(source, target, (adapt.Op & MirRvalue.AdaptShorthand) != 0);

    /// <summary>Selects a view of a body: for each binder, the admitted Semantics its digit of <paramref name="index"/> picks, over its target as the
    /// body's premises make it (<see cref="PairCase"/>), so the view's case Types and the Types of the body's Places are one Type.</summary>
    /// <param name="body">A validated body (<see cref="Count"/>).</param>
    /// <param name="index">The view, below <see cref="Count"/>.</param>
    /// <returns>The view: the case of each binder, by the binder's index.</returns>
    internal ReadOnlySpan<PairCase> Select(MirBody body, long index)
    {
        var binders = body.Binders;
        if (this.view.Length < binders.Count)
        {
            this.view = new PairCase[Math.Max(binders.Count, 2 * this.view.Length)];
            this.qualified = new PairCase[this.view.Length];
        }

        (this.Body, this.width) = (body, binders.Count);
        var cases = this.view.AsSpan(0, binders.Count);
        PairBinder.Case(binders, index, cases); // A validated body's every binder is resolved (Count).
        this.Store(cases);
        return this.View;
    }

    /// <summary>Selects no view: every pair layer keeps its declared Type, so a Type of a use no view of which is known admits every case
    /// (an obligation Binding publishes for a use, R4-M22).</summary>
    internal void Deselect() => this.width = 0;

    /// <summary>Gets the binders the selected view makes borrows, in the body's binder order (<see cref="PairBinder.Borrows"/>, the one
    /// decoder; a validated body's every binder is resolved): a row whose cases (Binding's, in the one numbering, PairBinder.Bit) have the view's
    /// is checked in the view (SPEC 15.6.5).</summary>
    /// <returns>The view's borrow binders, and those that it makes neither a borrow nor <c>owner</c> (RegionCases.Absent).</returns>
    internal BorrowPattern Borrows() => PairBinder.Borrows(this.Body.Binders, this.View) is var (borrows, others) ? borrows | others : default;

    /// <summary>Gets the views of a callee body that a call with a substitution selects under the selected view (SPEC 8.15): for each
    /// binder of the callee, the case of its whole Type in the substitution, the Semantics of that Type's case Type, or every
    /// admitted case while that Type is still abstract or its instance a Limit. The instance is read as every reader reads one
    /// (<see cref="TyCtxt.ReadableInstance"/>, DECISIONS R4-M139): over Rejected storage its case is the instance's Semantics, which no rejected part
    /// changes, so the view is the one its repair selects. Views are decoded as <see cref="Select"/> numbers them; the selected view is
    /// kept.</summary>
    /// <param name="callee">A validated callee body (<see cref="Count"/>).</param>
    /// <param name="subst">The call's substitution, or null for the callee's own (every view).</param>
    /// <returns>The views, bit i for view i.</returns>
    internal ulong Views(MirBody callee, Subst? subst)
    {
        var count = Count(callee);
        var views = Every(callee);
        var weight = 1L; // A digit's weight in a view's number: the last binder advances fastest.
        for (var b = callee.Binders.Count - 1; b >= 0 && subst is not null; b--)
        {
            var binder = callee.Binders[b];
            var size = BitOperations.PopCount((uint)binder.Admitted);
            if (binder.Target.WholeType is { } whole && types.ReadableInstance(whole, subst) is { } actual &&
                this.Type(actual) is { IsAbstract: false } type)
            {
                var bit = 1u << (int)type.Semantics;
                var digit = ((uint)binder.Admitted & bit) == 0 ? -1 : BitOperations.PopCount((uint)binder.Admitted & (bit - 1));
                for (var view = 0L; view < count; view++)
                {
                    views &= (view / weight) % size == digit ? ulong.MaxValue : ~(1UL << (int)view);
                }
            }

            weight *= size;
        }

        return views;
    }

    /// <summary>Gets the Type a Type of the body has under the selected view: every pair layer of a binder the view's case Type
    /// (<see cref="TyCtxt.CaseType"/>), as a Place's, a local's or a projection's Type is in that case.</summary>
    /// <param name="type">The Type.</param>
    /// <returns>The case Type.</returns>
    internal BoundType Type(BoundType type) => types.CaseType(type, this.View);

    /// <summary>Gets the Type a comparison of the selected body composes for a Type under the selected view (SPEC 13.4, 13.4.1): its case Type at the
    /// pair layers that qualify (<see cref="PairBinder.Qualifies"/>), each a reference layer or its target there. Any other keeps its declared Type in
    /// every case: it is the terminal, whose mapping runs.</summary>
    /// <param name="type">The Type.</param>
    /// <returns>The Type that is composed.</returns>
    internal BoundType Compared(BoundType type)
    {
        var count = 0;
        for (var i = 0; i < this.width && type.ContainsPairLayer; i++)
        {
            if (PairBinder.Qualifies(this.Body.Binders[i].Admitted))
            {
                this.qualified[count++] = this.view[i];
            }
        }

        var cases = this.qualified.AsSpan(0, count);
        this.Store(cases);
        return types.CaseType(type, cases);
    }

    /// <summary>Gets the target of a pair layer of the selected body that forwards a requirement (SPEC 13.4.1: a comparison's, at a layer that
    /// qualifies), which runs the target's in every case; as the body's premises make it. None for any other Type: a pair layer that forwards
    /// nothing conforms by a premise alone (8.2.3), which states it for every case.</summary>
    /// <param name="type">A Type as the body states it.</param>
    /// <param name="requirement">The requirement.</param>
    /// <returns>The target, or none.</returns>
    internal BoundType? Forwarded(BoundType type, BindingSymbol requirement)
    {
        if (this.width == 0 || TyCtxt.Contract(requirement).LibraryDeclaration is not { } contract || !KimiLibraryCatalog.IsComparisonContract(contract))
        {
            return null;
        }

        var layer = MirTypes.Premised(types, this.Body, type);
        return Binding.TryPairLayer(layer, out _, out var target) && Binder(this.Body, layer) is >= 0 and var binder && PairBinder.Qualifies(this.Body.Binders[binder].Admitted)
            ? MirTypes.Premised(types, this.Body, target) : null;
    }

    /// <summary>Gets whether a position of a case Type is there under the selected view: a Struct's or Enum's pair slot keeps its layer in every
    /// case and an Item's in the owner case (<see cref="TyCtxt.CaseType"/>), whose own Origin only a borrow case has (SPEC 8.1.2, 8.15.2).</summary>
    /// <param name="position">A position of a Type of the selected body.</param>
    /// <returns>Whether the view has it; every case of a binder the view does not give one.</returns>
    internal bool Has(in OriginPlace position)
        => position.Pair is not { } pair || PairCase.Of(this.View, pair) is not { } at || Binding.IsBorrow(at.Semantics);

    /// <summary>Gets the case Type (<see cref="Type"/>) of a Type that may be unknown: none for none, a local or static of no Type (a slot
    /// Binding failed, <see cref="MirLocal"/>; PLAN G1073) and a temp of no Type derived from one, accessed only as MirValidator's Bounded
    /// admits. The case readers of each such access take it (rule W: a Type of no Type holds, points and encloses nothing): of every local,
    /// the holder test, the walk's guard and the raw-holding test of a body's inputs; of a whole write, a store's receiving part and the
    /// pointer test of its destination; of the delivery into <c>_0</c> or into a temp or a Field of no Type (a result in transit, PLAN G2012,
    /// G2915) and of a read by an rvalue that takes its Type from its operands, the enclosed-layer test of a read operand, the pointer test of a read input
    /// and the whole-value test of a Use (A5's Whole, the write slots), and of that rvalue's first operand the raw-displacement test (A5's Keeps). No case reader reads a storage's beginning or end,
    /// an EndBorrow, the Return's Move of <c>_0</c> or an Opaque site's root.</summary>
    /// <param name="type">The Type, or none.</param>
    /// <returns>The case Type, or none.</returns>
    internal BoundType? KnownType(BoundType? type) => type is null ? null : this.Type(type);

    /// <summary>Gets the case Type (<see cref="KnownType(BoundType?)"/>) of a Place of the selected body: none for a Place of no Type.</summary>
    /// <param name="place">A Place of the selected body.</param>
    /// <returns>The case Type, or none.</returns>
    internal BoundType? KnownTypeOf(MirPlace place) => this.KnownType(this.Body.TypeOf(place));

    /// <summary>Gets the case Type (<see cref="KnownType(BoundType?)"/>) of an operand of the selected body: its constant's, or its Place's
    /// (<see cref="KnownTypeOf(MirPlace)"/>), none for a Place of no Type.</summary>
    /// <param name="operand">An operand of the selected body.</param>
    /// <returns>The case Type, or none.</returns>
    internal BoundType? KnownTypeOf(in MirOperand operand)
        => operand.Kind == MirOperandKind.Const ? this.Type(this.Body.Consts[operand.Arg].Type) : this.KnownTypeOf(operand.Place);

    /// <summary>Gets the Type a Place of the selected body has under the selected view: its Type (<see cref="MirBody.TypeOf"/>), which a
    /// validated body states for every Place a location reads, borrows, drops or projects (<see cref="MirValidator"/> checks each Place a
    /// location names, a diverging Call's destination included; a Place of no Type, a failed slot or a temp derived from one, is only
    /// written whole, begun, ended, returned, delivered into <c>_0</c> or a temp of no Type, an Opaque site's root or read by an rvalue that
    /// takes its Type from its operands, and a Field step of no Type, a stored Field whose slot failed, only written (PLAN G1184), as MirValidator's Bounded
    /// admits, whose readers take <see cref="KnownTypeOf(MirPlace)"/>: a case reader of a written Place takes it (rule W: A5's Store),
    /// and every other reads a Place the validator states typed, a step's prefix or the storage below a layer
    /// (<see cref="Layer"/>'s included) or a read, moved, borrowed, dropped or called Place (<see cref="Reborrows"/>' included)), as a case Type
    /// (<see cref="Type"/>), the one form every case reader of a Place takes.</summary>
    /// <param name="place">A Place of the selected body.</param>
    /// <returns>The case Type.</returns>
    internal BoundType TypeOf(MirPlace place) => this.Type(this.Stated(place));

    /// <summary>Gets the Type an operand of the selected body has under the selected view: its constant's Type as a case Type
    /// (<see cref="Type"/>) or its Place's (<see cref="TypeOf(MirPlace)"/>), the one form every case reader of an operand takes.</summary>
    /// <param name="operand">An operand of the selected body.</param>
    /// <returns>The case Type.</returns>
    internal BoundType TypeOf(in MirOperand operand) => this.Type(this.Stated(operand));

    /// <summary>Gets the Type of an operand as the selected body states it, before its case (<see cref="TypeOf(in MirOperand)"/>).</summary>
    /// <param name="operand">An operand of the selected body.</param>
    /// <returns>The Type.</returns>
    internal BoundType Stated(in MirOperand operand)
        => operand.Kind == MirOperandKind.Const ? this.Body.Consts[operand.Arg].Type : this.Stated(operand.Place);

    /// <summary>Gets what a PairLayer step of the selected body is under the selected view (SPEC 13.5.5): the Place it applies to itself
    /// in the owner case, else the referent of the reference or object handle that Place stores in the case. The Place selected has the
    /// case Type of the step's Type either way.</summary>
    /// <param name="step">A Place whose last projection is a PairLayer.</param>
    /// <returns>Null in the owner case, else the case Type of the layer, whose referent the step selects.</returns>
    internal BoundType? Layer(MirPlace step)
    {
        var row = this.Body.Projections[step.Projection];
        return this.view[row.Arg].Semantics == SemanticsKind.Owner ? null : this.TypeOf(step with { Projection = row.Prefix });
    }

    /// <summary>Gets whether a PairAcquire of the selected body Reborrows under the selected view (SPEC 8.14): its Place's case Type is an
    /// exclusive reference (<see cref="MirTypes.IsExclusive"/>, the builder's rule for a concrete Type), whose referent it borrows
    /// exclusively in that Semantics; in any other case it Copies its Place, a reference or a value Binding proved Copy.</summary>
    /// <param name="acquire">A PairAcquire operand.</param>
    /// <returns>Whether it Reborrows.</returns>
    internal bool Reborrows(in MirOperand acquire) => MirTypes.IsExclusive(this.TypeOf(acquire));

    /// <summary>Gets whether a CaseSwitch of the selected body takes its exclusive side under the selected view, where its decider's case
    /// acquires exclusively: a reference decider's case Type is an exclusive reference (SPEC 8.14, 4.7.1 step 3; <see
    /// cref="MirTypes.IsExclusive"/>, the rule <see cref="Reborrows"/> applies), the case in which the take it decides Reborrows; a
    /// Closure Type decider's case receiver (<see cref="TyCtxt.ClosureReceiverIn"/>) is Exclusive (SPEC 7.7.3, PLAN G13), the case in
    /// which the call it decides borrows its callee exclusively; else its shared side. A case-free decider (a default's copy) is its own
    /// case Type, so it selects one side in every view.</summary>
    /// <param name="branch">A CaseSwitch of the selected body.</param>
    /// <returns>Whether the exclusive side is taken.</returns>
    internal bool Branch(in MirTerminator branch) => this.Exclusive(this.Body.Consts[branch.Operand.Arg].Type);

    /// <summary>Gets the views of a body in which a decider selects a CaseSwitch's exclusive side (<see cref="Branch"/>'s rule, evaluated
    /// per view, stored nothing): the builder's decision of where a case branch splits the views. The selected view is not kept.</summary>
    /// <param name="body">A body whose binders are collected.</param>
    /// <param name="decider">The decider.</param>
    /// <returns>The views, bit i for view i.</returns>
    internal ulong Decision(MirBody body, BoundType decider)
    {
        var bits = 0UL;
        for (var view = 0L; view < Count(body); view++)
        {
            _ = this.Select(body, view);
            bits |= this.Exclusive(decider) ? 1UL << (int)view : 0;
        }

        return bits;
    }

    /// <summary>Gets what an Adapt of the selected body is under the selected view (SPEC 8.14, 13.5.3): the operation Binding selects
    /// (<see cref="TyCtxt.Adaptation"/>) from the case Type of its source token to the case Type of its target, as that operation's
    /// ordinary rvalue: an Identity or an object creation its operand (a creation also allocates), a pointer conversion or an upcast
    /// keeping a non-exclusive Semantics a Proven Cast of it, any other a borrow of the payload for an object reference, else of the
    /// operand's Place (a value borrow, an address), two-phase where it is exclusive and produces an invocation's input (its input bit,
    /// SPEC 15.6.7).</summary>
    /// <param name="adapt">An Adapt of the selected body.</param>
    /// <param name="operation">The operation; None where the case selects none.</param>
    /// <returns>The rvalue, a Cast or a Ref of the case's target Type; the Adapt itself where the case selects none.</returns>
    internal MirRvalue Adapt(in MirRvalue adapt, out ConversionBinding operation)
    {
        var operands = this.Body.Operands;
        var source = this.Type(AdaptSource(this.Body, adapt));
        var target = this.Type(adapt.Type!);
        operation = Operation(types, source, target, adapt);
        return operation switch
        {
            ConversionBinding.None => adapt,
            ConversionBinding.Identity or ConversionBinding.ObjectCreation => MirRvalue.Use(adapt.Start),
            ConversionBinding.Pointer => MirRvalue.Cast(MirTypes.PointerCast(source), adapt.Start, target) with { Proven = true },
            ConversionBinding.ObjectUpcast when source.Semantics == target.Semantics && !MirTypes.IsExclusive(target) =>
                MirRvalue.Cast(MirCastKind.Upcast, adapt.Start, target) with { Proven = true },
            _ => MirRvalue.Ref(
                MirTypes.RefKind(target, (adapt.Op & MirRvalue.AdaptInput) != 0),
                target.IsObjectBorrow ? adapt.Place : operands[adapt.Start].Place,
                target),
        };
    }

    // Each case's target as the selected body's premises make it, its own layers in the cases of the list (`T is t/U`), so a list says all that it reads.
    private void Store(Span<PairCase> cases)
    {
        foreach (ref var at in cases)
        {
            at = at with { Stored = MirTypes.Premised(types, this.Body, at.Target.Type) };
        }

        foreach (ref var at in cases)
        {
            at = at with { Stored = types.CaseType(at.Stored!, cases) };
        }
    }

    // A Place's Type as the validated body states it for a case reader (TypeOf's): none is an InternalInvariant.
    private BoundType Stated(MirPlace place)
        => this.Body.TypeOf(place) ?? throw new InvalidOperationException($"A case reader read {place} of no Type (InternalInvariant).");

    // Branch's rule under the selected view, the receiver a decider's case acquires: a Closure Type's case receiver, another Type's own
    // Semantics.
    private bool Exclusive(BoundType decider)
    {
        var type = this.Type(decider);
        return type.Kind == BoundTypeKind.Closure ? types.ClosureReceiverIn(type) == SemanticsKind.Uniq : MirTypes.IsExclusive(type);
    }
}
