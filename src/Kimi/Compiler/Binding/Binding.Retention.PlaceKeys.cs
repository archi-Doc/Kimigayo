// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A Place's key by its path, and the layers at a Place (SPEC 5.7 Origins, Reading a Field, Writing a Field; C-189; contract in
// TyCtxt.Raw.cs). Responsibility: the one step of a Place's path (Select, Base), from a root's key (PlaceKey.Root, a called function's
// parameter key, TyCtxt.ParameterKey, a Closure call's receiver key, TyCtxt.ReceiverKey, or an erased destruction's receiver key,
// TyCtxt.ErasedReceiverKey), and the parts the value at a key holds at its own address with each raw layer's step at
// the Place (OwnLayers, over OwnParts: the storage walk's by-value criterion, ByValue); on a parameter path, each key's declared
// counterpart (Signature) and the kept Type whose binding the declaration does not show a part lies in (OwnLayer.Kept, SPEC 15.6.4; PLAN G823).
// Inputs: Holdings' entries and the stored parts Binding's instances keep (Instance, WrittenAt); a path's dereference is PathOrigin's one
// rule (Dereferenced over Reached, Binding.PlaceAuthority.Raw.cs), a `during self` layer read as ReadHolder reads it (ReplaceHolder); the
// declaring function's identity classes (Binding.TypeIdentity, the one judge: View).
// Outputs: a key per Place (Types only), and per key its layers with their steps, their kept Type (Kept), their `let` mark (OwnLayer.Let,
// at the key past a Closure call's receiver borrow, TyCtxt.ReceiverKey) and the key past each; rows are listed once per walked key (Type,
// Written, Holder, Signature, the Loan mark and the Let mark: a part reached both through a Loan's Type argument and directly, or both
// within a `let` and a `var` environment binding, is listed both ways), so a parameter key may list a part a root key of the same Type
// lists once.
// Invariants: a function of the key (and of the selected part); every producer of a key (Select, Base, Leading, a Past key: PastKey, the
// one former of Select's past step and OwnParts' layers and parts) steps the Signature by the one rule (View, then
// Binding.Retention.Declared.cs's pairing and Below); Hidden only where the declared counterpart, in the declaring function's view, is
// an abstract Type of that function itself, or at P's own entry past an erased destruction's receiver borrow (TyCtxt.ErasedReceiverKey,
// PlaceKey.ErasedPart; SPEC 16.3.3); total over what Binding accepts (an unbound part: Type null, one Unsupported entry);
// allocates nothing warm. The `self` test reads the step Holdings publishes (Own; Own with Raw on a past entry),
// never the raw Origin role (DECISIONS BU-24).
// Must not: decide a pun, a covering, a designation or what a hidden layer reaches (A5's), read a solved Origin, a call's arguments or
// retention (the storage walk's limit included).

/// <summary>A Place's key by its path from a root (SPEC 5.7 Origins, Reading a Field, Writing a Field; C-189): Holdings' key (the kept
/// Type there, the Type a declaration writes there, the instance holding it), the Case whose payload Tuple the Place is (-1 otherwise; its
/// components' written Types are the Case's), and <see cref="Through"/>: the last raw, borrow or pair layer the path dereferences, as the
/// path reads it (a `during self` layer with the Origin reading gives), null where it dereferences none. The path's dereference is
/// Binding's of that layer (Dereferenced, PathOrigin's one rule); the key holds Types only, as every MIR Type does. <see cref="Signature"/>:
/// on a called function's parameter path (TyCtxt.ParameterKey), the Type its declaration writes at the Place, paired by the storage walk's
/// rule and carrier convention (StorageAt.Signature, DECISIONS BU-113: DeclaredRun, SignaturePast, Below) and, as that walk's (PLAN
/// G935 c3-2), read in the function's view (View, SPEC 8.2.3; Binding.Retention.Declared.cs): below a part an identity premise gives a
/// form, it is the form's counterpart. Inside the binding of an abstract Type of that declaration it is the
/// abstract Type itself, kept below (SPEC 15.6.4: the binding is hidden; PLAN G823); null on any other path. <see cref="ErasedPart"/>:
/// the destroyed part P on an erased destruction's receiver key (TyCtxt.ErasedReceiverKey), on the key past its borrow, and on the keys
/// inline steps (`with`) give from that one; null elsewhere.</summary>
internal readonly record struct PlaceKey(BoundType? Type, BoundType? Written, BoundType? Holder, int Case, BoundType? Through, BoundType? Signature = null, BoundType? ErasedPart = null)
{
    /// <summary>Gets a root's key: a local's, a parameter's or a call input's Type, reached through no dereference.</summary>
    /// <param name="type">The root's Type.</param>
    /// <returns>The key.</returns>
    internal static PlaceKey Root(BoundType type) => new(type, null, null, -1, null);
}

/// <summary>A raw Place directly within a raw Place (SPEC 5.2; TyCtxt.RawPlaces): its key, whether it is at the raw Place's own
/// address where IMPL 21.1 fixes it there, and whether it is a fixed array's element (every index, a grid of its stride).</summary>
/// <param name="Key">The part's key (Select's; Leading's for the element).</param>
/// <param name="Lead">At the raw Place's own address (Leading's step): a C-layout first Field; an element row always (element 0 is
/// there; whether a displaced Position stays on the element grid is the reader's step rule); false for a base's rows.</param>
/// <param name="Element">A fixed array's element.</param>
internal readonly record struct RawPlace(PlaceKey Key, bool Lead, bool Element);

/// <summary>What <c>TyCtxt.RawPlaces</c> answers about the raw Places within a raw Place (SPEC 5.2; the owner's O-228 (a), O-231 (a)).</summary>
internal enum RawPlacesAnswer : byte
{
    /// <summary>The rows are every raw Place within (a struct, Tuple or fixed array).</summary>
    Listed,

    /// <summary>Nothing within is a raw Place (an enum, a Closure, a form holding nothing inline); no row.</summary>
    Empty,

    /// <summary>Not known: the rows published (a struct, Tuple or fixed array at Binding's Limit or with an unbound part) may not be all,
    /// and any other undecided form publishes none; the reader keeps its own reading there (O-231 (a)), never "nothing within".</summary>
    Undecided,
}

/// <summary>A part a value holds at its own address (<see cref="Binding.OwnLayers"/>; SPEC 5.2.1, 5.7, 15.6.4): a raw layer
/// (<see cref="Layer"/>) with its step at the Place (Holdings' under its holding instance; a `during self` layer's, where the path
/// dereferences, the step of the Origin reading it gives), or, Layer null, another part that reaches storage with its step;
/// <see cref="Past"/> the key of the Place past the step (a raw layer's pointee, a borrow's referent, an abstract part itself; Type null
/// where no Type states it).</summary>
internal readonly record struct OwnLayer(BoundType? Layer, HoldStep Step, PlaceKey Past)
{
    /// <summary>Gets the abstract Type of the called function's own declaration whose binding the part lies in, where its declared Type
    /// does not show it (SPEC 15.6.4, 5.7 Calls; PLAN G823, G935 C-370): only on a parameter path (TyCtxt.ParameterKey); Origins erased,
    /// the interned Type <c>TyCtxt.EntryType</c> gives a kept storage's entry and <c>OutputRetention.Handed</c> lists, so a reader
    /// compares it with those by identity; Erase(P) on P's own entry past an erased destruction's receiver borrow (TyCtxt.ErasedReceiverKey;
    /// SPEC 16.3.3). Null for a part no such binding hides. What such a raw layer or reference reaches is the
    /// reader's (15.6.4: a raw layer adds no reach of its own, unless a callable the contract hands the body writes that Type,
    /// OutputRetention.Handed; a safe reference keeps the routes).</summary>
    internal BoundType? Kept { get; init; }

    /// <summary>Gets a value indicating whether the part lies in a binding its declared Type does not show: <see cref="Kept"/> is not
    /// null.</summary>
    internal bool Hidden => this.Kept is not null;

    /// <summary>Gets a value indicating whether the part lies past a Loan's Type argument, which has no address and grants no access
    /// (SPEC 15.3.5; MirTypes' holding walk never steps there, HoldStep.Loan): the key walk lists it only because ByValue walks a
    /// Loan's Type argument by value until G416 U3a (D4), so a reader takes no write Type and no key past it. Removal: G416 U3a, when ByValue
    /// stops walking a Loan's Type argument and no such part is listed.</summary>
    internal bool Loan { get; init; }

    /// <summary>Gets a value indicating whether the part lies within a `let` environment binding of a Closure call receiver's referent,
    /// at any depth by value: the call never writes at it (SPEC 15.8.2, 7.7.2; the owner's O-254 Q1 D, DECISIONS R4-M219; PLAN G941).
    /// Only at the key past the receiver borrow (TyCtxt.ReceiverKey), each binding by its component (BoundClosure.Captures); a part a
    /// nested by-value Closure holds keeps the outermost binding's mark. Never at a key past any other layer, a result key, a parameter key
    /// or a by-value (`owner/Self`) receiver's root key.</summary>
    internal bool Let { get; init; }
}

public sealed partial class Binding
{
    private readonly HashSet<(BoundType Type, BoundType? Written, BoundType? Holder, BoundType? Signature, bool Loan, bool Let)> ownSeen = new(); // OwnLayers' walked keys, reused.
    private int ownLoans; // OwnParts' depth past a Loan's Type argument (OwnLayer.Loan; until G416 U3a).
    private bool ownLet; // OwnParts' walk state within a `let` environment binding of a call receiver's referent (OwnLayer.Let).

    // SPEC 5.2.1 Retained dependencies, 5.7 Calls, 15.6.4 (PLAN G583, G598, C-189; contract in TyCtxt.Raw.cs): the parts the value at a
    // Place's key holds at its own address, by ByValue at any holder, each part as the body sees it (BodySees, as the storage walk's
    // BodyRun): a raw layer met there with its step at the Place (LayerStep), not gone past; any other part that reaches storage with no
    // layer; nothing for a part with no entry or a Type argument. A Case key walks the payload's components with the Case's written Types,
    // as Holdings does. A Closure call receiver's referent (the key past the receiver borrow, ReceiverClosure) walks its environment
    // bindings as OwnParts walks a Closure's, each in the walk state of its binding's mark (ownLet: BoundClosure.Captures by component
    // index, as RootWalk reads them). False at Binding's Limit, the storage walk's. `cases`: the view the key is read in (SPEC 8.15.2),
    // which the walk passes on; it never reads the retention computation's views.
    internal bool OwnLayers(PlaceKey at, ReadOnlySpan<PairCase> cases, List<OwnLayer> into)
    {
        this.ownSeen.Clear();
        if (at.Type is null)
        {
            into.Add(new(null, HoldStep.Unsupported, default)); // A part Binding did not bind (BU-36).
            return true;
        }

        var complete = true;
        if (at.ErasedPart is { } erased && ReferenceEquals(at.Type, erased))
        {
            into.Add(new(null, HoldStep.Abstract, at) { Kept = this.types.Erase(erased) }); // SPEC 16.3.3: the erased call's P, its own abstract part.
        }

        var payload = at.Case >= 0 ? this.View(at.Signature) : null;
        for (var j = 0; at.Case >= 0 && complete && j < at.Type.Components.Count; j++)
        {
            var signature = Below(payload, DeclaredComponent(payload, at.Type, j));
            complete = this.OwnParts(new(at.Type.Components[j], WrittenAt(at.Holder!, at.Case, [j], out _), at.Holder, -1, at.Through, signature), cases, into);
        }

        if (at.Through is { } through && this.BorrowReferent(through, out var outer, out _) is not null && ReceiverClosure(outer, at.Type) is { } receiver)
        {
            var (captures, bindings, signature) = (receiver.ClosureDefinition!.Captures, this.BodySees(at.Type), Below(this.View(at.Signature), null));
            for (var i = 0; complete && bindings is not null && i < bindings.Components.Count; i++)
            {
                this.ownLet = !captures[i].Environment.MutableCapture;
                complete = this.OwnParts(new(bindings.Components[i], null, null, -1, at.Through, signature), cases, into); // Holdings' Closure entries: no Written, no Holder.
            }

            this.ownLet = false;
            return complete && bindings is not null;
        }

        return at.Case >= 0 ? complete : this.OwnParts(at, cases, into);
    }

    // SPEC 5.7 (C-189): the key of the Place `part` selects from `at`'s Place, one step of a path, `part` numbered as MIR numbers it (a
    // struct's Field, an enum's Case, a Tuple's or Closure's component; read nowhere else). Inline parts keep the path's dereference: a
    // struct's Field (its kept part: a slot is replaced by the holding value's binding), an enum's Case payload (Case), a component, a fixed
    // array's element. Any other Type has one Place at or past its own address, which Holdings names (a raw pointer's pointee, a borrow's
    // or view's referent, an owning handle's payload, a collection's element, a pair layer's target), reached with PastThrough; its
    // entries read in the view `cases` (CaseEntries).
    internal PlaceKey Select(PlaceKey at, int part, ReadOnlySpan<PairCase> cases)
    {
        if (at.Type is not { } type)
        {
            return at with { Case = -1 };
        }

        var declared = this.View(at.Signature);
        if (at.Case >= 0)
        {
            var signature = Below(declared, InlinePart(declared, part));
            return at with { Type = InlinePart(type, part), Written = WrittenAt(at.Holder!, at.Case, [part], out _), Case = -1, Signature = signature };
        }

        if (AdtDef.IsStruct(type) || AdtDef.IsEnum(type))
        {
            var parts = this.Instance(type).Parts;
            var stored = (uint)part < (uint)parts.Length && parts[part] is { } kept ? this.CaseType(kept, cases) : null;
            var field = Same(declared, type) && this.Instance(declared!).Parts is var written && (uint)part < (uint)written.Length ? written[part] : null;
            var signature = Below(declared, field);
            return AdtDef.IsStruct(type) ? at with { Type = stored, Written = WrittenAt(type, part, [], out _), Holder = type, Signature = signature }
                : at with { Type = stored, Written = null, Holder = type, Case = part, Signature = signature };
        }

        if (type.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Closure)
        {
            var sees = this.BodySees(type); // A Closure's part as OwnLayers reads it (R4-M148), one reading.
            var inline = sees is null ? null : InlinePart(sees, part) ?? ((uint)part < (uint)sees.Components.Count ? sees.Components[part] : null);
            var signature = Below(declared, type.Kind != BoundTypeKind.Closure && Same(declared, type) ? InlinePart(declared, part) : null);
            return at with { Type = inline, Written = InlinePart(at.Written, part), Signature = signature };
        }

        var start = this.retentionHeld.Count;
        _ = this.Holdings(type, at.Written, at.Holder, this.retentionHeld);
        this.CaseEntries(this.retentionHeld, start, cases);
        var past = new PlaceKey(null, null, null, -1, at.Through);
        for (var i = start; i < this.retentionHeld.Count; i++)
        {
            if (this.retentionHeld[i] is { Step: not HoldStep.Loan, Part: not null } entry)
            {
                past = this.PastKey(type, entry, at, declared);
                break;
            }
        }

        this.retentionHeld.RemoveRange(start, this.retentionHeld.Count - start);
        return past;
    }

    // SPEC 5.7 (C-189): the key of a struct's base Place (MIR's Base, once per depth): its kept base (StoredParts' parent), inline, the
    // path's dereference kept, the declared base where the constructors agree (Select's rule); Type null for any other Type. The kept
    // base is read in the key's view `cases` (SPEC 8.15.2); its declared counterpart in its own.
    internal PlaceKey Base(PlaceKey at, ReadOnlySpan<PairCase> cases)
    {
        var (parent, declared) = ((BoundType?)null, this.View(at.Signature));
        BoundType? written = null;
        if (at.Type is { } type && AdtDef.IsStruct(type))
        {
            parent = this.Instance(type).PartsBase is { } stored ? this.CaseType(stored, cases) : null;
            written = Same(declared, type) ? this.Instance(declared!).PartsBase : null;
        }

        return at with { Type = parent, Written = null, Holder = null, Case = -1, Signature = Below(declared, written) };
    }

    // The kept abstract Type whose binding a parameter key of `callee` lies in (TyCtxt.EntryType): the key's declared counterpart
    // where it is an abstract Type of that function's own declaration, the storage walk's test (Parametric,
    // Binding.Retention.Storage.cs) for an output read in the callee's terms (OutputRetention.Kept, null otherwise); so an enclosing
    // declaration's Type parameter, which a Closure's or a nested function's signature may name, is none.
    internal BoundType? KeptType(FunctionKoto? callee, in PlaceKey key)
        => callee is not null && OwnAbstract(key.Signature) is { } function && ReferenceEquals(function, callee) ? key.Signature : null;

    // OwnLayers from a part (Type, Written, Holder) and the Type the called function's declaration writes there (Signature, read in the
    // function's view, View; paired by the storage walk's rule, DeclaredRun and SignaturePast; kept inside a hidden binding, Below), each
    // (Type, Written, Holder, Signature) once per call, per whether it lies past a Loan's Type argument (OwnLayer.Loan, marked on
    // every part listed there: ByValue's Loan row, until G416 U3a) and per its walk state's `let` mark (OwnLayer.Let, stamped on every part
    // listed); retentionHeld is read as a stack (each run removed). `part`: the part's Place key (Case -1: OwnParts reads no Case; its
    // Through is the walked key's), `cases` the key's view, passed on. It reads each part's entries through the producer in the walk's
    // cases (HeldRun), the run removed after it; it sets no storage-walk state (retentionLimit).
    private bool OwnParts(in PlaceKey part, ReadOnlySpan<PairCase> cases, List<OwnLayer> into)
    {
        var (type, written, holder, signature) = (part.Type!, part.Written, part.Holder, this.View(part.Signature));
        if (!this.ownSeen.Add((type, written, holder, signature, this.ownLoans > 0, this.ownLet)))
        {
            return true;
        }

        var (start, sees, kept) = (this.retentionHeld.Count, this.BodySees(type), Hides(signature) ? this.types.Erase(signature!) : null);
        var complete = false;
        var run = sees is null ? new HeldRange(start, start) : this.HeldRun(sees, written, holder, cases, out complete);
        var raw = start < run.End && (this.retentionHeld[start].Flags & HoldFlags.Raw) != 0 && !TryPairLayer(type, out _, out _);
        if (raw && complete)
        {
            var layer = this.retentionHeld[start];
            var past = this.PastKey(type, layer, part, signature);
            into.Add(new(type, this.LayerStep(layer.Step, part), past) { Kept = kept, Loan = this.ownLoans > 0, Let = this.ownLet });
        }

        var declared = raw || !complete ? default : this.DeclaredRun(signature, type, run, []);
        for (var i = start; !raw && complete && i < run.End; i++)
        {
            var entry = this.retentionHeld[i];
            if (this.ByValue(type, entry) && entry.Part is { } inner)
            {
                var loan = entry.Step == HoldStep.Loan ? 1 : 0; // A Loan's Type argument, walked by value until G416 U3a (ByValue).
                this.ownLoans += loan;
                complete = this.OwnParts(new(inner, entry.Written, entry.Holder, -1, part.Through, this.DeclaredPart(signature, declared, run, i)), cases, into);
                this.ownLoans -= loan;
            }
            else if (entry.Step != HoldStep.Loan || entry.Part is null)
            {
                into.Add(new(null, entry.Step, this.PastKey(type, entry, part, signature)) { Kept = kept, Loan = this.ownLoans > 0, Let = this.ownLet });
            }
        }

        this.retentionHeld.RemoveRange(start, this.retentionHeld.Count - start);
        return complete;
    }

    // SPEC 5.7 (C-189): the key past `entry`, a Holdings entry of a value of `type` at `at` read with the declared counterpart
    // `declared`: the one rule of Select's past step and OwnParts' (a raw layer's and any other part's). The erased receiver's mark
    // (PlaceKey.ErasedPart) rides its borrow once: it passes only from a key with no dereference, the receiver root.
    private PlaceKey PastKey(BoundType type, in Hold entry, in PlaceKey at, BoundType? declared)
        => new(entry.Part, entry.Written, entry.Holder, -1, this.PastThrough(type, entry, at), this.SignaturePast(declared, type, entry), at.Through is null ? at.ErasedPart : null);

    // SPEC 5.7 Reading a Field (C-189): the path's last dereferenced layer past a value of `prefix`, whose Holdings entry is `entry`. A
    // `during self` layer (Holdings steps it Own with Raw: DeclaredStep's `self`, review B5) is read with the path's Origin (ReplaceHolder,
    // as ReadHolder reads it; through a U2 path the path stays U2); any other value that dereferences (Dereferenced, PathOrigin's one
    // rule) is the new last layer; past any other (an owning handle's payload, a collection's element) the path's stays.
    private BoundType? PastThrough(BoundType prefix, in Hold entry, in PlaceKey at)
    {
        if (entry.Step != HoldStep.Own || (entry.Flags & HoldFlags.Raw) == 0)
        {
            return this.Dereferenced(prefix) is null ? at.Through : prefix;
        }

        var path = this.PathAt(at);
        return path.Dereferences is null ? at.Through : this.ReplaceHolder(prefix, prefix, path.Origin);
    }

    // SPEC 5.7 (C-189): a key's path dereference, PathOrigin's values: none at a root, else what its last dereferenced layer gives.
    private RawPath PathAt(in PlaceKey at) => at.Through is { } layer && this.Dereferenced(layer) is { } reached ? reached : new(false, null);

    // SPEC 5.7 Writing a Field (C-189): a raw layer's step at its Place, from its Holdings step `declared` (DeclaredStep under its holding
    // instance; Own exactly for a `during self` layer, review B5): through a path that dereferences, a `during self` layer has the step of the
    // Origin reading it gives (StepOf, BU-24's cap-free kind: past a `ref` it is Exclusive, an over-approximation of write authority, review
    // N12); through none it stays Own; through a U2 path Unsupported, which no reader takes for a stated Origin.
    private HoldStep LayerStep(HoldStep declared, in PlaceKey at)
        => declared != HoldStep.Own ? declared : this.PathAt(at) switch
        {
            { Dereferences: true, Origin: var origin } => StepOf(origin),
            { Dereferences: false } => declared,
            _ => HoldStep.Unsupported,
        };
}
