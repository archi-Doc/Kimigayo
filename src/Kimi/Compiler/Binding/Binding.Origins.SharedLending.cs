// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 15.5, exclusive lending through shared access, judged on the contract (15.6.4; the owner's O-844 (A) and O-846 (b)(R); DECISIONS
// R7-M418), a result rule of the signature beside 15.4.3's (Binding.Origins.Annotations.cs).
// Responsibility: for each declaration whose contract a caller reads (a function or method, a Closure over its Value signature, a
// requirement, a bodyless accessor requirement over its erased signature, a foreign import, a constructor, an accessor with a body through
// its executing function, AccessorFunction, a virtual or overriding function; its own contract, whatever an original declares), each
// exclusive position of its result or of a storage it may write that only a shared input may lend needs the position's referent Type
// proven Owned (15.2.3) under the declaration's premises.
// Input: the declaration's own contract's fact of SPEC 15.5 (TyCtxt.SharedLending, memoized beside Retains under the contract's key;
// Binding.Retention.SharedLending.cs), never the contract: its rows and its limit sites; the Owned proof the erasure uses (ProveOwned,
// OwnedOrigins).
// Output: per row not proven, at an Undecided position (the referent punnable for every binding, which only PLAN G562's sized punned fit
// decides, SPEC 5.2; Semantics cases beyond the bound of a declaration with no parts, SPEC 23.1.1) one location-only Unsupported_Kd at the site; otherwise the Owned record (RecordOwned, through the constraint
// family's recorder: Refuted is
// UnsatisfiedConstraint_Kd, Unknown UnprovenConstraint_Kd) at the output's declared Type as written (SharedLendingSite):
// the kept `R is Owned`, the reason row "exclusive lending through shared access" with the input's ordinal (OwnedMemberKind.SharedLending),
// the Origin through which R's OwnedOrigins member is not static, from the proof's own work (OwnedMember), and the lending input's
// declared Type (Related, "input"); the adapter forms the text (ReportOwnedConversion).
// Invariants: judged once, in the Final pass's prologue (Binding.Check.cs, ProduceFailures, beside JudgeObligations' Owned kind), where
// every rejection the pass decides is recorded (an inherited binding's included), never in a provisional pass; the fact is read under
// the check's query site at the declaration (OpenQuerySite; G651 a2, F2), so what it forms has a running site and a part past Binding's
// height limit that a judgment needs is the located TypeHeightLimit_Kd at the input's written Type (OpenRetentionSite), which the check
// fails again on a memo hit (the fact's Limits; Fail is idempotent); an Error proof rests on the failed part it read, with no record.
// Must not: read a body or a raw pointer (SPEC 5: outside the analysis; where the contract does not show the lending, 5.2.2's
// obligation), judge at a call (O-844's (B), rejected), read raw layers again (retention's), or re-run a proof to explain itself.
public sealed partial class Binding
{
    private readonly List<(int Row, ConstraintProof Proof, BoundOrigin? Entered, ulong Cases)> lendingFailed = new(); // JudgeLending's records, per fact.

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

    // SPEC 15.5's fact of the contract callers read of a declaration (TyCtxt.SharedLending, no Subst; a Closure's over its Value
    // signature, its call receiver at input 0, `shift` 1), or null for a node that declares none; a signature that did not form has none
    // (TyCtxt.SignatureFormed), which rests on that failure.
    private SharedLendingFact? LendingFact(Koto owner, out int shift)
    {
        shift = 0;
        if (owner is FunctionKoto { IsAnonymous: true } literal)
        {
            if (HirTables.TypeOf(literal) is not { Kind: BoundTypeKind.Closure } closure || BoundClosure.Of(closure)?.Signature is null)
            {
                return null;
            }

            shift = this.types.HasReceiverInput(closure) ? 1 : 0;
            return this.types.SharedLending(closure, this.ClosureDefinitionSignature(closure)!);
        }

        var function = owner switch
        {
            FunctionKoto declared when HirTables.Symbol(declared) is { Kind: BindingSymbolKind.Function } symbol && ReferenceEquals(symbol.Declaration, declared) => declared,
            PropertyAccessorKoto { Body: not null } accessor when HirTables.Symbol(accessor)?.Kind == BindingSymbolKind.PropertyAccessor => this.AccessorFunction(Accessor(accessor)),
            _ => null,
        };

        return function is not null && HirTables.Symbol(function) is { } callee ? this.types.SharedLending(callee) : null;
    }

    private void JudgeSharedLending()
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            var owner = this.nodes[i];
            var (shift, get, set) = (0, (SharedLendingFact?)null, (SharedLendingFact?)null);
            var site = this.OpenQuerySite(owner); // G2348 r4 R4.3: the fact's walks run under a site; the Owned proofs open their own.
            if (owner is PropertyKoto { IsContractRequirement: true } && HirTables.Symbol(owner)?.Property is { } property)
            {
                (get, set) = (this.types.SharedLending(property.Getter), this.types.SharedLending(property.Setter));
            }
            else
            {
                get = this.LendingFact(owner, out shift);
            }

            this.CloseQuerySite(site);
            this.JudgeLending(owner, get, shift);
            this.JudgeLending(owner, set, shift);
        }
    }

    // Each row of one contract's fact not proven Owned: its record; an Undecided position's (its one row) the location-only Unsupported_Kd. A
    // limit site the fact took is failed again (a memo hit's record). The fact joins its Semantics cases (SPEC 8.15.2; TyCtxt.LendingCases):
    // a declared layer an input lends only past a shared layer is one record, at its first row not proven Owned, naming the cases of every
    // such row where they are not all (CasesFound); an Undecided row adds none for a layer that a failing row of another case records as a
    // Language error (a row proven Owned records none, so the Undecided row stands).
    private void JudgeLending(Koto owner, SharedLendingFact? fact, int shift)
    {
        if (fact is null)
        {
            return;
        }

        foreach (var limit in fact.Limits)
        {
            _ = this.Fail(limit, BindingFailure.TypeHeightLimit);
        }

        foreach (var input in fact.Unsupported)
        {
            _ = this.RecordErasure(input, BindingFailure.Unsupported, []); // O-889 (A'): a crossing bound G2404 does not read yet (PLAN G2415).
        }

        var rows = fact.Rows;
        this.lendingFailed.Clear();
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i < rows.Length; i++)
            {
                var (output, _, _, referent, input, undecided, cases) = rows[i];
                if (undecided != (pass == 1))
                {
                    continue; // The Language rows first, so an Undecided row sees whether one of them failed (Decided).
                }

                var site = SharedLendingSite(owner, output, shift);
                this.failedCause = null;
                var proof = this.ProveOwned(referent, site, out var rest);
                if (proof is ConstraintProof.Proven or ConstraintProof.Error || (undecided && Decided(this.lendingFailed, rows, i)))
                {
                    continue;
                }

                var first = 0;
                while (first < this.lendingFailed.Count && !SameLayer(rows[this.lendingFailed[first].Row], rows[i]))
                {
                    first++;
                }

                if (first < this.lendingFailed.Count)
                {
                    this.lendingFailed[first] = this.lendingFailed[first] with { Cases = this.lendingFailed[first].Cases | cases };
                    continue;
                }

                // The member of R's OwnedOrigins through which a non-static Origin enters, from the proof's own work (OwnedMember).
                this.lendingFailed.Add((i, proof, undecided ? null : this.OwnedMember(null, rest, site, ExecutableBody.Declarations).Origin, cases));
            }
        }

        foreach (var (row, proof, entered, cases) in this.lendingFailed)
        {
            var (output, _, _, referent, input, undecided, _) = rows[row];
            var site = SharedLendingSite(owner, output, shift);
            if (undecided)
            {
                _ = this.RecordErasure(site, BindingFailure.Unsupported, []); // SPEC 5.2's punned Place (G562's sized fit), or cases beyond the bound.
                continue;
            }

            this.RecordOwned(site, site, referent, (OwnedMemberKind.SharedLending, input, -1), entered, proof == ConstraintProof.Refuted, LendingInput(owner, input, shift), cases);
        }

        // Whether a failing Language row of another case decides the Undecided row `i`'s layer (one of its output and declared layer, which
        // is the record there); a row proven Owned decides nothing.
        static bool Decided(List<(int Row, ConstraintProof Proof, BoundOrigin? Entered, ulong Cases)> failed, LendingRow[] rows, int i)
        {
            foreach (var (row, _, _, _) in failed)
            {
                if (!rows[row].Undecided && rows[row].Output == rows[i].Output && ReferenceEquals(rows[row].Position, rows[i].Position))
                {
                    return true;
                }
            }

            return false;
        }

        // Whether two rows are one record's: one input lending one declared layer of one output.
        static bool SameLayer(in LendingRow a, in LendingRow b) => a.Output == b.Output && a.Input == b.Input && ReferenceEquals(a.Position, b.Position);
    }
}
