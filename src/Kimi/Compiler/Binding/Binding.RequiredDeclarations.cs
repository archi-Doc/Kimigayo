// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the declaration that an unmet requirement asks its conforming Type for (SPEC 8.6.3, 11.9, 23.3): its facts, taken where the conformance's check fails, and its text, which the
// diagnostics adapter joins from the Contract's own text and the facts.
// - Invariants: each Name in the text is, from the conforming Type, the declaration that it is in the Contract (ProbePath). A part whose Name is not is written as its Type
//   (RequirementPart), and where a Name of that Type is not either, there is no declaration. `Self` stays, and so does an associated Type without a Type yet, as `Self.Item`.
// - Prohibitions: no inference and no proof; the adapter looks up no Name.
using System.Text;
using System.Text.RegularExpressions;
using Kimi.Checking;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The requirement (Related, role 1) and, where its declaration can be written, the conforming Type (Instance, at the requirement) and each part that the Type cannot write as the
    // Contract does, as the conformance has it (Instance, at the part). A Type whose base has the Name can declare none (SPEC 6.2.2).
    private ProblemFact[] RequiredFacts(Koto requirement, BoundConformancePath conformance)
    {
        ProblemFact related = new(ProblemFactKind.Related, this.FactSite(requirement), 1);
        var parts = new RequiredParts(this, requirement, conformance);
        requirement.VisitChildren(parts);
        var found = this.FindMember(parts.Self, HirTables.Symbol(requirement)!.Name, conformance.Scope, LookupRole.Value, parts.Self);
        return parts.Writable && !found.Ambiguous && (found.Member is null || found.Layers == 0) ? [related, new(ProblemFactKind.Instance, related.Site, this.report.Keep(parts.Self)), .. parts.Given] : [related];
    }

    // The declaration of those facts, or null: whole, its clauses and accessors on lines below it. No effect clause is in it: an implementation states none (SPEC 8.11.1).
    private string? RequiredText(Koto requirement, ReadOnlySpan<ProblemFact> given)
    {
        if (given.IsEmpty)
        {
            return null;
        }

        List<(string Before, SourceSpan Span, string? After)> pieces = [];
        if (requirement is FunctionKoto function)
        {
            pieces.Add(((function.Modifier & ModifierKind.Unsafe) == 0 ? "func " : "unsafe func ", function.SignatureSpan, null));
            pieces.AddRange(Clauses.Of(function).Where(static x => x is not EffectBoundKoto).Select(static x => ("\n    ", x.Span, (string?)null)));
        }
        else
        {
            var property = (PropertyKoto)requirement;
            pieces.Add(("computed ", SourceSpan.FromBounds(property.NameKoto.Span.Start, property.TypeKoto!.Span.End), null));
            pieces.AddRange(property.Accessors.SelectMany(accessor => OriginClauses.Get(accessor).Select(static x => ("\n        ", x.Span, (string?)null)).Prepend(
                accessor.HasExplicitSignature ? ("\n    ", accessor.Span, null)
                : accessor.AccessorKind == PropertyAccessorKind.Get ? ("\n    get()", default, null) : ("\n    set(value: ", property.TypeKoto.Span, ")"))));
        }

        var source = requirement.CodeContext.SourceDocument!.SourceText;
        var line = source.AsSpan(source.LastIndexOf('\n', requirement.Span.Start) + 1);
        var newLine = "\n" + new string(' ', line.Length - line.TrimStart(' ').Length); // The Contract's indentation, until the end.
        var text = new StringBuilder("public ");
        try
        {
            foreach (var (before, span, after) in pieces)
            {
                this.AppendGiven(text.Append(before.Replace("\n", newLine, StringComparison.Ordinal)), span, source, given);
                text.Append(after);
            }
        }
        catch (HoverLimitException)
        {
            return null; // A Type passes the limits of a display.
        }

        return text.Replace("\r\n", "\n").Replace(newLine, "\n").ToString();
    }

    // A piece of the Contract's text with each given part in it as its Type: the library's by their own Names, a projection of the conforming Type as one of `Self`, and a Function Type
    // that is part of another Type in parentheses.
    private void AppendGiven(StringBuilder text, SourceSpan span, string source, ReadOnlySpan<ProblemFact> given)
    {
        var self = this.report.Value(given[0]);
        var at = span.Start;
        foreach (var fact in given[1..])
        {
            var part = this.compilation.SyntaxOf(fact.Site);
            if (part.Span.Start >= at && part.Span.End <= span.End)
            {
                var type = this.report.Value(fact);
                var name = this.HoverTypeName(type);
                name = Regex.Replace(type.Kind == BoundTypeKind.AssociatedProjection && ReferenceEquals(type.Components[0], self) ? "Self" + name[this.HoverTypeName(self).Length..] : name, @"(?<![\w.])Kimi\.", string.Empty);
                text.Append(source, at, part.Span.Start - at).Append(type.Kind == BoundTypeKind.Function && part.Parent is TypeKoto ? $"({name})" : name);
                at = part.Span.End;
            }
        }

        text.Append(source, at, span.End - at);
    }

    // The walk of a requirement's syntax that finds its parts to write as their Types, in the order of the source within the header and within each clause.
    private sealed class RequiredParts(Binding binding, Koto requirement, BoundConformancePath conformance) : KotoVisitor
    {
        internal BoundType Self { get; } = binding.ConformanceSelf(conformance);

        internal List<ProblemFact> Given { get; } = [];

        internal bool Writable { get; private set; } = true;

        public override void Visit(Koto node)
        {
            if (HirTables.Meaning(node) is BoundOrigin origin)
            {
                this.Writable &= this.IsOwn(origin);
            }
            else if (!this.IsForeign(node))
            {
                base.Visit(node);
            }
            else if (HirTables.Symbol(UseNode(node)) is not { IsContract: true } && this.Image(node) is { } type && this.Writes(type))
            {
                this.Given.Add(new(ProblemFactKind.Instance, binding.FactSite(node), binding.report.Keep(type)));
            }
            else
            {
                this.Writable = false;
            }
        }

        // The Type of a part as the conformance has it.
        private BoundType? Image(Koto part) => HirTables.TypeOf(part) is { } type ? binding.RequirementPart(type, conformance, conformance.Scope, this.Self) : null;

        // Whether the conforming Type cannot write a part as the Contract does: a layer of a pair of the Contract, a written length, an associated Type of the Contract, a path whose first
        // Name it finds otherwise or has another Type for (`Self is G<B>.K` in `struct G<T>`). What begins with a slot of the requirement is none: the implementation declares it again.
        private bool IsForeign(Koto node)
        {
            var (use, head) = (UseNode(node), node);
            while (head is MemberAccessKoto or GenericsKoto or OriginApplicationKoto or TypeSemanticsKoto { IsTransparentWrapper: true } or SyntaxFormKoto { Akind: KotoKind.RootName })
            {
                head = head.TypeComponent(0);
            }

            var name = TypeSpelling(head);
            return node switch
            {
                TypeSemanticsKoto { IsTransparentWrapper: false, SemanticsParameter: { } pair } => !this.IsSlot(pair),
                FixedArrayTypeKoto { Length: not NumberLiteralKoto } => true,
                _ when (HirTables.LookupOf(head) == PathEnd.None && HirTables.LookupOf(use) == PathEnd.None) || name is null || this.IsSlot(name) => false,
                _ when HirTables.TypeOf(node) is { Kind: BoundTypeKind.AssociatedProjection } projection => !ReferenceEquals(this.Image(node), projection),
                _ => HirTables.Symbol(head) is { SelfOf: null } symbol &&
                    (!this.Finds(symbol, name, UseRow(head.Parent is GenericsKoto applied && ReferenceEquals(applied.Identifier, head) ? applied : head)) || (use is not GenericsKoto && !ReferenceEquals(this.Image(node), HirTables.TypeOf(node)))),
            };
        }

        // SPEC 9.5: whether the conforming Type finds a declaration by this Name.
        private bool Finds(BindingSymbol symbol, string name, LookupRole role)
            => ReferenceEquals(binding.ProbePath(name, conformance.Scope, conformance.Use, role, symbol.GenericArity)?.Declaration, symbol.Declaration);

        private bool IsSlot(string name) => requirement is FunctionKoto function && function.IsGenericParameter(name);

        private bool IsOwn(BoundOrigin origin)
            => origin.Kind == OriginKind.Static || (origin.Kind == OriginKind.Intersection ? origin.Operands.All(this.IsOwn) : origin.Binder is { } binder && IsWithin(binder, requirement));

        // Whether the text of a Type's display says the same in the implementation.
        private bool Writes(BoundType type)
            => (type.Origin is null || this.Writes(type.Origin)) && type.OriginArguments.All(x => x is null || this.Writes(x)) &&
                type.Components.Take(type.Kind == BoundTypeKind.AssociatedProjection ? 1 : type.Components.Count).All(x => this.Writes(x)) &&
                (type.Kind is BoundTypeKind.Primitive or BoundTypeKind.AssociatedProjection || type.Symbol is null || this.Writes(type.Symbol));

        // A slot of the requirement; else the first Name of the path, without the library's, is found and is no slot of the requirement.
        private bool Writes(BindingSymbol symbol)
        {
            var first = symbol;
            while (!symbol.IsGenericInput && DeclaringOwner(first) is { } owner && !ReferenceEquals(owner, binding.Library.Module))
            {
                first = owner;
            }

            return ReferenceEquals(symbol.Scope.Owner, requirement) || (symbol.Selected is null && !this.IsSlot(first.Name) && (symbol.Pair is null || !this.IsSlot(symbol.Pair.Name)) &&
                this.Finds(first, first.Name, symbol.Kind == BindingSymbolKind.SemanticsParameter ? LookupRole.TypeSemantics : ReferenceEquals(first, symbol) ? LookupRole.Core : LookupRole.Qualifier));
        }

        // The requirement's own Origin, or one that the conforming Type declares, whose Name neither an input nor an Origin of the requirement takes.
        private bool Writes(BoundOrigin origin)
            => origin.Kind == OriginKind.Intersection ? origin.Operands.All(this.Writes) : this.IsOwn(origin) || (origin.Kind == OriginKind.Parameter && !(requirement is FunctionKoto function
                ? function.Parameters.Any(x => x.InternalName == origin.Name) || function.Origins.Contains(origin.Name) : origin.Name is "self" or "value"));
    }
}
