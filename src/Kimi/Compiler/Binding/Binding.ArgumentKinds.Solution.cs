// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 14.9.2 step 3: the Types that places of a waiting call's arguments take alone, each with its place's pattern and whether literals
    // alone give it (OwnTypeSteps' first step), asked before they are matched (SlotSolution.AloneType); each reader removes its own range,
    // since asking a part may ask its own arguments.
    private readonly List<(BoundType Pattern, BoundType Alone, bool Literal, bool Open)> aloneTypes = new();

    // The solution of the call's `candidate`-th candidate from its evaluation: its frame, mapping, Origin strides and root rows, and the
    // call's scope, Self, explicit Type arguments and the candidate's requirement reference. Its Origin views cover the candidate's
    // slots (RequireOriginWidths).
    private SlotSolution Solution(in CallEvaluation evaluation, int candidate, FunctionKoto function, BoundType? declaringType)
    {
        RequireOriginWidths(function, evaluation.OriginSlots, evaluation.InputSlots);
        return new()
        {
            Rows = evaluation.RowsOf(candidate),
            ChildSlice = evaluation.ChildSliceOf(candidate),
            Binding = this,
            Call = evaluation.Call,
            Site = evaluation.Site,
            Binder = function,
            Signature = evaluation.Evaluated[candidate].Signature,
            Generic = evaluation.Generic,
            Receiver = evaluation.Target.Receiver,
            ReceiverPath = evaluation.Target.Receiver is null ? null : evaluation.Target.BasePath,
            ExplicitTypes = evaluation.ExplicitTypes.AsSpan(0, evaluation.ExplicitCount),
            ExplicitLengths = evaluation.ExplicitLengths.AsSpan(0, evaluation.ExplicitCount),
            Scope = evaluation.Scope,
            View = evaluation.Evaluated[candidate].Scope!,
            Self = evaluation.Self,
            DeclaringType = declaringType,
            FixedConstruction = evaluation.Construction is not null,
            Frame = evaluation.Frames[candidate],
            Mapping = evaluation.MappingOf(candidate),
            Origins = evaluation.OriginsOf(candidate),
            Inputs = evaluation.InputsOf(candidate),
            Kept = evaluation.Inferences.AsSpan(candidate, 1),
        };
    }

    // SPEC 6.5.2, 10.8.1: a Case construction's solution: the enum owns its slots and binds its Origins, and gives as declaring Type itself at
    // the Origins of its path (ConstructionOccurrence); it has no Self, explicit Type argument or input Origin, and its Type is never inferred
    // apart from its slots. A Case without payload has no call, and its Mapping is empty, so no reader reaches it; `use`, the construction, is
    // where its Origins are solved in either form.
    private SlotSolution Solution(
        Koto use,
        InvocationKoto? call,
        BoundEnumCase enumCase,
        BindingScope scope,
        SlotFrame frame,
        BoundOrigin[] origins)
        => new()
        {
            Binding = this,
            Call = call!,
            Construction = use,
            Binder = enumCase.Owner.Declaration,
            DeclaringType = this.ConstructionOccurrence(enumCase.Owner, origins),
            Signature = new(enumCase),
            Scope = scope,
            View = scope,
            Frame = frame,
            Origins = origins,
            Inputs = [],
            FixedConstruction = true,
            FirstSolve = true, // Its one solve, its `kept` slot rented fresh (as a value call's): J2 writes `(E and region)` (BU-223 D1).
        };

    // SPEC 15.3.6, 15.6.4 steps 1, 3 (J2, DECISIONS BU-223; PLAN G2808 piece 3): the one step list of a call's Origin solve, after its
    // inputs' premises (CollectPositionPremises): the binder's declared relations, then the callee's result premises or those of the constructed Type, a
    // structure's or a Case's enum's (AddResultBounds), then the Origin parameters that wait (SlotSolution.OpenWaited), then the solve (SolveCall), whose values
    // replace the slot variables (G1128 R1.3 (e)): the whole opening, but for the Type slots that a part waits for, which open before it (OpenSlotVariables). Its
    // callers: a candidate's solve (SolveLate) and a Case construction's (SolveConstructionOrigins; SPEC 15.6.4, 10.8.1: a
    // construction is a call; one without a payload records no bound, 15.3.6). Each call's judgment then records the openings (RecordOpenings) and
    // fixes the call's regions after its last relation (FixCallRegions).
    private void SolveCallOrigins(ref SlotSolution solution)
    {
        if (solution.OriginInference is { } collected)
        {
            this.CollectDeclaredRelations(collected, solution.DeclaringType, solution.Pairs);
            if (solution.Binder is FunctionKoto { IsConstructor: false } function ? CarriesResultPremises(function) : solution.Call is not null)
            {
                this.AddResultBounds(solution.Binder, collected, solution.DeclaringType, solution.Pairs, solution.SolvedResult(this.ResultPattern(solution.Binder)!));
            }

            this.CollectPositions(collected, solution);
        }

        solution.OpenWaited(); // J2: the Origin parameters' half, once every variable is discovered.
        // G1128 R1.3 (e) 2: the slot variables' values, a span of the width measured at the slot step, for this solve only (the common
        // path rents nothing).
        var slotCount = solution.OriginInference?.SlotValueCount ?? 0;
        var slotValues = this.originScratch.Rent(slotCount);
        try
        {
            if (solution.OriginInference is { } solved)
            {
                this.SolveCall(solved, solution.Origins, solution.Inputs, slotValues.AsSpan(0, slotCount));
            }

            solution.RestoreSlotValues(slotValues.AsSpan(0, slotCount)); // G1128: the solve's values replace the slot variables.
        }
        finally
        {
            this.originScratch.Return(slotValues, clearArray: true);
        }
    }

    // The SPEC 10.8 solve state of one candidate or one Case construction (DECISIONS BU-2): its Type, length and Origin slots and its
    // input Origins, with what substitution reads (scope, Self, declaring Type), its explicit Type arguments (their syntax and their
    // Types and lengths, bound once per call), whether a construction's inferred Type is checked fixed (ValidateFixedConstruction), the
    // slot bindings fixed before any evidence (Fixed, the view of the frame's fixed columns that FixCallSlots or a Case's seeding
    // publishes as it seeds the frame), the Origin inference its evidence begins, and a candidate's root rows, what each argument's
    // position contributes to its call (F1, Rows; DECISIONS R4-M164).
    // The binder (a function or an enum) binds the Origins; the slots belong to the SlotOwner: the binder, or the structure for a
    // constructor. Invariant: a Case construction supplies data, and no operation of the shared walks (Pattern, Type, the evidence walk,
    // the defaults, the waiting-binds-F rule) reads Function; only a candidate's operations (its Constraints, its call's arguments) do.
    private ref partial struct SlotSolution
    {
        internal Binding Binding;
        internal InvocationKoto Call;
        internal Koto? Construction; // A Case construction's node, the binder of its regions: the call, or a payload-free Case's member or leading-dot node; null for every other solution, whose regions Call binds.
        internal QuerySite Site; // A candidate's (CallEvaluation.Site): where its applicability is asked (Prove); default for every other solution.
        internal Koto Binder;
        // A candidate's row's view (Solution, a fixed re-check's), its inputs' one reading (ParameterOf), a Case construction's (its
        // Case's), a property's accessor (PropertyCalls) or a value solve's function binder (ResultPremises); default for a value
        // call's own solution.
        internal FnSig Signature;
        internal GenericsKoto? Generic;
        internal Koto? Receiver; // A candidate's call's receiver (CallEvaluation.Target), Solution's view; null for every other solution.
        internal BoundMemberPath? ReceiverPath; // Its base path to the declaring Type; null for none and for a call without a receiver.
        internal ReadOnlySpan<BoundType?> ExplicitTypes;
        internal ReadOnlySpan<BoundLength?> ExplicitLengths;
        internal FixedSlots Fixed;
        internal BindingScope Scope; // The scope of its use, which what it binds is bound in.
        internal BindingScope View; // The scope it is judged in: a candidate's row's (EvaluatedCandidate.Scope), else `Scope`; none where nothing is judged (a value call's, a getter's).
        internal BoundType? Self;
        internal BoundType? DeclaringType;
        internal SlotFrame Frame;
        // Call argument i maps to parameter Mapping[i]: a named call's candidate's (MapCallArguments), a Case construction's identity
        // (SPEC 6.5.1); empty for a property update or a value call.
        internal ReadOnlySpan<int> Mapping;
        internal Span<BoundOrigin> Origins;
        internal Span<BoundOrigin> Inputs;
        internal bool FixedConstruction;

        // Whether this run is the candidate's first solve, the one that composes its retained rows (SolveLate; DECISIONS BU-104 R3):
        // its openings start empty there (OpenSlotVariables), and a later run keeps them. Every solution that reaches SolveLate carries a
        // slice (TryCandidate's: an evaluation's, unset when the candidate's evaluation begins), so each evaluation's first solve clears
        // them; the fixed-binding query's (R7-M181) is no first solve (FixedConstruction): it keeps each candidate's openings. A Case
        // construction's and a value call's one solve is a first solve.
        internal bool FirstSolve;

        // PLAN G1078: this run's solve, begun at its first bound (BeginInference), and the candidate's state across its runs, the one
        // slot Kept: OriginInference is Kept[0] once begun, or null when the run began none. Kept is the candidate's slot of its call's
        // evaluation (CallEvaluation.Inferences), kept across its trial, re-trials, fixed re-check and judgment; a Case construction's
        // or a value call's own slot, returned by its function; empty for a property update, which begins none (an empty slot at a
        // Begin is a broken contract).
        internal OriginInference? OriginInference;
        internal Span<OriginInference?> Kept;

        // SPEC 6.5.2: a Case construction's own Origins that its path or its expected Type fixes before any evidence, by slot, null for an
        // open one; the solve's values for them (OriginInference.Given). Empty for a call, whose own Origins nothing fixes.
        internal ReadOnlySpan<BoundOrigin?> Given;

        // F1 (R4-M164): each argument's root row for this candidate's call (Contribute; Binding.ArgumentKinds.Rows.cs), a slice of the
        // call's pooled CallEvaluation.Rows (one per argument of each candidate; none for a call without arguments), which lives until
        // the call's selected candidate is judged (JudgeSelectedCall).
        internal Span<PositionRow> Rows;

        // R3 (DECISIONS BU-104): the candidate's retained child rows in childRows, start and count (count -1 until its first solve
        // composes them, RetainChildRows); empty for a property update, whose typed parts have no child positions.
        internal Span<int> ChildSlice;

        // SPEC 10.8 (Unbound slots), 4.3.1 Places: the Type slots that steps 3 and 4 of SPEC 10.1 leave unbound, published before the
        // late walk (LeaveUnbound; SolveLate, SolveConstruction) and read by it alone (InferComposite): only such a slot takes its
        // literals whole there; a slot those steps bound gives the parts at its positions their expected Type (10.8).
        internal SlotSet Left;

        // SPEC 10.1 step 4, 10.5.1 (R7-I2 d2 U1): the Type slots the expected result filled, published by it in the trial's scratch
        // (InferExpectedResult; nothing else writes that scratch before the trial ends) and read by the evidence walk alone
        // (InferComposite): an argument read again after it records no whole at such a slot, whose parts take their expected
        // Type there and are checked by the fit at step 5 (10.2), never met as a standing binding (4.3.1). Empty before step 4 and in
        // every other solve.
        internal SlotSet Filled;

        // SPEC 10.1 steps 3 and 4, 10.8: what the readings of one solve's sources share, set by its driver (a trial, SolveConstruction): where
        // the solve's part of `wholes` and of `ownTypes` begins, which the driver removes at its end; whether its late step has begun
        // (SolveLate, InferPayloads); the pattern the expected result is matched at (null without one), the Type it is read as
        // (ExpectedResultRead) and whether it misfits the pattern's structure, which refuses nothing before step 5 (SPEC 10.3); whether its
        // wholes misfit, which is reported once; the argument of the last reading; the
        // trial's operations and row, which take the facts of a misfit. A construction has no expected result here.
        internal int WholesFrom;
        internal int OwnTypesFrom;
        internal bool Gathered; // Whether own Types were gathered since their stage last began (InferGathered).
        internal bool Late;
        internal BoundType? ResultPattern;
        internal BoundType? Expected;
        internal bool ResultMisfits;
        internal bool WholesMisfit;
        internal int Reading;
        internal Span<BoundArgumentOperation> Operations;
        internal ref EvaluatedCandidate Row;

        // The solution's Type and length slots, read-only: the frame's writes are InferCtxt's (DECISIONS R7-I2).
        internal readonly ReadOnlySpan<BoundType?> Types => this.Frame.Types;

        // The call's binding of its pair binders as the premise walk reads them (WellFormedPremises.PatternPart): its substitution; a call
        // without a frame (a getter's) has its declaring occurrence's alone.
        internal readonly CallSubstitution Pairs => this.Frame.IsSet ? this.Substitution(this.Types) : SubstitutionOf(this.Binder, this.DeclaringType, default, default) with { Self = this.Self };

        internal readonly ReadOnlySpan<BoundLength?> Lengths => this.Frame.Lengths;

        // Publishes Left in `left`, the caller's scratch. Contract: nothing writes that scratch between this call and the end of the
        // late walk it precedes (SolveLate's is the trial's `unboundSlots`, which the trial recomputes only after SolveLate; a
        // nested call's trial has its own).
        internal void LeaveUnbound(ref SlotSet left)
        {
            left.Clear();
            for (var g = 0; g < CallSlotCount(this.Binder); g++)
            {
                if (this.Types[g] is null)
                {
                    left.Add(g);
                }
            }

            this.Left = left;
        }

        // The candidate's state (Kept), rented clean at its first use; a candidate that begins no solve reads and writes only its
        // openings there (OriginInference.Opened).
        internal readonly OriginInference KeptInference()
        {
            if (this.Kept.IsEmpty)
            {
                throw new InvalidOperationException("A call or construction that solves Origins keeps its solve state's slot (InternalInvariant; PLAN G1078).");
            }

            return this.Kept[0] ??= this.Binding.RentInference(this.Construction ?? this.Call, this.Binder);
        }

        // This run's solve, begun over the candidate's state at its first bound.
        internal OriginInference BeginInference() => this.OriginInference ??= this.Binding.BeginOriginInference(this.KeptInference());

        // SPEC 15.3.6, 15.6.4 step 3 (O-1048 (D′), O-1054 (L)): a binder that declares relations solves though no evidence began its solve,
        // a function's call and a Case construction alike: its relations are the solve's bounds, and a slot its clauses put above `static`
        // is `static` (CollectDeclaredRelations, CloseStatics); so do those of the Type that a constructor constructs (AddResultBounds). The
        // conditions of the conformances that its Types use, which follow the others (StateConditions), bound none by themselves.
        internal void BeginDeclaredInference()
        {
            if (this.OriginInference is null && (this.Binding.StatedClauses(this.Binder) is { Relations: [{ Rule: not OriginPremiseRule.Evidence }, ..] } ||
                (this.Constructor && this.Binding.StatedClauses(this.SlotOwner) is { Relations: [{ Rule: not OriginPremiseRule.Evidence }, ..] })))
            {
                this.BeginInference();
            }
        }

        // The slots' owner, whether it is a constructor's structure rather than the binder, and the binder's Origin count.
        internal readonly Koto SlotOwner => CallSlotOwner(this.Binder);

        internal readonly bool Constructor => !ReferenceEquals(this.SlotOwner, this.Binder);

        internal readonly int OriginCount => CallOriginCount(this.Binder);

        // The binder as the unifier's input (Infer); a binder is a function or an enum.
        internal readonly SolveBinder Solve => this.Binder is FunctionKoto function ? new(function) : new((EnumKoto)this.Binder);

        // The candidate's function, for the operations of a call.
        internal readonly FunctionKoto Function => (FunctionKoto)this.Binder;

        // The candidate's substitution over `slots`, its Type slots as solved or as a proof supposes them, a requirement's Self its column
        // (Binding.CallSubstitution).
        internal readonly CallSubstitution Substitution(ReadOnlySpan<BoundType?> slots)
            => SubstitutionOf(this.Binder, this.DeclaringType, slots, this.Lengths, this.Origins, this.Inputs, this.Call) with { Self = this.Self, Selectors = this.Frame.IsSet ? this.Frame.Selectors : default };

        // SPEC 10.8, 9.7.1, 8.6.4 (selfcall F1, PLAN G2798): a pattern under the frame's Type and length slots alone, a method's container
        // slots read from the declaring occurrence its frame is seeded from (CallSubstitution.Slot) and a requirement's Self from its
        // column, then in its form in the caller's terms (CallType's order, selfcall SF-18; InView); null where a slot it names is unbound, but for
        // the bare target of a pair, which evidence of its own fixes (SlotFrame.Targets).
        internal readonly BoundType? FrameType(BoundType pattern) => this.InView(this.FrameImage(pattern));

        // FrameType before the view forms it: an application of an associated Type stays one, at the callee's own Origins, which the call has not solved. A recursion's are the caller's
        // too, so its view would answer by what the caller's premises say of the caller's Origins (CollectProjections asks the premises itself).
        internal readonly BoundType? FrameImage(BoundType pattern)
            => this.Binding.DeclaredImage(
                pattern,
                SubstitutionOf(this.SlotOwner, this.DeclaringType, this.Types, this.Lengths) with { Self = this.Self, Targets = this.Frame.IsSet ? this.Frame.Targets : default },
                this.View);

        // SPEC 10.8: whether nothing stands yet at a slot, or at a pair's bare target, that the pattern names: the one question of every
        // stage that binds only what the stages before it left unbound.
        internal readonly bool IsOpen(BoundType pattern) => this.FrameType(pattern) is null;

        // The pattern with the solution substituted, or null while it holds an unbound slot.
        internal readonly BoundType? Type(BoundType pattern)
            => this.Form(pattern, this.Types, this.Lengths);

        // The expected call signature S of a waiting callable at `pattern` (Binding.ExpectedCallSignature), as Type forms it.
        internal readonly BoundType? ExpectedSignature(BoundType pattern) => this.Binding.ExpectedCallSignature(this.Binder, pattern);

        // Whether every own slot is bound.
        internal readonly bool IsComplete()
        {
            var own = CallOwnSlots(this.Binder);
            for (var i = 0; i < own.Count; i++)
            {
                if (own[i] is LengthParameterKoto ? this.Lengths[i] is null : this.Types[i] is null)
                {
                    return false;
                }
            }

            return true;
        }

        // SPEC 10.5.1 (D4): whether the result holds a Type or Semantics slot that neither evidence nor a waiting callable fixes with
        // no outer expectation (OpenWaitingSlots), for a call and a Case construction alike; a construction's result holds all its
        // slots (FnSig.ResultHoldsEverySlot). Origin slots are not counted.
        internal readonly bool ResultHoldsUnsolved()
        {
            var unsolved = this.Binding.RentSlotSet(CallSlotCount(this.Binder));
            try
            {
                this.Binding.UnsolvedSlots(this.Call, this.Signature, this.Types, this.Lengths, this.Mapping, ref unsolved);
                var open = new OpenWaitingSlots(ref unsolved, this);
                for (var i = 0; i < this.Mapping.Length; i++)
                {
                    this.Binding.TakeWaiting(PartAt(this.Call, i), this.Binding.ParameterOf(this.Signature, this.Mapping[i])!, this.SlotOwner, open);
                }

                return !unsolved.IsEmpty &&
                    (this.Signature.ResultHoldsEverySlot || (HirTables.Symbol(this.Function)?.Type is { } result && this.Binding.MentionsSlots(result, this.SlotOwner, unsolved)));
            }
            finally
            {
                this.Binding.ReturnSlotSet(unsolved);
            }
        }

        // SPEC 14.9.2 step 3, 10.2.1: the Type the waiting call has when it is resolved with no expected result, where the Types its
        // arguments' literals and waiting calls take alone (AskAlone) bind its result's slots, the literals' defaults first (OwnTypeSteps);
        // null where one stays open or two of one step do not agree, as when the call binds them (InferGathered). A structure: an Origin it names is the callee's, which only the call's own solve gives. A query: the frame is left as
        // it was. An argument's place holds the parts that its sources deliver there (AddResultPart), as an operand's does (Binding.AloneType);
        // a prepared one has its Type. Every place is asked before the snapshot opens (InferCtxt: a frame is seeded and returned only with no
        // snapshot open): a part's answer may be a selection of its own, which rents frames.
        internal readonly BoundType? AloneType()
        {
            var binding = this.Binding;
            var (asked, wholes, rows) = (binding.aloneTypes.Count, binding.wholes.Count, binding.aloneTypes);
            var start = binding.positionParts.Count;
            for (var i = 0; i < this.Mapping.Length; i++)
            {
                // A parameter without a Type is no evidence, as in every trial (ParameterOf): its place is not asked.
                if (PartAt(this.Call, i).Node is { } argument && binding.ParameterOf(this.Signature, this.Mapping[i]) is { } pattern)
                {
                    binding.AddResultPart(argument);
                    this.AskAlone(start, pattern);
                    binding.ClosePosition(start);
                }
            }

            for (; binding.OpenWhole(wholes) is { } slot; binding.ClosePosition(start))
            {
                this.AskPlace(start, slot);
            }

            binding.wholes.RemoveRange(wholes, binding.wholes.Count - wholes);
            var trial = binding.infer.Snapshot();
            try
            {
                for (var literal = true; ; literal = false)
                {
                    for (var i = asked; i < rows.Count; i++)
                    {
                        rows[i] = rows[i] with { Open = rows[i].Literal == literal && this.IsOpen(rows[i].Pattern) };
                    }

                    for (var i = asked; i < rows.Count; i++)
                    {
                        if (rows[i].Open && !binding.Infer(rows[i].Pattern, rows[i].Alone, this.Solve, this.Frame, inferOrigins: true, lengths: true, relateLater: true))
                        {
                            return null;
                        }
                    }

                    if (!literal)
                    {
                        break;
                    }
                }

                return binding.ResultPattern(this.Binder) is { } result ? this.FrameType(result) : null;
            }
            finally
            {
                binding.infer.Rollback(trial);
                binding.aloneTypes.RemoveRange(asked, binding.aloneTypes.Count - asked);
            }
        }

        // SPEC 15.3.6, 10.8: a Callable proof that fails only because a slot holds the open region of an argument's own per-call Origin,
        // and holds once that per-call Origin stands in for it, is no inapplicability: the argument is reported after selection. One that stands
        // at a required input over a fixed Origin misses nothing (FitPerCall): without a value of the solve it is a region of the call, which the
        // selected call's judgment of the Callable bounds by that Origin (PLAN G3372, G3406, G3030).
        internal readonly bool PerCallCallables(Span<BoundArgumentOperation> marks)
        {
            var count = CallOwnSlots(this.Function).Count;
            var restored = this.Binding.typeScratch.Rent(count);
            try
            {
                this.Types[..count].CopyTo(restored);
                var marked = this.StandIns(restored.AsSpan(0, count), marks);
                if (!marked || this.Prove(restored.AsSpan(0, count), false) != ConstraintProof.Proven)
                {
                    for (var i = 0; i < marks.Length && marked; i++)
                    {
                        marks[i] = marks[i] with { MissingOrigin = false };
                    }

                    return false;
                }

                return true;
            }
            finally
            {
                this.Binding.typeScratch.Return(restored, clearArray: true);
            }
        }

        // G1128 (SPEC 10.8 as revised, 15.3.5, 15.3.6; design R1.3 (a), (e)): after the evidence pass, each slot not fixed with more than
        // one distinct binding (B's rent condition of 11-21 04:12 as F's ruling 38 narrows it; SlotFrame.BindsDistinctTypes), or whose Origins the
        // expected result may bound beside its one Type (ResultBounds; PLAN G3966), or that a part of the call waits for (Waited; PLAN G4065), takes its
        // skeleton (SlotSkeleton), whose slot variables each binding bounds at its composed polarity through CollectOriginInference, the
        // one composition, and whose well-formedness bounds them as a solution's; the call's one solve gives their values
        // (RestoreSlotValues). Any other slot whose bindings are one Type keeps it at any polarity: every variable's bounds would be that binding's
        // Origins, so the solve would give that binding (R1.3 (e)'s shortcut theorem). A slot whose skeleton holds no variable (bindings
        // that differ in no Origin the evidence fixed) keeps its Type. Past MaxSlotVariables the call is
        // the located limit, never a shared key.
        internal void OpenSlotVariables()
        {
            var binding = this.Binding;
            var waited = this.Waited();
            if (waited is not null)
            {
                var opened = this.KeptInference();
                opened.Reopens = !this.FirstSolve;
                if (this.FirstSolve)
                {
                    opened.Opened.Clear();
                    opened.OpensRegion.Clear();
                }
            }

            // PLAN G2342: the call's evidence variables (EvidenceVariable, minted by its evidence walk) are slot variables of its solve.
            if (this.Call is { } call && binding.EvidenceVariableCount(call) is > 0 and var evidence)
            {
                var opening = this.BeginInference();
                opening.SlotVariableCount = Math.Max(opening.SlotVariableCount, evidence);
                if (evidence > MaxSlotVariables)
                {
                    binding.Record(this.Call, BindingRequirement.Unsupported, []);
                    waited?.Return(binding);
                    return;
                }
            }

            for (var g = 0; g < Math.Min(CallSlotCount(this.Binder), this.Types.Length); g++)
            {
                var head = this.Frame.Bindings(g);
                var waits = waited is { } names && names.Opens(g) && g < CallOwnSlots(this.Binder).Count;
                if (this.FixedSlot(g) || this.Types[g] is not { } type || !(type.CarriesOrigin || CarriesOrigin(head)) || !((waits && head is not null) || this.Frame.BindsDistinctTypes(g) || this.ResultBounds(g)))
                {
                    // PLAN G2342 (SPEC 15.6.4 step 3): a slot whose one binding names an evidence variable is a solution of the same solve,
                    // well formed as a skeleton is; no callee writes it, so no end of it is a declared one, and no condition of a conformance bounds it (10.8).
                    if (this.OriginInference is { SlotVariableCount: > 0 } solve && this.Types[g] is { } held && binding.NamesSlotVariable(held, solve))
                    {
                        binding.CollectInputPremises(null, held, null, solve, this.Call, default, null);
                    }

                    continue;
                }

                var inference = this.BeginInference();
                if (binding.SlotSkeleton(type, head, waits, this.Call, inference, g) is not { } skeleton)
                {
                    continue;
                }

                binding.slotCollectMemo = binding.slotCollectTable;
                try
                {
                    // Oldest first, in the arguments' order, so dev's record location is kept (R1.3 (i)).
                    CollectOldestFirst(binding, head, skeleton, inference, this.Call);
                }
                finally
                {
                    binding.slotCollectMemo = null;
                    binding.slotCollectTable.Clear();
                }

                binding.CollectInputPremises(null, skeleton, null, inference, this.Call, default, null); // SPEC 15.6.4 step 3: the solution is well formed; no condition of a conformance bounds it (10.8), as above.
                this.Frame.SetType(g, skeleton);
                if (inference.SlotVariableCount > MaxSlotVariables)
                {
                    binding.Record(this.Call, BindingRequirement.Unsupported, []);
                    break;
                }
            }

            waited?.Return(binding);

            static void CollectOldestFirst(Binding binding, SlotBinding? node, BoundType skeleton, OriginInference inference, QuerySite site)
            {
                if (node is not null)
                {
                    CollectOldestFirst(binding, node.Next, skeleton, inference, site);
                    binding.CollectOriginInference(skeleton, node.Type, inference, site, node.Polarity);
                }
            }

            // Whether some binding writes an Origin (a pair layer's in one binding and the original's implicit `o` in another included).
            static bool CarriesOrigin(SlotBinding? node)
            {
                for (; node is not null; node = node.Next)
                {
                    if (node.Type.CarriesOrigin)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        // The declared result with each skeleton at its slot's places. Any other slot has its Type there with `static` for each Origin (TyCtxt.Erase), which no
        // solve values: in a recursive call that Type may name the callee's own Origins as the caller's. So has the target of a pair that a waiting part binds
        // (SlotFrame.Targets). A result of another structure than the expected Type
        // (ResultMisfits), such as a Closure at a Function Type, has no place in it: as declared.
        internal readonly BoundType SkeletonResult(BoundType declared)
            => this.ResultMisfits || this.OriginInference is not { SlotVariableCount: > 0 } inference ? declared : this.InView(this.Erasing(declared, inference)) ?? declared;

        // SPEC 6.5.2, 10.5.4, 15.6.4 step 3: the declared result as the solve of the Origins reads it (AddResultBounds). A Case construction is solved once,
        // before a waiting callable binds its slot F, and reads such a slot as Unit, which stores no Origin; a call, tried again over F's Type, has none (null).
        internal readonly BoundType? SolvedResult(BoundType declared)
        {
            if (this.Construction is null || this.IsComplete())
            {
                return this.FrameType(declared);
            }

            var waiting = this.Binding.infer.Snapshot();
            for (var g = 0; g < this.Types.Length; g++)
            {
                if (this.Types[g] is null)
                {
                    this.Frame.SetType(g, BoundType.Unit);
                }
            }

            var image = this.FrameImage(declared);
            this.Binding.infer.Rollback(waiting);
            return this.InView(image);
        }

        // `declared` as the callee writes it (FrameImage), a slot's Type that names the callee's own Origins with `static` for each: in a recursive call they are the caller's there (CollectProjections).
        internal readonly BoundType? CalleeImage(BoundType declared) => this.Erasing(declared, null);

        // `declared` over the frame (FrameImage), a slot's Type with `static` for each Origin where it names no variable of `inference`, or, without one, where it names the callee's own Origins.
        internal readonly BoundType? Erasing(BoundType declared, OriginInference? inference)
        {
            var trial = this.Binding.infer.Snapshot();
            try
            {
                for (var g = 0; g < CallOwnSlots(this.Binder).Count; g++)
                {
                    if (this.Types[g] is { CarriesOrigin: true } held && Erases(this.Binding, this.Binder, held, inference))
                    {
                        this.Frame.SetType(g, this.Binding.types.Erase(held));
                    }

                    if (this.Frame.Targets[g] is { CarriesOrigin: true } target && Erases(this.Binding, this.Binder, target, inference))
                    {
                        this.Frame.SetTarget(g, this.Binding.types.Erase(target));
                    }
                }

                return this.FrameImage(declared);
            }
            finally
            {
                this.Binding.infer.Rollback(trial);
            }

            static bool Erases(Binding binding, Koto binder, BoundType type, OriginInference? inference)
                => inference is null ? binding.Quantifies(type, binder) : !binding.NamesSlotVariable(type, inference);
        }

        // G1128 (R1.3 (e) 3): after the call's solve, each skeleton and the constructed Type take their variables' values (SubstituteSlotVariables) and the
        // inference keeps them in place of its variables (SettleSlotVariables). The root rows are not contributed again: no reader takes a root row's
        // Type after the solve (the judgment derives it from the operation's).
        internal void RestoreSlotValues(ReadOnlySpan<BoundOrigin> slotValues)
        {
            if (this.OriginInference is not { SlotValueCount: > 0 } inference)
            {
                return;
            }

            if (this.Constructor && this.DeclaringType is { } constructed)
            {
                this.DeclaringType = this.Binding.SubstituteSlotVariables(constructed, inference, slotValues);
            }

            for (var g = 0; g < Math.Min(CallSlotCount(this.Binder), this.Types.Length); g++)
            {
                if (this.Types[g] is { } skeleton && this.Binding.SubstituteSlotVariables(skeleton, inference, slotValues) is var solved && !ReferenceEquals(solved, skeleton))
                {
                    this.Frame.SetType(g, solved);
                }
            }

            this.Binding.SettleSlotVariables(inference, slotValues);
        }

        // J2 (SPEC 10.5.1, 10.8, 15.3.6; the owner's O-358 (a), O-362 (a), F's ruling 3; PLAN G936, G942, G944, G441): a part that waits is a binding of what its
        // position names. A callee variable there that no Constraint of the callee reads (CollectPositionNames; O-368 (a)) is bounded by the waiting part's check as well as
        // by each upper bound the solve holds (an evidence's fit, a premise, a clause), so the call opens it as its region; each relation is then judged after selection at
        // its own source (JudgeSelectedCall, the waiting part's completion, the uses of the result) and ownership analysis solves the region with the
        // body's other regions: with covariant uses exactly the meet of the bounds (SPEC 15.2.2). The variables that wait are published to the solve
        // (OriginInference.OpensRegion): here an Origin parameter or per-call input (SPEC 15.3.4) that no evidence fixes or bounds from below (OriginInference.Openable), once
        // every variable is discovered; those of a Type slot, one for each covariant place (SkeletonOrigin), as its skeleton is formed (OpenSlotVariables), whose
        // structure and Semantics stay the evidence's, so applicability and ranking are unchanged and no candidate is solved twice.
        // The solve writes each as `(E and region)`, SPEC 15.3.6's candidate with the region for the bounds not known yet, or as the region alone where E differs by case or
        // is none (WriteCallValues). E is kept in the candidate's openings (OriginInference.Opened), which start empty at its first solve. A candidate without a waiting
        // position (HasWaitingPosition, the rows CollectPositionNames reads) reads nothing more.
        internal readonly void OpenWaited()
        {
            if (this.Waited() is not { } names)
            {
                return;
            }

            for (var v = 0; this.OriginInference is { } solve && v < solve.Variables.Count; v++)
            {
                var variable = solve.Variables[v];
                if (solve.Openable(variable) && names.Opens(OriginNameIndex(this, variable.Origin)))
                {
                    solve.OpensRegion.Add(variable.Origin);
                }
                else if (!solve.SolvesSlotVariable(variable.Origin))
                {
                    solve.OpensRegion.Remove(variable.Origin);
                }
            }

            names.Return(this.Binding);
        }

        // J2: the names the candidate's positions without evidence give (CollectPositionNames), rented for one half of the opening; none
        // without a waiting position (HasWaitingPosition).
        internal readonly WaitedNames? Waited()
        {
            if (!this.Binding.HasWaitingPosition(this))
            {
                return null;
            }

            var count = OriginNameCount(this.Binder);
            var (waiting, blocked) = (this.Binding.RentSlotSet(count), this.Binding.RentSlotSet(count));
            this.Binding.CollectPositionNames(this, ref waiting, ref blocked);
            return new(waiting, blocked);
        }

        // Each operation's parameter Type with the solution substituted, where it is complete; its source and adapted Types stay.
        internal readonly void CompleteOperationTypes(Span<BoundArgumentOperation> operations)
        {
            for (var i = 0; i < operations.Length; i++)
            {
                if (operations[i] is { Made: true } operation &&
                    this.Type(this.Binding.ParameterOf(this.Signature, operation.ParameterIndex)!) is { } completed)
                {
                    operations[i] = operation with { ParameterType = completed };
                }
            }
        }

        // SPEC 10.8: the Constraints and premises whose judgment needs an unsolved slot are not judged.
        internal readonly ConstraintProof Prove(ReadOnlySpan<BoundType?> slots, bool incomplete, SlotSet unbound = default)
        {
            var binding = this.Binding;
            var function = this.Function;
            var constructor = function.IsConstructor;
            var arguments = constructor ? this.Types[..CallSlotCount(function)] : slots;
            binding.BeginProof(this.Site); // A candidate's applicability is one conjunction (DECISIONS BU-22), judged at its call.
            var closedOwner = this.DeclaringType is { } declaringType
                ? (constructor ? binding.ConstructionType(function, declaringType, this.Types) : declaringType) : null;
            var kept = this.Kept is [{ } state] ? state : null; // A candidate that opened nothing holds no region of its call (G944).
            var bindings = new CandidateBindings(
                function, HirTables.Symbol(function)!, this.Substitution(arguments), this.DeclaringType, closedOwner, unbound, constructor)
            {
                Call = kept is null ? null : this.Call,
                Opened = this.View.ReadsNoOrigin ? null : kept,
            };
            var asking = binding.openingCall;
            binding.openingCall = this.View.ReadsNoOrigin || constructor ? asking : this.Call; // The selected row asks once more what its opened receiver was asked.
            var rests = default((int Rank, ICheckCause? Limit));
            var proof = binding.StepFiveConjunction(bindings, this.View, incomplete, this.SlotOwner, ref rests);
            binding.openingCall = asking;

            // The trial's alone until PLAN G375.
            proof = binding.JoinPart(proof, binding.CheckSignatureTypeConstraints(function, QuerySite.Nested), ref rests);
            binding.ScopeReads.Limit = rests.Limit;
            var fact = LimitAlone(binding.ProofCause(proof)) is null ? binding.ProofFact(proof) : null; // A limit takes precedence.
            var clause = binding.ProofClause(proof); // G351a: at the trial's verdict.
            proof = binding.EndProof(proof);
            if (fact is not null)
            {
                fact.Epoch = binding.frameEpoch; // The candidate trial's frame, whose consumer explains it (CallableOriginFailure).
            }

            binding.trialUnknown = fact;
            binding.trialClause = clause is { } trial ? trial with { Epoch = binding.frameEpoch } : null;
            return proof;
        }

        // SPEC 7.7.4, 10.7, 10.8, 15.3.6: whether `argument` is decided by its per-call stand-in (FitPerCall), a fact of the solve: an
        // implementation erased at the common Function Type, a function group or a Closure or Function Item value, whose own per-call
        // input left an open region in `type`. Any other argument keeps its fit (FitArgument): a Function value's fit is structural and
        // judged after selection (DECISIONS R4-M155), an anonymous function written in the call is completed by the selected candidate.
        internal readonly bool HasPerCallStandIn(in ArgumentPart argument, BoundType type)
        {
            var core = Core(argument);
            return type.Kind == BoundTypeKind.Function &&
                (this.Binding.KindOf(core) == PartKind.Reference || BoundTypeOf(core) is { Kind: BoundTypeKind.Closure or BoundTypeKind.FunctionItem }) &&
                this.Binding.PerCallStandIn(type, argument.Node!, type) is not null;
        }

        // SPEC 10.7, 10.8, 15.3.6: an argument with a per-call stand-in (HasPerCallStandIn) fits once its per-call input is instantiated at
        // a required input over a fixed Origin and no open region of it remains, or else only through its own per-call Origin, which is
        // reported after selection.
        internal readonly CandidateApplicability FitPerCall(Koto argument, BoundType type, out BoundArgumentOperation operation)
        {
            var binding = this.Binding;
            var node = KotoHelper.UnwrapParentheses(argument);
            operation = default;
            var selection = CallSelection.NoneApplicable;
            if (binding.PerCallStandIn(type, argument, type, true) is { } instantiated && binding.PerCallStandIn(instantiated, argument, type) is null &&
                (selection = this.CallableAt(node, instantiated)) == CallSelection.Selected)
            {
                binding.InstantiateOpenOrigins(this.Frame, CallOwnSlots(this.Function).Count, argument, type);
                operation = new(argument, HirTables.TypeOf(node), instantiated, ArgumentOperationKind.Value, ArgumentAdaptation.Erasure);
                return CandidateApplicability.Applicable;
            }

            // SPEC 10.5.1: a group that is ambiguous at the instantiated S does not check there, and no Origin is what it misses.
            if (selection != CallSelection.Ambiguous && binding.PerCallStandIn(type, argument, type) is { } standIn && this.CallableAt(node, standIn) == CallSelection.Selected)
            {
                operation = new(argument, HirTables.TypeOf(node), type, ArgumentOperationKind.Value, ArgumentAdaptation.Erasure, MissingOrigin: true);
                return CandidateApplicability.Applicable;
            }

            return CandidateApplicability.Inapplicable;
        }

        // The binder's input Origins: none when the call solves no Origins (its input scratch is empty), else every input of the binder,
        // which the call's width covers (RequireOriginWidths).
        internal readonly Span<BoundOrigin> InputSpan() => this.Inputs.IsEmpty ? this.Inputs : this.Inputs.Slice(0, InputOriginCount(this.Binder));

        // SPEC 8.2.3 (PLAN G3450): a part of the call takes the one form that its Type has in the call's view here, where the solution makes it, so every
        // reader of the part meets that form: its evidence, its argument's fit, the choice between two candidates, the selected operation, the published
        // result and the premises that it owes. A maker whose image another view reads (a conformance's requirement, DeclaredImage) gives none, and the
        // call's bindings stay as written (FixCallSlots): the retention judge knows the call's own choice by them (OwnParameters).
        private readonly BoundType? InView(BoundType? image) => image is null ? null : this.Binding.ClassForm(image, this.View, out _);

        // The pattern under the candidate's substitution, over `types` and `lengths`, its slots as solved or an open slot's atom (OpenType). SPEC 8.2.3, 15.3.6,
        // 8.15.2 (PLAN G3388): an identity reads a region of the call at the value that the call's solve gave it. That is the region's published value once the
        // candidate is selected (IdentityEnd), and a trial publishes none; so a projection that stays open is formed again with each region at its one value
        // in every case (EntryIn). A region that has none, or whose value differs by case, stays the region.
        private readonly BoundType? Form(BoundType pattern, ReadOnlySpan<BoundType?> types, ReadOnlySpan<BoundLength?> lengths)
        {
            var (binding, width) = (this.Binding, this.Origins.Length);
            var type = binding.CallType(pattern, this.Binder, types, this.View, this.Self, this.Origins, this.Inputs, this.DeclaringType, lengths, this.Call);
            if (type is not { NamesAssociatedProjection: true } || this.Kept is not [{ Opened.Count: not 0 } solved])
            {
                return this.InView(type);
            }

            var (columns, image) = (binding.originScratch.Rent(width + this.Inputs.Length), new SolvedRegionImage(solved));
            try
            {
                for (var i = 0; i < width + this.Inputs.Length; i++)
                {
                    columns[i] = (i < width ? this.Origins[i] : this.Inputs[i - width]) is { } origin ? binding.MeetImage(origin, ref image, out _) : null!;
                }

                return this.InView(binding.CallType(pattern, this.Binder, types, this.View, this.Self, columns.AsSpan(0, width), columns.AsSpan(width, this.Inputs.Length), this.DeclaringType, lengths, this.Call));
            }
            finally
            {
                binding.originScratch.Return(columns, clearArray: true);
            }
        }

        // Asks the parts at the open position from `start` on for the Type they take alone (AskPlace) where no evidence fixed `pattern`, at
        // the position or, where they are literals of the pattern's shape, at their places; those that a slot takes whole are recorded, one
        // place from every argument (OpenWhole). No frame is written.
        private readonly void AskAlone(int start, BoundType pattern)
        {
            var binding = this.Binding;
            var end = binding.positionParts.Count;
            var target = binding.LiteralInputType(pattern);
            var shaped = binding.PartsShape(start, end) is not null;
            if (start == end || !this.IsOpen(target) || (shaped && target.Kind == BoundTypeKind.TargetProjection))
            {
                return; // SPEC 10.8: a place whose sources are all Never supplies nothing; nor does a Tuple or array literal at a pair's bare target (InferComposite).
            }

            var whole = target.Kind == BoundTypeKind.Parameter;
            var places = whole ? 0 : binding.EvidencePlaces(start, end);
            for (var i = 0; i < places; i++)
            {
                this.AskAlone(end, binding.AddEvidencePlace(start, end, i, target) ?? target);
                binding.ClosePosition(end);
            }

            if (whole && shaped)
            {
                for (var i = start; i < end; i++)
                {
                    binding.wholes.Add((target, binding.positionParts[i].Node!));
                }
            }
            else if (places == 0)
            {
                this.AskPlace(start, pattern);
            }
        }

        // Asks the one place from `start` on (FormAlone; aloneTypes): the Type that its literals give at the pattern a literal meets, one
        // that its calls give at the pattern itself, an owner value borrowed at `ref/U` (as AdaptPart adapts it when it binds).
        private readonly void AskPlace(int start, BoundType pattern)
        {
            var binding = this.Binding;
            var own = binding.ownTypeParts.Count;
            if (binding.FormAlone(start, this.Scope, this.Call) is { } alone)
            {
                var literal = true;
                for (var i = own; i < binding.ownTypeParts.Count; i++)
                {
                    literal &= IsUnfittedLiteral(binding.ownTypeParts[i].Part);
                }

                pattern = literal ? binding.LiteralInputType(pattern) : alone.SafeReferent is null ? binding.ExpectedTypeOf(pattern) : pattern;
                if (!IntegerAtWrapping(pattern, alone))
                {
                    binding.aloneTypes.Add((pattern, alone, literal, false));
                }
            }

            binding.CloseOwnTypes(own);
        }

        // Whether the callable value converts to the common Function Type (SPEC 7.7.4): a function group by its own selection there.
        private readonly CallSelection CallableAt(Koto node, BoundType type)
        {
            var binding = this.Binding;
            if (HirTables.TypeOf(node) is not { } actual)
            {
                return binding.SelectReferenceAt(node, HirTables.Symbol(node)!, type, this.View);
            }

            return binding.ErasureSignatureFits(actual, type, node, this.View) ? CallSelection.Selected : CallSelection.NoneApplicable;
        }

        // SPEC 15.3.6 (PLAN G3966): whether the call's fit to the expected Type may bound an Origin inside the own slot `slot` otherwise than its one Type does: the
        // declared result names the slot, a pair's part too, inside another Type (a bare `T` or `s/T` asks of the slot's Type only what its own fit asks), and
        // either it is not the expected Type as it stands or no argument has bound the slot, which may then wait (J2).
        private readonly bool ResultBounds(int slot)
        {
            if (this.ResultPattern is not { } result || this.Expected is not { CarriesOrigin: true } || this.ResultMisfits || slot >= CallOwnSlots(this.Binder).Count ||
                OwnSlot(result, this.SlotOwner) == slot ||
                (this.Frame.Bindings(slot) is not null && this.FrameType(result) is { } given && this.Binding.IdentityProven(given, this.Expected, this.View, out _)))
            {
                return false;
            }

            var one = this.Binding.RentSlotSet(CallSlotCount(this.Binder));
            one.Add(slot);
            var named = this.Binding.MentionsSlots(result, this.SlotOwner, one);
            this.Binding.ReturnSlotSet(one);
            return named;
        }

        // Whether the Type slot `slot` is fixed before any evidence (FixCallSlots, a Case's seeding): an explicit Type argument, or a
        // constructor's or a Case's slot that its declaring Type, qualifier or expected Type gives, unless the seeding left it open
        // (FixedSlots.Fixes), whatever Type its binding is; never in a solution without fixed bindings (a selected call's, whose Fixed is
        // empty), though its frame keeps its candidate's.
        private readonly bool FixedSlot(int slot)
            => this.Fixed.Fixes(slot);

        // A slot's own validity: a length is Unknown while unbound; a Type slot is checked when bound and Proven when it is unbound only
        // because it is unsolved.
        // Replaces the open regions of each slot's callable whose S holds one, marking its holder where one stands at S's own per-call input;
        // whether it marked one.
        private readonly bool StandIns(Span<BoundType?> slots, Span<BoundArgumentOperation> targets)
        {
            var binding = this.Binding;
            var marked = false;
            for (var f = 0; f < CallSlotCount(this.Binder); f++)
            {
                if (this.Types[f] is not { } bound || !binding.TryCallableSlot(this.Binder, f, bound, this.Scope, out var stated, out _, out _) ||
                    this.Type(this.Pattern(stated!)) is not { } required)
                {
                    continue;
                }

                var (i, _, source) = this.HolderOf(f);
                if (binding.PerCallStandIn(required, source, required) is null)
                {
                    continue;
                }

                for (var g = 0; g < slots.Length; g++)
                {
                    if (slots[g] is { } solution)
                    {
                        slots[g] = binding.ReplaceOpenOrigins(solution, source, required);
                    }
                }

                if (binding.PerCallStandIn(binding.ReplaceOpenOrigins(required, source, required, true), source, required) is not null)
                {
                    targets[i] = targets[i] with { MissingOrigin = true };
                    marked = true;
                }
            }

            return marked;
        }
    }

    // An atom at the one value that the open trial's solve gave it in every case (OriginInference.EntryIn), any other as it is.
    private readonly struct SolvedRegionImage(OriginInference solved) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => solved.EntryIn(atom, BorrowPattern.None) is { Cases.IsEvery: true } entry ? entry.Origin : atom;
    }
}
