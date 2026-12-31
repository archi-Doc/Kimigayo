// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Call relations (SPEC 15.6.1, 15.6.5, 10.1): the Origin relations of a selected call, formed after selection at their own sources
// (the receiver's and each argument's fit to its completed parameter Type, CallFitRow, then each substituted clause,
// FormCallClauses) as rows of the body, which A5 judges (FormBodyRelation; R7-O1: Binding judges no call position and records none), a
// fit's `==` with the input that fixed its equality, or a fit with the clause that made its Origin `static` (FixedBy); and the bounds its
// fits give omitted Origins (CollectFitBounds).
// Files: this one; .Records.cs (the Origin records).
public sealed partial class Binding
{
    // OweOverMarks' scratch: the ends a check over a marked variable reads at each side (OriginInference.Ends, LongerEnds).
    private readonly List<BoundOrigin> markedLongers = new();
    private readonly List<BoundOrigin> markedShorters = new();

    // Whether `longer outlives shorter` (and its reverse, with `equality`) holds whatever the regions: one Origin, or a meet holding it.
    private static bool Implies(BoundOrigin longer, BoundOrigin shorter, bool equality) => HeldAlone(longer, shorter) && (!equality || HeldAlone(shorter, longer));

    // Drops from `ends` each end whose check another's implies (`implies(kept, dropped)`), so the check is owed at the strongest ends alone.
    private static void DropImplied(List<BoundOrigin> ends, Func<BoundOrigin, BoundOrigin, bool> implies)
    {
        for (var i = ends.Count - 1; i >= 0; i--)
        {
            for (var j = 0; j < ends.Count; j++)
            {
                if (j != i && implies(ends[j], ends[i]))
                {
                    ends.RemoveAt(i);
                    break;
                }
            }
        }
    }

    // Whether the Origins and Origin arguments of a Type's parts name `origin`, a meet's operand included (a meet's operands are atoms,
    // Meet); raw layers' Origins are not read. A test of its Origin summary's Nodes (Binding.OriginSummaries).
    private bool MentionsOrigin(BoundType type, BoundOrigin origin) => Array.IndexOf(this.SummaryOf(type).Nodes, origin) >= 0;

    // The input, other than the failing one, whose parameter names the callee's Type parameter `slot` and whose adapted Type carries
    // `value`, the Origin of the slot's solution: the input whose invariant binding fixed it. Receiver first, then the arguments.
    private Koto? SlotEqualitySource(in CallFit context, BoundType slot, BoundOrigin value)
    {
        for (var n = 0; n <= context.ArgumentCount; n++)
        {
            var i = n == 0 ? context.ArgumentCount : n - 1;
            var operation = context.Operations[i];
            if (operation is { Source: { } source, AdaptedType: { } adapted } && !ReferenceEquals(source, context.At) &&
                operation.ParameterIndex >= 0 && operation.ParameterIndex < context.Selected.Parameters.Count &&
                this.ParameterOf(context.Signature, operation.ParameterIndex) is { } pattern && MentionsSlot(pattern, slot.Symbol!) && this.MentionsOrigin(adapted, value))
            {
                return source;
            }
        }

        return null;

        static bool MentionsSlot(BoundType type, BindingSymbol symbol)
        {
            if (type.Kind == BoundTypeKind.Parameter && ReferenceEquals(type.Symbol, symbol))
            {
                return true;
            }

            for (var i = 0; i < type.Components.Count; i++)
            {
                if (MentionsSlot(type.Components[i], symbol))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 15.6.1, 15.6.5, 10.1: applicability uses only the structural part of each fit, so the Origin relations of the selected
    // candidate are formed here, after selection and at their own sources: the receiver's and each argument's fit to its completed
    // parameter Type, then the well-formedness of each slot the call fills (SPEC 15.6.4 step 3: the receiver's, each argument's and each
    // default's, at the call), then each substituted clause. Each relation the fit's answer does not prove, and each body chain, is a row
    // of the body at the value that does not fit (FormBodyRelation); A5 judges it, a Refuted or Unknown one its record and a chain it
    // cannot represent yet the located limit there, and the input is not failed for it. An aggregate argument's well-formedness is
    // formed by its positions' rows (JudgePositionRows). Erasures, anonymous bodies and join arguments (U2j) are judged where they
    // are bound. The expected result is judged at its destination. `operations` holds the arguments' and, last, the receiver's; the
    // selected candidate's solution holds its Origins and each argument's root row (F1, R4-M164), and the receiver is Evidence. A prepared
    // operation (no Source) is its creator's input and is not judged (Binding.ArgumentParts.cs's contract; DECISIONS R7-M213, R9-M37).
    private void JudgeSelectedCall(
        InvocationKoto call, in SlotSolution solution, ReadOnlySpan<BoundArgumentOperation> operations, ReadOnlySpan<BoundDefaultArgument> defaults)
    {
        var selected = solution.Function;

        // The selected candidate's solve as its runs in this evaluation kept it (SlotSolution.Kept), whose published Marked fact the
        // clauses and the input premises read; the solution rebuilt for this judgment begins none, and a property update keeps none.
        var solved = solution.Kept is [var kept] ? kept : null;
        this.RecordOpenings(call, solution);
        var argumentCount = operations.Length - 1;
        var receiver = operations[argumentCount];
        if (receiver.Source is not null)
        {
            Debug.Assert(receiver.AdaptedType is null || !this.HasOpenOriginOf(receiver.AdaptedType, call), "A receiver presents its own Type, whose fit bounds the regions that the call opened (OpenOccurrence).");
            this.JudgeCallFit(call, selected, solution.Signature, operations, argumentCount, argumentCount);
        }

        for (var i = 0; i < argumentCount; i++)
        {
            this.JudgeCallFit(call, selected, solution.Signature, operations, argumentCount, i);
        }

        var stores = this.MayStore(solution, operations, defaults);
        for (var i = 0; i < operations.Length; i++)
        {
            var childStart = 0;
            var childEnd = 0;
            if (i < argumentCount)
            {
                this.ChildGroup(solution, i, out childStart, out childEnd);
            }

            // The parameter's Type as the callee writes it, the receiver's too (DECISIONS BU-99).
            var pattern = i < argumentCount ? solution.Rows[i].Pattern : receiver.Source is null ? null : this.ParameterOf(solution.Signature, receiver.ParameterIndex);

            // R4 (DECISIONS BU-104): an argument whose root has child rows is judged by them, whether or not its operation adapted it.
            if (childStart == childEnd && operations[i] is { Source: { } at, AdaptedType: { } adapted, ParameterType: { } parameter })
            {
                this.RequireInputPremises(at, pattern, solution.Pairs, parameter, adapted, i < argumentCount ? this.OwnContribution(at) : Contribution.Evidence, selected, solved, call);
            }
            else if (i < argumentCount && operations[i] is { Source: { } whole, ParameterType: { } type })
            {
                // SPEC 10.2: a composite borrowed at `ref/T` (its cross-semantics borrow) is walked at its value Type T, the operation's
                // SourceType (FitComposite), beside the pattern's referent; a slot's solution stays its contributor's (BU-99).
                var root = solution.Rows[i] with { Type = type };
                if (operations[i] is { Adaptation: ArgumentAdaptation.CrossSemanticsBorrow, SourceType: { } value })
                {
                    root = root with { Pattern = IsBorrow(root.Pattern!.Semantics) ? root.Pattern.Components[0] : root.Pattern, Type = value };
                }

                this.JudgePositionRows(whole, root, solution, solution.Pairs, solved);
            }

            if (stores && operations[i] is { Source: { } source, ParameterType: { } input })
            {
                this.SupplyInput(pattern!, solution.Pairs, input, source, selected, solved); // The whole input's, however its argument is judged.
            }
        }

        foreach (var argument in defaults)
        {
            this.RequireInputPremises(call, argument.Parameter.Type!, solution.Pairs, argument.ParameterType, null, Contribution.Signature, selected, solved, call: null);
        }

        this.RequireWhereTypes(call, selected, solution.Pairs, solution.Scope, solved);
        var pairs = solution.Pairs;
        this.FormCallClauses(call, selected, solution.Signature, operations, SubstitutionOf(OriginBinder(selected), solution.DeclaringType, pairs.Types, pairs.Lengths, solution.Origins, solution.Inputs, call) with { Self = pairs.Self }, solved);
        if (stores)
        {
            this.SupplyConditions(HirTables.Symbol(selected)!, pairs, solution.DeclaringType, solution.Scope, call);
        }

        this.CollectFitBounds(operations, argumentCount);
    }

    // SPEC 15.6.4 steps 1, 3 (J2, PLAN G936, G1801 (13), G2808): what the solve of the selected candidate, or of a Case construction (BindEnumConstruction; its one
    // solve, SolveCallOrigins), gives the regions of `call` (OriginInference.Opened) becomes the region graph's records, before its fits and clauses are judged: a
    // value that is known in each case is published on its region (PublishCallValue), which takes the relations that the call still forms as bounds until its last
    // (FixCallRegions); of one that waits, each entry bounds the region in its cases, the evidence candidate E of every case beside its solution
    // (RecordOpening). So do the rows of its variables' positions (OriginInference.Positions), that of a slot's variable that waits with the covariant place of the part it waits for, which counts
    // where that part gives its region an upper bound, as the row's other side decides without one, and the clauses that made variables `static` (Statics:
    // LocalRegion.StaticClause). A candidate that opened nothing has none (its state is rented clean).
    private void RecordOpenings(Koto call, in SlotSolution solution)
    {
        if (solution.Kept is not [{ } inference])
        {
            return;
        }

        this.placeAsks += inference.AsksPlace ? 1 : 0;
        var (opened, entries) = (inference.Opened, this.valueAtoms);
        for (var i = 0; i < opened.Count;)
        {
            var (region, waits, start) = (opened[i].Region, opened[i].Waits, entries.Count);
            for (; i < opened.Count && ReferenceEquals(opened[i].Region, region); i++)
            {
                var entry = opened[i].Entry with { Cases = this.InBody(opened[i].Entry.Cases, call, this.formingBody) };
                if (!waits)
                {
                    entries.Add(entry);
                }
                else if (entry.Cases.IsEvery)
                {
                    this.RecordOpening(region, entry.Origin, call);
                }
                else
                {
                    this.RecordBothEnds(new(entry.Origin, call, entry.Cases), region, this.formingBody);
                }
            }

            if (!waits)
            {
                this.PublishCallValue(region, entries, start, false);
                this.FixAtCall(region, this.WrittenRegion(region), RegionFixing.Valued);
            }
        }

        foreach (var (longer, shorter, _, cases) in inference.WellFormed)
        {
            // What a Type argument's own layer asks of an Origin whose value is still to come shortens that value, and is none (CallUpper).
            if (this.Region(shorter)?.Solved is { } waiting && IsSlotVariable(waiting))
            {
                this.RecordBothEnds(new(longer, call, this.InBody(cases, call, this.formingBody)) { Formed = true }, waiting, this.formingBody);
            }
        }

        foreach (var (variable, row) in inference.Positions)
        {
            var waits = IsSlotVariable(variable) && inference.OpensRegion.Contains(variable);
            this.JoinRow(this.CallName(inference, variable), waits ? row.Join(RegionRow.Of(OriginVariance.Covariant)) : row);
        }

        foreach (var (variable, clause) in inference.Statics)
        {
            // A pair's outer Origin `o` too, no variable of the solve: a fit to it asks for its clause (CallFitRow's OuterOrigin).
            if (clause is not null && ReferenceEquals(variable.Binder, inference.Binder))
            {
                this.WrittenRegion(this.CallRegion(call, variable)).StaticClause = clause;
            }
        }
    }

    // SPEC 15.4.4, 10.7: the bounds that a selected call's fits give the Origins omitted in open initializers at the Function Type
    // positions that a call's fit (FormCallFitRows) leaves to applicability. Applicability compares such a position as a whole contract and
    // finds the Origin satisfiable (FitsOriginOutlives); the same fit of each selected input, collected at its source as the call's
    // judgment is, records the value as the Origin's bound. A comparison that holds by relations over regions, the call's own among them (OpenOccurrence), leaves
    // them as rows of the body, formed before the call fixes its regions (FormComparisonRows).
    private void CollectFitBounds(ReadOnlySpan<BoundArgumentOperation> operations, int argumentCount)
    {
        var rows = this.comparisonRows.Count;
        this.collectingFits = true;
        try
        {
            for (var i = 0; i <= argumentCount; i++)
            {
                if (operations[i] is { Source: { } at, AdaptedType: { } adapted, ParameterType: { } parameter } && adapted.CarriesOrigin)
                {
                    // SPEC 10.1, 10.3, 15.6.1: applicability fitted the structural part alone (FitsStructuralPartAt); a Function Type
                    // position's whole contract and its implementation's own well-formedness are judged here, after selection, at the
                    // argument (DECISIONS R4-M155, landing review B1).
                    var walk = new RelationWalk(this, this, at, OriginPart.Structural) { Rows = this.comparisonRows };
                    if (!walk.Fits(adapted, parameter))
                    {
                        _ = this.FailMismatch(at, at, adapted, parameter, walk.Failure);
                    }
                }
            }
        }
        finally
        {
            this.collectingFits = false;
        }

        this.FormComparisonRows(rows);
    }

    // SPEC 15.3.3, 15.6.1, 15.6.4 step 3: the declared relations of a selected call, or of a value call's named callee (ValueCalls),
    // as rows of the body (FormBodyRelation), which A5 judges: each substituted clause of the callee's at the first input whose parameter
    // names its longer Origin and a constructor's owner Type's clauses (FormOwnClauses).
    // `operations` holds the arguments' and, last, the receiver's; `substitution`, the call's, of the callee's Origin binder (OriginBinder);
    // `solved` is the call's solve, whose published Marked fact a clause over a marked variable reads (OweOverMarks).
    private void FormCallClauses(InvocationKoto call, FunctionKoto selected, in FnSig signature, ReadOnlySpan<BoundArgumentOperation> operations, in CallSubstitution substitution, OriginInference? solved)
    {
        var argumentCount = operations.Length - 1;
        if (this.OwedClauses(substitution.Binder, call) is { } declaration)
        {
            for (var i = 0; i < declaration.Relations.Length; i++)
            {
                // SPEC 15.6.1: a substituted clause is located at the first input whose parameter names its longer Origin.
                var relation = declaration.Relations[i];
                var at = this.ClauseInput(selected, signature, operations, argumentCount, relation.Longer) ?? call;
                foreach (var row in new RelationImages(this, substitution, declaration.Relations.Slice(i, 1), call, default))
                {
                    this.OweOverMarks(solved, relation.Longer, relation.Shorter, new(BindingObligationKind.OriginOutlives, at, BindingDeadline.BodyOrigins, null, row.Longer, row.Shorter, Equality: row.Equality, Clause: row.Syntax) { Cases = Required(row.Cases), OfSignature = true });
                }
            }
        }

        // SPEC 15.3.3, 15.6.4 step 3 (J2, PLAN G936): a constructor proves nothing of its owner Type's clauses, which are premises
        // inside the Type and obligations of each use, and it carries no result premises (CarriesResultPremises).
        if (selected.IsConstructor && substitution.Declaring is { } declaringType)
        {
            this.FormOwnClauses(declaringType, call, stated: false); // its body assumes them
        }
    }

    // SPEC 15.3.6, 15.6.4 step 3, 23.1.2 (BU-241 as R7-M617 amends it): a selected call's check `row` (its ends at the call) over the
    // callee's `longer` and `shorter` (null: an end no pattern names), where its solve `solved` may have marked a variable they read:
    // FormCallClauses' clauses and RequireInputPremises' premises. Read by no mark, it is owed as it is (at OwedShorter). Over a mark it reads no stand-in:
    // each end reads what stands in its place (OriginInference.Ends: the fixed partners of the marked variable's equality class, any of
    // which a valid call's solution equals), and the check is owed at the strongest of them (DropImplied), each pair but one that holds
    // whatever the regions (Implies). No mark covers it: a check that fails whatever becomes of the equality is a failure of its own
    // (SPEC 23.1.2). A meet at the longer end is read operand by operand (LongerEnds); at the shorter end, which is never split (SPEC
    // 15.3.6), or in an equality, whole at its image (Ends).
    // What a callee may store by such a relation rests on the equality that failed, so none is a source: the check is only stated
    // (BindingObligation.Stated), and a supply (SupplyOnly), no check, is left out.
    private void OweOverMarks(OriginInference? solved, BoundOrigin? longer, BoundOrigin? shorter, in BindingObligation row)
    {
        if (solved is null || !((longer is not null && solved.ReadsMarked(longer)) || (shorter is not null && solved.ReadsMarked(shorter))))
        {
            // One that holds as declared is no check and no bound: the callee may only store by it (HoldsAsDeclared; SPEC 15.3.6, 15.8.2).
            this.FormBodyRelation(HoldsAsDeclared(longer, shorter, row.Equality) ? row with { SupplyOnly = true }
                : row.Equality || row.SupplyOnly ? row : row with { Shorter = this.OwedShorter(row.Longer!, row.Shorter!) });
            return;
        }

        if (row.SupplyOnly)
        {
            return;
        }

        var (longers, shorters) = (this.markedLongers, this.markedShorters);
        solved.Ends(shorter, row.Shorter!, shorters);
        if (row.Equality)
        {
            solved.Ends(longer, row.Longer!, longers);
        }
        else
        {
            solved.LongerEnds(longer, row.Longer!, longers);
            DropImplied(longers, static (kept, dropped) => HeldAlone(dropped, kept)); // `kept outlives s` gives it for any longer end.
            DropImplied(shorters, static (kept, dropped) => HeldAlone(kept, dropped)); // `l outlives kept` gives it for any shorter one.
        }

        for (var l = 0; l < longers.Count; l++)
        {
            foreach (var other in shorters)
            {
                // An equality is owed once a pair: `a == b` and `b == a` are one row.
                if (!Implies(longers[l], other, row.Equality) && !(row.Equality && longers.IndexOf(other) is >= 0 and var k && k < l && shorters.Contains(longers[l])))
                {
                    this.FormBodyRelation(row with { Longer = longers[l], Shorter = other, Stated = true });
                }
            }
        }
    }

    // SPEC 15.3.6 ("each relation that names a region still bounds that region's own candidate and must hold"; J2): the shorter end at which a selected call's check
    // `longer outlives shorter` is owed: where `shorter` is a waited variable's solution `(E and region)` (RecordOpening) and E holds a region that is an operand of
    // `longer`, which would prove the check by itself, the variable's own region; else `shorter`.
    private BoundOrigin OwedShorter(BoundOrigin longer, BoundOrigin shorter)
    {
        if (this.Region(shorter)?.Solved is { } region)
        {
            for (var i = 0; i < AtomCount(longer); i++)
            {
                if (AtomAt(longer, i) is var atom && IsLocalRegion(atom) && HoldsOrigin(shorter, atom))
                {
                    return region;
                }
            }
        }

        return shorter;
    }

    // The receiver (index == argumentCount) or argument whose adapted Type is fitted to its completed parameter Type, a selected input's
    // located limits (JudgeSelectedInput) recorded beside it.
    private void JudgeCallFit(Koto call, FunctionKoto selected, in FnSig signature, ReadOnlySpan<BoundArgumentOperation> operations, int argumentCount, int index)
    {
        var operation = operations[index];
        if (operation is { Source: { } source, ParameterType: not null })
        {
            this.JudgeSelectedInput(source, operation.Kind, operation.SourceType, operation.AdaptedType);
        }

        if (operation is not { Source: { } at, AdaptedType: { } written, ParameterType: { } parameter })
        {
            return;
        }

        // SPEC 15.6.1 (DECISIONS R7-M236): the fit is walked once, comparing no Origin binding (Everywhere), and its rows are read from
        // the walk's parts and positions (FormCallFitRows). A call's fit is judged at the call, in no comparison. The selected input's
        // structural fit held at applicability (FitsStructuralPartAt: a Never argument by SPEC 3.8's root rule, NeverFits, which relates
        // nothing), so a failure here (a Shape end or FitOuterOrigins' Mismatch) is a broken contract, never a silent loss of rows.
        // SPEC 8.2.3 (PLAN G2357): whether the fit relates an Origin is read on the root the walk relates, as its intake formed it (Form),
        // so a parameter written through a projection that an identity premise makes an Origin-carrying Type forms its rows. A row's
        // destination is the parameter Type as the call completed it (CallFit).
        var (parts, positions) = (this.relationParts, this.relationPositions);
        var (start, positionStart) = (parts.Count, positions.Count);
        var walk = new RelationWalk(this, this, at, this.comparisonFacts, parts, positions, OriginPart.Everywhere);
        var (adapted, expected) = walk.Form(written, parameter, default);
        if (!adapted.RelatesOrigin || !expected.RelatesOrigin)
        {
            return;
        }

        var pattern = operation.ParameterIndex >= 0 && operation.ParameterIndex < selected.Parameters.Count ? this.ParameterOf(signature, operation.ParameterIndex) : null;
        var context = new CallFit(call, selected, signature, operations, argumentCount, at, parameter);
        if (!NeverFits(adapted) && !walk.Fits(adapted, expected))
        {
            this.Record(at, BindingRequirement.Internal, []);
        }
        else if (parts.Count > start)
        {
            this.FormCallFitRows(start, pattern, null, false, context);
        }

        parts.RemoveRange(start, parts.Count - start);
        positions.RemoveRange(positionStart, positions.Count - positionStart);
    }

    // SPEC 15.6.1: the rows of a selected call's fit, read from its walk's parts per path, as W6's walk of each path formed them: part
    // `index` and its own parts, with each Origin position as a row (CallFitRow), in the walk's order (the outer borrow layer, the
    // Semantics target, then slots and Type arguments). `pattern` follows the uninstantiated parameter while it has the part's
    // structure, none below a contravariant step, so that a fresh Origin's equality can be related to the input that fixed it; `slot` is
    // the callee's Type parameter whose solution holds the part, so that an equality with that solution is related to the input that
    // fixed it. A repeat (RelationPart.Same) reads its first meeting's parts again under this path; the obligations' set takes a
    // repeated row once. A Function part is a whole contract, compared during applicability (SPEC 10.7), and a pair identity discharges
    // has no part. An `==` names its ends in W6's order (FixedBy reads the shorter end): the relation's pair's (Oriented) at a
    // contravariant part, and below it, where `swapped`, at the invariant parts it reaches; the walk names the fit's actual side's end
    // first there. One TermWalkWork step per part read, re-reads included.
    private void FormCallFitRows(int index, BoundType? pattern, BoundType? slot, bool swapped, in CallFit context)
    {
        var part = this.relationParts[index];
        if (part.Same != 0)
        {
            this.FormCallFitRows(part.Same - 1, pattern, slot, swapped, context);
            return;
        }

        if (part.Actual.Kind == BoundTypeKind.Function)
        {
            return;
        }

        this.termWalks++;
        if (pattern is { Kind: BoundTypeKind.Parameter, Symbol: { } parameter } && ContainerSlot(context.Selected, parameter) >= 0)
        {
            slot = pattern;
        }

        if (pattern is not null && (pattern.Kind != part.Actual.Kind || pattern.Components.Count != part.Actual.Components.Count || pattern.OriginArguments.Count != part.Actual.OriginArguments.Count))
        {
            pattern = null;
        }

        swapped = part.Variance == OriginVariance.Invariant ? swapped : part.Variance == OriginVariance.Contravariant;
        var patternParts = pattern is null ? (TypeParts?)null : this.PartsOf(pattern);
        for (var p = part.PositionStart; p < part.PositionEnd; p++)
        {
            var position = this.relationPositions[p];
            var (longer, shorter) = position.Equality && swapped ? (position.Shorter, position.Longer) : (position.Longer, position.Shorter);
            var variable = pattern is null ? null : position.Index < 0 ? this.OuterOrigin(pattern) : patternParts!.Value.Origins[position.Index];
            this.FormBodyRelation(this.CallFitRow(context, longer, shorter, position.Equality, variable, slot) with { Cases = new(position.Condition) });
        }

        // The parts follow the components in order, each naming its own (RelationPart.Component); a step is contravariant where
        // neither end is invariant and the variance turns.
        for (var child = index + 1; child < part.End; child = this.relationParts[child].End)
        {
            var next = this.relationParts[child];
            var turns = part.Variance != OriginVariance.Invariant && next.Variance != OriginVariance.Invariant && next.Variance != part.Variance;
            this.FormCallFitRows(child, turns ? null : patternParts?.Types[next.Component], slot, swapped, context);
        }
    }

    // SPEC 15.6.1, 15.6.5 (R7-O1 b1a): the row of a selected call's fit relation `longer outlives shorter` (`==` when `equality`) at the
    // fitted input, its destination the completed parameter Type (CallFit), which FormBodyRelation forms and A5 judges; an `==` whose
    // fresh Origin `variable` (the parameter pattern's Origin there; EqualitySource) or else Type slot `slot` (SlotEqualitySource)
    // another input fixed carries that input (FixedBy; SPEC 15.6.1, Location; SPEC 10.8: the first invariant binding of a slot is its
    // solution); a `variable` that a clause made `static` carries that clause, its region's (CalleeRegion, LocalRegion.StaticClause; SPEC 15.3.6,
    // 23.1, the owner's O-835 (A)). The row is a fit's: neither Clause nor WellFormed (BindingObligation).
    private BindingObligation CallFitRow(in CallFit context, BoundOrigin longer, BoundOrigin shorter, bool equality, BoundOrigin? variable, BoundType? slot)
    {
        Koto? fixedBy = null;
        var value = IsCallRegion(shorter) ? this.Region(shorter)?.Value ?? shorter : shorter; // The input that fixed the variable names its value (FixedBySeveral).
        if (variable is not null && this.CalleeRegion(context.Call, context.Selected, variable) is { } region && this.Region(region)?.StaticClause is { } clause)
        {
            fixedBy = clause;
        }
        else if (equality && variable is not null)
        {
            fixedBy = this.EqualitySource(context, variable, value);
        }
        else if (equality && slot is not null)
        {
            fixedBy = this.SlotEqualitySource(context, slot, value);
        }

        return new(BindingObligationKind.OriginOutlives, context.At, BindingDeadline.BodyOrigins, context.Parameter, longer, shorter, Equality: equality, FixedBy: fixedBy);
    }

    // The input, other than the failing one, whose parameter names the callee's Origin `variable` and whose adapted Type carries the
    // value that solved it: the input whose equality fixed that fresh Origin. Receiver first, then the arguments in source order.
    private Koto? EqualitySource(in CallFit context, BoundOrigin variable, BoundOrigin value)
    {
        if (variable.Kind is not (OriginKind.Input or OriginKind.Parameter) || !ReferenceEquals(variable.Binder, context.Selected))
        {
            return null;
        }

        for (var n = 0; n <= context.ArgumentCount; n++)
        {
            var i = n == 0 ? context.ArgumentCount : n - 1;
            var operation = context.Operations[i];
            if (operation is { Source: { } source, AdaptedType: { } adapted } && !ReferenceEquals(source, context.At) &&
                operation.ParameterIndex >= 0 && operation.ParameterIndex < context.Selected.Parameters.Count &&
                this.ParameterOf(context.Signature, operation.ParameterIndex) is { } pattern && this.MentionsOrigin(pattern, variable) && this.MentionsOrigin(adapted, value))
            {
                return source;
            }
        }

        return null;
    }

    // The first input, receiver first, whose parameter Type names `origin`.
    private Koto? ClauseInput(FunctionKoto selected, in FnSig signature, ReadOnlySpan<BoundArgumentOperation> operations, int argumentCount, BoundOrigin origin)
    {
        for (var n = 0; n <= argumentCount; n++)
        {
            var operation = operations[n == 0 ? argumentCount : n - 1];
            if (operation is { Source: { } source, ParameterIndex: >= 0 } && operation.ParameterIndex < selected.Parameters.Count &&
                this.ParameterOf(signature, operation.ParameterIndex) is { } pattern && this.MentionsOrigin(pattern, origin))
            {
                return source;
            }
        }

        return null;
    }

    // One fit of a selected call: the call, the callee and its view, its operations, the value and the completed parameter Type.
    private readonly ref struct CallFit(Koto call, FunctionKoto selected, FnSig signature, ReadOnlySpan<BoundArgumentOperation> operations, int argumentCount, Koto at, BoundType parameter)
    {
        internal Koto Call { get; } = call;

        internal FunctionKoto Selected { get; } = selected;

        internal FnSig Signature { get; } = signature;

        internal ReadOnlySpan<BoundArgumentOperation> Operations { get; } = operations;

        internal int ArgumentCount { get; } = argumentCount;

        internal Koto At { get; } = at;

        internal BoundType Parameter { get; } = parameter;
    }
}
