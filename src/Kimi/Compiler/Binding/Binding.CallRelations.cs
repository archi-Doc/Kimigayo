// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Call relations (SPEC 15.6.1, 15.6.5, 10.1): the Origin relations of a selected call, formed after selection at their own sources
// (the receiver's and each argument's fit to its completed parameter Type, CallFitRow, then each substituted clause,
// FormCallClauses) as rows of the body, which A5 judges (FormBodyRelation; R7-O1: Binding judges no call position and records none), each
// relation the call states over its variables, written or published by a Type, through one decision (CallRelationRow, SPEC 15.3.6), a
// fit's `==` with the input that fixed its equality, or a fit with the clause that made its Origin `static` (FixedBy); and the bounds its
// fits give omitted Origins (CollectFitBounds).
// Files: this one; .Records.cs (the Origin records).
public sealed partial class Binding
{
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
            this.JudgeCallFit(call, selected, solution.Signature, operations, argumentCount, argumentCount);
        }

        for (var i = 0; i < argumentCount; i++)
        {
            this.JudgeCallFit(call, selected, solution.Signature, operations, argumentCount, i);
        }

        for (var i = 0; i < operations.Length; i++)
        {
            var childStart = 0;
            var childEnd = 0;
            if (i < argumentCount)
            {
                this.ChildGroup(solution, i, out childStart, out childEnd);
            }

            // R4 (DECISIONS BU-104): an argument whose root has child rows is judged by them, whether or not its operation adapted it.
            if (childStart == childEnd && operations[i] is { Source: { } at, AdaptedType: { } adapted, ParameterType: { } parameter })
            {
                // The parameter's pattern as the candidate reads it, the receiver's too (DECISIONS BU-99).
                var pattern = i < argumentCount ? solution.Rows[i].Pattern : solution.Pattern(this.ParameterOf(solution.Signature, receiver.ParameterIndex)!);
                this.RequireInputPremises(at, pattern!, solution.Pairs, parameter, adapted, i < argumentCount ? this.OwnContribution(at) : Contribution.Evidence, solved);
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

                this.JudgePositionRows(whole, root, solution, solved);
            }
        }

        foreach (var argument in defaults)
        {
            this.RequireInputPremises(call, solution.Pattern(argument.Parameter.Type!)!, solution.Pairs, argument.ParameterType, null, Contribution.Signature, solved);
        }

        this.RequireWhereTypes(call, selected, solution.Pairs, solution.Scope, solved);
        this.FormCallClauses(call, selected, solution.Signature, operations, solution.Origins, solution.Inputs, solution.DeclaringType, solved);
        this.CollectFitBounds(operations, argumentCount);
    }

    // J2 (PLAN G936, G1801 (13), G2808): the selected candidate's openings, or a Case construction's (BindEnumConstruction; its one solve,
    // SolveCallOrigins) (OriginInference.Opened: a waited or case-limited variable's and a Type slot's) and the clauses that made its
    // variables `static` (Statics: LocalRegion.StaticClause) become the region graph's records (RecordOpening), before its fits and
    // clauses are judged; a candidate that opened
    // nothing has none (its state is rented clean). An opened variable whose typed bounds are all case limits has no E and no opening
    // (Folded: they are left to its region), so that region is marked here (LocalRegion.Unevidenced; an opening beside E clears the mark):
    // the bounds recorded on it are the same as a region's whose arguments all waited.
    private void RecordOpenings(Koto call, in SlotSolution solution)
    {
        if (solution.Kept is [{ } inference])
        {
            foreach (var variable in inference.OpensRegion)
            {
                this.WrittenRegion(this.CallRegion(call, variable)).Unevidenced = inference.Folded.Contains(variable);
            }

            foreach (var (region, bound, condition) in inference.Opened)
            {
                this.RecordOpening(region, bound, condition, call);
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
    }

    // SPEC 15.4.4, 10.7: the bounds that a selected call's fits give the Origins omitted in open initializers at the Function Type
    // positions that a call's fit (FormCallFitRows) leaves to applicability. Applicability compares such a position as a whole contract and
    // finds the Origin satisfiable (FitsOriginOutlives); the same fit of each selected input, collected at its source as the call's
    // judgment is, records the value as the Origin's bound.
    private void CollectFitBounds(ReadOnlySpan<BoundArgumentOperation> operations, int argumentCount)
    {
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
                    var walk = new RelationWalk(this, this, at, OriginPart.Structural);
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
    }

    // SPEC 15.3.3, 15.6.1, 15.6.4 step 3: the declared relations of a selected call, or of a value call's named callee (ValueCalls),
    // as rows of the body (FormBodyRelation), which A5 judges: each substituted clause of the callee's at the first input whose parameter
    // names its longer Origin and a constructor's owner Type's clauses (FormOwnClauses).
    // `operations` holds the arguments' and, last, the receiver's; `solved` is the call's solve, whose published Marked fact a clause over
    // a marked variable rests on (rule W, SPEC 23.1.2).
    private void FormCallClauses(InvocationKoto call, FunctionKoto selected, in FnSig signature, ReadOnlySpan<BoundArgumentOperation> operations, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, BoundType? declaringType, OriginInference? solved)
    {
        var argumentCount = operations.Length - 1;
        var binder = OriginBinder(selected);
        if (this.originDeclarations.TryGetValue(binder, out var declaration))
        {
            foreach (var relation in declaration.Relations)
            {
                if (solved is not null && (solved.ReadsMarked(relation.Longer) || solved.ReadsMarked(relation.Shorter)))
                {
                    continue;
                }

                // SPEC 15.6.1: a substituted clause is located at the first input whose parameter names its longer Origin.
                var at = this.ClauseInput(selected, signature, operations, argumentCount, relation.Longer) ?? call;
                var longer = this.SubstituteClauseOrigin(relation.Longer, selected, origins, inputs, declaringType);
                var shorter = this.SubstituteClauseOrigin(relation.Shorter, selected, origins, inputs, declaringType);
                this.FormBodyRelation(this.CallRelationRow(new(BindingObligationKind.OriginOutlives, at, BindingDeadline.BodyOrigins, null, longer, shorter, Equality: relation.Equality, Clause: relation.Syntax), relation.Longer, relation.Shorter, solved));
            }
        }

        // SPEC 15.3.3, 15.6.4 step 3 (J2, PLAN G936): a constructor proves nothing of its owner Type's clauses, which are premises
        // inside the Type and obligations of each use, and it carries no result premises (CarriesResultPremises).
        if (selected.IsConstructor && declaringType is not null)
        {
            this.FormOwnClauses(declaringType, call);
        }
    }

    // SPEC 15.3.6, 15.6.4 step 3 (PLAN G2090): the one decision of the row of a relation that a selected call states over its variables, `row`
    // in the use's terms, whoever states it and whichever sink forms the row: the callee's written clause (FormCallClauses), a clause or a
    // borrow layer's relation that a Type of its instantiated inputs, result or where clause publishes (RequireInputPremises, RequireClause,
    // RequireCallPremise). `variable` and `other`: the row's longer and shorter ends in the callee's terms, none where the statement has
    // none (a slot's solution); `solved`: the call's kept solve, none where the call solves no Origin. Where the relation puts a variable of
    // the solve above a region of the call still forming, and that variable takes part in the other's candidate in no case (the one answer,
    // CallTakingCases, published as OriginInference.Untaken, read here and never asked again), the variable's value would bound that region.
    // So the relation is two rows: one that this forms, the variable's value above its own region of the call (LocalRegion.NoPart), and the
    // returned one, which names that region, so the other variable leaves it out (TakesNoPart, ReachedRegion) and the relation is still
    // judged. Everywhere else, also where the variable's value names a region of the call (it still waits) or the variable takes part in
    // some case (the case limits' answer, OpenedLimit), it returns `row`. One region per variable, whichever statement forms it first.
    // The plain row still bounds the other's candidate, a valid program refused, in two cases that this rule does not reach (PLAN G2090): the
    // variable has no evidence, or `.None` alone, so its value is that region itself; and a value call whose argument is a `let` whose value
    // came from another `let` without a candidate.
    private BindingObligation CallRelationRow(in BindingObligation row, BoundOrigin? variable, BoundOrigin? other, OriginInference? solved)
    {
        if (row.Equality || variable is null || other is null || solved is null || !solved.IsVariable(variable) || !NamesRegionOf(row.Shorter!, solved.Use) ||
            NamesRegionOf(row.Longer!, solved.Use) || solved.Takes(variable, other))
        {
            return row;
        }

        var region = this.CallRegion(solved.Use, variable);
        this.WrittenRegion(region).NoPart = true;
        this.FormBodyRelation(row with { Shorter = region });
        return row with { Longer = region };
    }

    // SPEC 15.6.4 step 3: an Origin of a callee's declared relation (an accessor's, its binder's) as a call substitutes it: the callee's
    // own Origins and inputs, as many as the call gives, and the declaring Type's stored slots, in one pass (Binding.CallSubstitution).
    private BoundOrigin SubstituteClauseOrigin(
        BoundOrigin origin,
        FunctionKoto selected,
        ReadOnlySpan<BoundOrigin> origins,
        ReadOnlySpan<BoundOrigin> inputs,
        BoundType? declaringType)
        => this.Substitute(origin, SubstitutionOf(OriginBinder(selected), declaringType, default, default, origins, inputs));

    // The receiver (index == argumentCount) or argument whose adapted Type is fitted to its completed parameter Type; a selected input's
    // located limits are judged first (JudgeSelectedInput): a Borrow of a static root fails it, its relations (SPEC 11.8, a fit to static)
    // waiting for P42, and the bare Reborrow rule's Shortened Reborrow and an implicit exclusive Borrow of an owning raw layer's Place
    // (SPEC 5.7 J4) are recorded beside it, its fit judged.
    private void JudgeCallFit(Koto call, FunctionKoto selected, in FnSig signature, ReadOnlySpan<BoundArgumentOperation> operations, int argumentCount, int index)
    {
        var operation = operations[index];
        if (operation is { Source: { } source, ParameterType: { } mode } &&
            this.JudgeSelectedInput(source, operation.Kind, mode.Semantics, operation.SourceType, operation.AdaptedType))
        {
            return;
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
        if ((!adapted.RelatesOrigin || !expected.RelatesOrigin) && !adapted.CarriesRawOrigin && !expected.CarriesRawOrigin)
        {
            return;
        }

        var pattern = operation.ParameterIndex >= 0 && operation.ParameterIndex < selected.Parameters.Count ? this.ParameterOf(signature, operation.ParameterIndex) : null;
        var context = new CallFit(call, selected, signature, operations, argumentCount, at, parameter);
        if (!NeverFits(adapted) && !walk.Fits(adapted, expected))
        {
            this.Fail(at, BindingFailure.Internal);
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
            this.FormBodyRelation(this.CallFitRow(context, longer, shorter, position.Equality, variable, slot) with { Condition = position.Condition });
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
        if (variable is not null && this.CalleeRegion(context.Call, context.Selected, variable) is { } region && this.Region(region)?.StaticClause is { } clause)
        {
            fixedBy = clause;
        }
        else if (equality && variable is not null)
        {
            fixedBy = this.EqualitySource(context, variable, shorter);
        }
        else if (equality && slot is not null)
        {
            fixedBy = this.SlotEqualitySource(context, slot, shorter);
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
