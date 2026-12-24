// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

// A5's Loans by the Origins of a slot (SPEC 15.6.4; PLAN G3193): which Loans of the naming run may stand at one. There a call's graph has one node for
// all the Origins that a projection may stand for (MirBorrows.Contracts' AddGroupEnds), so a chain over it, in the graph or by a relation that lasts
// (MirBorrows.Relations), leads from each of them to where any other does.
// Input: the Types of the locals whose positions a slot stands for; the body's relations, with what its nested bodies form (MirOrigins.Reaches).
// Output: a set without the Loans whose own Origin outlives none of a slot's.
// Invariants: a Loan stands at an Origin that its own outlives, so one that is left out is on no path there. The Origins of the storage that the caller sees
// (E) are Fixed; a marked input's slot takes every Loan.
// Must not: be asked before the view has its slots, leave out a marker, or decide alone: some Loans come over a call without a relation of the body, which
// the run before, without names, keeps. That run is temporary (PLAN G3193): it goes when the origin judge has these relations of 15.6.4, of a callable that
// is handed on with what it captures, of the identity that a `when` clause gives, and of a projection that is read with an Origin (`P during a`).
internal sealed partial class MirBorrows
{
    private readonly List<(int Member, int Choice, BoundOrigin? Origin)> slotEnds = []; // Each Loan's own Origin, then a slot's.
    private readonly List<(int From, int To)> slotPairs = [];
    private SourceRef? namingAt; // The site of a call whose graph has a projection that names Origins; null for none.
    private bool slotsRead; // Whether the lists below are the view's.
    private int[] outliving = []; // By slot: the Loans whose own Origin outlives one of its Origins, -1 until it is asked.
    private int[] slotSpots = []; // By slot: its first spot, plus one.
    private int[] nextSpots = []; // By spot: the next one of its slot, plus one.

    // What of a set may stand at a slot.
    private int Outliving(int slot, int set)
    {
        if (!this.naming || this.namingAt is not { } site || set == 0 || (slot > Escaped && slot <= this.carried))
        {
            return set;
        }

        if (!this.slotsRead)
        {
            this.ReadSlots();
        }

        if (this.outliving[slot] < 0)
        {
            this.outliving[slot] = this.OutlivingAt(slot, site);
        }

        var others = this.sets.Elements(this.sets.Remove(set, this.outliving[slot]));
        var first = others.BinarySearch(this.loanBase); // The markers come before the Loans.
        others = others[(first < 0 ? ~first : first)..];
        return others.IsEmpty ? set : this.sets.Remove(set, this.sets.Add(0, others));
    }

    private void ReadSlots()
    {
        this.slotsRead = true;
        MirDataflow.Grow(ref this.outliving, this.slotCount);
        MirDataflow.Grow(ref this.slotSpots, this.slotCount);
        MirDataflow.Grow(ref this.nextSpots, this.spotCount);
        Array.Fill(this.outliving, -1, 0, this.slotCount);
        Array.Clear(this.slotSpots, 0, this.slotCount);
        for (var spot = 0; spot < this.spotCount; spot++)
        {
            if (this.spots[this.Root(spot)].Slot is >= 0 and var slot)
            {
                (this.nextSpots[spot], this.slotSpots[slot]) = (this.slotSpots[slot], spot + 1);
            }
        }

        this.slotEnds.Clear();
        for (var location = 0; location < this.body.Statements.Length; location++)
        {
            if (this.loanAt[location] is >= 0 and var loan)
            {
                var places = types.Positions(cases.TypeOf(this.body.Statements[location].Place));
                this.AddSlotEnd(loan, places.IsEmpty ? null : places[0].Origin);
            }
        }
    }

    private int OutlivingAt(int slot, SourceRef site)
    {
        var loans = this.slotEnds.Count;
        for (var spot = this.slotSpots[slot] - 1; spot >= 0; spot = this.nextSpots[spot] - 1)
        {
            if (this.spots[spot].Web is not (>= 0 and var web))
            {
                this.AddSlotEnd(-1, BoundOrigin.Static);
                continue;
            }

            var local = this.webLocal[web];
            var places = types.Positions(cases.KnownType(this.body.Locals[local].Type));
            foreach (ref readonly var at in this.apart[local] ? places.Slice(spot - this.spotFirst[web], 1) : places)
            {
                this.AddSlotEnd(-1, at.Hidden is null ? at.Origin : BoundOrigin.Static);
                foreach (var named in types.NamedOrigins(at.Hidden))
                {
                    this.AddSlotEnd(-1, named);
                }
            }
        }

        this.slotPairs.Clear();
        this.origins.Reaches(CollectionsMarshal.AsSpan(this.slotEnds), site, this.slotPairs);
        this.slotEnds.RemoveRange(loans, this.slotEnds.Count - loans);
        var set = 0;
        foreach (var (loan, _) in this.slotPairs)
        {
            set = this.sets.Add(set, this.loanBase + loan);
        }

        return set;
    }

    // An Origin that a layer does not state, or that a call leaves its callee, may be any.
    private void AddSlotEnd(int member, BoundOrigin? origin)
        => this.slotEnds.Add((member, 0, origin is null || types.IsCalleeOrigin(origin, null, this.body.Key.Body) ? null : origin));
}
