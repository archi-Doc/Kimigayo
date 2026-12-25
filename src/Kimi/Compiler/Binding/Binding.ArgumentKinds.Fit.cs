// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 10.5.3, 10.4 step 1 (PLAN G814; rulings G814-1 O3, G814-7 C3): the class of a waiting callable (an awaited anonymous function
    // or function reference) at a slot of its candidate that no evidence binds, its own F, `ref/F` or `uniq/F` (TryCandidateCore's callable
    // row) or a bare atom of an open Type (the place rule, FitArgumentPart): it keeps its own Function Item or closure Type there, which F
    // binds without erasure, so it is Exact. The one class source of both rows; at a Function Type the callable's fit is an erasure.
    private const ArgumentAdaptation CallableAtSlotClass = ArgumentAdaptation.Exact;

    // SPEC 10.5.1 (G812 rulings 122, 123; ArgFlow ruling 146): the parts awaiting their call (a contextual Case, a named Call, a Case
    // construction) that the last argument fit kept, each with the Type at its position, the components down to it from the argument
    // and its checked verdict's classification there (WaitingPart). The outermost fit (FitArgument) starts it; a part's fit within it
    // (FitArgumentPart) adds to it, and the arms that add a step add it to these too. A value call's run on the split reads it right
    // after the fit (RunFitFails), and a construction's check below its payloads (FitConstructionAt): UnprovenWaiting.
    private readonly List<WaitingPart> waitingParts = new();

    // Where the current fit's waiting parts start: those below are an enclosing fit's, which a query inside it keeps
    // (SuspendJudge sets it, ResumeJudge restores it).
    private int waitingBase;

    // DECISIONS BU-240 (the owner's O-392 (c), G812 rulings 109, 111; temporary, removed with (R)): the components down to the part
    // where the last argument fit failed (FitArgument's Inapplicable): a literal's part at its component (ProbeAggregateArgument)
    // or a join's child position (FitsPosition), below the layer it is borrowed at (FitComposite, FitsPosition), then, below a typed
    // part, the components its structural fit names (FitTyped), below a part awaiting its call, its checked verdict's (FitChecked,
    // CheckedVerdict.Misfit); none where the failure is the argument's own. A value call on the split reads it right after the fit and
    // blames that part's bindings (ArgumentPartFails).
    private ComponentPath argumentMisfit;

    // The component of `type` (an instance of the Case's enum) that payload `i` of Case `found` takes: its slot where the payload's
    // declared Type is the enum's slot, else -1 (the position no component path names: ComponentPath).
    private static int PayloadSlot(BoundType type, BoundEnumCase found, int i)
        => i < found.Payload.Length && HirTables.TypeOf(found.Payload[i]) is { Kind: BoundTypeKind.Parameter, Symbol: { } slot }
            ? ContainerSlot(type.Symbol!.Declaration, slot) : -1;

    // SPEC 10.4 step 1 (PLAN G924, G916): the class of a part checked against its expected Type, by its Materialization there: its one
    // owner temporary of U borrowed at `ref/U`, else Expected-Type fitting by value. The one class source of FitComposite and of an
    // open position's whole literal or join (TryCandidateCore).
    private static ArgumentAdaptation ExpectedTypeClass(BoundType? temporary)
        => temporary is not null ? ArgumentAdaptation.CrossSemanticsBorrow : ArgumentAdaptation.ExpectedTypeFitting;

    // The waiting parts met below a part's position (from `from` on), as the enclosing position sees them: within its component
    // `index`; none (the part's own position, -1) where the part is no component of it.
    private void WaitingWithin(int from, int index)
    {
        for (var i = from; i < this.waitingParts.Count; i++)
        {
            this.waitingParts[i] = this.waitingParts[i] with { Path = index < 0 ? default : this.waitingParts[i].Path.Within(index) };
        }
    }

    // SPEC 10.1 (ArgFlow ruling 146): the first waiting part the current fit kept (from waitingBase) whose selection at its Type is
    // Unproven, its own or a part's below it (CheckedVerdict.Selection): an obligation of the selected candidate there; else null.
    private WaitingPart? UnprovenWaiting()
    {
        for (var i = this.waitingBase; i < this.waitingParts.Count; i++)
        {
            if (this.waitingParts[i].Selection == CallSelection.Unproven)
            {
                return this.waitingParts[i];
            }
        }

        return null;
    }

    // SPEC 3.8 (G812 ruling 116): whether a literal's or a join position's own shape fits its Type; a shape that does not is the
    // position's own failure (ComponentPath.AtShape), as the structural fit's is.
    private bool ShapeFits(bool fits)
    {
        this.argumentMisfit = fits ? this.argumentMisfit : ComponentPath.AtShape;
        return fits;
    }

    // SPEC 10.1, 10.2, 10.5.1: whether an argument part fits a candidate's closed Type at its position, by the part's kind, and the
    // operation that adapts it (unset when it does not fit, but for a literal's range shape). A part that awaits its call as a Call or
    // Case is checked against the Type by its own resolution there, once per distinct Type (FitChecked; PLAN G924 AF-3b), and stays
    // Waiting for the selected candidate's completion, the fit publishing it (waitingParts); an anonymous function (Function) fits by
    // its signature and a function group (Reference) by its own selection there (SelectReferenceAt). An Aggregate or Join fits by its
    // shape and parts; a Literal by its Type (SPEC 12.3), shared-borrowed at ref/T as an owner temporary; a typed part by erasure or the common
    // adaptation, structurally (SPEC 15.6.1). Fitting publishes nothing else. Every site that decides whether an awaiting part fits a
    // closed Type calls this one (FitsPosition, ProbeRangeBoundary, LateType).
    private CandidateApplicability FitArgument(in ArgumentPart part, BoundType type, BindingScope scope, Koto use, out BoundArgumentOperation operation)
    {
        this.waitingParts.RemoveRange(this.waitingBase, this.waitingParts.Count - this.waitingBase);
        return this.FitArgumentPart(part, type, scope, use, out operation);
    }

    // FitArgument within an enclosing fit: a literal's element, a Case's payload, a join's late part.
    private CandidateApplicability FitArgumentPart(in ArgumentPart part, BoundType type, BindingScope scope, Koto use, out BoundArgumentOperation operation)
    {
        var core = Core(part);
        operation = default;
        this.argumentMisfit = default;
        var kind = this.KindOf(core);
        switch (kind)
        {
            case var _ when this.PartFailed(core) && HirTables.State(core.Node!) == BindingState.Invalid:
                // SPEC 23.1.2 (DECISIONS BU-43, U2.1 r2-3, BU-79): a failed argument whose failure is final (Invalid: one that kept its
                // Type, or a nested call the defaults resolved alone whose failure is reported, its own record or one it rests on at any
                // depth, EndAwait) fits every candidate the evidence walk keeps, with the operation its kept Type, if any, takes at the
                // parameter by structure; its record stays its own, and the call rests on it. Rule W at the argument's top. A provisional
                // failure (Unresolved), such as an operator's anonymous function whose omitted header rests on its call, is completed by
                // the call and stays FitTyped's (C19's reason, kept; PLAN G924, ruling 115).
                var erases = BoundTypeOf(core) is { Kind: BoundTypeKind.Closure or BoundTypeKind.FunctionItem } && type.Kind == BoundTypeKind.Function;
                operation = new(part.Node, this.ArgumentTypeAt(core), type, ArgumentOperationKind.Value, erases ? ArgumentAdaptation.Erasure : ArgumentAdaptation.Exact);
                return CandidateApplicability.Applicable;
            case var _ when type.ContainsOpenSlot && this.PlacedAtOpenSlot(core, kind, type, scope):
                // SPEC 10.5.1, 10.8 (Binding.OpenSlots' place rule): a checked part that is not a nested call holds at a bare atom and
                // binds nothing; it is completed after selection. Ranked as an owner value by its form, an awaited callable by
                // CallableAtSlotClass.
                var placed = kind is PartKind.Function or PartKind.Reference ? CallableAtSlotClass : this.CheckedClass(type, ownerResult: true);
                operation = new(part.Node, null, type, ArgumentOperationKind.Value, placed);
                return CandidateApplicability.Applicable;
            case PartKind.Function when this.AwaitsCall(core) && core.Node! is FunctionKoto closure:
                if (!this.ClosureSignatureFits(closure, type))
                {
                    return CandidateApplicability.Inapplicable;
                }

                operation = new(part.Node, null, type, ArgumentOperationKind.Value, ArgumentAdaptation.Erasure);
                return CandidateApplicability.Applicable;
            case PartKind.Reference:
                var selection = type.Kind == BoundTypeKind.Function ? this.SelectReferenceAt(core.Node!, HirTables.Symbol(core.Node!)!, type, scope) : CallSelection.NoneApplicable;
                if (selection != CallSelection.Selected)
                {
                    if (selection == CallSelection.Ambiguous)
                    {
                        this.LeaveChecked(new(core.Node!, type, selection)); // SPEC 10.5.1: the candidate's reason.
                    }

                    return CandidateApplicability.Inapplicable;
                }

                operation = new(part.Node, null, type, ArgumentOperationKind.Value, ArgumentAdaptation.Erasure);
                return CandidateApplicability.Applicable;
            case PartKind.Aggregate or PartKind.Join:
                return this.FitComposite(part.Node!, core.Node!, type, scope, out operation);
            case PartKind.Literal:
                return this.FitLiteral(part.Node!, core.Node!, type, scope, out operation);
            case PartKind.Case or PartKind.Call when this.AwaitsCall(core):
                return this.FitChecked(part.Node!, core.Node!, kind, type, scope, out operation);
            default:
                return this.FitTyped(part, core, type, scope, use, out operation);
        }
    }

    // SPEC 4.3, 4.6.2, 10.5.1, 12.4.3: a Tuple, array or Dictionary literal or a mixed range fits a candidate's Type by its shape and
    // parts, read only: each part as an argument at its position (FitElement), so a nested literal fits a ref/(...) position as a
    // borrowed temporary.
    private CandidateApplicability ProbeAggregateArgument(Koto source, BoundType expected, BindingScope scope)
    {
        source = KotoHelper.UnwrapParentheses(source);
        if (LiteralPartCount(source) is var count and >= 0)
        {
            // SPEC 4.3: a call-argument array literal fits the candidate's owned fixed array of exactly its length, or its owned Array:
            // the shape it constructs there (ConstructsAt, the one array length rule); SPEC 3.8: a Tuple literal a Tuple of its length;
            // SPEC 12.4.3: a Dictionary literal, the remaining form of LiteralPartCount, a Dictionary (ExpectedChild).
            if (!this.ShapeFits(source switch
            {
                ArrayLiteralKoto array => expected.Semantics == SemanticsKind.Owner && this.ConstructsAt(array, expected),
                TupleLiteralKoto tuple => TupleShapeAt(tuple, expected),
                _ => ExpectedChild(source, 0, expected) is not null,
            }))
            {
                return CandidateApplicability.Inapplicable;
            }

            var first = this.positionOperations.Count;
            for (var i = 0; i < count; i++)
            {
                var met = this.waitingParts.Count;
                var part = LiteralPart(source, i, out var child);
                var result = this.FitElement(part, ExpectedChild(source, child, expected)!, scope);
                this.WaitingWithin(met, child);
                if (result != CandidateApplicability.Applicable)
                {
                    this.argumentMisfit = this.argumentMisfit.Within(child);
                    return result;
                }
            }

            if (source is ArrayLiteralKoto { FillLength: not null })
            {
                this.positionOperations.RemoveRange(first, this.positionOperations.Count - first); // SPEC 10.4: a fill stays one argument.
            }

            return CandidateApplicability.Applicable;
        }

        if (ControlFlowExpression(source) is { } join && this.KindOf(source) == PartKind.Join)
        {
            return this.FitsJoin(join, expected, scope, out _) ? CandidateApplicability.Applicable : CandidateApplicability.Inapplicable;
        }

        if (source is RangeKoto range && IsMixedRange(range))
        {
            // SPEC 4.6.2: the candidate's range of this shape supplies each literal-only boundary's S or E; a typed boundary
            // must supply exactly its Type argument, through a value read.
            if (!this.ShapeFits(expected is { Kind: BoundTypeKind.Constructed, Semantics: SemanticsKind.Owner, Components.Count: 2 } &&
                ReferenceEquals(expected.Symbol, range.IsInclusive ? this.Library.ClosedRange : this.Library.Range)))
            {
                return CandidateApplicability.Inapplicable;
            }

            var start = this.ProbeRangeBoundary(range.Start, ExpectedChild(range, 0, expected)!, this.StartType, scope);
            return start != CandidateApplicability.Applicable ? start : this.ProbeRangeBoundary(range.End, ExpectedChild(range, 1, expected)!, this.EndType, scope);
        }

        throw new InvalidOperationException("A composite argument is a Tuple, array or Dictionary literal, a join or a mixed range (InternalInvariant).");
    }

    // SPEC 10.5.1, 10.4 step 1: a literal argument's part (LiteralPart) at its position, fitted as an argument (FitArgument), its
    // operation appended to the positions the candidate is ranked by and step 5 reads (positionOperations) after a nested literal's own
    // positions: a nested literal's own class is its own fit's (FitComposite), Literal by value or a borrowed temporary at ref/(...). A
    // waiting one that checks there is Applicable here; the selected candidate completes it.
    private CandidateApplicability FitElement(Koto part, BoundType type, BindingScope scope)
    {
        var fit = this.FitArgumentPart(part, type, scope, part, out var operation);
        if (fit is CandidateApplicability.Applicable or CandidateApplicability.Waiting)
        {
            this.positionOperations.Add(operation);
        }

        return fit == CandidateApplicability.Waiting ? CandidateApplicability.Applicable : fit;
    }

    private CandidateApplicability ProbeRangeBoundary(Koto? boundary, BoundType expected, BoundType omitted, BindingScope scope)
    {
        if (boundary is null)
        {
            return ReferenceEquals(expected, omitted) ? CandidateApplicability.Applicable : CandidateApplicability.Inapplicable;
        }

        if (IsUnfittedLiteral(boundary))
        {
            return this.FitsInputLiteral(boundary, expected, scope) ? CandidateApplicability.Applicable : CandidateApplicability.Inapplicable;
        }

        // SPEC 4.6.2, 10.5.1 (PLAN G924 rule A): a boundary that awaits its call is checked against S or E as an argument part.
        var syntax = KotoHelper.UnwrapParentheses(boundary);
        if (this.AwaitsCall(syntax))
        {
            return this.FitArgumentPart(boundary, expected, scope, boundary, out _) == CandidateApplicability.Inapplicable
                ? CandidateApplicability.Inapplicable : CandidateApplicability.Applicable;
        }

        return HirTables.TypeOf(syntax) is not { } actual ? CandidateApplicability.Pending :
            ReferenceEquals(this.ReadTypeReferent(actual, syntax) ?? actual, expected) ? CandidateApplicability.Applicable
            : CandidateApplicability.Inapplicable;
    }

    // SPEC 10.5.1, 10.5.4, 14.9.2 (DECISIONS BU-43): a join its call classifies fits position by position, each position taking the parts
    // its sources hold there (PositionKind, ChildPositions), as its evidence does: a failed part fits every candidate (SPEC 23.1.2); a
    // waiting part (a Call, Case, Function or Reference that awaits its call) fits as an argument part (FitArgument: SPEC 10.5.1 classifies
    // each source as that argument), at any position; an Aggregate position by each part's shape and then its child positions; a Typed
    // one by each typed part's own Type whole, by the typed row (FitTyped: its Place-ness and Loans its own), as its evidence adapts it
    // (AdaptPart; SPEC 10.5.1 last paragraph, PLAN G729: a typed Tuple or array literal part is typed whole, BU-43); an aggregate literal
    // part of a Typed or waiting position by its own parts (FitsWholeAt, rule A); any other part (a typed part of a waiting position:
    // typed parts with no common Type, U1.6g (a)) by its late Type's structural part (LateType, FitsStructuralPartAt: R7-P7b-2 C2),
    // which applies no late write: the writes the late Types record are dropped per candidate, as no reader applies them (TryPropagate
    // computes its own). Every row is a pre-selection fit: the structural part alone, an erasure's Origin and Loan contract the
    // conversion's after selection (LateAdaptation reads ErasureSignatureFits; SPEC 15.6.1; ArgFlow ruling 184). It records no position:
    // the join ranks as the one value it is (FitComposite; SPEC 10.4 step 1, PLAN G814-V). `least` is the least favourable class of its
    // root position's part fits, by which a join that is no value ranks (10.4 step 1's last sentence; PLAN G814-L): a typed one taken
    // through its sources reads it (FitTyped).
    private bool FitsJoin(Koto join, BoundType type, BindingScope scope, out ArgumentAdaptation least)
    {
        var (writes, adaptations) = (this.lateWrites.Count, this.lateAdaptations.Count);
        var start = this.positionParts.Count;
        this.AddResults(join);
        least = ArgumentAdaptation.Exact;
        var fits = this.FitsPosition(start, type, scope, ref least);
        this.ClosePosition(start);
        this.TruncateLate(writes, adaptations);
        return fits;
    }

    // SPEC 10.5.1 ¶2, 4.3.1 Places, 15.6.1 (PLAN G924 rule A; ArgFlow ruling 184): an aggregate literal part beside a typed or a
    // waiting part at a position is fitted by its own parts at the position's Type, as an aggregate position is (each element still
    // fitted to it, by the pre-selection fits of its kind), never whole.
    private bool FitsWholeAt(Koto part, BoundType type, BindingScope scope)
    {
        var start = this.OpenPosition(part);
        var least = ArgumentAdaptation.Exact; // An aggregate part makes its join a value, which ranks by its own fit.
        var fits = this.FitsPosition(start, type, scope, ref least);
        this.ClosePosition(start);
        return fits;
    }

    // SPEC 12.3.1, 13.3.1, 13.3.4, 14.9.2 step 3: whether an operand or a source without a Type of its own checks at `type`: the parts it
    // delivers there, a selection's sources among them, as an argument's do; an untyped literal at `ref/U` is the temporary of U (10.2).
    private bool FitsOperand(Koto operand, BoundType type, BindingScope scope)
    {
        if (IsUnfittedLiteral(operand))
        {
            return this.FitsInputLiteral(operand, this.ExpectedTypeOf(type), this.PartScope(operand, scope));
        }

        var (writes, adaptations) = (this.lateWrites.Count, this.lateAdaptations.Count);
        var start = this.positionParts.Count;
        this.AddResultPart(operand);
        var least = ArgumentAdaptation.Exact;
        var fits = this.FitsPosition(start, type, scope, ref least);
        this.ClosePosition(start);
        this.TruncateLate(writes, adaptations);
        return fits;
    }

    // The scope that a part inside an argument is judged in: its own (a match arm's names its pattern's), in the view where the argument's fit is.
    private BindingScope PartScope(Koto part, BindingScope scope)
        => this.ConstraintScope(part) is var own && scope.ReadsNoOrigin ? own.SelectionView : own;

    // Whether the parts of the open position from `start` on check at `type`, asked outside a candidate's trial: a query that writes nothing.
    private bool ChecksAt(int start, BoundType type)
    {
        var query = this.BeginSelectionQuery();
        var (fits, end) = (true, this.positionParts.Count);
        for (var i = start; fits && i < end; i++)
        {
            fits = this.FitsOperand(this.positionParts[i].Node!, type, this.ConstraintScope(this.positionParts[i].Node!));
        }

        this.EndSelectionQuery(query);
        return fits;
    }

    // SPEC 10.2 row 2, 4.3.1, 14.2.1: an aggregate position at `ref/U` is the owner temporary of U (Materialization, the one rule of a
    // value at `ref/U`, read at the part that stands for the position's shape, PartsShape, the part PlaceType and JudgeOwn take as the
    // place's shape), fitted at U with the paths below it within the layer's target, as FitComposite fits a literal argument there
    // (ExpectedValueType), and the place rule places one (PlacedAtOpenSlot); inside a source that temporary is the source's
    // (Materialization's contract; SPEC 3.6, 14.2.1), its borrow judged after selection (A5). `least` keeps the least favourable class of
    // the position's part fits (SPEC 10.4 step 1: each path performs its own operation; the enum is best-first, an erasure last): Exact
    // for a row that forms no operation of its own (a failed or held part, a shape, a late Type); an aggregate position's are a value's.
    private bool FitsPosition(int start, BoundType type, BindingScope scope, ref ArgumentAdaptation least)
    {
        var end = this.positionParts.Count;
        var typed = false;
        var kind = this.PositionKind(start, end, out var common, ref typed, out _);
        var shape = kind == PartKind.Aggregate ? this.PartsShape(start, end) : null;
        var inner = ArgumentAdaptation.Exact; // A value's parts: it ranks by its own fit.
        if (shape is not null && this.Materialization(shape, type, this.PartScope(shape, scope)) is { } value)
        {
            var met = this.waitingParts.Count;
            var fits = this.FitsPosition(start, value, scope, ref inner); // At U, Materialization gives null: one level.
            this.WaitingWithin(met, 0); // The position is the layer's target, as FitComposite's literal is.
            this.argumentMisfit = fits ? this.argumentMisfit : this.argumentMisfit.Within(0);
            return fits;
        }

        var held = false;
        for (var i = start; i < end; i++)
        {
            var part = this.positionParts[i].Node!;
            var operation = default(BoundArgumentOperation);
            var fits = (kind, KotoHelper.UnwrapParentheses(part)) switch
            {
                _ when this.PartFailed(part) => true, // SPEC 23.1.2: what only a failed part would cause is dependent.
                (_, var node) when type.ContainsOpenSlot && this.PlacedAtOpenSlot(node, this.KindOf(node), type, this.PartScope(part, scope)) =>
                    held = true, // SPEC 10.5.1, 10.8 (the place rule; PLAN G814 R): a part placed at a bare atom holds whole, walked no further.
                _ when this.AwaitsParameterType(part) => this.FitArgumentPart(part, type, this.PartScope(part, scope), part, out operation) != CandidateApplicability.Inapplicable,
                (PartKind.Aggregate, TupleLiteralKoto tuple) => this.ShapeFits(TupleShapeAt(tuple, type)),
                (PartKind.Aggregate, ArrayLiteralKoto array) => this.ShapeFits(this.ArrayShapeAt(array, type)),
                (PartKind.Aggregate, DictionaryLiteralKoto dictionary) => this.ShapeFits(ExpectedChild(dictionary, 0, type) is not null),
                (PartKind.Typed, var node) when common is not null && this.TypedPositionPart(part) is not null =>
                    this.FitTyped(part, node, type, this.PartScope(part, scope), part, out operation) == CandidateApplicability.Applicable,
                _ when this.IsAggregatePart(part) => this.FitsWholeAt(part, type, scope),
                _ => this.LateType(part, type) is { } late && this.FitsStructuralPartAt(late, type, part, this.PartScope(part, scope)), // A typed part (SPEC 10.1, 15.6.1).
            };
            if (!fits)
            {
                return false;
            }

            least = (ArgumentAdaptation)Math.Max((byte)least, (byte)operation.Adaptation);
        }

        if (held)
        {
            return true;
        }

        var children = shape is null ? 0 : this.ChildPositions(start, end);
        for (var i = 0; i < children; i++)
        {
            var child = this.positionParts.Count;
            var met = this.waitingParts.Count;
            var fits = this.AddChildPosition(start, end, i, type) is { } element && this.FitsPosition(child, element, scope, ref inner);
            this.ClosePosition(child);
            var component = LiteralPartChild(shape!, i); // LiteralPart's `child`; the shape's row above fitted `type`.
            this.WaitingWithin(met, component);
            if (!fits)
            {
                // ComponentPath (G812 rulings 112, 114): the failing child leaves the position at its component, a Tuple's element,
                // an array's element or a Dictionary's key or value (ChildPattern), as a literal's part does (ProbeAggregateArgument),
                // so the path is the argument's.
                this.argumentMisfit = this.argumentMisfit.Within(component);
                return false;
            }
        }

        return true;
    }

    // SPEC 10.4 step 1, 10.5.1, 10.2 row 2 (PLAN G924 rules A and B): a Tuple, array or Dictionary literal, a fill, a mixed range or a
    // join its call classifies is checked against its expected Type (ExpectedTypeOf): its shape and parts at U, each part as an argument
    // at its position (FitElement), so a nested literal fits a ref/(...) position as a borrowed temporary. At `ref/U` it is one owner
    // temporary of U (Materialization), shared-borrowed once; by value it is fitted as it stands. It is ranked by its own fit
    // (Expected-Type fitting by value, or a borrowed temporary: ExpectedTypeClass) and by each part position its fit visits (Positions,
    // FitElement), recursively; a fill's element is no position (it stays one argument). A join is one value (SPEC 14.9.2 step 3) and
    // ranks by its own fit alone, at every Type, never by the operations inside its sources: its fit (FitsJoin) writes no position
    // (PLAN G814-V).
    private CandidateApplicability FitComposite(Koto part, Koto node, BoundType type, BindingScope scope, out BoundArgumentOperation operation)
    {
        var valueType = this.ExpectedValueType(node, type, scope, out var temporary, out var borrow);
        var first = this.positionOperations.Count;
        var met = this.waitingParts.Count;
        var result = this.ProbeAggregateArgument(node, valueType, scope);
        if (temporary is not null)
        {
            this.WaitingWithin(met, 0); // The literal is the layer's target, the owner temporary of U at `ref/U` (Materialization).
        }

        if (result != CandidateApplicability.Applicable)
        {
            this.positionOperations.RemoveRange(first, this.positionOperations.Count - first);
            this.argumentMisfit = temporary is not null ? this.argumentMisfit.Within(0) : this.argumentMisfit; // The literal is the layer's target.
        }

        operation = result != CandidateApplicability.Applicable ? default : new(
            part,
            valueType,
            type,
            temporary is not null ? ArgumentOperationKind.Borrow : ArgumentOperationKind.Value,
            ExpectedTypeClass(temporary),
            Positions: first..this.positionOperations.Count,
            AdaptedType: borrow,
            ValueAtParameter: true);
        return result;
    }

    // SPEC 10.2 row 2, 10.2.2, 3.6: a composite checked against its expected Type `type`: its value Type, the owner temporary's U at
    // `ref/U` (Materialization, `temporary`) else `type` itself, and at `ref/U` that temporary's shared borrow (TemporaryBorrow, `borrow`:
    // the operation's AdaptedType). FitComposite's Types at the trial's parameter Type, and the call's completion of them at the completed
    // one (CompleteOperationTypes), so a callee Origin the solve opened only after the trial is the call's own region there, never the
    // callee's atom (15.6.4 step 1, 15.3.6), and nothing is substituted twice.
    private BoundType ExpectedValueType(Koto part, BoundType type, BindingScope scope, out BoundType? temporary, out BoundType? borrow)
    {
        var node = KotoHelper.UnwrapParentheses(part);
        temporary = this.Materialization(node, type, scope);
        borrow = temporary is null ? null : this.TemporaryBorrow(node, temporary);
        return temporary ?? type;
    }

    private CandidateApplicability FitLiteral(Koto part, Koto node, BoundType type, BindingScope scope, out BoundArgumentOperation operation)
    {
        if (this.Materialization(node, type, scope) is { } target && this.FitsLiteralPart(node, target, scope))
        {
            // SPEC 10.2: a literal owner temporary is fitted to T, materialized once and shared-borrowed.
            operation = new(part, target, type, ArgumentOperationKind.Borrow, ArgumentAdaptation.CrossSemanticsBorrow, AdaptedType: this.TemporaryBorrow(node, target));
            return CandidateApplicability.Applicable;
        }

        if (this.FitsLiteralPart(node, type, scope))
        {
            operation = new(part, null, type, ArgumentOperationKind.Value, ArgumentAdaptation.ExpectedTypeFitting);
            return CandidateApplicability.Applicable;
        }

        // The rejected candidate's range shape, which explains a failed selection.
        operation = this.PartDefault(node) is { } literalType && DifferentRangeShapes(literalType, type)
            ? new(part, literalType, type, ArgumentOperationKind.Value, ArgumentAdaptation.ExpectedTypeFitting) : default;
        return CandidateApplicability.Inapplicable;
    }

    private CandidateApplicability FitTyped(in ArgumentPart part, in ArgumentPart core, BoundType type, BindingScope scope, Koto use, out BoundArgumentOperation operation)
    {
        operation = default;
        if (this.ArgumentTypeAt(core) is not { } actual)
        {
            return CandidateApplicability.Pending;
        }

        // SPEC 14.9.2 step 3: a part that awaits its position takes the Type; SPEC 10.4 step 1: a join taken through its sources
        // (ThroughSources) fits as each source does there and ranks by their least favourable fit (FitsJoin; PLAN G814-L).
        var least = ArgumentAdaptation.Exact;
        if ((this.AwaitsPosition(core) || (this.ThroughSources(core.Node!, type) && this.FitsJoin(PartCore(core.Node!), type, scope, out least))) &&
            this.LateTypeOf(core.Node!, type) is { } late && this.FitsStructuralPartAt(late, type, use, scope))
        {
            operation = new(part.Node, late, type, ArgumentOperationKind.Value, least);
            return CandidateApplicability.Applicable;
        }

        if (this.ErasureSignatureFits(actual, type, core.Location, scope))
        {
            // SPEC 7.7.4: a concrete Closure value or a Function Item converts to the parameter's common Function Type, as at an
            // initialization; a Closure's Owned environment is a Constraint of the candidate (ErasedArgumentsEnvironment, SPEC 10.1 step 5),
            // the rest of either judged once the call is selected (SPEC 10.5, 15.6.1: ErasesToFunction).
            operation = new(part.Node, actual, type, ArgumentOperationKind.Value, ArgumentAdaptation.Erasure);
            return CandidateApplicability.Applicable;
        }

        if (!this.AdaptInput(
                core, FixedPattern.Open(type), actual, scope, null, null, out var adapted, out var quality, out var kind, recordPair: false, deferAcquisition: true) ||
            !this.FitsStructuralPartAt(adapted, type, use, scope, out _, out this.argumentMisfit))
        {
            return CandidateApplicability.Inapplicable;
        }

        operation = new(part.Node, actual, type, kind, quality, AdaptedType: adapted);
        return CandidateApplicability.Applicable;
    }

    // A part awaiting its call that a fit met: the part, the Type at its position and the components down to it, with its checked
    // verdict's classification there and the components from it down to an unproven part (CheckedVerdict.Selection, Misfit).
    private readonly record struct WaitingPart(Koto Part, BoundType Type, ComponentPath Path, CallSelection Selection = CallSelection.Selected, ComponentPath Misfit = default)
    {
        // The components from the fitted argument down to the unproven part.
        internal ComponentPath Unproven => this.Misfit.Within(this.Path);
    }
}
