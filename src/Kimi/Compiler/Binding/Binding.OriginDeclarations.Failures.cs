// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The failure scope of an Origin declaration (SPEC 15.3.3, 23.1.2; DECISIONS BU-62, BU-68, R4-M118; H11b-0 B1): a failed clause fails
// itself, not its owner, and the part each dependent rests on.
// - Responsibility: a clause that does not bind (FailOriginClause: a guessed operator or an unavailable operand) and each one's bound
//   Origins (FailedClauses); the slots its bound Origins name (RestsOnFailedClause); `PendingFailure`'s one writer (RestPendingOn:
//   path a here, path c at the Type, alias target and Case payload sites and a local's initializer) and its reader (UnboundCause); the
//   part an end rests on (RestingPart, and Rests: whether there is one; a `let` region through its published value) and rule W's one
//   per-conjunct split (HoldsResting; DECISIONS Q13, PLAN G739). A fixed-fixed relation only a failed clause's repair could prove is a
//   body row A5 judges (R7-O1 H; BU-159's counted dependent until H11b-0 U3).
// - Inputs: the declaration CompleteOriginDeclaration completes and its clauses' bound operands; the part that failed before completion
//   (path c); a pending slot's atom; an Unbound atom.
// - Outputs: the clause's InvalidOrigin failure or its dependence on the unavailable operand; the named slots left Unbound; the part an
//   Unbound atom or an end rests on, or none; whether a conjunct holds by a resting end. Its owner's state, slot and other clauses are
//   untouched: the declaration completes as one without the failed clause.
// - Invariants: `PendingFailure` holds the first failed clause or part, and it and `FailedClauses` are reset each pass;
//   RestPendingOn changes no State, so a later bind in State 1 keeps the same pending atom; a failed clause supplies no equality,
//   outlives edge, elision evidence, obligation or premise.
// - Prohibitions: no proof or judgment of its own; no write to the owner's state or slot; no failure lookup per binder (R4-M118,
//   BU-36: a part's failure is written at its failure site); no message text.
public sealed partial class Binding
{
    // One conjunct's ordinary answer, the leaf HoldsResting fits each operand that does not rest with.
    private interface IOriginConjunct
    {
        bool Holds(BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition);
    }

    // SPEC 23.1.2 (DECISIONS BU-62): the one writer of PendingFailure. A declaration that ends without completing its pending Origins leaves them
    // unbound, resting on the part that failed: its failed clause (FailOriginDeclaration), or, when completion is skipped, its Type,
    // alias target or payload operand (path c), or a local's initializer that failed or rests (the local's completions, after its
    // declaration's: PLAN G2166). Any State: every other writer runs in State 1, right after its Begin. No State change: a later bind in
    // State 1 keeps the same pending atom.
    private static void RestPendingOn(OriginDeclaration? declaration, Koto part)
    {
        if (declaration is not null)
        {
            declaration.Forming.PendingFailure ??= part;
        }
    }

    // The part an Unbound atom rests on: its declaration's PendingFailure (paths a and c), else its binder, the slot whose own omission
    // failed (OmittedOrigin, path b), or the failed annotation of the local that declares it (UnknownCause). The declaration is the atom's
    // binder's owner (PendingOrigin made it there).
    // Null when nothing failed (a pending atom of a declaration still in State 1): such an atom rests on nothing and its relation is
    // independent. A value call makes no Unbound image of a Closure's call result atom (P9 images it as the call's own result region,
    // DECISIONS R7-M101); a call's open region at a Closure's published slot does where that slot is the located limit (LocalRegions'
    // RegionLimit, DECISIONS R7-M251), and the image rests on the call's own failure. An image a Closure publishes (R7-M277) rests on its
    // binder's failure, and so does each call's own of an Unbound atom of its callee's signature (SlotImage).
    private Koto? UnboundCause(BoundOrigin atom)
        => atom.Binder is not { } binder ? null :
            OriginOwner(binder) is { } owner && this.originDeclarations.TryGetValue(owner, out var declaration) &&
            declaration.PendingCause is { } failure ? failure : this.RecordedFailure(binder) != BindingRequirement.None ? binder :
            binder is IdentifierNameKoto name ? this.UnknownCause(name) : null;

    // SPEC 23.1.2 (DECISIONS Q13 rule W; PLAN G739): whether an end rests (RestingPart).
    private bool Rests(BoundOrigin origin) => this.RestingPart(origin) is not null;

    // Whether an Origin of `type` rests.
    private bool Rests(BoundType type) => this.RestingPart(type) is not null;

    // The part that the first resting Origin of `type` rests on, or none.
    private Koto? RestingPart(BoundType? type)
    {
        for (var i = 0; type is { CarriesAnyOrigin: true } && i < this.SummaryOf(type).Nodes.Length; i++)
        {
            if (this.RestingPart(this.SummaryOf(type).Nodes[i]) is { } part)
            {
                return part;
            }
        }

        return null;
    }

    // SPEC 23.1.2 (DECISIONS Q13 rule W; PLAN G739): the part an end rests on: that of its first Unbound atom that rests on a failed part
    // (UnboundCause), or none. A `let` region rests as its published value does (PLAN G492-a (ii)): the value is the one input its
    // declaration fixes for the slot, so a check on the region reads that input directly; the relation still reads the region itself
    // (the owner's O-363 (a)). It rests where its value rests in every case: an entry present in every case (RegionCases.IsEvery) that rests,
    // which each case's value, the meet of the entries present there, then names (an upper row; RS-7f adds a lower row's form, each entry
    // resting). This holds the region whole, which is sound where it is the shorter end (exact up to the weakest-case form, RS-7f); as
    // the longer end (OperandsHold) the region is one leaf, so a value's other conjuncts are not split there (PLAN G2139).
    private Koto? RestingPart(BoundOrigin origin)
    {
        if (origin.Kind == OriginKind.Unbound)
        {
            return this.UnboundCause(origin);
        }

        if (origin.Kind == OriginKind.Inference && this.Region(origin) is { Published.IsEmpty: false } row)
        {
            foreach (var entry in row.Published)
            {
                // RS-7f c2: an exact entry stands in its case alone
                if (entry.Cases.IsEvery && this.RestingPart(entry.Origin) is { } part)
                {
                    return part;
                }
            }

            return null;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.RestingPart(origin.Operands[i]) is { } part)
            {
                return part;
            }
        }

        return null;
    }

    // SPEC 15.3.6, 23.1.2 (DECISIONS Q13 rule W; PLAN G739): whether `longer outlives shorter`, whose ordinary answer is false, holds by
    // an end that rests. A resting shorter end holds whole (`x outlives a` proves `x outlives (a and b)`); a meet at the longer end
    // outlives an Origin exactly when each operand does, so a resting operand's conjunct holds and every other operand's is `leaf`'s.
    // The one split of its readers, each with its own leaf: the fit (FitOrigin) and the contract
    // comparison's decisions, an implementation's claims (ClaimHolds), a comparison's solve (SolveComparison) and the
    // Owned judgment's Origin (StaticOrigin's StaticLeaf).
    private bool HoldsResting<T>(BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition, in T leaf)
        where T : struct, IOriginConjunct
        => this.Rests(shorter) || (this.Rests(longer) && this.OperandsHold(longer, shorter, condition, leaf));

    private bool OperandsHold<T>(BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition, in T leaf)
        where T : struct, IOriginConjunct
    {
        if (longer.Kind != OriginKind.Intersection)
        {
            return this.Rests(longer) || leaf.Holds(longer, shorter, condition);
        }

        for (var i = 0; i < longer.Operands.Count; i++)
        {
            if (!this.OperandsHold(longer.Operands[i], shorter, condition, leaf))
            {
                return false;
            }
        }

        return true;
    }

    // A clause with a guessed operator or an unavailable operand (`left`, `right`: its operands' Origins, null when unavailable) fails
    // itself, not its owner (SPEC 15.3.3, 23.1.2): it supplies no equality, outlives edge, elision evidence or obligation, the Origins it
    // does name are kept (FailedClauses), and the pending slots they name rest on it (RestPendingOn, RestsOnFailedClause).
    private void FailOriginClause(OriginDeclaration declaration, OriginRelationKoto clause, BoundOrigin? left, BoundOrigin? right)
    {
        (declaration.Forming.FailedClauses ??= new(1)).Add((left, right));
        if (IsRecovery(clause, out _))
        {
            this.Record(clause, BindingRequirement.InvalidOrigin, []);
        }
        else
        {
            this.CompleteDependent(clause, left is null ? clause.Left : clause.Right);
        }

        RestPendingOn(declaration, clause);
    }

    // Whether an atom rests on a failed clause: a bound Origin of the clause names it, through the declaration's equalities. The atom then stays Unbound,
    // resting on PendingFailure (path a), but where a good equality fixes it to an Origin that an input states and no failed clause writes: that one is
    // known without them, so what reads it is judged (SPEC 15.3.3, 23.1.2).
    private bool RestsOnFailedClause(OriginDeclaration declaration, BoundOrigin atom)
    {
        var failed = declaration.Forming.FailedClauses;
        var rests = false;
        for (var i = 0; !rests && i < failed?.Count; i++)
        {
            rests = Names((Resolved(failed[i].Left), Resolved(failed[i].Right)), atom);
        }

        foreach (var relation in rests ? declaration.Relations : default)
        {
            rests = rests && !(relation.Equality && (Fixes(relation.Longer) || Fixes(relation.Shorter)));
        }

        return rests;

        bool Fixes(BoundOrigin end)
        {
            var known = ReferenceEquals(Resolved(end), atom) && this.InputStates(declaration.Owner, end);
            for (var i = 0; known && i < failed!.Count; i++)
            {
                known = !Names(failed[i], end);
            }

            return known;
        }

        BoundOrigin? Resolved(BoundOrigin? end) => end is null ? null : this.ResolveOrigin(end, declaration);

        static bool Names((BoundOrigin? Left, BoundOrigin? Right) clause, BoundOrigin origin)
            => (clause.Left is { } left && ContainsOrigin(left, origin)) || (clause.Right is { } right && ContainsOrigin(right, origin));
    }

    // Whether the Type of an input of `owner` states `origin`.
    private bool InputStates(Koto owner, BoundOrigin origin)
    {
        for (var i = 0; i < InputCount(owner); i++)
        {
            if (this.BoundInputType(owner, i) is { } type && this.MentionsOrigin(type, origin))
            {
                return true;
            }
        }

        return false;
    }
}
