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

    // The Origins that a Type node writes itself, on a layer or a Type name.
    private static ReadOnlySpan<OriginEntry> EntriesOf(Koto node) => node is TypeSemanticsKoto { OriginEntries.Items: var entries } ? entries : [];

    // SPEC 8.5.4, 15.3.1: the list of Origins written for the Type name `name`, or null, and the node that writes it: the name itself or the
    // nearest braces around it. The braces are those of a name or of a transparent wrapper, never those of a layer, `owner{a}/..` included, and what
    // stands around a root form belongs to that form: any other parent ends the search.
    private static OriginEntries? ListOf(Koto name, out Koto writer)
    {
        for (writer = name; ; writer = writer.Parent!)
        {
            if (writer is TypeSemanticsKoto { HasOrigin: true } written && (written.Type is null || written.IsTransparentWrapper))
            {
                return written.OriginEntries;
            }

            if (writer.Parent is not (ParenthesizedTypeKoto or TypeSemanticsKoto { IsTransparentWrapper: true } or SyntaxFormKoto { Akind: KotoKind.RootName }))
            {
                return null;
            }
        }
    }

    private bool AssociatedIdentityMatches(BoundType? pattern, BoundType type)
        => ReferenceEquals(pattern, type) ||
        (pattern is { Kind: BoundTypeKind.AssociatedProjection, OriginArguments.Count: > 0 } && type.Kind == BoundTypeKind.AssociatedProjection &&
         ReferenceEquals(pattern.Symbol, type.Symbol) && ReferenceEquals(pattern.Components[0], type.Components[0]) &&
         pattern.Components.Count == type.Components.Count && (pattern.Components.Count < 2 || ReferenceEquals(pattern.Components[1], type.Components[1])) &&
         pattern.OriginArguments.Count == type.OriginArguments.Count && this.IsFamily(pattern));

    // SPEC 8.5.3, 8.5.4: whether a projection is its family's pattern: at Origin parameters of the family alone, in order and at one depth of them (ClauseOver),
    // which its subject and its Contract's arguments name none of. What states it holds at every Origin; what states one that names them does at those given there.
    private bool IsFamily(BoundType type)
    {
        if (type is not { Kind: BoundTypeKind.AssociatedProjection, OriginArguments: { Count: > 0 } arguments } || arguments[0].Slot % arguments.Count != 0)
        {
            return false;
        }

        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] is not { Kind: OriginKind.Parameter } origin || !ReferenceEquals(origin.Binder, type.Symbol!.Declaration) || origin.Slot != arguments[0].Slot + i)
            {
                return false;
            }

            for (var part = 0; part < type.Components.Count; part++)
            {
                if (Array.IndexOf(this.SummaryOf(type.Components[part]).Nodes, origin) >= 0)
                {
                    return false;
                }
            }
        }

        return true;
    }

    // SPEC 8.5.3, 8.3.2: a Contract's clause as the premise `self is C` supplies it. Where `self` names Origin parameters of the family that the clause
    // states, they are given Origins there: the clause holds at every Origin beside them, so its family stands at the next depth of its parameters.
    private BoundConstraint ClauseOver(BoundConstraint clause, BoundType self)
    {
        if (!self.CarriesAnyOrigin)
        {
            return clause;
        }

        if (clause.Left is { } left)
        {
            return this.InternConstraint(new(clause.Kind, left: this.ClauseOver(left, self), right: clause.Right is { } right ? this.ClauseOver(right, self) : null));
        }

        if (clause.Subject is not { } subject || !this.IsFamily(subject))
        {
            return clause;
        }

        var (family, first) = (subject.Symbol!.Declaration, 0);
        foreach (var origin in this.SummaryOf(self).Nodes)
        {
            first = origin.Kind == OriginKind.Parameter && ReferenceEquals(origin.Binder, family) ? Math.Max(first, origin.Slot + 1) : first;
        }

        if (first == 0)
        {
            return clause;
        }

        var (parameters, forming) = (this.AssociatedParameters(family).ToArray(), this.formingBody);
        first = (first + parameters.Length - 1) / parameters.Length * parameters.Length;
        this.formingBody = default; // a declaration's parameters, whichever body asks for them first
        for (var i = 0; i < parameters.Length; i++)
        {
            parameters[i] = this.OriginAtom(family, OriginKind.Parameter, first + i, parameters[i].Name);
        }

        this.formingBody = forming;
        return this.ConstraintAt(clause, this.types.Rebuild(subject, (BoundType[])subject.Components, subject.Origin, parameters));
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
            // A forwarded family, `I.(C).Item{a}`, applies the specification's own parameters to another family; its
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

        if (!this.AssociatedIdentityMatches(fact.Subject, type))
        {
            return false;
        }

        if (required is not null)
        {
            required = this.AtApplication(required, fact.Subject!, type);
        }

        return true;
    }

    // SPEC 8.5.3: `fact`, whose subject is a family's pattern, at the application of that pattern to `arguments`.
    private BoundConstraint FactAt(BoundConstraint fact, ReadOnlySpan<BoundOrigin> arguments)
        => this.ConstraintAt(fact, this.types.Rebuild(fact.Subject!, (BoundType[])fact.Subject!.Components, fact.Subject.Origin, arguments));

    // SPEC 8.5.3: a fact of a family (IsFamily) as it states `application`, one of the family's applications.
    private BoundConstraint ConstraintAt(BoundConstraint fact, BoundType application)
        => this.InternConstraint(new(fact.Kind, application, fact.RequiredType is { } required ? this.AtApplication(required, fact.Subject!, application) : null, fact.Contract is null ? null : this.AppliedAssociatedContract(fact, application), fact.Mask));

    // What a fact or a class says beside a family, at the family's application `type`: `type`'s Origins for the parameters that `family` stands at.
    private BoundType AtApplication(BoundType stated, BoundType family, BoundType type)
        => this.SubstituteStoredOrigins(stated, type.Symbol!.Declaration, [], new PerCallImages([], null, null, (BoundOrigin[])family.OriginArguments, (BoundOrigin[])type.OriginArguments));

    // Whether `origin` is an Origin parameter of a family or a meet with one: it stands for every Origin and is none itself (SPEC 8.5.4).
    private bool NamesFamilyParameter(BoundOrigin origin)
        => origin.Kind == OriginKind.Intersection ? origin.Operands.Any(this.NamesFamilyParameter)
            : origin is { Kind: OriginKind.Parameter, Binder: { } binder } && this.AssociatedParameters(binder).Length != 0;

    // A universal family capability is applied at the same Origins as its subject projection.
    private BindingSymbol AppliedAssociatedContract(BoundConstraint fact, BoundType subject)
        => fact is { Subject: { Kind: BoundTypeKind.AssociatedProjection, OriginArguments.Count: > 0 } pattern, Contract: { } contract } && IsBoundContractReference(contract) &&
            subject.Kind == BoundTypeKind.AssociatedProjection && subject.OriginArguments.Count != 0
            ? this.BoundContractReference(this.AtApplication(contract.Type!, pattern, subject)) : fact.Contract!;

    // A bound Contract reference with `origins` for the Origins that `binder` declares.
    private BindingSymbol ContractAt(BindingSymbol contract, Koto binder, ReadOnlySpan<BoundOrigin> origins)
        => IsBoundContractReference(contract) ? this.BoundContractReference(this.SubstituteStoredOrigins(contract.Type!, binder, origins)) : contract;

    private ReadOnlySpan<BoundOrigin> AssociatedParameters(Koto declaration)
        => this.associatedOrigins.TryGetValue(declaration, out var origins) && AssociatedHead(declaration) is OriginApplicationKoto ? origins : [];

    // SPEC 8.5.3: what a clause of a family says in the family's own Origin parameters, for those that the clause binds (`associate
    // Fam.X{origin o} is S<Self.(Fam).Z{o}>`): in its Type, in its Contract's arguments and in each operand.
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
                    // The parser refused the entry (ParseAssociatedParameters): the parameter keeps the family's count, and its Name where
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

                // SPEC 15.3.4: a name that repeats or hides one is an Error at the name. The parameter stands, so no use of it adds a record.
                var origin = parameters[i] = this.OriginAtom(node, OriginKind.Parameter, i, name.IdentifierName);
                var first = 0;
                while (entries[first].Value is not IdentifierNameKoto { IdentifierName: var other } || other != name.IdentifierName)
                {
                    first++;
                }

                var hidden = first == i ? this.HiddenBy(name.IdentifierName, node, scope) : (entries[first].Value, null, 1);
                (scope.Origins ??= new(StringComparer.Ordinal)).TryAdd(name.IdentifierName, origin);
                Complete(syntax, BoundType.Unit);
                HirTables.WriteMeaning(syntax, origin);
                if (hidden is { } known)
                {
                    this.RecordReusedName(name, known);
                }
            }
        }
    }

    // SPEC 8.5.4: `projection`, which `name` names, with the Origins of the list written for it (ListOf) applied by position: the one owner of an
    // application, whatever it stands in, so every reader above the name sees an ordinary complete Type. Each entry is bound, its failure its own
    // (SPEC 23.1.2); a list that does not fit the family's parameters, as many entries and none by a slot's name, is one record at the node that
    // writes it. The name rests on the first failure, or on the record of a refused list, a group's by the parser included; so does the writer, since
    // the projection's own use is judged at the name later and may record there what the application's reader caused. A name without a list has no
    // parameters (UnappliedFamily).
    private BoundType? ApplyFamily(Koto name, BoundType projection, BindingScope scope)
    {
        if (ListOf(name, out var writer) is not { Items: var entries })
        {
            return projection;
        }

        if (this.RefusedOrigins((TypeSemanticsKoto)writer))
        {
            this.AddPrerequisite(name, writer);
            return null;
        }

        var arguments = this.originScratch.Rent(entries.Length);
        try
        {
            Koto? failed = null;
            for (var i = 0; i < entries.Length; i++)
            {
                if (this.WrittenOrigin(entries[i], scope) is { } origin)
                {
                    arguments[i] = origin;
                }
                else
                {
                    failed ??= entries[i].Value;
                }
            }

            if (this.AssociatedParameters(projection.Symbol!.Declaration).Length != entries.Length || Array.Exists(entries, static x => x.Slot is not null))
            {
                this.Record(writer, BindingRequirement.InvalidOrigin, []);
                failed = writer;
            }

            if (failed is not null)
            {
                this.AddPrerequisite(writer, failed);
                this.AddPrerequisite(name, failed);
                return null;
            }

            projection = this.WithOrigins(projection, null, arguments.AsSpan(0, entries.Length));
        }
        finally
        {
            this.originScratch.Return(arguments, clearArray: true);
        }

        this.associatedApplications.Add((writer, projection, this.formingBody));

        // A short name stands in a Contract, which has no body.
        if (this.formingBody.IsBody && name is MemberAccessKoto member)
        {
            this.FormAtSite(projection, member.Right, static (binding, applied, site) => binding.FormApplicationRows(applied, site));
        }

        return projection;
    }

    // SPEC 8.5.4, 15.3.3, 15.6.1 (DECISIONS R7-M318, PLAN G2002): an associated Type application in a body is a written occurrence that
    // forms its Type there (FormOwnClauses), though no part of its formation is written at it: what its family's clauses and its formation
    // (AppliedFormation) need of the body are rows at the application, a layer's by the layer's one formation (RetainLayerOutlives; one that
    // CompleteOrigins forms here too is the same obligation), and the proof at the pass's end leaves them (ValidateAssociatedApplications).
    // A signature's input, and a named function's result, is its premise and an obligation of each call, as a written Type there is.
    // `name` is the associated Type's own, on the right of its path, which holds `projection` as it is applied (FormAtSite).
    private void FormApplicationRows(BoundType projection, Koto name)
    {
        _ = ListOf(name.Parent!, out var application);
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
            var formed = this.CheckTypeOriginRelations(projection, use, body, default);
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
