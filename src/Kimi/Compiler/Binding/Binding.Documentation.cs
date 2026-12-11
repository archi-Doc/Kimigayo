// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    /// <summary>Gets selected documentation using existing Binding identity and access facts, without rebinding.</summary>
    /// <param name="declaration">The declaration to display.</param>
    /// <param name="publicOnly">Whether to require effective external accessibility.</param>
    /// <param name="implementationNote">Whether a specialization should show its own implementation note.</param>
    /// <returns>Independent source-backed fragments in logical declaration order.</returns>
    public IReadOnlyList<DocumentationComment> GetDocumentation(Koto declaration, bool publicOnly = false, bool implementationNote = false)
    {
        ArgumentNullException.ThrowIfNull(declaration);

        // Only a declaration this Binding binds is documented: one in a module this compilation holds (Compilation.HoldsModule). That
        // rejects another compilation's declaration, and also one in a module no pass binds, such as a free module a test makes with
        // `new Kotonoha(compilation, ...)` (nothing in src makes one).
        if (!this.compilation.HoldsModule(declaration.CodeContext.Kotonoha))
        {
            throw new ArgumentException("The declaration is in no module this compilation binds (another compilation's or an unbound one).", nameof(declaration));
        }

        var target = declaration;
        BindingSymbol? original = null;
        if (declaration is FunctionKoto { IsSpecialization: true } function && this.specializations.TryGetValue(function, out var specialization))
        {
            original = specialization.Original;
            if (!implementationNote)
            {
                target = original.Declaration;
            }
        }

        var visibility = original ?? HirTables.Symbol(target);
        if (target is FunctionKoto { IsRequirement: true } or PropertyKoto { DeclarationKind: PropertyDeclarationKind.Requirement })
        {
            visibility = visibility is null ? null : HirTables.Symbol(visibility.Scope.Owner);
        }

        if (publicOnly && (this.Result.Mode != BindingMode.Final || visibility is null || !ExternallyVisible(visibility)))
        {
            return Array.Empty<DocumentationComment>();
        }

        if (publicOnly && target is IsKoto { IsAssociatedConstraint: true } clause)
        {
            var scope = this.ConstraintScope(clause);
            var owner = scope.ConformancePath?.Type ?? HirTables.Symbol(scope.Owner);
            if (owner is null || !ExternallyVisible(owner))
            {
                return Array.Empty<DocumentationComment>();
            }
        }

        var results = new List<(DocumentationSource Source, DocumentationComment Comment)>();
        for (var i = 0; i < target.Kotonoha.DocumentationSources.Count; i++)
        {
            var source = target.Kotonoha.DocumentationSources[i];
            for (var j = 0; j < source.Comments.Count; j++)
            {
                var comment = source.Comments[j];
                if (comment.IsSelected && comment.Declaration is { } candidate &&
                    (ReferenceEquals(candidate, target) || (target is GroupKoto or StructKoto && candidate is DeclarationContainerKoto && HirTables.Symbol(target) is { } bound && ReferenceEquals(HirTables.Symbol(candidate), bound))))
                {
                    results.Add((source, comment));
                }
            }
        }

        results.Sort(static (a, b) =>
        {
            var order = (a.Source.ModId is not null).CompareTo(b.Source.ModId is not null);
            if (order == 0)
            {
                order = Helper.UnicodeNameHelper.ScalarOrder.Compare(a.Source.ModId ?? a.Source.LogicalName, b.Source.ModId ?? b.Source.LogicalName);
            }

            if (order == 0)
            {
                order = a.Source.AdditionOrder.CompareTo(b.Source.AdditionOrder);
            }

            return order != 0 ? order : a.Comment.DeclarationSpan.Start.CompareTo(b.Comment.DeclarationSpan.Start);
        });
        return results.ConvertAll(static x => x.Comment).AsReadOnly();
    }
}
