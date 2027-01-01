// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1402 // The metadata form beside the member binding that produces it.

/// <summary>A sequence's metadata member, which Binding serves without a call: <see cref="Binding.FormOf"/> gives a node's.</summary>
internal enum BuiltinForm : byte
{
    None,
    Length, // A sequence's length (SPEC 4.7).
    IsEmpty,
    Indices, // The ResolvedRange from 0 to the length (SPEC 4.6.2).
    Capacity, // An Array's or a Dictionary's capacity (SPEC 4.9.5).
}

/// <summary>A metadata member that the language gives sequences, and that no text declares (SPEC 4.7.3, 4.9.5).</summary>
/// <param name="Name">Its spelling.</param>
/// <param name="Form">Its form.</param>
/// <param name="Result">Its Type; null for the library's <c>ResolvedRange</c>.</param>
/// <param name="Of">The sequences that have it.</param>
internal sealed record SequenceMetadata(string Name, BuiltinForm Form, BoundType? Result, BoundTypeKind[] Of);

public sealed partial class Binding
{
    // The one list of the metadata members: for the look-up of a member, and for who tells of a Type what its text does not say.
    private static readonly SequenceMetadata[] SequenceMembers =
    [
        new("length", BuiltinForm.Length, BoundType.ISize, [BoundTypeKind.FixedArray, BoundTypeKind.Slice, BoundTypeKind.Array, BoundTypeKind.Dictionary]),
        new("isEmpty", BuiltinForm.IsEmpty, BoundType.Boolean, [BoundTypeKind.Slice, BoundTypeKind.Array]),
        new("indices", BuiltinForm.Indices, null, [BoundTypeKind.FixedArray, BoundTypeKind.Slice, BoundTypeKind.Array]),
        new("capacity", BuiltinForm.Capacity, BoundType.ISize, [BoundTypeKind.Array, BoundTypeKind.Dictionary]),
    ];

    /// <summary>Lists the metadata members of a sequence Type of the library.</summary>
    /// <param name="type">The Name of its declaration, which is that of its kind: <c>Array</c>, <c>Slice</c> or <c>Dictionary</c>.</param>
    /// <returns>The Name and the Type of each; none of another Type.</returns>
    internal static IEnumerable<(string Name, string Type)> MetadataOf(string type)
        => SequenceMembers.Where(x => Array.Exists(x.Of, y => y.ToString() == type)).Select(static x => (x.Name, x.Result?.ToString() ?? nameof(KimiDeclarationId.ResolvedRange)));

    // The built-in form of a published node: a sequence's metadata by its member (SequenceMember), which the MIR builder reads.
    internal static BuiltinForm FormOf(Koto node)
        => HirTables.Op(node) == HirOp.PrimitiveOp && node is MemberAccessKoto member ? SequenceMember(member)?.Form ?? BuiltinForm.None : BuiltinForm.None;

    // SPEC 4.7, 4.6.2, 4.9.5: the metadata member of a sequence a member access names, by its spelling; null for another name.
    private static SequenceMetadata? SequenceMember(MemberAccessKoto source)
    {
        if (source.Right is IdentifierNameKoto { IdentifierName: var name })
        {
            foreach (var member in SequenceMembers)
            {
                if (member.Name == name)
                {
                    return member;
                }
            }
        }

        return null;
    }

    // SPEC 4.7, 4.9.5: whether a bound node is a sequence's metadata, a value and no declared member.
    private static bool IsMetadata(Koto node) => node is MemberAccessKoto member && HirTables.Symbol(member) is null && SequenceMember(member) is not null;

    // A Range<S, E> or ClosedRange<S, E>, whose iteration condition is `S is PrimitiveInteger` and `E is S` (SPEC 4.6.4).
    private static bool IsRangeShape(BoundType subject)
        => subject is { Symbol.LibraryDeclaration: KimiDeclarationId.Range or KimiDeclarationId.ClosedRange, Components.Count: 2 };

    // SPEC 14.6.2, 15.1.6, 3.4.3: the Subject Place, the entry's receiver with no written position, takes the node that holds it as the
    // entry's receiver as its Parent (the member entry's callee; the requirement entry's call, pinned with no callee, DECISIONS
    // R7-M210), so its Parent chain reaches the loop as a written receiver's does: Binding's position rules never read it as a Discard
    // Context position, and the loop's ConstraintScope and premises judge it. A written Iterable keeps the loop. BindIteration's Subject
    // test is repeated here because each entry is built through here (BindEntryMember, BindEntryRequirement). A requirement entry's
    // Subject is its pin's receiver, bound once (BindIterationSubject) and never as an argument, so there the link gives only that chain.
    private static T EntryCallee<T>(ForKoto source, Koto operand, T callee)
        where T : Koto
    {
        if (ReferenceEquals(operand, HirTables.Iteration(source)!.Subject))
        {
            operand.Parent = callee;
        }

        return callee;
    }

    private bool BindSequenceMember(MemberAccessKoto source, BindingScope scope, out BoundType? result)
    {
        result = null;
        if (SequenceMember(source) is not { } member)
        {
            return false;
        }

        // SPEC 3.4.3, 4.7, 12.5.1: metadata shares access through every safe value-reference layer to the sequence (ReadTerminal, as an
        // element's CollectionBelowLayers); a raw pointer or an object handle is not followed.
        var receiver = this.BindNode(source.Left, scope);
        receiver = this.ReadTerminal(receiver, scope) ?? receiver;

        var utf8 = receiver?.Symbol?.LibraryDeclaration == KimiDeclarationId.Utf8Slice;
        if (!utf8 && receiver?.Kind is not (BoundTypeKind.FixedArray or BoundTypeKind.Slice or BoundTypeKind.Array or BoundTypeKind.Dictionary))
        {
            return false; // A ResolvedRange exposes its fields and computed Properties through the library struct (SPEC 4.6.2).
        }

        // A Utf8Slice declares its length, which is served here.
        if (utf8 ? member.Form != BuiltinForm.Length : !member.Of.Contains(receiver!.Kind))
        {
            result = this.Record(source, BindingRequirement.MissingName, []);
            return true;
        }

        result = member.Result ?? this.ResolvedRangeType;
        Complete(source.Right, result);
        Complete(source, result);
        return true;
    }

    private BoundType? BindIteration(ForKoto source, BindingScope scope)
    {
        var bound = this.BindNode(source.Iterable, scope);
        var iteration = HirTables.Iteration(source);
        if (iteration is null)
        {
            HirTables.WriteIteration(source, iteration = new(source));
        }

        iteration.Decomposition.Reset(null);
        iteration.Scope.Parent = scope;
        (iteration.Scope.Function, iteration.Scope.Body) = (scope.Function, scope.Body);
        this.ResetSynthetic(iteration.Subject);

        // SPEC 15.1.6, 14.6.2: the Subject acquired by the match's rule; one borrowed in place is the Subject Place `$for.subject`, the
        // entry call's input at the Place's Type, and any other the iterable itself.
        var operand = this.BorrowsInPlace(source.Iterable, bound) ? iteration.Subject : source.Iterable;
        var iterable = this.AcquireSubject(source, source.Iterable, bound, out var borrow, out var mode);
        HirTables.WriteMode(source, mode);
        if (ReferenceEquals(operand, iteration.Subject))
        {
            this.BindIterationSubject(iteration, iterable!);
        }

        // Every loop uses its Subject's Kimigayo entry, selected by the Subject mode, and iterator: a Dynamic Array's, Dictionary's,
        // fixed array's and Slice's (SPEC 14.6.2, 22.1.2.5) and a ResolvedRange's RangeIterator<isize> (SPEC 4.6.4) included.
        BoundType? element = null;
        var userEntry = iterable is not null && this.BindUserIteration(source, scope, iterable, operand, out element);

        // SPEC 14.6.2, 15.1.6: Some delivers one owned item, independently of the entry mode, which the ordinary match plan
        // decomposes: a parenthesized binding by the item's Tuple position, selected by the Pattern layer step, and one Binding position
        // per slot, which takes its element as it is; a single slot binds the item unchanged.
        var decomposition = userEntry ? this.BeginIterationStep(source, element!, borrow, bound) : null;
        var reach = new PatternReach(PatternAccessMode.Owned, null, OwnedPart: true);
        var tuple = element;
        if (decomposition is not null && source.IsTupleBinding)
        {
            tuple = this.SelectLayers(decomposition, element!, scope, ref reach, out var layers);
            var item = new BoundPattern(HirTables.Iteration(source)!.Item, element!, BoundPatternKind.Tuple, 0, 0, decomposition.PositionStorage[0].End);
            decomposition.PositionStorage.Add(item with { AccessMode = reach.Access, ImplicitFollows = layers, OwnedPart = reach.OwnedPart, Dependency = reach.Origin });
        }

        var result = this.BeginResult(source, scope, BoundType.Unit);
        Koto? duplicate = null;
        for (var i = 0; i < source.Bindings.Count; i++)
        {
            var name = source.Bindings[i];
            duplicate ??= HirTables.Symbol(name)!.Next is not null ? name : null;
            var slot = !source.IsTupleBinding ? element : tuple?.Kind == BoundTypeKind.Tuple && i < tuple.Components.Count ? tuple.Components[i] : null;
            var symbol = HirTables.Symbol(name)!;
            symbol.Type = null; // A decomposed slot's is formed from its position once every slot is bound (FormBindingTypes).
            symbol.BindsReference = reach.Access != PatternAccessMode.Owned;
            if (decomposition is not null && slot is not null)
            {
                // Acquired by the match's rule, when the match's bindings are (AcquireReferenceBindings, CompleteIterationAcquisitions).
                var parent = source.IsTupleBinding ? 1 : 0;
                var position = new BoundPattern(name, slot, BoundPatternKind.Binding, parent, parent * i, decomposition.Positions.Count + 1);
                decomposition.PositionStorage.Add(position with
                {
                    BodySymbol = symbol,
                    WholePosition = true,
                    AccessMode = reach.Access,
                    OwnedPart = reach.OwnedPart,
                    Dependency = reach.Origin,
                });
            }
        }

        if (decomposition is not null)
        {
            this.FormBindingTypes(decomposition, source, source.Iterable, element);
            this.EndIterationStep(source, decomposition, tuple);
            this.AcquireReferenceBindings(decomposition); // Before the body, which states the item bindings' atoms.
        }

        // The Subject and the item's shape are judged before the names and the body, which rest on them (SPEC 23.1.2).
        var failed = iterable is null || !userEntry;
        if (iterable is not null && !userEntry)
        {
            this.FailIterationSubject(source, scope, iterable);
        }
        else if (!failed && source.IsTupleBinding && (tuple?.Kind != BoundTypeKind.Tuple || tuple.Components.Count != source.Bindings.Count))
        {
            this.Record(source, BindingRequirement.TypeMismatch, []);
            failed = true;
        }

        for (var i = 0; i < source.Bindings.Count; i++)
        {
            // SPEC 23.1.2: a binding of a failed iterable or loop rests on it, as a local rests on a failed initializer (BindReference).
            _ = iterable is null ? this.CompleteDependent(source.Bindings[i], source.Iterable)
                : HirTables.Symbol(source.Bindings[i])!.Type is { } item ? Complete(source.Bindings[i], item) : this.CompleteUntyped(source.Bindings[i], source.Iterable, source);
        }

        this.BindNode(source.Body, scope);
        if (duplicate is not null)
        {
            // The repeated name reports the duplicate at the later binding (SPEC 23.1.2); the loop rests on it.
            return this.CompleteDependent(source, duplicate);
        }

        return failed ? this.CompleteUntyped(source, source.Iterable) : this.FinishResult(source, result);
    }

    // SPEC 14.6.2: a missing entry conformance is an error of the Subject, decided like any other Contract requirement:
    // refuted for a Type that lacks it, unproven for one whose conformance is not established, such as an unconstrained Type
    // parameter. A proven conformance whose entry or step did not bind remains an implementation boundary of the loop.
    private void FailIterationSubject(ForKoto source, BindingScope scope, BoundType subject)
    {
        var entry = this.IterationEntry(source, scope, ref subject);
        var proposition = this.Proposition(subject, entry);
        var proof = this.ProveConstraint(proposition, scope, source);
        if (proof == ConstraintProof.Proven)
        {
            // SPEC 23.1.2: the boundary's input is the entry or step call that did not bind.
            var input = this.FailedInput(HirTables.EntryCall(source)) ?? this.FailedInput(HirTables.Iteration(source)!.Next);
            this.Record(source, BindingRequirement.Unsupported, input is { } failed ? [failed] : []);
            return;
        }

        // SPEC 4.6.4: a range Subject's record relates its selected entry (role 2, "entry") and keeps the proposition, whose boundary Types
        // it shows; the constraint family's record (RecordConstraint), whose read keeps an iterable's first failure (RangeDiagnosticTest's
        // `missing..3`).
        this.RecordConstraint(
            source.Iterable,
            proof,
            proof != ConstraintProof.Error && IsRangeShape(subject) ? [new(ProblemFactKind.Related, this.FactSite(entry.Declaration), 2), this.PropositionFact(source.Iterable, proposition)] : [],
            BindingState.Invalid);
    }

    // SPEC 14.6.2, 3.4.3: the Subject mode selects the entry, which a borrowing mode searches at the referent of every
    // reference layer.
    private BindingSymbol IterationEntry(ForKoto source, BindingScope scope, ref BoundType subject)
    {
        if (HirTables.Mode(source) == SubjectMode.ByValue)
        {
            return this.Library.IntoIterable;
        }

        // SPEC 14.6.2, 3.4.3: the borrowing entry is selected through the safe value-reference layers (LayerBelow; a pair layer as
        // member lookup follows it, FollowablePair: no Constraint names a pair's whole Type, so none stops it here).
        subject = this.LayersTerminal(subject, scope);
        return HirTables.Mode(source) == SubjectMode.Exclusive ? this.Library.UniqIterable : this.Library.Iterable;
    }

    private bool BindUserIteration(ForKoto source, BindingScope scope, BoundType subject, Koto operand, out BoundType? item)
    {
        item = null;
        var entry = this.IterationEntry(source, scope, ref subject);
        var method = HirTables.Mode(source) == SubjectMode.ByValue ? "intoIterator" : HirTables.Mode(source) == SubjectMode.Exclusive ? "iterateUniq" : "iterate";
        // SPEC 8.3.3: a conditional conformance whose condition is refuted supplies no entry; the Subject is then diagnosed.
        // A range's condition is decided at the Subject as well when it is only unproven, so the loop reports it once there
        // (SPEC 4.6.4).
        // A built-in Type's entry conformance is the witness table's (SPEC 22.1): it adds no member, so its requirement is the call.
        var library = WitnessGroup(subject, entry.LibraryDeclaration) is { } group && this.ContractWitness(group, entry) is not null;
        var nominal = library || (subject.Symbol is { Declaration: StructKoto or EnumKoto } && this.SelectConformance(subject, entry.Type!, scope, source, out _) is not null &&
                this.ProveConstraint(subject, entry, scope, source) is var proof &&
                (proof == ConstraintProof.Proven || (proof != ConstraintProof.Refuted && !IsRangeShape(subject))));
        if (!nominal && !this.Supply(this.Proposition(subject, entry), scope).Positive)
        {
            return false;
        }

        // The entry call is bound in the loop's scope, as its next call is (BindIterationNext): its input may be the Subject Place.
        this.projectionUses.Add((source, subject, entry, false));
        var loop = HirTables.Iteration(source)!.Scope;
        if ((library ? this.BindEntryRequirement(source, loop, subject, operand, entry) : this.BindEntryMember(source, loop, operand, method)) is not { } iterator)
        {
            return false;
        }

        this.projectionUses.Add((source, iterator, this.Library.LendingIterator, false));
        if (this.BindIterationNext(source, iterator) is not { Components.Count: 1 } option || !ReferenceEquals(option.Symbol, this.Library.Option))
        {
            return false;
        }

        item = option.Components[0];
        this.userIterations.Add((source, subject, iterator, entry));
        // SPEC 8.6.1, 14.6.2: the loop uses both conformances, at the calls they authorize: the entry's at the Type whose Origins its call opened (OpenOccurrence).
        var call = HirTables.EntryCall(source)!;
        var opened = this.types.SubstOf(this.CallOf(call)!)?.Declaring;
        this.OweEvidence(opened is not null && ReferenceEquals(opened.Symbol, subject.Symbol) && this.HasOpenOriginOf(opened, call) ? opened : subject, entry, scope, call);
        this.OweEvidence(iterator, this.Library.LendingIterator, scope, HirTables.Iteration(source)!.Next);
        return true;
    }

    // SPEC 14.6.2, 22.1: a built-in Type's entry conformance (a witness-table row) adds no member, so its entry is the requirement call at
    // the Subject, selected and instantiated as an operator's: the row's witness at a closed Self, the requirement at an abstract one.
    // SPEC 14.6.2, 3.4.3, 7.3.3: the entry is called on a receiver, so the operand is the call's Receiver Expression (its pin's receiver),
    // which AdaptInput's receiver rows acquire, through several stored layers as `p@follow@uniq`; an operator's operands stay arguments.
    // The call is built through EntryCallee and rebuilt unless its pin's receiver is this operand: BindSelectedRequirement reuses its own
    // call by its plan, span and argument count and rewrites the pin's receiver, so it would keep a call built for another operand, whose
    // Subject Place EntryCallee parented.
    private BoundType? BindEntryRequirement(ForKoto source, BindingScope scope, BoundType subject, Koto operand, BindingSymbol entry)
    {
        var entryCall = HirTables.EntryCall(source);
        if (entryCall is null || HirTables.CallStorage(entryCall)?.Pin?.Receiver is not { } receiver || !ReferenceEquals(receiver, operand))
        {
            HirTables.WriteEntryCall(source, entryCall = EntryCallee(source, operand, new InvocationKoto(source, [])));
        }

        var call = this.BindSelectedRequirement(source, entryCall, [], subject, entry, null, entry.Contract!.OwnRequirement()!, operand, scope);
        HirTables.WriteEntryCall(source, call);
        return this.RecordedFailure(call) == BindingRequirement.None && this.CallOf(call) is { } plan ? plan.ReturnType : null;
    }

    // SPEC 14.6.2: only the selected entry conformance authorizes enumeration. A declared or abstract entry is the ordinary member call,
    // which keeps receiver acquisition, substitutions and Origins; no method-name fallback grants conformance (ValidateIterationWitnesses).
    private BoundType? BindEntryMember(ForKoto source, BindingScope scope, Koto operand, string method)
    {
        if (HirTables.EntryCall(source) is not { Method: MemberAccessKoto { Right: IdentifierNameKoto name } written } call || name.IdentifierName != method || !ReferenceEquals(written.Left, operand))
        {
            var member = EntryCallee(source, operand, new MemberAccessKoto(source, operand, new IdentifierNameKoto(source, method)));
            HirTables.WriteEntryCall(source, call = new InvocationKoto(source, member, []));
        }
        else
        {
            this.ResetSynthetic(call);
            this.ResetSynthetic(written);
            this.ResetSynthetic(name);
        }

        return this.BindSynthesizedCall(source, call, scope);
    }

    // SPEC 14.6.2: only the selected entry conformance authorizes enumeration. The entry and step are ordinary member calls,
    // so once conformances are verified each must have selected that conformance's witness, or, through a Constraint fact,
    // the requirement itself; a same-named member that shadows the witness makes the loop ambiguous.
    private void ValidateIterationWitnesses()
    {
        for (var i = 0; i < this.userIterations.Count; i++)
        {
            var (loop, subject, iterator, entry) = this.userIterations[i];
            if (HirTables.EntryCall(loop) is { } entryCall && this.CallOf(entryCall) is { } call && HirTables.Iteration(loop) is { } iteration &&
                this.CallOf(iteration.Next) is { } next &&
                !(this.SelectsWitness(call.Target, subject, entry) && this.SelectsWitness(next.Target, iterator, this.Library.LendingIterator)))
            {
                this.Record(loop, BindingRequirement.Ambiguous, []);
            }
        }
    }

    // SPEC 14.6.2, 15.1.6: a user iteration's item bindings are acquired by the match's rule (AcquireBinding) at the same point, after the
    // declaration checks (an owned item's part Moves and asks no Copy); a loop's plan has no written Pattern Type to recheck.
    private void CompleteIterationAcquisitions()
    {
        for (var i = 0; i < this.userIterations.Count; i++)
        {
            var plan = PatternPlan.Of(this, this.userIterations[i].Loop);
            for (var p = 0; plan is not null && p < plan.PositionStorage.Count; p++)
            {
                if (plan.PositionStorage[p].Kind == BoundPatternKind.Binding)
                {
                    this.AcquireBinding(plan, p);
                }
            }
        }
    }

    private bool SelectsWitness(BindingSymbol target, BoundType self, BindingSymbol contract)
    {
        if (target.Declaration is FunctionKoto { IsRequirement: true })
        {
            return target.Scope.Owner is ContractKoto declared && RefinesDeclaration(contract, declared);
        }

        if (WitnessGroup(self, contract.LibraryDeclaration) is { } group)
        {
            return ReferenceEquals(this.ContractWitness(group, contract), target);
        }

        if (self.Symbol is not { } type || this.ConformancesOf(type) is not { } identities)
        {
            return false;
        }

        var unverified = false;
        for (var i = 0; i < identities.Count; i++)
        {
            for (var p = 0; p < this.impls.PathsOf(identities[i]).Count; p++)
            {
                var path = this.impls.PathsOf(identities[i])[p];
                if (!path.IsVerified)
                {
                    unverified = true; // The conformance reports its own failure.
                    continue;
                }

                for (var w = 0; w < path.WitnessStorage.Count; w++)
                {
                    var witness = path.WitnessStorage[w];
                    if (ReferenceEquals(witness.Implementation, target) && witness.Requirement.Scope.Owner is ContractKoto required && RefinesDeclaration(contract, required))
                    {
                        return true;
                    }
                }
            }
        }

        return unverified;
    }

    // SPEC 15.1.6, 14.6.2: the Subject Place of a Subject borrowed in place, a local of the loop's Type `subject` (AcquireSubject's), as
    // the iterator is (BindIterationNext).
    private void BindIterationSubject(BoundIteration plan, BoundType subject)
    {
        var symbol = HirTables.Symbol(plan.SubjectDeclaration);
        if (symbol is null)
        {
            HirTables.WriteSymbol(plan.SubjectDeclaration, symbol = new BindingSymbol("$for.subject", BindingSymbolKind.Local, plan.SubjectDeclaration, plan.Scope));
        }

        symbol.Type = subject;
        plan.Scope.Values[symbol.Name] = symbol;
        HirTables.WriteSymbol(plan.Subject, symbol);
        Complete(plan.SubjectDeclaration, subject);
        Complete(plan.Subject, subject);
    }

    private BoundType? BindIterationNext(ForKoto source, BoundType iterator)
    {
        var plan = HirTables.Iteration(source)!;
        var symbol = HirTables.Symbol(plan.Iterator);
        if (symbol is null)
        {
            HirTables.WriteSymbol(plan.Iterator, symbol = new BindingSymbol("$for.iterator", BindingSymbolKind.Local, plan.Iterator, plan.Scope));
        }

        symbol.Type = iterator;
        plan.Scope.Values[symbol.Name] = symbol;
        HirTables.WriteSymbol(plan.Receiver, symbol);
        Complete(plan.Iterator, iterator);
        Complete(plan.Receiver, iterator);
        this.ResetSynthetic(plan.Next);
        var step = (MemberAccessKoto)plan.Next.Method!; // BoundIteration's member callee.
        this.ResetSynthetic(step);
        this.ResetSynthetic(step.Right);
        return this.BindSynthesizedCall(source, plan.Next, plan.Scope);
    }

    // SPEC 14.6.2: Some delivers one owned item, independently of the entry mode. Reuse the ordinary match decomposition and its
    // acquisition validation; the synthetic nodes never replace source parents. The plan starts with its Some position, owned.
    private PatternPlan? BeginIterationStep(ForKoto source, BoundType item, BoundType? borrow, BoundType? subject)
    {
        var plan = HirTables.Iteration(source)!;
        if (HirTables.TypeOf(plan.Next) is not { } option || !ReferenceEquals(option.Symbol, this.Library.Option) ||
            option.Components.Count != 1 || !ReferenceEquals(option.Components[0], item))
        {
            this.Record(source, BindingRequirement.TypeMismatch, []);
            return null;
        }

        var match = plan.Decomposition;
        match.Reset(plan.Next); // The step's result is the Subject; the plan's Owner is the synthesized match.
        match.Mode = SubjectMode.ByValue;
        match.SubjectBorrow = borrow; // The loop's Subject Borrow (AcquireSubject), read by HIR's ForKoto row and MIR's For.
        match.SubjectType = subject; // The iterable's Type as bound, read by MIR's For (HoldSubject).
        match.Coverage = new(MatchCoverageState.Exhaustive);
        Complete(plan.Match, BoundType.Unit);
        Complete(plan.Match.Arms[1].Body, BoundType.Unit);
        Complete(plan.Item, item);
        var some = plan.Match.Arms[0].Pattern;
        Complete(some, option);
        Complete(plan.Match.Arms[1].Pattern, option);
        var end = source.IsTupleBinding ? source.Bindings.Count + 2 : 2;
        match.PositionStorage.Add(new(some, option, BoundPatternKind.Case, -1, -1, end, Case: AdtDef.Case(option, this.Library.OptionSome), OwnedPart: true));
        return match;
    }

    // The None position and the two arms after the item's positions; a parenthesized binding of an item that is no Tuple of its
    // arity leaves the plan not current (the loop reports the mismatch).
    private void EndIterationStep(ForKoto source, PatternPlan match, BoundType? tuple)
    {
        if (source.IsTupleBinding && (tuple?.Kind != BoundTypeKind.Tuple || tuple.Components.Count != source.Bindings.Count))
        {
            match.IsCurrent = false;
            return;
        }

        var plan = HirTables.Iteration(source)!;
        var some = match.PositionStorage[0];
        var option = some.MatchedType!; // The synthesized Some position's, the item's Option.
        var none = AdtDef.Case(option, this.Library.OptionNone);
        match.PositionStorage.Add(new(plan.Match.Arms[1].Pattern, option, BoundPatternKind.Case, -1, -1, some.End + 1, Case: none));
        match.ArmStorage.Add(new(plan.Match.Arms[0], 0));
        match.ArmStorage.Add(new(plan.Match.Arms[1], some.End));
    }
}
