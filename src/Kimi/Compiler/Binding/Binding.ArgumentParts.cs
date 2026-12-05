// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Argument parts (SPEC 10.5.1; DECISIONS R9-M<n>, R7-M213, R7-M214): the one input at a call's argument position.
// - Responsibility: ArgumentPart, the input at a position or a part of a literal argument: the position's written node, or (op-2) a
//   prepared input, the Type its call's creator publishes at the call's prepared position (CallPlan.Prepared); PartAt and PartCount,
//   the only reads of a call's positions in the argument binder; every fact of a part that a read reaches before or without a kind
//   test, one member each, by the node's own fact or the prepared input's answer: its core (Core), its bound Type (BoundTypeOf, over
//   which ArgumentTypeAt reads a `let` region as its value), its failure, its kind, the pass's record (RecordOf, AwaitedKind), its
//   form, Place and Origin facts, and the binder's steps over it.
// - Inputs: the call's written operands (InvocationKoto.ArgumentNodes); its plan's prepared position and its pin's prepared Type.
// - Outputs: parts by position; each fact of a part.
// - Invariants: a part holds the written node, and its core is Core(part); a prepared part is Typed, never failed, has no node, no
//   form and no record (RecordOf is KindRecord's absent record), is located at its call's node, and is only ever the single part of a
//   root position; KindOf(part) != Typed implies a node; the prepared position is one per call at most, fixed by its creator with the
//   call; a call with a prepared position has no labels; a part's operation carries its node as Source (null at the prepared position,
//   HasFacts' exemption).
// - Prohibitions: no reader outside this file tests for the prepared form (Node is null, a Source-null test) to choose a path; a
//   reader outside this file reads Node only in an arm whose kind is not Typed, after a test only a node passes, on a position other
//   than a root position, or on a position of a call without a prepared position (a value call, a Case construction); no reader in
//   the argument binder reads ArgumentNodes for a position; no Koto-keyed table; the call's node is never a part's Node.
public sealed partial class Binding
{
    // The part's core: its node inside parentheses.
    private static ArgumentPart Core(in ArgumentPart part) => KotoHelper.UnwrapParentheses(part.Node!);

    // The part's bound Type, as its node holds it (ArgumentTypeAt reads a `let` region over it as its value).
    private static BoundType? BoundTypeOf(in ArgumentPart part) => part.Node!.BoundType;

    // The part's own binding failure.
    private static BindingFailure FailureOf(in ArgumentPart part) => part.Node!.BindingFailure;

    // The Function Type the part was erased to at its position (rule E, DECISIONS BU-83), or null.
    private static BoundType? ErasedFunctionType(in ArgumentPart part) => HirTables.ErasedType(part.Node!);

    // Form facts: the control-flow expression the part is, and whether it is an explicit @move.
    private static Koto? ControlFlowExpression(in ArgumentPart part) => ControlFlowExpression(part.Node!);

    private static bool IsTransfer(in ArgumentPart part) => IsTransfer(part.Node!);

    // A call's positions, the binder's only reads of them: in op-1 every position is a written node (op-2: the call's prepared position,
    // CallPlan.Prepared, is its creator's input, and ArgumentNodes holds the written operands only).
    private static ArgumentPart PartAt(InvocationKoto call, int i) => call.ArgumentNodes[i];

    private static int PartCount(InvocationKoto call) => call.ArgumentNodes.Count;

    private bool PartFailed(in ArgumentPart part) => this.PartFailed(part.Node!);

    private PartKind KindOf(in ArgumentPart part) => this.KindOf(part.Node!);

    // The pass's record facts (DECISIONS BU-2, BU-74): the part's record, and the kind it holds while the part awaits its call.
    private KindRecord RecordOf(in ArgumentPart part) => this.RecordedPart(part.Node!);

    // The kind its producer recorded for a part that awaits its call (Awaits), else null: the record is read once, and only for an
    // unbound core, for AwaitsCall and the readers that also ask the kind (AwaitsParameterType, IsWaitingCallable). An awaiting part's KindOf is
    // that recorded kind.
    private PartKind? AwaitedKind(in ArgumentPart part)
        => PartCore(part.Node!) is { BoundType: null } core && this.RecordedPart(core) is var record && Awaits(core, record) ? record.Kind : null;

    private bool ReadsReferent(in ArgumentPart part) => this.ReadsReferent(part.Node!);

    private bool IsAggregatePart(in ArgumentPart part) => this.IsAggregatePart(part.Node!);

    private bool AwaitsPosition(in ArgumentPart part) => this.AwaitsPosition(part.Node!);

    private int ChildPositions(in ArgumentPart part) => this.ChildPositions(part.Node!);

    private Contribution PartContribution(in ArgumentPart part) => this.PartContribution(part.Node!);

    private BoundType? PartDefault(in ArgumentPart part, BindingScope scope) => this.PartDefault(part.Node!, scope);

    // Place and Origin facts.
    private bool IsBarePlace(in ArgumentPart part) => this.IsBarePlace(part.Node!);

    private bool ReachedThroughShared(in ArgumentPart part) => this.ReachedThroughShared(part.Node!);

    private BindingFailure? OwnedLending(in ArgumentPart part, BindingScope scope, bool exclusive, bool explicitBorrow, bool receiver, bool fixedExpectation)
        => this.OwnedLending(part.Node!, scope, exclusive, explicitBorrow, receiver, fixedExpectation);

    private BoundOrigin? PathReborrowOrigin(in ArgumentPart part, BoundOrigin? origin) => this.PathReborrowOrigin(part.Node!, origin);

    private BoundOrigin FollowOrigin(in ArgumentPart part, BoundType? layer, int layers = 1) => this.FollowOrigin(part.Node!, layer, layers);

    private BoundOrigin PlaceOrigin(in ArgumentPart part) => this.PlaceOrigin(part.Node!);

    // The binder's steps over a part.
    private bool PrepareArgument(in ArgumentPart part, BindingScope scope, FunctionGroup group, bool callableContext)
        => this.PrepareArgument(part.Node!, scope, group, callableContext);

    private void PrepareWaitingCases(in ArgumentPart part, BindingScope scope) => this.PrepareWaitingCases(part.Node!, scope);

    private void CompleteUnselectedPart(in ArgumentPart part, InvocationKoto call, BindingScope scope) => this.CompleteUnselectedPart(part.Node!, call, scope);

    private bool TakeWaiting<T>(in ArgumentPart part, BoundType pattern, Koto owner, in T taker)
        where T : IWaitingTaker, allows ref struct
        => this.TakeWaiting(part.Node!, pattern, owner, taker);

    private void PublishAwaiting(in ArgumentPart part) => this.PublishAwaiting(part.Node!);

    private BoundType? PropagateBound(in ArgumentPart part, BoundType? type) => this.PropagateBound(part.Node!, type);

    private void TakeArgument(in ArgumentPart part) => this.TakeArgument(part.Node!);

    // SPEC 10.5.1: the input at a call's argument position or at a part of a literal argument. In op-1 every part is a written node.
    private readonly struct ArgumentPart
    {
        private readonly Koto site; // The position's written node (op-2: the call's node for a prepared part).

        private ArgumentPart(Koto node) => this.site = node;

        public static implicit operator ArgumentPart(Koto node) => new(node);

        // The written node (op-2: null for a prepared part); read only by the rule of the contract above.
        internal Koto? Node => this.site;

        // The part's location for records, SourceRefs and scopes: the node (op-2: the call's node).
        internal Koto Location => this.site;
    }
}
