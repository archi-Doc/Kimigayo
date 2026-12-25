// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly InheritedOriginTypeRows inheritedOriginTypes;

    // SPEC 8.13.2, 6.4.1, 15.3.7 (Equality): whether a Type that `function`'s header restates is the inherited contract's, each compared in its form in
    // `scope` (8.2.3); an Origin that differs is the header's first mismatch, named as the Types are written.
    private bool RestatesContract(Koto at, FunctionKoto function, FunctionKoto definition, BindingScope scope, BoundType required, BoundType? written, int position, ref OriginContractFact? mismatch)
    {
        if (written is null)
        {
            return false;
        }

        (BoundOrigin Required, BoundOrigin Written)? differing = null;
        if (this.RestatesType(this.ClassForm(this.ReadLayers(required, scope), scope, out _), this.ClassForm(this.ReadLayers(written, scope), scope, out _), function, ref differing))
        {
            return true;
        }

        differing = null;
        _ = this.RestatesType(required, written, function, ref differing);
        if (differing is { } pair)
        {
            mismatch ??= new(at, new(ComparisonFailureKind.Position, position), pair.Required, pair.Written, true, Required: definition);
        }

        return false;
    }

    // One Type but for the names of its nested signatures' own per-call Origins (SPEC 8.2.3, the Function row): the written signature's are read as
    // the required one's at the same inputs. Where `function`'s header itself quantifies the required signature, that is its Type argument's: a call
    // may bind one that quantifies otherwise under the same key (8.13.3), so no written one restates it. `differing`: the first two Origins at one
    // position that are not one, at which the comparison ends.
    private bool RestatesType(BoundType required, BoundType written, FunctionKoto function, ref (BoundOrigin Required, BoundOrigin Written)? differing)
    {
        if (ReferenceEquals(required, written))
        {
            return true;
        }

        if (required.Binder is { } signature && written.Binder is not null && !IsWithin(signature, function))
        {
            written = this.RestatedSignature(written, signature, 0);
        }

        if (required.Origin is { } outer && written.Origin is { } other && !ReferenceEquals(outer, other))
        {
            differing = (outer, other);
            return false;
        }

        var (a, b) = (this.PartsOf(required), this.PartsOf(written));
        for (var i = 0; i < Math.Min(a.Origins.Count, b.Origins.Count); i++)
        {
            if (!ReferenceEquals(a.Origins[i], b.Origins[i]))
            {
                differing = (a.Origins[i], b.Origins[i]);
                return false;
            }
        }

        var same = this.types.SameExceptOrigins(required, written) && ReferenceEquals(required.Origin, written.Origin);
        for (var i = 0; differing is null && i < Math.Min(a.Types.Count, b.Types.Count); i++)
        {
            same &= this.RestatesType(a.Types[i], b.Types[i], function, ref differing);
        }

        return same;
    }

    // Supply omission defaults only. Normal Type binding and the owning feature's
    // complete-contract comparison still validate structure and explicit arguments.
    private void InheritOriginContract(Koto syntax, BoundType type)
    {
        this.inheritedOriginTypes[syntax] = type;
        switch (syntax)
        {
            case ParenthesizedTypeKoto grouped:
                this.InheritOriginContract(grouped.Type, type);
                break;
            case TypeSemanticsKoto { Type: { } target } semantics:
                // A written pair layer whose contract Type is no occurrence of that pair (`t/(ref/X)` beside `ref/X`) is an owner layer, its
                // target's Type (SPEC 8.1.1); the node is not bound yet, so no Type shows it here. The binder's name identifies it: the
                // contract Type is in the writing declaration's own terms (an override's through its DeclaringType, a specialization's closed
                // arguments, an accessor's own Property). A binder that admits one borrow alone stands beside that borrow's layer likewise and
                // supplies the target the outer layer's omission: such an override is refused until PLAN G1008 gives the two one form.
                if (semantics.IsTransparentWrapper ||
                    (semantics.SemanticsParameter is { } binder ? type.Symbol?.Pair?.Name != binder : semantics.SemanticsKind == SemanticsKind.Owner))
                {
                    this.InheritOriginContract(target, type);
                }
                else if (type.Kind is BoundTypeKind.Semantics or BoundTypeKind.SemanticsApplication && type.Components.Count == 1)
                {
                    this.InheritOriginContract(target, type.Components[0]);
                }

                break;
            case GenericsKoto generic when generic.TypeArguments.Count == type.Components.Count:
                for (var i = 0; i < generic.TypeArguments.Count; i++)
                {
                    this.InheritOriginContract(generic.TypeArguments[i], type.Components[i]);
                }

                break;
            case TupleTypeKoto tuple when tuple.ElementNodes.Count == type.Components.Count:
                for (var i = 0; i < tuple.ElementNodes.Count; i++)
                {
                    this.InheritOriginContract(tuple.ElementNodes[i], type.Components[i]);
                }

                break;
            case FixedArrayTypeKoto array when type.Kind == BoundTypeKind.FixedArray:
                this.InheritOriginContract(array.ElementType, type.Components[0]);
                break;
        }
    }

    // SPEC 8.13.2, 6.4.1: the Origins of the contract an implementation inherits, in its own terms, by the original's slots. The body holds for
    // every binding the original admits, so the map is one to one: each Origin the original quantifies, an input's omitted one, an aggregate
    // slot or a name, has its own here. An omitted name takes a binder of its own (a result-only one included), never the Origin of an input
    // it stands at: that input's own omitted Origin or another name may stand there too (a name that a clause ties to a slot), and the
    // instance may leave the name no position there (a pair layer at `owner`, SPEC 8.1.2). What the header writes is compared with this contract
    // and gives the map no Origin (Take).
    private void InheritOrigins(FunctionKoto function, FunctionKoto definition, Span<BoundOrigin> binders, Span<BoundOrigin> inputs)
    {
        binders.Clear();
        inputs.Clear();
        for (var i = 0; i < definition.Parameters.Count; i++)
        {
            inputs[i] = this.OriginAtom(function, OriginKind.Input, i);
            if (this.ParameterOf(new FnSig(definition), i) is { } pattern && this.ParameterOf(new FnSig(function), i) is { } actual)
            {
                MapInputSlots(pattern, actual, inputs);
            }
        }

        if (HirTables.Symbol(definition)!.AggregateInputOrigins is { } aggregate)
        {
            var slots = HirTables.Symbol(function)!.AggregateInputOrigins ??= new();
            for (var i = 0; i < aggregate.Count; i++)
            {
                var original = aggregate[i];
                if (inputs[original.Slot] is not null)
                {
                    continue;
                }

                BoundOrigin? inherited = null;
                for (var j = 0; j < slots.Count; j++)
                {
                    if (ReferenceEquals(slots[j].Occurrence, original.Occurrence) && slots[j].TargetSlot == original.TargetSlot)
                    {
                        inherited = slots[j];
                        break;
                    }
                }

                if (inherited is null)
                {
                    inherited = new(OriginKind.Input, function, function.Parameters.Count + slots.Count)
                    {
                        InputIndex = original.InputIndex,
                        Occurrence = original.Occurrence,
                        TargetSlot = original.TargetSlot,
                    };
                    slots.Add(inherited);
                }

                inputs[original.Slot] = inherited;
            }
        }

        var written = HirTables.Symbol(function)!.Schema?.Origins ?? [];
        var names = HirTables.Symbol(definition)!.Schema?.Origins ?? [];
        for (var i = 0; i < names.Count; i++)
        {
            BoundOrigin? inherited = null;
            for (var j = 0; inherited is null && j < written.Count; j++)
            {
                inherited = written[j].Name == names[i].Name ? written[j].Origin : null;
            }

            binders[names[i].Slot] = inherited ?? this.OriginAtom(function, OriginKind.Parameter, written.Count + names[i].Slot, names[i].Name);
        }

        // The header's preliminary Types, walked beside the original's: a projection's slot (`x: S.Item`) is reached by no syntax walk.
        void MapInputSlots(BoundType pattern, BoundType actual, Span<BoundOrigin> inputs)
        {
            for (var i = 0; i < Math.Min(pattern.OriginArguments.Count, actual.OriginArguments.Count); i++)
            {
                Take(pattern.OriginArguments[i], actual.OriginArguments[i], inputs);
            }

            if (pattern.Kind == BoundTypeKind.Slice)
            {
                Take(pattern.Origin, actual.Origin, inputs);
            }

            for (var i = 0; i < Math.Min(pattern.Components.Count, actual.Components.Count); i++)
            {
                MapInputSlots(pattern.Components[i], actual.Components[i], inputs);
            }
        }

        // A slot of the original's takes a slot of the header's, which stands for one alone; an input's own Origin is no slot. A header that
        // writes another's Origin there states another contract, which the comparison of its Types finds.
        void Take(BoundOrigin? slot, BoundOrigin? own, Span<BoundOrigin> inputs)
        {
            if (IsSlot(slot, definition) && IsSlot(own, function) && !inputs.Contains(own))
            {
                inputs[slot.Slot] = own;
            }
        }

        static bool IsSlot([NotNullWhen(true)] BoundOrigin? origin, FunctionKoto owner)
            => origin is { Kind: OriginKind.Input } && ReferenceEquals(origin.Binder, owner) && origin.Slot >= owner.Parameters.Count;
    }

    private bool CompleteImplementationOrigins(FunctionKoto function, FunctionKoto definition, BoundType?[] arguments, BoundLength?[] lengths, out OriginContractFact? incompatible, BoundType? declaringType = null, BoundType? implementingType = null)
    {
        incompatible = null;
        var originalDeclaration = this.originDeclarations.GetValueOrDefault(definition);
        var count = InputOriginCount(definition);
        var definitionOrigins = HirTables.Symbol(definition)!.Schema?.Origins ?? [];
        var inputs = this.originScratch.Rent(count);
        var binders = this.originScratch.Rent(definitionOrigins.Count);
        // PLAN G651 a2 (F2, BU-161; IMPL 21.3.2): the slot's Types form in a site frame at the implementation (an override, a specialization)
        // where none is open, so a Type past the limit formed there is refused at it.
        var site = this.OpenQuerySite(function);
        try
        {
            this.InheritOrigins(function, definition, binders.AsSpan(0, definitionOrigins.Count), inputs.AsSpan(0, count));
            var written = HirTables.Symbol(function)!.Schema?.Origins ?? [];
            for (var j = 0; j < written.Count; j++)
            {
                var known = false;
                for (var i = 0; i < definitionOrigins.Count; i++)
                {
                    known |= definitionOrigins[i].Name == written[j].Name;
                }

                if (!known)
                {
                    return false; // A specialization cannot add an Origin parameter.
                }
            }

            var scope = this.scopes[function];
            if (definitionOrigins.Count > 0)
            {
                scope.Origins ??= new(StringComparer.Ordinal);
                for (var i = 0; i < definitionOrigins.Count; i++)
                {
                    // Omission affects spelling only. The original names remain visible to body annotations and clauses.
                    scope.Origins[definitionOrigins[i].Name] = binders[definitionOrigins[i].Slot]!;
                }
            }

            var inheritedDeclaration = this.originDeclarations.GetValueOrDefault(function);
            if (originalDeclaration is not null || inheritedDeclaration is not null)
            {
                inheritedDeclaration ??= this.OriginDeclarationFor(function);
                inheritedDeclaration.Forming.Scope = scope;
                inheritedDeclaration.Forming.State = 3;
                this.originStateVersion++;
                // A written implementation clause is a claim to check, never its own premise.
                // Rebuild the environment solely from the original before rebinding the header.
                inheritedDeclaration.Forming.Replacements.Clear();
                inheritedDeclaration.Forming.Relations.Clear();
                if (originalDeclaration is not null)
                {
                    foreach (var replacement in originalDeclaration.SubstitutionPairs)
                    {
                        if (ReferenceEquals(replacement.Key.Binder, definition) && replacement.Key.Kind is OriginKind.Parameter or OriginKind.Input)
                        {
                            var from = BindContractOrigin(replacement.Key);
                            var to = BindContractOrigin(this.ResolveOrigin(replacement.Value, originalDeclaration));
                            if (!ReferenceEquals(from, to))
                            {
                                inheritedDeclaration.Forming.Replacements[from] = to;
                                this.originStateVersion++;
                            }
                        }
                    }

                    foreach (var relation in originalDeclaration.Relations)
                    {
                        inheritedDeclaration.Forming.Relations.Add(relation with { Longer = BindContractOrigin(relation.Longer), Shorter = BindContractOrigin(relation.Shorter) });
                    }
                }
            }

            var valid = true;
            for (var i = 0; i < definition.Parameters.Count; i++)
            {
                var pattern = BindContractType(this.ParameterOf(new FnSig(definition), i)!);
                if (pattern is null)
                {
                    return false;
                }

                if (implementingType is not null && i == HirTables.Symbol(definition)!.ReceiverIndex)
                {
                    // Only the receiver's core Self changes. Its public Origin is inherited unchanged.
                    pattern = this.types.Intern(BoundTypeKind.Semantics, null, pattern.Semantics, [implementingType], origin: pattern.Origin);
                }

                this.InheritOriginContract(function.Parameters[i].Type, pattern);
            }

            // Every preliminary Type, the result's too, goes before an input is bound again, so an Origin that a header names through another
            // input or through the result, a later one included, is read from that part's inherited contract.
            if (HirTables.Symbol(definition)!.Type is not { } output || BindContractType(output) is not { } result)
            {
                return false;
            }

            for (var i = 0; i < definition.Parameters.Count; i++)
            {
                Reset(function.Parameters[i].Type);
            }

            if (function.ReturnType is { } returnSyntax)
            {
                this.InheritOriginContract(returnSyntax, result);
                Reset(returnSyntax);
            }

            for (var i = 0; i < definition.Parameters.Count; i++)
            {
                var syntax = function.Parameters[i].Type;
                var pattern = this.inheritedOriginTypes[syntax];
                var actual = this.BindType(syntax, scope);
                this.ParameterSymbol(function, i).Type = actual;
                // SPEC 15.3.7, 5.7: an input's Type is the required one (a raw layer states no Origin, so no two differ by one). R7-C3 (design §3, J3;
                // C-f2's third comparison): the parameter keeps its Type as bound.
                valid &= this.RestatesContract(syntax, function, definition, scope, pattern, actual, i, ref incompatible);
            }

            var actualResult = function.ReturnType is null ? BoundType.Unit : this.BindType(function.ReturnType, scope);

            HirTables.Symbol(function)!.Type = actualResult;
            var resultFits = this.RestatesContract(function.ReturnType ?? function, function, definition, scope, result, actualResult, -1, ref incompatible);

            var clauses = OriginClauses.Get(function);
            for (var i = 0; i < clauses.Count; i++)
            {
                var clause = clauses[i];
                if (IsRecovery(clause, out _))
                {
                    this.AddPrerequisite(function, clause);
                    return false;
                }

                var a = this.BindOrigin(clause.Left, scope);
                var b = this.BindOrigin(clause.Right, scope);
                if (a is null || b is null || !this.ClaimHolds(a, b, function) || (clause.IsEquality && !this.ClaimHolds(b, a, function)))
                {
                    if (a is not null && b is not null)
                    {
                        incompatible ??= new(clause, new(ComparisonFailureKind.Clause), a, b, clause.IsEquality, Required: definition);
                    }

                    valid = false;
                    break;
                }
            }

            return valid && resultFits;
        }
        finally
        {
            this.originScratch.Return(binders, clearArray: true);
            this.originScratch.Return(inputs, clearArray: true);
            this.CloseQuerySite(site);
        }

        // The definition's Type slots, Origins and inputs in one pass (PLAN G457), then the declaring Type's slots.
        BoundType? BindContractType(BoundType type)
            => this.SubstituteType(type, definition, arguments, lengths, binders.AsSpan(0, definitionOrigins.Count), inputs.AsSpan(0, count)) is { } substituted &&
                this.MemberType(substituted, declaringType) is { } member ? this.ContractType(member, this.scopes[function]) : null;

        BoundOrigin BindContractOrigin(BoundOrigin origin)
        {
            if (declaringType?.Symbol is { } owner)
            {
                origin = this.SubstituteStoredOrigin(origin, owner.Declaration, OccurrenceOrigins(declaringType, [BoundOrigin.Static]));
            }

            return this.SubstituteStoredOrigin(origin, definition, binders.AsSpan(0, definitionOrigins.Count), inputs.AsSpan(0, count));
        }

        void Reset(Koto syntax)
        {
            // Preliminary elision is only a structural probe. Its obligations
            // mention different binders and must be regenerated with the inherited
            // contract, including obligations on explicitly written annotations.
            for (var i = this.obligations.Count - 1; i >= 0; i--)
            {
                for (var use = this.obligations[i].Use; use is not null && use is not FunctionKoto; use = use.Parent)
                {
                    if (ReferenceEquals(use, syntax))
                    {
                        this.obligationSet.Remove(new(this.obligations[i]));
                        this.obligations.RemoveAt(i);
                        break;
                    }
                }
            }

            var visitor = this.propertyTypeVisitor ??= new(this);
            var start = visitor.Snapshots.Count;
            visitor.Visit(syntax);
            // These preliminary signatures supplied only input structure. Retain
            // the newly completed contract instead of restoring old elision.
            visitor.Snapshots.RemoveRange(start, visitor.Snapshots.Count - start);
        }
    }

    // SPEC 15.3.7, 23.1.2 (DECISIONS Q13 rule W; PLAN G739): an implementation's claim is proven from the original's environment, or
    // holds by an end that rests on a failed part of the original (HoldsResting), which gives no evidence against it.
    private bool ClaimHolds(BoundOrigin longer, BoundOrigin shorter, FunctionKoto function)
        => this.ProvesOriginOutlives(longer, shorter, function, this.formingBody) || this.HoldsResting(longer, shorter, BorrowPattern.None, new ProofLeaf(this, function, this.formingBody, default));

    /// <summary>The `inheritedOriginTypes` family's one accessor (DECISIONS BU-220): a pass family, the inherited contract's Type whose
    /// Origins an omitted Origin at a syntax node takes (InheritOriginContract), kept in the node's module's NodeColumns at its SyntaxId;
    /// absent after a pass until the column's first write. Its members keep the names its readers use.</summary>
    private readonly struct InheritedOriginTypeRows(Binding binding)
    {
        internal BoundType this[Koto syntax]
        {
            get => HirTables.Of(syntax).Families.InheritedOriginTypes.Get(syntax.SyntaxId, binding)!;
            set => HirTables.Of(syntax).Families.InheritedOriginTypes.Ref(syntax.SyntaxId, binding) = value;
        }

        internal bool TryGetValue(Koto use, [NotNullWhen(true)] out BoundType? type)
            => (type = use.SyntaxOwner is { } table ? HirTables.In(table).Families.InheritedOriginTypes.Get(use.SyntaxId, binding) : null) is not null;
    }
}
