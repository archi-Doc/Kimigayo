// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The positions of a Type, published to the MIR analyses (SPEC 15.6.4; contract in Binding.Positions.cs).
internal sealed partial class TyCtxt
{
    // A Type's positions in Type order, empty for none; valid for the pass.
    internal ReadOnlySpan<OriginPlace> Positions(BoundType? type) => binding.Positions(type);

    // The positions of `type` that those of its component `index` stand for (a layer's target, an element, a Tuple element, a capture).
    internal PositionMap ComponentPositions(BoundType type, int index) => binding.ComponentPositions(type, index);

    // The positions of `type`, each standing for itself.
    internal PositionMap OwnPositions(BoundType type) => binding.OwnPositions(type);

    // The positions of a declared Type that those of a stored part stand for; `stored`, the part's Type in the reader's scope and its `view`.
    internal PositionMap StoredPositions(BoundType type, Binding.OwnPart part, int index, BoundType stored, ReadOnlySpan<PairCase> view)
        => binding.StoredPositions(type, part, index, stored, view);

    // Whether an Origin that a call's signature names is the callee's own, no atom of `body` at the call.
    internal bool IsCalleeOrigin(BoundOrigin origin, BindingSymbol? callee, ExecutableBody body) => binding.IsCalleeOrigin(origin, callee, body);

    /// <summary>Gets the Type a value call's callee declares for the reference it is called through (SPEC 7.7.3, 15.8.2): a Closure's own
    /// environment, as its definition states it, over its receiver Origin, which its result may name both; the reference itself for any other
    /// callable, whose result names none of it.</summary>
    /// <param name="callee">The callee operand's Type: one reference to the callable, or the callable.</param>
    /// <returns>The declared Type.</returns>
    internal BoundType DeclaredReceiver(BoundType callee)
        => callee is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref or SemanticsKind.Uniq } && callee.Components[0] is { Kind: BoundTypeKind.Closure, Symbol.Declaration: FunctionKoto closure } value
            ? binding.ClosureReceiver(closure, callee.Semantics, this.ClosureEnvironment(value) ?? value) : callee;
}
