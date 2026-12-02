// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Call retention, the transfer rule (SPEC 15.6.4 as DECISIONS R4-M131 states it; BU-40; contract in TyCtxt.Retention.cs).
// Responsibility: which published operation transfers values, which outputs it writes, and which stores it writes only where its
// receiver refers (SPEC 4.9.6; DECISIONS BU-42).
// Inputs: the callee of the contract being computed and its instantiated inputs.
// Outputs: the contract's Transfer, its declaring-identity key (TransferKey), read by RetentionRows once per contract; the outputs it
// writes (TransferWrites), where the hold walk's untie is read; from the identity key alone, the contract's CallRetention.ReferentStores
// (ReferentStores) and whether its writes compose (StatesWrites); at the hold walk's raw layers stating no Origin, what an output
// keeps where `exchange` or `swap` moves a target's old value (Moved).
// Keys, each a published declaring identity, never a name or a file (SPEC 22.1): `exchange` and `swap` by their catalog IDs; an operation
// of SPEC 4.6 to 4.9: a member of Array or Dictionary (4.9), of a Type of TransferTypes, or of the fixed array's two groups
// (WitnessMembers.FixedArray, its members, and FixedArrayEntries, its entry witnesses, through KimiLibrary.MembersOf).
// Invariant: TyCtxt memoizes a contract per callee, Subst and premise scope, so each key is read once per instance, never per call.
// Must not: reach a library Type outside these sections (DictionaryStorage, HeapBuffer).
public sealed partial class Binding
{
    // `exchange`'s target, whose old value its result is (KimiLibraryShapeTest pins the declaration's shape).
    private const int ExchangeTarget = 0;

    // SPEC 4.6 to 4.8's Types, whose operations transfer values (4.9's Array and Dictionary are Transfer.Elements).
    private static readonly KimiDeclarationId[] TransferTypes =
    [
        KimiDeclarationId.Slice, KimiDeclarationId.UniqSlice, KimiDeclarationId.FromEnd, KimiDeclarationId.Start, KimiDeclarationId.End,
        KimiDeclarationId.Range, KimiDeclarationId.ClosedRange, KimiDeclarationId.ResolvedRange,
    ];

    // The published operations that transfer values (SPEC 15.6.4): none; one of SPEC 4.6 to 4.8; `exchange` and `swap`, whose outputs
    // take a target's old value (Moved); a 4.9 operation, which writes only its result and its receiver's element storage
    // (TransferWrites).
    private enum Transfer : byte
    {
        None,
        Values,
        Exchange,
        Swap,
        Elements,
    }

    // Whether a transfer operation writes `output` there: a 4.9 operation's row is its complete published effect (SPEC 4.9.6), which
    // writes its result and its receiver's element storage (ReceiverStorage), never through another argument (`append`'s added
    // `raw/(raw/u8)`), so the hold walk unties no other output. (`exchange`'s `with` is no output: KimiLibraryCatalog.NoStore, 15.7.)
    private static bool TransferWrites(Transfer transfer, BindingSymbol? callee, int output)
        => output == CallRetention.ResultOutput || transfer != Transfer.Elements || ReceiverStorage(callee!, output);

    // Whether `output` is the store at the callee's receiver (an input's writable storage, never the result), the one receiver predicate
    // TransferWrites and ReferentStores read: a 4.9 operation's receiver's element storage, and for any operation of SPEC 4.6
    // to 4.9 with a borrowed receiver the storage that receiver refers to (4.9.6). A member without a receiver (construction: its
    // ReceiverIndex is -1, which is CallRetention.ResultOutput) has none, so the receiver narrowing never reaches its result (SPEC 4.9.6, 15.6.4).
    private static bool ReceiverStorage(BindingSymbol callee, int output) => output >= 0 && output == callee.ReceiverIndex;

    // SPEC 15.7 (a call is checked against its declaration's identity, never its body): at a storage of `output` where the hold walk met a
    // raw layer stating no Origin that the output writes (Hold: Holding.Unstated), the old value a 15.7 operation moves there, with what it
    // carries (15.6's Holders and Addresses items), which no Origin relates: `exchange`'s result is its target's old value, so it keeps
    // what a read through the target carries (Chain) and nothing else, `value`'s own value included, which the call places in the target
    // (KimiLibraryCatalog.NoStore); `swap`'s target also keeps what a read through the other target carries.
    private static void Moved(Transfer transfer, int output, RetentionKind[] kept)
    {
        if (transfer == Transfer.Exchange && output == CallRetention.ResultOutput)
        {
            Array.Clear(kept);
            kept[ExchangeTarget] = RetentionKind.Chain;
        }
        else if (transfer == Transfer.Swap)
        {
            // Precondition: `output` is one of `swap`'s two argument outputs, 0 or 1. Its result `()` holds no layer, so the hold walk
            // never meets one at CallRetention.ResultOutput (-1) and never calls this there.
            kept[1 - output] |= RetentionKind.Chain;
        }
    }

    // The declaring-identity key of a callee (the file's contract): `exchange`, a 4.9 operation, `swap` or a 4.6 to 4.8 operation; None
    // for any other.
    private Transfer TransferKey(FunctionKoto? callee)
    {
        if (callee?.BoundSymbol is not { } symbol)
        {
            return Transfer.None;
        }

        if (symbol.LibraryDeclaration is KimiDeclarationId.Exchange or KimiDeclarationId.Swap)
        {
            return symbol.LibraryDeclaration == KimiDeclarationId.Exchange ? Transfer.Exchange : Transfer.Swap;
        }

        var owner = callee.Parent?.BoundSymbol?.LibraryDeclaration;
        if (owner is KimiDeclarationId.Array or KimiDeclarationId.Dictionary)
        {
            return Transfer.Elements;
        }

        return (callee.Parent is { } parent && this.Library.MembersOf(parent) is WitnessMembers.FixedArray or WitnessMembers.FixedArrayEntries) ||
            (owner is { } type && Array.IndexOf(TransferTypes, type) >= 0) ? Transfer.Values : Transfer.None;
    }

    // SPEC 15.6.4 ("Except for the operations whose writes SPEC states, namely `replace`, `exchange` and `swap` (15.7), `Raw.initialize`
    // (5.6) and the operations of 4.6 to 4.9 (4.9.6), a call's writes and reads compose within the call"; PLAN G935, F's ruling 12): whether
    // the callee is one of them, by declaring identity: the operations TransferKey names and `replace` and `Raw.initialize`
    // (CallRetention.Composes).
    private bool StatesWrites(FunctionKoto? callee)
        => this.TransferKey(callee) != Transfer.None ||
            callee?.BoundSymbol?.LibraryDeclaration is KimiDeclarationId.Replace or KimiDeclarationId.RawInitialize;

    // CallRetention.ReferentStores (SPEC 4.9.6; DECISIONS BU-42): under the identity key of an operation of SPEC 4.6 to 4.9 (`exchange` and
    // `swap` have no receiver), the store at its receiver (ReceiverStorage) when the receiver is an exclusive borrow (BorrowReferent), whose
    // referent is that storage; a shared borrow's storage is no store, and a receiver taken by value is the callee's own. The shared empty
    // array for none.
    private int[] ReferentStores(Transfer key, BindingSymbol? callee, ReadOnlySpan<BoundType> inputs)
    {
        var receiver = callee?.ReceiverIndex ?? CallRetention.ResultOutput;
        return key is Transfer.Elements or Transfer.Values && ReceiverStorage(callee!, receiver) &&
            this.BorrowReferent(inputs[receiver], out _, out var exclusive) is not null && exclusive ? [receiver] : [];
    }
}
