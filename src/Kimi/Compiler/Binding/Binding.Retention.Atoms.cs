// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Call retention, atoms (SPEC 15.6.4 steps 1-4; contract in TyCtxt.Retention.cs): each input's and the result's Origin atoms and
// carriers (RetentionInput, RetentionWalk), a Closure contract's call receiver input (ClosureReceiver) and every Closure part read as
// its body sees it (ClosureEnvironment; DECISIONS R4-M148), the borrow a Type refers through (BorrowReferent) and the Closure whose
// call receiver a borrow is (ReceiverClosure); Binding.Retention.cs reads them into premises, Binding.Retention.Rows.cs into rows.
public sealed partial class Binding
{
    // SPEC 15.6.4 (DECISIONS R4-M116, BU-40, BU-66): the raw sources of the contract and of each erased signature being walked, each input
    // once, in walk order: a raw argument (RetentionInput: null, its own value) and an input whose Type holds a raw layer stating no
    // Origin as it is read by value without passing a shared layer or a borrow (RawSource; a layer stating one is a stated layer only, G147
    // rulings 39 and 44; past a borrow a raw layer is no borrow and retains nothing, SPEC 15.6.4), with what the hold walk keeps of it
    // there (DECISIONS BU-66, A2): Value (a Tuple element, a Field, a Type argument), the input's sources joined; reused.
    private readonly List<(int Input, RetentionKind? Kind)> retentionRawSources = new();

    // The stored parts that the instantiated view forms, as their declarations' instances state them, and the depth of the walk over them
    // (StoredForms), per computation.
    private readonly List<BoundType> retentionStoredParts = new();
    private int retentionStoredDepth;

    // SPEC 15.8.2, 7.7.3 (DECISIONS R4-M148, Z4-M): a Closure contract's input 0, its call receiver: `R/Env during ρ`, R the `receiver`
    // the callee's Type admits (its one reader, TyCtxt.Retains, passes TyCtxt.ClosureReceiverIn of it: a view's case Type its case's),
    // Env the callee's Closure Type, whose environment the walk reads as the body sees it (TyCtxt.ClosureEnvironment), and ρ its receiver
    // atom (ClosureValueSlot); Env by value under `owner/Self`. The body is checked once, against the strongest receiver
    // (BoundClosure.Receiver), which the MIR body's receiver local has over the definition's environment, without ρ (MirBuilder).
    internal BoundType ClosureReceiver(FunctionKoto closure, SemanticsKind receiver, BoundType callee)
        => receiver == SemanticsKind.Owner ? callee : this.types.Reference(receiver, callee, this.OriginAtom(closure, OriginKind.Projection, ClosureValueSlot));

    // A callable Type, which stores nothing (SPEC 15.2.3): no position below it is storage a call writes (RetentionParts, the hold walk).
    private static bool IsCallable(BoundType type) => type.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem;

    // A shared borrow or shared handle (ref, objref, rc, arc, a Slice): past it a call reaches storage for reads only (SPEC 5.2.1).
    private static bool SharedLayer(BoundType type)
        => type.Kind == BoundTypeKind.Slice ||
            (type.Kind == BoundTypeKind.Semantics && type.Semantics is SemanticsKind.Ref or SemanticsKind.ObjRef or SemanticsKind.Rc or SemanticsKind.Arc);

    // SPEC 15.8.2 (DECISIONS R4-M148; PLAN G941): the Closure literal whose call receiver a borrow is, given the borrow's outer Origin
    // (BorrowReferent's) and the Type past it (its referent, or a key's Type past it): the outer Origin is the literal's receiver atom ρ
    // (ClosureReceiver's, at ClosureValueSlot) and the Type is that literal's Closure (its symbol declares the literal); null for any other.
    // The one test of a receiver: RetentionInput, RootWalk and OwnLayers read it.
    private static FunctionKoto? ReceiverClosure(BoundOrigin? outer, BoundType? closure)
        => outer is { Kind: OriginKind.Projection, Slot: ClosureValueSlot, Binder: FunctionKoto receiver } &&
            ReferenceEquals(closure?.Symbol?.Declaration, receiver) ? receiver : null;

    // SPEC 15.6.4 (O-838 (A)), 15.3.5 (T3, design 3.2): whether a position of an erased signature's result lies below an exclusive layer
    // (`below`: one crossed at or above it) reached through no shared layer and outside a callable (the result walk's HiddenWritable,
    // which AddErasedSignature starts true): what stands there may be the lending input's storage (RetentionAtom.Lent, LendRelations).
    private static bool Lends(in RetentionAtom at, bool below) => below && at.HiddenWritable && at.Input == CallRetention.ResultOutput;

    // BU-225's one predicate at a layer (PLAN G963): whether a walk that meets `type` through no shared layer and outside a callable meets
    // what lies past it so: past a pair layer only where its binder admits an exclusive Semantics (IsInvariantLayer, BU-3); past no
    // callable Type, shared layer (SharedLayer) or raw layer whose step at its position (`step`) is Shared. The atom walk narrows
    // RetentionAtom.HiddenWritable by it (RetentionWalk, RetentionParts), and a handed callable's write test descends by it
    // (WriteWalk: HandedTypes), so the storage a writer reaches is decided by one rule.
    private bool HiddenWritableBelow(BoundType type, HoldStep step)
        => TryPairLayer(type, out _, out _) ? IsInvariantLayer(type, this, null, default)
            : !IsCallable(type) && !SharedLayer(type) && step != HoldStep.Shared;

    // BU-1's fresh value at a layer (PLAN G993, G935): a value a call stores anew brings its whole Type, so what lies past one of its entries
    // is new too past a part held by value (ByValue), an own step (an owning handle's payload, rc and arc included: a fresh handle brings
    // a new payload; an object's; a collection's elements) and a raw layer's pointee where FreshPast passes the layer (a fresh pointer
    // stating no Origin or `self` may address storage the call allocates); never past a borrow, whose referent is no storage
    // the call makes (none is valid during the borrow's Origin), a raw layer stating a borrow's Origin, a callable, or an erased or
    // abstract part. WriteWalk reads it for "writes a value of T"; HiddenWritableBelow is "writes what T hides".
    private bool FreshBelow(BoundType type, in Hold entry)
        => this.FreshPast(type, entry.Step) && (this.ByValue(type, entry) || entry.Step == HoldStep.Own || (entry.Flags & HoldFlags.Raw) != 0);

    // The layer half of FreshBelow, which the atom walk reads too (RetentionWalk, RetentionParts: an occurrence below a written invariant
    // position is writable past a layer only where a fresh value passes it, BU-1 narrowed by PLAN G993): no callable, no borrow, and no
    // raw layer but at the steps Own (`self`) and Address (no Origin) (`step`, the layer's at its position): a layer stating a borrow's
    // Origin addresses only storage that Origin covers (SPEC 5.7), which is no part of a value the call stores anew.
    private bool FreshPast(BoundType type, HoldStep step)
        => !IsCallable(type) && this.BorrowReferent(type, out _, out _) is null &&
            (!type.IsPointer || step is HoldStep.Own or HoldStep.Address);

    // A borrow of storage a value of the Type refers to, with its outer Origin and referent: a ref, uniq, objref or objuniq layer; a
    // pair layer whose binder admits only those, a borrow in each admitted case, its slot the outer Origin (SPEC 8.1.2) and exclusive when
    // an exclusive borrow is admitted (DECISIONS BU-3); a Slice, a shared borrow of its elements (SPEC 4.8.1); a UniqSlice, an exclusive
    // one, its `source` the outer Origin (SPEC 4.8.2).
    private BoundType? BorrowReferent(BoundType type, out BoundOrigin? outer, out bool exclusive)
    {
        (outer, exclusive) = (type.Origin, IsExclusive(type.Semantics));
        if (type is { Kind: BoundTypeKind.Semantics, Components: [var referent] } && IsBorrow(type.Semantics))
        {
            return referent;
        }

        if (this.LayerAdmitted(type) is not SemanticsMask.None and var admitted && (admitted & ~SemanticsMask.Borrow) == 0 &&
            TryPairLayer(type, out _, out var target))
        {
            (outer, exclusive) = (this.OuterOrigin(type), (admitted & (SemanticsMask.Uniq | SemanticsMask.ObjUniq)) != 0);
            return target;
        }

        if (type is { Kind: BoundTypeKind.Slice, Components: [var elements] })
        {
            return elements;
        }

        if (type is { Symbol.LibraryDeclaration: KimiDeclarationId.UniqSlice, Components: [var exclusiveElements], OriginArguments: [var source] })
        {
            (outer, exclusive) = (source, true);
            return exclusiveElements;
        }

        return null;
    }

    // An input's atoms: a borrowed input (BorrowReferent) gives Value through its outer Origin and Content through its referent (SPEC
    // 15.6.4 step 4), which an exclusive one lets the call write, its referent invariant there (SPEC 15.3.5), and a shared one's lies
    // past a shared layer (SPEC 5.7, 8.11.4 rule 1); a Closure's borrowed call receiver, the input whose outer Origin is its receiver atom
    // ρ, has its environment bindings as Fields of the referent, each written as SPEC 7.7.2 lets the call (SPEC 15.8.2, DECISIONS R4-M148,
    // D1): a `var` binding where the receiver is exclusive, what an exclusive layer in any binding refers to, a `let` binding itself never
    // ("no Closure body can replace its environment"; a by-value receiver writes no binding, as any by-value input). A raw input is
    // retained as a borrowed one, its pointee as the referent (SPEC 15.6.4, DECISIONS R4-M116): its walk is RetentionParts' at its own
    // layer; its own layer's Origin is an atom of no kind, which places it among the premises as a borrow's outer Origin is but gives no
    // row (R-B3: its own value decides), and its own value is retained by its Type (RetentionRows, over retentionRawSources, as the value
    // of any input whose walk meets a raw layer it holds by value).
    private void RetentionInput(BoundType input, int index, BoundType? declared)
    {
        var sources = this.retentionRawSources.Count;
        if (this.BorrowReferent(input, out var outer, out var exclusive) is { } referent)
        {
            this.AddRetentionAtom(new(index, RetentionKind.Value, Writable: false, outer, null, null, Signature: declared), callable: false);
            var written = Below(declared, declared is null ? null : this.BorrowReferent(declared, out _, out _));
            var content = new RetentionAtom(index, RetentionKind.Content, exclusive, null, null, outer, Shared: !exclusive, written, HiddenWritable: exclusive);
            var captured = content with { Signature = Below(written, null) };
            var variance = exclusive ? OriginVariance.Invariant : OriginVariance.Covariant;
            if (ReceiverClosure(outer, referent) is { } receiver)
            {
                var (captures, environment) = (BoundClosure.Of(receiver)!.Captures, this.ClosureEnvironment(referent));
                for (var i = 0; i < environment.Components.Count; i++)
                {
                    var field = captures[i].Environment.MutableCapture ? variance : OriginVariance.Covariant;
                    this.RetentionWalk(this.RetentionType(environment.Components[i]), captured, field, callable: false);
                }
            }
            else
            {
                this.RetentionWalk(referent, content, variance, callable: false);
            }
        }
        else if (input is { IsPointer: true })
        {
            this.retentionRawSources.Add((index, null));
            this.AddRetentionAtom(new(index, Kind: null, Writable: false, input.Origin, null, null), callable: false);
            var content = new RetentionAtom(index, RetentionKind.Content, Writable: true, null, null, null, Signature: declared, HiddenWritable: true);
            this.RetentionParts(input, content, OriginVariance.Covariant, callable: false);
        }
        else
        {
            var value = new RetentionAtom(index, RetentionKind.Value, Writable: true, null, null, null, Signature: declared, HiddenWritable: true);
            this.RetentionWalk(input, value, OriginVariance.Covariant, callable: false);
        }

        var list = this.retentionRawSources;
        for (var i = sources + 1; i < list.Count; i++)
        {
            list[sources] = (index, list[sources].Kind | list[i].Kind); // The input once; its own layer (null) stays alone.
        }

        if (list.Count > sources + 1)
        {
            list.RemoveRange(sources + 1, list.Count - sources - 1);
        }
    }

    // The atoms and carriers of a Type at a position of `variance` within its input (OwnedOrigins and the outer Origin, SPEC 15.2.3): a pair
    // layer's slot and target; a Type parameter or a pair's target as a carrier; the Origin, Origin arguments and components of any other,
    // so a projection or a dependent Semantics term is its parts and joins its base. An occurrence is writable storage of its input when
    // the walk has reached an invariant position through storage the call may write (`at.Writable`: an exclusive referent, or a value the
    // call may write, whose nominal Type may hide an exclusive layer) at or above it: a value stored there brings its whole Type, so every
    // occurrence below that position is in it, past any layer a fresh value passes (FreshPast: no callable, no borrow, no raw layer stating
    // a borrow's Origin; SPEC 15.6.4, 5.7, DECISIONS BU-1 as PLAN G993 narrows it). Before such a position, the walk reaches no writable
    // storage past a shared layer (`at.Shared`), nor past a pair layer whose binder admits no exclusive Semantics (an exclusive borrow
    // layer, uniq, objuniq, or a pair layer admitting one, is walked by value in every case, DECISIONS BU-3). Which of an input's
    // occurrences retain its own value, and where, is the storage walk's and the sources' (Binding.Retention.Storage.cs, .Sources.cs;
    // DECISIONS R4-M154). What a raw layer retains is the hold walk's (Binding.Retention.Rows.cs), which starts at the positions of the
    // storage walk (DECISIONS BU-52), not here. A callable Type stores nothing, and its per-call Origins belong to no value of it (SPEC
    // 15.2.3). What a position adds depends on its Type, `at`, `variance` and `callable` alone (the raw inputs are fixed for the contract
    // or erased signature), and a second visit adds the same atoms
    // again, so each position is walked once (retentionPositions): the walk is linear in the distinct positions, not in the paths to them
    // through the interned Types (V16; DECISIONS BU-55).
    private void RetentionWalk(BoundType type, RetentionAtom at, OriginVariance variance, bool callable)
    {
        if (!this.retentionPositions.Add((type, at, variance, callable)))
        {
            return;
        }

        var here = at with { Writable = at.Writable && variance == OriginVariance.Invariant };
        if (TryPairLayer(type, out _, out var target))
        {
            var exclusive = IsInvariantLayer(type, this, null, default);
            var slot = this.OuterOrigin(type);
            this.AddRetentionAtom(here with { Origin = slot }, callable);
            var inner = ComposeVariance(variance, exclusive ? OriginVariance.Invariant : OriginVariance.Covariant);
            var written = this.SignaturePast(at.Signature, type, default);
            var below = at with
            {
                Writable = (here.Writable && this.FreshPast(type, default)) || (at.Writable && exclusive), Carried = at.Carried || here.Writable, Layer = slot ?? at.Layer, Signature = written,
                HiddenWritable = at.HiddenWritable && this.HiddenWritableBelow(type, default),
            };
            below = below with { Lent = Lends(below, at.Lent || exclusive) };
            this.RetentionWalk(target, below, inner, callable);
            return;
        }

        if (type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection)
        {
            this.retentionAtoms.Add(here with { Carrier = type, Signature = null, Own = Hides(here.Signature), Carried = here.Carried && this.StatesOrigins(type) });
        }

        if (at is { Input: >= 0, Layer: not null } && !callable && type.IsAbstractType)
        {
            this.AbstractOccurrence(type, at, variance);
        }

        this.AddRetentionAtom(here with { Origin = type.Origin }, callable);
        for (var i = 0; i < type.OriginArguments.Count; i++)
        {
            var position = ComposeVariance(variance, this.OriginArgumentVariance(type, i, this));
            this.AddRetentionAtom(at with { Origin = type.OriginArguments[i], Writable = at.Writable && position == OriginVariance.Invariant }, callable);
        }

        this.RetentionParts(type, at, variance, callable);
    }

    // An abstract part of an input behind a borrow, at a position of `variance` (RetentionWalk, StoredOccurrences): one that the view
    // identifies with a constructed Type is walked as that Type is where it is written (SPEC 8.2.3: one Type, so one walk); any other is an
    // occurrence of its owned atom (StatesOrigins).
    private void AbstractOccurrence(BoundType type, RetentionAtom at, OriginVariance variance)
    {
        if (this.InView(type, this.retentionViews.Instantiated) is { IsAbstractType: false } form)
        {
            this.RetentionWalk(form, at, variance, callable: false);
        }
        else if (this.StatesOrigins(type))
        {
            this.AddRetentionAtom(at with { Origin = this.OwnedOrigin(type), Writable = at.Writable && variance == OriginVariance.Invariant }, callable: false);
        }
    }

    // SPEC 15.6.4, 15.2.3 (PLAN G2411): whether an abstract Type, a projection included, stands for the OwnedOrigins of what it may be. It is
    // then an occurrence of its owned atom (OwnedOrigin), the one node that the premises relate (a Constraint, a Type's well-formedness, a
    // clause), beside its carrier, which names its value: behind a borrow, written by the input's Type (RetentionWalk) or by a Field alone
    // (StoredOccurrences), by the walk's atom (AbstractOccurrence); held by value, by the input's source there (Source). It is none inside a callable's signature, whose
    // Types store nothing, and where the scope that wrote it (retentionWriter) leaves it no Origin: the form an identity gives it names none
    // (SPEC 8.2.3), or it conforms to a closed Contract, whose Types state none (SPEC 8.7.4, 8.7.5).
    private bool StatesOrigins(BoundType type)
        => type.IsAbstractType && this.InView(type, this.retentionViews.Instantiated) is var form && (form.CarriesAnyOrigin || form.HasAbstractPart) &&
            !this.IsReadType(form, this.retentionWriter!, QuerySite.Nested);

    // The walk below a Type's own layer at a position of `variance` (RetentionWalk): its components, writable and shared as RetentionWalk
    // states; a Closure's components are its environment as its body sees it (TyCtxt.ClosureEnvironment, DECISIONS R4-M148; one that does
    // not substitute is the contract's Limit), never past a raw layer outside a callable (its step here is Address: no Origin a raw layer
    // states is a borrow's). A raw input's walk starts here, past its own layer's atom (RetentionInput). A raw layer of an input not past a
    // shared layer is classified by RawSource (a raw source, retentionRawSources, or a layer stating an Origin as it is read; SPEC 15.6.4
    // at the raw source, DECISIONS BU-66; a call writes through none past one, 5.2.1), and so is one a struct or enum there holds as a part
    // of its value (StoredLayers).
    private void RetentionParts(BoundType type, RetentionAtom at, OriginVariance variance, bool callable)
    {
        at = type.Kind == BoundTypeKind.Closure ? at with { Signature = Below(at.Signature, null) } : at;
        type = type.Kind == BoundTypeKind.Closure ? this.ClosureEnvironment(type) : type;
        var writable = at.Writable && variance == OriginVariance.Invariant;
        var borrow = this.BorrowReferent(type, out var outer, out var exclusive) is not null;
        var layer = borrow ? outer ?? at.Layer : at.Layer;
        var inside = callable || IsCallable(type);
        var shared = SharedLayer(type);
        if (type is { IsPointer: true } && !inside)
        {
            if (at.Input >= 0)
            {
                this.RawSource(type, at);
            }

            return; // A raw layer: no borrow, so its pointee gives no atom, carrier or raw source (SPEC 15.6.4).
        }

        var past = at.Shared || shared;
        var below = at with
        {
            Layer = layer, Writable = !inside && ((at.Writable && !shared) || (writable && this.FreshPast(type, default))), Carried = !inside && (at.Carried || writable), Shared = past,
            HiddenWritable = at.HiddenWritable && !callable && !at.Shared && this.HiddenWritableBelow(type, default),
        };
        below = below with { Lent = Lends(below, at.Lent || (borrow && exclusive)) };
        for (var i = 0; i < type.Components.Count; i++)
        {
            var component = below with { Signature = Below(at.Signature, this.DeclaredComponent(at.Signature, type, i)) };
            this.RetentionWalk(this.RetentionType(type.Components[i]), component, ComposeVariance(variance, ComponentVariance(type, i, this, null, default)), inside);
        }

        if (!inside && (!past || (below.Layer is null && type.HasAbstractPart)) && at.Input >= 0 && (AdtDef.IsStruct(type) || AdtDef.IsEnum(type)))
        {
            this.StoredLayers(type, null, null, below);
        }

        if (!inside && type.HasAbstractPart && (AdtDef.IsStruct(type) || AdtDef.IsEnum(type)) && GivesForms(this.retentionViews.Instantiated))
        {
            this.StoredForms(type, below with { Signature = Below(at.Signature, null) }, variance);
        }
    }

    // SPEC 15.2.3, 8.2.3 (PLAN G2447): the Origins that a value's stored parts name only in the form the view gives them: no Origin or Type
    // argument of the value's Type shows them, as it shows those of a part that is written out. Each is an occurrence of the input or the result
    // at the holder's own position (a Field or payload lies at the value's address), and each part so formed is kept for its atom
    // (retentionStoredParts), which AddFormPremises relates to the form. A part past StorageBound is the computation's subject.
    private void StoredForms(BoundType type, in RetentionAtom at, OriginVariance variance)
    {
        if (this.retentionStoredDepth == StorageBound)
        {
            this.retentionPast.Add((type, this.retentionViews.Instantiated.Cases));
            return;
        }

        this.retentionStoredDepth++;
        var start = this.retentionHeld.Count;
        this.StoredHoldings(type, null, this.retentionHeld);
        for (var i = start; i < this.retentionHeld.Count; i++)
        {
            if (this.retentionHeld[i] is { Step: not HoldStep.Loan, Part: { HasAbstractPart: true } part })
            {
                var form = this.InView(part, this.retentionViews.Instantiated);
                if (!ReferenceEquals(form, part))
                {
                    this.retentionStoredParts.Add(part);
                }

                this.RetentionWalk(form, at, variance, callable: false);
            }
        }

        this.retentionHeld.RemoveRange(start, this.retentionHeld.Count - start);
        this.retentionStoredDepth--;
    }

    // A raw layer input `at.Input` holds at a position past no shared layer, the one classification every reader of the raw sources reads
    // (G147 rulings 39 and 44). A layer stating an Origin as it is read there (ReadOrigin) retains as the borrow that Origin belongs to
    // would (SPEC 15.6.4, 5.7), which the walk's atoms name: it is never a raw source. A layer stating none is one of the input's raw
    // sources, held by its own value, where the input holds the position by value (SPEC 15.6.4 at the raw source, DECISIONS BU-66); past a
    // borrow it is none, since a raw layer is no borrow and retains nothing there.
    private void RawSource(BoundType layer, in RetentionAtom at)
    {
        if (!at.Shared && at.Kind == RetentionKind.Value && this.ReadOrigin(layer, at) is null)
        {
            this.retentionRawSources.Add((at.Input, RetentionKind.Value));
        }
    }

    // The layers that a struct or enum holds as parts of its value, an rc or arc payload's included (HeldByValue), where its Type's walk does
    // not show them. An abstract part behind a borrow layer is an occurrence of its owned atom, as behind a written one (StoredOccurrences;
    // PLAN G2411). A raw layer held through no shared layer (SPEC 15.6.4: "a Tuple element, an Option payload, a Field or a
    // Type argument included, is retained as a raw pointer argument is"; D-933), by the one by-value criterion the storage walk reads for
    // the same phrase (ByValue: its Fields, Case payloads and base, the Tuples and fixed arrays within them, an owning handle's payload, a
    // collection's elements; never past an rc or arc payload, a shared layer, SPEC 15.6, as the atom walk stops at SharedLayer), is
    // classified as its components' are (RawSource). Each Type once per position (retentionStored, which also ends a recursive Type's walk,
    // e.g. `Tree { kids: Array<Tree> }`, so the walk is linear in the distinct parts). The Origins of the layers are the instance's Origin
    // arguments, which the walk's atoms name already; at Binding's Limit the contract is the Limit, as the hold walk's.
    private void StoredLayers(BoundType type, BoundType? written, BoundType? holder, in RetentionAtom at)
    {
        if (!this.retentionStored.Add((type, at)))
        {
            return;
        }

        var run = this.HeldRun(type, written, holder, this.retentionViews.Instantiated, out var complete);
        this.retentionLimit |= !complete;
        for (var i = run.Start; i < run.End; i++)
        {
            if (this.retentionHeld[i] is { Part: { } part } entry && (this.ByValue(type, entry) || (part.HasAbstractPart && this.HeldByValue(type, entry))))
            {
                var held = at with { Shared = at.Shared || (entry.Flags & HoldFlags.ReadOnly) != 0 };
                if (part is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Raw })
                {
                    this.RawSource(part, held);
                }
                else
                {
                    if (this.BorrowReferent(part, out _, out _) is { } referent || TryPairLayer(part, out _, out referent))
                    {
                        this.StoredOccurrences(referent, at with { Writable = false, Layer = this.OuterOrigin(part), Shared = true, Signature = null, HiddenWritable = false });
                    }

                    this.StoredLayers(part, entry.Written, entry.Holder, held);
                }
            }
        }

        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
    }

    // The abstract parts (AbstractOccurrence) of what a borrow layer that a Field alone writes refers to (StoredLayers), no other atom: an
    // Origin written there is the instance's argument, which the walk's atoms name already, or one that the declaration fixes (PLAN G2438).
    private void StoredOccurrences(BoundType type, in RetentionAtom at)
    {
        type = type.Kind == BoundTypeKind.Closure ? this.ClosureEnvironment(type) : type;
        if (!type.HasAbstractPart || type.IsPointer || IsCallable(type) || !this.retentionStored.Add((type, at)))
        {
            return;
        }

        if (TryPairLayer(type, out _, out var target))
        {
            this.StoredOccurrences(target, at);
            return;
        }

        if (type.IsAbstractType)
        {
            this.AbstractOccurrence(type, at, OriginVariance.Covariant);
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.StoredOccurrences(this.RetentionType(type.Components[i]), at);
        }
    }

    // SPEC 5.7 ("Reading a Field"): the Origin a raw layer of an input states as it is read at its position: a `during self` layer
    // (HoldsHolder: for a raw layer, the layer itself) the holder's, which past a dereference is the Origin of the nearest borrow above it
    // (`at.Layer`) and by value none; any other layer its own Origin, none for a raw layer (SPEC 5.7: it states no Origin, whoever
    // writes it).
    private BoundOrigin? ReadOrigin(BoundType layer, in RetentionAtom at)
        => this.HoldsHolder(layer) ? (at.Kind == RetentionKind.Value ? null : at.Layer) : layer.Origin;

    // A Closure part of a contract input as its body sees it (TyCtxt.ClosureEnvironment, DECISIONS R4-M148): its environment, read at every
    // Closure part, the call receiver's (RetentionInput) and a nested one's (RetentionParts); one that does not substitute is the
    // contract's Limit.
    private BoundType ClosureEnvironment(BoundType closure)
    {
        var environment = this.types.ClosureEnvironment(closure);
        this.retentionLimit |= environment is null;
        return environment is null ? closure : this.InView(environment, this.retentionViews.Instantiated); // A Type enters the walk here, its bindings with it.
    }

    // An Origin occurrence; a Function Type's per-call Origin, bound by its own syntax, belongs to no value of it (SPEC 15.3.4).
    private void AddRetentionAtom(RetentionAtom atom, bool callable)
    {
        if (atom.Origin is { } origin && !(callable && origin is { Kind: OriginKind.Input, Binder: FunctionTypeKoto }))
        {
            this.retentionAtoms.Add(atom with { Signature = null, Own = Hides(atom.Signature) }); // A position's declared counterpart is no part of its atom.
        }
    }

    // An Origin atom or a carrier of an input or of the result (CallRetention.ResultOutput): the kind it gives the input (none for a raw input's own
    // layer's Origin, RetentionInput), whether it is writable storage of the input (RetentionWalk), the Origin of the nearest borrow,
    // Slice or pair layer above it, which an abstract part's Origins outlive (SPEC 15.6.1), and whether it lies past a shared layer (Shared);
    // while the walk carries it, the walked signature's declared Type at its position (Signature, as StorageAt's; DECISIONS BU-113; no atom keeps it),
    // and whether the walk met it through no shared layer and outside a callable (HiddenWritable, PLAN G963, BU-225: narrowed at each
    // layer by HiddenWritableBelow, false past a shared borrow or handle, a raw layer stepping Shared or a pair layer admitting no
    // exclusive case, and inside a callable Type; the condition on which the storage walk enters a state, StorageAt.HiddenWritable), which
    // says for a carrier that what its instances hide is written (for an erased signature's result: lent). `Own`: it lies in the binding of
    // an abstract Type of the callee's own declaration (Hides), set on a kept atom; JoinLent's test, for an erased callee with a declaration.
    // `Lent`: an erased signature's result atom below an exclusive layer reached through no shared layer (Lends; LendRelations). `Carried`: it
    // lies below a writable position of an input, past any layer but a raw one, so a value written there brings it (Gives).
    private readonly record struct RetentionAtom(
        int Input, RetentionKind? Kind, bool Writable, BoundOrigin? Origin, BoundType? Carrier, BoundOrigin? Layer, bool Shared = false,
        BoundType? Signature = null, bool HiddenWritable = false, bool Own = false, bool Lent = false, bool Carried = false)
    {
        // What an erased callable may give (PLAN G2641, G2692): its result, what it writes, and what a value written there carries past every
        // layer; not an abstract part so carried by a handed one's slot, whose node is also that of the Type's storage, which no call of it writes.
        internal bool Gives(OriginPremiseRule rule)
            => this.Input == CallRetention.ResultOutput || this.Writable || (this.Carried && (this.Carrier is null || rule == OriginPremiseRule.Input));
    }
}
