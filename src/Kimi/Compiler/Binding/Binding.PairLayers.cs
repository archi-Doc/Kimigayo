// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The admitted set of every pair layer followed in this pass (SPEC 13.5.5), keyed by the @follow node.
    private readonly PairFollowRows pairFollows;

    // Receivers whose stored pair layer selection follows implicitly (SPEC 3.4.3, 7.3), with their admitted sets.
    private readonly ImplicitPairFollowRows implicitPairFollows;
    private int termWalks;

    /// <summary>Gets the steps the walks of one Type's parts took in the latest pass (PLAN G647): a layer (ref, uniq or pair) followed by
    /// LayersTerminal, a layer followed by PairSubject, PairTerminal, FormedApplication or SharedReferenceThroughLayers, a part entered
    /// by AddTypeClauseObligations, SolveOmittedOrigins, Occurs, Holds, Borrows or CExchangeable, a part a selected call's fit reads
    /// (FormCallFitRows), a part that Infer or MatchInputOrigins compares part by part, and an owner-case level of the bare Reborrow rule (ReborrowedType); read by the scaling tests.</summary>
    internal int TermWalkWork => this.termWalks;

    /// <summary>Decomposes a pair layer (SPEC 13.5.5): the original <c>s/T</c>, stored as the pair's whole Type, an annotated
    /// occurrence of it (<c>s{a}/T</c>, SPEC 8.1.2), or an application <c>s/U</c> to another Type. The pair target <c>T</c>
    /// alone is not a pair layer. The layer's own Symbol is its binder, the key of a Semantics case and the scope of its premises.</summary>
    /// <param name="type">The normalized Type.</param>
    /// <param name="whole">The pair's whole Type, which carries the Semantics premises.</param>
    /// <param name="target">The direct target.</param>
    /// <returns>Whether <paramref name="type"/> is a pair layer.</returns>
    internal static bool TryPairLayer(BoundType? type, out BoundType whole, out BoundType target)
    {
        if (type is { Kind: BoundTypeKind.Parameter, Symbol: { Kind: BindingSymbolKind.SemanticsTarget, WholeType: { } original, Type: { } projection } })
        {
            whole = original;
            target = projection;
            return true;
        }

        if (type is { Kind: BoundTypeKind.SemanticsApplication, Symbol.WholeType: { } pair, Components.Count: 1 })
        {
            whole = pair;
            target = type.Components[0];
            return true;
        }

        // BoundType.IsAbstractType excludes a pair's own Type by its symbol alone, so every such Type decomposes above.
        if (type is { Kind: BoundTypeKind.Parameter, Symbol.Kind: BindingSymbolKind.SemanticsTarget })
        {
            throw new InvalidOperationException($"The pair `{type}` has no whole Type or target (InternalInvariant).");
        }

        whole = target = null!;
        return false;
    }

    // SPEC 8.1.1, 13.5.5, 15.2.3 (PLAN G2134): the parts a well-formedness walk reads below a Type: a pair layer's one target in either
    // representation (TryPairLayer: an original's projection, an application's component), none of an abstract Type, whose owned atom
    // stands for its Origins (OwnedOrigin: a projection's subject is no part of its value), every other Type's components.
    internal static int PartCount(BoundType type) => TryPairLayer(type, out _, out _) ? 1 : type.IsAbstractType ? 0 : type.Components.Count;

    internal static BoundType Part(BoundType type, int i) => TryPairLayer(type, out _, out var target) ? target : type.Components[i];

    /// <summary>Gets the admitted set of the pair layer a <c>@follow</c> node follows, or None for any other node.</summary>
    /// <param name="node">A <c>@follow</c> conversion.</param>
    /// <returns>The admitted Semantics, a subset of owner, ref and uniq; a node of the frozen library is refused (EnsurePassNode).</returns>
    internal SemanticsMask PairAdmitted(Koto node)
    {
        EnsurePassNode(node, nameof(this.PairAdmitted));
        return this.pairFollows.GetValueOrDefault(node);
    }

    /// <summary>Gets the admitted set of a pair layer that selection follows implicitly at a receiver (SPEC 3.4.3, 7.3), or None.</summary>
    /// <param name="node">The receiver operand whose stored pair layer is followed.</param>
    /// <returns>The admitted Semantics, a subset of owner, ref and uniq; a node of the frozen library is refused (EnsurePassNode).</returns>
    internal SemanticsMask ImplicitPairAdmitted(Koto node)
    {
        EnsurePassNode(node, nameof(this.ImplicitPairAdmitted));
        return this.implicitPairFollows.GetValueOrDefault(node);
    }

    /// <summary>Gets the terminal target below every qualifying pair layer of a node's Type (SPEC 13.5.5), or null when
    /// its Type is no qualifying pair layer.</summary>
    /// <param name="node">A pair Subject or receiver.</param>
    /// <returns>The Type the followed layers end in.</returns>
    internal BoundType? PairTerminalOf(Koto node)
        => HirTables.TypeOf(node) is { } type && this.ConstraintScope(node) is var scope && this.FollowablePair(type, scope, out var target) is { } admitted &&
            admitted != SemanticsMask.None ? this.PairTerminal(target, scope) : null; // A published part admits a case.

    /// <summary>Gets the View Target an object layer designates through stored references (SPEC 3.4.3, 13.5.5): a concrete handle's or
    /// view's, or a pair layer's in every case (<see cref="ObjectCases"/>); null for any other Type.</summary>
    /// <param name="type">A complete Type.</param>
    /// <param name="at">The node whose scope gives a pair layer's admitted set.</param>
    /// <returns>The View Target, or null.</returns>
    internal BoundType? ViewTarget(BoundType? type, Koto at)
    {
        while (TyCtxt.IsStoredReference(type))
        {
            type = type!.SafeReferent;
        }

        return type is not null && this.ObjectCases(type, this.ConstraintScope(at), out var view) != SemanticsMask.None ? view : null;
    }

    /// <summary>Gets the Semantics of a shared borrow of a stored value (SPEC 4.7.1, 10.2): `ref` of an owned value or a stored `uniq`,
    /// `objref` of an object layer in every case (<see cref="ObjectCases"/>; a shared view is Copy and never asks); null otherwise.</summary>
    /// <param name="stored">The stored Type.</param>
    /// <param name="at">The node whose scope gives a pair layer's admitted set.</param>
    /// <returns>The borrow's Semantics, or null.</returns>
    internal SemanticsKind? SharedBorrowSemantics(BoundType stored, Koto at) => stored.Semantics switch
    {
        SemanticsKind.Owner or SemanticsKind.Uniq => SemanticsKind.Ref,
        SemanticsKind.ObjRef => null,
        _ => this.ObjectCases(stored, this.ConstraintScope(at), out _) != SemanticsMask.None ? SemanticsKind.ObjRef : null,
    };

    // The pair, as PairBinder.Target names it, that `type` is an occurrence of over its own target (`t/X`, annotated or not); else null.
    private static BindingSymbol? OwnLayer(BoundType? type) => type is { Kind: BoundTypeKind.Parameter, Symbol: { Kind: BindingSymbolKind.SemanticsTarget } target } ? target : null;

    // Whether a call finds a slot by the layer `type` (FrameSlot): one of a binder of the declaration whose header, `scope`, writes it.
    private static bool IsCallSlot(BoundType type, BindingScope scope, TypePosition position)
        => position is TypePosition.Parameter or TypePosition.Result or TypePosition.InstanceStorage or TypePosition.Explicit &&
            scope.Owner is FunctionKoto { IsAnonymous: false } or StructKoto or EnumKoto && FrameSlot(CallSlotOwner(scope.Owner), type.Symbol!.Root) >= 0;

    // SPEC 8.2.3 Structure: a pair is its target exactly when its binder admits owner alone in this view, at every position that names the binder (`t/W<t/U>` is `W<U>`).
    // A Contract proof and its evidence must see the same target even in a scope without Type identity premises.
    private BoundType OwnerTarget(BoundType type, BindingScope scope)
    {
        while (this.IsItsTarget(type, scope, out _))
        {
            type = this.CaseType(type, [new(type.Symbol!, SemanticsKind.Owner)]);
        }

        return type;
    }

    // SPEC 8.1.1, 8.2.3 Structure, 13.5.5 (PLAN G1696, G2467): the Type that `type`, written or read in `scope`, is there: a layer `s/U` whose binder
    // admits one Semantics `k` is `k/U` (Form: `U` itself for owner), so whatever takes a Type apart, a pair slot's split first, meets no such layer.
    // Its parts have been read so. Its readers are the entries of a Type into a scope: where it is written (BindType, and Written for a signature), where it is
    // read there (ContractTypeCore, for a body or a relation ReadHeads, and a class's Target), where a premise's pattern meets a Type so read (PatternPart)
    // and where a call forms a layer: a callee's under the caller's pair (LayerUnder) and one that the callee's own clauses decide (CalleeHead).
    // A Type written in an outer scope, where the binder is open, is read again in one whose premises hold more: a member's or a requirement's
    // (DeclaredImage), a conformance path's reference (ReferenceOf), a premise (ReadsView), a base's argument (ComputeInheritedConformances). What a slot
    // took apart before that stays so: LimitSplits records it, and ReadsParentsOtherwise a conformance whose parents were taken from it. The header of the
    // declaration whose binder it is keeps the layer (IsCallSlot), but for owner alone, since a call finds a slot by it and takes what is matched there as
    // evidence of its binder; and the original `s/T`, which carries the binder's premises, stays wherever it is written, under owner alone too (PLAN G4044).
    private BoundType WithHead(BoundType type, BindingScope scope)
        => TryPairLayer(type, out var whole, out var target) && this.HeadOf(whole, scope) is { } head && (head != SemanticsKind.Owner || type.Kind == BoundTypeKind.SemanticsApplication)
            ? this.Form(head, target, this.OuterOrigin(type)) : type;

    // The same for a declared Type that a body or a relation reads, at every depth (ContractTypeCore).
    [return: NotNullIfNotNull(nameof(type))]
    private BoundType? ReadHeads(BoundType? type, BindingScope scope)
        => type is { ContainsPairLayer: true } ? this.types.Unrested(this.ContractType(type, scope)) : type;

    // SPEC 8.2.3's pair row: the one Semantics that a pair's binder admits in this view, or that the premises prove what it is bound to has
    // (`X is ObjectPayload`, `t is owner` of a bare `U`; ResultSemantics); null where the head is undetermined.
    private SemanticsKind? HeadOf(BoundType whole, BindingScope scope)
        => this.ResultSemantics(whole, scope, QuerySite.Nested) is var left && left.IsSingle() ? (SemanticsKind)BitOperations.TrailingZeroCount((uint)left) : null;

    // SPEC 8.1.1, 8.2.3: whether a Type is an application `s/U` to a target other than the pair's own in this view. There the owner case is U,
    // whose own outer layer shows. Over the pair's own target, U of its structure here (no Origin decides a layer, and a local's regions differ),
    // the layer is the whole `W`: s is its outer Semantics in every case, since in the owner case T is `W` itself, an owner Type.
    private bool AppliesToOther(BoundType type, BindingScope scope)
        => type is { Kind: BoundTypeKind.SemanticsApplication, Symbol: { } pair, Components: [var target] } && !(pair.Type is { } own && this.SameStructuralPart(target, this.CallableContractType(own, scope)));

    // Whether a Type is a pair layer that is its target in this view.
    private bool IsItsTarget(BoundType type, BindingScope scope, out BoundType target)
        => TryPairLayer(type, out var whole, out target) && this.HeadOf(whole, scope) == SemanticsKind.Owner;

    /// <summary>Gets the object Semantics a Type takes in every case and the View Target they share (SPEC 3.4.3, 8.1.1, 8.15.2): a
    /// concrete object handle's or borrow's own, and a pair layer's admitted set where it lies in the object family, each case an object
    /// form of its direct target; None for any other Type. Selection and receivers read an object layer by it alone.</summary>
    /// <param name="type">A complete Type.</param>
    /// <param name="scope">The scope whose premises give a pair layer's admitted set.</param>
    /// <param name="view">The View Target.</param>
    /// <returns>The object Semantics of the cases.</returns>
    private SemanticsMask ObjectCases(BoundType type, BindingScope scope, out BoundType view)
    {
        const SemanticsMask objectFamily = SemanticsMask.Object | SemanticsMask.ObjectBorrow;
        if (type is { Kind: BoundTypeKind.Semantics, Components: [var target] } && IsObjectSemantics(type.Semantics))
        {
            view = target;
            return type.Semantics.ToMask();
        }

        if (TryPairLayer(type, out var whole, out view) && this.AdmittedSemantics(whole, scope) is var admitted && admitted != SemanticsMask.None &&
            (admitted & ~objectFamily) == 0)
        {
            return admitted;
        }

        view = null!;
        return SemanticsMask.None;
    }

    /// <summary>Tells whether a receiver's Place is reached through a stored reference or a borrow in every case (SPEC 4.7.1, 4.8.2): a
    /// storage reference (<see cref="TyCtxt.IsStoredReference"/>), or an object layer whose every case is an object borrow
    /// (<see cref="ObjectCases"/>); a case that is an owning handle keeps an owned root, as a concrete handle does.</summary>
    /// <param name="type">The receiver's Type.</param>
    /// <param name="at">The receiver, whose scope gives a pair layer's admitted set.</param>
    /// <returns>Whether no owned root holds the selected Place.</returns>
    private bool BorrowsInEveryCase(BoundType? type, Koto at)
        => TyCtxt.IsStoredReference(type) ||
            (type is not null && this.ObjectCases(type, this.ConstraintScope(at), out _) is var cases && cases != SemanticsMask.None && (cases & ~SemanticsMask.ObjectBorrow) == 0);

    // SPEC 13.5.5: the admitted set of a pair layer that may be followed, its set lying in value or valueborrow; None when the set admits
    // no case (8.3.4: the requirement is the emptying environment's Error, so a caller rests on it, RestOnEmptiedSet, or names why it
    // cannot); null for any other Type or set.
    private SemanticsMask? FollowablePair(BoundType type, BindingScope scope, out BoundType target)
    {
        if (!TryPairLayer(type, out var whole, out target))
        {
            return null;
        }

        var admitted = this.AdmittedSemantics(whole, scope);
        return (admitted & ~(SemanticsMask.Owner | SemanticsMask.ValueBorrow)) == 0 ? admitted : null;
    }

    // SPEC 3.4.3: the Type a selection continues at below a safe reference layer (its referent) or an object layer in every case (its View
    // Target, ObjectCases); null for any other Type (a pair layer admitting a value case is followed after its own lookup, FollowablePair).
    private BoundType? ViewBelow(BoundType type, BindingScope scope)
        => type is { Kind: BoundTypeKind.Semantics, Components: [var below] } && IsBorrow(type.Semantics) ? below
            : this.ObjectCases(type, scope, out var view) != SemanticsMask.None ? view : null;

    // SPEC 13.5.5: the weakest capability over the admitted cases a borrow is lent (a write's is Writable's, Writes). Owner inherits the
    // operand's own capability (the owner case selects P itself: a borrow lends P as a Place or a writable temporary, LendsOwner, SPEC
    // 3.6), uniq grants Write also through a let slot but never through a shared path, and ref grants Read only. A part of an
    // owner-case selection of a writable temporary is the temporary's part (WritableTemporary).
    // Lent is the operand's lending fold in the mode (LendFold).
    private bool PairCapability(SemanticsMask admitted, Koto operand, in PathLend lent)
    {
        if (!lent.Exclusive)
        {
            return (admitted & SemanticsMask.Owner) == 0 || this.LendsOwner(operand, lent);
        }

        return (admitted & SemanticsMask.Ref) == 0 &&
            ((admitted & SemanticsMask.Uniq) == 0 || lent.Path.Access != SemanticsKind.Ref) &&
            ((admitted & SemanticsMask.Owner) == 0 || this.LendsOwner(operand, lent));
    }

    // SPEC 7.3, 13.5.5: a ref/Self or uniq/Self receiver selected through a pair layer is acquired as p@follow@ref or
    // p@follow@uniq; an exclusive receiver needs the weakest admitted Write capability. SPEC 9.6.1: a receiver whose member a base
    // declares (`projection`, the base, as for a receiver through a reference layer: AdaptInput) is the layer's target, where member
    // selection found that base, and lends the base subobject (PLAN G1122). A receiver below further layers is the through-layers row's
    // (AdaptInput). Its class is the worst admitted case's (13.5.5, 10.2.2; an argument's: no receiver is ranked): a stored `ref/U` is
    // Copied as it stands (Exact), an owned Place is borrowed and a `uniq/U` Reborrowed shared (Cross-Semantics).
    private bool TryPairReceiver(Koto source, in FixedPattern fixedPattern, BoundType actual, BindingScope scope, BoundType? projection, out BoundType adapted, out ArgumentAdaptation quality, out ArgumentOperationKind kind, bool record)
    {
        var pattern = fixedPattern.Type;
        (adapted, quality, kind) = (actual, ArgumentAdaptation.Exact, ArgumentOperationKind.Value);
        if (pattern.SafeReferent is not { } referent)
        {
            return false;
        }

        var exclusive = pattern.Semantics == SemanticsKind.Uniq;
        // A layer admitting no case selects no receiver here (stopped: the call, not the receiver, would have to rest; PLAN G750).
        var admitted = this.FollowablePair(actual, scope, out var target) ?? SemanticsMask.None;
        if (admitted == SemanticsMask.None || target is null || !this.PairCapability(admitted, source, this.LendFold(source, scope, exclusive)))
        {
            return false;
        }

        if (projection is not null || (!fixedPattern.NamesOpenSlot && this.ReachesReferent(target, referent)))
        {
            adapted = this.types.Reference(pattern.Semantics, projection ?? target, this.PairOrigin(source, actual, admitted, LendingUse(pattern.Semantics)));
            quality = admitted == SemanticsMask.Ref ? ArgumentAdaptation.Exact : ArgumentAdaptation.CrossSemanticsBorrow;
            kind = projection is null ? ArgumentOperationKind.Borrow : ArgumentOperationKind.BaseBorrow;
        }
        else
        {
            return false;
        }

        if (record)
        {
            this.RecordLayersFollow(source, admitted);
        }

        return true;
    }

    // SPEC 15.1.6, 14.6.2: a bare Subject Place that is a qualifying pair layer is followed like a borrow value, through
    // every further qualifying layer (s/(t/U)). The Subject is a reference to the terminal target in the weakest mode over
    // the admitted cases of every layer: Shared unless every layer admits only uniq, and Shared on any shared path.
    private BoundType? PairSubject(Koto node, BoundType? type, BindingScope scope)
    {
        // A layer admitting no case is no Subject layer (stopped: the Subject's consumer would have to rest; PLAN G750).
        if (type is null || !this.IsBarePlace(node) || this.FollowablePair(type, scope, out var target) is not { } admitted || admitted == SemanticsMask.None)
        {
            return null;
        }

        var exclusive = admitted == SemanticsMask.Uniq && !this.ReachedThroughShared(node);
        while (this.FollowablePair(target, scope, out var next) is { } inner && inner != SemanticsMask.None)
        {
            this.termWalks++;
            exclusive &= inner == SemanticsMask.Uniq;
            target = next;
        }

        this.implicitPairFollows[node] = admitted;
        return this.types.Reference(exclusive ? SemanticsKind.Uniq : SemanticsKind.Ref, target, this.PairOrigin(node, type, admitted, exclusive ? PlaceUse.Exclusive : PlaceUse.Shared));
    }

    // SPEC 13.5.5: the Type below every further qualifying pair layer of a pair target. The outer layer's Origin bounds the
    // result in every case: each inner Origin outlives it.
    private BoundType? PairTerminal(BoundType target, BindingScope scope)
    {
        while (this.FollowablePair(target, scope, out var next) is { } admitted && admitted != SemanticsMask.None)
        {
            this.termWalks++;
            target = next;
        }

        return target;
    }

    // The dependency of a reference through a pair layer at a Place (PairSlot): the operand Place, or the slot met with the borrows
    // on the operand's path.
    private BoundOrigin PairOrigin(Koto node, BoundType? pair, SemanticsMask admitted, PlaceUse use)
        => this.PairSlot(pair, admitted, out var met) is not { } slot ? this.PlaceOrigin(node, use) : met ? this.PathReborrowOrigin(node, slot, use)! : slot;

    // SPEC 13.5.5, 15.5, 15.6.3: the one case split of a reference's dependency through a pair layer. It depends on the Place reached
    // when owner is admitted (Borrow; null here) and otherwise keeps the dependencies of the stored reference, like a Reborrow: the
    // layer's outer-Origin slot (`o` for the original pair, the annotation or the application's own slot otherwise; null, the Place
    // reached, for an application without a slot), met (`met`) with the borrows that reach the layer when an exclusive case is
    // admitted, as that case's follow of its concrete reference is. The meet over the cases keeps the one judgment as strong as
    // every case's. PairOrigin (a Place) and SelectLayers (a Pattern path) supply the Place reached and the borrows reaching it.
    private BoundOrigin? PairSlot(BoundType? pair, SemanticsMask admitted, out bool met)
    {
        var slot = this.FollowedSlot(pair, admitted, out var shared, out var inPlace);
        met = !shared;
        return inPlace ? null : slot;
    }

    /// <summary>The `pairFollows` family's one accessor (DECISIONS BU-220): a pass family, the admitted set of the pair layer a @follow
    /// node follows, kept in the node's module's NodeColumns at its SyntaxId (None, the column's default, for any other node). Its members
    /// keep the names its readers use.</summary>
    private readonly struct PairFollowRows(Binding binding)
    {
        internal SemanticsMask this[Koto node]
        {
            set => HirTables.Of(node).Families.PairFollows.Ref(node.SyntaxId, binding) = value;
        }

        internal SemanticsMask GetValueOrDefault(Koto node)
            => node.SyntaxOwner is { } table ? HirTables.In(table).Families.PairFollows.Get(node.SyntaxId, binding) : SemanticsMask.None;
    }

    /// <summary>The `implicitPairFollows` family's one accessor (DECISIONS BU-220): a pass family, the admitted set of a receiver's stored
    /// pair layer that selection follows implicitly, kept in the receiver's module's NodeColumns at its SyntaxId (None, the column's
    /// default, for any other node). Its members keep the names its readers use.</summary>
    private readonly struct ImplicitPairFollowRows(Binding binding)
    {
        internal SemanticsMask this[Koto node]
        {
            set => HirTables.Of(node).Families.ImplicitPairFollows.Ref(node.SyntaxId, binding) = value;
        }

        internal SemanticsMask GetValueOrDefault(Koto node)
            => node.SyntaxOwner is { } table ? HirTables.In(table).Families.ImplicitPairFollows.Get(node.SyntaxId, binding) : SemanticsMask.None;
    }
}
