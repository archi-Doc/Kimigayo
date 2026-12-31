// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // Requirement Items retain the requirement declaration, the conforming Self and its bound declaring Contract.
    // These are type-level bindings, not a captured receiver or an implementation chosen by a later name lookup.
    private BoundType? BindRequirementItem(Koto use, RequirementGroup group, BindingScope scope, BoundType? required = null, bool erase = false)
    {
        if (this.MemberSideOf((MemberAccessKoto)ReferenceName(use)) != MemberSide.Type)
        {
            return this.FailBoundMethodValue(use, HirTables.Symbol(KotoHelper.UnwrapParentheses(use))?.Declaration); // The group holds no symbol: the use's.
        }

        BoundType? selected = null;
        var count = group.Members.Count;
        var signatures = this.typeScratch.Rent(count);
        var applicable = this.flagScratch.Rent(count);
        Array.Clear(applicable, 0, count);
        try
        {
            var pending = false;
            var matches = 0;
            for (var i = 0; i < count; i++)
            {
                var member = group.Members[i];
                if (member.Declaration is not FunctionKoto { GenericArguments.Count: 0 } function || function.Origins.Count != 0)
                {
                    return this.Record(use, BindingRequirement.Unsupported, []);
                }

                var contract = group.Contracts[i];
                var item = this.types.Intern(BoundTypeKind.FunctionItem, member, SemanticsKind.Owner, [group.Self, contract.Type!]);
                var signature = this.FunctionItemSignature(item);
                signatures[i] = signature is null ? null : this.ContractType(signature, scope);

                // SPEC 10.5.3, 15.6.1, 10.1: a member applies by its signature's structure, in the view of `scope`; the selected one's Origins, and
                // its structure in `scope` itself, are judged by the erasure below, at an `F` by its Callable proof.
                if (required is not null && (signatures[i] is null || !this.ErasureSignatureFits(item, required, use, scope.SelectionView)))
                {
                    continue;
                }

                var proof = this.ProveConstraint(group.Self, contract, scope, use);
                if (proof == ConstraintProof.Error)
                {
                    this.RequireConstraint(use, proof, this.capabilityMode);
                    return null;
                }

                pending |= proof == ConstraintProof.Unknown;
                if (proof == ConstraintProof.Proven && this.Accessible(member, scope))
                {
                    selected = item;
                    applicable[i] = true;
                    matches++;
                }
            }

            if (pending || matches != 1)
            {
                // A reference use, no call: each earlier failure returns, so the record is always written (R7-E3 E3b delta 2.4); a Pending
                // outcome records no candidate (R7-M62).
                var flags = required is not null ? CandidateFlags.CallableSignature | CandidateFlags.ReferenceSignature : CandidateFlags.UnfixedReference;
                for (var i = 0; !pending && i < count; i++)
                {
                    if (matches == 0 || applicable[i])
                    {
                        this.CandidateFacts((FunctionKoto)group.Members[i].Declaration, null, flags, signatures[i] is { } signature ? (use, signature, required) : null);
                    }
                }

                this.Record(use, pending ? BindingRequirement.UnprovenConstraint : matches == 0 ? BindingRequirement.NoApplicableCandidate : BindingRequirement.Ambiguous, CollectionsMarshal.AsSpan(this.candidateFacts));
                this.candidateFacts.Clear();
                return null;
            }
        }
        finally
        {
            this.typeScratch.Return(signatures, clearArray: true);
            this.flagScratch.Return(applicable, clearArray: true);
        }

        if (DirectCallOnly((FunctionKoto)selected!.Symbol!.Declaration))
        {
            return this.Record(use, BindingRequirement.DirectCallFunctionValue, []);
        }

        // SPEC 23.1.2 (PLAN G2428): a part of the requirement's signature without a Type, as a name that is not found, leaves the Item without a signature:
        // the reference rests on that part.
        var requirement = (FunctionKoto)selected.Symbol.Declaration;
        if (this.FunctionItemSignature(selected) is null)
        {
            return this.CompleteUntyped(use, IncompleteSignature(requirement));
        }

        // SPEC 10.5, 8.4: the requirement's own Constraints, as any referenced function's (FormFunctionItem).
        var stated = this.CheckConstraints(requirement.TypeConstraints, ReferenceSubstitution(requirement, selected.Components[1], default, default) with { Self = selected.Components[0] }, scope, use);
        if (stated != ConstraintProof.Proven)
        {
            this.RequireClauses(use, stated, this.capabilityMode);
            return null;
        }

        if (this.CompleteFunctionItem(use, selected) is null)
        {
            return null; // A requirement member is never `#Unsupported` (KimiLibraryShapeTest L11).
        }

        return !erase || required is null ? selected : this.ErasePart(use, selected, required) ? required : null;
    }

    // SPEC 10.5.3, 7.3.4 (R7-M221): whether BindRequirementItem selects among a requirement reference's members by an expected Type
    // (`required`): two or more members, referenced through the Type. One member binds without it, and a value-side use, which forms no
    // bound-method value, fails with it or without.
    private bool RequirementNeedsSignature(Koto use, RequirementGroup group)
        => group.Members.Count > 1 && this.MemberSideOf((MemberAccessKoto)ReferenceName(use)) == MemberSide.Type;

    private CallPlan? RequirementItemContext(BoundType item, FunctionKoto function, BoundType result)
    {
        if (item.Components.Count != 2)
        {
            return null;
        }

        var self = item.Components[0];
        var contract = this.BoundContractReference(item.Components[1]);
        var inputs = this.originScratch.Rent(InputOriginCount(function));
        try
        {
            for (var i = 0; i < InputOriginCount(function); i++)
            {
                inputs[i] = this.OriginAtom(function, OriginKind.Input, i);
            }

            var operations = new BoundArgumentOperation[function.Parameters.Count];
            for (var i = 0; i < operations.Length; i++)
            {
                var parameter = this.ItemType(HirTables.TypeOf(function.Parameters[i].Type)!, item, function)!;
                operations[i] = new(function.Parameters[i].Type, parameter, parameter, ArgumentOperationKind.Value, ArgumentAdaptation.Exact, ParameterIndex: i);
            }

            var context = new CallPlan();
            context.Set(this, item.Symbol!, result, null, [], [], conformingType: self, declaringType: contract.Type!, inputOrigins: inputs.AsSpan(0, InputOriginCount(function)), operations: operations);
            context.RequirementContract = contract;
            return context;
        }
        finally
        {
            this.originScratch.Return(inputs, clearArray: true);
        }
    }
}
