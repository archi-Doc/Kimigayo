// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// What an end of a relation is in each Semantics case (SPEC 15.6.5: a relation that a later use gives a local's region is "a relation on the Origin so obtained", "with each region that
// value names read in turn"; 8.15.2: cases are never merged; PLAN G2973, DECISIONS R7-M614).
// - Responsibility: the one answer to that question (EndsByCase), and by it the upper side of a relation whose shorter end is a slot with a meet as its value: a bound of each operand
//   (RecordOperands), counted in the cases where the operand is all that the meet gives (TakeOperandBound). A bound of a meet that names a region without its value yet is read again when
//   that region is published (HandUnread; PLAN G3166), whichever step publishes it: a declaration, a waiting close, a call; so is a bound of a call's region that waits (PLAN G3234).
// - Inputs: published rows alone, each region's as its own body reads it; for the count, Giving (Exclusion.cs).
// - Outputs: EndCases; the bounds of LocalRegion.MeetParents and LocalRegion.Unread (HoldUnread its one writer); what TakenBounds takes from the first.
// - Invariants: the answer reads no candidate, no existence and no proof, so it does not depend on who asks. A region without a value in a case, as each `var` region is, is itself there.
//   A counted bound gives no region a candidate: Giving answers the region alone, which has one without it.
// - Prohibitions: a meet that the relation itself names bounds no operand in a case where it is one, whatever each gives ("a meet on the right is never split"); no relation is recorded from the source to the
//   operand (its source's side is the meet's, which says less); no bound counts before the region's body has ended, as a later statement may give the other operand a candidate.
public sealed partial class Binding
{
    private readonly List<EndCases> endCases = new(); // EndsByCase's answers and CaseEntries' entries: each reader reads its own range by index and removes it, as runs nest.
    private readonly List<RegionCases> caseEntries = new();
    private readonly Dictionary<BoundOrigin, BoundOrigin> turnReads = new(); // One question's regions read in turn, each once: a dag of slots has 2^n ways down (SPEC 15.8.2).

    // A set of cases of `varying` (PatternsIn's form) as entries that together stand in exactly those cases, appended to `into`: from the least case not yet covered, each binder on which
    // the set does not depend there dropped. Every case is one entry, the default.
    private static void CaseEntries(ulong cases, BorrowPattern varying, List<RegionCases> into)
    {
        var (left, borrows, bit) = (cases, BorrowPattern.None, 1UL);
        do
        {
            var entry = RegionCases.Exact(borrows, varying);
            for (var binders = (left & bit) == 0 ? BorrowPattern.None : varying; !binders.IsNone; binders = binders.Less(binders.Lowest))
            {
                var wider = new RegionCases(entry.Fixed.Less(binders.Lowest), entry.Absent.Less(binders.Lowest));
                entry = (PatternsIn(varying, wider) & ~cases) == 0 ? wider : entry;
            }

            if ((left & bit) != 0)
            {
                into.Add(entry);
                left &= ~PatternsIn(varying, entry);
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
                binders |= entry.Cases.Numbers | Binders(entry.Origin);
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
    // in some case, with the meet beside it (LocalRegion.MeetParents). An operand that takes no later bound (TakesNoLaterBound), as each region that its declaration or its call fixed, has none,
    // nor one of a meet that the relation names itself (`named`, the relation's end), which is bounded where it is that region alone. One that its declaration or its call has yet to
    // fix, or whose call waits for its value (HoldsLaterBound), holds the bound with the meet as the relation names it (HoldUnread), never as read so far, so that the bound is there once whatever the number of publications: not a `var`'s,
    // which gets no value later, nor one that is `Pending`, whose rows are read again (RecordAfterClose).
    private void RecordOperands(in RegionBound bound, BoundOrigin meet, BoundOrigin named, ExecutableBody body)
    {
        var (ends, start, entries, first) = (this.endCases, this.endCases.Count, this.caseEntries, this.caseEntries.Count);
        var (varying, asks) = (this.EndsByCase(meet, ends), !meet.Operands.Contains(bound.Origin)); // `a outlives (a and b)` asks nothing, whatever b becomes
        for (var i = start; i < ends.Count; i++)
        {
            var (end, beside, cases) = ends[i];
            if (asks && beside is not null && FollowedIn(end, body) && !VarRegion(end) &&
                (this.Region(end) is null or { FixedBy: RegionFixing.None or RegionFixing.Valued } || this.HoldsLaterBound(end)))
            {
                this.HoldUnread(end, bound, named.Kind == OriginKind.Intersection ? named : meet);
            }

            if (!FollowedIn(end, body) || ReferenceEquals(end, bound.Origin) || this.TakesNoLaterBound(end) || (beside is not null && named.Kind == OriginKind.Intersection))
            {
                continue;
            }

            CaseEntries(cases, varying, entries);
            for (var k = first; k < entries.Count; k++)
            {
                var placed = bound with { Cases = bound.Cases.And(entries[k]), Beside = beside };
                var row = this.WrittenRegion(end);
                if (!placed.Cases.IsEmpty && MergeEntry(row, row.MeetParents ??= new(), placed))
                {
                    this.regionVersion++;
                }
            }

            entries.RemoveRange(first, entries.Count - first);
        }

        ends.RemoveRange(start, ends.Count - start);
    }

    // `bound`, of `end`, which is `region` or a meet that names it, held until `region` has its value (LocalRegion.Unread).
    private void HoldUnread(BoundOrigin region, in RegionBound bound, BoundOrigin end)
    {
        var row = this.WrittenRegion(region);
        MergeEntry(row, row.Unread ??= new(), bound with { Beside = end });
    }

    // SPEC 15.6.5 ("in its own body it is read as its candidate"; "a relation on the Origin so obtained"), 15.4.4, 15.6.4 (PLAN G3166, G3234): each bound held on the region of `record`
    // (HoldUnread), recorded again on what its end is read as now, as a relation formed after the publication is.
    private void HandUnread(LocalRegion record)
    {
        for (var i = 0; i < record.Unread?.Count; i++)
        {
            var (bound, end) = (record.Unread[i] with { Beside = null }, record.Unread[i].Beside!);
            bound = bound with { Origin = this.DeclaredAtUse(bound.Origin, bound.Evidence) }; // one that a local's declaration has replaced since
            var read = this.SuppliedAtUse(end, bound.Evidence, bound.Cases);
            if (!ReferenceEquals(bound.Origin, read))
            {
                this.RecordParent(bound, read, end, this.formingBody);
                this.HandOn(bound, read, this.formingBody);
            }
        }
    }

    // SPEC 15.3.6 ("In a meet that is an upper bound, such an operand gives nothing as well: the other operands give the candidate"): `bound`, one of `region`'s MeetParents, as bounds of the
    // region, added to `taken` (`ordinary`, the row's own list, copied before the first), in exactly the cases where the region is the whole end or all that the meet gives (Giving). Where two
    // operands give something the bound is none of either's ("a meet on the right is never split"), and where none does the meet is read as recorded. One whose value names the region alone
    // there, or operands of the meet, says nothing of it (`a outlives (a and b)`), and a `let` slot bounds it only once its declaration has published the slot (15.4.4): before, the two would read each
    // other, and the slot would be published without a value.
    private void TakeOperandBound(BoundOrigin region, in RegionBound bound, List<RegionBound> ordinary, ref List<RegionBound> taken)
    {
        var (varying, entries, first) = (this.VaryingBinders(region.Binder!) ?? BorrowPattern.None, this.caseEntries, this.caseEntries.Count);
        var (cases, borrows, bit) = (0UL, BorrowPattern.None, 1UL);
        do
        {
            cases |= bound.Cases.In(borrows) && (bound.Beside is null || ReferenceEquals(this.Giving(bound.Beside, region.Body, borrows), region)) &&
                Bounds(this.ValueInTurn(bound.Origin, borrows), bound.Beside) ? bit : 0;
            bit <<= 1;
        }
        while (!(borrows = borrows.Next(varying)).IsNone);

        CaseEntries(cases, varying, entries);
        for (var k = first; k < entries.Count; k++)
        {
            taken = ReferenceEquals(taken, ordinary) ? [.. ordinary] : taken;
            taken.Add(bound with { Cases = entries[k], Beside = null });
        }

        entries.RemoveRange(first, entries.Count - first);

        // Whether `value` names an Origin that the region, or the meet, is not, and no `let` slot whose declaration has not published it.
        bool Bounds(BoundOrigin value, BoundOrigin? beside)
        {
            var bounds = false;
            for (var k = 0; k < (value.Kind == OriginKind.Intersection ? value.Operands.Count : 1); k++)
            {
                var atom = value.Kind == OriginKind.Intersection ? value.Operands[k] : value;
                if (SlotRegion(atom) && !VarRegion(atom) && this.Region(atom) is not { FixedBy: not (RegionFixing.None or RegionFixing.Pending) })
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
                binding.turnReads[atom] = atom; // Met again while it is read, it is itself (15.3.6: a bound that names the variable itself is none).
                binding.turnReads[atom] = read = binding.PresentMeet(row.Published, row.Body, borrows) is { } value
                    ? binding.MeetImage(binding.ResolveReceiver(binding.CompletedOrigin(value)), ref image, out _) : atom;
            }

            return read;
        }
    }
}
