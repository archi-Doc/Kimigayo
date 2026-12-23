// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// What an end of a relation is in each Semantics case (SPEC 15.6.5: a relation that a later use gives a local's region is "a relation on the Origin so obtained", "with each region that
// value names read in turn"; 8.15.2: cases are never merged; PLAN G2973, DECISIONS R7-M614).
// - Responsibility: the one answer to that question (EndsByCase), and by it the upper side of a relation whose shorter end is a slot with a meet as its value: a bound of each operand
//   (RecordOperands), counted in the cases where the operand is all that the meet gives (TakeOperandBound).
// - Inputs: published rows alone, each region's as its own body reads it; for the count, Giving (Exclusion.cs).
// - Outputs: EndCases; the bounds of LocalRegion.MeetParents; what TakenBounds takes from them.
// - Invariants: the answer reads no candidate, no existence and no proof, so it does not depend on who asks. A region without a value in a case, as each `var` region is, is itself there.
//   A counted bound gives no region a candidate: Giving answers the region alone, which has one without it.
// - Prohibitions: a meet that the relation itself names bounds no operand, whatever each gives ("a meet on the right is never split"); no relation is recorded from the source to the
//   operand (its source's side is the meet's, which says less); no bound counts before the region's body has ended, as a later statement may give the other operand a candidate.
public sealed partial class Binding
{
    private readonly List<EndCases> endCases = new(); // EndsByCase's answers and CaseEntries' entries: each reader reads its own range by index and removes it, as runs nest.
    private readonly List<(BorrowPattern Condition, BorrowPattern Absent)> caseEntries = new();
    private readonly Dictionary<BoundOrigin, BoundOrigin> turnReads = new(); // One question's regions read in turn, each once: a dag of slots has 2^n ways down (SPEC 15.8.2).

    // A set of cases of `varying` (PatternsAbove's form) as entries that together stand in exactly those cases, appended to `into`: from the least case not yet covered, each binder on which
    // the set does not depend there dropped. Every case is one entry, (None, None).
    private static void CaseEntries(ulong cases, BorrowPattern varying, List<(BorrowPattern Condition, BorrowPattern Absent)> into)
    {
        var (left, borrows, bit) = (cases, BorrowPattern.None, 1UL);
        do
        {
            var (condition, absent) = (borrows, varying.Less(borrows));
            for (var binders = (left & bit) == 0 ? BorrowPattern.None : varying; !binders.IsNone; binders = binders.Less(binders.Lowest))
            {
                var (above, below) = (condition.Less(binders.Lowest), absent.Less(binders.Lowest));
                (condition, absent) = (PatternsIn(varying, (above, varying.Less(above | below))) & ~cases) == 0 ? (above, below) : (condition, absent);
            }

            if ((left & bit) != 0)
            {
                into.Add((condition, absent));
                left &= ~PatternsIn(varying, (condition, varying.Less(condition | absent)));
            }

            bit <<= 1;
        }
        while (!(borrows = borrows.Next(varying)).IsNone);
    }

    // SPEC 15.6.5, 8.15.2: what `origin`, an end of a relation, is in each case of the binders by which its value differs, appended to `into`: the Origin that it is, or each operand of the
    // meet that it is, beside that meet. Returns those binders. A definition beyond the case bound is analyzed in no case (VaryingBinders): the least one stands for it.
    private BorrowPattern EndsByCase(BoundOrigin origin, List<EndCases> into)
    {
        this.turnReads.Clear();
        var bits = Binders(origin);
        var (varying, start, borrows, bit) = (bits.WithinCaseBound ? bits : BorrowPattern.None, into.Count, BorrowPattern.None, 1UL);
        do
        {
            var value = this.ValueInTurn(origin, borrows);
            var beside = value.Kind == OriginKind.Intersection ? value : null;
            for (var k = 0; k < (beside?.Operands.Count ?? 1); k++)
            {
                var (end, at) = (beside?.Operands[k] ?? value, start);
                while (at < into.Count && !(ReferenceEquals(into[at].End, end) && ReferenceEquals(into[at].Beside, beside)))
                {
                    at++;
                }

                if (at == into.Count)
                {
                    into.Add(new(end, beside, bit));
                }
                else
                {
                    into[at] = into[at] with { Cases = into[at].Cases | bit };
                }
            }

            bit <<= 1;
        }
        while (!(borrows = borrows.Next(varying)).IsNone);
        return varying;

        BorrowPattern Binders(BoundOrigin named)
        {
            var binders = BorrowPattern.None;
            for (var k = 0; k < named.Operands.Count; k++)
            {
                binders |= Binders(named.Operands[k]);
            }

            foreach (var entry in this.ValueRow(named, this.RegionBody(named)) is { } row && this.turnReads.TryAdd(named, named) ? row.Published : [])
            {
                binders |= entry.Condition | entry.Absent | Binders(entry.Origin);
            }

            return binders;
        }
    }

    // The published value of `origin` in the case whose borrows are `borrows`, each region that it names read in turn, once (turnReads); a region without one is itself.
    private BoundOrigin ValueInTurn(BoundOrigin origin, BorrowPattern borrows)
    {
        this.turnReads.Clear();
        var image = new ValueInTurnImage(this, borrows);
        return this.MeetImage(origin, ref image, out _);
    }

    // SPEC 15.3.6 ("What a bound gives"), 15.6.5: `bound`, an upper bound in `body` of a slot whose value is the meet `meet`, on the row of each region of the body that the meet is or names
    // in some case, with the meet beside it (LocalRegion.MeetParents). An operand that takes no later bound (TakesNoBoundFrom), as each region that its declaration or its call fixed, has none.
    private void RecordOperands(in RegionBound bound, BoundOrigin meet, ExecutableBody body)
    {
        var (ends, start, entries, first) = (this.endCases, this.endCases.Count, this.caseEntries, this.caseEntries.Count);
        var varying = this.EndsByCase(meet, ends);
        for (var i = start; i < ends.Count; i++)
        {
            var (end, beside, cases) = ends[i];
            if (!FollowedIn(end, body) || ReferenceEquals(end, bound.Origin) || this.TakesNoBoundFrom(end, bound.Origin))
            {
                continue;
            }

            CaseEntries(cases, varying, entries);
            for (var k = first; k < entries.Count; k++)
            {
                var placed = bound with { Condition = bound.Condition | entries[k].Condition, Absent = bound.Absent | entries[k].Absent, Beside = beside };
                var row = this.WrittenRegion(end);
                if ((placed.Condition & placed.Absent).IsNone && MergeEntry(row, row.MeetParents ??= new(), placed))
                {
                    this.regionVersion++;
                }
            }

            entries.RemoveRange(first, entries.Count - first);
        }

        ends.RemoveRange(start, ends.Count - start);
    }

    // SPEC 15.3.6 ("In a meet that is an upper bound, such an operand gives nothing as well: the other operands give the candidate"): `bound`, one of `region`'s MeetParents, as bounds of the
    // region, added to `taken` (`ordinary`, the row's own list, copied before the first), in exactly the cases where the region is the whole end or all that the meet gives (Giving). Where two
    // operands give something the bound is none of either's ("a meet on the right is never split"), and where none does the meet is read as recorded. One whose value names the region alone
    // there, or operands of the meet, says nothing of it (`a outlives (a and b)`), and a `let` slot bounds it only once its declaration has published the slot (15.4.4): before, the two would read each
    // other, and the slot would be published without a value.
    private void TakeOperandBound(BoundOrigin region, in RegionBound bound, List<RegionBound> ordinary, ref List<RegionBound> taken)
    {
        var (varying, entries, first) = (this.VaryingBinders(Definition(region.Binder!)) ?? BorrowPattern.None, this.caseEntries, this.caseEntries.Count);
        var (cases, borrows, bit) = (0UL, BorrowPattern.None, 1UL);
        do
        {
            cases |= bound.Entry.In(borrows) && (bound.Beside is null || ReferenceEquals(this.Giving(bound.Beside, region.Body, borrows), region)) &&
                Bounds(this.ValueInTurn(bound.Origin, borrows), bound.Beside) ? bit : 0;
            bit <<= 1;
        }
        while (!(borrows = borrows.Next(varying)).IsNone);

        CaseEntries(cases, varying, entries);
        for (var k = first; k < entries.Count; k++)
        {
            taken = ReferenceEquals(taken, ordinary) ? [.. ordinary] : taken;
            taken.Add(bound with { Condition = entries[k].Condition, Absent = entries[k].Absent, Beside = null });
        }

        entries.RemoveRange(first, entries.Count - first);

        // Whether `value` names an Origin that the region, or the meet, is not, and no `let` slot whose declaration has not published it.
        bool Bounds(BoundOrigin value, BoundOrigin? beside)
        {
            var bounds = false;
            for (var k = 0; k < (value.Kind == OriginKind.Intersection ? value.Operands.Count : 1); k++)
            {
                var atom = value.Kind == OriginKind.Intersection ? value.Operands[k] : value;
                if (SlotRegion(atom) && !IsMutableDeclaration(atom.Binder) && this.Region(atom) is not { FixedBy: not (RegionFixing.None or RegionFixing.Pending) })
                {
                    return false;
                }

                bounds |= !ReferenceEquals(atom, region) && beside?.Operands.Contains(atom) != true;
            }

            return bounds;
        }
    }

    // One end of what an Origin is in some Semantics cases (EndsByCase; one bit per case, in BorrowPattern.Next's order): `Beside` is the meet that names it there; null where it is alone.
    private readonly record struct EndCases(BoundOrigin End, BoundOrigin? Beside, ulong Cases);

    private readonly struct ValueInTurnImage(Binding binding, BorrowPattern borrows) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom)
        {
            if (binding.ValueRow(atom, binding.RegionBody(atom)) is not { } row)
            {
                return atom;
            }

            if (!binding.turnReads.TryGetValue(atom, out var read))
            {
                var image = this;
                binding.turnReads[atom] = read = binding.PresentMeet(row.Published, row.Body, borrows) is { } value
                    ? binding.MeetImage(binding.ResolveReceiver(binding.CompletedOrigin(value)), ref image, out _) : atom;
            }

            return read;
        }
    }
}
