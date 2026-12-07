// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// The storage a value of a Type holds, published to the MIR analyses and every other reader (G416; contract in Binding.Holdings.cs).
internal sealed partial class TyCtxt
{
    // SPEC 3.3.4: Binding's one reading, one level at a time: a Type's entries appended to `into`, each read on with its Part, Written and
    // Holder, read in the view `cases` (SPEC 8.15.2; Binding.CaseEntries, the one place an entry is read in a view). No storage verdict:
    // its reader asks storage preparation (PLAN G1854). A function of the four inputs, total; a warm call allocates nothing.
    internal void Holdings(BoundType? type, BoundType? written, BoundType? holder, ReadOnlySpan<PairCase> cases, List<Hold> into)
    {
        var start = into.Count;
        _ = binding.Holdings(type, written, holder, into);
        binding.CaseEntries(into, start, cases);
    }
}
