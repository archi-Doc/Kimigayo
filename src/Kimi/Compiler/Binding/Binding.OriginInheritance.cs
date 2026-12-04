// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly InheritedOriginTypeRows inheritedOriginTypes;

    private static OriginContractFact? ImplementationOriginMismatch(Koto at, FunctionKoto definition, BoundType expected, BoundType actual, string member)
    {
        if (expected.Origin is { } required && actual.Origin is { } written && !ReferenceEquals(required, written))
        {
            return new(at, member, required, written, true, Required: definition);
        }

        if (!ReferenceEquals(expected.RawOrigin, actual.RawOrigin))
        {
            // SPEC 5.7, 15.3.7: raw Origins compare by subtyping; the record names the direction that fails, an Unstated end first.
            var stated = expected.RawOrigin ?? BoundOrigin.Unstated;
            var own = actual.RawOrigin ?? BoundOrigin.Unstated;
            return OriginOutlives(own, stated) ? new(at, member, stated, own, Equality: false, definition)
                : new(at, member, own, stated, Equality: false, definition);
        }

        for (var i = 0; i < Math.Min(expected.OriginArguments.Count, actual.OriginArguments.Count); i++)
        {
            if (!ReferenceEquals(expected.OriginArguments[i], actual.OriginArguments[i]))
            {
                return new(at, member, expected.OriginArguments[i], actual.OriginArguments[i], true, Required: definition);
            }
        }

        for (var i = 0; i < Math.Min(expected.Components.Count, actual.Components.Count); i++)
        {
            if (ImplementationOriginMismatch(at, definition, expected.Components[i], actual.Components[i], member) is { } mismatch)
            {
                return mismatch;
            }
        }

        return null;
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
                if (semantics.IsTransparentWrapper || (semantics.SemanticsParameter is null && semantics.SemanticsKind == SemanticsKind.Owner))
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

    private bool CompleteImplementationOrigins(FunctionKoto function, FunctionKoto definition, BoundType?[] arguments, BoundLength?[] lengths, out OriginContractFact? incompatible, BoundType? declaringType = null, BoundType? implementingType = null)
    {
        incompatible = null;
        var originalDeclaration = this.originDeclarations.GetValueOrDefault(definition);
        var count = InputOriginCount(definition);
        var definitionOrigins = definition.BoundSymbol!.Schema?.Origins ?? [];
        var inputs = this.originScratch.Rent(count);
        var binders = this.originScratch.Rent(definitionOrigins.Count);
        Array.Clear(inputs, 0, count);
        Array.Clear(binders, 0, definitionOrigins.Count);
        // PLAN G651 a2 (F2, BU-161; IMPL 21.3.2): the slot's Types form in a site frame at the implementation (an override, a specialization)
        // where none is open, so a Type past the limit formed there is refused at it.
        var site = this.OpenQuerySite(function);
        try
        {
            for (var i = 0; i < definition.Parameters.Count; i++)
            {
                inputs[i] = this.OriginAtom(function, OriginKind.Input, i);
                if (definition.Parameters[i].Type.BoundType is { } pattern && function.Parameters[i].Type.BoundType is { } actual)
                {
                    MapInputSlots(pattern, actual);
                }
            }

            if (definition.BoundSymbol!.AggregateInputOrigins is { } aggregate)
            {
                var slots = function.BoundSymbol!.AggregateInputOrigins ??= new();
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

            // SPEC 8.13.2 and 6.4: implementations inherit named Origin binders without adding or renaming them.
            var written = function.BoundSymbol!.Schema?.Origins ?? [];
            for (var i = 0; i < definitionOrigins.Count; i++)
            {
                BoundOrigin? inherited = null;
                for (var j = 0; j < written.Count; j++)
                {
                    if (written[j].Name == definitionOrigins[i].Name)
                    {
                        inherited = written[j].Origin;
                        break;
                    }
                }

                // An omitted name is inherited through the first parameter position the original binds it at.
                for (var p = 0; inherited is null && p < definition.Parameters.Count; p++)
                {
                    var originalOrigin = originalDeclaration is null ? definitionOrigins[i].Origin : this.ResolveOrigin(definitionOrigins[i].Origin, originalDeclaration);
                    if (definition.Parameters[p].Type.BoundType is { } parameter && MentionsOrigin(parameter, originalOrigin))
                    {
                        inherited = inputs[p];
                    }
                }

                // A result-only binder has no input position. It is still universally quantified by the original
                // contract: inherit that immutable binder rather than inventing an input dependency or fixing it to static.
                binders[definitionOrigins[i].Slot] = inherited ?? definitionOrigins[i].Origin;
            }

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
                        inheritedDeclaration.Forming.Relations.Add(new(BindContractOrigin(relation.Longer), BindContractOrigin(relation.Shorter), relation.Equality, relation.Syntax));
                    }
                }
            }

            var valid = true;
            for (var i = 0; i < definition.Parameters.Count; i++)
            {
                var pattern = BindContractType(definition.Parameters[i].Type.BoundType!);
                if (pattern is null)
                {
                    return false;
                }

                if (implementingType is not null && i == definition.BoundSymbol.ReceiverIndex)
                {
                    // Only the receiver's core Self changes. Its public Origin is inherited unchanged.
                    pattern = this.types.Intern(BoundTypeKind.Semantics, null, pattern.Semantics, [implementingType], origin: pattern.Origin);
                }

                var syntax = function.Parameters[i].Type;
                this.InheritOriginContract(syntax, pattern);
                Reset(syntax);
                var actual = this.BindType(syntax, scope);
                this.ParameterSymbol(function, i).Type = actual;
                // SPEC 5.7, 15.3.7: an input whose raw Origins differ must accept the required one. R7-C3 (design §3, J3; C-f2's third
                // comparison): the two are compared in the implementation's view, each in its form there (8.2.3); the parameter keeps
                // its Type as bound and a record names the Types as written.
                var (required, bound) = (this.ClassForm(pattern, scope, out _), actual is null ? null : this.ClassForm(actual, scope, out _));
                var fits = ReferenceEquals(required, bound) || (bound is not null && this.SameExceptRawOrigins(required, bound) && this.IsSubtype(required, bound));
                valid &= fits;
                if (actual is not null && !fits)
                {
                    incompatible ??= ImplementationOriginMismatch(syntax, definition, pattern, actual, "the input '" + function.Parameters[i].ExternalName + "'");
                }
            }

            if (definition.BoundSymbol.Type is not { } output || BindContractType(output) is not { } result)
            {
                return false;
            }

            var actualResult = BoundType.Unit;
            if (function.ReturnType is { } returnSyntax)
            {
                this.InheritOriginContract(returnSyntax, result);
                Reset(returnSyntax);
                actualResult = this.BindType(returnSyntax, scope);
            }

            function.BoundSymbol!.Type = actualResult;
            var (requiredResult, boundResult) = (this.ClassForm(result, scope, out _), actualResult is null ? null : this.ClassForm(actualResult, scope, out _));
            var resultFits = ReferenceEquals(requiredResult, boundResult) ||
                (boundResult is not null && this.SameExceptRawOrigins(requiredResult, boundResult) && this.IsSubtype(boundResult, requiredResult));
            if (actualResult is not null && !resultFits)
            {
                incompatible ??= ImplementationOriginMismatch(function.ReturnType ?? function, definition, result, actualResult, "the result");
            }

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
                        incompatible ??= new(clause, "the Origin clause", a, b, clause.IsEquality, Required: definition);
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
                origin = this.SubstituteStoredOrigin(origin, owner.Declaration, (BoundOrigin[])declaringType.OriginArguments);
            }

            return this.SubstituteStoredOrigin(origin, definition, binders.AsSpan(0, definitionOrigins.Count), inputs.AsSpan(0, count));
        }

        static bool MentionsOrigin(BoundType type, BoundOrigin origin)
        {
            if (ReferenceEquals(type.Origin, origin))
            {
                return true;
            }

            for (var i = 0; i < type.OriginArguments.Count; i++)
            {
                if (ReferenceEquals(type.OriginArguments[i], origin))
                {
                    return true;
                }
            }

            for (var i = 0; i < type.Components.Count; i++)
            {
                if (MentionsOrigin(type.Components[i], origin))
                {
                    return true;
                }
            }

            return false;
        }

        void MapInputSlots(BoundType pattern, BoundType actual)
        {
            // Reuse the corresponding preliminary occurrence; inheritance must
            // not allocate a second quantifier for the same input position.
            for (var i = 0; i < Math.Min(pattern.OriginArguments.Count, actual.OriginArguments.Count); i++)
            {
                if (pattern.OriginArguments[i] is { Kind: OriginKind.Input } original && ReferenceEquals(original.Binder, definition) &&
                    actual.OriginArguments[i] is { Kind: OriginKind.Input } inherited && ReferenceEquals(inherited.Binder, function))
                {
                    inputs[original.Slot] = inherited;
                }
            }

            if (pattern.Kind == BoundTypeKind.Slice && pattern.Origin is { Kind: OriginKind.Input } source && ReferenceEquals(source.Binder, definition) &&
                actual.Origin is { Kind: OriginKind.Input } target && ReferenceEquals(target.Binder, function))
            {
                inputs[source.Slot] = target;
            }

            for (var i = 0; i < Math.Min(pattern.Components.Count, actual.Components.Count); i++)
            {
                MapInputSlots(pattern.Components[i], actual.Components[i]);
            }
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
        => this.ProvesOriginOutlives(longer, shorter, function, this.formingBody) || this.HoldsResting(longer, shorter, 0, new ProofLeaf(this, function, default));

    /// <summary>The `inheritedOriginTypes` family's one accessor (DECISIONS BU-220): a pass family, the inherited contract's Type whose
    /// Origins an omitted Origin at a syntax node takes (InheritOriginContract), kept in the node's module's NodeColumns at its SyntaxId;
    /// absent after a pass until the column's first write. Its members keep the names its readers use.</summary>
    private readonly struct InheritedOriginTypeRows(Binding binding)
    {
        internal BoundType this[Koto syntax]
        {
            set => HirTables.Of(syntax).Families.InheritedOriginTypes.Ref(syntax.SyntaxId, binding) = value;
        }

        internal bool TryGetValue(Koto use, [NotNullWhen(true)] out BoundType? type)
            => (type = use.SyntaxOwner is { } table ? HirTables.In(table).Families.InheritedOriginTypes.Get(use.SyntaxId, binding) : null) is not null;
    }
}
