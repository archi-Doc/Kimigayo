// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A try's binding through its plan (SPEC 17.3; DECISIONS R7-M227).
// - Responsibility: BindTry binds the operand, checks it, builds and publishes the try plan and checks the failure path
//   (CheckFailurePath, CheckErrorFit), or, in an anonymous function that still infers its result, lists the try at that function's result
//   context (ResultContext.FailureReturns) for the check at the decided result (CheckFailureReturns); TryFailure is InvalidTry_Kd's
//   adapter row.
// - Inputs: the try, its scope, the operand's Type, the failure return's target (TransferTarget) and the Type a written return there is
//   checked against (ResultTypeOf).
// - Outputs: the TryPlan in the try's plan row (HirTables.TryPlanOf), which MIR lowers HirOp.Try from (MirBuilder.Try); the try's Type,
//   the payload T; each check's record at the try's span: the operand's fails the try, the failure path's are beside it (RecordBeside),
//   since the normal value depends on the operand alone.
// - Invariants: the plan is reused across rebinds and every field is written at each binding; FailureType null means the failure path
//   is rejected with its record (RecordTry, an erasure's own record, the failed written or inferred result it rests on, or the lint
//   walk's InvalidJumpTarget_Kd), that it waits for its function's inferred result (for good in a body CheckUnselectedClosure binds),
//   or, with ErrorFit (Move, Erasure), that its error's erasure is under the failure path's own check (ErasingFailurePath); the
//   failure path is checked where and against what a written `return .None` / `return .Err(error)` at the try's position is, never
//   against the expectation on the try.
// - Prohibitions: no synthesized node; no record of a check that reads a failed input of the same try (SPEC 23.1.2).
public sealed partial class Binding
{
    // SPEC 17.3: the try plan's check a problem at a try records (InvalidTry_Kd's adapter row, TryFailure): its operand, its return
    // target's Type, its error's fit into F. A TypeMismatch at a try without one is its use's (TryPayloadMismatch_Kd).
    private enum TryCheck : byte
    {
        Operand,
        Return,
        ErrorFit,
    }

    // SPEC 17.3: a try binds its operand with no expected Type; an owned Option<T> or Result<T, E> gives the plan, published before the
    // failure path is checked (an erasure of the error reads it, ErasingFailurePath), and the try's value is T.
    private BoundType? BindTry(TryKoto attempt, BindingScope scope)
    {
        var operand = this.BindNode(attempt.Expression, scope);
        if (operand is null)
        {
            return this.Fail(attempt, BindingFailure.Unsupported, true); // SPEC 23.1.2: a failed operand is the try's prerequisite.
        }

        var option = operand.Symbol == this.Library.Option;
        if (operand.Kind != BoundTypeKind.Constructed || operand.Semantics != SemanticsKind.Owner || (!option && operand.Symbol != this.Library.Result))
        {
            return this.Record(
                attempt,
                BindingFailure.TypeMismatch,
                [
                    this.SideFact(ProblemFactKind.Actual, ProblemFactKind.ActualForm, this.FactSite(attempt.Expression), operand),
                    new(ProblemFactKind.Reason, SourceRef.Of(attempt), (long)TryCheck.Operand),
                ]);
        }

        var plan = HirTables.TryPlanOf(attempt) ?? new();
        plan.Operand = operand;
        (plan.Success, plan.Failure) = option ? (this.Library.OptionSome, this.Library.OptionNone) : (this.Library.ResultOk, this.Library.ResultErr);
        (plan.Value, plan.Error) = (operand.Components[0], option ? null : operand.Components[1]);
        plan.Target = TransferTarget(attempt);
        HirTables.WriteTryPlan(attempt, plan);
        this.CheckFailurePath(attempt, plan, scope);
        return Complete(attempt, plan.Value);
    }

    // SPEC 17.3 Return target: the failure return is a `return .None` / `return .Err(error)` at the try's position, checked where and
    // against what that written return is (the JumpKoto binding): at binding, against the target's fixed result or its result context's
    // Target (ResultTypeOf), never the expectation on the try. A function's failed written result rests it whatever Type the body forms
    // (RestsOnSupplier: no record), and a result an anonymous function still infers makes it wait for the decision (CheckFailureReturns).
    // The error fits F by ordinary rules (CheckErrorFit). Each record is beside the try: the normal value depends on the operand alone.
    private void CheckFailurePath(TryKoto attempt, TryPlan plan, BindingScope scope)
    {
        (plan.FailureType, plan.ErrorFit) = (null, default); // A reused plan keeps no earlier binding's failure path.
        if (plan.Target is not { } target)
        {
            return; // The lint walk records the missing target, as for a written return there (KotoHelper.TransfersControl).
        }

        if (target is FunctionKoto function && RestsOnSupplier(this.symbols.GetValueOrDefault(function)?.Type, function.ReturnType))
        {
            return;
        }

        this.resultContexts.TryGetValue(target, out var targetResult);
        var result = this.ResultTypeOf(target, targetResult, scope);
        if (result is null)
        {
            if (targetResult is not null)
            {
                (targetResult.FailureReturns ??= new()).Add(attempt);
            }
            else
            {
                this.RecordTry(attempt, plan.Operand, null, TryCheck.Return);
            }
        }
        else if (result.Kind != BoundTypeKind.Constructed || result.Semantics != SemanticsKind.Owner || result.Symbol != plan.Operand.Symbol)
        {
            this.RecordTry(attempt, plan.Operand, result, TryCheck.Return);
        }
        else if (plan.Error is not { } error)
        {
            plan.FailureType = result;
        }
        else
        {
            this.CheckErrorFit(attempt, plan, error, result);
        }
    }

    // SPEC 17.3 Inference, 23.1.2 (PLAN G1761): the failure returns that waited for `function`'s inferred result, each checked against the
    // decided result in the body's frame, as a written Case return is. With no decided Type they rest on the result's failure: no record.
    private void CheckFailureReturns(FunctionKoto function, ResultContext context)
    {
        if (this.symbols[function].Type is null || context.FailureReturns is not { } waiting)
        {
            return;
        }

        foreach (var attempt in waiting)
        {
            this.CheckFailurePath(attempt, HirTables.TryPlanOf(attempt)!, this.ConstraintScope(attempt));
        }
    }

    // SPEC 17.3, 10.2, 7.7.4: the error's fit into F by ordinary rules, in BindNode's order: the fit; else the erasure of a Closure or
    // Function Item error (ErasesToFunction, the try its use), judged as the failure path's own check: the plan names it (ErrorFit) and
    // withholds FailureType until it passes (ErasingFailurePath), so its value-side records are beside the try and withdraw it
    // (RecordErasure); else, with the erasure still named, it recorded no part of its own (its Receiver, Shape or Dependence part), and
    // the fit's record is beside the try.
    private void CheckErrorFit(TryKoto attempt, TryPlan plan, BoundType error, BoundType result)
    {
        var expected = result.Components[1];
        if (this.FitsValueAt(error, expected, attempt, attempt, out _))
        {
            (plan.FailureType, plan.ErrorFit) = (result, new(HirAcquire.Move, HirAdaptation.None));
            return;
        }

        plan.ErrorFit = new(HirAcquire.Move, HirAdaptation.Erasure);
        if (this.ErasesToFunction(attempt, error, expected, out var failure))
        {
            plan.FailureType = result;
        }
        else if (plan.ErrorFit.Adaptation == HirAdaptation.Erasure)
        {
            plan.ErrorFit = default;
            if (this.RestedFit(attempt, expected, failure) is { } rest)
            {
                this.RecordRead(attempt, rest); // The fit read a limited input: the failure path rests on its record, beside the try.
            }
            else
            {
                this.RecordTry(attempt, error, expected, TryCheck.ErrorFit);
            }
        }
    }

    // A failure-path check's record beside the try (SPEC 17.3; RecordBeside): the Type it read, the Type it was checked against (none
    // where the target has no result Type) and the check, TryFailure's Reason.
    private void RecordTry(TryKoto attempt, BoundType actual, BoundType? expected, TryCheck check)
    {
        var site = this.FactSite(attempt.Expression);
        var read = this.SideFact(ProblemFactKind.Actual, ProblemFactKind.ActualForm, site, actual);
        ProblemFact reason = new(ProblemFactKind.Reason, SourceRef.Of(attempt), (long)check);
        if (expected is null)
        {
            this.RecordBeside(attempt, BindingFailure.TypeMismatch, [read, reason]);
        }
        else
        {
            this.RecordBeside(attempt, BindingFailure.TypeMismatch, [read, this.SideFact(ProblemFactKind.Expected, ProblemFactKind.ExpectedForm, site, expected), reason]);
        }
    }

    // SPEC 17: the requirement of try that failed, as one code per requirement with its evidence: the plan's check its problem records
    // (its Reason), else its use's fit of the payload, with the note that forwarding the complete operand may be meant.
    private (DiagnosticCode Code, object?[]? Evidence, string? Note) TryFailure(Koto node, int problem)
    {
        if (problem >= 0 && this.FactOf(problem, ProblemFactKind.Reason) is { } reason)
        {
            var actual = this.FactOf(problem, ProblemFactKind.Actual) is { } read ? this.report.Value(read) : null;
            var expected = this.FactOf(problem, ProblemFactKind.Expected) is { } fact ? this.report.Value(fact) : null;
            var check = (TryCheck)reason.Value;
            if (check == TryCheck.Operand)
            {
                return (DiagnosticCode.InvalidTry_Kd, [actual!.Name], null);
            }

            if (check == TryCheck.Return)
            {
                return (DiagnosticCode.InvalidTryReturn_Kd, expected is null ? null : [actual!.Name, expected.Name], null);
            }

            return (DiagnosticCode.TypeMismatch_Kd, [DiagnosticTypeName(actual!), DiagnosticTypeName(expected!)], null); // TryCheck.ErrorFit.
        }

        var plan = HirTables.TryPlanOf((TryKoto)node);
        var note = plan is not null && ReferenceEquals(plan.FailureType, plan.Operand)
            ? "Forwarding the complete operand without try is another candidate when it supplies the function result." : null;
        return (DiagnosticCode.TryPayloadMismatch_Kd, plan is null ? null : [plan.Value.Name], note);
    }
}

/// <summary>A try's plan (SPEC 17.3; DECISIONS R7-M&lt;p11e&gt;): what Binding decided for a <c>try</c>, in its plan row
/// (HirTables.TryPlanOf), reused across rebinds and written whole at each binding (Binding.BindTry). The acquisitions are SPEC 17.3's: a
/// by-case Move of the owned payload into the value, and of the error. MIR lowers HirOp.Try from it (MirBuilder.Try).</summary>
internal sealed class TryPlan
{
    /// <summary>Gets or sets the operand's bound Type: an owned <c>Option&lt;T&gt;</c> or <c>Result&lt;T, E&gt;</c>.</summary>
    internal BoundType Operand { get; set; } = default!;

    /// <summary>Gets or sets the success Case's ordinal (Some, Ok).</summary>
    internal int Success { get; set; }

    /// <summary>Gets or sets the failure Case's ordinal (None, Err).</summary>
    internal int Failure { get; set; }

    /// <summary>Gets or sets the payload Type T, the try's value.</summary>
    internal BoundType Value { get; set; } = default!;

    /// <summary>Gets or sets the error Type E of a Result operand; null for an Option.</summary>
    internal BoundType? Error { get; set; }

    /// <summary>Gets or sets the failure return's target, where a <c>return</c> at the try's position goes (Binding.TransferTarget); null
    /// where there is none.</summary>
    internal Koto? Target { get; set; }

    /// <summary>Gets or sets the failure value's Type, the target's result (<c>Option&lt;U&gt;</c>, or a <c>Result&lt;U, F&gt;</c> that E fits);
    /// null where the failure path is rejected, with its record, while it waits for its function's inferred result (for good in a body
    /// Binding.CheckUnselectedClosure binds), or while its error's erasure is judged (Binding.ErasingFailurePath). Its writers:
    /// CheckFailurePath, CheckErrorFit (once the erasure passes) and JudgeErasedOwned (withheld while the erasure's deferred Owned part is
    /// judged).</summary>
    internal BoundType? FailureType { get; set; }

    /// <summary>Gets or sets the conversion the error takes into F, in BindNode's order: (Move, None) where it fits, else (Move, Erasure),
    /// named while ErasesToFunction judges it and withdrawn by a value-side record (RecordErasure) or a failed fit; default for an Option,
    /// before the check and on a withdrawn erasure; read where FailureType is a Result.</summary>
    internal HirAdjust ErrorFit { get; set; }
}
