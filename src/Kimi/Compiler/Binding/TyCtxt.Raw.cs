// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// The raw layers an instance stores, read after Binding over Raw Origins (Binding.RawOrigins.cs) and its instance storage
// (Binding.Storage.cs; SPEC 5.7, 5.2.1 condition 3; DECISIONS BU-24, BU-41; R4's constraint 2): which parts of a raw Place are raw Places
// (RawPart), an operation's no-store inputs (NoStore), normalized identity with Origins equal (SameStructuralPart), the nonnull Option's
// Some Case (NonnullSome, PLAN U8's), the stored parts through which a walk reaches the instance storing a layer (StoredParts,
// retention's) and an instance's stored Types (Storage), and SPEC 5.2's punnable set (Punnable, its one owner), which call retention
// reads (Binding.Lends).
internal sealed partial class TyCtxt
{
    private readonly Dictionary<BoundType, bool> punnable = new(); // Punnable's answer per composite Type, memoized like the interning.

    // SPEC 5.2, 4.7.1, 15.1.5 (PLAN G672, G806): whether a part of a raw Place of this Type is itself a raw Place, so that a Take moves
    // it without state tracking: an `owner` struct's stored Field or base, a Tuple's element, a fixed
    // array's element at any position, from-end included. An enum's Case payload is none (SPEC 5.2 lists Fields and elements: a payload is
    // reached by matching the enum, which reads it), nor is a Closure's environment, an Array's, view's or Dictionary's element (the
    // referent of `index`/`indexUniq`) or a reference's or handle's part (a referent). The one statement of the rule: Binding's IsRawPlace
    // walk (PlaceAuthority.Raw) and MIR's move paths (MirMoveData.Resolve) per step. A read of the Type; total; allocates nothing.
    internal static bool RawPart(BoundType? container) => container is { Semantics: Parsing.SemanticsKind.Owner } &&
        (container.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray || AdtDef.IsStruct(container));

    // SPEC 5.2 Placement, 5.6, 4.9.6 (C-189; DECISIONS R7-M165): whether the operation contract stores no value through its parameter
    // slot `input`, numbered as Signature numbers it (the catalog's NoStoreRow: `slice` its storage, `initialize` its value, `release` its
    // storage, `transferBytes` its source; and a 4.9 operation's every input but its receiver);
    // false for every other callee and slot: another function with a body, a foreign import, a missing row. Binding.NoStore's answer,
    // published. Static; allocates nothing.
    internal static bool NoStore(BindingSymbol? callee, int input) => Binding.NoStore(callee, input);

    // SPEC 5.2 Type-punned access (PLAN G562-a; the set's one owner): whether a Type is punnable for some binding: an `owner` Scalar of 3.1
    // (BoundType.IsScalar, the one definition), a raw pointer Type, an abstract part (SPEC 8.15.1: every binding, a Scalar of any size
    // among them; PLAN G792), and a Tuple, fixed array or `owner` layer as its component whose parts all are. Its reader: KeepsRead's Lends
    // (PLAN G2375's P2, temporary: when PLAN G562 puts the punned Place into Holds, the one fit, that fit reads it; A4 deleted A5's pun
    // rule, DECISIONS R7-M217). A function of the interned Type, each composite one decided once (`punnable`, kept like the interning: a
    // Type's answer never changes); a walk that ends with the Type (no bound of its own); total; allocates nothing for a Type already
    // decided.
    internal bool Punnable(BoundType type)
    {
        if (type.IsAbstract || type.IsScalar || type.IsPointer)
        {
            return true;
        }

        var parts = type switch
        {
            { Kind: BoundTypeKind.Tuple } => type.Components.Count,
            { Kind: BoundTypeKind.FixedArray } or { Kind: BoundTypeKind.Semantics, Semantics: Parsing.SemanticsKind.Owner, Components.Count: > 0 } => 1,
            _ => -1,
        };

        if (parts < 0)
        {
            return false;
        }

        if (!this.punnable.TryGetValue(type, out var answer))
        {
            answer = true;

            // By index: a foreach over the interface would allocate an enumerator per call.
            for (var i = 0; answer && i < parts; i++)
            {
                answer = this.Punnable(type.Components[i]);
            }

            this.punnable[type] = answer;
        }

        return answer;
    }

    // IMPL 21.1.3 (G808): the nonnull Option: `Option<R>`, R a `ref`, `uniq`, `obj`, `rc`, `arc`, `objref` or `objuniq` layer, is one
    // pointer-sized word, null None and every valid R Some. The Some Case's ordinal (KimiLibrary.OptionSome) for such a Type; -1 for every
    // other (`Option<raw/T>`, `Option<Weak<S>>`, `Option<Option<R>>`, an Option of a Tuple, a Scalar, an abstract or a pair part, any
    // other enum). The one statement of IMPL's R list, which the Backend's Layout is to read with PLAN U8 (no reader until then). Total;
    // allocates nothing.
    internal int NonnullSome(BoundType? type)
        => type is { Semantics: Parsing.SemanticsKind.Owner, Components: [{ Kind: BoundTypeKind.Semantics } payload] } &&
            ReferenceEquals(type.Symbol, library.Option) && payload.Semantics is Parsing.SemanticsKind.Ref or Parsing.SemanticsKind.Uniq or
            Parsing.SemanticsKind.Obj or Parsing.SemanticsKind.Rc or Parsing.SemanticsKind.Arc or Parsing.SemanticsKind.ObjRef or
            Parsing.SemanticsKind.ObjUniq ? library.OptionSome : -1;

    // SPEC 5.2, 3.8, 15.6.1 (C-189): normalized Type identity with Origins treated as equal, raw Origins included: the structural part of a
    // fit (Binding's relation walk, every Origin binding equal, no Never root rule), symmetric; reads no premise. Total, O(size of the
    // smaller Type), allocates nothing. Must not stand for a fit (FitsStructuralPartAt keeps Never's root rule).
    internal bool SameStructuralPart(BoundType a, BoundType b) => binding.SameStructuralPart(a, b);

    // SPEC 5.7, 5.2.1 condition 3 (DECISIONS BU-24, BU-41): a struct's or enum's stored parts under its substitution with the raw Origins
    // it gives, `self` as Holder, by part (a struct's Fields, an enum's Case payload Tuples), its base in `parent`; empty for any other
    // Type. AdtDef's FieldType, CaseTypes and Base are these WithoutRawOrigins, null exactly where they are. A walk reaches through them
    // the instance that stores a raw layer as the holding value's substitution makes it, and reads that layer only through Holdings on
    // that instance, never its Origin otherwise, so no premise, obligation or row names Holder (design-final §13 A2). Binding's one
    // substitution per instance and pass, an instance first reached after Binding substituted on that first read; a warm read allocates
    // nothing.
    internal ReadOnlySpan<BoundType?> StoredParts(BoundType instance, out BoundType? parent)
    {
        if (!AdtDef.IsStruct(instance) && !AdtDef.IsEnum(instance))
        {
            parent = null;
            return [];
        }

        var storage = this.Storage(instance);
        parent = storage.PartsBase;
        return storage.Parts;
    }

    // SPEC 8.15: an instance's stored Types, Binding's one substitution per instance and pass (Binding.Instance): the one entry to them
    // outside Binding, which AdtDef's instance readers and StoredParts read.
    internal AdtDef.InstanceStorage Storage(BoundType instance) => binding.Instance(instance);
}
