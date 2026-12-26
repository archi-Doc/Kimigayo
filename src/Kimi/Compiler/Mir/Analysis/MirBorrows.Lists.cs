// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// The lists of A5's exclusive positions (SPEC 15.6 rule R; PLAN G3008): the slots of each storage that a position leads to.
// Input: the view's spots and what each location's values do with them, in their webs (MirBorrows.Reaching's SpotFlow, MirBorrows.Webs).
// Output: by spot its slots (runs, read by SlotsOf); leaders; the slots' numbers, those that cross heads first; behind these the entries of the
// classes (MirBorrows.Relations), which have numbers as slots do and are none.
// A list has the slot of each position that a value brings, E where the storage may be the caller's, a marked input's own (MirBorrows.Inputs)
// where it is that input's, and a slot of its own where no local's position stands for the storage (Owns; a flow into a part, or one that no
// spot gives). A value below one exclusive layer brings its giver's
// list and leaves the giver's as it is (Bring): `let p = if c => l@uniq else => r@uniq` leads to both, l to its own alone. Below two or more the
// two have one list (Group), for `pp@follow = q` puts a pointer into the local that pp borrows. A value whose taker keeps its Origins (SpotFlow's
// Part) brings no list, for a list holds on every path: a relation joins the two from there on (IsPart). Positions that bring each other their
// lists have one (Condense), so each list is made once, after those that it takes in.
// Invariants: a list has each slot once; a slot that a list of another holder has crosses heads where that holder does.
// Must not: read a Type for what a value does (Reaching), hold a Loan, or join two lists because a name is the same.
internal sealed partial class MirBorrows
{
    private const int Closed = int.MaxValue; // Spot.Visit: Condense has the group and all that it leads to.
    private const int NoWeb = -1; // A group or slot that no web leads to yet.
    private const int ManyWebs = -2; // One that two or more webs lead to.

    private readonly List<int> order = []; // The groups' roots, each after those that bring it their lists.
    private readonly List<int> path = []; // Condense: the groups whose givers are being read, each a giver of the one before.
    private readonly List<int> open = []; // Condense: those met whose cycle is not known.
    private int[] listEntries = []; // What the groups are brought, two entries each: a spot, and the entry after it.
    private int listEntryCount;
    private int[] slotStamps = []; // By slot: the last list that took it.
    private int[] slotWebs = []; // By slot: the web that leads to it, NoWeb or ManyWebs.
    private bool[] owned = []; // By slot: whether it is a group's own, not that of a position or of a class.
    private int[] groupWebs = []; // By spot: at a group's root, the web that has the group, or ManyWebs.
    private int[] leaders = []; // By slot: its first entry where it is a group's own and two or more webs have it in a list, -1 for any other.
    private int[] leaderEntries = []; // Two entries each: such a web, and the entry after it.
    private int slotCount; // With the classes' entries.
    private int flowSlotCount; // What a head stores: the slots that cross heads, then the classes' entries.

    // The webs that lead to a group or slot, with one more.
    private static int Led(int webs, int web) => webs == NoWeb || webs == web ? web : ManyWebs;

    // The slots and the lists of the view: what each group has and is brought, the groups in order, the slots' numbers, then each spot's run.
    private void MakeLists()
    {
        this.listEntryCount = 0;
        for (var w = 0; w < this.webCount; w++)
        {
            this.Owns(w);
        }

        for (var i = 0; i < this.spotFlowCount; i++)
        {
            var (from, to, kind, part) = this.spotFlows[i];
            if (kind != SpotFlowKind.Value && part && (this.spots[to].Kind & SpotKind.Group) != 0)
            {
                this.spots[this.Root(to)].Kind |= SpotKind.Own;
            }
            else if (kind == SpotFlowKind.Group && (this.spots[from].Kind & this.spots[to].Kind & SpotKind.Group) != 0)
            {
                this.Merge(this.Root(to), this.Root(from));
            }
            else if (kind is SpotFlowKind.Group or SpotFlowKind.Bring)
            {
                this.Brings(from, to);
            }
        }

        this.Condense();
        this.Classes();
        this.Extend();
        this.Number();
        this.List();
        this.Work += this.spotCount + this.spotFlowCount + this.listEntryCount;
    }

    // What a web's exclusive positions have by its local's Type alone: a parameter's, a receiver's and the environment's have E, for their storage
    // is the caller's, but where shared layers alone stand above the position (OriginPlace.Shared): that storage is the holder's own.
    // Any other local's have a slot of their own inside a declared, abstract or Closure part that it has by value (Standing.Within).
    private void Owns(int web)
    {
        var local = this.webLocal[web];
        if (!this.grouped[local])
        {
            return;
        }

        var type = cases.TypeOf(new MirPlace(local));
        var positions = types.Positions(type);
        var caller = this.body.Locals[local].Kind == MirLocalKind.Arg;
        var shown = caller ? 0 : this.Show(type);
        for (var p = 0; p < positions.Length; p++)
        {
            ref var spot = ref this.spots[this.spotFirst[web] + p];
            if ((spot.Kind & SpotKind.Group) != 0 && (caller || (this.shown[shown + p] & Standing.Within) != 0))
            {
                spot.Kind |= caller && !positions[p].Shared ? SpotKind.Escapes : SpotKind.Own;
                if (this.MarkerOf(local) == Marker.Input)
                {
                    this.Brings(OwnOf(this.inputOf[local]), this.spotFirst[web] + p);
                }
            }
        }
    }

    // A position brings another what it leads to: a slot, which then crosses heads, or its group's list.
    private void Brings(int from, int to)
    {
        if ((this.spots[to].Kind & SpotKind.Group) == 0)
        {
            (from, to) = (to, from); // Two slots stay two; a slot that an exclusive position goes to is one more that the position leads to.
        }

        if ((this.spots[to].Kind & SpotKind.Group) == 0)
        {
            return;
        }

        var group = this.Root(to);
        if ((this.spots[from].Kind & SpotKind.Slot) != 0)
        {
            this.spots[from].Kind |= SpotKind.Flow;
            this.spots[group].Kind |= from == Escaped ? SpotKind.Escapes : SpotKind.None;
        }

        MirDataflow.Grow(ref this.listEntries, 2 * (this.listEntryCount + 1));
        (this.listEntries[2 * this.listEntryCount], this.listEntries[(2 * this.listEntryCount) + 1]) = (from, -1);
        this.Append(group, this.listEntryCount, this.listEntryCount);
        this.listEntryCount++;
    }

    // Two groups are one, with what both have and are brought.
    private void Merge(int kept, int joined)
    {
        if (kept != joined)
        {
            ref readonly var other = ref this.spots[joined];
            this.spots[kept].Kind |= other.Kind;
            this.Append(kept, other.First, other.Last);
            this.spots[joined].Parent = kept;
        }
    }

    // The entries from one to another after a group's last one.
    private void Append(int group, int first, int last)
    {
        ref var spot = ref this.spots[group];
        if (first < 0)
        {
            return;
        }

        if (spot.Last >= 0)
        {
            this.listEntries[(2 * spot.Last) + 1] = first;
        }

        (spot.First, spot.Last) = (spot.Last >= 0 ? spot.First : first, last);
    }

    // The groups in order, each after its givers; those that bring each other their lists, round a loop, are one (Tarjan's walk, without a stack
    // of calls: a chain is as long as the body).
    private void Condense()
    {
        this.order.Clear();
        var visits = 0;
        for (var spot = 0; spot < this.spotCount; spot++)
        {
            if (this.spots[spot].Parent != spot || (this.spots[spot].Kind & SpotKind.Group) == 0 || this.spots[spot].Visit != 0)
            {
                continue;
            }

            this.Meet(spot, ++visits);
            while (this.path.Count > 0)
            {
                var group = this.path[^1];
                if (this.NextGiver(group) is not (>= 0 and var giver))
                {
                    this.Leave(group);
                }
                else if (this.spots[giver].Visit == 0)
                {
                    this.Meet(giver, ++visits);
                }
                else
                {
                    this.spots[group].Low = Math.Min(this.spots[group].Low, this.spots[giver].Visit);
                }
            }
        }
    }

    private void Meet(int group, int visit)
    {
        ref var spot = ref this.spots[group];
        (spot.Visit, spot.Low, spot.Next) = (visit, visit, spot.First);
        this.path.Add(group);
        this.open.Add(group);
    }

    // The next group that brings another its list, -1 after the last.
    private int NextGiver(int group)
    {
        ref var spot = ref this.spots[group];
        while (spot.Next >= 0)
        {
            var giver = this.listEntries[2 * spot.Next];
            spot.Next = this.listEntries[(2 * spot.Next) + 1];
            if ((this.spots[giver].Kind & SpotKind.Group) != 0)
            {
                return this.Root(giver);
            }
        }

        return -1;
    }

    // A group whose givers are all met: the first of its cycle takes in the others.
    private void Leave(int group)
    {
        this.path.RemoveAt(this.path.Count - 1);
        var low = this.spots[group].Low;
        if (this.path.Count > 0)
        {
            this.spots[this.path[^1]].Low = Math.Min(this.spots[this.path[^1]].Low, low);
        }

        if (low != this.spots[group].Visit)
        {
            return;
        }

        for (var last = -1; last != group;)
        {
            last = this.open[^1];
            this.open.RemoveAt(this.open.Count - 1);
            this.spots[last].Visit = Closed;
            this.Merge(group, last);
        }

        this.order.Add(group);
    }

    // What goes along the lists before the slots have numbers: E from a giver to those that it brings its list; that a holder crosses heads, and its
    // class, from these to the giver, whose own slot they lead to.
    private void Extend()
    {
        for (var spot = 0; spot < this.spotCount; spot++)
        {
            this.spots[this.Root(spot)].Kind |= this.spots[spot].Kind & SpotKind.Flow;
        }

        foreach (var group in this.order)
        {
            for (var entry = this.spots[group].First; entry >= 0; entry = this.listEntries[(2 * entry) + 1])
            {
                this.spots[group].Kind |= this.spots[this.Root(this.listEntries[2 * entry])].Kind & SpotKind.Escapes;
            }
        }

        for (var i = this.order.Count - 1; i >= 0; i--)
        {
            var classed = this.spots[this.order[i]].Class >= 0;
            var crosses = this.spots[this.order[i]].Kind & SpotKind.Flow;
            if (classed && (this.spots[this.order[i]].Kind & SpotKind.Escapes) != 0)
            {
                this.Classed(Escaped, this.order[i]);
            }

            for (var entry = this.spots[this.order[i]].First; entry >= 0; entry = this.listEntries[(2 * entry) + 1])
            {
                this.spots[this.Root(this.listEntries[2 * entry])].Kind |= crosses;
                if (classed)
                {
                    this.Classed(this.listEntries[2 * entry], this.order[i]);
                }
            }
        }
    }

    // The slots: E, then those that cross heads, then, behind the classes' entries, the others: a Slot position's, and the group's own where its list
    // has no E.
    private void Number()
    {
        this.slotCount = 0;
        MirDataflow.Grow(ref this.owned, 2 * this.spotCount); // A class has a spot of its own.
        Array.Clear(this.owned, 0, 2 * this.spotCount);
        for (var pass = 0; pass < 2; pass++)
        {
            for (var spot = 0; spot < this.spotCount; spot++)
            {
                ref var at = ref this.spots[spot];
                var owns = (at.Kind & SpotKind.Slot) != 0 || (at.Parent == spot && (at.Kind & (SpotKind.Own | SpotKind.Escapes)) == SpotKind.Own);
                if (owns && ((at.Kind & SpotKind.Flow) != 0) == (pass == 0))
                {
                    this.owned[this.slotCount] = (at.Kind & SpotKind.Slot) == 0;
                    at.Slot = this.slotCount++;
                }
            }

            if (pass == 0)
            {
                MirDataflow.Grow(ref this.classEntries, this.spotCount);
                for (var spot = 0; spot < this.spotCount; spot++)
                {
                    this.classEntries[spot] = this.spots[spot].Class == spot ? this.slotCount + this.classCount++ : -1;
                }

                this.slotCount += this.classCount;
                this.flowSlotCount = this.slotCount;
            }
        }

        if (this.classCount > 0)
        {
            MirDataflow.Grow(ref this.classes, this.slotCount);
            Array.Fill(this.classes, -1, 0, this.slotCount);
            for (var spot = 0; spot < this.spotCount; spot++)
            {
                if (this.spots[spot] is { Slot: >= 0 and var slot, Class: >= 0 })
                {
                    this.classes[slot] = this.classEntries[this.ClassOf(spot)];
                }
            }
        }
    }

    // Each spot's run of slots: a Slot position's its own; a group's its own, E and what it is brought, each once, one run for all its positions.
    private void List()
    {
        MirDataflow.Grow(ref this.runs, this.spotCount);
        MirDataflow.Grow(ref this.groupWebs, this.spotCount);
        MirDataflow.Grow(ref this.slotStamps, this.slotCount);
        MirDataflow.Grow(ref this.slotWebs, this.slotCount);
        Array.Fill(this.groupWebs, NoWeb, 0, this.spotCount);
        Array.Fill(this.slotStamps, -1, 0, this.slotCount);
        Array.Fill(this.slotWebs, NoWeb, 0, this.slotCount);
        var count = 0;
        for (var spot = 0; spot < this.spotCount; spot++)
        {
            ref var web = ref this.groupWebs[this.Root(spot)];
            web = Led(web, this.spots[spot].Web);
            if ((this.spots[spot].Kind & SpotKind.Group) == 0)
            {
                var first = count;
                count = this.Take(this.spots[spot].Slot, spot, count);
                this.runs[spot] = new(first, count - first);
            }
        }

        foreach (var group in this.order)
        {
            var first = count;
            this.runs[group] = default; // A cycle brings itself its list.
            count = this.Take(this.spots[group].Slot, group, count);
            count = this.Take((this.spots[group].Kind & SpotKind.Escapes) != 0 ? Escaped : -1, group, count);
            for (var entry = this.spots[group].First; entry >= 0; entry = this.listEntries[(2 * entry) + 1])
            {
                var brought = this.runs[this.Root(this.listEntries[2 * entry])];
                for (var i = brought.Start; i < brought.Start + brought.Count; i++)
                {
                    count = this.Take(this.slotLists[i], group, count);
                }

                this.Work += brought.Count;
            }

            this.runs[group] = new(first, count - first);
            for (var i = first; i < count; i++)
            {
                ref var web = ref this.slotWebs[this.slotLists[i]];
                web = Led(web, this.groupWebs[group]);
            }
        }

        for (var spot = 0; spot < this.spotCount; spot++)
        {
            this.runs[spot] = this.runs[this.Root(spot)];
        }

        this.Leaders();
    }

    // The webs of each group's own slot that two or more have in a list, for it ends with the last of them (Lasts). Those of the group itself are
    // among them: its list begins with that slot (List). A local's slot ends with the local alone, whoever leads to it.
    private void Leaders()
    {
        MirDataflow.Grow(ref this.leaders, this.slotCount);
        Array.Fill(this.leaders, -1, 0, this.slotCount);
        Array.Fill(this.groupWebs, NoWeb, 0, this.spotCount);
        var count = 0;
        for (var spot = 0; spot < this.spotCount; spot++)
        {
            var web = this.spots[spot].Web;
            if ((this.spots[spot].Kind & SpotKind.Group) == 0 || this.groupWebs[this.Root(spot)] == web)
            {
                continue;
            }

            this.groupWebs[this.Root(spot)] = web;
            foreach (var slot in this.SlotsOf(spot))
            {
                if (this.owned[slot] && this.slotWebs[slot] == ManyWebs)
                {
                    MirDataflow.Grow(ref this.leaderEntries, 2 * (count + 1));
                    (this.leaderEntries[2 * count], this.leaderEntries[(2 * count) + 1]) = (web, this.leaders[slot]);
                    this.leaders[slot] = count++;
                }
            }

            this.Work += this.runs[spot].Count;
        }
    }

    // One more slot of a list, -1 for none; the slots after it.
    private int Take(int slot, int list, int count)
    {
        if (slot < 0 || this.slotStamps[slot] == list)
        {
            return count;
        }

        MirDataflow.Grow(ref this.slotLists, count + 1);
        (this.slotLists[count], this.slotStamps[slot]) = (slot, list);
        return count + 1;
    }

    // A group's root, its path halved.
    private int Root(int spot)
    {
        while (this.spots[spot].Parent is var parent && parent != spot)
        {
            spot = this.spots[spot].Parent = this.spots[parent].Parent;
        }

        return spot;
    }
}
