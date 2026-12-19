// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// The raw layers an instance stores and the parts at a Place, read after Binding over Raw Origins (Binding.RawOrigins.cs), its Place keys
// (Binding.Retention.PlaceKeys.cs) and its instance storage (Binding.Storage.cs; SPEC 5.7, 5.2.1 condition 3; DECISIONS BU-24, BU-41;
// R4's constraint 2): which parts of a raw Place are raw Places (RawPart), an operation's no-store inputs (NoStore), the parts a written
// input holds at its own address (OwnLayers) and the Type that names a kept storage's entry (EntryType), which W's keys read (C-189),
// normalized identity with Origins equal (SameStructuralPart, W's designation judge), the nonnull Option's Some Case (NonnullSome, PLAN
// U8's), the stored parts through which a walk reaches the instance storing a layer (StoredParts, retention's) and an instance's stored
// Types (Storage), and SPEC 5.2's punnable set (Punnable, its one owner), which call retention's lender readers read (Binding.Lends,
// Binding.SharedLending).
internal sealed partial class TyCtxt
{
    private readonly Dictionary<BoundType, Punning> punnable = new(); // Punnable's answer per composite Type, memoized like the interning.

    // SPEC 5.2, 4.7.1, 15.1.5 (PLAN G672, G806): whether a part of a raw Place of this Type is itself a raw Place, so that a Take moves
    // it without state tracking: an `owner` struct's stored Field or base, a Tuple's element, a fixed
    // array's element at any position, from-end included. An enum's Case payload is none (SPEC 5.2 lists Fields and elements: a payload is
    // reached by matching the enum, which reads it), nor is a Closure's environment, an Array's, view's or Dictionary's element (the
    // referent of `index`/`indexUniq`) or a reference's or handle's part (a referent). The one statement of the rule: Binding's IsRawPlace
    // walk (PlaceAuthority.Raw) and MIR's move paths (MirMoveData.Resolve) per step. A read of the Type; total; allocates nothing.
    internal static bool RawPart(BoundType? container) => container is { Semantics: Parsing.SemanticsKind.Owner } &&
        (container.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray || AdtDef.IsStruct(container));

    // SPEC 5.2 Placement, 5.6, 15.7, 4.9.6 (C-189; DECISIONS R7-M165): whether the operation contract stores no value through its parameter
    // slot `input`, numbered as Signature numbers it (the catalog's NoStoreRow: `slice` its storage, `initialize` its value, `release` its
    // storage, `transferBytes` its source, `replace` and `exchange` their value; and a 4.9 operation's every input but its receiver);
    // false for every other callee and slot: another function with a body, a foreign import, a missing row. Binding.NoStore's answer,
    // published. Static; allocates nothing.
    internal static bool NoStore(BindingSymbol? callee, int input) => Binding.NoStore(callee, input);

    // SPEC 5.2 Type-punned access (PLAN G562-a; the set's one owner): whether a Type is punnable, for every binding (Every) or for some
    // (May): the `owner` Scalars of 3.1 (BoundType.IsScalar, the one definition) and raw pointer Types are Every; an abstract part is a
    // binding's (SPEC 8.15.1: every binding, a Scalar of any size among them; PLAN G792), so it is May; a Tuple or fixed array, an `owner`
    // layer as its component, takes the least answer of its parts. Any other Type is No. Its readers: KeepsRead's Lends (`!= No`, PLAN
    // G2375's P2, temporary: when PLAN G562 puts the punned Place into Holds, the one fit, that fit reads it; A4 deleted A5's pun rule,
    // DECISIONS R7-M217) and SPEC 15.5's SharedLending (Every: a Punned row, Unsupported until G562's sized fit). A function of the
    // interned Type, each composite one decided once (`punnable`, kept like the interning: a Type's answer never changes); a walk that ends
    // with the Type (no bound of its own); total; allocates nothing for a Type already decided.
    internal Punning Punnable(BoundType type)
    {
        if (type.IsAbstract)
        {
            return Punning.May;
        }

        if (type.IsScalar || type.IsPointer)
        {
            return Punning.Every;
        }

        var parts = type switch
        {
            { Kind: BoundTypeKind.Tuple } => type.Components.Count,
            { Kind: BoundTypeKind.FixedArray } or { Kind: BoundTypeKind.Semantics, Semantics: Parsing.SemanticsKind.Owner, Components.Count: > 0 } => 1,
            _ => -1,
        };

        if (parts < 0)
        {
            return Punning.No;
        }

        if (!this.punnable.TryGetValue(type, out var answer))
        {
            answer = Punning.Every;

            // By index: a foreach over the interface would allocate an enumerator per call.
            for (var i = 0; answer != Punning.No && i < parts; i++)
            {
                answer = (Punning)Math.Min((byte)answer, (byte)this.Punnable(type.Components[i]));
            }

            this.punnable[type] = answer;
        }

        return answer;
    }

    // SPEC 5.2.1 Calls, 5.7 Reading and Writing a Field, 15.6.4 (PLAN G583, G598, C-189): the parts the value at a
    // Place's key holds at its own address, Binding's one reading (Binding.OwnLayers), so that the storage walk's output fold and W's keys
    // enumerate the same raw layers by one criterion. Input: a PlaceKey: a call input's key (W's InputKey: ParameterKey, or
    // PlaceKey.Root(input) for a value or intrinsic callee), a Closure call's receiver key (ReceiverKey), an erased destruction's
    // receiver key (ErasedReceiverKey), a body Place's root key (PlaceKey.Root), or the key past a part it lists (OwnLayer.Past).
    // At its own address means the storage walk's by-value relation (Binding.ByValue) applied recursively at any holder: Tuple and fixed-array elements, a struct's Fields and base, an enum's
    // Case payloads, a Closure's environment bindings, a pair layer's owner case, an own step's payload or elements (`obj/T`,
    // Array, Dictionary, `string`) and a `Loan<T>`'s argument (each part listed past it marked OwnLayer.Loan: a Type argument has no address,
    // SPEC 15.3.5, so a reader takes no write Type or key past it; until G416 U3a); any other Type argument adds nothing. Each part is
    // read once per call and walked key (its Type, Written, Holder, Signature and whether it lies past a Loan's Type argument: a part
    // reached both through a Loan's Type argument and directly is listed both ways) through Holdings as the contract's body sees it (a
    // Closure part by ClosureEnvironment, DECISIONS R4-M148). At the key past a Closure call receiver's borrow (ReceiverKey's) it lists
    // the environment bindings (SPEC 15.8.2). At the key past an erased destruction's receiver borrow (ErasedReceiverKey's, whose Type
    // is its PlaceKey.ErasedPart) the first entry is P as one Abstract part, Kept Erase(P) (SPEC 16.3.3; DECISIONS R4-M52, BU-47), then what the unmarked key lists; the mark is read
    // once, at the key. Only its Hidden is read there: Shown and WhollyHidden at a marked key are not the erased call's fact.
    // Output, appended to `into` in walk order: (layer, step, Past) for each raw layer met there, not gone past, its step that at the
    // Place: StepOf; a `during self` layer's step is Own on every path (SPEC 5.7 Writing a Field, S1-h44:
    // the owning mark belongs to the layer's position) and Unsupported through a U2 path, the Type past it `raw/T` (SPEC 5.7 Reading a
    // Field); (null, step, Past) for each other part that reaches storage (a borrow or pair case, an rc or arc view, an abstract, erased or
    // unbound part); nothing for a part with no entry. Past is the key past the entry, with the path's last dereferenced layer past it
    // (Binding.PastThrough). Unsupported is never a stated Origin: a reader takes it as no answer (A5: a located Unsupported_Kd or Φ kept,
    // never a dropped Φ). A borrow entry keeps
    // Holdings' step (review N12). The key holds Types only (PlaceKey.Through, a layer Type as every MIR Type is), so MIR reads no Origin
    // from it but through the readers the raw Origin role ratchet covers (review N14). False at Binding's Limit. Total over what Binding accepts, a function of the key, allocating nothing warm. Must not decide a pun
    // (A5's), read a call's arguments or solved Origins, or test a Type's Kind or Semantics to restrict a form.
    internal bool OwnLayers(PlaceKey at, ReadOnlySpan<PairCase> cases, List<OwnLayer> into) => binding.OwnLayers(at, cases, into);

    // SPEC 15.6.4 (PLAN G935, C-370): the Type that names the Reached entry of the storage past a layer of `output`, at `key`, its
    // Place on the called function's parameter path (TyCtxt.ParameterKey and the keys OwnLayers gives past
    // it), and whether that Type is the kept one: where the output was read in the callee's terms (OutputRetention.Kept) and the key
    // lies in the binding of an abstract Type of the callee's own declaration (a Type parameter, or a pair target or projection rooted
    // at one; kept below the binding's root up to a raw layer the binding holds, a Scalar included), that kept Type, Kept; else the
    // storage's instantiated Type (the key's), not Kept; Origins erased either way; (null, false) where the key has no Type. Both
    // halves are one answer of the one rule (Binding.KeptType), so a reader that must tell a kept storage's entry from an instantiated
    // one (A5's E past a reading layer) reads Kept and copies nothing. The one reading of OutputRetention.Reached's names (Binding's
    // Written names each entry by its storage's erased Type, the kept Type's inside a kept binding), so no reader copies the rule; the
    // root's rows are `output.Own`, whatever this names. A function of the output and the key; allocates nothing warm.
    internal (BoundType? Type, bool Kept) EntryType(OutputRetention output, in PlaceKey key)
        => key.Type is null ? (null, false) : binding.KeptType(output.Kept, key) is { } kept ? (this.Erase(kept), true) : (this.Erase(key.Type), false);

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

/// <summary>Whether a Type is in SPEC 5.2's punnable set (<see cref="TyCtxt.Punnable"/>), ordered so that a composite takes the least
/// answer of its parts.</summary>
internal enum Punning : byte
{
    /// <summary>For no binding.</summary>
    No,

    /// <summary>For some binding: an abstract part (SPEC 8.15.1).</summary>
    May,

    /// <summary>For every binding.</summary>
    Every,
}
