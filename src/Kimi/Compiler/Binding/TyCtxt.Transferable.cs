// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Responsibility: whether an immutable static Field's stored Type is Transferable under its container's `ConstraintScope` (SPEC 8.11.2,
// 15.2.4; R4-M89).
// Input: the static's `BindingSymbol`.
// Output: Proven, Refuted, Unknown or Error, memoized per pass and capability epoch.
// Invariants: an after-pass answer publishes nothing; Unknown is a limit with no Binding record; Error rests on a node with a recorded
// failure; an after-pass Unknown never survives into a pass that may publish.
// Must not: settle statics no judgment needs, or publish a site after the pass.

namespace Kimi.Compiler;

internal sealed partial class TyCtxt
{
    // The answers of one capability epoch (Binding.CapabilityEpoch, which every pass begins): a later epoch's first query drops them.
    private readonly Dictionary<BindingSymbol, ConstraintProof> transferable = new(ReferenceEqualityComparer.Instance);
    private int transferableEpoch = -1;

    // SPEC 8.11.2: whether an immutable static's stored Type may be shared with another worker, asked after the pass
    // (Binding.QuerySite.AfterPass), where EndProof answers Error only over a recorded failure and every other limit Unknown. A static
    // without a stored Type is the dependent of its declaration's record.
    internal ConstraintProof Transferable(BindingSymbol symbol)
    {
        if (this.transferableEpoch != binding.CapabilityEpoch)
        {
            this.transferable.Clear();
            this.transferableEpoch = binding.CapabilityEpoch;
        }

        if (!this.transferable.TryGetValue(symbol, out var proof))
        {
            proof = symbol.Type is { } type
                ? binding.ProveTransferable(type, binding.ConstraintScope(symbol.Declaration), Binding.QuerySite.AfterPass) : ConstraintProof.Error;
            this.transferable.Add(symbol, proof);
        }

        return proof;
    }
}
