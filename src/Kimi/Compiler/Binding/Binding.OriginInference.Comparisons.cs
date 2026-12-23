// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The Origin solve of a contract comparison (SPEC 15.3.7, 10.5; DECISIONS BU-221), until PLAN G2962 gives it the solve of a call.
// - Responsibility: one value for every Semantics case of each per-call Origin of the implementation: a fixpoint over the candidates by this solve's
//   reading of SPEC 15.3.6's table (RowCandidate, with its two departures until PLAN G1208), the representatives of the variables without a principal
//   solution, and the first bound left without one.
// - Inputs: the bounds and premises that the comparison collected (OriginInference), each under its Condition alone (OriginInference.Add).
// - Outputs: the solution (`origins`, `inputs`), or the solve's failure (OriginInference.Failure).
// - Invariants: a candidate depends neither on the order of the bounds nor on that of the variables, except through RowCandidate's departure (PLAN G1208),
//   which a reading takes before a variable read later has a value.
// - Prohibitions: no call is solved here (SolveCall); no region is fixed or recorded, as a comparison may follow a body's end; no judgment of a bound.
using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The trials' requests share a premise session (PLAN G778). The local functions that read or write the solution take its spans as parameters: a local
    // function cannot capture a span. False where a variable that a bound names stays without a value.
    [Transitional("PLAN G2962", Reason = "a contract comparison is solved once for all cases")]
    private bool SolveComparison(OriginInference inference, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
    {
        Debug.Assert(InComparison(inference.Comparison), "A call is solved in each Semantics case alone (InternalInvariant; SolveCall).");
        var (use, count, session) = (inference.Use, inference.Variables.Count, this.OpenPremiseSession());
        var held = this.flagScratch.Rent(count);
        try
        {
            inference.Failure = default;
            Array.Clear(held, 0, count);

            // Preliminary Type inference may have proposed values. Recompute every mentioned
            // Origin from its bounds, keeping contextual inputs that have no Origin equation.
            foreach (var variable in inference.Variables)
            {
                SetSolved(variable.Origin, null, origins, inputs, []);
            }

            // A variable without a principal solution takes a representative, so that its relations are judged at their own sources: an
            // invariant one its fixed equality partner, else the meet of its upper bounds, else its lower bound proven to outlive every
            // other (SPEC 15.3.6's covariant and contravariant candidates; the owner's O-350 (a)), each read from the solution reached, so
            // neither the order of the bounds nor that of the variables decides it. The solve holds each representative it takes and runs
            // the fixed point again over the other variables until a round takes no new one (PLAN G960's fixed point, widened to every
            // bound; G1128 R1.3 (i)), so a variable bounded through a held one, such as a per-call Origin under an input's premise (G1115),
            // reads its value. For one open variable the meet satisfies every bound whenever any Origin does; a bound between two open
            // variables is not read, since each is read where the other is still open (PLAN: two variables without a principal solution
            // related by a clause). The comparison judges every bound against the representative, and its walk every
            // member, so a variable at both covariant and contravariant positions whose bounds admit a choice is accepted (SPEC 15.3.7:
            // compatibility admits every call the requirement allows; the owner's O-348 (a)).
            this.MarkEqualities(inference);
            if (!Rounds(held, origins, inputs))
            {
                return false;
            }

            foreach (var bound in inference.Bounds)
            {
                // The solve judges no bound, only that it is solved: each bound is a member position, a clause or a well-formedness premise that
                // the comparison's owning check judges after the solve, once (ContractFits, CompareCallableContracts).
                var longer = this.SolvedOrigin(inference, bound.Longer, bound.LongerVariable, origins, inputs);
                if (longer is null || this.SolvedOrigin(inference, bound.Shorter, bound.ShorterVariable, origins, inputs) is null)
                {
                    // An end left open holds a variable without a representative, itself or as an operand of a meet: no upper bound, and
                    // lower bounds none of which outlives the others, whose first such pair fails here; or no bound that reached a fixed
                    // Origin, even through a held representative, the located limit (SPEC 15.3.6: "If none is reached, the variable has no
                    // candidate").
                    var failure = Limits(Open(longer is null ? bound.Longer : bound.Shorter, origins, inputs), false, origins, inputs).Conflict;
                    inference.Failure = failure.Kind == ComparisonFailureKind.None ? new(ComparisonFailureKind.Limit, null, null, false, inference.Comparison) : failure;
                    return false;
                }
            }

            return true;
        }
        finally
        {
            inference.Proofs.Clear();
            this.flagScratch.Return(held);
            session?.Close();
        }

        // SPEC 15.3.6, from the solution reached so far: the meet of a variable's upper bounds, its lower bound proven to outlive every
        // other (StrongestLowerBound; none when no lower bound does), and the failure of its first pair of lower bounds of which neither
        // outlives the other. `shortens`: an input's well-formedness may shorten the meet (not for an invariant variable).
        (BoundOrigin? Upper, BoundOrigin? Lower, ComparisonFailure Conflict) Limits(BoundOrigin variable, bool shortens, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
        {
            var upper = (BoundOrigin?)null;
            var floors = this.originScratch.Rent(inference.Bounds.Count);
            try
            {
                var count = 0;
                for (var i = 0; i < inference.Bounds.Count; i++)
                {
                    var bound = inference.Bounds[i];
                    if (bound.Cases.IsEvery && bound.ShorterVariable && ReferenceEquals(bound.Shorter, variable) && Bounding(bound.Longer, bound.LongerVariable, origins, inputs) is { } limit)
                    {
                        upper = upper is null ? limit : this.Meet(upper, limit);
                    }

                    if (Floor(i, variable, origins, inputs) is { } floor)
                    {
                        floors[count++] = floor;
                    }
                }

                var lower = this.StrongestLowerBound(floors.AsSpan(0, count), use, inference.Comparison, RegionCases.Every, out var pair);
                ComparisonFailure conflict = default;
                for (var (i, k) = (0, 0); pair.Floor >= 0 && i < inference.Bounds.Count; i++)
                {
                    if (Floor(i, variable, origins, inputs) is not null && k++ == pair.Floor)
                    {
                        var bound = inference.Bounds[i];
                        conflict = BoundFailure(inference, bound.Member, bound.Clause, floors[pair.Lower], floors[pair.Floor], false);
                        break;
                    }
                }

                return (Conditional(variable, upper, shortens, origins, inputs), lower, conflict);
            }
            finally
            {
                this.originScratch.Return(floors, clearArray: true);
            }
        }

        // Bound `index`'s lower bound of `variable`, its shorter end read from the solution reached (Bounding), when its longer end is
        // the variable.
        BoundOrigin? Floor(int index, BoundOrigin variable, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
            => inference.Bounds[index] is { LongerVariable: true } bound && ReferenceEquals(bound.Longer, variable) ? Bounding(bound.Shorter, bound.ShorterVariable, origins, inputs) : null;

        // The meet of a variable's unconditional upper bounds (`upper`) with the limits only some Semantics cases require and, where it
        // `shortens`, its inputs' well-formedness. SPEC 15.6.5 (PLAN G809), SPEC 15.3.6's rule for a comparison, the owner's O-233 (C): a limit required
        // only in some Semantics cases joins the meet unless, in those cases, it outlives the meet of the limits every case requires, and every such
        // limit joins when no limit is required in every case; each is judged against that meet alone, so the candidate does not depend on the order of
        // the bounds.
        BoundOrigin? Conditional(BoundOrigin variable, BoundOrigin? upper, bool shortens, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
        {
            var unconditional = upper;
            for (var i = 0; inference.Conditional && i < inference.Bounds.Count; i++)
            {
                var bound = inference.Bounds[i];
                if (!bound.Cases.IsEvery && bound.ShorterVariable && ReferenceEquals(bound.Shorter, variable) && Bounding(bound.Longer, bound.LongerVariable, origins, inputs) is { } limit &&
                    (unconditional is null || !Outlives(limit, unconditional, bound.Cases)))
                {
                    upper = upper is null ? limit : this.Meet(upper, limit);
                }
            }

            // An input's well-formedness only shortens the meet of a covariant variable that other bounds already limit, where they do
            // not prove it: an Origin that no argument bounds, such as a receiver Borrow formed later, stays open, and a redundant
            // operand would make the solution name an Origin it does not depend on. One beside limits that give nothing joins whatever they prove (PLAN
            // G2267).
            for (var i = 0; upper is not null && shortens && i < inference.WellFormed.Count; i++)
            {
                var (longer, shorter, substitute, cases) = inference.WellFormed[i];
                if (ReferenceEquals(shorter, variable) && Bounding(longer, substitute, origins, inputs) is { } stored && (this.Giving(upper, this.formingBody, null) is null || !Outlives(stored, upper, cases)))
                {
                    upper = this.Meet(upper, stored);
                }
            }

            return upper;
        }

        // Conditional's question, whether `value`, read from the solution reached, outlives `meet`, the meet so far, in `cases`: ProvesOriginOutlives' answer,
        // a meet at the use by its operands alone (SPEC 15.2.2: it outlives `meet` where each operand does, ProvesByOperands), each request asked once in the
        // solve (OriginInference.Proofs). A value's operands recur across the variables and the rounds of a solve while the meets that hold them are new at each
        // reading; asked whole, each such meet is one more node of the session's graph that every later closure reaching an operand walks (PLAN G2485).
        bool Outlives(BoundOrigin value, BoundOrigin meet, RegionCases cases)
        {
            var read = this.OriginAtUse(value, use, inference.Comparison, new(cases.Fixed));
            if (read.Kind != OriginKind.Intersection)
            {
                return Proves(value, meet, cases);
            }

            var shorter = this.OriginAtUse(meet, use, inference.Comparison, new(cases.Fixed));
            for (var i = 0; i < read.Operands.Count; i++)
            {
                if (!Proves(read.Operands[i], shorter, cases))
                {
                    return false;
                }
            }

            return true;
        }

        // One request of that question, `longer outlives shorter` in `cases`, asked once in the solve.
        bool Proves(BoundOrigin longer, BoundOrigin shorter, RegionCases cases)
        {
            if (!inference.Proofs.TryGetValue((longer, shorter, cases), out var proven))
            {
                proven = this.ProvesOriginOutlives(longer, shorter, use, this.formingBody, inference.Comparison, cases);
                inference.Proofs.Add((longer, shorter, cases), proven);
            }

            return proven;
        }

        // The rounds of the fixed point (Converge) and the representatives (Hold) until a round takes none; false when a fixed point does
        // not converge.
        bool Rounds(bool[] isHeld, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
        {
            for (var round = 0; round <= count; round++)
            {
                if (!Converge(isHeld, origins, inputs))
                {
                    return false;
                }

                if (!Hold(isHeld, origins, inputs))
                {
                    break;
                }
            }

            return true;
        }

        // The fixed point over the variables not held: each takes its candidate from the solution reached (Limits, RowCandidate) until a pass changes
        // none; false when it does not converge.
        bool Converge(bool[] isHeld, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
        {
            for (var pass = 0; pass <= count * count; pass++)
            {
                var changed = false;
                for (var v = 0; v < count; v++)
                {
                    if (isHeld[v])
                    {
                        continue;
                    }

                    var (variable, polarity) = inference.Variables[v];
                    var (upper, lower, _) = Limits(variable, polarity != 3, origins, inputs);
                    var candidate = this.RowCandidate((OriginVariance)polarity, upper, lower, use, inference.Comparison); // The polarity's bits are OriginVariance's values (OriginInference.Variables).
                    if (!ReferenceEquals(SolvedValue(variable, origins, inputs, []), candidate))
                    {
                        SetSolved(variable, candidate, origins, inputs, []);
                        changed = true;
                    }
                }

                if (!changed)
                {
                    return true;
                }
            }

            return false;
        }

        // The representatives of the variables still without a solution, taken from the solution reached and held. False when none is taken.
        bool Hold(bool[] isHeld, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
        {
            var taken = false;
            var representatives = this.originScratch.Rent(count);
            try
            {
                for (var i = 0; i < count; i++)
                {
                    representatives[i] = (SolvedValue(inference.Variables[i].Origin, origins, inputs, []) is null ? Representative(i, origins, inputs) : null)!;
                }

                for (var i = 0; i < count; i++)
                {
                    if (representatives[i] is { } representative)
                    {
                        SetSolved(inference.Variables[i].Origin, representative, origins, inputs, []);
                        isHeld[i] = taken = true;
                    }
                }
            }
            finally
            {
                this.originScratch.Return(representatives, clearArray: true);
            }

            return taken;
        }

        // The representative of a variable without a principal solution (above): an invariant one's fixed equality partner, an Origin
        // that bounds it from both sides; else the meet of its upper bounds, else its strongest lower bound.
        BoundOrigin? Representative(int v, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
        {
            var variable = inference.Variables[v];
            if (Partner(variable) is { } partner)
            {
                return partner;
            }

            // SPEC 15.3.6: variables connected by a cycle of outlives relations are equal and solved as one, so the representative of
            // one reads, for every other variable of its class (WalkClass) still without a value, that one's fixed equality partner or upper
            // bounds too (one with a value is read through the bound itself); one of it without a value stays that variable.
            var (upper, lower, _) = Limits(variable.Origin, variable.Polarity != 3, origins, inputs);
            inference.WalkClass(variable.Origin);
            foreach (var other in inference.Variables)
            {
                if (!ReferenceEquals(other.Origin, variable.Origin) && inference.ClassMembers.Contains(other.Origin) && SolvedValue(other.Origin, origins, inputs, []) is null &&
                    (Partner(other) ?? Limits(other.Origin, other.Polarity != 3, origins, inputs).Upper) is { } more)
                {
                    upper = upper is null ? more : this.Meet(upper, more);
                }
            }

            return this.RowCandidate(OriginVariance.Covariant, upper, lower, use, inference.Comparison);
        }

        // An invariant variable's own fixed equality partner (EqualityValue): an Origin that bounds it from both sides.
        BoundOrigin? Partner((BoundOrigin Origin, int Polarity) variable)
        {
            inference.ClassPartners.Clear();
            for (var at = inference.NextPartner(variable.Origin, 0, out var partner); variable.Polarity == 3 && at >= 0; at = inference.NextPartner(variable.Origin, at + 1, out partner))
            {
                inference.ClassPartners.Add(partner);
            }

            return this.EqualityValue(inference.ClassPartners);
        }

        // The first variable without a solution that leaves `expression` unresolved: the expression itself or an operand of its meet.
        BoundOrigin Open(BoundOrigin expression, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
        {
            for (var i = 0; i < expression.Operands.Count; i++)
            {
                if (this.SolvedOrigin(inference, expression.Operands[i], substitute: true, origins, inputs) is null)
                {
                    return Open(expression.Operands[i], origins, inputs);
                }
            }

            return expression;
        }

        // A bound's other end as a bound of a variable: none when it reads a marked variable (G1128 R1.3 (i), G147 ruling 43
        // (4)), whose held value is a stand-in that no check here reads, so it bounds no other variable either (rule W inside the solve), and a
        // variable bounded through it takes its candidate from its other bounds.
        BoundOrigin? Bounding(BoundOrigin end, bool substitute, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
            => inference.ReadsMarked(end) ? null : this.SolvedOrigin(inference, end, substitute, origins, inputs);
    }

    // The comparison's reading of an end: a variable as its value, a projection's atom with the variables it names so read, a
    // meet operand by operand (none where an operand has none), any other Origin itself; unread where `substitute` is false. Each atom of a
    // projection is then read at the use (AtomsAtUse).
    private BoundOrigin? SolvedOrigin(OriginInference inference, BoundOrigin expression, bool substitute, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
    {
        if (!substitute)
        {
            return this.AtomsAtUse(expression, inference.Use);
        }

        if (inference.IsVariable(expression))
        {
            return SolvedValue(expression, origins, inputs, []);
        }

        if (expression.Projection is { } projection && this.AtomNamesVariable(inference, expression))
        {
            // SPEC 8.2.3 (PLAN G2414): the atom of the projection with each variable it names read as its value; open while one is.
            foreach (var node in this.SummaryOf(projection).Nodes)
            {
                if (inference.NamesVariable(node) && this.SolvedOrigin(inference, node, substitute: true, origins, inputs) is null)
                {
                    return null;
                }
            }

            return this.SubstituteType(projection, inference.Binder, [], default, origins, inputs) is { Kind: BoundTypeKind.AssociatedProjection } read
                ? this.AtomsAtUse(this.ProjectionAtom(read), inference.Use) : expression;
        }

        if (expression.Kind != OriginKind.Intersection)
        {
            return this.AtomsAtUse(expression, inference.Use);
        }

        var image = new SolvedImage(this, inference, origins, inputs);
        var meet = this.MeetImage(expression, ref image, out var none);
        return none ? null : meet;
    }

    private readonly ref struct SolvedImage(Binding binding, OriginInference inference, Span<BoundOrigin> origins, Span<BoundOrigin> inputs) : IOriginImage
    {
        private readonly Span<BoundOrigin> origins = origins;
        private readonly Span<BoundOrigin> inputs = inputs;

        public BoundOrigin? Of(BoundOrigin atom) => binding.SolvedOrigin(inference, atom, substitute: true, this.origins, this.inputs);
    }

    // The comparison's reading of SPEC 15.3.6's table (DECISIONS BU-221; R7-O2 A1), read by its fixpoint and its representative:
    // a variable's candidate by its row from the meet of its upper bounds (`upper`) and its strongest lower bound (`lower`,
    // StrongestLowerBound); contravariant the lower bound and a variable at no position the meet, else the lower bound, as SPEC states
    // them. It departs from the table twice: a covariant variable without an upper bound takes the lower bound (the
    // table: none), and an invariant one gives none unless its meet and its lower bound are proven equal (the table: otherwise the
    // covariant, else the contravariant candidate), which the representative then takes. Removed with the solve (PLAN G2962, G1208). Proofs at `use` in `comparison`.
    private BoundOrigin? RowCandidate(OriginVariance row, BoundOrigin? upper, BoundOrigin? lower, Koto use, in CallableInstance comparison)
        => row switch
        {
            OriginVariance.Contravariant => lower,
            OriginVariance.Invariant => upper is not null && lower is not null && this.ProvesOriginOutlives(upper, lower, use, this.formingBody, comparison) &&
                this.ProvesOriginOutlives(lower, upper, use, this.formingBody, comparison) ? upper : null,
            _ => upper ?? lower,
        };
}
