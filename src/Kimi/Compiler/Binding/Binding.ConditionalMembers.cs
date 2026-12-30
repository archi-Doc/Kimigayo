// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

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
    // take (FixCallSlots): a requirement candidate's is the Type of the Contract reference it is tried under; otherwise the Type its target
    // pins, else the written callee's (DeclaringOccurrence), its Origins the call's on a value (SelectedOccurrence). Each is decided in normal form in the caller's scope (ContractType).
    private BoundType? CallDeclaringType(in CallEvaluation evaluation, BindingSymbol member, int index)
        => (evaluation.RequirementContractOf(index)?.Type ?? evaluation.Target.DeclaringType) is { } pinned ? this.ContractType(pinned, evaluation.Scope)
            : this.SelectedOccurrence(evaluation, this.DeclaringOccurrence(evaluation.Callee, member, evaluation.Scope), member);

    // SPEC 9.7.1, 22.4.4: the occurrence of the Type declaring a member that a written name selects, a call's callee (CallDeclaringType) or a
    // static's (HirPublisher.Owner): the name's published declaring Type, an import's environment or the owner's own Type; null where none.
    // It is an image of the use, so it is decided in normal form in the use's scope (ContractType, selfcall SF-18): the frame's seeded
    // container slots and every Declaring read meet one normal value.
    private BoundType? DeclaringOccurrence(Koto? name, BindingSymbol member, BindingScope scope)
        => (name is MemberAccessKoto access && this.memberSelections.TryGetValue(access, out var selection) ? selection.DeclaringType
            : name is not null && this.ImportedContainer(name).Declaration is { } alias && this.AliasType(alias) is { } environment ? environment
            : this.HoldingType(member) is { } holder && TyCtxt.HasInstance(holder) ? this.SelfType(holder) : null)
            is { } declaringType ? this.ContractType(declaringType, scope) : null;

    // SPEC 15.6.4 step 1: `declaring`, a selected member's declaring Type as the call's scope forms it, for a call on a value: its Origins are the call's where an argument can shorten
    // one (OpenOccurrence); as selected for a member that a Type or no receiver reaches.
    private BoundType? SelectedOccurrence(in CallEvaluation evaluation, BoundType? declaring, BindingSymbol member)
        => declaring is { RelatesOrigin: true } && evaluation.Target.Receiver is not null && member is { ReceiverIndex: >= 0, Declaration: FunctionKoto callee, Scope.Owner: DeclarationContainerKoto container } &&
            new FnSig(callee).Input(member.ReceiverIndex) is { } self && this.NamesOccurrence(callee, container, member.ReceiverIndex)
            ? this.OpenOccurrence(declaring, evaluation.Call, ReferenceEquals(self.Symbol, declaring.Symbol) && self.Kind == declaring.Kind ? OriginVariance.Covariant : this.PartVariance(self, 0, this, null, default), member, null)
            : declaring;

    // SPEC 6.1.3 (DECISIONS R7-M153, BU-182): the declaration whose occurrence a callee's substitution holds as its declaring Type: a
    // member's scope's owner; for a function declared in a body, its chain's Container (none at a module's root), the enclosing
    // functions' slots being its instance's columns (TyCtxt.Chain).
    private BindingSymbol? HoldingType(BindingSymbol member)
        => this.types.Chain(member) is { Holder: not null } chain ? chain.Container : HirTables.Symbol(member.Scope.Owner);

    // SPEC 8.8.2: the conditions of the block that holds `member`, a clause list of the use as its own clauses are.
    private ConstraintProof ProveMemberConditions(BindingSymbol member, BoundType? declaringType, BindingScope scope, QuerySite site)
    {
        if (member.ConditionalDeclaration is not { } declaration)
        {
            return ConstraintProof.Proven;
        }

        if ((this.ReadFailedDeclaration(declaration) ?? this.ReadFailedDeclaration(member.Declaration)) is { } failed)
        {
            return this.ErrorFrom(failed);
        }

        Span<BoundOrigin> single = [BoundOrigin.Static];
        return this.CheckConstraints(((SyntaxFormKoto)declaration.Operands[1]).OperandList, OccurrenceOf(declaringType ?? this.SelfType(HirTables.Symbol(member.Scope.Owner)!), single), scope, site);
    }

    private void ValidateConditionalBlock(SyntaxFormKoto syntax)
    {
        if (!TryConditionalBlock(syntax, out var block))
        {
            return;
        }

        Koto? rejected = null;
        for (var i = 0; i < block.Items.Count; i++)
        {
            var member = block.Items[i];
            var allowed = member switch
            {
                FunctionKoto f => !f.IsConstructor && !f.IsDestructor && !f.IsSpecialization,
                PropertyKoto p => p.DeclarationKind == PropertyDeclarationKind.Computed,
                IsKoto { IsAssociatedConstraint: true } => true,
                EffectBoundKoto => true, // SPEC 8.11.1: its place is the parser's judgment (Parser.ParseEffectItem); it leaves the block valid.
                _ => false,
            };
            if (!allowed)
            {
                this.Record(member, BindingRequirement.InvalidConstraint, []);
                rejected ??= member;
            }
        }

        if (rejected is not null)
        {
            this.Record(syntax, BindingRequirement.InvalidConstraint, [this.Cause(rejected)]);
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
                        this.RecordFirst(clause, BindingRequirement.InvalidAssociatedType); // SPEC 23.1.2: rests on the specification's own record where it stands at this clause.
                    }
                }
            }
        }
    }
}
