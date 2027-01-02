// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Step 5's obligation (SPEC 10.1 step 5, 8.1.3; DECISIONS BU-136, PLAN G572 U2a), a part of constraint validation.
// - Responsibility: a candidate's Constraints and premises over its bindings, one conjunction in one order (StepFiveConjunction) over
//   one value, CandidateBindings, the candidate's substitution; and the selected call's two verdicts at its use: its obligation
//   (CheckCallObligation), that conjunction judged again in the Final loop with the premise of the conformance the call rests on, a
//   requirement call's or a conformance's member's (RequirementPremise, CallPlan.Rests; SPEC 4.7.1, 8.6.4), and the slots past the
//   callee's own, then its own Types (CheckCallTypes: the result, the conforming Type), each one proof and one record (Binding.Check: the obligation's outside any
//   frame, the Types' in the use's frame; PLAN G651 a2, B4). An instantiated input is not one of them (SPEC 15.6.4 step 3; PLAN G464):
//   its Origin part is RequireInputPremises', its Contract part follows from this conjunction and the judgment of each Type where it
//   is written (R7-V1c, SPEC 8.6.3). Step 5's slot formation is no second judge of a slot-typed input: it is the binding's formation
//   (10.1 step 5), whose Origin part skips the body's relations (RequireClause), and the positions a fit replaces are
//   RequireInputPremises'.
// - Inputs: the trial's solution (SlotSolution.Prove), whose DeclaringType is a requirement candidate's Contract reference, or the
//   selected call's plan (CallPlan's columns, DeclaringType among them); the scope whose premises apply.
// - Outputs: the proof, combined as P < E < L < U < R in a conjunction; the selected call's obligation keeps its verdict's facts (the
//   Unknown fact, the clause) for its record (RequireClauses).
// - Invariants: the trial and the plan supply the same value and judge one conjunction, under the value's Contract reference (SPEC
//   8.6.4), read through its Substitution's Declaring, a region of the call that has a value by Semantics case at its value there
//   (G944, CaseValue); InfersOwner holds only while a
//   constructor's trial infers its owner's slots (10.8.1); the declared signature stays the trial's part until PLAN G375.
// - Prohibitions: no record and no failure is written here; no second copy of the conjunction (the Final check as its own copy, BU-136);
//   CandidateBindings holds no verdict, and no judgment but step 5's conjunction reads it.
public sealed partial class Binding
{
    // SPEC 10.1 step 5: the selected candidate's obligation, its trial's conjunction (StepFiveConjunction) or a non-function target's
    // declaring Type and member conditions, the premise of the conformance the call rests on (RequirementPremise, CallPlan.Rests), the
    // owner slots past the callee's own and an unresolved declaration context: one proof that keeps its facts for its record. Judged before the call's own Types and recorded on its
    // own, so a failed declaration a Type of the call names never absorbs an independent refutation (SPEC 23.1.2; PLAN G651 a2, B4).
    private ConstraintProof CheckCallObligation(Koto node, CallPlan call, BindingScope scope, QuerySite site)
    {
        // A linked constructor is judged as the public declaration it selected (SPEC 22.1).
        var target = this.Library.PresentedTarget(call.Target);
        if (this.InvalidDeclarationContextCause(target.Declaration) is { } failed)
        {
            return this.ErrorFrom(failed);
        }

        this.BeginProof(site);
        ConstraintProof proof;
        var rests = default((int Rank, ICheckCause? Limit));
        if (target.Declaration is FunctionKoto function)
        {
            // The declared signature stays the trial's part until PLAN G375: read here it would fault on library declarations. A call that forms no
            // result (OweClauses) can leave a slot without a value: it is unbound, as in the trial, so a clause that reads it is not judged.
            var bindings = new CandidateBindings(
                function,
                target,
                SubstitutionOf(function, call),
                call.DeclaringType,
                call.DeclaringType,
                call.FormsNoResult ? this.AllSlots(call.TypeArguments.Length) : default,
                infersOwner: false)
            {
                Call = node,
            };
            proof = this.StepFiveConjunction(bindings, scope, false, null, ref rests);
            if (call.Rests is var (self, contract))
            {
                proof = this.JoinPart(proof, this.RequirementPremise(self, contract, call.TupleOperator, scope, QuerySite.Nested, out _), ref rests);
            }
        }
        else
        {
            proof = this.JoinPart(ConstraintProof.Proven, call.DeclaringType is { } declaringType ? this.CheckTypeConstraints(declaringType, scope, QuerySite.Nested) : ConstraintProof.Proven, ref rests);
            proof = this.JoinPart(proof, this.ProveMemberConditions(target, call.DeclaringType, scope, QuerySite.Nested), ref rests);
        }

        // The slots past the callee's own (a constructor's owner slots) keep the Final check's formation read.
        var first = target.Declaration is FunctionKoto callee ? System.Math.Min(call.TypeArguments.Length, CallOwnSlots(callee).Count) : 0;
        for (var i = first; i < call.TypeArguments.Length; i++)
        {
            if (call.TypeArguments[i] is { } argument)
            {
                proof = this.JoinPart(proof, this.CheckTypeConstraints(argument, scope, QuerySite.Nested), ref rests);
            }
        }

        if (UnresolvedTypeDeclarationContext(target.Declaration))
        {
            proof = this.JoinPart(proof, ConstraintProof.Unknown, ref rests);
        }

        this.ScopeReads.Limit = rests.Limit;
        return this.EndCallProof(proof);
    }

    // SPEC 10.1, 8.3: the selected call's own Types, its result and conforming Type (no instantiated input: the header, PLAN G464), or the
    // result of an Item's value call: one proof, judged after the obligation in the use's frame (Binding.Check), so a Type naming a failed
    // declaration rests on that declaration's record.
    private ConstraintProof CheckCallTypes(CallPlan call, BindingScope scope, QuerySite site)
    {
        this.BeginProof(site);
        var proof = this.CheckTypeConstraints(call.ReturnType, scope, QuerySite.Nested);
        if (call.ConformingType is { } conformingType)
        {
            proof = CombineProof(proof, this.CheckTypeConstraints(conformingType, scope, QuerySite.Nested), true);
        }

        return this.EndCallProof(proof);
    }

    // The two verdicts' common close: the facts their record reads (the Unknown fact, the clause), then the proof scope's answer.
    private ConstraintProof EndCallProof(ConstraintProof proof)
    {
        var fact = LimitAlone(this.ProofCause(proof)) is null ? this.ProofFact(proof) : null;
        var clause = this.ProofClause(proof);
        proof = this.EndProof(proof);
        this.LeaveUnknown(fact, proof);
        this.LeaveClause(clause, proof);
        return proof;
    }

    // SPEC 10.1 step 5, 8.1.3 (DECISIONS: G572 U2a): a candidate's Constraints and premises over its bindings, one conjunction in
    // one order: the callee's Constraints, its owner Type's formation, each own binding's formation (a length slot bound, a Type slot
    // formed, an unsolved slot only where 10.8 leaves it unbound), the member's conditions. The candidate trial (SlotSolution.Prove) and
    // the selected call's obligation (CheckCallObligation) judge it over the same value; the declared signature stays the trial's
    // (PLAN G375). `incomplete` and `slotOwner` are the trial's: a waiting argument's open slots (10.5.1, 10.8). Only the callee's
    // Constraints read the substitution's Origins, so only they are judged per Semantics case (CheckCaseConstraints; G944). `rests` is
    // the reader's, which folds its own parts behind these and ends the conjunction (JoinPart).
    private ConstraintProof StepFiveConjunction(in CandidateBindings bindings, BindingScope scope, bool incomplete, Koto? slotOwner, ref (int Rank, ICheckCause? Limit) rests)
    {
        var function = bindings.Function;
        var open = !bindings.Unbound.IsEmpty;
        var proof = this.JoinPart(ConstraintProof.Proven, this.CheckCaseConstraints(CandidateClauses(function, slotOwner, 0)!, bindings, scope, incomplete || open, open), ref rests);
        if (bindings.Owner is { } owner)
        {
            // SPEC 15.6.4 steps 1 and 3, 15.6.1: the relations that its Constraints need are rows of the call (BoundOccurrence), which the selected row's trial (openingCall) precedes: it reads no Origin of it, the obligation does.
            proof = this.JoinPart(proof, this.CheckTypeConstraints(owner, this.openingCall is null ? scope : scope.SelectionView, QuerySite.Nested), ref rests);
        }
        else if (bindings.InfersOwner && bindings.DeclaringType is not null && slotOwner is StructKoto openOwner)
        {
            // A constructor whose owner Type is not closed yet judges its owner's clauses over the slots inferred so far (10.8.1), at the Origins of its
            // occurrence, as the call reads them.
            Span<BoundOrigin> single = [BoundOrigin.Static];
            proof = this.JoinPart(
                proof,
                this.CheckConstraints(
                    CandidateClauses(function, slotOwner, 1)!, new CallSubstitution(openOwner, bindings.Slots, origins: OccurrenceOrigins(bindings.DeclaringType, single)) { Selectors = bindings.Substitution.Selectors }, scope, QuerySite.Nested, incomplete: true, skipUnresolved: !bindings.Unbound.IsEmpty),
                ref rests);
        }

        var own = CallOwnSlots(function);
        var lengths = bindings.Lengths;
        for (var i = 0; i < own.Count && i < bindings.Slots.Length; i++)
        {
            var slot = own[i] is LengthParameterKoto ? ((i < lengths.Length && lengths[i] is not null) || bindings.Unbound.Contains(i) ? ConstraintProof.Proven : ConstraintProof.Unknown)
                : bindings.Slots[i] is { } argument ? this.CheckTypeConstraints(argument, scope, QuerySite.Nested)
                : bindings.Unbound.Contains(i) ? ConstraintProof.Proven : ConstraintProof.Unknown;
            proof = this.JoinPart(proof, slot, ref rests);
        }

        return this.JoinPart(proof, this.ProveMemberConditions(bindings.Target, bindings.DeclaringType, scope, QuerySite.Nested), ref rests);
    }

    // G944 (SPEC 8.15.2, 8.3.2, 10.1 step 5, 23.1.2; the owner's O-670 (a), O-674 (A)): the callee's Constraints where the candidate holds
    // a region of its call with a value by case (HoldsCaseRegion; R7-M256) are judged in each Semantics case of Cases(call), once per
    // distinct set of borrows, with each such region at its value there (CaseOrigin). The cases
    // combine by 8.3.2's conjunction (CombineProof: one Refuted case refutes). The clause fact is the least ClauseFact.Order among the
    // cases' facts at their highest rank, with the cases whose fact it is (ClauseFact.Cases). That is exactly the cases in which that
    // clause has that rank: in a case whose fact is a later clause, it ranks lower (DIAGNOSTICS "Semantics cases"). A case whose verdict
    // stays Unknown where its own premises add an Origin edge (HoldsCasePremise) is undecided: there the agreement under the case's
    // Condition may differ from OriginsAgree's at Condition 0 (removal: PLAN G1933). Where each case that is not proven is so, the verdict is
    // BU-22's L, resting on a located limit at the call's written callee (the owner's O-677 (A); a ComponentSite, Unsupported_Kd there once a
    // failing check rests on it), never a Language error. A case Unknown on its own is an unproven requirement whatever the others are
    // (SPEC 8.3.3 Limits: "`P and Q`, with `P` resting on the limit and `Q` Unknown independently of it, is Unknown"). The callee is a
    // node other than every reader's use, so the call's record is derived; a pinned call has no callee (R7-M210) and is that node itself,
    // its use being its consumer (VerdictUse).
    // Any other candidate judges them once, as written.
    private ConstraintProof CheckCaseConstraints(IReadOnlyList<Koto> clauses, in CandidateBindings bindings, BindingScope scope, bool incomplete, bool skipUnresolved)
    {
        var substitution = bindings.Substitution;
        if (!this.HoldsCaseRegion(bindings))
        {
            return this.CheckConstraints(clauses, substitution, scope, QuerySite.Nested, incomplete, skipUnresolved);
        }

        var (origins, inputs) = (substitution.Origins.Length, substitution.Images.Inputs.Length);
        var columns = this.originScratch.Rent(origins + inputs);
        Span<BorrowPattern> judged = stackalloc BorrowPattern[PairBinder.CaseBound];
        Span<int> first = stackalloc int[PairBinder.CaseBound];
        var (proof, count, cases, best, premised, outer) = (ConstraintProof.Proven, 0, 0UL, (ClauseFact?)null, false, this.ScopeReads.Clause);
        var each = this.Cases(bindings.Call!);
        try
        {
            while (each.MoveNext())
            {
                var borrows = each.Borrows;
                var earlier = judged[..count].IndexOf(borrows);
                (judged[count], first[count]) = (borrows, earlier < 0 ? count : earlier);
                if (earlier < 0)
                {
                    for (var i = 0; i < origins + inputs; i++)
                    {
                        columns[i] = (i < origins ? substitution.Origins[i] : substitution.Images.Inputs[i - origins]) is { } origin ? this.CaseOrigin(origin, borrows, bindings) : null!;
                    }

                    var atCase = SubstitutionOf(
                        substitution.Binder, substitution.Declaring, substitution.Types, substitution.Lengths, columns.AsSpan(0, origins), columns.AsSpan(origins, inputs)) with { Self = substitution.Self, Selectors = substitution.Selectors };
                    this.ScopeReads.Clause = null;
                    var verdict = this.CheckConstraints(clauses, atCase, scope, QuerySite.Nested, incomplete, skipUnresolved);
                    if (verdict == ConstraintProof.Unknown && this.ScopeReads.Clause is { Limit: false } unknown &&
                        this.HoldsCasePremise(scope.Owner, columns.AsSpan(0, origins + inputs), borrows))
                    {
                        (this.ScopeReads.Clause, premised) = (unknown with { Compared = true }, true);
                    }

                    proof = CombineProof(proof, verdict, true);
                    if (this.ScopeReads.Clause is { } clause && (best is not { } kept || clause.Rank > kept.Rank || (clause.Rank == kept.Rank && clause.Order < kept.Order)))
                    {
                        (best, cases) = (clause, 1UL << count);
                    }
                    else if (this.ScopeReads.Clause is { } same && best is { } held && same.Rank == held.Rank && same.Order == held.Order)
                    {
                        cases |= 1UL << count;
                    }
                }

                count++;
            }
        }
        finally
        {
            each.Dispose();
            this.originScratch.Return(columns, clearArray: true);
        }

        if (premised && best is { Limit: false, Compared: true } undecided)
        {
            var site = new ComponentSite(this.neededSites) { Use = bindings.Call is InvocationKoto { Method: { } written } ? written : bindings.Call! };
            proof = this.ReadVerdict(proof, site, null);
            best = undecided with { Limit = true };
        }

        for (var i = 0; i < count; i++)
        {
            cases |= first[i] != i && (cases & (1UL << first[i])) != 0 ? 1UL << i : 0;
        }

        this.ScopeReads.Clause = best is { } found ? FirstAtVerdict(outer, found with { Cases = cases }) : outer;
        return proof;
    }

    // G944 (R7-M256): whether the candidate holds a region of its call with a value by case (IsCaseRegion).
    private bool HoldsCaseRegion(in CandidateBindings bindings)
    {
        if (bindings.Call is null)
        {
            return false;
        }

        var origins = bindings.Substitution.Origins;
        var inputs = bindings.Substitution.Images.Inputs;
        for (var i = 0; i < origins.Length + inputs.Length; i++)
        {
            if ((i < origins.Length ? origins[i] : inputs[i - origins.Length]) is { } origin && this.NamesCaseRegion(origin, bindings))
            {
                return true;
            }
        }

        return false;
    }

    // G944: whether `origin` names a region of the call with a value by case (IsCaseRegion): itself, or an operand of a meet, whose
    // operands are atoms (Meet). The one walk of those Origin kinds: CaseOrigin replaces what it finds.
    private bool NamesCaseRegion(BoundOrigin origin, in CandidateBindings bindings)
    {
        for (var i = 0; origin.Kind == OriginKind.Intersection && i < origin.Operands.Count; i++)
        {
            if (this.IsCaseRegion(origin.Operands[i], bindings))
            {
                return true;
            }
        }

        return this.IsCaseRegion(origin, bindings);
    }

    // G944 (R7-M256): whether `region` is a region of the call that its solve gave a value by case: at the trial, one that EntryIn reads (J2's evidence candidate stays
    // spelled `(E and region)`; one that is owed stays the region); after selection, one that its call has fixed (FixedAtCall) at values that differ by case: one with
    // one value in every case stays the region, which each judge reads as that value and a Callable clause leaves to the body (LeftToBody).
    private bool IsCaseRegion(BoundOrigin region, in CandidateBindings bindings)
    {
        if (!IsCallRegion(region) || !ReferenceEquals(region.Binder, bindings.Call))
        {
            return false;
        }

        return bindings.Opened is { } opened ? opened.EntryIn(region, null) is not null : this.CasedAtCall(region);
    }

    // Whether `origin`, or an operand of it, is a region that its call has fixed at values that differ by case.
    private bool CasedAtCall(BoundOrigin origin)
    {
        var cased = false;
        for (var i = 0; !cased && i < AtomCount(origin); i++)
        {
            cased = AtomAt(origin, i) is var atom && this.FixedAtCall(atom) && CasedValue(this.Region(atom));
        }

        return cased;
    }

    // G944: `origin` in the case whose borrows are `borrows`, each region NamesCaseRegion finds at its value there (CaseValue).
    private BoundOrigin CaseOrigin(BoundOrigin origin, BorrowPattern borrows, in CandidateBindings bindings)
    {
        if (!this.NamesCaseRegion(origin, bindings))
        {
            return origin;
        }

        if (origin.Kind != OriginKind.Intersection)
        {
            return this.CaseValue(origin, borrows, bindings);
        }

        var image = new CaseOriginImage(this, borrows, bindings);
        return this.MeetImage(origin, ref image, out _);
    }

    private readonly ref struct CaseOriginImage(Binding binding, BorrowPattern borrows, in CandidateBindings bindings) : IOriginImage
    {
        private readonly CandidateBindings bindings = bindings;

        public BoundOrigin Of(BoundOrigin atom) => binding.CaseOrigin(atom, borrows, this.bindings);
    }

    // SPEC 15.3.6, 8.15.2, 15.6.5 (R7-M256's definition; the owner's O-675 (A), O-706): a region with a value by case (IsCaseRegion), in the case whose
    // borrows are `borrows`: at the trial its entry there (OriginInference.Opened), after selection what its call published there (in the body's
    // numbering, InBody). Where it has no candidate there, the region itself, never the value of another case.
    private BoundOrigin CaseValue(BoundOrigin region, BorrowPattern borrows, in CandidateBindings bindings)
    {
        if (bindings.Opened is not { } opened)
        {
            return this.Region(region) is { Published.IsEmpty: false } ? this.SourcesValue(region, this.InBody(borrows, bindings.Call!, this.formingBody)) ?? region : region;
        }

        return opened.EntryIn(region, borrows)?.Origin ?? region;
    }

    // G944 (the owner's O-677 (A); SPEC 15.6.5, 8.15.2): whether the Semantics case whose borrows are `borrows` (the call's numbering, the
    // Conditions' of the premise environment at the call) has premises of its own: an edge whose Condition is not 0 and holds only the
    // case's borrows (OriginPremiseClosure.HoldsCaseEdge), in the environment the case's proof requests read at `owner` (OriginsAgree's:
    // the premises at the use, with R5 at each Origin of the case's columns, the request's shorter end in BeginRequest; the premises name
    // no local). A closure under the case's borrows follows exactly those edges beyond Condition 0's (OriginPremiseClosure.Close), so
    // where none exists the case's agreement is OriginsAgree's at Condition 0. Read only where a case stays Unknown; an environment that
    // cannot be rented answers true (the limit, never a Language error).
    private bool HoldsCasePremise(Koto owner, ReadOnlySpan<BoundOrigin> columns, BorrowPattern borrows)
    {
        for (var i = 0; i < columns.Length; i++)
        {
            if (columns[i] is not { } origin)
            {
                continue;
            }

            if (this.BeginRequest(owner, this.formingBody, default, origin, null) is not { } environment)
            {
                return true;
            }

            var holds = environment.Closure.HoldsCaseEdge(borrows);
            this.EndRequest(environment);
            if (holds)
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 10.1 steps 3 to 5 (DECISIONS: G572 U2a): a candidate's bindings as inference leaves them and the selected call publishes
    // them; the one input of step 5's conjunction (StepFiveConjunction).
    // - Inputs: the trial's solution (SlotSolution.Prove) or the selected call's plan (CheckCallObligation, CallPlan's columns).
    // - Invariants: Substitution is the candidate's one substitution (Binding.CallSubstitution), the value its signature is read under, a
    //   requirement candidate's Self its column;
    //   Slots (its Types) holds the call's slots, the callee's own first (CallOwnSlots), a constructor's owner slots after them; a null Type
    //   slot is unsolved, and Unbound lists those 10.8 leaves unbound (none in a plan); Lengths is per slot; DeclaringType is the Type the
    //   member is found in (a requirement candidate's: its Contract reference's Type, SPEC 8.6.4), whose slots the Substitution's
    //   Declaring binds; Owner the Type step 5 forms as its owner, null while its slots are open and none for a requirement candidate
    //   (Function.IsRequirement): SPEC 10.1 step 5, 7.5, 8.4.2, 9.7.1; 8.1.3, a Contract is not a Type argument; InfersOwner holds while
    //   a constructor's trial infers its owner's slots (10.8.1), never in a plan. G944: Call is the call node whose regions it may hold
    //   (none for a non-call judgment and for a trial that opened nothing, SlotSolution.Kept); Opened its trial's openings
    //   (OriginInference.Opened), null in a plan, whose regions' values are their records (RecordOpenings; the selected call's relations may
    //   bound further one that waited).
    // - Prohibitions: no judgment but step 5's conjunction reads it; it holds no verdict.
    private readonly ref struct CandidateBindings
    {
        internal CandidateBindings(
            FunctionKoto function,
            BindingSymbol target,
            CallSubstitution substitution,
            BoundType? declaringType,
            BoundType? owner,
            SlotSet unbound,
            bool infersOwner)
        {
            this.Function = function;
            this.Target = target;
            this.Substitution = substitution;
            this.DeclaringType = declaringType;
            this.Owner = function.IsRequirement ? null : owner;
            this.Unbound = unbound;
            this.InfersOwner = infersOwner;
        }

        internal FunctionKoto Function { get; }

        internal BindingSymbol Target { get; }

        // The candidate's substitution (Binding.CallSubstitution), which its signature is read under too (CallType).
        internal CallSubstitution Substitution { get; }

        internal ReadOnlySpan<BoundType?> Slots => this.Substitution.Types;

        internal ReadOnlySpan<BoundLength?> Lengths => this.Substitution.Lengths;

        internal BoundType? DeclaringType { get; }

        internal BoundType? Owner { get; }

        internal SlotSet Unbound { get; }

        internal bool InfersOwner { get; }

        internal Koto? Call { get; init; }

        internal OriginInference? Opened { get; init; }
    }
}
