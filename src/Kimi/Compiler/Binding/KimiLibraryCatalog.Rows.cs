// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// SPEC 4.9.6, 12.4.3: the user-code effects a library operation publishes beside its input accesses, allocation and Abort: the requirement
// of Contract Runs on the Type below parameter On, a destruction of the Type below each parameter slot Destroys names (bit i: slot i, as
// AddedRow's; 0: none; a consumed by-value input is destroyed by the operation, SPEC 15.6.4, 16.3.3: its cleanup is the callee's; at most
// one by-value slot per row, as A5 forms one receiver per call, MirBorrows.Destructions' DestroyedInput, an internal exception otherwise),
// and the calls of the by-value Callable input at parameter Calls (-1: none; `removeAll`'s `matching`), which the operation calls through a
// shared borrow of it, the receiver its Callable premise declares (SPEC 8.11.4); Calls names the calls only, and the input's destruction
// after the last call is its Destroys slot. Callers compose those calls and those destructions through the actual arguments. InPlace:
// the destruction destroys its one target in place (SPEC 15.6.3, 15.7: `replace`), which ends the children based in it (design A3 4.1).
internal readonly record struct PublishedRow(KimiDeclarationId? Runs = null, sbyte On = -1, byte Destroys = 0, bool InPlace = false, sbyte Calls = -1);

// SPEC 5.6, 5.7 (D14): an Origin relation a library operation publishes beyond its signature: its result Origin lies within the Origin
// that the argument of parameter Within states before its fit to that parameter (Raw.slice's storage).
internal readonly record struct WithinRow(KimiDeclarationId Id, sbyte Within);

// SPEC 4.9.6, 15.6.4: the added and replacing inputs of a 4.9 operation, by parameter slot (bit i: slot i), the only arguments other
// than its receiver that its element storage retains at a raw layer without an Origin (the transfer rule, Binding.Retention.Transfers.cs).
internal readonly record struct AddedRow(KimiDeclarationId Id, byte Mask);

// SPEC 5.2 Placement, 5.6, 15.7 (C-189): the inputs through which an operation contract stores no value, by parameter slot (bit i: slot
// i); Binding.NoStore's catalog half, which it unites with every input a 4.9 operation does not write (SPEC 4.9.6), read by call
// retention (no output there, TyCtxt.Retention.cs) and A5's site 5 (no store there, MirBorrows.Calls), one meaning.
internal readonly record struct NoStoreRow(KimiDeclarationId Id, byte Mask);

// The rows a library operation publishes beyond its signature, by its catalog ID (the recognition entries,
// KimiLibraryCatalog.Definitions.cs, name the operations and carry their PublishedRow), and the one code-generation row, OutOfLineRows.
internal static partial class KimiLibraryCatalog
{
    // The operations' Origin relations beyond their signatures (WithinRow), apart from their recognition entries.
    private static readonly WithinRow[] WithinRows = [new(KimiDeclarationId.RawSlice, 0)];

    // The 4.9 operations' added and replacing inputs (AddedRow); an Array or Dictionary member without a row adds none (KimiLibraryShapeTest
    // pins the rows against the members' declared retentions into their receivers).
    private static readonly AddedRow[] AddedRows =
    [
        new(KimiDeclarationId.ArrayAppend, 0b10), new(KimiDeclarationId.ArrayInsert, 0b100), new(KimiDeclarationId.ArrayInsertPosition, 0b100),
        new(KimiDeclarationId.ArrayAppendAll, 0b10), new(KimiDeclarationId.ArrayAppendCopies, 0b10), new(KimiDeclarationId.DictionaryTryInsert, 0b110),
        new(KimiDeclarationId.DictionaryInsertOrReplace, 0b110),
    ];

    // The operation contracts' inputs they store no value through (NoStoreRow): `slice` and `readVolatile` their storage, `initialize` its
    // value, `release` its storage (it ends the storage, writing no Place), `transferBytes` its source (read, its values relocated),
    // `replace` and `exchange` their value, which they place in their target (SPEC 15.7: each writes only its target, by its identity's
    // rules, never its body's); KimiLibraryShapeTest pins each row to a named parameter of a bodiless contract or a 15.7 declaration. The
    // Instruction family (IMPL 21.6) is NoStore's one id-keyed clause, every input of every member: its contract stores no value through an
    // operand (KimiLibraryShapeTest pins its raw operands to the read-only members), and its raw-operand members are declared where
    // `os == "none"`, where a catalog row would stop every hosted compilation. Removal: PLAN G1290's one per-input row.
    private static readonly NoStoreRow[] NoStoreRows =
    [
        new(KimiDeclarationId.RawSlice, 0b1), new(KimiDeclarationId.RawInitialize, 0b10), new(KimiDeclarationId.RawRelease, 0b1),
        new(KimiDeclarationId.StorageTransferBytes, 0b10), new(KimiDeclarationId.Replace, 0b10), new(KimiDeclarationId.Exchange, 0b10),
        new(KimiDeclarationId.RawReadVolatile, 0b1),
    ];

    // The library functions code generation keeps out of line (`noinline`: it steers O2 inlining only and is inert at O0), a closed set, each
    // admitted by a measured O2 reason named in its commit with its kernel. `Utf8Writer.reserve`: the writer's whole reservation, whose one
    // caller, the leaf `writeUtf8`, would otherwise absorb it and grow past its callers' inlining (O-195 (a); the Interpolation kernel's
    // literal writes). Revisit at a second library caller, R8-W2's adapter, or a fast-path split.
    private static readonly KimiDeclarationId[] OutOfLineRows = [KimiDeclarationId.WriterReserve];

    // SPEC 4.9.6, 12.4.3: the user-code effects an operation publishes, a bodiless constructor its linked implementation's; null for none.
    // The row, dependency rules, allocation, Abort and input accesses form its published summary; callers and bound verification use
    // that summary, never the private body, which is verified against it.
    internal static PublishedRow? Row(BindingSymbol? symbol)
        => symbol?.LibraryDeclaration is { } id && Index(ImplementationOf(id) ?? id) is >= 0 and var index ? Definitions[index].Row : null;

    // SPEC 5.6, 5.7 (D14): the parameter whose argument's raw Origin, as stated before its fit, the operation's result Origin lies
    // within (WithinRows); -1 for none.
    internal static int Within(BindingSymbol? symbol)
    {
        foreach (var row in WithinRows)
        {
            if (symbol?.LibraryDeclaration == row.Id)
            {
                return row.Within;
            }
        }

        return -1;
    }

    // SPEC 4.9.6: whether parameter slot `input` of a 4.9 operation is one of its added or replacing inputs (AddedRows).
    internal static bool Added(BindingSymbol? symbol, int input)
    {
        foreach (var row in AddedRows)
        {
            if (symbol?.LibraryDeclaration == row.Id)
            {
                return (row.Mask & (1 << input)) != 0;
            }
        }

        return false;
    }

    // Whether code generation keeps a library function's definition out of line (OutOfLineRows); false for every other function.
    internal static bool KeepsOutOfLine(BindingSymbol? symbol)
        => symbol?.LibraryDeclaration is { } id && Array.IndexOf(OutOfLineRows, id) >= 0;

    // SPEC 5.2 Placement, 5.6, 15.7: whether an operation contract stores no value through parameter slot `input` (NoStoreRows, and every
    // input of the Instruction family, until PLAN G1290); false otherwise.
    internal static bool NoStore(BindingSymbol? symbol, int input)
    {
        if (symbol?.Definition is { Kind: DispositionKind.Intrinsic, Id: IntrinsicId.Instruction })
        {
            return true;
        }

        foreach (var row in NoStoreRows)
        {
            if (symbol?.LibraryDeclaration == row.Id)
            {
                return (row.Mask & (1 << input)) != 0;
            }
        }

        return false;
    }
}
