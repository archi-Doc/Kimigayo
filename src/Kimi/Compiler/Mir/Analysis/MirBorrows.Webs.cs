// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// A5's webs (SPEC 15.6 rule R: "A local's begin anew whenever the whole local receives a value"; PLAN G3008): a local with an exclusive position
// that several whole stores fill has its spots once for each web, the stores that reach a common location, so that what an exclusive position
// leads to after `p = b@uniq` is not joined with what it led to before.
// Input: the whole stores, whole Moves and StorageDeads that Reaching's pass met (WebEvent), by block; the dataflow's block order and edges.
// Output: current, each local's web at the location that is walked: EnterWebs sets it at a block, Cross moves it past a location; and each spot
// of SpotFlow and of a graph's places in its web: the source and an operand's in the web from before the location, the target and the result's in
// the one from after it.
// A Move and StorageDead end a web, so nothing dead joins two webs at a head. A parameter is never stored whole (SPEC 7), so it has one.
// Must not: number a slot or read a flow.
internal sealed partial class MirBorrows
{
    private const int NoEvent = -2; // webTails: the block has no event of the local.

    private readonly List<int> webbed = []; // The locals with more than one whole store and an exclusive position.
    private bool[] grouped = []; // By local: whether a position of it is a group's.
    private int[] current = []; // By local: its web at the location walked; itself where it has one.
    private WebEvent[] webEvents = []; // In the walk's order.
    private int webEventCount;
    private int[] webStarts = []; // By block: its first event.
    private int[] storeParent = []; // By store (its event): the web's union-find.
    private int[] storeWeb = []; // By a web's root store: the web, -1 for one not numbered.
    private int[] webHeads = []; // By block and webbed local: a store that reaches the head, -1 for none.
    private int webEvent; // The next event of the block that is walked (Cross).
    private int[] webTails = []; // By block and webbed local: the store that leaves it, -1 for none, NoEvent where the block has no event of it.

    // A whole store into a local, a whole Move out of it or its StorageDead at a location.
    private void AddWebEvent(int local, int location, bool stores)
    {
        if (this.grouped[local])
        {
            MirDataflow.Grow(ref this.webEvents, this.webEventCount + 1);
            this.webEvents[this.webEventCount++] = new(local, location, stores);
        }
    }

    private void WholeStore(MirPlace place, int location)
    {
        if (place is { Root: >= 0 and var local, Projection: 0 })
        {
            this.AddWebEvent(local, location, stores: true);
        }
    }

    // The webs of the view: which stores reach a common head, then a number for each web, the first store's its local's own, and the flows' spots.
    private void Webs()
    {
        this.webbed.Clear();
        for (var i = 0; i < this.body.Locals.Length; i++)
        {
            var stores = 0;
            for (var store = this.referFirst[i]; this.grouped[i] && stores < 2 && store >= 0; store = this.referStores[(2 * store) + 1])
            {
                stores++;
            }

            if (stores > 1 && this.grouped[i])
            {
                this.webbed.Add(i);
            }
        }

        if (this.webbed.Count == 0)
        {
            return;
        }

        var (blocks, width) = (this.body.Blocks.Length, this.webbed.Count);
        MirDataflow.Grow(ref this.storeParent, this.webEventCount);
        MirDataflow.Grow(ref this.storeWeb, this.webEventCount);
        MirDataflow.Grow(ref this.webHeads, blocks * width);
        MirDataflow.Grow(ref this.webTails, blocks * width);
        Array.Fill(this.webHeads, -1, 0, blocks * width);
        Array.Fill(this.webTails, NoEvent, 0, blocks * width);
        for (var i = 0; i < this.webEventCount; i++)
        {
            (this.storeParent[i], this.storeWeb[i]) = (i, -1);
        }

        for (var block = 0; block < blocks; block++)
        {
            for (var e = this.webStarts[block]; e < this.webStarts[block + 1]; e++)
            {
                if (this.webbed.BinarySearch(this.webEvents[e].Local) is >= 0 and var k)
                {
                    this.webTails[(block * width) + k] = this.webEvents[e].Stores ? e : -1;
                }
            }
        }

        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var block in flow.Order)
            {
                grew |= this.Arriving(block, width);
            }
        }

        this.NumberWebs();
        for (var block = 0; block < blocks; block++)
        {
            this.EnterWebs(block);
            for (var i = 0; i <= this.body.Blocks[block].Count; i++)
            {
                var location = this.Location(block, i);
                var (first, count) = this.spotFlowsAt[location];
                for (var f = first; f < first + count; f++)
                {
                    this.spotFlows[f] = this.spotFlows[f] with { From = this.InWeb(this.spotFlows[f].From) };
                }

                var (_, _, start, result, after, end) = this.deliveries[location];
                var places = CollectionsMarshal.AsSpan(this.placeSpots);
                this.InWebs(places[start..result]);
                this.InWebs(places[after..end]);
                this.Cross(location);
                for (var f = first; f < first + count; f++)
                {
                    this.spotFlows[f] = this.spotFlows[f] with { To = this.InWeb(this.spotFlows[f].To) };
                }

                this.InWebs(places[result..after]);
            }
        }
    }

    // The stores that arrive at a block's head: one stands for them all, for they are one web. Whether a local has its first there.
    private bool Arriving(int block, int width)
    {
        var grew = false;
        foreach (var from in flow.Predecessors(block))
        {
            for (var k = 0; k < width; k++)
            {
                var tail = this.webTails[(from * width) + k];
                var store = tail == NoEvent ? this.webHeads[(from * width) + k] : tail;
                ref var head = ref this.webHeads[(block * width) + k];
                grew |= store >= 0 && head < 0;
                if (store >= 0 && head >= 0)
                {
                    this.storeParent[this.Web(store)] = this.Web(head);
                }

                head = head < 0 ? store : head;
            }

            this.Work += width;
        }

        return grew;
    }

    // Each web's number and spots: a local's first store has the local's own.
    private void NumberWebs()
    {
        for (var store = 0; store < this.webEventCount; store++)
        {
            var local = this.webEvents[store].Local;
            if (!this.webEvents[store].Stores || this.webbed.BinarySearch(local) < 0)
            {
                continue;
            }

            ref var web = ref this.storeWeb[this.Web(store)];
            if (web < 0 && this.current[local] == local)
            {
                (web, this.current[local]) = (local, -1); // current is set again at each block (EnterWebs).
            }
            else if (web < 0)
            {
                web = this.webCount++;
                MirDataflow.Grow(ref this.webLocal, this.webCount);
                MirDataflow.Grow(ref this.spotFirst, this.webCount);
                (this.webLocal[web], this.spotFirst[web]) = (local, this.spotCount);
                var positions = types.Positions(cases.KnownType(this.body.Locals[local].Type)).Length;
                for (var p = 0; p < positions; p++)
                {
                    this.AddSpot(web, this.spots[this.spotFirst[local] + p].Kind);
                }
            }
        }
    }

    // Each webbed local's web at a block's head; the local's first where no store reaches it.
    private void EnterWebs(int block)
    {
        this.webEvent = this.webbed.Count > 0 ? this.webStarts[block] : 0;
        for (var k = 0; k < this.webbed.Count; k++)
        {
            var store = this.webHeads[(block * this.webbed.Count) + k];
            this.current[this.webbed[k]] = store < 0 ? this.webbed[k] : this.storeWeb[this.Web(store)];
        }
    }

    // Past a location: a local that it stores whole is in that store's web.
    private void Cross(int location)
    {
        for (; this.webbed.Count > 0 && this.webEvent < this.webEventCount && this.webEvents[this.webEvent].Location == location; this.webEvent++)
        {
            ref readonly var at = ref this.webEvents[this.webEvent];
            if (at.Stores && this.webbed.BinarySearch(at.Local) >= 0)
            {
                this.current[at.Local] = this.storeWeb[this.Web(this.webEvent)];
            }
        }
    }

    // The web of a local after the location that is planned, which stores it whole.
    private int WebAfter(int local)
    {
        for (var e = this.webEvent; this.webbed.BinarySearch(local) >= 0 && e < this.webEventCount && this.webEvents[e].Location == this.planLocation; e++)
        {
            if (this.webEvents[e].Stores && this.webEvents[e].Local == local)
            {
                return this.storeWeb[this.Web(e)];
            }
        }

        return this.current[local];
    }

    // A spot of a local's first web in the local's current one.
    private int InWeb(int spot)
    {
        if (spot <= Escaped)
        {
            return spot;
        }

        var local = this.spots[spot].Web;
        return this.spotFirst[this.current[local]] + spot - this.spotFirst[local];
    }

    private void InWebs(Span<int> places)
    {
        foreach (ref var spot in places)
        {
            spot = spot < 0 ? ~this.InWeb(~spot) : this.InWeb(spot);
        }
    }

    private int Web(int store)
    {
        while (this.storeParent[store] is var parent && parent != store)
        {
            store = this.storeParent[store] = this.storeParent[parent];
        }

        return store;
    }

    /// <summary>What a location does with a local's web: a whole store begins one, a whole Move or StorageDead ends it.</summary>
    private readonly record struct WebEvent(int Local, int Location, bool Stores);
}
