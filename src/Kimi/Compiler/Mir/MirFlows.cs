// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns which value a location of a MIR body moves where, and the Type it has on each side (SPEC 15.6.4, 15.3.7; PLAN G3008): one switch over
// MIR's closed forms, and the one producer of the Type an aggregate's component and a call's parameter and result have.
// Input: a validated body (no HasFinding) in the view MirCases has selected; Positions and part maps (TyCtxt).
// Output: At, the location's flows in evaluation order, in storage reused by the next call; Shape and Component, an aggregate's operands' Types;
// Signature, a callee's; PartPositions, a projection step's map of positions; Pairs, which positions of a flow's two ends stand at one place.
// Invariants: every form has its row, a form without one an InternalInvariant; both ends of a flow, as the body's premises make them
// (MirTypes.Premised), have one Type modulo Origins, a borrow's the referent, so each position of either is at a place with one of the other
// (Binding.Positions.cs), but where the value is Never, which arrives nowhere, and a Fit's, which have one signature. MirValidator proves that but
// for the inputs of a Closure's, a function item's and an intrinsic's call (their arity alone) and an upcast's base (BaseDepth does); MirOrigins'
// Debug check asks it of every value and borrow. A warm body allocates nothing.
// Must not: judge a relation, compare Origins as atoms (`let c = b` keeps two names in MIR's Types), read a Loan or liveness, or report.
// Staged (PLAN G3008): the Loans' move by position, the Loan stratum's, is the reader of a flow's Target, of the kind Drop and of an exclusive
// position (OriginPlace.Exclusive); it removes the second list of the values an rvalue has, MirBorrows.Values.cs' ValueOperands and Keeps.

namespace Kimi.Compiler.Mir;

/// <summary>What a flow does with its value.</summary>
internal enum MirFlowKind : byte
{
    /// <summary>The value moves, or is copied, from one Type into another.</summary>
    Value,

    /// <summary>A borrow of <see cref="MirFlow.Source"/> forms the value.</summary>
    Borrow,

    /// <summary>A Closure or a function item is taken as a Function Type (SPEC 10.2): the Origins of the two signatures meet place by place, and no
    /// position of the one Type is one of the other.</summary>
    Fit,

    /// <summary>The callee's body runs.</summary>
    Call,

    /// <summary>The destruction of the value at <see cref="MirFlow.Source"/> runs.</summary>
    Drop,
}

/// <summary>A value that moves at a location, or a body that runs there.</summary>
/// <param name="Kind">What happens to the value.</param>
/// <param name="From">The Type the value has: of a Borrow, the borrowed Place's; of a default template's argument, the referent of the shared
/// reference that its operand is; null where MIR knows none.</param>
/// <param name="To">The Type of what takes it: of a Borrow, the reference formed, whose positions behind its own layer are the borrowed Place's
/// (<see cref="TyCtxt.ComponentPositions"/> of its component 0); null where MIR knows none.</param>
/// <param name="Operand">The operand's index in <see cref="MirBody.Operands"/>, or -1 when the value is no operand of its list.</param>
/// <param name="Source">The Place the value is read, borrowed or destroyed at, where it has one; of a Borrow with an operand, a pair binder's
/// Reborrow, the reference whose referent is borrowed.</param>
/// <param name="Target">The Place that takes it, where it has one.</param>
/// <param name="Base">For an upcast, the steps from the payload of <paramref name="From"/> up to the base <paramref name="To"/> names; for a downcast
/// -1: its payload is Owned, each Origin of it `static` by target completion (SPEC 13.6.5), so it takes nothing; else 0.</param>
internal readonly record struct MirFlow(
    MirFlowKind Kind,
    BoundType? From,
    BoundType? To,
    int Operand = -1,
    MirPlace Source = default,
    MirPlace Target = default,
    int Base = 0);

/// <summary>The value flows of a body's locations.</summary>
/// <param name="types">The Type context.</param>
/// <param name="cases">The Semantics case views, with the view asked in selected.</param>
internal sealed class MirFlows(TyCtxt types, MirCases cases)
{
    private MirFlow[] flows = [];
    private int count;

    /// <summary>Gets an aggregate's shape by its kind and Type, the one rule its arity and its operands' Types read: as many operands as its
    /// Type's elements, Fields (the base first) or Case payload elements, or captures, -1 when its kind and Type disagree. A fixed array built
    /// from no operand stores no element (SPEC 4.3.4 noinit), the only count at a generic length, and a Fill has its one value (SPEC 4.3.3,
    /// DECISIONS R4-M81); an Array has any number of elements, none for `[]`, and a Dictionary is built from none, the empty collection (SPEC
    /// 4.3.1, 12.4.1; DECISIONS R5-M129).</summary>
    /// <param name="types">The Type context.</param>
    /// <param name="rvalue">An aggregate.</param>
    /// <returns>Its shape.</returns>
    internal static AggregateShape Shape(TyCtxt types, in MirRvalue rvalue)
    {
        var type = rvalue.Type;
        return (MirAggregateKind)rvalue.Op switch
        {
            MirAggregateKind.Tuple when type?.Kind == BoundTypeKind.Tuple => new(type.Components.Count, Parts: type),
            MirAggregateKind.Closure when type?.Kind == BoundTypeKind.Closure => new(type.Components.Count, Parts: type),
            MirAggregateKind.FixedArray when type?.Kind == BoundTypeKind.FixedArray => new(
                rvalue.Count == 0 || type.LengthExpression is not null ? 0 : (int)type.Length,
                type.Components[0]),
            MirAggregateKind.FixedArray when type?.Kind == BoundTypeKind.Dictionary => new(0),
            MirAggregateKind.Array when type?.Kind == BoundTypeKind.Array => new(rvalue.Count, type.Components[0]),
            MirAggregateKind.Fill when type?.Kind == BoundTypeKind.FixedArray => new(1, type.Components[0]),
            MirAggregateKind.Adt when AdtDef.IsStruct(type) && AdtDef.Base(types, type!) is var parent => new(
                AdtDef.Count(type!) + (parent is null ? 0 : 1),
                Base: parent,
                Parts: type),
            MirAggregateKind.Adt when type is not null && AdtDef.CaseTypes(types, type) is { } payloads => (uint)rvalue.Arg < (uint)payloads.Length &&
                payloads[rvalue.Arg] is { } payload ? new(payload.Components.Count, Parts: payload) : new(-1),
            _ => new(-1),
        };
    }

    /// <summary>Gets the Type of an aggregate's operand, as its shape gives it: its element, or the base, then the Fields of its parts.</summary>
    /// <param name="types">The Type context.</param>
    /// <param name="body">The body.</param>
    /// <param name="shape">The aggregate's shape.</param>
    /// <param name="index">The operand's position.</param>
    /// <returns>The Type; null when the shape has none there.</returns>
    internal static BoundType? Component(TyCtxt types, MirBody body, in AggregateShape shape, int index)
    {
        if (shape.Element is { } element)
        {
            return element;
        }

        if (shape.Base is null)
        {
            return body.ProjectedType(types, shape.Parts, MirProjectionKind.Field, index);
        }

        return index == 0 ? shape.Base : body.ProjectedType(types, shape.Parts, MirProjectionKind.Field, index - 1);
    }

    /// <summary>Gets the Type a callee declares for an input, or its result's (SPEC 7.3): a function's parameters under its Subst, the
    /// receiver first; a default template's (plan 5.6.2) are the parameters before its own, in slot order, each given as a shared reference
    /// to it, and its result its own parameter's; a Value callee's as `declared`, a Function Type or a declared signature, states them, at the
    /// Origins that the call solved where these give them their form (<see cref="MirCallee.Solved"/>).</summary>
    /// <param name="types">The Type context.</param>
    /// <param name="callee">The callee.</param>
    /// <param name="declared">A Value callee's signature.</param>
    /// <param name="input">The input's position, or -1 for the result.</param>
    /// <param name="count">The number of inputs.</param>
    /// <returns>The Type; null when Binding failed it.</returns>
    internal static BoundType? Signature(TyCtxt types, in MirCallee callee, BoundType? declared, int input, out int count)
    {
        if (callee.Symbol is not { } function)
        {
            declared = callee.Solved ?? declared;
            count = declared!.Components[0].Components.Count;
            return input < 0 ? declared.Components[1] : declared.Components[0].Components[input];
        }

        var template = Template(callee);
        var slot = input < 0 ? template : input;
        var type = types.Signature(function, callee.Subst, input < 0 || template >= 0 ? slot : MirCallee.Slot(function, input), out count);
        count = template < 0 ? count : template;
        return type;
    }

    /// <summary>Gets the parameter whose default template a callee is, or -1 when it is none.</summary>
    /// <param name="callee">The callee.</param>
    /// <returns>The parameter's slot.</returns>
    internal static int Template(in MirCallee callee) => callee.Kind == MirCalleeKind.Fn ? callee.Arg - 1 : -1;

    /// <summary>Gets, per position of the part a projection step selects under the selected view, the positions of the Type it is selected in (SPEC
    /// 15.6.4).</summary>
    /// <param name="type">The case Type the step is applied to.</param>
    /// <param name="step">The step's kind.</param>
    /// <param name="arg">The step's argument.</param>
    /// <param name="part">The case Type of the Place the step makes, as the body's premises make it.</param>
    /// <returns>The map, of as many positions as <paramref name="part"/> has: each its own in a pair layer's owner case, whose step selects the
    /// Place itself (<see cref="MirCases.Layer"/>); no position of the whole for a part behind a raw pointer.</returns>
    internal PositionMap PartPositions(BoundType type, MirProjectionKind step, int arg, BoundType part)
    {
        var map = step switch
        {
            MirProjectionKind.PairLayer when ReferenceEquals(type, part) => types.OwnPositions(type),
            MirProjectionKind.Deref or MirProjectionKind.PairLayer or MirProjectionKind.Index or MirProjectionKind.ConstIndex => types.ComponentPositions(type, 0),
            MirProjectionKind.Field when type.Kind is BoundTypeKind.Tuple or BoundTypeKind.Closure => types.ComponentPositions(type, arg),
            MirProjectionKind.Field => types.StoredPositions(type, Binding.OwnPart.Field, arg, part, cases.View),
            MirProjectionKind.Downcast => types.StoredPositions(type, Binding.OwnPart.Case, arg, part, cases.View),
            MirProjectionKind.Base => types.StoredPositions(type, Binding.OwnPart.Base, arg, part, cases.View),
            _ => throw Unlisted("projection", (int)step),
        };
        return map.Count == types.Positions(part).Length ? map
            : throw new InvalidOperationException($"The {step} step {arg} of `{type}` maps {map.Count} positions, and `{part}` has {types.Positions(part).Length} (InternalInvariant).");
    }

    /// <summary>Gets, per position of an aggregate's operand, the positions of the value that it stands for (SPEC 15.6.4), by the shape that gives the
    /// operand's Type (<see cref="Component"/>); a Case's operands are its payload's.</summary>
    /// <param name="whole">The case Type of the value, a Case's payload's.</param>
    /// <param name="shape">The aggregate's shape.</param>
    /// <param name="index">The operand's position.</param>
    /// <param name="component">The case Type of the operand.</param>
    /// <returns>The map, of as many positions as <paramref name="component"/> has.</returns>
    internal PositionMap ComponentPositions(BoundType whole, in AggregateShape shape, int index, BoundType component)
    {
        if (shape.Element is not null || whole.Kind is BoundTypeKind.Tuple or BoundTypeKind.Closure)
        {
            return types.ComponentPositions(whole, shape.Element is null ? index : 0);
        }

        var bases = shape.Base is null ? 0 : 1;
        return index < bases ? this.PartPositions(whole, MirProjectionKind.Base, 1, component)
            : this.PartPositions(whole, MirProjectionKind.Field, index - bases, component);
    }

    /// <summary>Gets which positions of a value flow's or a Borrow's two ends stand at one place, of a Borrow those behind the reference's own layer; a
    /// position of either may be with several of the other, and a Loan at one of the value's comes to each. An upcast's value keeps the positions
    /// that its base does not have, and a position of the base that is a meet of the value's comes with each of them, one after the other; a
    /// downcast has the pair of the handle's own layer alone.</summary>
    /// <param name="flow">The flow, whose two Types are within the limit (<see cref="TyCtxt.PastPositionLimit"/>).</param>
    /// <param name="pairs">Takes the pairs.</param>
    /// <returns>Whether the two ends are one Type modulo Origins; if not, not every pair is there.</returns>
    internal bool Pairs(in MirFlow flow, List<PositionPair> pairs)
    {
        pairs.Clear();
        if (flow.Base == 0)
        {
            return types.PairPositions(flow.From!, flow.To!, flow.Kind == MirFlowKind.Borrow, pairs);
        }

        var bases = flow.Base < 0 ? default : this.PartPositions(flow.From!.Components[0], MirProjectionKind.Base, flow.Base, flow.To!.Components[0]);
        return types.PairUpcast(flow.From!, flow.To!, bases, pairs);
    }

    /// <summary>Gets the flows of a location in evaluation order, empty for none; valid until the next call. The location is one that the view
    /// reaches (an Adapt has an operation only there); a Return has no flow, as its value is in local 0 already.</summary>
    /// <param name="block">The block.</param>
    /// <param name="index">The statement's index in the block, or the block's statement count for its terminator.</param>
    /// <returns>The flows.</returns>
    internal ReadOnlySpan<MirFlow> At(int block, int index)
    {
        var body = cases.Body;
        ref readonly var at = ref body.Blocks[block];
        this.count = 0;
        if (index < at.Count)
        {
            ref readonly var statement = ref body.Statements[at.Start + index];
            switch (statement.Kind)
            {
                case MirStatementKind.Assign:
                    this.Assign(body, statement.Place, statement.Rvalue);
                    break;
                case MirStatementKind.StorageLive or MirStatementKind.StorageDead:
                case MirStatementKind.Deliver or MirStatementKind.FakeRead or MirStatementKind.EndBorrow:
                    break;
                default:
                    throw Unlisted("statement", (int)statement.Kind);
            }
        }
        else
        {
            var terminator = at.Terminator;
            switch (terminator.Kind)
            {
                case MirTerminatorKind.Call:
                    this.Call(body, terminator);
                    break;
                case MirTerminatorKind.Drop:
                    this.Add(new(MirFlowKind.Drop, cases.KnownTypeOf(terminator.Place), null, Source: terminator.Place));
                    break;
                case MirTerminatorKind.Goto or MirTerminatorKind.SwitchInt or MirTerminatorKind.CaseSwitch:
                case MirTerminatorKind.Return or MirTerminatorKind.Unreachable:
                    break;
                default:
                    throw Unlisted("terminator", (int)terminator.Kind);
            }
        }

        return this.flows.AsSpan(0, this.count);
    }

    // Whether a Cast gives its operand's value a Type that has its positions: an upcast, and a downcast the handle's own. A callable erased to its
    // Function Type has none
    // there (SPEC 15.6.4; a Fit), a number none at all, and a raw pointer's carry no Loan (SPEC 5).
    private static bool Carries(MirCastKind kind) => kind switch
    {
        MirCastKind.Upcast or MirCastKind.ObjectDowncast => true,
        MirCastKind.Erasure or MirCastKind.Pointer or MirCastKind.IntToPointer or MirCastKind.Bits => false,
        MirCastKind.Integer or MirCastKind.Floating or MirCastKind.Numeric or MirCastKind.Wrap => false,
        _ => throw Unlisted("cast", (int)kind),
    };

    private static InvalidOperationException Unlisted(string form, int kind) => new($"MirFlows has no row for the {form} kind {kind} (InternalInvariant).");

    private void Assign(MirBody body, MirPlace target, in MirRvalue rvalue)
    {
        switch (rvalue.Kind)
        {
            case MirRvalueKind.Use:
                // A pair binder's exclusive case reborrows (MirBorrows.Reborrowing): its referent is borrowed, as a Ref's Place is, before it moves.
                if (rvalue.Op != 0 && body.Operands[rvalue.Start] is var acquire && cases.Reborrows(acquire))
                {
                    this.Add(new(MirFlowKind.Borrow, cases.TypeOf(acquire).Components[0], cases.TypeOf(acquire), rvalue.Start, acquire.Place));
                }

                this.Operand(body, rvalue.Start, cases.KnownTypeOf(target), target);
                break;
            case MirRvalueKind.Adapt when cases.Adapt(rvalue, out var operation) is var adapted && operation != ConversionBinding.None:
                this.Assign(body, target, adapted);
                if (operation == ConversionBinding.ObjectCreation)
                {
                    ref var created = ref this.flows[this.count - 1]; // The value becomes the new object's payload, whose positions are the object's.
                    created = created with { To = created.To?.Components[0] };
                }

                break;
            case MirRvalueKind.Adapt:
                throw new InvalidOperationException("MirFlows read a location that its view does not reach: an Adapt without an operation (InternalInvariant).");
            case MirRvalueKind.Ref when (MirRefKind)rvalue.Op != MirRefKind.Raw:
                var reference = this.End(body, rvalue.Type);
                this.Add(new(MirFlowKind.Borrow, cases.KnownTypeOf(rvalue.Place), reference, Source: rvalue.Place));
                this.Add(new(MirFlowKind.Value, reference, cases.KnownTypeOf(target), Target: target));
                break;
            case MirRvalueKind.Cast when Carries((MirCastKind)rvalue.Op):
                this.Operand(body, rvalue.Start, cases.KnownTypeOf(target), target);
                ref var upcast = ref this.flows[this.count - 1];
                upcast = upcast with { Base = (MirCastKind)rvalue.Op == MirCastKind.ObjectDowncast ? -1 : this.BaseDepth(body, upcast.From, this.End(body, rvalue.Type)) };
                break;
            case MirRvalueKind.Cast when (MirCastKind)rvalue.Op == MirCastKind.Erasure:
                this.Operand(body, rvalue.Start, cases.KnownTypeOf(target), target);
                ref var erased = ref this.flows[this.count - 1];
                erased = erased with { Kind = MirFlowKind.Fit };
                break;
            case MirRvalueKind.Aggregate:
                var shape = Shape(types, rvalue);
                for (var i = 0; i < rvalue.Count; i++)
                {
                    this.Operand(body, rvalue.Start + i, this.End(body, Component(types, body, shape, i)), default);
                }

                this.Add(new(MirFlowKind.Value, this.End(body, rvalue.Type), cases.KnownTypeOf(target), Target: target));
                break;
            case MirRvalueKind.Ref or MirRvalueKind.Storage or MirRvalueKind.Cast: // An address, or a value of no position (Carries).
            case MirRvalueKind.BinaryOp or MirRvalueKind.UnaryOp or MirRvalueKind.Discriminant or MirRvalueKind.Len:
            case MirRvalueKind.Opaque:
                break;
            default:
                throw Unlisted("rvalue", (int)rvalue.Kind);
        }
    }

    // A call's flows: a Value callee, which is passed as it is; its arguments into its parameters, a default template's each behind its
    // shared reference; its body; and its result into the destination, which a diverging call has none of. An intrinsic without a declaration
    // declares no Type, and an operand its table adds (MirDescriptors.Retained) has no parameter.
    private void Call(MirBody body, in MirTerminator call)
    {
        var callee = call.Callee;
        BoundType? declared = null;
        switch (callee.Kind)
        {
            case MirCalleeKind.Value:
                declared = body.Consts[callee.Arg].Type;
                var value = cases.KnownTypeOf(call.Operand);
                this.Add(new(MirFlowKind.Value, value, value is null ? null : this.End(body, types.DeclaredReceiver(value)), Source: call.Operand.Place));
                break;
            case MirCalleeKind.Fn or MirCalleeKind.Requirement or MirCalleeKind.Virtual or MirCalleeKind.Intrinsic:
                break;
            default:
                throw Unlisted("callee", (int)callee.Kind);
        }

        var inputs = 0;
        var result = callee.Symbol is null && declared is null ? null : Signature(types, callee, declared, -1, out inputs);
        for (var i = 0; i < Math.Min(inputs, call.Count); i++)
        {
            this.Operand(body, call.Start + i, this.End(body, Signature(types, callee, declared, i, out _)), default);
            if (Template(callee) >= 0)
            {
                ref var input = ref this.flows[this.count - 1];
                input = input with { From = input.From?.Components[0] };
            }
        }

        this.Add(new(MirFlowKind.Call, null, null));
        if (call.Target >= 0 && result is not null)
        {
            this.Add(new(MirFlowKind.Value, this.End(body, result), cases.KnownTypeOf(call.Place), Target: call.Place));
        }
    }

    // The steps from an upcast's payload up to the base that its target names, the one of the chain whose Type agrees with it (SPEC 13.6.1).
    private int BaseDepth(MirBody body, BoundType? source, BoundType? target)
    {
        var depth = source is null ? 0 : MirTypes.BaseDepth(types, body, source.Components[0], target?.Components[0]);
        return depth >= 0 ? depth : throw new InvalidOperationException($"An upcast of `{source}` names `{target}`, no base of it (InternalInvariant).");
    }

    // An end's Type as the body's premises make it (SPEC 8.2.3), as a Place's is, in the view.
    private BoundType? End(MirBody body, BoundType? type) => cases.KnownType(MirTypes.Premised(types, body, type));

    private void Operand(MirBody body, int index, BoundType? to, MirPlace target)
    {
        ref readonly var operand = ref body.Operands[index];
        var from = operand.Kind == MirOperandKind.Const ? this.End(body, body.Consts[operand.Arg].Type) : cases.KnownTypeOf(operand.Place);
        this.Add(new(MirFlowKind.Value, from, to, index, operand.Place, target));
    }

    private void Add(in MirFlow flow)
    {
        if (this.count == this.flows.Length)
        {
            Array.Resize(ref this.flows, Math.Max(4, this.count * 2));
        }

        this.flows[this.count++] = flow;
    }

    /// <summary>An aggregate's operands: how many it has, and the Type each has.</summary>
    /// <param name="Count">The operands it has; -1 when its kind and Type disagree.</param>
    /// <param name="Element">The Type of each, for a sequence.</param>
    /// <param name="Base">A struct's base, its first operand.</param>
    /// <param name="Parts">The Type whose Fields, elements or captures the others are.</param>
    internal readonly record struct AggregateShape(int Count, BoundType? Element = null, BoundType? Base = null, BoundType? Parts = null);
}
