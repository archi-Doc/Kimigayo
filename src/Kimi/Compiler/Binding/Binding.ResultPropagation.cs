// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Result propagation (SPEC 14.9.2 step 3, 3.8, 4.3, 12.3; DECISIONS R4-M52, BU-4, BU-9): a literal takes its position's Type.
// - Responsibility: (1) α, the Type a Tuple literal takes from its elements' Types at its position's Type (FittedTupleType: an element
//   of Type Never takes its position's element Type, every other element keeps its own Type) where the position is known when the
//   literal is bound (BindTuple); (2) the literal deferral (SPEC 14.9.2 step 3: a literal result is not fixed before outer
//   constraints): an unfitted literal reached without an expected Type while its position's Type is decided later (DecidedLater: the
//   one walk through the forms that deliver it and the Tuple, array and dictionary literals it is a part of, to a collecting literal's
//   root, a join collecting its sources without a Target Result Type, or a call deciding a control-flow argument) waits unbound
//   (WaitsForPosition), as does an aggregate holding it, a Tuple, array or Dictionary literal at a classified position (WaitsAsWhole:
//   SPEC 4.3.1 Places, its parts bound, its Type its places'), and a join all of whose sources await, one unbound (AwaitsByParts); each
//   is bound once, at the decided Type (BindWaiting from BindWaitedSources, RequireAtPosition, DecideWaiting), at a place whose Type its whole
//   forms with a Type of its own that takes part in it (PlaceWaited) or, with nothing decided,
//   at its defaults (AwaitsByParts; a collecting literal's root, FormPlaces); (3) the late fit of a bound expression that awaits its position
//   (AwaitsPosition: a Tuple, array or dictionary literal with a part of Type Never or a part that awaits; a result target every value
//   source of which awaits or has Type Never; through parentheses, labels and expression bodies), which is no evidence
//   beside one that is (SPEC 14.9.2 step 2, 4.3, 10.8) and takes the Type that a join, its literal's element evidence or its selected
//   call decides (TryPropagate); (4) where no source supplies a candidate, the join holds a whole or a nested join that still waits
//   holds a typed part (HoldsTypedJoin), the join's Type formed part by part (Binding.ResultPropagation.Parts.cs), its waiting nested
//   calls, then its anonymous functions, taking their own Types where nothing else forms one (JoinOwnTypeRows), or, for a call's control-flow argument, the wait for the call that classifies it
//   (AwaitsByParts; DECISIONS BU-43), whose late fit takes a waiting literal and a waiting list or fill literal by the shape
//   it constructs, writing nothing; an anonymous function among its results waits for the call, which completes it (TakeWaiting) and
//   then decides the join part by part, the sources holding it waiting until then (BoundSince, DecideTaken); (5) the join's one
//   outcome (ResultContext.Outcome, DECISIONS BU-43), written once where it becomes true: Waiting, what it awaits derived from its
//   sources where it is read (AwaitingOf; DECISIONS R7-M342); Conflict, its own record;
//   Dependent, resting on its first failed part or on the join it waited for (Cause), with no record (SPEC 23.1.2), written only at the
//   join's verdict (DecideRest; U1.6h: a recorded cause decides nothing before, so a failed source takes no part in its join's kind),
//   typed by the Type it formed where a source supplied a candidate (DecideResult; its consumers' checks read it);
//   Decided. A part's
//   failure is read from who decides it (PartFailed). A join tree (a join holding nested joins through its sources, the forms that
//   deliver them and Tuple, array and Dictionary literals, none supplying a candidate) is judged at its root (again after its take,
//   TakeOwnTypes), each conflict with one owner: a conflict among a join's own typed parts (bound parts, functions its call completed,
//   shapes), fixed when the
//   join decides, is that join's own record, found by its own formation and by no other (JudgeOwn), the innermost such join recording
//   it and every enclosing join resting on it as on a failed part; a conflict among literal defaults, which are not fixed before outer
//   constraints (SPEC 14.9.2 step 3), found over every position of the flattened tree where no typed part decides, is the root's own
//   record (AwaitsByParts), as is a standing Type's disagreement with a place below it, found where a typed part stands beside
//   an aggregate (4.3.1 P1, PlaceType's), which a decider of the join's places judges instead (AtClassifiedPosition). A failed part stops no
//   formation: the others are still judged. Every waited source is bound exactly once, by the root's pass (BindWaitedSources), and a
//   nested join bound there honours the outcome of the join it waited for (DecideWaiting); no join decides by itself while an enclosing
//   join still decides, and one bound with no Type under no failed join is a root.
// - Inputs: the bound expression, its parts' Types, the value sources a join recorded (ResultContext.SourceNodes) and whether it still
//   collects them (ResultContext.Collecting), a collecting literal's root, which decides its parts' places (collectingElements), the
//   target Type.
// - Outputs: LateTypeOf, the Type the expression takes at the target, computed from its parts: an array or dictionary literal its
//   target's element, key and value Types only when every part fits them, a bound part that does not await its own Type or the one
//   adaptation a Tuple argument's part takes there (LateAdaptation); TryPropagate writes that Type into the expression and every
//   awaiting part and wrapper the computation passed, and those adaptations, when its structural part fits the target at the use (its
//   Origins are the adaptations' rows), and writes nothing otherwise; a waiting part bound at its position's Type; the one operation of a
//   source that bare acquisition only named (Binding.BareAcquisition), at the Type its join decides: its Reborrow (RefusesReborrow) or
//   its late adaptation, a value read.
// - Invariants: a literal is bound once, unfitted until then; a bound literal is decided and never awaits, so no bound literal, and
//   no node other than an awaiting aggregate or result target, a nested join of references read at the read Type its join decides (its
//   sources are read there, LateType) or a wrapper, is written (SPEC 14.9.2: a typed binding is never reinferred); a bound expression
//   holds no waiting part; a part has one operation, formed from its own Type at the Place its forms deliver or at a value's outermost
//   group, the last decision's.
// - Prohibitions: no inference here, and no record but these four: a source's own misfit at the source, its mismatch or its failed
//   erasure (ErasePart), in BindWaitedSources, where its join rests on it, and in TryPropagate's adaptation (AdaptAtPosition); a named
//   source's refused Reborrow at its Place (RefusesReborrow), where its join rests on it; a waited
//   join's own Conflict record (DecideWaiting); and a broken contract's Internal record (BindWaitedSources: an erasure TryPropagate failed
//   that ErasePart then accepts). A waiting part is bound only by BindNode at its decided Type or default, which reports its own misfit at the
//   literal, as RequireType does at a position (RequireAtPosition); the reader reports a misfit of the late fit.
public sealed partial class Binding
{
    // The writes of a late Type computation, which TryPropagate applies: an aggregate's or result target's Type, and a bound part's
    // adaptation to the Type at its position (its erasure or its one implicit operation, SPEC 10.2). Each computation appends after
    // the lists' entry counts and removes what it appended before it returns (TruncateLate), so a computation nested in another's
    // (a fit inside a late Type) leaves the enclosing one's writes.
    private readonly List<(Koto Node, BoundType Type)> lateWrites = new();
    private readonly List<(Koto Node, BoundType Type)> lateAdaptations = new();

    // The collecting literal whose places are being formed, the decider of its parts (DecidedLater, SPEC 4.3.1), or the operation whose
    // operands are asked for a Type of their own, their decider alike (BindOperand, SPEC 13.4).
    private Koto? collectingElements;

    // The sources the join walk (SourcesAwait) visited in the latest pass: one per source it reads, a nested join's own walk included.
    private long awaitSourceVisits;

    /// <summary>Gets the sources the join walk (SourcesAwait) visited in the latest pass, which the scaling checks read.</summary>
    internal long AwaitSourceWork => this.awaitSourceVisits;

    // SPEC 14.9.1: a result target whose value is its result, a selection, `do` or `loop`; a function's value is itself, not its result.
    private static bool DeliversResult(Koto node) => node is IfKoto or MatchKoto or DoKoto or LoopKoto;

    // The operand a form delivers with its position's Type: parentheses, a label, an expression body, read from the syntax so that it
    // holds before they are bound. An @move or @copy operand takes no Type from its position (SPEC 12.3.1, 13.5.2; DECISIONS BU-9).
    private static Koto? DeliveredOperand(Koto node) => node switch
    {
        ParenthesizedKoto parentheses => parentheses.Operand,
        LabeledKoto label => label.Target,
        CodeBlockKoto { IsExpressionBody: true } block => block.Items[0],
        _ => null,
    };

    // SPEC 4.3, 10.8 (Binding.OpenSlots' rule; PLAN G814 rule L): a length agrees with a target length that holds a length atom.
    private static bool SameArrayShape(BoundType own, BoundType target)
        => own.Kind == target.Kind && ReferenceEquals(own.Symbol, target.Symbol) && (target.LengthExpression is { ContainsOpenSlot: true } ||
            (own.Length == target.Length && ReferenceEquals(own.LengthExpression, target.LengthExpression)));

    // SPEC 3.8: a Never element fits its expected element Type, which the literal's Type takes; `elements` holds the elements' Types and
    // receives the fitted ones.
    private BoundType FittedTupleType(Span<BoundType> elements, BoundType? expected)
    {
        for (var i = 0; i < elements.Length; i++)
        {
            if (ReferenceEquals(elements[i], BoundType.Never) && expected is { Kind: BoundTypeKind.Tuple } && expected.Components.Count == elements.Length)
            {
                elements[i] = expected.Components[i];
            }
        }

        return this.types.Tuple(elements);
    }

    // SPEC 3.8: a Tuple literal binds its elements at its position's element Types, a bound element that awaits taking its Type first,
    // and takes α's Type (FittedTupleType); without an expected Type at a classified position it waits whole (WaitsAsWhole, 4.3.1).
    private BoundType? BindTuple(TupleLiteralKoto tuple, BindingScope scope, BoundType? expected)
    {
        if (expected is null && this.WaitsAsWhole(tuple, scope))
        {
            return null;
        }

        var buffer = this.RentTypes(tuple.Elements.Count);
        try
        {
            var complete = true;
            var shaped = TupleShapeAt(tuple, expected);
            for (var i = 0; i < tuple.Elements.Count; i++)
            {
                var element = shaped ? expected!.Components[i] : null;
                this.PropagateBound(tuple.Elements[i], element);
                var type = this.BindNode(tuple.Elements[i], scope, element);
                buffer[i] = type!;
                complete &= type is not null;
            }

            return complete ? Complete(tuple, this.FittedTupleType(buffer.AsSpan(0, tuple.Elements.Count), expected)) : this.CompleteUntyped(tuple);
        }
        finally
        {
            this.typeScratch.Return(buffer, clearArray: true);
        }
    }

    // What an expression awaits its position for (SPEC 14.9.2 step 3): the Type of a part of Type Never or of an unbound empty literal,
    // neither of which has a default (Never: SPEC 3.8, 4.3.1, 10.5.1), the Type or default of a literal that waits unbound, the Type of a
    // part that awaits its call (Call: AwaitsCall, whatever its kind; SPEC 10.5.1; DECISIONS BU-43), or several; a literal bound once, or a
    // part its call completed, is decided.
    [Flags]
    internal enum Awaiting : byte
    {
        None = 0,
        Never = 1,
        Literal = 2,
        Call = 4,
    }

    // SPEC 14.9.2 step 3: whether an expression, bound or waiting, takes its position's Type once that is decided.
    private bool AwaitsPosition(Koto node) => this.AwaitsFor(node) != Awaiting.None;

    private Awaiting AwaitsFor(Koto node)
    {
        if (DeliveredOperand(node) is { } operand)
        {
            return this.AwaitsFor(operand);
        }

        return node switch
        {
            _ when LiteralPartCount(node) >= 0 => this.PartsAwait(node),
            _ when DeliversResult(node) => this.AwaitingOf(node), // What its sources await (DECISIONS R7-M342).
            _ when this.AwaitsCall(node) => Awaiting.Call, // SPEC 10.5.1: a part its call completes takes the Type there.
            _ => HirTables.State(node) == BindingState.Unvisited && IsUnfittedLiteral(node) ? Awaiting.Literal : Awaiting.None,
        };
    }

    // A literal's parts (LiteralPart), each as AwaitsFor reads a part. An unbound literal with none, an empty collection (SPEC 10.5.1: a
    // literal without a default), awaits its position as a part of Type Never does: no part reaches its element place (4.3.1), so it takes
    // the Type the others supply (PLAN G1123 (a), R7-M221).
    private Awaiting PartsAwait(Koto aggregate)
    {
        var count = LiteralPartCount(aggregate);
        var awaiting = count == 0 && HirTables.TypeOf(aggregate) is null ? Awaiting.Never : Awaiting.None;
        for (var i = 0; i < count; i++)
        {
            awaiting |= this.PartAwaits(LiteralPart(aggregate, i, out _));
        }

        return awaiting;
    }

    private Awaiting PartAwaits(Koto part) => ReferenceEquals(HirTables.TypeOf(part), BoundType.Never) ? Awaiting.Never : this.AwaitsFor(part);

    // A result target awaits when it delivers a value and each of its value sources awaits, has Type Never, or waited and holds only
    // parts bound since (BoundSince), which await nothing but the join's decision. A failed source takes no part (U1.6h site 2): the join
    // rests on it at its verdict (DecideRest).
    private Awaiting SourcesAwait(ResultContext context)
    {
        var awaiting = Awaiting.None;
        for (var i = 0; i < context.Sources.Count; i++)
        {
            this.awaitSourceVisits++;
            if (context.SourceNodes[i] is not { } source)
            {
                return Awaiting.None;
            }

            if (context.Sources[i] is null && this.PartFailed(source))
            {
                continue;
            }

            if (context.Sources[i] is null)
            {
                var deferred = this.AwaitsFor(source); // Once per source: Deferred takes it rather than walking the source again.
                if (!this.Deferred(source, deferred))
                {
                    return Awaiting.None;
                }

                awaiting |= deferred;
            }
            else if (!ReferenceEquals(context.Sources[i], BoundType.Never))
            {
                var awaits = this.AwaitsFor(source);
                if (awaits == Awaiting.None)
                {
                    return Awaiting.None;
                }

                awaiting |= awaits;
            }
        }

        return awaiting;
    }

    // SPEC 14.9.2 step 3, 4.3, 10.5.1, 12.3: an unfitted literal reached without an expected Type waits, unbound, while its position's Type
    // is decided later (DecidedLater): it is no evidence, and it is bound once, at that Type or at its default (BindWaiting).
    private bool WaitsForPosition(Koto node, BoundType? expected)
        => expected is null && HirTables.State(node) == BindingState.Unvisited && IsUnfittedLiteral(node) && this.DecidedLater(node);

    // SPEC 4.3.1 Places, 10.5.1, 14.9.2 steps 2-3 (R7-M221; PLAN G394/G443): a Tuple, array or Dictionary literal reached without an
    // expected Type at a classified position (AtClassifiedPosition: its call's argument probe, a source position of a result target
    // that collects without a Target Result Type, or a place of a collecting literal's root) is a whole its decider types by its places:
    // its parts other than untyped literals are bound on their own (an untyped literal waits by WaitsForPosition), and it waits unbound,
    // bound once at the Type its places form or, with none formed, at its parts' own Types once its decider no longer collects. False,
    // binding nothing, elsewhere.
    private bool WaitsAsWhole(Koto literal, BindingScope scope)
    {
        if (!this.AtClassifiedPosition(literal))
        {
            return false;
        }

        for (int i = 0, count = LiteralPartCount(literal); i < count; i++)
        {
            var part = LiteralPart(literal, i, out _);
            if (!IsUnfittedLiteral(KotoHelper.UnwrapParentheses(part)))
            {
                _ = this.BindNode(part, scope);
            }
        }

        this.CompleteUntyped(literal);
        return true;
    }

    // The result target to which the position an expression supplies belongs, or null. The one walk (PartHolder) passes the forms that
    // deliver it and the literals it is a part of (a fill's included, DECISIONS BU-43); `collecting` tells whether one of them is a
    // collecting literal's root, or it ends at an operand of the operation that decides it (collectingElements, SPEC 4.3.1, 13.4).
    private Koto? PositionTarget(Koto node, out bool collecting)
    {
        collecting = false;
        var source = node;
        while (PartHolder(source) is { } parent)
        {
            collecting |= ReferenceEquals(parent, this.collectingElements);
            source = parent;
        }

        collecting |= this.AsksOperands && ReferenceEquals(source.Parent, this.collectingElements);
        return ResultTarget(source);
    }

    // R7-M221's decider (SPEC 14.9.2, 10.5.1, 4.3.1): whether the Type of the position an expression supplies is decided after the
    // expression is reached, by a decider that reads its parts: a collecting literal's root, which forms its places (SPEC 4.3.1), or the
    // result target it supplies (DecidesLater: its call, or an enclosing join that collects without a Target Result Type).
    private bool DecidedLater(Koto node) => this.PositionTarget(node, out var collecting) is { } target ? collecting || this.DecidesLater(target) : collecting;

    // SPEC 13.4, 14.9.2: the same of a join: one that is an operand and has a result source with a Type of its own has that Type itself,
    // whatever the other operand's is.
    private bool DecidedLater(Koto join, ResultContext context)
        => this.DecidedLater(join) && !(this.IsAskedOperand(join) && (context.HasTyped || this.HoldsTypedJoin(context)));

    // SPEC 14.9.2, 10.5.1: whether a result target decides the Type of the positions its sources supply after they are reached, from the
    // parts it reads through them (AddResultPart, a waiting nested join flattened): the call whose argument probe it is under
    // (WaitsForCall), or the result target itself (a selection, `do` or `loop`, or an anonymous function inferring its result) while it
    // collects its sources without a Target Result Type.
    private bool DecidesLater(Koto target)
        => this.WaitsForCall(target) || (this.resultContexts.TryGetValue(target, out var context) && context.Collecting && context.Target is null);

    // A part that waited for its position's Type: unbound, not failed (PartFailed), and awaiting its position, holding only parts
    // bound since, by its call or its join's step 3 (BoundSince), or a call the probe deferred (Call, SPEC 10.5.1), which it waits to
    // take with the rest of its join (SPEC 14.9.2 steps 2-3; DECISIONS BU-43). This is position waiting, not a part's relation to its
    // call (DECISIONS BU-74; its reconstruction from BoundType is PLAN G335's).
    private bool Deferred(Koto source) => this.Deferred(source, null);

    // The same with the source's Awaiting (AwaitsFor) when the caller already has it, so the source is not walked twice. BoundSince is
    // asked first: a Waiting join answers by its outcome, with no walk of what its sources await (DECISIONS R7-M342).
    private bool Deferred(Koto source, Awaiting? awaits)
        => !this.PartFailed(source) && (this.AwaitsCall(source) || (HirTables.State(source) is BindingState.Unvisited or BindingState.Unresolved &&
            (this.BoundSince(source) || (awaits ?? this.AwaitsFor(source)) != Awaiting.None)));

    // A result target that waits for its position's Type (AwaitsByParts): WaitedResult's Waiting row (a Waiting join is completed with no
    // Type, so it is unresolved until its position binds it).
    private ResultContext? WaitingResult(Koto node) => this.WaitedResult(node) is { Outcome: JoinOutcome.Waiting } context ? context : null;

    // A result target that waited for its position and is unresolved since, which its position decides (DecideWaiting): one still
    // waiting, or one its root judged (JudgeNested: Conflict, Dependent) and binds by its pass (BindWaitedSources).
    private ResultContext? WaitedResult(Koto node)
        => DeliversResult(node) && HirTables.State(node) == BindingState.Unresolved && this.resultContexts.TryGetValue(node, out var context) &&
            context.Outcome is JoinOutcome.Waiting or JoinOutcome.Conflict or JoinOutcome.Dependent ? context : null;

    // Whether a waited source holds a join that waited (WaitedResult), through the held-part walk (AddHeldParts): binding the source
    // binds that join at its outcome. Not only a query: under a failed root (`failure`, its record or cause) it rests each such join on
    // `failure` first (RestOn, DecideRest; SPEC 23.1.2: the root judged its places; the join is never its whole's root), so binding it
    // honours that outcome (DecideWaiting).
    private bool HoldsWaitedResult(Koto part, Koto? failure)
    {
        var start = this.AddHeldParts(part);
        var holds = false;
        for (var i = start; i < this.heldParts.Count; i++)
        {
            if (this.WaitedResult(this.heldParts[i]) is { } joined)
            {
                holds = true;
                if (failure is not null)
                {
                    joined.RestOn(failure); // Keeps a cause of its own (RestOn's first) and leaves a Conflict its own record.
                    joined.DecideRest();
                }
            }
        }

        this.CloseHeldParts(start);
        return holds;
    }

    // SPEC 23.1.2 (DECISIONS BU-43): whether a part's own binding failed, read from who decides it: a delivering form by its own recorded
    // failure (a delivery's misfit, which FailMismatch writes at the form) and only without one through its operand; a result target by
    // its published outcome (JoinOutcome.Conflict or Dependent) or its own failure; a Tuple, array, fill or dictionary literal by its own
    // failure only, its parts being judged at their positions; any other part unbound, not a part waiting for its call (IsCheckedCall),
    // with a cause Binding recorded (HasFailureCauses: a failure, a recovery or a failed prerequisite), and a part bound with a Type that
    // failed with its own BindingRequirement, recorded or derived (Invalid), is failed.
    private bool PartFailed(Koto part)
    {
        if (DeliveredOperand(part) is { } operand)
        {
            return this.RecordedFailure(part) != BindingRequirement.None || this.PartFailed(operand);
        }

        if (this.resultContexts.TryGetValue(part, out var context))
        {
            return this.RecordedFailure(part) != BindingRequirement.None || context.Outcome is JoinOutcome.Conflict or JoinOutcome.Dependent;
        }

        if (LiteralPartCount(part) >= 0)
        {
            return this.RecordedFailure(part) != BindingRequirement.None || IsRecovery(part, out _);
        }

        return HirTables.TypeOf(part) is null ? !this.IsCheckedCall(part) && this.HasFailureCauses(part) : HirTables.State(part) == BindingState.Invalid;
    }

    // SPEC 23.1.2 (rule W; DECISIONS BU-79): the input a consumer of a failed part (PartFailed) rests on: through the forms that deliver
    // it, a Dependent result target's cause, which it rests on itself (a typed one completed with its formed Type, BU-79, so it is no
    // unresolved input of a rest walk, IsUnresolvedPrerequisite); any other part itself (its own record or the record it rests on).
    private Koto RestInput(Koto part)
    {
        if (this.RecordedFailure(part) != BindingRequirement.None)
        {
            return part;
        }

        if (DeliveredOperand(part) is { } operand)
        {
            return this.RestInput(operand);
        }

        return this.resultContexts.TryGetValue(part, out var context) && context.Outcome == JoinOutcome.Dependent ? this.RestInput(context.Cause!) : part;
    }

    // SPEC 10.5.1, 14.9.2 (DECISIONS BU-43, BU-74): whether a waited source's parts are bound since, by its call (TakeWaiting) or its
    // join's step 3, whoever bound them, through the forms that made its anonymous functions wait (CallableTarget): bound, a form that
    // delivers one, an aggregate each of whose parts at least one (LiteralPart) was or failed (PartFailed: a failed part takes no part
    // in its whole's waiting, as in SourcesAwait, U1.6h site 2; SPEC 23.1.2); a Waiting result target is bound since by its
    // outcome (ResultContext.Wait; DECISIONS BU-87), a decision whatever its sources hold since. Position waiting (Deferred), not a
    // call relation: it holds before any selection.
    private bool BoundSince(Koto source)
    {
        if (DeliveredOperand(source) is { } operand)
        {
            return this.BoundSince(operand);
        }

        return this.WaitingResult(source) is not null || HirTables.TypeOf(source) is not null ||
            (LiteralPartCount(source) > 0 && this.AllBoundSince(source));
    }

    private bool AllBoundSince(Koto aggregate)
    {
        for (int i = 0, count = LiteralPartCount(aggregate); i < count; i++)
        {
            if (LiteralPart(aggregate, i, out _) is var part && !this.BoundSince(part) && !this.PartFailed(part))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 14.9.2 (DECISIONS BU-43): a result target that waited for its position is decided when its position binds it, honouring
    // the outcome it has: judged by its root as a Conflict, it binds its waited sources at the Type its position decided (none without
    // one) and fails at itself, its own record; as Dependent, it binds them so and rests on its cause (SPEC 23.1.2: their own records
    // are independent of it), which a match that is not exhaustive withholds (PublishVerdict).
    // Otherwise its sources take the Type the position supplies, as a Target Result Type fixed by an outer expectation or the one that the
    // join found itself where it is one value of it (DecideResult), or, without one, it decides as a root (DecideResult), at the position of
    // the join that it is a source of (ValuePosition); a source bound meanwhile, whoever bound it, supplies the Type it took, and one
    // holding parts bound since is Deferred (BoundSince).
    private BoundType? DecideWaiting(Koto node, ResultContext context, BoundType? expected)
    {
        expected = ResultExpectation(node, expected);
        if (context.Outcome is JoinOutcome.Conflict or JoinOutcome.Dependent)
        {
            this.BindWaitedSources(node, context, expected);
            return this.PublishVerdict(node, context, null);
        }

        context.Outcome = JoinOutcome.Undecided;
        context.ConflictKind = ComparisonFailureKind.None;
        for (var i = 0; i < context.Sources.Count; i++)
        {
            if (context.Sources[i] is null && context.SourceNodes[i] is { } source && HirTables.TypeOf(source) is not null)
            {
                context.Sources[i] = this.BindWaiting(source, null);
            }
        }

        context.Position = this.ValuePosition(node, expected);
        context.SetTarget(this.TargetAt(node, expected));
        if (context.Target is { } type)
        {
            this.BindWaitedSources(node, context, type);
        }

        return this.DecideResult(node, context);
    }

    // SPEC 14.9.2 step 2 (DECISIONS BU-43, R7-M309): a join none of whose value sources supplies a candidate, one that holds a whole
    // (SPEC 4.3.1: a typed source is one typed part at its root's place), or one whose waiting nested joins hold a typed part
    // (HoldsTypedJoin). Its tree is judged first (JudgeNested), then its own formation (JudgeOwn): a conflict among its typed parts fails it at once (Conflict, its own record, on which an outer join rests), and a
    // failed part is recorded as its cause (RestOn), on which it rests at its verdict (DecideRest; SPEC 23.1.2). Clean, it waits for
    // its position's Type (true) when a source waited for its Type and that Type is decided later (DecidedLater: a decider that reads its
    // parts, a collecting literal's root among them), or when it is a call's control-flow argument whose results are not Dictionaries:
    // its call classifies it (ClassifiedByCall, SPEC 10.5.1) and completes it at the selected candidate's Type. Otherwise it is the root
    // of its tree: a conflict among the literal defaults of the flattened tree, or a standing Type's disagreement with a place below it
    // (SPEC 4.3.1 P1; none where a decider judges its places,
    // AtClassifiedPosition), is its own record (step 3); where its formation found no Type only for want of its waiting parts' own Types
    // (JoinOwnTypeRows), it takes them first, whether or not it failed (TakeOwnTypes; so does a nested join that failed, whose gathered
    // parts no enclosing formation reads, BU-9 r1), and judges its tree and itself again (JudgeNested, JudgeOwn); else the formed Type
    // is the join's one candidate, at which its waited sources are bound (DecideResult, BindWaitedSources); failed or forming nothing,
    // it takes its verdict (DecideRest) and binds them with no Type.
    private bool AwaitsByParts(Koto node, ResultContext context, List<BoundType> types)
    {
        var waited = false;
        for (var i = 0; i < context.Sources.Count; i++)
        {
            waited |= context.Sources[i] is null && context.SourceNodes[i] is { } source && this.Deferred(source);
        }

        // A join its position decides later is judged with its root's tree, not by itself: the root's JudgeNested judges the held tree in
        // post-order, again after the root takes its parts' own Types (TakeOwnTypes), an inner conflict still the innermost join's record
        // (DecideWaiting's Conflict row); it judges only itself here.
        var later = waited && DeliversResult(node) && this.DecidedLater(node, context);
        if (!later)
        {
            this.JudgeNested(node, context);
        }

        var own = this.ownTypeParts.Count;
        var common = this.JudgeOwn(node, context, out var rooted);
        if (context.Outcome == JoinOutcome.Undecided && (later || this.ClassifiedByCall(node, context)))
        {
            this.CloseOwnTypes(own);
            context.Wait();
            return true;
        }

        // SPEC 10.5.1, 10.2.1, 23.1.2 (JoinOwnTypeRows; R7-M221; F's ruling 197): a join that does not wait, a root or a nested join
        // that failed (whose gathered parts no enclosing formation reads, BU-9 r1), takes the own Types of the waiting parts its formation
        // gathered where it found no Type (DefaultsType), each its own check with no expected Type that reads no input of the join, so at
        // a root its failure is independent of the join's; at a failed nested join, or a join decided later that failed, a part whose
        // place an enclosing formation could type is checked here with no expected Type, a dependent record (the open row's limit;
        // rv5b-c1l, c1n); and judges its tree and itself again over them, as above, so that a conflict among them stays the innermost
        // join's
        // own record.
        if (this.TakeOwnTypes(own, context.Position))
        {
            this.JudgeNested(node, context);
            common = this.JudgeOwn(node, context, out rooted);
        }

        this.CloseOwnTypes(own);

        if (rooted)
        {
            context.Conflict(ComparisonFailureKind.Shape);
        }

        types.Clear(); // A nested result decided above reused the lists.
        this.resultValues.Clear();
        if (common is not null && context.Outcome == JoinOutcome.Undecided)
        {
            types.Add(common);
            this.resultValues.Add(null);
        }
        else
        {
            // SPEC 23.1.2 (rule W): the verdict before the sources, as BindWithoutType takes a held join's: a join whose formation found
            // a cause rests on it (DecideRest), so BindWaitedSources rests on it each waited source that awaits only a Type (Never), no
            // record.
            context.DecideRest();
            this.BindWaitedSources(node, context, null);
        }

        return false;
    }

    // SPEC 10.5.1, 10.2.1 (JoinOwnTypeRows; R7-M221): at a join that decides as a root, each waiting part its formation gathered from
    // `start` without a Type takes its own (OwnType: a nested call resolved alone, no expected result, its own literals defaulting; an anonymous
    // function bound with no expected Type; its join no longer collects, so it is at no classified position). `result`: the `objref/U` at
    // which the join is one value of its sources' common Type (TargetAt), null for any other root. A nested join reached
    // meanwhile closes its own range above. Returns whether one was gathered.
    private bool TakeOwnTypes(int start, BoundType? result)
    {
        var taken = false;
        for (var i = start; i < this.ownTypeParts.Count; i++)
        {
            if (this.ownTypeParts[i] is (var part, null, _))
            {
                taken = true;
                _ = this.OwnType(part, this.ConstraintScope(part), result);
            }
        }

        return taken;
    }

    // SPEC 23.1.2 (rule W; R7-M221; F's ruling 197): where a waited source's core failed, bound apart from the forms that deliver it
    // (its root's take or OwnType, among others), those forms, bound while it waited and so holding no
    // read of it, rest on it
    // now, each on its operand from the core out, as they would had it been bound in place: their readers, the join and its consumers,
    // read a failed input. False, writing nothing, for a source that is its own core, whose core did not fail or that has a cause of its
    // own (HasFailureCauses).
    private bool RestOnFailedCore(Koto source)
    {
        var core = PartCore(source);
        if (ReferenceEquals(core, source) || !this.PartFailed(core) || this.HasFailureCauses(source))
        {
            return false;
        }

        for (var form = core; !ReferenceEquals(form, source); form = form.Parent!)
        {
            this.CompleteDependent(form.Parent!, form);
        }

        return true;
    }

    // SPEC 14.9.2 step 3: binds a source that waited at `type` (null: its defaults). Returns the Type the source supplies, null when it
    // fails.
    private BoundType? BindWaiting(Koto source, BoundType? type)
        => this.BindNode(source, this.ConstraintScope(source), type) is null ? null : this.SuppliedType(source);

    // SPEC 14.9.2 step 2: the candidates of a join, Never supplying none: a source that awaits its position supplies none and is checked
    // by its late Type (BindWaitedSources), with or without a fixed Target Result Type; a source that waited unbound supplies none either;
    // what a failed source (PartFailed) rests on (RestInput) is the join's cause, on which it rests at its verdict (SPEC 23.1.2; rule W,
    // DECISIONS BU-79): unbound it is no candidate; typed, a nested join that completed with the Type its other sources formed
    // (DecideResult), it supplies that Type as a clean one does (nested results propagate the same way), so the Type at which this join
    // checks it is one it took part in. Any other unbound source makes the join pending. Each candidate's source node is `values`'
    // element at its index. Returns whether a source awaits.
    private bool ResultCandidates(ResultContext context, List<BoundType> types, List<Koto?> values)
    {
        var awaiting = false;
        for (var i = 0; i < context.Sources.Count; i++)
        {
            if (context.Sources[i] is not { } source)
            {
                var deferred = context.SourceNodes[i] is { } node && this.Deferred(node);
                awaiting |= deferred;
                if (!deferred && context.SourceNodes[i] is { } failed && this.PartFailed(failed))
                {
                    context.RestOn(this.RestInput(failed));
                }
                else
                {
                    context.Pending |= !deferred;
                }
            }
            else if (!ReferenceEquals(source, BoundType.Never))
            {
                var awaits = context.SourceNodes[i] is { } node && this.AwaitsPosition(node);
                awaiting |= awaits;
                if (!awaits)
                {
                    if (context.SourceNodes[i] is { } typed && this.PartFailed(typed))
                    {
                        context.RestOn(this.RestInput(typed));
                    }

                    types.Add(source);
                    values.Add(context.SourceNodes[i]);
                    context.HasTyped = true;
                }
            }
        }

        return awaiting;
    }

    // SPEC 14.9.2 steps 3 and 4, 23.1.2 (DECISIONS BU-43, R7-M342): the one pass that binds a join's waited sources, each once, a waited
    // aggregate as a whole that adapts its parts to its element Type (BindWaited), and fits every source (FitSources). At `type`, the Target
    // Result Type the join or its position decided (a failed join's too), or the Type step 2 formed so far (DecideResult, which calls the two
    // halves: BindWaited forms it over the waited sources too): a source that waited is bound at it (step 3, BindWaiting) unless bound already
    // (by its call), which checks its literals, a bound one that bare acquisition
    // only named takes its one operation, its Reborrow where `type` keeps its exclusive reference (RefusesReborrow; the join rests on a
    // refused one), else its late adaptation, and a source fits `type` whoever bound it
    // (step 4). A bound one that awaits, or does not fit as it is, takes it when its late Type fits (U1.6g (b)); a source that does not
    // await, one that waited included, fails at itself otherwise, by its fit's own failure (the join resting on it). With no Type, the join having failed
    // (Conflict, Dependent) or formed nothing: a waited source bound already keeps its Type, one holding a literal takes its defaults,
    // one holding a part that awaits its call is bound alone, and one holding a join that waited (HoldsWaitedResult) is bound so that
    // the join honours its outcome (DecideWaiting); under a failed join, a source holding none of them rests on the join's record or
    // cause (BindWithoutType). A waited source over a failed core (its root's take's among them) rests on it at any Type
    // (RestOnFailedCore). The first misfit is returned. A typed position inside the sources at a borrowed element is the sources' own
    // (SPEC 3.6, 14.2.1; PLAN G924 R8): each source adapts its part there, and a value join at `ref/U` is decided at U by its expected
    // Type (Materialization).
    private BoundType? BindWaitedSources(Koto node, ResultContext context, BoundType? type)
        => this.FitSources(node, context, this.BindWaited(node, context, type));

    // SPEC 14.9.2 steps 2 and 3 (PLAN G2947): the pass's first half: each source that waited is bound, once. At the Target Result Type, or
    // for a join that failed at its position's; at step 2's Type, which the join forms, as a part of the place it is (PlaceWaited), its Type
    // then taking part in step 2 as a typed source's does; with no Type, alone (BindWithoutType). Returns the Type every source is fitted to.
    private BoundType? BindWaited(Koto node, ResultContext context, BoundType? type)
    {
        var (typed, failed) = (type, context.Outcome is JoinOutcome.Conflict or JoinOutcome.Dependent);
        for (var i = 0; i < context.Sources.Count; i++)
        {
            if (context.Sources[i] is not null || context.SourceNodes[i] is not { } source)
            {
                continue;
            }

            // SPEC 23.1.2 (rule W): one over a failed core rests on it, also where its own form still waits. One bound since it waited is fitted alone.
            var waits = this.WaitsUnbound(source, out var held);
            var rests = (waits || HirTables.TypeOf(source) is null) && !held && this.RestOnFailedCore(source);
            if (rests || !waits)
            {
                continue;
            }

            if (type is null)
            {
                _ = this.BindWithoutType(source, failed ? this.RestInput(node) : null, out _);
            }
            else if (context.Target is not null || failed)
            {
                this.BindWaiting(source, type);
            }
            else if (this.PlaceWaited(source, this.WaitedTypeAt(source, context.Position, typed), type, PlaceAt(node), out var own) is { } formed)
            {
                type = formed;
                context.Sources[i] = own; // A Type of its own, fitted as a typed source's is.
            }
        }

        return type;
    }

    // SPEC 14.9.2 step 3, 23.1.2: whether a part is still to be bound at its position: one that waits (Deferred), or that holds a join that
    // waited, which honours its outcome there (HoldsWaitedResult, `held`), so what that one awaits is not read again.
    private bool WaitsUnbound(Koto part, out bool held)
    {
        held = this.HoldsWaitedResult(part, null);
        return (held && HirTables.TypeOf(part) is null) || this.Deferred(part);
    }

    // SPEC 14.9.2 steps 2-3, 4.3.1 Places, 6.5.2, 15.3.6 (PLAN G2947): a waited part of `whole`, whose places form its Type, bound at its
    // place: `typed`, the Type that the place has from its typed parts (null: the part is taken bare, WaitedTypeAt), is what the part's form is checked against, whatever another waited one gave
    // the place's Type so far (`place`; "independently of source order"), and the Origins of the part's Type, `own`, are regions of the part's
    // own (FormOfPlace), bounded by what it is made of, as a typed part's are its own. Returns the place's Type formed over it too, as step 2 forms it
    // over typed parts (SelectCommonType); null for a part that fails, or whose Type forms none with the place's, which its fit reports. Only a part
    // that waits is asked (WaitsUnbound).
    private BoundType? PlaceWaited(Koto part, BoundType? typed, BoundType place, PlaceSite whole, out BoundType? own)
    {
        var (core, asks) = (PartCore(part), this.placeAsks);
        own = this.BindWaiting(part, typed is null ? null : this.FormOfPlace(typed, core, whole));
        if (own is null)
        {
            return null;
        }

        if (this.placeAsks != asks && whole.Root is { } root)
        {
            this.placeRoots[SourceRef.Of(root)] = this.placeRoots.GetValueOrDefault(SourceRef.Of(root)) with { Asked = true };
        }

        this.FixCallRegions(core, HirTables.TypeOf(core), null, [], []);
        this.resultTypes.Clear();
        this.resultTypes.Add(place);
        this.resultTypes.Add(own);
        var formed = this.SelectCommonType(this.resultTypes, this.ConstraintScope(whole.Site.Node!), whole, out _);
        this.resultTypes.Clear();
        return formed;
    }

    // The pass's second half (BindWaitedSources): each source's fit to `type`, a waited one that is bound (BindWaited) by the Type it took. Returns
    // the first misfit.
    private BoundType? FitSources(Koto node, ResultContext context, BoundType? type)
    {
        BoundType? failed = null;
        for (var i = 0; i < context.Sources.Count; i++)
        {
            if (context.SourceNodes[i] is not { } source || ReferenceEquals(context.Sources[i], BoundType.Never))
            {
                continue;
            }

            var waited = context.Sources[i] is null;
            if (!waited && type is not null && this.RefusesReborrow(source, type))
            {
                context.Sources[i] = null; // SPEC 3.5.1, 23.1.2: a named source whose Reborrow at `type` is refused supplies nothing.
                context.RestOn(this.RestInput(source));
                continue;
            }

            var awaits = !waited && type is not null && this.AwaitsPosition(source);
            var fit = default(ComparisonFailure);
            if (!waited && (type is null || (!awaits && this.FitsJoin(context, context.Sources[i]!, type, node, out fit))))
            {
                continue;
            }

            bool fits;
            Koto? failedConversion = null;
            var own = waited ? this.SuppliedType(source) : context.Sources[i]; // A source that waited has the Type it took at `type`.
            if (!waited)
            {
                // U1.6g (b), SPEC 7.7.4, 23.1.2: a bound part that does not fit takes the Type through its late adaptation (an Item by
                // erasure); one that cannot is its own record, at the part, on which the join rests, as a waited part's misfit is. A
                // Closure or Function Item converts to a Function Type only by its erasure, whose outcome is that record's fact
                // (ErasePart, R4-M161): a late Type that fits applies its conversions (TryPropagate), and the first that fails, its
                // Origin and Loan contract judged there alone (SPEC 15.6.1), is the record the join rests on; one that does not fit
                // structurally is converted here for its record. A resting join's bound parts keep their records (DecideWaiting's
                // contract, rule W: DECISIONS BU-79, G368 (1)); a Conflict join's own record stands for its sources.
                // R7-O1: a part whose only misfit is Origin positions fits, its positions rows of the body that A5 judges once: at a
                // Target Result Type known before the sources bind (context.Target: step 1's declared or parameter Type, or a written
                // array shape's) at the source's value, by step 4's check of every source (DecideResult), so here by its late Type's
                // structure alone (TryPropagate); at step 2's common Type decided at the join, as the join's own fit forms them (CheckTypeUse
                // at `node`: one row per relation), which judges first there, the late adaptation only a source whose structure misfits.
                var joined = !awaits && context.Target is null;
                fits = ((!joined || !this.FitsStructurallyAt(own!, type!, node, out _)) && this.TryPropagate(source, type!, node, out failedConversion)) ||
                    (joined && this.CheckTypeUse(own!, type!, node, OriginVariance.Covariant, out fit));
            }
            else
            {
                // SPEC 14.9.2 step 4, 15.6.1: at a Target Result Type a waited source fits as a bound one does, at its value, by rows (DecideResult's
                // check there, one row per relation): the Target may name regions of a place whose bounds this source gives.
                fits = own is not null && (type is null || (context.Target is not null ? this.FitsValueAt(own, type, source, out fit)
                    : this.FitsJoin(context, own, type, node, out fit) || this.CheckTypeUse(own, type, node, OriginVariance.Covariant, out fit)));
            }

            if (failedConversion is not null)
            {
                context.RestOn(failedConversion);
            }
            else if (!fits && !awaits && own is not null && context.Outcome != JoinOutcome.Conflict)
            {
                if (own.Kind is BoundTypeKind.Closure or BoundTypeKind.FunctionItem && type!.Kind == BoundTypeKind.Function)
                {
                    if (this.ErasePart(source, own, type))
                    {
                        this.Record(source, BindingRequirement.Internal, []); // TryPropagate failed this erasure: one holding here leaves the join on no record.
                    }
                }
                else
                {
                    this.FailMismatch(source, source, own, type!, fit);
                }

                context.RestOn(source);
            }

            context.Sources[i] = this.SuppliedType(source);
            if (this.PartFailed(source))
            {
                context.RestOn(this.RestInput(source)); // U1.6h site 6: a source, waited or bound, that fails when its join decides is its cause, not pending.
            }
            else
            {
                context.Pending |= context.Sources[i] is null;
            }

            failed ??= fits ? null : context.Sources[i];
        }

        return failed;
    }

    // SPEC 14.9.2 step 2, 15.6.5 (PLAN G1997): whether a source fits the Type its join decided as it is. A fit that holds with a body chain
    // the premises prove, as they prove two raw borrows equal, leaves its rows as the join's own fit does (CheckTypeUse at `node`: one row
    // per relation); where each source's own check at its value leaves them, at a Target Result Type (DecideResult) and at a Closure's
    // inferred result (FitResultSources), the join leaves none. A source whose fit does not hold still leaves its rows at `node` at a
    // Closure's inferred result (BindWaitedSources).
    private bool FitsJoin(ResultContext context, BoundType source, BoundType type, Koto node, out ComparisonFailure failure)
        => this.FitsTypeAt(source, type, node, out failure) &&
            (!this.fitLeavesRows || context.Target is not null || node is FunctionKoto || this.CheckTypeUse(source, type, node, OriginVariance.Covariant, out failure));

    // SPEC 14.9.2 step 3, 23.1.2 (DECISIONS BU-43, R7-M292): a waited part of a root that decided no Type, bound once: one that holds a
    // join that waited (HoldsWaitedResult) is bound so that the join honours its outcome (DecideWaiting), and one holding a literal
    // (Literal: it takes its defaults) or a part that awaits its call (Call: a call, anonymous function, Case or Reference, bound alone)
    // is bound with no Type, its own checks reading no input of its root (SPEC 23.1.2: each independent failure is reported); every other
    // part that still waits (Deferred), awaiting only the Type the others supply (Never: Never parts, empty literals) or holding parts
    // bound since, is bound with no Type where its root formed nothing (`failure` null), else rests on `failure`, its root's record or
    // cause (CompleteDependent) (HoldsWaitedResult rests a held join that still waits on `failure` first). Returns whether it was bound,
    // with the Type it took; false for a part neither held nor waiting, or one that rests.
    private bool BindWithoutType(Koto part, Koto? failure, out BoundType? type)
    {
        type = null;
        var held = this.HoldsWaitedResult(part, failure);
        if (!held && !this.Deferred(part))
        {
            return false;
        }

        if (failure is null || held || (this.AwaitsFor(part) & (Awaiting.Literal | Awaiting.Call)) != 0)
        {
            type = this.BindWaiting(part, null);
            return true;
        }

        this.CompleteDependent(part, failure);
        return false;
    }

    // SPEC 14.9.2 step 3: the Type an expression that awaits takes at `target`; null when it cannot take it. Its writes and a part's
    // failed check (FitChecked) are dropped: the caller judges the Type.
    private BoundType? LateTypeOf(Koto node, BoundType target)
    {
        var (writes, adaptations) = (this.lateWrites.Count, this.lateAdaptations.Count);
        var checkedPart = this.trialChecked;
        var late = this.LateType(node, target);
        this.TruncateLate(writes, adaptations);
        this.trialChecked = checkedPart;
        return late;
    }

    // SPEC 14.9.2 step 3, 3.8, 15.6.1: an expression that awaits its position, or a bound one that misfits it, takes `target` when its late
    // Type fits it at `use` by its structural part: its writes and its adaptations are applied, each Closure or Function Item converted,
    // each other part leaving its differing Origins as rows (AdaptAtPosition), never a misfit here; `failedConversion` is the first part
    // whose conversion failed, its own record (SPEC 7.7.4, 15.6.1, 23.1.2). A part's failed check there (FitChecked) is its misfit,
    // not a candidate's reason: dropped at exit.
    private bool TryPropagate(Koto node, BoundType target, Koto use, out Koto? failedConversion)
    {
        failedConversion = null;
        var (writes, adaptations) = (this.lateWrites.Count, this.lateAdaptations.Count);
        var checkedPart = this.trialChecked;
        try
        {
            if (this.LateType(node, target) is not { } late || !this.FitsStructurallyAt(late, target, use, out _))
            {
                return false;
            }

            for (var i = writes; i < this.lateWrites.Count; i++)
            {
                Complete(this.lateWrites[i].Node, this.lateWrites[i].Type);
            }

            for (var i = adaptations; i < this.lateAdaptations.Count; i++)
            {
                var (part, type) = this.lateAdaptations[i];
                if (!this.AdaptAtPosition(part, HirTables.TypeOf(part)!, type))
                {
                    failedConversion ??= part;
                }
            }

            return true;
        }
        finally
        {
            this.TruncateLate(writes, adaptations);
            this.trialChecked = checkedPart;
        }
    }

    // Removes the late writes and adaptations appended after the given counts.
    private void TruncateLate(int writes, int adaptations)
    {
        this.lateWrites.RemoveRange(writes, this.lateWrites.Count - writes);
        this.lateAdaptations.RemoveRange(adaptations, this.lateAdaptations.Count - adaptations);
    }

    // SPEC 10.2, 7.7.4, 15.6.1: a bound part takes the Type at its position as a Tuple argument's part does: a Closure or Function Item by
    // its erasure, decided once, now, as at a selected call (ErasePart), any other part by its one implicit operation (ExpectedAdaptation),
    // what that delivers taking the use-site fit at the position's Type as a source does at a Type known first (FitsValueAt at the form
    // that delivers the part, ResultSourceForm, as in DecideResult's step 4, so that a relation both meet is one row; R7-O1: its Origin
    // positions are rows A5 judges). False when the erasure, the acquisition or its located limits (no fit formed then, rule W, as
    // JudgeCallFit) or that fit failed: the part's own record.
    private bool AdaptAtPosition(Koto part, BoundType actual, BoundType type)
    {
        if (actual.Kind is BoundTypeKind.Closure or BoundTypeKind.FunctionItem && type.Kind == BoundTypeKind.Function)
        {
            return this.ErasePart(part, actual, type);
        }

        var delivered = this.ExpectedAdaptation(part, actual, type, this.ConstraintScope(part)); // The selected destination writes its own row.
        if (delivered is null || this.FitsValueAt(delivered, type, ResultSourceForm(part), out var failure))
        {
            return delivered is not null;
        }

        this.FailMismatch(part, part, delivered, type, failure);
        return false;
    }

    // SPEC 14.9.2 steps 1 and 3, "nested results propagate the same way": a clean bound join that is no one value (HoldsOwnerValue) is
    // taken through its sources where its own Type misfits its position's structural part (as the read Type its references end in, or
    // `ref/U` over its own U): each source is read or borrowed there as at a Type known first, and the join is of that Type (LateType;
    // TryPropagate writes it, each source taking its use-site fit, AdaptAtPosition). At a call it ranks by its sources (FitTyped).
    private bool ThroughSources(Koto node, BoundType target)
        => PartCore(node) is var core && DeliversResult(core) && !this.PartFailed(core) && HirTables.TypeOf(core) is { } own &&
            !this.FitsStructuralPart(own, target) && !this.HoldsOwnerValue(core, target);

    // SPEC 14.9.2 steps 1 and 3: whether a bound part takes its position's Type instead of keeping its own: one that awaits its position,
    // or a clean join taken through its sources (ThroughSources). PropagateBound, which writes it, and a value call's wait for its solve
    // (WaitsForValueCallSolve) read it; FitTyped reads its two halves apart, the second ranked by its sources (FitsJoin).
    private bool TakesPosition(Koto part, BoundType type) => this.AwaitsPosition(part) || this.ThroughSources(part, type);

    // A bound part that takes its position's Type (TakesPosition) takes `type` when it fits it, before its consumer checks it; its Type,
    // null when unbound.
    private BoundType? PropagateBound(Koto part, BoundType? type)
    {
        if (type is not null && HirTables.TypeOf(part) is not null && this.TakesPosition(part, type))
        {
            this.TryPropagate(part, type, part, out _);
        }

        return HirTables.TypeOf(part);
    }

    // A part at its position's Type: one that waited is bound at it (BindWaiting), a bound one that awaits takes it (PropagateBound).
    private BoundType? RequireAtPosition(Koto part, BindingScope scope, BoundType type)
    {
        if (this.Deferred(part))
        {
            this.BindWaiting(part, type);
        }

        this.PropagateBound(part, type);
        return this.RequireType(part, scope, type);
    }

    // The Type at `target` and the writes that give it; a part that does not await keeps its own Type and is not written.
    private BoundType? LateType(Koto node, BoundType target)
    {
        if (ReferenceEquals(HirTables.TypeOf(node), BoundType.Never) || (this.SuppliedType(node) is null && this.PartFailed(node)))
        {
            // SPEC 3.8: a Never expression fits; the literal around it takes its position's Type. SPEC 23.1.2 (rule W, DECISIONS BU-79): so does a
            // failed part that supplies no Type, which takes no part in what its whole awaits either (SourcesAwait); a misfit is another part's.
            return target;
        }

        var bound = !this.AwaitsCall(node) && !this.AwaitsPosition(node) && !this.Deferred(node);
        var read = bound && this.ThroughSources(node, target);
        if (DeliveredOperand(node) is { } operand && (!bound || read || !IsGroup(node) || this.IsBarePlace(node)))
        {
            return this.LateWrite(node, this.LateType(operand, target));
        }

        if (bound && !read)
        {
            // A bound part takes its one operation; one holding what its call completed is formed from its parts below. A Place's is at the
            // Place, as at a Type known first; a value's is at its outermost group, which keeps the value's Type: the operation reads the
            // value there, and its row is the group's (AdaptationRows).
            return this.LateAdaptation(node, target);
        }

        var kind = this.KindOf(node);
        var late = node switch
        {
            TupleLiteralKoto tuple => this.LateTupleType(tuple, target),
            ArrayLiteralKoto array => this.LateArrayType(array, target),
            DictionaryLiteralKoto dictionary => this.LateDictionaryType(dictionary, target),
            _ when IsUnfittedLiteral(node) => this.FitsInputLiteral(node, target, this.ConstraintScope(node)) ? target : null, // A waiting literal.
            _ when kind is PartKind.Function or PartKind.Case or PartKind.Call or PartKind.Reference => // One waiting for its call, fitted as
                // an argument part at this position's Type (SPEC 10.5.1: a header, a reference at S, a call or Case by its resolution there),
                // and completed by its call at it.
                this.FitArgumentPart(node, target, this.ConstraintScope(node), node, out _) == CandidateApplicability.Inapplicable ? null : target,
            _ => DeliversResult(node) ? this.LateResultType(node, target) : null,
        };

        return this.LateWrite(node, late);
    }

    // SPEC 14.9.2 step 3, 10.2 (DECISIONS BU-43): a bound part that does not await keeps its own Type where that fits the target, and
    // otherwise takes the target as a Tuple argument's part does, by its erasure's structural part (ErasureSignatureFits, every
    // pre-selection fit's, read the same before selection and after it: SPEC 15.6.1, ArgFlow ruling 184) or its one implicit
    // operation, written when the whole fits (AdaptAtPosition), where the erasure's conversion judges its Origin and Loan contract. The
    // operation is formed from the part's own Type, as AdaptAtPosition forms it, so it replaces one an inner join's decision took (SPEC
    // 10.2: one row, never a chain).
    private BoundType? LateAdaptation(Koto node, BoundType target)
    {
        var supplied = this.SuppliedType(node);
        if (supplied is null || HirTables.ErasedType(node) is not null || this.FitsType(supplied, target))
        {
            return supplied;
        }

        var actual = HirTables.TypeOf(node)!;

        // AdmitsAt's formula, its terms in the other order so that the delivered Type is reused: AdaptedAt's null is no operation only where
        // the structural part misfits; where it fits, a formed Reborrow may deliver its input (its Origin unchanged: Shortened, a
        // Temporary's), so the part takes the target.
        var scope = this.ConstraintScope(node);
        var adapted = this.AdaptedAt(actual, target, node, scope);
        if (adapted is null && !this.FitsStructuralPartAt(actual, target, node, scope))
        {
            return actual; // No implicit operation.
        }

        this.lateAdaptations.Add((node, target));
        return adapted ?? actual;
    }

    // Records the write of a late Type to a bound node; a waiting one, which a call's waiting join holds (ClassifiedByCall), is bound at
    // its join's decision instead.
    private BoundType? LateWrite(Koto node, BoundType? late)
    {
        if (late is not null && HirTables.TypeOf(node) is not null)
        {
            this.lateWrites.Add((node, late));
        }

        return late;
    }

    private BoundType? LateTupleType(TupleLiteralKoto tuple, BoundType target)
    {
        if (!TupleShapeAt(tuple, target))
        {
            return null;
        }

        var parts = this.RentTypes(tuple.Elements.Count);
        try
        {
            for (var i = 0; i < tuple.Elements.Count; i++)
            {
                if (this.LateType(tuple.Elements[i], ExpectedChild(tuple, i, target)!) is not { } part)
                {
                    return null;
                }

                parts[i] = part;
            }

            return this.types.Tuple(parts.AsSpan(0, tuple.Elements.Count));
        }
        finally
        {
            this.typeScratch.Return(parts, clearArray: true);
        }
    }

    // SPEC 4.3: an array literal of the target's shape takes the target's element Type when every element fits it. One waiting unbound,
    // or a list literal its elements typed as Array<T>, has the shape it constructs at the target: a list literal an Array or a fixed
    // array of its count, a fill a fixed array of its length (SPEC 4.3.1, 4.3.3; DECISIONS BU-43).
    private BoundType? LateArrayType(ArrayLiteralKoto array, BoundType target)
    {
        if (!this.ArrayShapeAt(array, target))
        {
            return null;
        }

        for (var i = 0; i < array.Elements.Count; i++)
        {
            if (!this.LateFits(array.Elements[i], ExpectedChild(array, i, target)!))
            {
                return null;
            }
        }

        return target;
    }

    // SPEC 4.3: whether an array literal has the target's shape: its own fixed array's, or the one it constructs there (ConstructsAt).
    private bool ArrayShapeAt(ArrayLiteralKoto array, BoundType target)
        => target.Components.Count == 1 &&
            (HirTables.TypeOf(array) is { Kind: BoundTypeKind.FixedArray } own ? SameArrayShape(own, target) : this.ConstructsAt(array, target));

    // The shape a waiting array literal constructs at the target (SPEC 4.3.1, 4.3.3); its length agrees with a length atom (G814 rule L).
    private bool ConstructsAt(ArrayLiteralKoto array, BoundType target)
    {
        if (target.Kind != BoundTypeKind.FixedArray)
        {
            return array.FillLength is null && target.Kind == BoundTypeKind.Array && ReferenceEquals(target.Symbol, this.Library.DynamicArray);
        }

        return target.LengthExpression is { ContainsOpenSlot: true } || (HirTables.FillCount(array) is not { } count
            ? array.FillLength is null && target.LengthExpression is null && target.Length == array.Elements.Count
            : count.IsConstant ? target.LengthExpression is null && target.Length == count.Value : ReferenceEquals(target.LengthExpression, count));
    }

    // SPEC 12.4.3: a dictionary literal takes the target's key and value Types when every key and value fits them, also one waiting.
    private BoundType? LateDictionaryType(DictionaryLiteralKoto dictionary, BoundType target)
    {
        if (HirTables.TypeOf(dictionary) is { Kind: not BoundTypeKind.Dictionary } || target.Kind != BoundTypeKind.Dictionary || target.Components.Count != 2)
        {
            return null;
        }

        for (var i = 0; i < dictionary.Entries.Count; i++)
        {
            if (!this.LateFits(dictionary.Entries[i].Key, ExpectedChild(dictionary, 0, target)!) || !this.LateFits(dictionary.Entries[i].Value, ExpectedChild(dictionary, 1, target)!))
            {
                return null;
            }
        }

        return target;
    }

    // Whether an element or entry of a late literal fits its place by its structural part (TryPropagate applies it).
    private bool LateFits(Koto part, BoundType target) => this.LateType(part, target) is { } late && this.FitsStructurallyAt(late, target, part, out _);

    // SPEC 14.9.2: nested results propagate the same way; each value source of an awaiting result target, or of a join taken through its
    // sources (ThroughSources), takes the target Type, fitted by its structural part only (also a pre-selection trial, FitTyped): its
    // Origins take the use-site fit where the late Type is applied (AdaptAtPosition).
    private BoundType? LateResultType(Koto node, BoundType target)
    {
        var context = this.resultContexts[node];
        for (var i = 0; i < context.Sources.Count; i++)
        {
            if (!ReferenceEquals(context.Sources[i], BoundType.Never) &&
                (this.LateType(context.SourceNodes[i]!, target) is not { } source || !this.FitsStructuralPartAt(source, target, node, this.ConstraintScope(node))))
            {
                return null;
            }
        }

        return target;
    }
}
