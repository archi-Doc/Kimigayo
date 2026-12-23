// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// A5's door to what a callee's contract allows (SPEC 15.6.4, 8.13.2; PLAN G3008): the graph of each call and `drop` body that the view reaches
// (CallFlow), formed once in the pre-pass, and what a declared contract keeps for the implementation bound's markers (MirBorrows.Inputs).
// Must not: hold a Loan, or be asked for the graph of a call that is Broken.
internal sealed partial class MirBorrows
{
    // What the original's contract is worth to the implementation bound: past the depth limit it decides nothing (DECISIONS R7-M306).
    private FlowState BoundState => this.bound!.Abstract switch
    {
        { IsUnsupported: false, IsLimit: true } or { IsDeep: true } => FlowState.Deep,
        { IsLimit: true } => FlowState.Limited,
        _ => FlowState.Whole,
    };

    // The graph of a call, by its number for Flow; the call is not Broken.
    private int FormFlow(in MirTerminator call, SourceRef site)
        => throw new InvalidOperationException($"The graph of the call {call.Callee.Kind} at {site} is not formed (InternalInvariant).");

    // The graph of one `drop` body that a destruction runs, null for an erased one: a part of the destroyed Place's Type, both numbered.
    private int FormFlow(BindingSymbol? drop, BoundType part, BoundType whole, SourceRef site)
        => throw new InvalidOperationException($"The graph of `{drop}` on `{part}` of `{whole}` at {site} is not formed (InternalInvariant).");

    private CallFlow Flow(int index) => throw new InvalidOperationException($"No graph {index} is formed (InternalInvariant).");

    // How a function's declared contract, its slots abstract, keeps an input at an output (SPEC 8.13.2): Permitted as a value, Refused nowhere; both
    // where it depends on a pair or a limit, or is what a read through the input carries, which the record does not tell from an Origin alone.
    private byte Kept(BindingSymbol function, int slot, int output)
    {
        var record = types.OwnRetains(function);
        var (kinds, paired) = record.IsLimit || record.IsDeep ? (RetentionKind.None, true) : record.At(slot, output);
        var read = (kinds & RetentionKind.Content) != 0 && !(types.StatedSignature(function, slot) is { Kind: BoundTypeKind.Semantics, Components: [var to, ..] } && Binding.HoldsNoLoan(to));
        if ((kinds & (RetentionKind.Value | RetentionKind.Chain)) != 0)
        {
            return Permitted;
        }

        return paired || read ? Undecided : Refused;
    }
}
