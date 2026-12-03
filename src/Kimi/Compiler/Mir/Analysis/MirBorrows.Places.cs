// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// A5's Place steps (A3 3), which MirSteps classes: the walk buffer every caller reads its steps from, its two step tests, the last
// borrow or raw Deref (LastDeref) and a raw part of a holder (RawAt), the one pointer-Type test (RawTyped), and Through.
internal sealed partial class MirBorrows
{
    private readonly MirSteps placeSteps = new(cases);
    private MirStep[] walk = []; // A Place's steps.

    // Whether a Place passes a borrow or raw Deref, so writing it uses its root.
    private bool Through(MirPlace place) => this.LastDeref(this.placeSteps.Walk(place, reborrow: false, ref this.walk)) >= 0;

    // The last borrow or raw Deref among the walk buffer's first `count` steps, -1 for none.
    private int LastDeref(int count)
    {
        var last = count - 1;
        while (last >= 0 && this.walk[last].Class is not (MirStepClass.Shared or MirStepClass.Uniq or MirStepClass.Raw))
        {
            last--;
        }

        return last;
    }

    // Whether a Place's Type is a raw pointer (SPEC 5.1), which carries no Loan, alone or as a part of a value (SPEC 15.6): the Places
    // MirBorrows.Values' Sources empties, and RawAt's last test. A Place of no Type (a local Binding's failure left untyped) is none.
    private bool RawTyped(MirPlace place) => cases.KnownTypeOf(place) is { IsPointer: true };

    // Whether a Place is a raw part of its holder (SPEC 15.6, 5): its first step past the holder's own storage (Inline, Index,
    // ArrayElement and Own) is a raw Deref, or it has none and its Type is a raw pointer (RawTyped). Reading or moving it, or writing
    // through it, uses no Loan its holder keeps (MirBorrows.Liveness); a borrow Deref before it is a use, and so is borrowing it, a Loan on
    // a Place overlapping the holder (SPEC 15.6).
    private bool RawAt(MirPlace place)
    {
        var count = this.placeSteps.Walk(place, reborrow: false, ref this.walk);
        for (var i = 0; i < count; i++)
        {
            if (this.walk[i].Class is MirStepClass.Shared or MirStepClass.Uniq or MirStepClass.Raw)
            {
                return this.walk[i].Class == MirStepClass.Raw;
            }
        }

        return this.RawTyped(place);
    }
}
