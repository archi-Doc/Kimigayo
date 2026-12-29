// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the Semantics case bound of a definition (SPEC 8.15, 23.1.1), the one place it is decided.
// Input: a function or Property definition whose signature is bound. Output: the definition's CaseLimit record beyond
// PairBinder.CaseBound, its own problem (SPEC 23.1.2: also beside an earlier failure of the definition). A definition always has cases
// (BodyCases). One whose premises empty a set (8.3.4) rests on their owner instead, without a record of its own, and none of its parts is
// published (EmptyingOwner; until Q-1666's switch, PLAN), and a Semantics requirement read from that set (a case adaptation's rows, a
// follow, a selection through the layer: FollowablePair None) rests there too (RestOnEmptiedSet).
// It also owns the located limit of a binder in the definition's scope that no Condition can name (PairBinder.Bit All: the 65th or later to
// mix in its declaring chain): Unsupported at the binder, whatever the count and however many definitions read it; in a signature without
// parts, at the relation that such a binder's premise alone would prove (LimitRelation).
// Decided once per definition and pass, before its parts (defaults, base initializer, bodies, initializer, accessor bodies) are bound, or
// at its first demand (NoCaseCause); beyond the bound the definition records CaseLimit, which takes its slot only as its first failure
// (R7-E5 b2-case). Its parts are still
// bound, so their independent records stay visible (SPEC 23.1.2), but no case of them is verified: a case adaptation in them depends on
// the failure, and the HIR publishes no part whose cases are not verified (PartsVerified). Its signature stays valid (KeepsSignature), so
// its calls are checked normally. A definition without parts is never bounded; Closures, default templates and accessors share their
// definition's binders.
// It publishes the borrow patterns a judgment that reads a region of a definition analyzes (VaryingBinders: the definition's cases,
// CaseCount's list; those a retention view admits, ViewPatterns) and, where that definition has no analyzed case, what the judgment rests
// on (NoCaseCause), read by StaticOrigin's Owned judgment.
// Must not bound an operation or keep the case count in a table: the report recomputes it.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private List<PairBinder>? caseBinders;

    // A definition's parts: a function's defaults, base initializer and bodies; a Property's initializer and accessor bodies.
    private static bool HasParts(Koto definition)
    {
        if (definition is PropertyKoto property)
        {
            for (var i = 0; i < property.Accessors.Count; i++)
            {
                if (property.Accessors[i].Body is not null)
                {
                    return true;
                }
            }

            return property.InitializerKoto is not null;
        }

        var function = (FunctionKoto)definition;
        return HasParameterDefaults(function) || function.Body is not null || function.ExpressionBody is not null || function.BaseInitializer is not null;
    }

    // The definition whose case bound covers a node: the nearest named function or Property around it.
    private static Koto? Definition(Koto node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (current is FunctionKoto { IsAnonymous: false } or PropertyKoto)
            {
                return current;
            }
        }

        return null;
    }

    // The borrow patterns of `varying` (VaryingBinders) that some case of the set `cases` has (its numbers outside `varying` vary nothing),
    // never empty: a set of patterns, not a pattern, holds the i-th in BorrowPattern.Next's order as its bit i (within the bound there are at
    // most 64); its lowest bit is the pattern of Fixed, the least of them. Read with StaticOrigin and the carried walk (CarriedRegions),
    // which walk the patterns by Next (M's rs-6b ruling 23.3).
    private static ulong PatternsIn(BorrowPattern varying, RegionCases cases)
    {
        var (among, set, pattern, bit) = (new RegionCases(cases.Fixed & varying, cases.Absent), 0UL, BorrowPattern.None, 1UL);
        do
        {
            set |= among.In(pattern) ? bit : 0;
            bit <<= 1;
        }
        while (!(pattern = pattern.Next(varying)).IsNone);
        return set;
    }

    // The borrow pattern `borrows` of `varying` as a set of that pattern alone (PatternsIn's lowest bit).
    private static ulong PatternAt(BorrowPattern varying, BorrowPattern borrows) => PatternsIn(varying, new(borrows)) is var above ? above & (~above + 1) : 0;

    // SPEC 8.15.2, 23.1.2: beyond the bound a definition records CaseLimit: the count reads the binders, never the definition's earlier
    // failure (rule W). Where the premises empty a set (8.3.4), it rests on their owner, judged already or not; one that owns them fails itself.
    private void CheckCaseBound(Koto definition)
    {
        if (!HasParts(definition))
        {
            return;
        }

        var emptier = this.EmptyingOwner(definition); // It lists the definition's binders (caseBinders).

        // SPEC 8.15.2, 15.6.5, 23.1 (PLAN G1943): a pair binder with no number (PairBinder.Bit All: the 65th or later to mix in its declaring
        // chain), whose slot exists only in its borrow cases (PairSlotCondition). A relation required under it is judged in every case, which
        // is only stricter, but a bound of a local region recorded under it would be a premise in every case, and only a definition's parts
        // have local regions (15.3.4): the binder is the located limit of a definition with parts.
        // A baseless implicit constructor's one part is an empty body: its Fields' initializers are their Properties' parts (6.3.6).
        if (definition is not FunctionKoto { IsImplicitConstructor: true, BaseInitializer: null })
        {
            foreach (var binder in this.caseBinders!)
            {
                if (binder.Bit == BorrowPattern.All || (MixesOwner(binder.Admitted) && binder.NotOwner(binder.Admitted) == BorrowPattern.All))
                {
                    this.Record(binder.Target.Declaration, BindingRequirement.Unsupported, []);
                }
            }
        }

        if (emptier is not null && !ReferenceEquals(emptier, definition))
        {
            this.AddPendingPrerequisite(definition, emptier);
            this.Record(definition, BindingRequirement.InvalidConstraint, [this.Cause(emptier)]);
        }
        else if (emptier is null && PairBinder.CaseProduct(this.caseBinders!) > PairBinder.CaseBound)
        {
            this.Record(definition, BindingRequirement.CaseLimit, []);
        }
    }

    // The owner of the premises that empty the set of a pair binder in a definition's scope (8.3.4), the first such binder's, or null. None of the parts of
    // such a definition is published: a use in a body supplies its premises when it is bound, so a set that they empty would give nine cases to
    // a body whose earlier parts were bound in fewer (a family's mask, DECISIONS BU-172). Temporary: Q-1666's switch (PLAN) supplies them all
    // before anything asks, and then CheckCaseBound, PartsVerified and ClosureParts read this no more.
    private Koto? EmptyingOwner(Koto definition)
    {
        var binders = this.caseBinders ??= new();
        this.PairBinders(definition, binders);
        foreach (var binder in binders)
        {
            if (binder.Admitted == SemanticsMask.All && this.EmptyingOwner(this.ConstraintScope(definition), binder.Target.WholeType!) is { } owner)
            {
                return owner;
            }
        }

        return null;
    }

    // SPEC 8.15.2, 23.1.1, 23.1.2 (M's o757 ruling 48, B's on req7): the limit of a relation at `at` that the case bound, or a binder without a number, leaves undecided
    // (OriginEntailment.Undecided). It rests on the CaseLimit record of the definition around it; a signature without parts has none, so the
    // relation is the located limit itself.
    private void LimitRelation(Koto at)
    {
        if (this.CaseLimitOf(Definition(at)) is { } definition)
        {
            this.RestOnPart(at, definition);
        }
        else
        {
            this.Record(at, BindingRequirement.Unsupported, []);
        }
    }

    // The definition whose CaseLimit record an undecided relation in it rests on, demanded as NoCaseCause does; null for one without parts,
    // which CheckCaseBound never bounds.
    private Koto? CaseLimitOf(Koto? definition)
    {
        if (definition is null || !HasParts(definition))
        {
            return null;
        }

        if (this.RecordedFailure(definition) == BindingRequirement.None)
        {
            this.CheckCaseBound(definition);
        }

        return definition;
    }

    // Whether a definition's parts are verified, which the HIR publishes them on (PartsPublished). With no failure and not Invalid (a
    // definition resting on its premise error's records at its clauses is failed: R7-C3 C3d, F's C2/C3 ruling 331 (B)), CheckCaseBound
    // passed them: a count beyond CaseBound fails the definition when it is the first failure. A failed definition keeps its first
    // failure only, so its count is recomputed: verified with no parts or a case within the bound, never with an Unsupported or a Resource
    // failure, nor when its premise closure reached the limit behind another failure (PremiseClosureLimited; SPEC 23.1.1, 8.3.3 Limits:
    // a form the implementation does not support, or a judgment that depends on a limited analysis, is not judged). An accessor shares
    // its Property's binders.
    private bool PartsVerified(Koto definition)
    {
        var owner = definition is PropertyAccessorKoto accessor ? accessor.Parent! : definition;
        if (this.premiseFailures > 0 && HasParts(owner) && this.EmptyingOwner(owner) is not null)
        {
            return false; // Also a local function's whose enclosing body empties the set behind it, which has no failure of its own.
        }

        var (own, its) = (this.RecordedFailure(definition), this.RecordedFailure(owner));
        if (own == BindingRequirement.None && its == BindingRequirement.None && HirTables.State(owner) != BindingState.Invalid)
        {
            return true;
        }

        if (own == BindingRequirement.Unsupported || its == BindingRequirement.Unsupported || this.ResourceFailed(definition) || this.ResourceFailed(owner) ||
            this.PremiseClosureLimited(owner))
        {
            return false;
        }

        return !HasParts(owner) || this.CaseCount(owner) <= PairBinder.CaseBound;
    }

    // SPEC 8.3.4, 23.1.2: a Semantics requirement read from the emptied set of `whole` (a case adaptation's rows, a pair layer's follow or
    // selection) is the Error of the premises that emptied that set: the node rests on their owner, whose record it is.
    private BoundType? RestOnEmptiedSet(Koto node, BoundType whole, BindingScope scope)
        => this.CompleteDependent(node, this.EmptyingOwner(scope, whole)!);

    // The Semantics cases of a body: the product of the cases that the binders in its scope give (BodyCases).
    private long CaseCount(Koto body)
    {
        var binders = this.caseBinders ??= new();
        this.PairBinders(body, binders);
        return PairBinder.CaseProduct(binders);
    }

    // SPEC 8.15.2: the borrow patterns a judgment analyzes that reads a region at `at`, whatever body forms it: an accessor and an initializer, which have no function, are
    // their Property's. They are the pair binders of the cases of the definition around it (Definition, declaring every region a Cased read takes, ValueIn), CaseCount's list,
    // whose admitted set mixes a borrow with another Semantics (PairBinder.MixesBorrow), by its number (PairBinder.Bit), or `owner` with one that is neither it
    // nor a borrow, by the other (PairBinder.Other), a binder without one excluded: each case within them (BorrowPattern.Next) is one pattern. A binder of one kind
    // alone (a borrow: slots of Condition None; `owner` or `raw`: no slot) adds none. None
    // for no definition: a read that is one Origin in every case has the one case-free judgment, under its slot's Condition (StaticOrigin;
    // 8.1.2, 15.6.5). Null beyond CaseBound cases, where CheckCaseBound fails the definition: no case is
    // analyzed, and the judgment rests on what it published (NoCaseCause). Within the bound there are at most 64 patterns.
    private BorrowPattern? VaryingBinders(Koto at) => this.ViewPatterns(Definition(at), [])?.Varying;

    // SPEC 8.15.2: the borrow patterns a retention view (`view`: a partial assignment of whole Semantics by target) admits for a region of
    // `definition`, over VaryingBinders' numbers, both given: the Cases that the view admits, which have of a binder that it assigns the number of
    // the Semantics given alone (none for `owner`), and the numbers Varying, so the patterns are Cases.Fixed | f for each f within what the cases
    // may have beside it (RegionCases.Beside, BorrowPattern.Next). A number is taken only where the binder's set in the definition's scope tells it
    // apart, not by the binder's own (PairBinder.Numbers), which a member may narrow. A view's binder of no definition the region belongs to is not
    // read (by target). A node in the definition may stand for it: its scope has the same pair binders (PairBinders). (Every, None) for no definition; null beyond
    // CaseBound cases, as VaryingBinders: no case is analyzed, so no pattern. Read by Retention (AddRegionMeet).
    private (RegionCases Cases, BorrowPattern Varying)? ViewPatterns(Koto? definition, ReadOnlySpan<PairCase> view)
    {
        if (definition is null)
        {
            return (RegionCases.Every, BorrowPattern.None);
        }

        var binders = this.RentBinders();
        try
        {
            this.PairBinders(definition, binders);
            if (PairBinder.CaseProduct(binders) > PairBinder.CaseBound)
            {
                return null;
            }

            var (cases, varying) = (RegionCases.Every, BorrowPattern.None);
            foreach (var binder in binders)
            {
                var bit = PairBinder.MixesBorrow(binder.Admitted) && binder.Bit != BorrowPattern.All ? binder.Bit : BorrowPattern.None;
                var other = MixesOwner(binder.Admitted) && PairBinder.AdmitsOther(binder.Admitted) && binder.Other != BorrowPattern.All ? binder.Other : BorrowPattern.None;
                varying |= bit | other;
                if (PairCase.Of(view, binder.Target) is { } assigned)
                {
                    cases = cases.And(RegionCases.Exact(IsBorrow(assigned.Semantics) ? bit : assigned.Semantics == SemanticsKind.Owner ? BorrowPattern.None : other, bit | other));
                }
            }

            return (cases, varying);
        }
        finally
        {
            this.ReturnBinders(binders);
        }
    }

    // SPEC 8.15.2, 23.1.2: what a judgment that reads a region of `definition`, which has no analyzed case (VaryingBinders null), rests on, as
    // published, the proof channel's cause (ReadVerdict): the definition's failure: its CaseLimit, a Resource record whose dependent the use
    // becomes (ProofRestsOnLimit), when CheckCaseBound ran, else the earlier failure that kept it from running (a repeated Signature). A
    // judgment that precedes the bound (a constant that a header's length names) demands it, decided once, so the definition has a failure
    // here, never a cause-less Error.
    private PremiseFailure NoCaseCause(Koto definition)
    {
        if (this.RecordedFailure(definition) == BindingRequirement.None)
        {
            this.CheckCaseBound(definition);
        }

        return this.ConstraintScope(definition).FailedCause(definition);
    }

    // SPEC 8.15.2, 23.1.1: CheckCaseBound's record (ReportProblem's CaseLimit row): the count, recomputed as this file's contract says, and
    // the bound, at a function's signature.
    private void ReportCaseLimit(Koto definition, DiagnosticCollection? store, in BindingProblem problem)
    {
        var span = definition is FunctionKoto { SignatureSpan.Length: > 0 } function ? function.SignatureSpan : definition.Span;
        definition.ReportIn(store, problem.Requirement, problem.Code, this.CaseCount(definition), (long)PairBinder.CaseBound, condition: problem.Condition, span: span);
    }
}
