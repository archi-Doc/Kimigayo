// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private ConstraintProof CompareCallableContracts(FnSig requirement, FnSig implementation, BindingScope scope, BoundConformancePath conformance, BoundType self, BoundType? declaringType, BoundType?[] arguments, BoundOrigin[] origins, BoundOrigin[] inputs, BoundMemberPath? path = null)
    {
        if (requirement.InputCount != implementation.InputCount)
        {
            return ConstraintProof.Refuted;
        }

        var held = this.heldPairs; // The held sink's mark (RestsOnHeld): a judgment of the comparison that read a held pair is Unknown.
        var inference = this.BeginOriginInference(this.RentInference(requirement.Binder, implementation.Binder));
        var demanded = this.RentTypes(requirement.InputCount);
        var written = this.RentTypes(requirement.InputCount);
        var count = 0;
        var session = this.OpenPremiseSession(); // PLAN G1082: the comparison's proof requests share its premise environment.
        try
        {
            for (var i = 0; i < requirement.InputCount; i++)
            {
                var required = this.WrittenSignaturePart(requirement, i); // R7-C2e2 e2-5b: both sides as written, formed in the comparison (design R3.2).
                var actual = this.WrittenSignaturePart(implementation, i);
                if (required is null || actual is null)
                {
                    if (required != actual)
                    {
                        return ConstraintProof.Refuted;
                    }

                    continue;
                }

                required = this.ContractType(required, scope, self);
                if (i == requirement.ReceiverIndex && path is not null)
                {
                    required = this.ProjectRequirementReceiver(required, self, declaringType)!;
                    if (required is null)
                    {
                        return ConstraintProof.Refuted;
                    }
                }

                // SPEC 8.6.3, 8.4.2: the slots correspond before the requirement's premises in `scope` normalize either side.
                var corresponded = Corresponding(actual);
                actual = this.ProjectCallableType(actual, declaringType);
                if (actual is null || corresponded is null ||
                    !SignatureEquals(required, this.ContractType(corresponded, scope), requirement.Binder, implementation.Binder))
                {
                    return ConstraintProof.Refuted;
                }

                written[count] = this.ContractType(actual, scope);
                demanded[count++] = required;
            }

            var expected = this.WrittenSignaturePart(requirement, requirement.InputCount) is { } requiredOutput ? this.ContractType(requiredOutput, scope, self) : null;

            // SPEC 15.3.7, 15.6.1, the owner's (a): a whole-contract comparison; each of its proofs, its solve's too, assumes the own
            // well-formedness of the requirement as substituted (Self, the Type's arguments), as 10.7's does (ContractFits).
            var comparison = this.RequirementComparison(demanded.AsSpan(0, count), expected, requirement.Binder, scope);
            inference.Comparison = comparison;

            // The comparison is formed before any of its judgments, the bounds its solve collects included (PLAN G801). SPEC 15.3.7: only
            // the implementation's call Origins are solved (Bound), also under its result premises, read under Corresponding's binding
            // (SPEC 8.1.2) as the rows after the solve are, and its declared relations.
            var produced = this.WrittenSignaturePart(implementation, implementation.InputCount);
            var projected = produced is not null && expected is not null && this.ProjectCallableType(produced, declaringType) is { } part ? this.ContractType(part, scope) : null;
            var pairs = SubstitutionOf(implementation.Binder, declaringType, arguments.AsSpan(0, requirement.GenericCount), default);
            var bound = produced is not null && Corresponding(produced) is { } corresponding ? this.ContractType(corresponding, scope, self) : null;
            if (!this.Bound(inference, written.AsSpan(0, count), demanded.AsSpan(0, count), projected, expected, origins, inputs, declaringType, pairs, bound, conformance.Use, requirement.Binder))
            {
                // SPEC 15.3.6: no candidate or a conflict may rest on a skipped held pair. An early verdict (R7-C2e2 e2-5b R2.1): every
                // later part reads the solution (the Origins bound here).
                return this.RestsOnHeld(held, ConstraintProof.Refuted);
            }

            // SPEC 10.7, 15.6.1 (RR-1 c2 design 0.1, 2.1, 2.3): the implementation's signature under the solution, the solve having read
            // the written parts; a result that one side lacks takes the required part's place (the verdict is Unknown), a `Never` result is
            // compared as the required result (CompatibleResult); then the walk's Function arm fits the members and owes the rows
            // (ContractRelations.Owe), the result premises, a getter's too, under the conformance (SPEC 15.3.7, 11.9.1). R7-C3 (C-f4;
            // design §3, J3; SPEC 8.2.3, 8.6.3): the walk reads each pair in the comparison's one view, the requirement's premises at this
            // conformance (`scope`), both sides in their form there (`formed`); the slots' correspondence above and the solve read the
            // Types as given.
            for (int i = 0, j = 0; i < requirement.InputCount; i++)
            {
                if (requirement.Input(i) is null)
                {
                    continue;
                }

                if (Translate(this.WrittenSignaturePart(implementation, i)!) is not { } actual)
                {
                    return ConstraintProof.Refuted;
                }

                (written[j], demanded[j]) = (this.ClassForm(actual, scope, out _), this.ClassForm(demanded[j], scope, out _));
                j++;
            }

            var formed = this.RequirementComparison(demanded.AsSpan(0, count), expected is null ? null : this.ClassForm(expected, scope, out _), requirement.Binder, scope);
            var place = formed.Expected!.Components[1];
            var result = produced is not null && expected is not null && Translate(produced) is { } translated ? this.ClassForm(translated, scope, out _) : null;
            var signature = this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [count == 0 ? BoundType.Unit : this.types.Tuple(written.AsSpan(0, count)), result is null ? place : CompatibleResult(result, place)]);
            var walk = new RelationWalk(this, this, requirement.Binder, OriginPart.Judged);
            if (!walk.Compare(new(signature, implementation.Binder, declaringType, pairs, origins, inputs) { Conforming = conformance }, formed))
            {
                return walk.Failure.Clause is not null ? this.RestsOnHeld(held, ConstraintProof.Refuted) : ConstraintProof.Refuted; // A clause reads the solution above.
            }

            return result is null ? ConstraintProof.Unknown : this.RestsOnHeld(held, ConstraintProof.Proven);
        }
        finally
        {
            session?.Close();
            this.typeScratch.Return(written, clearArray: true);
            this.typeScratch.Return(demanded, clearArray: true);
            this.ReturnInference(inference);
        }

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
            return this.ContractType(substituted, scope, self);
        }
    }

    // SPEC 8.8.2, 15.3.7: the whole-contract comparison of one requirement as substituted, its required inputs `inputs` and result
    // `result`, judged in the conformance scope `scope` of D, P and the requirement's premises, which gives its relations their
    // premises and its pair binders their admitted sets (Binding.RelationScope; PLAN G801). The one producer of a comparison's scope:
    // a callable implementation's comparison (CompareCallableContracts) and a stored Field's bridge (MatchPropertyOperation) form theirs here.
    // It has no row sink (CallableInstance.Rows): a contract match is no reader of region conjuncts, so its premises alone decide (B-3).
    // Its scope gives its relations the held arm (HeldSide, counted in heldPairs), which its readers read.
    private CallableInstance RequirementComparison(ReadOnlySpan<BoundType> inputs, BoundType? result, Koto binder, BindingScope scope)
    {
        var demanded = inputs.Length == 0 ? BoundType.Unit : this.types.Tuple(inputs);
        var signature = this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [demanded, result ?? BoundType.Unit]);
        return new(signature, binder, null) { Scope = scope };
    }

    private BoundType? ProjectCallableType(BoundType type, BoundType? declaringType)
        => declaringType is null ? type : this.StoredType(type, declaringType);
}
