// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;

namespace Kimi.Checking;

internal sealed partial class HoverBuilder
{
    private HoverKey DeclarationIdentity(Koto declaration)
    {
        var parts = new List<HoverKey> { this.BinderIdentity(declaration), this.TypeIdentity(query.SymbolOf(declaration)?.Type) };
        if (declaration is FunctionKoto function)
        {
            if (query.TryGetVirtualOverride(function, out var implementation))
            {
                parts.Add(this.DeclarationIdentity(implementation.Slot.Original));
                parts.Add(this.TypeIdentity(implementation.Slot.DeclaringType));
                parts.Add(this.TypeIdentity(implementation.ImplementingType));
            }

            foreach (var parameter in function.Parameters)
            {
                parts.Add(this.TypeIdentity(query.TypeOf(parameter.Type)));
            }

            foreach (var constraint in function.TypeConstraints)
            {
                parts.Add(this.ConstraintIdentity(constraint is IsKoto clause ? query.ConstraintOf(clause) : null));
            }
        }
        else if (declaration is DeclarationContainerKoto container)
        {
            foreach (var parent in container.Bases)
            {
                parts.Add(this.TypeIdentity(query.TypeOf(parent)));
                parts.Add(this.SymbolIdentity(query.SymbolOf(parent)));
            }

            foreach (var constraint in container.ConstraintNodes)
            {
                parts.Add(this.ConstraintIdentity(query.ConstraintOf(constraint)));
            }
        }
        else if (declaration is PropertyKoto && query.SymbolOf(declaration)?.Property is { } property)
        {
            Accessor(property.Getter);
            Accessor(property.Setter);
        }

        foreach (var evidence in this.Inferred(declaration))
        {
            parts.Add(new("inferred-associated", [this.SymbolIdentity(evidence.Identity.Symbol), this.SymbolIdentity(evidence.Identity.Contract), this.TypeIdentity(evidence.Type), this.BinderIdentity(evidence.Source)]));
        }

        return new("declaration", parts.ToArray());

        void Accessor(BoundAccessor accessor)
        {
            parts.Add(new(
                $"accessor;{accessor.Kind};{accessor.IsPresent};{accessor.IsStandard};{accessor.Access}",
                [this.TypeIdentity(accessor.Receiver), this.TypeIdentity(accessor.Input), this.TypeIdentity(accessor.Result)]));
        }
    }

    private HoverDetails? Details(Koto declaration)
    {
        var function = declaration as FunctionKoto;
        var note = this.Note(declaration);
        var slot = function is { IsVirtual: true } or { IsOverride: true } ? this.Slot(function) : null;
        var result = function is { ReturnType: null, IsConstructor: false, IsDestructor: false } && query.SymbolOf(function)?.Type is { } type ? this.TypeName(type) : null;
        var inferred = this.Inferred(declaration).Select(x => new HoverInference(this.TypeName(x.Identity.Contract.Type!), x.Identity.Symbol.Name, this.TypeName(x.Type), x.Source.Name)).ToArray();
        return note is null && slot is null && result is null && inferred.Length == 0 ? null : new(note, slot, result, inferred);
    }

    private string? Note(Koto declaration)
    {
        if (declaration is PropertyKoto property && query.SymbolOf(property)?.Property is { IsVerified: true } contract)
        {
            var text = new StringBuilder("Type: ").Append(this.TypeName(contract.Type!));
            Accessor(contract.Getter);
            Accessor(contract.Setter);
            return text.ToString();

            void Accessor(BoundAccessor accessor)
            {
                if (!accessor.IsPresent)
                {
                    return;
                }

                text.AppendLine().Append(accessor.Kind == PropertyAccessorKind.Get ? "get: " : "set: ");
                text.Append((accessor.Access & (ModifierKind)7) switch
                {
                    ModifierKind.Public => "public",
                    ModifierKind.Protected => "protected",
                    ModifierKind.Private => "private",
                    ModifierKind.Internal => "internal",
                    ModifierKind.ProtectedOrInternal => "protected or internal",
                    ModifierKind.ProtectedAndInternal => "protected and internal",
                    _ => "default access",
                });
                if (accessor.IsStandard)
                {
                    text.Append("; standard place access");
                }
                else
                {
                    if (accessor.Receiver is { } receiver)
                    {
                        text.Append("; receiver: ").Append(this.TypeName(receiver));
                    }

                    if (accessor.Input is { } input)
                    {
                        text.Append("; input: ").Append(this.TypeName(input));
                    }

                    if (accessor.Result is { } result)
                    {
                        text.Append("; result: ").Append(this.TypeName(result));
                    }
                }
            }
        }

        if (declaration is GenericParameterKoto parameter)
        {
            var clauses = parameter.DeclarationConstraints;
            if (clauses.Count != 0)
            {
                var text = new StringBuilder("Constraints in declaration:");
                foreach (var clause in clauses)
                {
                    text.AppendLine().Append(clause);
                }

                return text.ToString();
            }
        }

        return null;
    }

    // The associated Types that the inference of a struct or enum gave, each once, or those that one function's declared result gave.
    private IReadOnlyList<BoundAssociatedTypeEvidence> Inferred(Koto declaration)
    {
        var owner = declaration;
        while (owner is not null && owner is not (StructKoto or EnumKoto))
        {
            owner = owner.Parent;
        }

        if (owner is null || query.SymbolOf(owner) is not { } symbol || query.Conformances(symbol) is not { } conformances)
        {
            return [];
        }

        List<BoundAssociatedTypeEvidence>? found = null;
        HashSet<(BoundRequirement Identity, FunctionKoto Source)>? seen = null;
        for (var c = 0; c < conformances.Count; c++)
        {
            foreach (var path in conformances[c].PathStorage)
            {
                if (!path.IsVerified)
                {
                    continue;
                }

                foreach (var evidence in path.InferenceStorage)
                {
                    if ((ReferenceEquals(owner, declaration) || ReferenceEquals(evidence.Source, declaration)) && (seen ??= []).Add((evidence.Identity, evidence.Source)))
                    {
                        (found ??= []).Add(evidence);
                    }
                }
            }
        }

        return found ?? (IReadOnlyList<BoundAssociatedTypeEvidence>)[];
    }
}
