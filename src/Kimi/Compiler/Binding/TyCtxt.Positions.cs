// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The positions of a Type, published to the MIR analyses (SPEC 15.6.4; contract in Binding.Positions.cs).
internal sealed partial class TyCtxt
{
    // Whether a Type has too many positions to list, which is not to have none: a reader asks it first and records a located limit; the members below throw.
    internal bool PastPositionLimit(BoundType? type) => binding.PastPositionLimit(type);

    // Whether a Type has a position, its pair layers' among them, so in no view more than this says; its list is not formed for it.
    internal bool HasPosition(BoundType? type) => type is not null && binding.HasPosition(type);

    // A Type's positions in Type order, places that agree in what an entry says once, empty for none; valid for the pass.
    internal ReadOnlySpan<OriginPlace> Positions(BoundType? type) => binding.Positions(type);

    // The position at one of a Type's own places, those of no component, in Type order.
    internal int OwnPosition(BoundType type, int place) => binding.OwnPosition(type, place);

    // The positions of `type` that those of its component `index` stand for (a layer's target, an element, a Tuple element, a capture).
    internal PositionMap ComponentPositions(BoundType type, int index) => binding.ComponentPositions(type, index);

    // The positions of `type`, each standing for itself.
    internal PositionMap OwnPositions(BoundType type) => binding.OwnPositions(type);

    // Which positions of two Types that agree modulo Origins stand at one place, those of what `taken` is a reference to where `behind`; false where they do not.
    internal bool PairPositions(BoundType given, BoundType taken, bool behind, List<PositionPair> pairs) => binding.PairPositions(given, taken, behind, pairs);

    // The same of an upcast, by the map of the base that its target's payload is.
    internal bool PairUpcast(BoundType given, BoundType taken, in PositionMap bases, List<PositionPair> pairs) => binding.PairUpcast(given, taken, bases, pairs);

    // The positions of a declared Type that those of a stored part stand for; `stored`, the part's Type in the reader's scope and its `view`.
    internal PositionMap StoredPositions(BoundType type, Binding.OwnPart part, int index, BoundType stored, ReadOnlySpan<PairCase> view)
        => binding.StoredPositions(type, part, index, stored, view);

    // Whether an Origin that a call's signature names is the callee's own, no atom of `body` at the call.
    internal bool IsCalleeOrigin(BoundOrigin origin, BindingSymbol? callee, ExecutableBody body) => binding.IsCalleeOrigin(origin, callee, body);

    // Whether a body around a nested definition has an Origin; none has `static`.
    internal bool IsAround(BoundOrigin origin, BindingSymbol definition) => origin.Kind != OriginKind.Static && !binding.IsCalleeOrigin(origin, null, definition.DeclaringBody);

    // What `origin`, one that a Closure's definition states by an Origin argument of its Type, is in the call signature that the value reads (SPEC 15.8.2;
    // Binding.ClosureSignature), through the reference it is called by; null for any other Origin or callable.
    internal BoundOrigin? SignatureOrigin(BoundType callee, BoundOrigin origin)
    {
        var value = callee is { Kind: BoundTypeKind.Semantics } ? callee.Components[0] : callee;
        return ClosureDef.Of(value)?.EnvironmentType is { } definition && binding.ArgumentImage(origin, definition, value) is var image && !ReferenceEquals(image, origin) ? image : null;
    }

    /// <summary>Gets the Type a value call's callee declares for the reference it is called through (SPEC 7.7.3, 15.8.2): a Closure's own
    /// environment, as its definition states it, over its receiver Origin, which its result may name both; the reference itself for any other
    /// callable, whose result names none of it.</summary>
    /// <param name="callee">The callee operand's Type: one reference to the callable, or the callable.</param>
    /// <returns>The declared Type.</returns>
    internal BoundType DeclaredReceiver(BoundType callee)
        => callee is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref or SemanticsKind.Uniq } && callee.Components[0] is { Kind: BoundTypeKind.Closure, Symbol.Declaration: FunctionKoto closure } value
            ? binding.ClosureReceiver(closure, callee.Semantics, this.ClosureEnvironment(value) ?? value) : callee;
}
