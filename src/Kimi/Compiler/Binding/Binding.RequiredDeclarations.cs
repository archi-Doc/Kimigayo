// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the declaration that an unmet requirement asks its conforming Type for (SPEC 8.6.3, 11.9, 23.3): its facts, taken where the conformance's check fails, and its text, which the
// diagnostics adapter joins from the Contract's own text and the facts.
// - Invariants: each Name in the text is, from the conforming Type, the declaration that it is in the Contract (ProbePath). One that is not stands behind its containers' path; what the
//   conformance gives, or no path reaches, is written as its Type. Where that fails too, there is no declaration. `Self` stays, and so does an associated Type without a Type yet.
// - Prohibitions: no inference and no proof; the adapter looks up no Name.
using System.Text;
using Kimi.Checking;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The path before a declaration's Name; null where it has none, or a container on it has slots.
    private static string? ContainerPath(BindingSymbol symbol)
        => DeclaringOwner(symbol) is not { Declaration: DeclarationContainerKoto { GenericParameterNodes.Count: 0, OriginNames.Count: 0 } } owner ? null
            : DeclaringOwner(owner) is null ? owner.Name + "." : ContainerPath(owner) is { } path ? path + owner.Name + "." : null;

    // The requirement (Related, role 1) and, where its declaration can be written, the conforming Type (Instance, at the requirement), each Name to write behind its containers' path
    // (Related, role 2) and each part that the conformance gives, as its Type (Instance, at the part). A Type whose base has the Name can declare none (SPEC 6.2.2).
    private ProblemFact[] RequiredFacts(Koto requirement, BoundConformancePath conformance)
    {
        ProblemFact related = new(ProblemFactKind.Related, this.FactSite(requirement), 1);
        var parts = new RequiredParts(this, requirement, conformance);
        requirement.VisitChildren(parts);
        var found = this.FindMember(parts.Self, HirTables.Symbol(requirement)!.Name, conformance.Scope, LookupRole.Value, parts.Self);
        return parts.Writable && !found.Ambiguous && (found.Member is null || found.Layers == 0) ? [related, new(ProblemFactKind.Instance, related.Site, this.report.Keep(parts.Self)), .. parts.Given] : [related];
    }

    // The declaration of those facts, whole, its clauses and accessors on lines below it, without an effect clause, which no implementation states (SPEC 8.11.1): the Contract's text, a path
    // before a Name, a Type in the place of a part, a Function Type that is part of another one in parentheses. Null where a Type passes the limits of a display.
    private string? RequiredText(Koto requirement, ReadOnlySpan<ProblemFact> given)
    {
        var (function, property) = (requirement as FunctionKoto, requirement as PropertyKoto);
        (string Before, SourceSpan Span)[] pieces = function is not null
            ? [((function.Modifier & ModifierKind.Unsafe) == 0 ? "func " : "unsafe func ", function.SignatureSpan),
                .. Clauses.Of(function).Where(static x => x is not EffectBoundKoto).Select(static x => ("\n    ", x.Span))]
            : [("computed ", SourceSpan.FromBounds(property!.NameKoto.Span.Start, property.TypeKoto!.Span.End)),
                .. property.Accessors.SelectMany(x => OriginClauses.Get(x).Select(static y => ("\n        ", y.Span)).Prepend((x.HasExplicitSignature || x.AccessorKind == PropertyAccessorKind.Get ? string.Empty : ")", default))
                    .Prepend(x.HasExplicitSignature ? ("\n    ", x.Span) : x.AccessorKind == PropertyAccessorKind.Get ? ("\n    get()", default) : ("\n    set(value: ", property.TypeKoto.Span)))];
        var source = requirement.CodeContext.SourceDocument!.SourceText;
        var line = source.AsSpan(source.LastIndexOf('\n', requirement.Span.Start) + 1);
        var newLine = "\n" + new string(' ', line.Length - line.TrimStart(' ').Length); // The Contract's indentation, until the end.
        var text = new StringBuilder(new AccessUnions(EnclosingAccessDeclaration(HirTables.Symbol(requirement)!)!, null).MoveNext() ? "internal " : "public "); // SPEC 9.4.4, 9.4.6.
        try
        {
            foreach (var (before, span) in pieces)
            {
                text.Append(before.Replace("\n", newLine, StringComparison.Ordinal));
                var at = span.Start;
                foreach (var fact in given[1..])
                {
                    var part = this.compilation.SyntaxOf(fact.Site);
                    if (part.Span.Start >= at && part.Span.End <= span.End)
                    {
                        text.Append(source, at, part.Span.Start - at);
                        var type = fact.Kind == ProblemFactKind.Instance ? this.report.Value(fact) : null;
                        text.Append(type is { Kind: BoundTypeKind.Function } && part.Parent is TypeKoto ? $"({this.HoverTypeName(type)})" : type is not null ? this.HoverTypeName(type)
                            : HirTables.Symbol(part) is { Kind: not BindingSymbolKind.AssociatedType } symbol ? ContainerPath(symbol) : "Self.");
                        at = type is null ? part.Span.Start : part.Span.End;
                    }
                }

                text.Append(source, at, span.End - at);
            }
        }
        catch (HoverLimitException)
        {
            return null;
        }

        return text.Replace("\r\n", "\n").Replace(newLine, "\n").ToString();
    }

    // The walk of a requirement's syntax that finds those facts, in the order of the source within the header and within each clause.
    private sealed class RequiredParts(Binding binding, Koto requirement, BoundConformancePath conformance) : KotoVisitor
    {
        internal BoundType Self { get; } = binding.ConformanceSelf(conformance);

        internal List<ProblemFact> Given { get; } = [];

        internal bool Writable { get; private set; } = true;

        public override void Visit(Koto node)
        {
            if (HirTables.Meaning(node) is BoundOrigin origin)
            {
                // SPEC 15.3.4: one that a header declares, its child, hides none that the Type sees.
                this.Writable &= this.IsOwn(origin) && (HeaderOf(node.Parent!) is null || binding.HiddenBy(TypeSpelling(node)!, requirement, conformance.Scope) is null);
            }
            else if (!this.IsGiven(node))
            {
                if (this.Head(node) is { } symbol && !this.Finds(symbol, TypeSpelling(node)!))
                {
                    this.Given.Add(new(ProblemFactKind.Related, binding.FactSite(node), 2));
                }

                base.Visit(node);
            }
            else if (HirTables.Symbol(UseNode(node)) is not { IsContract: true } && this.Image(node) is { } type && this.Writes(type, node))
            {
                this.Given.Add(new(ProblemFactKind.Instance, binding.FactSite(node), binding.report.Keep(type)));
            }
            else
            {
                this.Writable = false;
            }
        }

        // What the first Name of a path is in the Contract; null for `Self` and for a slot of the requirement, which the implementation declares again.
        private BindingSymbol? Head(Koto head)
            => TypeSpelling(head) is { } name && !this.IsSlot(name) && HirTables.LookupOf(head.Parent is GenericsKoto applied && ReferenceEquals(applied.Identifier, head) ? applied : head) != PathEnd.None &&
                HirTables.Symbol(head) is { SelfOf: null } symbol ? symbol : null;

        // The Type of a part as the conformance has it.
        private BoundType? Image(Koto part) => HirTables.TypeOf(part) is { } type ? binding.RequirementPart(type, conformance, conformance.Scope, this.Self) : null;

        // Whether a part is written as its Type: a layer of a pair of the Contract, an array whose length is no number and no slot of the requirement, a path that the conformance gives
        // another Type (a parameter of the Contract, an associated Type, `Self is G<B>.K` in `struct G<T>`), and one whose first Name is neither found nor reached by a path.
        private bool IsGiven(Koto node)
        {
            var head = node;
            while (head is MemberAccessKoto or GenericsKoto or OriginApplicationKoto or TypeSemanticsKoto { IsTransparentWrapper: true } or SyntaxFormKoto { Akind: KotoKind.RootName })
            {
                head = head.TypeComponent(0);
            }

            var (written, image, symbol) = (HirTables.TypeOf(node), this.Image(node), this.Head(head));
            return node switch
            {
                TypeSemanticsKoto { IsTransparentWrapper: false, SemanticsParameter: { } pair } => !this.IsSlot(pair),
                FixedArrayTypeKoto { Length: not NumberLiteralKoto and var length } => TypeSpelling(length) is not { } name || !this.IsSlot(name),
                _ when symbol is null && ReferenceEquals(head, node) => false, // A Property's own Name among them.
                _ when written is { Kind: BoundTypeKind.AssociatedProjection } => !ReferenceEquals(image, written) &&
                    !(image is { Kind: BoundTypeKind.AssociatedProjection } && ReferenceEquals(image.Components[0], this.Self)),
                _ => symbol is not null && ((UseNode(node) is not GenericsKoto && !ReferenceEquals(image, written)) ||
                    (!this.Finds(symbol, TypeSpelling(head)!) && (binding.NamedAliasOf(head) is not null || ContainerPath(symbol) is null || !this.FindsPath(symbol)))),
            };
        }

        // SPEC 9.5: whether the conforming Type finds a declaration by a Name, or by the first Name of its whole path, which no slot of the requirement takes.
        private bool Finds(BindingSymbol symbol, string name)
        {
            var role = symbol.Kind == BindingSymbolKind.SemanticsParameter ? LookupRole.TypeSemantics : LookupRole.Qualifier;
            return ReferenceEquals(binding.ProbePath(name, conformance.Scope, conformance.Use, role, symbol.GenericArity)?.Declaration, symbol.Declaration);
        }

        private bool FindsPath(BindingSymbol symbol)
            => !symbol.IsGenericInput && DeclaringOwner(symbol) is { } owner ? this.FindsPath(owner) : !this.IsSlot(symbol.Name) && this.Finds(symbol, symbol.Name);

        private bool IsSlot(string name) => requirement is FunctionKoto function && function.IsGenericParameter(name);

        private bool IsOwn(BoundOrigin origin)
            => origin.Kind == OriginKind.Static || (origin.Kind == OriginKind.Intersection ? origin.Operands.All(this.IsOwn) : origin.Binder is { } binder && IsWithin(binder, requirement));

        // Whether the text of a Type's display says the same in the implementation, in the place of a part.
        private bool Writes(BoundType type, Koto part)
            => (type.Origin is null || this.Writes(type.Origin, part)) && type.OriginArguments.All(x => x is null || this.Writes(x, part)) &&
                type.Components.Take(type.Kind == BoundTypeKind.AssociatedProjection ? 1 : type.Components.Count).All(x => this.Writes(x, part)) &&
                (type.Kind is BoundTypeKind.Primitive or BoundTypeKind.AssociatedProjection || type.Symbol is not { } symbol || ReferenceEquals(symbol.Scope.Owner, requirement) ||
                    (symbol.Selected is null && (symbol.Pair is null || !this.IsSlot(symbol.Pair.Name)) && this.FindsPath(symbol)));

        // One of the requirement's signatures by the Name that says it, but where the part is the place that binds it; one that the Type sees, where no input around the part takes its Name.
        private bool Writes(BoundOrigin origin, Koto part)
            => origin.Kind == OriginKind.Static || (origin.Kind == OriginKind.Intersection ? origin.Operands.All(x => this.Writes(x, part))
                : this.IsOwn(origin) ? NameOf(origin) is not null &&
                    ((origin is { Kind: OriginKind.Input, InputIndex: >= 0 } ? InputType(origin.Binder!, origin.InputIndex) : origin.Occurrence) is not { } bound || (!IsWithin(bound, part) && !IsWithin(part, bound)))
                : binding.HiddenBy(origin.Name, part, conformance.Scope) is { At: var seen } && !IsWithin(seen, requirement) &&
                    (requirement is FunctionKoto ? InputNamed(requirement, origin.Name) < 0 : origin.Name is not ("self" or "value")));
    }
}
