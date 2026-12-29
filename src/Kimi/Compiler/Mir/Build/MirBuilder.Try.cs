// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

// A try (SPEC 17.3; DECISIONS R7-M227), lowered from its plan (TryPlan).
// - Responsibility: the operand held once as the Subject, one test of its success Case; on success the payload moved into `$try.value`
//   and used into the destination; otherwise the failure value (an enum Case Aggregate of the plan's FailureType, an Err holding
//   `$try.error` as its ErrorFit converts it) delivered to the plan's Target as a written return delivers its operand (Deliver).
// - Inputs: the try's published plan, current wherever its Op is HirOp.Try (HasFacts' Try row); its target open around it.
// - Outputs: the blocks of the two paths, joined where the success value is placed; the failure path's check continuation goes on to
//   the join, or apart where the destination's consumer takes value-less paths apart (Wanted), and is handed to the consumer (Hand).
// - Invariants: `$try.value` and `$try.error` are immutable Var locals of the plan's Types, each moved from its case's payload, each in a
//   Lexical scope of its own path at the try; no second test and no unreachable end; a rejected failure path (FailureType null) is
//   derived from its record, an Opaque value of the try's Type over its Subject (a part built already), without a record of its own.
// - Prohibitions: no synthesized node and no reading of the try's syntax beyond its operand.
internal sealed partial class MirBuilder
{
    private static readonly HirAdjust MoveAdjust = new(HirAcquire.Move, HirAdaptation.None);

    // SPEC 17.3: the success path places the payload into the destination, which a Never payload never reaches (Acquire's NeverRead);
    // the failure path delivers the failure value to the target, then its check continuation joins the success path. A try opens no scope
    // of temporaries: its operand's are its outermost expression's and end with it (SPEC 3.6), as the Subject's storage does. Each path
    // makes the Subject in its own scope, which destroys what is left of it: no Drop stands after the join, where to the right of `and` or
    // `or` it would read the Case of a Subject never made (FunctionCodegen.Glue).
    private void Try(MirPlace destination, TryKoto attempt)
    {
        var plan = HirTables.TryPlanOf(attempt)!;
        var subject = this.Hold(plan.Operand, attempt.Expression, MirLocalRole.Subject);
        this.Assign(subject, attempt.Expression);
        var join = this.body.AddBlock();
        var fail = this.body.AddBlock();
        this.CaseTest(subject, plan.Success, fail, attempt);

        var outer = this.scope;
        this.scope = this.body.AddScope(outer, MirScopeKind.Lexical, SourceRef.Of(attempt));
        var bindings = this.temporaries = this.OpenScope(block: true);
        this.Made(subject);
        var value = this.Payload(subject, plan.Success, plan.Value, "$try.value", attempt);
        // Each path's first statement starts a source statement (SourceInfo): the success value as a body's result does (Result), the
        // failure value as a written `return` does (FailureValue).
        this.statementStart = true;
        this.Use(destination, this.Acquire(MoveAdjust, value, plan.Value, input: false, attempt), attempt);
        var valued = !ReferenceEquals(plan.Value, BoundType.Never);
        this.scope = outer;
        this.CloseScope(bindings);
        this.body.Terminate(this.current, MirTerminator.Goto(join, this.Info(attempt)));

        this.current = fail;
        this.scope = this.body.AddScope(outer, MirScopeKind.Lexical, SourceRef.Of(attempt));
        var failing = this.temporaries = this.OpenScope(block: true);
        this.Made(subject);
        var aside = -1;
        if (plan.FailureType is { } failure && this.TargetIndex(plan.Target!, attempt) is var index and >= 0)
        {
            var (failed, completes) = this.FailureValue(plan, subject, failure, attempt);
            this.Deliver(attempt, index, failed, (Block: -1, Valueless: false), completes, attempt);
            this.CloseScope(failing);
            this.scope = outer;
            aside = this.Wanted(destination) ? this.body.AddBlock() : -1;
            this.body.Terminate(this.current, MirTerminator.Unreachable(this.Info(attempt), aside >= 0 ? aside : join));
        }
        else
        {
            // SPEC 23.1.2: a rejected failure path rests on its record (Binding.CheckFailurePath), or on the Invariant record of a target
            // no construct opened: the try's value there is derived from the Subject, without a record.
            this.SiteUses(subject);
            this.Derived(attempt, destination, Completes(attempt));
            this.CloseScope(failing);
            this.scope = outer;
            this.body.Terminate(this.current, MirTerminator.Goto(join, this.Info(attempt)));
        }

        this.Hand(join, aside, valued, this.Info(attempt));
    }

    // SPEC 17.3: a case's payload moved from the Subject into an immutable Var local of its Type, live in the innermost block's scope.
    private MirPlace Payload(MirPlace subject, int ordinal, BoundType type, string name, Koto attempt)
    {
        var local = new MirPlace(this.Live(this.body.AddLocal(compilation.Types, new(type, MirLocalKind.Var, this.Info(attempt, local: true), Name: name)), this.lexical));
        var payload = this.body.Project(compilation.Types, this.body.Project(compilation.Types, subject, MirProjectionKind.Downcast, ordinal), MirProjectionKind.Field, 0);
        this.Use(local, MirOperand.Move(payload), attempt);
        return local;
    }

    // SPEC 17.3, 14.9.3: the failure value in a temp of the failure Type and whether it completes: `.None`, or `.Err(error)` with the
    // error read as ErrorFit converts it into F, a Never error read so (NeverRead: the try is no Never form of its own), which does not
    // complete. Its first statement after the error's payload starts a source statement, as a written `return` does.
    private (MirOperand Value, bool Completes) FailureValue(TryPlan plan, MirPlace subject, BoundType failure, Koto attempt)
    {
        var start = this.body.Operands.Length;
        var count = 0;
        var completes = true;
        MirPlace? held = plan.Error is { } type ? this.Payload(subject, plan.Failure, type, "$try.error", attempt) : null;
        this.statementStart = true;
        if (held is { } error)
        {
            completes = !this.IsNever(error);
            var read = completes ? this.Acquire(plan.ErrorFit, error, failure.Components[1], input: false, attempt)
                : this.NeverRead(plan.ErrorFit, error, failure.Components[1], input: false, attempt);
            (start, count) = (this.body.AddOperand(read), 1);
        }

        var temp = this.Hold(failure, attempt);
        this.Set(temp, MirRvalue.Aggregate(MirAggregateKind.Adt, start, count, failure, plan.Failure), attempt);
        return (MirOperand.Move(this.Made(temp)), completes);
    }
}
