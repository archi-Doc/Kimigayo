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
    private BoundType? CallDeclaringType(Koto callee, BindingSymbol member, BindingSymbol? contract, BindingScope scope)
        => (contract is { } requirementContract ? this.ContractReferenceType(requirementContract)
            : callee is FormattingKoto { DeclaringType: { } formattingType } ? formattingType
            : callee is SyntheticKoto { DeclaringType: { } syntheticType } ? syntheticType
            : callee is MemberAccessKoto access && this.memberSelections.TryGetValue(access, out var selection) ? selection.DeclaringType
            : this.ImportedEnvironment(callee) is { } environment ? environment
            : member.Scope.Owner is StructKoto or EnumKoto || member.Scope.Owner.BoundSymbol?.Schema is { GenericSlots.Count: > 0 } ? this.SelfType(member.Scope.Owner.BoundSymbol!) : null)
            is { } declaringType ? this.ContractType(declaringType, scope) : null;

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

        declaringType ??= this.SelfType(member.Scope.Owner.BoundSymbol!);
        return this.ProveConditionalPremises((SyntaxFormKoto)declaration.Operands[1], declaringType, scope, site);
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
            if (syntax.Operands[0] is IsKoto { BoundConstraint.Contract: { } contract } target && this.impls.TryPath(owner.BoundSymbol!, contract, target, contract) is { } path)
            {
                scope.ConformancePath = path;
            }

            for (var i = 0; i < block.Items.Count; i++)
            {
                if (block.Items[i] is IsKoto { IsAssociatedConstraint: true } clause)
                {
                    // Whether it names one of the path's associated Types is read where the path's members are keyed (PrepareAssociatedBindings).
                    this.BindAssociatedSpecification(clause, scope, owner.BoundSymbol!);
                    if (scope.ConformancePath is null || this.AssociatedIdentity(clause.Left.BoundType) is null)
                    {
                        this.Fail(clause, BindingFailure.InvalidAssociatedType);
                    }
                }
            }
        }
    }
}
