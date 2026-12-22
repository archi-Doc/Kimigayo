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

    // SPEC 15.4.2, 8.13.2, 11.6 (PLAN G863 (c)): a restated nested signature of as many inputs omits the inherited one's Origins, its per-call
    // ones with their binder (BindFunctionType); of another number it is another contract, which the owning feature's comparison finds.
    private static bool RestatesSignature(FunctionTypeKoto function, BoundType inherited)
        => inherited.Kind == BoundTypeKind.Function && inherited.Components[0].Components.Count == InputCount(function);

    // SPEC 15.3.4: whether a Type names a set in a nested signature: an Origin of the declaration that the signature stands in.
    private static bool NamesNestedSet(Koto syntax) => syntax is TypeSemanticsKoto { BindingSetName: not null } && PremiseSignature(syntax) is FunctionTypeKoto;

    // The node under `original` where it adds no layer to `type`, the header's Type there: a transparent wrapper (SPEC 3.3.2), or a pair layer
    // that the binding leaves out (SPEC 8.1.1), so that the header's Type has fewer layers than the original's.
    private static Koto? OriginalInner(Koto original, BoundType type)
    {
        return TypeKoto.TransparentInner(original) ?? (original is TypeSemanticsKoto { SemanticsParameter: not null, Type: { } target } &&
            HirTables.TypeOf(original) is { } own && Layers(type) < Layers(own) ? target : null);

        static int Layers(BoundType type) => type is { Kind: BoundTypeKind.Semantics or BoundTypeKind.SemanticsApplication, Components: [var inner] } ? 1 + Layers(inner) : 0;
    }

    // The original's syntax of component `i` of its Type at `original`; none where a Type parameter or an alias stands for it.
    private static Koto? OriginalPart(Koto? original, int i) => original switch
    {
        TypeSemanticsKoto layer => layer.Type,
        GenericsKoto generic when i < generic.TypeArguments.Count => generic.TypeArguments[i],
        OptionalTypeKoto optional => optional.Type,
        TupleTypeKoto tuple => tuple.ElementNodes[i],
        FixedArrayTypeKoto array => array.ElementType,
        FunctionTypeKoto function => i < InputCount(function) ? InputType(function, i) : function.ReturnType,
        _ => null,
    };

    // Supplies omission defaults; normal Type binding and the owning feature's
    // complete-contract comparison still validate structure and explicit arguments.
    // `original` is the original's syntax at the position, `contract` its Origin declaration. SPEC 8.13.2 (O-988 (A)): a set that a header names
    // restates the original's of that name there; where the original names none, it selects the inherited Origin of its place, unless the
    // original has that name elsewhere. The result tells whether each does. A nested one that restates none is the header's own Origin (SPEC
    // 15.3.4) and inherits nothing.
    private bool InheritOriginContract(Koto syntax, BoundType type, Koto? original, OriginDeclaration? contract)
    {
        var set = (syntax as TypeSemanticsKoto)?.BindingSetName;
        var named = (original as TypeSemanticsKoto)?.BindingSetName;
        var layer = original;
        while (layer is not null && OriginalInner(layer, type) is { } inner)
        {
            layer = inner;
            named = (layer as TypeSemanticsKoto)?.BindingSetName ?? named;
        }

        var nested = NamesNestedSet(syntax);
        var restates = set is null || set == named || (named is null && !nested && contract?.Set(set) is null);
        if (restates || !nested)
        {
            this.inheritedOriginTypes[syntax] = type;
        }

        switch (syntax)
        {
            case ParenthesizedTypeKoto grouped:
                restates &= this.InheritOriginContract(grouped.Type, type, original, contract);
                break;
            case TypeSemanticsKoto { Type: { } target } semantics:
                if (semantics.IsTransparentWrapper || (semantics.SemanticsParameter is null && semantics.SemanticsKind == SemanticsKind.Owner))
                {
                    restates &= this.InheritOriginContract(target, type, original, contract);
                }
                else if (type.Kind is BoundTypeKind.Semantics or BoundTypeKind.SemanticsApplication && type.Components.Count == 1)
                {
                    restates &= this.InheritOriginContract(target, type.Components[0], OriginalPart(layer, 0), contract);
                }

                break;
            case GenericsKoto generic when generic.TypeArguments.Count == type.Components.Count:
                for (var i = 0; i < generic.TypeArguments.Count; i++)
                {
                    restates &= this.InheritOriginContract(generic.TypeArguments[i], type.Components[i], OriginalPart(layer, i), contract);
                }

                break;
            case TupleTypeKoto tuple when tuple.ElementNodes.Count == type.Components.Count:
                for (var i = 0; i < tuple.ElementNodes.Count; i++)
                {
                    restates &= this.InheritOriginContract(tuple.ElementNodes[i], type.Components[i], OriginalPart(layer, i), contract);
                }

                break;
            case FixedArrayTypeKoto array when type.Kind == BoundTypeKind.FixedArray:
                restates &= this.InheritOriginContract(array.ElementType, type.Components[0], OriginalPart(layer, 0), contract);
                break;
            case OptionalTypeKoto optional when type.Components.Count == 1:
                restates &= this.InheritOriginContract(optional.Type, type.Components[0], OriginalPart(layer, 0), contract);
                break;
            case FunctionTypeKoto function when RestatesSignature(function, type):
                for (var i = 0; i < InputCount(function); i++)
                {
                    restates &= this.InheritOriginContract(InputType(function, i)!, type.Components[0].Components[i], OriginalPart(layer, i), contract);
                }

                restates &= this.InheritOriginContract(function.ReturnType, type.Components[1], OriginalPart(layer, InputCount(function)), contract);
                break;
        }

        return restates;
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
            foreach (var original in aggregate)
            {
                inputs[original.Slot] ??= PerCallAtom(function, original.Occurrence!, original.TargetSlot, original.InputIndex);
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

            Take(pattern.Origin, actual.Origin, inputs);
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

                valid &= this.InheritOriginContract(function.Parameters[i].Type, pattern, definition.Parameters[i].Type, originalDeclaration);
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
                valid &= this.InheritOriginContract(returnSyntax, result, definition.ReturnType, originalDeclaration);
                Reset(returnSyntax);
            }

            for (var i = 0; i < definition.Parameters.Count; i++)
            {
                var syntax = function.Parameters[i].Type;
                var pattern = this.inheritedOriginTypes[syntax];
                var actual = this.BindType(syntax, scope);
                this.ParameterSymbol(function, i).Type = actual;
                // SPEC 15.3.7, 5.7: an input's Type is the required one (a raw layer states no Origin, so no two differ by one). R7-C3
                // (design §3, J3; C-f2's third comparison): the two are compared in the implementation's view, each in its form there
                // (8.2.3); the parameter keeps its Type as bound and a record names the Types as written.
                var (required, bound) = (this.ClassForm(pattern, scope, out _), actual is null ? null : this.ClassForm(actual, scope, out _));
                var fits = ReferenceEquals(required, bound);
                valid &= fits;
                if (actual is not null && !fits)
                {
                    incompatible ??= ImplementationOriginMismatch(syntax, definition, pattern, actual, "the input '" + function.Parameters[i].ExternalName + "'");
                }
            }

            var actualResult = function.ReturnType is null ? BoundType.Unit : this.BindType(function.ReturnType, scope);

            HirTables.Symbol(function)!.Type = actualResult;
            var (requiredResult, boundResult) = (this.ClassForm(result, scope, out _), actualResult is null ? null : this.ClassForm(actualResult, scope, out _));
            var resultFits = ReferenceEquals(requiredResult, boundResult);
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
