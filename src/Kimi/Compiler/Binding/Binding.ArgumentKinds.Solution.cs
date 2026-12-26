// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 14.9.2 step 3: the Types that places of a waiting call's arguments take alone, each with its place's pattern, asked before they
    // are matched (SlotSolution.AloneType); each reader removes its own range, since asking a part may ask its own arguments.
    private readonly List<(BoundType Pattern, BoundType Alone)> aloneTypes = new();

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
            Callee = evaluation.Callee,
            ReceiverPath = evaluation.Target.Receiver is null ? null : evaluation.Target.BasePath,
            ExplicitTypes = evaluation.ExplicitTypes.AsSpan(0, evaluation.ExplicitCount),
            ExplicitLengths = evaluation.ExplicitLengths.AsSpan(0, evaluation.ExplicitCount),
            Scope = evaluation.Scope,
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

    // SPEC 6.5.2, 10.8.1: a Case construction's solution: the enum owns its slots and binds its Origins; it has no Self, declaring Type,
    // explicit Type argument or input Origin, and its Type is never inferred apart from its slots. A Case without payload has no call,
    // and its Mapping is empty, so no reader reaches it; `use`, the construction, is where its Origins are solved in either form.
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
            Signature = new(enumCase),
            Scope = scope,
            Frame = frame,
            Origins = origins,
            Inputs = [],
            FixedConstruction = true,
            FirstSolve = true, // Its one solve, its `kept` slot rented fresh (as a value call's): J2 writes `(E and region)` (BU-223 D1).
        };

    // SPEC 15.3.6, 15.6.4 steps 1, 3 (J2, DECISIONS BU-223; PLAN G2808 piece 3): the one step list of a call's Origin solve, after its
    // inputs' premises (CollectPositionPremises): the binder's declared relations, then the callee's result premises (AddResultBounds) or
    // what the constructed enum's formation needs beside its clauses (CollectFormationBounds), then the Origin parameters that wait (SlotSolution.OpenWaited), then the solve (SolveCall), whose values
    // replace the slot variables (G1128 R1.3 (e)), then J2's Type slots' half over those values (OpenWaitedSlots): the whole opening. Its
    // callers: a candidate's solve (SolveLate) and a Case construction's (SolveConstructionOrigins; SPEC 15.6.4, 10.8.1: a
    // construction is a call; an enum carries no result premises). Each call's judgment then records the openings (RecordOpenings) and
    // fixes the call's regions after its last relation (FixCallRegions).
    private void SolveCallOrigins(ref SlotSolution solution)
    {
        if (solution.OriginInference is { } collected)
        {
            this.CollectDeclaredRelations(collected, solution.DeclaringType, solution.Pairs);
            if (solution.Binder is FunctionKoto function && CarriesResultPremises(function))
            {
                this.AddResultBounds(function, collected, solution.DeclaringType, solution.Pairs, solution.FrameType(HirTables.Symbol(function)!.Type!));
            }
            else if (solution.Binder is EnumKoto && solution.Call is { } construction)
            {
                this.CollectFormationBounds(collected, construction, solution.Pairs);
            }

            this.CollectPositions(collected, solution);
        }

        solution.OpenWaited(); // J2: the Origin parameters' half, once every variable is discovered.
        // G1128 R1.3 (e) 2: the slot variables' values, a span of the width measured at the slot step, for this solve only (the common
        // path rents nothing).
        var slotCount = solution.OriginInference?.SlotVariableCount ?? 0;
        var slotValues = this.originScratch.Rent(slotCount);
        try
        {
            if (solution.OriginInference is { } solved)
            {
                this.SolveCall(solved, solution.Origins, solution.Inputs, slotValues.AsSpan(0, slotCount));
            }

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
        internal Koto? Callee; // Its written callee (CallEvaluation.Callee), as Receiver.
        internal BoundMemberPath? ReceiverPath; // Its base path to the declaring Type; null for none and for a call without a receiver.
        internal ReadOnlySpan<BoundType?> ExplicitTypes;
        internal ReadOnlySpan<BoundLength?> ExplicitLengths;
        internal FixedSlots Fixed;
        internal BindingScope Scope;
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
        // its openings start empty there (OpenWaited), and a later run keeps them. Every solution that reaches SolveLate carries a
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

        // SPEC 10.8, 15.3.6 (PLAN G1862): the callee's result pattern the call's expected result was read at, an evidence position of
        // J2's opening (CollectPositionNames): set by CollectExpectedResult for this solve's callee; a copy inherits it.
        internal BoundType? ExpectedResult;

        // DECISIONS BU-240 (temporary, removed with (R)): the trial's arguments whose own pattern forms no Type, each unknown in the trial, a
        // wildcard in every later check (UnformedPart adds them; SolveLate and the pass loop skip them). The trial's scratch, rented and
        // returned by TryCandidateCore.
        internal SlotSet Unknown;

        // SPEC 10.1 steps 3 and 4, 10.8: what the readings of one solve's sources share, set by its driver (a trial, SolveConstruction): where
        // the solve's part of `wholes` and of `ownTypes` begins, which the driver removes at its end; whether its late step has begun
        // (SolveLate, InferPayloads); the pattern the expected result is matched at (null without one), the Type it is read as
        // (ExpectedResultRead) and whether it misfits the pattern's structure, which refuses nothing before step 5 (SPEC 10.3); whether its
        // wholes misfit, which is reported once; the argument of the last reading and the evidence mark before it (RestsUnformed); the
        // trial's operations and row, which take the facts of a misfit. A construction has no expected result here, no operations and no row.
        internal int WholesFrom;
        internal int OwnTypesFrom;
        internal bool Late;
        internal BoundType? ResultPattern;
        internal BoundType? Expected;
        internal bool ResultMisfits;
        internal bool WholesMisfit;
        internal int Reading;
        internal (int Writes, int Refused, int OnSplit) Start;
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
        // is `static` (CollectDeclaredRelations, CloseStatics), as a constructor's owner's clauses fix its construction (JoinOwnerBounds). The
        // conditions of the conformances that its Types use, which follow the others (StateConditions), bound none by themselves.
        internal void BeginDeclaredInference()
        {
            if (this.OriginInference is null && this.Binding.StatedClauses(this.Binder) is { Relations: [{ Rule: not OriginPremiseRule.Evidence }, ..] })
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
            => SubstitutionOf(this.Binder, this.DeclaringType, slots, this.Lengths, this.Origins, this.Inputs) with { Self = this.Self, Selectors = this.Frame.IsSet ? this.Frame.Selectors : default };

        // SPEC 10.8, 9.7.1, 8.6.4 (selfcall F1, PLAN G2798): a pattern under the frame's Type and length slots alone, a method's container
        // slots read from the declaring occurrence its frame is seeded from (CallSubstitution.Slot) and a requirement's Self from its
        // column, then normalized in the caller's terms (CallType's order, selfcall SF-18); null where a slot it names is unbound.
        internal readonly BoundType? FrameType(BoundType pattern)
            => this.Binding.DeclaredImage(pattern, SubstitutionOf(this.SlotOwner, this.DeclaringType, this.Types, this.Lengths) with { Self = this.Self }, this.Scope);

        // The pattern with the solution substituted, or null while it holds an unbound slot.
        internal readonly BoundType? Type(BoundType pattern)
            => this.Form(pattern, this.Types, this.Lengths);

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
        // arguments' literals and waiting calls take alone (AskAlone) bind its result's slots; null where one stays open or does not
        // agree. A structure: an Origin it names is the callee's, which only the call's own solve gives. A query: the frame is left as
        // it was. Every place is asked before the snapshot opens (InferCtxt: a frame is seeded and returned only with no snapshot open):
        // a part's answer may be a selection of its own, which rents frames.
        internal readonly BoundType? AloneType()
        {
            var binding = this.Binding;
            var asked = binding.aloneTypes.Count;
            for (var i = 0; i < this.Mapping.Length; i++)
            {
                var start = binding.OpenPosition(PartAt(this.Call, i));
                this.AskAlone(start, binding.ParameterOf(this.Signature, this.Mapping[i])!, asked);
                binding.ClosePosition(start);
            }

            var trial = binding.infer.Snapshot();
            try
            {
                for (var i = asked; i < binding.aloneTypes.Count; i++)
                {
                    var (pattern, alone) = binding.aloneTypes[i];
                    if (this.FrameType(pattern) is null && !binding.Infer(pattern, alone, this.Solve, this.Frame, lengths: true))
                    {
                        return null;
                    }
                }

                var result = this.Binder is FunctionKoto function ? binding.ResultPattern(function) : binding.SelfType(HirTables.Symbol(this.Binder)!);
                return result is null ? null : this.FrameType(result);
            }
            finally
            {
                binding.infer.Rollback(trial);
                binding.aloneTypes.RemoveRange(asked, binding.aloneTypes.Count - asked);
            }
        }

        // SPEC 15.3.6, 10.8: a Callable proof that fails only because a slot holds the open region of an argument's own per-call Origin,
        // and holds once that per-call Origin stands in for it, is no inapplicability: the argument is reported after selection. An
        // instantiation at a required input over a fixed Origin is the call's solve's (PLAN G2342: its evidence variables are valued there).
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
                    for (var i = 0; i < PartCount(this.Call) && marked; i++)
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
        // one distinct binding (B's rent condition of 11-21 04:12 as F's ruling 38 narrows it; SlotFrame.BindsDistinctTypes) takes its
        // skeleton (SlotSkeleton), whose slot variables each binding bounds at its composed polarity through CollectOriginInference, the
        // one composition, and whose well-formedness bounds them as a solution's; the call's one solve gives their values
        // (RestoreSlotValues). A slot whose bindings are one Type keeps it at any polarity: every variable's bounds would be that binding's
        // Origins, so the solve would give that binding (R1.3 (e)'s shortcut theorem). A slot whose skeleton holds no variable (bindings
        // that differ in no Origin the evidence fixed, such as raw Origins, SPEC 5.7) keeps its Type. Past MaxSlotVariables the call is
        // the located limit, never a shared key.
        internal void OpenSlotVariables()
        {
            var binding = this.Binding;

            // PLAN G2342: the call's evidence variables (EvidenceVariable, minted by its evidence walk) are its first slot variables.
            if (this.Call is { } call && binding.EvidenceVariableCount(call) is > 0 and var evidence)
            {
                var opening = this.BeginInference();
                opening.SlotVariableCount = Math.Max(opening.SlotVariableCount, evidence);
                if (evidence > MaxSlotVariables)
                {
                    binding.Record(this.Call, BindingRequirement.Unsupported, []);
                    return;
                }
            }

            for (var g = 0; g < Math.Min(CallSlotCount(this.Binder), this.Types.Length); g++)
            {
                if (this.FixedSlot(g) || !this.Frame.BindsDistinctTypes(g) || this.Frame.Bindings(g) is not { } head || !CarriesOrigin(head))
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
                var opened = inference.SlotVariableCount;
                var skeleton = binding.SlotSkeleton(head, this.Frame.BindsCovariantly(g), this.Call, inference);
                if (inference.SlotVariableCount == opened)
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
                    return;
                }
            }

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

        // G1128 (R1.3 (e) 3): after the call's solve, each skeleton takes its variables' values (SubstituteSlotVariables) and the
        // inference keeps them in place of its variables (SettleSlotVariables); false when no slot held a variable.
        internal bool RestoreSlotValues(ReadOnlySpan<BoundOrigin> slotValues)
        {
            if (this.OriginInference is not { SlotVariableCount: > 0 } inference)
            {
                return false;
            }

            var restored = false;
            for (var g = 0; g < Math.Min(CallSlotCount(this.Binder), this.Types.Length); g++)
            {
                if (this.Types[g] is { } skeleton && this.Binding.SubstituteSlotVariables(skeleton, inference, slotValues) is var solved && !ReferenceEquals(solved, skeleton))
                {
                    this.Frame.SetType(g, solved);
                    restored = true;
                }
            }

            this.Binding.SettleSlotVariables(inference, slotValues);
            return restored;
        }

        // J2 (SPEC 10.5.1, 10.8, 15.3.6; the owner's O-358 (a), O-362 (a), F's ruling 3; PLAN G936, G942, G944, G441): a callee variable
        // that a position without evidence names, not read by a Constraint of the callee there (CollectPositionNames; O-368 (a)), and that
        // no evidence fixes or bounds from below (OriginInference.Openable; BindsCovariantly below), a Type slot only where evidence names
        // it, is an Origin variable that the waiting part's check bounds as well as each upper bound the solve holds (an evidence's fit, a
        // premise, a clause), so the call opens it as its region; each relation is then judged after selection at its own source
        // (JudgeSelectedCall, the waiting part's completion, the uses of the result) and ownership analysis solves the region with the
        // body's other regions: with covariant uses exactly the meet of the bounds (SPEC 15.2.2). Such a Type slot, bound without an invariant binding and fixed by no
        // explicit or declaring Type, takes its solution with the Origins at its covariant positions opened (OpenSlotOrigins); its
        // structure and Semantics stay the evidence's, so applicability and ranking are unchanged and no candidate is solved twice. Such
        // an Origin parameter or per-call input (SPEC 15.3.4), a variable of the solve, is published to it (OriginInference.OpensRegion),
        // which writes it as its evidence candidate met with the call's region (CallRegion), or as the region alone where that candidate differs by case or is none (WriteCallValues).
        // Otherwise the solution is `(E and region)`, SPEC 15.3.6's candidate with the region for the bounds not known yet, and E is kept in the candidate's openings
        // (OriginInference.Opened), which start empty at its first solve. A candidate without a waiting position (HasWaitingPosition, the rows CollectPositionNames
        // reads) reads nothing more. The Origin parameters' half runs
        // before the solve (OpenWaited), the Type slots' half after it, over the slots' values once the solve's values replaced their
        // variables (OpenWaitedSlots; G1128 R1.3 (f)): a slot opens only when every binding is covariant (SlotFrame.BindsCovariantly).
        internal readonly void OpenWaited()
        {
            if (this.Waited() is not { } names)
            {
                return;
            }

            var opened = this.KeptInference();
            opened.Reopens = !this.FirstSolve;
            if (this.FirstSolve)
            {
                opened.Opened.Clear();
            }

            for (var v = 0; this.OriginInference is { } solve && v < solve.Variables.Count; v++)
            {
                if (solve.Openable(solve.Variables[v]) && names.Opens(OriginNameIndex(this.Binder, solve.Variables[v].Origin)))
                {
                    solve.OpensRegion.Add(solve.Variables[v].Origin);
                }
            }

            names.Return(this.Binding);
        }

        internal readonly void OpenWaitedSlots()
        {
            if (this.Waited() is not { } waited)
            {
                return;
            }

            var opened = this.KeptInference();
            for (var g = 0; g < CallOwnSlots(this.Binder).Count; g++)
            {
                if (waited.OpensSlot(g) && this.Types[g] is { CarriesOrigin: true } solution && this.Frame.BindsCovariantly(g) && !this.FixedSlot(g))
                {
                    var ordinal = 0;
                    this.Frame.SetType(g, this.Binding.OpenSlotOrigins(solution, this.Call, g, 1, ref ordinal, opened));
                }
            }

            waited.Return(this.Binding);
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
            var (waiting, covariant, blocked) = (this.Binding.RentSlotSet(count), this.Binding.RentSlotSet(CallSlotCount(this.Binder)), this.Binding.RentSlotSet(count));
            this.Binding.CollectPositionNames(this, ref waiting, ref covariant, ref blocked);
            return new(waiting, covariant, blocked);
        }

        // Each operation's parameter Type with the solution substituted, where it is complete, and the source and adapted Types its fit
        // derived from the parameter Type (ValueAtParameter) derived again from the completed one by the same rule (ExpectedValueType;
        // SPEC 10.2 row 2, 15.6.4 step 1); any other operation's source and adapted Types are the source's own and stay.
        internal readonly void CompleteOperationTypes(Span<BoundArgumentOperation> operations)
        {
            for (var i = 0; i < operations.Length; i++)
            {
                if (operations[i] is { Made: true } operation &&
                    this.Type(this.Binding.ParameterOf(this.Signature, operation.ParameterIndex)!) is { } completed)
                {
                    operations[i] = operation with { ParameterType = completed };
                    if (operation.ValueAtParameter)
                    {
                        var value = this.Binding.ExpectedValueType(operation.Source!, completed, this.Scope, out _, out var borrow); // Only a composite's fit (FitComposite) sets ValueAtParameter.
                        operations[i] = operations[i] with { SourceType = value, AdaptedType = borrow };
                    }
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
                function, HirTables.Symbol(function)!, this.Substitution(arguments) with { Declaring = this.TrialOccurrence() }, this.DeclaringType, closedOwner, unbound, constructor)
            {
                Call = kept is null ? null : this.Call,
                Opened = kept,
            };
            var proof = binding.StepFiveConjunction(bindings, this.Scope, incomplete, this.SlotOwner);

            // The trial's alone until PLAN G375.
            proof = CombineProof(proof, binding.CheckSignatureTypeConstraints(function, QuerySite.Nested), true);
            var fact = binding.ProofCause(proof) is null ? binding.ProofFact(proof) : null; // A limit takes precedence.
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

        // SPEC 15.3.6, 15.2.2, 10.1 step 5: the declaring Type whose Origins the callee's Constraints read before selection. A region that the call opened in it (OpenOccurrence) has no value
        // yet, so a clause that names one would be Unknown. The receiver bounds each by its own Origin there, which is its value unless a position shortens it (Shortens): the opened Type
        // stays then, whole, though a clause may read only its other regions. A relation `==` makes the parameter's Type name the region itself, so its argument is asked; what an `outlives` relation
        // gives through another Origin of the signature is not asked. The selected call owes its clauses and relations at its own regions all the same.
        private readonly BoundType? TrialOccurrence()
        {
            var (binding, symbol) = (this.Binding, HirTables.Symbol(this.Function)!);
            if (this.Receiver is null || this.DeclaringType is not { } opened || this.Function.TypeConstraints.Count == 0 || !binding.HasOpenOriginOf(opened, this.Call))
            {
                return this.DeclaringType;
            }

            var given = this with { DeclaringType = binding.DeclaringOccurrence(this.Callee, symbol, this.Scope) };
            var shortened = this.Shortens(given, new(-1, -1, 0, this.Receiver, binding.ParameterOf(this.Signature, symbol.ReceiverIndex), null, Contribution.Evidence), true);
            for (var i = 0; !shortened && i < this.Rows.Length; i++)
            {
                binding.ChildGroup(this, i, out var start, out var end);
                shortened = start == end && this.Shortens(given, this.Rows[i]);
                for (var j = start; !shortened && j < end; j++)
                {
                    shortened = binding.IsLeaf(this.ChildSlice[0], j, end) && this.Shortens(given, binding.childRows[j]);
                }
            }

            return shortened ? opened : given.DeclaringType;
        }

        // Whether the position `row` gives a region of the opened declaring Type a bound below the receiver's Origin: its part has a Type of its own (10.5.1), or a header that writes
        // one (HeaderShortens), that does not fit the position's Type at the receiver's Origins (`given`). A region in it that has no answer yet gives nothing (RelationWalk.Answered); a callable at a Function Type is asked by its contract, all of it.
        private readonly bool Shortens(in SlotSolution given, in PositionRow row, bool receiver = false)
        {
            if (row.Pattern is { } at && Core(row.Part).Node is FunctionKoto literal)
            {
                return given.Type(at) is { Kind: BoundTypeKind.Function } asked && !ReferenceEquals(asked, this.Type(at)) && this.HeaderShortens(literal, asked);
            }

            if (row is not { Contribution: Contribution.Evidence, Pattern: { } pattern, Part: var part } || BoundTypeOf(Core(part)) is not { } actual ||
                given.Type(pattern) is not { } type || ReferenceEquals(type, this.Type(pattern)) ||
                given.AdaptPart(given.Pattern(pattern), this.Binding.ArgumentType(part, actual), part, receiver ? this.ReceiverPath : null, receiver) is not { } own)
            {
                return false;
            }

            return IsErasure(own, type) ? this.Binding.ErasureFits(own, type, this.Call, null).Proof != ConstraintProof.Proven
                : !new RelationWalk(this.Binding, this.Binding, this.Call, OriginPart.Judged) { Answered = type }.Fits(own, type);
        }

        // SPEC 10.5.4: whether a parameter or result Type that `literal`'s header writes, evidence for its position, does not fit `asked`, the Function Type at the receiver's Origins, in its
        // place there (10.7). The literal's own per-call Origins bound nothing of the call (RelationWalk.PerCall).
        private readonly bool HeaderShortens(FunctionKoto literal, BoundType asked)
        {
            var (binding, inputs) = (this.Binding, asked.Components[0].Components);
            var scope = binding.ClosureHeaderScope(literal);
            for (var i = 0; i < Math.Min(inputs.Count, literal.Parameters.Count); i++)
            {
                if (literal.Parameters[i].Type is not SyntaxFormKoto { Akind: KotoKind.InferredType } && binding.BindType(literal.Parameters[i].Type, scope) is { } input &&
                    !new RelationWalk(binding, binding, this.Call, OriginPart.Judged) { Answered = asked, PerCall = literal }.Fits(input, inputs[i], OriginVariance.Contravariant))
                {
                    return true;
                }
            }

            return literal.ReturnType is not null && binding.ClosureResultType(literal, binding.ClosureExpectation(literal, asked).Components[0], scope) is { } result &&
                !new RelationWalk(binding, binding, this.Call, OriginPart.Judged) { Answered = asked, PerCall = literal }.Fits(result, RequiredResult(result, asked.Components[1]));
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

        // The pattern under the candidate's substitution, over `types` and `lengths`, its slots as solved or an open slot's atom (OpenType). SPEC 8.2.3, 15.3.6,
        // 8.15.2 (PLAN G3388): an identity reads a region of the call at the value that the call's solve gave it. That is the region's published value once the
        // candidate is selected (IdentityEnd), and a trial publishes none; so a projection that stays open is formed again with each region at its one value
        // in every case (EntryIn). A region that has none, or whose value differs by case, stays the region.
        private readonly BoundType? Form(BoundType pattern, ReadOnlySpan<BoundType?> types, ReadOnlySpan<BoundLength?> lengths)
        {
            var (binding, width) = (this.Binding, this.Origins.Length);
            var type = binding.CallType(pattern, this.Binder, types, this.Scope, this.Self, this.Origins, this.Inputs, this.DeclaringType, lengths);
            if (type is not { NamesAssociatedProjection: true } || this.Kept is not [{ Opened.Count: not 0 } solved])
            {
                return type;
            }

            var (columns, image) = (binding.originScratch.Rent(width + this.Inputs.Length), new SolvedRegionImage(solved));
            try
            {
                for (var i = 0; i < width + this.Inputs.Length; i++)
                {
                    columns[i] = (i < width ? this.Origins[i] : this.Inputs[i - width]) is { } origin ? binding.MeetImage(origin, ref image, out _) : null!;
                }

                return binding.CallType(pattern, this.Binder, types, this.Scope, this.Self, columns.AsSpan(0, width), columns.AsSpan(width, this.Inputs.Length), this.DeclaringType, lengths);
            }
            finally
            {
                binding.originScratch.Return(columns, clearArray: true);
            }
        }

        // Asks the parts at the open position from `start` on for the Type they take alone (PlaceAlone; aloneTypes) where no evidence fixed
        // `pattern`, at the position or, where they are literals of the pattern's shape, at their places. A pattern that a place before it
        // answered (from `asked` on) is fixed by that answer, so it is not asked again. No frame is written.
        private readonly void AskAlone(int start, BoundType pattern, int asked)
        {
            var binding = this.Binding;
            var end = binding.positionParts.Count;
            var target = binding.LiteralInputType(pattern);
            if (this.FrameType(target) is not null)
            {
                return;
            }

            for (var i = asked; i < binding.aloneTypes.Count; i++)
            {
                if (binding.SameStructuralPart(binding.aloneTypes[i].Pattern, target))
                {
                    return;
                }
            }

            var places = target.Kind == BoundTypeKind.Parameter ? 0 : binding.ChildPositions(start, end);
            if (places == 0 && binding.PlaceAlone(start, this.Scope, this.Call) is { } alone && !IntegerAtWrapping(target, alone))
            {
                binding.aloneTypes.Add((target, alone));
            }

            for (var i = 0; i < places; i++)
            {
                var child = binding.positionParts.Count;
                this.AskAlone(child, binding.AddChildPosition(start, end, i, target) ?? target, asked);
                binding.ClosePosition(child);
            }
        }

        // Whether the callable value converts to the common Function Type (SPEC 7.7.4): a function group by its own selection there.
        private readonly CallSelection CallableAt(Koto node, BoundType type)
        {
            var binding = this.Binding;
            if (HirTables.TypeOf(node) is not { } actual)
            {
                return binding.SelectReferenceAt(node, HirTables.Symbol(node)!, type, this.Scope);
            }

            return binding.ErasureSignatureFits(actual, type, node) ? CallSelection.Selected : CallSelection.NoneApplicable;
        }

        // Whether the Type slot `slot` is fixed before any evidence (FixCallSlots, a Case's seeding): an explicit Type argument, or a
        // constructor's or a Case's slot that its declaring Type, qualifier or expected Type gives, unless the seeding left it open
        // (FixedSlots.Fixes), whatever Type its binding is; never in a solution without fixed bindings (a selected call's, whose Fixed is
        // empty), though its frame keeps its candidate's.
        private readonly bool FixedSlot(int slot)
            => this.Fixed.Fixes(slot);

        // A slot's own validity: a length is Unknown while unbound; a Type slot is checked when bound and Proven when it is unbound only
        // because it is unsolved.
        // Replaces the open regions of each argument whose Callable signature holds one, marking that argument.
        private readonly bool StandIns(Span<BoundType?> slots, Span<BoundArgumentOperation> targets)
        {
            var binding = this.Binding;
            var replaced = false;
            for (var i = 0; i < PartCount(this.Call); i++)
            {
                var source = PartAt(this.Call, i);
                if (this.Binding.ParameterOf(this.Signature, this.Mapping[i]) is not { } parameter || this.CallableSlot(parameter) is not { } callableSlot ||
                    BoundTypeOf(source) is null ||
                    !binding.TryCallable(callableSlot, binding.ConstraintScope(this.Function), out var requiredSignature, out _) ||
                    this.Type(binding.CallMemberPattern(requiredSignature, this.DeclaringType)) is not { } required ||
                    binding.PerCallStandIn(required, source.Node!, required) is null)
                {
                    continue;
                }

                for (var g = 0; g < slots.Length; g++)
                {
                    if (slots[g] is { } solution)
                    {
                        slots[g] = binding.ReplaceOpenOrigins(solution, source.Node!, required);
                    }
                }

                targets[i] = targets[i] with { MissingOrigin = true };
                replaced = true;
            }

            return replaced;
        }
    }

    // An atom at the one value that the open trial's solve gave it in every case (OriginInference.EntryIn), any other as it is.
    private readonly struct SolvedRegionImage(OriginInference solved) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => solved.EntryIn(atom, BorrowPattern.None) is { Cases.IsEvery: true } entry ? entry.Origin : atom;
    }
}
