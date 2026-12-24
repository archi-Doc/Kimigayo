// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Binding's recorder (R7-E1; DIAGNOSTICS 4.1): a check records its failure as a problem with typed facts in BindingReport.
// - Responsibility: Record, a check's problem; ClearFailure, how a failure leaves a node inside a pass; the code of a node's failure
//   (SlotCode; a requirement's own is its row's); the summary's walk of a failed node's problems, each direct or derived by its own requirement (CollectProblem,
//   CollectProblems); the adapter's reads of a problem's facts (ReportProblem, Mismatch, LocatedPart, UnsupportedSpan, FactOf).
// - Inputs: a node, its failure and the facts its check read.
// - Outputs: a problem and its facts in the report; the node's state and, as its first failure, that problem; a node's further
//   issues, each by its own code and condition. Record is a check's way in, and an Origin record's is RecordOrigin
//   (Binding.CallRelations.Records.cs); a problem that sets no slot is an Origin record beside its node's slot, a problem beside its node
//   (RecordBeside: a selected input's located limit, PLAN G254c, an exclusive borrow of an owning raw layer's Place, SPEC 5.7 J4, a
//   try's failure path, SPEC 17.3, or a Type's height that no site takes, IMPL A.4) or a report's Defect.
// - Invariants: a node's failure is the problem that failed it first (KeepSlot, SlotProblem; RecordedFailure its requirement). A node without a failure has no linked problem
//   but one that sets no slot: a pass's reset empties the report, and inside a pass a failure leaves through ClearFailure or a snapshot
//   that saves its chain. A problem beside its node is recorded only where its borrow or operation is final: a located limit and an
//   implicit exclusive borrow at a selected input (JudgeSelectedInput: judged once per pass, never adapted again at another Type; a
//   candidate trial records nothing), an explicit exclusive borrow at its conversion's arm head or, for a case adaptation, at its case row,
//   a `uniq` match binding at its position (RecordOwningLayerBorrow), a try's failure path at the try (Binding.Try: it reads the target's
//   fixed result or the Target set before the body binds, never the expectation), a Type's height at its substitution's binder, where
//   no site of the pass runs (RefuseHeight). So it leaves only with the pass's reset or a trial's
//   snapshot, never through ClearFailure. The Final summary publishes a node's problems that set no slot, those outside Binding.Issues
//   aside (OutsideIssues: ReportOutsideIssues', an owning-layer borrow's included), and counts the node as limited (Binding.Check).
// - Prohibitions: no failure is decided and no message rendered here.
public sealed partial class Binding
{
    private readonly BindingReport report = new();

    /// <summary>Clears a node's failure for a retried attempt: its problems go with it.</summary>
    /// <param name="node">The node.</param>
    internal void ClearFailure(Koto node) => this.UnlinkProblems(node);

    /// <summary>Gets a node's failure: the requirement of the problem that failed it first (SlotProblem), of any module. A frozen library's node
    /// has none of its own pass, since a library pass with a problem is refused (FreezeLibrary).</summary>
    /// <param name="node">The node.</param>
    /// <returns>Its failure, or None.</returns>
    internal BindingFailure RecordedFailure(Koto node)
        => this.SlotProblem(node) is var problem and >= 0 ? (BindingFailure)this.report.Problem(problem).Requirement.Kind : BindingFailure.None;

    // A located part's Span fact: start above, length below, read back by LocatedPart.
    private static ProblemFact LocatedFact(Koto node, SourceSpan part)
        => new(ProblemFactKind.Span, SourceRef.Of(node), ((long)part.Start << 32) | (uint)part.Length);

    private static SourceSpan LocatedPart(ProblemFact fact) => new((int)(fact.Value >> 32), (int)fact.Value);

    // SPEC 17.3: the requirement a value breaks that does not fit its use: a try's own, for its payload, else the value's Type.
    private static BindingFailure ValueMismatch(Koto value) => value is TryKoto ? BindingFailure.TryPayload : BindingFailure.TypeMismatch;

    // The code a node's failure publishes: its slot record's (an Origin relation's is its own, RecordOrigin), else its requirement's row (a
    // slot set without a record).
    private DiagnosticCode SlotCode(BindingFailure failure, int slot) => slot >= 0 ? this.report.Problem(slot).Code : DiagnosticRequirements.Code(failure);

    // SPEC 23.1.2, DIAGNOSTICS 4.1/4.3 (R7-E5 b1): the one adder. A check's problem at its key's condition; the first fails its node, which the report keeps
    // (KeepSlot), and leaves it Invalid (a definite verdict) or Unresolved (a later pass may resolve it; MarkUnresolved's rule keeps an Invalid node Invalid).
    // `code` is the requirement's own but an Origin relation's (RecordOrigin). It decides no failure (a miss's qualification is the resolver's, FailUnselected).
    // Its callers are the named recorders below, RecordOrigin and the constraint family's two recorders (RecordConstraint, FailClauseRecord), which pass
    // their record's state unchanged; no check calls it.
    private BoundType? AddProblem(Koto node, BindingFailure failure, ReadOnlySpan<ProblemFact> facts, ushort condition, BindingState state, DiagnosticCode? code = null)
    {
        this.Invalidated();
        var first = this.SlotProblem(node) < 0;
        if (first && state == BindingState.Unresolved)
        {
            this.MarkUnresolved(node);
        }
        else if (first)
        {
            this.SetRecordedState(node, BindingState.Invalid);
        }

        var subject = SourceRef.Of(node);
        if (!first && facts.Contains(new ProblemFact(ProblemFactKind.Cause, subject)))
        {
            return null; // SPEC 23.1.2 (DECISIONS R7-M243): a check that failed over an earlier problem of its own node adds none.
        }

        var problem = this.report.Add(new(code ?? DiagnosticRequirements.Code(failure), DiagnosticRequirement.Binding(failure), subject, condition), facts);
        if (first && problem >= 0)
        {
            this.report.KeepSlot(subject, problem);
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
        => this.report.Condition(new(DiagnosticRequirements.Code(failure), DiagnosticRequirement.Binding(failure), SourceRef.Of(node), 0), facts);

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
        var premise = this.IdentityPremiseErrorRead(this.ConstraintScope(node), failure.Actual ?? actual.Type, failure.Expected ?? expected.Type)?.Use;
        var site = this.FactSite(at);
        var read = this.SideFact(ProblemFactKind.Actual, ProblemFactKind.ActualForm, site, actual);
        var wanted = this.SideFact(ProblemFactKind.Expected, ProblemFactKind.ExpectedForm, site, expected);
        // SPEC 8.2.3: a premise error is never reported again at uses, nor is a guessed form's mismatch (GuessedInput).
        var input = premise is not null && this.RestsMismatch(premise) ? this.FailedInput(premise) : GuessedInput(node) is { } guess ? this.Cause(guess) : null;
        return this.RecordNumbered(node, ValueMismatch(node), input is { } named ? [read, wanted, named] : [read, wanted]);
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
    // (OwningLayerBorrow), a try's failure-path checks (Binding.Try, SPEC 17.3), an erasure's value-side record at a try's failure value
    // (RecordErasure) and a Type's height no site takes (RefuseHeight), whose binder can be another module's: the pass lists such a node
    // (ForeignEntry), so CountStates collects it.
    // At condition 1 at least, so the node's own first failure, set later at 0, keeps its key; under the same requirement
    // the node's own failure keeps the condition its record took (BindingReport.Condition numbers it past this one), and SlotProblem reads
    // it there. An equal record keeps its first's (DIAGNOSTICS 4.3), so a borrow judged again at one node (another case row of one
    // adaptation) is one record.
    private void RecordBeside(Koto node, BindingFailure failure, ReadOnlySpan<ProblemFact> facts)
    {
        if (!this.pass.Binds(node.SyntaxOwner))
        {
            this.ForeignEntry(node);
        }

        BindingProblem problem = new(DiagnosticRequirements.Code(failure), DiagnosticRequirement.Binding(failure), SourceRef.Of(node), 1);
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
        => part is not null && this.IsUnresolvedPrerequisite(part) ? this.Cause(part) : null;

    // SPEC 23.1.2: a part a check read as its problem's input whatever the part's state is now, since a later check of the pass judges it: a
    // projection use, whose conformance is checked after the bodies (DECISIONS BU-61), a specification's clause, an erasure's held
    // cause. The problem is derived only where the part's record is reported at publication (IsDerived).
    private ProblemFact Cause(Koto part) => new(ProblemFactKind.Cause, this.FactSite(part), -1);

    // SPEC 23.1.2: the one first-failure rule. A verdict whose check may read, at its own node, the failure that the node holds, or cannot
    // tell itself from it, adds no record there: the node keeps its first failure, and the verdict is a change signal as every failing one
    // (Invalidated). True where the node keeps it. A verdict that would be independent of that failure loses its record here (PLAN G262).
    [Transitional("PLAN G262", Reason = "One rule for every caller, until PLAN G262 decides each caller: it rests on the failure it reads, or it records beside it.")]
    private bool KeepsFirst(Koto node)
    {
        if (this.RecordedFailure(node) == BindingFailure.None)
        {
            return false;
        }

        this.Invalidated();
        return true;
    }

    // A verdict without facts under that rule.
    private BoundType? RecordFirst(Koto node, BindingFailure failure, bool pending = false)
        => this.KeepsFirst(node) ? null : this.AddProblem(node, failure, [], 0, pending ? BindingState.Unresolved : BindingState.Invalid);

    // SPEC 23.1.2 (PLAN G1141): a node that takes another node's failure code (ConstraintValidation's implementing Type over its invalid
    // conformance clause, Properties' signature-less setter over its re-bound Type syntax) records it with that node as its one input,
    // so the copy is derived.
    private void RecordCopy(Koto node, Koto source)
        => this.RecordNumbered(node, this.RecordedFailure(source), this.FailedInput(source) is { } input ? [input] : []);

    // A failed node's problem, the slot's (index -1 for a slot without one) or a further one: derived when IsDerived derives it by the inputs
    // that it names, else direct (SPEC 23.1.2).
    private void CollectProblem(Koto node, BindingFailure failure, DiagnosticCode code, int problem)
    {
        BindingIssue issue = new(node, code) { Failure = failure, Problem = problem };
        (this.IsDerived(node, issue) ? this.derivedIssues : this.issues).Add(issue);
    }

    // The summary's walk (DIAGNOSTICS 4.3, several problems of one node): each problem of a failed node but its slot's own issue is an issue of
    // its own, direct or derived by its own requirement (CollectProblem), except an Origin record outside Binding.Issues (OutsideIssues).
    private void CollectProblems(Koto node)
    {
        var first = this.FirstProblem(node);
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
    private (int First, int Last, int Slot) UnlinkProblems(Koto node)
        => this.report.IsEmpty ? BindingReport.NoChain : this.report.Unlink(SourceRef.Written(node));

    // The chain given back is an unlinked one, so IsEmpty does not answer here.
    private void RestoreProblems(Koto node, (int First, int Last, int Slot) chain)
    {
        if (this.report.Count != 0)
        {
            this.report.Restore(SourceRef.Written(node), chain);
        }
    }

    // The problem that failed a node first, of any module, or -1; a valid program has none and pays the guard alone.
    private int SlotProblem(Koto node) => this.report.IsEmpty ? -1 : this.report.Slot(SourceRef.Written(node));

    // A node's first linked problem, or -1, as cheaply.
    private int FirstProblem(Koto node) => this.report.IsEmpty ? -1 : this.report.First(SourceRef.Written(node));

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

    // SPEC 23.1.1 (DIAGNOSTICS rule 3): where an Unsupported record is located, its one rule: the part its check recorded (its Span fact),
    // else a function at its signature, else its node (null).
    private SourceSpan? UnsupportedSpan(Koto node, int problem)
        => this.LocatedPart(problem) ?? (node is FunctionKoto { SignatureSpan.Length: > 0 } function ? function.SignatureSpan : (SourceSpan?)null);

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
    // row that renders its facts and its subject's syntax, the operator row, the Unsupported row, a decided mismatch's, then the fact-less
    // row; false for a problem that no row takes.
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
            case BindingFailure.InvalidConstraint when this.report.Facts(index).IsEmpty: // An Error outcome's direct record (RecordConstraint)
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
                // A capture record (RecordCapture), ahead of these requirements' other rows: no other recorder of the four records a Span with
                // a Reason (a binding set's Duplicate has a Span alone, RecordReusedName), so they scope the discriminator, which another
                // requirement's record shares (an override's, VirtualOverrides).
                this.ReportCapture(node, store, index, problem);
                break;
            case BindingFailure.Duplicate when this.FactOf(index, ProblemFactKind.Related) is { Value: 1 or 2 } named:
                this.ReportDuplicateBindingSet((TypeSemanticsKoto)node, store, index, problem, named); // A binding set's reused name (RecordReusedName).
                break;
            case BindingFailure.Duplicate when this.FactOf(index, ProblemFactKind.Related) is { } first:
                ReportDuplicate(node, store, problem, this.compilation.SyntaxOf(first.Site));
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
                when this.report.Facts(index) is [{ Kind: ProblemFactKind.Related, Value: 1 } requirement, { Kind: ProblemFactKind.Related, Value: 0 } specification]:
                // Role 1, "requirement", and role 0, "specification": a specified Type its binding does not form (RestOnSpecification's own
                // record, VerifyConformance, R7-N6).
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
            case BindingFailure.TypeHeightLimit or BindingFailure.AnalysisLimit or BindingFailure.ResolutionWorkLimit:
                var (limitValue, limitText) = this.FactOf(index, ProblemFactKind.Reason) is { } bound
                    ? AnalysisLimitOf((AnalysisBound)bound.Value) : ImplementationLimit((BindingFailure)problem.Requirement.Kind)!.Value;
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
            case BindingFailure.TryOperand or BindingFailure.TryReturnTarget or BindingFailure.TryPayload:
                this.ReportTry((TryKoto)node, store, index, problem);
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
            case BindingFailure.TransferRequired or BindingFailure.DefaultArgumentMove or BindingFailure.ExclusiveBorrowRequired when this.FactOf(index, ProblemFactKind.Related) is { Value: 0 }:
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
            case BindingFailure.InvalidOrigin when this.FactOf(index, ProblemFactKind.Related) is { Value: 1 } typeDeclaration:
                ReportAbsentSlot(node, store, problem, this.compilation.SyntaxOf(typeDeclaration.Site)); // Role 1: the Type that declares no such slot.
                break;
            case BindingFailure.MissingOrigin when this.FactOf(index, ProblemFactKind.Related) is { Value: 0 }:
                this.ReportPerCallSlot(node, store, index, problem); // Role 0: the declaration whose Type parameter S's per-call Origins would satisfy.
                break;
            case BindingFailure.MissingOrigin when this.FactOf(index, ProblemFactKind.Related) is { Value: 1 }:
                this.ReportPerCallOrigin(node, store, index, problem); // Role 1: the argument whose own per-call Origin would satisfy the slot.
                break;
            case BindingFailure.MissingOrigin when this.FactOf(index, ProblemFactKind.Related) is null && this.FactOf(index, ProblemFactKind.Reason) is { } formation:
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
            case BindingFailure.Unsupported: // SPEC 23.1.1: a form outside the implemented subset, its location only (UnsupportedSpan).
                node.ReportIn(store, problem.Requirement, problem.Code, condition: problem.Condition, span: this.UnsupportedSpan(node, index));
                break;
            case BindingFailure.TypeMismatch when this.report.Facts(index) is [_, _, ..]: // The two sides (RecordDecidedMismatch), at the syntax that shows them.
                var mismatch = this.Mismatch(index);
                node.ReportIn(store, problem.Requirement, problem.Code, at: mismatch.At, evidence: [DiagnosticTypeName(mismatch.Actual), DiagnosticTypeName(mismatch.Expected)], condition: problem.Condition);
                break;
            case var _ when this.report.Facts(index).IsEmpty:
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
