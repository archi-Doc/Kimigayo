// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// What a conformance uses as evidence for its associated Types' bindings and for its Contract's clauses on a family, `associate El(step) is K`
// (SPEC 8.5.4, 8.6.1; PLAN G2242 part (3)).
// - Responsibility: each such part is read at the conformance's clause, for the rows without a family's Origin, which are the conformance's (its
//   column: "the others belong to the conformance"); and a family's at its specification too, for the rows that name its Origins, which that
//   specification proves for every value, since an implementation cannot add call conditions.
// - Inputs: each declared path's bindings and its own Contract's clauses (ContractSupply); an ancestor's are its own path's.
// - Outputs: parts of the publication's one list (evidenceParts), and rows at the specification (FormEvidence), which the declaration judge
//   proves from the family's domain and the conformance's own conditions (AddAssociatedRequirementPremises, AddConformancePremises).
// - Temporary: a row over the Origins of a family that the Contract fixes has no specification whose domain would prove it; where the
//   conformance's clause does not prove it either, it is one located Unsupported_Kd (PLAN G2242 part (3)).
// - Must not: assume a domain at the conformance's clause, whose other rows it could prove through the family's Origins.
public sealed partial class Binding
{
    // The specification of a family that `use` stands in: the clause that declares the Origins by which it names the requirement's.
    private static IsKoto? SpecifiedFamilyAt(Koto use)
        => FormationEnd(use).Parent is IsKoto clause && AssociatedHead(clause) is OriginApplicationKoto && ConformingDeclaration(clause) is not null ? clause : null;

    // Whether `origin` names an Origin of a family by its Contract's declaration, which no specification of the conformance renamed: a fixed one's.
    private static bool NamesFixedFamily(BoundOrigin origin)
    {
        var names = origin is { Kind: OriginKind.Parameter, Declaration: { } declaring } && AssociatedHead(declaring) is OriginApplicationKoto &&
            !(declaring is IsKoto clause && ConformingDeclaration(clause) is not null);
        for (var i = 0; !names && i < origin.Operands.Count; i++)
        {
            names = NamesFixedFamily(origin.Operands[i]);
        }

        return names;
    }

    // The specification by which `path` binds the family `identity`; null for a family that its Contract fixes and for any other associated Type.
    private IsKoto? SpecifiedFamily(BoundConformancePath path, BoundRequirement identity)
        => this.AssociatedParameters(identity.Symbol.Declaration).Length is > 0 and var count && this.SpecificationPart(path, identity) is { } clause &&
            this.AssociatedParameters(clause).Length == count ? clause : null;

    // Those of `type`, the binding of `identity`.
    private void AddBindingParts(BoundConformancePath path, BoundRequirement identity, BoundType type)
    {
        var (owner, family) = (path.Type.Declaration!, this.SpecifiedFamily(path, identity));
        if (family is not null)
        {
            type = this.SubstituteStoredOrigins(type, identity.Symbol.Declaration, this.AssociatedParameters(family));
            this.AddEvidenceParts(path, owner, family.Right!, type);
        }

        this.AddEvidenceParts(path, owner, path.Declaration, type);
    }

    // Those of each declared path's clauses on a family, atoms that hold for every value of its Origins, so no use owes one (SupplyPremises).
    private void AddFamilyParts()
    {
        foreach (var path in this.impls.InPass.Paths)
        {
            if (path.InheritedFrom is not null || path.Invalid)
            {
                continue;
            }

            var (owner, self) = (path.Type.Declaration!, this.SelfType(path.Type));
            foreach (var (ancestor, _, premise, clause) in new ContractSupply(this, path.Contract.Contract!, self, path.Scope))
            {
                if (ancestor >= 0 || premise is null || clause is null || AssociatedHead(clause) is not OriginApplicationKoto ||
                    this.AssociatedIdentity(HirTables.TypeOf(clause.Left), path.Contract) is not { } identity)
                {
                    continue;
                }

                var (atom, family) = (this.ContractConstraint(premise, path.Scope, self), this.SpecifiedFamily(path, identity));
                if (family is not null)
                {
                    atom = this.SubstituteConstraint(atom, new CallSubstitution(identity.Symbol.Declaration, default, origins: this.AssociatedParameters(family)));
                    this.evidenceParts.Add((path, owner, family.Right!, self, atom));
                }

                this.evidenceParts.Add((path, owner, path.Declaration, self, atom));
            }
        }
    }

    // The columns stand: forms each row over a family's own Origins at the specification that declares them.
    private void FormFamilyRows()
    {
        foreach (var (path, owner, use, part, proven) in this.evidenceParts)
        {
            if (path is null)
            {
                continue;
            }

            var family = SpecifiedFamilyAt(use);
            foreach (var row in this.PartRows(owner, use, part, proven, own: false))
            {
                if (family is not null)
                {
                    this.FormEvidence([row], use);
                }
                else if ((NamesFixedFamily(row.Longer) || NamesFixedFamily(row.Shorter)) && path.Use.BindingFailure == BindingFailure.None &&
                    !this.ProvesOriginOutlives(row.Longer, row.Shorter, use, default, row.Condition))
                {
                    this.Fail(path.Use, BindingFailure.Unsupported);
                }
            }
        }
    }
}
