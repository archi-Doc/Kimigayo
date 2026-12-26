// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly AssociatedOriginRows associatedOrigins;
    private readonly List<(Koto Use, BoundType Projection, ExecutableBody Body)> associatedApplications = new();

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

    private static bool AssociatedIdentityMatches(BoundType? pattern, BoundType type)
        => ReferenceEquals(pattern, type) ||
        (pattern is { Kind: BoundTypeKind.AssociatedProjection, OriginArguments.Count: > 0 } && type.Kind == BoundTypeKind.AssociatedProjection &&
         ReferenceEquals(pattern.Symbol, type.Symbol) && ReferenceEquals(pattern.Components[0], type.Components[0]) &&
         pattern.Components.Count == type.Components.Count && (pattern.Components.Count < 2 || ReferenceEquals(pattern.Components[1], type.Components[1])) &&
         pattern.OriginArguments.Count == type.OriginArguments.Count && UniversalAssociatedArguments(pattern));

    private static bool UniversalAssociatedArguments(BoundType type)
    {
        for (var i = 0; i < type.OriginArguments.Count; i++)
        {
            if (type.OriginArguments[i] is not { Kind: OriginKind.Parameter } origin || !ReferenceEquals(origin.Binder, type.Symbol!.Declaration) || origin.Slot != i)
            {
                return false;
            }
        }

        return true;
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

    // SPEC 8.5, 8.3: whether a fact states `type`: its own subject, or a universal family pattern that holds at every
    // application, including the Origins of `type`. `required` is the fact's Type at those Origins.
    private bool FactStates(BoundConstraint fact, BoundType type, out BoundType? required)
    {
        required = fact.RequiredType;
        if (ReferenceEquals(fact.Subject, type))
        {
            return true;
        }

        if (!AssociatedIdentityMatches(fact.Subject, type))
        {
            return false;
        }

        if (required is not null)
        {
            required = this.SubstituteStoredOrigins(required, type.Symbol!.Declaration, (BoundOrigin[])type.OriginArguments);
        }

        return true;
    }

    // SPEC 8.5.3: `fact`, whose subject is a family's pattern, at the application of that pattern to `arguments`.
    private BoundConstraint FactAt(BoundConstraint fact, ReadOnlySpan<BoundOrigin> arguments)
    {
        var pattern = fact.Subject!;
        var subject = this.types.Rebuild(pattern, (BoundType[])pattern.Components, pattern.Origin, arguments);
        _ = this.FactStates(fact, subject, out var required);
        return this.InternConstraint(new(fact.Kind, subject, required, fact.Contract is null ? null : this.AppliedAssociatedContract(fact, subject), fact.Mask));
    }

    // Whether `origin` is an Origin parameter of a family or a meet with one: it stands for every Origin and is none itself (SPEC 8.5.4).
    private bool NamesFamilyParameter(BoundOrigin origin)
        => origin.Kind == OriginKind.Intersection ? origin.Operands.Any(this.NamesFamilyParameter)
            : origin is { Kind: OriginKind.Parameter, Binder: { } binder } && this.AssociatedParameters(binder).Length != 0;

    // A universal family capability is applied at the same Origins as its subject projection.
    private BindingSymbol AppliedAssociatedContract(BoundConstraint fact, BoundType subject)
        => fact.Subject is { Kind: BoundTypeKind.AssociatedProjection, OriginArguments.Count: > 0 } pattern &&
            subject.Kind == BoundTypeKind.AssociatedProjection && subject.OriginArguments.Count != 0
            ? this.ContractAt(fact.Contract!, pattern.Symbol!.Declaration, (BoundOrigin[])subject.OriginArguments) : fact.Contract!;

    // A bound Contract reference with `origins` for the Origins that `binder` declares.
    private BindingSymbol ContractAt(BindingSymbol contract, Koto binder, ReadOnlySpan<BoundOrigin> origins)
        => IsBoundContractReference(contract) ? this.BoundContractReference(this.SubstituteStoredOrigins(contract.Type!, binder, origins)) : contract;

    private ReadOnlySpan<BoundOrigin> AssociatedParameters(Koto declaration)
        => this.associatedOrigins.TryGetValue(declaration, out var origins) && AssociatedHead(declaration) is OriginApplicationKoto ? origins : [];

    // SPEC 8.5.3: what a clause of a family says in the family's own Origin parameters, for those that the clause binds (`associate Fam.X(o) is
    // S<Self.(Fam).Z(o)>`): in its Type, in its Contract's arguments and in each operand.
    private BoundConstraint CanonicalAssociatedOrigins(BoundConstraint constraint, Koto binder, ReadOnlySpan<BoundOrigin> parameters)
    {
        var required = constraint.RequiredType is { } type ? this.SubstituteStoredOrigins(type, binder, parameters) : null;
        var contract = constraint.Contract is { } bound ? this.ContractAt(bound, binder, parameters) : null;
        var left = constraint.Left is { } a ? this.CanonicalAssociatedOrigins(a, binder, parameters) : null;
        var right = constraint.Right is { } b ? this.CanonicalAssociatedOrigins(b, binder, parameters) : null;
        return ReferenceEquals(required, constraint.RequiredType) && ReferenceEquals(contract, constraint.Contract) &&
            ReferenceEquals(left, constraint.Left) && ReferenceEquals(right, constraint.Right)
            ? constraint : this.InternConstraint(new(constraint.Kind, constraint.Subject, required, contract, constraint.Mask, left, right));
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
            var entries = application.OriginEntries.Items;
            if (!this.associatedOrigins.TryGetValue(node, out var parameters) || parameters.Length != entries.Length)
            {
                this.associatedOrigins[node] = parameters = new BoundOrigin[entries.Length];
            }

            for (var i = 0; i < parameters.Length; i++)
            {
                var syntax = entries[i].Value;
                if (IsRecovery(syntax, out _))
                {
                    // The parser refused the entry (ValidateAssociatedParameters): the parameter keeps the family's count, and its Name where
                    // it writes one, and the binder rests on the record.
                    this.Record(node, BindingRequirement.InvalidOrigin, [this.Cause(syntax)]);
                }

                if (syntax is not IdentifierNameKoto { IdentifierName: not ("_" or "static") } name)
                {
                    // No name resolves to the unnamed atom of a refused entry or of a specification's unused parameter `_`.
                    parameters[i] = this.OriginAtom(node, OriginKind.Parameter, i);
                    if (syntax is not ErrorKoto)
                    {
                        Complete(syntax, BoundType.Unit);
                        HirTables.WriteMeaning(syntax, parameters[i]);
                    }

                    continue;
                }

                var origin = parameters[i] = this.OriginAtom(node, OriginKind.Parameter, i, name.IdentifierName);
                for (var enclosing = scope.Parent; enclosing is not null; enclosing = enclosing.Parent)
                {
                    if (enclosing.Origins?.ContainsKey(name.IdentifierName) == true ||
                        (enclosing.Values.TryGetValue(name.IdentifierName, out var value) && value.Kind is BindingSymbolKind.Parameter or BindingSymbolKind.Local or BindingSymbolKind.Capture) ||
                        enclosing.DeclaredOrigins?.ContainsKey(name.IdentifierName) == true ||
                        this.originDeclarations.GetValueOrDefault(enclosing.Owner)?.DeclaredAt(name.IdentifierName) is not null)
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

        var entries = application.OriginEntries.Items;
        var count = entries.Length;
        var arguments = this.originScratch.Rent(count);
        try
        {
            Koto? failedArgument = null;
            for (var i = 0; i < count; i++)
            {
                if (this.BindOrigin(entries[i].Value, scope) is { } origin)
                {
                    arguments[i] = origin;
                }
                else
                {
                    failedArgument ??= entries[i].Value;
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
