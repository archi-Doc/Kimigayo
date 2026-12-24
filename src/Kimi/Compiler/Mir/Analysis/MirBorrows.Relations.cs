// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// A5's relations that last (SPEC 15.6 rule R: "A relation holds from its operation on, so a Loan that enters `a` later enters `b` too"; PLAN
// G3008): into which slots a Loan that enters one goes too.
// Input: what each body of a location ties, by its places (CallFlow.Tied); the values that go into a group which keeps its Origins (IsPart).
// Output: Onward, the upper half of a slot's word in the state: the set of slots that it leads to. It is no Loan, so no value takes it.
// Classes: slots that a relation of the view may join are one class, each of them crosses heads; a class has one more entry in the state, behind
// the slots that cross heads: those of its slots that lead somewhere, so that Side and EndSlot visit these alone. They stand in the upper half too:
// the lower half of a word is Loans everywhere. Without a relation there is no class.
// Invariants: at each location Onward is closed on EVERY path that comes there, so entering takes one step. Relate closes it at the operation, a
// join unites and never closes: two relations that hold on different paths alone make no chain. EndSlot alone takes a slot out, from the kept
// sides too, and leaves what went through it. An equality is two directions of one Relate: both sides are read before the first write.
// A slot that leads anywhere leads to itself too, so storages that are equal have one set. A side that is kept counts when all its slots have ended.
// Which pairs count is asked in one place (Counts): one with a place that has no spot, a constant's or one behind a raw layer, does not.
// A `drop` ties nothing: what its Type relates in the value, the call or the store that made the value has tied, and that lasts.
// Must not: move a Loan, or ask for a form: a whole store ends relations because it ends slots.
internal sealed partial class MirBorrows
{
    private readonly List<int> keeping = []; // The places that kept has, of the location.
    private Side[] kept = []; // By place: its side before the location ended a slot, without those that ended.
    private bool[] isKept = [];
    private (int Slots, int To)[] stood = []; // By kept place: its slots and where they led when it was kept, those that ended since among both.
    private int[] placeSlots = []; // By place of the body that is related, or of a value's part and its group's own: its slots.
    private int[] equals = []; // By place: the first one with a slot that the body makes equal to it, itself where there is none.
    private ulong[] ways = []; // By place: a bit for each other one that it leads to (Ties).
    private int wayWords;
    private int[] classes = []; // By slot: its class's entry in the state, -1 for none; asked only where classCount is not 0.
    private int[] classEntries = []; // By spot: at a class's root, its entry.
    private int classCount;
    private int[] leads = []; // SideOf: the slots that lead to the side's, in order.

    /// <summary>Gets a value indicating whether a relation of the view may join two slots; without one there is no entry for any.</summary>
    internal bool Relating => this.classCount > 0;

    // The slots that a slot leads to, of its word in the state.
    private static int Onward(ulong word) => (int)(word >> 32);

    // Whether a flow of a value brings a group that keeps its Origins ("Writing or Moving a part .. begins none of them anew") a storage from
    // outside: the two are equal from then on.
    private bool IsPart(in SpotFlow flow)
        => flow.Kind is SpotFlowKind.Bring or SpotFlowKind.Group && this.Root(flow.From) != this.Root(flow.To) &&
            (this.spots[this.Root(flow.To)].Kind & SpotKind.Own) != 0;

    // Whether a flow of an Assign goes to an exclusive position of a storage that keeps its Origins, a part or one past a reference, in a view with a
    // relation: also where the two ends are one group (IsPart).
    private bool Keeps(in SpotFlow flow, MirPlace target)
        => this.classCount > 0 && (this.IsPart(flow) || (target.Projection != 0 && flow.Kind is SpotFlowKind.Bring or SpotFlowKind.Group));

    // The classes of the view, by groups, before the slots have numbers.
    private void Classes()
    {
        this.classCount = 0;
        for (var graph = 0; this.graphTies.Count > 0 && graph < this.graphEnds.Count - 1; graph++)
        {
            var first = this.graphEnds[graph].Nodes;
            foreach (var tie in this.Flow(graph).Tied)
            {
                var one = this.PlaceOf(graph, tie.LeftInput, tie.LeftPosition);
                var other = this.PlaceOf(graph, tie.RightInput, tie.RightPosition);
                if (!this.Counts(graph, one, other))
                {
                    continue;
                }

                var left = this.SpotsAt(first + one);
                var right = this.SpotsAt(first + other);
                foreach (var spot in left)
                {
                    this.Classed(spot, right[0]);
                }

                foreach (var spot in right)
                {
                    this.Classed(spot, left[0]);
                }
            }
        }

        for (var i = 0; i < this.spotFlowCount; i++)
        {
            if (this.IsPart(this.spotFlows[i]))
            {
                this.Classed(this.spotFlows[i].From, this.spotFlows[i].To);
            }
        }
    }

    // Two spots' groups are of one class; ~spot is the group alone, as in Enter.
    private void Classed(int spot, int other)
    {
        spot = this.Root(spot < 0 ? ~spot : spot);
        other = this.Root(other < 0 ? ~other : other);
        this.spots[spot].Kind |= SpotKind.Flow;
        this.spots[other].Kind |= SpotKind.Flow;
        this.spots[this.ClassOf(spot)].Class = this.ClassOf(other);
    }

    // The root of a group's class, which it is alone in where it had none.
    private int ClassOf(int group)
    {
        if (this.spots[group].Class < 0)
        {
            this.spots[group].Class = group;
        }

        while (this.spots[group].Class is var parent && parent != group)
        {
            group = this.spots[group].Class = this.spots[parent].Class;
        }

        return group;
    }

    // A place of a graph by its input, or the result, and position.
    private int PlaceOf(int graph, int input, int position)
    {
        var first = this.graphEnds[graph].Starts;
        return this.graphStarts[input < 0 ? this.graphEnds[graph + 1].Starts - 2 : first + input] + position;
    }

    // Whether a pair of two places counts: both have a spot. A `.None` has one, and so has a place whose slots have ended.
    private bool Counts(int graph, int left, int right)
        => !this.SpotsAt(this.graphEnds[graph].Nodes + left).IsEmpty && !this.SpotsAt(this.graphEnds[graph].Nodes + right).IsEmpty;

    private bool Leads(int place, int other) => (this.ways[(place * this.wayWords) + (other >> 6)] & (1UL << other)) != 0;

    // Reads what a body ties: the slots of its places, and which of them it makes equal. False for nothing.
    private bool Ties(int graph)
    {
        var tied = this.Flow(graph).Tied;
        if (tied.IsEmpty)
        {
            return false;
        }

        var first = this.graphEnds[graph].Nodes;
        var count = this.graphEnds[graph + 1].Nodes - first;
        this.wayWords = (count + 63) >> 6;
        this.GrowPlaces(count);
        MirDataflow.Grow(ref this.equals, count);
        MirDataflow.Grow(ref this.ways, count * this.wayWords);
        Array.Clear(this.ways, 0, count * this.wayWords);
        foreach (var tie in tied)
        {
            var right = this.PlaceOf(graph, tie.RightInput, tie.RightPosition);
            this.ways[(this.PlaceOf(graph, tie.LeftInput, tie.LeftPosition) * this.wayWords) + (right >> 6)] |= 1UL << right;
        }

        for (var place = 0; place < count; place++)
        {
            this.placeSlots[place] = this.SlotSet(this.SpotsAt(first + place));
            this.equals[place] = place;
            for (var other = 0; other < place && this.equals[place] == place; other++)
            {
                this.equals[place] = this.placeSlots[other] != 0 && this.Leads(other, place) && this.Leads(place, other) ? other : place;
            }
        }

        this.Work += tied.Length + count;
        return true;
    }

    private void GrowPlaces(int count)
    {
        MirDataflow.Grow(ref this.placeSlots, count);
        MirDataflow.Grow(ref this.kept, count);
        MirDataflow.Grow(ref this.isKept, count);
        MirDataflow.Grow(ref this.stood, count);
    }

    // The slots of a place's spots.
    private int SlotSet(ReadOnlySpan<int> spots)
    {
        var set = 0;
        foreach (var spot in spots)
        {
            if (spot < 0)
            {
                set = this.sets.Add(set, this.OwnSlot(~spot));
                continue;
            }

            foreach (var slot in this.SlotsOf(spot))
            {
                set = this.sets.Add(set, slot);
            }
        }

        return set;
    }

    // The slot of a group's own, E where the group has it.
    private int OwnSlot(int spot) => Math.Max(this.spots[this.Root(spot)].Slot, Escaped);

    // Relates the pairs of a body (Ties) of which `results` places are the result's. Equal places are joined to the first of them alone: a place
    // that leads to a or b is one side, so what equals it gives a nothing of b's. One whose slots have ended is still related by its kept side.
    private void Related(ulong[] state, int graph, int results)
    {
        if (results == 0)
        {
            this.RelatedWithin(state, graph, result: false);
        }

        foreach (var tie in this.Flow(graph).Tied)
        {
            var left = this.PlaceOf(graph, tie.LeftInput, tie.LeftPosition);
            var right = this.PlaceOf(graph, tie.RightInput, tie.RightPosition);
            if (left != right && (tie.LeftInput < 0 ? 1 : 0) + (tie.RightInput < 0 ? 1 : 0) == results && this.Counts(graph, left, right) &&
                (!this.Leads(right, left) || this.equals[right] == left))
            {
                this.Relate(state, left, right, both: this.Leads(right, left));
            }
        }

        if (results == 2)
        {
            this.RelatedWithin(state, graph, result: true);
        }
    }

    // A position that stands at two places of one Type (CallFlow.Many): all its storages are equal, before it is related with another place, or for
    // the result's after that.
    private void RelatedWithin(ulong[] state, int graph, bool result)
    {
        foreach (var tie in this.Flow(graph).Tied)
        {
            var place = this.PlaceOf(graph, tie.LeftInput, tie.LeftPosition);
            if (tie.LeftInput < 0 == result && place == this.PlaceOf(graph, tie.RightInput, tie.RightPosition) && this.Counts(graph, place, place))
            {
                this.Relate(state, place, place, both: true);
            }
        }
    }

    // Keeps the side of each operand's place that the call ties with one of its result, before what the call moves ends.
    private void KeepOperands(ulong[] state, int graph)
    {
        foreach (var tie in this.Flow(graph).Tied)
        {
            var left = this.PlaceOf(graph, tie.LeftInput, tie.LeftPosition);
            var right = this.PlaceOf(graph, tie.RightInput, tie.RightPosition);
            if (tie.LeftInput < 0 != tie.RightInput < 0 && this.Counts(graph, left, right))
            {
                this.Keep(state, tie.LeftInput < 0 ? right : left);
            }
        }
    }

    private void Keep(ulong[] state, int place)
    {
        if (!this.isKept[place])
        {
            this.kept[place] = this.SideOf(state, this.placeSlots[place]);
            this.stood[place] = (this.placeSlots[place], this.kept[place].To);
            this.isKept[place] = true;
            this.keeping.Add(place);
        }
    }

    // What goes to the left place goes to all that the right one leads to, and the reverse where they are equal. A kept side takes the other in, and
    // so does each that stood in relation with it (Take): the slots that they were read from may have ended.
    private void Relate(ulong[] state, int left, int right, bool both)
    {
        var from = this.SideAt(state, left);
        var to = this.SideAt(state, right);
        this.Lead(state, from.From, to.To);
        if (both)
        {
            this.Lead(state, to.From, from.To);
        }

        this.Take(left, new(to.To, both ? to.From : 0));
        this.Take(right, new(both ? from.To : 0, from.From));
    }

    // A place is related with a side. Where it is kept, each kept place that led to it leads to where the side leads, and what comes to the side
    // comes to each that it led to; it is among both.
    private void Take(int place, Side side)
    {
        for (var i = 0; this.isKept[place] && i < this.keeping.Count; i++)
        {
            var other = this.keeping[i];
            var to = other == place || this.Overlap(this.stood[other].To, this.stood[place].Slots) ? side.To : 0;
            var from = other == place || this.Overlap(this.stood[place].To, this.stood[other].Slots) ? side.From : 0;
            this.kept[other] = new(this.sets.Union(this.kept[other].To, to), this.sets.Union(this.kept[other].From, from));
        }
    }

    // Whether two sets have an element in common.
    private bool Overlap(int one, int other) => one != 0 && other != 0 && this.sets.Elements(one).ContainsAny(this.sets.Elements(other));

    // Each slot of one set leads to those of another from now on, and to itself: so equal storages have one set.
    private void Lead(ulong[] state, int from, int to)
    {
        foreach (var slot in this.sets.Elements(from))
        {
            var word = this.Word(state, slot);
            var onward = this.sets.Union(this.sets.Add(Onward(word), slot), to);
            if (onward != Onward(word))
            {
                this.Put(slot, State(Placed(word), onward));
                this.Put(this.classes[slot], State(0, this.sets.Add(Onward(this.Word(state, this.classes[slot])), slot)));
            }
        }
    }

    // A place's side: what is kept of it, and what its slots that have not ended have now.
    private Side SideAt(ulong[] state, int place)
    {
        var side = this.SideOf(state, this.placeSlots[place]);
        return this.isKept[place] ? new(this.sets.Union(this.kept[place].To, side.To), this.sets.Union(this.kept[place].From, side.From)) : side;
    }

    // Where a Loan at any of the slots goes, and what goes to one of them; the slots are of one class.
    private Side SideOf(ulong[] state, int slots)
    {
        var to = slots;
        foreach (var slot in this.sets.Elements(slots))
        {
            to = this.sets.Union(to, Onward(this.Word(state, slot)));
        }

        var count = 0;
        if (slots != 0)
        {
            var leading = this.sets.Elements(Onward(this.Word(state, this.classes[this.sets.Elements(slots)[0]])));
            MirDataflow.Grow(ref this.leads, leading.Length);
            foreach (var slot in leading)
            {
                this.leads[count] = slot;
                count += this.Overlap(Onward(this.Word(state, slot)), slots) ? 1 : 0;
            }

            this.Work += leading.Length;
        }

        return new(to, this.sets.Add(slots, this.leads.AsSpan(0, count)));
    }

    // A slot ends with its Loans and its relations; those that went through it stay.
    private void EndSlot(ulong[] state, int slot)
    {
        this.Put(slot, 0);
        if (this.classCount == 0 || this.classes[slot] is not (>= 0 and var entry))
        {
            return;
        }

        var ended = this.sets.Add(0, slot);
        var leading = Onward(this.Word(state, entry));
        foreach (var other in this.sets.Elements(leading))
        {
            var word = this.Word(state, other);
            this.Put(other, State(Placed(word), this.sets.Remove(Onward(word), ended)));
        }

        this.Work += this.sets.Count(leading);
        this.Put(entry, State(0, this.sets.Remove(leading, ended)));
        foreach (var place in this.keeping)
        {
            this.placeSlots[place] = this.sets.Remove(this.placeSlots[place], ended);
            this.kept[place] = new(this.sets.Remove(this.kept[place].To, ended), this.sets.Remove(this.kept[place].From, ended));
        }
    }

    // After a location: nothing is kept.
    private void Forget()
    {
        foreach (var place in this.keeping)
        {
            this.isKept[place] = false;
        }

        this.keeping.Clear();
    }

    /// <summary>One side of a relation: the slots that a Loan at the place goes to, and those from which one comes to it, its own among both.</summary>
    private readonly record struct Side(int To, int From);
}
