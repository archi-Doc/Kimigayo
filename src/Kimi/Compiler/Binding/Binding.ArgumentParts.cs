// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Argument parts (SPEC 10.5.1; DECISIONS R9-M37, R7-M213, R7-M214): the one input at a call's argument position.
// - Responsibility: ArgumentPart, the input at a position or a part of a literal argument: the position's written node, or a prepared
//   input, the Type its call's creator publishes at the call's prepared position (CallPlan.Prepared); PartAt and PartCount, the only
//   reads of a call's positions in the argument binder; every fact of a part that a read reaches before or without a kind test, one
//   member each, by the node's own fact or the prepared input's answer: its core (Core), its bound Type (BoundTypeOf, over which
//   ArgumentTypeAt reads a `let` region as its value), its failure, its kind, the pass's record (RecordOf, AwaitedKind), its form,
//   Place and Origin facts, and the binder's steps over it.
// - Inputs: the call's written operands (InvocationKoto.ArgumentNodes); its plan's prepared position and its pin's prepared Type.
// - Outputs: parts by position; each fact of a part.
// - Invariants: a part holds the written node, and its core is Core(part); a prepared part is Typed, never failed, has no node, no
//   form and no record (RecordOf is KindRecord's absent record), is located at its call's node, and is only ever the single part of a
//   root position; KindOf(part) != Typed implies a node; the prepared position is one per call at most, fixed by its creator with the
//   call; a call with a prepared position has no labels; a part's operation carries its node as Source (null at the prepared position,
//   HasFacts' exemption). A prepared part's Type is its creator's, an integer, an exclusive (`uniq/`) borrow of a value Type or Unit
//   (no pair layer, no object form: TryPairReceiver and TryPayloadProjection answer no), never Never; a call the argument binder binds
//   carries its prepared part's Type on its pin (CallTarget.PreparedType), written by its creator every pass; an update setter's
//   prepared value is no part (R7-M213), and the binder never reads the setter's positions; a selected call's input judgments read its
//   written operations, a prepared operation (Source null) being its creator's (R7-M213's setter form).
// - Prohibitions: no reader outside this file tests for the prepared form (Node is null, a Source-null test) to choose a path, except a
//   selected call's input judgments, which judge its written operations; a reader outside this file reads Node only in an arm whose
//   kind is not Typed, after a test only a node passes, on a position other than a root position, or on a position of a call without a
//   prepared position (a value call, a Case construction); no reader in the argument binder reads ArgumentNodes for a position; no
//   Koto-keyed table; the call's node is never a part's Node.
public sealed partial class Binding
{
    // The part's core: its node inside parentheses; a prepared part is its own.
    private static ArgumentPart Core(in ArgumentPart part) => part.Node is { } node ? KotoHelper.UnwrapParentheses(node) : part;

    // The part's bound Type, as its node holds it (ArgumentTypeAt reads a `let` region over it as its value), or its prepared Type.
    private static BoundType? BoundTypeOf(in ArgumentPart part) => part.Node is { } node ? HirTables.TypeOf(node) : part.PreparedType;

    // The Function Type the part was erased to at its position (rule E, DECISIONS BU-83), or null.
    private static BoundType? ErasedFunctionType(in ArgumentPart part) => part.Node is { } node ? HirTables.ErasedType(node) : null;

    // Form facts: the control-flow expression the part is, and whether it is an explicit @move.
    private static Koto? ControlFlowExpression(in ArgumentPart part) => part.Node is { } node ? ControlFlowExpression(node) : null;

    private static bool IsTransfer(in ArgumentPart part) => part.Node is { } node && IsTransfer(node);

    // A call's positions, the binder's only reads of them: its written operands (ArgumentNodes) in order, around its prepared position
    // (CallPlan.Prepared), whose part is its creator's input, the pin's PreparedType, located at the call (DECISIONS R7-M213, R9-M37).
    private static ArgumentPart PartAt(InvocationKoto call, int i)
    {
        if (HirTables.CallStorage(call) is not { Prepared: >= 0 and var prepared } plan || i < prepared)
        {
            return call.ArgumentNodes[i];
        }

        // A prepared position without its pin's Type is a broken creator contract, never a part of a null Type (which would read its call
        // as its Node).
        return i > prepared ? call.ArgumentNodes[i - 1]
            : ArgumentPart.Prepared(call, plan.Pin?.PreparedType ?? throw new InvalidOperationException("A call's prepared position has no prepared Type on its pin (InternalInvariant; DECISIONS R9-M37)."));
    }

    private static int PartCount(InvocationKoto call) => call.ArgumentNodes.Count + (HirTables.CallStorage(call) is { Prepared: >= 0 } ? 1 : 0);

    // The part's own binding failure.
    private BindingRequirement FailureOf(in ArgumentPart part) => part.Node is { } node ? this.RecordedFailure(node) : BindingRequirement.None;

    private bool PartFailed(in ArgumentPart part) => part.Node is { } node && this.PartFailed(node);

    private PartKind KindOf(in ArgumentPart part) => part.Node is { } node ? this.KindOf(node) : PartKind.Typed;

    // The pass's record facts (DECISIONS BU-2, BU-74): the part's record, and the kind it holds while the part awaits its call; a
    // prepared part has the absent record (KindRecord's default) and awaits nothing.
    private KindRecord RecordOf(in ArgumentPart part) => part.Node is { } node ? this.RecordedPart(node) : default;

    // The kind its producer recorded for a part that awaits its call (Awaits), else null: the record is read once, and only for an
    // unbound core, for AwaitsCall and the readers that also ask the kind (AwaitsParameterType, IsWaitingCallable). An awaiting part's KindOf is
    // that recorded kind.
    private PartKind? AwaitedKind(in ArgumentPart part)
    {
        var core = part.Node is { } node ? PartCore(node) : null;
        return core is not null && HirTables.TypeOf(core) is null && this.RecordedPart(core) is var record && this.Awaits(core, record) ? record.Kind : null;
    }

    private bool ReadsReferent(in ArgumentPart part) => part.Node is { } node && this.ReadsReferent(node);

    private bool IsAggregatePart(in ArgumentPart part) => part.Node is { } node && this.IsAggregatePart(node);

    private bool AwaitsPosition(in ArgumentPart part) => part.Node is { } node && this.AwaitsPosition(node);

    private int ChildPositions(in ArgumentPart part) => part.Node is { } node ? this.ChildPositions(node) : 0;

    // A prepared part is evidence: its Type is its creator's (SPEC 10.5.1).
    private Contribution OwnContribution(in ArgumentPart part) => part.Node is { } node ? this.OwnContribution(node) : Contribution.Evidence;

    private BoundType? PartDefault(in ArgumentPart part) => part.Node is { } node ? this.PartDefault(node) : null;

    // Place and Origin facts. A prepared input is a Temporary Value (SPEC 3.6): no Place, reached through nothing.
    private bool IsBarePlace(in ArgumentPart part) => part.Node is { } node && this.IsBarePlace(node);

    // SPEC 3.4.1, 14.9.2 step 3: whether an input whose Type is no borrow value's is an owner value at `position`: no Place, and of a join one
    // that holds an owner value (HoldsOwnerValue). The input's Type is its caller's, since a call under its own trial has none yet.
    private bool IsOwnerValue(in ArgumentPart part, BoundType position)
        => part.Node is not { } node || (PartCore(node) is var core && DeliversResult(core) ? this.HoldsOwnerValue(core, position) : !this.IsBarePlace(core));

    private bool ReachedThroughShared(in ArgumentPart part) => part.Node is { } node && this.ReachedThroughShared(node);

    // A prepared input is lent as a Temporary Value that has no syntax and is no receiver (BorrowableTemporary, unspelled; its Type is
    // never Never, the contract): shared; else nothing is lent.
    private BindingRequirement? OwnedLending(in ArgumentPart part, BindingScope scope, bool exclusive, bool explicitBorrow, bool receiver, bool fixedExpectation)
        => part.Node is { } node ? this.OwnedLending(node, scope, exclusive, explicitBorrow, receiver, fixedExpectation) : exclusive ? null : BindingRequirement.None;

    // A temporary's one path step is its Root, which adds no containment where a layer was dereferenced (ContainedOrigin).
    private BoundOrigin? PathReborrowOrigin(in ArgumentPart part, BoundOrigin? origin) => part.Node is { } node ? this.PathReborrowOrigin(node, origin) : origin;

    private BoundOrigin FollowOrigin(in ArgumentPart part, BoundType? layer, int layers = 1)
    {
        if (part.Node is { } node)
        {
            return this.FollowOrigin(node, layer, layers);
        }

        // ReferentOrigin's rule over a temporary at no path (SPEC 15.6.3): a Type that is no layer keeps its own Origin; else its layers
        // alone, each one met dereferenced (a prepared Type has no pair layer, the contract), so its Root step adds no containment
        // (MeetStep); its own atom where nothing is met (FollowOrigin's PlaceOrigin).
        if (!FollowsLayer(layer))
        {
            return layer?.Origin ?? this.PlaceOrigin(part);
        }

        var walk = default(ContainmentWalk);
        _ = this.MeetLayers(layer, layers, ref walk);
        return this.WalkOrigin(walk) ?? this.PlaceOrigin(part);
    }

    // A Borrow of a prepared input is its call's Projection atom at the prepared position's slot (PreparedPositionSlot).
    private BoundOrigin PlaceOrigin(in ArgumentPart part)
        => part.Node is { } node ? this.PlaceOrigin(node) : this.OriginAtom(part.Location, OriginKind.Projection, PreparedPositionSlot);

    // The pair-layer and object-form facts: a prepared Type has neither (the contract), so it answers as the callees' first Type tests
    // do (the actual, no adaptation).
    private bool TryPairReceiver(in ArgumentPart part, in FixedPattern fixedPattern, BoundType actual, BindingScope scope, BoundType? projection, out BoundType adapted, out ArgumentAdaptation quality, out ArgumentOperationKind kind, bool record)
    {
        (adapted, quality, kind) = (actual, ArgumentAdaptation.Exact, ArgumentOperationKind.Value);
        return part.Node is { } node && this.TryPairReceiver(node, fixedPattern, actual, scope, projection, out adapted, out quality, out kind, record);
    }

    private bool TryPayloadProjection(in ArgumentPart part, BoundType pattern, BoundType actual, BindingScope scope, out BoundType result)
    {
        result = actual;
        return part.Node is { } node && this.TryPayloadProjection(node, pattern, actual, scope, out result);
    }

    // The binder's steps over a part; a prepared input arrives resolved, awaits nothing and takes no step.
    private bool PrepareArgument(in ArgumentPart part, BindingScope scope, FunctionGroup group, bool callableContext)
        => part.Node is not { } node || this.PrepareArgument(node, scope, group, callableContext);

    private void PrepareWaitingCases(in ArgumentPart part, BindingScope scope)
    {
        if (part.Node is { } node)
        {
            this.PrepareWaitingCases(node, scope);
        }
    }

    private void CompleteUnselectedPart(in ArgumentPart part, InvocationKoto call, BindingScope scope)
    {
        if (part.Node is { } node)
        {
            this.CompleteUnselectedPart(node, call, scope);
        }
    }

    private bool TakeWaiting<T>(in ArgumentPart part, BoundType pattern, Koto owner, in T taker)
        where T : IWaitingTaker, allows ref struct
        => part.Node is not { } node || this.TakeWaiting(node, pattern, owner, taker);

    private BoundType? PropagateBound(in ArgumentPart part, BoundType? type) => part.Node is { } node ? this.PropagateBound(node, type) : part.PreparedType;

    private void TakeArgument(in ArgumentPart part)
    {
        if (part.Node is { } node)
        {
            this.TakeArgument(node);
        }
    }

    // SPEC 10.5.1: the input at a call's argument position or at a part of a literal argument: the position's written node, or a prepared
    // input, the Type its call's creator publishes at the call's prepared position (CallPlan.Prepared, CallTarget.PreparedType).
    private readonly struct ArgumentPart
    {
        private readonly Koto site; // The position's written node; a prepared part's call (its location only).
        private readonly BoundType? prepared; // A prepared part's Type; null for a node part.

        private ArgumentPart(Koto node) => this.site = node;

        private ArgumentPart(InvocationKoto call, BoundType type) => (this.site, this.prepared) = (call, type);

        public static implicit operator ArgumentPart(Koto node) => new(node);

        // The written node; null for a prepared part (and a default row's). Read only by the rule of the contract above.
        internal Koto? Node => this.prepared is null ? this.site : null;

        // The part's location for records, SourceRefs and scopes: the node, or a prepared part's call (its span the operand node's was).
        internal Koto Location => this.site;

        // A prepared part's Type; read only in this file.
        internal BoundType? PreparedType => this.prepared;

        // The prepared input at a call's prepared position (PartAt); the struct's constructors are its own.
        internal static ArgumentPart Prepared(InvocationKoto call, BoundType type) => new(call, type);
    }
}
