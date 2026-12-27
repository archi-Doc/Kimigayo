// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// A join's parts (SPEC 14.9.2 step 2; DECISIONS R4-M134, BU-43, R7-M309): where no source supplies a candidate, the join holds a whole
// or a nested join that still waits holds a typed part (HoldsTypedJoin), the common Type is formed part by part over the sources other
// than Never, by Places' formation: a join's tree is one search.
// - Responsibility: the parts at one position of a join, a range of positionParts (Binding.ArgumentKinds.Positions.cs): its sources
//   other than Never, through the forms that deliver them and the selections, `do` and `loop` none of whose sources supplies a
//   candidate (AddResultPart); a join's judgement by Places' formation (JudgeOwn, FormPlaces), its root's judgement of its tree
//   (JudgeNested); the one walk to the parts a source holds, a held join among them (AddHeldParts).
// - Inputs: the parts' bound Types, the literals still waiting unbound, the results' recorded sources (ResultContext).
// - Outputs: a judged join's outcome (Conflict with its kind, Dependent) and the Type its formation gives.
// - Invariants: a part of Type Never is no part; a failed part is no part either (the join rests on it); the walk binds nothing and
//   removes the parts it appended; the waiting parts the formation gathers at a position with no Type (ownTypeParts) are taken by its
//   join's root decision or dropped (AwaitsByParts, JudgeHeld).
// - Prohibitions: no record here but one: a held join judged Conflict writes its own record once, by its kind (FailJoin;
//   ReportHeldConflicts, as DecideWaiting does); otherwise the join (AwaitsByParts) and the argument walks decide what the Type is to them.
public sealed partial class Binding
{
    // The scratch of a position's typed Types or literal defaults, used by one SelectCommonType at a time.
    private readonly List<BoundType> partTypes = new();

    // The parts a source holds at its positions (PLAN G368 (3)), appended by the one held-part walk (AddHeldParts) for its readers
    // (HoldsWaitedResult, JudgeHeld, ReportHeldConflicts); each reader closes its own range, so a nested walk's range
    // stacks above it.
    private readonly List<Koto> heldParts = new();

    // SPEC 14.9.2 step 3, 10.5.1, 10.2.1 (JoinOwnTypeRows; R7-M221): the parts that give the places without a typed part their Types,
    // gathered by their formation (FormPlaces: DefaultsType, OneSourceType), which binds nothing: a place's literals, each with the
    // default that the place takes, or its waiting calls (constructions included, else anonymous functions), each with the place's Type,
    // or with none where only its own binding tells it. The join that decides as a root binds the latter and forms its places again
    // (TakeOwnTypes); a call's step after selection takes the own Type of each (SlotSolution.DefaultParts). Each reader closes its own
    // range (CloseOwnTypes).
    // They are not SlotSolution's `ownTypes` (PLAN G1266, DECISIONS BU-268): those calls have taken their own Types already and are
    // gathered with their positions' patterns and arguments as a candidate's late evidence (InferGathered); these still await, and their
    // join resolves them (OwnType).
    private readonly List<(Koto Part, BoundType? Type)> ownTypeParts = new();

    // The child positions of aggregate parts of one shape: a Tuple's elements, an array's or fill's element, a Dictionary's key and value.
    private static int ShapeChildren(Koto shape) => shape switch
    {
        TupleLiteralKoto tuple => tuple.Elements.Count,
        DictionaryLiteralKoto => 2,
        _ => 1,
    };

    // The `i`-th source a join delivers as its result: a source other than Never, read by its results' parts (AddResults) and its
    // rest (RestValue).
    private static Koto? DeliveredSource(ResultContext context, int i)
        => ReferenceEquals(context.Sources[i], BoundType.Never) ? null : context.SourceNodes[i];

    // SPEC 14.9.2: a Tuple, array, fill or Dictionary literal part whose Type is formed by its own parts: one waiting unbound or holding
    // a part that awaits its position. A failed part (PartFailed) is no waiting part: the position it is at has no Type formed part by
    // part (BU-9: a literal is bound once).
    private bool IsAggregatePart(Koto part)
        => LiteralPartCount(part) >= 0 && !this.PartFailed(part) &&
            (HirTables.TypeOf(part) is null || this.AwaitsPosition(part));

    // Adds a part at a position: none for Never; the operand of the forms that deliver it; a result target that supplies no candidate
    // through its sources other than Never (nested results propagate the same way), unless it failed (PartFailed): a failed join is one
    // part, no waiting part (BU-9 r1), on whose record the join rests.
    private void AddResultPart(Koto part)
    {
        if (ReferenceEquals(HirTables.TypeOf(part), BoundType.Never))
        {
            return;
        }

        if (DeliveredOperand(part) is { } operand)
        {
            this.AddResultPart(operand);
            return;
        }

        // A join decided Waiting (WaitingResult) is a waiting part by its outcome (BoundSince's Waiting row, DECISIONS BU-87): asked
        // first, the decided fact spares the subtree walk.
        if (DeliversResult(part) && !this.PartFailed(part) && (this.WaitingResult(part) is not null || this.AwaitsPosition(part) || this.Deferred(part)))
        {
            this.AddResults(part);
            return;
        }

        this.positionParts.Add(part);
    }

    // Adds a result target's results, the sources it delivers, as parts at its own position.
    private void AddResults(Koto join)
    {
        var context = this.resultContexts[join];
        for (var i = 0; i < context.Sources.Count; i++)
        {
            if (DeliveredSource(context, i) is { } source)
            {
                this.AddResultPart(source);
            }
        }
    }

    // SPEC 14.9.2 step 2, 23.1.2 (DECISIONS BU-43): a join's own judgement, by one formation over its own results (FormPlaces),
    // nested joins flattened where they are clean and one failed part each where they are not. A conflict among its typed parts or
    // shapes is its own, found at any position (Conflict), unless under a call's argument probe it waits for its call (ConflictWaits,
    // U1.6g); else its first failed part is its cause (RestOn), on which it rests at its verdict (DecideRest). A conflict among
    // literal defaults, or a standing Type's disagreement with a place below it (Standing, SPEC 4.3.1 P1), is reported (`rooted`), not
    // judged: neither is fixed before outer constraints (step 3; P3), so it is the whole's root's (AwaitsByParts); a standing one
    // is not reported where a decider judges the join's places (AtClassifiedPosition). Idempotent: called at the join's own decision and again
    // by its root (JudgeNested). Returns the Type formed over the parts that are no conflict and no failure, null when none or when its
    // conflict waits for its call (ConflictWaits).
    private BoundType? JudgeOwn(Koto join, ResultContext context, out bool rooted)
    {
        var start = this.positionParts.Count;
        this.AddResults(join);
        var conflict = PartsConflict.None;
        var failure = ComparisonFailureKind.None;
        Koto? cause = null;
        var common = this.FormPlaces(start, this.positionParts.Count, this.ConstraintScope(join), PlaceAt(join), ref conflict, ref failure, ref cause);
        this.ClosePosition(start);
        var waits = (failure != ComparisonFailureKind.None || (conflict & PartsConflict.Standing) != 0) && this.ConflictWaits(join);
        rooted = (conflict & PartsConflict.Defaults) != 0 || ((conflict & PartsConflict.Standing) != 0 && !this.UnderArgumentProbe(join) && !this.DecidedLater(join, context));
        if (failure != ComparisonFailureKind.None && !waits)
        {
            context.Conflict(failure);
        }
        else if (cause is not null)
        {
            context.RestOn(cause);
        }

        return waits ? null : common;
    }

    // SPEC 14.9.2 (DECISIONS BU-43): the root's judgement of its tree before its own formation: each waiting join its waited sources hold,
    // through the forms that deliver them and the parts of Tuple, array and Dictionary literals (JudgeHeld), is judged again after its
    // own (JudgeOwn, post-order), so that a conflict among typed parts, functions a call completed since included, is recorded by the
    // innermost join whose own parts conflict and is one failed part of every enclosing formation.
    private void JudgeNested(Koto join, ResultContext context)
    {
        for (var i = 0; i < context.Sources.Count; i++)
        {
            if (context.Sources[i] is null && context.SourceNodes[i] is { } source)
            {
                this.JudgeHeld(source);
            }
        }
    }

    // SPEC 14.9.2 step 2 (DECISIONS R7-M309): whether a nested join that still waits (WaitingResult), for a leaf or with its conflict for
    // its call, holds a typed part (TypedPositionPart) at any depth. Nested results propagate the same way, so the join's own typed
    // sources are then not all the independently typable ones, and its Type is its tree's (DecideResult, AwaitsByParts).
    private bool HoldsTypedJoin(ResultContext context)
    {
        var start = this.positionParts.Count;
        for (var i = 0; i < context.Sources.Count; i++)
        {
            if (context.Sources[i] is null && context.SourceNodes[i] is { } source && this.WaitingResult(PartCore(source)) is not null)
            {
                this.AddResultPart(source);
            }
        }

        var holds = false;
        for (var i = start; i < this.positionParts.Count && !holds; i++)
        {
            holds = this.TypedPositionPart(this.positionParts[i].Node!) is not null;
        }

        this.ClosePosition(start);
        return holds;
    }

    // Rule W (DECISIONS BU-79; SPEC 23.1.2, 14.9.2): an unselected call's waiting join reports what its tree judged on its own. A held
    // join whose formation judged it Conflict (JudgeOwn) writes its own record, once, as DecideWaiting does; nothing else is written,
    // rested or bound. The walk is the held-part walk (AddHeldParts), entered at a waited source's outermost delivering form
    // (ResultSourceForm), and continues into a held join's waited sources.
    private void ReportHeldConflicts(Koto part)
    {
        var start = this.AddHeldParts(part);
        var end = this.heldParts.Count;
        for (var i = start; i < end; i++)
        {
            var held = this.heldParts[i];
            if (!DeliversResult(held) || HirTables.TypeOf(held) is not null || !this.resultContexts.TryGetValue(held, out var context) ||
                context.Outcome is not (JoinOutcome.Conflict or JoinOutcome.Waiting))
            {
                continue;
            }

            // SPEC 23.1.2 (B's E3a-2 ruling 10, R7-E3 E3c-2): a held part's join conflict is recorded only where the part holds no failure,
            // so its own earlier failure, the input this conflict rests on, keeps its record.
            if (context.Outcome == JoinOutcome.Conflict && this.RecordedFailure(held) == BindingRequirement.None)
            {
                this.FailJoin(held, context.ConflictKind);
            }

            for (var s = 0; s < context.Sources.Count; s++)
            {
                if (context.Sources[s] is null && context.SourceNodes[s] is { } source)
                {
                    this.ReportHeldConflicts(ResultSourceForm(source));
                }
            }
        }

        this.CloseHeldParts(start);
    }

    private void JudgeHeld(Koto part)
    {
        var start = this.AddHeldParts(part);
        var end = this.heldParts.Count;
        for (var i = start; i < end; i++)
        {
            if (this.WaitingResult(this.heldParts[i]) is { } waiting)
            {
                this.JudgeNested(this.heldParts[i], waiting);
                var own = this.ownTypeParts.Count;
                this.JudgeOwn(this.heldParts[i], waiting, out _);
                this.CloseOwnTypes(own); // A held join waits: the root's own formation gathers its parts again where they form nothing.
            }
        }

        this.CloseHeldParts(start);
    }

    // SPEC 14.9.2 (PLAN G368 (3)): the one walk to the parts a source holds at its positions, through the forms that deliver it
    // (DeliveredOperand) and a literal's parts (LiteralPart), appending each part it stops at, a held join among them,
    // to heldParts. Returns the range's start; the caller reads [start, end) and closes it (CloseHeldParts).
    private int AddHeldParts(Koto part)
    {
        var start = this.heldParts.Count;
        this.AppendHeldParts(part);
        return start;
    }

    private void AppendHeldParts(Koto part)
    {
        if (DeliveredOperand(part) is { } operand)
        {
            this.AppendHeldParts(operand);
            return;
        }

        var count = LiteralPartCount(part);
        if (count < 0)
        {
            this.heldParts.Add(part);
            return;
        }

        for (var i = 0; i < count; i++)
        {
            this.AppendHeldParts(LiteralPart(part, i, out _));
        }
    }

    private void CloseHeldParts(int start) => this.heldParts.RemoveRange(start, this.heldParts.Count - start);

    private void CloseOwnTypes(int start) => this.ownTypeParts.RemoveRange(start, this.ownTypeParts.Count - start);

    // Of the parts gathered from `own` on that give the Type of the open place from `start` on, the first of its own parts: those of the
    // places below it, which its formation gathers first, stand before it (OneSourceType).
    private int FirstGiver(int start, int own)
    {
        var first = this.ownTypeParts.Count;
        for (var i = this.positionParts.Count - 1; first > own && i >= start; i--)
        {
            first -= ReferenceEquals(this.positionParts[i].Node, this.ownTypeParts[first - 1].Part) ? 1 : 0;
        }

        return first;
    }

    // SPEC 10.5.1 (DECISIONS BU-43): whether a join's results hold a part that awaits its call (AwaitsCall).
    private bool HoldsPartAwaitingCall(Koto join)
    {
        var start = this.positionParts.Count;
        this.AddResults(join);
        var holds = false;
        for (var i = start; i < this.positionParts.Count && !holds; i++)
        {
            holds = this.AwaitsCall(this.positionParts[i]);
        }

        this.ClosePosition(start);
        return holds;
    }

    // The first aggregate part of [start, end), read through its grouping parentheses as AddPartsAt reads it (Core; SPEC 12.4.1), which
    // stands for the position's shape; null when there is none.
    private Koto? PartsShape(int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            var part = Core(this.positionParts[i]);
            if (this.IsAggregatePart(part))
            {
                return part.Node!;
            }
        }

        return null;
    }

    // A typed part of a position, PositionType's (neither a literal nor an aggregate, with a supplied Type): its Type, which its
    // evidence adapts (SlotSolution.InferAdaptedParts) and its fit fits by the typed row (FitsPosition); null for any other part.
    private BoundType? TypedPositionPart(Koto part)
        => !IsUnfittedLiteral(part) && !this.IsAggregatePart(part) ? this.SuppliedType(part) : null;
}
