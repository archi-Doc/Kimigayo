// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Place authority (SPEC 3.4, 3.4.3, 3.5, 3.6, 13.5.5, 15.1.5, 15.6.2): what an expression is as a Place and what its path grants.
// - Responsibility: whether an expression is a bare Place (IsBarePlace), a static Field (IsStaticField), static storage outside its
//   accessor (StaticStorageAccess) or a Temporary Value a borrow may materialize (BorrowableTemporary); the steps of a Place's path
//   (NextPathStep, the one enumeration of their forms); the access a Place's path grants (PathAuthority: Owner, Uniq or Ref) under a
//   case assignment (SPEC 8.15.2: each assigned pair binder's layers take its case, every other layer its weakest case; the empty
//   assignment is every layer at its weakest case, which an operation valid in every case reads) and the
//   one diagnostic for a capability it denies (AccessFailure), and continued through the Place's own layers (ReferentAuthority);
//   whether a Place offers Write as a whole Place (Writable, the question of an assignment's whole target; a getter result offers
//   none, SPEC 11.5; a pair layer's owner-case operand reads its fold's), and what a part's owner grants it or lends it
//   (WritableOwner, LendsOwner: the one reading of SPEC 15.1.5's writable roots for a part, a writable temporary's included,
//   WritableTemporary, whose whole Temporary Place no lowering writes yet, IsTemporaryPlace); whether a receiver can be
//   exclusively acquired for indexUniq or an exclusive view (ExclusivelyAcquirable, SPEC 15.1.5; its denial,
//   ExclusiveAcquisitionDenial); whether a Place offers Take (OffersTake, and TakeJudgment for a repair candidate) and may be
//   borrowed in a mode (BorrowablePlace; as SPEC lends it: LendsPlace, and a handle's object through the fold's LendsHandle step,
//   with the static root), with the one diagnostic for a written Borrow it may not (BorrowFailure), the one lending verdict of an
//   owned input, written or implicit (OwnedLending), and whether an implicit Borrow lends a static root (BorrowsStaticRoot);
//   whether an explicit discard's allowed Take of a raw Place destroys it in place (DestroysInPlace, SPEC 14.2.4; the HIR publisher
//   writes it).
//   The in-place reads it decides the paths of are Binding.InPlaceReads'.
// - Inputs: the bound syntax (Types, symbols, conversions), the selected index and getter calls, the pair-layer facts (PairAdmitted,
//   PairCapability), a named root's reassignability (Reassignable) and a special receiver's authority (Receiver).
// - Outputs: the predicates above, and the failures AccessFailure, BorrowFailure, OwnedLending (null: nothing lent),
//   ExclusiveAcquisitionDenial (null: acquirable) and OwningLayerBorrow (null: no owning raw layer; SPEC 5.7 J4) name.
// - Invariants: one path computation decides writes, Moves and borrows: a query folds the Place's path once from its root (PathFold;
//   LendFold for a borrow in a mode from a scope), each prefix's grant, writability and lending decided from its owner prefix's, never by
//   a new query on the path (D-941); the one reading of a receiver outside the path is a node the path stops at (a getter result, a view
//   range), whose receiver is folded as its own query (Owner, LentOwner); an exclusive reading of a receiver's access Type
//   (ExclusiveAccessType) takes the receiver's ReferentAuthority from the fold, so no rule queries a path again. A shared layer anywhere
//   on a path bounds it to Read; a path's layer below a Place is its own Type's (LayerAuthority).
// - Prohibitions: nothing here reports a diagnostic (callers record the failure AccessFailure, BorrowFailure, OwnedLending or
//   ExclusiveAcquisitionDenial names; a selected input's static-root limit and an owning-layer borrow are JudgeSelectedInput's, an
//   explicit borrow's owning-layer borrow its conversion's (and its case row's) and a `uniq` match binding's its pattern's, each beside
//   its Resolved node, RecordOwningLayerBorrow),
//   selects a candidate or changes a Type.
public sealed partial class Binding
{
    private long pathFoldSteps;

    /// <summary>Gets the steps the Place-path folds took (PathFold, one per path step of a query), which a scaling check reads.</summary>
    internal long PathFoldWork => this.pathFoldSteps;

    // SPEC 15.1.5, 23.1.3: whether a bare Place that needs @move offers Take and is a Movable Place, judged from its path alone
    // for a repair candidate: an owned path from a local, parameter or capture root is verified; a borrowed, published or shared
    // path, a Property's storage, a Pattern candidate and an element outside a static Move Path (SPEC 15) are refuted; a raw
    // referent takes with (*p)@move (SPEC 5.2.3); any other path is left to the check of the edited input.
    internal AcquisitionJudgment TakeJudgment(Koto place)
    {
        place = KotoHelper.UnwrapParentheses(place);
        if (IsRawRoot(place))
        {
            return AcquisitionJudgment.Verified;
        }

        if (!this.OffersTake(place))
        {
            return AcquisitionJudgment.Refuted;
        }

        while (true)
        {
            switch (place)
            {
                case IdentifierNameKoto name when HirTables.Symbol(name) is { Kind: BindingSymbolKind.Local or BindingSymbolKind.Parameter or BindingSymbolKind.Capture }:
                    return AcquisitionJudgment.Verified;
                case IdentifierNameKoto:
                    return AcquisitionJudgment.Refuted;
                case IndexKoto index when HirTables.TypeOf(index.Left)?.Kind == BoundTypeKind.FixedArray && KotoHelper.UnwrapParentheses(index.Right) is NumberLiteralKoto:
                    place = KotoHelper.UnwrapParentheses(index.Left);
                    break;
                case IndexKoto or InvocationKoto:
                    return AcquisitionJudgment.Refuted;
                case MemberAccessKoto access when HirTables.Symbol(access) is { Property.Getter.IsStandard: false }:
                    return AcquisitionJudgment.Refuted;
                case MemberAccessKoto member:
                    place = KotoHelper.UnwrapParentheses(member.Left);
                    break;
                default:
                    return AcquisitionJudgment.Required;
            }
        }
    }

    // SPEC 3.4.3: whether selection through the Type's reference layers passes a shared layer.
    private static bool HasSharedLayer(BoundType? type)
    {
        for (; type is { Kind: BoundTypeKind.Semantics, Components.Count: 1 }; type = type.Components[0])
        {
            if (SharedLayer(type.Semantics))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 3.4.3, 13.5.5: a layer step that grants shared access only: a shared reference, an objref view or an rc or arc handle.
    private static bool SharedLayer(SemanticsKind? layer) => layer is SemanticsKind.Ref or SemanticsKind.ObjRef or SemanticsKind.Rc or SemanticsKind.Arc;

    // SPEC 3.4.3, 13.5.5: the Type below one layer of a Type (a reference, handle or object view, raw pointer or pair layer); null
    // for a Type without one.
    private static BoundType? BelowLayer(BoundType? type) => type switch
    {
        _ when TryPairLayer(type, out _, out var target) => target,
        { Kind: BoundTypeKind.Semantics, Components: [var component] } => component,
        _ => null,
    };

    // SPEC 13.5.5: a pair layer's weakest admitted case: shared when it admits a shared one, and otherwise exclusive unless it
    // admits an owner, an owning handle or a raw pointer, which keeps the operand's own path.
    private static SemanticsKind? PairAuthority(SemanticsMask admitted) => admitted switch
    {
        _ when (admitted & (SemanticsMask.Ref | SemanticsMask.Rc | SemanticsMask.Arc | SemanticsMask.ObjRef)) != 0 => SemanticsKind.Ref,
        _ when (admitted & (SemanticsMask.Owner | SemanticsMask.Obj | SemanticsMask.Raw)) == 0 => SemanticsKind.Uniq,
        _ => null,
    };

    // SPEC 3.4.3: the Type declaring a member selected through a receiver: below every layer of the receiver's Type or recorded
    // reference, the View Target of a handle or object view included.
    private static BoundType? DeclaringType(BoundType? type)
    {
        while (BelowLayer(type) is { } below)
        {
            type = below;
        }

        return type;
    }

    // SPEC 15.6.2, 22.4.4: a static Field, the root Place of a path through the keys of its group's storage: a group's Property read
    // through its standard getter, named qualified or in its group. IsBarePlace includes it; lending and Take keep their own rules.
    private static bool IsStaticField(Koto node)
        => HirTables.Symbol(KotoHelper.UnwrapParentheses(node))?.Property is { Getter.IsStandard: true, Symbol.Scope.Owner: GroupKoto };

    // SPEC 7.7.2, 11.8: whether `symbol`, named in `scope`, is a static Property's `storage` outside its accessor's own function (a
    // Closure's or nested function's): a static access, neither a capture nor the accessor's binding, so a Borrow of a mutable one has a
    // static root (LendsPlace; DECISIONS BU-25's exception binds only the accessor's own Borrow of its storage).
    private static bool StaticStorageAccess(BindingSymbol symbol, BindingScope scope)
        => symbol.Kind == BindingSymbolKind.Storage && IsStatic(HirTables.Symbol(symbol.Declaration)) && scope.Function != symbol.Scope.Function;

    // SPEC 11.8, 15.2.3, PLAN P42: the static root that lending publishes (Lends) for `node`, a static Field or its `storage`: the node
    // itself for a mutable one, whose Loans no analysis models yet. An immutable one has none: a Borrow of it has Origin `static`
    // (AnchoringStatic), and no write or exclusive Borrow reaches it, so no Loan of it can conflict.
    private static Koto? MutableStatic(Koto node) => Reassignable(HirTables.Symbol(node)!) ? node : null;

    // The steps that end a path (NextPathStep): a root or a raw dereference, a guard candidate and a special receiver.
    private static bool IsPathRoot(PathStep step) => step is PathStep.Root or PathStep.RawFollow or PathStep.Candidate or PathStep.Receiver;

    // SPEC 3.4, 13.5.5, 15.1.5: the access a Place's path grants under a case assignment (SPEC 8.15.2), computed once for writes,
    // Moves and borrows. Owner is a direct path (a local, parameter or static and their inline parts), Uniq a path through an
    // exclusive reference or objuniq view or rooted at the destruction receiver (Receiver), and Ref a path through a shared layer: a
    // ref reference, a Slice element, an objref, rc or arc view, a pair layer in a shared case or a guard candidate. A shared layer
    // anywhere on the path bounds it to shared access; the path never changes the Type. Below a base Place, the layers are those of
    // the base's own Type (SPEC 3.4.3); a recorded in-place read of it is representation.
    private SemanticsKind PathAuthority(Koto source, ReadOnlySpan<PairCase> assignment) => this.PathFold(source, assignment).Grant.Access;

    // SPEC 3.4.3, 15.6.2: the access a Place's path grants to what the Place's own safe reference layers reach: its path's, bounded
    // by a shared layer of the Place's Type and exclusive through an exclusive one.
    private SemanticsKind ReferentAuthority(Koto place) => this.ReferentAuthority(place, this.PathAuthority(place, []));

    // ReferentAuthority from `path`, the access the Place's path grants under the empty assignment (a fold's Access of its prefix).
    private SemanticsKind ReferentAuthority(Koto place, SemanticsKind path)
        => (path, this.LayerAuthority(place, [])) switch
        {
            (SemanticsKind.Ref, _) or (_, SemanticsKind.Ref) => SemanticsKind.Ref,
            (_, SemanticsKind.Uniq) => SemanticsKind.Uniq,
            _ => path,
        };

    // SPEC 15.6.2: access through a shared reference cannot grant exclusive
    // authority, even to an exclusive reference stored below it.
    private bool ReachedThroughShared(Koto source) => this.PathAuthority(source, []) == SemanticsKind.Ref;

    // SPEC 4.7.1, 15.1.5: whether a receiver can be exclusively acquired, which a selection through indexUniq or an exclusive view
    // needs: its path is not shared (ReferentAuthority) and its binding permits it (AcquirableByBinding), both read from one fold.
    private bool ExclusivelyAcquirable(Koto receiver) => this.ExclusiveAcquisitionDenial(receiver) is null;

    // SPEC 7.3.3, 15.6.2, 15.1.5: ExclusivelyAcquirable's denial as the failure its written twin `p@follow@uniq` records (AccessFailure's
    // codes, read from the fold's Grant as AccessFailure reads it): a shared layer on the referent's path SharedPathAccess; a binding that
    // does not permit it, the receiver's own or a selection's receiver's on its path (Grant.Denied, which Access folds into Ref),
    // InvalidAssignment; null when acquirable.
    private BindingRequirement? ExclusiveAcquisitionDenial(Koto receiver)
    {
        var path = this.PathFold(receiver, []);
        return this.ReferentAuthority(receiver, path.Grant.Authority) == SemanticsKind.Ref ? BindingRequirement.SharedPathAccess
            : path.Grant.Denied || !this.AcquirableByBinding(receiver, path, []) ? BindingRequirement.InvalidAssignment : null;
    }

    // SPEC 3.4, 3.4.3, 15.1.5 (the invariant: one path computation decides writes, Moves and borrows): a Place's path folded from its
    // root to the Place, each prefix decided once from the prefix it is selected from (Then, Writes), so that a query takes one step
    // per path step (D-941): Grant under the case assignment, Access and Writable under the empty assignment, which writability reads.
    private PathPrefix PathFold(Koto source, ReadOnlySpan<PairCase> assignment)
    {
        source = KotoHelper.UnwrapParentheses(source);
        this.pathFoldSteps++;
        var step = this.NextPathStep(source, out var next);
        return IsPathRoot(step) ? this.RootPrefix(source, step) : this.Prefix(source, step, next, this.PathFold(next, assignment), assignment);
    }

    // SPEC 3.4.3, 15.1.5, 15.6.2 (the invariant's borrows): PathFold's prefixes read for a borrow in a mode from a scope (LendsPlace),
    // each prefix's lending decided once from its owner prefix's (Lends), so that a borrow's query takes one step per path step. The
    // recursion is PathFold's, written again: one shared skeleton would take the reading (Writes or Lends) as a delegate or a mode
    // parameter; the step (RootPrefix, Prefix) is shared.
    private PathLend LendFold(Koto source, BindingScope scope, bool exclusive)
    {
        source = KotoHelper.UnwrapParentheses(source);
        this.pathFoldSteps++;
        var step = this.NextPathStep(source, out var next);
        PathLend? owner = IsPathRoot(step) ? null : this.LendFold(next, scope, exclusive);
        var path = owner is { } lent ? this.Prefix(source, step, next, lent.Path, []) : this.RootPrefix(source, step);
        return new(path, exclusive, this.Lends(source, path, owner, scope, exclusive, out var staticRoot), staticRoot);
    }

    // The prefix of a path's root: a root or a raw dereference (no raw Origin denies an access: SPEC 5.7 Authority; condition 3 of SPEC
    // 5.2.1), a guard candidate (SPEC 14.8.3: shared), or a special receiver, whose path grants its row's authority (SPEC 6.3.4, 16.3.1).
    private PathPrefix RootPrefix(Koto source, PathStep step)
    {
        var root = step switch
        {
            PathStep.Candidate => PathGrant.Shared,
            PathStep.Receiver when Receiver(source)?.Parts == SemanticsKind.Uniq => PathGrant.Owner with { Authority = SemanticsKind.Uniq },
            _ => PathGrant.Owner,
        };
        return new(root, root.Access, step == PathStep.RawFollow, this.Writes(source, root.Access, step == PathStep.RawFollow, null));
    }

    // One prefix of a fold, from the prefix it selects from (owner): its grant under the case assignment (Then), its access under the
    // empty one, whether it is a raw Place's inline part (SPEC 5.2) and whether it offers Write (Writes).
    private PathPrefix Prefix(Koto source, PathStep step, Koto next, in PathPrefix owner, ReadOnlySpan<PairCase> assignment)
    {
        var grant = this.Then(owner.Grant, step, source, next, owner, assignment);
        var access = assignment.IsEmpty ? grant.Access : this.Then(PathGrant.Owner with { Authority = owner.Access }, step, source, next, owner, []).Access;
        var raw = owner.Raw && source is BinaryKoto part && this.IsInlinePart(part);
        return new(grant, access, raw, this.Writes(source, access, raw, owner));
    }

    // One step of PathFold: what `source`'s path grants under a case assignment, from what the path of `next`, the prefix it selects
    // from, grants (path) and that prefix's fold (owner, whose binding a selection on it needs: AcquirableByBinding, SPEC 15.1.5). A
    // shared layer anywhere on the path bounds it to Ref, which no later step changes. A Take acquires nothing exclusively: it reads
    // the layers alone (OffersTake, AccessFailure), and Layers, past any of which no Take is offered (SPEC 15.1.5, 13.5.5).
    private PathGrant Then(PathGrant path, PathStep step, Koto source, Koto next, in PathPrefix owner, ReadOnlySpan<PairCase> assignment)
    {
        if (path.Authority == SemanticsKind.Ref)
        {
            return path;
        }

        var (authority, denied, layers) = path;
        SemanticsKind? layer = null;
        switch (step)
        {
            case PathStep.Follow:
                layer = HirTables.TypeOf(next)?.Semantics;
                layers |= layer?.ToMask() ?? SemanticsMask.None;
                break;
            case PathStep.PairFollow:
                var admitted = this.PairAdmitted(source);
                admitted = HirTables.TypeOf(next) is { } followed && TryPairLayer(followed, out _, out _) ? PairCase.Cases(assignment, followed.Symbol!, admitted) : admitted;
                layer = PairAuthority(admitted);
                layers |= admitted;
                break;
            case PathStep.UserIndex:
                // SPEC 3.4.3, 4.7.1, 15.1.5: the element Place is reached through the receiver's reference layers; indexUniq publishes it
                // exclusively when the receiver can be exclusively acquired, index alone shares it, and the element never offers Take.
                if (!this.HasExclusiveIndexer(source))
                {
                    return PathGrant.Shared;
                }

                authority = SemanticsKind.Uniq;
                denied |= !this.AcquirableByBinding(next, owner, assignment);
                layer = this.LayerAuthority(next, assignment);
                break;
            case PathStep.SliceElement:
                return PathGrant.Shared; // SPEC 4.8.2: a Slice element Place is shared.
            case PathStep.ArrayElement:
                // SPEC 4.7.1: an Array element is selected like a user index's, an inline part of its owner's path when the receiver can
                // be exclusively acquired.
                denied |= !this.AcquirableByBinding(next, owner, assignment);
                break;
            case PathStep.Member or PathStep.BorrowedElement:
                // SPEC 3.4.3: a member, or an element of the collection below its receiver's layers, is reached through every layer of
                // its receiver's own Type.
                layer = this.LayerAuthority(next, assignment);
                layers |= this.LayerCases(next, assignment);
                break;
        }

        // An inline part (PathStep.InlinePart) shares its owner's path.
        return SharedLayer(layer) ? PathGrant.Shared : new(layer is SemanticsKind.Uniq or SemanticsKind.ObjUniq ? SemanticsKind.Uniq : authority, denied, layers);
    }

    // The prefix a part is selected from (SPEC 15.1.5): its fold beside the part's (PathFold), or, past a node the path stops at (a getter
    // result or a view range selection, NextPathStep's root), the receiver's own fold.
    private PathPrefix Owner(PathPrefix? owner, Koto receiver) => owner ?? this.PathFold(receiver, []);

    // The lending of the prefix a part is selected from (SPEC 15.6.2), as Owner reads its writability: its fold beside the part's
    // (LendFold), or past a node the path stops at the receiver's own fold.
    private PathLend LentOwner(PathLend? owner, Koto receiver, BindingScope scope, bool exclusive) => owner ?? this.LendFold(receiver, scope, exclusive);

    // SPEC 3.4.3, 4.7.1, 4.8.2, 5.2, 13.5.5: one step of a Place's path from the leaf toward its root, the one enumeration of a path's
    // forms that PathAuthority, PathOrigin and ContainedOrigin walk: what `source` selects, and next, the node it selects from (`source` itself at a
    // root, a guard candidate or a special receiver). Exception (DECISIONS BU-24): PlaceOriginSource keeps its own walk, which steps a
    // UniqSlice view range selection this treats as a root and stops at a stored Field's getter result, which this steps.
    private PathStep NextPathStep(Koto source, out Koto next)
    {
        next = source;
        switch (source)
        {
            case IdentifierNameKoto candidate when HirTables.Symbol(candidate) is { Kind: BindingSymbolKind.PatternCandidate }:
                return PathStep.Candidate;
            case ConversionKoto selected when HirTables.Conversion(selected) is ConversionBinding.Follow or ConversionBinding.PayloadFollow:
                next = selected.Left;
                return PathStep.Follow;
            case ConversionKoto pair when HirTables.Conversion(pair) == ConversionBinding.PairFollow:
                next = pair.Left;
                return PathStep.PairFollow;
            case Koto when IsRawRoot(source):
                next = source is DereferenceKoto dereference ? dereference.Operand : ((BinaryKoto)source).Left;
                return PathStep.RawFollow;
            case IndexKoto userIndex when this.IsUserIndex(userIndex):
                next = userIndex.Left;
                return PathStep.UserIndex;
            case IndexKoto index when HirTables.TypeOf(index.Left)?.Kind == BoundTypeKind.Slice:
                next = index.Left;
                return PathStep.SliceElement;
            case IndexKoto index when this.CollectionBelowLayers(index.Left, HirTables.TypeOf(index.Left)) is { } collection:
                // SPEC 3.4.3, 4.7.1, 4.8.2: an element of the collection below every layer of the receiver's own Type (PLAN G179).
                next = index.Left;
                return collection.Kind == BoundTypeKind.Slice ? PathStep.SliceElement : PathStep.BorrowedElement;
            case IndexKoto element when HirTables.TypeOf(element.Left)?.Kind == BoundTypeKind.Array && !this.IsSlicing(element):
                next = element.Left;
                return PathStep.ArrayElement;
            case MemberAccessKoto member when !IsGetterResult(member):
                next = member.Left;
                return PathStep.Member;
            case BinaryKoto part when this.IsInlinePart(part):
                next = part.Left;
                return PathStep.InlinePart;
            case IdentifierNameKoto root when Receiver(root) is not null:
                return PathStep.Receiver;
            default:
                return PathStep.Root;
        }
    }

    // SPEC 3.4, 5.2, 13.5.5, 13.7.1, 15.1.5, 15.6.2: whether a whole Place offers Write, the question of an assignment's whole target: a
    // writable root or an inline part of one, an exclusive path, a raw Place, a setter or an indexUniq selection, each prefix decided
    // from its owner prefix's and a stored Field by its own permission (PathFold, Writes); a shared layer anywhere on the path grants
    // Read only. A Temporary Value is none, also parenthesized: it is no Place expression (SPEC 13.7.1, the owner's O-438 (a)). Nor yet
    // is a writable temporary's whole Temporary Place (IsTemporaryPlace): SPEC grants it Write, but no lowering writes it whole, so
    // AccessFailure names the write Unsupported. Nor is a getter result (SPEC 11.5, 3.6), whatever its Property's permission, so no
    // payload of an owning handle it holds offers Write (13.5.5's read-only owning path); a setter's call is its target's own (Writes).
    private bool Writable(Koto node) => this.PathFold(node, []).Writable;

    // Writable's rule for one prefix of a folded path (PathFold): `node`, whose path grants access under the empty assignment, raw when
    // it is a raw Place's root or an inline part of one (SPEC 5.2), owner the prefix it is selected from (Owner).
    private bool Writes(Koto node, SemanticsKind access, bool raw, PathPrefix? owner)
    {
        if (HirTables.Symbol(node)?.Property is { Setter.IsPresent: true } property && IsWriteTarget(node, out _) && (!property.IsStored || !StorageAccess(node, property.Setter)))
        {
            return true; // A setter's call (CallsAccessor's set): its Receiver Expression checks its own capability (rule D).
        }

        if (IsGetterResult(node))
        {
            return false; // SPEC 11.5, 3.6: a getter result's Temporary Place offers no Write, whatever its Property's own permission.
        }

        // SPEC 5.2, 5.7: binding mutability does not decide pointee write permission, nor does any raw Origin (condition 3 of SPEC 5.2.1
        // bounds the access at run time); a safe shared layer inside the pointee does.
        if (raw)
        {
            return access != SemanticsKind.Ref;
        }

        if (HirTables.Symbol(node)?.Kind == BindingSymbolKind.PatternCandidate || access == SemanticsKind.Ref)
        {
            return false; // SPEC 3.4, 15.6.2: a shared layer anywhere on the path grants Read only.
        }

        if (node is ConversionKoto selected && HirTables.Conversion(selected) == ConversionBinding.Follow)
        {
            // SPEC 13.5.5: the referent of uniq/T offers Write; a shared layer on the path bounds it.
            return HirTables.TypeOf(selected.Left)?.Semantics == SemanticsKind.Uniq && this.Owner(owner, selected.Left).Access != SemanticsKind.Ref;
        }

        if (node is ConversionKoto pair && HirTables.Conversion(pair) == ConversionBinding.PairFollow)
        {
            // SPEC 13.5.5 pair layers: the weakest admitted capability. A shared case, or a shared path to the operand, makes the path
            // shared (above); the owner case selects P itself, which a write needs to be a whole Place offering Write (its fold's).
            return (this.PairAdmitted(pair) & SemanticsMask.Owner) == 0 || this.Owner(owner, pair.Left).Writable;
        }

        if (node is ConversionKoto payload && HirTables.Conversion(payload) == ConversionBinding.PayloadFollow)
        {
            return HirTables.TypeOf(payload.Left)?.Semantics switch
            {
                SemanticsKind.ObjUniq => this.Owner(owner, payload.Left).Access != SemanticsKind.Ref,
                SemanticsKind.Obj => this.WritableOwner(payload.Left, this.Owner(owner, payload.Left)),
                _ => false,
            };
        }

        if (node is IndexKoto userIndex && this.IsUserIndex(userIndex))
        {
            return this.IndexerCall(userIndex, true) is not null; // SPEC 4.7.1: an update selects indexUniq.
        }

        if (node is IndexKoto borrowed && this.CollectionBelowLayers(borrowed.Left, HirTables.TypeOf(borrowed.Left)) is not null)
        {
            // SPEC 3.4.3, 4.7.1, 13.5.5: an element of the collection below its receiver's own layers lies, as a stored Field does, in
            // what they reach: on a path that is not shared (above), it offers Write through an exclusive layer, and past layers that keep
            // the owner's path (a pair layer admitting owner) when the receiver's binding permits exclusive acquisition.
            return borrowed.Right is not RangeKoto && !this.IsSlicing(borrowed) && this.AcquirableByBinding(borrowed.Left, this.Owner(owner, borrowed.Left), []);
        }

        if (node is IndexKoto element && this.IsExclusiveArrayElement(element, this.Owner(owner, element.Left).Access))
        {
            return true;
        }

        // SPEC 3.4.3, 4.7, 4.7.1, 15.1.5 (PLAN G203): an element of an owned Tuple, fixed array or Array (IsInlinePart, a Dictionary's
        // entry excluded) is an inline part of its owner's path (PathFold) and offers Write when its owner does, as a Field does
        // below: a mutable static's `State.pair.0` as its `State.point.x`.
        if (node is MemberAccessKoto { Right: NumberLiteralKoto } or IndexKoto && node is BinaryKoto inline && this.IsInlinePart(inline) &&
            HirTables.TypeOf(inline.Left)?.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Array)
        {
            return this.WritableOwner(inline.Left, this.Owner(owner, inline.Left));
        }

        if (node is MemberAccessKoto tupleElement && this.AccessType(tupleElement.Left)?.SafeReferent is { Kind: BoundTypeKind.Tuple })
        {
            var referent = this.ReferentAuthority(tupleElement.Left, this.Owner(owner, tupleElement.Left).Access);
            return this.ExclusiveAccessType(tupleElement.Left, referent)!.Semantics == SemanticsKind.Uniq && this.TryBorrowedTupleElement(tupleElement, out _, out _);
        }

        // SPEC 13.5.5: the receiver's own Type adds no exclusive or shared layer, so the Field lies inline in its storage, past an
        // owning handle or in the owner case of a pair layer too (no member is selected through a raw pointer).
        var field = node is MemberAccessKoto member && HirTables.Symbol(member) is { Property.IsStored: true } ? member : null;
        if (field is not null &&
            this.LayerAuthority(field.Left, []) is null && AdtDef.IsStruct(DeclaringType(HirTables.TypeOf(field.Left))) &&
            Receiver(field.Left) is null && !this.WritableOwner(field.Left, this.Owner(owner, field.Left)))
        {
            return false; // A mutable field still requires a mutable owning root.
        }

        if (HirTables.Symbol(node) is { Kind: BindingSymbolKind.Storage, Scope.Owner: PropertyAccessorKoto syntax })
        {
            var accessor = Accessor(syntax);
            if (accessor.Receiver is { Semantics: not SemanticsKind.Uniq })
            {
                return false;
            }
        }

        return HirTables.Symbol(node) is { } symbol && Reassignable(symbol);
    }

    // SPEC 15.1.5: whether a receiver's own binding permits exclusive acquisition, which storage rooted in a let binding or an owned
    // parameter does not: an exclusive reference (also held in a let binding), or an owner granting Write (WritableOwner: a writable
    // Place, an inline part of a writable root, a writable temporary; a getter result is none, SPEC 11.5). Its path's shared layers are
    // the caller's (ExclusivelyAcquirable, PathFold), and path is its fold.
    private bool AcquirableByBinding(Koto receiver, in PathPrefix path, ReadOnlySpan<PairCase> assignment)
        => this.LayerAuthority(receiver, assignment) == SemanticsKind.Uniq || this.WritableOwner(receiver, path);

    // SPEC 15.1.5, 3.4.1, 3.6: whether the owner a standard projection, a member selection or a payload selects from grants the part
    // Write by its root's permission: a whole Place offering Write (its fold's Writable) or a writable temporary, in whose Temporary
    // Place the part is a Place (WritableTemporary). Path is the owner's fold (PathFold).
    private bool WritableOwner(Koto owner, in PathPrefix path) => path.Writable || this.WritableTemporary(owner);

    // SPEC 3.6, 11.5, 15.1.5: a newly owned temporary, a writable root: a Temporary Value (no Place, IsBarePlace) that is no getter
    // result, or its whole Temporary Place as a Place expression designates it (IsTemporaryPlace). Its callers pass an owner whose own
    // Type adds no layer (a borrow value's referent keeps the capability its layer gives: LayerAuthority, PathAuthority) or test a
    // shared path first.
    private bool WritableTemporary(Koto node) => this.IsTemporaryPlace(node) || (!this.IsBarePlace(node) && !IsGetterResult(node));

    // SPEC 13.5.5, 3.6: whether a Place expression designates a writable temporary's whole Temporary Place: a pair layer's selection
    // whose weakest case keeps the operand's own path (PairAuthority: the owner case selects P itself) of a writable temporary.
    private bool IsTemporaryPlace(Koto node)
        => KotoHelper.UnwrapParentheses(node) is ConversionKoto pair && HirTables.Conversion(pair) == ConversionBinding.PairFollow &&
            PairAuthority(this.PairAdmitted(pair)) is null && this.WritableTemporary(pair.Left);

    // SPEC 3.4.3, 13.5.5, 15.6.2: the layer a Place's own Type adds to a path below the Place: Ref when its reference layers pass a
    // shared one, Uniq when they pass an exclusive reference or objuniq view, none for an owned Type or an owning obj handle (whose
    // path keeps its root's capability). A pair layer adds the weakest of its cases under the case assignment (PairAuthority).
    private SemanticsKind? LayerAuthority(Koto place, ReadOnlySpan<PairCase> assignment)
    {
        SemanticsKind? authority = null;
        for (var type = HirTables.TypeOf(KotoHelper.UnwrapParentheses(place)); BelowLayer(type) is { } below; type = below)
        {
            var layer = this.LayerStep(place, type!, assignment, out _);
            if (SharedLayer(layer))
            {
                return SemanticsKind.Ref;
            }

            authority = layer is SemanticsKind.Uniq or SemanticsKind.ObjUniq ? SemanticsKind.Uniq : authority;
        }

        return authority;
    }

    // SPEC 3.4.3, 13.5.5, 15.6.2: whether the outer layer of a Place's own Type grants shared access only (a pair layer by its weakest
    // case, LayerStep): the write and exclusive-use test of a receiver's own layer.
    private bool SharesOwnLayer(Koto place)
        => HirTables.TypeOf(KotoHelper.UnwrapParentheses(place)) is { } type && BelowLayer(type) is not null && SharedLayer(this.LayerStep(place, type, [], out _));

    // SPEC 3.4.3, 13.5.5: the cases of the layers a Place's own Type adds to a path below the Place: a pair layer's cases under the case
    // assignment and any other layer's Semantics; None for a Type without a layer.
    private SemanticsMask LayerCases(Koto place, ReadOnlySpan<PairCase> assignment)
    {
        var cases = SemanticsMask.None;
        for (var type = HirTables.TypeOf(KotoHelper.UnwrapParentheses(place)); BelowLayer(type) is { } below; type = below)
        {
            _ = this.LayerStep(place, type!, assignment, out var layerCases);
            cases |= layerCases;
        }

        return cases;
    }

    // SPEC 3.4.3, 8.15.2, 13.5.5: one layer of a Place's own Type, the step LayerAuthority and LayerCases walk: its cases (a pair
    // layer's under the case assignment, PairCase.Cases; any other layer's Semantics) and what it adds to the path (a pair layer the
    // weakest of its cases, PairAuthority; any other layer its Semantics).
    private SemanticsKind? LayerStep(Koto place, BoundType layer, ReadOnlySpan<PairCase> assignment, out SemanticsMask cases)
    {
        if (!TryPairLayer(layer, out _, out _))
        {
            cases = layer.Semantics.ToMask();
            return layer.Semantics;
        }

        cases = PairCase.Cases(assignment, layer.Symbol!, this.LayerAdmitted(layer));
        return PairAuthority(cases);
    }

    // SPEC 3.4, 15.1.5: the one diagnostic for a capability that a Place's path denies. A shared layer grants Read only, an
    // exclusive reference grants Read and Write but not Take, as no case of a pair layer does (SPEC 13.5.5; only a pair layer adds the
    // owner case), a writable part of a special receiver that SPEC lends exclusively but its row does not yet is unsupported
    // (Receiver, SPEC 6.3.4), as is a write of a writable temporary's whole Temporary Place, which no lowering writes yet
    // (IsTemporaryPlace, SPEC 13.5.5), and otherwise the binding itself forbids the access, also through a selection whose receiver
    // it cannot exclusively acquire, or an object payload offers no Take. `layers` are the cases of the layers the path passes
    // (PathFold).
    private BindingRequirement AccessFailure(Koto target, out SemanticsMask layers, bool take = false)
    {
        var path = this.PathFold(target, []);
        layers = path.Grant.Layers;
        return path.Grant.Authority switch
        {
            SemanticsKind.Ref => BindingRequirement.SharedPathAccess,
            SemanticsKind.Uniq when take => BindingRequirement.ExclusivePathTake,
            _ when take && (path.Grant.Layers & SemanticsMask.Owner) != 0 => BindingRequirement.ExclusivePathTake,
            SemanticsKind.Owner when !take && this.ReceiverOfPart(target) is { LendsFields: false } && path.Writable => BindingRequirement.Unsupported,
            SemanticsKind.Owner when !take && this.IsTemporaryPlace(target) => BindingRequirement.Unsupported,
            _ => BindingRequirement.InvalidAssignment,
        };
    }

    // SPEC 15.1.5, 13.5.5: only an owned root and its inline parts offer Take, whether the binding permits exclusive acquisition or
    // not: no path past a layer of a receiver's own Type (a reference, object handle or view, or pair layer) or a guard candidate does.
    private bool OffersTake(Koto source)
    {
        var place = KotoHelper.UnwrapParentheses(source);
        if (this.IsRawPlace(place))
        {
            return !this.ReachedThroughShared(place); // SPEC 5.2.3, 5.7: a raw Place offers Take unless a safe shared layer inside it denies.
        }

        return !this.IsBarePlace(place) || this.PathFold(place, []).Grant is { Authority: SemanticsKind.Owner, Layers: SemanticsMask.None };
    }

    // SPEC 14.2.4, 5.2.3: whether an explicit discard destroys its operand's Place in place: an operand `P@move`, parenthesized or not,
    // a Transfer (its plan row's conversion, which CompleteTransfer sets only after OffersTake allowed the Take) through OffersTake's raw
    // branch (IsRawPlace), which transfers nothing. The HIR publisher writes it as the discard's plan row Flag
    // (HirTables.DestroysInPlace).
    private bool DestroysInPlace(DiscardKoto discard)
        => KotoHelper.UnwrapParentheses(discard.Operand) is ConversionKoto transfer &&
            HirTables.Conversion(transfer) == ConversionBinding.Transfer && this.IsRawPlace(transfer.Left);

    // SPEC 3.5, 8.3.3 (PLAN G2331): the site of the Copy that `use` makes of `source`: a bare Place's acquisition is judged again once every
    // body is bound (CheckTransfers), a Temporary Value's Copy is judged here alone.
    private QuerySite CopySite(Koto use, Koto source) => this.IsBarePlace(source) ? QuerySite.Owing(use, source) : use;

    // SPEC 3.5: a bare Place, as opposed to a Temporary Value or an explicit @ operation. Only a Place's
    // acquisition is restricted by the lending rule; a temporary transfers its ownership freely. SPEC 3.4.1, 5.2: a raw Place is a Place.
    private bool IsBarePlace(Koto source)
    {
        source = KotoHelper.UnwrapParentheses(source);
        return IsStaticField(source) || IsRawRoot(source) || source switch
        {
            IdentifierNameKoto => HirTables.Symbol(source)?.Kind is BindingSymbolKind.Local or BindingSymbolKind.Parameter or BindingSymbolKind.Storage or BindingSymbolKind.Capture or BindingSymbolKind.PatternCandidate,
            ConversionKoto selected when HirTables.Conversion(selected) is ConversionBinding.Follow or ConversionBinding.PayloadFollow or ConversionBinding.PairFollow => true, // SPEC 13.5.5: a selected referent is a Place.
            MemberAccessKoto member => DeclaringType(this.AccessType(member.Left)) is var declaring &&
                ((HirTables.Symbol(member)?.Property is { Getter.IsStandard: true } && AdtDef.IsStruct(declaring)) || declaring?.Kind == BoundTypeKind.Tuple),
            // SPEC 4.7.1: a user index publishes a Place, whatever its key; a range selection of a sequence is a value (SPEC 4.8.2).
            IndexKoto index => this.IsUserIndex(index) || (!this.IsSlicing(index) &&
                (HirTables.TypeOf(index.Left)?.Kind is BoundTypeKind.FixedArray or BoundTypeKind.Slice or BoundTypeKind.Array or BoundTypeKind.Dictionary ||
                this.CollectionBelowLayers(index.Left, HirTables.TypeOf(index.Left)) is not null)),
            _ => false,
        };
    }

    // SPEC 3.4, 3.6, 10.2: a Temporary Value, which a borrow materializes once in a Temporary Place with the ordinary temporary
    // lifetime: an operand whose root, through parentheses and inline parts (both keep a Place's classification, SPEC 3.4, 4.7.1), is
    // no Place (IsBarePlace), such as a call result, a Case construction, a callable value or a getter
    // result; a part of it is lent shared with it. A writable temporary (WritableTemporary) is lent exclusively here as a whole, when
    // spelled or as a Receiver Expression (SPEC 7.3, 15.1.5); its parts are LendsPlace's (LendsOwner), which adds their Property
    // permissions (SPEC 11.2); a getter result is lent only shared (SPEC 11.5).
    private bool BorrowableTemporary(Koto source, bool exclusive, bool spelled, bool fixedExpectation)
    {
        var unwrapped = KotoHelper.UnwrapParentheses(source);
        var root = unwrapped;
        while (root is BinaryKoto part && !IsGetterResult(part) && this.IsInlinePart(part))
        {
            root = KotoHelper.UnwrapParentheses(part.Left);
        }

        // SPEC 15.6.2, 5.7: as for a Place, a shared layer on the path, a raw pointer's included, denies an exclusive borrow.
        var inline = unwrapped is BinaryKoto stored && this.IsSyntax(stored);
        return !this.IsBarePlace(root) &&
            (!exclusive || (spelled && !inline && this.WritableTemporary(root) && !this.ReachedThroughShared(unwrapped))) &&
            (fixedExpectation || (HirTables.TypeOf(source) is { } temporary && !ReferenceEquals(temporary, BoundType.Never)));
    }

    // SPEC 3.4.2, 13.5.5, 13.5.6: whether an object view lends its object in a mode, as BorrowablePlace says of a slot: a Reborrow's
    // lending point is the object, not the slot storing the view, so `objuniq/T` lends exclusively also from a `let` slot unless a shared
    // layer on its path denies (SPEC 15.6.2), and any view lends shared.
    private bool LendsView(Koto source, BoundType view, bool exclusive)
        => !exclusive || (view.Semantics == SemanticsKind.ObjUniq && !this.ReachedThroughShared(source));

    // SPEC 13.5.5, 13.5.6, 15.6.2: one step of the lending fold past an owning handle, beside LendsOwner and LendsPart: whether SPEC lends
    // the handle's object or payload, from the handle Place's prefix fold in the mode (`lent`, with the static Field at its root) or a
    // Temporary Value materialized for the operation; the handle's own authority (shared for rc and arc) is the caller's. Only the fold
    // (Lends) calls it; a whole Place's verdict is OwnedLending, whose receiver None is this step at the Place (D-1573).
    private bool LendsHandle(Koto source, in PathLend lent, out Koto? staticRoot)
    {
        staticRoot = lent.StaticRoot;
        return lent.Lends || this.BorrowableTemporary(source, lent.Exclusive, true, false);
    }

    // SPEC 15.6.2, PLAN P42: whether Binding lends a Place to a written Borrow: as SPEC does (LendsPlace), except a Place rooted at a
    // mutable static Field, whose Loans no analysis models yet (BorrowFailure names the Borrow unsupported). An implicit Borrow belongs to an
    // operation that selection may still discard, so it is lent as SPEC lends it and reported once final (JudgeSelectedInput).
    private bool BorrowablePlace(Koto source, BindingScope scope, bool exclusive)
        => this.LendsPlace(source, scope, exclusive, out var staticRoot) && staticRoot is null;

    // SPEC 15.1.5 (the lending rule, exclusive acquisition), 13.5.6, 7.3, 10.2: the one lending verdict of an owned input, a value's or
    // an object handle's, borrowed in a mode, written (AdaptInput's reference-slot arm, ExplicitAdaptations' borrowing case) or implicit
    // (AdaptInput, AdaptObjectBorrow). A written Borrow outside a Receiver Expression is lent as Binding lends its Place
    // (BorrowablePlace), an implicit one, a receiver's included, as SPEC does (LendsPlace), otherwise a Temporary Value as
    // BorrowableTemporary admits it (spelled when written or a receiver). None: lent as is; ExclusiveBorrowRequired: an implicit exclusive
    // borrow outside a receiver, lent only when spelled; an implicit exclusive acquisition of a Place the rule denies fails as its
    // written twin does (SPEC 7.3.3: writing the operation means the same; AccessFailure), except that outside a receiver a limit
    // (Unsupported: the spelled form is valid and meets the limit) leaves the missing spelling as the error; null: nothing is lent (a
    // written Borrow, whose own check records it, or a Temporary Value).
    private BindingRequirement? OwnedLending(Koto source, BindingScope scope, bool exclusive, bool explicitBorrow, bool receiver, bool fixedExpectation)
    {
        var written = explicitBorrow && !receiver;
        if (written ? this.BorrowablePlace(source, scope, exclusive) : this.LendsPlace(source, scope, exclusive, out _))
        {
            return exclusive && !explicitBorrow && !receiver ? BindingRequirement.ExclusiveBorrowRequired : BindingRequirement.None;
        }

        if (this.BorrowableTemporary(source, exclusive, explicitBorrow || receiver, fixedExpectation))
        {
            return BindingRequirement.None;
        }

        if (!exclusive || explicitBorrow || !this.IsBarePlace(source))
        {
            return null;
        }

        var denial = this.AccessFailure(source, out _);
        return denial == BindingRequirement.Unsupported && !receiver ? BindingRequirement.ExclusiveBorrowRequired : denial;
    }

    // SPEC 15.6.2, 15.6.4: the one diagnostic for a written Borrow of a Place Binding does not lend (BorrowablePlace): one that SPEC
    // lends but whose root is a mutable static Field is unsupported; otherwise an exclusive borrow names the capability its path denies
    // (AccessFailure) and a shared one InvalidAssignment.
    private BindingRequirement BorrowFailure(Koto place, BindingScope scope, bool exclusive)
        => (this.LendsPlace(place, scope, exclusive, out var staticRoot) && staticRoot is not null, exclusive) switch
        {
            (true, _) => BindingRequirement.Unsupported,
            (_, true) => this.AccessFailure(place, out _),
            _ => BindingRequirement.InvalidAssignment,
        };

    // SPEC 15.6, 15.6.2, PLAN P42: whether an implicit Borrow (a Borrow, base borrow or payload projection in a mode) of `source` lends a
    // Place whose path SPEC roots at a mutable static Field, whose Loans no analysis models yet: a selected input's limit (JudgeSelectedInput).
    private bool BorrowsStaticRoot(Koto source, ArgumentOperationKind kind, SemanticsKind mode)
        => kind is ArgumentOperationKind.Borrow or ArgumentOperationKind.BaseBorrow or ArgumentOperationKind.PayloadProjection &&
            this.LendsPlace(source, this.ConstraintScope(source), IsExclusive(mode), out var staticRoot) && staticRoot is not null;

    // SPEC 3.4.3, 13.5.5, 15.1.5: whether SPEC lends a Place in a mode, and staticRoot, the mutable static Field or static storage at the root
    // of the path that lends it (SPEC 15.6.2: through inline parts, elements and an owning handle's payload, an own step), if any; a
    // node, not a bool, as the structure limits leave this member one bool parameter, the mode (LendFold, Lends).
    private bool LendsPlace(Koto source, BindingScope scope, bool exclusive, out Koto? staticRoot)
    {
        var lent = this.LendFold(source, scope, exclusive);
        staticRoot = lent.StaticRoot;
        return lent.Lends;
    }

    // LendsPlace's rule for one prefix of a lending fold (LendFold): `node`, whose path is `path`, lent in the mode, with staticRoot;
    // owner the prefix it is selected from (LentOwner). Below a pair layer it asks PairCapability and drops the static root: a
    // static's Type may have one (`Option<s/T>` in a group inside `Cell<s/T>`), whose declaration is P42's limit (InstanceCollector's
    // CheckStatic) and whose uses have the declaration's Type, not the occurrence's (PLAN G3224).
    private bool Lends(Koto node, in PathPrefix path, PathLend? owner, BindingScope scope, bool exclusive, out Koto? staticRoot)
    {
        staticRoot = null;
        if (exclusive && path.Access == SemanticsKind.Ref)
        {
            return false; // SPEC 15.6.2: a shared layer anywhere on the path denies an exclusive borrow.
        }

        if (IsRawRoot(node))
        {
            return true; // SPEC 5.2.2, 5.7: a raw Place is lent in either mode, never as static storage; only a safe shared layer inside it denies (above).
        }

        if (node is ConversionKoto followed && HirTables.Conversion(followed) == ConversionBinding.Follow)
        {
            // SPEC 13.5.5: the referent of uniq/T offers Read and Write, that of ref/T Read only; a shared layer
            // anywhere on the path bounds the capability to shared access.
            return !exclusive || (HirTables.TypeOf(followed.Left)?.Semantics == SemanticsKind.Uniq && this.LentOwner(owner, followed.Left, scope, exclusive).Path.Access != SemanticsKind.Ref);
        }

        if (node is ConversionKoto pair && HirTables.Conversion(pair) == ConversionBinding.PairFollow)
        {
            // SPEC 13.5.5: the weakest admitted capability.
            return this.PairCapability(this.PairAdmitted(pair), pair.Left, this.LentOwner(owner, pair.Left, scope, exclusive));
        }

        if (node is ConversionKoto payload && HirTables.Conversion(payload) == ConversionBinding.PayloadFollow)
        {
            // SPEC 13.5.5, 15.6.2: an owning path inherits the root's mutability, the payload of an owning handle extending the handle
            // Place's path (lent with it, or with the Temporary Value holding it); rc/arc/objref paths are shared.
            var handle = HirTables.TypeOf(payload.Left)!;
            var lent = this.LentOwner(owner, payload.Left, scope, exclusive);
            return handle.Semantics switch
            {
                SemanticsKind.ObjRef => !exclusive,
                SemanticsKind.ObjUniq => !exclusive || lent.Path.Access != SemanticsKind.Ref,
                SemanticsKind.Obj => this.LendsHandle(payload.Left, lent, out staticRoot),
                _ => !exclusive && this.LendsHandle(payload.Left, lent, out staticRoot),
            };
        }

        if (node is IndexKoto userIndex && this.IsUserIndex(userIndex))
        {
            return !exclusive || this.IndexerCall(userIndex, true) is not null; // SPEC 4.7.1
        }

        if (node is IndexKoto { Left: { } indexed } && HirTables.TypeOf(indexed) is { Kind: BoundTypeKind.Slice })
        {
            return !exclusive;
        }

        if (node is IndexKoto index && this.CollectionBelowLayers(index.Left, HirTables.TypeOf(index.Left)) is { } collection)
        {
            // SPEC 3.4.3, 4.8.2, 13.5.5: lent past every layer of its receiver's own Type, as a stored Field (LendsPart); a Slice's
            // element shared.
            return collection.Kind == BoundTypeKind.Slice ? !exclusive : this.LendsPart(index.Left, owner, scope, exclusive, out staticRoot);
        }

        if (node is MemberAccessKoto element && this.TryBorrowedTupleElement(element, out _, out _))
        {
            return this.LendsPart(element.Left, owner, scope, exclusive, out staticRoot); // A Tuple element through its receiver's layers.
        }

        if (HirTables.Symbol(node)?.Property is { } property)
        {
            if (!property.Getter.IsStandard || !this.Accessible(property.Symbol, scope, property.Getter.Access, node is MemberAccessKoto readAccess ? HirTables.TypeOf(readAccess.Left) : null))
            {
                return false;
            }

            if (exclusive && (!property.Setter.IsStandard || !this.Accessible(property.Symbol, scope, property.Setter.Access, node is MemberAccessKoto writeAccess ? HirTables.TypeOf(writeAccess.Left) : null)))
            {
                return false;
            }

            // SPEC 15.6.2: a static Field, qualified or in its group, is a root Place, lent as its accessors allow (above).
            if (IsStaticField(node))
            {
                staticRoot = MutableStatic(node);
                return true;
            }

            if (node is MemberAccessKoto access)
            {
                // SPEC 15.1.5: a special receiver lends its own initialized Fields as its row says, although the receiver itself is
                // not an assignable binding (Receiver).
                if (Receiver(access.Left) is { } special)
                {
                    return !exclusive || special.LendsFields;
                }

                // SPEC 13.5.5, 15.6.2: a payload Field extends the handle Place's path, exclusively only through an exclusive payload.
                if (HirTables.TypeOf(access.Left)?.HandleMode is { } handle)
                {
                    return (!exclusive || handle.ExclusivePayload) &&
                        this.LendsHandle(access.Left, this.LentOwner(owner, access.Left, scope, exclusive), out staticRoot);
                }

                return this.LendsPart(access.Left, owner, scope, exclusive, out staticRoot);
            }

            return true;
        }

        if (node is BinaryKoto part && this.IsInlinePart(part))
        {
            return this.LendsOwner(part.Left, this.LentOwner(owner, part.Left, scope, exclusive), out staticRoot);
        }

        // A closure environment binding is a Place of its own (SPEC 7.7.2), borrowable like a local; a static Property's storage outside
        // its accessor's function is a static root (StaticStorageAccess).
        if (node is not IdentifierNameKoto || !this.IsBarePlace(node) || (exclusive && !path.Writable))
        {
            return false;
        }

        staticRoot = HirTables.Symbol(node) is { } symbol && StaticStorageAccess(symbol, scope) ? MutableStatic(node) : null;
        return true;
    }

    // SPEC 3.4.1, 3.4.2, 3.6, 15.1.5: whether the owner of a standard projection lends the part in a mode: a Place it lends (lent, its
    // lending fold, LendFold) or a writable temporary, in whose Temporary Place the part is a Place (WritableTemporary), as WritableOwner
    // grants it Write.
    private bool LendsOwner(Koto owner, in PathLend lent, out Koto? staticRoot)
    {
        staticRoot = lent.StaticRoot;
        return lent.Lends || this.WritableTemporary(owner);
    }

    // SPEC 3.4.3, 13.5.5: whether a stored Field, a Tuple element or an element of the collection below them (Lends) is lent in a mode
    // past every layer of its receiver's own Type (one or several, as selection reached it; PLAN G1122): past an exclusive layer, a pair
    // layer admitting only uniq included, in either mode; past another reference, view or raw pointer shared; an owned receiver, also
    // past a pair layer admitting owner, as the receiver Place lends it (owner, the receiver's prefix in the lending fold: LentOwner). A
    // shared layer on the path above the receiver is the fold's (Lends).
    private bool LendsPart(Koto receiver, PathLend? owner, BindingScope scope, bool exclusive, out Koto? staticRoot)
    {
        staticRoot = null;
        return this.LayerAuthority(receiver, []) == SemanticsKind.Uniq ||
            (HirTables.TypeOf(receiver)?.Kind == BoundTypeKind.Semantics ? !exclusive : this.LendsOwner(receiver, this.LentOwner(owner, receiver, scope, exclusive), out staticRoot));
    }

    // The forms of one path step (NextPathStep).
    private enum PathStep : byte
    {
        // The root: a local, parameter, capture or static, a Temporary Value, a getter result or any other node no step selects from.
        Root,

        // A guard candidate (SPEC 14.8.3).
        Candidate,

        // The receiver `self` of a constructor or destructor (Receiver).
        Receiver,

        // The referent of a ref/uniq reference or the payload of an object handle or view (@follow).
        Follow,

        // The pointee of a raw pointer, `*p` or `p[n]` (SPEC 5.2), which PathAuthority treats as a root.
        RawFollow,

        // The target of a pair layer (@follow, SPEC 13.5.5).
        PairFollow,

        // A user index's element Place (SPEC 4.7.1).
        UserIndex,

        // A Slice element, through the Slice or every layer of its receiver's own Type (SPEC 4.8.2, CollectionBelowLayers).
        SliceElement,

        // An element of a fixed array, Array or Dictionary reached through every layer of its receiver's own Type (CollectionBelowLayers).
        BorrowedElement,

        // An element of an owned Array, not a range selection (SPEC 4.7.1).
        ArrayElement,

        // A member reached through every layer of its receiver's own Type (SPEC 3.4.3).
        Member,

        // Any other inline part ElementAccess selects in place (a fixed-array or Tuple element), on its owner's path.
        InlinePart,
    }

    // What a Place's path grants (PathFold; SPEC 3.4.3, 13.5.5, 15.1.5): Authority, the access its layers grant (Owner, Uniq or Ref);
    // Denied, whether a selection on it (a user index or an Array element, SPEC 4.7.1) needs its receiver exclusively acquired where the
    // receiver's binding denies that, so that the selection shares the element for writes and exclusive borrows; Layers, the cases of
    // the layers of receivers' own Types it passes (LayerCases), None on a shared grant (Shared: no Take reads them past a shared layer,
    // AccessFailure). Each pair layer is read under the query's case assignment.
    private readonly record struct PathGrant(SemanticsKind Authority, bool Denied, SemanticsMask Layers)
    {
        internal static readonly PathGrant Owner = new(SemanticsKind.Owner, false, SemanticsMask.None);

        internal static readonly PathGrant Shared = new(SemanticsKind.Ref, false, SemanticsMask.None);

        // The access the path grants (PathAuthority): Ref also where a selection's receiver binding denies the exclusive acquisition.
        internal SemanticsKind Access => this.Denied ? SemanticsKind.Ref : this.Authority;
    }

    // One prefix of a Place's path, folded from its root (PathFold): Grant under the query's case assignment; Access, the path's access
    // under the empty assignment (ReachedThroughShared's reading); Raw, whether the prefix is a raw Place's root or an inline part of
    // one (SPEC 5.2); Writable, whether it offers Write (Writes).
    private readonly record struct PathPrefix(PathGrant Grant, SemanticsKind Access, bool Raw, bool Writable);

    // One prefix of a lending fold (LendFold): its path (PathFold's prefix), the query's mode, whether SPEC lends it in that mode, and
    // the static Field or static storage at the root of the path that lends it (LendsPlace).
    private readonly record struct PathLend(PathPrefix Path, bool Exclusive, bool Lends, Koto? StaticRoot);
}
