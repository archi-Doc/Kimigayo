// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly ScratchBuffers<EvaluatedCandidate> candidateScratch = new();

    // R7-I2 c: one frame per candidate of a selection; a candidate's solution is its own frame, the winner's the call's.
    private readonly ScratchBuffers<SlotFrame> frameScratch = new();

    // SPEC 10.5.1: the operations of the element positions of each candidate's Tuple and array literal arguments, each element fitted as
    // an argument at its position, in each fit's order (BoundArgumentOperation.Positions; FitElement appends them): ranked by their
    // classes (SPEC 10.4 step 1); a candidate evaluation removes what it appended when it ends.
    private readonly List<BoundArgumentOperation> positionOperations = new();

    private enum CandidateApplicability : byte
    {
        Inapplicable,
        Applicable,
        Waiting,
        Pending,
        Error,
        FailedSignature, // A reference's candidate that fails only at its own signature, Refuted where written (rule W): never selected.
    }

    // DECISIONS BU-86: the closed vocabulary of PendingJudgment (UnformedSplit: the temporary BU-240 fact, PLAN G886).
    private enum PendingJudgmentKind : byte
    {
        FailedTypeArgument,
        EnvironmentResult,
        UnformedSplit,
    }

    // Comparisons read fixed facts and are asymmetric; they need not be transitive.
    internal interface IStrictCandidateOrder
    {
        bool IsEligible(int candidate);

        bool Better(int left, int right);
    }

    // SPEC 10.4, 8.3.3: the one strict-best choice: the eligible candidate better than every other eligible one, or -1; static, so it
    // reads only `order`.
    internal static int StrictBest<T>(int count, in T order)
        where T : IStrictCandidateOrder, allows ref struct
    {
        var selected = -1;
        for (var i = 0; i < count; i++)
        {
            if (order.IsEligible(i) && (selected < 0 || order.Better(i, selected)))
            {
                selected = i;
            }
        }

        if (selected >= 0)
        {
            for (var i = 0; i < count; i++)
            {
                if (i != selected && order.IsEligible(i) && !order.Better(selected, i))
                {
                    return -1;
                }
            }
        }

        return selected;
    }

    // SPEC 10.4, 8.3.3, 10.1: the candidates the ordinary comparison ranks; with premises, also each candidate unknown only by a
    // premise after every argument and result check (PremiseUnknown), ranked as the applicable candidate it would be.
    private static bool Ranked(in EvaluatedCandidate candidate, bool premises)
        => candidate.State is CandidateApplicability.Applicable or CandidateApplicability.Waiting || (premises && candidate is { State: CandidateApplicability.Pending, PremiseUnknown: true });

    private int SelectBest(ReadOnlySpan<EvaluatedCandidate> candidates, BoundArgumentOperation[] operations, int stride)
        => StrictBest(candidates.Length, new CandidateOrder(candidates, operations, stride, this, false));

    // SPEC 10.1 "Selection reads no Origin", 10.3: a selection ends here. The selected row was judged in the view; it goes back to the scope of
    // its use and is to be tried once more there, its slots, its Types with their fits and its clauses, by the trial that selected it. It never
    // reselects: a misfit is its failure, a refuted clause its obligation (AsSelected). False: the view changed no Type of it (no premise
    // says what a projection is) and none of its `operations` may miss an Origin (PerCallCallables), so only relations and heads are open,
    // which the relation of the use and the clauses owe anyway.
    private bool LeaveView(ref EvaluatedCandidate row, ref SlotFrame frame, BindingScope scope, ReadOnlySpan<BoundArgumentOperation> operations = default)
    {
        var again = HasTypeIdentity(scope) || this.querying;
        foreach (ref readonly var operation in operations)
        {
            again |= operation.MissingOrigin;
        }

        if (!again)
        {
            return false;
        }

        (row.Scope, frame) = (scope, frame with { View = scope });
        return true;
    }

    // The solution of a selected row's trial once more (LeaveView): from the declaring Type that its first one started from, a construction's
    // before its trial filled the slots in (SPEC 10.8.1).
    private SlotSolution SolutionAgain(in CallEvaluation evaluation, int candidate)
    {
        ref readonly var row = ref evaluation.Evaluated[candidate];
        var function = (FunctionKoto)row.Symbol!.Declaration;
        return this.Solution(
            evaluation, candidate, function, function.IsConstructor ? evaluation.Construction ?? this.ConstructorType(evaluation, candidate, function, default) : row.DeclaringType);
    }

    // SPEC 8.3.3: an Unknown premise cannot affect the selection when an applicable candidate is strictly best even with every
    // premise-unproven candidate ranked as applicable; no judgment of those premises then changes the winner. The ordinary comparison
    // decides, so a tie or an incomparable pair still defers.
    private bool PremisesCannotAffect(InvocationKoto call, ReadOnlySpan<EvaluatedCandidate> candidates, BoundArgumentOperation[] operations, int stride)
        => this.PremisedBest(call, candidates, operations, stride) is var best && best >= 0 &&
            candidates[best].State is CandidateApplicability.Applicable or CandidateApplicability.Waiting;

    // SPEC 10.1, 8.3.3: the candidate strictly best with every premise-unproven candidate ranked as the applicable candidate it would be
    // (compared as though applicable), or -1 when none is, or when candidates holding waiting callables are not comparable.
    private int PremisedBest(InvocationKoto call, ReadOnlySpan<EvaluatedCandidate> candidates, BoundArgumentOperation[] operations, int stride)
    {
        foreach (ref readonly var candidate in candidates)
        {
            if (candidate.State == CandidateApplicability.Waiting)
            {
                if (!this.ComparableCallableSlots(call, candidates, operations, stride, true))
                {
                    return -1;
                }

                break;
            }
        }

        return StrictBest(candidates.Length, new CandidateOrder(candidates, operations, stride, this, true));
    }

    // SPEC 10.1, 8.3.3 (PLAN G2968): the selection committed at `use` dropped each candidate that a clause refuted. Refuted by the bounds
    // that a region had so far (ClauseFact.SoFar: `not` of a Proven that a later line may take away), the clause is owed: it must refute the
    // candidate still at Final (JudgeRefutation). Nothing is owed where the winner is better whatever the clause says (SPEC 10.4), nor
    // where another clause refuted the candidate for good, which its fact names first (ClauseFact.Rank). A reference's candidates all have
    // S's parameter Types and no default (SPEC 10.5.3), so they compare with no operations (`stride` 0); `required` is S.
    private void OweRefutations(Koto use, ReadOnlySpan<EvaluatedCandidate> candidates, int winner, BoundArgumentOperation[] operations, int stride, BoundType? required = null)
    {
        for (var i = 0; i < candidates.Length; i++)
        {
            if (candidates[i] is { State: CandidateApplicability.Inapplicable, ConstraintFailure: { SoFar: true } refuted } &&
                !this.BetterCandidate(candidates[winner], candidates[i], Row(winner), Row(i)))
            {
                this.AddObligation(new(BindingObligationKind.Owned, use, BindingDeadline.BodyOrigins, Type: required, Discharge: OriginDischarge.Refutation) { Refuted = refuted, Dropped = candidates[i].Symbol });
            }
        }

        ReadOnlySpan<BoundArgumentOperation> Row(int candidate) => stride == 0 ? default : operations.AsSpan(candidate * stride, stride - 1);
    }

    // R7-I2 c: a selection's frames, one per candidate, each clean (InferCtxt.Rent), keyed by the solve's node and judged in `view`,
    // the candidates' (EvaluatedCandidate.Scope); a candidate's trial and re-trials write only its own.
    private SlotFrame[] RentFrames(int count, int capacity, Koto node, BindingScope view)
    {
        var frames = this.frameScratch.Rent(count);
        for (var i = 0; i < count; i++)
        {
            frames[i] = this.infer.Rent(Math.Max(1, capacity), node, view);
        }

        return frames;
    }

    // Returns a selection's frames in reverse order of their rental; the winner's solution is read before.
    private void ReturnFrames(SlotFrame[] frames, int count)
    {
        for (var i = count - 1; i >= 0; i--)
        {
            this.infer.Return(frames[i]);
        }

        this.frameScratch.Return(frames, clearArray: true);
    }

    private readonly ref struct CandidateOrder : IStrictCandidateOrder
    {
        private readonly ReadOnlySpan<EvaluatedCandidate> candidates;
        private readonly BoundArgumentOperation[] operations;
        private readonly int stride;
        private readonly Binding binding;
        private readonly bool premises;

        internal CandidateOrder(ReadOnlySpan<EvaluatedCandidate> candidates, BoundArgumentOperation[] operations, int stride, Binding binding, bool premises)
        {
            this.candidates = candidates;
            this.operations = operations;
            this.stride = stride;
            this.binding = binding;
            this.premises = premises;
        }

        public bool IsEligible(int candidate) => Ranked(this.candidates[candidate], this.premises);

        public bool Better(int left, int right)
        {
            if (this.binding.MeasureCallInference)
            {
                this.binding.inferenceComparisons++;
            }

            var leftOperations = this.operations.AsSpan(left * this.stride, this.stride - 1);
            var rightOperations = this.operations.AsSpan(right * this.stride, this.stride - 1);
            return this.binding.BetterCandidate(this.candidates[left], this.candidates[right], leftOperations, rightOperations);
        }
    }

    // SPEC 10.2.2, 10.7: whether the remaining candidates erase one argument in some candidate and take it directly in another.
    private static bool ErasureIncomparable(in CallEvaluation evaluation)
    {
        for (var a = 0; a < PartCount(evaluation.Call); a++)
        {
            var erased = false;
            var direct = false;
            for (var i = 0; i < evaluation.Count; i++)
            {
                if (evaluation.Evaluated[i].State is CandidateApplicability.Applicable or CandidateApplicability.Waiting)
                {
                    erased |= evaluation.OperationsOf(i)[a].Adaptation == ArgumentAdaptation.Erasure;
                    direct |= evaluation.OperationsOf(i)[a].Adaptation != ArgumentAdaptation.Erasure;
                }
            }

            if (erased && direct)
            {
                return true;
            }
        }

        return false;
    }

    // A failed candidate's explanation is its trial's clause fact (G351a; PLAN G352): the first clause at the trial's verdict
    // (R > L > U > E), read where the trial left it and never proven again (AGENTS Diagnostics). None when the trial left no fact, as for
    // a candidate that failed before its Constraints were judged, or when the clause did not bind (its binding failure is its own record).
    private static ReferenceConstraintFailure? ClauseFailure(ClauseFact? fact, BindingSymbol? declaration)
        => fact is { Constraint: { } constraint } clause ? new(clause.Clause, constraint, clause.Outcome, declaration, clause.Conformance, clause.Cases, clause.SoFar) : null;

    // SPEC 10.2.2, 10.4 step 1: two adaptation classes at one argument or position; false when they are incomparable (an erasure and
    // any other row), which no other argument or tie-breaker rescues.
    private static bool CompareClasses(ArgumentAdaptation x, ArgumentAdaptation y, ref bool better, ref bool worse)
    {
        better |= x < y;
        worse |= x > y;
        return x == y || (x != ArgumentAdaptation.Erasure && y != ArgumentAdaptation.Erasure);
    }

    // SPEC 10.5, 10.8: a waiting argument at F, ref/F or uniq/F, whether its candidate's fixed expected call signature is closed, holds an
    // unsolved slot or is absent (no Callable Constraint on F), compares equal there when the candidates acquire it in one mode.
    private bool ComparableCallableSlots(
        InvocationKoto call, ReadOnlySpan<EvaluatedCandidate> candidates, BoundArgumentOperation[] operations, int stride, bool premises = false)
    {
        for (var argument = 0; argument < PartCount(call); argument++)
        {
            if (!this.IsWaitingCallable(PartAt(call, argument)))
            {
                continue;
            }

            var first = true;
            SemanticsKind? acquisition = null;
            for (var candidate = 0; candidate < candidates.Length; candidate++)
            {
                if (!Ranked(candidates[candidate], premises))
                {
                    continue;
                }

                var operation = operations[(candidate * stride) + argument];
                if (operation.Adaptation == ArgumentAdaptation.Erasure)
                {
                    continue; // The comparison retains this distinct operation; it never ties with a concrete slot.
                }

                if (candidates[candidate].State != CandidateApplicability.Waiting)
                {
                    return false;
                }

                var function = (FunctionKoto)candidates[candidate].Symbol!.Declaration;
                var pattern = this.ParameterOf(candidates[candidate].Signature, operation.ParameterIndex)!;
                SemanticsKind? mode = pattern.SafeReferent is not null ? pattern.Semantics : null;
                // SPEC 10.5: a waiting reference, like an anonymous body, never ranks the outer candidates; once their ordinary
                // inputs and defaults select one, its fixed call signature selects the reference, even when the signatures differ.
                if (CallableSlotType(pattern, CallSlotOwner(function)) is null || (!first && acquisition != mode))
                {
                    return false;
                }

                acquisition = mode;
                first = false;
            }
        }

        return true;
    }

    // SPEC 10.4: this comparison reads explicit source arguments only; receiver acquisition is common to the group. Step 1 compares each
    // argument's class and each element position's (Positions, ComparePositions).
    private bool BetterCandidate(
        in EvaluatedCandidate a, in EvaluatedCandidate b, ReadOnlySpan<BoundArgumentOperation> left, ReadOnlySpan<BoundArgumentOperation> right)
    {
        var better = false;
        var worse = false;
        var positions = CollectionsMarshal.AsSpan(this.positionOperations);
        for (var i = 0; i < left.Length; i++)
        {
            if (!CompareClasses(left[i].Adaptation, right[i].Adaptation, ref better, ref worse) ||
                !this.ComparePositions(positions, left[i], right[i], ref better, ref worse))
            {
                return false;
            }
        }

        if (worse || better)
        {
            return better && !worse;
        }

        for (var i = 0; i < left.Length; i++)
        {
            var x = left[i].ParameterType;
            var y = right[i].ParameterType;
            if (ReferenceEquals(x, y) && (x is not null || left[i].Source is null))
            {
                continue;
            }

            // SPEC 10.4 step 2: for each source argument the substituted parameter Types' structural parts must be identical (Origin
            // bindings never rank, even inside Function Types), or the candidates are incomparable; open slots are never identical, and a
            // Type holding an atom is identical only to itself (Binding.OpenSlots: a pair whose walk met an atom is incomparable; a
            // reference-equal pair is skipped above; SPEC 10.8 Unbound slots, ArgFlow ruling 166). A waiting checked part (a Call or Case,
            // checked at each candidate's Type, 10.5.1) is compared like any source argument (ArgFlow ruling 173). The one position not
            // compared is a waiting callable's at a parameter `F`, `ref/F` or `uniq/F` that it binds (its operation is not an Erasure):
            // SPEC 10.8 Unbound slots compares such an F by its form, "equal forms compare equal in step 2", and the candidates acquire it
            // in one mode (ComparableCallableSlots), so the position ties (ArgFlow ruling 175 C3); it is walked only when a side holds an
            // atom, the only thing it can meet there. At a Function Type the callable's operation is an Erasure, compared as above.
            var callable = a.State == CandidateApplicability.Waiting && b.State == CandidateApplicability.Waiting &&
                left[i].Adaptation != ArgumentAdaptation.Erasure && left[i].Source is { } source && this.IsWaitingCallable(source);
            var metOpenSlot = false;
            var fits = x is not null && y is not null && (!callable || x.ContainsOpenSlot || y.ContainsOpenSlot) && 
                this.FitsStructuralPart(this.ClassForm(x, a.Scope!, out _), this.ClassForm(y, a.Scope!, out _), out metOpenSlot); // In the rows' scope, as every fit (8.2.3).
            if (metOpenSlot)
            {
                return false;
            }

            if (callable)
            {
                continue;
            }

            if (!fits)
            {
                return false;
            }
        }

        var aGeneric = a.Symbol?.Declaration is FunctionKoto { GenericArguments.Count: > 0 };
        var bGeneric = b.Symbol?.Declaration is FunctionKoto { GenericArguments.Count: > 0 };
        return aGeneric != bGeneric ? !aGeneric : a.DefaultsUsed < b.DefaultsUsed;
    }

    // SPEC 10.4 step 1 and its exception (PLAN G814): two fits of one argument compared position by position. Both walk its syntax
    // alike, a nested literal's operation following its own positions (FitElement), so the walk runs from each range's end. Where one
    // fit holds a part whole (an operation with no positions: at a bare atom, an unbound slot that takes it whole, or a join, one value
    // at every Type) and the other records the part's positions, the part's own classes are compared and the other's positions skipped: no
    // position within it is compared; two parts that both record positions are walked into. The root is that case too: an argument held
    // at a bare atom has no positions. Ranges that do not end together are a broken contract (InternalInvariant_Kd at the argument).
    private bool ComparePositions(
        ReadOnlySpan<BoundArgumentOperation> positions, in BoundArgumentOperation left, in BoundArgumentOperation right, ref bool better, ref bool worse)
    {
        var (x, xLength) = left.Positions.GetOffsetAndLength(positions.Length);
        var (y, yLength) = right.Positions.GetOffsetAndLength(positions.Length);
        if (xLength == 0 || yLength == 0)
        {
            return true;
        }

        var (i, j) = (x + xLength - 1, y + yLength - 1);
        while (i >= x && j >= y)
        {
            if (!CompareClasses(positions[i].Adaptation, positions[j].Adaptation, ref better, ref worse))
            {
                return false;
            }

            var (p, q) = (positions[i].Positions.GetOffsetAndLength(positions.Length).Length, positions[j].Positions.GetOffsetAndLength(positions.Length).Length);
            (i, j) = (p == 0) == (q == 0) ? (i - 1, j - 1) : (i - 1 - p, j - 1 - q);
        }

        if (i == x - 1 && j == y - 1)
        {
            return true;
        }

        this.Record(left.Source!, BindingRequirement.Internal, []);
        return false;
    }

    // A failed selection: its omitted header Types wait, and its record is the selection's (RecordSelection) with the parties built.
    private BoundType? FailWaitingSelection(InvocationKoto call, BindingRequirement failure)
    {
        this.MarkWaitingHeaders(call);
        return this.RecordSelection(call, failure);
    }

    // SPEC 23.1.2 (DECISIONS BU-22): what a selection that reads a candidate's Error rests on, never a candidate's record: the failed
    // declaration context (InvalidDeclaration), else the cause the Error's proof left (TakeFailedCause: a failed node, or a limit's site,
    // which publishes its one located Unsupported_Kd). Taken while the evaluation's channel is live: a query's before EndSelectionQuery
    // restores it (SelectOmittedBaseConstructor, ValidateFixedConstruction).
    private Koto? SelectionCause(in CallEvaluation evaluation) => evaluation.InvalidDeclaration ?? this.TakeFailedCause().Use;

    // SPEC 23.1.2 (DECISIONS BU-22): the call rests on its selection's cause (SelectionCause); an Error with no cause is the call's
    // InvalidConstraint_Kd. The one reader of an Error that rests a call: at the trial (CallSelection.InvalidDeclaration), at the selected
    // candidate's re-runs (CheckDefaulted, the waiting re-trial; G944) and at the fixed-binding query (ValidateFixedConstruction, R7-M181
    // as G944 amends it), so a limit any of them reads stays the call's limit.
    private BoundType? RestSelection(InvocationKoto call, Koto? cause)
        => cause is not null ? this.CompleteDependent(call, cause) : this.Record(call, BindingRequirement.InvalidConstraint, []);

    // The selection's one recorder (SPEC 10.1, 10.4, 23.1.2): the facts its caller built since the last record, recorded at a call
    // without a failure; a call that already failed keeps its first failure and drops them (KeepsFirst). The scratch is cleared
    // either way, its capacity kept. Its callers' B1 statement (R7-E3 E3b delta 2.4): every check before each verdict that fails the call
    // returns, so the one input that can hold an earlier failure is the call's own, which Calls' NoneApplicable arm read before.
    private BoundType? RecordSelection(Koto use, BindingRequirement failure)
    {
        if (!this.KeepsFirst(use))
        {
            this.RecordPending(use, failure, CollectionsMarshal.AsSpan(this.candidateFacts));
        }

        this.candidateFacts.Clear();
        return null;
    }

    // SPEC 8.10, 7.7.4 (DECISIONS BU-86, amended by R7-E3 E3b-2): a selection that a single Pending candidate's EnvironmentResult judgment
    // blocks, the selection's deferral (RecordSelection): the argument whose result over its closure's environment is no evidence (role 6,
    // "argument") and the slot's Type parameter it leaves unbound (role 7, "declaration"), both shown as related locations.
    private BoundType? FailPendingJudgment(InvocationKoto call, PendingJudgment judgment)
    {
        this.MarkWaitingHeaders(call);
        this.candidateFacts.Add(new(ProblemFactKind.Related, this.FactSite(judgment.Part!), 6)); // An EnvironmentResult judgment names its argument and slot.
        this.candidateFacts.Add(new(ProblemFactKind.Related, this.FactSite(judgment.Slot!.Declaration), 7));
        return this.RecordSelection(call, BindingRequirement.UnprovenConstraint);
    }

    // The pending judgment's record from its facts (FailPendingJudgment), read by role: the argument (role 6) and the slot's Type parameter
    // (role 7) related, any other shape a broken contract; its Note went by code (R7-E3 E3b-2, M3).
    private void ReportPendingJudgment(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        if (this.report.Facts(index) is not [.., { Kind: ProblemFactKind.Related, Value: 6 } argument, { Kind: ProblemFactKind.Related, Value: 7 } slot])
        {
            throw new UnreachableException();
        }

        node.ReportIn(
            store,
            problem.Requirement,
            problem.Code,
            related: [("argument", this.compilation.SyntaxOf(argument.Site), null), ("declaration", this.compilation.SyntaxOf(slot.Site), null)],
            condition: problem.Condition);
    }

    // SPEC 8.3, 15.6.1: a selection that a single pending Callable proof blocks, explained by that Constraint record.
    private BoundType? FailCallableSelection(InvocationKoto call, CallableConstraintFact fact)
    {
        this.MarkWaitingHeaders(call);
        return this.RecordCallableConstraint(call, fact, BindingState.Unresolved);
    }

    // Keep a single pending declaration's concrete proof obligation before its candidate scratch is reused.
    private BoundType? FailPendingConstraint(InvocationKoto call, ReferenceConstraintFailure fact)
    {
        this.MarkWaitingHeaders(call);
        return this.FailClauseRecord(call, fact, BindingState.Unresolved);
    }

    // Omitted header Types need this selection's expectation. Keep that dependency explicit without checking
    // the body or turning an independent written-Type error into a consequence of the selection.
    private void MarkWaitingHeaders(InvocationKoto call)
    {
        for (var i = 0; i < PartCount(call); i++)
        {
            var argument = PartAt(call, i);
            if (this.KindOf(argument) == PartKind.Call)
            {
                this.CompleteDependent(argument.Node!, call);
            }
            else if (this.IsWaitingCallable(argument) && Core(argument).Node! is FunctionKoto closure)
            {
                this.MarkOmittedHeaders(closure, call);
            }
        }
    }

    // A Callable signature has no declaration Symbol or own generic/default parameters. Ordinary candidates always have a Symbol.
    // ClosureReceiver: the one closure argument whose minimum call receiver is the candidate's only refuted condition (TryCandidate).
    // HeldRefusal: the refusal its trial read and held (TakeTrialRefusal), settled only if it is selected (SettleSelected).
    // Acquisition: the absent spelling of a bare Place that alone kept an otherwise Applicable trial from applying (SPEC 15.1.5), read by
    // a NoneApplicable selection through LastAcquisition.
    // A call's row is written in place, each field once: RentCandidates writes Symbol, Signature and Accessible, the evaluation
    // (EvaluateCallCandidate) ArgumentMap and the facts after the trial, the trial (TryCandidate) its verdict and facts. A
    // continuation's trial (CheckDefaulted, the waiting re-trial) writes a local row; CheckDefaulted takes back only State and Unsolved.
    // The fixed-binding query (ValidateFixedConstruction, R7-M181) writes the rows of its own evaluation, never the call's.
    private record struct EvaluatedCandidate(BindingSymbol? Symbol, CandidateApplicability State, BoundType? DeclaringType, int DefaultsUsed, bool Unsolved = false, ClosureReceiverRefutation? ClosureReceiver = null, CallArgumentMap ArgumentMap = default, bool Accessible = true, bool StableConstruction = false, bool IndependentRejection = false, ReferenceConstraintFailure? ConstraintFailure = null, bool PremiseUnknown = false, bool PremiseReadsMark = false)
    {
        // The candidate's declared signature, the view its inputs are read through (ParameterOf; DECISIONS R7-M132): written for every
        // function row, an inaccessible one's included.
        internal FnSig Signature { get; set; }

        // SPEC 10.1 "Selection reads no Origin": the scope that the row is judged in: the view of its use's (BindingScope.SelectionView, RentCandidates)
        // while it is a candidate, its use's own once it is selected (LeaveView).
        internal BindingScope? Scope { get; set; }

        internal Refusal? HeldRefusal { get; set; }

        internal AcquisitionFailure? Acquisition { get; set; }

        // SPEC 10.5.1: an inapplicable candidate's failed check of a part against its expected Type (TakeTrialChecked).
        internal CheckedPartFailure? CheckedFailure { get; set; }

        // SPEC 10.1, 23.1.2: whether the candidate took what the arguments' Types do not decide: their number and names, the number of the
        // Type arguments, the receiver as adapted, and the clauses over what the call fixes beside them (FailsAsWritten). Where it did not,
        // no argument's Type decided its fall (GuessedArgument).
        internal bool HeadFits { get; set; }

        // SPEC 10.5.1 bullet 1 (ArgFlow rulings 160 C3, 171 C2): the trial left a checked part unqueried at a classified position
        // (ClassifiedResultOpen), which gives the part no class: applicable, the candidate makes the call not independently typable
        // whatever the others give, so the call defers unranked (ClassifySelection, SolveSelected).
        internal bool Deferred { get; set; }

        // SPEC 10.8, 8.3.3 (G1406-65 12a (ii), G1406-68): the Limited readings of the call signatures its callable evidence did not
        // find (InferCallableSignature), which the selected call's unbound-slot record reads (FailUnboundSlots): CallableRead the
        // argument's known call signature, in the call's scope; RequiredRead S, in the callee's (SPEC 10.5.2).
        internal IdentityClasses? CallableRead { get; set; }

        internal IdentityClasses? RequiredRead { get; set; }

        // A function reference row's trial facts (FunctionReferenceApplicability).
        internal ReferenceFailure ReferenceFailure { get; set; }
    }

    // SPEC 7.7.3, 8.10: the parameter whose Callable Constraint does not permit its closure argument's minimum call receiver.
    private readonly record struct ClosureReceiverRefutation(int Parameter, SemanticsKind Actual, SemanticsKind Required);

    // SPEC 7.4.4, 10.1 (DECISIONS R7-M441): a candidate trial's first refusal, held while steps 3 and 4 run (TryCandidate): the facts a
    // selection reads of an inapplicable candidate, as they stood there: its row, its operations (a scratch copy), whether the split
    // refused it (refusedOnSplit) and the cause a proof had left (failedCause).
    private readonly record struct FirstRefusal(EvaluatedCandidate Row, BoundArgumentOperation[] Operations, bool OnSplit, ICheckCause? Cause);

    // DECISIONS BU-86: a judgment that leaves a candidate Pending before its proof, written once where TryCandidateCore decides it.
    // FailedTypeArgument: an explicit Type argument that did not bind (Part), on which the selection rests (SPEC 23.1.2).
    // EnvironmentResult: the argument (Part) whose known signature's result over its closure's environment is no evidence for Slot
    // (SPEC 8.10, 7.7.4), a slot that no other evidence binds (SPEC 10.8).
    // UnformedSplit (DECISIONS BU-240, temporary until PLAN G886's representation): the candidate trial of Part rests on a formation under a
    // binding whose split no Type represents (Binding.Unformed's count), every check reading no unformed Type having passed; only
    // TryCandidate's verdict publishes it, and its call is then one located Unsupported_Kd.
    private readonly record struct PendingJudgment(PendingJudgmentKind Kind, Koto? Part, BindingSymbol? Slot = null)
    {
        // The epoch of the innermost open frame it is read in (design-r2 Amendment 5).
        internal long Epoch { get; init; }
    }
}
