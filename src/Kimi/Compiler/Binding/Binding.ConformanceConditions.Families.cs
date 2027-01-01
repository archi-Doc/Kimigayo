// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// What a conformance uses as evidence for its Contract's clauses and its Type's specifications, for a family's binding and clauses, `associate El{origin step} is K`, and for the
// Constraints and conditions of its implementations, beside its other bindings' (SPEC 8.5.4, 8.6.1; PLAN G2242 part (3), G2676, G3021, G3161).
// - Responsibility: each such part is read at the conformance's clause, for the rows without a family's Origin, which are the conformance's (its
//   column: "the others belong to the conformance"); and a family's at its specification too, for the rows that name its Origins, which that
//   specification proves for every value, since an implementation cannot add call conditions.
//   What an implementation uses (AddImplementationParts) is read in the comparison with its requirement (PartUse), whose premises prove each row that
//   does not name the Type's Origins alone (PartRows, Owe); the others are the conformance's.
// - Inputs: each declared path's bindings and specifications (Specified), and each path's own Contract's clauses (ContractSupply) and implementations; an ancestor's are its own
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
    // (SupplyPremises) and its specification proves its rows. Then those of its Type's specifications, which the verification proves whole (ProveSpecification): the binding's own
    // identity owes nothing here, and an heir's path has its base's and what the heir's own lines need (SPEC 8.6.2, JudgeHeirSpecifications).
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
                if (ancestor < 0 && premise is not null && clause is not null)
                {
                    Add(clause, premise, path.Contract);
                }
            }

            AddSpecifications(path.InheritedFrom is null && path.Declaration.Parent is SyntaxFormKoto syntax && TryConditionalBlock(syntax, out var block) ? block.Items : []);
            AddSpecifications(((DeclarationContainerKoto)owner).Members);

            void AddSpecifications(IReadOnlyList<Koto> items)
            {
                for (var i = 0; i < items.Count; i++)
                {
                    if (items[i] is IsKoto clause && this.Specified(path, clause, out _) is not null)
                    {
                        Add(clause, HirTables.Constraint(clause)!, null);
                    }
                }
            }

            // `stated`, of a clause of `contract` or, without it, of a specification, which is the place of its own family's rows.
            void Add(IsKoto clause, BoundConstraint stated, BindingSymbol? contract)
            {
                var atom = this.ContractConstraint(stated, path.Scope, null);
                if (AssociatedHead(clause) is OriginApplicationKoto && this.AssociatedIdentity(HirTables.TypeOf(clause.Left), contract) is { } identity &&
                    (contract is null ? clause : this.SpecifiedFamily(path, identity)) is { } family)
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

    // SPEC 8.6.1, 8.8.2, 15.6.1 "An Origin well-formedness condition is published by the contract that needs it" (PLAN G3186): what the implementation of the requirement at
    // `at` takes from the evidence for its premises, what the paths available in the verification of the conformance give: their one comparison is made with it and takes (Take). The
    // conformance publishes each relation taken, so each use owes it, whatever evidence proves it and whichever member it calls.
    // A premise is a clause of the requirement or one that forming a Type of its signature or its clauses proves.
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
                this.EvidencedParts(image, at.Use).ForEach(x => premises.AddRange(this.FormationAtoms(x)));
            }
        }

        var evidence = new PremiseEvidence(this.EvidenceOf(premises, at with { Given = true, Available = true }));
        if (evidence.Rows.Count == 0 || requirement.Conformance!.WitnessStorage.FindAll(x => ReferenceEquals(x.Requirement, symbol)) is not [{ Function: { } mapped, Implementation.Declaration: FunctionKoto implementation }])
        {
            return []; // Nothing to take, or a path that is refused (refusedWays).
        }

        BoundType?[] slots = [.. symbol.Schema!.GenericSlots.Select(static x => x.Symbol.WholeType)];
        this.CompareCallableContracts(new((FunctionKoto)requirement.Binder!), new(implementation), at.Scope, requirement.Conformance, requirement.Self!, mapped.DeclaringType, slots, new BoundOrigin[implementation.Origins.Count], new BoundOrigin[InputOriginCount(implementation)], mapped.BasePath, evidence);
        return evidence.Taken;
    }

    // SPEC 8.6.1, 15.3.4, 15.6.1 (PLAN G3186): the judge of `row` where a comparison made with evidence asks it (ComparedFit, HoldsInItsCases). The comparison answers first without the evidence
    // (PremiseEvidence.Without), by all that it assumes there: the inputs of every required signature around `row` too, which no other comparison knows (EvidenceAround). What that leaves and the evidence proves is taken, as a
    // relation of the conforming Type's own Origins, since no use can state one of the requirement's: its shorter end by the meet of those that outlive it without the evidence, `static` where none does, its
    // longer end by each that it so outlives. None ends the search: the comparison is judged once the columns stand. It asks the proof part alone (ProvesOriginOutlives), since a fit may write a row or a bound of the body (FitOrigin).
    private void Take(OriginRelation row, Koto use, CallableInstance comparison)
    {
        var (evidence, owner, own) = (this.EvidenceAround(use, comparison), comparison.Requirement.Conformance!.Type.Declaration!, comparison.Requirement.Self!.OriginArguments);
        foreach (var asked in Directions(row with { Syntax = use, Rule = OriginPremiseRule.Evidence }).Where(x => !Proven(evidence.Without, x)).ToList())
        {
            var shorter = OfType(asked.Shorter, owner) ? asked.Shorter : this.MeetOf([.. own.Where(x => Proven(evidence.Without, asked with { Longer = x }))]);
            Join(comparison.Requirement.Evidence!.Taken, [.. (OfType(asked.Longer, owner) ? [asked.Longer] : own.Where(x => Proven(evidence.Without, asked with { Shorter = x }))).Select(x => asked with { Longer = x, Shorter = shorter }).Where(x => Proven(evidence, x))]);
        }

        // `row` as relations of one direction, each operand of a longer meet by itself.
        static IEnumerable<OriginRelation> Directions(OriginRelation row)
            => row.Equality ? [.. Directions(row with { Equality = false }), .. Directions(row with { Longer = row.Shorter, Shorter = row.Longer, Equality = false })] :
                row.Longer.Kind == OriginKind.Intersection ? row.Longer.Operands.SelectMany(x => Directions(row with { Longer = x })) : [row];

        bool Proven(PremiseEvidence evidence, OriginRelation row) => this.ProvenWith(evidence, row, use, comparison);
    }

    // The evidence by which Take judges in `comparison`: its requirement's, and with it and without it what the inputs of each nested required signature around the row give (InputEvidence), never those of the
    // requirement's own signature, whose evidence is what is taken. One object for each set of inputs, the requirement's own where they give nothing.
    private PremiseEvidence EvidenceAround(Koto use, in CallableInstance comparison)
    {
        var (requirement, inputs) = (comparison.Requirement, default(BoundType));
        for (var level = comparison.Enclosing; level is not null; level = level.Outer)
        {
            inputs = ReferenceEquals(level.Binder, requirement.Binder) || !level.Required.Components[0].StoresOrigin ? inputs : this.WithInputs(level.Required.Components[0], inputs);
        }

        var evidence = requirement.Evidence!;
        if (inputs is null)
        {
            return evidence;
        }

        if (!evidence.Around.TryGetValue(inputs, out var around))
        {
            var given = this.InputEvidence(inputs.Components[0], new(requirement.Scope!, use, comparison, Verified: new(requirement.Conformance)));
            evidence.Around.Add(inputs, around = given.Rows.Count == 0 ? evidence : new([.. evidence.Rows, .. given.Rows]) { Without = given });
        }

        return around;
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

    // What a conformance needs and does not publish (PlacedConditions) is proven where PartRows placed it, for the path that needs it alone (SPEC 8.6.1), by
    // what the pass publishes too: a row over a specified family's Origins at the specification that declares them; a fixed family's, where the
    // conformance's clause does not prove it, where its Contract declares the family (the contract block above).
    private void ProvePlaced()
    {
        var saved = this.EnterBody(ExecutableBody.Declarations);
        foreach (var path in this.impls.InPass.Paths)
        {
            foreach (var (at, row) in CollectionsMarshal.AsSpan(path.PlacedConditions))
            {
                var specified = SpecifiedFamilyAt(at) is not null;
                if ((!specified && (path.InheritedFrom is not null || this.RecordedFailure(path.Use) != BindingRequirement.None)) || this.ProvesPlaced(path, at, row))
                {
                    continue;
                }

                if (specified)
                {
                    this.FormEvidence([row], at, stated: false);
                }
                else
                {
                    this.Record(path.Use, BindingRequirement.Unsupported, []);
                }
            }
        }

        this.formingBody = saved;
    }

    // Whether what `path` placed at `at` holds: the specification or the conformance's clause proves it with the path's column, or the family's Contract, by the
    // domain that each application owes, its `Self` the conforming Type. What an implementation uses is the comparison's with its requirement (Owe).
    private bool ProvesPlaced(BoundConformancePath path, Koto at, OriginRelation row)
    {
        if (at is FunctionKoto || Holds(at, new() { Requirement = new(path) }))
        {
            return true;
        }

        if ((FixedFamily(row.Longer) ?? FixedFamily(row.Shorter)) is not { } family)
        {
            return false;
        }

        var domain = AssociatedFormationType(family) is { } formation && path.Contract.Contract!.AssociatedStorage.Find(x => x.Symbol.Declaration == family) is { } identity
            ? this.WithInputs(this.types.Tuple([this.ContractType(this.SubstituteContractReference(formation, identity.Contract, out _), path.Scope, this.SelfType(path.Type))]), null) : null;
        return Holds(family, new(domain, null, null));

        bool Holds(Koto use, in CallableInstance comparison)
            => this.ProvesOriginOutlives(row.Longer, row.Shorter, use, default, comparison, Required(row.Cases)) &&
                (!row.Equality || this.ProvesOriginOutlives(row.Shorter, row.Longer, use, default, comparison, Required(row.Cases)));
    }
}
