// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Raw Origins, steps (SPEC 5.7, 5.2.1 condition 3; DECISIONS BU-24, BU-41, BU-46, BU-113; contract in Binding.RawOrigins.cs): the
// authority a raw layer's Origin can keep, which retention and the TyCtxt views read after Binding: by its kind (StepOf) and a layer an
// instance stores (by WrittenAt, the Type its declaration writes there; the step from the layer its declaration states, DeclaredStep,
// which the hold walk reads).
public sealed partial class Binding
{
    // SPEC 5.7, 5.2.1 condition 3 (DECISIONS BU-24; R4's constraint 2): the authority a raw layer's Origin can keep where no declaration
    // states the layer, by its kind: none Unstated, `self` Own, `static` Static, any other Exclusive, never Shared by default, since a
    // borrow formed anywhere may keep an exclusive Loan of what the Origin covers. Unbound, left by a reported error, is Unstated, as is
    // Unstated, a kept part's layer its declaration writes without `during` (DECISIONS BU-46).
    internal static HoldStep StepOf(BoundOrigin? raw) => raw?.Kind switch
    {
        null or OriginKind.Unbound or OriginKind.Unstated => HoldStep.Address,
        OriginKind.Holder => HoldStep.Own,
        OriginKind.Static => HoldStep.Static,
        OriginKind.ConstraintSet => HoldStep.Exclusive, // DECISIONS BU-100: a fixed unknown Origin, as any other.
        _ => HoldStep.Exclusive,
    };

    // SPEC 5.7 Calls ("for self, the holding value's Type"; the owner's Q2 (a)): what a `during self` layer of a stored part admits past
    // it besides its pointee, the one reading of it, which RawHoldings publishes to every reader as row 13's entries: the holding instance's
    // Type arguments by their actual Types (`arguments`), or, where the instance has an Origin argument, the write fact instead (true): any
    // value at each of them.
    internal static bool SelfAdmitted(BoundType? holder, out IReadOnlyList<BoundType> arguments)
    {
        var write = holder is { OriginArguments.Count: > 0 };
        arguments = write || holder is null ? [] : holder.Components;
        return write;
    }

    // DECISIONS BU-58: the Type an instance's declaration writes (WrittenType) at a struct's Field `part`, or at the payload an enum's
    // Case `part` selects by the first position, then at the inline positions below it, while it is a Tuple, a fixed array or a raw layer
    // (Written): null at or past any other Type (a Type parameter, a pair layer, a nominal, an open
    // projection) and where the declaration writes no such part (`writes` false; an enum's [] is null). Monotone from a part's first
    // positions; it reads the declaration only, never an instance's kept part, in O(|positions|).
    internal static BoundType? WrittenAt(BoundType instance, int part, ReadOnlySpan<int> positions, out bool writes)
    {
        var adt = instance.Symbol?.Adt;
        var structure = AdtDef.IsStruct(instance);
        var written = WrittenType(structure ? (uint)part < (uint)adt!.Fields.Length ? adt.Fields[part] : null
            : adt is not null && (uint)part < (uint)adt.Cases.Length && adt.Cases[part] is { } selected && positions.Length > 0 &&
                (uint)positions[0] < (uint)selected.Payload.Length ? selected.Payload[positions[0]] : null);
        writes = written is not null;
        for (var i = structure ? 0 : 1; i < positions.Length && written is not null; i++)
        {
            written = InlinePart(written, positions[i]);
        }

        return Written(written);
    }

    // A raw Origin as its signature writes it (DECISIONS BU-113): `x.s` denotes the slot argument of x's declared Type (the declaration's
    // own slot for `self.s`, the projection itself for an input whose Type omits it); any other Origin is itself.
    private static BoundOrigin? SlotArgument(BoundOrigin? origin)
        => origin is { Kind: OriginKind.Input, TargetSlot: >= 0, Occurrence.BoundType: { } instance } &&
            (uint)origin.TargetSlot < (uint)instance.OriginArguments.Count ? instance.OriginArguments[origin.TargetSlot] : origin;

    // The declared slot a raw Origin names: an Input atom's target slot (a projection `x.s` whose slot argument is omitted) with the
    // Type of the input it projects (`instance`), a declaration's own slot (no instance: its declaration's cases); null for any other.
    private static OriginParameter? NamedSlot(BoundOrigin? atom, out BoundType? instance)
    {
        instance = atom?.Kind == OriginKind.Input ? atom.Occurrence?.BoundType : null;
        return atom switch
        {
            { Kind: OriginKind.Input, Occurrence.BoundType.Symbol.Schema: { } schema } when (uint)atom.TargetSlot < (uint)schema.Origins.Count
                => schema.Origins[atom.TargetSlot],
            { Kind: OriginKind.Parameter, Slot: >= 0, Binder: DeclarationContainerKoto { BoundSymbol.Schema: { } schema } }
                when atom.Slot < schema.Origins.Count => schema.Origins[atom.Slot],
            _ => null,
        };
    }

    // The component a Tuple's or fixed array's inline position selects; null for any other Type or none.
    private static BoundType? InlinePart(BoundType? type, int position)
        => type is { Kind: BoundTypeKind.Tuple } && (uint)position < (uint)type.Components.Count ? type.Components[position]
            : type is { Kind: BoundTypeKind.FixedArray } ? type.Components[0] : null;

    // BU-35's `written` (DECISIONS BU-58): a Type a declaration writes while it is a Tuple, a fixed array or a raw layer, the one form
    // WrittenAt and the hold walk (Held) read; null for any other.
    private static BoundType? Written(BoundType? written)
        => written is { IsPointer: true } || written?.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray ? written : null;

    private static bool AnyExclusive(ReadOnlySpan<RawMember> members)
    {
        foreach (var member in members)
        {
            if (member.Exclusive)
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 5.2.1 condition 3, 15.6.4 item 1 (Z6's R5.10): whether an Origin's members where it is bound keep only shared Loans: answered,
    // a member, none exclusive. MayWrite's "no write authority" reads this rule.
    private static bool SharedOnly(bool complete, ReadOnlySpan<RawMember> members) => complete && members.Length > 0 && !AnyExclusive(members);

    // SPEC 5.7 Origins, Authority (DECISIONS BU-113; Z6's B3): the members of an Input or Parameter Origin where it is bound, as AtomMembers
    // reads it: a Type's own slot's keepers within Self (each kept referent, exclusive where the slot is `uniq` in some case), a
    // function's Origin within its declared inputs (BinderInputs); none where the slot argument is no Origin a reader reads (StepOf);
    // false for any other binder (an accessor's or a Closure's own Origin, which has no declared signature here).
    private bool BinderMembers(BoundOrigin raw, List<RawMember> members)
    {
        var origin = SlotArgument(raw)!;
        if (origin is { Kind: OriginKind.Parameter, Binder: DeclarationContainerKoto { BoundSymbol: { Schema: not null } declaration } })
        {
            var self = this.SelfType(declaration);
            return this.RawMembers(origin, new ReadOnlySpan<BoundType>(in self), members);
        }

        return origin is { Kind: OriginKind.Input or OriginKind.Parameter, Binder: FunctionKoto { IsDestructor: false, BoundSymbol: { } function } }
            ? this.RawMembers(origin, this.BinderInputs(function), members) : StepOf(origin) != HoldStep.Exclusive;
    }

    // A function's declared inputs (TyCtxt.Signature), read in place into retentionBinderInputs: the one reading BinderMembers takes of
    // where its Origins are bound.
    private ReadOnlySpan<BoundType> BinderInputs(BindingSymbol function)
    {
        var inputs = this.retentionBinderInputs;
        inputs.Clear();
        _ = this.types.Signature(function, null, -1, out var count);
        for (var i = 0; i < count; i++)
        {
            if (this.types.Signature(function, null, i, out _) is { } input)
            {
                inputs.Add(input);
            }
        }

        return CollectionsMarshal.AsSpan(inputs);
    }

    // SPEC 5.2.1 condition 3 (the owner's 「Loan 要求で上限 (推奨)」; design-final §15): the step of a raw layer an instance stores (`layer`,
    // in its kept part), capped by the layer its declaration states there (`declared`), whose slot the substitution replaces: Shared when
    // the declaration states the layer with a slot whose Loan requirement is `ref` in every case the holding instance (`holder`) selects
    // (SPEC 15.3.5, DECISIONS BU-44), since a pointer read from it has read authority only; any other is the kind of its Origin under the
    // instance's substitution (`self` the holder's own step, an Unbound slot argument Unstated). A layer a Type argument supplies
    // (`declared` null) is no layer the declaration states, so no cap reads it: it has the kind of the Origin the argument states, as any
    // layer no declaration states (a pair slot's argument states none, TyCtxt.PairBinding). The hold walk (RawHoldings) reads this rule.
    private HoldStep DeclaredStep(BoundType layer, BoundType? declared, BoundType? holder)
        => NamedSlot(declared?.RawOrigin, out _) is { } slot && this.RequirementAt(slot, holder).Strongest == LoanRequirement.Ref
            ? HoldStep.Shared : StepOf(layer.RawOrigin);
}
