// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 4.7.1: receiver[key] on a user Type resolves through its Indexable<Key> conformance to a synthesized call of
    // index, and of indexUniq for updates and exclusive borrows. The synthesized calls are calls of the conformance's own
    // implementations, so receiver acquisition, key adaptation, reference results and generic instantiation follow the ordinary rules;
    // the index expression designates the referent of the reference the selected call returns, at the conformance's Element
    // (ConformanceBinding; the requirement's own result for an abstract Self).
    private readonly IndexerCallRows indexerCalls;

    // The UniqIndexable side of each user or view index expression, the fact indexUniq's binding and SharedIndexNote read: whether
    // indexUniq is available here, the receiver's UniqIndexable conformance the check selected by declaration or by the key (none for a
    // parameter's fact or a view), and the UniqIndexable reference it selected by when that selection by the key found no member (Key).
    private readonly UniqIndexingRows uniqIndexing;

    /// <summary>Gets the synthesized <c>index</c> (shared) or <c>indexUniq</c> (exclusive) call of a user index expression, or null.</summary>
    /// <param name="node">The index expression.</param>
    /// <param name="exclusive">Whether the exclusive requirement is selected.</param>
    /// <returns>The bound call, or null for built-in indexing or an unbound mode.</returns>
    internal InvocationKoto? IndexerCall(Koto node, bool exclusive)
        => KotoHelper.UnwrapParentheses(node) is IndexKoto index && HirTables.State(index) == BindingState.Resolved &&
            this.indexerCalls.TryGetValue((index, exclusive), out var call) && HirTables.State(call) == BindingState.Resolved ? call : null;

    /// <summary>Gets the call a user or view index expression selects (SPEC 4.7.1): its indexer in the mode given, else its view range call.</summary>
    /// <param name="node">The index expression.</param>
    /// <param name="exclusive">Whether an update or an exclusive borrow takes the element (indexUniq).</param>
    /// <returns>The selected call, or null for built-in indexing.</returns>
    internal InvocationKoto? SelectedIndexCall(Koto node, bool exclusive) => this.IndexerCall(node, exclusive) ?? this.ViewRangeCall(node);

    /// <summary>Gets a value indicating whether the receiver of a user index expression conforms to UniqIndexable, whatever its path permits.</summary>
    /// <param name="node">The index expression.</param>
    /// <returns>Whether indexUniq exists for the receiver; a node of the frozen library is refused (EnsurePassNode).</returns>
    internal bool HasExclusiveIndexer(Koto node)
    {
        EnsurePassNode(node, nameof(this.HasExclusiveIndexer));
        return KotoHelper.UnwrapParentheses(node) is IndexKoto index && this.uniqIndexing.GetValueOrDefault(index).Exclusive;
    }

    // SPEC 4.7.1 step 3, 8.6.1: whether `use` is the index or the indexUniq call of an index whose use selected the other one in every case:
    // it runs nothing, so what it would owe is no requirement of the body. The HIR publisher writes the selection before any body's rows are
    // read. A write reads index's call for the element's Type alone, whose regions are tied to the receiver without the call's own rows: a
    // row that names a region which a call fixed brings the region's value (AddRegionValueRows).
    internal bool IsUnselected(Koto use)
        => use is InvocationKoto { Parent: IndexKoto index } && HirTables.Selection(index) is (0 or 1) and var selected && this.indexerCalls.TryGetValue((index, selected == 0), out var call) && ReferenceEquals(call, use);

    // SPEC 4.7.1: the written Type of a key that selects a conformance (KeyReference reads it below its layers); null for `null`
    // or an unfitted number literal, which could fit several keys.
    private static BoundType? KeyType(Koto keyNode)
    {
        var key = KotoHelper.UnwrapParentheses(keyNode);
        return key is NullLiteralKoto || KotoHelper.SignedNumber(key, out _) is not null ? null : HirTables.TypeOf(key);
    }

    // An index expression's pinned call, the kept one while it is this producer's (a pin whose receiver is the current receiver) and names
    // the current key: an edit may replace either.
    private static InvocationKoto IndexCall(IndexKoto source, InvocationKoto? kept)
    {
        if (kept is not null && ReferenceEquals(HirTables.CallStorage(kept)?.Pin?.Receiver, source.Left) && ReferenceEquals(kept.ArgumentNodes[0], source.Right))
        {
            return kept;
        }

        var call = new InvocationKoto(source, [source.Right]);
        HirTables.WriteCallStorage(call, new());
        return call;
    }

    // SPEC 4.7.1: the element a selected index or indexUniq call lends, the referent of the reference its plan returns; the index
    // expression designates it, whatever the call node itself is typed.
    private BoundType? LentElement(InvocationKoto? call)
        => call is not null ? this.CallOf(call)?.ReturnType?.SafeReferent : null;

    // `core` is the receiver's terminal (BindElement's; SPEC 3.4.3); the synthesized calls acquire the receiver by the ordinary
    // receiver rows (AdaptInput: TryPairReceiver through one pair layer, the through-layers row below several; SPEC 4.7.1, 7.3).
    private bool TryBindIndexer(IndexKoto source, BindingScope scope, BoundType? core, out BoundType? result)
    {
        result = null;

        // SPEC 4.7, 4.7.1: a Dictionary or user receiver takes a key of the key's own Type, a range literal among them, when it
        // takes a Range key; for any other receiver a range reads as the slice that only the concrete sequences offer
        // (NotIndexable_Kd).
        this.uniqIndexing.Remove(source);
        if (core is null || this.Library.Indexable is not { } indexable ||
            (source.Right is RangeKoto && core.Kind != BoundTypeKind.Dictionary && !this.TakesRangeKey(core, indexable, scope)))
        {
            return false;
        }

        var exclusive = this.Library.UniqIndexable; // UniqIndexable, then the reference of it that this index selects.
        BoundConformance? conformance = null; // The selected Indexable conformance, and its UniqIndexable one; none for an abstract Self.
        BoundConformance? uniq = null;
        BoundType? key = null;
        if (core.Symbol is { Declaration: StructKoto or EnumKoto })
        {
            var view = scope.SelectionView; // SPEC 10.1 "Selection reads no Origin"; the synthesized call leaves it.
            conformance = this.OnlyConformanceTo(core, indexable.Declaration, view, out var candidates);
            if (conformance is null)
            {
                if (candidates == 0)
                {
                    return false;
                }

                // SPEC 4.7.1: several Key conformances are distinct; the key's own Type selects one, and the call then selects
                // that conformance's index by the same key. An unfitted literal key could fit several and stays ambiguous.
                this.BindNode(source.Right, scope);
                QuerySite site = source.Right;
                var reference = this.KeyReference(indexable, source.Right, scope);
                var byKey = 0;
                conformance = reference is null ? null : this.SelectConformance(core, reference, view, site, out byKey);
                if (conformance is null)
                {
                    // Several by the key are the members its record names. None, and a key without a reference, keep the fact-less
                    // record until PLAN G1252 chooses one record for every index no conformance fits and fits a literal key per conformance.
                    // A failed key is that record's input (SPEC 23.1.2, PLAN G1141), not a rule-W wildcard (BU-79): it selects no conformance.
                    result = byKey != 0 ? this.RecordKeyAmbiguity(source, core, indexable, reference!, view, site)
                        : this.Record(source, BindingRequirement.Ambiguous, this.FailedInput(source.Right) is { } input ? [input] : []);
                    return true;
                }

                if (exclusive is not null && this.KeyReference(exclusive, source.Right, scope) is { } uniqReference)
                {
                    uniq = this.SelectConformance(core, uniqReference, view, site, out var uniqMembers);
                    key = uniqMembers == 0 ? uniqReference : null;
                }
            }
            else
            {
                uniq = exclusive is null ? null : this.OnlyConformanceTo(core, exclusive.Declaration, view, out _);
            }
        }
        else if (!core.IsAbstractType || !this.PremiseRefinesDeclaration(core, indexable.Declaration, scope))
        {
            // SPEC 4.7.1, 8.4, 8.3.2: an abstract Type (SPEC 8.2.3: a Type parameter, a pair target, a Contract's Self or an unresolved
            // projection) indexes through its Indexable premise; the synthesized call resolves to the requirement, and the instance
            // supplies the conforming Type's implementation.
            return false;
        }

        var shared = this.BindIndexerCall(source, scope, core, indexable, conformance, false);
        if (conformance is not null)
        {
            exclusive = uniq is null ? null : this.ReferenceAt(uniq.Contract, core, core);
        }
        else if (exclusive is not null)
        {
            // SPEC 4.7.1 step 3: indexUniq is "of the same conformance", the one that the key fits among the references that the premises
            // supply. No other one lends the element that index is typed by (PLAN G3032).
            exclusive = shared is not null && this.CallOf(shared)?.Rests is (_, { Type.Components: [var selected] })
                ? this.BoundContractReference(this.types.Rebuild(exclusive.Type!, [selected], null, [])) : null;
        }

        var exclusiveAvailable = this.ConformsHere(core, exclusive, scope, source);
        this.uniqIndexing[source] = new(exclusiveAvailable, uniq, key);
        var element = this.LentElement(shared);
        if (element is not null && conformance is not null)
        {
            // SPEC 4.7.1: the element's stored Type is Element. The implementation's own result may be finer, and what index lends as
            // `ref{static}/..` indexUniq may lend as `uniq{a}/..`, so no use reads it: the calls agree on Element alone (PLAN G3032).
            // It is read at the Self at which index is called (BindIndexerCall).
            element = this.ConformanceBinding(conformance, this.CallOf(shared!)!.Rests!.Value.Self, scope, source, out var path) ?? this.CompleteDependent(source, path.Use);
        }

        if (element is null)
        {
            result = this.CompleteUntyped(source, this.indexerCalls.TryGetValue((source, false), out var call) ? call : null); // `shared` is null for a failed one.
            return true;
        }

        // SPEC 4.7.1, 15.1.5: indexUniq is selected for updates and exclusive borrows. It is bound when the conformance offers it and
        // the receiver can be exclusively acquired; a use that needs it through another path is diagnosed by that path.
        if (exclusiveAvailable && this.ExclusivelyAcquirable(source.Left))
        {
            this.BindIndexerCall(source, scope, core, exclusive!, uniq, true);
        }

        result = Complete(source, element);
        return true;
    }

    // Whether a registered Indexable conformance of the receiver's declaration takes a Range or ClosedRange key for the receiver: its
    // instance at `core` (ConformanceInstance) normalized in `scope` (a key named through a projection, as NamesReference reads it).
    private bool TakesRangeKey(BoundType core, BindingSymbol indexable, BindingScope scope)
    {
        if (core.Symbol is not { Declaration: StructKoto or EnumKoto } owner || this.ConformancesOf(owner) is not { } identities)
        {
            return false;
        }

        for (var i = 0; i < identities.Count; i++)
        {
            if (!ReferenceEquals(identities[i].Contract.Declaration, indexable.Declaration) || identities[i].Contract.Type is not { } formal)
            {
                continue;
            }

            if (this.ConformanceInstance(formal, core) is { } instance && this.ContractType(instance, scope) is { Components: [var key] } && IsRangeShape(key))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 4.7.1, 8.6.1: the bound reference of `contract` a typed key names, the reference the check selects by: `contract` with the
    // key's Type below its safe value-reference layers as its argument (LayersTerminal; the key parameter is ref/Key), or null for `null`
    // or an unfitted literal (KeyType).
    private BoundType? KeyReference(BindingSymbol contract, Koto keyNode, BindingScope scope)
        => KeyType(keyNode) is { } written ? this.types.Rebuild(contract.Type!, [this.LayersTerminal(written, scope)], null, []) : null;

    // SPEC 4.7.1, 8.9.1 (R7-C3 C3b-3): a typed key whose selection is ambiguous records AmbiguousBinding_Kd at the index expression with
    // the members that selection weighed, by the fold's own test (SelectConformance): per member its first
    // path's clause related as "conformance" (role 8) with the instance it stands for (Instance), through the candidate scratch. An
    // ambiguous fold has two members or more, each with a path in this pass; anything else is a broken contract.
    private BoundType? RecordKeyAmbiguity(IndexKoto source, BoundType core, BindingSymbol contract, BoundType reference, BindingScope scope, QuerySite site)
    {
        foreach (var member in new ConformancesTo(this, core, contract.Declaration))
        {
            if (!this.NamesReference(member.Contract.Type!, core, reference, scope, site))
            {
                continue;
            }

            var clause = this.impls.PathsOf(member) is [var path, ..] ? this.FactSite(path.Declaration) :
                throw new InvalidOperationException("A selection's member has a path in this pass (InternalInvariant; R7-C3 C3b-3).");
            this.candidateFacts.Add(new(ProblemFactKind.Related, clause, 8));
            this.candidateFacts.Add(new(ProblemFactKind.Instance, clause, this.report.Keep(member.Contract.Type!)));
        }

        if (this.candidateFacts.Count < 4)
        {
            throw new InvalidOperationException("An ambiguous selection has two members (InternalInvariant; R7-C3 C3b-3).");
        }

        var result = this.Record(source, BindingRequirement.Ambiguous, CollectionsMarshal.AsSpan(this.candidateFacts));
        this.candidateFacts.Clear();
        return result;
    }

    // SPEC 8.3.3: a registered conformance supplies its requirements to this instance only when its conditions hold here;
    // a refuted or unproven condition supplies nothing, and the Type stays usable through its other conformances.
    private bool ConformsHere(BoundType type, BindingSymbol? contract, BindingScope scope, QuerySite site)
        => contract is not null && this.ProveConstraint(type, contract, scope, site) == ConstraintProof.Proven;

    private bool IsIndexerCall(InvocationKoto call)
        => call.Parent is IndexKoto index && ((this.indexerCalls.TryGetValue((index, false), out var shared) && ReferenceEquals(shared, call)) ||
            (this.indexerCalls.TryGetValue((index, true), out var exclusive) && ReferenceEquals(exclusive, call)));

    // SPEC 4.7.1 step 3: the call of `contract`'s own requirement (index, or indexUniq when exclusive) that the selected conformance
    // supplies, pinned (DECISIONS R7-M210). A concrete Self calls the member its conformance maps the requirement to (ConformanceMember)
    // and rests on that conformance (CallTarget.Rests), so an overload that implements nothing takes no part (PLAN G3032). An abstract Self,
    // with no `conformance` but its premises, calls index under each reference of `contract` that they supply, one of which the key fits,
    // and indexUniq under the one bound reference that `contract` then is.
    private InvocationKoto? BindIndexerCall(IndexKoto source, BindingScope scope, BoundType core, BindingSymbol contract, BoundConformance? conformance, bool exclusive)
    {
        var call = IndexCall(source, this.indexerCalls.TryGetValue((source, exclusive), out var kept) ? kept : null);
        this.indexerCalls[(source, exclusive)] = call;
        this.ResetSynthetic(call); // A synthesized node is outside the tree that each Bind resets.
        var plan = HirTables.CallStorage(call)!;
        var requirement = contract.Contract!.OwnRequirement()!;
        if (conformance is null)
        {
            var group = plan.Pin?.Requirements ?? new();
            group.Begin(core);
            this.GatherRequirements(group, source, scope, core, requirement.Name, contract);
            plan.Pin = new(requirement, null, source.Left, Unrestricted: true, [], group);
        }
        else
        {
            // SPEC 15.6.4 step 1: index's call opens the receiver's Origins, as an operator's does; indexUniq's receiver, `uniq/Self`, keeps them.
            // The element has one Type for both calls, index's (TryBindIndexer), so the covariant positions alone open: where the use selects
            // indexUniq, its key's fit makes each of them the receiver's Origin again, while a contravariant one would stay longer, and a
            // write be judged at a longer place than the one that is lent.
            var (self, reference) = (core, this.ReferenceAt(conformance.Contract, core, core)!);
            if (!exclusive && core.RelatesOrigin)
            {
                (self, reference) = this.OpenedConformance(core, conformance, reference, requirement, call, VarianceSet.Of(OriginVariance.Covariant), scope, source);
            }

            var (member, declaringType, _, _, _, _, _) = this.ConformanceMember(conformance, requirement, self, scope, source, out var path);
            if (member is null)
            {
                this.CompleteDependent(source, path.Use); // The conformance's own record (SPEC 23.1.2).
                return null;
            }

            // An heir presents the base of its own Type, whose fit bounds the regions that the call opened (JudgeSelectedCall).
            plan.Pin = new(member, declaringType, source.Left, Unrestricted: true, [], null) { BasePath = this.InheritedWitnessSelection(core, member).Path, Rests = (self, reference) };
        }

        // SPEC 10.2: a literal key is an unfitted literal that each call fits to ref/Key once; the second synthesized call
        // fits the key the first one already completed.
        var key = KotoHelper.UnwrapParentheses(source.Right);
        if (HirTables.TypeOf(key) is not null && (key is NullLiteralKoto || KotoHelper.SignedNumber(key, out _) is not null))
        {
            if (key is UnaryKoto prefix)
            {
                this.ResetSynthetic(prefix.Operand);
            }

            this.ResetSynthetic(key);
        }

        // Like every synthesized call, its own failure is a published fact that the index expression rests on.
        return this.BindSynthesizedCall(source, call, scope) is null ? null : call;
    }

    // SPEC 4.7.1 step 1, 8.6.1, 15.6.1 (PLAN G3032): the comparison of 8.6.3 proves the element that a conformance states for a call of its
    // requirement, `index(self: ref/Self, key: ref/Key) -> ref{self}/Element`, and the call here is the member's, whose own signature
    // may ask less. So each of its two calls owes what the requirement's signature asks of its arguments at the Self of that call: the key's fit
    // into `ref/Key` of `reference`, whatever the form of its `operation`. The receiver is the member's own `ref/Self`. That Key and Element are well
    // formed, the conformance publishes (R7-M460): its conditions and the premises are owed with the call (OweEvidence). An abstract Self's
    // call is the requirement's own.
    private void OweStatement(in BoundArgumentOperation operation, BindingSymbol reference, BindingScope scope)
    {
        var (argument, key) = (operation.Source!, this.ContractType(reference.Type!.Components[0], scope));
        var supplied = operation.AdaptedType ?? operation.ParameterType!; // A key that takes its position's Type has the member's parameter Type.
        var parameter = this.types.Reference(SemanticsKind.Ref, key, supplied.Origin);
        if (!this.FitsValueAt(supplied, parameter, argument, out var failure))
        {
            this.FailMismatch(argument, argument, supplied, parameter, failure);
        }
    }

    // A user or view index expression's UniqIndexable fact (uniqIndexing).
    internal readonly record struct UniqIndexing(bool Exclusive, BoundConformance? Conformance, BoundType? Key);

    /// <summary>The `uniqIndexing` family's one accessor (DECISIONS BU-220): a pass family, a user or view index expression's
    /// UniqIndexable fact (SPEC 4.7.1), kept in the expression's module's NodeColumns at its SyntaxId (the column's default, neither
    /// exclusive nor a conformance, is what any other node reads). Its members keep the names its readers use.</summary>
    private readonly struct UniqIndexingRows(Binding binding)
    {
        internal UniqIndexing this[IndexKoto index]
        {
            set => HirTables.Of(index).Families.UniqIndexing.Ref(index.SyntaxId, binding) = value;
        }

        internal void Remove(IndexKoto index)
        {
            if (this.GetValueOrDefault(index) != default)
            {
                this[index] = default;
            }
        }

        internal UniqIndexing GetValueOrDefault(IndexKoto index)
            => index.SyntaxOwner is { } table ? HirTables.In(table).Families.UniqIndexing.Get(index.SyntaxId, binding) : default;
    }

    /// <summary>The `indexerCalls` family's one accessor (DECISIONS BU-220): a kept family, an index expression's synthesized `index` and
    /// `indexUniq` calls (SPEC 4.7.1), its composite key (the source node, whether it is exclusive) kept in the source's module's
    /// NodeColumns at its SyntaxId as a row of two calls indexed directly by whether it is exclusive. Each call is made once and reset in
    /// place by each pass (ResetSyntheticCalls). Its members keep the names its readers use.</summary>
    private readonly struct IndexerCallRows(Binding binding)
    {
        internal FamilyRows<InvocationKoto?[]?> Values => new(binding, static (table, _) => HirTables.In(table).Families.IndexerCalls.Enumerate());

        internal InvocationKoto this[(IndexKoto Source, bool Exclusive) key]
        {
            set => (HirTables.Of(key.Source).Families.IndexerCalls.Ref(key.Source.SyntaxId) ??= new InvocationKoto?[2])[key.Exclusive ? 1 : 0] = value;
        }

        internal bool TryGetValue((IndexKoto Source, bool Exclusive) key, [NotNullWhen(true)] out InvocationKoto? value)
            => (value = key.Source.SyntaxOwner is { } table && HirTables.In(table).Families.IndexerCalls.Get(key.Source.SyntaxId) is { } row ? row[key.Exclusive ? 1 : 0] : null) is not null;
    }
}
