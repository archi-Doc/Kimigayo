// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// The Loans at each position before each location of the view that Run checked last, for A5's tests (PLAN G3008): the converged state, replayed
// once more without the checks. Must not: be read by a compile.
internal sealed partial class MirBorrows
{
    private ulong[] walked = []; // The state that Run carried, of the location that is read.

    /// <summary>Carries the Loans of the view that <see cref="Run"/> checked last once more; nothing where it had nothing to check.</summary>
    /// <param name="read">Called with each location that is reached, once each, before it is planned (<see cref="LentAt"/>).</param>
    internal void CarrySlots(Action<int> read)
    {
        if (this.producing)
        {
            var carrying = new Carrying(this, this.walked);
            this.read = read;
            flow.Replay(ref carrying);
            this.read = null;
        }
    }

    /// <summary>Gets the Places of the Loans at a position before the location that is read, in order.</summary>
    /// <param name="root">The local.</param>
    /// <param name="position">The position in its case Type.</param>
    /// <returns>The Places.</returns>
    internal MirPlace[] LentAt(int root, int position)
        => [.. this.sets.Elements(this.Held(this.walked, this.SpotOf(this.current[root], position))).ToArray().Where(x => x >= this.loanBase).Select(x => this.loans[x - this.loanBase].Place)];
}
