// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// What a conformance uses as evidence for its associated Types' bindings, for its Contract's clauses on a family, `associate El(step) is K`, and for
// the Constraints and conditions of its implementations (SPEC 8.5.4, 8.6.1; PLAN G2242 part (3), G3021).
// - Responsibility: each such part is read at the conformance's clause, for the rows without a family's Origin, which are the conformance's (its
//   column: "the others belong to the conformance"); and a family's at its specification too, for the rows that name its Origins, which that
//   specification proves for every value, since an implementation cannot add call conditions.
//   What an implementation uses (AddImplementationParts) is read in the comparison with its requirement (PartUse), whose premises prove each row that
//   does not name the Type's Origins alone (PlaceRows, Owe); the others are the conformance's.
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

    // SPEC 8.6.1, 8.6.3, 8.8.3 (PLAN G3021): what the verification of each declared path proves of its implementations, a base's member included:
    // MemberAtoms under the witness's correspondence, in the requirement's premises. An ancestor's requirement is its own path's.
    private void AddImplementationParts()
    {
        foreach (var path in this.impls.InPass.Paths)
        {
            foreach (var witness in path.InheritedFrom is not null || path.Invalid ? [] : path.WitnessStorage.FindAll(x => path.Contract.Contract!.Declares(x.Identity)))
            {
                var (self, implementation, mapped, requirement) = (this.SelfType(path.Type), witness.Implementation, witness.Function, witness.Requirement.Declaration as FunctionKoto);
                BoundType[] slots = [.. (requirement?.BoundSymbol!.Schema!.GenericSlots ?? []).Select(static x => x.Symbol.WholeType!)];
                var pairs = SubstitutionOf(implementation.Declaration, mapped?.DeclaringType, slots, default, mapped is null ? default : mapped.Origins, mapped is null ? default : mapped.InputOrigins);
                var scope = requirement is null ? path.Scope : WitnessScope(path, witness.Identity, requirement);
                foreach (var atom in this.MemberAtoms(implementation, pairs, this.InheritedWitnessSelection(self, implementation).DeclaringType, scope))
                {
                    this.evidenceParts.Add((path, path.Type.Declaration!, (Koto?)requirement ?? path.Declaration, self, atom));
                }
            }
        }
    }

    // Where a part is read: at `use`, or for what an implementation uses, which stands at its requirement, at the conforming clause in the
    // comparison with that requirement, whose premises the path keeps.
    private EvidenceUse PartUse(BoundConformancePath? path, Koto use)
    {
        if (path?.WitnessScopes?.Find(x => x.Requirement.Symbol.Declaration == use).Premises is not { } premises)
        {
            return new(this.ConstraintScope(use), use, Verified: new(path));
        }

        var (signature, self) = (new FnSig((FunctionKoto)use), this.SelfType(path.Type));
        BoundType[] parts = [.. Enumerable.Range(0, signature.InputCount + 1).Select(i => this.ContractType(this.WrittenSignaturePart(signature, i) ?? BoundType.Unit, premises, self))];
        return new(premises, path.Declaration, Comparison: this.RequirementComparison(parts.AsSpan(..^1), parts[^1], use, premises, path), Verified: new(path));
    }

    // The columns of `parts` are about to stand (PublishColumns): places each row that is not its conformance's own where it is proven: one over a
    // family's own Origins at the specification that declares them, one of what an implementation uses in the comparison with its requirement (Owe),
    // and a fixed family's that the conformance's clause does not prove where the family is declared (ProveFixedFamilies).
    private void PlaceRows(List<(BoundConformancePath? Path, Koto Owner, Koto Use, BoundType Part, BoundConstraint? Proven)> parts)
    {
        foreach (var (path, owner, use, part, proven) in parts)
        {
            if (path is null)
            {
                continue;
            }

            var (at, family) = (this.PartUse(path, use), SpecifiedFamilyAt(use));
            foreach (var row in this.PartRows(owner, at, part, proven, own: false))
            {
                if (family is not null)
                {
                    this.FormEvidence([row], use);
                }
                else if (at.Comparison.ExpectedBinder is { } requirement)
                {
                    (path.RequirementConditions ??= []).Add((requirement, row));
                }
                else if ((FixedFamily(row.Longer) ?? FixedFamily(row.Shorter)) is { } declared && !this.ProvesOriginOutlives(row.Longer, row.Shorter, at.Use, default, row.Condition))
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
            if (path.Use.BindingFailure == BindingFailure.None && !this.ProvesOriginOutlives(row.Longer, row.Shorter, declared, default, row.Condition))
            {
                this.Fail(path.Use, BindingFailure.Unsupported);
            }
        }

        this.fixedFamilyRows.Clear();
    }
}
