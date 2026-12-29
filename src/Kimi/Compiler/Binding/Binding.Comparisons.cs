// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 13.4: every safe value-reference layer of an operand is followed to the terminal Type; a string comparison operand is
    // one whose terminal Type is string.
    [return: NotNullIfNotNull(nameof(type))]
    internal static BoundType? ComparisonReferent(BoundType? type) => ComparisonReferent(type, out _);

    // SPEC 3.4.3, 13.4: the terminal Type below every ref and uniq layer of a Type, and the number of those layers.
    [return: NotNullIfNotNull(nameof(type))]
    internal static BoundType? ComparisonReferent(BoundType? type, out int layers)
    {
        layers = 0;
        while (type?.SafeReferent is { } referent)
        {
            layers++;
            type = referent;
        }

        return type;
    }

    // SPEC 3.4.3, 8.2.3, 13.4, 13.5.5: the Type a built-in operator's operand or a selection's receiver denotes, in the operand's scope, in
    // one order: its Type as the scope's premises make it (CallableContractType: its associated projections normalized, then its identity
    // premises substituted, the premising MirTypes.Premised reads through TyCtxt.Premised), then below each of its ref, uniq and qualifying
    // pair layers: the one statement of it, which TyCtxt.OperandTerminal publishes to the MIR builder. Premises change only abstract
    // parts, so a Type without one is its own image; the Contract environment's rewrite of a closed Type's Origins alone is not applied,
    // as no premise is in it (MirTypes.Agree ignores Origins). Each step descends into a component of the Type, so the walk ends within
    // the Type's height (IMPL A.4) and needs no limit of its own.
    internal BoundType OperandTerminal(Koto operand, BoundType type)
    {
        // A Type without an abstract part has no pair layer and no premise.
        var scope = type.HasAbstractPart ? this.ConstraintScope(operand) : null;
        return scope is null ? ComparisonReferent(type) : this.LayersTerminal(this.CallableContractType(type, scope), scope);
    }

    // SPEC 3.4.3: the Type below the ref, uniq and qualifying pair layers of `type` in `scope`, in any order: the one walk of the safe
    // value-reference layers, shared by an operand's terminal, a value read's (ReadTypeReferent), a receiver's through several layers
    // (ReceiverThroughLayers) and the shared-reference row's (SharedReferenceThroughLayers), one LayerBelow each step. It ends within the
    // Type's height.
    private BoundType LayersTerminal(BoundType type, BindingScope scope)
    {
        while (this.LayerBelow(type, scope) is { } below)
        {
            this.termWalks++;
            type = below;
        }

        return type;
    }

    // SPEC 3.4.3, 13.5.5: the referent below one safe value-reference layer (ref, uniq, or a pair layer whose admitted set in `scope` lies
    // in value or valueborrow), or null for any other Type: also the referent an update locates its receiver at (BindPropertyUpdate). A
    // layer admitting no case ends the walk (stopped: it has no node to rest; its operand's consumer would; PLAN G750).
    private BoundType? LayerBelow(BoundType type, BindingScope scope)
        => type.SafeReferent ?? (this.FollowablePair(type, scope, out var target) is { } admitted && admitted != SemanticsMask.None ? target : null);

    private BoundType? CompleteComparison(
        BinaryKoto binary, BoundType left, BoundType right, BindingScope scope, OperatorApplicability decision)
    {
        if ((ReferenceEquals(ComparisonReferent(left), BoundType.String) || ReferenceEquals(left, BoundType.Never)) &&
            (ReferenceEquals(ComparisonReferent(right), BoundType.String) || ReferenceEquals(right, BoundType.Never)))
        {
            this.CompareInPlace(binary.Left, this.StringThroughLayers(binary.Left, left));
            this.CompareInPlace(binary.Right, this.StringThroughLayers(binary.Right, right));
            return Complete(binary, BoundType.Boolean);
        }

        // SPEC 3.5.3: Unit behind ref and uniq layers alone is read; one below a pair layer is inspected (OperandTerminal follows it).
        if (!ReferenceEquals(left, BoundType.Unit) && ReferenceEquals(ComparisonReferent(left), BoundType.Unit))
        {
            this.adaptations[binary.Left] = new(ExpectedAdaptationKind.ReferentRead, BoundType.Unit);
        }

        if (!ReferenceEquals(right, BoundType.Unit) && ReferenceEquals(ComparisonReferent(right), BoundType.Unit))
        {
            this.adaptations[binary.Right] = new(ExpectedAdaptationKind.ReferentRead, BoundType.Unit);
        }

        var operand = right;
        left = this.OperandTerminal(binary.Left, left);
        right = this.OperandTerminal(binary.Right, right);

        // SPEC 13.4, 3.8: the terminal Types are equal under the Type relation, which relates Never only to itself, or one operand is Never:
        // the right one's own Type here, as applicability fitted a Never left one to the right; a Never terminal below a layer is ordinary.
        if (!ReferenceEquals(operand, BoundType.Never) &&
            !(left.IsPointer && this.SameStructuralPart(left, right)) && // SPEC 5.1: two pointers are compared whatever Origins their pointees name.
            !this.IsSubtype(this.RegionValuesAt(right, binary.Right), this.RegionValuesAt(left, binary.Left), out var failure))
        {
            if (this.CommonOriginType(left, right, binary, out _) is not { } common)
            {
                // The operand the other gave its Type is the one that does not fit. Two that differ in Origins alone are the located limit (SPEC 13.4).
                var (misfit, actual, other) = ReferenceEquals(decision.ExpectedOperand, binary.Left) ? (binary.Left, left, right) : (binary.Right, right, left);
                return this.SameStructuralPart(left, right) && this.RestedFit(binary, other, failure) is null ? this.Record(binary, BindingRequirement.Unsupported, [])
                    : this.FailMismatch(binary, misfit, actual, other, failure);
            }

            left = common;
        }

        var integer = decision.Requirement?.Contract == this.Library.PrimitiveInteger && decision.Proof == ConstraintProof.Proven;
        return left.Kind == BoundTypeKind.Primitive || left.IsPointer || integer
            ? Complete(binary, BoundType.Boolean) : this.BindContractComparison(binary, left, scope);
    }

    // Applicability has already performed the exact proof; this owner now constructs only the selected comparison call.
    private BoundType? BindContractComparison(BinaryKoto binary, BoundType self, BindingScope scope)
    {
        var equality = binary.Akind is KotoKind.EqualsEquals or KotoKind.ExclamationEquals;
        var contract = this.Library.GetSymbol(equality ? KimiDeclarationId.Equatable : KimiDeclarationId.Comparable)!;
        var tupleOperator = self.Kind == BoundTypeKind.Tuple;
        var name = equality ? "equals" : "compare";
        if (contract.Contract is not { } shape || !shape.MembersByName.TryGetValue(name, out var members) || members.Count != 1)
        {
            return this.Record(binary, BindingRequirement.InvalidConstraint, []);
        }

        var call = this.BindSelectedRequirement(binary, HirTables.ComparisonStorage(binary), [binary.Left, binary.Right], self, members[0].Contract, null, members[0].Symbol, null, scope, tupleOperator);
        HirTables.WriteComparisonStorage(binary, call);
        HirTables.WriteComparisonActive(binary, call is not null && this.CallOf(call) is not null);
        return HirTables.ComparisonActive(binary) ? Complete(binary, BoundType.Boolean) : this.CompleteUntyped(binary, call);
    }
}
