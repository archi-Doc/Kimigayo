// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Binding's recorder (R7-E1; DIAGNOSTICS 4.1): a check records its failure as a problem with typed facts in BindingReport.
// - Responsibility: Record, a check's problem; ClearFailure, how a failure leaves a node inside a pass; the one table from a failure to its
//   code (CodeOf); the summary's walk of a failed node's problems, each direct or derived by its own requirement (CollectProblem,
//   CollectProblems); the adapter's reads of a problem's facts (ReportProblem, Mismatch, LocatedPart, FactOf).
// - Inputs: a node, its failure and the facts its check read.
// - Outputs: a problem and its facts in the report; the node's state and failure, through Fail, as its first failure; a node's further
//   issues, each by its own code and condition. Record is a check's way in, and an Origin record's is RecordOrigin
//   (Binding.CallRelations.Records.cs); a problem that sets no slot is an Origin record beside its node's slot, a problem beside its node
//   (RecordBeside: a selected input's located limit, PLAN G254c, an exclusive borrow of an owning raw layer's Place, SPEC 5.7 J4, or a
//   try's failure path, SPEC 17.3) or a report's Defect.
// - Invariants: one way in data: a problem writes the slot, and no slot value becomes a problem's key, code or facts. Not one way in
//   control: until a family migrates, its sites read the slot to decide whether to record. A node without a failure has no linked problem
//   but one that sets no slot: a pass's reset empties the report, and inside a pass a failure leaves through ClearFailure or a snapshot
//   that saves its chain. A problem beside its node is recorded only where its borrow or operation is final: a located limit and an
//   implicit exclusive borrow at a selected input (JudgeSelectedInput: judged once per pass, never adapted again at another Type; a
//   candidate trial records nothing), an explicit exclusive borrow at its conversion's arm head or, for a case adaptation, at its case row,
//   a `uniq` match binding at its position (RecordOwningLayerBorrow), a try's failure path at the try (Binding.Try: it reads the target's
//   fixed result or the Target set before the body binds, never the expectation). So it leaves only with the pass's reset or a trial's
//   snapshot, never through ClearFailure. The Final summary publishes a node's problems that set no slot, those outside Binding.Issues
//   aside (OutsideIssues: ReportOutsideIssues', an owning-layer borrow's included), and counts the node as limited (Binding.Check).
// - Prohibitions: no failure is decided and no message rendered here.
public sealed partial class Binding
{
    private readonly BindingReport report = new();

    /// <summary>Clears a node's failure for a retried attempt: its problems go with it.</summary>
    /// <param name="node">The node.</param>
    internal void ClearFailure(Koto node)
    {
        this.SetRecordedFailure(node, BindingFailure.None);
        this.UnlinkProblems(node);
    }

    // A located part's Span fact: start above, length below, read back by LocatedPart.
    private static ProblemFact LocatedFact(Koto node, SourceSpan part)
        => new(ProblemFactKind.Span, SourceRef.Of(node), ((long)part.Start << 32) | (uint)part.Length);

    private static SourceSpan LocatedPart(ProblemFact fact) => new((int)(fact.Value >> 32), (int)fact.Value);

    // The code of a failure at a node: the one table, with the rows that read the node until their checks record their own (E3, E4).
    private DiagnosticCode CodeOf(Koto node, BindingFailure failure)
    {
        var code = failure switch
        {
            BindingFailure.InvalidTestDefinition => DiagnosticCode.InvalidTestDefinition_Kd,
            BindingFailure.InvalidLayoutAttribute => DiagnosticCode.InvalidLayoutAttribute_Kd,
            BindingFailure.ConflictingLayout => DiagnosticCode.ConflictingLayout_Kd,
            BindingFailure.InvalidLibraryImport => DiagnosticCode.InvalidLibraryImport_Kd,
            BindingFailure.MissingNativeRequirement => DiagnosticCode.MissingNativeRequirement_Kd,
            BindingFailure.InvalidImportSignature => DiagnosticCode.InvalidImportSignature_Kd,
            BindingFailure.ConflictingImportSignature => DiagnosticCode.ConflictingImportSignature_Kd,
            BindingFailure.ConflictingRuntimeSymbol => DiagnosticCode.ConflictingRuntimeSymbol_Kd,
            BindingFailure.ConflictingImportSupply => DiagnosticCode.ConflictingImportSupply_Kd,
            BindingFailure.DirectCallFunctionValue => DiagnosticCode.DirectCallFunctionValue_Kd,
            BindingFailure.UnavailableReservedImport => DiagnosticCode.UnavailableReservedImport_Kd,
            BindingFailure.SplitCLayoutStorage => DiagnosticCode.SplitCLayoutStorage_Kd,
            BindingFailure.InvalidInlineLayout => DiagnosticCode.InvalidInlineLayout_Kd,
            BindingFailure.MissingName or BindingFailure.MissingType => DiagnosticCode.UnresolvedBinding_Kd,
            BindingFailure.QualificationRequired => DiagnosticCode.QualificationRequired_Kd,
            BindingFailure.Ambiguous => DiagnosticCode.AmbiguousBinding_Kd,
            BindingFailure.Duplicate => DiagnosticCode.DuplicateBinding_Kd,
            BindingFailure.DuplicateDictionaryKey => DiagnosticCode.DuplicateDictionaryKey_Kd,
            BindingFailure.TypeMismatch => DiagnosticCode.TypeMismatch_Kd,
            BindingFailure.NotCallable => DiagnosticCode.NotCallable_Kd,
            BindingFailure.NoApplicableCandidate => DiagnosticCode.NoApplicableOverload_Kd,
            BindingFailure.Cycle => DiagnosticCode.CyclicBinding_Kd,
            BindingFailure.CaseLimit => DiagnosticCode.OwnershipCaseLimit_Kd,
            BindingFailure.TypeHeightLimit => DiagnosticCode.TypeHeightLimit_Kd,
            BindingFailure.AnalysisLimit => DiagnosticCode.AnalysisLimit_Kd,
            BindingFailure.ResolutionWorkLimit => DiagnosticCode.ResolutionWorkLimit_Kd,
            BindingFailure.InvalidAssignment => DiagnosticCode.InvalidAssignment_Kd,
            BindingFailure.InvalidLiteral => DiagnosticCode.InvalidNumericLiteral_Kd,
            BindingFailure.Access => DiagnosticCode.InaccessibleBinding_Kd,
            BindingFailure.Capture => DiagnosticCode.InvalidCaptureBinding_Kd,
            BindingFailure.InvalidOrigin => DiagnosticCode.InvalidOriginBinding_Kd,
            BindingFailure.MissingOrigin => DiagnosticCode.MissingOriginBinding_Kd,
            BindingFailure.InvalidTypeFormation => DiagnosticCode.InvalidTypeFormation_Kd,
            BindingFailure.InvalidConstraint => DiagnosticCode.InvalidConstraint_Kd,
            BindingFailure.InvalidSelfClause => DiagnosticCode.InvalidSelfClause_Kd,
            BindingFailure.ClosedContractConformance => DiagnosticCode.ClosedContractConformance_Kd,
            BindingFailure.ArithmeticConformance => DiagnosticCode.InvalidArithmeticConformance_Kd,
            BindingFailure.ArithmeticSelection => DiagnosticCode.ArithmeticSelection_Kd,
            BindingFailure.ArithmeticDirection => DiagnosticCode.ArithmeticDirection_Kd,
            BindingFailure.NotIndexable => DiagnosticCode.NotIndexable_Kd,
            BindingFailure.NotObjectPayload => DiagnosticCode.NotObjectPayload_Kd,
            BindingFailure.UnprovenConstraint => DiagnosticCode.UnprovenConstraint_Kd,
            BindingFailure.UnsatisfiedConstraint => DiagnosticCode.UnsatisfiedConstraint_Kd,
            BindingFailure.MissingImplementation => DiagnosticCode.MissingContractImplementation_Kd,
            BindingFailure.IncompatibleImplementation => DiagnosticCode.IncompatibleContractImplementation_Kd,
            BindingFailure.InvalidAssociatedType => DiagnosticCode.InvalidAssociatedType_Kd,
            BindingFailure.AssociatedInference => DiagnosticCode.AssociatedTypeInferenceFailed_Kd,
            BindingFailure.InvalidPattern => DiagnosticCode.InvalidPattern_Kd,
            BindingFailure.NonExhaustiveMatch => DiagnosticCode.NonExhaustiveMatch_Kd,
            BindingFailure.TransferRequired => DiagnosticCode.TransferRequired_Kd,
            BindingFailure.MissingSpecializationTarget => DiagnosticCode.MissingSpecializationTarget_Kd,
            BindingFailure.SpecializationInputMismatch => DiagnosticCode.SpecializationInputMismatch_Kd,
            BindingFailure.ExclusiveBorrowRequired => DiagnosticCode.ExclusiveBorrowRequired_Kd,
            BindingFailure.ParameterShapeMismatch => DiagnosticCode.ParameterShapeMismatch_Kd,
            BindingFailure.UnboundTypeArgument => DiagnosticCode.UnboundTypeArgument_Kd,
            BindingFailure.UnprovenAcquisitionCorrelation => DiagnosticCode.UnprovenAcquisitionCorrelation_Kd,
            BindingFailure.ConstructorSelectionChanged => DiagnosticCode.ConstructorSelectionChanged_Kd,
            BindingFailure.BoundMethodValue => DiagnosticCode.BoundMethodValue_Kd,
            BindingFailure.OriginRelation => this.SlotProblem(node) is >= 0 and var slot ? this.report.Problem(slot).Code
                : throw new InvalidOperationException("An Origin relation slot has its problem (InternalInvariant; R7-E4 E4d)."),
            BindingFailure.OriginContract => DiagnosticCode.UnprovenOriginContract_Kd,
            BindingFailure.InvalidEffectBound => DiagnosticCode.InvalidEffectBound_Kd,
            BindingFailure.ArrayAnnotationInference => DiagnosticCode.ArrayAnnotationInference_Kd,
            BindingFailure.NoInit => DiagnosticCode.InvalidNoInit_Kd,
            BindingFailure.SharedBindingAssignment => DiagnosticCode.SharedBindingAssignment_Kd,
            BindingFailure.ExclusiveBindingAssignment => DiagnosticCode.ExclusiveBindingAssignment_Kd,
            BindingFailure.SharedPathAccess => DiagnosticCode.SharedPathAccess_Kd,
            BindingFailure.ExclusivePathTake => DiagnosticCode.ExclusivePathTake_Kd,
            BindingFailure.OwningLayerBorrow => DiagnosticCode.OwningLayerBorrow_Kd,
            BindingFailure.ReceiverShapeMismatch => DiagnosticCode.ReceiverShapeMismatch_Kd,
            BindingFailure.AccessorReceiverShape => DiagnosticCode.AccessorReceiverShape_Kd,
            BindingFailure.BareOwningShorthand => DiagnosticCode.BareOwningShorthand_Kd,
            BindingFailure.NonCopyOperand => DiagnosticCode.NonCopyOperand_Kd,
            BindingFailure.NonNumericOperand => DiagnosticCode.NonNumericOperand_Kd,
            BindingFailure.NonIntegerOperand => DiagnosticCode.NonIntegerOperand_Kd,
            BindingFailure.OperatorNotDefined => DiagnosticCode.OperatorNotDefined_Kd,
            BindingFailure.InvalidShiftCount => DiagnosticCode.InvalidShiftCount_Kd,
            BindingFailure.InvalidWrapConversion => DiagnosticCode.InvalidWrapConversion_Kd,
            BindingFailure.InvalidBitConversion => DiagnosticCode.InvalidBitConversion_Kd,
            BindingFailure.GenericBitConversion => DiagnosticCode.GenericBitConversion_Kd,
            BindingFailure.VirtualDeclaration => DiagnosticCode.InvalidVirtualDeclaration_Kd,
            BindingFailure.MissingOverrideTarget => DiagnosticCode.MissingOverrideTarget_Kd,
            BindingFailure.AmbiguousOverrideTarget => DiagnosticCode.AmbiguousOverrideTarget_Kd,
            BindingFailure.OverrideContractMismatch => DiagnosticCode.OverrideContractMismatch_Kd,
            BindingFailure.DuplicateOverride => DiagnosticCode.DuplicateOverride_Kd,
            BindingFailure.UnprovenOverrideCondition => DiagnosticCode.UnprovenOverrideCondition_Kd,
            BindingFailure.BaseCall => DiagnosticCode.InvalidBaseCall_Kd,
            BindingFailure.Internal => DiagnosticCode.InternalInvariant_Kd,
            _ => DiagnosticCode.Unsupported_Kd,
        };

        if (failure == BindingFailure.TypeMismatch && node is TryKoto)
        {
            code = DiagnosticCode.InvalidTry_Kd;
        }
        else if (failure == BindingFailure.TransferRequired && PreparedRoot(node))
        {
            code = DiagnosticCode.DefaultArgumentMove_Kd; // SPEC 7.2.3 (Q8-4, Q8-8): a default never moves a preceding argument.
        }

        return code;
    }

    // SPEC 23.1.2, DIAGNOSTICS 4.1/4.3 (R7-E5 b1): the one adder. A check's problem at its key's condition, leaving its node Invalid (a definite verdict) or
    // Unresolved (a later pass may resolve it; MarkUnresolved's rule keeps an Invalid node Invalid). Fail sets the state and slot of the node's first failure,
    // and its state write numbers the node, so the subject numbers nothing new; the slot keeps the condition its record took (KeepSlot), where SlotProblem
    // reads it. Its callers are the named recorders below and the constraint family's two recorders (RecordConstraint, FailClauseRecord), which pass their
    // record's state unchanged; no check calls it.
    private BoundType? AddProblem(Koto node, BindingFailure failure, ReadOnlySpan<ProblemFact> facts, ushort condition, BindingState state)
    {
        var first = this.RecordedFailure(node) == BindingFailure.None;
        this.Fail(node, failure, state == BindingState.Unresolved);
        var subject = SourceRef.Of(node);
        this.report.Add(new(this.CodeOf(node, failure), DiagnosticRequirement.Binding(failure), subject, condition), facts);
        if (first)
        {
            this.report.KeepSlot(subject, condition);
        }

        return null;
    }

    // A check's one problem at its node, definite / pending.
    private BoundType? Record(Koto node, BindingFailure failure, ReadOnlySpan<ProblemFact> facts) => this.AddProblem(node, failure, facts, 0, BindingState.Invalid);

    private BoundType? RecordPending(Koto node, BindingFailure failure, ReadOnlySpan<ProblemFact> facts) => this.AddProblem(node, failure, facts, 0, BindingState.Unresolved);

    // A problem its check may find again at the node with other facts (one requirement failing twice): numbered by the report's one rule
    // (BindingReport.Condition), so a further problem takes its own key and an equal one its first's.
    private BoundType? RecordNumbered(Koto node, BindingFailure failure, ReadOnlySpan<ProblemFact> facts)
        => this.AddProblem(node, failure, facts, this.NumberOf(node, failure, facts), BindingState.Invalid);

    private BoundType? RecordNumberedPending(Koto node, BindingFailure failure, ReadOnlySpan<ProblemFact> facts)
        => this.AddProblem(node, failure, facts, this.NumberOf(node, failure, facts), BindingState.Unresolved);

    // DIAGNOSTICS 4.3: one of a check's parts that fail independently and carry no fact that tells them apart (an import's failed row, a
    // signature Type without a C counterpart), its ordinal among them, which its check counts, the condition: equal facts at two ordinals are
    // two problems. RecordNumbered tells a further problem by its facts instead (an equal one is the first found again), so it would merge these.
    private BoundType? RecordAtOrdinal(Koto node, BindingFailure failure, ReadOnlySpan<ProblemFact> facts, ushort ordinal)
        => this.AddProblem(node, failure, facts, ordinal, BindingState.Invalid);

    private ushort NumberOf(Koto node, BindingFailure failure, ReadOnlySpan<ProblemFact> facts)
        => this.report.Condition(new(this.CodeOf(node, failure), DiagnosticRequirement.Binding(failure), SourceRef.Of(node), 0), facts);

    // SPEC 23.3: a mismatch of a check that compared its sides' Types. e2-7 (G1406-11 C-a, G1406-12; SPEC 8.3.3 Limits, R2.1's Mismatch
    // writers row): it rests on the limit only where the identity judge's reading of its sides (IdentityRead: none where known heads
    // differ, a form meets a known head or a premise error is read; G1406-58/-59/-60) is Limited. Then it is the analysis limit, not a
    // Type mismatch: the reading's one refusal (ReadIdentityLimit, in a site frame at the node where none is open), the declaration's
    // AnalysisLimit_Kd once per run (RefuseProof), on which the node rests as its asking node (rule W) where the record stands at another
    // node, only once it is recorded (RefuseProof answers null while a trial holds it, G1406-16 C4); it records nothing of its own.
    // Otherwise the mismatch is decided (RecordDecidedMismatch). A form side, either side (a literal's or a closure's actual, a position's
    // expected), is the reading's form side. SPEC 8.3.2 Conjunction, 23.1.2 (OE-418, OE-419): the reading, and the decided record's
    // dependence, are read at the failing pair (`failure`'s, else the sides: a writer without a walk passes ComparisonFailure.Shape, its
    // failing part the sides), never over parts that did not fail; the record's facts keep the sides.
    private BoundType? RecordTypeMismatch(Koto node, Koto at, in MismatchSide actual, in MismatchSide expected, in ComparisonFailure failure)
    {
        var (failingActual, failingExpected) = (failure.Actual ?? actual.Type, failure.Expected ?? expected.Type);
        var scope = this.ConstraintScope(node);
        var read = HasTypeIdentity(scope)
            ? this.IdentityRead(scope, failingExpected is null ? null : failingActual, failingExpected ?? failingActual!, this.ClassesOf(scope, [failingActual, failingExpected], out _))
            : null;
        var frame = this.OpenQuerySite(node);
        var limited = this.ReadIdentityLimit(node, scope, read);
        this.CloseQuerySite(frame);
        return limited ? null : this.RecordDecidedMismatch(node, at, actual, expected, failure);
    }

    // SPEC 23.3 (G1406-61): the record of a decided mismatch: the sides it compared and the syntax that shows them, with the record's
    // dependence on a premise error its sides read (rule W, G1406-60); a node's further mismatch with other sides takes its own key
    // (RecordNumbered). RecordTypeMismatch reaches it once its reading is not Limited. A check whose mismatch compares no Type calls it
    // with no reading: a floating-point literal at a generic literal position (BindNodeCore's and BindUnary's; SPEC 12.3.1, 8.7.4),
    // which the literal decides alone once TakesGenericLiterals holds, a Proven that stands at a limit (SPEC 8.3.3). A check that reads
    // the Type side's head (a literal's category at DefaultLiteralType's Type, a closure's shape and arity) asks RecordTypeMismatch. The
    // dependence is read at the failing pair (RecordTypeMismatch; OE-419).
    private BoundType? RecordDecidedMismatch(Koto node, Koto at, in MismatchSide actual, in MismatchSide expected, in ComparisonFailure failure)
    {
        if (this.IdentityPremiseErrorRead(this.ConstraintScope(node), failure.Actual ?? actual.Type, failure.Expected ?? expected.Type) is { } premise)
        {
            this.AddPrerequisite(node, premise.Use); // SPEC 8.2.3: a premise error is never reported again at uses (IsDerived).
        }

        var site = this.FactSite(at);
        return this.RecordNumbered(
            node,
            BindingFailure.TypeMismatch,
            [
                this.SideFact(ProblemFactKind.Actual, ProblemFactKind.ActualForm, site, actual),
                this.SideFact(ProblemFactKind.Expected, ProblemFactKind.ExpectedForm, site, expected),
            ]);
    }

    // A side's fact: a Type's kept index, or a form's row with, above its byte, its count plus one (ProblemFact.cs).
    private ProblemFact SideFact(ProblemFactKind type, ProblemFactKind form, SourceRef site, in MismatchSide side)
        => side.Type is { } bound ? new(type, site, this.report.Keep(bound)) : new(form, site, (long)side.Form | ((long)(side.Count + 1) << 8));

    // SPEC 23.1.1: a form outside the subset, located at the part that shows it, such as one capture entry or a callee; its own record
    // beside any other failure of its node (SPEC 23.1.2).
    private BoundType? RecordLocated(Koto node, SourceSpan part) => this.Record(node, BindingFailure.Unsupported, [LocatedFact(node, part)]);

    // SPEC 23.1.1, 23.1.2 (PLAN G254c; SPEC 5.7 J4): a problem beside its node, which keeps its state, Type and rows: a problem that sets
    // no slot, so no consumer reads the node as a failed input, published by its subject (CollectIssue; ReportOutsideIssues for an
    // OutsideIssues row). Its rows: a selected input's located limit (Unsupported, its Span fact), an owning-layer borrow
    // (OwningLayerBorrow), a try's failure-path checks (Binding.Try, SPEC 17.3) and an erasure's value-side record at a try's failure value
    // (RecordErasure). At condition 1 at least, so the node's own first failure, set later at 0, keeps its key; under the same requirement
    // the node's own failure keeps the condition its record took (BindingReport.Condition numbers it past this one), and SlotProblem reads
    // it there. An equal record keeps its first's (DIAGNOSTICS 4.3), so a borrow judged again at one node (another case row of one
    // adaptation) is one record.
    private void RecordBeside(Koto node, BindingFailure failure, ReadOnlySpan<ProblemFact> facts)
    {
        BindingProblem problem = new(this.CodeOf(node, failure), DiagnosticRequirement.Binding(failure), SourceRef.Of(node), 1);
        this.report.Add(problem with { Condition = this.report.Condition(problem, facts) }, facts);
    }

    // A fact's site is a node the check read, which its module's numbering or a semantic write numbered: read as a table reads it
    // (SourceRef.Written), so a record numbers no node but its subject. One without an id is a broken contract (InternalInvariant_Kd),
    // never a count (R7-E1; DECISIONS R7-M152).
    private SourceRef FactSite(Koto at) => SourceRef.Written(at) is { Id: > 0 } site ? site
        : throw new InvalidOperationException("A fact's site is a node no numbering or semantic write reached (InternalInvariant; DECISIONS R7-M152).");

    // SPEC 23.1.2 (PLAN G1141): a part a check read as its problem's input, a Cause fact, where the part failed (not resolved, or a
    // recovery); none where it holds, so a Stated problem names only its failed inputs (InputsOf).
    private ProblemFact? FailedInput(Koto? part)
        => part is not null && this.IsUnresolvedPrerequisite(part) ? new(ProblemFactKind.Cause, this.FactSite(part), -1) : null;

    // SPEC 23.1.2 (PLAN G1141): a node that takes another node's failure code (ConstraintValidation's implementing Type over its invalid
    // conformance clause, Properties' signature-less setter over its re-bound Type syntax) records it with that node as its one input, at
    // a node without a failure; a node that already failed keeps its first failure (Fail: the slot's drop), so a second copy at one node
    // adds no second record.
    [Transitional("R7", Reason = "Records only at a node without a failure, so the node keeps its first failure and a second copy at one node (another failed node of one property Type syntax, another invalid conformance clause of one Type) adds no second record, until R7-E5 c2-con-2b, after D-924's per-problem inputs decide a dependent record and the copying node rests on its source instead of taking its code.")]
    private void RecordCopy(Koto node, Koto source)
    {
        if (this.RecordedFailure(node) == BindingFailure.None)
        {
            this.Record(node, source.BindingFailure, this.FailedInput(source) is { } input ? [input] : []);
        }
        else
        {
            this.Fail(node, source.BindingFailure);
        }
    }

    // A failed node's problem, the slot's (index -1 for a slot without one) or a further one: derived when IsDerived derives it by what its
    // requirement's Inputs column names, else direct (SPEC 23.1.2).
    private void CollectProblem(Koto node, BindingFailure failure, DiagnosticCode code, int problem)
    {
        BindingIssue issue = new(node, code) { Failure = failure, Problem = problem };
        (this.IsDerived(node, issue) ? this.derivedIssues : this.issues).Add(issue);
    }

    // The summary's walk (DIAGNOSTICS 4.3, several problems of one node): each problem of a failed node but its slot's own issue is an issue of
    // its own, direct or derived by its own requirement (CollectProblem), except an Origin record outside Binding.Issues (OutsideIssues).
    private void CollectProblems(Koto node)
    {
        var first = this.report.Count == 0 ? -1 : this.report.First(SourceRef.Written(node));
        if (first < 0)
        {
            return;
        }

        var slot = this.SlotProblem(node);
        for (var i = first; i >= 0; i = this.report.Next(i))
        {
            if (i != slot && !this.OutsideIssues(node, i))
            {
                var problem = this.report.Problem(i);
                this.CollectProblem(node, (BindingFailure)problem.Requirement.Kind, problem.Code, i);
            }
        }
    }

    // A valid program has no problem, so it pays this test and no dictionary operation.
    private (int First, int Last, ushort Slot) UnlinkProblems(Koto node)
        => this.report.Count == 0 ? BindingReport.NoChain : this.report.Unlink(SourceRef.Written(node));

    private void RestoreProblems(Koto node, (int First, int Last, ushort Slot) chain)
    {
        if (this.report.Count != 0)
        {
            this.report.Restore(SourceRef.Written(node), chain);
        }
    }

    // The problem of the node's slot, the issue's bridge to its facts, at the condition its record took (Record); -1 without one.
    [Transitional("R7", Reason = "Finds the slot's issue among a node's problems until the slot's reads and Binding.Issues go (R7-E5).")]
    private int SlotProblem(Koto node)
        => this.report.Count == 0 ? -1 : this.report.FindSlot(SourceRef.Written(node), DiagnosticRequirement.Binding(this.RecordedFailure(node)));

    // DECISIONS BU-126: an Origin record that is not its node's slot problem stays out of Binding.Issues and is published by its own key
    // (ReportOutsideIssues); so does an owning-layer borrow (RecordBeside), which sets no slot and, as the Origin record it replaces (SPEC
    // 5.7 J4), leaves its node Resolved and the Bind complete (not limited).
    [Transitional("R7", Reason = "Binding.Issues has one row per relation node, which the test MIR side compares, until it is the problem list (R7-E5).")]
    private bool OutsideIssues(Koto node, int problem)
        => (BindingFailure)this.report.Problem(problem).Requirement.Kind is BindingFailure.OriginRelation or BindingFailure.OriginContract or BindingFailure.OwningLayerBorrow &&
            problem != this.SlotProblem(node);

    // A problem's condition, the last part of the key its record is published at; 0 for no problem (a slot without one).
    private ushort ConditionOf(int problem) => problem >= 0 ? this.report.Problem(problem).Condition : (ushort)0;

    // The part of a located problem (its Span fact), or null for no problem.
    private SourceSpan? LocatedPart(int problem)
        => problem >= 0 && this.FactOf(problem, ProblemFactKind.Span) is { } fact ? LocatedPart(fact) : null;

    // A problem's fact of a kind, or null.
    private ProblemFact? FactOf(int problem, ProblemFactKind kind)
    {
        foreach (ref readonly var fact in this.report.Facts(problem))
        {
            if (fact.Kind == kind)
            {
                return fact;
            }
        }

        return null;
    }

    // The adapter's rows of a problem whose facts are its whole record, so no table of its node's first failure answers for it: a requirement's
    // row that renders its facts and its subject's syntax, the operator row, then the fact-less row; false for a mismatch or a located part,
    // whose ReportIssue arms read their facts.
    private bool ReportProblem(Koto node, DiagnosticCollection? store, int index)
    {
        var problem = this.report.Problem(index);
        switch ((BindingFailure)problem.Requirement.Kind)
        {
            case BindingFailure.NoInit when this.FactOf(index, ProblemFactKind.Reason) is { } reason:
                ReportNoInit(node, store, problem, (NoInitProblem)reason.Value);
                break;
            case BindingFailure.ArrayAnnotationInference:
                this.ReportArrayInference(node, store, index, problem);
                break;
            case BindingFailure.NonExhaustiveMatch when this.FactOf(index, ProblemFactKind.Reason) is { } coverage:
                ReportMatchCoverage(node, store, problem, coverage.Value);
                break;
            case BindingFailure.BaseCall when this.FactOf(index, ProblemFactKind.Reason) is { } cause:
                ReportBaseCallFailure(node, store, problem, (BaseCallCause)cause.Value);
                break;
            case BindingFailure.InvalidConstraint when this.report.Facts(index) is [] or [{ Kind: ProblemFactKind.Cause }]: // An Error outcome's direct record (RecordConstraint)
                this.ReportConstraint(node, store, problem.Requirement, problem.Code, problem.Condition);
                break;
            case BindingFailure.InvalidTypeFormation when this.FactOf(index, ProblemFactKind.Count) is not null:
                this.ReportArity(node, store, index, problem);
                break;
            case BindingFailure.InvalidTypeFormation when this.report.Facts(index) is [{ Kind: ProblemFactKind.Related, Value: 0 } judged]:
                // Role 0, "declaration": the base a sealed, inaccessible or uncovered base clause judged (ValidateBaseDeclaration, SPEC 6.2.2).
                node.ReportIn(store, problem.Requirement, problem.Code, related: [("declaration", this.compilation.SyntaxOf(judged.Site), "base declaration")], condition: problem.Condition);
                break;
            case BindingFailure.InvalidTypeFormation when this.report.Facts(index) is [{ Kind: ProblemFactKind.Related, Value: 1 }] or [{ Kind: ProblemFactKind.Instance }]:
                // A Loan<T> whose T is no borrow Type (UnformedLoan, SPEC 15.3.5): role 1, "argument", at a written occurrence (BindConstructedType),
                // or the Instance an inferred construction formed (PublishSelected), read here and not shown: the record stays at the occurrence or
                // the construction, with the formation condition as its note.
                node.ReportIn(
                    store,
                    problem.Requirement,
                    problem.Code,
                    note: "Loan<T> keeps the dependency of a borrow value, so T must be a complete ref, uniq, objref or objuniq borrow Type",
                    condition: problem.Condition);
                break;
            case BindingFailure.Capture or BindingFailure.TransferRequired or BindingFailure.InvalidAssignment or BindingFailure.Duplicate
                when this.FactOf(index, ProblemFactKind.Span) is not null && this.FactOf(index, ProblemFactKind.Reason) is not null:
                // A capture record (RecordCapture), ahead of these requirements' other rows: no other recorder of the four records a Span,
                // so they scope the discriminator, which another requirement's record shares (an override's, VirtualOverrides).
                this.ReportCapture(node, store, index, problem);
                break;
            case BindingFailure.Duplicate when this.FactOf(index, ProblemFactKind.Related) is { } first:
                ReportDuplicate(node, store, problem, this.compilation.SyntaxOf(first.Site));
                break;
            case BindingFailure.Duplicate when this.FactOf(index, ProblemFactKind.Cause) is { } later:
                node.ReportDerivedIn(store, problem.Requirement, [this.compilation.SyntaxOf(later.Site).KeyIn(this.compilation.StoreOf(this.compilation.SyntaxOf(later.Site)), problem.Requirement)], problem.Condition);
                break;
            case BindingFailure.ParameterShapeMismatch when this.FactOf(index, ProblemFactKind.Related) is { Value: 0 }: // Role 0: the conflicting parameter, then its parties.
                this.ReportParameterShapes(node, store, index, problem);
                break;
            case BindingFailure.InvalidEffectBound when node is EffectBoundKoto effect && this.FactOf(index, ProblemFactKind.Reason) is not null:
                this.ReportEffectRejection(effect, store, index, problem);
                break;
            case BindingFailure.Ambiguous when this.FactOf(index, ProblemFactKind.Related) is { Value: 0 }: // Role 0: an associated Type declaration, with its Instance.
                this.ReportAssociatedAmbiguity(node, store, index, problem);
                break;
            case BindingFailure.Ambiguous when this.FactOf(index, ProblemFactKind.Related) is { Value: 8 }: // Role 8: a conformance an index key's selection weighed, with its Instance.
                this.ReportKeyAmbiguity(node, store, index, problem);
                break;
            case BindingFailure.NoApplicableCandidate or BindingFailure.Ambiguous when this.FactOf(index, ProblemFactKind.Related) is { Value: 3 }:
                // Role 3, "candidate": a declaration a selection considered and rejected or could not order (CandidateFacts).
                this.ReportCandidates(node, store, index, problem);
                break;
            case BindingFailure.NoApplicableCandidate or BindingFailure.Ambiguous or BindingFailure.ReceiverShapeMismatch or BindingFailure.ParameterShapeMismatch
                when this.FactOf(index, ProblemFactKind.Related) is { Value: 5 }:
                // Role 5, "premise candidate": a Callable premise a value call considered (FailCallableCandidates).
                this.ReportCallableCandidates(node, store, index, problem);
                break;
            case BindingFailure.UnboundTypeArgument when this.FactOf(index, ProblemFactKind.Related) is { Value: 0 }: // Role 0: the unbound slot's Type parameter, 1: the waiting argument.
                this.ReportUnboundTypeArgument(node, store, index, problem);
                break;
            case BindingFailure.ConstructorSelectionChanged or BindingFailure.UnprovenAcquisitionCorrelation when this.FactOf(index, ProblemFactKind.Related) is { Value: 0 }:
                // Role 0: the tentative selection or group contract, 1: the constructor the check found or the corresponding declaration.
                this.ReportConstructionCheck(node, store, index, problem);
                break;
            case BindingFailure.MissingImplementation or BindingFailure.IncompatibleImplementation or BindingFailure.Ambiguous or BindingFailure.InvalidAssociatedType
                when this.report.Facts(index) is [{ Kind: ProblemFactKind.Related, Value: 1 } requirement]:
                // Role 1, "requirement": the requirement a conformance's own check failed (VerifyConformance's Rel, R7-N6).
                node.ReportIn(store, problem.Requirement, problem.Code, related: [("requirement", this.compilation.SyntaxOf(requirement.Site), null)], condition: problem.Condition);
                break;
            case BindingFailure.InvalidAssociatedType
                when this.report.Facts(index) is [{ Kind: ProblemFactKind.Related, Value: 1 } requirement, { Kind: ProblemFactKind.Related, Value: 0 } specification, { Kind: ProblemFactKind.Cause }]:
                // Role 1, "requirement", and role 0, "specification": a specified Type its binding does not form (RestOnSpecification's own
                // record, VerifyConformance, R7-N6); the Cause is never shown.
                node.ReportIn(
                    store,
                    problem.Requirement,
                    problem.Code,
                    related: [("requirement", this.compilation.SyntaxOf(requirement.Site), null), ("specification", this.compilation.SyntaxOf(specification.Site), null)],
                    condition: problem.Condition);
                break;
            case BindingFailure.InvalidAssociatedType or BindingFailure.IncompatibleImplementation when this.FactOf(index, ProblemFactKind.Instance) is not null:
                this.ReportDisagreement(node, store, index, problem);
                break;
            case BindingFailure.IncompatibleImplementation when this.FactOf(index, ProblemFactKind.Related) is not null:
                this.ReportCallablePremise(node, store, index, problem);
                break;
            case BindingFailure.AssociatedInference when this.FactOf(index, ProblemFactKind.Reason) is not null:
                this.ReportAssociatedInference(node, store, index, problem);
                break;
            case BindingFailure.AnalysisLimit when this.FactOf(index, ProblemFactKind.Reason) is { } bound:
                var (limitValue, limitText) = AnalysisLimitOf((AnalysisBound)bound.Value);
                node.ReportIn(store, problem.Requirement, problem.Code, limitValue, limitText, condition: problem.Condition);
                break;
            case BindingFailure.CaseLimit: // CheckCaseBound's record, fact-less: its count is the adapter's (Binding.CaseLimits' contract).
                this.ReportCaseLimit(node, store, problem);
                break;
            case BindingFailure.UnsatisfiedConstraint or BindingFailure.UnprovenConstraint when this.report.Facts(index) is [{ Kind: ProblemFactKind.Constraint }, { Kind: ProblemFactKind.Reason }, ..]:
                this.ReportOwnedConversion(node, store, index, problem); // `S is Owned`, then its member row (RecordOwned).
                break;
            case BindingFailure.UnprovenConstraint when this.report.Facts(index) is [{ Kind: ProblemFactKind.Related, Value: 0 }, { Kind: ProblemFactKind.Constraint }, { Kind: ProblemFactKind.OriginRecord }]:
                this.ReportCallableConstraint(node, store, index, problem); // A clause's record with its trial's contract (RecordCallableConstraint).
                break;
            case BindingFailure.UnsatisfiedConstraint or BindingFailure.UnprovenConstraint when this.FactOf(index, ProblemFactKind.Related) is { } entry && entry.Value == 2:
                // Role 2, "entry": a range iteration's selected entry declaration (IntoIterable, Iterable or UniqIterable, SPEC 14.6.2),
                // which the range does not satisfy or is not proven to; ordinal 2 keeps the clause record's roles 0 and 1 apart.
                this.ReportRangeIteration(node, store, index, problem);
                break;
            case BindingFailure.UnprovenConstraint when this.FactOf(index, ProblemFactKind.Related) is { Value: 6 }:
                // Role 6, "argument": the argument a pending judgment found no slot evidence in, then role 7, "declaration": the slot's
                // Type parameter (FailPendingJudgment).
                this.ReportPendingJudgment(node, store, index, problem);
                break;
            case BindingFailure.UnsatisfiedConstraint or BindingFailure.UnprovenConstraint when this.FactOf(index, ProblemFactKind.Related) is not null && this.FactOf(index, ProblemFactKind.Constraint) is not null:
                this.ReportClauseConstraint(node, store, index, problem); // No clause record carries an Instance, and no absence a Constraint.
                break;
            case BindingFailure.UnsatisfiedConstraint or BindingFailure.UnprovenConstraint when this.report.Facts(index) is [{ Kind: ProblemFactKind.Constraint }]:
                this.ReportProposition(node, store, index, problem); // A caller's proposition alone (RequireConstraint's, the erasure's).
                break;
            case BindingFailure.MissingName or BindingFailure.UnprovenConstraint when this.FactOf(index, ProblemFactKind.Instance) is not null:
                this.ReportConstructorAbsence(node, store, index, problem);
                break;
            case BindingFailure.MissingOverrideTarget or BindingFailure.AmbiguousOverrideTarget or BindingFailure.OverrideContractMismatch or BindingFailure.DuplicateOverride or BindingFailure.UnprovenOverrideCondition
                when node is FunctionKoto function && this.FactOf(index, ProblemFactKind.Reason) is not null:
                this.ReportOverrideFailure(function, store, index, problem);
                break;
            case BindingFailure.BoundMethodValue when this.FactOf(index, ProblemFactKind.Related) is { } valueMethod && this.compilation.SyntaxOf(valueMethod.Site) is FunctionKoto method:
                // Role 0, "declaration": the method the value names, whose receiver it would need (SPEC 7.3.4).
                node.ReportIn(store, problem.Requirement, problem.Code, evidence: [method.Name], related: [("declaration", method, null)], condition: problem.Condition);
                break;
            case BindingFailure.NotObjectPayload when this.FactOf(index, ProblemFactKind.Related) is { } renouncing: // Role 0: the declaration that opts out, its own or an inherited base's.
                ReportObjectPayload(node, store, problem, this.compilation.SyntaxOf(renouncing.Site));
                break;
            case BindingFailure.ArithmeticSelection when this.FactOf(index, ProblemFactKind.Constraint) is not null: // Role 0: a candidate conformance, each with its Instance.
                this.ReportArithmeticSelection(node, store, index, problem);
                break;
            case BindingFailure.ArithmeticDirection when this.FactOf(index, ProblemFactKind.Related) is not null: // Role 0: the ordinary premise, 1: the reverse one, each with its Instance.
                this.ReportArithmeticDirection(node, store, index, problem);
                break;
            case BindingFailure.ArithmeticConformance when this.FactOf(index, ProblemFactKind.Reason) is not null: // Role 0: the arithmetic Contract, with its Instance for a counterpart.
                this.ReportArithmeticConformance(node, store, index, problem);
                break;
            case BindingFailure.InvalidAssignment or BindingFailure.SharedPathAccess or BindingFailure.SharedBindingAssignment or BindingFailure.ExclusiveBindingAssignment
                when this.FactOf(index, ProblemFactKind.Related) is { Value: 0 } target:
                // Role 0, "target" (RecordWrite): the Place or binding that denies the access: a write's target, an object handle the
                // authority denies, a written Borrow's Place, or the reference binding an update or assignment names (SPEC 15.1.6).
                this.ReportWrite(node, store, this.compilation.SyntaxOf(target.Site), problem.Requirement, problem.Code, problem.Condition);
                break;
            case BindingFailure.ExclusivePathTake or BindingFailure.SharedPathAccess or BindingFailure.InvalidAssignment when this.FactOf(index, ProblemFactKind.Reason) is { } layers:
                // A denied Take (FailTake): its Reason the cases of the layers its path passes; no role-0 target, rendered at the node.
                this.ReportTake(node, store, (SemanticsMask)layers.Value, problem.Requirement, problem.Code, problem.Condition);
                break;
            case BindingFailure.TransferRequired or BindingFailure.ExclusiveBorrowRequired when this.FactOf(index, ProblemFactKind.Related) is { Value: 0 }:
                // Role 0, "place": the bare Place whose acquisition needs spelling (FailAcquisition), then its Reasons by position.
                this.ReportAcquisition(node, store, index, problem);
                break;
            case BindingFailure.OwningLayerBorrow when this.report.Facts(index) is [{ Kind: ProblemFactKind.Related, Value: 0 } place, { Kind: ProblemFactKind.Related, Value: 1 } layer]:
                // Role 0, "place": the Place borrowed exclusively, by its text (a `uniq` match binding's own); role 1, "layer": the stored
                // Field holding the owning raw layer, by its name, or the Case of a payload position (SPEC 5.7 J4; RecordOwningLayerBorrow).
                node.ReportIn(store, problem.Requirement, problem.Code, evidence: [this.compilation.SyntaxOf(place.Site).ToString(), this.compilation.SyntaxOf(layer.Site).ToString()], condition: problem.Condition);
                break;
            case BindingFailure.Access when this.FactOf(index, ProblemFactKind.Related) is not null:
                this.ReportInaccessible(node, store, index, problem);
                break;
            case BindingFailure.AccessorReceiverShape when node is PropertyAccessorKoto { ReceiverType: { } written } accessor:
                this.ReportAccessorReceiverShape(accessor, store, written, problem.Requirement);
                break;
            case BindingFailure.InvalidOrigin when this.FactOf(index, ProblemFactKind.Related) is { Value: 0 }:
                this.ReportOriginSlotCase(node, store, index, problem); // Role 0, "Origin slot": the declaration of the schema listing the slot.
                break;
            case BindingFailure.InvalidOrigin when this.FactOf(index, ProblemFactKind.Related) is { Value: 1 } typeDeclaration:
                ReportAbsentSlot(node, store, problem, this.compilation.SyntaxOf(typeDeclaration.Site)); // Role 1: the Type that declares no such slot.
                break;
            case BindingFailure.MissingOrigin when this.FactOf(index, ProblemFactKind.Related) is { Value: 0 }:
                this.ReportPerCallSlot(node, store, index, problem); // Role 0: the declaration whose Type parameter S's per-call Origins would satisfy.
                break;
            case BindingFailure.MissingOrigin when this.FactOf(index, ProblemFactKind.Related) is { Value: 1 }:
                this.ReportPerCallOrigin(node, store, index, problem); // Role 1: the argument whose own per-call Origin would satisfy the slot.
                break;
            case BindingFailure.MissingOrigin or BindingFailure.InvalidOrigin when this.FactOf(index, ProblemFactKind.Related) is null && this.FactOf(index, ProblemFactKind.Reason) is { } formation:
                ReportFormationCause(node, store, problem, formation.Value); // SPEC 8.1.2: FailTypeRole's Language cause, at the occurrence.
                break;
            case BindingFailure.MissingOrigin when node is IdentifierNameKoto name && StorageType(node) is { } storage && this.report.Facts(index).IsEmpty:
                ReportUndeclaredStorageOrigin(name, storage, store, problem); // SPEC 15.3.2: BindOriginName's record of an undeclared storage name.
                break;
            case BindingFailure.OriginRelation or BindingFailure.OriginContract:
                this.ReportOriginRecord(node, store, index, problem); // RecordOrigin's, by their own keys (B-4).
                break;
            case BindingFailure.QualificationRequired when this.FactOf(index, ProblemFactKind.Related) is { Value: 0 }: // Role 0: the stopped use (QualificationFacts).
                this.ReportQualification(node, store, index, problem);
                break;
            case var _ when this.FactOf(index, ProblemFactKind.Operand) is not null:
                this.ReportOperatorOperand(node, store, index, problem);
                break;
            case var _ when this.report.Facts(index) is [] or [{ Kind: ProblemFactKind.Cause, Value: -1 }]: // A never-shown cause is no shown fact (a rest's record).
                node.ReportIn(store, problem.Requirement, problem.Code, condition: problem.Condition);
                break;
            default:
                return false;
        }

        return true;
    }

    // A TypeMismatch problem's facts: the syntax that shows it and what it compared, a form as its text.
    private (Koto At, object Actual, object Expected) Mismatch(int problem)
    {
        var facts = this.report.Facts(problem);
        return (this.compilation.SyntaxOf(facts[0].Site), this.SideOf(facts[0]), this.SideOf(facts[1]));
    }

    private object SideOf(in ProblemFact fact)
        => fact.Kind is ProblemFactKind.Actual or ProblemFactKind.Expected
            ? this.report.Value(fact) : FormText((MismatchForm)(byte)fact.Value, (int)(fact.Value >> 8) - 1);
}
