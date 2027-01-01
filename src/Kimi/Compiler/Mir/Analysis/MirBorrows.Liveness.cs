// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// A5's liveness (A3 5, Liveness; SPEC 15.6): by Move Path, in MirMoveData's own numbers, whether the value there may be used later. Each location's
// touches set or end a range of paths (MirBorrows.Parts says which, and what each bit stands for): a part is used where a Place reads, Moves, borrows
// or goes through it or a destruction observes it; its value ends where it is written whole, or its storage ends. Solved backward over the dataflow's
// chains; the backward replay keeps the words of each touch after its location, from which the checks replay rebuilds every location's live paths.
// After a Return local 0 is live, as the caller uses the value it delivers (the exit's fact, R4-M156). A second lane, of a view that has one, is the
// use by a Drop past the destruction walk's bound, whose class is unknown: the check sets read it where the path is not used (DECISIONS R4-M153).
// Where a part that a Drop uses may have been taken out of its local, A1 says whether it is there (Here; SPEC 15.1.6, 16.3.2; PLAN G4138).
internal sealed partial class MirBorrows
{
    private const byte Uses = 1 << 0; // The lanes, as a touch sets them.
    private const byte Unsure = 1 << 1;
    private const byte Kills = 1 << 2; // A touch alone: both lanes end.

    private (int Start, int Count)[] touched = []; // By location: its touches.
    private Touch[] touches = [];
    private ulong[] liveAfter = []; // By touch, from its After on: the words of its paths after its location.
    private ulong[] live = []; // The live paths of the location that is carried.
    private ulong[] liveGroups = []; // By 64 groups of 64 paths: those with a live one, so that a location's reading finds its live paths alone.
    private int touchCount;
    private int afterCount;
    private int advanced; // The location after which those are live, -1 before a chain's first.
    private int lanes; // 2 in a view that has a Drop past the destruction walk's bound, else 1.
    private ulong[] asked = []; // By 64 paths: those that a Drop uses only where they may be.
    private bool asks; // Whether there is one.

    // The words of a state: the lanes of every path, and what a head stores of them.
    private int LiveWords => this.lanes * ((moves.Paths.Length + 63) >> 6);

    private int FlowWords => this.lanes * ((moves.CarrierCount + 63) >> 6);

    // Each location's touches (A3 5).
    private void Touches()
    {
        var statements = this.body.Statements;
        MirDataflow.Grow(ref this.touched, statements.Length + this.body.Blocks.Length);
        (this.touchCount, this.afterCount, this.asks) = (0, 0, false);
        MirDataflow.Grow(ref this.asked, (moves.Paths.Length + 63) >> 6);
        this.asked.AsSpan(0, (moves.Paths.Length + 63) >> 6).Clear();
        var visitor = new Touching(this);
        for (var block = 0; block < this.body.Blocks.Length; block++)
        {
            ref readonly var data = ref this.body.Blocks[block];
            for (var i = 0; i <= data.Count; i++)
            {
                var start = this.touchCount;
                var site = this.OpenAt(this.Location(block, i));
                visitor.At(block, i < data.Count ? statements[data.Start + i].Kind : MirStatementKind.Assign);
                MirUses.ForEach(cases, new(block, i), ref visitor);
                this.touched[this.Location(block, i)] = (start, this.touchCount - start);
                types.CloseSite(site);
            }
        }

        MirDataflow.Grow(ref this.liveAfter, this.afterCount);
        MirDataflow.Grow(ref this.live, this.LiveWords);
        MirDataflow.Grow(ref this.liveGroups, (moves.Paths.Length + 4095) >> 12);
        if (this.asks)
        {
            init.Ask(this.body, this.view, this.program.Problems, this.asked.AsSpan(0, (moves.Paths.Length + 63) >> 6));
        }

        this.Work += statements.Length + this.body.Blocks.Length + this.touchCount;
    }

    // A touch of the part that a Place names (Inline).
    private void Mark(MirPlace place, byte flags)
    {
        if (flags == 0 || place.Root < 0 || !this.holding[place.Root])
        {
            return;
        }

        var part = this.Inline(place);
        if (part.Projection == 0 || this.Holds(cases.KnownTypeOf(part)))
        {
            var path = moves.Find(part, out _);
            this.Touched(path, moves.Paths[path].End, flags);
        }
    }

    // A Drop's touches (A3 5, R4-M6): what its destruction observes (dropUses), where a `drop` that it runs can use a Loan there.
    private void Dropped(MirPlace place, int block)
    {
        var (_, start, count) = this.droppings[block];
        var observes = count > 0 && this.Observes(place, this.Location(block, this.body.Blocks[block].Count));
        foreach (ref readonly var use in CollectionsMarshal.AsSpan(this.dropUses).Slice(start, count))
        {
            if (observes || use.Lane == Unsure)
            {
                this.Touched(use.First, use.End, use.Lane);
                this.asks |= use.Asks;
                MirDataflow.Apply(this.asked, 1, use.First, use.End, set: use.Asks ? 1 : 0, clear: 0);
            }
        }
    }

    private void Touched(int first, int end, byte flags)
    {
        MirDataflow.Grow(ref this.touches, this.touchCount + 1);
        var touch = new Touch(first, end, flags, this.afterCount);
        this.touches[this.touchCount++] = touch;
        this.afterCount += this.Words(touch).Count;
    }

    // The words of a state that have a touch's paths.
    private (int First, int Count) Words(in Touch touch)
        => (this.lanes * (touch.First >> 6), this.lanes * (((touch.End - 1) >> 6) - (touch.First >> 6) + 1));

    // Whether a part of a local is live after the location that is carried.
    private bool IsLive(int local)
    {
        var (first, end) = this.PathsOf(local);
        return MirDataflow.Any(this.live, this.lanes, 0, first, end) || (this.lanes > 1 && MirDataflow.Any(this.live, this.lanes, 1, first, end));
    }

    // The first path from a number on that is live there, -1 for none; in the second lane one that the first has not.
    private int NextLive(int from, int lane)
    {
        for (var at = from >> 12; at << 12 < moves.Paths.Length; at++)
        {
            for (var groups = this.liveGroups[at] & (ulong.MaxValue << (at == from >> 12 ? from >> 6 : 0)); groups != 0; groups &= groups - 1)
            {
                var group = (at << 6) + BitOperations.TrailingZeroCount(groups);
                var paths = this.Here(group, lane) & (ulong.MaxValue << (group == from >> 6 ? from : 0));
                if (paths != 0)
                {
                    return (group << 6) + BitOperations.TrailingZeroCount(paths);
                }
            }
        }

        return -1;
    }

    // Of 64 paths, by their number, those live in a lane alone after that location, but what a Drop uses and is not there by now. Before a chain's first
    // location each of these counts.
    private ulong Here(int group, int lane)
        => this.live[(group * this.lanes) + lane] & (lane > 0 ? ~this.live[group * this.lanes] : ulong.MaxValue) &
            (this.asks && this.advanced >= 0 ? init.Holds(this.advanced, group) : ulong.MaxValue);

    // The live paths before a chain's head, then after each location that is carried.
    private void Enter(int head)
    {
        this.live.AsSpan(0, this.LiveWords).Clear();
        this.liveGroups.AsSpan(0, (moves.Paths.Length + 4095) >> 12).Clear();
        this.Enliven(0, flow.Before(head));
        this.advanced = -1;
    }

    // Takes words of a state as the live paths', from a word on.
    private void Enliven(int word, ReadOnlySpan<ulong> words)
    {
        words.CopyTo(this.live.AsSpan(word));
        for (var group = word / this.lanes; group < (word + words.Length) / this.lanes; group++)
        {
            var bit = 1UL << group;
            var any = this.live[group * this.lanes] | this.live[(group * this.lanes) + this.lanes - 1];
            this.liveGroups[group >> 6] = any == 0 ? this.liveGroups[group >> 6] & ~bit : this.liveGroups[group >> 6] | bit;
        }
    }

    private void Advance(int location)
    {
        this.advanced = location;
        var (start, count) = this.touched[location];
        foreach (ref readonly var touch in this.touches.AsSpan(start, count))
        {
            var (word, words) = this.Words(touch);
            this.Enliven(word, this.liveAfter.AsSpan(touch.After, words));
        }
    }

    /// <summary>A touch of the paths [First, End) at a location: the lanes that it sets, or Kills, and where their words after the location begin
    /// in liveAfter.</summary>
    private readonly record struct Touch(int First, int End, byte Flags, int After);

    // The backward problem over the paths' lanes: before each location, its kills cleared and its uses set; recording, the words after it.
    private struct Liveness(MirBorrows owner, ulong[] state) : IMirFlow
    {
        internal bool Recording { get; set; }

        public readonly void Entry() => state.AsSpan(0, owner.LiveWords).Clear();

        public void Block(int block)
        {
            // The exit's fact (IMirFlow.Entry): a Return delivers local 0 to its caller, which uses it, so it is live after the
            // Return (SPEC 16.2.2, 6.3.4; DECISIONS R4-M156); a diverging exit delivers nothing.
            if (owner.body.Blocks[block].Terminator.Kind == MirTerminatorKind.Return && owner.holding[0])
            {
                var (first, end) = owner.PathsOf(0);
                MirDataflow.Apply(state, owner.lanes, first, end, set: Uses, clear: 0);
            }

            for (var i = owner.body.Blocks[block].Count; i >= 0; i--)
            {
                var (start, count) = owner.touched[owner.Location(block, i)];
                var touches = owner.touches.AsSpan(start, count);
                foreach (ref readonly var touch in this.Recording ? touches : [])
                {
                    var (word, words) = owner.Words(touch);
                    state.AsSpan(word, words).CopyTo(owner.liveAfter.AsSpan(touch.After));
                }

                foreach (ref readonly var touch in touches)
                {
                    MirDataflow.Apply(state, owner.lanes, touch.First, touch.End, set: 0, clear: touch.Flags == Kills ? Uses | Unsure : 0);
                }

                foreach (ref readonly var touch in touches)
                {
                    MirDataflow.Apply(state, owner.lanes, touch.First, touch.End, set: touch.Flags & (Uses | Unsure), clear: 0);
                }

                owner.Work += count + 1;
            }
        }

        public readonly bool Edge(int block, int edge, Span<ulong> into) => false; // A backward problem.

        public readonly bool Join(Span<ulong> target, ReadOnlySpan<ulong> incoming)
        {
            owner.Work += target.Length;
            return MirDataflow.Union(target, incoming);
        }
    }

    // The touches of one location, from its uses under the view.
    private struct Touching(MirBorrows owner) : IMirUses
    {
        private int block;
        private MirStatementKind kind;

        public readonly void Operand(in MirOperand operand)
        {
        }

        public readonly void Effect(MirEffect effects, int site)
        {
        }

        // An Opaque site's uses, each undecided (read, written and borrowed), are used at their roots. An EndBorrow's reference is used there last.
        public readonly void Place(MirPlace place, MirAccess access, MirRefKind kind)
        {
            if ((access & MirAccess.Kills) != 0)
            {
                owner.Mark(place, this.kind == MirStatementKind.EndBorrow ? Uses : Kills);
            }
            else if ((access & MirAccess.Writes) != 0 && (access & MirAccess.Reads) == 0)
            {
                var through = owner.Through(place) ? Uses : (byte)0;
                owner.Mark(place, owner.Replaced(place) >= 0 ? Kills : through);
            }
            else if ((access & MirAccess.DropUse) != 0)
            {
                owner.Dropped(place, this.block);
            }
            else if ((access & (MirAccess.Reads | MirAccess.Moves | MirAccess.Borrows)) != 0)
            {
                owner.Mark(MirDescriptors.Judged(place, access), Uses);
            }
        }

        // A location of a block; a terminator's kind is Assign.
        internal void At(int block, MirStatementKind kind) => (this.block, this.kind) = (block, kind);
    }
}
