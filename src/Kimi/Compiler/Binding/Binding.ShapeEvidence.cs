// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Call shape contract (SPEC 7.4.4's call contract; CO of the call pipeline, DECISIONS R7-M132, R7-M289): whether a call establishes
// every correlation its group's declaration-time validity relies on (ShapeContracts), before candidates are filtered.
// - Responsibility: per relied-on slot and accessible candidate pair, whether both bind the slot from the same evidence (a fixed
//   binding; the same argument part at corresponding parameters along the same structural path, at a bare slot a whole that binds it or
//   is such as one evidence; the expected result along the same path of the results, where it filled the slot or no argument is such
//   evidence). One such source is enough; one that leaves the slot open correlates no other argument beside an extra source.
// - Inputs: the evaluation's candidates, mappings, explicit arguments and frames (the slots the expected result filled at 10.1 step 4,
//   SlotFrame.ExpectedTypes, those their wholes bound, SlotFrame.WholeMarks, and the bindings the record shows); the contracts
//   (shapeContractHeads, shapeContracts, shapeDependencies), which the candidates' pairs form when first judged (JudgeCandidatePairs
//   judges them before the read); the one position classification (KindOf, PositionKind, ChildPositions,
//   AddChildPosition, ExpectedChild); the expected result.
// - Outputs: true, or one UnprovenAcquisitionCorrelation_Kd record (RecordCorrelation) and false.
// - Prohibitions: no second position classification; no inference, adaptation or fill decided here (EV's, TryCandidate); no formed Type
//   of a whole (SPEC 7.4.4: its Type need not be resolved); no record but the correlation's.
public sealed partial class Binding
{
    // SPEC 10.8, 10.3: whether the expected result's fill enters a pattern node against its part of the expected Type: the same head
    // and arity, a pair layer as its binder formed it; neither projections nor adaptations are inverted (SameArgumentEvidence's Reaches).
    private static bool FillEnters(BoundType pattern, BoundType actual)
        => pattern.Kind is not (BoundTypeKind.AssociatedProjection or BoundTypeKind.TargetProjection) &&
            pattern.Kind == actual.Kind && pattern.Symbol == actual.Symbol && pattern.Semantics == actual.Semantics &&
            pattern.Components.Count == actual.Components.Count;

    // The position of a call's accessible candidate declared by `function` (the last, as a map written in order kept), -1 for none: a
    // shape contract's left function among the call's own candidates.
    private static int CandidateOf(ReadOnlySpan<EvaluatedCandidate> candidates, FunctionKoto function)
    {
        for (var i = candidates.Length - 1; i >= 0; i--)
        {
            if (candidates[i].Accessible && ReferenceEquals(candidates[i].Symbol!.Declaration, function))
            {
                return i;
            }
        }

        return -1;
    }

    // SPEC 7.4.4: whether both candidates take the same evidence for the slot; null when they do not, else whether some evidence
    // reaches it. Each argument is read at its positions by the kinds ArgumentKinds publishes, as the evidence walk reads it
    // (SlotSolution.InferPosition): a typed position other than Never by its parameter Type's occurrences and, at a callable slot,
    // its call signature's; a Literal one, and a Call one's typed parts (InferParts), likewise; an aggregate or a classified join by
    // its child positions, each candidate's `ref/` layer dropped (InferComposite), and at a bare slot a literal, alone or among a join's
    // sources, as one evidence where each trial bound the slot from it (Whole) or every part is such (Such); an anonymous function by
    // the Types its header writes (SPEC 10.5.4); a failed position (DECISIONS BU-78) or a waiting callable none but the callable slot it
    // stands at (DECISIONS BU-2); any other waiting position none (SPEC 7.4.4). A single part's own Type decides the rest, as in
    // InferPosition, which reads it the same way. `expected` is the expected result as each candidate's trial read it
    // (ExpectedResultRead), null without one. It is a source where it filled the slot in a candidate's frame (10.1 step 4), a common one
    // where it filled both; there, and where no argument is evidence for the slot, the occurrences it reaches in the candidates' results
    // (ResultPattern) are compared (Reached). One occurrence at the same structural path under the same extraction rule is enough where it
    // fixes the slot's Type (`hits`): what else binds the slot in a candidate agrees or makes it inapplicable (SPEC 10.8). A literal that
    // the slot takes whole does not (`open`): beside a source that is not common (`differs`), it is none for an argument that both
    // parameters of the pair take and that is itself no common source (`relies`). Where no evidence reaches the slot (false),
    // `resultPath` tells whether an expected result could still establish the correlation (PLAN G2353): the slot stands in both
    // candidates' results along the same structural path.
    private bool? SameArgumentEvidence(
        InvocationKoto call,
        ShapePair pair,
        int slot,
        ReadOnlySpan<int> leftMap,
        ReadOnlySpan<int> rightMap,
        (SlotFrame Left, SlotFrame Right) frames,
        (BoundType Left, BoundType Right)? expected,
        out bool resultPath)
    {
        var (left, right) = (pair.Left, pair.Right);
        var (leftSignature, rightSignature) = (new FnSig(left), new FnSig(right));
        var (hits, open, differs, relies) = (0, 0, false, false);
        resultPath = false;
        for (var i = 0; i < PartCount(call); i++)
        {
            var a = leftMap[i] < 0 ? null : this.ParameterOf(leftSignature, leftMap[i]);
            var b = rightMap[i] < 0 ? null : this.ParameterOf(rightSignature, rightMap[i]);
            var start = this.OpenPosition(PartAt(call, i));
            var before = hits + open;
            differs |= !Position(start, a, b);
            relies |= hits + open == before && leftMap[i] == pair.LeftIndex && rightMap[i] == pair.RightIndex;
            this.ClosePosition(start);
        }

        var (leftResult, rightResult) = (this.ResultPattern(left), this.ResultPattern(right));
        var (filledLeft, filledRight) = (frames.Left.ExpectedTypes[slot] is not null, frames.Right.ExpectedTypes[slot] is not null);
        if (expected is (var leftExpected, var rightExpected) && (differs ? filledLeft && filledRight : filledLeft || filledRight || open == 0))
        {
            differs |= !Reached(leftResult, rightResult, leftExpected, rightExpected);
        }

        if (hits > 0 || differs || open > 0)
        {
            return hits > 0 || (open > 0 && !(differs && relies)) ? true : null;
        }

        resultPath = Reaches(leftResult, null, left, frames.Left) && Reached(leftResult, rightResult, null, null);
        return false;

        bool Position(int start, BoundType? a, BoundType? b)
        {
            var end = this.positionParts.Count;
            if (end == start)
            {
                return true; // Never in every source.
            }

            var core = Core(this.positionParts[start]);
            BoundType? type = null;
            var typed = false;
            var failed = false;
            var kind = end - start == 1 ? this.KindOf(core) : this.PositionKind(start, end, out type, ref typed, out failed);
            if (kind is PartKind.Aggregate or PartKind.Join)
            {
                return Composite(start, end, this.ExpectedTypeOf(a), this.ExpectedTypeOf(b));
            }

            if (end - start == 1 && kind != PartKind.Literal)
            {
                if (kind == PartKind.Function && core.Node! is FunctionKoto { IsAnonymous: true } closure)
                {
                    return Paths(CallableSlot(a, left), CallableSlot(b, right), null) & Header(closure, a, b);
                }

                (kind, type) = BoundTypeOf(core) is not { } own || this.WasDeferred(core) ? (PartKind.Call, null) : (PartKind.Typed, own);
            }

            if (kind == PartKind.Call && !typed)
            {
                // SPEC 7.4.4, 10.5.1: a literal beside a part that awaits its call is one whole with it, and where no part failed its
                // places are read as an aggregate's (Composite; InferParts, PLAN G2551). A join whose sources are mixed ranges and literals
                // has no such shape and is one evidence by its parts alone (Such; the owner's O-1256 (A)).
                if ((this.PartsShape(start, end) is not null || (!failed && end - start > 1 && Such(start, end))) && (failed ? Whole(this.ExpectedTypeOf(a), this.ExpectedTypeOf(b)) : Composite(start, end, this.ExpectedTypeOf(a), this.ExpectedTypeOf(b))) is { } whole)
                {
                    return whole;
                }

                // SPEC 7.4.4: a part checked against the expected Type never establishes a correlation; only a failed part (rule W, a
                // wildcard; DECISIONS BU-78) or a waiting callable (BU-2; PLAN G541) stands at the callable slot it occupies.
                return !Stands(start, end) || Paths(CallableSlot(a, left), CallableSlot(b, right), null);
            }

            // SPEC 10.5.1 ¶2 (InferParts): a Call position's typed parts, which have no common Type, are evidence as a Typed one's.
            if (kind == PartKind.Typed && (type is null || ReferenceEquals(type, BoundType.Never)))
            {
                return true;
            }

            return kind == PartKind.Literal ? Open(a, b) : Paths(a, b, type);
        }

        // SPEC 7.4.4, 10.5.1 (the owner's O-949 (B)): a composite by its child positions; at a bare slot the literals at the position are one
        // whole, one evidence when every part is such (Such), whose Type need not be formed, or where the slot binds from it (Whole). It
        // leaves the slot open whatever its parts, since the literals of all arguments form one Type (SPEC 4.3.1). A join is read at its
        // sources' position, so a callable there gives its signature as a lone one does (Position).
        bool Composite(int start, int end, BoundType? a, BoundType? b)
        {
            if ((a?.Kind == BoundTypeKind.Parameter || b?.Kind == BoundTypeKind.Parameter) &&
                (end - start > 1 || this.KindOf(this.positionParts[start]) == PartKind.Aggregate))
            {
                if (Such(start, end))
                {
                    return Open(a, b);
                }

                if (Whole(a, b) is { } whole)
                {
                    return whole;
                }
            }

            var same = true;
            for (var i = 0; i < this.ChildPositions(start, end); i++)
            {
                var child = this.positionParts.Count;
                var eb = this.AddChildPosition(start, end, i, b);
                this.ClosePosition(child);
                var ea = this.AddChildPosition(start, end, i, a);
                same &= Position(child, ea, eb);
                this.ClosePosition(child);
            }

            return same;
        }

        // SPEC 7.4.4, 10.2.1: a literal, or a whole, at the paths: common evidence that leaves the slot's Type open.
        bool Open(BoundType? a, BoundType? b)
        {
            var before = hits;
            var same = Paths(a, b, null);
            (hits, open) = (before, open + hits - before);
            return same;
        }

        // SPEC 10.5.1: whether both trials bound the slot, bare at both parameters, from the wholes it takes (SlotFrame.WholeMarks), a
        // whole here among them; null where neither did: the whole is no evidence.
        bool? Whole(BoundType? a, BoundType? b)
        {
            var x = a is not null && IsSlot(a, left) && frames.Left.WholeMarks[slot];
            var y = b is not null && IsSlot(b, right) && frames.Right.WholeMarks[slot];
            return x || y ? x && y && Open(a, b) : null;
        }

        // SPEC 7.4.4: whether every part of [start, end) other than Never is such, recursively: a Literal (an untyped literal or a
        // literal-only expression), an independently typable part (a Type of its own, never deferred, as Position reads one), or an
        // aggregate or a join whose child positions are all such (ChildPositions: a Tuple's, array's, fill's or Dictionary's parts, a
        // selection's, `do`'s or `loop`'s sources, Never dropped), or failed (rule W, a wildcard; DECISIONS BU-78). An anonymous
        // function, a contextual Case, a reference that needs S and a part that awaits its call are not.
        bool Such(int start, int end)
        {
            for (var i = start; i < end; i++)
            {
                var core = Core(this.positionParts[i]);
                var kind = this.KindOf(core);
                if (kind is PartKind.Aggregate or PartKind.Join)
                {
                    var whole = this.OpenPosition(core);
                    var such = true;
                    for (var c = 0; such && c < this.ChildPositions(whole, whole + 1); c++)
                    {
                        var child = this.positionParts.Count;
                        _ = this.AddChildPosition(whole, whole + 1, c, null);
                        such = Such(child, this.positionParts.Count);
                        this.ClosePosition(child);
                    }

                    this.ClosePosition(whole);
                    if (!such)
                    {
                        return false;
                    }
                }
                else if (kind != PartKind.Literal && !this.PartFailed(core) && (kind == PartKind.Function || BoundTypeOf(core) is null || this.WasDeferred(core)))
                {
                    return false;
                }
            }

            return true;
        }

        // Whether [start, end) holds a failed part or a waiting callable (a Function or Reference awaiting its call): the parts a
        // callable slot takes (DECISIONS BU-78, BU-2).
        bool Stands(int start, int end)
        {
            for (var i = start; i < end; i++)
            {
                var part = Core(this.positionParts[i]);
                if (this.PartFailed(part) || this.IsWaitingCallable(part))
                {
                    return true;
                }
            }

            return false;
        }

        bool Header(FunctionKoto closure, BoundType? a, BoundType? b)
        {
            var sa = a is null ? null : this.ExpectedCallSignature(left, a);
            var sb = b is null ? null : this.ExpectedCallSignature(right, b);
            var same = closure.ReturnType is null || HirTables.TypeOf(closure.ReturnType) is not { } written || Paths(SignatureResult(sa, written), SignatureResult(sb, written), null);
            for (var p = 0; p < closure.Parameters.Count; p++)
            {
                same &= HirTables.TypeOf(closure.Parameters[p].Type) is null || Paths(SignaturePart(sa, p), SignaturePart(sb, p), null);
            }

            return same;
        }

        static BoundType? CallableSlot(BoundType? pattern, FunctionKoto function)
            => pattern is not null && CallableSlotType(pattern, CallSlotOwner(function)) is not null ? pattern : null;

        static BoundType? SignaturePart(BoundType? signature, int index)
            => signature is { Kind: BoundTypeKind.Function, Components: [var parameters, _] } && index < parameters.Components.Count ? parameters.Components[index] : null;

        // The result that a header writing `written` is matched against, as the solve matches it (InferClosureHeader): none beside a Never.
        static BoundType? SignatureResult(BoundType? signature, BoundType written)
            => signature is { Kind: BoundTypeKind.Function, Components: [_, var returns] } ? RequiredResult(written, returns) : null;

        // Whether the slot stands at the same paths of both patterns and takes the same evidence there. `given` is the Type of the evidence's
        // part at them, null where it has none (a literal, a whole, a call signature's part): only below its reference layers do a read
        // Type's parameter, which binds what the layers end in, and any other bind apart (SPEC 10.2.2 item 1; SlotEvidence), and nowhere
        // below a Function Type, which is matched by structure (`structural`, as Infer's; InferFrom). Another slot F there that the part
        // binds has the slot in the signature that the part answers (Answered; SPEC 10.8).
        bool Paths(BoundType? a, BoundType? b, BoundType? given, bool structural = false)
        {
            var x = Occurs(a, left, given);
            var y = Occurs(b, right, given);
            if (!x && !y)
            {
                return true;
            }

            if (!x || !y || a!.Kind != b!.Kind || a.Semantics != b.Semantics || a.Components.Count != b.Components.Count)
            {
                return false;
            }

            if (IsSlot(a, left) || IsSlot(b, right))
            {
                var same = IsSlot(a, left) && IsSlot(b, right) &&
                    (structural || given?.SafeReferent is null || this.InfersReadReferent(a, left, call) == this.InfersReadReferent(b, right, call));
                hits += same ? 1 : 0;
                return same;
            }

            if (Answered(a, left, given) is { } signature)
            {
                return Paths(signature, Answered(b, right, given), null);
            }

            if (a.Symbol != b.Symbol)
            {
                return false;
            }

            var all = true;
            for (var p = 0; p < a.Components.Count; p++)
            {
                all &= Paths(a.Components[p], b.Components[p], PartOf(given, a, p), structural || a.Kind == BoundTypeKind.Function);
            }

            return all;
        }

        // The part of `given` at component `p` of the pattern: a reference pattern takes the referent of a reference and borrows any other
        // value (SPEC 10.2.2 item 1).
        static BoundType? PartOf(BoundType? given, BoundType pattern, int p)
            => pattern.SafeReferent is not null ? given?.SafeReferent ?? given : p < given?.Components.Count ? given.Components[p] : null;

        // SPEC 10.8, 10.7: the call signature that a part of Type `given` answers at a slot F (its S) or, erased, at a Function Type, as the
        // solve matches it (InferCallableSignature, InferFrom): a known result Never is no evidence (CompatibleSignature).
        BoundType? Answered(BoundType pattern, FunctionKoto function, BoundType? given)
            => given is not null && (pattern.Kind == BoundTypeKind.Parameter || IsErasure(given, pattern)) && this.ExpectedCallSignature(function, pattern) is { } signature &&
                this.TryCallable(given, this.ConstraintScope(call), out var known, out _) ? this.CompatibleSignature(known, signature) : null;

        bool Occurs(BoundType? type, FunctionKoto function, BoundType? given)
        {
            if (type is null || !type.ContainsParameter || type.Kind is BoundTypeKind.AssociatedProjection or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication)
            {
                return false;
            }

            if (IsSlot(type, function))
            {
                return true;
            }

            if (Answered(type, function, given) is { } signature)
            {
                return Occurs(signature, function, null);
            }

            for (var p = 0; p < type.Components.Count; p++)
            {
                if (Occurs(type.Components[p], function, PartOf(given, type, p)))
                {
                    return true;
                }
            }

            return false;
        }

        // The slot's occurrences in both results that the expected result's fill reaches (Reaches): along the same paths, at the same part
        // of it. Without an expected result, those that one could reach.
        bool Reached(BoundType? a, BoundType? b, BoundType? leftExpected, BoundType? rightExpected)
        {
            var x = Reaches(a, leftExpected, left, frames.Left);
            var y = Reaches(b, rightExpected, right, frames.Right);
            if (!x || !y)
            {
                return x == y;
            }

            (a, b) = (Layer(a!, leftExpected, left, frames.Left), Layer(b!, rightExpected, right, frames.Right));
            if (IsSlot(a, left) || IsSlot(b, right))
            {
                var same = IsSlot(a, left) && IsSlot(b, right) && ReferenceEquals(leftExpected, rightExpected); // Two readings (ExpectedResultRead) are two Types.
                hits += same ? 1 : 0;
                return same;
            }

            if (!FillEnters(a, b))
            {
                return false; // Two heads (a `ref/T` and a returned T at `ref/U`) are two paths.
            }

            var all = true;
            for (var p = 0; p < a.Components.Count; p++)
            {
                all &= Reached(a.Components[p], b.Components[p], leftExpected?.Components[p], rightExpected?.Components[p]);
            }

            return all;
        }

        bool Reaches(BoundType? type, BoundType? expected, FunctionKoto function, SlotFrame frame)
        {
            if (type is null)
            {
                return false;
            }

            type = Layer(type, expected, function, frame);
            if (IsSlot(type, function))
            {
                return true;
            }

            if (expected is null ? type.Kind is BoundTypeKind.AssociatedProjection or BoundTypeKind.TargetProjection : !FillEnters(type, expected))
            {
                return false;
            }

            for (var p = 0; p < type.Components.Count; p++)
            {
                if (Reaches(type.Components[p], expected?.Components[p], function, frame))
                {
                    return true;
                }
            }

            return false;
        }

        // SPEC 8.1.2, 10.8: a part of a result as the fill matches it (Infer, SourcedLayer): a pair layer as it forms under the binder the
        // frame fixed (FormedUnder), each by itself. Without an expected result a layer
        // whose binder is open gives its target: the result that fills the target fixes the binder.
        BoundType Layer(BoundType type, BoundType? expected, FunctionKoto function, SlotFrame frame)
        {
            while (type.Kind == BoundTypeKind.SemanticsApplication && FrameSlot(CallSlotOwner(function), type.Symbol!.Root) >= 0)
            {
                var target = type.Components[0];
                var formed = this.FormedUnder(frame, CallSlotOwner(function), type.Symbol!, target, type.Origin);
                if (formed is null ? expected is not null : !ReferenceEquals(formed, target))
                {
                    return formed ?? type;
                }

                type = target; // An owner binding's, or an open binder's: the callee's own, which may be a layer again.
            }

            return type;
        }

        bool IsSlot(BoundType type, FunctionKoto function)
            => type.Kind == BoundTypeKind.Parameter && type.Symbol is { } parameter && ContainerSlot(CallSlotOwner(function), parameter) == slot;
    }

    // This phase reads the whole resolved group. Applicability, defaults and literal defaults
    // supply no evidence; a failure at another source position does not discard a binding here.
    // A slot both candidates' seeding fixed is bound by the call's one explicit binding (its explicit Type arguments or its declaring
    // Type); any other needs the same evidence (SameArgumentEvidence, the expected result's included): equal Types along other paths
    // are none (SPEC 7.4.4). It reads the call's evaluated candidates, each one's mapping (MappingOf) and frame, and the explicit Type
    // arguments.
    private bool CheckCallShapeContracts(in CallEvaluation evaluation, int slotStride)
    {
        var (call, scope, expected) = (evaluation.Call, evaluation.Scope, evaluation.Expected);
        var explicitCount = evaluation.ExplicitCount;
        ReadOnlySpan<EvaluatedCandidate> candidates = evaluation.Evaluated.AsSpan(0, evaluation.Count);
        this.JudgeCandidatePairs(candidates);
        var needed = false;
        for (var i = 0; i < candidates.Length; i++)
        {
            if (!candidates[i].Accessible)
            {
                continue;
            }

            needed |= this.shapeContractHeads.ContainsKey((FunctionKoto)candidates[i].Symbol!.Declaration);
        }

        if (!needed || candidates.Length < 2)
        {
            return true;
        }

        var bindings = this.infer.Rent(Math.Max(slotStride, explicitCount), call, scope); // The seeding copies the explicit arguments (FixCallSlots).
        // Per candidate and slot: its seeding's FixedSlots.Fixes, kept for the pairs compared below, when the frame holds the last one's.
        var fixedSlots = this.flagScratch.Rent(candidates.Length * slotStride);
        try
        {
            for (var c = 0; c < candidates.Length; c++)
            {
                if (!candidates[c].Accessible)
                {
                    continue;
                }

                var function = (FunctionKoto)candidates[c].Symbol!.Declaration;
                var count = CallSlotCount(function);
                // One per call, never a trial's construction: a constructor's is the one EV seeds from, ConstructorMember's published class form
                // (C-i; WrittenConstruction).
                var declaring = function.IsConstructor && call.Method is MemberAccessKoto member ? this.memberSelections[member].DeclaringType : this.CallDeclaringType(evaluation, candidates[c].Symbol!, c);
                var candidateSlots = this.FixCallSlots(this.Solution(evaluation, c, function, declaring) with { Frame = bindings });
                fixedSlots.AsSpan(c * slotStride, slotStride).Clear();
                for (var g = 0; g < count; g++)
                {
                    fixedSlots[(c * slotStride) + g] = candidateSlots.Fixes(g);
                }
            }

            // SPEC 7.4.4, 10.5.1 (PLAN G2353): the first failing pair, the one the record names, judged while every failing pair may wait.
            (FunctionKoto Group, FunctionKoto Corresponding, int Slot, int Left, int Right)? failed = null;
            for (var c = 0; c < candidates.Length; c++)
            {
                if (!candidates[c].Accessible)
                {
                    continue;
                }

                var function = (FunctionKoto)candidates[c].Symbol!.Declaration;
                for (var at = this.shapeContractHeads.GetValueOrDefault(function, -1); at >= 0;)
                {
                    var contract = this.shapeContracts[at];
                    at = contract.Next;
                    if (CandidateOf(candidates, contract.Pair.Left) is not (>= 0 and var left))
                    {
                        continue;
                    }

                    (BoundType Left, BoundType Right)? read = expected is null ? null : (Read(evaluation, left, contract.Pair.Left), Read(evaluation, c, function));
                    for (var d = 0; d < contract.Count; d++)
                    {
                        if (this.MeasureCallInference)
                        {
                            this.inferenceCorrelations++;
                        }

                        var slot = this.shapeDependencies[contract.Start + d];
                        var resultPath = false;
                        var occurs = fixedSlots[(left * slotStride) + slot] && fixedSlots[(c * slotStride) + slot] ? true : this.SameArgumentEvidence(
                            call,
                            contract.Pair,
                            slot,
                            evaluation.MappingOf(left),
                            evaluation.MappingOf(c),
                            (evaluation.Frames[left], evaluation.Frames[c]),
                            read,
                            out resultPath);
                        if (occurs == true)
                        {
                            continue;
                        }

                        // A failing pair may wait where no argument evidence reaches the slot and it stands on both results' path: the
                        // call's expected result alone could establish it. A pair that cannot (an extra or differing source, a slot no
                        // result holds) decides the call: it records now, at the first failing pair.
                        failed ??= (contract.Pair.Left, function, slot, left, c);
                        if (occurs is null || !resultPath)
                        {
                            RecordPair(evaluation, failed.Value);
                            return false;
                        }
                    }
                }
            }

            // Every failing pair may wait, so the call is not independently typable: with no expectation at a classified position or as an
            // operator's operand it waits (DeferNestedCall), and the completion that binds it at its Type judges the contract; a call nothing
            // completes (its outer call failed) rests on that failure. Elsewhere the first failing pair records.
            if (failed is not { } first)
            {
                return true;
            }

            if (!this.DeferNestedCall(call, expected))
            {
                RecordPair(evaluation, first);
            }

            return false;
        }
        finally
        {
            this.flagScratch.Return(fixedSlots);
            this.infer.Return(bindings);
        }

        // The expected result as candidate `c`'s trial read it (InferExpectedResult).
        BoundType Read(in CallEvaluation evaluation, int c, FunctionKoto function)
            => this.ResultPattern(function) is { } result
                ? this.ExpectedResultRead(this.Solution(evaluation, c, function, evaluation.Evaluated[c].DeclaringType), result, expected!) : expected!;

        // The record names the slot's binding in each candidate's frame; a candidate EV did not seed gives none (TryCandidate).
        void RecordPair(in CallEvaluation evaluation, (FunctionKoto Group, FunctionKoto Corresponding, int Slot, int Left, int Right) pair)
            => this.RecordCorrelation(call, pair.Group, pair.Corresponding, pair.Slot, evaluation.Frames[pair.Left].Types[pair.Slot], evaluation.Frames[pair.Right].Types[pair.Slot]);
    }
}
