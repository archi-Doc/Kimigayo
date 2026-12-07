// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Call retention, the transfer rule (SPEC 15.6.4 as DECISIONS R4-M131 states it; BU-40; contract in TyCtxt.Retention.cs).
// Responsibility: which published operation transfers values, which outputs it writes, and which stores it writes only where its
// receiver refers (SPEC 4.9.6; DECISIONS BU-42).
// Inputs: the callee of the contract being computed and its instantiated inputs.
// Outputs: the contract's Transfer, its declaring-identity key (TransferKey), read by RetentionRows once per contract; from the identity
// key alone, the contract's CallRetention.ReferentStores (ReferentStores) and whether its writes compose (StatesWrites); at the hold
// walk's raw layers stating no Origin, what an output keeps where `exchange` or `swap` moves a target's old value (Moved); the inputs its
// contract stores no value through, which are no output (NoStore, the catalog's rows and SPEC 4.9.6's; TyCtxt.NoStore publishes it).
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
    // take a target's old value (Moved); a 4.9 operation (SPEC 4.9.6: ReferentStores).
    private enum Transfer : byte
    {
        None,
        Values,
        Exchange,
        Swap,
        Elements,
    }

    // SPEC 5.2 Placement, 5.6, 15.7, 4.9.6 (C-189; DECISIONS R7-M165): whether the operation contract stores no value through parameter
    // slot `input`: the catalog's rows (KimiLibraryCatalog.NoStore) and every input a 4.9 operation does not write, its row being its
    // complete published effect (its result and its receiver's element storage): an Array or Dictionary member's every input but its
    // receiver, so every input of one without a receiver (construction, ReceiverIndex -1). `input` is a parameter slot of `callee` (A5's
    // site 5 also asks the callee operand's slot past them, which holds no argument); the result (CallRetention.ResultOutput, -1) is never
    // asked. The one answer: RetentionRows' output loop reads it, and TyCtxt.NoStore publishes it. Static; allocates nothing.
    internal static bool NoStore(BindingSymbol? callee, int input)
        => KimiLibraryCatalog.NoStore(callee, input) ||
            (callee is { } symbol && input != symbol.ReceiverIndex && OwnerKey(symbol.Declaration) == Transfer.Elements);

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

    // The key a function's owner gives by declaring identity (SPEC 4.6 to 4.9): Elements for a member of Array or Dictionary, Values for
    // one of TransferTypes, None for any other; the one owner reading TransferKey and NoStore make.
    private static Transfer OwnerKey(Koto? function) => (function?.Parent is { } owner ? HirTables.Symbol(owner) : null)?.LibraryDeclaration switch
    {
        KimiDeclarationId.Array or KimiDeclarationId.Dictionary => Transfer.Elements,
        { } type when Array.IndexOf(TransferTypes, type) >= 0 => Transfer.Values,
        _ => Transfer.None,
    };

    // The declaring-identity key of a callee (the file's contract): `exchange`, a 4.9 operation, `swap` or a 4.6 to 4.8 operation; None
    // for any other.
    private Transfer TransferKey(FunctionKoto? callee)
    {
        if (callee is null || HirTables.Symbol(callee) is not { } symbol)
        {
            return Transfer.None;
        }

        if (symbol.LibraryDeclaration is KimiDeclarationId.Exchange or KimiDeclarationId.Swap)
        {
            return symbol.LibraryDeclaration == KimiDeclarationId.Exchange ? Transfer.Exchange : Transfer.Swap;
        }

        var owner = OwnerKey(callee);
        return owner == Transfer.None && callee.Parent is { } parent &&
            this.Library.MembersOf(parent) is WitnessMembers.FixedArray or WitnessMembers.FixedArrayEntries ? Transfer.Values : owner;
    }

    // SPEC 15.6.4 ("Except for the operations whose writes SPEC states, namely `replace`, `exchange` and `swap` (15.7), `Raw.initialize`
    // (5.6) and the operations of 4.6 to 4.9 (4.9.6), a call's writes and reads compose within the call"; PLAN G935, F's ruling 12): whether
    // the callee is one of them, by declaring identity: the operations TransferKey names and `replace` and `Raw.initialize`
    // (CallRetention.Composes).
    private bool StatesWrites(FunctionKoto? callee)
        => this.TransferKey(callee) != Transfer.None ||
            (callee is null ? null : HirTables.Symbol(callee))?.LibraryDeclaration is KimiDeclarationId.Replace or KimiDeclarationId.RawInitialize;

    // CallRetention.ReferentStores (SPEC 4.9.6; DECISIONS BU-42): under the identity key of an operation of SPEC 4.6 to 4.9 (`exchange` and
    // `swap` have no receiver), the store at its receiver (an input's writable storage, never the result) when the receiver is an exclusive
    // borrow (BorrowReferent), whose referent is that storage; a shared borrow's storage is no store, and a receiver taken by value is the
    // callee's own. A member without a receiver (construction: its ReceiverIndex is -1, CallRetention.ResultOutput) has none, so the
    // narrowing never reaches its result (SPEC 4.9.6, 15.6.4). The shared empty array for none.
    private int[] ReferentStores(Transfer key, BindingSymbol? callee, ReadOnlySpan<BoundType> inputs)
    {
        var receiver = callee?.ReceiverIndex ?? CallRetention.ResultOutput;
        return key is Transfer.Elements or Transfer.Values && receiver >= 0 &&
            this.BorrowReferent(inputs[receiver], out _, out var exclusive) is not null && exclusive ? [receiver] : [];
    }
}
