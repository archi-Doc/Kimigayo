// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A specialization's retention bound (SPEC 8.13.2 as the owner's O-894 (B), O-917 (A), O-926 (K) and O-932 (a) revise it): the body of a
// verified explicit specialization gives a part of its result, or of storage it writes, only what its original's public contract, read with
// every generic slot abstract and its premises assumed, lets that part keep; its header may say more.
// - Responsibility: per verified specialization, its key, its original's declared record (TyCtxt.OwnRetains), and whether a
//   part of an output may keep a value stated as a part of an argument, or a borrow formed there, at every key under which the
//   specialization may run (Keeps over StatedParts, by their declared Types); and the parts of a declared Type beside another statement of it
//   (StatedParts, over the one walker Parts).
// - Inputs: a declaration's stated Types as its own body sees them, read with its identity premises (StatedSignature, over Viewed, SPEC
//   8.2.3: DeclareSignature's reading, so the record and the parts agree); every question here and in A5 reads the original through it. Both
//   statements' parts (StatedParts) and a conversion's place (Converts) are read in the body's Semantics case (SPEC 8.15.2), as A5 checks it.
// - Outputs: TyCtxt.SpecializationBound, StatedSignature, Keeps and StatedParts, which memoize them with the retentions, and Converts, each
//   decided only where no limit was read (Decided); A5 is the one reader.
// - Invariants: an open slot takes the same slot alone, so the one Type test is Identical, asked per part: CanHold answers yes for any value at
//   an open slot and for a whole that holds the part somewhere.
// - Prohibitions: no body read (A5 measures what the body gives, MirBorrows.Inputs), no Origin judged and no record of its own.
public sealed partial class Binding
{
    internal SpecializationBound? SpecializationBound(BindingSymbol? function)
        => function?.Declaration is FunctionKoto declaration && this.specializations.TryGetValue(declaration, out var entry)
            ? new(entry, this.types.OwnRetains(entry.Original)) : null;

    // Whether a part may keep a value stated as another, or (`lent`) a borrow formed there, at every key under which the specialization may run
    // (SPEC 8.13.2, 8.13.3): None where their Types in the specialization differ. An open part takes its own Type alone; a written part also a
    // value of open Type (O-926 (K)), where the one slot the value's Type names has an argument that no caller's key holds in part
    // (NamesAtom), so that every such caller's record keeps the value there; where that Type, its slots open, converts to the written one by
    // no conversion, a caller at an open key keeps nothing of it, so refused. Below a slot the two statements name no position: the same
    // slot alone, undecided.
    internal StatedFit Keeps(SpecializationBound bound, in StatedPart value, bool lent, in StatedPart place)
    {
        if (!this.Keeps(null, value.Part, lent, place.Part))
        {
            return StatedFit.None;
        }

        if (value.Other is not { } given || place.Other is not { } kept)
        {
            return StatedFit.Undecided;
        }

        var inside = ((value.Place | place.Place) & StatedPlace.Inside) != 0;
        if (given.VariesByInstance && !kept.VariesByInstance)
        {
            return this.Converts(bound.Original, given, lent, kept, []) switch
            {
                StatedFit.Refused when !inside => StatedFit.Refused,
                StatedFit.Permitted when NamesAtom(bound.Key, given) => StatedFit.Permitted,
                _ => StatedFit.Undecided,
            };
        }

        var fit = this.Decided(this.Keeps(bound.Original, given, lent && !inside, kept));
        return inside && fit == StatedFit.Permitted ? StatedFit.Undecided : fit;
    }

    // Whether a place can hold a value of a Type, a borrow formed through it or (`lent`) a borrow formed at it, by any conversion: CanHold's fit
    // between two parts, of the instance (no function) or as a declaration states them, the place's read in `cases`; past a limit, undecided.
    internal StatedFit Converts(BindingSymbol? function, BoundType value, bool lent, BoundType place, PairCase[] cases)
    {
        this.ResetRetention(null, null);
        var view = new RetentionView(function is null ? null : this.ConstraintScope(function.Declaration), cases, ShownTypes.Own);
        this.retentionViews = (view, view);
        bool fits;
        try
        {
            fits = Abstract(value) || (!lent && this.HoldsFrom(place, new(value, HoldStep.Inline, HoldContent.Its, HoldFlags.None, null, null), view))
                || ((lent ? value : this.BorrowReferent(value, out _, out _)) is { } referent && this.BorrowsFrom(place, referent, shared: false, view));
        }
        finally
        {
            this.EndRetention(null);
        }

        return this.Decided(fits);
    }

    // A function's stated Type at a slot (-1: its result) as its own body sees it (SPEC 8.2.3; 8.13.2: "read as for the original's own
    // checking"): Viewed in its constraint scope where premises identify Types, so under `T is (U, i32)` a `ref/T` is a `ref/(U, i32)`; null
    // where its identity reading is Limited (SPEC 8.3.3: a class cut at the closure bound may miss a member, and View reads no flag) or a
    // part lies past Viewed's bound: no position is named there, so at most the limit.
    internal BoundType? StatedSignature(BindingSymbol function, int slot)
    {
        var declared = this.types.Signature(function, null, slot, out _);
        var scope = this.ConstraintScope(function.Declaration);
        if (declared is null || !HasTypeIdentity(scope))
        {
            return declared;
        }

        if (this.ClassesOf(scope, [declared], out _) is { Limited: true })
        {
            return null;
        }

        var viewed = this.Viewed(declared, out var past);
        return past ? null : viewed;
    }

    internal StatedPart[] StatedParts(BindingSymbol function, BoundType type, BindingSymbol others, BoundType other, PairCase[] cases)
    {
        var view = new RetentionView(this.ConstraintScope(function.Declaration), cases, ShownTypes.Own);
        this.retentionViews = (view, view);
        try
        {
            this.EndCompose();
            var (start, count, cut) = this.Parts(type, view, other, new(this.ConstraintScope(others.Declaration), cases, ShownTypes.Own));
            return [.. CollectionsMarshal.AsSpan(this.retentionPartList).Slice(start, count), .. cut ? [new StatedPart(type, 0, null, StatedPlace.None, Lends: true)] : (StatedPart[])[]];
        }
        finally
        {
            this.EndRetention(null);
        }
    }

    // Whether a stated Type names one slot alone, a Type slot of the specialized function whose key argument has no argument and no length of its
    // own: a caller's key that may select the specialization then holds that argument or an open Type whole, never an open form (`[M of i32]`).
    private static bool NamesAtom(Specialization key, BoundType type)
    {
        BindingSymbol? slot = null;
        if (!NamesOne(type) || slot is null)
        {
            return false;
        }

        var slots = ((FunctionKoto)key.Original.Declaration).GenericArguments;
        var at = slots.Count - 1;
        while (at >= 0 && !ReferenceEquals(slots[at], slot.Declaration))
        {
            at--;
        }

        return at >= 0 && key.Arguments[at] is { Components.Count: 0 };

        bool NamesOne(BoundType part)
        {
            if (part is { IsAbstract: true } or { LengthExpression: not null })
            {
                slot ??= part.Symbol;
                return part is { Kind: BoundTypeKind.Parameter, IsAbstractType: true, LengthExpression: null } && ReferenceEquals(slot, part.Symbol);
            }

            var named = !part.VariesByInstance;
            for (var i = 0; i < part.Components.Count; i++)
            {
                if (!NamesOne(part.Components[i]))
                {
                    return false;
                }

                named |= part.Components[i].VariesByInstance;
            }

            return named;
        }
    }

    // A fit asked in a declaration's view decides nothing where it read a Limited premise table or storage past its limits: its yes is then
    // retention's ("an unproven absence never permits access"), never a leave (PremiseClassesOf).
    private StatedFit Decided(bool fits)
    {
        if (this.retentionLimit || this.retentionUnsupported)
        {
            return StatedFit.Undecided;
        }

        return fits ? StatedFit.Permitted : StatedFit.Refused;
    }

    private bool Keeps(BindingSymbol? function, BoundType value, bool lent, BoundType place)
    {
        this.ResetRetention(null, null);
        var view = new RetentionView(function is null ? null : this.ConstraintScope(function.Declaration), [], ShownTypes.Own);
        this.retentionViews = (view, view);
        try
        {
            // A view of a run borrows its elements (SPEC 4.8.1).
            var run = place.Kind == BoundTypeKind.Slice || place.Symbol?.LibraryDeclaration == KimiDeclarationId.UniqSlice;
            var lends = !run ? value : value.Kind is BoundTypeKind.Array or BoundTypeKind.FixedArray or BoundTypeKind.Slice ? value.Components[0] : null;
            return lent ? lends is not null && this.BorrowReferent(place, out _, out _) is { } referent && this.Identical(lends, referent, view) : this.Identical(value, place, view);
        }
        finally
        {
            this.EndRetention(null);
        }
    }
}

/// <summary>A verified specialization's retention bound (SPEC 8.13.2; Binding.SpecializationBound): its original, and the original's record with
/// every generic slot abstract; a Limit or Unsupported one states nothing. Immutable.</summary>
/// <param name="Key">The specialization's original and key.</param>
/// <param name="Abstract">The original's declared record.</param>
internal sealed record SpecializationBound(Binding.Specialization Key, CallRetention Abstract)
{
    /// <summary>Gets the original.</summary>
    internal BindingSymbol Original => this.Key.Original;
}

/// <summary>Whether a stated part may keep another (Binding.Keeps): no value of it has the Type there; refused; permitted; or a set of the two,
/// not decided by the declared Types.</summary>
[Flags]
internal enum StatedFit : byte
{
    None = 0,
    Refused = 1,
    Permitted = 2,
    Undecided = Refused | Permitted,
}

/// <summary>Where a stated part lies (Binding.Parts beside another Type): in storage that a holder of the value may write, below a part that
/// the other statement leaves open, and (Cased) below a pair layer as some of its Semantics cases alone show it (SPEC 8.15.2).</summary>
[Flags]
internal enum StatedPlace : byte
{
    None = 0,
    Writable = 1,
    Inside = 2,
    Cased = 4,
}

/// <summary>A part of a declared Type: its Type, how many reads lead to it (Binding.Parts), its counterpart in another statement of the Type (null:
/// none), where it lies, and whether it lends (no shared layer or ReadOnly payload lies above it: the composition's lent places).</summary>
internal readonly record struct StatedPart(BoundType Part, int Reads, BoundType? Other, StatedPlace Place, bool Lends);
