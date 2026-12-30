// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// A try's binding through its plan (SPEC 17.3; DECISIONS R7-M227).
// - Responsibility: BindTry binds the operand, checks it, builds and publishes the try plan and checks the failure path
//   (CheckFailurePath, CheckErrorFit), or, in an anonymous function that still infers its result, lists the try at that function's result
//   context (ResultContext.FailureReturns) for the check at the decided result (CheckFailureReturns); ReportTry renders the
//   records of its three requirements (TryOperand, TryReturnTarget, TryPayload); the error's fit is an ordinary TypeMismatch.
// - Inputs: the try, its scope, the operand's Type, the failure return's target (TransferTarget) and the Type a written return there is
//   checked against (ResultTypeOf).
// - Outputs: the TryPlan in the try's plan row (HirTables.TryPlanOf), which MIR lowers HirOp.Try from (MirBuilder.Try); the try's Type,
//   the payload T; each check's record at the try's span: the operand's fails the try, the failure path's are beside it (RecordBeside),
//   since the normal value depends on the operand alone.
// - Invariants: the plan is reused across rebinds and every field is written at each binding; FailureType null means the failure path
//   is rejected with its record (RecordTry, the error's fit, an erasure's own record, the failed written or inferred result it rests on, or the lint
//   walk's InvalidJumpTarget_Kd), that it waits for its function's inferred result (for good in a body CheckUnselectedClosure binds),
//   or, with ErrorFit (Move, Erasure), that its error's erasure is under the failure path's own check (ErasingFailurePath); the
//   failure path is checked where and against what a written `return .None` / `return .Err(error)` at the try's position is, never
//   against the expectation on the try.
// - Prohibitions: no synthesized node; no record of a check that reads a failed input of the same try (SPEC 23.1.2).
public sealed partial class Binding
{
    // SPEC 17.3: a try binds its operand with no expected Type; an owned Option<T> or Result<T, E> gives the plan, published before the
    // failure path is checked (an erasure of the error reads it, ErasingFailurePath), and the try's value is T.
    private BoundType? BindTry(TryKoto attempt, BindingScope scope)
    {
        var operand = this.BindNode(attempt.Expression, scope);
        if (operand is null)
        {
            return this.RecordPending(attempt, BindingRequirement.Unsupported, this.FailedInput(attempt.Expression) is { } input ? [input] : []); // SPEC 23.1.2: a failed operand is the try's input.
        }

        var option = operand.Symbol == this.Library.Option;
        if (operand.Kind != BoundTypeKind.Constructed || operand.Semantics != SemanticsKind.Owner || (!option && operand.Symbol != this.Library.Result))
        {
            return this.Record(
                attempt,
                BindingRequirement.TryOperand,
                [this.SideFact(ProblemFactKind.Actual, ProblemFactKind.ActualForm, this.FactSite(attempt.Expression), operand)]);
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
            return; // The lint walk or the verification records the invalid transfer, as for a written return there (TransferTarget).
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
                this.RecordTry(attempt, plan.Operand, null);
            }
        }
        else if (result.Kind != BoundTypeKind.Constructed || result.Semantics != SemanticsKind.Owner || result.Symbol != plan.Operand.Symbol)
        {
            this.RecordTry(attempt, plan.Operand, result);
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

    // SPEC 17.3, 10.2, 3.5.3, 7.7.4: the error's fit into F by ordinary rules, in BindNode's order: the fit; else the value read of the read
    // Type its reference layers end in; else the erasure of a Closure or Function Item error (ErasesToFunction, the try its use), judged as
    // the failure path's own check: the plan names it (ErrorFit) and withholds FailureType until it passes (ErasingFailurePath), so its
    // value-side records are beside the try and withdraw it (RecordErasure); else, with the erasure still named, it recorded no part of its
    // own (its Receiver, Shape or Dependence part), and the fit's record is beside the try.
    private void CheckErrorFit(TryKoto attempt, TryPlan plan, BoundType error, BoundType result)
    {
        var expected = result.Components[1];
        if (this.FitsValueAt(error, expected, attempt, out _))
        {
            (plan.FailureType, plan.ErrorFit) = (result, new(HirAcquire.Move, HirAdaptation.None));
            return;
        }

        if (this.ReadTypeReferent(error, attempt) is { } read && this.FitsValueAt(read, expected, attempt, out _))
        {
            (plan.FailureType, plan.ErrorFit) = (result, new(HirAcquire.None, HirAdaptation.ReferentRead));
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
                this.Rest(attempt, RestRole.Read, rest); // The fit read a limited input: the failure path rests on its record, beside the try.
            }
            else
            {
                var site = this.FactSite(attempt);
                this.RecordBeside(
                    attempt,
                    BindingRequirement.TypeMismatch,
                    [this.SideFact(ProblemFactKind.Actual, ProblemFactKind.ActualForm, site, error), this.SideFact(ProblemFactKind.Expected, ProblemFactKind.ExpectedForm, site, expected)]);
            }
        }
    }

    // The return target's record beside the try (SPEC 17.3; RecordBeside): the operand's Type, and the result's it cannot return to (none
    // where the target has no result Type).
    private void RecordTry(TryKoto attempt, BoundType operand, BoundType? result)
    {
        var site = this.FactSite(attempt.Expression);
        var read = this.SideFact(ProblemFactKind.Actual, ProblemFactKind.ActualForm, site, operand);
        this.RecordBeside(
            attempt,
            BindingRequirement.TryReturnTarget,
            result is null ? [read] : [read, this.SideFact(ProblemFactKind.Expected, ProblemFactKind.ExpectedForm, site, result)]);
    }

    // The records of the try's own requirements from their facts (SPEC 17.3): the operand's Type, with the result's where the failure path
    // cannot return to it; the payload's Type from the plan, with the note that forwarding the complete operand may be meant.
    private void ReportTry(TryKoto attempt, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        object?[]? evidence;
        string? note = null;
        if ((BindingRequirement)problem.Requirement.Kind == BindingRequirement.TryPayload)
        {
            var plan = HirTables.TryPlanOf(attempt);
            evidence = plan is null ? null : [plan.Value.Name];
            note = plan is not null && ReferenceEquals(plan.FailureType, plan.Operand)
                ? "Forwarding the complete operand without try is another candidate when it supplies the function result." : null;
        }
        else
        {
            var operand = this.report.Value(this.FactOf(index, ProblemFactKind.Actual)!.Value).Name;
            evidence = (BindingRequirement)problem.Requirement.Kind == BindingRequirement.TryOperand ? [operand]
                : this.FactOf(index, ProblemFactKind.Expected) is { } result ? [operand, this.report.Value(result).Name] : null;
        }

        attempt.ReportIn(store, problem.Requirement, problem.Code, note: note, evidence: evidence, condition: problem.Condition);
    }
}

/// <summary>A try's plan (SPEC 17.3; DECISIONS R7-M227): what Binding decided for a <c>try</c>, in its plan row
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

    /// <summary>Gets or sets the conversion the error takes into F, in BindNode's order: (Move, None) where it fits, (None, ReferentRead)
    /// where the value below its reference layers does, else (Move, Erasure), named while ErasesToFunction judges it and withdrawn by a
    /// value-side record (RecordErasure) or a failed fit; default for an Option, before the check and on a withdrawn erasure; read where
    /// FailureType is a Result.</summary>
    internal HirAdjust ErrorFit { get; set; }
}
