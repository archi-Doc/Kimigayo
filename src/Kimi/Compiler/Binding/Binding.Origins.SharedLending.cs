// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// SPEC 15.5, exclusive lending through shared access, judged on the contract (15.6.4; the owner's O-844 (A) and O-846 (b)(R); DECISIONS
// R7-M418), a result rule of the signature beside 15.4.3's (Binding.Origins.Annotations.cs).
// Responsibility: for each declaration whose contract a caller reads (a function or method, a Closure over its Value signature, a
// requirement, a bodyless accessor requirement over its erased signature, a foreign import, a constructor, an accessor with a body through
// its executing function, AccessorFunction, a virtual or overriding function; its own contract, whatever an original declares), each
// exclusive layer of its result or of a storage it may write that an input lends only past a shared layer needs its referent Type
// proven Owned (15.2.3) under the declaration's premises.
// Input: the declaration's own contract's fact of SPEC 15.5 (TyCtxt.SharedLending, memoized per declaration;
// Binding.Lending.cs), never the contract: its rows and its limit sites; the Owned proof the erasure uses (ProveOwned,
// OwnedOrigins).
// Output: per asked layer (an output and a referent) not proven, over all its Semantics cases: where the walk's bound left its row open, one
// location-only Unsupported_Kd at the input; otherwise the Owned record (RecordOwned, numbered at its site: Refuted is
// UnsatisfiedConstraint_Kd, Unknown UnprovenConstraint_Kd) at the output's declared Type as written (SharedLendingSite):
// the kept `R is Owned`, the reason row "exclusive lending through shared access" with the input's ordinal (OwnedMemberKind.SharedLending),
// the Origin through which R's OwnedOrigins member is not static, from the proof's own work (OwnedMember), and the lending input's
// declared Type (Related, "input"); the adapter forms the text (ReportOwnedConversion).
// Invariants: judged once, in the Final pass's prologue (Binding.Check.cs, ProduceFailures, beside JudgeObligations' Owned kind), where
// every rejection the pass decides is recorded (an inherited binding's included), never in a provisional pass; the fact is read under
// the check's query site at the declaration (OpenQuerySite; G651 a2, F2), so what it forms has a running site and a part past Binding's
// height limit that a judgment needs is the located TypeHeightLimit_Kd at the input's written Type (OpenRetentionSite), which the check
// records again on a memo hit (the fact's Limits; an equal record is the one kept); an Error proof rests on the failed part it read, with no record.
// Must not: read a body or a raw pointer (SPEC 5: outside the analysis; where the contract does not show the lending, 5.2.2's
// obligation), judge at a call (O-844's (B), rejected), read raw layers again (retention's), or re-run a proof to explain itself.
public sealed partial class Binding
{
    private readonly HashSet<(bool Limit, int Value, BoundType? Referent)> lendingRecorded = new(); // JudgeLending's records: an asked layer by its output, a limit by the value whose Type it is at.

    // The syntax a fact's row is recorded at: the output's declared Type as written (the result's, or the written input's; a Closure's
    // call receiver, input `shift` - 1, is the literal), else the declaration (a constructor's `Self`). The record's text names the layer's
    // referent and its Related the lending input.
    private static Koto SharedLendingSite(Koto owner, int output, int shift)
        => (output >= 0 ? LendingInput(owner, output, shift) : owner switch
        {
            FunctionKoto function => function.ReturnType,
            PropertyAccessorKoto accessor => accessor.ReturnType,
            PropertyKoto property => property.TypeKoto,
            _ => null,
        }) ?? owner;

    // An input's declared Type as written (InputType); the declaration for one it does not write: the receiver of a Closure's call
    // (input 0 where `shift` is 1) and a drop's `self`.
    private static Koto LendingInput(Koto owner, int input, int shift)
        => input < shift || input - shift >= InputCount(owner) ? owner : InputType(owner, input - shift) ?? owner;

    // The declaration whose contract callers read, by its symbol (TyCtxt.SharedLending): a function, a Closure literal, a Property
    // requirement, or the executing function of an accessor with a body; null for a node that declares none.
    private BindingSymbol? LendingOwner(Koto owner) => owner switch
    {
        FunctionKoto when HirTables.Symbol(owner) is { Kind: BindingSymbolKind.Function } symbol && ReferenceEquals(symbol.Declaration, owner) => symbol,
        PropertyAccessorKoto { Body: not null } accessor when HirTables.Symbol(accessor)?.Kind == BindingSymbolKind.PropertyAccessor => HirTables.Symbol(this.AccessorFunction(Accessor(accessor))),
        PropertyKoto { IsContractRequirement: true } => HirTables.Symbol(owner) is { Property: not null } symbol ? symbol : null,
        _ => null,
    };

    private void JudgeSharedLending()
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            var owner = this.nodes[i];
            var site = this.OpenQuerySite(owner); // G2348 r4 R4.3: the fact's walks run under a site; the Owned proofs open their own.
            var symbol = this.LendingOwner(owner);
            var get = symbol is null ? SharedLendingFact.None : this.types.SharedLending(symbol, setter: false);
            var set = symbol?.Property is null ? SharedLendingFact.None : this.types.SharedLending(symbol, setter: true);
            this.CloseQuerySite(site);
            this.JudgeLending(owner, get);
            this.JudgeLending(owner, set);
        }
    }

    // One contract's records. A limit site is recorded again (a memo hit's record). Each asked layer, an output and a referent, has one record over
    // all cases: the Owned record of the first case whose row the bound did not leave open, else, at one site once, the located limit.
    private void JudgeLending(Koto owner, SharedLendingFact fact)
    {
        var shift = owner is FunctionKoto { IsAnonymous: true } ? 1 : 0; // A Closure's input 0 is its call receiver.
        foreach (var limit in fact.Limits)
        {
            _ = this.Record(limit, BindingRequirement.TypeHeightLimit, []);
        }

        if (fact.Beyond)
        {
            _ = this.RecordErasure(owner, BindingRequirement.Unsupported, []); // More Semantics cases than are judged, of a contract that no CaseLimit record stands for.
        }

        for (var i = 0; i < 2 * fact.Rows.Length; i++)
        {
            var (_, output, referent, input, limit) = fact.Rows[i % fact.Rows.Length];
            if (limit != (i >= fact.Rows.Length) || this.lendingRecorded.Contains((false, output, referent)))
            {
                continue; // The limits' rows after the others.
            }

            var site = SharedLendingSite(owner, output, shift);
            this.failedCause = null;
            var rest = default(OwnedRest);
            var proof = referent is null ? ConstraintProof.Unknown : this.ProveOwned(referent, site, out rest);
            if (proof is ConstraintProof.Proven or ConstraintProof.Error)
            {
                continue;
            }

            if (limit)
            {
                _ = this.lendingRecorded.Add((true, input, null)) && this.RecordErasure(SharedLendingSite(owner, input, shift), BindingRequirement.Unsupported, []);
                continue;
            }

            this.lendingRecorded.Add((false, output, referent));

            // The member of R's OwnedOrigins through which a non-static Origin enters, from the proof's own work (OwnedMember).
            var entered = this.OwnedMember(null, rest, site, ExecutableBody.Declarations).Origin;
            this.RecordOwned(site, site, referent!, (OwnedMemberKind.SharedLending, input, -1), entered, proof == ConstraintProof.Refuted, LendingInput(owner, input, shift));
        }

        this.lendingRecorded.Clear();
    }
}
