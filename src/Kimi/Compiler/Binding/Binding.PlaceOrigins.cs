// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

/// <summary>How a Borrow's Origin is named from what its Place reaches (SPEC 15.6.5, 10.2): one row per meaning.</summary>
public enum ReachRow : byte
{
    /// <summary>Reached through no borrow: the Place's own atom, a raw anchor, a temporary's, the Subject Place's. Named as it is.</summary>
    Own,

    /// <summary>SPEC 10.2: the innermost shared layer, nothing exclusive below it, Copied: its own Origin. Named as it is.</summary>
    Copy,

    /// <summary>SPEC 10.2's sentence, a shared layer above an exclusive one: the meet (the 10.2 arm). Named as it is.</summary>
    Layers,

    /// <summary>SPEC 15.6.5: reached through a borrow: the containment (15.6.3), the bound of the Borrow's own region.</summary>
    Borrowed,
}

/// <summary>What a Borrow of a Place reaches (SPEC 15.6.3): the Origin PlaceOrigins computes and its row.</summary>
/// <param name="Origin">The Origin reached (the containment, a root's atom, a Copied layer's own or the meet).</param>
/// <param name="Row">The row of the return arm that reached it.</param>
public readonly record struct PlaceReach(BoundOrigin Origin, ReachRow Row);

// Place Origins (SPEC 13.5.6, 15.6.3, 15.6.5, 15.8.2; DECISIONS BU-27): what a Borrow of the Place an expression designates reaches
// (PlaceOrigin), of a slot that stores a reference (SlotOrigin), of an adaptation's Borrow of an operand in the case judged
// (BorrowOrigin), of a borrow prepared from a source (PreparedOrigin), of a Borrow of the
// referent of a stored reference (ReferentOrigin, PathReborrowOrigin), of 10.2's one shared reference through layers (LayersOrigin) and
// of the Place a follow selects (FollowOrigin), each a PlaceReach: the Origin and the row of its return arm, through the one
// containment walk over a path's steps
// (ContainedOrigin, MeetLayers) and a root's containment (EnvironmentContainment); the Origin a Borrow site names from it
// (BorrowRegion, the one owner of that naming); the binder and Projection slot naming a Place's own
// atom (PlaceOriginSource, PlaceOriginBinder, PlaceOriginSlot, SymbolOriginSlot, CandidateOriginBinder), that atom (PlaceAtom) and the
// reserved Projection slots (EnvironmentSlot, CallResultSlot, ClosureValueSlot, HelperSlot, ReceiverSlot, ClosureTemporarySlot,
// PreparedPositionSlot).
// - Inputs: the bound syntax and its path steps (NextPathStep), the recorded adaptations and pair-layer facts, the helper borrow
//   (HelperOrigin), the indexer calls.
// - Outputs: Origins interned through OriginAtom and Meet, which adaptations, written Borrows, Subjects, in-place reads and the Origin
//   rows read.
// - Invariants: a Borrow reached through safe borrow layers is reached at the meet of their Origins (row Borrowed), from its last
//   dereference outward up to and including the first shared layer, every one when none is shared, and then also the containment of the
//   root they are stored in, a Closure's receiver Origin ρ for an environment binding (SPEC 15.6.3, 15.8.2; EnvironmentContainment), and
//   BorrowRegion names it; a reference read in
//   place is its referent; a binding's own Place is the atom of its binder and slot, one atom per Borrow of a local, parameter or
//   capture root (SPEC 15.6.5; PlaceAtom); a raw dereference ends the walk (raw Origins are Binding.RawOrigins'). InnerRow (the walk,
//   inside out) and MeetLayer (a Pattern step, outside in) are one 10.2 table: a shared layer with nothing exclusive below it is Copy,
//   one above an exclusive layer Layers, an exclusive layer alone Borrowed; a layer that meets no Origin leaves the row as it is.
// - Prohibitions: nothing here judges an Origin relation, selects an adaptation or reports a diagnostic; no other component meets the
//   layers of a Borrow's path or a root's containment (a nested bare entry's Type reads EnvironmentContainment, Binding.Captures), and
//   a Pattern position's layers (Binding.Patterns.Layers) meet through MeetLayer, this walk's step; the walk never names a Borrow, and
//   no site names one but through BorrowRegion.
public sealed partial class Binding
{
    internal static Koto PlaceOriginSource(Koto source)
    {
        // Inline element projections share the owner's lifetime. Their Loans
        // retain separate place footprints for overlap checking. A raw Place's root `p[n]` is no part of `p` (SPEC 5.3).
        source = KotoHelper.UnwrapParentheses(source);
        while (source is MemberAccessKoto or IndexKoto && !IsRawRoot(source))
        {
            if (IsGetterResult(source))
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

    // The Projection slot of a closure's call result, a display end only (SPEC 23.1).
    internal const int CallResultSlot = -1;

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
    // and up, CallResultSlot, EnvironmentSlot and the three slots above).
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

    // Whether ReferentOrigin follows a Type's layers: a pair layer, or one safe borrow layer.
    private static bool FollowsLayer(BoundType? reference)
        => TryPairLayer(reference, out _, out _) || (reference is { Kind: BoundTypeKind.Semantics, Components.Count: 1 } && IsBorrow(reference.Semantics));

    // SPEC 10.2: the walk's row past one more met layer, inside out (the one 10.2 table with MeetLayer): an exclusive layer Borrowed; the
    // shared layer that ends the walk Copy where it is the first met, else Layers.
    private static ReachRow InnerRow(ReachRow met, bool shared) => !shared ? ReachRow.Borrowed : met == ReachRow.Own ? ReachRow.Copy : ReachRow.Layers;

    // SPEC 15.6.5: the atom of a Borrow that dereferences nothing, named by its Place's binder and Projection slot (PlaceOriginBinder,
    // PlaceOriginSlot; a capture entry's, Binding.Captures). The one form of such an atom. A Borrow whose root binding `root` is a local,
    // a parameter (a constructor's or destructor's `self` among them) or an environment binding has its own finite Origin, so its root
    // occurrence `at` is also its atom's identity (BorrowRoot), a capture entry's being its literal; any other root names the Place's one
    // atom (PLAN G922 tms, envr R1.1). An environment binding's Borrow reads as its Closure's receiver Origin under a borrowed receiver
    // (the receiver resolution, ResolveReceiver; DECISIONS R4-M133).
    private BoundOrigin PlaceAtom(Koto binder, int slot, BindingSymbol? root, Koto at)
        => this.OriginAtom(binder, OriginKind.Projection, slot, borrowRoot: root?.Kind is BindingSymbolKind.Local or BindingSymbolKind.Parameter or BindingSymbolKind.Capture ? at : null);

    // The dependency of a borrow prepared from a source: through an implicitly followed pair layer it is the layer's own
    // (SPEC 13.5.5), as the adaptation recorded it; otherwise the source Place's.
    private PlaceReach PreparedOrigin(Koto source)
        => KotoHelper.UnwrapParentheses(source) is var place && this.ImplicitPairAdmitted(place) is var admitted && admitted != SemanticsMask.None && HirTables.TypeOf(place) is { } pair
            ? this.PairOrigin(place, pair, admitted) : this.PlaceOrigin(source);

    // SPEC 15.6.3: a Reborrow of the referent of an exclusive reference stored at `place`, whose Origin is `origin`, is contained in that
    // reference and in the layers `place` is reached through (ContainedOrigin).
    private PlaceReach? PathReborrowOrigin(Koto place, BoundOrigin? origin)
        => origin is null ? null : new PlaceReach(this.ContainedOrigin(place, new() { Met = origin, Dereferenced = true })!, ReachRow.Borrowed);

    // SPEC 15.6.5, 15.6.3, 5.2.2: the Origin of the Borrow `site` forms of a Place that reaches `reach`; the one owner of "a Borrow
    // reached through a borrow has its own region, bounded by its lent containment" (C0: the reach's Origin, every row).
    [return: NotNullIfNotNull(nameof(reach))]
    private BoundOrigin? BorrowRegion(in BorrowSite site, PlaceReach? reach) => reach?.Origin;

    // SPEC 15.8.2, 15.6.3 (DECISIONS R4-M126 P2, P3): an environment binding is a Field of its Closure's call receiver's referent, so a
    // Place reached through a layer stored in it is also contained in the receiver, whose Origin is ρ, the Closure's reserved atom at
    // ClosureValueSlot; any other root has no containment.
    private BoundOrigin? EnvironmentContainment(BindingSymbol? root)
        => root is { Kind: BindingSymbolKind.Capture, Declaration: FunctionKoto closure }
            ? this.OriginAtom(closure, OriginKind.Projection, ClosureValueSlot) : null;

    // SPEC 13.5.5, 15.6.2, 15.6.3: the Origin of a Borrow of the Place that `layers` follows of `operand`, which stores `layer`, select:
    // a referent or payload keeps the dependencies of its reference or object borrow (ReferentOrigin); where nothing is dereferenced
    // (an obj, rc or arc handle's payload, an own step; an owner-admitting pair layer) the operand's own Place answers. Never null.
    private PlaceReach FollowOrigin(Koto operand, BoundType? layer, int layers = 1) => this.ReferentOrigin(operand, layer, layers) ?? this.PlaceOrigin(operand);

    // SPEC 15.6.3, 13.5.5, 3.4.3: a Borrow of the referent that `layers` safe borrow layers of `reference`, stored at `holder`, reach (a
    // follow, a Subject's Reborrow, a read in place or through several layers): those layers first (MeetLayers), then, unless one of
    // them is shared, the layers `holder` is reached through. A Type that is neither a safe borrow layer nor a pair layer (which
    // MeetLayers meets by its cases) keeps its own Origin (row Own); null when nothing on the path is dereferenced (pair layers admitting
    // only owner select the Place itself, SPEC 13.5.5, below a root), whose caller names the Place. The walk's row: the 10.2 table's where a
    // shared layer ended it (ContainmentWalk.Row), else Borrowed. The one computation of ReferentOrigin and LayersOrigin.
    private BoundOrigin? ReferentWalk(Koto holder, BoundType? reference, int layers, out ReachRow row)
    {
        row = ReachRow.Own;
        if (!FollowsLayer(reference))
        {
            return reference?.Origin;
        }

        var walk = default(ContainmentWalk);
        var ended = this.MeetLayers(reference, layers, ref walk);
        row = ended ? walk.Row : ReachRow.Borrowed;
        return ended ? this.WalkOrigin(walk) : this.ContainedOrigin(holder, walk);
    }

    // ReferentWalk's Origin, Borrowed wherever a layer was followed.
    private PlaceReach? ReferentOrigin(Koto holder, BoundType? reference, int layers = 1)
        => this.ReferentWalk(holder, reference, layers, out var row) is { } origin ? new(origin, row == ReachRow.Own ? row : ReachRow.Borrowed) : null;

    // SPEC 10.2: one shared reference through layers, by 10.2's rows (Copy, Layers or Borrowed; SPEC 7.3.3, 7.7.3 for a receiver and a
    // value call's callee); null where nothing is dereferenced, as ReferentOrigin, whose caller names the Place.
    private PlaceReach? LayersOrigin(Koto holder, BoundType? actual, int layers)
        => this.ReferentWalk(holder, actual, layers, out var row) is { } origin ? new(origin, row) : null;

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
    // UniqSlice element of a reference to the receiver's Borrow, a Slice element of `ref/E during s.source` (SPEC 4.7.1), a guard candidate
    // `ref/T during g` (SPEC 14.8): each names its receiver or is shared, and ends it. An inline part goes on; a root, a special receiver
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
                walk.Met = this.MeetWith(walk.Met, (this.IndexerCall(path, false) is { } call ? HirTables.TypeOf(call) : null)?.Origin);
                return true;
            case PathStep.ArrayElement:
                walk.Met = this.MeetWith(walk.Met, this.PlaceOrigin(next).Origin);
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
        var shared = type.Semantics is SemanticsKind.Ref or SemanticsKind.ObjRef;
        if (type.Origin is not null)
        {
            walk.Row = InnerRow(walk.Row, shared);
        }

        return shared;
    }

    // SPEC 13.5.5, 15.6.1, 8.15.2: a followed pair layer met into the walk (MeetLayers' pair layers, MeetStep's pair follow) by its cases
    // under the walk's case assignment (PairCase.Cases, PathAuthority's rule); whether it is shared.
    private bool MeetPair(ref ContainmentWalk walk, BoundType? pair, SemanticsMask admitted)
    {
        admitted = !walk.Cases.IsEmpty && TryPairLayer(pair, out var whole, out _) ? PairCase.Cases(walk.Cases, whole.Symbol!, admitted) : admitted;
        var slot = this.FollowedSlot(pair, admitted, out var shared, out var inPlace);
        walk.Dereferenced |= !inPlace;
        this.MeetOuter(ref walk, shared ? slot : null, shared ? null : slot, inPlace);
        if (slot is not null)
        {
            walk.Row = InnerRow(walk.Row, shared);
        }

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

    // SPEC 15.6.3, 10.2: one layer's Origin met, from the outside in, into what the layers outside it reached: a shared layer restarts it
    // at its own Origin (dropping the layers outside it; row Copy), an exclusive one meets it (row Layers below Copy or Layers, else
    // Borrowed); a step with no layer Origin keeps the reach, row included. A Pattern position's step (SelectLayers).
    private PlaceReach? MeetLayer(PlaceReach? reached, BoundOrigin? layer, bool shared)
        => layer is null ? reached
            : shared ? new PlaceReach(layer, ReachRow.Copy)
            : new PlaceReach(this.MeetWith(reached?.Origin, layer)!, reached?.Row is ReachRow.Copy or ReachRow.Layers ? ReachRow.Layers : ReachRow.Borrowed);

    private BoundOrigin? MeetWith(BoundOrigin? a, BoundOrigin? b) => a is null ? b : b is null ? a : this.Meet(a, b);

    // SPEC 13.5.6, 15.6.5: a borrow of a slot that stores a reference depends on that slot. A slot reached through a reference
    // keeps that reference's dependencies, whereas the own slot of a local, a parameter, an environment binding or a temporary is
    // a Place of the body or of the closure's receiver (SPEC 15.8.2).
    private PlaceReach SlotOrigin(Koto source)
        => this.HelperOrigin(source) is { } helper ? new(helper, ReachRow.Own) : KotoHelper.UnwrapParentheses(source) is var slot &&
            ((slot is IdentifierNameKoto name && HirTables.Symbol(name) is { Kind: BindingSymbolKind.Local or BindingSymbolKind.Parameter or BindingSymbolKind.Capture }) ||
            slot is InvocationKoto)
            ? new(this.PlaceAtom(this.PlaceOriginBinder(slot), PlaceOriginSlot(slot), HirTables.Symbol(slot), slot), ReachRow.Own) : this.PlaceOrigin(source);

    // SPEC 13.5.6, 15.6.3 (R7-M201): the Origin an adaptation's Borrow of `value` to `semantics` takes where `value`'s Type in the case
    // judged is `operand`, which every former of an adapted Borrow's Type (AdaptedType's cases, the typed case route, AdaptObjectBorrow)
    // and FitsResult's outer fit read: a value Borrow depends on the borrowed slot (SlotOrigin); an object Borrow follows the operand to
    // its object (FollowOrigin): a Copy of an `objref` keeps the view's Origin, a Reborrow of a view is contained in the view and the
    // layers reaching it, and a handle lends its object from its Place; the typed case route's object Borrow of a pair Place depends on
    // that Place (PlaceOrigin), which each case's view outlives.
    private PlaceReach BorrowOrigin(Koto value, BoundType operand, SemanticsKind semantics)
        => !IsObjectSemantics(semantics) ? this.SlotOrigin(value) : TryAdaptationSelector(operand, out _) ? this.PlaceOrigin(value) : this.FollowOrigin(value, operand);

    // SPEC 13.5.6: the Origin of a Borrow of the Place `source` designates; a caller typing the Places reached through a receiver
    // names one of them, never the receiver.
    private PlaceReach PlaceOrigin(Koto source)
    {
        if (this.HelperOrigin(source) is { } helper)
        {
            return new(helper, ReachRow.Own);
        }

        if (this.ReadsReferent(source))
        {
            return new(this.OriginAtom(source, OriginKind.Projection, 0), ReachRow.Own);
        }

        if (KotoHelper.UnwrapParentheses(source) is ConversionKoto pair && HirTables.Conversion(pair) == ConversionBinding.PairFollow)
        {
            // SPEC 13.5.5: an admitted owner selects the operand Place itself; with only borrows admitted, the selected
            // referent keeps the dependencies of the stored reference, like a Reborrow.
            return this.PairOrigin(pair.Left, HirTables.TypeOf(pair.Left), this.PairAdmitted(pair));
        }

        if (KotoHelper.UnwrapParentheses(source) is ConversionKoto selected && HirTables.Conversion(selected) is ConversionBinding.Follow or ConversionBinding.PayloadFollow)
        {
            // SPEC 13.5.5, 15.6.3: a selected referent or payload keeps the dependencies of its reference or handle,
            // so a Reborrow depends on the referent and the parent Loan, not on the slot holding the parent; through an
            // exclusive reference, it also stays within the borrows that reach that reference.
            return this.FollowOrigin(selected.Left, HirTables.TypeOf(selected.Left));
        }

        if (this.IndexerCall(source, false) is { } indexer && HirTables.TypeOf(indexer) is { Origin: { } publishedElement })
        {
            return new(publishedElement, ReachRow.Borrowed); // SPEC 4.7.1: the element Place depends on the receiver under its contract.
        }

        // SPEC 3.4.3, 13.5.5, 15.6.3, 4.7.1, 4.8.1 (DECISIONS BU-27): a Place reached through safe borrow layers (a selected referent, a
        // Slice handle or a pair layer by its admitted cases among them) is named by the one walk over its path's steps (ContainedOrigin).
        var place = KotoHelper.UnwrapParentheses(source);
        source = PlaceOriginSource(source);
        var reachedThrough = !ReferenceEquals(source, place);
        if (reachedThrough && this.ContainedOrigin(place, default) is { } contained)
        {
            return new(contained, ReachRow.Borrowed);
        }

        if (source is ConversionKoto reached && HirTables.Conversion(reached) is ConversionBinding.Follow or ConversionBinding.PayloadFollow)
        {
            // SPEC 13.5.5, 15.6.3: a part of a selected payload that no borrow layer reaches keeps the dependencies of its handle.
            return this.FollowOrigin(reached.Left, HirTables.TypeOf(reached.Left));
        }

        // Otherwise the walk dereferenced nothing: the Place is its root's, or (SPEC 5.2.2) one rooted at a raw Place through owned
        // parts, borrowed as a fresh anchor (RawAnchor); a reference read in place is its referent, through an exclusive one also
        // contained in its root's containment (EnvironmentContainment), and a Slice handle that is itself the Place is a Place of its root.
        // A pair layer's Origin is that of the reference it may hold, so the layer itself is its own dependency.
        var layer = this.AccessType(source) is { Origin: not null } type && !TryPairLayer(type, out _, out _) ? type : null;
        return layer is null || !(reachedThrough || layer.Kind == BoundTypeKind.Semantics)
            ? new(IsRawRoot(source) ? this.RawAnchor(place) : this.PlaceAtom(this.PlaceOriginBinder(source), PlaceOriginSlot(source), HirTables.Symbol(source), source), ReachRow.Own)
            : new(reachedThrough ? layer.Origin! : this.MeetWith(layer.Origin!, IsExclusive(layer.Semantics) ? this.EnvironmentContainment(HirTables.Symbol(source)) : null)!, ReachRow.Borrowed);
    }

    // The facts of one containment walk (ContainedOrigin) from a Place's last step outward, decided by the walk alone (SPEC 15.6.3, 13.5.5,
    // 15.6.1): Met, the Origins met; Unbounded, the slots of followed pair layers that do not restart the dependency, kept until a layer
    // outside them that exists in every case is met (in their borrow cases they outlive every layer outside them, a premise of those cases
    // alone, so such a layer makes them redundant: MeetOuter); Dereferenced, whether some layer met dereferences in every admitted case
    // (an owner case selects its operand Place); Cases, the case assignment the walk's pair steps read (ReachOf; empty for every case),
    // read as data and never copied, which belongs to this walk and not to a sub-walk it starts (an element's PlaceOrigin); Row, the 10.2
    // row of the layers met (InnerRow), which LayersOrigin alone reads.
    private ref struct ContainmentWalk
    {
        internal BoundOrigin? Met { get; set; }

        internal BoundOrigin? Unbounded { get; set; }

        internal bool Dereferenced { get; set; }

        internal ReachRow Row { get; set; }

        internal ReadOnlySpan<PairCase> Cases { get; init; }
    }

    // The Borrow a site names (SPEC 15.6): its operand's node and the mode it is lent in (LentOrigin's).
    private readonly record struct BorrowSite(Koto Node, bool Exclusive);
}
