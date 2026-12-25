// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// The slots that a check reads for a holder or a value (SPEC 15.6, 15.6.3; PLAN G3008).
// Input: the positions of each local's case Type and the slots that they reach, by web (MirBorrows.Reaching, MirBorrows.Lists).
// Output: by web, its readings: each slot that a position which the value carries reaches (OriginPlace.Held), with whether that position lies behind
// shared layers alone (OriginPlace.Shared). A slot that positions of both kinds reach is two readings: read as shared alone, a write through the
// other position would be passed over.
// A reading is one number, 2 * slot + 1 for a shared one, by which the check sets keep what they have read (MirBorrows.CheckSets).
// Must not: read a state, or choose a web.
internal sealed partial class MirBorrows
{
    private SlotRun[] readingRuns = []; // By web: its run in readings.
    private int[] readings = [];
    private int[] readingStamps = []; // By reading: the last web that has it.
    private int[] groupStamps = []; // By group's root, twice: the last web whose shared, or other, positions were read there.

    private static int Reading(int slot, bool shared) => (2 * slot) + (shared ? 1 : 0);

    private ReadOnlySpan<int> ReadingsOf(int web) => this.readings.AsSpan(this.readingRuns[web].Start, this.readingRuns[web].Count);

    // The readings of each web of the view.
    private void Readings()
    {
        MirDataflow.Grow(ref this.readingRuns, this.webCount);
        MirDataflow.Grow(ref this.readingStamps, 2 * this.slotCount);
        MirDataflow.Grow(ref this.groupStamps, 2 * this.spotCount);
        Array.Fill(this.readingStamps, -1, 0, 2 * this.slotCount);
        Array.Fill(this.groupStamps, -1, 0, 2 * this.spotCount);
        var count = 0;
        for (var web = 0; web < this.webCount; web++)
        {
            var first = count;
            var positions = types.Positions(cases.KnownType(this.body.Locals[this.webLocal[web]].Type));
            for (var p = 0; p < positions.Length; p++)
            {
                if (!positions[p].Held || !this.Stands(positions[p]))
                {
                    continue;
                }

                var spot = this.SpotOf(web, p);
                ref var stamp = ref this.groupStamps[Reading(this.Root(spot), positions[p].Shared)];
                if (stamp == web)
                {
                    continue;
                }

                stamp = web;
                foreach (var slot in this.SlotsOf(spot))
                {
                    var reading = Reading(slot, positions[p].Shared);
                    if (this.readingStamps[reading] != web)
                    {
                        this.readingStamps[reading] = web;
                        MirDataflow.Grow(ref this.readings, count + 1);
                        this.readings[count++] = reading;
                    }
                }
            }

            this.readingRuns[web] = new(first, count - first);
            this.Work += positions.Length + count - first;
        }
    }

    // The slot of a local's first position where that is its own, as a reference's is: where a Loan issued into it stands; -1 for none.
    private int FirstSlot(int local)
        => local >= 0 && this.holding[local] && this.spots[this.SpotOf(this.current[local], 0)] is { Slot: >= 0 and var slot } spot && (spot.Kind & SpotKind.Slot) != 0 ? slot : -1;
}
