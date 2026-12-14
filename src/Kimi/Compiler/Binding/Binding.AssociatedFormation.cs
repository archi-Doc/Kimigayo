// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    /// <summary>Gets the formation Type of an associated-Type declaration, such as <c>ref/Self during source</c> (SPEC 8.5).</summary>
    /// <param name="declaration">The associated-Type declaration or specification.</param>
    /// <returns>The formation Type, or <see langword="null"/>.</returns>
    internal static BoundType? AssociatedFormationType(Koto declaration)
        => (AssociatedFormationSyntax(declaration) is { } formation ? HirTables.TypeOf(formation) : null) ?? (declaration is IsKoto clause ? AssociatedIdentityType(HirTables.Constraint(clause)) : null);

    private static Koto? AssociatedFormationSyntax(Koto declaration)
        => declaration switch
        {
            IsKoto clause => clause.FormationType,
            SyntaxFormKoto { Akind: KotoKind.AssociatedType, Operands.Length: 2 } syntax => syntax.Operands[1],
            _ => null,
        };

    private static BoundType? AssociatedIdentityType(BoundConstraint? constraint)
        => constraint?.Kind switch
        {
            ConstraintKind.TypeIdentity => constraint.RequiredType,
            ConstraintKind.And => AssociatedIdentityType(constraint.Left) ?? AssociatedIdentityType(constraint.Right),
            _ => null,
        };

    private BindingScope AssociatedFormationScope(BoundConformancePath path, BoundRequirement? identity, BindingScope scope)
    {
        if (identity is not { Symbol: { Kind: BindingSymbolKind.AssociatedType } associated } selected || this.AssociatedParameters(associated.Declaration).Length == 0 ||
            this.AssociatedBindingOf(path.RootPath, selected) is not { } binding)
        {
            return scope;
        }

        var result = binding.FormationScope ??= new(associated.Declaration);
        result.Parent = scope;
        return result;
    }

    private void BindAssociatedFormation(Koto declaration, BindingScope scope)
    {
        if (AssociatedFormationSyntax(declaration) is not { } syntax)
        {
            return;
        }

        if (!IsAssociatedRequirement(declaration))
        {
            // SPEC 8.5, 23.1.2 (R7-E5 c2-decl): only a requirement may end with a formation Type; BindSpecification judged this
            // specification's by that rule at this clause and recorded there (AssociatedTypes' BindSpecification), a same-node input.
            return;
        }

        if (declaration is IsKoto clause && AssociatedIdentityType(HirTables.Constraint(clause)) is not null)
        {
            // SPEC 8.5.4: a requirement that fixes its Type takes no formation Type; no other check judges it, so the record is its own.
            this.Record(declaration, BindingFailure.InvalidAssociatedType, []);
            return;
        }

        if (this.BindType(syntax, scope) is { } type && !this.HasSupportedAssociatedFormation(type))
        {
            this.Fail(declaration, BindingFailure.Unsupported);
        }
    }

    // SPEC 8.5.4, 15.6.1: an associated formation is judged at its use, its Type's own relations included (CheckTypeOriginRelations), so
    // a computed or requirement Property's header has its getter's premises there (HeaderGetter). What `body`, the one that forms the use,
    // has as rows (FormApplicationRows) is left to them.
    private bool CheckAssociatedFormation(BoundType type, Koto use, ExecutableBody body)
    {
        var at = new UseScope(use);
        if (this.CheckTypeOriginRelations(type, use, body) != ConstraintProof.Proven)
        {
            return false;
        }

        // SPEC 8.1.2: a pair layer's active slot is a conditional borrow layer whose target's Origins outlive it in its binder's borrow
        // cases. Formation is judged at its use, in no comparison (default).
        if (this.WellFormedLayer(type, ref at, default) is { } layer &&
            !this.AssociatedOriginsOutlive(layer.Target, layer.Outer, use, body, RequiredCondition(layer.Condition)))
        {
            return false;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            if (!this.CheckAssociatedFormation(type.Components[i], use, body))
            {
                return false;
            }
        }

        return true;
    }

    // `condition` is the Semantics case in which `outer` stores `type`: the borrow cases of a pair slot (SPEC 15.6.5). In a body each stored
    // Origin's relation is a row (RetainLayerOutlives), an abstract part's owned atom included; outside one the premises prove each stored
    // Origin, the atom as a written one (PLAN G2134: one rule for concrete and abstract parts).
    private bool AssociatedOriginsOutlive(BoundType type, BoundOrigin outer, Koto use, ExecutableBody body, BorrowPattern condition)
    {
        if (body.IsBody)
        {
            return true;
        }

        // Formation's own relation, at its use and in no comparison (default).
        var at = new UseScope(use);
        if ((this.StoredSlot(type, ref at, out var slot, default) is { } origin && !this.ProvesOriginOutlives(origin, outer, use, body, condition | RequiredCondition(slot))) ||
            (this.OwnedOrigin(type) is { } owned && !this.ProvesOriginOutlives(owned, outer, use, body, condition)))
        {
            return false;
        }

        for (var i = 0; i < type.OriginArguments.Count; i++)
        {
            if (!this.ProvesOriginOutlives(type.OriginArguments[i], outer, use, body, condition))
            {
                return false;
            }
        }

        for (var i = 0; i < PartCount(type); i++)
        {
            if (!this.AssociatedOriginsOutlive(Part(type, i), outer, use, body, condition))
            {
                return false;
            }
        }

        return true;
    }

    private BoundType? InheritedAssociatedFormation(Koto node)
    {
        if (AssociatedHead(node) is not OriginApplicationKoto || HirTables.Symbol(node) is not { Kind: BindingSymbolKind.AssociatedType } associated ||
            ReferenceEquals(associated.Declaration, node) || AssociatedFormationType(associated.Declaration) is not { } formation)
        {
            return null;
        }

        formation = this.SubstituteStoredOrigins(formation, associated.Declaration, this.AssociatedParameters(node));
        var scope = this.ConstraintScope(node);
        for (var enclosing = scope; enclosing is not null; enclosing = enclosing.Parent)
        {
            if (enclosing.Owner is StructKoto or EnumKoto or ContractKoto && HirTables.Symbol(enclosing.Owner) is { } self)
            {
                if (node is IsKoto clause && this.AssociatedIdentity(HirTables.TypeOf(clause.Left)) is { } identity)
                {
                    formation = this.SubstituteContractReference(formation, identity.Contract, out _);
                }

                return this.ContractType(formation, scope, this.DeclarationSelf(self)); // A Contract's refinement: its Self parameter (8.5.3).
            }
        }

        return formation;
    }
}
