// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Declaration schemas (SPEC 8.1, 15.3.1): a declaration's generic slots and Origin parameters, its inherited environment included,
// reused while the ordered header is unchanged.
public sealed partial class Binding
{
    // SPEC 8.1: length slots belong only to functions; a nominal header with one is invalid, but its recovery Type is kept.
    private static LengthParameterKoto? LengthSlot(DeclarationContainerKoto container)
    {
        for (var i = 0; i < container.GenericParameterNodes.Count; i++)
        {
            if (container.GenericParameterNodes[i] is LengthParameterKoto slot)
            {
                return slot;
            }
        }

        return null;
    }

    private static GenericSlotKind SlotKind(TypeKoto syntax, BindingSymbol symbol)
        => syntax is LengthParameterKoto ? GenericSlotKind.Length : symbol.Pair is not null ? GenericSlotKind.Pair : GenericSlotKind.Type;

    private static SourceSpan OriginSpan(Koto owner, IReadOnlyList<string> names, int index)
        => names is OriginNameList locations && index < locations.Places.Count ? locations.Places[index] : owner.Span;

    private void BindSchemas()
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            var node = this.nodes[n];
            IReadOnlyList<TypeKoto> parameters;
            IReadOnlyList<string> origins;
            if (node is FunctionKoto { IsGenerated: false, IsAnonymous: false } function)
            {
                // Specialization arguments are concrete Types, not generic declaration slots.
                parameters = function.IsSpecialization ? [] : function.GenericArguments;
                origins = function.Origins;
            }
            else if (node is PropertyAccessorKoto accessor)
            {
                parameters = [];
                origins = accessor.Origins;
            }
            else if (node is DeclarationContainerKoto { IsRoot: false } container)
            {
                if (container.Parent is not (GroupKoto or StructKoto) &&
                    container.Parent is not CodeBlockKoto { DeclarationContext: Lexing.TokenKind.Group or Lexing.TokenKind.Struct })
                {
                    this.RecordNumbered(node, BindingRequirement.InvalidTypeFormation, []);
                }

                if (container.HasIncompatibleBindingHeader)
                {
                    this.RecordNumbered(node, BindingRequirement.Duplicate, []);
                }

                parameters = container.GenericParameterNodes;
                if (LengthSlot(container) is { } slot)
                {
                    // The invalid header is kept for recovery; a slot the parser reported is the failure's input and the node's part.
                    this.AddPrerequisite(node, slot);
                    this.RecordNumbered(node, BindingRequirement.InvalidTypeFormation, this.FailedInput(slot) is { } input ? [input] : []);
                }

                origins = container.OriginNames;
            }
            else
            {
                if (HeaderOf(node) is { } nested)
                {
                    this.DeclareHeader(nested, node, node is FunctionKoto ? this.scopes[node] : this.ConstraintScope(node), null);
                }

                continue;
            }

            var symbol = HirTables.Symbol(node)!;
            var scope = this.scopes[node];
            if (HeaderOf(node) is { } header)
            {
                var names = origins as OriginNameList ?? new();
                this.DeclareHeader(header, node, scope, names);
                origins = names;
            }

            var inherited = node is DeclarationContainerKoto && node.Parent is DeclarationContainerKoto parent ? HirTables.Symbol(parent)?.Schema : null;
            var genericCount = parameters.Count + (inherited?.GenericSlots.Count ?? 0);
            var originCount = origins.Count + (inherited?.Origins.Count ?? 0);
            var schema = symbol.Schema;
            if (!this.SchemaMatches(schema, node, parameters, origins, inherited))
            {
                var slots = genericCount == 0 ? Array.Empty<GenericSlot>() : new GenericSlot[genericCount];
                for (var i = 0; i < parameters.Count; i++)
                {
                    var parameter = this.symbols[parameters[i]];
                    slots[i] = new(SlotKind(parameters[i], parameter), parameter, parameter.Pair);
                }

                for (var i = 0; inherited is not null && i < inherited.GenericSlots.Count; i++)
                {
                    var outer = inherited.GenericSlots[i];
                    slots[parameters.Count + i] = new(outer.Kind, outer.Symbol, outer.Semantics);
                }

                var bindings = originCount == 0 ? Array.Empty<OriginParameter>() : new OriginParameter[originCount];
                for (var i = 0; i < origins.Count; i++)
                {
                    bindings[i] = new(origins[i], i, this.OriginAtom(node, OriginKind.Parameter, i, origins[i]), OriginSpan(node, origins, i));
                }

                for (var i = 0; inherited is not null && i < inherited.Origins.Count; i++)
                {
                    var outer = inherited.Origins[i];
                    bindings[origins.Count + i] = new(outer.Name, outer.Slot, outer.Origin, outer.Span);
                }

                symbol.Schema = schema = new(slots, bindings);
            }

            if (node is ContractKoto)
            {
                // SPEC 8.6.1, 9.7.1 (PLAN G2646): a Contract symbol's Type is the bound reference the symbol stands for; the declaration's is
                // its own one, applied to its and its enclosing declarations' parameters (`G<T>.K` for the K written in `struct G<T>`).
                symbol.Type = schema!.GenericSlots.Count == 0 && schema.Origins.Count == 0 ? this.types.Intern(BoundTypeKind.Nominal, symbol, SemanticsKind.Owner, []) : this.SelfType(symbol);
            }

            if (symbol.SelfSymbol is { } self)
            {
                self.Type = this.DeclarationSelf(symbol); // SPEC 9.1: Self is the declaration applied to its own slots (DeclareSelf).
            }

            // SPEC 6.3.1, 7.5, 15.3.1: a constructor's or destructor's clauses, inputs and body see the complete Self, as an explicit receiver shows it: a slot is named through it (`ref{self.t}/..`).
            // The walk meets the Type before what it holds.
            if (node is FunctionKoto special && this.SpecialReceiver(special) is { } receiver && HirTables.Symbol(symbol.Scope.Owner) is { Schema: not null } owner)
            {
                receiver.Type = this.DeclarationSelf(owner);
            }

            for (var i = 0; i < schema!.GenericSlots.Count; i++)
            {
                schema.GenericSlots[i].OriginVariance = OriginVariance.Unused;
                schema.GenericSlots[i].Position = StoragePosition.Unstored;
                schema.GenericSlots[i].OuterPosition = StoragePosition.Unstored;
                schema.GenericSlots[i].KeepsQuantification = false;
                if (i >= parameters.Count)
                {
                    continue;
                }

                schema.GenericSlots[i].Symbol.Slot = i;
                if (schema.GenericSlots[i].Semantics is { } semantics)
                {
                    semantics.Slot = i;
                }
            }

            for (var i = 0; i < schema.Origins.Count; i++)
            {
                var origin = schema.Origins[i];
                origin.Variance = OriginVariance.Unused;
                origin.InStoredSignature = false;
                origin.ResetCases();
                if (i < origins.Count && this.HiddenBy(origin.Name, node, scope) is not null)
                {
                    this.RecordNumbered(node, BindingRequirement.Duplicate, []);
                }

                scope.Origins ??= new(StringComparer.Ordinal);
                if (!scope.Origins.TryAdd(origin.Name, origin.Origin))
                {
                    this.RecordNumbered(node, BindingRequirement.Duplicate, []);
                }
            }
        }
    }

    // Schema reuse follows the complete ordered header, including its inherited environment. Counting slots alone
    // misses same-sized edits. The unchanged path compares existing storage without allocating a replacement header.
    private bool SchemaMatches(DeclarationSchema? schema, Koto owner, IReadOnlyList<TypeKoto> parameters, IReadOnlyList<string> origins, DeclarationSchema? inherited)
    {
        if (schema is null || schema.GenericSlots.Count != parameters.Count + (inherited?.GenericSlots.Count ?? 0) ||
            schema.Origins.Count != origins.Count + (inherited?.Origins.Count ?? 0))
        {
            return false;
        }

        for (var i = 0; i < schema.GenericSlots.Count; i++)
        {
            var slot = schema.GenericSlots[i];
            var symbol = i < parameters.Count ? this.symbols[parameters[i]] : inherited!.GenericSlots[i - parameters.Count].Symbol;
            var kind = i < parameters.Count ? SlotKind(parameters[i], symbol) : inherited!.GenericSlots[i - parameters.Count].Kind;
            if (!ReferenceEquals(slot.Symbol, symbol) || !ReferenceEquals(slot.Semantics, symbol.Pair) || slot.Kind != kind)
            {
                return false;
            }
        }

        for (var i = 0; i < schema.Origins.Count; i++)
        {
            var slot = schema.Origins[i];
            if (i < origins.Count)
            {
                if (slot.Name != origins[i] || slot.Span != OriginSpan(owner, origins, i))
                {
                    return false;
                }
            }
            else
            {
                var original = inherited!.Origins[i - origins.Count];
                if (!ReferenceEquals(slot.Origin, original.Origin) || slot.Name != original.Name || slot.Span != original.Span)
                {
                    return false;
                }
            }
        }

        return true;
    }
}
