// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

/// <summary>Immutable recognition rules, shared across compilations. The entries, indexed by ID, are in KimiLibraryCatalog.Definitions.cs,
/// the rows an operation publishes beyond its signature and the functions code generation keeps out of line in
/// KimiLibraryCatalog.Rows.cs.</summary>
internal static partial class KimiLibraryCatalog
{
    // IMPL 21.3.4: a `#Lang("Name")` names the KimiDeclarationId member of that Name, compared ordinally.
    private static readonly Dictionary<string, KimiDeclarationId> LangItems = Enum.GetValues<KimiDeclarationId>().ToDictionary(static x => x.ToString(), StringComparer.Ordinal);

    internal static ReadOnlySpan<Entry> Entries => Definitions;

    // SPEC 22.5.1: the private caller-location ABI: the original declaration's `#CallerLocation`, and a destructor of the Kimi Kotonoha,
    // which only a destruction runs (SPEC 16.3) and which reports the location its drop glue receives, the Drop's (O-405); a reader
    // passes the original's symbol (TyCtxt.Original), never a specialization's.
    internal static bool RequiresCallerLocation(BindingSymbol? symbol)
        => symbol is { CallerLocation: true } or { Declaration: Parsing.FunctionKoto { IsDestructor: true, Kotonoha.Syntax.IsLibrary: true } };

    // The number of lang items, the KimiDeclarationId members, whose values are implicit and dense from 0: an array of this length is
    // indexed by (int)id.
    internal static int LangItemCount => LangItems.Count;

    // The lang item a `#Lang` Name names, or null when the Name is no KimiDeclarationId member.
    internal static KimiDeclarationId? LangItem(string name) => LangItems.TryGetValue(name, out var id) ? id : null;

    // SPEC 13.3.3: whether a lang item is an arithmetic Contract, ordinary, Left or Negatable (the range KimiDeclarationId keeps), and
    // whether it is a Left one. The Types' built-in conformances are TyCtxt.HasBuiltinArithmetic's.
    internal static bool IsArithmeticContract(KimiDeclarationId? id) => id is >= KimiDeclarationId.Addable and <= KimiDeclarationId.Negatable;

    internal static bool IsLeftContract(KimiDeclarationId id) => id is >= KimiDeclarationId.LeftAddable and <= KimiDeclarationId.LeftRemainderProvider;

    // SPEC 13.4.1: whether a lang item is one of the two comparison Contracts.
    internal static bool IsComparisonContract(KimiDeclarationId id) => id is KimiDeclarationId.Equatable or KimiDeclarationId.Comparable;

    // SPEC 22.1: a Kimi Type whose representation the compiler manages has exactly the constructors its declaration declares.
    internal static bool ManagesRepresentation(BindingSymbol? symbol) => HasFlag(symbol, EntryFlags.ManagedRepresentation);

    // SPEC 15.2.4's one exception: whether a Kimi collection's or standard iterator's own raw pointers refute no Transferable. A
    // collection whose storage no summary walks (Array, Dictionary, Slice) needs no flag.
    internal static bool ExemptsRawStorage(BindingSymbol? symbol) => HasFlag(symbol, EntryFlags.RawExempt);

    // The entry of a cataloged lang item, at its ID; -1 for an internal declaration KimiLibrary reads into a member, which has none.
    internal static int Index(KimiDeclarationId id) => (int)id < Definitions.Length ? (int)id : -1;

    // The internal source function that defines a linked public declaration (SPEC 22.1).
    internal static KimiDeclarationId? ImplementationOf(KimiDeclarationId id) => Index(id) is >= 0 and var index ? Definitions[index].Implementation : null;

    // The public declaration an internal implementation defines, which every presentation names instead.
    internal static KimiDeclarationId? PresentationOf(KimiDeclarationId id) => Index(id) is >= 0 and var index && Presentations[index] >= 0 ? Definitions[Presentations[index]].Id : null;

    // Whether a symbol is a cataloged lang item whose entry has a flag.
    private static bool HasFlag(BindingSymbol? symbol, EntryFlags flag)
        => symbol?.LibraryDeclaration is { } id && Index(id) is >= 0 and var index && Definitions[index].Flags.HasFlag(flag);

    // An entry's declaration is the one whose `#Lang` names its Id (IMPL 21.3.4), which the library's registration reads; its columns are
    // the facts that declaration's source does not state (DECISIONS R8-M45), and Flags holds the yes-or-no ones.
    internal readonly record struct Entry(
        KimiDeclarationId Id,
        IntrinsicKind Intrinsic = IntrinsicKind.None,
        EntryFlags Flags = EntryFlags.None,
        PublishedRow? Row = null,
        KimiDeclarationId? Implementation = null);

    // An entry's yes-or-no facts, one column (DECISIONS BU-305; CR-R2: a constructor keeps its optional and `bool` limits). ManagedRepresentation:
    // a Type whose representation the compiler manages (SPEC 22.1, ManagesRepresentation). Form: a bodyless function whose call the MIR
    // builder writes as a form, never as a call (IMPL 21.3.4, DispositionKind.Form). X86 (SPEC 22.1): a member of the group `Kimi.X86`,
    // declared only where `arch == "x86_64"` holds, so absent from another target's library. RawExempt: a Type whose own raw pointers
    // Transferable passes over (SPEC 15.2.4, ExemptsRawStorage).
    [Flags]
    internal enum EntryFlags : byte
    {
        None = 0,
        ManagedRepresentation = 1,
        Form = 2,
        X86 = 4,
        RawExempt = 8,
    }
}
