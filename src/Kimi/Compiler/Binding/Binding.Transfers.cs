// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// TransferRequired judged in Binding (SPEC 3.5, 7.2.3, 10.2, 14.2.2, 14.9.2, 23.1.2; R6-check H1; DECISIONS BU-84).
// - Responsibility: the bare acquisitions that move a Place, read from the published columns after a Final pass's publication:
//   S1, a consumed child the Adjust column moves; S2, a discarded Place the column leaves Unset, whose bare acquisition moves; S4, the
//   source of a selection that acquires its sources by value (one value, or a given owner Target), neither it nor its Place inside any
//   parentheses failed or resting nor that Place storing an exclusive reference (Binding.BareAcquisition), which the publication
//   replaced under an Error and whose take by the selection's row moves. Each fails with TransferRequired through FailAcquisition; a
//   Place rooted in a prepared parameter records DefaultArgumentMove_Kd. S3, an omitted capture list's capture, is judged at closure
//   binding (Binding.Closures). A Place whose Copy proof is an Error (S1's published Failed, S2) fails with that proof's
//   InvalidConstraint and its cause: contradictory evidence (SPEC 8.3.2) is this use's, a failed input's is derived (23.1.2).
// - Inputs: each module's published Op, Adjust and PlaceShape rows and its nodes; Binding's bare acquisition (BareAcquire); for S4, the
//   Adjust rule's take of a result source (ChildAdjust) and its targets' by-value fact (AcquiresByValue, Binding.JoinFormation).
// - Outputs: the failed nodes; whether one failed, after which Check publishes once more and asserts the result.
// - Invariants: one scan of each module, 0 B, which also gives each node to CheckReceiverUse (SPEC 12.7, Binding.ReceiverUses; it fails
//   none), whose only walks are S4's, at a result source published Syntax (its targets outward,
//   then its ancestors to the Error); the republication creates no new subject (an InternalInvariant_Kd if it does).
// - Must not: decide an acquisition (the column's writers and the Adjust rule do) or judge a node Binding failed before (its row is Error).

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // Whether a node is the operand of the explicit Move `x@move` (SPEC 3.5), through parentheses.
    private static bool ExplicitTransfer(Koto node)
    {
        var parent = node.Parent;
        while (parent is ParenthesizedKoto)
        {
            parent = parent.Parent;
        }

        return parent is ConversionKoto transfer && HirTables.Conversion(transfer) == ConversionBinding.Transfer;
    }

    // Whether a Place is a prepared parameter or its owned contents (SPEC 7.2.3): rooted in one through parentheses and projections of owned
    // storage. A follow, or a projection past a reference or object layer, reaches a referent the argument does not own.
    private static bool PreparedRoot(Koto node)
    {
        var current = KotoHelper.UnwrapParentheses(node);
        while (current is MemberAccessKoto or IndexKoto)
        {
            current = KotoHelper.UnwrapParentheses(current is MemberAccessKoto member ? member.Left : ((IndexKoto)current).Left);
            if (HirTables.TypeOf(current) is { Kind: BoundTypeKind.Semantics, Semantics: not SemanticsKind.Owner })
            {
                return false;
            }
        }

        return HirTables.ResOf(current) == HirRes.PreparedParam;
    }

    // Whether the publication replaced a node under an Error (HirPublisher.PositionOf): its nearest ancestor published with an Op other
    // than Syntax is an Error. A part no publication evaluates, such as an unpublished definition's body (PartsPublished), has none.
    private static bool ReplacedUnderError(Koto node)
    {
        var parent = node.Parent;
        while (parent is not null && HirTables.Op(parent) == HirOp.Syntax)
        {
            parent = parent.Parent;
        }

        return parent is not null && HirTables.Op(parent) == HirOp.Error;
    }

    // H1 after the Final publication: fails every subject of the pass's modules; true when one failed, so they are published again.
    private bool CheckTransfers()
    {
        var failed = false;
        for (var i = 0; i < this.pass.Count; i++)
        {
            var nodes = this.pass[i].Syntax.Nodes;
            for (var id = 1; id < nodes.Length; id++)
            {
                if (nodes[id] is not { } node)
                {
                    continue;
                }

                this.CheckReceiverUse(node); // SPEC 12.7: over the first publication, whose rows no failure below has replaced yet.
                if (this.TransferFailure(node) is not (var failure and not BindingRequirement.None))
                {
                    continue;
                }

                failed = true;
                if (failure == BindingRequirement.InvalidConstraint)
                {
                    this.RequireConstraint(node, ConstraintProof.Error, BindingMode.Final); // With the cause that TransferFailure's proof left.
                }
                else
                {
                    this.FailAcquisition(node, failure, node);
                }
            }
        }

        return failed;
    }

    // The republication's assertion: a node H1 failed is published Error, which neither S1 nor S2 selects, and a closure S3 failed
    // was failed before the first publication, so the republished columns hold no subject; one that does is an internal error.
    private void AssertTransfers()
    {
        for (var i = 0; i < this.pass.Count; i++)
        {
            var nodes = this.pass[i].Syntax.Nodes;
            for (var id = 1; id < nodes.Length; id++)
            {
                if (nodes[id] is { } node && this.TransferFailure(node) != BindingRequirement.None)
                {
                    this.Record(node, BindingRequirement.Internal, []);
                }
            }
        }
    }

    // S1: a written Place (not a value) in a value Op whose Adjust moves it, unless its parent is the
    // explicit Move (`x@move`). S2: such a Place in Discard Context whose Adjust is Unset and whose bare acquisition moves. An acquisition
    // published Failed, and S2's, whose Copy proof is an Error is that Error's (InvalidConstraint), its cause left for the record.
    // S4: a node published Syntax, judged as the source of a selection that acquires its sources by value (ByValueSource).
    private BindingRequirement TransferFailure(Koto node)
    {
        var op = HirTables.Op(node);
        if (op == HirOp.Syntax)
        {
            return this.ByValueSource(node) ? BindingRequirement.TransferRequired : BindingRequirement.None;
        }

        if (op is HirOp.Unset or HirOp.Error || HirTables.PlaceOf(node).Kind is HirPlaceKind.Unset or HirPlaceKind.Value ||
            this.RecordedFailure(node) != BindingRequirement.None)
        {
            return BindingRequirement.None;
        }

        switch (HirTables.AdjustOf(node).Acquire)
        {
            case HirAcquire.Move:
                return ExplicitTransfer(node) ? BindingRequirement.None : BindingRequirement.TransferRequired;
            case HirAcquire.Unset when !IsValueContext(node):
            case HirAcquire.Failed when this.IsPlace(node):
                this.failedCause = null;
                return HirTables.TypeOf(node) is not { } type || this.BareAcquire(type, node, out var proof) != HirAcquire.Move ? BindingRequirement.None
                    : proof == ConstraintProof.Error ? BindingRequirement.InvalidConstraint : BindingRequirement.TransferRequired;
            default: // Not a Move, a value, or a Pattern binding's, whose Pattern failed.
                return BindingRequirement.None;
        }
    }

    // S4 (SPEC 14.9.2 steps 1 and 3, 10.2, 3.5, 23.1.2; DECISIONS BU-84 as amended by G1566): a selection, `do` or `loop` that acquires
    // its sources by value (AcquiresByValue: it is one value, directly or through the nested ones its source is a source of, or step 1
    // gave it an owner Target) makes a source's take its own requirement, whatever Error left the source unpublished. The subject: a
    // result source (ResultTarget; the outermost of its parentheses, as the selection's row takes it), neither it nor its Place inside any
    // parentheses failed or resting (Invalid: a Place whose acquisition its call's selection recorded rests on that record,
    // RecordNoneApplicable, which names the Place inside the parentheses), that Place storing no exclusive reference (its operation, a
    // read or a Reborrow, is its decided Type's, SPEC 3.5.1, 3.5.3: undecided, it requires no Move; decided and refused, it has failed), in
    // Value Context (the row's ResultOf: a discarded selection's Target is Unit and its row takes no body), that the publication replaced
    // under an Error (ReplacedUnderError), whose take by that row (ChildAdjust with no adaptation, the take S1 reads where the selection is published)
    // moves it. A selection of Places and borrow values only at an inferred or borrow Target is no such selection: its sources' takes
    // are its Target's, which the Error left undecided (no record). S1 judges a published source, never a Syntax one, so the two never meet.
    private bool ByValueSource(Koto node)
    {
        var place = KotoHelper.UnwrapParentheses(node);
        if (node.Parent is ParenthesizedKoto || this.RecordedFailure(node) != BindingRequirement.None || this.RecordedFailure(place) != BindingRequirement.None ||
            HirTables.State(node) == BindingState.Invalid || HirTables.State(place) == BindingState.Invalid ||
            (HirTables.TypeOf(place) is { } stored && this.StoresExclusiveReference(place, stored)))
        {
            return false;
        }

        var target = ResultTarget(node);
        while (target is not null && DeliversResult(target) && !this.AcquiresByValue(target))
        {
            target = ResultTarget(target);
        }

        return target is not null && DeliversResult(target) && IsValueContext(node) && ReplacedUnderError(node) &&
            this.ChildAdjust(node, HirAdaptation.None, UseKind.Acquisition, PlaceUse.Shared).Acquire == HirAcquire.Move;
    }

    // S3 (SPEC 7.7.2): an omitted capture list captures each binding only by Copy; it never infers a Move, a borrow or a Reborrow. At
    // the end of the Closure's binding, each capture whose Copy is not proven in every admitted case (the engine's per-case Copy, SPEC
    // 8.14, 8.15.2, 8.3.4: the admitted set is declared evidence) fails the Closure's creation with its own record (RecordCapture's
    // Omitted kind, numbered by its storage row), whatever the Closure's slot already holds (SPEC 7.7.2 "each must be Copy", 23.1.2);
    // each proven one is a Copy, set explicitly. True when a capture failed the creation, which then has no Type (PublishClosure, as a
    // failed written entry's, R7-M150).
    private bool JudgeOmittedCaptures(FunctionKoto function, ClosureDef plan)
    {
        var failed = false;
        if (function.Captures is not null)
        {
            return failed;
        }

        for (var i = 0; i < plan.Storage.Count; i++)
        {
            var row = plan.Storage[i];
            this.failedCause = null;
            if (this.ProveCopy(row.Acquired, this.ConstraintScope(EvaluatedAt(function)), QuerySite.Owing(function, function)) == ConstraintProof.Proven)
            {
                row.Environment.CaptureAcquisition = CaptureAcquisition.Copy;
            }
            else
            {
                this.AddCopyCause(this.CaptureFacts(function, CaptureProblem.Omitted, function.Span, i, row.Source));
                this.RecordCapture(function, BindingRequirement.TransferRequired);
                failed = true;
            }
        }

        return failed;
    }
}
