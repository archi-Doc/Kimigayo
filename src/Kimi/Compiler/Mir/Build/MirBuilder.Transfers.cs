// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

// Transfers (SPEC 14.5, 16.2.2): a transfer branches at run time to its target and, for the checks only, to the code after it (CheckTarget,
// SPEC 14.10.3, plan 5.6.3), its result secured where it is evaluated (Secure); the constructs a transfer may target, opened and closed
// around their bodies.
internal sealed partial class MirBuilder
{
    private readonly List<Target> targets = []; // The constructs around the code being built that a transfer may target, innermost last.
    private readonly List<(int Block, SourceInfo Info)> ends = []; // The open constructs' non-value ends, innermost last, which Close ends.

    // The Place of a derived jump's operand (Transfer): a Place its Adjust would acquire (bare: Copied, moved, Reborrowed or by case)
    // designated in place, a local's or a static's, any other operand built; none for a constant.
    private MirPlace? DerivedOperand(Koto operand)
    {
        var adjust = HirTables.AdjustOf(operand);
        if (adjust is { Adaptation: HirAdaptation.None, Acquire: HirAcquire.Copy or HirAcquire.Move or HirAcquire.Reborrow or HirAcquire.ByCase })
        {
            return this.Place(operand);
        }

        var given = this.Operand(operand, expected: null);
        return given.Kind == MirOperandKind.Const ? null : given.Place;
    }

    // SPEC 14.5, 16.2.2, 15.6.7: a transfer evaluates its operand for the target its plan row names (TargetIndex), then delivers it
    // (Deliver).
    private void Transfer(JumpKoto jump)
    {
        var plan = HirTables.JumpTarget(jump);
        var operand = jump.Expression;
        if (plan is null)
        {
            // The published target row is null exactly where Binding rejected the jump (no valid target, or a #switch in its function part
            // selected no arm; DECISIONS R5-M31, R5-M42), so the jump is derived from that record (SPEC 23.1.2): its operand is built,
            // keeping its own records, and the jump is an Opaque value of what the operand gave or designates, located (none for a
            // constant), without a record. No consumer takes the operand, so a Place it designates is not acquired (an acquisition is
            // its consumer's, DECISIONS BU-27).
            var first = this.located.Count;
            if (operand is not null && this.DerivedOperand(operand) is { } designated)
            {
                this.located.Add((operand, designated));
            }

            this.Opaque(jump, this.Temp(jump));
            CollectionsMarshal.SetCount(this.located, first);
            return;
        }

        var index = this.TargetIndex(plan, jump);
        if (index < 0)
        {
            return;
        }

        var continues = HirTables.Op(jump) == HirOp.Continue;
        MirOperand value = default;
        if (!continues)
        {
            value = operand is null ? this.UnitOperand() : this.Operand(operand, this.body.TypeOf(this.targets[index].Destination));
        }

        this.Deliver(jump, index, value, operand is null || Completes(operand), operand ?? jump);
    }

    // SPEC 14.5.2 (DECISIONS BU-101): the open construct a transfer's published target names, innermost first; -1, recorded at node, where
    // no construct around it opened one, though every target construct opens one: a broken HIR contract.
    private int TargetIndex(Koto plan, Koto node)
    {
        var index = this.targets.Count - 1;
        while (index >= 0 && !ReferenceEquals(this.targets[index].Node, plan))
        {
            index--;
        }

        if (index < 0)
        {
            this.Invariant(node);
        }

        return index;
    }

    // SPEC 14.5, 16.2.2, 15.6.7: the delivery of a transfer's evaluated value to the target at index, at node's source: completes
    // whether the value completes (a try's failure value, which no node gives, says so itself: one that reads a Never Place does not,
    // SPEC 17.3, 14.9.3), source the node its result is secured at; a continue (node's Op) delivers none. It secures the value, then
    // branches: at run time it ends the borrows of the calls and comparisons it abandons (its operands pending since its target began),
    // places its result and goes on through its target's drop tree to the target (a function's return block, built at its first
    // return); for the checks it goes on to the code after it, where those calls continue with their reservations and the comparisons
    // it abandons have ended their Inspection Loans (SPEC 14.10.3, 13.4: the pending left operand of each opened since its target
    // began). SPEC 14.10.3: an explicit source counts in unreachable code, so a value that does not complete leaves an assumed
    // delivery, secured by none, which places the value as Set places it and goes on through the drop tree where its source does
    // (Target.Delivery); one that the target does not take (Target.Takes) leaves none, and the transfer ends where it stands.
    private void Deliver(Koto node, int index, MirOperand value, bool completes, Koto source)
    {
        var continues = HirTables.Op(node) == HirOp.Continue;
        var assumed = !completes;
        var secures = !continues && !assumed; // Whether it has a result to secure (SPEC 16.2.2): an assumed delivery secures none.
        value = secures ? this.Secure(value, source) : value;
        var info = this.Info(node);
        var inner = info with { StatementStart = false };
        var mark = this.targets[index].At.Mark;
        if (assumed && !this.targets[index].Takes(source))
        {
            // SPEC 14.10.3: a value of Type Never that completes no construct has nothing to deliver, so the transfer leaves no scope: it
            // ends where it stands, as its operand does on a line of its own, and the checks go on after it.
            this.Diverge(node);
            this.EndInspections(mark, inner);
            return;
        }

        ref var target = ref this.Reach(index);
        if (secures && !target.Delivers && this.Departs(target.At.Depth))
        {
            // SPEC 16.2.2: the secured result is delivered after the Scope Exit of the scopes left: the target's Destination becomes a
            // result temp in the target's scope, with no storage of its own, and its Break the block that delivers that temp to the old
            // Destination, which every later transfer to it takes, as they share its drop tree (DECISIONS R5-M50); delivered into _0, it
            // is the body's result in transit (MirLocalRole.Result, DECISIONS R4-M132). The temp and its delivery are the target's,
            // at its source, not the first transfer's. The temp has the Destination's Type: none for a failed result's _0 (PLAN G1073).
            var at = new SourceInfo(SourceRef.Of(target.Node), target.At.Scope, StatementStart: false);
            var role = target.Destination is { Root: 0, Projection: 0 } ? MirLocalRole.Result : MirLocalRole.None;
            var result = new MirPlace(this.body.AddLocal(compilation.Types, new(this.body.TypeOf(target.Destination), MirLocalKind.Temp, at, Role: role)));
            var deliver = this.body.AddBlock();
            this.body.Push(deliver, MirStatement.Assign(target.Destination, MirRvalue.Use(this.body.AddOperand(MirOperand.Move(result))), at));
            this.body.Terminate(deliver, MirTerminator.Goto(target.Break, at));
            (target.Destination, target.Break) = (result, deliver);
        }

        var (place, join) = target.Delivery(source, completes);
        target.Joined |= !continues;
        var entry = this.Exit(target.At.Depth, continues ? target.Continue : join);
        var runtime = this.Abandon(continues ? -1 : this.body.AddBlock(), mark, inner); // The runtime edge's first block, which places the result.

        if (!continues && assumed)
        {
            // SPEC 14.10.3: an assumed delivery places its operand's value as Set places any: nothing of the Never value, and of a
            // construction holding a Never part its other parts (MirMoveData's Never parts), into the join's own Destination (Into),
            // before the Scope Exit, which no cleanup there can observe (DECISIONS R4-M175).
            (var at, this.current) = (this.current, runtime);
            this.Set(place, MirRvalue.Use(this.body.AddOperand(value)), node);
            this.current = at;
        }
        else if (secures)
        {
            this.body.Push(runtime, MirStatement.Assign(place, MirRvalue.Use(this.body.AddOperand(value)), inner));
            if (index == 0 && this.constructed is not null)
            {
                this.RequestExit(runtime, inner); // A constructor's return.
            }
        }

        if (runtime >= 0)
        {
            this.body.Terminate(runtime, MirTerminator.Goto(entry, inner));
            entry = runtime;
        }

        var next = this.body.AddBlock();
        this.body.Terminate(this.current, MirTerminator.Goto(entry, info, next));
        this.current = next;
        this.EndInspections(mark, inner);
        if (secures && value.Kind == MirOperandKind.Move && this.body.Locals[value.Place.Root] is var secured &&
            this.MayNeedDrop(secured.Type))
        {
            // SPEC 14.10.3, 16.2.2: on the assumed path the transfer completes after its operand is evaluated and before any cleanup, so
            // the secured operand is delivered there too, not destroyed: where its Type may need drop (Created's rule), moved into a sink
            // that no cleanup destroys, with no storage of its own (as a result temp, DECISIONS R5-M50) and the operand's source, never
            // into the target's Destination, which the continuation would then hold initialized.
            var sink = new MirPlace(this.body.AddLocal(compilation.Types, new(secured.Type, MirLocalKind.Temp, secured.Source)));
            this.body.Push(this.current, MirStatement.Assign(sink, MirRvalue.Use(this.body.AddOperand(value)), inner));
        }
    }

    // A transfer's assumed continuation, which its check edge alone enters, begins after the Loans of the comparisons it abandons end, those
    // opened since its target began (mark): A5's flow clears each operand's root, so the comparison still built there reads it carrying no
    // Loan (SPEC 14.10.3, 13.4).
    private void EndInspections(int mark, in SourceInfo info)
    {
        foreach (var at in this.inspections)
        {
            if (at >= mark && this.Lent(this.arguments[at]))
            {
                this.body.Push(this.current, MirStatement.Of(MirStatementKind.EndBorrow, this.arguments[at].Place, info));
            }
        }
    }

    // SPEC 16.2.2, 12.2: a value secured where it is evaluated, a transfer's result before it branches and an operand before a later
    // operand of its operation builds code (Builds): a constant or a temp as it is, else acquired into a temp of its Type (none for a value
    // of no Type, PLAN G1073).
    private MirOperand Secure(in MirOperand value, Koto node)
    {
        if (value.Kind == MirOperandKind.Const || (value.Kind == MirOperandKind.Move && this.IsTemp(value.Place)))
        {
            return value;
        }

        var temp = this.Temp(this.TypeOf(value), node);
        this.Use(temp, value, node);
        return MirOperand.Move(temp);
    }

    // SPEC 16.2.2, 15.6.7: on its way to its target (its runtime edge) a transfer ends the borrows of the calls and comparisons it
    // abandons, the reference temps among the operands pending since its target began (mark), in a block, which is built at the first of
    // them where none is given (-1).
    private int Abandon(int block, int mark, in SourceInfo info)
    {
        for (var i = mark; i < this.arguments.Count; i++)
        {
            if (this.Lent(this.arguments[i]))
            {
                block = block < 0 ? this.body.AddBlock() : block;
                this.body.Push(block, MirStatement.Of(MirStatementKind.EndBorrow, this.arguments[i].Place, info));
            }
        }

        return block;
    }

    // A pending operand whose Loans a transfer ends: a reference temp the invocation takes (MirValidator's EndBorrowLocal).
    private bool Lent(in MirOperand pending)
        => pending.Kind == MirOperandKind.Move && this.IsTemp(pending.Place) && MirTypes.IsReference(this.body.TypeOf(pending.Place));

    private bool IsTemp(MirPlace place) => place is { Projection: 0, Root: >= 0 } && this.body.Locals[place.Root].Kind == MirLocalKind.Temp;

    // The target at an index, its join built: a function's return block is built where a transfer first reaches it, at the declaration.
    private ref Target Reach(int index)
    {
        ref var target = ref CollectionsMarshal.AsSpan(this.targets)[index];
        if (target.Break < 0)
        {
            this.body.Terminate(
                target.Break = target.Join = this.body.AddBlock(),
                MirTerminator.Return(new(SourceRef.Of(this.declaration), 0, StatementStart: false)));
        }

        return ref target;
    }

    // Opens a construct a transfer may target, with the block after it, where its exits go, and for the checks only its non-value ends
    // where it is a Never form (SPEC 14.10.3).
    private int Open(Koto node, MirPlace destination, int next = -1)
    {
        var after = this.body.AddBlock();
        this.targets.Add(new(
            node, destination, after, next, IsNeverForm(node) ? after : -1, new(this.arguments.Count, this.scopes.Count, this.scope, this.ends.Count)));
        return after;
    }

    // The current block's edge into the innermost construct's join, which it marks Joined: a completing or value end, an implicit
    // completion or a for's exhaustion, as a delivery is (Transfer).
    private void Joins(int block, Koto node)
    {
        this.Join(block, node);
        CollectionsMarshal.AsSpan(this.targets)[^1].Joined = true;
    }

    // Closes the innermost construct, building on after it. SPEC 14.10.3: an assumed path adds no normal completion, so its non-value
    // ends go on to its Check; that check target, -1 for none, a loop's head takes too. A construct no edge joins is a Never form (SPEC
    // 14.9.2), which Binding publishes so (BU-101): one that is not breaks the HIR contract, and its ends join, so the body stays valid
    // and the record is the only one. Then the scope it holds its Subject in ends (held, -1 for none; SPEC 15.1.6) and, unless it is a
    // Never form, it delivers its value: SPEC 16.2.2 does so after all cleanup, so what the value borrows must outlast every scope the
    // construct ends, whether anything reads the value later or not.
    private int Close(int after, int held = -1)
    {
        var target = this.targets[^1];
        var check = target.Check;
        if (!target.Joined && check < 0)
        {
            this.Record(target.Node, DiagnosticCode.InternalInvariant_Kd);
            check = after;
        }

        for (var i = target.At.Ends; i < this.ends.Count; i++)
        {
            var (block, info) = this.ends[i];
            this.body.Terminate(block, check >= 0 ? MirTerminator.Goto(check, info) : MirTerminator.Unreachable(info));
        }

        this.ends.RemoveRange(target.At.Ends, this.ends.Count - target.At.Ends);
        this.targets.RemoveAt(this.targets.Count - 1);
        this.current = after;
        if (held >= 0)
        {
            this.CloseScope(held);
        }

        if (check < 0 && this.Lends(target.Into))
        {
            this.body.Push(this.current, MirStatement.Of(MirStatementKind.Deliver, target.Into, new(SourceRef.Of(target.Node), target.At.Scope, StatementStart: false)));
        }

        return check;
    }

    // Whether a Loan can stand in a construct's Destination (its Type has an Origin position) that is no part of the body's result, which
    // the Return, its delivery or the exit request reads.
    private bool Lends(MirPlace place) => place.Root > 0 && this.body.Locals[place.Root].Role != MirLocalRole.Result &&
        compilation.Types.Positions(this.body.TypeOf(place)).Length > 0;

    // The innermost target's index where a node is the body its owner is building (Target.Body), else -1: while a body is built, its
    // target is the innermost, as every owner opens its target before its bodies and a nested construct closes its own before they end.
    private int EndingTarget(Koto node) => this.targets.Count > 0 && ReferenceEquals(this.targets[^1].Body, node) ? this.targets.Count - 1 : -1;

    // Whether leaving the scopes from a depth cleans anything up: a departing scope registered a cleanup.
    private bool Departs(int depth)
    {
        for (var index = depth; index < this.scopes.Count; index++)
        {
            if (this.scopes[index].Count > 0)
            {
                return true;
            }
        }

        return false;
    }

    // A construct a transfer may target (SPEC 14.5.2): where its result goes, its join, the block after it (-1: the function's return
    // block, not built yet, Reach), its next iteration's block, where a non-value end of its body goes on for the checks only (Check: a
    // construct's join where it is a Never form, SPEC 14.10.3, a defer body's rest of its Scope Exit; -1 for none) and the builder's
    // position where it opened; whether an edge joins it.
    private record struct Target(Koto Node, MirPlace Destination, int Join, int Continue, int Check, Opening At)
    {
        // The block a delivery goes to: its Join, or the block delivering a result temp to the Destination after a Scope Exit (Delivers).
        internal int Break { get; set; } = Join;

        // Whether its Destination and Break are a result temp and the block delivering it after a Scope Exit (SPEC 16.2.2).
        internal readonly bool Delivers => this.Break != this.Join;

        // Whether an edge joins it: a delivery, assumed too, or another that Joins builds.
        internal bool Joined { get; set; }

        // Its own Destination, which an assumed delivery places into: Destination before a delivery made it a result temp (Delivers).
        internal MirPlace Into { get; } = Destination;

        // The body of it its owner is building now, which TargetBody and Iterate set (SetBody) and the routes to a block read
        // (EndingTarget); none between its bodies, and none for a defer body, always a block, which Deferred builds as its target's
        // directly (TargetBlock).
        internal Koto? Body { get; set; }

        // Where its body's end places its value and goes on (End): the delivery its builder took for the body's last item, before
        // building it (TargetBody, TargetBlock), so a departing exit inside that item, which makes the Destination a result temp, does
        // not split it.
        internal (MirPlace Place, int Continuation) Ending { get; set; } = (Destination, Join);

        // SPEC 14.10.3 (DECISIONS Q123): whether it takes a source that does not complete: one of Type Never completes only a construct of
        // Type Never, which has a Check, its Join.
        internal readonly bool Takes(Koto source) => this.Check >= 0 || !IsNeverForm(source);

        // SPEC 16.2.2, 14.10.3 (DECISIONS R4-M175): the place and continuation of a source, a body's value or a transfer's operand: one that
        // completes goes into the Destination, a result temp after a departing exit, and on at its Break; an assumed one goes into Into and
        // on at the Join, -1 for nowhere where it is not taken.
        internal readonly (MirPlace Place, int Continuation) Delivery(Koto source, bool completes)
        {
            if (completes)
            {
                return (this.Destination, this.Break);
            }

            return (this.Into, this.Takes(source) ? this.Join : -1);
        }
    }

    // The builder's position where a construct opened: the pending operands below its transfers (Mark), the open scopes around it (Depth),
    // the MIR scope it opened in, which its delivered result temp takes (SPEC 16.2.2), and its first non-value end (Ends).
    private readonly record struct Opening(int Mark, int Depth, int Scope, int Ends);
}
