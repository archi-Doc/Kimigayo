// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Place Origins (SPEC 13.5.6, 15.6.3, 15.6.5, 15.8.2; DECISIONS BU-27): the Origin of a Borrow of the Place an expression designates
// (PlaceOrigin), of a slot that stores a reference (SlotOrigin), of an adaptation's Borrow of an operand in the case judged
// (BorrowOrigin), of a borrow prepared from a source (PreparedOrigin), of a Borrow of the referent of a stored reference, 10.2's one
// shared reference through layers among them (ReferentOrigin, PathReborrowOrigin), and of the Place a follow selects (FollowOrigin),
// through the one containment walk over a path's steps
// (ContainedOrigin, MeetLayers) and a root's containment (EnvironmentContainment); the binder and Projection slot naming a Place's own
// atom (PlaceOriginSource, PlaceOriginBinder, PlaceOriginSlot, SymbolOriginSlot, CandidateOriginBinder), that atom (PlaceAtom) and the
// reserved Projection slots (EnvironmentSlot, ClosureValueSlot, HelperSlot, ReceiverSlot, ClosureTemporarySlot,
// PreparedPositionSlot); and the static Field that anchors a Place (AnchoringStatic).
// - Inputs: the bound syntax and its path steps (NextPathStep), the recorded adaptations and pair-layer facts, the helper borrow
//   (HelperOrigin), the indexer calls and what the Borrow needs of its Place (PlaceUse), which selects one (ElementOrigin).
// - Outputs: Origins interned through OriginAtom and Meet, which adaptations, written Borrows, Subjects, in-place reads and the Origin
//   rows read.
// - Invariants: a Borrow reached through safe borrow layers is named by the meet of their Origins, from its last dereference outward up
//   to and including the first shared layer, every one when none is shared, and then also the containment of the root they are stored
//   in, a Closure's receiver Origin ρ for an environment binding (SPEC 15.6.3, 15.8.2; EnvironmentContainment): under O-1051 (B) the
//   meet is the candidate that every fixed reading of the Borrow's own region reads (15.6.4 step 3, 15.6.5); a reference read in
//   place is its referent; a binding's own Place is the atom of its binder and slot, one atom per Borrow of a local, parameter,
//   capture or static var's `storage` root (SPEC 15.6.5; PlaceAtom), and `static` where an immutable static anchors it (SPEC 11.8); a
//   raw dereference ends the walk.
// - Prohibitions: nothing here judges an Origin relation, selects an adaptation or reports a diagnostic; no other component meets the
//   layers of a Borrow's path or a root's containment (a nested bare entry's Type reads EnvironmentContainment, Binding.Captures), and
//   a Pattern position's layers (Binding.Patterns.Layers) meet through MeetLayer, this walk's step.
public sealed partial class Binding
{
    internal static Koto PlaceOriginSource(Koto source)
    {
        // Inline element projections share the owner's lifetime. Their Loans
        // retain separate place footprints for overlap checking. A raw Place's root `p[n]` is no part of `p` (SPEC 5.3).
        source = KotoHelper.UnwrapParentheses(source);
        while (source is MemberAccessKoto or IndexKoto && !IsRawRoot(source))
        {
            if (IsGetterResult(source) || IsMetadata(source))
            {
                break; // Its lifetime is the result temporary, not the receiver's storage.
            }

            source = KotoHelper.UnwrapParentheses(((BinaryKoto)source).Left);
            if (HirTables.TypeOf(source)?.Origin is not null)
            {
                break;
            }
        }

        return source;
    }

    // SPEC 7.7.2, 15.8.2: an environment binding is a Place of its closure, distinct from the closure's parameters, which share
    // the closure as binder; the i-th binding's Projection slot is -2 - i.
    internal static int EnvironmentSlot(int index) => -2 - index;

    // The Projection slot of a Closure's call receiver's Origin ρ, in its contract and body (SPEC 15.8.2; EnvironmentContainment); a
    // call on the literal substitutes it by the receiver acquisition's image (ReceiverImage). Never the literal's own temporary
    // (ClosureTemporarySlot).
    internal const int ClosureValueSlot = int.MinValue;

    // The Projection slot of the helper borrow, a Borrow of the whole destruction receiver (SPEC 16.3.1, Binding.HelperOrigin). Its binder
    // is always a destructor, never a value or a closure, so no reader of an environment or closure-value slot meets it.
    internal const int HelperSlot = int.MinValue + 1;

    // The slot of a constructor's or destructor's receiver `self` and so the Projection slot of its Place (SPEC 6.3.4, 16.3.1;
    // DECISIONS BU-23): no parameter index, so the receiver's Place is never a parameter's (Receiver). Its binder is always a
    // constructor or destructor, never a closure, and every reader of a closure's slots reads their role (RoleOf).
    internal const int ReceiverSlot = int.MinValue + 2;

    // The Projection slot of a Closure literal's own temporary value (SPEC 3.6, 15.6.5; DECISIONS BU-17's pattern: a reserved slot whose
    // one binder kind its role reads): a Place of the body that evaluates the literal, as any temporary (RoleOf), apart from ρ, so no
    // Closure's receiver rule reads it. Its binder is always the literal, which owns no other unsited atom at this slot (parameters 0
    // and up, EnvironmentSlot and the three slots above).
    internal const int ClosureTemporarySlot = int.MinValue + 3;

    // The Projection slot of a call's prepared input (CallPlan.Prepared; SPEC 3.6, 13.5.6; DECISIONS R9-M37), a temporary that a Borrow at
    // its position takes (an owner temporary at `ref/T`, `$tryWrite`'s acquisition): a Place of the body that evaluates the call, as any
    // temporary (RoleOf). Its binder is always a call, which owns no other unsited atom at this slot (its own temporary is slot 0,
    // SlotOrigin), and a call has one prepared position at most, so the slot is the whole key.
    internal const int PreparedPositionSlot = int.MinValue + 4;

    // The Projection slot that names a binding's own Place.
    internal static int SymbolOriginSlot(BindingSymbol symbol) => symbol.Kind == BindingSymbolKind.Capture ? EnvironmentSlot(symbol.Slot) : symbol.Slot;

    // A guard candidate and the selected body binding share their source declaration,
    // but never their storage lifetime. Reuse the name node as the candidate's identity.
    internal static Koto CandidateOriginBinder(BindingSymbol candidate) => ((SyntaxFormKoto)candidate.Declaration).Operands[0];

    // A Closure literal's own temporary is its ClosureTemporarySlot (SPEC 3.6; slot 0 would be its parameter 0, DECISIONS R4-M152); any
    // other temporary's slot is 0.
    internal static int PlaceOriginSlot(Koto source)
    {
        if (source is FunctionKoto { IsAnonymous: true })
        {
            return ClosureTemporarySlot;
        }

        return HirTables.Symbol(source) is { Kind: BindingSymbolKind.Local or BindingSymbolKind.Parameter or BindingSymbolKind.Storage or BindingSymbolKind.PatternCandidate or BindingSymbolKind.Capture } symbol
            ? SymbolOriginSlot(symbol) : 0;
    }

    internal Koto PlaceOriginBinder(Koto source) => this.PropertyCall(source, PropertyAccessorKind.Get) is { } getter ? getter
        : HirTables.Symbol(source) is { Kind: BindingSymbolKind.PatternCandidate } candidate
        ? CandidateOriginBinder(candidate)
        : HirTables.Symbol(source) is { Kind: BindingSymbolKind.Local or BindingSymbolKind.Parameter or BindingSymbolKind.Storage or BindingSymbolKind.Capture } symbol ? symbol.Declaration : source;

    // Whether every layer of a Type, if any, is an owning handle's, whose payload is an own step (SPEC 15.6.2).
    private static bool OwnsBelow(BoundType? type) => BelowLayer(type) is not { } below || (type!.HandleMode is not null && OwnsBelow(below));

    // Whether ReferentOrigin follows a Type's layers: a pair layer, or one safe borrow layer.
    private static bool FollowsLayer(BoundType? reference)
        => TryPairLayer(reference, out _, out _) || (reference is { Kind: BoundTypeKind.Semantics, Components.Count: 1 } && IsBorrow(reference.Semantics));

    // SPEC 15.6.5: the atom of a Borrow that dereferences nothing, named by its Place's binder and Projection slot (PlaceOriginBinder,
    // PlaceOriginSlot; a capture entry's, Binding.Captures). The one form of such an atom. A Borrow whose root binding `root` is a local,
    // a parameter (a constructor's or destructor's `self` among them), an environment binding or a static var's `storage` in its accessor
    // (SPEC 15.2.3) has its own finite Origin, so its root occurrence `at` is also its atom's identity (BorrowRoot), a capture entry's
    // being its literal; any other root names the Place's one atom (PLAN G922 tms, envr R1.1). An environment binding's Borrow reads as
    // its Closure's receiver Origin under a borrowed receiver (the receiver resolution, ResolveReceiver; DECISIONS R4-M133).
    private BoundOrigin PlaceAtom(Koto binder, int slot, BindingSymbol? root, Koto at)
    {
        var finite = root?.Kind is BindingSymbolKind.Local or BindingSymbolKind.Parameter or BindingSymbolKind.Capture ||
            (root?.Kind == BindingSymbolKind.Storage && Reassignable(root) && IsStatic(HirTables.Symbol(root.Declaration)));
        return this.OriginAtom(binder, OriginKind.Projection, slot, borrowRoot: finite ? at : null);
    }

    // SPEC 11.8, 15.6, 15.6.2: the static Field at the root of a Place's path, named or, in its own accessor, as `storage`, where own steps
    // alone lead from it to the Place (inline parts, elements and owning handles' payloads, over NextPathStep; a written follow of a handle
    // is FollowOrigin's, which asks for the handle's Place); null for any other root and past a reference, a raw pointer, a pair layer, a
    // user index's element or a value (no IsBarePlace: a call, a getter's result, a range selection, a sequence's metadata).
    private BindingSymbol? AnchoringStatic(Koto place)
    {
        for (var path = KotoHelper.UnwrapParentheses(place); this.IsBarePlace(path); path = KotoHelper.UnwrapParentheses(path))
        {
            var symbol = HirTables.Symbol(path) is { Kind: BindingSymbolKind.Storage } storage ? HirTables.Symbol(storage.Declaration) : HirTables.Symbol(path);
            if (IsStatic(symbol))
            {
                return symbol;
            }

            var own = this.NextPathStep(path, out path) is PathStep.Member or PathStep.InlinePart or PathStep.ArrayElement or PathStep.BorrowedElement;
            if (!own || !OwnsBelow(HirTables.TypeOf(path)))
            {
                return null;
            }
        }

        return null;
    }

    // The dependency of a borrow prepared from a source: through an implicitly followed pair layer it is the layer's own
    // (SPEC 13.5.5), as the adaptation recorded it; otherwise the source Place's.
    private BoundOrigin PreparedOrigin(Koto source, PlaceUse use)
        => KotoHelper.UnwrapParentheses(source) is var place && this.ImplicitPairAdmitted(place) is var admitted && admitted != SemanticsMask.None && HirTables.TypeOf(place) is { } pair
            ? this.PairOrigin(place, pair, admitted, use) : this.PlaceOrigin(source, use);

    // SPEC 15.6.3: a Reborrow of the referent of an exclusive reference stored at `place`, whose Origin is `origin`, is contained in that
    // reference and in the layers `place` is reached through (ContainedOrigin).
    private BoundOrigin? PathReborrowOrigin(Koto place, BoundOrigin? origin, PlaceUse use)
        => origin is null ? null : this.ContainedOrigin(place, new() { Use = use, Met = origin, Dereferenced = true });

    // SPEC 15.8.2, 15.6.3 (DECISIONS R4-M126 P2, P3): an environment binding is a Field of its Closure's call receiver's referent, so a
    // Place reached through a layer stored in it is also contained in the receiver, whose Origin is ρ, the Closure's reserved atom at
    // ClosureValueSlot; any other root has no containment.
    private BoundOrigin? EnvironmentContainment(BindingSymbol? root)
        => root is { Kind: BindingSymbolKind.Capture, Declaration: FunctionKoto closure }
            ? this.OriginAtom(closure, OriginKind.Projection, ClosureValueSlot) : null;

    // SPEC 13.5.5, 15.6.2, 15.6.3: the Origin of a Borrow of the Place that `layers` follows of `operand`, which stores `layer`, select:
    // a referent or payload keeps the dependencies of its reference or object borrow (ReferentOrigin); where nothing is dereferenced
    // (an obj, rc or arc handle's payload, an own step; an owner-admitting pair layer) the operand's own Place answers. Never null.
    private BoundOrigin FollowOrigin(Koto operand, BoundType? layer, PlaceUse use, int layers = 1) => this.ReferentOrigin(operand, layer, use, layers) ?? this.PlaceOrigin(operand, use);

    // SPEC 15.6.3, 13.5.5, 3.4.3, 10.2: a Borrow of the referent that `layers` safe borrow layers of `reference`, stored at `holder`, reach
    // (a follow, a Subject's Reborrow, a read in place or through several layers; 10.2's one shared reference through layers, as a
    // receiver's or a value call's callee's, SPEC 7.3.3, 7.7.3): those layers first (MeetLayers), then, unless one of them is shared, the
    // layers `holder` is reached through. A Type that is neither a safe borrow layer nor a pair layer (which MeetLayers meets by its
    // cases) keeps its own Origin; null when nothing on the path is dereferenced (pair layers admitting only owner select the Place
    // itself, SPEC 13.5.5, below a root), whose caller names the Place.
    private BoundOrigin? ReferentOrigin(Koto holder, BoundType? reference, PlaceUse use, int layers = 1)
    {
        if (!FollowsLayer(reference))
        {
            return reference?.Origin;
        }

        var walk = new ContainmentWalk { Use = use };
        return this.MeetLayers(reference, layers, ref walk) ? this.WalkOrigin(walk) : this.ContainedOrigin(holder, walk);
    }

    // SPEC 15.6.3, 4.7.1, 4.8.2, 14.8 (DECISIONS BU-27): `walk`, the layers dereferenced at `place` (none for a Place's own walk), met
    // with the Origins of the safe borrow layers `place`'s path dereferences, from its last step outward up to and including the first
    // shared one, over NextPathStep (MeetStep); null when no layer is dereferenced. One walk decides every fact of the layers it meets
    // (ContainmentWalk).
    private BoundOrigin? ContainedOrigin(Koto place, ContainmentWalk walk)
    {
        var path = KotoHelper.UnwrapParentheses(place);
        while (true)
        {
            var step = this.NextPathStep(path, out var next);
            next = KotoHelper.UnwrapParentheses(next);
            if (this.MeetStep(step, path, next, ref walk))
            {
                break;
            }

            path = next;
        }

        return this.WalkOrigin(walk);
    }

    private BoundOrigin? WalkOrigin(in ContainmentWalk walk) => this.MeetWith(walk.Met, walk.Unbounded);

    // One step of ContainedOrigin from `path` to `next`, met into `walk`; whether it ends the walk. A follow dereferences its operand's
    // outer layer, a member or a borrowed element every layer of its receiver's own Type (SPEC 3.4.3), a pair follow its slot by its
    // admitted cases (SPEC 13.5.5): on unless shared. A user index's element is the referent of its published result, an Array or
    // UniqSlice element of a reference to the receiver's Borrow, a Slice element of `ref{s.source}/E` (SPEC 4.7.1), a guard candidate
    // `ref{g}/T` (SPEC 14.8): each names its receiver or is shared, and ends it. An inline part goes on; a root, a special receiver
    // and a raw dereference end it, a root reached through a met layer met with its containment (EnvironmentContainment), or with its
    // own atom while an admitted case has dereferenced nothing (that case's Place is the root's).
    private bool MeetStep(PathStep step, Koto path, Koto next, ref ContainmentWalk walk)
    {
        switch (step)
        {
            case PathStep.Follow:
                return this.MeetLayers(HirTables.TypeOf(next), 1, ref walk);
            case PathStep.Member or PathStep.BorrowedElement:
                return this.MeetLayers(HirTables.TypeOf(next), int.MaxValue, ref walk);
            case PathStep.InlinePart:
                return false;
            case PathStep.PairFollow:
                return this.MeetPair(ref walk, HirTables.TypeOf(next), this.PairAdmitted(path));
            case PathStep.UserIndex:
                walk.Met = this.MeetWith(walk.Met, this.ElementOrigin(path, walk.Use));
                return true;
            case PathStep.ArrayElement:
                walk.Met = this.MeetWith(walk.Met, this.PlaceOrigin(next, walk.Use));
                return true;
            case PathStep.SliceElement:
                walk.Met = this.MeetWith(walk.Met, (this.CollectionBelowLayers(next, HirTables.TypeOf(next)) ?? HirTables.TypeOf(next))?.Origin);
                return true;
            case PathStep.Candidate:
                walk.Met = this.MeetWith(walk.Met, this.PlaceAtom(this.PlaceOriginBinder(path), PlaceOriginSlot(path), HirTables.Symbol(path), path));
                return true;
            case PathStep.Root when walk.Met is not null || walk.Unbounded is not null:
                walk.Met = this.MeetWith(walk.Met, walk.Dereferenced ? this.EnvironmentContainment(HirTables.Symbol(path)) : this.PlaceAtom(this.PlaceOriginBinder(path), PlaceOriginSlot(path), HirTables.Symbol(path), path));
                return true;
            case PathStep.Root or PathStep.Receiver or PathStep.RawFollow:
                return true;
            default:
                throw new UnreachableException();
        }
    }

    // SPEC 15.6.3, 3.4.3: the outer `count` safe borrow layers of a Type that one selection dereferences (a pair layer by its admitted
    // cases), met into `walk` from the innermost outward up to and including the first shared one (MeetOuter); whether a shared layer
    // ends the walk. SharedReferenceThroughLayers names a read through several layers by it. It recurses once per layer, at most the
    // Type's height H (DECISIONS BU-134) deep on the compile stack (BU-135): G144's depth rule for a Type walk.
    private bool MeetLayers(BoundType? type, int count, ref ContainmentWalk walk)
    {
        var pair = TryPairLayer(type, out _, out _);
        if (count == 0 || (!pair && !(type is { Kind: BoundTypeKind.Semantics, Components.Count: 1 } && IsBorrow(type.Semantics))))
        {
            return false;
        }

        if (this.MeetLayers(BelowLayer(type), count - 1, ref walk))
        {
            return true; // A shared layer below this one ended the walk.
        }

        if (pair)
        {
            return this.MeetPair(ref walk, type, this.LayerAdmitted(type!));
        }

        walk.Dereferenced = true;
        this.MeetOuter(ref walk, type!.Origin, null, false);
        return type.Semantics is SemanticsKind.Ref or SemanticsKind.ObjRef;
    }

    // SPEC 13.5.5, 15.6.1, 8.15.2: a followed pair layer met into the walk (MeetLayers' pair layers, MeetStep's pair follow) by its cases
    // under the walk's case assignment (PairCase.Cases, PathAuthority's rule); whether it is shared.
    private bool MeetPair(ref ContainmentWalk walk, BoundType? pair, SemanticsMask admitted)
    {
        admitted = !walk.Cases.IsEmpty && TryPairLayer(pair, out _, out _) ? PairCase.Cases(walk.Cases, pair!.Symbol!, admitted) : admitted;
        var slot = this.FollowedSlot(pair, admitted, out var shared, out var inPlace);
        walk.Dereferenced |= !inPlace;
        this.MeetOuter(ref walk, shared ? slot : null, shared ? null : slot, inPlace);
        return shared;
    }

    // SPEC 15.6.3, 15.6.1: one layer met into the walk, outside every layer met before it: `met`, an Origin it meets (a borrow layer's, a
    // restarting slot's), or `unbounded`, a slot that does not restart. Either bounds the slot the walk kept so far by well-formedness in
    // the cases where the layer exists, so it drops that slot unless the layer is a pair layer admitting owner (`ownerCase`, FollowedSlot's
    // inPlace): there the layer is absent and the kept slot still bounds the Borrow, so both are kept and the per-case judge reads each case.
    private void MeetOuter(ref ContainmentWalk walk, BoundOrigin? met, BoundOrigin? unbounded, bool ownerCase)
    {
        walk.Unbounded = met is null && unbounded is null ? walk.Unbounded : ownerCase ? this.MeetWith(walk.Unbounded, unbounded) : unbounded;
        walk.Met = this.MeetWith(walk.Met, met);
    }

    // SPEC 13.5.5, 15.6.1: a followed pair layer's one case split, which the walk (MeetPair) and a Place's own follow (PairSlot) read:
    // its slot, present in the borrow cases only; whether it restarts the dependency (`shared`: no owner or exclusive case); and whether
    // a case selects the operand Place itself (`inPlace`: owner admitted).
    private BoundOrigin? FollowedSlot(BoundType? pair, SemanticsMask admitted, out bool shared, out bool inPlace)
    {
        shared = (admitted & (SemanticsMask.Owner | SemanticsMask.Uniq | SemanticsMask.ObjUniq)) == 0;
        inPlace = (admitted & SemanticsMask.Owner) != 0;
        return (admitted & SemanticsMask.Borrow) != 0 && pair is not null ? this.OuterOrigin(pair) : null;
    }

    // SPEC 15.6.3, 10.2: one layer's Origin met, from the outside in, into the Origin the layers outside it reached: a shared layer
    // restarts it at its own Origin (dropping the layers outside it), an exclusive one meets it; a step with no layer Origin keeps the
    // Origin reached. A Pattern position's step (SelectLayers).
    private BoundOrigin? MeetLayer(BoundOrigin? reached, BoundOrigin? layer, bool shared) => shared ? layer ?? reached : this.MeetWith(reached, layer);

    private BoundOrigin? MeetWith(BoundOrigin? a, BoundOrigin? b) => a is null ? b : b is null ? a : this.Meet(a, b);

    // SPEC 11.8, 15.6.5: the Origin of a Borrow of `place`, whose path dereferences nothing from `root` on: `static` where an immutable
    // static anchors it, otherwise the root's atom.
    private BoundOrigin OwnOrigin(Koto place, Koto root)
        => this.AnchoringStatic(place) is { } anchor && !Reassignable(anchor) ? BoundOrigin.Static : this.PlaceAtom(this.PlaceOriginBinder(root), PlaceOriginSlot(root), HirTables.Symbol(root), root);

    // SPEC 13.5.6, 15.6.5: a borrow of a slot that stores a reference depends on that slot, whatever it stores. A slot reached through a
    // reference keeps that reference's dependencies, whereas a root's (NextPathStep: a local, a parameter, an environment binding, a
    // static or an accessor's `storage`) and the Temporary Place of a value (no IsBarePlace: a call, a copy, a getter's result, a range
    // selection) is a Place of the body, of the closure's receiver (SPEC 15.8.2) or of static storage.
    private BoundOrigin SlotOrigin(Koto source, PlaceUse use)
        => this.HelperOrigin(source) ?? (KotoHelper.UnwrapParentheses(source) is var slot && (!this.IsBarePlace(slot) || this.NextPathStep(slot, out _) == PathStep.Root)
            ? this.OwnOrigin(slot, slot) : this.PlaceOrigin(source, use));

    // SPEC 13.5.6, 15.6.3 (R7-M201): the Origin an adaptation's Borrow of `value` to `semantics` takes where `value`'s Type in the case
    // judged is `operand`, which every former of an adapted Borrow's Type (AdaptedType's cases, the typed case route, AdaptObjectBorrow)
    // and FitsResult's outer fit read: a value Borrow depends on the borrowed slot (SlotOrigin); an object Borrow follows the operand to
    // its object (FollowOrigin): a Copy of an `objref` keeps the view's Origin, a Reborrow of a view is contained in the view and the
    // layers reaching it, and a handle lends its object from its Place; the typed case route's object Borrow of a pair Place depends on
    // that Place (PlaceOrigin), which each case's view outlives.
    private BoundOrigin BorrowOrigin(Koto value, BoundType operand, SemanticsKind semantics)
        => !IsObjectSemantics(semantics) ? this.SlotOrigin(value, LendingUse(semantics)) : TryAdaptationSelector(operand, out _) ? this.PlaceOrigin(value, LendingUse(semantics)) : this.FollowOrigin(value, operand, LendingUse(semantics));

    // SPEC 4.7.1 step 3, 8.14, 15.6.3: the outer Origin of a user index's element, that of the reference which the call selected by `use`
    // returns (SelectionMode), or of both where either may run; null for any other Place.
    private BoundOrigin? ElementOrigin(Koto index, PlaceUse use)
    {
        var mode = this.SelectionMode(index, use);
        return this.MeetWith(mode == 1 ? null : Lent(false), mode == 0 ? null : Lent(true));

        BoundOrigin? Lent(bool exclusive) => this.IndexerCall(index, exclusive) is { } call ? HirTables.TypeOf(call)?.Origin : null;
    }

    // SPEC 13.5.6: the Origin of a Borrow of the Place `source` designates; a caller typing the Places reached through a receiver
    // names one of them, never the receiver. A range selection is a value (SPEC 4.8.2), borrowed in its own Temporary Place (SPEC 3.6).
    // `use`: what the Borrow needs of the Place (LendingUse).
    private BoundOrigin PlaceOrigin(Koto source, PlaceUse use)
        => KotoHelper.UnwrapParentheses(source) is var value && this.IsSlicing(value) ? this.PlaceAtom(value, 0, null, value) : this.SelectionOrigin(source, use);

    // The Origin of what `source` selects: of a Borrow of a Place, or of a range selection's content, which its Type states (Binding.Ranges).
    private BoundOrigin SelectionOrigin(Koto source, PlaceUse use)
    {
        if (this.HelperOrigin(source) is { } helper)
        {
            return helper;
        }

        if (this.ReadsReferent(source))
        {
            return this.OriginAtom(source, OriginKind.Projection, 0);
        }

        if (KotoHelper.UnwrapParentheses(source) is ConversionKoto pair && HirTables.Conversion(pair) == ConversionBinding.PairFollow)
        {
            // SPEC 13.5.5: an admitted owner selects the operand Place itself; with only borrows admitted, the selected
            // referent keeps the dependencies of the stored reference, like a Reborrow.
            return this.PairOrigin(pair.Left, HirTables.TypeOf(pair.Left), this.PairAdmitted(pair), use);
        }

        if (KotoHelper.UnwrapParentheses(source) is ConversionKoto selected && HirTables.Conversion(selected) is ConversionBinding.Follow or ConversionBinding.PayloadFollow)
        {
            // SPEC 13.5.5, 15.6.3: a selected referent or payload keeps the dependencies of its reference or handle,
            // so a Reborrow depends on the referent and the parent Loan, not on the slot holding the parent; through an
            // exclusive reference, it also stays within the borrows that reach that reference.
            return this.FollowOrigin(selected.Left, HirTables.TypeOf(selected.Left), use);
        }

        if (this.ElementOrigin(source, use) is { } element)
        {
            return element; // SPEC 4.7.1: the element Place depends on the receiver under its contract.
        }

        // SPEC 3.4.3, 13.5.5, 15.6.3, 4.7.1, 4.8.1 (DECISIONS BU-27): a Place reached through safe borrow layers (a selected referent, a
        // Slice handle or a pair layer by its admitted cases among them) is named by the one walk over its path's steps (ContainedOrigin).
        var place = KotoHelper.UnwrapParentheses(source);
        source = PlaceOriginSource(source);
        if (IsMetadata(source))
        {
            return this.PlaceAtom(source, 0, null, source); // SPEC 3.6, 4.7: a value, in a Temporary Place of its own.
        }

        var reachedThrough = !ReferenceEquals(source, place);
        if (reachedThrough && this.ContainedOrigin(place, new() { Use = use }) is { } contained)
        {
            return contained;
        }

        if (source is ConversionKoto reached && HirTables.Conversion(reached) is ConversionBinding.Follow or ConversionBinding.PayloadFollow)
        {
            // SPEC 13.5.5, 15.6.3: a part of a selected payload that no borrow layer reaches keeps the dependencies of its handle.
            return this.FollowOrigin(reached.Left, HirTables.TypeOf(reached.Left), use);
        }

        // Otherwise the walk dereferenced nothing: the Place is its root's (OwnOrigin), or (SPEC 5.2.2) one rooted at a raw Place through owned
        // parts, borrowed as a fresh anchor (RawAnchor); a reference read in place is its referent, through an exclusive one also
        // contained in its root's containment (EnvironmentContainment), and a Slice handle that is itself the Place is a Place of its root.
        // A pair layer's Origin is that of the reference it may hold, so the layer itself is its own dependency.
        var layer = this.AccessType(source) is { Origin: not null } type && !TryPairLayer(type, out _, out _) ? type : null;
        return layer is null || !(reachedThrough || layer.Kind == BoundTypeKind.Semantics)
            ? (IsRawRoot(source) ? this.RawAnchor(place) : this.OwnOrigin(place, source))
            : reachedThrough ? layer.Origin!
            : this.MeetWith(layer.Origin!, IsExclusive(layer.Semantics) ? this.EnvironmentContainment(HirTables.Symbol(source)) : null)!;
    }

    // The facts of one containment walk (ContainedOrigin) from a Place's last step outward, decided by the walk alone (SPEC 15.6.3, 13.5.5,
    // 15.6.1): Met, the Origins met; Unbounded, the slots of followed pair layers that do not restart the dependency, kept until a layer
    // outside them that exists in every case is met (in their borrow cases they outlive every layer outside them, a premise of those cases
    // alone, so such a layer makes them redundant: MeetOuter); Dereferenced, whether some layer met dereferences in every admitted case
    // (an owner case selects its operand Place); Cases, the case assignment the walk's pair steps read (ReachOf; empty for every case),
    // read as data and never copied, which belongs to this walk and not to a sub-walk it starts (an element's PlaceOrigin); Use, what the
    // Borrow needs of the Place, by which a user index on the path is read at the call that it selects (ElementOrigin).
    private ref struct ContainmentWalk
    {
        internal required PlaceUse Use { get; init; }

        internal BoundOrigin? Met { get; set; }

        internal BoundOrigin? Unbounded { get; set; }

        internal bool Dereferenced { get; set; }

        internal ReadOnlySpan<PairCase> Cases { get; init; }
    }
}
