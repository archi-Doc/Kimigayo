// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Raw Origins, written forms (SPEC 5.7 Origins; DECISIONS BU-24; contract in Binding.RawOrigins.cs): the Origin a raw layer's `during`
// writes (WrittenRawOrigin), the slot a written projection names (WrittenProjection) and their one judgment (InvalidRawOrigin), made once
// for every position after the last requirement fixed point (JudgeRawOrigin, from ValidateOriginRequirements).
public sealed partial class Binding
{
    // SPEC 3.3.2, 5.7 Origins (S1-h44, S2-h23, S2-h24; DECISIONS BU-24): a raw layer's `during` states only the owning mark: the bare
    // `self` (no Origin arguments; a parenthesized `(self)` is its operand, F.8) on a layer in inline storage (a Field's or Case payload's
    // Type or a Tuple or fixed-array element of one) names the holding value (Holder). Every other written Origin, any name, projection,
    // `static` or meet, and `self` anywhere else, is one InvalidOriginBinding_Kd at the layer with no name lookup; null then.
    private BoundOrigin? WrittenRawOrigin(TypeSemanticsKoto annotation, Koto use)
    {
        var written = annotation.OriginExpression is { } expression ? KotoHelper.UnwrapParentheses(expression) : null;
        var name = written is null ? annotation.OriginName : (written as IdentifierNameKoto)?.IdentifierName;
        if (name != "self" || annotation.OriginArguments is not null || StorageType(annotation) is null || !InlineStorage(annotation))
        {
            return this.FailOrigin(use);
        }

        for (var node = annotation.OriginExpression; node is not null; node = (node as ParenthesizedKoto)?.Operand)
        {
            node.BindingState = BindingState.Resolved;
            node.BoundOrigin = BoundOrigin.Holder;
        }

        return BoundOrigin.Holder;

        static bool InlineStorage(Koto node)
        {
            while (node.Parent is ParenthesizedTypeKoto or TupleTypeKoto ||
                (node.Parent is FixedArrayTypeKoto array && ReferenceEquals(array.ElementType, node)))
            {
                node = node.Parent;
            }

            var field = node.Parent is VariableKoto variable && ReferenceEquals(variable.TypeKoto, node);
            return node.Parent is SyntaxFormKoto { Akind: KotoKind.EnumCase } || field;
        }
    }

    // The slot a written projection `x.s` names (SPEC 5.7 Origins: it belongs to that slot's keepers) with the Type whose slot it is
    // (`instance`); null for any other written form.
    private OriginParameter? WrittenProjection(TypeSemanticsKoto annotation, Koto use, BindingScope scope, out BoundType? instance)
    {
        instance = null;
        if (annotation.OriginExpression is not MemberAccessKoto { Left: IdentifierNameKoto input, Right: IdentifierNameKoto target } ||
            this.OriginCandidate(input.IdentifierName, use, scope, out _, out instance, out _) is not true)
        {
            return null;
        }

        var slot = ProjectedSlot(ref instance, target.IdentifierName);
        return slot < 0 ? null : instance!.Symbol!.Schema!.Origins[slot];
    }

    private BoundOrigin? FailOrigin(Koto use)
    {
        this.Record(use, BindingFailure.InvalidOrigin, []);
        return null;
    }

    // SPEC 5.7 (DECISIONS BU-24; the re-read's R2 (a)): the one judgment of a written raw Origin, made after the last requirement fixed
    // point for every position (ValidateOriginRequirements), from the written form: the slot it names, through a projection `x.s` too
    // (WrittenProjection over the annotation's scope), whatever binds that slot.
    private void JudgeRawOrigin(TypeSemanticsKoto annotation, BoundOrigin raw)
    {
        var projected = this.WrittenProjection(annotation, annotation, this.ConstraintScope(annotation), out var instance);
        this.InvalidRawOrigin(annotation, raw, projected, instance);
    }

    // SPEC 5.7 (design-final §5, U1): a written raw Origin belongs to a borrow. The slot it names (a projection's, `projected` of
    // `instance`; an Input atom's target; a declared slot) must not be Phantom in any case its Type selects, or its declaration admits
    // (SPEC 15.3.5, 8.15.2; DECISIONS BU-44: InvalidOrigin with the slot and those cases), and a universal name or an input's outer Origin
    // must belong to some borrow among its binder's inputs (RawMembers), else it is InvalidOrigin, or a located Unsupported_Kd when the
    // input whose Origin it is is a pair layer admitting a non-borrow case (U1). A rejected Origin stays published: no step or reader
    // needs it valid. Whether `node` failed.
    private bool InvalidRawOrigin(Koto node, BoundOrigin raw, OriginParameter? projected, BoundType? instance)
    {
        if (raw.Kind == OriginKind.ConstraintSet)
        {
            // DECISIONS BU-100: SPEC 5.7 does not settle whether an unrelated Constraint set's slot keeps raw authority (STATUS).
            this.Fail(node, BindingFailure.Unsupported);
            return true;
        }

        if ((projected ?? NamedSlot(raw, out instance)) is { } slot && this.RequirementAt(slot, instance).Weakest == LoanRequirement.None)
        {
            this.RecordFailingCase(node, slot, instance, LoanRequirement.None);
            return true;
        }

        if (raw is not { Kind: OriginKind.Input or OriginKind.Parameter, Binder: FunctionKoto or PropertyAccessorKoto or FunctionTypeKoto } ||
            NamedSlot(raw, out _) is not null || this.HasMember(raw, raw.Binder))
        {
            return false;
        }

        var pair = raw is { Kind: OriginKind.Parameter, Slot: < 0 };
        for (var i = 0; i < InputCount(raw.Binder) && !pair; i++)
        {
            pair = this.BoundInputType(raw.Binder, i) is { } input && TryPairLayer(input, out _, out _) && ReferenceEquals(this.OuterOrigin(input), raw);
        }

        if (pair)
        {
            this.Fail(node, BindingFailure.Unsupported);
        }
        else
        {
            this.Record(node, BindingFailure.InvalidOrigin, []);
        }

        return true;
    }

    // Whether `origin` belongs to some borrow among `binder`'s inputs (RawMembers).
    private bool HasMember(BoundOrigin origin, Koto binder)
    {
        var count = InputCount(binder);
        var inputs = this.RentTypes(count);
        try
        {
            var known = 0;
            for (var i = 0; i < count; i++)
            {
                if (this.BoundInputType(binder, i) is { } input)
                {
                    inputs[known++] = input;
                }
            }

            // An incomplete walk reached a slot the Origin binds, which a keeper cycle follows: it belongs to that slot's borrows.
            var start = this.rawMembers.Count;
            var member = !this.RawMembers(origin, inputs.AsSpan(0, known), this.rawMembers) || this.rawMembers.Count > start;
            this.rawMembers.RemoveRange(start, this.rawMembers.Count - start);
            return member;
        }
        finally
        {
            this.typeScratch.Return(inputs, clearArray: true);
        }
    }
}
