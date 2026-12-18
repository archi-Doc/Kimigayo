// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private static bool TryConditionalBlock(SyntaxFormKoto syntax, out CodeBlockKoto block)
    {
        block = (syntax.Operands.Length == 3 ? syntax.Operands[2] as CodeBlockKoto : null)!;
        return block is not null;
    }

    private BindingScope DeclarationScope(BindingSymbol symbol)
        => symbol.ConditionalDeclaration is { } syntax ? this.scopes[syntax] : symbol.Scope;

    private BoundType? MemberType(BoundType type, BoundType? declaringType)
        => declaringType is null ? type : this.StoredType(type, declaringType);

    // SPEC 9.7.1, 8.6.4: the occurrence of the Type declaring a call's candidate, whose components the candidate's container slots
    // take (FixCallSlots): a requirement candidate's is the Type of the Contract reference it is tried under (ContractReferenceType, the
    // owning inverse: a bound reference's Type, a declaration's SelfType); otherwise the callee's published declaring Type, an import's
    // environment or the owner's own Type; null where none. It is an image of the call, so it is decided in normal form in the caller's
    // scope (ContractType, selfcall SF-18): the frame's seeded container slots and every Declaring read meet one normal value.
    private BoundType? CallDeclaringType(in CallEvaluation evaluation, BindingSymbol member, int index)
        => (evaluation.RequirementContractOf(index) is { } requirementContract ? this.ContractReferenceType(requirementContract)
            : evaluation.Target.DeclaringType is { } pinnedType ? pinnedType
            : evaluation.Callee is MemberAccessKoto access && this.memberSelections.TryGetValue(access, out var selection) ? selection.DeclaringType
            : evaluation.Callee is { } written && this.ImportedContainer(written).Environment is { } environment ? environment
            : this.HoldingType(member) is { } holder && (holder.Declaration is StructKoto or EnumKoto || holder.Schema is { GenericSlots.Count: > 0 }) ? this.SelfType(holder) : null)
            is { } declaringType ? this.ContractType(declaringType, evaluation.Scope) : null;

    // SPEC 6.1.3 (DECISIONS R7-M153, BU-182): the declaration whose occurrence a callee's substitution holds as its declaring Type: a
    // member's scope's owner; for a function declared in a body, its chain's Container (none at a module's root), the enclosing
    // functions' slots being its instance's columns (TyCtxt.Chain).
    private BindingSymbol? HoldingType(BindingSymbol member)
        => this.types.Chain(member) is { Holder: not null } chain ? chain.Container : HirTables.Symbol(member.Scope.Owner);

    // A conditional member's conditions over its declaring Type, read at the site's node first (JudgedType; PLAN G2582).
    private ConstraintProof ProveMemberConditions(BindingSymbol member, BoundType? declaringType, BindingScope scope, QuerySite site)
    {
        if (member.ConditionalDeclaration is not { } declaration)
        {
            return ConstraintProof.Proven;
        }

        if (this.ReadFailedDeclaration(declaration) is not null || this.ReadFailedDeclaration(member.Declaration) is not null)
        {
            return ConstraintProof.Error;
        }

        declaringType ??= this.SelfType(HirTables.Symbol(member.Scope.Owner)!);
        return this.ProveConditionalPremises((SyntaxFormKoto)declaration.Operands[1], this.JudgedType(declaringType, scope, site), scope, site);
    }

    private void ValidateConditionalBlock(SyntaxFormKoto syntax, DeclarationContainerKoto owner)
    {
        if (!TryConditionalBlock(syntax, out var block))
        {
            return;
        }

        var valid = true;
        for (var i = 0; i < block.Items.Count; i++)
        {
            var member = block.Items[i];
            var allowed = member switch
            {
                FunctionKoto f => !f.IsConstructor && !f.IsDestructor && !f.IsSpecialization,
                PropertyKoto p => owner is StructKoto && p.DeclarationKind == PropertyDeclarationKind.Computed,
                IsKoto { IsAssociatedConstraint: true } => true,
                EffectBoundKoto => true, // SPEC 8.11.1: its place is the parser's judgment (Parser.ParseEffectItem); it leaves the block valid.
                _ => false,
            };
            if (!allowed)
            {
                this.Fail(member, BindingFailure.InvalidConstraint);
                valid = false;
            }
        }

        if (!valid)
        {
            this.Fail(syntax, BindingFailure.InvalidConstraint);
            this.FailFacts(this.scopes[syntax], syntax); // R7-C3: the invalid block's premises fail with its judgment
        }
    }

    private void BindConditionalAssociatedSpecifications()
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is not SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: DeclarationContainerKoto owner } syntax || !TryConditionalBlock(syntax, out var block))
            {
                continue;
            }

            // The block's declaring path is the one its clause registered in this pass (TryPath's guarantee, ImplTable's contract).
            var scope = this.scopes[syntax];
            if (syntax.Operands[0] is IsKoto target && HirTables.Constraint(target)?.Contract is { } contract && this.impls.TryPath(HirTables.Symbol(owner)!, contract, target, contract) is { } path)
            {
                scope.ConformancePath = path;
            }

            for (var i = 0; i < block.Items.Count; i++)
            {
                if (block.Items[i] is IsKoto { IsAssociatedConstraint: true } clause)
                {
                    // Whether it names one of the path's associated Types is read where the path's members are keyed (PrepareAssociatedBindings).
                    this.BindAssociatedSpecification(clause, scope, HirTables.Symbol(owner)!);
                    if (scope.ConformancePath is null || this.AssociatedIdentity(HirTables.TypeOf(clause.Left)) is null)
                    {
                        this.Fail(clause, BindingFailure.InvalidAssociatedType);
                    }
                }
            }
        }
    }
}
