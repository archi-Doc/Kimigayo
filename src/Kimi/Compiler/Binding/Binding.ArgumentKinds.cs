// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Argument kinds (SPEC 10.5.1; DECISIONS BU-2, BU-43): what each argument part is to the candidates of a call.
// - Responsibility: the kind of every argument part: a call argument and, recursively, a part of a literal argument (LiteralPart), a
//   written boundary of a mixed range and a payload of a Case construction, as one closed PartKind. Literal: an unfitted literal
//   (SPEC 12.3), or control flow whose results other than Never are all such once its tree is bound, at least one (ClassifiedByCall;
//   SPEC 14.9.1). Aggregate: a Tuple, array or Dictionary literal or a mixed range, whose parts are classified instead. Join: a
//   control-flow part its call completes, one whose source call the probe deferred (P3) and one whose join supplies no candidate and
//   has results other than literals alone, aggregate ones or ones that hold a part awaiting its call among them (ClassifiedByCall;
//   DECISIONS BU-43), whose results are classified position by position
//   (Binding.ArgumentKinds.Positions.cs), one whose typed parts have no common Type (ConflictWaits, U1.6g), and a typed one that holds
//   a failed source (ClassifiedByCall, G368 (1)), or one whose results hold a part awaiting its call (ClassifiedByCall from
//   WaitsForItsCall; DECISIONS R7-M212). Function: an anonymous function. Reference: a function reference that needs S, at a
//   call argument (P1) or at a result of the probe's control flow (P2);
//   a name there that needs none is bound as its Function Item, a typed part (SPEC 10.5.3, 14.9.2 step 2; the owner's reading).
//   Case: a contextual `.Case(...)` (it resolves only in its expected enum). Call: a nested call or construction the argument probe
//   deferred.
//   A part its producer records as a Join, Case, Reference, Function or Call awaits its call (CallRelation.Awaits, AwaitsCall) while
//   its core is unbound and has no failure of its own, or at a result target's source position its join's step 3 (BindWaitedSources;
//   R7-M221). A join's step 3 may bind it while its call classifies the argument (SPEC
//   14.9.2), so its binding is not its completion: a call argument is taken by its call when the call has selected (CallRelation.Taken,
//   TakeArgument). All but a Join are SPEC 10.5.1's waiting parts, which the selected candidate completes. Typed: every other part.
// - Inputs: the part's syntax and binding state; the classified positions (AtClassifiedPosition): the argument probe
//   (BindIndependentArgument), which reaches the result sources of a control-flow part (UnderArgumentProbe), and the source positions
//   of a result target that collects them without a Target Result Type (DecidesLater: a selection, `do` or `loop`, or an anonymous
//   function inferring its result; SPEC 14.9.2), and the places of a collecting literal's root, which reads its parts (SPEC 4.3.1); at
//   them a whole literal waits (WaitsAsWhole, SPEC 4.3.1) and each part that is not an Aggregate or Join is bound: a nested call that
//   only an outer expectation could type defers (DeferNestedCall) and its kind is recorded, and a function name stays unbound
//   (AtArgumentPosition); arithmetic operands have their own probe (SPEC 13.3.4).
// - Outputs: KindOf, ClassifyPart and AwaitsCall; the preparation of a call's arguments and of each part (PrepareArgument, PrepareComposite); the
//   fit walk, a part's fit to the parameter Type at its position (FitArgument, Binding.ArgumentKinds.Fit.cs) for call arguments,
//   elements, Case payloads and value calls, and the erasure of a callable completed there (ErasePart); SolveSelected, the selected
//   candidate of a call whose slot no evidence binds: a nested call waits, or the Literal parts' defaults apply to it alone and its
//   checks run once more (SPEC 10.2.1); CompleteAtSelectedParameters, the selected candidate's waiting arguments, and CompleteArguments, its
//   arguments completed at its operations, and CompleteUnselected, the parts of a call that completes none, bound on their own (SPEC
//   23.1.2; Binding.ArgumentKinds.Completion.cs); the waiting-binds-F rule (TakeWaiting, Binding.ArgumentKinds.Waiting.cs), the one
//   walk to the waiting callables at an F that the call's queries and the completions share; SlotSolution
//   (Binding.ArgumentKinds.Solution.cs), the SPEC 10.8 solve state of one candidate or one Case construction, whose evidence walk takes
//   each part's evidence for the slots by its kind (InferArgument, Binding.ArgumentKinds.Evidence.cs) and applies the defaults
//   (DefaultArguments), and whose candidate operations substitute the solution (Type) and judge the Constraints over it
//   (Prove); F1 (DECISIONS R4-M164), what each argument's position contributes to its selected call, one closed Contribution
//   (Evidence, Signature): OwnContribution, what the part proves by its own Type, which every premise reader of an argument reads and
//   SlotSolution.Contribute writes to each candidate's root rows (SlotSolution.Rows, PositionRow; Binding.ArgumentKinds.Rows.cs, with
//   their child rows) after its late evidence pass, read by SolveLate and JudgeSelectedCall.
// - Invariants: a recorded part (KindRecord: its kind, a Literal's default and its relation to its call, CallRelation) is keyed by
//   its core's syntax identity (PartCore, SourceRef) and lives for one pass; RecordPart is the one writer of its kind and Awaits, by one
//   row (every kind awaits but Literal), TakeArgument the one writer of Taken, and a writer of another column keeps the rest of the
//   relation (RecordPart keeps Taken; SlotSolution.Default records a Literal's default through RecordPart); a record TakeArgument
//   creates reads as an absent one; a producer records every part that awaits its call or its join's step 3 and a Literal control-flow
//   part: P1
//   (PrepareArgument) a Function, Case or Reference, P2 a Function or Case result (AwaitsCallAtResult) or a Reference one
//   (AtArgumentPosition), P3 (DeferNestedCall) a Call and its Join, P4 (ClassifiedByCall, ConflictWaits) a Join, or a Literal
//   (ClassifiedByCall), and the operand probe
//   (BindIndependentOperand) a Function or Case; ClassifyPart derives Literal, Aggregate, Function, Case and Typed; KindOf alone
//   combines the two, and PrepareArgument reads it before any probe, so a Join or a deferred Call is probed once per pass; a
//   deferred part (WasDeferred, a recorded Call) stays so after its
//   completion, so its Type is never evidence for an outer slot, and so does a callable one (WasWaitingCallable), whose completion
//   context the fixed-binding check derives again; a Literal is evidence only through the default recorded for the
//   selected candidate; a Never-typed part is no evidence (SPEC 10.8).
//   Rule W (DECISIONS BU-79; SPEC 23.1.2): a failed part is a wildcard: it fits every candidate and is no evidence; only a node's own
//   verdict over a failed child is suppressed (a join's DecideRest, its position and kind, CompleteJoinResults), and every other
//   record of the call is reported: Ambiguous, UnboundTypeArgument, NoApplicable and an unselected call's part records.
// - Prohibitions: a consumer reads a part's kind from KindOf and whether it awaits its call from AwaitsCall, and tells only the forms
//   of one kind apart to fit them; whether a part waits for its position, not its call, is ResultPropagation's position waiting
//   (Deferred, AwaitsFor; SPEC 14.9.2, 4.3); the call, element, Case-payload and value-call paths keep no evidence or fit dispatch of
//   their own; no Koto-keyed table (COMPILER_ARCHITECTURE, Code rules: Syntax identity).
public sealed partial class Binding
{
    private readonly Dictionary<SourceRef, KindRecord> kindRecords = new();
    private Koto? argumentProbe;
    private InvocationKoto? nestedOperandProbe;

    // A recorded part's relation to its call (DECISIONS BU-74), a column of its record, one writer and one reader per bit: Awaits, its
    // producer recorded it as awaiting its call (RecordPart's row; Awaits), until its call's defaults resolved it alone (EndAwait); Taken, on a call argument's own record, its call has
    // selected and takes it (TakeArgument; TakenByCall). Taken ends no Awaits: a taken Join argument stays Join for TryCandidate's
    // re-check (KindOf), and a taken Literal or Typed argument does not start awaiting. Defaults, a waiting nested call resolved with no
    // expected result has a Type by the defaults of the literals inside it (DeferNestedCall; TypedByDefaults).
    [Flags]
    private enum CallRelation : byte
    {
        None = 0,
        Awaits = 1,
        Taken = 2,
        Defaults = 4,
    }

    private enum PartKind : byte
    {
        Typed,
        Literal,
        Aggregate,
        Join,
        Case,
        Reference,
        Function,
        Call,
    }

    // SPEC 10.5.1: whether a recorded part awaits its call, whose selected candidate completes it: its record holds Awaits (a Join, Case,
    // Reference, Function or Call; no Typed, Literal or Aggregate part waits) while its core is unbound and has no failure of its own. A
    // join's step 3 may bind it first (SPEC 14.9.2), so a bound part is not one its call completed. Of these, all but a Join are the
    // waiting parts, which the selected candidate completes (CompleteAtSelectedParameters, TakeWaiting): a Call or Case is SPEC 10.5.1's part checked
    // against the expected Type, checked at each candidate's Type first (FitChecked; IsCheckedCall), and a Function or Reference one
    // that 10.5.4 checks by its header or at S; a Join keeps its own rows (FitArgument, CompleteAtSelectedParameters).
    private static bool Awaits(Koto core, KindRecord record)
        => (record.Relation & CallRelation.Awaits) != 0 && HirTables.TypeOf(core) is null && core.BindingFailure == BindingFailure.None;

    // SPEC 10.5.1: the kind a part's form gives it: an unfitted literal, a Tuple, array or Dictionary literal or mixed range, an anonymous
    // function, a contextual Case, or Typed. A Join, a Call, a Reference and a Literal control-flow part are their producers' records instead
    // (RecordPart; KindOf combines the two).
    private static PartKind ClassifyPart(Koto part) => part switch
    {
        _ when IsUnfittedLiteral(part) => PartKind.Literal,
        _ when IsAggregateArgument(part) => PartKind.Aggregate,
        _ when KotoHelper.UnwrapParentheses(part) is FunctionKoto { IsAnonymous: true } => PartKind.Function,
        _ when NeedsEnumContext(part) => PartKind.Case,
        _ => PartKind.Typed,
    };

    // SPEC 10.5.1, 12.3.1, 12.4.3 (PLAN G924 rule A; DECISIONS G980): a literal whose parts are checked against their expected Types: a
    // Tuple literal with elements, an array literal or fill, a Dictionary literal (`[:]` included, as `[]` is), or a mixed range.
    private static bool IsAggregateArgument(Koto source)
        => KotoHelper.UnwrapParentheses(source) is ArrayLiteralKoto or DictionaryLiteralKoto or TupleLiteralKoto { Elements.Count: > 0 } ||
            IsMixedRange(source);

    // SPEC 4.6.2: a range with a literal-only and a typed written boundary. Like a tuple element, each literal-only boundary
    // takes the S or E of the candidate's parameter, while a typed boundary keeps its independent Type.
    private static bool IsMixedRange(Koto source)
        => KotoHelper.UnwrapParentheses(source) is RangeKoto range && !IsLiteralOnlyRange(range) &&
            ((range.Start is { } start && IsLiteralOnlyPosition(start)) || (range.End is { } end && IsLiteralOnlyPosition(end)));

    // SPEC 10.1, 10.2.1, 10.5 (PLAN G680): a check of the selected candidate once more, after its defaults (CheckDefaulted), its
    // waiting arguments (BindCallCore) or its fixed construction (ValidateFixedConstruction), never reopens selection: past every
    // argument and result check its step-5 verdict, Refuted as Unknown, is the selected call's obligation, whose record names the clause
    // (CheckCallObligation, RequireClauses), and the candidate keeps the state it is selected in. The trial keeps a Refuted clause
    // fact only past those checks (TryCandidateCore).
    private static CandidateApplicability AsSelected(CandidateApplicability state, ReferenceConstraintFailure? failure, CandidateApplicability selected)
        => state == CandidateApplicability.Inapplicable && failure is { Proof: ConstraintProof.Refuted } ? selected : state;

    // SPEC 10.5.1: whether the part awaits its call, from its producer's record (Awaits): the one query of call waiting.
    private bool AwaitsCall(in ArgumentPart part) => this.AwaitedKind(part) is not null;

    // SPEC 10.5.1: the kind of an argument part as this pass has decided it so far: a literal or an aggregate by its form, an unbound
    // part by the kind its producer recorded while it awaits its call (Awaits) or a Literal one, else ClassifyPart's. The only reader
    // that combines the two; for a part no producer recorded, the form gives its kind, never its waiting.
    private PartKind KindOf(Koto part)
    {
        part = PartCore(part);
        var kind = ClassifyPart(part);
        if (kind is PartKind.Literal or PartKind.Aggregate || HirTables.TypeOf(part) is not null)
        {
            return kind;
        }

        var record = this.RecordedPart(part);
        return record.Kind == PartKind.Literal || Awaits(part, record) ? record.Kind : kind;
    }

    // Whether the argument probe deferred the part (a recorded Call): it stays so after its completion, so its Type is never evidence
    // for an outer slot.
    private bool WasDeferred(in ArgumentPart part) => this.RecordOf(part).Kind == PartKind.Call;

    // SPEC 10.5.1: whether the part is waiting, which the selected candidate completes: it awaits its call and is not a Join, which keeps
    // its own rows.
    private bool AwaitsParameterType(in ArgumentPart part) => this.AwaitedKind(part) is not (null or PartKind.Join);

    // SPEC 10.5.1, 14.9.2 step 3: whether a waiting nested call resolved alone has a Type, by the defaults of the literals inside it
    // (`make(1)`).
    private bool TypedByDefaults(Koto part) => (this.RecordedPart(part).Relation & CallRelation.Defaults) != 0;

    // Whether a part takes its own Type in a row of OwnTypeSteps or JoinOwnTypeRows.
    private bool TakesOwnType(Koto part, OwnTypeRow row) => this.KindOf(part) == row.Kind && (!row.Defaults || this.TypedByDefaults(part));

    // SPEC 10.5.1, 14.9.2 step 3, 13.4 (DECISIONS BU-43, R7-M221), P2: whether an anonymous function or a contextual Case reached without
    // an expected Type is a result of control flow at a classified position (CallableTarget, AtClassifiedPosition), or an operand its
    // operation decides (collectingElements): it then awaits the Type its decider fixes, its kind recorded once, and its call completes it
    // as a waiting argument (TakeWaiting), its join's step 3 binds it at step 2's Type (BindWaitedSources) or its operation at the other
    // operand's (BindComparison); a Case's payloads are prepared there (PreparePayloads). Elsewhere no form is classified.
    private bool AwaitsCallAtResult(Koto node, BindingScope scope, BoundType? expected)
    {
        if (expected is not null || HirTables.State(node) != BindingState.Unvisited)
        {
            return false;
        }

        var kind = ClassifyPart(node);
        if (kind is not (PartKind.Function or PartKind.Case) || (CallableTarget(node) is null && this.collectingElements is not BinaryKoto) || !this.AtClassifiedPosition(node))
        {
            return false;
        }

        this.RecordPart(node, kind);
        _ = kind == PartKind.Case && this.PreparePayloads(node, scope); // A failed payload is its own record; the Case rests on it.
        return true;
    }

    // SPEC 10.5: whether the part is a waiting callable, a Function or Reference that awaits its call.
    private bool IsWaitingCallable(in ArgumentPart part) => this.AwaitedKind(part) is PartKind.Function or PartKind.Reference;

    // SPEC 10.5: whether its producer recorded the part as a callable, the kinds of IsWaitingCallable: it stays so after its completion,
    // which gave it the fixed expected call signature S as its context, as WasDeferred does for a Call.
    private bool WasWaitingCallable(in ArgumentPart part) => this.RecordOf(part).Kind is PartKind.Function or PartKind.Reference;

    // SPEC 10.5.1 (PLAN G924, the owner's O-408 (a)): the order in which, after selection, the parts at positions that hold a slot still
    // unsolved take their own Types (SlotSolution.DefaultArguments), each step over the slots the steps before it left
    // unsolved: the literals' defaults, then the waiting nested calls (constructions included) typed by the defaults of the literals
    // inside them, then the others, each resolved alone where those left its slot unsolved; calls of one step do not feed each other. The late
    // evidence walk that re-runs the candidate after a step takes them in the same order (PLAN G1266): each literal's default where the
    // walk meets it, and every own Type of the call step at the walk's end (ownTypes, SlotSolution.InferGathered). A join's formation
    // takes the same order by structure, with no slot (R7-M221): its literals' defaults first (DefaultsType), then, where they form
    // nothing, the rows of JoinOwnTypeRows, which its root takes (ownTypeParts, TakeOwnTypes).
    private static readonly OwnTypeRow[] OwnTypeSteps = [new(PartKind.Literal), new(PartKind.Call, Defaults: true), new(PartKind.Call)];

    // SPEC 10.5.1, 10.2.1, 7.7.1, 4.3.1, 14.9.2 step 3 (R7-M221): the waiting parts that take their own Types (OwnType) at a join's
    // position where its literals' defaults form none, in 10.5.1's order, each row only where the rows before it hold no part there: a
    // nested call, by OwnTypeSteps' two call rows; then an anonymous function, bound with no expected
    // Type (10.2.1: a typed one's fallback is its Concrete Closure Type; an untyped one has none and fails there, 14.9.2 step 4), a row no
    // call has, since a body binds no slot (10.5.4). No other waiting part has an own Type (10.2.1, 6.5.2, 10.5.3): `null`, an empty
    // literal, a Case and a reference that needs S are checked at the Type these rows fix (step 3) or bound at none, or resting on a
    // failed join (BindWaitedSources).
    private static readonly OwnTypeRow[] JoinOwnTypeRows = [new(PartKind.Call, Defaults: true), new(PartKind.Call), new(PartKind.Function)];

    // SPEC 10.2.1 (PLAN G924, the owner's O-341 (a)): the Type a part that no expected Type reaches takes for the selected candidate of
    // its call (OwnType), once DefaultArguments applied it.
    private BoundType? DefaultOf(in ArgumentPart part)
        => this.RecordOf(part) is { Default: { } own } ? own : null;

    // SPEC 10.2.1, 10.5.1 (PLAN G924, the owner's O-341 (a)): after selection, the own Type of a part that no expected Type reaches,
    // which binds a still-unbound slot: a literal's default, a waiting nested call's resolution with no expected result (its own
    // literals defaulting); and, at a join's position its literals and calls leave without a Type (JoinOwnTypeRows; R7-M221), a
    // waiting anonymous function's binding with no expected Type (7.7.1: a typed one's Concrete Closure Type; an untyped one's record),
    // which no call's step takes (10.5.4); none for any other part. A failure is the part's own record and never reselects. The
    // resolved part awaits no more, whatever the resolution gave it (EndAwait).
    private BoundType? OwnType(Koto part, BindingScope scope)
    {
        switch (this.KindOf(part))
        {
            case PartKind.Literal:
                return this.PartDefault(part);
            case PartKind.Call or PartKind.Function when this.AwaitsCall(part):
                var type = this.BindNode(part, scope, null);
                this.EndAwait(part);
                return type;
            default:
                return null;
        }
    }

    // SPEC 10.5.1 (the owner's O-341 (a)): the one writer that ends Awaits: the selected candidate's defaults, or a join's root
    // (TakeOwnTypes), resolved the waiting part alone (OwnType), so it is no waiting part any more: one that got no Type and no failure
    // of its own (it rests on a part of its own, such as an anonymous function without a Type) is a failed part to its readers (PartFailed), as one with its
    // own failure already is. A failed resolution whose failure is reported, its own record or one it rests on at any depth
    // (FailureReported), is final (SPEC 10.5.1: a failure is an error and never reselects; 23.1.2): it is Invalid, so the call's
    // re-check rests on it (FitArgument's rule-W row) and no later binding at the Type its call fixed (the argument's, a payload's or
    // an element's completion) retries it and loses that record; one resting only on parts without a record stays provisional
    // (PLAN G924, rulings 113 B1 and 115 B2).
    private void EndAwait(Koto part)
    {
        ref var record = ref this.PartRecord(part);
        record = record with { Relation = record.Relation & ~CallRelation.Awaits };
        if (KotoHelper.UnwrapParentheses(part) is { } failed && HirTables.TypeOf(failed) is null && this.FailureReported(failed))
        {
            HirTables.WriteState(failed, BindingState.Invalid);
        }
    }

    // The one writer of the kind a producer decides for a part (P1 PrepareArgument, P2 AwaitsCallAtResult and AtArgumentPosition, P3
    // DeferNestedCall, P4 ClassifiedByCall), keyed by its core's syntax identity (PartCore) for this pass, and of its Awaits by one row:
    // every recorded kind awaits its call but Literal. It keeps Taken, since ClassifiedByCall and DeferNestedCall re-record the probe
    // while DecideTaken decides it again. SlotSolution.Default records a Literal through it and adds its default.
    private ref KindRecord RecordPart(Koto part, PartKind kind)
    {
        ref var record = ref this.PartRecord(part);
        record = new(kind, null, (record.Relation & CallRelation.Taken) | (kind == PartKind.Literal ? CallRelation.None : CallRelation.Awaits));
        return ref record;
    }

    // SPEC 10.5.1: the one writer of Taken. CompleteAtSelectedParameters's selected candidate takes each argument first, before it completes its
    // waiting parts and decides its join again (DecideTaken); a record it creates (Typed, no Awaits) reads as an absent one.
    private void TakeArgument(Koto argument)
    {
        ref var record = ref this.PartRecord(argument);
        record = record with { Relation = record.Relation | CallRelation.Taken };
    }

    // Whether the argument's call has selected and takes it (Taken): the one reader of Taken.
    private bool TakenByCall(Koto argument) => (this.RecordedPart(argument).Relation & CallRelation.Taken) != 0;

    // The record of a part for its writers, created when absent.
    private ref KindRecord PartRecord(Koto part)
        => ref CollectionsMarshal.GetValueRefOrAddDefault(this.kindRecords, SourceRef.Of(PartCore(part)), out _);

    private KindRecord RecordedPart(Koto node)
        => this.kindRecords.TryGetValue(SourceRef.Written(PartCore(node)), out var part) ? part : default;

    // SPEC 10.5.1: whether the part is a nested call or construction checked against the expected Type that still awaits its call, a
    // deferred Call not yet completed and with no failure of its own (KindOf).
    private bool IsCheckedCall(Koto node) => this.KindOf(node) == PartKind.Call;

    // SPEC 10.5.1, 14.9.2: whether the part is the argument probe's, its parentheses included (the probe is the node inside them), or a
    // result source of a control-flow expression that is: nested results propagate the same way.
    private bool UnderArgumentProbe(Koto part)
    {
        for (Koto? node = KotoHelper.UnwrapParentheses(part); this.argumentProbe is not null && node is not null and not FunctionKoto; node = PartParent(node))
        {
            if (ReferenceEquals(this.argumentProbe, node))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 10.5.1, 14.9.2 steps 2-3 (R7-M221): whether a part is at a classified position, where each source is classified "as that
    // argument would be" (10.5.1) and a part checked against the expected Type is recorded by its producer and awaits the Type its decider
    // fixes: under a call's argument probe (UnderArgumentProbe) the call's, and at a source position of a result target that decides later
    // (DecidesLater: it collects its sources without a Target Result Type) that target's step-2 Type, at which its step 3 binds the
    // part (BindWaitedSources); and at an element, key or value place of a collecting literal's root, which reads its parts (SPEC 4.3.1),
    // the Type its places form. A whole literal there waits whole (WaitsAsWhole). Its decider is DecidedLater's, and it judges a join's
    // places there, so the join is never its whole's root (JudgeOwn's Standing; SPEC 4.3.1).
    private bool AtClassifiedPosition(Koto part) => this.UnderArgumentProbe(part) || this.DecidedLater(part);

    // SPEC 10.5.1, 14.9.2: whether a join is a waiting control-flow part under the argument probe, or nested in one, so that its call
    // decides the Type its literal sources take (DecidedLater).
    private bool WaitsForCall(Koto target)
        => this.argumentProbe is { } probe && this.RecordedPart(probe).Kind is PartKind.Call or PartKind.Join && this.UnderArgumentProbe(target);

    // SPEC 10.5.1, 14.9.1 (the owner, 2026-10-26: element by element; DECISIONS BU-43, R7-M314): whether a join that supplies no
    // candidate, or a typed one that holds a failed source (G368 (1)) or whose results hold a part awaiting its call (WaitsForItsCall;
    // DECISIONS R7-M212), is the argument probe's control flow, which its call classifies once its tree is bound and completes at the
    // selected candidate's Type. One whose results other than Never, its waiting nested joins flattened (AddResults), are unfitted
    // literals alone, at least one, and which rests on no failed part (Cause) is Literal, the literal on every path; a Literal record
    // keeps its default when DecideTaken decides the join again. Any other is Join: its results are classified position by position
    // (Binding.ArgumentKinds.Positions.cs).
    private bool ClassifiedByCall(Koto join, ResultContext context)
    {
        if (this.argumentProbe is not { } probe || !ReferenceEquals(ControlFlowExpression(probe), join))
        {
            return false;
        }

        var start = this.positionParts.Count;
        this.AddResults(join);
        var literal = context.Cause is null && this.positionParts.Count > start;
        for (var i = start; literal && i < this.positionParts.Count; i++)
        {
            literal = IsUnfittedLiteral(this.positionParts[i].Node!);
        }

        this.ClosePosition(start);
        if (!literal || this.RecordedPart(probe).Kind != PartKind.Literal)
        {
            this.RecordPart(probe, literal ? PartKind.Literal : PartKind.Join);
        }

        return true;
    }

    // SPEC 10.5.1, 14.9.2 step 2 (U1.6g (a); supersedes BU-43's "fails it at once" for call arguments): a join under the argument probe
    // that classifies its call's argument, whose typed parts have no common Type, or whose places disagree with a standing Type (SPEC
    // 4.3.1 P1: its call's places judge them with the slot's other parts, its wholes waiting, WaitsAsWhole), fixes no complete Type
    // without its call's expectation, so it waits: P4 records it as a Join, which its call completes at the selected candidate's Type,
    // an enclosing join holding it as a waiting source. Once its call has selected and taken the argument (TakenByCall), as when
    // DecideTaken decides it again, no expectation is left to wait for (the owner's answer, 2026-10-31: (i)); there, as outside a call
    // argument, the conflict is the join's own record. A part a nested join's step 3 bound (SPEC 14.9.2: no call involved) leaves the
    // argument untaken.
    private bool ConflictWaits(Koto join)
    {
        if (!this.UnderArgumentProbe(join) || this.TakenByCall(this.argumentProbe!))
        {
            return false;
        }

        this.RecordPart(join, PartKind.Join);
        return true;
    }

    // SPEC 10.5.1, 12.3, 14.9.2: the default of a Literal part; a control-flow one takes the default of its first literal that has one
    // (FirstLiteral), which each of its literals must fit once it applies.
    private BoundType? PartDefault(Koto part)
    {
        if (this.LiteralFlow(part) is null)
        {
            return this.LiteralDefault(part);
        }

        var start = this.AddLiterals(part);
        var first = this.FirstLiteral(start, this.positionParts.Count);
        this.ClosePosition(start);
        return first is null ? null : this.LiteralDefault(first);
    }

    // SPEC 10.5.1, 12.3, 14.9.2: whether a Literal part fits the Type; a control-flow one when each of its literals does.
    private bool FitsLiteralPart(Koto part, BoundType type, BindingScope scope)
    {
        var start = this.AddLiterals(part);
        var fits = true;
        for (var i = start; fits && i < this.positionParts.Count; i++)
        {
            fits = this.FitsInputLiteral(this.positionParts[i].Node!, type, scope);
        }

        this.ClosePosition(start);
        return fits;
    }

    // SPEC 10.5.1, 14.9.2: the join of a Literal control-flow part, whose results its call classified (ClassifiedByCall); null for any
    // other part.
    private Koto? LiteralFlow(Koto part) => this.KindOf(part) == PartKind.Literal ? ControlFlowExpression(part) : null;

    // Appends the literals of a Literal part to positionParts and returns their start: a control-flow one's results (AddResults), else
    // the part itself. The caller closes them (ClosePosition).
    private int AddLiterals(Koto part)
    {
        var start = this.positionParts.Count;
        if (this.LiteralFlow(part) is { } flow)
        {
            this.AddResults(flow);
        }
        else
        {
            this.positionParts.Add(part);
        }

        return start;
    }

    // SPEC 10.5: a function name that is a call argument or the part under the argument probe is not bound as its Item without an
    // expectation; PrepareArgument decides whether it is evidence or waits for S. P2 (SPEC 10.5.3, 14.9.2): a function name that is a
    // result of control flow at a classified position (CallableTarget, AtClassifiedPosition), stays unbound as a Reference when it
    // needs S (NeedsCallSignature, P1's predicate); one that needs none, an explicit reference included, is bound as its Function Item,
    // a typed part.
    private bool AtArgumentPosition(Koto node, BindingSymbol item, BindingScope scope)
    {
        if ((TryNameRoot(node, out var root) && root.Parent is InvocationKoto) || ReferenceEquals(this.argumentProbe, node))
        {
            return true;
        }

        if (CallableTarget(node) is null || !this.AtClassifiedPosition(node) || !this.NeedsCallSignature(node, item, scope))
        {
            return false;
        }

        this.RecordPart(node, PartKind.Reference);
        return true;
    }

    // Independent argument evidence is prepared once for named and constraint-based calls. False when a part failed: the call then reports
    // only the checks SPEC 10.1 makes before inference, which read no argument's Type (AnyArgumentsMatch; DECISIONS BU-79's G455
    // amendment).
    private bool PrepareCallArguments(InvocationKoto call, BindingScope scope, FunctionGroup group = default, bool callableContext = false)
    {
        var valid = true;
        for (var i = 0; i < PartCount(call); i++)
        {
            valid &= this.PrepareArgument(PartAt(call, i), scope, group, callableContext);
        }

        return valid;
    }

    // SPEC 6.5.2, 10.5.1 (G812 ruling 123): prepares the payloads of each contextual Case awaiting its call that a value call on the
    // split meets in `part` (the part, a literal's parts (LiteralPart), a join's results, a Case's payloads), as a call's arguments
    // are prepared (PrepareCallArguments), before the call's search, so that no run of it binds. A Case whose payload fails is left
    // there: it rests on that payload's record.
    private void PrepareWaitingCases(Koto part, BindingScope scope)
    {
        var node = PartCore(KotoHelper.UnwrapParentheses(part));
        if (NeedsEnumContext(node))
        {
            if (node is InvocationKoto call && this.PrepareCallArguments(call, scope, callableContext: true))
            {
                for (var i = 0; i < PartCount(call); i++)
                {
                    this.PrepareWaitingCases(PartAt(call, i), scope);
                }
            }

            return;
        }

        if (LiteralPartCount(node) is var count and >= 0)
        {
            for (var i = 0; i < count; i++)
            {
                this.PrepareWaitingCases(LiteralPart(node, i, out _), scope);
            }
        }
        else if (this.KindOf(node) == PartKind.Join && ControlFlowExpression(node) is { } join)
        {
            var start = this.positionParts.Count;
            this.AddResults(join);
            for (var i = start; i < this.positionParts.Count; i++)
            {
                this.PrepareWaitingCases(this.positionParts[i], scope);
            }

            this.ClosePosition(start);
        }
    }

    // SPEC 10.5.1: prepares an argument part once per pass, by its kind. An anonymous function waits for a candidate's signature; an
    // Aggregate or Join prepares its parts; a Literal is fitted after selection, unless the parser kept it as a recovery, which fails here
    // so that the call rests on its Error; every other part is bound under the argument probe, where a nested call that only an
    // expectation could type waits, also as a result source of a control-flow part, which then waits with it, control flow is
    // classified by its bound tree (ClassifiedByCall), and a function reference that needs S waits for the selected candidate's (10.5.3).
    private bool PrepareArgument(Koto part, BindingScope scope, FunctionGroup group, bool callableContext)
    {
        if (this.RecordsWaitingForm(part))
        {
            // A contextual Case's payloads are prepared at its record; a failed payload is its own record, not the Case's (the Case stays
            // recorded and unbound, so a slot only it reaches is still the call's inference boundary, U1.6h-5).
            _ = ClassifyPart(part) == PartKind.Case && this.PreparePayloads(part, scope);
            return true;
        }

        var kind = ClassifyPart(part);

        // Prepared once per pass, by its probe (DECISIONS BU-2): a Join, on which the call rests when it failed, a Literal control flow
        // (ClassifiedByCall), and a Call the probe deferred, bound again only by a completion that binds it (its call's or a join's, at a
        // Type or alone); none is probed again.
        var recorded = this.KindOf(part);
        if (recorded is PartKind.Join or PartKind.Call || this.LiteralFlow(part) is not null)
        {
            return recorded == PartKind.Call || !this.PartFailed(part);
        }

        if (kind == PartKind.Aggregate)
        {
            return this.PrepareComposite(part, scope);
        }

        if ((this.KindOf(part) == PartKind.Literal && part.CodeContext.RecoveryCause(part) is null) ||
            this.BindIndependentArgument(part, scope) is not null || this.IsCheckedCall(part) || this.KindOf(part) is PartKind.Aggregate or PartKind.Join ||
            this.LiteralFlow(part) is not null)
        {
            return true;
        }

        if (KotoHelper.UnwrapParentheses(part) is not { } argument || HirTables.State(argument) != BindingState.Resolved || HirTables.Symbol(argument) is not { Kind: BindingSymbolKind.Function } item)
        {
            return false;
        }

        // SPEC 10.5: a single closed declaration supplies its own Item Type as generic argument evidence. A generic Callable contract
        // checks that Type without erasing it to a common Function handle.
        if ((callableContext || this.TakesCallableContext(group)) && this.NeedsCallSignature(part, item, scope))
        {
            this.RecordPart(part, PartKind.Reference); // SPEC 10.5.3: it needs S, so it stays unbound until its call completes it.
            return true;
        }

        return this.BindFunctionItem(part, item, scope) is not null;
    }

    // P1's record of a form that waits for its call's Type (SPEC 10.5.1, 6.5.2): an anonymous function waits for a candidate's signature,
    // and a contextual Case resolves only in its expected enum. Every named call's argument and every Case payload, a settled one too
    // (SolveConstruction), passes through it on every pass, so their contribution reads their kind (F1); false for any other form.
    private bool RecordsWaitingForm(Koto part)
    {
        var kind = ClassifyPart(part);
        if (kind is not (PartKind.Function or PartKind.Case))
        {
            return false;
        }

        this.RecordPart(part, kind);
        return true;
    }

    // SPEC 10.5.1, 6.5.2 (PLAN G924 AF-3b; design-casepath 2.3, B5): a contextual Case's payload arguments, prepared where its part is
    // recorded, once per pass, with no expectation and outside any trial, as a named call's arguments are (PrepareCallArguments), so its
    // check against an expected Type reads prepared parts only (FitConstructionAt); false when one failed (its own record; the Case is
    // no failed part).
    private bool PreparePayloads(Koto part, BindingScope scope)
    {
        if (KotoHelper.UnwrapParentheses(part) is not InvocationKoto { Method: SyntaxFormKoto { Akind: KotoKind.InferredCase } } construction)
        {
            return true;
        }

        var valid = true;
        for (var i = 0; i < PartCount(construction); i++)
        {
            valid &= this.PrepareArgument(PartAt(construction, i), scope, default, callableContext: true);
        }

        return valid;
    }

    // SPEC 10.5: first obtain independent evidence. Only an inner call that would need a result expectation waits; failures of
    // its own inputs or declarations are still diagnosed here. Parentheses preserve the same boundary.
    private BoundType? BindIndependentArgument(Koto argument, BindingScope scope)
    {
        var previous = this.argumentProbe;
        this.argumentProbe = KotoHelper.UnwrapParentheses(argument);
        try
        {
            return this.BindNode(argument, scope);
        }
        finally
        {
            this.argumentProbe = previous;
        }
    }

    // SPEC 13.3.4: an arithmetic operand is typed independently as an argument is, but by its operator's own rule: a nested call
    // waits only when it is ambiguous or no default fixes its slots (SolveSelected), never because a default would; an anonymous
    // function or a contextual Case is recorded as an argument's is (P1), and awaits its operator while it stays unbound.
    private BoundType? BindIndependentOperand(Koto operand, BindingScope scope)
    {
        if (ClassifyPart(operand) is var kind && kind is PartKind.Function or PartKind.Case)
        {
            this.RecordPart(operand, kind);
            _ = kind == PartKind.Case && this.PreparePayloads(operand, scope); // As at an argument (P1): its check reads prepared payloads.
        }

        var previous = this.nestedOperandProbe;
        this.nestedOperandProbe = KotoHelper.UnwrapParentheses(operand) as InvocationKoto;
        try
        {
            return this.BindNode(operand, scope);
        }
        finally
        {
            this.nestedOperandProbe = previous;
        }
    }

    // SPEC 10.5.1, 14.9.2 step 3 (R7-M221): at a classified position (AtClassifiedPosition), or as an operator's operand, and without
    // an expectation, a nested call or construction waits for its outer call, its join's step 3 or its operator; `defaults` is whether it
    // has a Type by its own literals' defaults (TypedByDefaults).
    private bool DeferNestedCall(Koto call, BoundType? expected, bool defaults)
    {
        if (expected is not null || !(this.AtClassifiedPosition(call) || ReferenceEquals(this.nestedOperandProbe, call)))
        {
            return false;
        }

        if (this.argumentProbe is { } probe && this.UnderArgumentProbe(call))
        {
            this.RecordPart(probe, PartKind.Join); // SPEC 14.9.2: its join waits with it (the call's own record follows where it is the probe).
        }

        ref var record = ref this.RecordPart(call, PartKind.Call);
        record = record with { Relation = record.Relation | (defaults ? CallRelation.Defaults : CallRelation.None) };
        return true;
    }

    // SPEC 10.5.1, 10.2.1, 10.8: the selected candidate of a call whose slot no evidence binds or that holds a waiting part, or of a
    // nested call with another applicable candidate. At a classified position (AtClassifiedPosition) the nested call waits when another
    // candidate is applicable or its result holds a slot that neither evidence nor a waiting callable fixes (ResultHoldsUnsolved); a
    // candidate that left a checked
    // part unqueried there reaches it unranked (ClassifySelection's DeferredCandidate) and waits so. Otherwise the parts' own Types
    // apply to the selected candidate step by step (OwnTypeSteps), its checks running once more after each; a failure reports that
    // candidate, never another (its Constraints are the selected call's obligation, CheckDefaulted), and a slot still unbound is the
    // inference boundary, a failed argument part included (rule W). False when the call is complete: waiting or failed.
    private bool SolveSelected(ref CallEvaluation evaluation, int winner, BoundType? declaringType)
    {
        if (evaluation.Applicable <= 1 && evaluation.Evaluated[winner] is { Unsolved: false, State: not CandidateApplicability.Waiting })
        {
            return true;
        }

        var call = evaluation.Call;
        var selected = (FunctionKoto)evaluation.Evaluated[winner].Symbol!.Declaration;
        var solution = this.Solution(evaluation, winner, selected, declaringType);
        var classified = evaluation.Expected is null && this.AtClassifiedPosition(call);
        if (classified && (evaluation.Applicable > 1 || solution.ResultHoldsUnsolved()))
        {
            this.DeferNestedCall(call, evaluation.Expected, evaluation.Applicable <= 1 && solution.DefaultsFixResult());
            Complete(call, null);
            return false;
        }

        if (!evaluation.Evaluated[winner].Unsolved)
        {
            return true;
        }

        var operations = evaluation.OperationsOf(winner);
        foreach (var row in OwnTypeSteps)
        {
            if (solution.DefaultArguments(row, out var applied) is { } misfit)
            {
                this.CompleteDependent(call, misfit); // SPEC 12.3: the literal's own record, on which the call rests.
                return false;
            }

            if (applied && !this.CheckDefaulted(ref evaluation, winner, solution, operations))
            {
                return false;
            }

            if (!evaluation.Evaluated[winner].Unsolved)
            {
                return true;
            }
        }

        if (this.DeferNestedCall(call, evaluation.Expected, defaults: false))
        {
            Complete(call, null);
        }
        else
        {
            // SPEC 10.8, 10.6: the selected candidate's unsolved slot is the inference boundary; the checks that need it are derived.
            this.FailUnboundSlots(in solution, operations, evaluation.Evaluated[winner].CallableRead, evaluation.Evaluated[winner].RequiredRead);
        }

        return false;
    }

    // SPEC 10.2.1: the selected candidate's checks run once more with its Literal parts' defaults; a failure is its own record, an Error
    // rests on its cause (RestSelection), and it never reselects.
    private bool CheckDefaulted(ref CallEvaluation evaluation, int winner, SlotSolution solution, Span<BoundArgumentOperation> operations)
    {
        var trial = evaluation.Evaluated[winner]; // A local copy: the row takes back only State and Unsolved.
        this.failedCause = null; // The channel is clear before the re-run's proof, so a cause it holds after it is that proof's (ICheckCause).
        this.TryCandidate(solution, evaluation.Expected, operations, ref trial);
        var state = AsSelected(trial.State, trial.ConstraintFailure, evaluation.Evaluated[winner].State);
        if (state is CandidateApplicability.Applicable or CandidateApplicability.Waiting)
        {
            (evaluation.Evaluated[winner].State, evaluation.Evaluated[winner].Unsolved) = (state, trial.Unsolved);
            return true;
        }

        if (state == CandidateApplicability.Error)
        {
            this.MarkWaitingHeaders(evaluation.Call); // As a failed selection (FailWaitingSelection); the record is the cause's.
            this.RestSelection(evaluation.Call, this.SelectionCause(evaluation));
            return false;
        }

        if (state == CandidateApplicability.Pending && this.EarlyInferredBody)
        {
            this.MarkWaitingHeaders(evaluation.Call);
            this.Record(evaluation.Call, BindingFailure.Unsupported, []); // The closed gate's located limit, final (EarlyInferredBody).
            return false;
        }

        // A Pending outcome records no candidate (R7-M62: its record shows none).
        var pending = state == CandidateApplicability.Pending;
        if (!pending)
        {
            this.CandidateFacts(solution.Function, trial.ConstraintFailure);
        }

        this.FailWaitingSelection(evaluation.Call, pending ? BindingFailure.UnprovenConstraint : BindingFailure.NoApplicableCandidate);
        return false;
    }

    // The independent Type of a written range boundary: Start or End when omitted, the read Type of a typed one, or null for a
    // literal-only one.
    private BoundType? IndependentRangeBoundary(Koto? boundary, BoundType omitted)
    {
        if (boundary is null)
        {
            return omitted;
        }

        var syntax = KotoHelper.UnwrapParentheses(boundary);
        return IsLiteralOnlyPosition(syntax) || HirTables.TypeOf(syntax) is not { } actual ? null : this.ReadTypeReferent(actual, syntax) ?? actual;
    }

    // A literal-only boundary beside a typed one: that boundary's integer Type, or its T for FromEnd<T>, else i32 (SPEC 4.6.2).
    private BoundType OtherBoundaryType(Koto boundary, BoundType? other)
        => this.RangeTyping(boundary, other) ?? this.RangeTyping(boundary, BoundType.I32)!;

    // SPEC 4.6.2 rule 2: a literal-only boundary beside one with an established integer Type takes that Type, or its T for FromEnd<T>;
    // null when the other boundary has none.
    private BoundType? RangeTyping(Koto boundary, BoundType? other)
    {
        if ((other is { IsInteger: true } ? other : this.FromEndOffsetType(other)) is not { } integer)
        {
            return null;
        }

        return KotoHelper.UnwrapParentheses(boundary) is FromEndIndexKoto ? this.FromEndType(integer) : integer;
    }

    // SPEC 10.5.1, 4.6.2, 12.3.1, 12.4.3 (PLAN G924 rule A): an Aggregate's parts: each part of a Tuple, array or Dictionary literal
    // (LiteralPart) is prepared as an argument at its position (a function reference among them waits when it needs S; at a slot that
    // takes the literal whole an anonymous function there is a hole, WholeEvidence, SPEC 10.8), the payloads of a contextual Case
    // likewise, and the written boundaries of a mixed range too, each checked against its S or E (a nested call there waits for its
    // call).
    private bool PrepareComposite(Koto part, BindingScope scope)
    {
        var source = KotoHelper.UnwrapParentheses(part);
        if (source is RangeKoto range && IsMixedRange(range))
        {
            return (range.Start is null || IsUnfittedLiteral(range.Start) || this.PrepareArgument(range.Start, scope, default, callableContext: false)) &
                (range.End is null || IsUnfittedLiteral(range.End) || this.PrepareArgument(range.End, scope, default, callableContext: false));
        }

        var count = LiteralPartCount(source);
        if (count < 0)
        {
            throw new InvalidOperationException("A composite part is a Tuple, array or Dictionary literal or a mixed range (InternalInvariant).");
        }

        var valid = true;
        if (source is ArrayLiteralKoto { FillLength: { } length } fill)
        {
            var bound = this.BindLength(length, scope);
            HirTables.WriteFillCount(fill, bound);
            valid = bound is not null;
        }

        for (var i = 0; i < count; i++)
        {
            valid &= this.PrepareArgument(LiteralPart(source, i, out _), scope, default, callableContext: true);
        }

        return valid;
    }

    // A part's kind as the pass recorded it where its syntax does not give it, the default a Literal part takes for the selected
    // candidate (SPEC 10.2.1), and its relation to its call (CallRelation).
    private readonly record struct KindRecord(PartKind Kind, BoundType? Default, CallRelation Relation);

    // A row of the orders in which waiting parts take their own Types: the parts of a kind, of the nested calls only those typed by the
    // defaults of the literals inside them where `Defaults` (TakesOwnType).
    private readonly record struct OwnTypeRow(PartKind Kind, bool Defaults = false);
}
