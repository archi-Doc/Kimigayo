// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly AssociatedOriginRows associatedOrigins;
    private readonly List<(Koto Use, BoundType Projection, ExecutableBody Body)> associatedApplications = new();
    private readonly List<BoundOrigin> familyParameters = new(); // a match's parameters of a pattern's families (AppliesFamily), a stack of ranges
    private readonly List<BoundOrigin> familyOrigins = new(); // the Origin that stands for each

    // SPEC 8.5.1, 8.5.4: a Contract's associated Type declaration with Origin parameters, read from where the parser placed it
    // (Parser.ParseAssociatedTypeItem): one without a requirement is a member form, one with a requirement is among the Contract's
    // Constraints; a specification, a member, is none, whatever its head.
    private static bool IsAssociatedRequirement(Koto node)
        => AssociatedHead(node) is OriginApplicationKoto && node switch
        {
            SyntaxFormKoto { Parent: ContractKoto } => true,
            IsKoto { Parent: ContractKoto contract } clause => contract.ConstraintNodes.Contains(clause),
            _ => false,
        };

    private static Koto? AssociatedHead(Koto declaration)
    {
        var head = declaration switch
        {
            IsKoto { IsAssociatedConstraint: true } clause => clause.Left,
            SyntaxFormKoto { Akind: KotoKind.AssociatedType, Operands.Length: > 0 } syntax => syntax.Operands[0],
            _ => null,
        };
        return UnwrapTransparentType(head);
    }

    // SPEC 8.5.3: whether a projection's outermost link is its family at the family's own Origin parameters, in order and at one depth of them
    // (FreshFamilies): what states it holds at every Origin.
    private static bool IsFamilyLink(BoundType type)
    {
        if (type is not { Kind: BoundTypeKind.AssociatedProjection, OriginArguments: { Count: > 0 } arguments })
        {
            return false;
        }

        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] is not { Kind: OriginKind.Parameter } origin || !ReferenceEquals(origin.Binder, type.Symbol!.Declaration) || origin.Slot != arguments[0].Slot + i)
            {
                return false;
            }
        }

        return arguments[0].Slot % arguments.Count == 0;
    }

    // Whether `type` is a family's pattern, a chain of projections with such a link: a fact of it holds at every application of it (FactAt).
    private static bool IsFamilyPattern(BoundType? type)
    {
        while (type is { Kind: BoundTypeKind.AssociatedProjection, CarriesOrigin: true } && !IsFamilyLink(type))
        {
            type = type.Components[0];
        }

        return type is { Kind: BoundTypeKind.AssociatedProjection, CarriesOrigin: true };
    }

    private bool HasUnsupportedAssociatedIdentity(BoundConstraint constraint)
        => (constraint.RequiredType is { } type && !this.HasSupportedAssociatedFormation(type)) ||
        (constraint.Left is { } left && this.HasUnsupportedAssociatedIdentity(left)) ||
        (constraint.Right is { } right && this.HasUnsupportedAssociatedIdentity(right));

    // Borrow layers publish their formation premises, including complete Contract Type parameters.
    private bool HasSupportedAssociatedFormation(BoundType type)
    {
        if (!type.CarriesOrigin)
        {
            return true;
        }

        if (type.SafeReferent is { } referent)
        {
            return type.Origin is not null && (referent.Kind is BoundTypeKind.Parameter or BoundTypeKind.AssociatedProjection or BoundTypeKind.TargetProjection or BoundTypeKind.Primitive or BoundTypeKind.Semantics or BoundTypeKind.SemanticsApplication or BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Nominal or BoundTypeKind.Constructed or BoundTypeKind.Array or BoundTypeKind.Dictionary or BoundTypeKind.Slice) &&
                this.HasSupportedAssociatedFormation(referent);
        }

        // SPEC 8.1.2, 8.5: an original, annotated or applied pair layer whose binder admits only value or valueborrow Semantics is a
        // conditional borrow of its target, supported when its target is; object families and raw layers wait for their tracks.
        if (type.Kind != BoundTypeKind.SemanticsAdaptation && TryPairLayer(type, out var whole, out var target) && type.Symbol is { Scope: { } scope } &&
            this.AdmittedSemantics(whole, scope) is var admitted && admitted != SemanticsMask.None &&
            (admitted & ~(SemanticsMask.Owner | SemanticsMask.ValueBorrow)) == 0)
        {
            return this.HasSupportedAssociatedFormation(target);
        }

        if (type.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Array or BoundTypeKind.Dictionary or BoundTypeKind.Slice or BoundTypeKind.AssociatedProjection ||
            (type.Kind is BoundTypeKind.Nominal or BoundTypeKind.Constructed && type.Symbol?.Declaration is StructKoto or EnumKoto))
        {
            // A forwarded family, `I.(C).Item(a)`, applies the specification's own parameters to another family; its
            // formation conditions are that family's, checked at each application (SPEC 8.5).
            for (var i = 0; i < type.Components.Count; i++)
            {
                if (!this.HasSupportedAssociatedFormation(type.Components[i]))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    // SPEC 8.5.3, 8.3.2, the one match of a fact with a Type: `fact` as it states `type`, or null where it does not. It states its own subject,
    // and one of a family's pattern each application of that, where it is read whole at the Origins there.
    private BoundConstraint? FactAt(BoundConstraint fact, BoundType type)
    {
        var pattern = fact.Kind == ConstraintKind.Not ? fact.Left!.Subject : fact.Subject;
        if (ReferenceEquals(pattern, type) || !IsFamilyPattern(pattern))
        {
            return ReferenceEquals(pattern, type) ? fact : null;
        }

        var start = this.familyParameters.Count;
        var stated = this.AppliesFamily(pattern!, type) ? this.ConstraintAt(fact, type.Symbol!.Declaration, [], this.FamilyImages(start)) : null;
        this.LeaveFamily(start);
        return stated;
    }

    // Whether `type` is an application of `pattern`: the parameters of its family links and the Origins that stand there in `type` are
    // appended to familyParameters and familyOrigins, which the caller leaves (LeaveFamily).
    private bool AppliesFamily(BoundType pattern, BoundType type)
    {
        var start = this.familyParameters.Count;
        var (link, at) = (pattern, type);
        for (; link.Kind == BoundTypeKind.AssociatedProjection && at.Kind == BoundTypeKind.AssociatedProjection && ReferenceEquals(link.Symbol, at.Symbol); (link, at) = (link.Components[0], at.Components[0]))
        {
            if (IsFamilyLink(link) && link.OriginArguments.Count == at.OriginArguments.Count)
            {
                this.familyParameters.AddRange((BoundOrigin[])link.OriginArguments);
                this.familyOrigins.AddRange((BoundOrigin[])at.OriginArguments);
            }
        }

        return ReferenceEquals(link, at) && ReferenceEquals(this.SubstituteStoredOrigins(pattern, pattern.Symbol!.Declaration, [], this.FamilyImages(start)), type);
    }

    private PerCallImages FamilyImages(int start)
        => new([], null, null, CollectionsMarshal.AsSpan(this.familyParameters)[start..], CollectionsMarshal.AsSpan(this.familyOrigins)[start..]);

    private void LeaveFamily(int start)
    {
        this.familyParameters.RemoveRange(start, this.familyParameters.Count - start);
        this.familyOrigins.RemoveRange(start, this.familyOrigins.Count - start);
    }

    // SPEC 8.5.3, 8.3.2: a Contract's clause as the premise `self is C` supplies it: a family that both state at its own parameters stands in
    // the clause at the next depth of them, so that each link of what a chain of premises supplies has parameters of its own.
    private BoundConstraint FreshFamilies(BoundConstraint clause, BoundType self)
    {
        if (!IsFamilyPattern(self))
        {
            return clause;
        }

        var start = this.familyParameters.Count;
        Shift(clause);
        var fresh = this.familyParameters.Count == start ? clause : this.ConstraintAt(clause, self.Symbol!.Declaration, [], this.FamilyImages(start));
        this.LeaveFamily(start);
        return fresh;

        void Shift(BoundConstraint? part)
        {
            for (var link = part?.Subject; link is { Kind: BoundTypeKind.AssociatedProjection }; link = link.Components[0])
            {
                var shift = 0;
                for (var held = self; held.Kind == BoundTypeKind.AssociatedProjection; held = held.Components[0])
                {
                    shift = ReferenceEquals(held.Symbol, link.Symbol) && IsFamilyLink(held) ? Math.Max(shift, held.OriginArguments[0].Slot + held.OriginArguments.Count) : shift;
                }

                for (var i = 0; shift != 0 && IsFamilyLink(link) && i < link.OriginArguments.Count; i++)
                {
                    var origin = link.OriginArguments[i];
                    this.familyParameters.Add(origin);
                    this.familyOrigins.Add(this.OriginAtom(origin.Binder!, OriginKind.Parameter, origin.Slot + shift, origin.Name));
                }
            }

            if (part is not null)
            {
                Shift(part.Left);
                Shift(part.Right);
            }
        }
    }

    // Whether `origin` is an Origin parameter of a family or a meet with one: it stands for every Origin and is none itself (SPEC 8.5.4).
    private bool NamesFamilyParameter(BoundOrigin origin)
        => origin.Kind == OriginKind.Intersection ? origin.Operands.Any(this.NamesFamilyParameter)
            : origin is { Kind: OriginKind.Parameter, Binder: { } binder } && this.AssociatedParameters(binder).Length != 0;

    private ReadOnlySpan<BoundOrigin> AssociatedParameters(Koto declaration)
        => this.associatedOrigins.TryGetValue(declaration, out var origins) && AssociatedHead(declaration) is OriginApplicationKoto ? origins : [];

    // A constraint with Origins substituted in each of its Types, its Contract's arguments and each operand (SubstituteStoredOrigins). SPEC 8.5.3:
    // a fact of a family at an application (FactAt), a supplied clause at parameters of its own (FreshFamilies), and what a clause of a family
    // says in the family's parameters, for those that the clause binds (`associate Fam.X(o) is S<Self.(Fam).Z(o)>`).
    private BoundConstraint ConstraintAt(BoundConstraint constraint, Koto binder, ReadOnlySpan<BoundOrigin> arguments, PerCallImages images = default)
    {
        var subject = constraint.Subject is { } self ? this.SubstituteStoredOrigins(self, binder, arguments, images) : null;
        var required = constraint.RequiredType is { } type ? this.SubstituteStoredOrigins(type, binder, arguments, images) : null;
        var contract = constraint.Contract is { } bound && IsBoundContractReference(bound)
            ? this.BoundContractReference(this.SubstituteStoredOrigins(bound.Type!, binder, arguments, images)) : constraint.Contract;
        var left = constraint.Left is { } a ? this.ConstraintAt(a, binder, arguments, images) : null;
        var right = constraint.Right is { } b ? this.ConstraintAt(b, binder, arguments, images) : null;
        return ReferenceEquals(subject, constraint.Subject) && ReferenceEquals(required, constraint.RequiredType) && ReferenceEquals(contract, constraint.Contract) &&
            ReferenceEquals(left, constraint.Left) && ReferenceEquals(right, constraint.Right)
            ? constraint : this.InternConstraint(new(constraint.Kind, subject, required, contract, constraint.Mask, left, right));
    }

    private void PrepareAssociatedOrigins()
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            var node = this.nodes[n];
            if (AssociatedHead(node) is not OriginApplicationKoto application)
            {
                continue;
            }

            var scope = this.scopes[node];
            if (!this.associatedOrigins.TryGetValue(node, out var parameters) || parameters.Length != application.ArgumentNodes.Count)
            {
                this.associatedOrigins[node] = parameters = new BoundOrigin[application.ArgumentNodes.Count];
            }

            for (var i = 0; i < parameters.Length; i++)
            {
                var syntax = application.ArgumentNodes[i];
                if (syntax is not IdentifierNameKoto { IdentifierName: not ("_" or "static") } name)
                {
                    // The parser's recovery parameter keeps the family's count (ValidateAssociatedParameters); its unnamed atom keeps the
                    // family's Origin arguments complete, no name resolves to it, and the binder rests on the rejected parameter.
                    parameters[i] = this.OriginAtom(node, OriginKind.Parameter, i);
                    this.Record(node, BindingRequirement.InvalidOrigin, this.FailedInput(syntax) is { } input ? [input] : []);
                    continue;
                }

                var origin = parameters[i] = this.OriginAtom(node, OriginKind.Parameter, i, name.IdentifierName);
                for (var enclosing = scope.Parent; enclosing is not null; enclosing = enclosing.Parent)
                {
                    if (enclosing.Origins?.ContainsKey(name.IdentifierName) == true ||
                        (enclosing.Values.TryGetValue(name.IdentifierName, out var value) && value.Kind is BindingSymbolKind.Parameter or BindingSymbolKind.Local or BindingSymbolKind.Capture) ||
                        enclosing.OriginSets?.ContainsKey(name.IdentifierName) == true ||
                        this.originDeclarations.GetValueOrDefault(enclosing.Owner)?.Set(name.IdentifierName) is not null)
                    {
                        this.RecordNumbered(node, BindingRequirement.Duplicate, []);
                    }
                }

                scope.Origins ??= new(StringComparer.Ordinal);
                if (!scope.Origins.TryAdd(name.IdentifierName, origin))
                {
                    this.RecordNumbered(node, BindingRequirement.Duplicate, []);
                }

                Complete(syntax, BoundType.Unit);
                HirTables.WriteMeaning(syntax, origin);
            }
        }
    }

    // SPEC 23.1.2: an associated Type application binds every part, its target projection (in a frame of its own, so the target's
    // failed parts are its prerequisites) and each Origin argument. It reports its own failure (no associated family, an arity
    // mismatch) beside the arguments' records, and otherwise rests on its first failed part.
    private BoundType? BindAssociatedApplication(OriginApplicationKoto application, BindingScope scope)
    {
        var target = UnwrapTransparentType(application.Type)!;
        var frame = this.BeginSite(target);
        Koto? recorded = null;
        BoundType? projection;
        try
        {
            projection = target is MemberAccessKoto member ? this.FormAssociatedProjection(member, scope, out recorded, applyingOrigins: true) : this.BindTypeStructure(target, scope, this.TypeContext(application, scope), applyingOrigins: true);
        }
        finally
        {
            this.EndSite(frame);
        }

        var count = application.ArgumentNodes.Count;
        var arguments = this.originScratch.Rent(count);
        try
        {
            Koto? failedArgument = null;
            for (var i = 0; i < count; i++)
            {
                if (this.BindOrigin(application.ArgumentNodes[i], scope) is { } origin)
                {
                    arguments[i] = origin;
                }
                else
                {
                    failedArgument ??= application.ArgumentNodes[i];
                }
            }

            if (projection is null && (this.FailedRead(recorded) ?? this.FailedRead(target) ?? this.UntypedPart(target)) is { } untyped)
            {
                return this.CompleteDependent(application, untyped);
            }

            if (projection?.Kind != BoundTypeKind.AssociatedProjection || projection.Symbol is not { } associated ||
                this.AssociatedParameters(associated.Declaration).Length != count || count == 0)
            {
                return this.Record(application, BindingRequirement.InvalidAssociatedType, []);
            }

            if (failedArgument is not null)
            {
                return this.CompleteDependent(application, failedArgument);
            }

            projection = this.WithOrigins(projection, null, arguments.AsSpan(0, count));
            this.associatedApplications.Add((application, projection, this.formingBody));
            if (this.formingBody.IsBody)
            {
                this.FormAtSite(projection, target, static (binding, applied, site) => binding.FormApplicationRows(applied, site));
            }

            HirTables.WriteSymbol(target, associated);
            HirTables.WriteSymbol(application, associated);
            Complete(target, projection);
            return this.bindingConstraintTypes ? projection : this.ContractType(projection, scope);
        }
        finally
        {
            this.originScratch.Return(arguments, clearArray: true);
        }
    }

    // SPEC 8.5.4, 15.3.3, 15.6.1 (DECISIONS R7-M318, PLAN G2002): an associated Type application in a body is a written occurrence that
    // forms its Type there (FormOwnClauses), though no part of its formation is written at it: what its family's clauses and its formation
    // (AppliedFormation) need of the body are rows at the application, a layer's by the layer's one formation (RetainLayerOutlives; one that
    // CompleteOrigins forms here too is the same obligation), and the proof at the pass's end leaves them (ValidateAssociatedApplications).
    // A signature's input, and a named function's result, is its premise and an obligation of each call, as a written Type there is.
    // `target` is the application's projection, which holds `projection`, a transparent wrapper between the two or not (FormAtSite).
    private void FormApplicationRows(BoundType projection, Koto target)
    {
        var application = target.Parent!;
        while (application is not OriginApplicationKoto)
        {
            application = application.Parent!;
        }

        var scope = this.ConstraintScope(application);
        var context = this.TypeContext(application, scope);
        if (context.Position == TypePosition.Parameter || (context.Position == TypePosition.Result && AssumesResult(context.Owner)))
        {
            return;
        }

        this.FormOwnClauses(projection, application, stated: true);
        if (this.AppliedFormation(projection, scope) is { } formation)
        {
            Form(formation);
        }

        void Form(BoundType type)
        {
            this.FormOwnClauses(type, application, stated: true);
            this.RetainLayerOutlives(type, application, OriginDischarge.Judgment);
            for (var i = 0; type.Kind != BoundTypeKind.Function && i < type.Components.Count; i++)
            {
                Form(type.Components[i]);
            }
        }
    }

    // The formation Type that the family of `projection` fixes or names, for the application's Origins and its subject's Type.
    private BoundType? AppliedFormation(BoundType projection, BindingScope scope)
    {
        var declaration = projection.Symbol!.Declaration;
        if (AssociatedFormationType(declaration) is not { } formation)
        {
            return null;
        }

        formation = this.SubstituteStoredOrigins(formation, declaration, (BoundOrigin[])projection.OriginArguments);
        formation = this.StoredType(formation, projection.Components[1]) ?? formation;

        // A reference taken from the subject declaration's conformance names that declaration's slots; a subject without a
        // declaration (a fixed array, Tuple, primitive or Callable Core, SPEC 8.5.2) has no slots to map (PLAN G578).
        formation = (projection.Components[0].Symbol is null ? null : this.StoredType(formation, projection.Components[0])) ?? formation;
        return this.ContractType(formation, scope, projection.Components[0]);
    }

    private void ValidateAssociatedApplications()
    {
        foreach (var node in this.nodes)
        {
            if (AssociatedHead(node) is OriginApplicationKoto && !IsAssociatedRequirement(node) &&
                HirTables.Symbol(node) is { Kind: BindingSymbolKind.AssociatedType } associated && AssociatedFormationType(node) is { } definition)
            {
                definition = this.SubstituteStoredOrigins(definition, associated.Declaration, this.AssociatedParameters(node));
                var formed = this.CheckAssociatedFormation(definition, node, default);
                if (formed == OriginEntailment.Undecided)
                {
                    this.LimitRelation(node);
                }
                else if (formed == OriginEntailment.Unproven)
                {
                    this.Record(node, BindingRequirement.InvalidOrigin, []);
                    // Derived when the specified occurrence's own formation fails, at the Definition deadline (UnformedInput).
                }
            }
        }

        foreach (var (use, projection, body) in this.associatedApplications)
        {
            var formed = this.CheckTypeOriginRelations(projection, use, body);
            if (formed != OriginEntailment.Unproven && this.AppliedFormation(projection, this.ConstraintScope(use)) is { } formation)
            {
                formed = Least(formed, this.CheckAssociatedFormation(formation, use, body));
            }

            if (formed == OriginEntailment.Undecided)
            {
                this.LimitRelation(use);
            }
            else if (formed == OriginEntailment.Unproven)
            {
                this.Record(use, BindingRequirement.InvalidOrigin, []);
            }
        }
    }

    /// <summary>The `associatedOrigins` family's one accessor (DECISIONS BU-220): an edit family, an associated Type declaration's Origin
    /// parameters kept in its module's NodeColumns at its SyntaxId, rewritten in place by each pass (PrepareAssociatedOrigins) and absent
    /// after an edit until its store's first write (the edit counter, Invalidate). Its members keep the names its readers use.</summary>
    private readonly struct AssociatedOriginRows(Binding binding)
    {
        internal BoundOrigin[] this[Koto declaration]
        {
            set => HirTables.Of(declaration).Families.AssociatedOrigins.Ref(declaration.SyntaxId, binding) = value;
        }

        internal bool TryGetValue(Koto declaration, [NotNullWhen(true)] out BoundOrigin[]? origins)
            => (origins = declaration.SyntaxOwner is { } table ? HirTables.In(table).Families.AssociatedOrigins.Get(declaration.SyntaxId, binding) : null) is not null;
    }
}
