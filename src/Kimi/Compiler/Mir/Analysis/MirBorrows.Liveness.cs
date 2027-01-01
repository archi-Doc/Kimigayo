// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;

namespace Kimi.Compiler.Mir;

// A5's liveness (A3 5, Liveness; SPEC 15.6): by Move Path, in MirMoveData's own numbers, whether what stands there may be used later. Each
// location's touches use or kill a local (reading or moving a raw part of it uses none of its Loans, MirBorrows.Places' RawAt; borrowing it
// does), solved backward over the dataflow's chains, and the backward replay keeps the words of each touch after its location, from which the
// checks replay rebuilds every location's live paths. After a Return local 0 is live, as the caller uses the value it delivers (the exit's
// fact, R4-M156). The lanes of a path: it is used (Uses); by a Drop past the destruction walk's bound, whose class is unknown, which the check
// sets read where it is not used (Unsure; DECISIONS R4-M153); by a Drop that observes parts of its local alone, which uses the local's Loans only
// where such a part may be (Parts; SPEC 15.1.6, 16.3.2; PLAN G4138); and, of a local with an exclusive position that is no reference itself, a part
// is used that is or may hold a reference that writes (Writes; SPEC 15.6.3; MirBorrows.Checks' Carrier).
internal sealed partial class MirBorrows
{
    private const int Lanes = 4;
    private const byte Uses = 1 << 0; // The lanes, as a touch sets them.
    private const byte Unsure = 1 << 1;
    private const byte Parts = 1 << 2;
    private const byte Writes = 1 << 3;
    private const byte Kills = 1 << 4; // A touch alone: every lane ends.

    private (int Start, int Count)[] touched = []; // By location: its touches.
    private Touch[] touches = [];
    private ulong[] liveAfter = []; // By touch, from its After on: the words of its paths after its location.
    private ulong[] live = []; // The live paths of the location that is carried.
    private int touchCount;
    private int afterCount;
    private int advanced; // The location after which those are live, -1 before a chain's first.
    private bool unsure; // Whether the view has a Drop past the destruction walk's bound of a local that holds.
    private bool parted; // Whether it has one that observes parts alone.

    // The words of a state: the lanes of every path, and what a head stores of them.
    private int LiveWords => Lanes * ((moves.Paths.Length + 63) >> 6);

    private int FlowWords => Lanes * ((moves.FlowCount + 63) >> 6);

    // Each location's touches (A3 5): a use of a local that its Places read, Move, borrow, write through a reference or destroy
    // observingly (a Drop whose verdict is not Elide, or only the checks reach), a kill where it is wholly written, moved, or its storage
    // or its Loans end; an EndBorrow uses its local, then kills it.
    private void Touches()
    {
        var statements = this.body.Statements;
        MirDataflow.Grow(ref this.touched, statements.Length + this.body.Blocks.Length);
        (this.touchCount, this.afterCount, this.unsure, this.parted) = (0, 0, false, false);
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
        if (this.parted)
        {
            init.Ask(this.body, this.view, this.program.Problems, this.dropParts);
        }

        this.Work += statements.Length + this.body.Blocks.Length + this.touchCount;
    }

    // A touch of a local; a use is one of a part that can be written through only where the Place used is, or has, such a part.
    private void Mark(MirPlace place, byte flags)
    {
        if (place.Root is >= 0 and var local && this.holding[local])
        {
            this.Touched(local, (flags & Uses) != 0 && this.HasWriter(local) && !this.ReadsAlone(place) ? (byte)(flags | Writes) : flags);
        }
    }

    // Whether a local has an exclusive position and is no reference itself.
    private bool HasWriter(int local) => this.grouped[local] && !Binding.HasOwnPosition(cases.TypeOf(new MirPlace(local)));

    // Whether nothing of a Place can be written through: a shared layer comes first on its way, or each position of its Type lies behind such ones.
    private bool ReadsAlone(MirPlace place)
    {
        var count = this.placeSteps.Walk(place, reborrow: false, ref this.walk);
        for (var i = 0; i < count; i++)
        {
            if (this.walk[i].Class is MirStepClass.Shared or MirStepClass.Uniq or MirStepClass.Raw)
            {
                return this.walk[i].Class == MirStepClass.Shared;
            }
        }

        foreach (ref readonly var at in types.Positions(cases.KnownTypeOf(place)))
        {
            if (!at.Shared && this.Stands(at))
            {
                return false;
            }
        }

        return true;
    }

    // A Drop's touch of its root (A3 5, R4-M6): an observing destruction uses it, a shallow one touches nothing, and one past the
    // destruction walk's bound (R4-M153) or one that observes parts alone has its own lane.
    private void Dropped(MirPlace place, int block)
    {
        var (kind, _, _, parted) = this.droppings[block];
        var observes = kind == AccessKind.Observe && this.Observes(place, this.Location(block, this.body.Blocks[block].Count));
        if (kind != AccessKind.Unclassified && !(parted && observes))
        {
            this.Mark(place, observes ? Uses : (byte)0);
        }
        else if (place.Root >= 0 && this.holding[place.Root])
        {
            this.unsure |= !parted;
            this.parted |= parted;
            this.Touched(place.Root, (byte)((parted ? Parts : Unsure) | Writes));
        }
    }

    private void Touched(int local, byte flags)
    {
        if (flags != 0)
        {
            var first = this.PathOf(local);
            MirDataflow.Grow(ref this.touches, this.touchCount + 1);
            this.touches[this.touchCount++] = new(first, moves.Paths[first].End, flags, this.afterCount);
            this.afterCount += this.touches[this.touchCount - 1].Words.Count;
        }
    }

    private int PathOf(int local) => moves.Find(new(local), out _);

    private int EndOf(int path) => moves.Paths[path].End;

    // Whether a path is live in a lane after the location that is carried.
    private bool IsLive(int path, byte lane) => (this.live[((path >> 6) * Lanes) + BitOperations.Log2(lane)] & (1UL << path)) != 0;

    // The live paths before a chain's head, then after each location that is carried.
    private void Enter(int head)
    {
        this.live.AsSpan(0, this.LiveWords).Clear();
        flow.Before(head).CopyTo(this.live);
        this.advanced = -1;
    }

    private void Advance(int location)
    {
        this.advanced = location;
        var (start, count) = this.touched[location];
        foreach (ref readonly var touch in this.touches.AsSpan(start, count))
        {
            var (word, words) = touch.Words;
            this.liveAfter.AsSpan(touch.After, words).CopyTo(this.live.AsSpan(word));
        }
    }

    /// <summary>A touch of the paths [First, End) at a location: the lanes that it sets, or Kills, and where their words after the location begin
    /// in liveAfter.</summary>
    private readonly record struct Touch(int First, int End, byte Flags, int After)
    {
        /// <summary>Gets the words of a state that have its paths.</summary>
        internal (int First, int Count) Words => (Lanes * (this.First >> 6), Lanes * (((this.End - 1) >> 6) - (this.First >> 6) + 1));
    }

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
                var delivered = owner.PathOf(0);
                MirDataflow.Apply(state, Lanes, delivered, owner.EndOf(delivered), set: Uses, clear: 0);
            }

            for (var i = owner.body.Blocks[block].Count; i >= 0; i--)
            {
                var (start, count) = owner.touched[owner.Location(block, i)];
                var touches = owner.touches.AsSpan(start, count);
                foreach (ref readonly var touch in this.Recording ? touches : [])
                {
                    var (word, words) = touch.Words;
                    state.AsSpan(word, words).CopyTo(owner.liveAfter.AsSpan(touch.After));
                }

                foreach (ref readonly var touch in touches)
                {
                    MirDataflow.Apply(state, Lanes, touch.First, touch.End, set: 0, clear: (touch.Flags & Kills) != 0 ? Kills - 1 : 0);
                }

                foreach (ref readonly var touch in touches)
                {
                    MirDataflow.Apply(state, Lanes, touch.First, touch.End, set: touch.Flags & (Kills - 1), clear: 0);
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

        // An Opaque site's uses, each undecided (read, written and borrowed), are used at their roots.
        public readonly void Place(MirPlace place, MirAccess access, MirRefKind kind)
        {
            var whole = place.Projection == 0;
            if ((access & MirAccess.Kills) != 0)
            {
                owner.Mark(place, this.kind == MirStatementKind.EndBorrow ? (byte)(Uses | Kills) : Kills);
            }
            else if ((access & MirAccess.Writes) != 0 && (access & MirAccess.Reads) == 0)
            {
                var through = owner.Through(place) && !owner.RawAt(place) ? Uses : (byte)0;
                owner.Mark(place, whole ? Kills : through);
            }
            else if ((access & MirAccess.DropUse) != 0)
            {
                owner.Dropped(place, this.block);
            }
            else if ((access & (MirAccess.Reads | MirAccess.Moves | MirAccess.Borrows)) != 0)
            {
                var rawPart = (access & MirAccess.Borrows) == 0 && owner.RawAt(place); // A read or move of a raw part, not its borrow.
                var unmoved = rawPart ? (byte)0 : Uses;
                owner.Mark(place, (access & MirAccess.Moves) != 0 && whole ? (byte)(Uses | Kills) : unmoved);
            }
        }

        // A location of a block; a terminator's kind is Assign.
        internal void At(int block, MirStatementKind kind) => (this.block, this.kind) = (block, kind);
    }
}
