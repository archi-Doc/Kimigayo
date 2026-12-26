// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Place authority, raw concern (SPEC 5.2, 5.2.2, 5.7; design-final §4): what a raw Place is, its root (IsRawRoot) and the walks from a
// Place to that root (IsRawPlace: a Take without state tracking; IsRawRooted: a borrow, an address and place-ness), which the Place
// classification, the conversions, the unsafe-context rule and the HIR publisher read; and what a Place's path reaches (PathOrigin),
// in one walk over NextPathStep:
// the Origin it is reached through, which a `during self` layer is read with (ReadHolder) and a typed path states (BindAddress), and
// the stored Field it is or lies inline in, which a write to a layer (HolderPlace) and an exclusive borrow of one (OwningLayerBorrow, the
// verdict of J4) read.
// Each walks syntax only, every step to a strict descendant, so it has no bound of its own: a published tree's depth is at most
// SyntaxNesting.Limit + 2 (IMPL A.4; G144-25: the generated function and its Body), and no count of steps or selections changes its
// answer (D-932).
public sealed partial class Binding
{
    private long rawWalkSteps;

    // The steps IsRawPlace and IsRawRooted have taken, never reset (a scaling row's work count, as PathFoldWork).
    internal long RawWalkWork => this.rawWalkSteps;

    // SPEC 5, 5.2, 5.3: the root of a raw Place's path, `*p` or `p[n]` (the node itself, already unwrapped), the one test of it: the raw
    // walks (IsRawPlace, IsRawRooted), the Place classification (IsBarePlace, LendsPlace, PlaceOrigin, PlaceOriginSource, TakeJudgment),
    // its path step (NextPathStep, which PathFold reads) and the unsafe-context rule (RequiresUnsafe) read it.
    private static bool IsRawRoot(Koto source)
        => source is DereferenceKoto || (source is IndexKoto index && HirTables.TypeOf(index.Left) is { IsPointer: true });

    // The stored Type of a Place selected in place from a stored part `stored` (a stored Field's declared Type; a match position's, SPEC
    // 5.7 J4): `stored` itself, or its element at `positions` (the leaf's selection first); null without one, or where a selection is not
    // of a Tuple or fixed array.
    private static BoundType? StoredPart(BoundType? stored, ReadOnlySpan<int> positions)
    {
        for (var i = positions.Length - 1; i >= 0 && stored is not null; i--)
        {
            var inline = stored.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray && positions[i] < stored.Components.Count;
            stored = inline ? stored.Components[positions[i]] : null;
        }

        return stored;
    }

    // SPEC 5.2, 4.7.1, 15.1.5: a raw Place, the Place a Take moves without state tracking: *p, p[n], and each part of one the raw
    // storage holds itself (TyCtxt.RawPart: a stored Field, a Tuple element, a fixed-array element at an integer or from-end position).
    // An Array, view, Dictionary or user element, and a part past a stored reference, is a referent, never a raw Place. MIR's move paths
    // read the same TyCtxt.RawPart per step (MirMoveData.Resolve).
    private bool IsRawPlace(Koto source)
    {
        for (source = KotoHelper.UnwrapParentheses(source); !IsRawRoot(source); source = KotoHelper.UnwrapParentheses(source))
        {
            this.rawWalkSteps++;
            if (source is not BinaryKoto element || !this.IsSyntax(element) || !TyCtxt.RawPart(HirTables.TypeOf(element.Left)) ||
                (element is IndexKoto && KotoHelper.UnwrapParentheses(element.Right) is var key &&
                    (key is RangeKoto || (key is not FromEndIndexKoto && HirTables.TypeOf(element.Right) is not { IsInteger: true }))))
            {
                return false;
            }

            source = element.Left;
        }

        return true;
    }

    // SPEC 5.2.2, 4.7.1: a Place rooted at a raw Place: *p or p[n], or a Place reached from one by built-in steps (IsSyntax): a stored
    // Field, a Tuple element and a built-in (no user indexer's) element at an integer position, an Array's included (its receiver is the
    // raw Place's part). A range or from-end position ends it, so a from-end raw Place (IsRawPlace) is not rooted here; and so does a
    // Slice or a reference stored in the raw storage: a part past one is reached through a borrow, whose Origin contains its borrow's
    // (SPEC 15.6.3, 15.6.5), which the Place classification gives. A rooted Place's borrow is a fresh anchor (BorrowRawPlace), its
    // address and its place-ness the raw Place's; only IsRawPlace's Places offer Take.
    private bool IsRawRooted(Koto source)
    {
        for (source = KotoHelper.UnwrapParentheses(source); !IsRawRoot(source); source = KotoHelper.UnwrapParentheses(source))
        {
            this.rawWalkSteps++;
            if (source is not BinaryKoto element || !this.IsRootedStep(element))
            {
                return false;
            }

            source = element.Left;
        }

        return true;
    }

    // One step of IsRawRooted: a built-in selection (IsSyntax) at no range or from-end position, an integer one for an element, past no
    // stored borrow of its owner.
    private bool IsRootedStep(BinaryKoto element)
        => this.IsSyntax(element) && !this.ReachesByBorrow(HirTables.TypeOf(element.Left)) &&
            (element is not IndexKoto || (KotoHelper.UnwrapParentheses(element.Right) is not (RangeKoto or FromEndIndexKoto) &&
                HirTables.TypeOf(element.Right) is { IsInteger: true }));

    // SPEC 15.6.3, 15.6.5: whether a part selected from a value of the stored Type `owner` is reached through a borrow in every case, so
    // that its own borrow is contained in that one's Origin: `owner`, or a Type below its own layers (BelowLayer), is a Slice or has borrow
    // Semantics (HasBorrowSemantics). It reads the stored Type, not the AccessType: an in-place read of an owned element is no borrow on the
    // path. ElementAccess's BorrowsAt (ReachesThroughBorrow's step) answers another question, whether an owned root holds a selected Place
    // (SPEC 4.7.1, 4.8.2): it reads the receiver's AccessType, a recorded shared access included, by its outer layer alone
    // (TyCtxt.IsStoredReference, object cases). A pair layer that admits an owner and a borrow reaches by a borrow in some case only;
    // its per-case reading is open (PLAN G672).
    private bool ReachesByBorrow(BoundType? owner)
        => owner is not null && (owner.Kind == BoundTypeKind.Slice || this.HasBorrowSemantics(owner) || this.ReachesByBorrow(BelowLayer(owner)));

    // The position an inline part step selects in its owner's Type (a Tuple element's, 0 for a fixed-array element); null for any other
    // step (SPEC 3.4.3).
    private int? InlinePosition(PathStep step, Koto source)
        => step is PathStep.Member or PathStep.InlinePart && this.TryType((BinaryKoto)source, out _, out var position) ? Math.Max(position, 0) : null;

    // SPEC 5.7 (Reading a Field, Typed paths): the Origin of the last borrow or raw pointer that a Place's path dereferences, from the
    // leaf through NextPathStep: a member's, a borrowed element's or an inline part's the innermost borrow, raw or pair layer of the Type
    // it is selected from; a followed borrow's outer Origin; a pair follow's slot; a raw pointer's Origin (none when it states none); a
    // user index's published element; a Slice element's Slice. Owned roots, owned parts, owned Array elements and object payloads
    // continue. Dereferences is true when the path dereferences; false through no dereference, with the Origin of a special receiver at
    // the root (SPEC 5.7: the value constructed or destroyed) and none otherwise; null for a pair layer admitting a non-borrow case or a
    // layer that is no borrow (U2, located by the caller). Field and Stored: the stored Field the leaf's inline selections (Tuple and
    // fixed-array elements) start from, and the leaf's stored Type in it.
    private RawPath PathOrigin(Koto place)
    {
        Span<int> positions = stackalloc int[16];
        var selected = 0;
        MemberAccessKoto? field = null;
        for (var source = KotoHelper.UnwrapParentheses(place); ; source = KotoHelper.UnwrapParentheses(source))
        {
            var step = this.NextPathStep(source, out var next);
            if (field is null && selected >= 0)
            {
                if (source is MemberAccessKoto member && HirTables.Symbol(member) is { Property.IsStored: true })
                {
                    field = member;
                }
                else if (this.InlinePosition(step, source) is { } position)
                {
                    if (selected == positions.Length)
                    {
                        var grown = new int[2 * selected];
                        positions.CopyTo(grown);
                        positions = grown;
                    }

                    positions[selected++] = position;
                }
                else
                {
                    selected = -1;
                }
            }

            if (this.Dereference(step, source, next) is { } reached)
            {
                // Read once at the Place (the owner's O-385 (a)): a `let` region of its body as its value (PLAN G492-a (ii)).
                var origin = reached.Origin is { } layer ? this.RegionValueAtUse(layer, place, RegionCases.Every) : null;
                return reached with { Origin = origin, Field = field, Stored = StoredPart((field is null ? null : HirTables.Symbol(field))?.Type, positions[..Math.Max(selected, 0)]) };
            }

            source = next;
        }
    }

    // SPEC 5.7 J4 (DECISIONS R7-M195): an exclusive borrow of a Place whose stored part `stored` (PathOrigin's Stored for an expression
    // Place, a match position's for a `uniq` binding, PositionStored) is or holds an owning raw layer is OwningLayerBorrow, on every path
    // and in an unsafe context too: the one statement of J4. Null where it holds none. It records nothing (the borrow-final sites record
    // beside the borrow).
    private BindingRequirement? OwningLayerBorrow(BoundType? stored)
        => stored is not null && this.HoldsHolder(stored) ? BindingRequirement.OwningLayerBorrow : null;

    // One step of PathOrigin: what a step that ends the walk reaches, null for one the walk continues past.
    private RawPath? Dereference(PathStep step, Koto source, Koto next)
    {
        switch (step)
        {
            case PathStep.Follow when HirTables.TypeOf(next) is { Kind: BoundTypeKind.Semantics } followed && IsBorrow(followed.Semantics):
                return this.Dereferenced(followed);
            case PathStep.PairFollow or PathStep.RawFollow when HirTables.TypeOf(next) is { } layer:
                return this.Reached(layer);
            case PathStep.UserIndex when this.IndexerCall(source, exclusive: false) is { } call && HirTables.TypeOf(call) is { } element:
                return this.Reached(element);
            case PathStep.SliceElement when (this.CollectionBelowLayers(next, HirTables.TypeOf(next)) ?? HirTables.TypeOf(next)) is { } slice:
                return this.Dereferenced(slice);
            case PathStep.Receiver when HirTables.Symbol(source) is { } receiver:
                return new(false, this.ReceiverOrigin(receiver));
            case PathStep.Member or PathStep.BorrowedElement or PathStep.InlinePart when this.InnermostLayer(HirTables.TypeOf(next)) is { } layer:
                return this.Reached(layer);
            case PathStep.Follow or PathStep.BorrowedElement or PathStep.ArrayElement or PathStep.Member or PathStep.InlinePart:
                return null;
            default:
                return new(false, null);
        }
    }

    // The innermost borrow, raw or pair layer of a Type's own layers (BelowLayer), through which a part selected from it is reached;
    // null for a Type without one (an owned Type, or object handles only).
    private BoundType? InnermostLayer(BoundType? type)
    {
        BoundType? innermost = null;
        for (; BelowLayer(type) is { } below; type = below)
        {
            innermost = this.IsDereferencedLayer(type!) ? type : innermost;
        }

        return innermost;
    }

    // Whether a path dereferences a layer it steps through (Dereferenced, InnermostLayer): a raw, borrow or pair layer; an object handle's
    // or another own step's is no dereference.
    private bool IsDereferencedLayer(BoundType layer)
        => layer.IsPointer || (layer.Kind == BoundTypeKind.Semantics && IsBorrow(layer.Semantics)) || TryPairLayer(layer, out _, out _);

    // SPEC 5.7 Reading a Field, Typed paths (C-189): the dereference a step past a value of `prefix` makes, the one rule PathOrigin's steps
    // and the Place keys' walk (PastThrough) read: a raw, borrow or pair layer's (Reached), a Slice's or UniqSlice's (its
    // Origin); null where the path goes on past the value (an owning handle's payload, a collection's element).
    private RawPath? Dereferenced(BoundType prefix)
        => prefix.Kind == BoundTypeKind.Slice ? new(true, prefix.Origin)
            : prefix is { Symbol.LibraryDeclaration: KimiDeclarationId.UniqSlice, OriginArguments: [var slice] } ? new(true, slice)
            : this.IsDereferencedLayer(prefix) ? this.Reached(prefix) : null;

    // The layer a path dereferences: a raw pointer, which states no Origin where it is read (S1-h44), a borrow's outer Origin, or a pair
    // layer's slot; Dereferences is null for a pair layer admitting a non-borrow case or a layer that is no borrow (U2).
    private RawPath Reached(BoundType layer)
    {
        if (layer.IsPointer)
        {
            return new(true, null);
        }

        return new(this.HasBorrowSemantics(layer) ? true : null, this.OuterOrigin(layer));
    }

    // SPEC 5.7, 6.3.4, 16.3.1 (DECISIONS BU-23): the Origin of a constructor's or destructor's receiver `self`, its Place's atom.
    private BoundOrigin ReceiverOrigin(BindingSymbol receiver) => this.OriginAtom(receiver.Declaration, OriginKind.Projection, ReceiverSlot);

    // What PathOrigin publishes for a Place (SPEC 5.7): whether its path dereferences (null: U2), the Origin of the last dereference,
    // and the stored Field the Place is or lies inline in, with the Place's stored Type there.
    private readonly record struct RawPath(bool? Dereferences, BoundOrigin? Origin, MemberAccessKoto? Field = null, BoundType? Stored = null);
}
