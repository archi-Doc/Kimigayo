// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Step 5's obligation (SPEC 10.1 step 5, 8.1.3; DECISIONS BU-136, PLAN G572 U2a), a part of constraint validation.
// - Responsibility: a candidate's Constraints and premises over its bindings, one conjunction in one order (StepFiveConjunction) over
//   one value, CandidateBindings, the candidate's substitution; and the selected call's two verdicts at its use: its obligation
//   (CheckCallObligation), that conjunction judged again in the Final loop with the slots past the callee's own, then its own Types
//   (CheckCallTypes: the result, the conforming Type), each one proof and one record (Binding.Check: the obligation's outside any
//   frame, the Types' in the use's frame; PLAN G651 a2, B4). An instantiated input is not one of them (SPEC 15.6.4 step 3; PLAN G464):
//   its Origin part is RequireInputPremises', its Contract part follows from this conjunction and the judgment of each Type where it
//   is written (R7-V1c, SPEC 8.6.3). Step 5's slot formation is no second judge of a slot-typed input: it is the binding's formation
//   (10.1 step 5), whose Origin part skips the body's relations (RequireClause), and the positions a fit replaces are
//   RequireInputPremises'.
// - Inputs: the trial's solution (SlotSolution.Prove), whose DeclaringType is a requirement candidate's Contract reference, or the
//   selected call's plan (CallPlan's columns, DeclaringType among them); the scope whose premises apply.
// - Outputs: the proof, combined as P < E < U < L < R in a conjunction; the selected call's obligation keeps its verdict's facts (the
//   Unknown fact, the clause) for its record (RequireClauses).
// - Invariants: the trial and the plan supply the same value and judge one conjunction, under the value's Contract reference (SPEC
//   8.6.4), read through its Substitution's Declaring, a region the call fixed for its case limits at its value in each Semantics case
//   (G944, CaseValue; at the trial CaseValues, a temporary structure until RS-4/RS-6, PLAN G1904; a column of a variable the call
//   solve folded stays spelled at the trial, until PLAN G834's per-case call solve and PLAN G1208); InfersOwner holds only while a
//   constructor's trial infers its owner's slots (10.8.1); the declared signature stays the trial's part until C2 (b) (PLAN G375).
// - Prohibitions: no record and no failure is written here; no second copy of the conjunction (the Final check as its own copy, BU-136);
//   CandidateBindings holds no verdict, and no judgment but step 5's conjunction reads it.
public sealed partial class Binding
{
    // SPEC 10.1 step 5: the selected candidate's obligation, its trial's conjunction (StepFiveConjunction) or a non-function target's
    // declaring Type and member conditions, the owner slots past the callee's own and an unresolved declaration context: one proof that
    // keeps its facts for its record. Judged before the call's own Types and recorded on its own, so a failed declaration a Type of the
    // call names never absorbs an independent refutation (SPEC 23.1.2; PLAN G651 a2, B4).
    private ConstraintProof CheckCallObligation(Koto node, CallPlan call, BindingScope scope, QuerySite site)
    {
        // A linked constructor is judged as the public declaration it selected (SPEC 22.1).
        var target = this.Library.PresentedTarget(call.Target);
        if (this.InvalidDeclarationContext(target.Declaration))
        {
            return ConstraintProof.Error;
        }

        this.BeginProof(site);
        ConstraintProof proof;
        if (target.Declaration is FunctionKoto function)
        {
            // The declared signature stays the trial's part until R7-C2 (b) (PLAN G375): read here it would fault on library declarations.
            var bindings = new CandidateBindings(
                function,
                target,
                SubstitutionOf(function, call),
                call.DeclaringType,
                call.DeclaringType,
                default,
                infersOwner: false)
            {
                Call = node,
            };
            proof = this.StepFiveConjunction(bindings, scope, false, null);

            // SPEC 8.6.1, 8.3.3 (PLAN G2990): the requirement that an operator or a statement runs (BindSelectedRequirement) is its Self's by a
            // conformance that no clause of it states, so the conformance is judged with it, a Tuple's by its operator's parts (13.4.1).
            if (call.Pin?.Requirements is { } requirements)
            {
                var (self, contract) = (requirements.Self, requirements.Contracts[0]);
                var conforms = call.TupleOperator ? this.ComparisonProof(self, contract, scope, QuerySite.Nested, true, out _)
                    : this.ProveConstraint(this.InternConstraint(new(ConstraintKind.Contract, self, contract: contract)), scope, QuerySite.Nested);
                proof = CombineProof(proof, conforms, true);
            }
        }
        else
        {
            proof = call.DeclaringType is { } declaringType ? this.CheckTypeConstraints(declaringType, scope, QuerySite.Nested) : ConstraintProof.Proven;
            proof = CombineProof(proof, this.ProveMemberConditions(target, call.DeclaringType, scope, QuerySite.Nested), true);
        }

        // The slots past the callee's own (a constructor's owner slots) keep the Final check's formation read.
        var first = target.Declaration is FunctionKoto callee ? System.Math.Min(call.TypeArguments.Length, CallOwnSlots(callee).Count) : 0;
        for (var i = first; i < call.TypeArguments.Length; i++)
        {
            if (call.TypeArguments[i] is { } argument)
            {
                proof = CombineProof(proof, this.CheckTypeConstraints(argument, scope, QuerySite.Nested), true);
            }
        }

        if (UnresolvedTypeDeclarationContext(target.Declaration))
        {
            proof = CombineProof(proof, ConstraintProof.Unknown, true);
        }

        return this.EndCallProof(proof);
    }

    // SPEC 10.1, 8.3: the selected call's own Types, its result and conforming Type (no instantiated input: the header, PLAN G464), or the
    // result of an Item's value call: one proof, judged after the obligation in the use's frame (Binding.Check), so a Type naming a failed
    // declaration rests on that declaration's record (RestsOnRecoveryOrLimit) where it is a limit's or a recovery's.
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
        var fact = this.ProofCause(proof) is null ? this.ProofFact(proof) : null;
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
    // (C2 (b), PLAN G375). `incomplete` and `slotOwner` are the trial's: a waiting argument's open slots (10.5.1, 10.8). Only the callee's
    // Constraints read the substitution's Origins, so only they are judged per Semantics case (CheckCaseConstraints; G944).
    private ConstraintProof StepFiveConjunction(in CandidateBindings bindings, BindingScope scope, bool incomplete, Koto? slotOwner)
    {
        var function = bindings.Function;
        var open = !bindings.Unbound.IsEmpty;
        var proof = this.CheckCaseConstraints(CandidateClauses(function, slotOwner, 0)!, bindings, scope, incomplete || open, open);
        if (bindings.Owner is { } owner)
        {
            proof = CombineProof(proof, this.CheckTypeConstraints(owner, scope, QuerySite.Nested), true);
        }
        else if (bindings.InfersOwner && bindings.DeclaringType is not null && slotOwner is StructKoto openOwner)
        {
            // A constructor whose owner Type is not closed yet judges its owner's clauses over the slots inferred so far (10.8.1).
            proof = CombineProof(
                proof,
                this.CheckConstraints(
                    CandidateClauses(function, slotOwner, 1)!, new CallSubstitution(openOwner, bindings.Slots) { Selectors = bindings.Substitution.Selectors }, scope, QuerySite.Nested, incomplete: true, skipUnresolved: !bindings.Unbound.IsEmpty),
                true);
        }

        var own = CallOwnSlots(function);
        var lengths = bindings.Lengths;
        for (var i = 0; i < own.Count && i < bindings.Slots.Length; i++)
        {
            var slot = own[i] is LengthParameterKoto ? ((i < lengths.Length && lengths[i] is not null) || bindings.Unbound.Contains(i) ? ConstraintProof.Proven : ConstraintProof.Unknown)
                : bindings.Slots[i] is { } argument ? this.CheckTypeConstraints(argument, scope, QuerySite.Nested)
                : bindings.Unbound.Contains(i) ? ConstraintProof.Proven : ConstraintProof.Unknown;
            proof = CombineProof(proof, slot, true);
        }

        return CombineProof(proof, this.ProveMemberConditions(bindings.Target, bindings.DeclaringType, scope, QuerySite.Nested), true);
    }

    // G944 (SPEC 8.15.2, 8.3.2, 10.1 step 5, 23.1.2; the owner's O-670 (a), O-674 (A)): the callee's Constraints where the candidate holds
    // a region its call fixed for its case limits (HoldsCaseRegion; R7-M256) are judged in each Semantics case of Cases(call), once per
    // distinct set of borrows, with each such region at its value there (CaseOrigin), never at the spelling `(E and region)`. The cases
    // combine by 8.3.2's conjunction (CombineProof: one Refuted case refutes). The clause fact is the least ClauseFact.Order among the
    // cases' facts at their highest rank, with the cases whose fact it is (ClauseFact.Cases). That is exactly the cases in which that
    // clause has that rank: in a case whose fact is a later clause, it ranks lower (DIAGNOSTICS "Semantics cases"). A case whose verdict
    // stays Unknown where its own premises add an Origin edge (HoldsCasePremise) is BU-22's L, resting on a located limit at the call's
    // written callee (the owner's O-677 (A); a ComponentSite, Unsupported_Kd there once a failing check rests on it). The callee is a
    // node other than every reader's use, so the call's record is derived; a pinned call has no callee (R7-M210) and is that node itself,
    // its use being its consumer (VerdictUse). Never a Language error: there the agreement under the case's Condition may differ from
    // OriginsAgree's at Condition 0 (removal: per-case identity classes after (e)). At the trial a column of a variable the call solve
    // folded over every case, or gave a lower bound's value with no upper bound at a reading and still holds it (OriginInference.Folded;
    // the owner's O-710 (a), O-712 (a), O-713 (a')), is not read per case: its value is no case's, so it stays spelled; where it names
    // such a region, a case whose verdict is then Unknown takes the same limit, so no clause that reads it is Refuted and the candidate
    // stays, and one naming none is judged as written (the fold's value where every limit is present, or the departure's) (removal: PLAN
    // G834's per-case call solve, PLAN G1208).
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
        var values = this.originScratch.Rent(bindings.Opened?.Count ?? 0);
        Span<BorrowPattern> judged = stackalloc BorrowPattern[PairBinder.CaseBound];
        Span<int> first = stackalloc int[PairBinder.CaseBound];
        var (proof, count, cases, best, outer) = (ConstraintProof.Proven, 0, 0UL, (ClauseFact?)null, this.ScopeReads.Clause);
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
                    if (bindings.Opened is { } opened)
                    {
                        this.CaseValues(opened, borrows, bindings.Call!, values);
                    }

                    var spelled = false;
                    for (var i = 0; i < origins + inputs; i++)
                    {
                        columns[i] = i < origins ? substitution.Origins[i] : substitution.Images.Inputs[i - origins];
                        if (columns[i] is not { } origin)
                        {
                            continue;
                        }

                        if (OriginInference.Folds(bindings.Folded, i < origins ? OriginKind.Parameter : OriginKind.Input, i < origins ? i : i - origins))
                        {
                            spelled |= this.NamesCaseRegion(origin, bindings);
                        }
                        else
                        {
                            columns[i] = this.CaseOrigin(origin, borrows, bindings, values);
                        }
                    }

                    var atCase = SubstitutionOf(
                        substitution.Binder, substitution.Declaring, substitution.Types, substitution.Lengths, columns.AsSpan(0, origins), columns.AsSpan(origins, inputs)) with { Self = substitution.Self, Selectors = substitution.Selectors };
                    this.ScopeReads.Clause = null;
                    var verdict = this.CheckConstraints(clauses, atCase, scope, QuerySite.Nested, incomplete, skipUnresolved);
                    if (verdict == ConstraintProof.Unknown && this.ScopeReads.Clause is { Limit: false } unknown &&
                        (spelled || this.HoldsCasePremise(scope.Owner, columns.AsSpan(0, origins + inputs), borrows)))
                    {
                        var site = new ComponentSite(this.neededSites) { Use = bindings.Call is InvocationKoto { Method: { } written } ? written : bindings.Call! };
                        verdict = this.ReadVerdict(ConstraintProof.Unknown, site, null);
                        this.ScopeReads.Clause = unknown with { Limit = true };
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
            this.originScratch.Return(values, clearArray: true);
            this.originScratch.Return(columns, clearArray: true);
        }

        for (var i = 0; i < count; i++)
        {
            cases |= first[i] != i && (cases & (1UL << first[i])) != 0 ? 1UL << i : 0;
        }

        this.ScopeReads.Clause = best is { } found ? FirstAtVerdict(outer, found with { Cases = cases }) : outer;
        return proof;
    }

    // G944 (R7-M256): whether the candidate holds a region its call fixed for its case limits. At the trial: an opening with a case limit
    // (OriginInference.Limit writes one only for a variable opened for its case limits, whose solution `(E and region)` the solve wrote into
    // the substitution). After selection: an Origin of the substitution that names one (NamesCaseRegion).
    private bool HoldsCaseRegion(in CandidateBindings bindings)
    {
        if (bindings.Call is null)
        {
            return false;
        }

        if (bindings.Opened is { } opened)
        {
            return opened.Exists(static entry => !entry.Condition.IsNone);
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

    // G944: whether `origin` names a region the call fixed for its case limits (IsCaseRegion): itself, or an operand of a meet, whose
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

    // G944 (R7-M256): whether `region` is a region of the call that it fixed for its case limits: at the trial, an opening with a case limit
    // (OriginInference.Opened, OriginInference.Limit); after selection, its record (FixedAtCall, RecordOpening). Both hold exactly for the
    // regions of the variables opened for their case limits (the solve's CaseOpened): Limit writes each one's case limits, and RecordOpening
    // marks a region with any fixed at its call.
    private bool IsCaseRegion(BoundOrigin region, in CandidateBindings bindings)
    {
        if (!IsCallRegion(region) || !ReferenceEquals(region.Binder, bindings.Call))
        {
            return false;
        }

        if (bindings.Opened is not { } opened)
        {
            return this.FixedAtCall(region);
        }

        foreach (var (at, _, condition) in opened)
        {
            if (ReferenceEquals(at, region) && !condition.IsNone)
            {
                return true;
            }
        }

        return false;
    }

    // G944: `origin` in the case whose borrows are `borrows`, each region NamesCaseRegion finds at its value there (CaseValue; at the trial
    // `values`, the case's CaseValues).
    private BoundOrigin CaseOrigin(BoundOrigin origin, BorrowPattern borrows, in CandidateBindings bindings, BoundOrigin[] values)
    {
        if (!this.NamesCaseRegion(origin, bindings))
        {
            return origin;
        }

        if (origin.Kind != OriginKind.Intersection)
        {
            return this.CaseValue(origin, borrows, bindings, values) ?? origin;
        }

        var image = new CaseOriginImage(this, borrows, bindings, values);
        return this.MeetImage(origin, ref image, out _);
    }

    private readonly ref struct CaseOriginImage(Binding binding, BorrowPattern borrows, in CandidateBindings bindings, BoundOrigin[] values) : IOriginImage
    {
        private readonly CandidateBindings bindings = bindings;

        public BoundOrigin Of(BoundOrigin atom) => binding.CaseOrigin(atom, borrows, this.bindings, values);
    }

    // SPEC 15.3.6, 8.15.2, 15.6.5 (R7-M256's definition; the owner's O-675 (A), O-706): a region fixed at its call, in the case whose
    // borrows are `borrows`; null where it has no candidate there, so it stays a variable (CaseOrigin keeps it). After selection it is the
    // meet of its value's sources (ValueSources, in the body's numbering, InBody): E's, the entries of every case, with each
    // case limit present there that Limited keeps, which RecordOpening records from the trial's openings, and the bounds the call's
    // relations recorded on it after selection (RecordRegionBound). At the trial it is the case's
    // CaseValues entry at the region's first opening.
    private BoundOrigin? CaseValue(BoundOrigin region, BorrowPattern borrows, in CandidateBindings bindings, BoundOrigin[] values)
    {
        var call = bindings.Call!;
        if (bindings.Opened is not { } opened)
        {
            var present = this.InBody(borrows, call, this.formingBody);
            var every = this.SourcesValue(region, BorrowPattern.None);
            var value = every;
            foreach (var source in this.ValueSources(region))
            {
                value = !source.Condition.IsNone && source.Condition.PresentIn(present) ? this.Limited(value, every, source.Origin, CallCondition(source.Condition), call) : value;
            }

            return value;
        }

        for (var i = 0; i < opened.Count; i++)
        {
            if (ReferenceEquals(opened[i].Region, region))
            {
                return values[i];
            }
        }

        throw new InvalidOperationException("Step five's trial read a case region its openings do not hold (InternalInvariant; IsCaseRegion).");

        // A recorded source's Condition (the body's numbering, InBody's image) in the call's: the case's borrows whose image it holds (an
        // intersection test per binder, lowest first).
        BorrowPattern CallCondition(BorrowPattern condition)
        {
            var own = BorrowPattern.None;
            for (var rest = borrows; !rest.IsNone; rest = rest.Less(rest.Lowest))
            {
                own |= !(this.InBody(rest.Lowest, call, this.formingBody) & condition).IsNone ? rest.Lowest : BorrowPattern.None;
            }

            return own;
        }
    }

    // G944 (SPEC 15.3.6, 8.15.2; the owner's O-706, r1.6): the trial's value of each region the call fixed for its case limits, in the case
    // whose borrows are `borrows`, written to `values` at the region's first opening. A temporary structure: removed when merged into
    // RS-4/RS-6's per-case OutlivesCycles / region solving (PLAN G1904; DECISIONS R7-M287).
    // - Graph: a node is such a region (IsCaseRegion's trial test: an opening with a case limit); its edges are the nodes its E names.
    // - Walk: Tarjan's strongly connected sets, each read once, bottom-up (after every set it reaches), so no value depends on the order
    //   of reading and no partial value is kept. A set is one variable (SPEC 15.3.6: an outlives cycle), bounded by its members' E
    //   operands and present case limits:
    //   - an edge inside the set adds nothing;
    //   - an Origin no opening stands for (a fixed or finite Origin, `static` included) joins the meet and reaches a fixed Origin; so does the
    //     region of a waited variable each limit of which only some cases require, which has no E and no opening (WriteOpenings), though it
    //     is neither: that variable is Folded with every reader of it, so no column reads a value that holds it;
    //   - an edge to another set joins that set's value and reaches one; where that set has none, its representative (the member of least
    //     opening) joins and reaches none. So does a region opened without a case limit (J2's), whose waiting part is not known yet;
    //   - a present case limit joins where Limited keeps it, and reaches one.
    //   A set that reaches none has no candidate (null): its regions stay variables, never `static` (15.3.6). Where every bound it reaches
    //   is a limit Limited drops, that limit outlives a meet of the set's own regions, which no premise names: it is `static`.
    // - Cost: each node and edge is visited once; resolving an operand to its node is one pass over the openings (IsCaseRegion's own
    //   test), so a case costs O((V + E) n) for n openings, with no allocation (indexScratch).
    private void CaseValues(List<(BoundOrigin Region, BoundOrigin Bound, BorrowPattern Condition)> opened, BorrowPattern borrows, Koto call, BoundOrigin[] values)
    {
        var n = opened.Count;
        var state = this.indexScratch.Rent(4 * n); // per opening: visit number (0 unvisited), low link, closed set's representative + 1; a stack
        state.AsSpan(0, 4 * n).Clear();
        var (visits, depth) = (0, 0);
        try
        {
            for (var i = 0; i < n; i++)
            {
                if (state[i] == 0 && Node(opened[i].Region) == (i, true))
                {
                    Visit(i);
                }
            }
        }
        finally
        {
            this.indexScratch.Return(state);
        }

        // The visit of node `i`: returns its low link. At its set's root it closes the set and writes the set's value to each member.
        int Visit(int i)
        {
            state[i] = state[n + i] = ++visits;
            state[(3 * n) + depth++] = i;
            Edges(i, Evidence(i));
            foreach (var (at, bound, condition) in opened)
            {
                if (!condition.IsNone && ReferenceEquals(at, opened[i].Region) && condition.PresentIn(borrows))
                {
                    Edges(i, bound); // K1n: a present case limit naming such a region is an edge, as E's operands are.
                }
            }

            if (state[n + i] != state[i])
            {
                return state[n + i];
            }

            // The set is the stack down to `i`; every node it reaches outside it is closed, so a node still open is its member.
            var (from, least, meet, reached) = (depth, i, (BoundOrigin?)null, false);
            do
            {
                var member = state[(3 * n) + --from];
                var own = Evidence(member);
                least = System.Math.Min(least, member);
                for (var o = 0; own is not null && o < (own.Kind == OriginKind.Intersection ? own.Operands.Count : 1); o++)
                {
                    var operand = own.Kind == OriginKind.Intersection ? own.Operands[o] : own;
                    (meet, reached) = Node(operand) switch
                    {
                        (var j, true) when state[(2 * n) + j] == 0 => (meet, reached),
                        (var j, true) when values[j] is { } value => (this.MeetWith(meet, value), true),
                        (var j, true) => (this.MeetWith(meet, opened[state[(2 * n) + j] - 1].Region), reached),
                        (var j, false) => (this.MeetWith(meet, operand), reached || j < 0),
                    };
                }

                foreach (var (at, bound, condition) in opened)
                {
                    (meet, reached) = !condition.IsNone && ReferenceEquals(at, opened[member].Region) && condition.PresentIn(borrows) && Read(bound) is { } read
                        ? (this.Limited(meet, own, read, condition, call), true) : (meet, reached);
                }
            }
            while (state[(3 * n) + from] != i);

            for (var k = from; k < depth; k++)
            {
                (state[(2 * n) + state[(3 * n) + k]], values[state[(3 * n) + k]]) = (least + 1, (reached ? meet ?? BoundOrigin.Static : null)!);
            }

            depth = from;
            return state[n + i];
        }

        // Node `i`'s edges through `bound`, E or a present case limit: each operand that is such a region, visited where unvisited.
        void Edges(int i, BoundOrigin? bound)
        {
            for (var k = 0; bound is not null && k < (bound.Kind == OriginKind.Intersection ? bound.Operands.Count : 1); k++)
            {
                if (Node(bound.Kind == OriginKind.Intersection ? bound.Operands[k] : bound) is (var j, true))
                {
                    var low = state[j] == 0 ? Visit(j) : state[(2 * n) + j] == 0 ? state[j] : int.MaxValue;
                    state[n + i] = System.Math.Min(state[n + i], low);
                }
            }
        }

        // K1n (rs-7 c1b-3 k1-narrow.md; SPEC 15.3.6, 8.15.2: each case keeps its own bounds, a cycle present in a case is one variable there):
        // a present case limit read in the case, each operand that is such a region at its set's value as E's operands are (one inside the
        // set adds nothing; one of a set with none, its representative); null where nothing is left.
        BoundOrigin? Read(BoundOrigin bound)
        {
            BoundOrigin? read = null;
            for (var k = 0; k < (bound.Kind == OriginKind.Intersection ? bound.Operands.Count : 1); k++)
            {
                var operand = bound.Kind == OriginKind.Intersection ? bound.Operands[k] : bound;
                read = Node(operand) switch
                {
                    (var j, true) when state[(2 * n) + j] == 0 => read,
                    (var j, true) when values[j] is { } value => this.MeetWith(read, value),
                    (var j, true) => this.MeetWith(read, opened[state[(2 * n) + j] - 1].Region),
                    _ => this.MeetWith(read, operand),
                };
            }

            return read;
        }

        // The node `origin` is: its region's first opening and whether the region has a case limit; -1 where no opening stands for it.
        (int First, bool Case) Node(BoundOrigin origin)
        {
            this.OriginProofMetrics?.CaseValueStep(n);
            var (first, limited) = (-1, false);
            for (var k = 0; k < n; k++)
            {
                (first, limited) = ReferenceEquals(opened[k].Region, origin) ? (first < 0 ? k : first, limited || !opened[k].Condition.IsNone) : (first, limited);
            }

            return (first, limited);
        }

        // Node `i`'s E: its region's opening at Condition 0 (OriginInference.Open keeps one); none where it had no candidate when opened.
        BoundOrigin? Evidence(int i)
        {
            for (var k = 0; k < n; k++)
            {
                if (opened[k].Condition.IsNone && ReferenceEquals(opened[k].Region, opened[i].Region))
                {
                    return opened[k].Bound;
                }
            }

            return null;
        }
    }

    // `into` met with the case limit `limit` of Condition `condition` (the call's numbering), present in the case, where the premises of
    // that Condition do not prove it to outlive E (`e`): the fold's test with the fold's input (OriginInference's Conditional) and the case
    // test's (CollectCaseLimits). So a value holds no limit that only its Condition's well-formedness makes redundant; an entry of every
    // case is E's.
    private BoundOrigin? Limited(BoundOrigin? into, BoundOrigin? e, BoundOrigin limit, BorrowPattern condition, Koto call)
        => condition.IsNone || (e is not null && this.ProvesOriginOutlives(limit, e, call, this.formingBody, condition))
            ? into : into is null ? limit : this.Meet(into, limit);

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
    //   (OriginInference.Opened), null in a plan, whose regions' values are their records (SolveOriginInference writes the trial's
    //   entries, RecordOpening records them, and the selected call's relations may bound them further); Folded its solve's folded variables
    //   (OriginInference.Folded), null in a plan.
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

        internal List<(BoundOrigin Region, BoundOrigin Bound, BorrowPattern Condition)>? Opened { get; init; }

        internal List<BoundOrigin>? Folded { get; init; }
    }
}
