// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 4.7: a fixed array, Slice or Array, directly or through a reference: the receivers whose keys are positions.
    private static bool IsSequence(BoundType? type)
        => (type?.SafeReferent ?? type)?.Kind
            is BoundTypeKind.FixedArray or BoundTypeKind.Slice or BoundTypeKind.Array;

    private BoundType? BindElement(BinaryKoto source, BindingScope scope)
    {
        var receiver = this.BindNode(source.Left, scope);
        if (source is IndexKoto)
        {
            if (receiver is { IsPointer: true })
            {
                // SPEC 5.3: p[n] is *(p + n), with a signed offset and no range/from-end form; a zero stride makes it *p.
                // A key that is not an isize, including a range or `^x`, is reported at the key; the access rests on it.
                var offset = this.RequireType(source.Right, scope, BoundType.ISize);
                return offset is not null && this.FitsType(offset, BoundType.ISize) &&
                    KotoHelper.UnwrapParentheses(source.Right) is not (RangeKoto or FromEndIndexKoto)
                    ? Complete(source, receiver!.Components[0]) : this.CompleteDependent(source, source.Right);
            }

            if (receiver is not null && this.TryBindKeyedSelection((IndexKoto)source, scope, receiver, out var keyed))
            {
                return keyed; // SPEC 4.7: a range, ResolvedRange or resolved position key.
            }

            // SPEC 4.7.1: the key of a sequence below is an integer of any Type or a written `^x`, already bound; ownership
            // converts it to an isize element position within the element access's bounds check.
            if (receiver?.SafeReferent is { Kind: BoundTypeKind.FixedArray or BoundTypeKind.Array } && source.Right is not RangeKoto)
            {
                // SPEC 4.7.1: the element Place keeps its stored complete Type.
                return Complete(source, receiver!.Components[0].Components[0]);
            }

            if (receiver?.Kind is BoundTypeKind.Slice or BoundTypeKind.Array && source.Right is not RangeKoto)
            {
                return Complete(source, receiver.Components[0]); // SPEC 4.8.2: the shared element Place.
            }

            // SPEC 3.4.3: the receiver's terminal below every ref, uniq and qualifying pair layer (LayersTerminal after the operand's
            // premises), decided once for the selections below.
            var terminal = receiver is null ? null : this.OperandTerminal(source.Left, receiver);
            if (terminal?.Kind == BoundTypeKind.Dictionary)
            {
                // Before the key is bound: the limit binds it itself, and TryBindIndexer's own check then finds none (PLAN G1137).
                if (this.TryPairTopLimit((IndexKoto)source, scope, out var limited))
                {
                    return limited;
                }

                var key = terminal.Components[0];
                var actual = this.BindNode(source.Right, scope, key);
                // A lookup borrows K itself, including when K is a reference value. A key whose layers reach K is the index call's
                // ref/K argument (KeyBelowLayers); it is never read into a key snapshot.
                if (this.KeyBelowLayers(source.Right.BoundType, key, scope) is { } reached)
                {
                    this.adaptations.Remove(source.Right);
                    actual = reached;
                }

                if (actual is null)
                {
                    return this.CompleteDependent(source, source.Right); // The key's own failure explains the lookup.
                }

                if (!this.CheckTypeUse(actual, key, source.Right, OriginVariance.Covariant, out var failure))
                {
                    return this.FailMismatch(source, source.Right, actual, key, failure);
                }

                return this.TryBindIndexer((IndexKoto)source, scope, terminal, out var indexedDictionary)
                    ? indexedDictionary : this.Fail(source, BindingFailure.Internal);
            }

            if (this.TryBindViewSelection((IndexKoto)source, scope, terminal, out var view))
            {
                return view;
            }

            // SPEC 3.4.3, 4.7.1: a concrete sequence, through every layer, is indexed by position and never through an Indexable
            // conformance (Array states one for generic use); one these arms do not reach yet is the limit below.
            if (!IsSequence(terminal) && this.TryBindIndexer((IndexKoto)source, scope, terminal, out var indexed))
            {
                return indexed; // SPEC 4.7.1: a user Indexable conformance.
            }

            if (receiver is not { Kind: BoundTypeKind.FixedArray, Semantics: SemanticsKind.Owner } && !ReferenceEquals(receiver, BoundType.Never))
            {
                this.BindNode(source.Right, scope);
                if (receiver is null)
                {
                    return this.CompleteDependent(source, source.Left); // The receiver's own failure explains the access.
                }

                // SPEC 3.4.3, 4.7.1: a sequence reached here, such as through reference or pair layers, is an implementation limit
                // (PLAN G179's sequence slice: Place classification reads one layer); any other receiver, including a range key on an
                // Indexable Type, cannot be indexed by the key. A Dictionary terminal never reaches here (its arm above).
                return this.Fail(source, IsSequence(terminal) ? BindingFailure.Unsupported : BindingFailure.NotIndexable);
            }

            if (ReferenceEquals(receiver, BoundType.Never))
            {
                this.BindNode(source.Right, scope);
            }

            this.ReceiverElement(source.Left, receiver, null);
        }
        else
        {
            // A tuple selector is syntax, not a separately evaluated integer operand.
            Complete(source.Right, BoundType.ISize);
            var throughLayers = this.ReceiverThroughLayers(source.Left, receiver);
            receiver = throughLayers ?? receiver;
            this.ReceiverElement(source.Left, receiver, throughLayers);
            if (this.adaptations.TryGetValue(source.Left, out var selection) && selection.Kind == ExpectedAdaptationKind.SharedBorrow)
            {
                receiver = selection.Type;
            }

            if (receiver?.SafeReferent is { Kind: BoundTypeKind.Tuple })
            {
                return this.TryBorrowedTupleElement(source, out var borrowedElement, out _)
                    ? Complete(source, borrowedElement) : this.Fail(source, BindingFailure.TypeMismatch);
            }
        }

        // SPEC 3.1.3, 4.7.1: an element access is no Never form, so a diverging key leaves the element its Type, as an Array's; only a
        // Never receiver, which has no elements, gives none (DECISIONS R5-M159).
        if (ReferenceEquals(receiver, BoundType.Never))
        {
            return Complete(source, BoundType.Never);
        }

        if (!this.TryType(source, out var element, out _))
        {
            // SPEC 3.4.3, 12.5.1: only a Tuple or a fixed array has these elements; one reached through further layers is not implemented.
            var core = receiver is null ? null : this.OperandTerminal(source.Left, receiver);
            var limit = core is null || (!ReferenceEquals(core, receiver) && core.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray);
            return this.Fail(source, limit ? BindingFailure.Unsupported : BindingFailure.TypeMismatch);
        }

        return Complete(source, element);
    }

    // SPEC 4.7.1, 3.4.3, 10.2: the Type below the safe value-reference layers of a written key (LayerBelow) that first fits the key
    // Type K, where the key itself does not: the index call's ref/K parameter then takes the key as one shared reference to it (an
    // existing ref/K Reborrowed, more layers by the shared-reference row); null for a key of Type K or one whose layers never reach it.
    private BoundType? KeyBelowLayers(BoundType? written, BoundType key, BindingScope scope)
    {
        if (written is null || this.IsSubtype(written, key))
        {
            return null;
        }

        for (var type = written; this.LayerBelow(type, scope) is { } below; type = below)
        {
            if (this.IsSubtype(below, key))
            {
                return below;
            }
        }

        return null;
    }
}
