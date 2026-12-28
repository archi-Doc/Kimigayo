// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private OwedContract CompareCallableContracts(FnSig requirement, FnSig implementation, BindingScope scope, BoundConformancePath conformance, BoundType self, BoundType? declaringType, BoundType?[] arguments, BoundOrigin[] origins, BoundOrigin[] inputs, BoundMemberPath? path = null, PremiseEvidence? evidence = null)
    {
        if (requirement.InputCount != implementation.InputCount)
        {
            return OwedContract.Refused;
        }

        // SPEC 8.6.3, 15.3.7: the comparison is made at the conformance, in the conforming declaration's terms; the requirement gives its parts
        // and premises at the bound reference alone (RequirementPart, ComparedRequirement), never its place.
        var held = this.heldPairs; // The held sink's mark (RestsOnHeld): a judgment of the comparison that read a held pair is Unknown.
        var inference = this.BeginOriginInference(this.RentInference(conformance.Use, implementation.Binder));
        var declared = this.RentTypes(requirement.InputCount);
        var demanded = this.RentTypes(requirement.InputCount);
        var written = this.RentTypes(requirement.InputCount);
        var instantiated = this.RentTypes(requirement.InputCount);
        var count = 0;
        var owned = this.OwnerCorrespondence(requirement, implementation, arguments, scope);
        var session = this.OpenPremiseSession(); // PLAN G1082: the comparison's proof requests share its premise environment.
        try
        {
            var pairs = SubstitutionOf(implementation.Binder, declaringType, arguments.AsSpan(0, requirement.GenericCount), default);
            for (var i = 0; i < requirement.InputCount; i++)
            {
                var required = this.WrittenSignaturePart(requirement, i); // R7-C2e2 e2-5b: both sides as written, formed in the comparison (design R3.2).
                var actual = this.WrittenSignaturePart(implementation, i);
                if (required is null || actual is null)
                {
                    if (required != actual)
                    {
                        return OwedContract.Refused;
                    }

                    continue;
                }

                declared[count] = required;
                required = this.RequirementPart(required, conformance, scope, self);
                if (i == requirement.ReceiverIndex && path is not null)
                {
                    required = this.ProjectRequirementReceiver(required, self, declaringType)!;
                    if (required is null)
                    {
                        return OwedContract.Refused;
                    }
                }

                // SPEC 8.6.3, 8.4.2, 8.8.2: the inputs that MatchesRequirement identified in the path's scope, each side under one
                // correspondence of the slots, beside the requirement's premises (`scope`). One that no evidence decides rests on what does.
                required = this.ReadLayers(required, scope); // SPEC 8.2.3 Structure: the part meets its correspondent, the projected receiver too.
                var corresponded = Corresponding(actual);
                actual = this.ProjectCallableType(actual, declaringType);
                var identified = actual is null || corresponded is null ? ConstraintProof.Refuted
                    : this.SignatureRelation(required, this.ComparedType(corresponded, scope), requirement.Binder, implementation.Binder, scope, conformance.Use);
                if (identified != ConstraintProof.Proven)
                {
                    return identified == ConstraintProof.Unknown ? OwedContract.Rests : OwedContract.Refused;
                }

                // SPEC 8.6.3 (owner O-885): the input's Types under the correspondence (`pairs`), its one application, over which the solve
                // reads its well-formedness (Bound). A Type it does not form (a slot it leaves unbound, or past the height limit with
                // RefuseHeight's record) refuses the conformance, as `corresponded` above does.
                if (Solvable(actual!) is not { } own || this.Substitute(own, pairs) is not { } image)
                {
                    return OwedContract.Refused;
                }

                written[count] = own;
                instantiated[count] = image;
                demanded[count++] = this.ClassForm(required, scope, out _);
            }

            var output = this.WrittenSignaturePart(requirement, requirement.InputCount);
            var expected = output is null ? null : this.ClassForm(this.ReadLayers(this.RequirementPart(output, conformance, scope, self), scope), scope, out _);
            var compared = this.Compared(requirement.Binder, declared.AsSpan(0, count), output, conformance, self, scope) with { Evidence = evidence };

            // SPEC 15.3.7, 15.6.1, the owner's (a): a whole-contract comparison; each of its proofs, its solve's too, assumes the own
            // well-formedness of the requirement as substituted (Self, the Type's arguments), as 10.7's does (ContractFits).
            var comparison = this.RequirementComparison(demanded.AsSpan(0, count), expected, compared);
            inference.Comparison = comparison;

            // SPEC 8.15.2, 15.6.5, 23.1.1 (PLAN G2957): the relations of a slot whose binder has no number here are owed in every case and given
            // in none, which would refuse valid implementations: the conformance's limit, as OCC-X is (UnsupportedProof).
            var at = new UseScope(conformance.Use);
            foreach (var binder in comparison.Expected!.PairLayerBinders)
            {
                if (this.PairSlotCondition(binder.WholeType!, ref at, comparison) == BorrowPattern.All || this.OwnerCase(binder.WholeType!, ref at, comparison) == BorrowPattern.All)
                {
                    conformance.Unsupported = true;
                    return OwedContract.Proven;
                }
            }

            // The comparison is formed before any of its judgments, the bounds its solve collects included (PLAN G801). SPEC 15.3.7: only
            // the implementation's call Origins are solved (Bound), also under its result premises, read under Corresponding's binding
            // (SPEC 8.1.2) as the rows after the solve are, and its declared relations.
            var produced = this.WrittenSignaturePart(implementation, implementation.InputCount);
            var projected = produced is not null && expected is not null && this.ProjectCallableType(produced, declaringType) is { } part ? Solvable(part) : null;
            var bound = produced is not null && Corresponding(produced) is { } corresponding ? this.ComparedType(corresponding, scope, self) : null;
            if (!this.Bound(inference, written.AsSpan(0, count), instantiated.AsSpan(0, count), demanded.AsSpan(0, count), projected, expected, origins, inputs, declaringType, pairs, bound, conformance.Use, conformance.Use))
            {
                // SPEC 15.3.6: no candidate or a conflict may rest on a skipped held pair. An early verdict (R7-C2e2 e2-5b R2.1): every
                // later part reads the solution (the Origins bound here).
                return this.AwaitsConditions(comparison) ? OwedContract.Rests : this.Unsolved(held, inference.Failure);
            }

            // SPEC 10.7, 15.6.1 (RR-1 c2 design 0.1, 2.1, 2.3): the implementation's signature under the solution, the solve having read
            // the written parts; a result that one side lacks takes the required part's place (the verdict is Unknown), a `Never` result is
            // compared as the required result (CompatibleResult); then the walk's Function arm fits the members and owes the rows
            // (ContractRelations.Owe), the result premises, a getter's too (SPEC 15.3.7, 11.9.1). R7-C3 (C-f4;
            // design §3, J3; SPEC 8.2.3, 8.6.3; DECISIONS BU-209): the walk forms the root's pair in the comparison's one view, its relation
            // scope, the requirement's premises at this conformance (`scope`), in which the solve read both sides formed too, so that an
            // identity that names an Origin (`T is ref{a}/i32`) aligns it; the solve's input premises are over the correspondence
            // (ContractRelations.Bound; owner O-885).
            for (int i = 0, j = 0; i < requirement.InputCount; i++)
            {
                if (requirement.Input(i) is null)
                {
                    continue;
                }

                if (Translate(this.WrittenSignaturePart(implementation, i)!) is not { } actual)
                {
                    return OwedContract.Refused;
                }

                written[j++] = actual;
            }

            var place = comparison.Expected!.Components[1];
            var result = produced is not null && expected is not null ? Translate(produced) : null;
            var signature = this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [count == 0 ? BoundType.Unit : this.types.Tuple(written.AsSpan(0, count)), result is null ? place : CompatibleResult(result, place)]);
            var owed = this.CompareContracts(new(signature, implementation.Binder, declaringType, pairs, origins, inputs), comparison, conformance.Use, OriginPart.Judged, held);

            // A pass rests on what the implementation has not stated yet: its result's Type, or a clause of its list (SPEC 15.6.1; PLAN G2869),
            // which is still being formed while an associated-inference request is open, and for good where its result names an associated Type
            // whose inference failed. A refusal rests on the conditions that the pass has not published (AwaitsConditions). SPEC 8.2.3, 8.5.5,
            // 8.6.3: a projection that both sides write is one Type whatever its value is, so a pass stands though the header waits for a value,
            // where the implementation writes no clause of its own, whose proof may read the value. What the header has not formed is judged then:
            // once the values are stored (inferredBindingsStored), CheckDeclaredConformance makes this comparison over the signatures with them, and
            // it owes the Origins that a Type holding the value withheld (BindType), and the domains and relations that the implementation assumes.
            var rests = owed.Proof switch
            {
                ConstraintProof.Proven => result is null || !(this.StateClauses(implementation.Binder) ||
                    (implementation.Function is not { TypeConstraints.Count: not 0 } && OriginClauses.Get(implementation.Accessor?.Declaration ?? implementation.Binder).Count == 0)),
                ConstraintProof.Refuted => this.AwaitsConditions(comparison),
                _ => false,
            };
            return rests ? OwedContract.Rests : owed;
        }
        finally
        {
            session?.Close();
            if (owned is not null)
            {
                this.typeScratch.Return(owned, clearArray: true);
            }

            this.typeScratch.Return(instantiated, clearArray: true);
            this.typeScratch.Return(written, clearArray: true);
            this.typeScratch.Return(demanded, clearArray: true);
            this.typeScratch.Return(declared, clearArray: true);
            this.ReturnInference(inference);
        }

        // An implementation's part as the solve relates it to the demanded one, position by position: with its own slots, whose binders are
        // read at its own clauses (PLAN G801), but the requirement's for a binder that forms no layer here (OwnerCorrespondence), since the
        // demanded part has the layer's target at that position.
        BoundType? Solvable(BoundType part)
            => (owned is null ? part : this.SubstituteType(part, implementation.Binder, owned.AsSpan(0, requirement.GenericCount))) is { } related ? this.CallableContractType(related, scope) : null;

        // An implementation Type with the requirement's slots for its own and its declaring Type's arguments projected.
        BoundType? Corresponding(BoundType type)
            => this.SubstituteType(type, implementation.Binder, arguments.AsSpan(0, requirement.GenericCount)) is { } substituted ? this.ProjectCallableType(substituted, declaringType) : null;

        BoundType? Translate(BoundType type)
        {
            if (Corresponding(type) is not { } substituted)
            {
                return null;
            }

            substituted = this.SubstituteStoredOrigins(substituted, implementation.Binder, origins.AsSpan(0, implementation.OriginCount), inputs.AsSpan(0, InputOriginCount(implementation.Binder)), requirement.Binder);
            return this.ComparedType(substituted, scope, self);
        }
    }

    // SPEC 8.4.3, 8.6.3: the requirement that `binder` states with the inputs `inputs` and the result `result`, as written, compared for
    // `conformance` at its conforming Type `self` in `scope`.
    private ComparedRequirement Compared(Koto binder, ReadOnlySpan<BoundType> inputs, BoundType? result, BoundConformancePath conformance, BoundType self, BindingScope scope)
        => new(binder, this.SignatureType(inputs, result), conformance, this.ReferenceOf(conformance.Contract, conformance.Type), self, scope);

    private BoundType SignatureType(ReadOnlySpan<BoundType> inputs, BoundType? result)
        => this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [inputs.Length == 0 ? BoundType.Unit : this.types.Tuple(inputs), result ?? BoundType.Unit]);

    // SPEC 8.1.1, 8.6.3: the implementation's own slots as its comparison's solve reads them where the comparison's premises `scope` admit
    // owner alone for some pair of the requirement (`arguments`, its slots): that pair's, whose occurrences have no outer Origin and no
    // variance of their own, else the implementation's own; null where there is no such pair. Rented; its caller returns it.
    private BoundType?[]? OwnerCorrespondence(FnSig requirement, FnSig implementation, BoundType?[] arguments, BindingScope scope)
    {
        BoundType?[]? slots = null;
        for (var i = 0; i < requirement.GenericCount; i++)
        {
            if (arguments[i] is { Symbol: { Kind: BindingSymbolKind.SemanticsTarget } binder } pair && this.AdmitsOwnerAlone(binder, scope))
            {
                if (slots is null)
                {
                    slots = this.typeScratch.Rent(requirement.GenericCount);
                    for (var own = 0; own < requirement.GenericCount; own++)
                    {
                        slots[own] = HirTables.Symbol(implementation.Binder)!.Schema!.GenericSlots[own].Symbol.WholeType;
                    }
                }

                slots[i] = pair;
            }
        }

        return slots;
    }

    // SPEC 8.8.2, 15.3.7: the whole-contract comparison of one requirement as substituted, its required inputs `inputs` and result
    // `result`, judged in the conformance scope of `requirement`, of D, P and its premises, which gives its relations their
    // premises and its pair binders their admitted sets and numbers (Binding.RelationScope; PLAN G801). The one producer of a comparison's
    // requirement and so of its scope: a callable implementation's comparison (CompareCallableContracts) and a stored Field's bridge
    // (MatchPropertyOperation) form theirs here.
    // It has no row sink (CallableInstance.Rows): a contract match is no reader of region conjuncts, so its premises alone decide (B-3).
    // Its scope gives its relations the held arm (HeldSide, counted in heldPairs), which its readers read.
    private CallableInstance RequirementComparison(ReadOnlySpan<BoundType> inputs, BoundType? result, in ComparedRequirement requirement)
        => new(this.SignatureType(inputs, result), requirement.Binder, null) { Requirement = requirement };

    private BoundType? ProjectCallableType(BoundType type, BoundType? declaringType)
        => declaringType is null ? type : this.StoredType(type, declaringType);
}
