// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A join's parts (SPEC 14.9.2 step 2; DECISIONS R4-M134, BU-43): where no source supplies a candidate, the common Type is formed part
// by part over the sources other than Never.
// - Responsibility: the parts at one position of a join, a range of positionParts (Binding.ArgumentKinds.Positions.cs): its sources
//   other than Never, through the forms that deliver them and the selections, `do` and `loop` none of whose sources supplies a
//   candidate (AddResultPart); the parts a child Type of Tuple, array, fill or Dictionary literals is formed from, by element (an
//   array's every element at its one element position), key and value (AddPartsAt); the common Type of a position's typed parts
//   (PositionType), with the standing check of an aggregate part's places beside them (PlaceType's, reported as Standing); the common
//   Type formed part by part (CommonTypeByParts); and a join's judgement by that formation (JudgeOwn), its root's judgement of its tree
//   (JudgeNested); the one walk to the parts a source holds, a held join among them (AddHeldParts).
// - Inputs: the parts' bound Types, the literals still waiting unbound, the results' recorded sources (ResultContext).
// - Outputs: the formed Type, or none with what prevents it (the comparisons' ComparisonFailureKind, PartsConflict); a judged join's
//   outcome (Conflict with its kind, Dependent).
// - Invariants: a part of Type Never is no part; a failed part is no part either (the join rests on it); the walk binds nothing and
//   removes the parts it appended; the waiting parts it gathers at a position with no Type (ownTypeParts) are taken by its join's root
//   decision or dropped (AwaitsWithoutCandidate, JudgeHeld).
// - Prohibitions: no record here but one: a held join judged Conflict writes its own record once, by its kind (FailJoin;
//   ReportHeldConflicts, as DecideWaiting does); otherwise the join (AwaitsWithoutCandidate) and the argument walks decide what the Type is to them.
public sealed partial class Binding
{
    // The scratch of a position's typed Types or literal defaults, used by one SelectCommonType at a time.
    private readonly List<BoundType> partTypes = new();

    // The parts a source holds at its positions (PLAN G368 (3)), appended by the one held-part walk (AddHeldParts) for its readers
    // (HoldsWaitedResult, JudgeHeld, ReportHeldConflicts, PublishAwaiting); each reader closes its own range, so a nested walk's range
    // stacks above it.
    private readonly List<Koto> heldParts = new();

    // SPEC 10.5.1, 10.2.1 (JoinOwnTypeRows; R7-M221): the waiting parts of a row of JoinOwnTypeRows (nested calls, constructions
    // included, else anonymous functions) at the positions where a join's formation found no Type in its typed parts, shapes or literals'
    // defaults (DefaultsType), appended by that walk, which binds nothing; the join that decides as a root takes their own Types
    // (TakeOwnTypes), and each reader closes its own range (CloseOwnTypes).
    // They are not SlotSolution's `ownTypes` (PLAN G1266, DECISIONS BU-268): those calls have taken their own Types already and are
    // gathered with their positions' patterns and arguments as a candidate's late evidence (InferGathered); these still await, and their
    // join resolves them (OwnType).
    private readonly List<Koto> ownTypeParts = new();

    // What prevents a Type formed part by part, beside a conflict among typed parts or shapes (their ComparisonFailureKind): a conflict
    // among literal defaults; a standing Type's disagreement with a place below it (Standing: SPEC 4.3.1 Places, PlaceType's); or a failed
    // part (PartFailed), over which the formation still runs (SPEC 23.1.2: an independent conflict among the others is found). Defaults
    // and Standing are no conflict of the join's own parts: the parts an enclosing formation adds at the place may change them (14.9.2
    // step 3; 4.3.1 P3), so the whole's root judges them (JudgeOwn's `rooted`).
    [Flags]
    private enum PartsConflict : byte
    {
        None = 0,
        Defaults = 1,
        Failed = 2,
        Standing = 4,
    }

    // The child positions of aggregate parts of one shape: a Tuple's elements, an array's or fill's element, a Dictionary's key and value.
    private static int ShapeChildren(Koto shape) => shape switch
    {
        TupleLiteralKoto tuple => tuple.Elements.Count,
        DictionaryLiteralKoto => 2,
        _ => 1,
    };

    private static bool SameShape(Koto part, Koto shape) => (part, shape) switch
    {
        (TupleLiteralKoto tuple, TupleLiteralKoto other) => tuple.Elements.Count == other.Elements.Count,
        (ArrayLiteralKoto { FillLength: null }, ArrayLiteralKoto { FillLength: null }) => true,
        (ArrayLiteralKoto array, ArrayLiteralKoto other) when HirTables.FillCount(array) is { } count && HirTables.FillCount(other) is { } length => ReferenceEquals(count, length),
        (DictionaryLiteralKoto, DictionaryLiteralKoto) => true,
        _ => false,
    };

    // SPEC 14.9.2: a Tuple, array, fill or Dictionary literal part whose Type is formed by its own parts: one waiting unbound or holding
    // a part that awaits its position. A failed part (PartFailed) is no waiting part: the position it is at has no Type formed part by
    // part (BU-9: a literal is bound once).
    private bool IsAggregatePart(Koto part)
        => LiteralPartCount(part) >= 0 && !this.PartFailed(part) &&
            (part.BoundType is null || this.AwaitsPosition(part));

    // Adds a part at a position: none for Never; the operand of the forms that deliver it; a result target that supplies no candidate
    // through its sources other than Never (nested results propagate the same way), unless it failed (PartFailed): a failed join is one
    // part, no waiting part (BU-9 r1), on whose record the join rests.
    private void AddResultPart(Koto part)
    {
        if (ReferenceEquals(part.BoundType, BoundType.Never))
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

    // Adds a result target's results, its sources other than Never, as parts at its own position.
    private void AddResults(Koto join)
    {
        var context = this.resultContexts[join];
        for (var i = 0; i < context.Sources.Count; i++)
        {
            if (!ReferenceEquals(context.Sources[i], BoundType.Never) && context.SourceNodes[i] is { } source)
            {
                this.AddResultPart(source);
            }
        }
    }

    // SPEC 14.9.2 step 2, 23.1.2 (DECISIONS BU-43): a join's own judgement, by one formation over its own results (CommonTypeByParts),
    // nested joins flattened where they are clean and one failed part each where they are not. A conflict among its typed parts or
    // shapes is its own, found at any position (Conflict), unless under a call's argument probe it waits for its call (ConflictWaits,
    // U1.6g); else its first failed part is its cause (RestOn), on which it rests at its verdict (DecideRest). A conflict among
    // literal defaults, or a standing Type's disagreement with a place below it (Standing, SPEC 4.3.1 P1), is reported (`rooted`), not
    // judged: neither is fixed before outer constraints (step 3; P3), so it is the whole's root's (AwaitsWithoutCandidate); a standing one
    // is not reported at a classified position (AtClassifiedPosition, R7-M221), whose decider judges the join's places: its call (the
    // slot's places whole, WholeEvidence, or fixed, 14.9.2 step 1) or an enclosing join that reads its parts. Until U4-J (R7-I2 d2 U34), a
    // join under the probe that is not its control flow decides without waiting, and no decider judges its places (u4-tup's open class
    // 1). Idempotent: called at the join's own decision and again by its root (JudgeNested). Returns the Type formed over the parts that
    // are no conflict and no failure, null when none; `shape` is the first aggregate part.
    private BoundType? JudgeOwn(Koto join, ResultContext context, out Koto? shape, out bool rooted)
    {
        var start = this.positionParts.Count;
        this.AddResults(join);
        var conflict = PartsConflict.None;
        var failure = ComparisonFailureKind.None;
        Koto? cause = null;
        var common = this.CommonTypeByParts(start, this.positionParts.Count, this.ConstraintScope(join), join, ref conflict, ref failure, ref cause);
        shape = this.PartsShape(start, this.positionParts.Count);
        this.ClosePosition(start);
        rooted = (conflict & PartsConflict.Defaults) != 0 ||
            ((conflict & PartsConflict.Standing) != 0 && !this.AtClassifiedPosition(join, CallableTarget(join)));
        if (failure != ComparisonFailureKind.None && !this.ConflictWaits(join))
        {
            context.Conflict(failure);
        }
        else if (cause is not null)
        {
            context.RestOn(cause);
        }

        return common;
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
            if (!DeliversResult(held) || held.BoundType is not null || !this.resultContexts.TryGetValue(held, out var context) ||
                context.Outcome is not (JoinOutcome.Conflict or JoinOutcome.Waiting))
            {
                continue;
            }

            // Transitional, R7-E5 (D-924; B's E3a-2 ruling 10, R7-E3 E3c-2): a held part's join conflict is spelled as a failure only
            // where the part holds none, so its own earlier failure, the input this conflict rests on, keeps its record.
            if (context.Outcome == JoinOutcome.Conflict && held.BindingFailure == BindingFailure.None)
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
                this.JudgeOwn(this.heldParts[i], waiting, out _, out _);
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

    // The first aggregate part of [start, end), which stands for the position's shape; null when there is none.
    private Koto? PartsShape(int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            if (this.IsAggregatePart(this.positionParts[i]))
            {
                return this.positionParts[i].Node!;
            }
        }

        return null;
    }

    // SPEC 4.3.1 (PLAN G1123 (a), R7-M221): whether a part of [start, end) holds a part (LiteralPart), through which a part reaches the
    // position's child places. An empty literal holds none: it is no element evidence, and its element place takes its Type from its
    // siblings or, at step 3, from the position's Type. At the shape row every literal part is an aggregate part (a typed one made the
    // position typed; a failed one was removed).
    private bool HoldsLiteralPart(int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            if (LiteralPartCount(this.positionParts[i].Node!) > 0)
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 14.9.2 step 2, 12.4.1: appends the parts that child `index` of the aggregate parts in [start, end) forms its Type from: each
    // part's child there (AddIndexedChild), but every element of an array, which has one element Type (ShapeChildren).
    private void AddPartsAt(int start, int end, int index)
    {
        for (var i = start; i < end; i++)
        {
            var part = KotoHelper.UnwrapParentheses(this.positionParts[i].Node!);
            if (part is ArrayLiteralKoto array && this.IsAggregatePart(array))
            {
                foreach (var element in array.Elements)
                {
                    this.AddResultPart(element);
                }
            }
            else if (this.IsAggregatePart(part))
            {
                this.AddIndexedChild(part, index);
            }
        }
    }

    // Whether every aggregate part of [start, end) has the shape of `shape` and no literal sits beside them: Tuples of one length,
    // list literals, fills of one length (SPEC 4.3.3), Dictionaries.
    private bool SameShape(int start, int end, Koto shape)
    {
        for (var i = start; i < end; i++)
        {
            var part = this.positionParts[i].Node!;
            if (IsUnfittedLiteral(part) || (this.IsAggregatePart(part) && !SameShape(part, shape)))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 14.9.2 step 2: the common Type of the typed parts of [start, end), literals of it (BesideLiterals) and safe reference layers
    // over it included; `typed` tells whether there is one; null when there is none or they conflict, `failure` then SelectCommonType's
    // (None otherwise). `structure` is the position's Type by structure where only Origins differ (Position or Limit, SPEC 15.6.1): the
    // fold's first source (FirstSource), literals beside it as the common Type takes them; null otherwise (R7-P7b-2 C1).
    private BoundType? PositionType(
        int start, int end, BindingScope scope, QuerySite site, out bool typed, out ComparisonFailureKind failure, out BoundType? structure)
    {
        var types = this.partTypes;
        types.Clear();
        var literal = false;
        for (var i = start; i < end; i++)
        {
            var part = this.positionParts[i].Node!;
            literal |= IsUnfittedLiteral(part);
            if (this.TypedPositionPart(part) is { } type)
            {
                types.Add(type);
            }
        }

        typed = types.Count > 0;
        failure = ComparisonFailureKind.None;
        var common = typed ? this.SelectCommonType(types, scope, site, out failure) : null;
        structure = failure is ComparisonFailureKind.Position or ComparisonFailureKind.Limit ? FirstSource(types) : null;
        types.Clear();
        structure = structure is null || !literal ? structure : this.BesideLiterals(structure, scope, site);
        return literal ? this.BesideLiterals(common, scope, site) : common;
    }

    // A typed part of a position, PositionType's (neither a literal nor an aggregate, with a supplied Type): its Type, which its
    // evidence adapts (SlotSolution.InferAdaptedParts) and its fit fits by the typed row (FitsPosition); null for any other part.
    private BoundType? TypedPositionPart(Koto part)
        => !IsUnfittedLiteral(part) && !this.IsAggregatePart(part) ? this.SuppliedType(part) : null;

    // SPEC 14.9.2 step 2, 4.3.1: the common Type at the position [start, end): its typed parts' (PositionType); without one, its aggregate
    // parts' formed by their child positions (Tuples by element, list literals by element as Array<T>, fills by element at their
    // length, Dictionaries by key and value) where one holds a part (HoldsLiteralPart: an empty literal is no element evidence, but it is
    // kind evidence, so SameShape judges it first); without one, its literals' defaults' (SPEC 10.2); with no part, Never. A failed part
    // (PartFailed) is removed from the position, `cause` receiving the first, and the formation runs over the others, every position
    // for its conflicts (SPEC 23.1.2), `failure` joining each typed conflict's kind and Shape for a shape that differs (JoinFailure).
    // Null when a conflict or a failed part prevents it, or a part is still unbound without waiting.
    private BoundType? CommonTypeByParts(
        int start, int end, BindingScope scope, QuerySite site, ref PartsConflict conflict, ref ComparisonFailureKind failure, ref Koto? cause)
    {
        for (var i = start; i < end;)
        {
            if (this.PartFailed(this.positionParts[i]))
            {
                conflict |= PartsConflict.Failed;
                cause ??= this.positionParts[i].Location;
                this.positionParts.RemoveAt(i);
                end--;
            }
            else
            {
                i++;
            }
        }

        var common = this.PositionType(start, end, scope, site, out var typed, out var kind, out _);
        if (typed)
        {
            // SPEC 4.3.1 Places (P1): the typed parts' Type stands at the places of an aggregate part beside them, met there without
            // adaptation (PlaceType, the rule's one owner); a disagreement in structure or Semantics is reported (Standing), not judged.
            failure = JoinFailure(failure, kind);
            if (common is not null && this.PartsShape(start, end) is not null)
            {
                var places = ComparisonFailureKind.None;
                _ = this.PlaceType(start, end, common, false, ref places);
                conflict |= places == ComparisonFailureKind.Shape ? PartsConflict.Standing : PartsConflict.None;
            }

            return common;
        }

        if (this.PartsShape(start, end) is { } shape)
        {
            if (!this.SameShape(start, end, shape))
            {
                failure = JoinFailure(failure, ComparisonFailureKind.Shape);
                return null;
            }

            if (this.HoldsLiteralPart(start, end))
            {
                var count = ShapeChildren(shape);
                var children = this.RentTypes(count);
                try
                {
                    var formed = true;
                    for (var i = 0; i < count; i++)
                    {
                        var child = this.positionParts.Count;
                        this.AddPartsAt(start, end, i);
                        var part = this.CommonTypeByParts(child, this.positionParts.Count, scope, site, ref conflict, ref failure, ref cause);
                        this.ClosePosition(child);
                        formed &= part is not null;
                        children[i] = part!;
                    }

                    return formed ? this.ShapeType(shape, children.AsSpan(0, count)) : null;
                }
                finally
                {
                    this.typeScratch.Return(children, clearArray: true);
                }
            }
        }

        common = this.DefaultsType(start, end, scope, site, out var conflicts);
        conflict |= conflicts ? PartsConflict.Defaults : PartsConflict.None;
        return common;
    }

    // SPEC 14.9.2 step 3, 10.2, 10.5.1 (OwnTypeSteps' order; R7-M221): the common Type of the own Types of [start, end): its literals'
    // defaults; with none, those of its waiting parts of the first row of JoinOwnTypeRows that holds one (its nested calls, else its
    // anonymous functions), which only binding them alone gives, so the walk gathers them (ownTypeParts) and forms none now, their join
    // taking them when it decides as a root (TakeOwnTypes). Never with no part; `conflicts` tells whether the defaults conflict. A literal
    // without a default (`null`), an empty literal, a waiting Case and a reference that needs S have none: step 3 checks them.
    private BoundType? DefaultsType(int start, int end, BindingScope scope, QuerySite site, out bool conflicts)
    {
        conflicts = false;
        var types = this.partTypes;
        types.Clear();
        for (var i = start; i < end; i++)
        {
            if (IsUnfittedLiteral(this.positionParts[i].Node!) && this.LiteralDefault(this.positionParts[i].Node!) is { } literalDefault)
            {
                types.Add(literalDefault);
            }
        }

        if (types.Count == 0)
        {
            var gathered = this.ownTypeParts.Count;
            for (var row = 0; row < JoinOwnTypeRows.Length && this.ownTypeParts.Count == gathered; row++)
            {
                for (var i = start; i < end; i++)
                {
                    if (this.AwaitedKind(this.positionParts[i]) == JoinOwnTypeRows[row])
                    {
                        this.ownTypeParts.Add(this.positionParts[i].Node!);
                    }
                }
            }

            return end == start ? BoundType.Never : null;
        }

        var common = this.SelectCommonType(types, scope, site, out _);
        types.Clear();
        conflicts = common is null;
        return common;
    }

    // The fixed array of a fill's length (SPEC 4.3.3).
    private BoundType FixedArrayType(BoundType element, BoundLength length)
    {
        var count = length.IsConstant ? length.Value : 0;
        return this.types.Intern(BoundTypeKind.FixedArray, null, SemanticsKind.Owner, [element], count, lengthExpression: length.IsConstant ? null : length);
    }

    // The Type an aggregate shape forms from its child positions' Types: a Tuple, Array<T> for a list literal (SPEC 4.3.1), the fixed
    // array of a fill's length (4.3.3), a Dictionary.
    private BoundType ShapeType(Koto shape, ReadOnlySpan<BoundType> children) => shape switch
    {
        TupleLiteralKoto => this.types.Tuple(children),
        ArrayLiteralKoto fill when HirTables.FillCount(fill) is { } length => this.FixedArrayType(children[0], length),
        ArrayLiteralKoto => this.types.Intern(BoundTypeKind.Array, this.Library.DynamicArray, SemanticsKind.Owner, [children[0]]),
        _ => this.types.Intern(BoundTypeKind.Dictionary, this.Library.GetSymbol(KimiDeclarationId.Dictionary), SemanticsKind.Owner, [children[0], children[1]]),
    };
}
