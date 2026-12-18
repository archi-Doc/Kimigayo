// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Call shape contract (SPEC 7.4.4's call contract; CO of the call pipeline, DECISIONS R7-M132, R7-M289): whether a call establishes
// every correlation its group's declaration-time validity relies on (ShapeContracts), before candidates are filtered.
// - Responsibility: per relied-on slot and accessible candidate pair, whether both bind the slot from the same evidence (a fixed
//   binding; the same argument part at corresponding parameters along the same structural path, at a bare slot a whole that is such
//   as one evidence; the expected result along the same path of the results); an extra source in one candidate fails.
// - Inputs: the evaluation's candidates, mappings and explicit arguments; the contracts (shapeContractHeads, shapeContracts,
//   shapeDependencies); the one position classification (KindOf, PositionKind, ChildPositions, AddChildPosition, ExpectedChild); the
//   expected result.
// - Outputs: true, or one UnprovenAcquisitionCorrelation_Kd record (RecordCorrelation) and false.
// - Prohibitions: no second position classification; no formed Type of a whole (SPEC 7.4.4: its Type need not be resolved); no record
//   but the correlation's.
public sealed partial class Binding
{
    // SPEC 10.8, 10.3: whether CollectTypes enters a pattern node against a Type, an argument's or the expected result's: the same head
    // and arity; neither projections nor adaptations are inverted. SameArgumentEvidence's Reached follows the same rule.
    private static bool CollectionEnters(BoundType pattern, BoundType actual)
        => pattern.Kind is not (BoundTypeKind.AssociatedProjection or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication) &&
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

    private bool SameShapeBinding(BoundType a, BoundType b)
        => ReferenceEquals(a, b) || (this.IsSubtype(a, b) && this.IsSubtype(b, a));

    private bool MatchingConstructionExpectation(BoundType pattern, BoundType expected, int own)
    {
        if (pattern.Symbol != expected.Symbol || expected.Semantics != SemanticsKind.Owner || pattern.Components.Count != expected.Components.Count)
        {
            return false;
        }

        for (var i = own; i < pattern.Components.Count; i++)
        {
            if (!this.SameShapeBinding(pattern.Components[i], expected.Components[i]))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 7.4.4: whether both candidates take the same evidence for the slot; null when they do not, else whether some evidence
    // reaches it. Each argument is read at its positions by the kinds ArgumentKinds publishes, as the evidence walk reads it
    // (SlotSolution.InferPosition): a typed position other than Never by its parameter Type's occurrences and, at a callable slot,
    // its call signature's; a Literal one, and a Call one's typed parts (InferParts), likewise; an aggregate or a classified join by
    // its child positions, each candidate's `ref/` layer dropped (InferComposite), and at a bare slot a whole that is such as one
    // evidence (Such); an anonymous function by the Types its header writes (SPEC 10.5.4); a failed position (DECISIONS BU-78) or a
    // waiting callable none but the callable slot it stands at (DECISIONS BU-2); any other waiting position none (SPEC 7.4.4). A
    // single part's own Type decides the rest, as in InferPosition, which reads it the same way. `expected` is the expected result
    // only where its fill (CollectTypes, SPEC 10.8) reached the slot, and then the occurrences that fill reaches in the candidates'
    // results are compared too (Reached). Every occurrence must have the same structural path and extraction rule; an extra
    // candidate-specific source fails. Where no argument evidence reaches the slot (false), `resultPath` tells whether an expected
    // result could still establish the correlation (PLAN G2353): the slot stands in both candidates' results along the same structural
    // path, the path its fill takes (a constructor's construction target always, as Reached reads it).
    private bool? SameArgumentEvidence(
        InvocationKoto call, ShapePair pair, int slot, ReadOnlySpan<int> leftMap, ReadOnlySpan<int> rightMap, BoundType? expected, out bool resultPath)
    {
        var (left, right) = (pair.Left, pair.Right);
        var (leftSignature, rightSignature) = (new FnSig(left), new FnSig(right));
        var hits = 0;
        resultPath = false;
        for (var i = 0; i < PartCount(call); i++)
        {
            var a = leftMap[i] < 0 ? null : this.ParameterOf(leftSignature, leftMap[i]);
            var b = rightMap[i] < 0 ? null : this.ParameterOf(rightSignature, rightMap[i]);
            var start = this.OpenPosition(PartAt(call, i));
            var same = Position(start, a, b);
            this.ClosePosition(start);
            if (!same)
            {
                return null;
            }
        }

        if (expected is not null && !left.IsConstructor && !Reached(HirTables.Symbol(left)!.Type, HirTables.Symbol(right)!.Type, expected))
        {
            return null;
        }

        if (hits > 0)
        {
            return true;
        }

        var (leftResult, rightResult) = (HirTables.Symbol(left)!.Type, HirTables.Symbol(right)!.Type);
        resultPath = left.IsConstructor || (Occurs(leftResult, left) && Paths(leftResult, rightResult));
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
            var kind = end - start == 1 ? this.KindOf(core) : this.PositionKind(start, end, out type, ref typed);
            if (kind is PartKind.Aggregate or PartKind.Join)
            {
                return Composite(start, end, this.ExpectedTypeOf(a), this.ExpectedTypeOf(b));
            }

            if (end - start == 1 && kind != PartKind.Literal)
            {
                if (kind == PartKind.Function && core.Node! is FunctionKoto { IsAnonymous: true } closure)
                {
                    return Paths(CallableSlot(a, left), CallableSlot(b, right)) && Header(closure, a, b);
                }

                (kind, type) = BoundTypeOf(core) is not { } own || this.WasDeferred(core) ? (PartKind.Call, null) : (PartKind.Typed, own);
            }

            if (kind == PartKind.Call && !typed)
            {
                // SPEC 7.4.4: a part checked against the expected Type never establishes a correlation; only a failed part (rule W, a
                // wildcard; DECISIONS BU-78) or a waiting callable (BU-2; PLAN G541) stands at the callable slot it occupies.
                return !Stands(start, end) || Paths(CallableSlot(a, left), CallableSlot(b, right));
            }

            // SPEC 10.5.1 ¶2 (InferParts): a Call position's typed parts, which have no common Type, are evidence as a Typed one's.
            if (kind == PartKind.Typed && (type is null || ReferenceEquals(type, BoundType.Never)))
            {
                return true;
            }

            return Paths(a, b) && (kind == PartKind.Literal || Paths(Signature(a, left), Signature(b, right)));
        }

        // SPEC 7.4.4, 10.5.1: a composite by its child positions; at a bare slot the whole, one evidence when it is such (Such), whose
        // Type need not be formed.
        bool Composite(int start, int end, BoundType? a, BoundType? b)
        {
            if ((a?.Kind == BoundTypeKind.Parameter || b?.Kind == BoundTypeKind.Parameter) && Such(start, end))
            {
                return Paths(a, b);
            }

            for (var i = 0; i < this.ChildPositions(start, end); i++)
            {
                var child = this.positionParts.Count;
                var eb = this.AddChildPosition(start, end, i, b);
                this.ClosePosition(child);
                var ea = this.AddChildPosition(start, end, i, a);
                var same = Position(child, ea, eb);
                this.ClosePosition(child);
                if (!same)
                {
                    return false;
                }
            }

            return true;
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
            for (var p = 0; p < closure.Parameters.Count; p++)
            {
                if (HirTables.TypeOf(closure.Parameters[p].Type) is not null && !Paths(SignaturePart(sa, p), SignaturePart(sb, p)))
                {
                    return false;
                }
            }

            return closure.ReturnType is null || HirTables.TypeOf(closure.ReturnType) is null || Paths(SignaturePart(sa, -1), SignaturePart(sb, -1));
        }

        BoundType? Signature(BoundType? pattern, FunctionKoto function)
            => CallableSlot(pattern, function) is { } slotted ? this.ExpectedCallSignature(function, slotted) : null;

        static BoundType? CallableSlot(BoundType? pattern, FunctionKoto function)
            => pattern is not null && CallableSlotType(pattern, CallSlotOwner(function)) is not null ? pattern : null;

        static BoundType? SignaturePart(BoundType? signature, int index)
            => signature is { Kind: BoundTypeKind.Function, Components: [var parameters, var returns] }
                ? (index < 0 ? returns : index < parameters.Components.Count ? parameters.Components[index] : null) : null;

        bool Paths(BoundType? a, BoundType? b)
        {
            var x = Occurs(a, left);
            var y = Occurs(b, right);
            if (!x && !y)
            {
                return true;
            }

            if (!x || !y || a!.Kind != b!.Kind || a.Semantics != b.Semantics || a.Components.Count != b.Components.Count)
            {
                return false;
            }

            if (a.Kind == BoundTypeKind.Parameter)
            {
                hits++;
                return this.InfersReadReferent(a, left, call) == this.InfersReadReferent(b, right, call);
            }

            if (a.Symbol != b.Symbol)
            {
                return false;
            }

            for (var p = 0; p < a.Components.Count; p++)
            {
                if (!Paths(a.Components[p], b.Components[p]))
                {
                    return false;
                }
            }

            return true;
        }

        bool Occurs(BoundType? type, FunctionKoto function)
        {
            if (type is null || type.Kind is BoundTypeKind.AssociatedProjection or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication)
            {
                return false;
            }

            if (IsSlot(type, function))
            {
                return true;
            }

            for (var p = 0; p < type.Components.Count; p++)
            {
                if (Occurs(type.Components[p], function))
                {
                    return true;
                }
            }

            return false;
        }

        // The slot's occurrences in both results that the expected result's fill reaches, by CollectionEnters: along the same paths.
        bool Reached(BoundType? a, BoundType? b, BoundType expected)
        {
            var x = Reaches(a, expected, left);
            var y = Reaches(b, expected, right);
            if (!x || !y || a is null || b is null)
            {
                return x == y;
            }

            if (IsSlot(a, left) || IsSlot(b, right))
            {
                hits++;
                return IsSlot(a, left) && IsSlot(b, right);
            }

            for (var p = 0; p < a.Components.Count; p++)
            {
                if (!Reached(a.Components[p], b.Components[p], expected.Components[p]))
                {
                    return false;
                }
            }

            return true;
        }

        bool Reaches(BoundType? type, BoundType expected, FunctionKoto function)
        {
            if (type is null || IsSlot(type, function))
            {
                return type is not null;
            }

            if (!CollectionEnters(type, expected))
            {
                return false;
            }

            for (var p = 0; p < type.Components.Count; p++)
            {
                if (Reaches(type.Components[p], expected.Components[p], function))
                {
                    return true;
                }
            }

            return false;
        }

        bool IsSlot(BoundType type, FunctionKoto function)
            => type.Kind == BoundTypeKind.Parameter && type.Symbol is { } parameter && ContainerSlot(CallSlotOwner(function), parameter) == slot;
    }

    // This phase reads the whole resolved group. Applicability, defaults and literal defaults
    // supply no evidence; a failure at another source position does not discard a binding here.
    // A slot not fixed in both candidates needs the same evidence (SameArgumentEvidence, the expected
    // result's included) before its collected Types or modes count: equal Types along other paths are none (SPEC 7.4.4).
    // It reads the call's evaluated candidates, each candidate's mapping (MappingOf) and the explicit Type arguments.
    private bool CheckCallShapeContracts(in CallEvaluation evaluation, int slotStride)
    {
        var (call, scope, expected) = (evaluation.Call, evaluation.Scope, evaluation.Expected);
        var explicitCount = evaluation.ExplicitCount;
        ReadOnlySpan<EvaluatedCandidate> candidates = evaluation.Evaluated.AsSpan(0, evaluation.Count);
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

        var types = this.typeScratch.Rent(candidates.Length * slotStride);
        // Per candidate and slot: bits 1, 2 and 4 the collected modes, 8 differing witnesses, 16 the expected result's fill reached it.
        var modes = this.indexScratch.Rent(candidates.Length * slotStride);
        var bindings = this.infer.Rent(Math.Max(slotStride, explicitCount), call, scope); // The seeding copies the explicit arguments (FixCallSlots).
        // Per candidate and slot: its seeding's FixedSlots.Fixes, read by CollectTypes and kept for the pairs compared below, when the frame
        // holds the last one's.
        var fixedSlots = this.flagScratch.Rent(candidates.Length * slotStride);
        var savedAcquisition = this.acquisitionFailure;
        try
        {
            modes.AsSpan(0, candidates.Length * slotStride).Clear();
            for (var c = 0; c < candidates.Length; c++)
            {
                if (!candidates[c].Accessible)
                {
                    continue;
                }

                var function = (FunctionKoto)candidates[c].Symbol!.Declaration;
                var owner = CallSlotOwner(function);
                var count = CallSlotCount(function);
                // A constructor's declaring Type is the one EV seeds from: ConstructorMember's published class form (C-i; ConstructorType).
                var declaring = function.IsConstructor && call.Method is MemberAccessKoto member ? this.memberSelections[member].DeclaringType : candidates[c].DeclaringType;
                var candidateSlots = this.FixCallSlots(this.Solution(evaluation, c, function, declaring) with { Frame = bindings });
                fixedSlots.AsSpan(c * slotStride, slotStride).Clear();
                for (var g = 0; g < count; g++)
                {
                    fixedSlots[(c * slotStride) + g] = candidateSlots.Fixes(g);
                    if (bindings.Types[g] is { } fixedType)
                    {
                        modes[(c * slotStride) + g] = (int)this.ShapeOf(fixedType, function, true).Modes;
                    }
                }

                var mapping = evaluation.MappingOf(c);
                for (var a = 0; a < PartCount(call); a++)
                {
                    var mapped = mapping[a];
                    if (mapped >= 0 && this.ParameterOf(candidates[c].Signature, mapped) is { } pattern)
                    {
                        CollectArgument(this.CallMemberPattern(pattern, declaring), PartAt(call, a), candidateSlots);
                    }
                }

                var result = function.IsConstructor ? declaring : HirTables.Symbol(function)!.Type;
                if (expected is not null && result is not null && (!function.IsConstructor || this.MatchingConstructionExpectation(result, expected, CallOwnSlots(function).Count)))
                {
                    CollectTypes(result, expected, fillOnly: true);
                }

                bindings.Types[..count].CopyTo(types.AsSpan(c * slotStride));

                // Collects the open slots' evidence (CollectTypes skips a fixed slot, whose mode FixCallSlots gives); the argument is
                // adapted, and a Function Type takes its call signature, at the pattern under the candidate's fixed bindings (FixedPattern).
                // Its trial's AdaptationPattern also forms the structured applications whose binder a source fixed; here no source has
                // fixed one and CollectTypes enters no application (CollectionEnters), so a formed application is no evidence either way.
                // A literal without a Type gives its parts' evidence, each at its own position (LiteralPart; SPEC 7.4.4, 10.5.1; G980-5).
                void CollectArgument(BoundType pattern, in ArgumentPart argument, in FixedSlots candidateSlots)
                {
                    var source = Core(argument);
                    if (this.KindOf(source) == PartKind.Function && source.Node! is FunctionKoto { IsAnonymous: true } literal)
                    {
                        if (this.ExpectedCallSignature(function, pattern) is { Kind: BoundTypeKind.Function, Components: [var parameters, var returns] })
                        {
                            for (var p = 0; p < literal.Parameters.Count && p < parameters.Components.Count; p++)
                            {
                                if (HirTables.TypeOf(literal.Parameters[p].Type) is { } written)
                                {
                                    CollectTypes(parameters.Components[p], written, false);
                                }
                            }

                            if (literal.ReturnType is not null && HirTables.TypeOf(literal.ReturnType) is { } writtenResult)
                            {
                                CollectTypes(returns, writtenResult, false);
                            }
                        }

                        return;
                    }

                    if (BoundTypeOf(source) is { } actual)
                    {
                        var fixedPattern = FixedPattern.Of(this, pattern, candidateSlots, default);
                        if (this.AdaptInput(source, fixedPattern, actual, scope, null, declaring, out var adapted, out _, out _, deferAcquisition: true))
                        {
                            actual = adapted;
                        }

                        actual = this.SignatureAtFunction(fixedPattern.Type, actual);
                        CollectTypes(pattern, actual, false);
                        if (CallableSlotType(pattern, CallSlotOwner(function)) is not null &&
                            this.ExpectedCallSignature(function, pattern) is { } requiredSignature &&
                            this.TryCallable(actual, scope, out var actualSignature, out _))
                        {
                            CollectTypes(requiredSignature, actualSignature, false);
                        }

                        return;
                    }

                    pattern = this.ExpectedTypeOf(pattern);
                    var node = source.Node!;
                    for (int i = 0, parts = LiteralPartCount(node); i < parts; i++)
                    {
                        var part = LiteralPart(node, i, out var child);
                        if (ExpectedChild(node, child, pattern) is { } position)
                        {
                            CollectArgument(position, part, candidateSlots);
                        }
                    }
                }

                void CollectTypes(BoundType pattern, BoundType actual, bool fillOnly)
                {
                    if (pattern.Kind == BoundTypeKind.Parameter && pattern.Symbol is { } parameter && ContainerSlot(owner, parameter) is var slot && slot >= 0 && slot < count)
                    {
                        var at = (c * slotStride) + slot;
                        if (fixedSlots[at] || (fillOnly && modes[at] != 0))
                        {
                            return;
                        }

                        if (!fillOnly && this.InfersReadReferent(pattern, function, call))
                        {
                            actual = ComparisonReferent(actual);
                        }

                        var mode = (int)this.ShapeOf(actual, function, true).Modes;
                        if (modes[at] == 0)
                        {
                            bindings.SetType(slot, actual);
                        }
                        else if (bindings.Types[slot] is not { } previous || !this.SameShapeBinding(previous, actual))
                        {
                            bindings.SetType(slot, null);
                            mode |= 8; // Keep differing witnesses; equal acquisition modes may still suffice.
                        }

                        modes[at] |= fillOnly ? mode | 16 : mode; // 16: the expected result's fill reached the slot (SPEC 10.8).
                        return;
                    }

                    if (!CollectionEnters(pattern, actual))
                    {
                        return;
                    }

                    for (var p = 0; p < pattern.Components.Count; p++)
                    {
                        CollectTypes(pattern.Components[p], actual.Components[p], fillOnly);
                    }
                }
            }

            // SPEC 7.4.4, 10.5.1 (PLAN G2353): the first failing pair, the one the record names, judged while every failing pair may wait.
            (FunctionKoto Group, FunctionKoto Corresponding, int Slot, BoundType? Left, BoundType? Right)? failed = null;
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

                    for (var d = 0; d < contract.Count; d++)
                    {
                        if (this.MeasureCallInference)
                        {
                            this.inferenceCorrelations++;
                        }

                        var slot = this.shapeDependencies[contract.Start + d];
                        var a = (left * slotStride) + slot;
                        var b = (c * slotStride) + slot;
                        var ma = (AcquisitionModes)(modes[a] & 7);
                        var mb = (AcquisitionModes)(modes[b] & 7);
                        var resultPath = false;
                        var occurs = fixedSlots[a] && fixedSlots[b] ? true : this.SameArgumentEvidence(
                            call,
                            contract.Pair,
                            slot,
                            evaluation.MappingOf(left),
                            evaluation.MappingOf(c),
                            ((modes[a] | modes[b]) & 16) != 0 ? expected : null,
                            out resultPath);
                        if (occurs is { } some &&
                            ((contract.ModeOnly && ma == mb && IsSingleMode(ma)) ||
                            (types[a] is { } ta && types[b] is { } tb && this.SameShapeBinding(ta, tb)) ||
                            (modes[a] == 0 && modes[b] == 0 && some)))
                        {
                            continue;
                        }

                        // A failing pair may wait where no argument evidence reaches the slot and it stands on both results' path: the
                        // call's expected result alone could establish it. A pair that cannot (an extra or differing source, a slot no
                        // result holds) decides the call: it records now, at the first failing pair.
                        failed ??= (contract.Pair.Left, function, slot, types[a], types[b]);
                        if (occurs != false || !resultPath)
                        {
                            this.RecordCorrelation(call, failed.Value.Group, failed.Value.Corresponding, failed.Value.Slot, failed.Value.Left, failed.Value.Right);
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
                this.RecordCorrelation(call, first.Group, first.Corresponding, first.Slot, first.Left, first.Right);
            }

            return false;
        }
        finally
        {
            this.acquisitionFailure = savedAcquisition;
            this.flagScratch.Return(fixedSlots);
            this.infer.Return(bindings);
            this.indexScratch.Return(modes);
            this.typeScratch.Return(types, clearArray: true);
        }
    }
}
