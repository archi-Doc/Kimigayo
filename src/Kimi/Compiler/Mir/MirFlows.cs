// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns which value a location of a MIR body moves where, and the Type it has on each side (SPEC 15.6.4, 15.3.7; PLAN G3008): one switch over
// MIR's closed forms, and the one producer of the Type an aggregate's component and a call's parameter and result have.
// Input: a validated body (no HasFinding) in the view MirCases has selected; Positions and part maps (TyCtxt).
// Output: At, the location's flows in evaluation order, in storage reused by the next call; Shape and Component, an aggregate's operands' Types;
// Signature, a callee's; PartPositions, a projection step's map of positions.
// Invariants: every form has its row, a form without one an InternalInvariant; both ends of a flow have one Type modulo Origins, as
// MirValidator proved there, so one list of positions, but where a premise makes them agree (MirTypes.Premised); a warm body allocates nothing.
// Must not: judge a relation, compare Origins as atoms (`let c = b` keeps two names in MIR's Types), read a Loan or liveness, or report.

namespace Kimi.Compiler.Mir;

/// <summary>What a flow does with its value.</summary>
internal enum MirFlowKind : byte
{
    /// <summary>The value moves, or is copied, from one Type into another.</summary>
    Value,

    /// <summary>A borrow of <see cref="MirFlow.Source"/> forms the value.</summary>
    Borrow,

    /// <summary>The callee's body runs.</summary>
    Call,

    /// <summary>The destruction of the value at <see cref="MirFlow.Source"/> runs.</summary>
    Drop,
}

/// <summary>A value that moves at a location, or a body that runs there.</summary>
/// <param name="Kind">What happens to the value.</param>
/// <param name="From">The Type the value has; null where MIR knows none.</param>
/// <param name="To">The Type of what takes it; null where MIR knows none.</param>
/// <param name="Operand">The operand's index in <see cref="MirBody.Operands"/>, or -1 when the value is no operand of its list.</param>
/// <param name="Source">The Place the value is read, borrowed or destroyed at, where it has one.</param>
/// <param name="Target">The Place that takes it, where it has one.</param>
/// <param name="Base">For an upcast, the steps from the payload of <paramref name="From"/> up to the base <paramref name="To"/> names, else 0.</param>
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
    /// to it, and its result its own parameter's; a Value callee's as `declared`, a Function Type or a declared signature, states them.</summary>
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

    /// <summary>Gets, per position of the part a projection step selects, the positions of the Type it is selected in (SPEC 15.6.4).</summary>
    /// <param name="types">The Type context.</param>
    /// <param name="type">The Type the step is applied to, in the view asked in.</param>
    /// <param name="step">The step's kind.</param>
    /// <param name="arg">The step's argument.</param>
    /// <returns>The map; no position of the whole for a part behind a raw pointer.</returns>
    internal static PositionMap PartPositions(TyCtxt types, BoundType type, MirProjectionKind step, int arg) => step switch
    {
        MirProjectionKind.Deref or MirProjectionKind.PairLayer or MirProjectionKind.Index or MirProjectionKind.ConstIndex => types.ComponentPositions(type, 0),
        MirProjectionKind.Field when type.Kind is BoundTypeKind.Tuple or BoundTypeKind.Closure => types.ComponentPositions(type, arg),
        MirProjectionKind.Field => types.StoredPositions(type, Binding.OwnPart.Field, arg),
        MirProjectionKind.Downcast => types.StoredPositions(type, Binding.OwnPart.Case, arg),
        MirProjectionKind.Base => types.StoredPositions(type, Binding.OwnPart.Base, arg),
        _ => throw Unlisted("projection", (int)step),
    };

    /// <summary>Gets the flows of a location in evaluation order, empty for none; valid until the next call.</summary>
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
                case MirStatementKind.StorageLive or MirStatementKind.StorageDead or MirStatementKind.FakeRead or MirStatementKind.EndBorrow:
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

    // Whether a Cast gives its operand's value a Type that has its positions: an upcast. A callable erased to its Function Type has none
    // there (SPEC 15.6.4), a number none at all, and a raw pointer's carry no Loan (SPEC 5).
    private static bool Carries(MirCastKind kind) => kind switch
    {
        MirCastKind.Upcast => true,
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
                // A pair binder's exclusive case reborrows the Place (MirBorrows.Reborrowing).
                var reborrowed = rvalue.Op != 0 && cases.Reborrows(body.Operands[rvalue.Start]);
                this.Operand(body, reborrowed ? MirFlowKind.Borrow : MirFlowKind.Value, rvalue.Start, cases.KnownTypeOf(target), target);
                break;
            case MirRvalueKind.Adapt when cases.Adapt(rvalue, out var operation) is var adapted && operation != ConversionBinding.None:
                this.Assign(body, target, adapted);
                break;
            case MirRvalueKind.Ref when (MirRefKind)rvalue.Op != MirRefKind.Raw:
                var reference = cases.KnownType(rvalue.Type)!;
                this.Add(new(MirFlowKind.Borrow, cases.KnownTypeOf(rvalue.Place), reference.Components[0], Source: rvalue.Place));
                this.Add(new(MirFlowKind.Value, reference, cases.KnownTypeOf(target), Target: target));
                break;
            case MirRvalueKind.Cast when Carries((MirCastKind)rvalue.Op):
                this.Operand(body, MirFlowKind.Value, rvalue.Start, cases.KnownTypeOf(target), target);
                ref var upcast = ref this.flows[this.count - 1];
                upcast = upcast with { Base = this.BaseDepth(upcast.From, cases.KnownType(rvalue.Type)) };
                break;
            case MirRvalueKind.Aggregate:
                var shape = Shape(types, rvalue);
                for (var i = 0; i < rvalue.Count; i++)
                {
                    this.Operand(body, MirFlowKind.Value, rvalue.Start + i, cases.KnownType(Component(types, body, shape, i)), default);
                }

                this.Add(new(MirFlowKind.Value, cases.KnownType(rvalue.Type), cases.KnownTypeOf(target), Target: target));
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
                this.Add(new(MirFlowKind.Value, value, value is null ? null : types.DeclaredReceiver(value), Source: call.Operand.Place));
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
            this.Operand(body, MirFlowKind.Value, call.Start + i, cases.KnownType(Signature(types, callee, declared, i, out _)), default);
            if (Template(callee) >= 0)
            {
                ref var input = ref this.flows[this.count - 1];
                input = input with { From = input.From?.Components[0] };
            }
        }

        this.Add(new(MirFlowKind.Call, null, null));
        if (call.Target >= 0 && result is not null)
        {
            this.Add(new(MirFlowKind.Value, cases.KnownType(result), cases.KnownTypeOf(call.Place), Target: call.Place));
        }
    }

    // The steps from an upcast's payload up to the base its target names (SPEC 13.6.1).
    private int BaseDepth(BoundType? source, BoundType? target)
    {
        var depth = 0;
        for (var payload = source?.Components[0]; payload is not null && !ReferenceEquals(payload.Symbol, target?.Components[0].Symbol); depth++)
        {
            payload = AdtDef.Base(types, payload);
        }

        return depth;
    }

    private void Operand(MirBody body, MirFlowKind kind, int operand, BoundType? to, MirPlace target)
        => this.Add(new(kind, cases.KnownTypeOf(body.Operands[operand]), to, operand, body.Operands[operand].Place, target));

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
