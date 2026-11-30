// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Call relations (SPEC 15.6.1, 15.6.5, 10.1): the Origin relations of a selected call, formed after selection at their own sources
// (the receiver's and each argument's fit to its completed parameter Type, CallFitRow, then each substituted clause and a Within row,
// FormCallClauses) as rows of the body, which A5 judges (FormBodyRelation; R7-O1: Binding judges no call position and records none), a
// fit's `==` with the input that fixed its equality (FixedBy); and the bounds its fits give omitted Origins (CollectFitBounds). Its input
// fits and its substituted clauses that relate an input raw layer's Origin to another form the call's raw fits (rawFits; G147 ruling 75).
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
    // selected candidate's solution holds its Origins and each argument's root row (F1, R4-M164), and the receiver is Evidence.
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
            this.JudgeCallFit(selected, solution.Signature, operations, argumentCount, argumentCount);
        }

        for (var i = 0; i < argumentCount; i++)
        {
            this.JudgeCallFit(selected, solution.Signature, operations, argumentCount, i);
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
                this.RequireInputPremises(at, pattern!, parameter, adapted, i < argumentCount ? solution.Rows[i].Contribution : Contribution.Evidence, solved);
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
            this.RequireInputPremises(call, solution.Pattern(argument.Parameter.Type!)!, argument.ParameterType, null, Contribution.Signature, solved);
        }

        this.FormCallClauses(call, selected, solution.Signature, operations, solution.Origins, solution.Inputs, solution.DeclaringType, solved);
        this.CollectFitBounds(operations, argumentCount);
    }

    // J2 (PLAN G936): the selected candidate's openings become the region graph's records (RecordOpening), before its fits and
    // clauses are judged; only a candidate with a position without evidence opened anything (HasWaitingPosition, the gate
    // SlotSolution.OpenWaited reads).
    private void RecordOpenings(Koto call, in SlotSolution solution)
    {
        if (this.HasWaitingPosition(solution) && solution.Kept is [{ } inference])
        {
            foreach (var (region, bound) in inference.Opened)
            {
                this.RecordOpening(region, bound, call);
            }
        }
    }

    // SPEC 15.4.4, 10.7: the bounds that a selected call's fits give the Origins omitted in open initializers at the Function Type
    // positions that CollectCallRelations leaves to applicability. Applicability compares such a position as a whole contract and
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
    // names its longer Origin, with the raw fit it summarizes, a constructor's owner Type's clauses (RequireResultClause) and a Within row.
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
                this.FormBodyRelation(new(BindingObligationKind.OriginOutlives, at, BindingDeadline.BodyOrigins, null, longer, shorter, Equality: relation.Equality, Clause: relation.Syntax));

                // G147 ruling 75 Q-B: a clause letting another Origin outlive (or equal) an input raw layer's Origin summarizes a fit the
                // callee may make into that layer, so the call forms that raw fit (the second source of rawFits, by its one entry rule).
                if (this.InputRawLayerStates(selected, signature, relation.Shorter) || (relation.Equality && this.InputRawLayerStates(selected, signature, relation.Longer)))
                {
                    this.AddRawFit(this.rawFits, shorter, longer, relation.Equality);
                }
            }
        }

        // SPEC 15.3.3, 15.6.4 step 3 (J2, PLAN G936): a constructor proves nothing of its owner Type's clauses, which are premises
        // inside the Type and obligations of each use, and it carries no result premises (CarriesResultPremises). Its result is the
        // construction Type, whose declared relations go to the result's clause judge (RequireResultClause): a row of the call over a
        // region of the construction, the formation proof's otherwise.
        if (selected.IsConstructor && declaringType is { Symbol: { } owner } &&
            this.originDeclarations.TryGetValue(owner.Declaration, out var ownerDeclaration) && ownerDeclaration.Completed)
        {
            foreach (var relation in ownerDeclaration.Relations)
            {
                var longer = this.SubstituteStoredOrigin(relation.Longer, owner.Declaration, (BoundOrigin[])declaringType.OriginArguments);
                var shorter = this.SubstituteStoredOrigin(relation.Shorter, owner.Declaration, (BoundOrigin[])declaringType.OriginArguments);
                this.RequireResultClause(call, longer, shorter, relation.Equality, relation.Syntax);
            }
        }

        if (this.StatedWithin(selected, operations, out var storage) is { } within && selected.BoundSymbol!.Type?.Origin is { } result)
        {
            // SPEC 5.6, 5.7 (D14): the result of an operation whose catalog row names Within lies within the Origin its argument states.
            var bound = this.SubstituteClauseOrigin(result, selected, origins, inputs, declaringType);
            this.FormBodyRelation(new(BindingObligationKind.OriginOutlives, storage, BindingDeadline.BodyOrigins, null, within, bound));
        }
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
    // waiting for P42, and the bare Reborrow rule's Shortened Reborrow is recorded beside it, its fit judged.
    // An implicit exclusive Borrow (a receiver's, SPEC 7.3) of a `during self` layer's Place or an enclosing one is the allowlist's
    // Origin relation problem (JudgeHolderPlace; SPEC 5.7, DECISIONS R4-M110), which leaves the input Resolved and its fit judged.
    private void JudgeCallFit(FunctionKoto selected, in FnSig signature, ReadOnlySpan<BoundArgumentOperation> operations, int argumentCount, int index)
    {
        var operation = operations[index];
        if (operation is { Source: { } source, ParameterType: { } mode })
        {
            if (this.JudgeSelectedInput(source, operation.Kind, mode.Semantics, operation.SourceType, operation.AdaptedType))
            {
                return;
            }

            if (operation.Kind == ArgumentOperationKind.Borrow && IsExclusive(mode.Semantics))
            {
                this.JudgeHolderPlace(source, null, source);
            }
        }

        if (operation is not { Source: { } at, AdaptedType: { } adapted, ParameterType: { } parameter } ||
            ((!adapted.RelatesOrigin || !parameter.RelatesOrigin) && !adapted.CarriesRawOrigin && !parameter.CarriesRawOrigin))
        {
            return;
        }

        var pattern = operation.ParameterIndex >= 0 && operation.ParameterIndex < selected.Parameters.Count ? this.ParameterOf(signature, operation.ParameterIndex) : null;
        var context = new CallFit(selected, signature, operations, argumentCount, at, parameter);
        this.CollectCallRelations(adapted, parameter, pattern, false, context, null);
    }

    // SPEC 15.6.1: the Origin positions of a fit, in the order of the outer borrow layer, the Semantics target, then slots and Type
    // arguments, each with the variance of the relation table; `pattern` follows the uninstantiated parameter while it has the same
    // structure, so that a fresh Origin's equality can be related to the input that fixed it; `slot` is the callee's Type parameter
    // whose solution holds the positions below it, so that an equality with that solution is related to the input that fixed it.
    private void CollectCallRelations(BoundType actual, BoundType expected, BoundType? pattern, bool invariant, in CallFit context, BoundType? slot)
    {
        if (actual.Kind == BoundTypeKind.Function || actual.Components.Count != expected.Components.Count || actual.OriginArguments.Count != expected.OriginArguments.Count)
        {
            return; // SPEC 10.7: a Function Type is a whole contract, compared during applicability.
        }

        if (ReferenceEquals(actual, expected))
        {
            // An interned Type is a DAG (DECISIONS BU-19): one part relates each of its Origins to itself, which forms no row
            // (FormBodyRelation), so a shared part is never walked again along each of its paths (PLAN G1115).
            return;
        }

        this.termWalks++;
        if (pattern is { Kind: BoundTypeKind.Parameter, Symbol: { } parameter } && ContainerSlot(context.Selected, parameter) >= 0)
        {
            slot = pattern;
        }

        if (pattern is not null && (pattern.Kind != actual.Kind || pattern.Components.Count != actual.Components.Count || pattern.OriginArguments.Count != actual.OriginArguments.Count))
        {
            pattern = null;
        }

        // A call's fit is judged at the call, in no comparison (default); it places the argument, so it forms its raw fits (rawFits).
        if (this.FitOuterOrigins(actual, expected, context.At, context.At, default, this.rawFits, invariant) is (OuterOriginFit.Relation, var longer, var shorter))
        {
            // SPEC 8.1.2, 15.6.5: a pair layer's slot, `o` included, exists only in its binder's borrow cases.
            var variable = pattern is null ? null : this.OuterOrigin(pattern);
            var condition = SlotCondition(actual, this, context.At, default);
            this.FormBodyRelation(this.CallFitRow(context, longer, shorter, invariant, variable, slot) with { Condition = condition });
        }

        var exclusive = IsInvariantLayer(actual, this, context.At, default);
        for (var i = 0; i < actual.Components.Count && actual.Kind is BoundTypeKind.Semantics or BoundTypeKind.SemanticsApplication; i++)
        {
            this.CollectCallRelations(actual.Components[i], expected.Components[i], pattern?.Components[i], invariant || exclusive, context, slot);
        }

        var (actualParts, expectedParts) = (this.PartsOf(actual), this.PartsOf(expected));
        var patternParts = pattern is null ? (TypeParts?)null : this.PartsOf(pattern);
        for (var i = 0; i < actualParts.Origins.Count; i++)
        {
            var variance = this.OriginArgumentVariance(actual, i, this);
            var both = invariant || variance is OriginVariance.Invariant or OriginVariance.Unused;
            if (both || variance == OriginVariance.Covariant)
            {
                this.FormBodyRelation(this.CallFitRow(context, actualParts.Origins[i], expectedParts.Origins[i], both, patternParts?.Origins[i], slot));
            }
            else
            {
                this.FormBodyRelation(this.CallFitRow(context, expectedParts.Origins[i], actualParts.Origins[i], equality: false, patternParts?.Origins[i], slot));
            }
        }

        for (var i = 0; i < actualParts.Types.Count && actual.Kind != BoundTypeKind.Semantics; i++)
        {
            var part = patternParts?.Types[i];
            if (i >= actual.Components.Count || (actual.Kind == BoundTypeKind.Constructed && actual.Symbol?.Schema is { } schema && i < schema.GenericSlots.Count))
            {
                var variance = this.PartVariance(actual, i, this);
                if (invariant || variance is OriginVariance.Invariant or OriginVariance.Unused)
                {
                    this.CollectCallRelations(actualParts.Types[i], expectedParts.Types[i], part, true, context, slot);
                }
                else if (variance == OriginVariance.Covariant)
                {
                    this.CollectCallRelations(actualParts.Types[i], expectedParts.Types[i], part, false, context, slot);
                }
                else
                {
                    this.CollectCallRelations(expectedParts.Types[i], actualParts.Types[i], null, false, context, slot);
                }

                continue;
            }

            this.CollectCallRelations(actualParts.Types[i], expectedParts.Types[i], part, invariant, context, slot);
        }
    }

    // SPEC 15.6.1, 15.6.5 (R7-O1 b1a): the row of a selected call's fit relation `longer outlives shorter` (`==` when `equality`) at the
    // fitted input, its destination the completed parameter Type (CallFit), which FormBodyRelation forms and A5 judges; an `==` whose
    // fresh Origin `variable` (the parameter pattern's Origin there; EqualitySource) or else Type slot `slot` (SlotEqualitySource)
    // another input fixed carries that input (FixedBy; SPEC 15.6.1, Location; SPEC 10.8: the first invariant binding of a slot is its
    // solution). The row is a fit's: neither Clause nor WellFormed (BindingObligation).
    private BindingObligation CallFitRow(in CallFit context, BoundOrigin longer, BoundOrigin shorter, bool equality, BoundOrigin? variable, BoundType? slot)
    {
        Koto? fixedBy = null;
        if (equality && variable is not null)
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

    // Whether a raw layer of one of the callee's parameter Types states `origin` (a meet's operand included): a test of their Origin
    // summaries' RawNodes.
    private bool InputRawLayerStates(FunctionKoto selected, in FnSig signature, BoundOrigin origin)
    {
        for (var i = 0; i < selected.Parameters.Count; i++)
        {
            if (this.ParameterOf(signature, i) is { } type && Array.IndexOf(this.SummaryOf(type).RawNodes, origin) >= 0)
            {
                return true;
            }
        }

        return false;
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

    // One fit of a selected call: the callee and its view, its operations, the value and the completed parameter Type.
    private readonly ref struct CallFit(FunctionKoto selected, FnSig signature, ReadOnlySpan<BoundArgumentOperation> operations, int argumentCount, Koto at, BoundType parameter)
    {
        internal FunctionKoto Selected { get; } = selected;

        internal FnSig Signature { get; } = signature;

        internal ReadOnlySpan<BoundArgumentOperation> Operations { get; } = operations;

        internal int ArgumentCount { get; } = argumentCount;

        internal Koto At { get; } = at;

        internal BoundType Parameter { get; } = parameter;
    }
}
