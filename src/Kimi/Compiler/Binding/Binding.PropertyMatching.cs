// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // A non-standard operation's input and Origin binding arrays on its path, kept with the path and reallocated only when a count
    // changes (BoundConformancePath.PropertyWitnessOrigins).
    private static (BoundOrigin[] Inputs, BoundOrigin[] Origins) OperationOrigins(BoundConformancePath path, BoundAccessor requirement, int inputCount, int originCount)
    {
        var entries = path.PropertyWitnessOrigins ??= new();
        for (var i = 0; i < entries.Count; i++)
        {
            var (key, inputs, origins) = entries[i];
            if (ReferenceEquals(key, requirement))
            {
                if (inputs.Length != inputCount || origins.Length != originCount)
                {
                    inputs = inputs.Length == inputCount ? inputs : new BoundOrigin[inputCount];
                    origins = origins.Length == originCount ? origins : new BoundOrigin[originCount];
                    entries[i] = (key, inputs, origins);
                }

                return (inputs, origins);
            }
        }

        var entry = (Requirement: requirement, Inputs: new BoundOrigin[inputCount], Origins: new BoundOrigin[originCount]);
        entries.Add(entry);
        return (entry.Inputs, entry.Origins);
    }

    // SPEC 11.9.1, 8.6.3 (R7-C2e2 e2-5b): a property requirement's implementation: its selection and headers are formation reads, its
    // conditions and operations one evidence (BeginEvidence) conjoined to the end, which supplies none where it read a held part.
    private ConstraintProof VerifyPropertyRequirement(BoundConformancePath conformance, BoundProperty requirement, BoundType self, BindingScope scope, MemberSelection? retained = null)
    {
        this.BindHeader(requirement.Symbol);
        var selection = retained ?? this.LookupMember(self, requirement.Symbol.Name, scope, LookupRole.Value, self);
        if (selection.Pending)
        {
            return ConstraintProof.Unknown; // An early Unknown (R2.1): every later part reads the selection.
        }

        if (selection.Ambiguous || selection.Member?.Property is not { } implementation)
        {
            return ConstraintProof.Refuted;
        }

        this.BindHeader(implementation.Symbol);
        var mark = this.BeginEvidence();
        var proof = ConstraintProof.Unknown;
        try
        {
            proof = this.ProveMemberConditions(implementation.Symbol, selection.DeclaringType, scope, conformance.Use);
            if (proof is not (ConstraintProof.Refuted or ConstraintProof.Error))
            {
                proof = CombineProof(proof, this.MatchPropertyOperation(conformance, requirement.Getter, implementation.Getter, self, scope, selection), true);
                if (requirement.Setter.IsPresent)
                {
                    proof = CombineProof(proof, this.MatchPropertyOperation(conformance, requirement.Setter, implementation.Setter, self, scope, selection), true);
                }
            }
        }
        finally
        {
            proof = this.EndEvidence(mark, proof, out _);
        }

        if (proof is ConstraintProof.Proven or ConstraintProof.Unknown)
        {
            var witness = new BoundWitness(new(requirement.Symbol, conformance.Contract), implementation.Symbol);
            conformance.WitnessStorage.Add(witness);
            conformance.WitnessMap.Add(witness.Identity, witness);
        }

        return proof;
    }

    private ConstraintProof MatchPropertyOperation(BoundConformancePath conformance, BoundAccessor requirement, BoundAccessor implementation, BoundType self, BindingScope scope, MemberSelection selection)
    {
        if (!implementation.IsPresent || !this.AccessCovers(implementation.Property.Symbol, conformance.Type, conformance.Contract, implementation.Access))
        {
            return ConstraintProof.Refuted;
        }

        if (this.SuppliesNoEvidence(new(requirement), new(implementation)))
        {
            return ConstraintProof.Refuted; // As a function's (VerifyConformance): the clause's own record. An Error is a part's, whose record is its cause.
        }

        if (requirement.Receiver is not { } receiver || requirement.Result is not { } result)
        {
            return this.UnreadPart(requirement.Property.Declaration.TypeKoto); // An early answer (R2.1): every later part reads the receiver and the result.
        }

        // R7-C2e2 e2-5b (design R3.3.6): the requirement's parts as written, formed in the comparison, as the implementation's are.
        var demanded = new FnSig(requirement);
        var (writtenReceiver, writtenResult, writtenInput) = (receiver, this.WrittenSignaturePart(demanded, demanded.InputCount)!, this.WrittenSignaturePart(demanded, 1));
        receiver = this.RequirementPart(receiver, conformance, scope, self);
        result = this.RequirementPart(writtenResult, conformance, scope, self);
        var input = writtenInput is null ? null : this.RequirementPart(writtenInput, conformance, scope, self);
        var kind = PropertyWitnessKind.AccessorCall;
        BoundOrigin[] inputOrigins = [];
        BoundOrigin[] originBindings = [];
        ConstraintProof proof;
        if (!implementation.IsStandard)
        {
            (inputOrigins, var origins) = OperationOrigins(conformance, requirement, InputOriginCount(implementation.Binder), implementation.Declaration?.Origins.Count ?? 0);
            Array.Clear(origins);
            originBindings = origins;
            Array.Clear(inputOrigins);
            proof = this.CompareCallableContracts(new(requirement), new(implementation), scope, conformance, self, selection.DeclaringType, [], origins, inputOrigins, selection.Path).Proof;
        }
        else
        {
            var signature = new FnSig(implementation);
            if (selection.DeclaringType is null || this.WrittenSignaturePart(signature, signature.InputCount + 1) is not { } storageType || // the Field, as written
                this.PartTypeIn(storageType, selection.DeclaringType, scope) is not { } stored)
            {
                return this.UnreadPart(implementation.Property.Declaration.TypeKoto); // An early answer (R2.1): every later part reads the Field's Type.
            }

            // SPEC 5.7 Reading and Writing a Field: a bridge reads and writes the Field's Place as `raw/T`, whatever layer it holds.
            var field = this.ReadHolder(stored);

            var getter = requirement.Kind == PropertyAccessorKind.Get;
            var held = this.heldPairs; // The held sink's mark (RestsOnHeld): a bridge fit that read a held pair is Unknown.

            if (receiver.Kind != BoundTypeKind.Semantics || receiver.Semantics != (getter ? SemanticsKind.Ref : SemanticsKind.Uniq) || !ReferenceEquals(receiver.Components[0], self))
            {
                return ConstraintProof.Refuted;
            }

            // SPEC 11.9.2, 8.6.3, 8.2.3 Refuted, 8.3.3 Limits (O-639 (e) A4-2; the owner's O-690 (a)): the Field's Type and the required
            // Type are one Type by the identification's relation (SignatureRelation), so a side no evidence decides (R9's HeldSide: a
            // Field typed by a projection rested on a reached limit's record) is held, its record the proof's limit, never Refuted for
            // looking different; the fit that read it is Unknown (RestsOnHeld).
            if (!getter)
            {
                kind = PropertyWitnessKind.StorageSet;
                // SPEC 11.9.2, 5.7 Writing a Field: the bridge writes its input where no unsafe context can enclose it, so a write that
                // needs one (WritesHolder, the unsafe-context write rule's judgment) refutes it.
                proof = input is not null && implementation.Property.Declaration.DeclarationKind == PropertyDeclarationKind.Var &&
                    !this.WritesHolder(stored, null) && this.SignatureRelation(input, field, requirement.Binder, implementation.Binder, scope, conformance.Use) != ConstraintProof.Refuted &&
                    this.IsSubtypeAt(input, field, conformance.Use, Bridge()) && ReferenceEquals(result, BoundType.Unit) ?
                    this.RestsOnHeld(held, ConstraintProof.Proven) : ConstraintProof.Refuted;
            }
            else if (this.SignatureRelation(field, result, implementation.Binder, requirement.Binder, scope, conformance.Use) != ConstraintProof.Refuted)
            {
                kind = PropertyWitnessKind.StorageCopy;
                proof = this.IsSubtypeAt(field, result, conformance.Use, Bridge())
                    ? CombineProof(this.RestsOnHeld(held, ConstraintProof.Proven), this.ProveCopy(field, scope, conformance.Use), true)
                    : ConstraintProof.Refuted;
            }
            else if (result is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref, Origin: { } resultOrigin } && receiver.Origin is { } receiverOrigin && OriginOutlives(receiverOrigin, resultOrigin))
            {
                // SPEC 11.9.1, 10.7, 3.8 (R7-C2e2 e2-5b, design R3.3): a borrowed Field fits a `ref` result whose target it is a subtype of,
                // the judge's relation (the two may differ in Origin bindings); a fit that read a held pair supplies no evidence (RestsOnHeld).
                kind = PropertyWitnessKind.StorageBorrow;
                proof = this.IsSubtypeAt(field, result.Components[0], conformance.Use, Bridge()) ? this.RestsOnHeld(held, ConstraintProof.Proven) : ConstraintProof.Refuted;
            }
            else if (result is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref, Origin: null })
            {
                proof = this.UnreadPart(requirement.Property.Declaration.TypeKoto); // A held `ref` Type has no Origin yet (BindType), so the loan is unread.
            }
            else
            {
                proof = ConstraintProof.Refuted;
            }

            proof = proof == ConstraintProof.Refuted && this.AwaitsConditions(Bridge()) ? ConstraintProof.Unknown : proof;
        }

        if (proof == ConstraintProof.Proven)
        {
            var objectProof = kind == PropertyWitnessKind.AccessorCall && selection.Path is not null ? ProjectedReceiverProof(implementation.Property.Symbol, implementation) : ConstraintProof.Proven;
            var witness = new BoundPropertyWitness(requirement, implementation, kind, receiver, input, result, selection.DeclaringType!, inputOrigins, selection.Path, objectProof) { Origins = originBindings, Contract = conformance.Contract };
            conformance.PropertyWitnessStorage.Add(witness);
            conformance.PropertyWitnessMap.Add((witness.Identity, requirement.Kind), witness);
            if (objectProof == ConstraintProof.Unknown)
            {
                conformance.Unsupported = true; // SPEC 12.7: OCC-X (UnsupportedProof).
                return proof;
            }

            proof = CombineProof(proof, objectProof, true);
        }

        return proof;

        // SPEC 11.9.1, 8.8.2: a bridge is compared as a function requirement is, at the conformance and in its scope: the Field's Type against
        // the required input or result under that scope's premises and admitted sets (PLAN G801). The Field's Type is well formed
        // wherever its Type is, so a bridge adds no input premise of its own.
        CallableInstance Bridge() => this.RequirementComparison(
            input is null ? [receiver] : [receiver, input],
            result,
            this.Compared(requirement.Binder, writtenInput is null ? [writtenReceiver] : [writtenReceiver, writtenInput], writtenResult, conformance, self, scope));
    }
}
