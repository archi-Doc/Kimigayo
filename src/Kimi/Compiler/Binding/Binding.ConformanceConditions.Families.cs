// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// What a conformance uses as evidence for its Contract's clauses, for a family's binding and clauses, `associate El(step) is K`, and for the
// Constraints and conditions of its implementations, beside its other bindings' (SPEC 8.5.4, 8.6.1; PLAN G2242 part (3), G2676, G3021).
// - Responsibility: each such part is read at the conformance's clause, for the rows without a family's Origin, which are the conformance's (its
//   column: "the others belong to the conformance"); and a family's at its specification too, for the rows that name its Origins, which that
//   specification proves for every value, since an implementation cannot add call conditions.
//   What an implementation uses (AddImplementationParts) is read in the comparison with its requirement (PartUse), whose premises prove each row that
//   does not name the Type's Origins alone (PartRows, Owe); the others are the conformance's.
// - Inputs: each declared path's bindings, and each path's own Contract's clauses (ContractSupply) and implementations; an ancestor's are its own
//   path's. An inherited path's are read at the heir's base clause with `Self` the heir (SPEC 8.6.2): what fails there fails the path, with no record.
// - Outputs: parts of the publication's one list (evidenceParts), and rows at the specification (FormEvidence), which the declaration judge
//   proves from the family's domain and the conformance's own conditions (AddAssociatedRequirementPremises, AddConformancePremises).
// - A row over the Origins of a family that the Contract fixes is proven where the Contract declares them, by the domain and the fixed Type's
//   well-formedness, which each application of the family owes. So it is asked once the pass has published what a well-formed Type gives
//   (ProvePlaced). Temporary: one that neither that nor the conformance's clause proves (it names the Type's own Origins too) is one
//   located Unsupported_Kd (PLAN G2242 part (3)).
// - Must not: assume a domain at the conformance's clause, whose other rows it could prove through the family's Origins.
public sealed partial class Binding
{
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

    // The implementation's substitution under the correspondence of `witness` with its requirement, whose Type parameters stand for its own.
    private static CallSubstitution WitnessSubstitution(BoundWitness witness)
    {
        var (requirement, mapped) = (witness.Requirement.Declaration as FunctionKoto, witness.Function);
        BoundType[] slots = [.. (requirement is null ? [] : HirTables.Symbol(requirement)!.Schema!.GenericSlots).Select(static x => x.Symbol.WholeType!)];
        return SubstitutionOf(witness.Implementation.Declaration, mapped?.DeclaringType, slots, default, mapped is null ? default : mapped.Origins, mapped is null ? default : mapped.InputOrigins);
    }

    // The specification by which `path` binds the family `identity`; null for a family that its Contract or its base fixes and for any other associated Type.
    private IsKoto? SpecifiedFamily(BoundConformancePath path, BoundRequirement identity)
        => path.InheritedFrom is null && this.AssociatedParameters(identity.Symbol.Declaration).Length is > 0 and var count && this.SpecificationPart(path, identity) is { } clause &&
            this.AssociatedParameters(clause).Length == count ? clause : null;

    // `type`, the binding of `identity`, as the path's column reads it (PublishConformanceConditions): a family's in the Origins of its specification,
    // which is asked for what the binding uses too (ProvePlaced).
    private BoundType SpecifiedBinding(BoundConformancePath path, BoundRequirement identity, BoundType type)
    {
        if (this.SpecifiedFamily(path, identity) is { } family)
        {
            type = this.SubstituteStoredOrigins(type, identity.Symbol.Declaration, this.AssociatedParameters(family));
            this.AddEvidenceParts(path, path.Type.Declaration!, family.Right!, type);
        }

        return type;
    }

    // Those of each path's own Contract's clauses, at the path's reference (ReferenceAt: its key keeps the Self of the Contract that wrote it), which its
    // uses owe and its comparisons assume with its column; one on a family is an atom that holds for every value of its Origins, so no use owes it
    // (SupplyPremises) and its specification proves its rows.
    private void AddClauseParts()
    {
        foreach (var path in this.impls.InPass.Paths)
        {
            if (path.Invalid)
            {
                continue;
            }

            var (owner, self) = (path.Type.Declaration!, this.SelfType(path.Type));
            foreach (var (ancestor, _, premise, clause) in new ContractSupply(this, this.ReferenceAt(path).Contract!, self, path.Scope))
            {
                if (ancestor >= 0 || premise is null || clause is null)
                {
                    continue;
                }

                var atom = this.ContractConstraint(premise, path.Scope, null);
                if (AssociatedHead(clause) is OriginApplicationKoto && this.AssociatedIdentity(HirTables.TypeOf(clause.Left), path.Contract) is { } identity &&
                    this.SpecifiedFamily(path, identity) is { } family)
                {
                    atom = this.SubstituteConstraint(atom, new CallSubstitution(identity.Symbol.Declaration, default, origins: this.AssociatedParameters(family)));
                    this.evidenceParts.Add((path, owner, family.Right!, self, atom, null, null));
                }

                this.evidenceParts.Add((path, owner, path.Use, self, atom, null, null));
            }
        }
    }

    // SPEC 8.6.1, 8.6.3, 8.8.3 (PLAN G3021): what the verification of each path proves of its implementations, a base's member included:
    // MemberAtoms under the witness's correspondence, in the requirement's premises. An ancestor's requirement is its own path's.
    private void AddImplementationParts()
    {
        foreach (var path in this.impls.InPass.Paths)
        {
            foreach (var witness in path.Invalid ? [] : path.WitnessStorage.FindAll(x => path.Contract.Contract!.Declares(x.Identity)))
            {
                var (self, implementation, requirement) = (this.SelfType(path.Type), witness.Implementation, witness.Requirement.Declaration as FunctionKoto);
                var scope = requirement is null ? path.Scope : WitnessScope(path, witness.Identity, requirement);
                foreach (var atom in this.MemberAtoms(implementation, WitnessSubstitution(witness), this.InheritedWitnessSelection(self, implementation).DeclaringType, scope))
                {
                    this.evidenceParts.Add((path, path.Type.Declaration!, (Koto?)requirement ?? path.Use, self, atom, null, null));
                }

                if (requirement is not null)
                {
                    this.evidenceParts.Add((path, path.Type.Declaration!, requirement, self, null, null, null)); // The requirement's own premises (TakenEvidence).
                }
            }
        }
    }

    // SPEC 8.6.1, 8.8.2 (PLAN G3186): what the evidence for the premises of the requirement at `at` gives by the paths available in the verification of its
    // conformance, and not by each way that a use may take, which alone the comparison assumes (GivenEvidence): the conformance publishes it, so each use of
    // it owes it. It is that of each premise, a clause of the requirement or one that forming a Type of its signature or its clauses proves, that bears on a relation which the
    // implementation takes: which it states, by its own clauses and by the Types of its signature (SignatureEvidence), and which nothing else proves.
    private List<OriginRelation> TakenEvidence(EvidenceUse at)
    {
        var requirement = at.Comparison.Requirement;
        var symbol = HirTables.Symbol(requirement.Binder!)!;
        var substitution = RequirementAt(requirement.Reference!, requirement.Self!);
        List<BoundConstraint> premises = [];
        foreach (var atom in this.MemberAtoms(symbol, substitution, null, at.Scope))
        {
            premises.Add(atom);
        }

        List<BoundType> declared = new(requirement.Declared!.Components[0].Components) { requirement.Declared.Components[1] };
        if (this.scopes.GetValueOrDefault(requirement.Binder!)?.Constraints is { } clauses)
        {
            declared.AddRange(clauses.DirectFacts.Select(WhereType).OfType<BoundType>().Select(clauses.Stated));
        }

        foreach (var part in declared)
        {
            if (this.DeclaredImage(part, substitution, at.Scope) is { } image)
            {
                this.EvidencedParts(image, at.Use).ForEach(x => this.AddFormationAtoms(premises, x));
            }
        }

        var evidence = premises.ConvertAll(x => this.EvidenceOf([x], at with { Given = true, Available = true }));
        if (evidence.TrueForAll(static x => x.Count == 0) || requirement.Conformance!.WitnessStorage.FindAll(x => ReferenceEquals(x.Requirement, symbol)) is not [var witness])
        {
            return []; // Nothing to take, or a path that is refused (RefusesWay).
        }

        var stated = this.SignatureEvidence(witness.Implementation.Declaration);
        if (this.StatedClauses(witness.Implementation.Declaration) is { } own)
        {
            stated.AddRange(own.Relations);
        }

        List<OriginRelation> owed = [];
        foreach (var row in new RelationImages(this, WitnessSubstitution(witness), CollectionsMarshal.AsSpan(stated), at.Use, at.Comparison))
        {
            if (!this.HoldsInItsCases(row, at.Use, at.Comparison))
            {
                owed.AddRange(Directions(row).Where(x => !By([], x.Longer, x.Shorter, x)));
            }
        }

        // The steps of each shortest proof of an owed relation: those before one do not end it by themselves, and those after one do not begin it so.
        var given = evidence.SelectMany(static x => x).SelectMany(Directions).ToList();
        HashSet<OriginRelation> steps = [];
        foreach (var of in owed)
        {
            var (before, after) = (given.FindAll(x => !By([], x.Shorter, of.Shorter, of)), given.FindAll(x => !By([], of.Longer, x.Longer, of)));
            steps.UnionWith(given.Where(x => By(before, of.Longer, x.Longer, of) && By(after, x.Shorter, of.Shorter, of)));
        }

        List<OriginRelation> taken = [];
        evidence.FindAll(x => x.SelectMany(Directions).Any(steps.Contains)).ForEach(x => Join(taken, x));
        if (taken.Count != 0)
        {
            var each = this.EvidenceOf(premises, at with { Given = true });
            taken.RemoveAll(x => this.Implied(each, x, at.Use) || !this.Remains(x, at));
        }

        return taken;

        // `row` as relations of one direction, each operand of a longer meet by itself.
        static IEnumerable<OriginRelation> Directions(OriginRelation row)
            => row.Equality ? [.. Directions(row with { Equality = false }), .. Directions(row with { Longer = row.Shorter, Shorter = row.Longer, Equality = false })] :
                row.Longer.Kind == OriginKind.Intersection ? row.Longer.Operands.SelectMany(x => Directions(row with { Longer = x })) : [row];

        bool By(List<OriginRelation> given, BoundOrigin longer, BoundOrigin shorter, in OriginRelation of) => this.ProvenBy(given, longer, shorter, Required(of.Cases), at.Use, at.Comparison);
    }

    // Where a part is read: at `use`, a path's by the premises of the path (the base's `when` for an heir too; SPEC 8.6.1, 8.8.2), under the `inputs` of the nested signatures around it, or for what an implementation uses, which stands at its requirement, at the conforming clause in the
    // comparison with that requirement, whose premises the path keeps. No call owes a specialization's own clauses: a call of the original owes that
    // one's, by the paths that it chose, so the body assumes what every choice gives (Given; SPEC 8.13.2, 8.9.2).
    private EvidenceUse PartUse(BoundConformancePath? path, Koto use, BoundType? inputs)
    {
        if (path?.WitnessScopes?.Find(x => x.Requirement.Symbol.Declaration == use).Premises is not { } premises)
        {
            return new(path?.Scope ?? this.ConstraintScope(use), use, new(inputs, null, null), Given: use is FunctionKoto { IsSpecialization: true }, Verified: new(path));
        }

        var (signature, self) = (new FnSig((FunctionKoto)use), this.SelfType(path.Type));
        BoundType[] written = [.. Enumerable.Range(0, signature.InputCount + 1).Select(i => this.WrittenSignaturePart(signature, i) ?? BoundType.Unit)];
        BoundType[] parts = [.. written.Select(x => this.RequirementPart(x, path, premises, self))];
        return new(premises, path.Use, this.RequirementComparison(parts.AsSpan(..^1), parts[^1], this.Compared(use, written.AsSpan(..^1), written[^1], path, self, premises)), Verified: new(path));
    }

    // What a conformance needs and does not publish (PlacedConditions) is proven where PartRows placed it, by what the pass publishes too: a row over a
    // specified family's Origins at the specification that declares them; a fixed family's, where the conformance's clause does not prove it, where its
    // Contract declares the family (the contract block above). What an implementation uses is the comparison's with its requirement (Owe).
    private void ProvePlaced()
    {
        var saved = this.EnterBody(ExecutableBody.Declarations);
        foreach (var path in this.impls.InPass.Paths)
        {
            foreach (var (at, row) in CollectionsMarshal.AsSpan(path.PlacedConditions))
            {
                if (SpecifiedFamilyAt(at) is not null)
                {
                    this.FormEvidence([row], at, stated: false);
                }
                else if (path.InheritedFrom is null && this.RecordedFailure(path.Use) == BindingRequirement.None && !this.ProvesPlaced(path, at, row))
                {
                    this.Record(path.Use, BindingRequirement.Unsupported, []);
                }
            }
        }

        this.formingBody = saved;
    }

    // Whether what `path` placed at `at` holds: the conformance's clause proves it, or the family's Contract, by the domain that each application owes, its
    // `Self` the conforming Type. What an implementation uses is the comparison's with its requirement (Owe).
    private bool ProvesPlaced(BoundConformancePath path, Koto at, in OriginRelation row)
    {
        if (at is FunctionKoto || this.ProvesOriginOutlives(row.Longer, row.Shorter, at, default, default, row.Cases))
        {
            return true;
        }

        var family = (FixedFamily(row.Longer) ?? FixedFamily(row.Shorter))!;
        var domain = AssociatedFormationType(family) is { } formation && path.Contract.Contract!.AssociatedStorage.Find(x => x.Symbol.Declaration == family) is { } identity
            ? this.WithInputs(this.types.Tuple([this.ContractType(this.SubstituteContractReference(formation, identity.Contract, out _), path.Scope, this.SelfType(path.Type))]), null) : null;
        return this.ProvesOriginOutlives(row.Longer, row.Shorter, family, default, new CallableInstance(domain, null, null), row.Cases);
    }
}
