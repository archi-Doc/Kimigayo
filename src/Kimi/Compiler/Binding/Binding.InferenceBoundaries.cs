// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The callee's own Type slot a part of a Type names itself, -1 for none: directly, as the selector of an `s/U` application or
    // adaptation, or as the target projection of a pair slot (the one owner of the own-slot kinds). With MentionsSlots, its input is a
    // Type of the callee's declaration (a parameter pattern, S, or a Callable Constraint's subject or required signature), never a Type
    // of the call's scope, whose caller may be the callee or share its Container's slots (G1406-68). Whether a slot is open is its
    // seeding's mark (SlotFrame.OpenMarks), and whether it is bound is the frame's; neither is read from a binding's symbol or from its
    // identity with the slot.
    private static int OwnSlot(BoundType type, Koto function)
        => type.Kind is BoundTypeKind.Parameter or BoundTypeKind.SemanticsApplication or BoundTypeKind.SemanticsAdaptation or BoundTypeKind.TargetProjection &&
            type.Symbol is { } symbol ? ContainerSlot(function, symbol) : -1;

    // Whether a length names one of the callee's length slots in `slots`.
    private static bool MentionsLength(BoundLength length, Koto function, SlotSet slots)
        => length.Parameter is { } parameter ? ContainerSlot(function, parameter) is >= 0 and var slot && slots.Contains(slot)
            : (length.Left is { } left && MentionsLength(left, function, slots)) || (length.Right is { } right && MentionsLength(right, function, slots));

    // The callee's Type and length slots that are still unbound (SPEC 10.8: a slot is either).
    private static SlotSet UnboundSlots(Koto binder, ReadOnlySpan<BoundType?> arguments, ReadOnlySpan<BoundLength?> lengths, ref SlotSet slots)
    {
        slots.Clear();
        for (var g = 0; g < CallOwnSlots(binder).Count; g++)
        {
            if (CallOwnSlots(binder)[g] is LengthParameterKoto ? lengths[g] is null : arguments[g] is null)
            {
                slots.Add(g);
            }
        }

        return slots;
    }

    // Whether `type`, a Type of the callee's declaration (OwnSlot's input), names one of the callee's slots in `slots`: a Type slot
    // directly, as the selector of an `s/U` application or as the target projection of a pair slot, or a length slot in a fixed array's
    // length. Each distinct part is visited once in one query of visitedParts (DECISIONS BU-19, BU-55; PLAN G140 U3: a closed pattern
    // met as the identical Type, BU-294 (b), is walked whole).
    private bool MentionsSlots(BoundType type, Koto function, SlotSet slots)
    {
        if (slots.IsEmpty)
        {
            return false;
        }

        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return this.SlotPart(type, function, slots, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    // Whether `type`, a pattern of the callee's declaration, holds the Type slot `slot` of `function` itself above every nested signature and
    // outside a projection's subject, so a Type that stands for the pattern holds the slot's whole solution; each distinct part once in `query`.
    private bool HoldsSlot(BoundType type, Koto function, int slot)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return this.HoldsSlot(type, function, slot, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    private bool HoldsSlot(BoundType type, Koto function, int slot, uint query)
    {
        if (type.Kind is BoundTypeKind.Function or BoundTypeKind.AssociatedProjection || !this.FirstVisit(type, query))
        {
            return false;
        }

        var holds = type.Kind == BoundTypeKind.Parameter && OwnSlot(type, function) == slot;
        for (var i = 0; i < type.Components.Count && !holds; i++)
        {
            holds = this.HoldsSlot(type.Components[i], function, slot, query);
        }

        return holds;
    }

    private bool SlotPart(BoundType type, Koto function, SlotSet slots, uint query)
    {
        if (OwnSlot(type, function) is >= 0 and var slot && slots.Contains(slot))
        {
            return true;
        }

        if (type.LengthExpression is { } length && MentionsLength(length, function, slots))
        {
            return true;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            if (this.FirstVisit(type.Components[i], query) && this.SlotPart(type.Components[i], function, slots, query))
            {
                return true;
            }
        }

        return false;
    }

    // FixedPattern.NamesOpenSlot (DECISIONS BU-294 (b)): whether `pattern`, as the callee declares it (MentionsSlots' input), names a slot
    // that `fixedSlots` leaves open (OpenSlots); a FixedSlots without an owner holds no call slot (a value call's). Its other readers are
    // SlotSolution.InferParts and InferAdaptedParts: whether a position's pattern is one the candidate fixes (SPEC 10.5.1 ¶2).
    private bool NamesOpenSlot(BoundType pattern, in FixedSlots fixedSlots, in SlotSet formed)
    {
        if (fixedSlots.Owner is not { } owner)
        {
            return false;
        }

        var open = this.OpenSlots(owner, fixedSlots, formed);
        try
        {
            return this.MentionsSlots(pattern, owner, open);
        }
        finally
        {
            this.ReturnSlotSet(open);
        }
    }

    // SPEC 10.8 (PLAN G2824): the same question of a length part, a fixed array's length (MentionsLength): Infer's MisfitLength.
    private bool NamesOpenSlot(BoundLength length, in FixedSlots fixedSlots)
    {
        if (fixedSlots.Owner is not { } owner)
        {
            return false;
        }

        var open = this.OpenSlots(owner, fixedSlots, default);
        try
        {
            return MentionsLength(length, owner, open);
        }
        finally
        {
            this.ReturnSlotSet(open);
        }
    }

    // The slots of `owner` (CallSlotCount) that `fixedSlots` does not fix (FixedSlots.Fixes) and in which FittedPattern formed no layer
    // (`formed`), rented (ReturnSlotSet): the open slots NamesOpenSlot reads.
    private SlotSet OpenSlots(Koto owner, in FixedSlots fixedSlots, in SlotSet formed)
    {
        var count = CallSlotCount(owner);
        var open = this.RentSlotSet(count);
        for (var slot = 0; slot < count; slot++)
        {
            if (!fixedSlots.Fixes(slot) && !formed.Contains(slot))
            {
                open.Add(slot);
            }
        }

        return open;
    }

    // G1406-72, G1406-74 (SPEC 10.5.2, 10.8, 8.2.3, 8.3.3; it supersedes G1406-66's closure-key rule): whether the Limited S reading
    // `read` can bind a slot of `boundary`, the slots the call leaves unbound. It can only where one of the candidate's Callable
    // Constraints (CandidateClauses) is judged and its required signature names one of those slots (MentionsSlots). A Constraint needing
    // an unbound slot is not judged (SPEC 10.8) unless an identity premise links the slot to a Type slot of the call outside `boundary`:
    // then whether its subject is bound is the identity reading's answer. `unlinked` holds the other slots of `boundary`; the links are
    // `read`'s connected parts (SamePart, G1406-76), its node key a slot's own Type, and a length slot is never a node. The cut adds
    // identities within a linked set, never premises, so the link sets do not depend on it.
    private bool JudgedSignatureNames(in SlotSolution solution, SlotSet boundary, IdentityClasses read)
    {
        var (owner, slots) = (solution.SlotOwner, CallOwnSlots(solution.Function));
        var unlinked = this.RentSlotSet(slots.Count);
        try
        {
            for (var g = 0; g < slots.Count; g++)
            {
                var linked = false;
                for (var h = 0; !linked && boundary.Contains(g) && slots[g] is not LengthParameterKoto && h < slots.Count; h++)
                {
                    linked = !boundary.Contains(h) && slots[h] is not LengthParameterKoto && read.SamePart(HirTables.Symbol(slots[g])!.Type!, HirTables.Symbol(slots[h])!.Type!);
                }

                if (boundary.Contains(g) && !linked)
                {
                    unlinked.Add(g);
                }
            }

            for (var list = 0; list < 2; list++)
            {
                var clauses = CandidateClauses(solution.Binder, owner, list);
                for (var c = 0; clauses is not null && c < clauses.Count; c++)
                {
                    if (clauses[c] is IsKoto clause && HirTables.Constraint(clause) is { Kind: ConstraintKind.Callable, Subject: { } subject, RequiredType: { } required } &&
                        this.MentionsSlots(required, owner, boundary) && !this.MentionsSlots(subject, owner, unlinked))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
        finally
        {
            this.ReturnSlotSet(unlinked);
        }
    }

    // SPEC 10.5, 10.8: an unbound slot's record (FailUnboundSlots at a call, FailUnfixedReference at a reference): the slot's Type parameter
    // (role 0), shown as the declaration with its name as the evidence, and the waiting argument whose fixed expected call signature holds
    // it (role 1).
    private void ReportUnboundTypeArgument(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var slot = (TypeKoto)this.compilation.SyntaxOf(facts[0].Site);
        (string Role, Koto At, string? Label)[] related = facts is [_, { Kind: ProblemFactKind.Related, Value: 1 } argument, ..]
            ? [("declaration", slot, null), ("argument", this.compilation.SyntaxOf(argument.Site), null)]
            : [("declaration", slot, null)];
        node.ReportIn(store, problem.Requirement, problem.Code, evidence: [slot.Identifier], related: related, condition: problem.Condition);
    }

    // SPEC 10.8: the required structural and length slots that no evidence binds, other than an F that a waiting argument binds (SPEC
    // 10.5); a slot whose binding holds an open atom is as unbound for the candidate's Constraints (Binding.OpenSlots, PLAN G924 v3-A).
    private void UnsolvedSlots(InvocationKoto call, in FnSig signature, ReadOnlySpan<BoundType?> arguments, ReadOnlySpan<BoundLength?> lengths, ReadOnlySpan<int> mapping, ref SlotSet unsolved)
    {
        var binder = signature.Binder;
        UnboundSlots(binder, arguments, lengths, ref unsolved);
        for (var g = 0; g < CallOwnSlots(binder).Count; g++)
        {
            if (arguments[g] is { ContainsOpenSlot: true } || lengths[g] is { ContainsOpenSlot: true })
            {
                unsolved.Add(g);
            }
        }

        var waiting = new WaitingSlots(ref unsolved, CallSlotOwner(binder));
        for (var a = 0; a < mapping.Length; a++)
        {
            if (this.ParameterOf(signature, mapping[a]) is { } pattern)
            {
                this.TakeWaiting(PartAt(call, a), pattern, CallSlotOwner(binder), waiting);
            }
        }
    }

    // Whether the waiting parts of an argument bind every slot of its parameter Type that no evidence binds (SPEC 10.5, 10.8), so the
    // position is completed with them after selection instead of left open. `rest` is scratch.
    private bool WaitingPartsBind(in ArgumentPart part, BoundType pattern, FunctionKoto function, SlotSet unbound, ref SlotSet rest)
    {
        rest.Clear();
        for (var g = 0; g < CallOwnSlots(function).Count; g++)
        {
            if (unbound.Contains(g))
            {
                rest.Add(g);
            }
        }

        this.TakeWaiting(part, pattern, CallSlotOwner(function), new WaitingSlots(ref rest, CallSlotOwner(function)));
        return !this.MentionsSlots(pattern, CallSlotOwner(function), rest);
    }

    // The fixed expected call signature of a parameter (SPEC 10.5): the Callable signature of its F, `ref/F` or `uniq/F`, or its common
    // Function Type; null otherwise.
    private BoundType? ExpectedCallSignature(FunctionKoto function, BoundType pattern)
    {
        if (CallableSlotType(pattern, CallSlotOwner(function)) is { } slotType)
        {
            return this.TryCallable(slotType, this.ConstraintScope(function), out var required, out _) ? required : null;
        }

        return pattern.Kind == BoundTypeKind.Function ? pattern : null;
    }

    // An open position stays open only while its parameter Type still holds an unsolved slot; a later literal default may have closed it,
    // and then the position was never fitted, so the candidate stays pending.
    private bool OpenPositionsHold(in SlotSolution solution, SlotSet open, SlotSet openSignatures, SlotSet unsolved)
    {
        var call = solution.Call;
        var function = solution.Function;
        for (var i = 0; i < PartCount(call); i++)
        {
            if (!open.Contains(i) && !openSignatures.Contains(i))
            {
                continue;
            }

            var pattern = this.ParameterOf(solution.Signature, solution.Mapping[i])!;
            var signature = open.Contains(i) ? pattern : this.ExpectedCallSignature(function, pattern);
            if (signature is null || !this.MentionsSlots(signature, CallSlotOwner(function), unsolved) ||
                solution.Type(signature) is not null)
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 23.1.2, 10.8 (Unbound slots; DECISIONS U1.6h-1): the unsolved slots at whose position a part's own binding failed
    // (PartFailed: a nested call the defaults resolved alone awaits no more, EndAwait) rest on that part and leave `unsolved`, by
    // the positions of [start, end) (a join's sources, an aggregate's elements: ChildPositions); the slots left are the call's own
    // boundary. Returns such a part, null when there is none; `scratch` is empty before and after.
    private Koto? RestSlots(int start, BoundType pattern, FunctionKoto selected, ref SlotSet unsolved, ref SlotSet scratch)
    {
        var end = this.positionParts.Count;
        if (!this.MentionsSlots(pattern, CallSlotOwner(selected), unsolved))
        {
            return null;
        }

        for (var i = start; i < end; i++)
        {
            if (!this.PartFailed(this.positionParts[i]))
            {
                continue;
            }

            for (var g = 0; g < CallSlotCount(selected); g++)
            {
                scratch.Add(g);
                if (unsolved.Contains(g) && this.MentionsSlots(pattern, CallSlotOwner(selected), scratch))
                {
                    unsolved.Remove(g);
                }

                scratch.Remove(g);
            }

            return this.positionParts[i].Location;
        }

        // A whole that a bare slot takes keeps the slot at each of its places (SlotSolution.DefaultChildren likewise).
        Koto? failed = null;
        for (var i = 0; i < this.ChildPositions(start, end); i++)
        {
            var child = this.positionParts.Count;
            var element = this.AddChildPosition(start, end, i, pattern) ?? pattern;
            failed = this.RestSlots(child, element, selected, ref unsolved, ref scratch) ?? failed;
            this.ClosePosition(child);
        }

        return failed;
    }

    // SPEC 10.6, 10.8: the selected candidate leaves a required structural slot that neither explicit Type arguments nor evidence bind. The
    // call is UnboundTypeArgument_Kd, whose record relates the first such slot in declaration order (its Type parameter, role 0) and the
    // waiting argument whose fixed expected call signature holds it (role 1); the checks that need the slot are derived. An anonymous
    // argument whose fixed expected call signature has closed parameter Types is still checked with them, its result inferred from its
    // body, so that its independent problems stay visible; one with open parameter Types, and every other argument that the open slot
    // leaves without a Type, rests on the call. Where every unsolved slot stands at a position with a part whose own
    // binding failed (RestSlots), the call rests on such a part instead (SPEC 23.1.2; DECISIONS U1.6h-1): its record is that part's.
    // Otherwise the record names the first slot that does not rest (`boundary`): a slot at a failed part's position is no independent fact.
    // The record is the selection's (RecordSelection), so a call that already failed keeps its first failure. Where the candidate's
    // callable evidence missed a call signature over a Limited reading (its row's two, InferCallableSignatures), the slot that
    // signature could bind is the limit's instead (ReadIdentityLimit; SPEC 8.3.3, G1406-65 12a (ii)): the argument's known call
    // signature's (`callableRead`, the call's scope, which crosses only the caller's Constraints), else S's (`requiredRead`, the
    // callee's scope) only where S could bind a slot of `boundary` (JudgedSignatureNames; G1406-72: p4-inferred, b-pfx, t1; G1406-74:
    // b-pfx-zp, t2; G1406-68: r2, a recursive call, reads the first).
    private BoundType? FailUnboundSlots(in SlotSolution solution, ReadOnlySpan<BoundArgumentOperation> operations, IdentityClasses? callableRead, IdentityClasses? requiredRead)
    {
        var (call, selected, scope, self, declaringType) = (solution.Call, solution.Function, solution.Scope, solution.Self, solution.DeclaringType);
        var slots = solution.Types;
        var lengths = solution.Lengths;
        var mapping = solution.Mapping;
        var firstSlot = this.RentSlotSet(CallSlotCount(selected));
        var boundary = this.RentSlotSet(CallSlotCount(selected));
        try
        {
            this.UnsolvedSlots(call, solution.Signature, slots, lengths, mapping, ref boundary);
            var limit = callableRead is { Limited: true } ? callableRead
                : requiredRead is { Limited: true } && this.JudgedSignatureNames(solution, boundary, requiredRead) ? requiredRead : null;
            Koto? failed = null;
            for (var i = 0; i < PartCount(call); i++)
            {
                var position = this.OpenPosition(PartAt(call, i));
                failed = this.RestSlots(position, this.ParameterOf(solution.Signature, mapping[i])!, selected, ref boundary, ref firstSlot) ?? failed;
                this.ClosePosition(position);
            }

            if (failed is not null && boundary.IsEmpty)
            {
                return this.CompleteDependent(call, failed);
            }

            var first = boundary.First();
            firstSlot.Add(first);
            Koto? waiting = null;
            for (var i = 0; i < PartCount(call); i++)
            {
                var argument = PartAt(call, i);
                var inner = Core(argument);
                var pattern = this.ParameterOf(solution.Signature, mapping[i])!;
                var kind = this.KindOf(inner);
                var signature = this.IsWaitingCallable(inner) ? this.ExpectedCallSignature(selected, pattern) : null;
                var holds = signature is { Kind: BoundTypeKind.Function, Components.Count: 2 } && this.MentionsSlots(signature, CallSlotOwner(selected), firstSlot);
                if (holds && waiting is null)
                {
                    waiting = argument.Node!;
                }

                if (kind == PartKind.Function && this.AwaitsCall(inner) && inner.Node! is FunctionKoto closure)
                {
                    var parameters = signature is { Kind: BoundTypeKind.Function, Components.Count: 2 } ? this.CallType(signature.Components[0], selected, slots, scope, self, solution.Origins, solution.Inputs, declaringType, lengths) : null;
                    var result = parameters is null ? null : this.CallType(signature!.Components[1], selected, slots, scope, self, solution.Origins, solution.Inputs, declaringType, lengths);
                    if (parameters is not null)
                    {
                        // SPEC 10.5: the closed parts of S guide the body; its inferred result is never evidence for the slot.
                        this.BindClosureArgument(argument.Node!, closure, scope, this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [parameters, result ?? BoundType.Unit], binder: signature!.Binder), new(result is null, 0));
                    }
                    else
                    {
                        this.MarkOmittedHeaders(closure, call);
                    }

                    continue;
                }

                if (kind != PartKind.Reference && BoundTypeOf(argument) is null && operations[i].ParameterType is null)
                {
                    // SPEC 23.1.2: an argument at an open position, such as `.None` at Option<T>, has no Type without the slot.
                    this.CompleteDependent(argument.Node!, call);
                }
            }

            if (this.ReadIdentityLimit(call, scope, limit))
            {
                return null;
            }

            this.candidateFacts.Add(new(ProblemFactKind.Related, this.FactSite(CallOwnSlots(selected)[first]), 0));
            if (waiting is not null)
            {
                this.candidateFacts.Add(new(ProblemFactKind.Related, this.FactSite(waiting), 1));
            }

            return this.RecordSelection(call, BindingFailure.UnboundTypeArgument);
        }
        finally
        {
            this.ReturnSlotSet(boundary);
            this.ReturnSlotSet(firstSlot);
        }
    }

    // SPEC 23.1.2: omitted header Types need the selection's expectation; they rest on the call without the body being checked, and an
    // independent written-Type error stays its own record.
    private void MarkOmittedHeaders(FunctionKoto closure, Koto cause)
    {
        for (var i = 0; i < closure.Parameters.Count; i++)
        {
            var parameter = closure.Parameters[i];
            if (parameter.Type is SyntaxFormKoto { Akind: KotoKind.InferredType } inferred)
            {
                this.CompleteDependent(inferred, cause);
            }
        }
    }
}
