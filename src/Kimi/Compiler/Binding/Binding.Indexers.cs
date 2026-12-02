// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 4.7.1: receiver[key] on a user Type resolves through its Indexable<Key> conformance to a synthesized call of
    // index, and of indexUniq for updates and exclusive borrows. The synthesized calls are ordinary method calls of the
    // conforming Type's implementations, so receiver acquisition, key adaptation, reference results and generic instantiation
    // follow the ordinary rules; the index expression designates the referent of the reference the selected call returns (LentElement).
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
        => KotoHelper.UnwrapParentheses(node) is IndexKoto index && index.BindingState == BindingState.Resolved &&
            this.indexerCalls.TryGetValue((index, exclusive), out var call) && call.BindingState == BindingState.Resolved ? call : null;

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

    // SPEC 4.7.1: the written Type of a key that selects a conformance (KeyReference reads it below its layers); null for `null`
    // or an unfitted number literal, which could fit several keys.
    private static BoundType? KeyType(Koto keyNode)
    {
        var key = KotoHelper.UnwrapParentheses(keyNode);
        return key is NullLiteralKoto || KotoHelper.SignedNumber(key, out _) is not null ? null : key.BoundType;
    }

    // SPEC 4.7.1: the element a selected index or indexUniq call lends, the referent of the reference its plan returns; the index
    // expression designates it, whatever the call node itself is typed.
    private BoundType? LentElement(InvocationKoto? call)
        => call is not null ? this.CallOf(call)?.ReturnType?.SafeReferent : null;

    // `core` is the receiver's terminal (BindElement's; SPEC 3.4.3); the synthesized calls acquire the receiver by the ordinary
    // receiver rows (AdaptInput: TryPairReceiver at a pair top layer, the through-layers row below a concrete one; SPEC 4.7.1, 7.3).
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

        bool exclusiveAvailable;
        BoundConformance? uniq = null;
        BoundType? key = null;
        if (core.Symbol is { Declaration: StructKoto or EnumKoto })
        {
            var conformance = this.SelectConformance(core, indexable, scope, source, out var candidates);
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
                if (reference is null || this.SelectConformance(core, indexable, reference, scope, site, out byKey) is null)
                {
                    // Several by the key are the members its record names. None, and a key without a reference, keep the fact-less
                    // record until PLAN G1252 chooses one record for every index no conformance fits and fits a literal key per conformance.
                    result = byKey != 0 ? this.RecordKeyAmbiguity(source, core, indexable, reference!, scope, site) : this.Record(source, BindingFailure.Ambiguous, []);
                    return true;
                }

                if (this.Library.UniqIndexable is { } uniqByKey && this.KeyReference(uniqByKey, source.Right, scope) is { } uniqReference)
                {
                    uniq = this.SelectConformance(core, uniqByKey, uniqReference, scope, site, out var uniqMembers);
                    key = uniqMembers == 0 ? uniqReference : null;
                }
            }
            else
            {
                uniq = this.Library.UniqIndexable is { } uniqIndexable ? this.SelectConformance(core, uniqIndexable, scope, source, out _) : null;
            }

            exclusiveAvailable = this.ConformsHere(core, uniq, scope, source);
        }
        else if (core.Kind == BoundTypeKind.Parameter && this.PremiseRefines(core, indexable, scope))
        {
            // SPEC 4.7.1, 8.4, 8.3.2: a constrained Type parameter indexes through its Indexable row; the synthesized call
            // resolves to the requirement, and the instance supplies the conforming Type's implementation.
            exclusiveAvailable = this.Library.UniqIndexable is { } uniqIndexable && this.PremiseRefines(core, uniqIndexable, scope);
        }
        else
        {
            return false;
        }

        if (this.TryPairTopLimit(source, scope, out result))
        {
            return true;
        }

        this.uniqIndexing[source] = new(exclusiveAvailable, uniq, key);
        var shared = this.BindIndexerCall(source, scope, false);
        if (this.LentElement(shared) is not { } element)
        {
            result = Complete(source, null);
            return true;
        }

        // SPEC 4.7.1, 15.1.5: indexUniq is selected for updates and exclusive borrows. It is bound when the conformance offers it and
        // the receiver can be exclusively acquired; a use that needs it through another path is diagnosed by that path.
        if (exclusiveAvailable && this.ExclusivelyAcquirable(source.Left))
        {
            this.BindIndexerCall(source, scope, true);
        }

        result = Complete(source, element);
        return true;
    }

    // PLAN G1137 (DECISIONS R7-M72 Left C2, R7-M136): a selection call's receiver below a pair top layer is acquired through further
    // pair layers alone (TryPairReceiver); with a ref or uniq layer below them no receiver row acquires it yet, so the index expression is
    // the located limit, never its call's candidate failure, and the key is still bound for its own failures (SPEC 23.1.2). Removal: G1137.
    private bool TryPairTopLimit(IndexKoto source, BindingScope scope, out BoundType? result)
    {
        result = null;
        if (!TryPairLayer(source.Left.BoundType, out _, out var target) || this.PairTerminal(target, scope)?.SafeReferent is null)
        {
            return false;
        }

        this.BindNode(source.Right, scope);
        result = this.Fail(source, BindingFailure.Unsupported);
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
        => KeyType(keyNode) is { } written ? this.types.Rebuild(this.SelfType(contract), [this.LayersTerminal(written, scope)], null, []) : null;

    // SPEC 4.7.1, 8.9.1 (R7-C3 C3b-3): a typed key whose selection is ambiguous records AmbiguousBinding_Kd at the index expression with
    // the members that selection weighed, SelectionMembers with the fold's own receiver, reference, scope and site: per member its first
    // path's clause related as "conformance" (role 8) with the instance it stands for (Instance), through the candidate scratch. An
    // ambiguous fold has two members or more, each with a path in this pass; anything else is a broken contract.
    private BoundType? RecordKeyAmbiguity(IndexKoto source, BoundType core, BindingSymbol contract, BoundType reference, BindingScope scope, QuerySite site)
    {
        foreach (var member in new SelectionMembers(this, core, contract, reference, scope, site))
        {
            var clause = this.impls.PathsOf(member) is [var path, ..] ? this.FactSite(path.Declaration) :
                throw new InvalidOperationException("A selection's member has a path in this pass (InternalInvariant; R7-C3 C3b-3).");
            this.candidateFacts.Add(new(ProblemFactKind.Related, clause, 8));
            this.candidateFacts.Add(new(ProblemFactKind.Instance, clause, this.report.Keep(member.Contract.Type!)));
        }

        if (this.candidateFacts.Count < 4)
        {
            throw new InvalidOperationException("An ambiguous selection has two members (InternalInvariant; R7-C3 C3b-3).");
        }

        var result = this.Record(source, BindingFailure.Ambiguous, CollectionsMarshal.AsSpan(this.candidateFacts));
        this.candidateFacts.Clear();
        return result;
    }

    // SPEC 8.3.3: a registered conformance supplies its requirements to this instance only when its conditions hold here;
    // a refuted or unproven condition supplies nothing, and the Type stays usable through its other conformances.
    private bool ConformsHere(BoundType type, BoundConformance? conformance, BindingScope scope, QuerySite site)
        => conformance is not null && this.ProveConformance(type, conformance.Contract, scope, site) == ConstraintProof.Proven;

    private InvocationKoto? BindIndexerCall(IndexKoto source, BindingScope scope, bool exclusive)
    {
        // A cached call is reused only while it is this producer's and names the current receiver and key; an edit may replace any. A
        // view's element call in the same row is pinned (BindViewCall), and its pin, not its callee, says so (DECISIONS R7-M210).
        if (!this.indexerCalls.TryGetValue((source, exclusive), out var call) || call.CallStorage?.Pin is not null ||
            !ReferenceEquals(call.ArgumentNodes[0], source.Right) || !ReferenceEquals(((MemberAccessKoto)call.Method!).Left, source.Left))
        {
            var callee = new MemberAccessKoto(source, source.Left, new IdentifierNameKoto(source, exclusive ? "indexUniq" : "index"));
            call = new InvocationKoto(source, callee, [source.Right]);
            this.indexerCalls[(source, exclusive)] = call;
        }
        else
        {
            // A synthesized node is outside the tree that each Bind resets.
            this.ResetSynthetic(call);
            this.ResetSynthetic(call.Method!);
            this.ResetSynthetic(((MemberAccessKoto)call.Method!).Right);
        }

        // SPEC 10.2: a literal key is an unfitted literal that each call fits to ref/Key once; the second synthesized call
        // fits the key the first one already completed.
        var key = KotoHelper.UnwrapParentheses(source.Right);
        if (key.BoundType is not null && (key is NullLiteralKoto || KotoHelper.SignedNumber(key, out _) is not null))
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
            => index.SyntaxOwner is { } table ? table.Hir.Families.UniqIndexing.Get(index.SyntaxId, binding) : default;
    }

    /// <summary>The `indexerCalls` family's one accessor (DECISIONS BU-220): a kept family, an index expression's synthesized `index` and
    /// `indexUniq` calls (SPEC 4.7.1), its composite key (the source node, whether it is exclusive) kept in the source's module's
    /// NodeColumns at its SyntaxId as a row of two calls indexed directly by whether it is exclusive. Each call is made once and reset in
    /// place by each pass (ResetSyntheticCalls). Its members keep the names its readers use.</summary>
    private readonly struct IndexerCallRows(Binding binding)
    {
        internal FamilyRows<InvocationKoto?[]?> Values => new(binding, static (table, _) => table.Hir.Families.IndexerCalls.Enumerate());

        internal InvocationKoto this[(IndexKoto Source, bool Exclusive) key]
        {
            set => (HirTables.Of(key.Source).Families.IndexerCalls.Ref(key.Source.SyntaxId) ??= new InvocationKoto?[2])[key.Exclusive ? 1 : 0] = value;
        }

        internal bool TryGetValue((IndexKoto Source, bool Exclusive) key, [NotNullWhen(true)] out InvocationKoto? value)
            => (value = key.Source.SyntaxOwner is { } table && table.Hir.Families.IndexerCalls.Get(key.Source.SyntaxId) is { } row ? row[key.Exclusive ? 1 : 0] : null) is not null;
    }
}
