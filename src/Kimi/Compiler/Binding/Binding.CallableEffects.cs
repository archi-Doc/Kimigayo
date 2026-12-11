// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // Each selected use of a bounded Callable clause, once per pass: the running pass's part (PassPart, EnterPass).
    private List<CallableEffectUse> callableEffectUses;

    // SPEC 3.4.3, 7.7.3, 8.10: the Callable a callee value designates, without its acquisition layers: below every ref and uniq layer
    // (ComparisonReferent), where selection continues, and below a concrete handle's or view's layer, whose View Target selection stops at;
    // any other Type is its own (a raw pointer is no layer selection follows, SPEC 3.4.1).
    internal static BoundType? CallableCore(BoundType? type)
    {
        var terminal = type is null ? null : ComparisonReferent(type);
        return terminal is { Kind: BoundTypeKind.Semantics, Components: [var view] } && IsObjectSemantics(terminal.Semantics) ? view : terminal;
    }

    /// <summary>Gets whether confined is available on a Callable subject and signature under the local premises, a proof part.</summary>
    /// <param name="type">The callable Type, without its acquisition layer.</param>
    /// <param name="signature">The selected public signature.</param>
    /// <param name="receiver">The selected receiver acquisition.</param>
    /// <param name="scope">The premises that apply.</param>
    /// <param name="evidence">Collects every applying bound of the matching premises.</param>
    /// <returns>Proven where a matching clause declares confined; Refuted where none does over a complete closure, or where the scope
    /// states no Callable premise that could; Unknown where none does over cut rows, the declaration's refusal read into the proof in
    /// progress (SPEC 8.3.3; BU-22).</returns>
    internal ConstraintProof AvailableCallableEffects(BoundType type, BoundType signature, SemanticsKind receiver, BindingScope scope, List<EffectEvidence>? evidence = null)
    {
        // SPEC 8.3.3 (Finality): where the scope states no premise that could confine the use, no row the cut loses could either, so
        // the miss is exact and reads no limit.
        if (!this.StatesCallableBound(signature, receiver, scope))
        {
            return ConstraintProof.Refuted;
        }

        // SPEC 8.11.4: the evidence is a premise on the Type with the signature, an equal or stronger receiver and the bound: the
        // Type's available Callable rows whose Source is a written premise (a Contract-wide clause carries no bound list), each
        // with the union of the bounds of the clauses of its fact's Statements in its environment (ContractSolver's FirstRows;
        // ConstraintEnvironment.States: the in-place one and each recorded, as an override's inherited premise's, SPEC 6.4.2 step 3).
        // The evidence names the clause's declaration and written premise. A selected use's in-pass read (CallableUseAnswer) is the
        // other reader outside every proof: in its site frame the refusal settles at once at the use (e2-7 R3.3: the open frame's node).
        var confined = false;
        var required = this.CallableContractType(signature, scope);
        var start = this.premiseRows.Count;
        var classes = this.FirstRows(this.CallableContractType(type, scope), scope, this.premiseRows);
        for (var r = start; r < this.premiseRows.Count; r++)
        {
            // A Callable row's Clause is its Raw (ContractSolver's FirstRows over the index's (fact, fact) pairs); `|=` reads every row.
            if (this.premiseRows[r] is { Available: true, Clause.Kind: ConstraintKind.Callable, Raw: { } raw, Stated: { } stated })
            {
                confined |= this.SameCallableSignature(this.CallableContractType(raw.RequiredType!, scope), required) && this.CallablePremiseBound(raw, stated, receiver, evidence);
            }
        }

        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);

        // e2-7 R3.3, SPEC 8.3.3: a miss over cut rows is the limit's, read into the proof in progress in ReadIdentityLimit's proof-channel
        // form, the judge itself with no node (R7-C5 r3): in a conformance's own parts the declaration's one refusal joins the verification
        // scope as L, so a second conformance path of the Type rests on no other path's record (Finality). The inherited reader
        // (VerifyInheritedConformance's CompatibleRequirement) runs before that scope: outside every proof the refusal settles at once
        // (RefuseProof) and the miss rests on no part (PLAN G207). Over complete rows it is Refuted.
        return confined ? ConstraintProof.Proven : this.ReadIdentityLimit(null, scope, classes) ? ConstraintProof.Unknown : ConstraintProof.Refuted;
    }

    private static bool ReceiverCovers(SemanticsMask premise, SemanticsKind receiver)
        => premise == SemanticsMask.Owner || receiver == SemanticsKind.Ref || (premise == SemanticsMask.Uniq && receiver == SemanticsKind.Uniq);

    // SPEC 8.11.4: whether the stated Callable premise `raw` declares a bound that applies to a use with `receiver`: an equal or stronger
    // receiver (ReceiverCovers), then a selectable clause stating it in `stated` with an applying bound (StatedBound). `evidence` collects
    // every such bound; with null it stops at the first.
    private bool CallablePremiseBound(BoundConstraint raw, BindingScope stated, SemanticsKind receiver, List<EffectEvidence>? evidence)
        => ReceiverCovers(raw.Mask, receiver) && this.StatedBound(raw, stated, evidence);

    // SPEC 8.11.4: whether a clause of the clauses the pass may select states `raw` in `stated` (ConstraintEnvironment.States: the
    // in-place Statement and each recorded one, SPEC 6.4.2 step 3) with an applying bound, each named in `evidence` by the clause's
    // declaration and written premise.
    private bool StatedBound(BoundConstraint raw, BindingScope stated, List<EffectEvidence>? evidence)
    {
        var bound = false;
        var clauses = this.selectableEffectClauses;
        for (var i = 0; i < clauses.Count; i++)
        {
            if (clauses[i] is not { Parent: { } owner } clause || HirTables.Constraint(clause) is not { } written ||
                !stated.Constraints!.States(raw, stated.Owner, owner, written))
            {
                continue;
            }

            for (var e = 0; e < clause.EffectBounds.Count; e++)
            {
                var effect = clause.EffectBounds[e];
                if (!this.AppliesBound(effect))
                {
                    continue;
                }

                if (evidence is null)
                {
                    return true;
                }

                bound = true;
                evidence.Add(new(effect, owner, written, clause));
            }
        }

        return bound;
    }

    // SPEC 8.11.4, 8.3.3: whether the scope states a Callable premise that could confine a use with `signature` and `receiver`: a
    // covering receiver and an applying bound (CallablePremiseBound, the row loop's predicate), then the signature, compared only where
    // both ContractType images are free of abstract parts, where ClassForm is the identity and the comparison reads no closure; one
    // with an abstract part counts. Every confining row is such a premise (FirstRows' rows are the facts of the scope's chain, which
    // confine only through States, which holds for direct facts, so reading DirectFacts suffices), so a miss here refutes without the
    // cut, as AvailableEffectBounds' `bounded` does.
    private bool StatesCallableBound(BoundType signature, SemanticsKind receiver, BindingScope scope)
    {
        var use = this.ContractType(signature, scope);
        for (var s = scope; s is not null; s = s.Parent)
        {
            if (s.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var raw in environment.DirectFacts)
            {
                if (raw.Kind == ConstraintKind.Callable && this.CallablePremiseBound(raw, s, receiver, null) && this.ContractType(raw.RequiredType!, scope) is var form &&
                    (form.HasAbstractPart || use.HasAbstractPart || this.SameCallableSignature(form, use)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // SPEC 8.11.4: an implementation's bounded Callable clause its requirement's premises do not declare, from its facts: the clause
    // (Related, role 0) and the requirement (role 1), whose name is read from its declaration.
    private void ReportCallablePremise(Koto use, Kimi.Diagnostics.DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var requirement = this.compilation.SyntaxOf(facts[1].Site);
        use.ReportIn(
            store,
            problem.Requirement,
            problem.Code,
            evidence: [$"the implementation requires {Constants.ConfinedKeyword}, but the premises of requirement {HirTables.Symbol(requirement)!.Name} " +
                "do not declare it"],
            related: [("bound", this.compilation.SyntaxOf(facts[0].Site), "the implementation's bounded Callable Constraint"), ("requirement", requirement, "the requirement whose premises lack the bound")],
            condition: problem.Condition);
    }

    // SPEC 8.11.4: the selected uses of bounded Callable clauses: each selected call, function reference and Type formation, located at
    // its argument or Type argument, with its substituted subject, signature and receiver; enumerated once at the end of the Binding pass,
    // where each use's answer is read (CheckCallableEffectUses).
    private void CollectCallableEffectUses()
    {
        this.callableEffectUses.Clear();
        // A use may select a library callee's bounded clause, so the test reads the clauses the pass may select (review-r1a B2), as
        // AvailableCallableEffects does; the uses collected are the pass's own (its nodes).
        for (var i = 0; i < this.nodes.Count && this.selectableEffectClauses.Count != 0; i++)
        {
            var node = this.nodes[i];
            if (node is InvocationKoto invocation && this.CallOf(invocation) is { } call && this.Library.PresentedTarget(call.Target).Declaration is FunctionKoto function)
            {
                this.CheckCallableEffectUses(node, function.TypeConstraints, SubstitutionOf(function, call), call);
            }

            if (HirTables.TypeOf(node) is { Kind: BoundTypeKind.FunctionItem, Symbol.Declaration: FunctionKoto referenced } item &&
                (node.Parent is null ? null : HirTables.TypeOf(node.Parent)) != item && node is not FunctionKoto)
            {
                var slots = referenced.GenericArguments.Count;
                if (item.Components.Count >= ItemTypeArgumentCount(referenced))
                {
                    var arguments = this.typeScratch.Rent(slots);
                    try
                    {
                        CopyItemArguments(item, referenced, arguments);
                        this.CheckCallableEffectUses(node, referenced.TypeConstraints, SubstitutionOf(referenced, ItemDeclaringType(item, referenced), arguments.AsSpan(0, slots), item.LengthArguments), null);
                    }
                    finally
                    {
                        this.typeScratch.Return(arguments, clearArray: true);
                    }
                }
            }

            if (HirTables.TypeOf(node) is { Kind: BoundTypeKind.Constructed, Symbol.Declaration: DeclarationContainerKoto container } type &&
                (node.Parent is null ? null : HirTables.TypeOf(node.Parent)) != type)
            {
                this.CheckCallableEffectUses(node, container.ConstraintNodes, new CallSubstitution(container, (BoundType[])type.Components, origins: (BoundOrigin[])type.OriginArguments), null);
            }
        }
    }

    private void CheckCallableEffectUses(Koto use, IReadOnlyList<Koto> clauses, in CallSubstitution substitution, CallPlan? call)
    {
        var scope = this.ConstraintScope(use);
        for (var i = 0; i < clauses.Count; i++)
        {
            if (clauses[i] is not IsKoto { EffectBounds.Count: > 0 } clause || HirTables.Constraint(clause) is not { Kind: ConstraintKind.Callable } fact)
            {
                continue;
            }

            var substituted = this.SubstituteConstraint(fact, substitution);

            // SPEC 8.6.4: a selected requirement call's clause reads the Contract's parameters at its reference, as AvailableEffectBounds does.
            substituted = this.ContractConstraint(substituted, scope, null, reference: call?.RequirementContract);
            var subject = substituted.Subject!;
            var receiver = substituted.Mask == SemanticsMask.Ref ? SemanticsKind.Ref : substituted.Mask == SemanticsMask.Uniq ? SemanticsKind.Uniq : SemanticsKind.Owner;
            var at = use;
            // A written generic callee's Type argument locates the use; a pinned call has no written callee (DECISIONS R7-M210).
            if ((use is InvocationKoto invocation ? invocation.Method : use) is { } written && KotoHelper.UnwrapParentheses(written) is GenericsKoto generic &&
                fact.Subject?.Symbol is { Slot: var slot } &&
                (uint)slot < (uint)generic.TypeArguments.Count && HirTables.TypeOf(generic.TypeArguments[slot]) is { } argumentType &&
                ReferenceEquals(this.ContractType(argumentType, scope), subject))
            {
                at = generic.TypeArguments[slot];
            }

            if (call is not null)
            {
                for (var a = 0; a < call.ArgumentOperations.Length; a++)
                {
                    var argument = call.ArgumentOperations[a];
                    if (argument.Source is { } source && CallableCore(argument.ParameterType) is { } parameter &&
                        ReferenceEquals(parameter, subject))
                    {
                        at = source;
                        break;
                    }
                }
            }

            var found = new CallableEffectUse(at, use, clause, subject, substituted.RequiredType!, receiver);
            this.callableEffectUses.Add(found);

            // SPEC 8.3.3: the obligation's answer (CallableUseAnswer), read while the pass records, in a site frame at the use outside
            // every proof, so a negative answer over cut rows is refused at its use; the read decides no obligation (A4's, after the pass).
            var frame = this.BeginConsultation(at);
            this.CallableUseAnswer(found);
            this.DropConsultation(frame);
        }
    }

    // A selected use of a bounded Callable clause: where a failure is located, the use whose premises apply, the clause, and its substituted
    // subject, signature and receiver.
    internal readonly record struct CallableEffectUse(Koto At, Koto Use, IsKoto Clause, BoundType Subject, BoundType Signature, SemanticsKind Receiver);
}
