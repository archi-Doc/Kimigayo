// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// The transfer over the slots (MirBorrows.Carrying) run beside the one that the checks still read, for its tests (PLAN G3008, rule R, commit 2b).
// Removal: with the switch of the checks to the slots (step 3d), in the same unit.
internal sealed partial class MirBorrows
{
    private ulong[] beside = []; // The state that is walked.

    /// <summary>Carries the Loans of the view that <see cref="Run"/> checked last over its slots.</summary>
    /// <param name="read">Called with each location before it is planned, once each, on the converged state (<see cref="LentAt"/>).</param>
    internal void CarrySlots(Action<int> read)
    {
        MirDataflow.Grow(ref this.now, this.slotCount);
        MirDataflow.Grow(ref this.changed, this.slotCount);
        MirDataflow.Grow(ref this.eStores, this.body.Statements.Length + this.body.Blocks.Length);
        var scanned = this.sets.Scanned;
        this.beside = flow.Prepare(0, this.flowSlotCount, this.slotCount, out _)!;
        var carrying = new Slots(this, null);
        flow.Forward(ref carrying);
        carrying = new Slots(this, read);
        flow.Replay(ref carrying);
        this.Work += this.sets.Scanned - scanned;
    }

    /// <summary>Gets the Places of the Loans at a position before the location that is read, in order.</summary>
    /// <param name="root">The local.</param>
    /// <param name="position">The position in its case Type.</param>
    /// <returns>The Places.</returns>
    internal MirPlace[] LentAt(int root, int position)
        => [.. this.sets.Elements(this.Held(this.beside, this.SpotOf(this.current[root], position))).ToArray().Where(x => x >= this.loanBase).Select(x => this.loans[x - this.loanBase].Place)];

    private readonly struct Slots(MirBorrows owner, Action<int>? read) : IMirFlow
    {
        public void Entry() => owner.beside.AsSpan(0, owner.slotCount).Clear();

        public void Block(int block)
        {
            var state = owner.beside;
            owner.EnterWebs(block);
            for (var i = 0; i <= owner.body.Blocks[block].Count; i++)
            {
                var location = owner.Location(block, i);
                read?.Invoke(location);
                owner.Transfer(state, block, i, location);
                owner.Settle(state);
                for (var s = 0; s < owner.slotCount; s++)
                {
                    if (s < owner.flowSlotCount - owner.classCount || s >= owner.flowSlotCount)
                    {
                        state[s] = State(owner.sets.Remove(Placed(state[s]), owner.ended[location]), Onward(state[s])); // E8.
                    }
                }

                owner.Cross(location);
            }
        }

        public bool Edge(int block, int edge, Span<ulong> into) => false;

        public bool Join(Span<ulong> target, ReadOnlySpan<ulong> incoming) => owner.JoinSlots(target, incoming);
    }
}
