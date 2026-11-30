// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using SemanticsKind = Kimi.Compiler.Parsing.SemanticsKind;

namespace Kimi.Compiler.Mir;

// A5's Call contract records (A3 5, Calls; E14; SPEC 7.2.3, 15.8.2; DECISIONS R4-M51, R4-M63, R4-M93, R4-M148, R4-M154): the retention a
// Call applies, by callee kind, apart from its transfer (MirBorrows.Calls).
// Input: a Call terminator; for a callee's contract Binding's retention (TyCtxt.Retains over the callee's declaration and Subst, an
// intrinsic's library declaration included, its instance read in the view's case, or a Value callee's Type and declared signature, each
// in the view's case) and the intrinsic table's retained operand beyond a declaration (MirDescriptors); a default template's call
// (MirCalleeKind.Fn, Arg > 0) needs neither.
// Output: Planned, in reused scratch (MirBorrows.Holders reads the result's kinds before the forward solve): the result's kinds by
// operand position (resultKinds) and its untie (StorageRetention.Untie), the contract's retention whose Writes the Call stores through (planned), its
// slots' operand positions (slotPositions) and the outputs the call writes only where their receiver refers to (its referent stores,
// CallRetention.ReferentStores, by position); Retaining, the CallRetention of a callee's contract; Broken, a Value call whose declared
// signature does not number its operands; Cover, a written input's covering inputs by position (covering).
// - A callee's contract: its records, slots to positions (Position: a Closure callee's input 0, its call receiver, at the callee operand,
//   position call.Count, where TyCtxt.HasReceiverInput says the contract has it; every other slot as MirCallee.Position maps it), and an
//   intrinsic's Value for the operand the builder adds beyond its declaration. The records and the referent stores map through the one
//   Position.
// - SPEC 4.8.4, 5.6 (R4-M40): that operand, RawSlice's backing, ties the result: `x[r]` is `x.slice(r)`, during its backing, and reaches
//   what the backing's value reaches. Only a written `Raw.slice`, whose backing is the builder's Unit constant (nothing backs it), keeps
//   its declaration's untied result, a fresh anchor tied to no argument (SPEC 15.6).
// - G136 (R4-M148): a Value call whose declared signature's inputs are not its operands is a broken contract: Planned maps no record of
//   it and the checks record InternalInvariant_Kd at the call (MirBorrows.Locations).
// - G338 (SPEC 5.2.1 Retained dependencies, 5.7's table): Cover, the inputs whose storage a written input's stated raw layers address,
//   those at its own address (TyCtxt.OwnLayers: the parts it holds by value, at any holder; PLAN G598, G583), Binding's reading of
//   their members (TyCtxt.LayerMembers), a direct callee's or a Function Item's declaration (PLAN G584). Only an
//   argument A5 proves null (its value the empty set; PLAN G598, MirBorrows.Calls' Keep) drops its own first step, E; a null it cannot
//   prove at the store stays dev's false error under the owner's exception O-60 (DECISIONS R4-M183).
// - P9 (SPEC 7.2.3, R4-M93): a default template's call keeps each input's Content in its untied result: its inputs are the prologue's
//   shared borrows of the slots, and each input's Content, its slot's value, reaches the result; no store (the omitting call's own
//   records apply the default's raw stores, SPEC 7.2.3, 5.2.1 Retained dependencies; R4-M116 PQ-5).
// Invariants: a CallRetention.Limit, a genuine limit (Binding's storage bounds or a keeper cycle), retains nothing the stratum follows;
// a Deep contract's rows (CallRetention.IsDeep, a part past a walk's bound beside them) are planned as any rows, a lower bound;
// another terminator, an intrinsic without a declaration and a default template's call have no CallRetention.
// Must not read a state or apply a record (MirBorrows.Calls), derive retention (TyCtxt.Retains) or record a problem: the checks record the
// Limit and the Deep part as OwnershipDepthLimit_Kd at the call (R4-M51, R4-M153, MirBorrows.Locations).
internal sealed partial class MirBorrows
{
    private readonly List<int> covering = []; // By operand position: the inputs whose storage the store being kept also writes (Cover).
    private readonly List<BoundType> coverInputs = []; // Cover's scratch: the callee's instantiated inputs.
    private readonly List<OwnLayer> ownLayers = []; // Cover's scratch: the parts at the written input's own address (TyCtxt.OwnLayers).
    private RetentionKind[] resultKinds = []; // A Call's result kinds by operand position (Planned).
    private int[] slotPositions = []; // A Call's contract slots' operand positions (Planned).
    private int[] referentStores = []; // A Call's referent stores by operand position (Planned; CallRetention.ReferentStores).
    private int referentCount;
    private CallRetention? planned; // A Call's contract retention, whose Writes it stores through (Planned); null for none.

    // A contract slot's operand position: with the call receiver input (receiver, call.Count), slot 0 is the callee operand and slot i the
    // argument i - 1 (R4-M148); without it (receiver -1), as MirCallee.Position maps a function's slots.
    private static int Position(in MirCallee callee, int receiver, int slot)
        => (receiver, slot) switch
        {
            (< 0, _) => MirCallee.Position(callee.Symbol, slot),
            (_, 0) => receiver,
            _ => slot - 1,
        };

    // A Call's records into the scratch (A3 E14): its callee's contract (Retaining), slots to positions, the result's kinds with an
    // intrinsic's Value for the operand the builder adds beyond its declaration (MirDescriptors), which ties the result unless it is a
    // constant (SPEC 4.8.4, 5.6; R4-M40); a default template's call P9's (SPEC 7.2.3, R4-M93): its inputs are the prologue's shared borrows
    // of the slots, and each input's Content, its slot's value, reaches the untied result (Writable); no store. The result's untie.
    private RetentionUntie Planned(in MirTerminator call)
    {
        var callee = call.Callee;
        (this.referentCount, this.planned) = (0, null);
        MirDataflow.Grow(ref this.resultKinds, call.Count + 1);
        Array.Clear(this.resultKinds, 0, call.Count + 1);
        if (callee is { Kind: MirCalleeKind.Fn, Arg: > 0 })
        {
            this.resultKinds.AsSpan(0, call.Count).Fill(RetentionKind.Content);
            return RetentionUntie.Writable;
        }

        var receiver = this.Receiver(call);
        var retention = !this.Broken(call) && this.Retaining(call) is { IsLimit: false } contract ? contract : null;
        var untie = RetentionUntie.None;
        if (retention is not null)
        {
            var result = retention.Result;
            MirDataflow.Grow(ref this.slotPositions, result.Kinds.Length);
            for (var slot = 0; slot < result.Kinds.Length; slot++)
            {
                this.slotPositions[slot] = Position(callee, receiver, slot);
                this.resultKinds[this.slotPositions[slot]] |= result.Kinds[slot];
            }

            MirDataflow.Grow(ref this.referentStores, retention.ReferentStores.Length);
            foreach (var slot in retention.ReferentStores)
            {
                this.referentStores[this.referentCount++] = this.slotPositions[slot];
            }

            (this.planned, untie) = (retention, result.Untie);
        }

        if (callee.Kind == MirCalleeKind.Intrinsic && MirDescriptors.Of((IntrinsicId)callee.Arg).Retained is >= 0 and var added)
        {
            this.resultKinds[added] |= RetentionKind.Value;
            untie = this.body.Operands[call.Start + added].Kind == MirOperandKind.Const ? untie : RetentionUntie.None;
        }

        return untie;
    }

    // The position of a Call's call receiver input, call.Count, where its callee is a Value callee whose contract has one
    // (TyCtxt.HasReceiverInput, read through one Semantics layer), else -1.
    private int Receiver(in MirTerminator call)
        => call.Callee.Kind == MirCalleeKind.Value && cases.TypeOf(call.Operand) is { } callee && types.HasReceiverInput(callee) ? call.Count : -1;

    // G338 (SPEC 5.2.1 "storage a pointer addresses `during o` is covered by the Loans of `o`", 5.7's table): into `covering`, the operand
    // positions of the borrows the stated raw layers at a written input's own address belong to among the call's inputs, whose holders the
    // store through those layers writes (Referents, Writes) beside its argument's. Binding publishes the layers (TyCtxt.OwnLayers: the
    // parts the input holds by value, at any holder; PLAN G598, G583) and each one's members (TyCtxt.LayerMembers). None unless the input
    // holds a layer and every part it lists is a layer stepping Exclusive whose members are all exclusive inputs' outer borrows: an
    // unstated, `static` or `during self` layer, a borrow, a slot keeper's or a shared member's storage has no first step here, so W stays
    // its argument's. A Value callee's declaration is that of the Function Item it calls (TyCtxt.CalledItem), under its Item
    // substitution (TyCtxt.SubstOfItem; SPEC 7.7.4, 15.6.4 "for direct and indirect calls alike"; PLAN G584). None for another Value
    // callee: a Closure's or an erased value's written Origin names an enclosing one, whose storage the call's inputs need not cover. A
    // keeper only the declaring Type holds is no input of the call.
    private void Cover(in MirTerminator call, int output, int count)
    {
        this.covering.Clear();
        this.ownLayers.Clear();
        var item = call.Callee.Kind == MirCalleeKind.Value ? types.CalledItem(cases.TypeOf(call.Operand)) : null;
        BindingSymbol? symbol;
        Subst? subst;
        if (call.Callee.Kind != MirCalleeKind.Value)
        {
            (symbol, subst) = (call.Callee.Symbol, call.Callee.Subst);
        }
        else
        {
            (symbol, subst) = item is not null && types.SubstOfItem(item) is { } bound ? (item.Symbol, bound) : default;
        }

        if (symbol is null || this.CoverInput(symbol, subst, output) is not { } written || !types.OwnLayers(PlaceKey.Root(written), [], this.ownLayers))
        {
            return;
        }

        if (this.ownLayers.Count == 0 || this.ownLayers.Exists(static x => x is not { Layer: not null, Step: HoldStep.Exclusive }))
        {
            return;
        }

        this.coverInputs.Clear();
        for (var slot = 0; slot < count; slot++)
        {
            if ((slot == output ? written : this.CoverInput(symbol, subst, slot)) is not { } input)
            {
                return;
            }

            this.coverInputs.Add(input);
        }

        var complete = true;
        foreach (var (layer, _, _) in this.ownLayers)
        {
            complete &= types.LayerMembers(layer!, CollectionsMarshal.AsSpan(this.coverInputs), this.members) && this.members.Count > 0;
            foreach (var (input, referent, exclusive) in this.members)
            {
                complete &= exclusive && this.coverInputs[input] is { Semantics: SemanticsKind.Uniq, Components: [var to] } && ReferenceEquals(to, referent);
                if (!this.covering.Contains(this.slotPositions[input]))
                {
                    this.covering.Add(this.slotPositions[input]);
                }
            }

            this.members.Clear();
        }

        if (!complete)
        {
            this.covering.Clear();
        }
    }

    // A contract slot's declared Type under the call's substitution (Cover); null where it does not substitute.
    private BoundType? CoverInput(BindingSymbol symbol, Subst? subst, int slot)
    {
        var declared = types.Signature(symbol, null, slot, out _);
        return declared is null || subst is null ? declared : types.ReadableInstance(declared, subst);
    }

    // G136 (R4-M148): whether a Value call's declared signature numbers inputs other than its operands, a broken contract.
    private bool Broken(in MirTerminator call)
        => call is { Kind: MirTerminatorKind.Call, Callee.Kind: MirCalleeKind.Value } && this.body.Consts[call.Callee.Arg].Type.Components[0] is var inputs &&
            (ReferenceEquals(inputs, BoundType.Unit) ? 0 : inputs.Components.Count) != call.Count;

    // The retention a Call's contract gives: TyCtxt.Retains over the callee's declaration (an intrinsic's library declaration, E14) and
    // Subst, or over a Value callee's Type and declared signature. Every Type the call passes to its contract is read in the selected view's
    // case after the call's substitution, never through a cased substitution (MirCases; SPEC 7.7.3, 8.14, 15.8.2, as a destruction's
    // contract is read over its case Type): a Value call's callee and declared signature, already its instance's Types; a direct call's
    // instance inputs, result, destruction receiver and bound signatures, which Retains reads in the view's cases (MirCases.View), keyed by
    // the view's cases of the binders its substitution mentions (TyCtxt.CasesOf). So a Closure callee's call receiver input is the receiver its case admits
    // (TyCtxt.ClosureReceiverIn), and an input of a pair layer is its case's Type, by value in the owner case, so the call writes nothing
    // through it there (SPEC 15.6.4); none for another terminator, an intrinsic without a declaration or a default template's call. Its
    // Limit, a genuine limit, retains nothing the stratum follows, and a Deep contract's rows are followed beside its Deep part: the checks
    // record either as OwnershipDepthLimit_Kd at the call (R4-M51, R4-M153, MirBorrows.Locations); a call over storage Binding rejected
    // has its rows (G240).
    private CallRetention? Retaining(in MirTerminator call)
    {
        var callee = call.Callee;
        if (call.Kind != MirTerminatorKind.Call || callee is { Kind: MirCalleeKind.Intrinsic, Symbol: null } or { Kind: MirCalleeKind.Fn, Arg: > 0 })
        {
            return null;
        }

        return callee.Kind == MirCalleeKind.Value
            ? types.Retains(cases.TypeOf(call.Operand), cases.Type(this.body.Consts[callee.Arg].Type), this.body.Key.Decl, cases.View)
            : types.Retains(callee.Symbol!, callee.Subst, this.body.Key.Decl, cases.View);
    }
}
