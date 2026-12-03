// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The publication of Binding's diagnostics (ReportDiagnostics), after the final analysis.
// - Responsibility: each direct issue reported with the facts its check recorded (ReportProblem or ReportIssue; at most one explanation
//   table answers for a node's first failure), each derived issue with its prerequisite keys, the non-failing records and SPEC 23.2.2's fallback for an incomplete pass without an Error.
// - Inputs: the latest pass's issues, derived issues and explanation tables; a refused library's refusal (LibraryLayer.Refusal), which
//   Core publishes. Outputs: the Binding partition's records. The library's freeze reports the library pass's records through
//   the same per-record steps (ReportFailures, ReportNonFailingRecords) while its tables stand.
// - Invariants: invoked after final analysis, not between Mods; each call replaces the partition's records. R7-E5 deletes ReportIssue's chain.
// - Prohibitions: no failure is decided and no node's binding state is written here; a query's memo of a final fact
//   (ReachedThroughBorrow) may be filled.
public sealed partial class Binding
{
    /// <summary>Records Binding's facts, replacing any it recorded before. Invoke after final analysis, not between Mods.</summary>
    public void ReportDiagnostics()
    {
        var diagnostics = this.compilation.Diagnostics;
        diagnostics.Invalidate(DiagnosticPartition.Binding);
        this.ReportFailures(this.issuesView, this.derivedIssuesView);
        if (this.Library.Layer.Refusal is { } refusal)
        {
            this.compilation.PublishRefusal(refusal); // A refused library's records (PLAN G949 Stage 2 U2a, C2 (4); ruling 40).
        }

        if (this.Result.Mode == BindingMode.Final)
        {
            this.ReportNonFailingRecords();

            // SPEC 23.2.2: an incomplete Binding without an Error in it or an earlier phase reports one fallback at its
            // first incomplete node. It marks a missing report, a compiler defect to repair where it occurs.
            if (!this.Result.IsComplete && !diagnostics.HasErrorsThrough(DiagnosticPartition.Binding) && this.FirstIncompleteNode() is { } first)
            {
                var failure = this.RecordedFailure(first);
                first.ReportDerivedIn(this.compilation.StoreOf(first), DiagnosticRequirement.Binding(failure == BindingFailure.None ? BindingFailure.MissingType : failure), [DiagnosticKey.Unresolved]);
            }
        }
    }

    // SPEC 7.7.3: the call a closure's minimum receiver needs, and the calls a Callable receiver permits.
    private static string CallReceiverText(SemanticsKind receiver)
        => receiver switch { SemanticsKind.Ref => "a Shared call", SemanticsKind.Uniq => "an Exclusive call", _ => "a Consuming call" };

    private static string PermittedCallsText(SemanticsKind receiver)
        => receiver switch { SemanticsKind.Ref => "Shared calls only", SemanticsKind.Uniq => "Shared and Exclusive calls only", _ => "every call" };

    // The limit a Resource record of Binding names (SPEC 8.3.3 Limits, 23.1.1): each implementation limit Binding records at a node is a row;
    // AnalysisLimit_Kd, OQ1's one shared analysis-limit record (the owner's O-484 (3 ii)), names its bound as its second argument. A
    // failure without facts is the premise closure's (RefuseProof's, the identity table's Limit class); a problem names its bound by its
    // Reason fact (ReportProblem).
    private static (long Limit, string? Bound)? ImplementationLimit(BindingFailure failure)
        => failure switch
        {
            BindingFailure.TypeHeightLimit => (TypeHeightLimit, null),
            BindingFailure.AnalysisLimit => AnalysisLimitOf(AnalysisBound.PremiseClosure),
            BindingFailure.ResolutionWorkLimit => (ResolutionWorkLimit, null),
            _ => null,
        };

    // Each analysis limit under AnalysisLimit_Kd: its bound and the text naming it.
    private static (long Limit, string? Bound) AnalysisLimitOf(AnalysisBound bound)
        => bound switch
        {
            AnalysisBound.PremiseClosure => (PremiseClosureLimit, "rounds of the premises' closure (a request's extension rounds, or one associated-Type binding's uses along a chain of completed bindings)"),
            AnalysisBound.InferenceStates => (InferenceStateLimit, "held states of one component of associated-Type inference"),
            AnalysisBound.PassPairs => (PassPairLimit, "pass pairs and their follow tests of one decision on expanding recursion among Contracts"),
            _ => throw new InvalidOperationException("An analysis bound without a row of AnalysisLimitOf (InternalInvariant)."),
        };

    // SPEC 4.3.4: a noinit directive's closed reason, with the declaration it initializes.
    private static void ReportNoInit(Koto directive, DiagnosticCollection? store, in BindingProblem problem, NoInitProblem reason)
    {
        var variable = (VariableKoto)directive.Parent!;
        var text = reason switch
        {
            NoInitProblem.LocalVar => "the declaration is not a local var",
            NoInitProblem.Holes => "the annotation contains a length or element Type hole",
            NoInitProblem.Element => $"owner Scalar is not proven for element {DiagnosticTypeName(variable.TypeKoto!.BoundType!.Components[0])}",
            _ => "the declaration requires an explicit fixed-array Type annotation",
        };
        directive.ReportIn(store, problem.Requirement, problem.Code, evidence: [text], related: [("declaration", variable.TypeKoto ?? variable.NameKoto, "declaration requiring initialization")]);
    }

    // SPEC 8.7.3: an object form, creation, cast or runtime test over a Type that opts out of ObjectPayload, naming and relating the
    // declaration that opts out (FailObjectPayload).
    private static void ReportObjectPayload(Koto use, DiagnosticCollection? store, in BindingProblem problem, Koto declaration)
        => use.ReportIn(store, problem.Requirement, problem.Code, declaration.BoundSymbol!.Name, related: [("declaration", declaration, "declaration opting out of ObjectPayload")], condition: problem.Condition);

    // SPEC 4.3.1: a local fixed-array annotation's closed reason, with the syntax that supplies or requires the evidence and the sides a
    // conflict compared (RecordArrayInference).
    private void ReportArrayInference(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var reason = (ArrayInferenceProblem)facts[0].Value;
        var text = reason switch
        {
            ArrayInferenceProblem.Element => "the initializer supplies no element Type for this hole",
            ArrayInferenceProblem.Length => "the initializer supplies no fixed-array length for this hole",
            ArrayInferenceProblem.LengthConflict => $"this dimension has length {DiagnosticLengthName(this.report.Length(facts[2]))} but earlier initializer evidence established {DiagnosticLengthName(this.report.Length(facts[3]))}",
            _ => $"the annotation requires {this.SideOf(facts[3])} here, but the initializer has {DiagnosticTypeName(this.report.Value(facts[2]))}",
        };
        var label = reason is ArrayInferenceProblem.Element or ArrayInferenceProblem.Length ? "initializer supplying the evidence" : "fixed-array annotation";
        node.ReportIn(store, problem.Requirement, problem.Code, evidence: [text], related: [("context", this.compilation.SyntaxOf(facts[1].Site), label)]);
    }

    // SPEC 4.6.4, 14.6.2: a range Subject that does not satisfy its selected entry (refuted) or is not proven to (unknown), from its facts
    // (FailIterationSubject): the entry declaration related (role 2, "entry") and the kept proposition, whose subject is the range Type. A
    // refuted record shows the range, the entry and the two boundary Types (the catalog's label); its Notes went by code (R7-E3 E3a-3, M3).
    private void ReportRangeIteration(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var entry = this.compilation.SyntaxOf(this.FactOf(index, ProblemFactKind.Related)!.Value.Site);
        var subject = this.report.Constraint(this.FactOf(index, ProblemFactKind.Constraint)!.Value).Subject!;
        var name = entry.BoundSymbol!.Name;
        var evidence = (BindingFailure)problem.Requirement.Kind == BindingFailure.UnsatisfiedConstraint
            ? new object?[] { DiagnosticTypeName(subject), name, DiagnosticTypeName(subject.Components[0]), DiagnosticTypeName(subject.Components[1]) } : null;
        node.ReportIn(store, problem.Requirement, problem.Code, evidence: evidence, related: [("entry", entry, name)], condition: problem.Condition);
    }

    // SPEC 23.2.2's fallback site: the first node whose recorded state is not Resolved, the program part's nodes first, then the library
    // layer's.
    private Koto? FirstIncompleteNode()
    {
        foreach (var node in this.nodesView)
        {
            if (this.RecordedState(node) != BindingState.Resolved)
            {
                return node;
            }
        }

        return null;
    }

    // Publishes one direct failure with the facts its check recorded (ReportProblem).
    private void ReportIssue(BindingIssue issue)
    {
        var requirement = DiagnosticRequirement.Binding(issue.Failure);
        var store = this.compilation.StoreOf(issue.Node); // Core's store decision (PLAN G949 Stage 2 U3-3): a library node's record is this compilation's.
        if (issue.Problem >= 0 && this.ReportProblem(issue.Node, store, issue.Problem))
        {
            // Its facts are the record (Binding.Problems).
        }
        else if (issue.Failure == BindingFailure.Unsupported)
        {
            // SPEC 23.1.1: a form outside the implemented subset is located only: at the part its check recorded, a function at its
            // signature.
            var span = this.LocatedPart(issue.Problem) ??
                (issue.Node is FunctionKoto { SignatureSpan.Length: > 0 } function ? function.SignatureSpan : (SourceSpan?)null);
            issue.Node.ReportIn(store, requirement, issue.Code, condition: this.ConditionOf(issue.Problem), span: span);
        }
        else if (issue.Failure == BindingFailure.CaseLimit)
        {
            this.ReportCaseLimit(issue.Node, store, requirement);
        }
        else if (ImplementationLimit(issue.Failure) is { } limit)
        {
            issue.Node.ReportIn(store, requirement, issue.Code, limit.Limit, limit.Bound);
        }
        else if (issue.Failure == BindingFailure.QualificationRequired)
        {
            this.ReportQualification(issue.Node, store, requirement);
        }
        else if (issue.Code == DiagnosticCode.InvalidTry_Kd)
        {
            var (code, evidence, note) = this.TryFailure(issue.Node, issue.Problem);
            issue.Node.ReportIn(store, requirement, code, condition: this.ConditionOf(issue.Problem), note: note, evidence: evidence);
        }
        else if (issue.Code == DiagnosticCode.InvalidTypeFormation_Kd && issue.Node is GenericsKoto { BoundSymbol.LibraryDeclaration: KimiDeclarationId.Loan })
        {
            // SPEC 15.3.5: the formation condition of Loan<T>.
            issue.Node.ReportIn(
                store,
                requirement,
                issue.Code,
                note: "Loan<T> keeps the dependency of a borrow value, so T must be a complete ref, uniq, objref or objuniq borrow Type");
        }
        else if (issue.Code == DiagnosticCode.DuplicateBinding_Kd && issue.Node is TypeSemanticsKoto { BindingSetName: { } reusedSet } bindingSet)
        {
            this.ReportDuplicateBindingSet(bindingSet, store, reusedSet, requirement, issue.Code);
        }
        else if (issue.Code == DiagnosticCode.TypeMismatch_Kd && issue.Problem >= 0)
        {
            // The subject stays the failed node; the location is the syntax that shows the two Types.
            var mismatch = this.Mismatch(issue.Problem);
            issue.Node.ReportIn(store, requirement, issue.Code, at: mismatch.At, evidence: [DiagnosticTypeName(mismatch.Actual), DiagnosticTypeName(mismatch.Expected)], condition: this.ConditionOf(issue.Problem));
        }
        else if (issue.Failure == BindingFailure.InvalidConstraint)
        {
            // A plain Fail(node, InvalidConstraint) keeps no problem until its site records one (R7-E3's call sites; until R7-E5,
            // Constraints.Requirements' cause-less branch and Contracts' invalid Contract, which read the node's own earlier failure or a
            // failed part); it reaches the adapter's one InvalidConstraint row (F's C2 ruling 306).
            this.ReportConstraint(issue.Node, store, requirement, issue.Code, 0);
        }
        else
        {
            issue.Node.ReportIn(store, requirement, issue.Code, evidence: issue.Code is DiagnosticCode.SharedPathAccess_Kd or DiagnosticCode.TransferRequired_Kd ? [issue.Node.ToString()] : null);
        }
    }

    // Each failure record of a pass's lists through its per-record step (ReportIssue, ReportDerived), and the pass's siteless height
    // refusal: ReportDiagnostics over the composed views, and the library's freeze over the library pass's own lists while its
    // explanation tables stand (PLAN G949 Stage 2 U2a, C1). Generic, so a composed view is read without boxing.
    private void ReportFailures<TIssues, TDerived>(TIssues issues, TDerived derivedIssues)
        where TIssues : IReadOnlyList<BindingIssue>
        where TDerived : IReadOnlyList<BindingIssue>
    {
        if (this.sitelessHeightRefusal)
        {
            this.compilation.Diagnostics.Report(DiagnosticPartition.Binding, DiagnosticCode.InternalInvariant_Kd, this.compilation.Project.Input); // Binding.TypeHeight.cs
        }

        for (var i = 0; i < issues.Count; i++)
        {
            this.ReportIssue(issues[i]);
        }

        this.ReportOutsideIssues();
        for (var i = 0; i < derivedIssues.Count; i++)
        {
            this.ReportDerived(derivedIssues[i]);
        }
    }

    // Publishes one derived failure (SPEC 23.1.2) into Core's store decision for the node: a problem IsDerived derives, with the keys its
    // own requirement rests on; one only its missing-information cause derives (MissingInformationCause, R7-M62), with that cause's slot
    // key, the adapter row's key until R7-E5 a1. IsDerived answers here as it did at CollectProblem: no Binding write runs between
    // CountStates and ReportDiagnostics (Binding.Check's and this file's contracts), as ReportOutsideIssues' report-time IsDerived also
    // relies.
    private void ReportDerived(BindingIssue issue)
        => issue.Node.ReportDerivedIn(
            this.compilation.StoreOf(issue.Node),
            DiagnosticRequirement.Binding(issue.Failure),
            this.MissingInformationCause(issue) is { } cause && !this.IsDerived(issue.Node, issue) ? [cause.KeyIn(this.compilation.StoreOf(cause), DiagnosticRequirement.Binding(cause.BindingFailure))] : this.PrerequisiteKeys(issue.Node, issue.Failure, this.InputPart(issue.Node, issue)),
            this.ConditionOf(issue.Problem));
}
