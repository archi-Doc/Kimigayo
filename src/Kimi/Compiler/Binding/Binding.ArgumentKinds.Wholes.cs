// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// WholeEvidence (SPEC 10.5.1 "a slot that takes the whole literal", 10.8 Solving, 4.3.1 Places; PLAN G924 AF-2, design-bareslot; the
// owner's O-316 (a), O-341 (a), O-346 (a)): the evidence a slot gets from the parts it takes whole.
// - Responsibility: the one meet of every whole at a bare slot (a Tuple, array, fill or Dictionary literal, a mixed range, or a join
//   with such a source, at a position whose pattern is a slot no fixed binding solves) for one candidate's or one Case construction's
//   pass, gathered from every argument and the slot's binding from the other evidence together (order-free; G378), then bound.
// - Inputs: the wholes the evidence walk records (SlotSolution.InferComposite: the slot and the position's parts), the walks'
//   positions (AddPartsAt, AddResultPart: a join's sources flattened, Never dropped), the slot's binding in the frame, and in the late
//   pass each part's own Type (DefaultOf: O-341 (a)'s OwnType, written by DefaultArguments).
// - Outputs: per bare slot, the Type met order-free from every whole (SPEC 4.3.1: a typed part's Type at its place, the literals' formed
//   Type in the skeleton a standing Type fixes), recorded through Infer as one of the slot's evidence bindings at a
//   covariant position (SlotBinding, polarity 1 by 4.3.1), so the call's one solve values its Origins with the slot's other bindings
//   (SPEC 10.8, R7-M73); the candidate inapplicable where the places disagree in structure; where they differ only in Origins (Position
//   or Limit, SPEC 15.6.1), no binding: the slot keeps the standing Type, or binds by the first source's structure, and the trial's
//   OriginsAlone stands (R7-P7b-2 C1, until G443); IsWholeEvidence, read by 7.4.4's comparison (ShapeEvidence).
// - Invariants: a whole is a tree of places (its root; a Tuple component; an array's or fill's one element place shared by every
//   element; a Dictionary's key and value places). At a place the typed parts meet as 14.9.2 step 2 finds a common Type, its sentence on
//   safe reference layers over one read Type with or without a literal beside them (SelectCommonType; the owner's O-352 (a)); a part's Type, or the slot's binding, at a place stands at each place below it (4.3.1 Places, ruling 27), and the Types at
//   a place agree in structure and Semantics (10.8): never adapted, since conversions never choose a solution. Aggregates agree in
//   skeleton (a Tuple's arity, a Dictionary, an array literal's length where a fill or an exact fixed array fixes `[N of _]`); an open
//   array kind is Array<E>. A place with no Type is a hole: its literals and waiting parts take their own Types in the late pass, an
//   anonymous function or an empty literal's element never (10.8, 10.2.1); a whole holding a part of Type Never gives nothing (10.8).
//   The slot is bound only where no place is a hole (10.5.1 "only when every part is evidence").
// - Prohibitions: no fit, completion, materialization or record here (a standing Type is met without adaptation, SPEC 4.3.1; no whole
//   is recorded at a fixed slot or at a slot the expected result filled, SlotSolution.Filled); no reader decides by an earlier
//   argument's binding; no binding of a whole with no expected Type; no second gatherer of a whole's evidence.
public sealed partial class Binding
{
    // The wholes recorded by the evidence walk at a bare slot, per pass (SlotSolution.BindWholes reads and removes those since its mark).
    private readonly List<(BoundType? Slot, Koto Part)> wholes = new();

    // Whether a literal holds a part of Type Never at any depth of its literal parts (LiteralPart).
    private static bool HoldsNever(Koto part)
    {
        for (int i = 0, count = LiteralPartCount(part); i < count; i++)
        {
            if (HoldsNeverPart(LiteralPart(part, i, out _)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HoldsNeverPart(Koto part)
        => ReferenceEquals(HirTables.TypeOf(part), BoundType.Never) || HoldsNever(KotoHelper.UnwrapParentheses(part));

    // One aggregate's skeleton at its place: the shape's family; a list literal's length at a fill's or fixed array's; `known`'s
    // family, as a call-argument literal fits it (ProbeAggregateArgument).
    private static bool SkeletonAt(Koto part, Koto shape, BoundType? known, ArrayLiteralKoto? fill) => part switch
    {
        TupleLiteralKoto tuple => shape is TupleLiteralKoto other && other.Elements.Count == tuple.Elements.Count && (known is null || TupleShapeAt(tuple, known)),
        DictionaryLiteralKoto => shape is DictionaryLiteralKoto && known is null or { Kind: BoundTypeKind.Dictionary },
        ArrayLiteralKoto array => shape is ArrayLiteralKoto &&
            (HirTables.FillCount(array) is not null || fill is null || (HirTables.FillCount(fill) is { IsConstant: true } length && length.Value == array.Elements.Count)) &&
            (known is null || ProbeArrayShape(array, known)),
        _ => false,
    };

    // The array literal's or fill's shape at `known` (SPEC 4.3, 4.3.3): an owned Array, or the fixed array of exactly its length.
    private static bool ProbeArrayShape(ArrayLiteralKoto array, BoundType known)
        => known is { Kind: BoundTypeKind.FixedArray or BoundTypeKind.Array, Semantics: SemanticsKind.Owner } &&
            (array.FillLength is null || known.Kind == BoundTypeKind.FixedArray) &&
            (known.Kind != BoundTypeKind.FixedArray || (array.FillLength is null ? known.LengthExpression is null && known.Length == array.Elements.Count :
                HirTables.FillCount(array) is { } count && (count.IsConstant
                    ? known.LengthExpression is null && known.Length == count.Value
                    : ReferenceEquals(known.LengthExpression, count))));

    // SPEC 7.4.4 through 10.5.1's parts (W6): the whole at `position` is evidence once the defaults applied (ShapeEvidence's comparison).
    private bool IsWholeEvidence(int position)
    {
        var end = this.positionParts.Count;
        var place = end;
        for (var i = position; i < end; i++)
        {
            if (!this.AddWhole(this.positionParts[i].Node!))
            {
                this.ClosePosition(place);
                return false;
            }
        }

        // Any failure leaves the place no evidence: this runs outside a trial, where no OriginsAlone fact is published, and 7.4.4's
        // evidence does not change before G443.
        var conflict = ComparisonFailureKind.None;
        var type = this.PlaceType(place, this.positionParts.Count, null, true, ref conflict);
        this.ClosePosition(place);
        return conflict == ComparisonFailureKind.None && type is not null;
    }

    // Adds a whole's parts at its slot's root place: a join's sources (ComposedJoin), else the part (AddResultPart); false when the whole
    // holds a part of Type Never inside its literals, which gives nothing (SPEC 10.8, 14.9.2 step 2).
    private bool AddWhole(Koto part)
    {
        if (HoldsNever(KotoHelper.UnwrapParentheses(part)))
        {
            return false;
        }

        if (this.ComposedJoin(part) is { } join)
        {
            this.AddResults(join);
        }
        else
        {
            this.AddResultPart(part);
        }

        return true;
    }

    // SPEC 10.8, 4.3.1, 4.3.3: whether the aggregate parts of [start, end) agree with `shape` and with `known`: Tuples of one arity,
    // Dictionaries, array literals and fills whose length a fill or a fixed array fixes; no literal beside them. `fill` is the place's
    // first fill, which fixes the kind.
    private bool SkeletonsAgree(int start, int end, Koto shape, BoundType? known, out ArrayLiteralKoto? fill)
    {
        fill = null;
        for (var i = start; i < end; i++)
        {
            var part = KotoHelper.UnwrapParentheses(this.positionParts[i].Node!);
            if (IsUnfittedLiteral(part))
            {
                return false;
            }

            if (part is ArrayLiteralKoto candidate && HirTables.FillCount(candidate) is not null && this.IsAggregatePart(candidate))
            {
                fill ??= candidate;
                if (!ReferenceEquals(HirTables.FillCount(fill), HirTables.FillCount(candidate)))
                {
                    return false;
                }
            }
        }

        for (var i = start; i < end; i++)
        {
            var part = KotoHelper.UnwrapParentheses(this.positionParts[i].Node!);
            if (this.IsAggregatePart(part) && !SkeletonAt(part, shape, known, fill))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 4.6.2: a mixed range at a bare slot: without an expected range, a literal-only boundary takes the integer Type of the typed
    // one; its default (rule 3) applies only to the selected candidate (SPEC 10.2.1).
    private BoundType? IndependentRangeType(RangeKoto range)
    {
        var start = this.IndependentRangeBoundary(range.Start, this.StartType);
        var last = this.IndependentRangeBoundary(range.End, this.EndType);
        start ??= this.DefaultOf(range.Start!) ?? this.RangeTyping(range.Start!, last);
        last ??= this.DefaultOf(range.End!) ?? this.RangeTyping(range.End!, start);
        if (start is null || last is null)
        {
            return null;
        }

        var symbol = range.IsInclusive ? this.Library.ClosedRange : this.Library.Range;
        return this.types.Intern(BoundTypeKind.Constructed, symbol, SemanticsKind.Owner, [start, last]);
    }

    private ref partial struct SlotSolution
    {
        // SPEC 10.5.1, 10.8 Solving: at the end of a pass, each slot's wholes recorded since `mark` and the slot's binding from the other
        // evidence meet once (PlaceType) and bind the slot where no place is a hole; false when they disagree in structure (the candidate
        // is inapplicable). A place whose Types differ only in Origins binds by structure and sets OriginsAlone (SPEC 15.6.1, C1).
        // Removes the wholes it read.
        internal bool BindWholes(int mark, bool late)
        {
            var binding = this.Binding;
            var wholes = binding.wholes;
            var bound = true;
            for (var i = mark; bound && i < wholes.Count; i++)
            {
                if (wholes[i].Slot is not { } slot)
                {
                    continue;
                }

                var place = binding.positionParts.Count;
                var standing = this.FrameType(slot);
                for (var j = i; j < wholes.Count; j++)
                {
                    if (ReferenceEquals(wholes[j].Slot, slot))
                    {
                        _ = binding.AddWhole(wholes[j].Part);
                        wholes[j] = default;
                    }
                }

                var conflict = ComparisonFailureKind.None;
                var type = binding.PlaceType(place, binding.positionParts.Count, standing, late, ref conflict);
                binding.ClosePosition(place);
                var alone = conflict is ComparisonFailureKind.Position or ComparisonFailureKind.Limit;
                this.OriginsAlone |= alone;

                // SPEC 4.3.1, 10.8 (G378): the formed Type is one of the slot's evidence bindings at a covariant position (polarity 1, nothing
                // computed); a place differing only in Origins gives none: the standing Type, else its structure, binds as before (C1, G443).
                bound = (conflict == ComparisonFailureKind.None || alone) &&
                    (type is null || binding.Infer(slot, alone ? standing ?? type : type, this.Solve, this.Frame, lengths: true, relateLater: !alone));
            }

            wholes.RemoveRange(mark, wholes.Count - mark);
            return bound;
        }
    }
}
