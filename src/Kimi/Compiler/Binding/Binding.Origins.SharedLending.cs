// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 15.5, exclusive lending through shared access, judged on the contract (15.6.4; the owner's O-844 (A) and O-846 (b)(R); DECISIONS
// R7-M<m>), a result rule of the signature beside 15.4.3's (Binding.Origins.Annotations.cs).
// Responsibility: for each declaration whose contract a caller reads (a function or method, a Closure over its Value signature, a
// requirement, a bodyless accessor requirement over its erased signature, a foreign import, a constructor, an accessor with a body through
// its executing function, AccessorFunction, a virtual or overriding function; its own contract, whatever an original declares), each
// exclusive position of its result or of a storage it may write that only a shared input may lend
// (CallRetention.SharedLent) needs the position's referent Type proven Owned (15.2.3) under the declaration's premises.
// Input: the declaration's own call retention (TyCtxt.Retains with no Subst), its SharedLent rows; the Owned proof the erasure uses
// (ProveOwned, OwnedOrigins).
// Output: per row not proven, the Owned record (RecordOwned, through the constraint family's recorder: Refuted is
// UnsatisfiedConstraint_Kd, Unknown UnprovenConstraint_Kd) at the position's layer as the declaration writes it (SharedLendingSite):
// the kept `R is Owned`, the reason row "exclusive lending through shared access" with the input's ordinal (OwnedMemberKind.SharedLending),
// the Origin through which R's OwnedOrigins member is not static, from the proof's own work (OwnedMember), and the lending input's
// declared Type (Related, "input"); the adapter forms the text (ReportOwnedConversion).
// Invariants: judged once, in the Final pass's prologue (Binding.Check.cs, ProduceFailures, beside JudgeObligations' Owned kind), where
// every rejection the pass decides is recorded (an inherited binding's included), never in a provisional pass; a contract past
// Binding's limits (CallRetention.Limit, Unsupported) or Deep, whose rows a missing exclusive route past the bound may leave, judges
// nothing (A5 records the limit at its calls); an Error proof rests on the failed part it read, with no record.
// Must not: read a body or a raw pointer (SPEC 5: outside the analysis; where the contract does not show the lending, 5.2.2's
// obligation), judge at a call (O-844's (B), rejected), read raw layers again (retention's), or re-run a proof to explain itself.
public sealed partial class Binding
{
    // The syntax a SharedLent row's layer is written at: its occurrence in the output's declared Type (the result's, or the written input's;
    // a Closure's call receiver, input `shift` - 1, is the literal), else that declared Type (a layer a Field or a Type argument's binding
    // declares), else the declaration (a constructor's `Self`).
    private static Koto SharedLendingSite(Koto owner, int output, BoundType layer, int shift)
    {
        var declared = output >= 0 ? LendingInput(owner, output, shift) : owner switch
        {
            FunctionKoto function => function.ReturnType,
            PropertyAccessorKoto accessor => accessor.ReturnType,
            PropertyKoto property => property.TypeKoto,
            _ => null,
        };

        return declared is null ? owner : Occurrence(declared, layer) ?? declared;

        static Koto? Occurrence(Koto syntax, BoundType layer)
        {
            if (ReferenceEquals(HirTables.TypeOf(syntax), layer))
            {
                return syntax;
            }

            for (var i = 0; i < syntax.TypeComponentCount; i++)
            {
                if (Occurrence(syntax.TypeComponent(i), layer) is { } found)
                {
                    return found;
                }
            }

            return null;
        }
    }

    // An input's declared Type as written (InputType); the declaration for one it does not write: the receiver of a Closure's call
    // (input 0 where `shift` is 1) and a drop's `self`.
    private static Koto LendingInput(Koto owner, int input, int shift)
        => input < shift || input - shift >= InputCount(owner) ? owner : InputType(owner, input - shift) ?? owner;

    // The contract callers read of a declaration (TyCtxt.Retains, no Subst; a Closure's over its Value signature, its call receiver at input
    // 0, `shift` 1; a bodyless accessor requirement's erased signature), or null for a node that declares none; a contract over a signature
    // that did not form is the Limit (TyCtxt.SignatureFormed), which rests on that failure.
    private CallRetention? LendingContract(Koto owner, out int shift)
    {
        shift = 0;
        if (owner is FunctionKoto { IsAnonymous: true } literal)
        {
            if (HirTables.TypeOf(literal) is not { Kind: BoundTypeKind.Closure } closure || BoundClosure.Of(closure)?.Signature is null)
            {
                return null;
            }

            shift = this.types.HasReceiverInput(closure) ? 1 : 0;
            return this.types.Retains(closure, this.ClosureDefinitionSignature(closure)!, null, []);
        }

        var function = owner switch
        {
            FunctionKoto declared when HirTables.Symbol(declared) is { Kind: BindingSymbolKind.Function } symbol && ReferenceEquals(symbol.Declaration, declared) => declared,
            PropertyAccessorKoto { Body: not null } accessor when HirTables.Symbol(accessor)?.Kind == BindingSymbolKind.PropertyAccessor => this.AccessorFunction(Accessor(accessor)),
            _ => null,
        };

        return function is not null && HirTables.Symbol(function) is { } callee ? this.types.Retains(callee, null, null, []) : null;
    }

    // A bodyless accessor requirement's contract: callers read its erased signature (TyCtxt.RequirementSignatures' AccessorSignature), here in
    // the Contract's own terms, as a query that records nothing (QueryRetention); null for an accessor the requirement does not declare.
    private CallRetention? RequirementLending(BoundAccessor accessor)
    {
        if (accessor is not { IsPresent: true, Result: { } result })
        {
            return null;
        }

        BoundType[] inputs = accessor.Receiver is null ? accessor.Input is null ? [] : [accessor.Input] : accessor.Input is null ? [accessor.Receiver] : [accessor.Receiver, accessor.Input];
        using var query = this.QueryRetention();
        return this.RetainsErased(accessor.Binder, inputs, result, new(accessor.Binder, null, Relates: true), []);
    }

    private void JudgeSharedLending()
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            var owner = this.nodes[i];
            if (owner is PropertyKoto { IsContractRequirement: true } && HirTables.Symbol(owner)?.Property is { } property)
            {
                this.JudgeLending(owner, this.RequirementLending(property.Getter), 0);
                this.JudgeLending(owner, this.RequirementLending(property.Setter), 0);
            }
            else
            {
                this.JudgeLending(owner, this.LendingContract(owner, out var shift), shift);
            }
        }
    }

    // Each SharedLent row of one contract not proven Owned: its record.
    private void JudgeLending(Koto owner, CallRetention? retention, int shift)
    {
        if (retention is not { IsLimit: false, IsDeep: false })
        {
            return;
        }

        foreach (var (output, layer, referent, input) in retention.SharedLent)
        {
            var site = SharedLendingSite(owner, output, layer, shift);
            this.failedCause = null;
            var proof = this.ProveOwned(referent, site, out var rest);
            if (proof is ConstraintProof.Proven or ConstraintProof.Error)
            {
                continue;
            }

            // The member of R's OwnedOrigins through which a non-static Origin enters, from the proof's own work (OwnedMember).
            var entered = this.OwnedMember(null, rest, site, ExecutableBody.Declarations).Origin;
            this.RecordOwned(site, site, referent, (OwnedMemberKind.SharedLending, input, -1), entered, proof == ConstraintProof.Refuted, LendingInput(owner, input, shift));
        }
    }
}
