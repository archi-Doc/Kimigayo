// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// The raw layers an instance stores, read after Binding over Raw Origins (Binding.RawOrigins.Steps.cs, .Keepers.cs) and Binding's instance
// storage (Binding.Storage.cs; SPEC 5.7, 5.2.1 condition 3; DECISIONS BU-24, BU-39, BU-41, BU-46; R4's constraint 2): the borrows such a
// layer's Origin belongs to (RawMembers, A5's holding walk), the parts a
// written input holds at its own address (OwnLayers) and the borrows each stated layer there belongs to among a call's inputs
// (LayerMembers, without a reader until B2 deletes it), a Place's key (PlaceKey) one step along its path (Select, Base) or to the part at its own
// address (Leading; C-189, C-211), which A5 reads (Select: its Place walk until A3a, MirBorrows.Lent; Leading: W's designation
// judge until A3b, MirBorrows.Reach's Designates), whether a declaration states a
// layer without an Origin (RawStated, Binding's), the stored parts through which a walk reaches the instance storing it
// (StoredParts, retention's), whether a Type states Unstated (StatesUnstated), which only a kept part does (MirValidator's Local row),
// and SPEC 5.2's punnable set (Punnable, its one owner), which PLAN G562's call retention fit is to read.
internal sealed partial class TyCtxt
{
    private readonly Dictionary<BoundType, bool> punnable = new(); // Punnable's answer per composite Type, memoized like the interning.

    // SPEC 5.7 Calls, Fits (DECISIONS BU-46): whether a declaration states a raw layer without an Origin: true exactly for a layer a Field,
    // Case payload or base clause writes without `during`, which an instance's kept parts (StoredParts) state as Unstated at any depth
    // below them, through every nested instance, Type argument, pair slot's argument, element and `during self` pointee they reach; false
    // for a layer the walk's own Type writes (a parameter's or local's Type expression, a Type argument or pair argument it supplies) and
    // for one stating an Origin. A read of the layer Type; total; allocates nothing.
    internal static bool RawStated(BoundType layer) => layer.RawOrigin?.Kind == OriginKind.Unstated;

    // SPEC 5.2, 4.7.1, 15.1.5 (PLAN G672, G806): whether a part of a raw Place of this Type is itself a raw Place, so that a Take moves
    // it without state tracking: an `owner` struct's stored Field or base, a Tuple's element, a fixed
    // array's element at any position, from-end included. An enum's Case payload is none (SPEC 5.2 lists Fields and elements: a payload is
    // reached by matching the enum, which reads it), nor is a Closure's environment, an Array's, view's or Dictionary's element (the
    // referent of `index`/`indexUniq`) or a reference's or handle's part (a referent). The one statement of the rule: Binding's IsRawPlace
    // walk (PlaceAuthority.Raw) and MIR's move paths (MirMoveData.Resolve) per step. A read of the Type; total; allocates nothing.
    internal static bool RawPart(BoundType? container) => container is { Semantics: Parsing.SemanticsKind.Owner } &&
        (container.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray || AdtDef.IsStruct(container));

    // DECISIONS BU-46, BU-58: whether a raw layer of a Type states Unstated at any depth, which a Type that is no kept part never does
    // (MirValidator's Local row: a MIR local's Type states none). Only a part carrying a raw Origin is walked, each distinct one once per
    // call (`seen`, the caller's scratch, cleared first: the answer is the part's alone), by index; allocates nothing when warm.
    internal static bool StatesUnstated(BoundType type, HashSet<BoundType> seen)
    {
        if (!type.CarriesRawOrigin)
        {
            return false;
        }

        seen.Clear();
        return Unstated(type, seen);

        static bool Unstated(BoundType type, HashSet<BoundType> seen)
        {
            if (RawStated(type))
            {
                return true;
            }

            for (var i = 0; i < type.Components.Count; i++)
            {
                var part = type.Components[i];
                if (part.CarriesRawOrigin && seen.Add(part) && Unstated(part, seen))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 5.2 Placement, 5.6, 15.7 (C-189): whether the operation contract stores no value through its parameter slot `input`, numbered
    // as Signature numbers it (the catalog's NoStoreRow: `slice` its storage, `initialize` its value, `release` its storage,
    // `transferBytes` its source, `replace` and `exchange` their value); false for every other callee and slot: another function with a
    // body, a foreign import, a missing row. Static; allocates nothing.
    internal static bool NoStore(BindingSymbol? callee, int input) => KimiLibraryCatalog.NoStore(callee, input);

    // SPEC 5.2 Type-punned access (PLAN G562-a; the set's one owner): whether a Type is punnable: the `owner` Scalars of 3.1 (BoundType.IsScalar,
    // the one definition), raw pointer Types, and Tuples and fixed arrays of punnable Types, an `owner` layer as its component. An abstract
    // part is a binding's (SPEC 8.15.1: every binding, a Scalar of any size among them; PLAN G792), so it is punnable. Any other Type is
    // not. No reader until PLAN G562's call retention fit, its planned reader (A4 deleted A5's pun rule, DECISIONS R7-M217). A function
    // of the interned Type, each composite one decided once (`punnable`, kept like the interning: a Type's answer never changes); a walk that
    // ends with the Type (no bound of its own); total; allocates nothing for a Type already decided.
    internal bool Punnable(BoundType type)
    {
        if (type.IsScalar || type.IsAbstract || type.IsPointer)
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

    // SPEC 5.7 Origins, Calls (G160-4's (3a); DECISIONS BU-24; PLAN G148 (1), R7 plan Z6): the borrows the Origin of a raw layer a holder
    // stores belongs to, by the key of the Holdings read that met it (the layer, the Type its declaration writes there, the holding
    // instance), appended to `members`, read at one arm by `written`: a layer the declaration writes, within the instance (the keepers of
    // the slots the instance binds its Origin to); any other (a Type argument supplies it), by the Origin's binder (Binding.AtomMembers).
    // `self`, `static` and an unstated layer have none. Each member is the referent its borrow admits (a slot keeper's under the Type
    // binding the slot) and whether it may keep an exclusive Loan; its Input is no index a reader reads. Total: false when the members are
    // unanswered (a keeper cycle that changes its Type arguments, a keeper Binding's storage instantiation does not complete, an Origin kind
    // without a row, a raw layer's region slot) and at the named limits of the Origin's limit marks (Binding.LimitMarks), by the one rule
    // of each arm (Binding.LimitsDeclared, Binding.LimitsBinder). False appends no member. The key is the caller's: a `layer` that is no
    // raw layer answers true with no members; Holdings publishes a Members entry only at a raw layer, so its reader cannot pass one.
    internal bool RawMembers(BoundType layer, BoundType? written, BoundType holder, List<RawMember> members)
        => binding.StoredMembers(layer, written, holder, members);

    // SPEC 5.2.1, 5.7's table (PLAN G338, G583): the borrows a stated layer a written input holds at its own address belongs to (a raw
    // parameter's own layer, or an element's, a Field's or a payload's that OwnLayers lists) among a call's instantiated inputs, Binding's
    // one reading, the RawMembers query the storage walk makes at that layer, appended to `members`, each member's Input the slot it is
    // found at; none for `self`, `static` or an unstated layer. False as RawMembers is.
    internal bool LayerMembers(BoundType layer, ReadOnlySpan<BoundType> inputs, List<RawMember> members) => binding.LayerMembers(layer, inputs, members);

    // SPEC 5.2.1 Retained dependencies, 5.7 Calls, Reading and Writing a Field, 15.6.4 (PLAN G583, G598, C-189): the parts the value at a
    // Place's key holds at its own address, Binding's one reading (Binding.OwnLayers), so that the storage walk's output fold and W's keys
    // enumerate the same raw layers by one criterion. Input: a PlaceKey: a call input's key (W's InputKey: ParameterKey, or
    // PlaceKey.Root(input) for a value or intrinsic callee), a Closure call's receiver key (ReceiverKey), an erased destruction's
    // receiver key (ErasedReceiverKey), or a Place's key, Select's fold of its path from its root.
    // At its own address means the storage walk's by-value relation (Binding.ByValue) applied recursively at any holder: Tuple and fixed-array elements, a struct's Fields and base, an enum's
    // Case payloads (a Case key: its payload's components with the Case's written Types), a Closure's environment bindings, a pair layer's owner case, an own step's payload or elements (`obj/T`,
    // Array, Dictionary, `string`) and a `Loan<T>`'s argument (each part listed past it marked OwnLayer.Loan: a Type argument has no address,
    // SPEC 15.3.5, so a reader takes no write Type or key past it; until G416 U3a); any other Type argument adds nothing. Each part is
    // read once per call and walked key (its Type, Written, Holder, Signature, whether it lies past a Loan's Type argument and its `let`
    // mark: a part reached both through a Loan's Type argument and directly, or within a `let` and a `var` binding, is listed both ways)
    // through Holdings as the contract's body sees it (a Closure part by ClosureEnvironment, DECISIONS R4-M148). At the key past a Closure
    // call receiver's borrow (ReceiverKey's) each part within a `let` environment binding, at any depth by value, is marked OwnLayer.Let
    // (SPEC 15.8.2: the call never writes it), the bindings told apart by component (BoundClosure.Captures); no other key marks a part.
    // At the key past an erased destruction's receiver borrow (ErasedReceiverKey's, whose Type is its PlaceKey.ErasedPart) the first entry
    // is P as one Abstract part, Kept Erase(P) (SPEC 16.3.3; DECISIONS R4-M52, BU-47), then what the unmarked key lists; the mark is read
    // once, at the key. Only its Hidden is read there: Shown and WhollyHidden at a marked key are not the erased call's fact.
    // Output, appended to `into` in walk order: (layer, step, Past) for each raw layer met there, not gone past, its step that at the
    // Place: DeclaredStep under its holding instance; a `during self` layer's step is Own on every path (SPEC 5.7 Writing a Field, S1-h44:
    // the owning mark belongs to the layer's position) and Unsupported through a U2 path, the Type past it `raw/T` (SPEC 5.7 Reading a
    // Field); (null, step, Past) for each other part that reaches storage (a borrow or pair case, an rc or arc view, an abstract, erased or
    // unbound part); nothing for a part with no entry. Past is the key past the entry, with the path's last dereferenced layer past it
    // (Binding.PastThrough). Unsupported is never a stated Origin: a reader takes it as no answer (A5: a located Unsupported_Kd or Φ kept,
    // never a dropped Φ). The step is not the walked signature's cap (RawStepAt); a borrow entry keeps
    // Holdings' step (review N12). The key holds Types only (PlaceKey.Through, a layer Type as every MIR Type is), so MIR reads no Origin
    // from it but through the readers the raw Origin role ratchet covers (review N14). False at Binding's Limit. Total over what Binding accepts, a function of the key, allocating nothing warm. Must not decide a pun
    // (A5's), read a call's arguments or solved Origins, or test a Type's Kind or Semantics to restrict a form.
    internal bool OwnLayers(PlaceKey at, ReadOnlySpan<PairCase> cases, List<OwnLayer> into) => binding.OwnLayers(at, cases, into);

    // SPEC 15.6.4 (PLAN G935, C-370): the Type that names the Reached entry of the storage past a layer of `output`, at `key`, its
    // Place on the called function's parameter path (TyCtxt.ParameterKey and the keys Select, Base, Leading and OwnLayers give past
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

    // SPEC 5.7 Origins, Reading a Field, Writing a Field (C-189): the key of the Place `part` selects from `at`'s Place, one step of a
    // Place's path from its root (PlaceKey.Root), `part` numbered as MIR numbers it: a struct's Field, an enum's Case (then that payload's
    // component), a Tuple's or Closure's component; unread for a Type with one Place at or past its own address (a fixed array's element,
    // a raw pointer's pointee, a borrow's or view's referent, an owning handle's payload, a collection's element, a pair layer's target).
    // A slot is replaced by the holding value's binding (the kept part, StoredParts). The path's dereference past a value is PathOrigin's
    // one rule (Binding.Dereferenced over Reached), a `during self` layer first read as ReadHolder reads it. A struct's base is selected
    // by Base. Total: an unbound part gives Type null. A function of (at, part); allocates nothing warm. Must not decide a pun (A5's).
    internal PlaceKey Select(PlaceKey at, int part, ReadOnlySpan<PairCase> cases) => binding.Select(at, part, cases);

    // SPEC 5.7 (C-189): the key of a struct's base Place (MIR's Base, once per depth): its kept base (StoredParts' parent), inline, the
    // path's dereference kept, on a parameter path the declared base (Binding.Retention.PlaceKeys' one rule); Type null for any other Type.
    internal PlaceKey Base(PlaceKey at, ReadOnlySpan<PairCase> cases) => binding.Base(at, cases);

    // SPEC 4.1, 6.7.1, IMPL 21.1.2, 21.1.3 (C-211, PLAN G667c, G808): the key of the part the specification places at a Place's own
    // address, the one step of a Place's leading chain: a fixed array's element, whatever the array's length (element i is at offset
    // i * stride; `element` true), a `#Layout("C")` struct's first Field in written order (offset 0; `element` false), or a nonnull
    // Option's Some payload (NonnullSome: the payload is the Option's whole word; `element` false), each as Select steps it (the payload:
    // the Some Case, then its component 0, MIR's Downcast and Field), the path's dereference kept. The first written Field is MIR's Field
    // 0: a C-layout struct has no base and one storage fragment (SPEC 6.7.1), and AdtDef keeps stored Fields in declaration order. Type
    // null for every other Type (a Kimigayo-layout struct, a Tuple, any other enum or a Case key, a Closure: IMPL 21.1.2-21.1.3 promise no
    // offset there), for an unbound key and for a first Field Binding did not bind. `element` true always comes with a part (a fixed
    // array's Type states its element at any length), so a reader takes the part of an element step without a null test; a null Type has
    // `element` false. Reads no length: whether an array has an element is its reader's (A5's Sized). The answer's Type is a function of
    // the key's Type, so a reader steps a Type that has no path (a written or stride Type, a chain row) as PlaceKey.Root of it. Total, a
    // function of the key; allocates nothing warm. Must not decide a pun or a designation (A5's).
    internal PlaceKey Leading(PlaceKey at, ReadOnlySpan<PairCase> cases, out bool element)
    {
        element = at is { Case: < 0, Type.Kind: BoundTypeKind.FixedArray };
        if (element || (at is { Case: < 0, Type: { } type } && AdtDef.IsStruct(type) && type.Symbol!.Adt is { IsCLayout: true }))
        {
            return binding.Select(at, 0, cases);
        }

        return at.Case < 0 && this.NonnullSome(at.Type) is var some and >= 0
            ? binding.Select(binding.Select(at, some, cases), 0, cases) : at with { Type = null, Written = null, Holder = null, Case = -1 };
    }

    // IMPL 21.1.3 (G808): the nonnull Option: `Option<R>`, R a `ref`, `uniq`, `obj`, `rc`, `arc`, `objref` or `objuniq` layer, is one
    // pointer-sized word, null None and every valid R Some. The Some Case's ordinal (KimiLibrary.OptionSome) for such a Type; -1 for every
    // other (`Option<raw/T>`, `Option<Weak<S>>`, `Option<Option<R>>`, an Option of a Tuple, a Scalar, an abstract or a pair part, any
    // other enum). The one statement of IMPL's R list: Leading reads it, and the Backend's Layout reads it with PLAN U8. Total; allocates
    // nothing.
    internal int NonnullSome(BoundType? type)
        => type is { Semantics: Parsing.SemanticsKind.Owner, Components: [{ Kind: BoundTypeKind.Semantics } payload] } &&
            ReferenceEquals(type.Symbol, library.Option) && payload.Semantics is Parsing.SemanticsKind.Ref or Parsing.SemanticsKind.Uniq or
            Parsing.SemanticsKind.Obj or Parsing.SemanticsKind.Rc or Parsing.SemanticsKind.Arc or Parsing.SemanticsKind.ObjRef or
            Parsing.SemanticsKind.ObjUniq ? library.OptionSome : -1;

    // SPEC 5.2, 3.8, 15.6.1 (C-189): normalized Type identity with Origins treated as equal, raw Origins included: the structural part of a
    // fit (Binding's relation walk, every Origin binding equal, no Never root rule), symmetric; reads no premise. Total, O(size of the
    // smaller Type), allocates nothing. Must not stand for a fit (FitsStructuralPartAt keeps Never's root rule).
    internal bool SameStructure(BoundType a, BoundType b) => binding.SameStructure(a, b);

    // SPEC 5.7, 5.2.1 condition 3 (DECISIONS BU-24, BU-41, BU-46): a struct's or enum's stored parts under its substitution with
    // the raw Origins it gives, `self` as Holder and Unstated on each raw layer its declaration writes without `during` (RawStated), by
    // part (a struct's Fields, an enum's Case payload Tuples), its base in `parent`; empty for any other
    // Type. AdtDef's FieldType, CaseTypes and Base are these WithoutRawOrigins, null exactly where they are. A walk reaches through them
    // the instance that stores a raw layer as the holding value's substitution makes it, and reads that layer only through Holdings and
    // RawMembers on that instance and RawStated on the layer, never its Origin otherwise, so no premise, obligation or row names Holder or
    // Unstated (design-final §13 A2). Binding's one substitution per instance and pass, an instance first reached after Binding
    // substituted on that first read; a warm read allocates nothing.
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
