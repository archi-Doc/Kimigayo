// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// What a conformance uses as evidence for its Contract's clauses, and for a family's binding and clauses, `associate El(step) is K`, beside its
// other bindings' (SPEC 8.5.4, 8.6.1; PLAN G2242 part (3), G2676).
// - Responsibility: each such part is read at the conformance's clause, for the rows without a family's Origin, which are the conformance's (its
//   column: "the others belong to the conformance"); and a family's at its specification too, for the rows that name its Origins, which that
//   specification proves for every value, since an implementation cannot add call conditions.
// - Inputs: each declared path's bindings and its own Contract's clauses (ContractSupply); an ancestor's are its own path's.
// - Outputs: parts of the publication's one list (evidenceParts), and rows at the specification (FormEvidence), which the declaration judge
//   proves from the family's domain and the conformance's own conditions (AddAssociatedRequirementPremises, AddConformancePremises).
// - A row over the Origins of a family that the Contract fixes is proven where the Contract declares them, by the domain and the fixed Type's
//   well-formedness, which each application of the family owes. So it is asked once the pass has published what a well-formed Type gives
//   (ProveFixedFamilies). Temporary: one that neither that nor the conformance's clause proves (it names the Type's own Origins too) is one
//   located Unsupported_Kd (PLAN G2242 part (3)).
// - Must not: assume a domain at the conformance's clause, whose other rows it could prove through the family's Origins.
public sealed partial class Binding
{
    // The rows that ProveFixedFamilies asks: each with its path and the declaration of the family whose Origins it names.
    private readonly List<(BoundConformancePath Path, OriginRelation Row, Koto Declared)> fixedFamilyRows = new();

    // The specification of a family that `use` stands in: the clause that declares the Origins by which it names the requirement's.
    private static IsKoto? SpecifiedFamilyAt(Koto use)
        => FormationEnd(use).Parent is IsKoto clause && AssociatedHead(clause) is OriginApplicationKoto && ConformingDeclaration(clause) is not null ? clause : null;

    // The Contract's declaration of the family whose Origin `origin` names, which no specification of the conformance renamed: a fixed one's.
    private static Koto? FixedFamily(BoundOrigin origin)
    {
        var family = origin is { Kind: OriginKind.Parameter, Declaration: { } declaring } && AssociatedHead(declaring) is OriginApplicationKoto &&
            !(declaring is IsKoto clause && ConformingDeclaration(clause) is not null) ? declaring : null;
        for (var i = 0; family is null && i < origin.Operands.Count; i++)
        {
            family = FixedFamily(origin.Operands[i]);
        }

        return family;
    }

    // The specification by which `path` binds the family `identity`; null for a family that its Contract fixes and for any other associated Type.
    private IsKoto? SpecifiedFamily(BoundConformancePath path, BoundRequirement identity)
        => this.AssociatedParameters(identity.Symbol.Declaration).Length is > 0 and var count && this.SpecificationPart(path, identity) is { } clause &&
            this.AssociatedParameters(clause).Length == count ? clause : null;

    // `type`, the binding of `identity`, as the path's column reads it (PublishConformanceConditions): a family's in the Origins of its specification,
    // which is asked for what the binding uses too (FormFamilyRows).
    private BoundType SpecifiedBinding(BoundConformancePath path, BoundRequirement identity, BoundType type)
    {
        if (this.SpecifiedFamily(path, identity) is { } family)
        {
            type = this.SubstituteStoredOrigins(type, identity.Symbol.Declaration, this.AssociatedParameters(family));
            this.AddEvidenceParts(path, path.Type.Declaration!, family.Right!, type);
        }

        return type;
    }

    // Those of each declared path's own Contract's clauses, which its uses owe and its comparisons assume with its column; one on a family is an atom
    // that holds for every value of its Origins, so no use owes it (SupplyPremises) and its specification proves its rows.
    private void AddClauseParts()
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
                if (ancestor >= 0 || premise is null || clause is null)
                {
                    continue;
                }

                var atom = this.ContractConstraint(premise, path.Scope, self);
                if (AssociatedHead(clause) is OriginApplicationKoto && this.AssociatedIdentity(HirTables.TypeOf(clause.Left), path.Contract) is { } identity &&
                    this.SpecifiedFamily(path, identity) is { } family)
                {
                    atom = this.SubstituteConstraint(atom, new CallSubstitution(identity.Symbol.Declaration, default, origins: this.AssociatedParameters(family)));
                    this.evidenceParts.Add((path, owner, family.Right!, self, atom));
                }

                this.evidenceParts.Add((path, owner, path.Declaration, self, atom));
            }
        }
    }

    // The columns stand: forms each row over a family's own Origins at the specification that declares them, and keeps a fixed one's that the
    // conformance's clause does not prove (ProveFixedFamilies).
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
                else if ((FixedFamily(row.Longer) ?? FixedFamily(row.Shorter)) is { } declared && !this.HoldsInItsCases(row, use, default) && !this.ProvesOriginOutlives(row.Longer, row.Shorter, use, default, row.Condition))
                {
                    this.fixedFamilyRows.Add((path, row, declared));
                }
            }
        }
    }

    // What the pass publishes is a premise: each kept row, where its family is declared (the contract block above).
    private void ProveFixedFamilies()
    {
        foreach (var (path, row, declared) in this.fixedFamilyRows)
        {
            if (path.Use.BindingFailure == BindingFailure.None && !this.HoldsInItsCases(row, declared, default) && !this.ProvesOriginOutlives(row.Longer, row.Shorter, declared, default, row.Condition))
            {
                this.Fail(path.Use, BindingFailure.Unsupported);
            }
        }

        this.fixedFamilyRows.Clear();
    }
}
