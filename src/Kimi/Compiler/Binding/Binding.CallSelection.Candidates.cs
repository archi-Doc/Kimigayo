// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 10.2-10.8: evaluates one named-call candidate from prepared argument slots, expected result and Constraints.
// Writes its applicability and inference facts into its row (EvaluatedCandidate). The candidate scope restores saved inference state on every exit;
// lookup, ranking and final call publication remain with their existing owners.
public sealed partial class Binding
{
    // A candidate's environment judgments (DECISIONS BU-86) and slot bindings are its own frame's (SlotFrame.EnvironmentJudgment,
    // Bindings), so a nested call bound while it is evaluated keeps its own. The trial writes its verdict and facts into `row`, whose
    // ArgumentMap its caller wrote: State, DefaultsUsed, Unsolved (the required structural slots that no evidence binds, SPEC 10.8: an
    // Applicable or Waiting candidate with such slots stays rankable, and its selection is the inference-boundary record,
    // FailUnboundSlots), ClosureReceiver, IndependentRejection, ConstraintFailure, PremiseUnknown, OriginsAlone and Acquisition, each on
    // every path. It runs under the solution's requirement reference (SPEC 8.6.4) and restores the enclosing reference and acquisition.
    // SPEC 7.4.4, 10.1 (DECISIONS R7-M441): a trial runs 10.1 steps 3 and 4 over its mapped arguments before it acts on a refusal by
    // step 2 or by an argument's failed match, since the call's contract reads its evidence before candidates are filtered. The first
    // refusal is the verdict whatever return ends the trial, and its facts are the candidate's (FirstRefusal): nothing a later step
    // writes is one. So a refused candidate's frame holds every mapped argument's evidence and the expected result's fill.
    private void TryCandidate(SlotSolution solution, BoundType? expected, Span<BoundArgumentOperation> operations, ref EvaluatedCandidate row)
    {
        if (this.MeasureCallInference)
        {
            this.inferenceCandidateChecks++;
        }

        var savedAcquisition = this.acquisitionFailure;
        this.acquisitionFailure = null;
        var unformedMark = this.unformedWrites;
        var enclosing = this.OpenTrial(); // A candidate trial is a frame (design-r2 Amendment 5; r2-6).
        var wholesMark = this.wholes.Count;
        var ownTypesMark = this.ownTypes.Count;
        FirstRefusal? refused = null;
        try
        {
            var state = this.TryCandidateCore(ref solution, expected, operations, ref row, ref refused);
            if (refused is { } first)
            {
                state = CandidateApplicability.Inapplicable;
                (row, this.refusedOnSplit, this.failedCause, this.trialPending) = (first.Row, first.OnSplit, first.Cause, null);
                first.Operations.AsSpan(0, operations.Length).CopyTo(operations);
                this.consulted.RemoveRange(first.Consulted, this.consulted.Count - first.Consulted);
            }

            // Only a candidate whose other inputs, result and Constraints fit can explain the absent spelling (LastAcquisition).
            row.Acquisition = state == CandidateApplicability.Applicable ? this.acquisitionFailure : null;
            if (state is CandidateApplicability.Applicable or CandidateApplicability.Waiting && this.acquisitionFailure is not null)
            {
                state = CandidateApplicability.Inapplicable;
            }

            // Rule W at the candidate's own verdict (DECISIONS BU-79; SPEC 23.1.2; PLAN G206): a parameter or result Type that failed to
            // bind is a wildcard in every fit, so only a candidate that would apply rests on it (IncompleteSignature) instead. The same
            // verdict over an unformed split (BU-240, PLAN G886; SPEC 10.1's unproven candidate): a trial that formed a Type no binding
            // represents rests on it (Pending, UnformedSplit) only where every check reading no unformed Type passed; an inapplicable
            // candidate is judged without it, its writes dropped. A proof's Error without one stays (InvalidDeclarationContext).
            // SPEC 15.6.1, 10.1 (P7-F14 2): the same verdict, judged first, over a trial whose places differ only in Origins (Pending,
            // OriginsAlone); it never sets the unformed count.
            row.OriginsAlone = solution.OriginsAlone && state is not (CandidateApplicability.Inapplicable or CandidateApplicability.Error);
            if (row.OriginsAlone)
            {
                this.trialPending = new(PendingJudgmentKind.OriginsAlone, solution.Function) { Epoch = this.frameEpoch };
                row.PremiseUnknown = false;
                row.State = CandidateApplicability.Pending;
                return;
            }

            if (this.UnformedSince(unformedMark) && state is not (CandidateApplicability.Inapplicable or CandidateApplicability.Error))
            {
                this.trialPending = new(PendingJudgmentKind.UnformedSplit, solution.Function) { Epoch = this.frameEpoch };
                row.PremiseUnknown = false;
                row.State = CandidateApplicability.Pending;
                return;
            }

            this.unformedWrites = unformedMark;
            row.State = state is CandidateApplicability.Applicable or CandidateApplicability.Waiting && IncompleteSignature(solution.Function) is not null
                ? CandidateApplicability.Pending : state;
        }
        finally
        {
            if (refused is { } held)
            {
                this.argumentOperationScratch.Return(held.Operations, clearArray: true);
            }

            this.wholes.RemoveRange(wholesMark, this.wholes.Count - wholesMark);
            this.ownTypes.RemoveRange(ownTypesMark, this.ownTypes.Count - ownTypesMark);
            this.CloseTrial(enclosing);
            this.acquisitionFailure = savedAcquisition;
        }
    }

    // SPEC 10.1: holds the trial's first refusal with the facts as they stand (FirstRefusal); a later one adds nothing.
    private void Refuse(ref FirstRefusal? refused, in EvaluatedCandidate row, ReadOnlySpan<BoundArgumentOperation> operations)
    {
        if (refused is null)
        {
            var kept = this.argumentOperationScratch.Rent(operations.Length);
            operations.CopyTo(kept);
            refused = new(row, kept, this.refusedOnSplit, this.failedCause, this.consulted.Count);
        }
    }

    // DECISIONS BU-86: a Pending return that a known signature's environment result decided publishes that judgment as the trial's.
    private CandidateApplicability PendingOnEnvironment(PendingJudgment? environment)
    {
        this.trialPending = environment is { } judgment ? judgment with { Epoch = this.frameEpoch } : null;
        return CandidateApplicability.Pending;
    }

    // DECISIONS BU-86: with every piece of evidence in, the environment judgment that decides: that of the first slot, in slot order, that
    // an environment result left without evidence (Infer, in the candidate's frame) and no other evidence binds (SPEC 10.8; never argument
    // order). A bound slot's part is no inference part, and the Callable proof or the conversion judges it (SPEC 10.8, 8.10).
    private PendingJudgment? EnvironmentJudgment(FunctionKoto function, SlotFrame frame, in SlotSet unsolved)
    {
        for (var g = 0; g < CallSlotCount(function); g++)
        {
            if (frame.EnvironmentJudgment(g) is { } judgment && unsolved.Contains(g))
            {
                return judgment;
            }
        }

        return null;
    }

    // SPEC 10.8 ("collected together"; traversal order never chooses; every exact source of a binder (IsExactSource), an application
    // of a bare slot or a closed leaf Type included, fixes it before the expected result fills): an input whose pattern holds an
    // application of a binder no source has fixed waits. A waiting input that no longer holds one is inferred; when none can be, every waiting input not yet a source is
    // inferred once as one (its exact sources fix its own binders; a structured application of a binder still unfixed supplies
    // nothing), and those it formed are inferred again. Called before the expected result, after it (for a binder only the
    // expected result fixes) and after the late pass (for one only a Literal's default fixes); one still open keeps its open parts
    // unbound. An input whose own pattern forms no Type is judged by UnformedPart instead.
    private bool SettleWaiting(ref SlotSolution solution, ref SlotSet waiting, ref SlotSet sourced)
    {
        var call = solution.Call;
        var function = solution.Function;
        var owner = CallSlotOwner(function);
        while (!waiting.IsEmpty)
        {
            var settled = false;
            for (var i = 0; i < PartCount(call); i++)
            {
                if (waiting.Contains(i) && !this.HasOpenApplication(this.ParameterOf(solution.Signature, solution.Mapping[i])!, owner, solution.Frame))
                {
                    waiting.Remove(i); // Before its match, so a refused trial settles the others (TryCandidateCore).
                    if (!this.InferWaiting(ref solution, i))
                    {
                        return false;
                    }

                    settled = true;
                }
            }

            if (settled)
            {
                continue;
            }

            var bound = SourcedSlots(solution.Frame);
            for (var i = 0; i < PartCount(call); i++)
            {
                if (waiting.Contains(i) && !sourced.Contains(i))
                {
                    sourced.Add(i);
                    if (!this.InferWaiting(ref solution, i))
                    {
                        return false;
                    }
                }
            }

            if (SourcedSlots(solution.Frame) == bound)
            {
                return true;
            }
        }

        return true;
    }

    // SPEC 10.8: infers waiting input i; false when it fails, unless it failed through its own pattern's formation (UnformedPart).
    private bool InferWaiting(ref SlotSolution solution, int i)
    {
        var type = this.ParameterOf(solution.Signature, solution.Mapping[i])!;
        var part = PartAt(solution.Call, i);
        var start = this.EvidenceMark;
        return (solution.Pattern(type) is { } evidencePattern ? solution.InferArgument(evidencePattern, part, late: false) : BoundTypeOf(part) is null) ||
            this.UnformedPart(ref solution, type, i, this.RestsUnformed(type, start)) == true;
    }

    // DECISIONS BU-240 with rule W (BU-79; G812 ruling 88, design revision 1): argument i's check failed; whether it failed through its own
    // pattern's formation, `formsNone` (RestsUnformed of that part's evidence match, which forms only the part's own pattern: its
    // adaptation pattern, application, direct target; or FormsNone around its `solution.Type` in the pass loop). Null where its
    // pattern formed, or where a place that formed refused it: the part's own failure. A Literal is judged at its target
    // (FitsLiteralShape, SPEC 10.2.1): false, the part's own failure, or unknown. A typed part at a closed leaf that disagrees with
    // its binder's evidence fails (IsSource, the owner's
    // O-338 (a); F's O1 (a)), and so does one that no case of the split layer adapts (FitsOpenLayer; the owner's O-366 (a)). Any other
    // part is unknown, a wildcard in every later check as a parameter Type that failed to bind is (SPEC 10.1's Unknown applicability),
    // and the trial goes on.
    private bool? UnformedPart(ref SlotSolution solution, BoundType type, int i, bool formsNone)
    {
        if (!formsNone)
        {
            return null;
        }

        var part = PartAt(solution.Call, i);
        if (this.KindOf(part) == PartKind.Literal
            ? this.PartDefault(part) is { } shape && !solution.FitsLiteralShape(type, shape, part.Node!, out _)
            : this.TypedPartFails(ref solution, type, part))
        {
            return false;
        }

        solution.Unknown.Add(i);
        return true;
    }

    // DECISIONS BU-240 (the part predicate's one spelling): whether a pattern formed since `mark` formed no Type or kept an unrepresented slot;
    // a closed Type forms under no binding, while a call's Type also reads every pair's outer slot (CallType), so only a pattern with
    // an abstract part counts.
    private bool FormsNone(BoundType pattern, int mark) => pattern.HasAbstractPart && this.UnformedSince(mark);

    // Ends a part's evidence match that failed since `start`: whether the part rests on a place that formed no Type (RestsSince). One that
    // a place refused in every case (AtPlace) is not refused only through the split (refusedOnSplit), whatever its sources compared.
    private bool RestsUnformed(BoundType pattern, (int Writes, int Refused, int OnSplit) start)
    {
        this.refusedOnSplit &= this.refusedPlaces == start.Refused;
        return pattern.HasAbstractPart && this.RestsSince(start);
    }

    // SPEC 10.8, 10.2: whether a typed part whose pattern forms no Type fails case-independently: at a closed leaf by IsSource
    // (LeafDisagrees), or where no case of the split layer adapts it (FitsOpenLayer); otherwise it rests on the split.
    private bool TypedPartFails(ref SlotSolution solution, BoundType type, in ArgumentPart part)
        => this.LeafDisagrees(ref solution, type, part) || !this.FitsOpenLayer(ref solution, type, part);

    // SPEC 8.3.2 Conjunction, 8.3.3 Limits, 23.1.2 (OE-419): a typed part at a parameter that holds a pending projection, which the
    // passes leave without a walk (ParameterOf: a wildcard), is walked once where the body reads the frame's formation of that
    // parameter with a rested part (BodyForm, C2's one re-forming), as the part adapts to it (AdaptsAtLayer's form): a part that misfits
    // on its own (FitProof Refuted) fails case-independently, so the candidate is not applicable; a held one stays a wildcard, which the
    // selected call rests on (CompleteSelected). The formation writes no unformed mark.
    private bool RestedPartFails(ref SlotSolution solution, BoundType parameter, in ArgumentPart part)
    {
        if (!this.formingBody.IsBody || BoundTypeOf(part) is not { } actual || !this.HoldsPendingProjection(parameter))
        {
            return false;
        }

        var mark = this.unformedWrites;
        var formed = solution.FrameType(parameter) is { } frameType ? this.BodyForm(frameType, this.ConstraintScope(part.Location)) : null;
        this.unformedWrites = mark;
        return formed is { ContainsRested: true } &&
            this.AdaptInput(part, FixedPattern.Open(formed), actual, solution.Scope, null, solution.DeclaringType, out var adapted, out _, out _, deferAcquisition: true) &&
            !this.FitsStructuralPartAt(adapted, formed, part.Location, out var failure, out _) && FitProof(false, failure) == ConstraintProof.Refuted;
    }

    // SPEC 7.7.4, 10.5 (C-359 C1): whether a Function Item part whose own signature forms no Type (DECISIONS BU-240) fits no case of its
    // split at the Function Type the frame completes (ErasureSignatureFits); one that some case fits, or whose parameter is still open,
    // rests on the split. Read once every part's evidence is in (TryCandidateCore), so the argument order decides nothing.
    private bool UnformedItemFails(ref SlotSolution solution, BoundType type, in ArgumentPart part)
    {
        if (BoundTypeOf(part) is not { Kind: BoundTypeKind.FunctionItem } item)
        {
            return false;
        }

        var mark = this.unformedWrites;
        _ = this.FunctionItemSignature(item);
        var unformed = this.UnformedSince(mark);
        this.unformedWrites = mark;
        if (!unformed || solution.Type(type) is not { Kind: BoundTypeKind.Function } required)
        {
            return false;
        }

        return !this.ErasureSignatureFits(item, required, part.Location); // SPEC 15.6.1: before selection, the structural part alone.
    }

    // SPEC 10.2, 10.8 (O3; the owner's O-366 (a)): whether a typed part fits its parameter with the split layer open: the common
    // adaptation itself (AdaptInput) judges the layer case by case, as it judges a pair layer. A part that no case adapts fails
    // case-independently; one that some case adapts, or whose Type keeps an unbound slot, rests on the split.
    // - A binder that sources gave evidence (an own slot with selector evidence): an exact source is LeafDisagrees'; a structured
    //   application's layer over the target the frame completes is judged in each case of the callee's admitted set (a typed bool
    //   at `s/Option<Box>`).
    // - A binder fixed before any evidence, whose parameter forms no Type: explicit Type arguments (a Tag at the closed leaf `s/Box`,
    //   C-359 C1) or the receiver's container binder (`x.g(g)` over `S<U>`, E1). The part is judged at the Type its parameter forms
    //   in each combination of split cases (RestsOnSplitCases over its member pattern and the frame, as SlotSolution.Pattern and
    //   the substitution form it), whichever binding that formation meets.
    private bool FitsOpenLayer(ref SlotSolution solution, BoundType type, in ArgumentPart part)
    {
        if (BoundTypeOf(part) is not { } actual)
        {
            return true;
        }

        var frame = solution.Frame;
        var pattern = solution.Pattern(type);
        if (pattern is { Kind: BoundTypeKind.SemanticsApplication, Symbol: { WholeType: { } whole } pair, Components: [var open] } &&
            FrameSlot(solution.SlotOwner, pair) is >= 0 and var slot && slot < frame.Types.Length && frame.Selectors[slot] is not null)
        {
            if (IsExactSource(pattern, solution.SlotOwner, frame) || solution.FrameType(open) is not { } target)
            {
                return true;
            }

            var admitted = this.AdmittedSemantics(whole, this.ConstraintScope(solution.Function));
            foreach (var mode in SemanticsOrder)
            {
                if ((admitted & mode.ToMask()) != 0 && this.AdaptsAtLayer(part, actual, this.Form(mode, target, null), solution.Scope, solution.DeclaringType))
                {
                    return true;
                }
            }

            return false;
        }

        return pattern is not null and not { Kind: BoundTypeKind.SemanticsApplication } || this.RestsOnSplitCases(
            this.unformedWrites,
            (type, solution.SlotOwner, frame, solution.Scope, solution.Self, solution.DeclaringType, part, actual),
            static (binding, check) =>
                binding.Substitute(
                    binding.ContractType(binding.CallMemberPattern(check.type, check.DeclaringType), check.Scope, check.Self, normalize: false),
                    SubstitutionOf(check.SlotOwner, check.DeclaringType, check.frame.Types, check.frame.Lengths)) is { } formed &&
                !binding.AdaptsAtLayer(check.part, check.actual, formed, check.Scope, check.DeclaringType));
    }

    // SPEC 10.2: whether a typed part adapts at one case's layer of its application and fits it (FitsOpenLayer); none where the layer
    // forms no Type.
    private bool AdaptsAtLayer(in ArgumentPart part, BoundType actual, BoundType? layer, BindingScope scope, BoundType? declaringType)
        => layer is not null && this.AdaptInput(part, FixedPattern.Open(layer), actual, scope, null, declaringType, out var adapted, out _, out _, deferAcquisition: true) &&
            this.FitsStructuralPartAt(adapted, layer, part.Location);

    // SPEC 10.8 (the owner's O-338 (a)), 8.1.2: whether a typed part at an application over a closed leaf (IsExactSource) disagrees with
    // the evidence its binder's sources gave (IsSource): a Language verdict that reads no unformed Type. A binder fixed before any
    // evidence (explicit Type arguments) compares nothing.
    private bool LeafDisagrees(ref SlotSolution solution, BoundType type, in ArgumentPart part)
    {
        if (BoundTypeOf(part) is not { } actual ||
            solution.Pattern(type) is not { Kind: BoundTypeKind.SemanticsApplication, Symbol: { } selector, Components: [var target] } member)
        {
            return false;
        }

        var owner = solution.SlotOwner;
        var frame = solution.Frame;
        return IsEvidencedSource(member, owner, frame) && !this.IsSource(frame, FrameSlot(owner, selector), actual, target);
    }

    // SPEC 10.8 Solving ("collected together": every source before the expected result fills; G812 ruling 147): the waiting inputs
    // (SettleWaiting) and the wholes recorded since `wholes` (BindWholes) settle each other. A whole's meet can fix a pair binder whose
    // application a waiting input holds (a Tuple literal at an occurrence of the original `s/T`), and an input inferred only then can
    // record a whole. So they alternate until a round's wholes fix no slot. The measure is SourcedSlots, the slots with a Type or a
    // selector: neither pass ever unbinds one within a candidate's trial, so the count never decreases, a round that raises it continues
    // and one that does not ends the settle, so the rounds are at most the call's slots. False when the candidate is inapplicable.
    private bool SettleSources(ref SlotSolution solution, ref SlotSet waiting, ref SlotSet sourced, int wholes, bool late)
    {
        while (true)
        {
            if (!this.SettleWaiting(ref solution, ref waiting, ref sourced))
            {
                return false;
            }

            var bound = SourcedSlots(solution.Frame);
            if (!solution.BindWholes(wholes, late))
            {
                return false;
            }

            if (waiting.IsEmpty || SourcedSlots(solution.Frame) == bound)
            {
                return true;
            }
        }
    }

    // SPEC 10.1 step 4, 15.6.1: the expected result fills a candidate's still-unbound slots by its structure, and its Origins are
    // matched and collected; its Origin relations to the completed result are judged at the destination. Returns whether the
    // structure fits; true without an expected result (SPEC 10.8: the slot-free structure of a result that keeps an unsolved slot is
    // still checked). The slots it fills are published in `filled`, the trial's scratch (SlotSolution.Filled; SPEC 10.5.1).
    private bool InferExpectedResult(ref SlotSolution solution, BoundType? expected, ref SlotSet filled)
    {
        var function = solution.Function;
        var declaringType = solution.DeclaringType;
        if (expected is null || this.ResultPattern(function) is not { } returnPattern)
        {
            return true;
        }

        // Result expectations use the selected receiver's container Origins, just like inputs.
        // An abstract container binder must not become a rigid call-site lifetime constraint.
        var self = solution.Self;
        returnPattern = this.CallMemberPattern(self is null ? returnPattern : this.ContractType(returnPattern, solution.Scope, self, normalize: false), declaringType);

        // SPEC 10.8 (two phases): a structured application in the result is formed after the result's own exact sources, so a pattern
        // that held an open application is inferred again while a pass fixed something, whatever the order its parts are written in.
        // SPEC 10.1 step 4, 10.8 ("only when no evidence binds it"), 10.2.2 item 2 ("never changes an established Type"), R7-M442: a
        // binder an input sourced is no source of the expected result: its layers are formed before the walk (FormedApplication), so the
        // walk compares (IsSource) only the binders the result itself fills. The expected result is read at the raw pattern
        // (ExpectedResultRead, CollectExpectedResult: the call contract's reading). Null where a layer forms no Type (BU-240): it fails.
        var resultExpected = this.ExpectedResultRead(solution, returnPattern, expected);
        var binder = solution.Solve;
        var read = this.FormedApplication(returnPattern, binder.SlotOwner, solution.Frame);
        for (var g = 0; g < CallSlotCount(function); g++)
        {
            if (solution.Types[g] is null)
            {
                filled.Add(g);
            }
        }

        bool structure;
        bool open;
        int sourced;
        do
        {
            open = read is not null && this.HasOpenApplication(read, binder.SlotOwner, solution.Frame);
            sourced = SourcedSlots(solution.Frame);
            structure = read is not null && this.Infer(read, resultExpected, binder, solution.Frame, true, true);
        }
        while (structure && open && SourcedSlots(solution.Frame) != sourced);

        for (var g = 0; g < CallSlotCount(function); g++)
        {
            if (solution.Types[g] is not { } given)
            {
                filled.Remove(g);
            }
            else if (filled.Contains(g))
            {
                solution.Frame.SetExpectedType(g, given);
            }
        }

        solution.Filled = filled;

        this.CollectExpectedResult(ref solution, returnPattern, resultExpected, solution.Origins, solution.Inputs, solution.Frame.Node);
        return structure;
    }

    // SPEC 10.8, 10.8.1: the declared result a call's expected result is matched with: a construction's is its owner Type over the owner's
    // slots, the same for every constructor. Read by the trial's fill (InferExpectedResult), the call contract (SPEC 7.4.4) and OwnerResultAt.
    private BoundType? ResultPattern(FunctionKoto function)
        => function.IsConstructor ? this.SelfType(HirTables.Symbol(CallSlotOwner(function))!) : HirTables.Symbol(function)?.Type;

    // SPEC 10.2.2 item 2, 10.8.1, 12.3.1 (PLAN G924; PLAN G1862): the Type a call's expected result is read as, the one reading of both
    // call forms (InferExpectedResult, SolveValueCallOrigins) and of the call contract (SameArgumentEvidence): at an expected `ref/U` a
    // result that is no borrow value (OwnerResult; a bare own slot as its evidence bound it, and while unbound a returned value, which U
    // then fills) is the owner temporary of U, so the expected result is U (ExpectedTypeOf), which inverts nothing; a returned `ref/T` is
    // matched against `ref/U`. The result's declared outer Semantics decides (SPEC 10.3 step 2): a declared `s/T` is a Semantics
    // parameter's, matched against `ref/U` by structure (`T = U`, `s = ref`) whatever binder its sources fix. A value callee has no own
    // slot (BindValueCall), so its bare-parameter result reads as itself.
    private BoundType ExpectedResultRead(in SlotSolution solution, BoundType pattern, BoundType expected)
        => this.ExpectedTypeOf(expected) is var referent && !ReferenceEquals(referent, expected) &&
            OwnerResult(pattern is { Kind: BoundTypeKind.Parameter, IsPairLayer: false } ? solution.Type(pattern) ?? pattern : pattern) ? referent : expected;

    // SPEC 10.8, 15.3.6 ("a result reverses the bound"): a call's expected result, as ExpectedResultRead reads it, as evidence for its
    // callee's Origins: the direct match (MatchResultOrigins) and the result's bounds (CollectOriginInference, result). The one reading
    // of both call forms (InferExpectedResult, SolveValueCallOrigins).
    private void CollectExpectedResult(ref SlotSolution solution, BoundType pattern, BoundType read, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, Koto node)
    {
        this.MatchResultOrigins(pattern, read, solution.Binder, origins, inputs);
        if (pattern.CarriesOrigin)
        {
            solution.ExpectedResult = pattern;
            this.CollectOriginInference(pattern, read, solution.BeginInference(), node, result: true);
        }
    }

    private CandidateApplicability TryCandidateCore(ref SlotSolution solution, BoundType? expected, Span<BoundArgumentOperation> operations, ref EvaluatedCandidate row, ref FirstRefusal? refused)
    {
        var argumentMap = row.ArgumentMap;
        var call = solution.Call;
        var function = solution.Function;
        var scope = solution.Scope;
        var frame = solution.Frame;
        var generic = solution.Generic;
        var self = solution.Self;
        var mapping = solution.Mapping;
        var origins = solution.Origins;
        var inputs = solution.Inputs;
        var declaringType = solution.DeclaringType;
        var sourced = this.RentSlotSet(PartCount(call));
        var waiting = this.RentSlotSet(PartCount(call));
        var open = this.RentSlotSet(PartCount(call));
        var openSignatures = this.RentSlotSet(PartCount(call));
        var unboundSlots = this.RentSlotSet(CallSlotCount(function));
        var unsolvedSlots = this.RentSlotSet(CallSlotCount(function));
        var filled = this.RentSlotSet(CallSlotCount(function)); // SPEC 10.1 step 4's slots (SlotSolution.Filled).
        var defaults = this.RentSlotSet(function.Parameters.Count);
        solution.Unknown = this.RentSlotSet(PartCount(call)); // The parts whose own pattern forms no Type (UnformedPart).
        try
        {
            row.DefaultsUsed = argumentMap.DefaultsUsed;
            row.ClosureReceiver = null;
            row.Unsolved = false;
            row.IndependentRejection = false;
            row.ConstraintFailure = null;
            row.PremiseUnknown = false;
            row.Deferred = false;
            if (function.IsConstructor && declaringType is null)
            {
                return CandidateApplicability.Inapplicable; // No declaring Type to seed the slots from.
            }

            if (!argumentMap.InputsValid)
            {
                this.Refuse(ref refused, row, operations);
            }

            if (refused is null && this.InvalidDeclarationContext(function))
            {
                return CandidateApplicability.Error;
            }

            solution.Fixed = this.FixCallSlots(solution);
            origins.Slice(0, function.Origins.Count).Clear();
            solution.InputSpan().Clear();

            for (var i = 0; i < CallOwnSlots(function).Count; i++)
            {
                if (CallOwnSlots(function)[i] is not (GenericParameterKoto or LengthParameterKoto))
                {
                    return CandidateApplicability.Pending;
                }
            }

            if (!solution.ExplicitTypes.IsEmpty)
            {
                if (!ExplicitTypeArgumentsFit(function, solution.ExplicitLengths))
                {
                    return CandidateApplicability.Inapplicable;
                }

                for (var i = 0; i < solution.ExplicitTypes.Length; i++)
                {
                    if (CallOwnSlots(function)[i] is not LengthParameterKoto && solution.ExplicitTypes[i] is null)
                    {
                        // A written argument whose binding failed: a pinned call's Types are bound (CallTarget).
                        this.trialPending = new(PendingJudgmentKind.FailedTypeArgument, generic!.TypeArguments[i]) { Epoch = this.frameEpoch };
                        return CandidateApplicability.Pending;
                    }
                }
            }

            var receiver = solution.Receiver;
            // SPEC 9.5: an unqualified written Name never selects a member that needs a receiver. A pinned call has no written Name, so
            // the rule does not apply to it (DECISIONS R7-M210).
            var name = call.Method is { } written ? generic?.Identifier ?? KotoHelper.UnwrapParentheses(written) : null;
            if (receiver is null && HirTables.Symbol(function)!.ReceiverIndex >= 0 && name is not (null or MemberAccessKoto))
            {
                this.Refuse(ref refused, row, operations);
            }

            var receiverSlot = receiver is null ? -1 : HirTables.Symbol(function)!.ReceiverIndex;
            var receiverPath = receiver is not null && name is MemberAccessKoto member && this.memberSelections.TryGetValue(member, out var selection) ? selection.Path : null;
            if (receiver is not null && (receiverSlot < 0 || HirTables.TypeOf(receiver) is not { } receiverType ||
                (this.ParameterOf(solution.Signature, receiverSlot) is { } parameterType &&
                !solution.InferInput(parameterType, receiverType, receiver, receiverPath, receiver: true))))
            {
                this.Refuse(ref refused, row, operations);
            }

            var contextualInputs = false;
            var contextualCallables = false;
            var waitingCallables = false;
            var wholes = this.wholes.Count;
            for (var i = 0; i < PartCount(call); i++)
            {
                var part = PartAt(call, i);
                var kind = this.KindOf(part);
                contextualInputs |= kind is PartKind.Aggregate or PartKind.Join;
                contextualCallables |= kind is PartKind.Function or PartKind.Reference;
                if (mapping[i] < 0 || this.ParameterOf(solution.Signature, mapping[i]) is not { } type)
                {
                    continue; // No parameter; or one whose Type failed to bind, a wildcard (rule W; TryCandidate reads it at the verdict).
                }

                if (this.HasOpenApplication(type, CallSlotOwner(function), frame))
                {
                    waiting.Add(i); // SPEC 10.8: an application is formed only after every source of its binder (SettleWaiting).
                    continue;
                }

                var start = this.EvidenceMark;
                if ((solution.Pattern(type) is { } evidencePattern
                    ? !solution.InferArgument(evidencePattern, part, late: false) : BoundTypeOf(part) is not null) &&
                    this.UnformedPart(ref solution, type, i, this.RestsUnformed(type, start)) is not true)
                {
                    if (BoundTypeOf(part) is { } actual)
                    {
                        row.IndependentRejection = function.IsConstructor && IndependentInputPattern(type) && !actual.CarriesOrigin;
                        // Retain this failed comparison in existing candidate scratch space. It is used only if no candidate
                        // applies; a successful overload selection publishes nothing from rejected alternatives.
                        if (DifferentRangeShapes(actual, type))
                        {
                            operations[i] = new(part.Node, actual, type, ArgumentOperationKind.Value, ArgumentAdaptation.Exact, ParameterIndex: mapping[i]);
                        }
                    }

                    this.Refuse(ref refused, row, operations);
                }
            }

            // A failed match ends at its own input, which neither walk takes again; the others still give their evidence.
            while (!this.SettleSources(ref solution, ref waiting, ref sourced, wholes, late: false))
            {
                this.Refuse(ref refused, row, operations);
            }

            for (var next = 0; !solution.InferCallableSignatures(ref next, operations, ref row);)
            {
                this.Refuse(ref refused, row, operations);
            }

            // Supplied inputs have an independent mapping even when a required input is absent.
            // Preserve their known signature-refusal facts before rejecting the incomplete call.
            if (!argumentMap.Valid)
            {
                this.Refuse(ref refused, row, operations);
            }

            // Established input types cannot change; expectations only fill unresolved slots.
            var expectedStructure = this.InferExpectedResult(ref solution, expected, ref filled);
            if (refused is not null)
            {
                return CandidateApplicability.Inapplicable;
            }

            // SPEC 10.8: the expected result is the last source of a binder; an input formed only now is inferred now.
            if (!this.SettleSources(ref solution, ref waiting, ref sourced, wholes, late: false))
            {
                return CandidateApplicability.Inapplicable;
            }

            if (argumentMap.DefaultsUsed != 0)
            {
                DefaultSlots(function, mapping, receiverSlot, ref defaults);
            }

            if (!this.SolveLate(ref solution, defaults, ref waiting, ref sourced, ref unboundSlots))
            {
                return CandidateApplicability.Inapplicable;
            }

            if (receiverSlot >= 0 && this.ParameterOf(solution.Signature, receiverSlot) is { } receiverPattern)
            {
                var requiredReceiver = solution.Type(receiverPattern);
                if (requiredReceiver is null)
                {
                    return CandidateApplicability.Pending;
                }

                // SPEC 15.6.1: applicability uses the structural part of each fit; its Origin relations are judged after selection.
                if (!this.AdaptInput(
                        receiver!,
                        FixedPattern.Open(requiredReceiver),
                        HirTables.TypeOf(receiver!)!,
                        scope,
                        receiverPath,
                        declaringType,
                        out var adaptedReceiver,
                        out var quality,
                        out var kind,
                        receiver: true,
                        deferAcquisition: true) ||
                    !this.FitsStructuralPartAt(adaptedReceiver, requiredReceiver, call))
                {
                    return CandidateApplicability.Inapplicable;
                }

                operations[^1] = new(receiver, HirTables.TypeOf(receiver!), requiredReceiver, kind, quality, receiverPath, receiverSlot, AdaptedType: adaptedReceiver);
            }

            var ordinaryPasses = contextualInputs ? 2 : 1;
            for (var pass = 0; pass < ordinaryPasses + (contextualCallables ? 1 : 0); pass++)
            {
                for (var i = 0; i < PartCount(call); i++)
                {
                    var part = PartAt(call, i);
                    var argument = Core(part);
                    var kind = this.KindOf(argument);
                    if (solution.Unknown.Contains(i) || this.ParameterOf(solution.Signature, mapping[i]) is not { } pattern ||
                        (kind is PartKind.Function or PartKind.Reference ? pass != ordinaryPasses :
                        pass == ordinaryPasses || (contextualInputs && (kind is PartKind.Aggregate or PartKind.Join) != (pass == 1))))
                    {
                        continue;
                    }

                    var mark = this.unformedWrites;
                    var type = solution.Type(pattern);
                    var formsNone = this.FormsNone(pattern, mark); // BU-240: its own Type forms none or keeps an unrepresented slot.
                    if (type is null)
                    {
                        if (this.IsWaitingCallable(argument) && solution.CallableSlot(pattern) is { } slotType &&
                            frame.Types[ContainerSlot(solution.SlotOwner, slotType.Symbol!)] is null)
                        {
                            BoundType? signature = null;
                            if (this.TryCallable(slotType, this.ConstraintScope(function), out var required, out _))
                            {
                                signature = solution.Type(required);
                                // SPEC 10.5.4, 10.8: a written header was matched and its Refuted parts refused by InferClosureHeader, S open
                                // or complete; any other difference is the Callable Constraint's, proven on the bound Closure after selection.
                                if (signature is null)
                                {
                                    // SPEC 10.8: every other piece of evidence is in, so a slot of S that is still unbound stays unsolved; the
                                    // candidate stays applicable on its other checks. Anything else S lacks keeps the candidate pending.
                                    if (!this.MentionsSlots(required, CallSlotOwner(function), UnboundSlots(function, frame.Types, frame.Lengths, ref unboundSlots)))
                                    {
                                        return CandidateApplicability.Pending;
                                    }

                                    openSignatures.Add(i);
                                }
                            }

                            // SPEC 10.5: without a Callable Constraint on F the candidate supplies no expectation; it is compared under
                            // 10.4 without the body, and only if it is selected is the argument checked without S. At its F it is ranked by
                            // CallableAtSlotClass.
                            waitingCallables = true;
                            operations[i] = new(part.Node, null, signature, ArgumentOperationKind.Value, CallableAtSlotClass, ParameterIndex: mapping[i]);
                            continue;
                        }

                        // SPEC 10.2.1, 10.5.1: a Literal is no evidence; its default is, once applied to the selected candidate (DefaultArguments),
                        // and before that only checks the slot-free shape of the fit. All established inputs were processed above.
                        if (this.PartDefault(argument) is not { } shape)
                        {
                            BoundType? openType = null;
                            if (this.MentionsSlots(pattern, CallSlotOwner(function), UnboundSlots(function, frame.Types, frame.Lengths, ref unboundSlots)) &&
                                ((kind != PartKind.Literal && ((kind is not (PartKind.Aggregate or PartKind.Join) && this.AwaitedKind(argument) is not (PartKind.Call or PartKind.Case or PartKind.Function)) ||
                                this.ClassifiedResultOpen(expected, call, function, unboundSlots))) || (openType = solution.OpenType(pattern)) is not null))
                            {
                                // SPEC 10.8: an argument that supplies no evidence, such as an omitted header at `(T) -> i32` or `.None` at
                                // Option<T>, at a parameter Type that holds a slot no evidence binds: the position stays open and the
                                // candidate stays applicable on its other checks; it is completed only if the candidate is selected. Waiting
                                // parts that bind the position's slots are completed with the selected candidate instead (SPEC 10.5.4).
                                // SPEC 10.5.1, 10.4 step 1 (PLAN G924 AF-3b v3-A commit 3a, PLAN G814; ArgFlow rulings 156, 159, 160): a
                                // checked part, a nested call, construction or Case that awaits its call, an awaited anonymous function (at a
                                // common Function Type its erasure's header fit, ClosureSignatureFits: SPEC 10.8, a check of step 5 made while
                                // candidates are compared) or a Tuple or array literal or a join, and a Literal that has no default (`null`: no
                                // own Type ever reaches its slot, 10.2.1), is checked at the position's
                                // open Type (OpenType), its candidate the in-flight owner, by FitArgument, as at
                                // a closed position: a part that does not fit there makes the candidate inapplicable (a Pending or Error fit is
                                // its state, as the closed row below returns it), and its operation's class and positions are the fit's
                                // (CheckedClass, the place rule at a bare atom, FitComposite), so its closed positions are ranked while a part
                                // held at an atom is ranked whole (BetterCandidate's walk). A waiting part is completed after selection, never
                                // at an atom. At a classified position a candidate whose result holds a slot no evidence binds queries none
                                // (ClassifiedResultOpen): a call part has no class, and the candidate defers the call unranked (Deferred; ArgFlow
                                // ruling 171 C2); an aggregate or join keeps the class of its materialization at the pattern, with no positions; a
                                // Literal is checked there too, being no other candidate's to check.
                                row.Deferred |= openType is null && this.AwaitedKind(argument) is PartKind.Call or PartKind.Case;
                                var adaptation = pattern.Kind == BoundTypeKind.Function && this.IsWaitingCallable(argument) ? ArgumentAdaptation.Erasure
                                    : kind is PartKind.Aggregate or PartKind.Join
                                    ? ExpectedTypeClass(this.Materialization(argument.Node!, pattern, scope)) : ArgumentAdaptation.Exact;
                                var checkedOperation = default(BoundArgumentOperation);
                                if (openType is not null)
                                {
                                    var checkedFit = CandidateApplicability.Inapplicable;
                                    this.infer.PushOwner(frame.Id);
                                    try
                                    {
                                        checkedFit = this.FitArgument(part, openType, scope, call, out checkedOperation);
                                    }
                                    finally
                                    {
                                        this.infer.PopOwner(frame.Id);
                                    }

                                    this.waitingParts.RemoveRange(this.waitingBase, this.waitingParts.Count - this.waitingBase);
                                    if (checkedFit is not (CandidateApplicability.Applicable or CandidateApplicability.Waiting))
                                    {
                                        return checkedFit;
                                    }

                                    adaptation = checkedOperation.Adaptation;
                                }

                                operations[i] = new(part.Node, null, null, ArgumentOperationKind.Value, adaptation, ParameterIndex: mapping[i], Positions: checkedOperation.Positions);
                                if (this.WaitingPartsBind(argument, pattern, function, unboundSlots, ref unsolvedSlots))
                                {
                                    waitingCallables = true;
                                }
                                else
                                {
                                    open.Add(i);
                                }

                                continue;
                            }

                            if (this.UnformedPart(ref solution, pattern, i, formsNone) == true)
                            {
                                continue;
                            }

                            return solution.IsComplete() ? CandidateApplicability.Inapplicable : CandidateApplicability.Pending;
                        }

                        if (!solution.FitsLiteralShape(pattern, shape, argument.Node!, out var met))
                        {
                            if (DifferentRangeShapes(shape, pattern))
                            {
                                operations[i] = new(
                                    part.Node, shape, pattern, ArgumentOperationKind.Value, ArgumentAdaptation.ExpectedTypeFitting, ParameterIndex: mapping[i]);
                            }

                            return CandidateApplicability.Inapplicable;
                        }

                        if (met is null && this.UnformedPart(ref solution, pattern, i, formsNone) == true)
                        {
                            continue; // A Literal that fits the target of a pattern that forms no Type (FitsLiteralShape): unknown.
                        }

                        type = solution.Type(pattern);
                        if (type is null)
                        {
                            if (this.MentionsSlots(pattern, CallSlotOwner(function), UnboundSlots(function, frame.Types, frame.Lengths, ref unboundSlots)))
                            {
                                // A Literal waits for its default, which cannot invert a projection or an unresolved selector either. SPEC
                                // 10.2.2's Literal row, 10.2.1 (PLAN G915): the open position is ranked by the operation the pattern it meets
                                // needs whatever the slot binds: the borrow of its temporary under a ref layer (TemporaryTarget, as FitLiteral
                                // ranks a closed one), else the Literal fit; so it ties with a candidate that fits the Literal, and step 2 decides.
                                open.Add(i);
                                var adaptation = this.Materialization(argument.Node!, met, scope) is null ? ArgumentAdaptation.ExpectedTypeFitting : ArgumentAdaptation.CrossSemanticsBorrow;
                                operations[i] = new(part.Node, null, null, ArgumentOperationKind.Value, adaptation, ParameterIndex: mapping[i]);
                                continue;
                            }

                            return CandidateApplicability.Pending;
                        }
                    }

                    // SPEC 10.7, 10.8: an argument with a per-call stand-in is decided by it (FitPerCall), a fact of the solve, never by
                    // its fit failing first.
                    BoundArgumentOperation operation;
                    var applicability = solution.HasPerCallStandIn(part, type)
                        ? solution.FitPerCall(part.Node!, type, out operation)
                        : this.FitArgument(part, type, scope, call, out operation);

                    operation = operation with { ParameterIndex = mapping[i] };
                    if (operation.Made)
                    {
                        operations[i] = operation;
                    }

                    waitingCallables |= applicability == CandidateApplicability.Waiting;
                    if (applicability is not (CandidateApplicability.Applicable or CandidateApplicability.Waiting))
                    {
                        if (this.UnformedPart(ref solution, pattern, i, formsNone) == true)
                        {
                            continue; // BU-240: the fit failed at a Type formed with an unrepresented slot (HasOuterSlot).
                        }

                        return applicability;
                    }
                }
            }

            for (var i = 0; i < PartCount(call); i++)
            {
                // DECISIONS BU-240 (C-359 C1): a Function Item part left unknown through its own signature fails where no case fits it.
                if (solution.Unknown.Contains(i) && this.UnformedItemFails(ref solution, this.ParameterOf(solution.Signature, mapping[i])!, PartAt(call, i)))
                {
                    return CandidateApplicability.Inapplicable;
                }

                // OE-419: a part at a parameter the passes left unwalked fails where it misfits on its own beside a rested part.
                if (mapping[i] >= 0 && solution.Signature.Parameter(mapping[i]) is { } parameter && this.RestedPartFails(ref solution, parameter, PartAt(call, i)))
                {
                    return CandidateApplicability.Inapplicable;
                }
            }

            // Fitted literals can add Origin evidence after the first contextual pass.
            // Publish only the final substituted parameter Types, never preliminary binders.
            if (solution.OriginInference is not null &&
                !this.SolveCallOriginInference(
                    solution.OriginInference, origins, inputs, [], declaringType, solution.Pairs, CarriesResultPremises(function) ? solution.FrameType(HirTables.Symbol(function)!.Type!) : null, select: true))
            {
                return CandidateApplicability.Inapplicable;
            }

            // SPEC 15.3.6: an Origin without a candidate is a local region of the call.
            this.OpenUnsolvedOrigins(call, origins.Slice(0, function.Origins.Count), solution.InputSpan());

            // SPEC 10.8: required structural slots, length slots included, remain rankable. An open position closed by a later literal
            // default, or a slot an environment result left without evidence, still keeps the candidate pending.
            this.UnsolvedSlots(call, solution.Signature, frame.Types, frame.Lengths, mapping, ref unsolvedSlots);
            var environment = this.EnvironmentJudgment(function, frame, unsolvedSlots);
            if ((!open.IsEmpty || !openSignatures.IsEmpty) &&
                (environment is not null || !this.OpenPositionsHold(solution, open, openSignatures, unsolvedSlots)))
            {
                return this.PendingOnEnvironment(environment);
            }

            if (environment is not null)
            {
                unsolvedSlots.Clear();
            }

            for (var i = 0; i < function.Parameters.Count; i++)
            {
                // SPEC 10.8: a parameter Type that holds an unsolved slot, an open position or an unused default, is no failure of its own;
                // nor one that forms no Type (BU-240: its part is unknown, UnformedPart).
                var mark = this.unformedWrites;
                if (this.ParameterOf(solution.Signature, i) is { } parameter && (solution.Type(parameter) is not { } completed
                    ? !(waitingCallables || this.MentionsSlots(parameter, CallSlotOwner(function), unsolvedSlots) || this.FormsNone(parameter, mark))
                    : !this.ProveTypeLengths(completed, scope.Function)))
                {
                    return CandidateApplicability.Inapplicable;
                }
            }

            solution.CompleteOperationTypes(operations);

            var resultPattern = this.ResultPattern(function);
            var resultMark = this.unformedWrites;
            var result = resultPattern is not null ? solution.Type(resultPattern) : null;
            if (result is not null && !this.ProveTypeLengths(result, scope.Function))
            {
                return CandidateApplicability.Inapplicable;
            }

            // SPEC 10.8: a result that keeps an unsolved slot is no failure of its own; the parts of its fit that do not contain the slot are
            // still checked against an expected result (SPEC 10.3). Nor is one that forms no Type (BU-240, as a parameter Type above).
            var openResult = result is null && resultPattern is not null &&
                (this.MentionsSlots(resultPattern, CallSlotOwner(function), unsolvedSlots) || this.FormsNone(resultPattern, resultMark));
            if (resultPattern is not null && result is null && !waitingCallables && !openResult)
            {
                // A result Type names no Origin of the callee: OpenUnsolvedOrigins filled every Origin and input slot (SPEC 15.3.6; PLAN
                // G410). DECISIONS BU-86: only a result without a Type rests on the environment judgment.
                return solution.IsComplete() ? CandidateApplicability.Inapplicable : this.PendingOnEnvironment(environment);
            }

            // Binding.OpenSlots (SPEC 10.8 Solving: a failed match makes the candidate inapplicable): a result holding an atom was formed by
            // the fills, and its fit holds at every atom, so where the fills agree in no structure (FillOpenSlots) the match decides (tw3).
            if (expected is not null && result is not null && ((result.ContainsOpenSlot && !expectedStructure) ||
                !this.AdmitsAt(result, this.ContractType(expected, scope), call)))
            {
                return CandidateApplicability.Inapplicable;
            }
            else if (expected is not null && result is null && openResult && !expectedStructure)
            {
                return CandidateApplicability.Inapplicable;
            }

            var proofMark = this.unformedWrites;
            var slots = frame.Types[..CallOwnSlots(function).Count];
            var proof = solution.Prove(slots, waitingCallables, unsolvedSlots);
            var splitDecided = this.ReadsSplitDecided(proofMark, slots);
            if (proof is ConstraintProof.Refuted or ConstraintProof.Error && splitDecided)
            {
                // BU-240: a proof that read a position a split binding decides (a Type no binding represents, dt2; a slot holding the open
                // formed Type's mark, G812 ruling 156) is Unknown through the split.
                proof = ConstraintProof.Unknown;
            }

            // BU-240 (G812 rulings 141, 156): an Unknown proof over pair slots a binding that forms none sources (L2), or over a position a split
            // binding decides, reads the split without its case.
            this.premiseReadsSplit = proof == ConstraintProof.Unknown && (splitDecided || this.SelectsUnformed(frame.Selectors[..CallSlotCount(function)]));

            var failure = ClauseFailure(this.TakeTrialClause(call), HirTables.Symbol(function)); // The trial's clause fact, before a later proof's.
            if (proof is ConstraintProof.Refuted or ConstraintProof.Unknown && !waitingCallables && solution.PerCallCallables(operations))
            {
                proof = ConstraintProof.Proven;
            }

            // SPEC 10.1 step 5, 7.7.4: one ordering for the step: a candidate its own Constraints or premises refute is inapplicable whatever
            // an erased argument's limit says, so the erasures' environment (which orders its own arguments so) is read only when nothing
            // has refuted the candidate; the located limit only where nothing does.
            if (proof != ConstraintProof.Refuted)
            {
                proof = CombineProof(proof, this.ErasedArgumentsEnvironment(operations, this.ResultErasure(call, result, expected, scope)), true);
            }

            // SPEC 8.3: a Pending candidate's explanation, published at the trial's final verdict (BU-240's split Unknown included), so a
            // clause record reads the owner's verdict (FailClauseRecord's ConstraintFailureOf; Records' invariant).
            row.ConstraintFailure = proof == ConstraintProof.Unknown && failure is { } clause ? clause with { Proof = proof } : null;

            if (waitingCallables && proof == ConstraintProof.Unknown &&
                this.ResolvedClauseUnknown(function.TypeConstraints, solution.Substitution(frame.Types[..CallSlotCount(function)]), scope, self, call))
            {
                // SPEC 10.5, 8.3: a Constraint that no waiting argument leaves open, such as a Callable clause on an F that an independent
                // argument binds, waits on nothing; Unknown proves neither applicability nor negation, so another candidate is never
                // selected past it.
                return CandidateApplicability.Pending;
            }

            if (waitingCallables && proof is ConstraintProof.Proven or ConstraintProof.Unknown)
            {
                // Only the concrete Types of waiting anonymous arguments may remain open. A body cannot solve an outer input/result slot,
                // even if its inferred signature would happen to provide that Type: such a slot is unsolved (SPEC 10.8).
                if (environment is not null)
                {
                    return CandidateApplicability.Pending;
                }

                row.Unsolved = !unsolvedSlots.IsEmpty;
                return CandidateApplicability.Waiting;
            }

            if (proof == ConstraintProof.Refuted)
            {
                row.ClosureReceiver = this.PermittedClosureReceiver(solution, waitingCallables);
            }

            // Retain only a condition actually reached after the argument/result checks.
            if (proof == ConstraintProof.Refuted && row.ClosureReceiver is null)
            {
                row.ConstraintFailure = failure;
            }

            row.Unsolved = proof is ConstraintProof.Proven or ConstraintProof.Unknown or ConstraintProof.Refuted && !unsolvedSlots.IsEmpty; // Refuted: CheckDefaulted's selected candidate.
            row.PremiseUnknown = proof == ConstraintProof.Unknown; // SPEC 8.3.3: every argument and result check has passed.
            return proof switch
            {
                // SPEC 10.1: an Unknown is an obligation checked after selection.
                ConstraintProof.Proven or ConstraintProof.Unknown => CandidateApplicability.Applicable,
                ConstraintProof.Refuted => CandidateApplicability.Inapplicable,
                ConstraintProof.Error => CandidateApplicability.Error,
                _ => CandidateApplicability.Pending,
            };
        }
        finally
        {
            this.ReturnSlotSet(solution.Unknown);
            this.ReturnSlotSet(defaults);
            this.ReturnSlotSet(filled);
            this.ReturnSlotSet(unsolvedSlots);
            this.ReturnSlotSet(unboundSlots);
            this.ReturnSlotSet(openSignatures);
            this.ReturnSlotSet(open);
            this.ReturnSlotSet(waiting);
            this.ReturnSlotSet(sourced);
        }
    }

    // SPEC 10.2.1, 4.6.2, 15.6.4 steps 1, 3: after the expected result, the late pass of the evidence walk (the Literal parts' defaults
    // applied to the selected candidate and range typing), then the arguments' root rows (Contribute) and the first solve of the
    // candidate's Origins, which the well-formedness of each instantiated input (F1, R4-M164: each leaf row of an argument and the
    // receiver, CollectPositionPremises, and each default it uses, `defaults`, DefaultSlots; PLAN G1115) shortens once the slots are
    // solved, after the variables that a waiting part bounds too are opened (J2, SlotSolution.OpenWaited); false when the candidate is
    // inapplicable. Before the walk it publishes the slots that steps 3 and 4 left unbound in `left` (SlotSolution.Left): only they take
    // their literals whole in it (SPEC 4.3.1 Places, 10.8).
    private bool SolveLate(ref SlotSolution solution, in SlotSet defaults, ref SlotSet waiting, ref SlotSet sourced, ref SlotSet left)
    {
        var call = solution.Call;
        var function = solution.Function;
        var wholes = this.wholes.Count;
        var ownTypes = this.ownTypes.Count;
        solution.LeaveUnbound(ref left);
        for (var i = 0; i < PartCount(call); i++)
        {
            if (solution.Unknown.Contains(i))
            {
                continue;
            }

            if (this.ParameterOf(solution.Signature, solution.Mapping[i]) is not { } parameter)
            {
                continue;
            }

            var start = this.EvidenceMark;
            var gathered = this.ownTypes.Count;
            if (solution.Pattern(parameter) is { } latePattern && !solution.InferArgument(latePattern, PartAt(call, i), late: true) &&
                this.UnformedPart(ref solution, parameter, i, this.RestsUnformed(parameter, start)) is not true)
            {
                return false;
            }

            for (var p = gathered; p < this.ownTypes.Count; p++)
            {
                this.ownTypes[p] = (this.ownTypes[p].Pattern, this.ownTypes[p].Part, i);
            }
        }

        // SPEC 10.5.1 bullet 2 (OwnTypeSteps' order): the nested calls' own Types the walk gathered; one that fails through its own
        // pattern's formation is judged as its argument is (UnformedPart).
        for (var p = ownTypes; p < this.ownTypes.Count; p++)
        {
            var start = this.EvidenceMark;
            if (solution.InferGathered(p, out var i))
            {
                continue;
            }

            var parameter = this.ParameterOf(solution.Signature, solution.Mapping[i])!;
            if (this.UnformedPart(ref solution, parameter, i, this.RestsUnformed(parameter, start)) is not true)
            {
                return false;
            }
        }

        this.ownTypes.RemoveRange(ownTypes, this.ownTypes.Count - ownTypes);

        // SPEC 10.8, 10.2.1: the defaults bind what no evidence bound (the owner's O-343 (a), O-347 (a)); an input formed only now is
        // inferred now, and the wholes the defaults or it give are bound (SettleSources).
        if (!this.SettleSources(ref solution, ref waiting, ref sourced, wholes, late: true))
        {
            return false;
        }

        solution.OpenSlotVariables(); // G1128: before the rows read the slots.
        solution.Contribute();
        solution.FirstSolve = !solution.FixedConstruction && !solution.ChildSlice.IsEmpty && solution.ChildSlice[1] < 0; // Before the rows are composed.
        this.CollectPositionPremises(ref solution);
        try
        {
            if (solution.OriginInference is null && this.originDeclarations.GetValueOrDefault(function) is { Relations.Length: > 0 })
            {
                solution.BeginInference();
            }

            for (var i = 0; solution.OriginInference is { } inference && i < function.Parameters.Count; i++)
            {
                if (defaults.Contains(i) && this.ParameterOf(solution.Signature, i) is { } parameter && solution.Pattern(parameter) is { } pattern &&
                    solution.FrameType(pattern) is { } instantiated)
                {
                    this.DiscoverPremiseOrigins(solution, inference, instantiated);
                    this.CollectInputPremises(pattern, instantiated, null, inference, call, solution.Pairs); // Rule C: over the instantiated parameter Type (SPEC 15.6.4 step 3).
                }
            }

            BoundType? frame = null;
            if (solution.OriginInference is { } collected)
            {
                this.CollectDeclaredRelations(collected, solution.DeclaringType); // Before the opening, as the result premises' after them (AddResultBounds).
                if (CarriesResultPremises(function))
                {
                    frame = solution.FrameType(HirTables.Symbol(function)!.Type!);
                    this.AddResultBounds(function, collected, solution.DeclaringType, solution.Pairs, frame);
                }
            }

            solution.OpenWaited(); // J2: the Origin parameters' half, after every premise of the solve, before the solve.
            // G1128 R1.3 (e) 2: the slot variables' values, a span of the width measured at the slot step, for this solve only (the
            // common path rents nothing).
            var slotCount = solution.OriginInference?.SlotVariableCount ?? 0;
            var slotValues = this.originScratch.Rent(slotCount);
            bool applicable;
            try
            {
                applicable = solution.OriginInference is not { } solved ||
                    this.SolveCallOriginInference(
                        solved, solution.Origins, solution.Inputs, slotValues.AsSpan(0, slotCount), solution.DeclaringType, solution.Pairs, frame, select: true);
                // G1128: the solve's values replace the slot variables; the root rows read them, then J2 opens the waited slots over them.
                if (solution.RestoreSlotValues(slotValues.AsSpan(0, slotCount)))
                {
                    solution.Contribute();
                }
            }
            finally
            {
                this.originScratch.Return(slotValues, clearArray: true);
            }

            solution.OpenWaitedSlots(); // J2: the Type slots' half, before the operations' Types.
            return applicable;
        }
        finally
        {
            this.ReturnSlotSet(solution.EvidenceNamed);
        }
    }

    // SPEC 10.5.1 bullet 1 (ArgFlow ruling 160 C3; design v3-A 11.8.7; R7-M221): at a classified position (AtClassifiedPosition; no
    // expected result), whether the candidate's result holds a slot that no evidence binds, which only a checked part or a literal's
    // default would reach: the call is
    // then not independently typable whatever its checked parts give there, so its trial queries none of them at an open position and
    // the candidate, applicable, defers the call unranked (EvaluatedCandidate.Deferred); each part is checked at every outer
    // candidate's expected Type, once per distinct Type.
    private bool ClassifiedResultOpen(BoundType? expected, InvocationKoto call, FunctionKoto function, SlotSet unbound)
        => expected is null && this.AtClassifiedPosition(call) &&
            (function.IsConstructor || (HirTables.Symbol(function)?.Type is { } result && this.MentionsSlots(result, CallSlotOwner(function), unbound)));
}
