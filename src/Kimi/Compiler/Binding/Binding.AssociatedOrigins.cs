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

    // SPEC 8.5.4: whether a name with Origin braces stands on the projection chain of a Constraint's subject, whose applications may stand for every Origin.
    private static bool OnSubject(Koto written)
    {
        var at = written;
        while (at.Parent is { } parent && ReferenceEquals(SubjectLink(parent), at))
        {
            at = parent;
        }

        return at.Parent is IsKoto { IsRuntimeTest: false, IsAssociatedConstraint: false } clause && ReferenceEquals(clause.Left, at);
    }

    // Whether the subject of `clause` has an entry of one of `kinds`: a declaration or `_` stands for every Origin (OnSubject).
    private static bool SubjectHas(IsKoto clause, OriginEntryKind kinds)
    {
        for (var link = clause.IsRuntimeTest ? null : clause.Left; link is not null; link = SubjectLink(link))
        {
            foreach (ref readonly var entry in EntriesOf(link))
            {
                if ((entry.Kind & kinds) != 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The next node of a written projection chain below `node`, or null at its root.
    private static Koto? SubjectLink(Koto node) => node switch
    {
        MemberAccessKoto path => path.Left,
        SyntaxFormKoto { Akind: KotoKind.RootName } root => root.Operands[0],
        _ => TypeKoto.TransparentInner(node),
    };

    // The depth of the parameters of `family`, which has `count`, that none of `named` stands at nor above.
    private static int FamilyDepth(ReadOnlySpan<BoundOrigin> named, Koto family, int count)
    {
        var depth = 0;
        foreach (var origin in named)
        {
            var at = origin.Kind == OriginKind.Intersection ? FamilyDepth((BoundOrigin[])origin.Operands, family, count)
                : origin.Kind == OriginKind.Parameter && ReferenceEquals(origin.Binder, family) ? (origin.Slot / count) + 1 : 0;
            depth = Math.Max(depth, at);
        }

        return depth;
    }

    // SPEC 8.5.3, 8.5.4: whether a projection's outermost link is its family at Origin parameters of the family alone, in order and at one depth of them
    // (ClauseOver), which its subject and its Contract's arguments name none of: what states it holds at every Origin; what states one that names them does
    // at those given there.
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
                if (type.Components[part].CarriesOrigin && Array.IndexOf(this.SummaryOf(type.Components[part]).Nodes, origin) >= 0)
                {
                    return false;
                }
            }
        }

        return true;
    }

    // Whether `type` is a family's pattern, a chain of projections with such a link: a fact of it holds at every application of it (FactAt).
    private bool IsFamilyPattern(BoundType? type)
    {
        while (type is { Kind: BoundTypeKind.AssociatedProjection, CarriesOrigin: true } && !this.IsFamily(type))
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
        if (type.Kind != BoundTypeKind.SemanticsAdaptation && TryPairLayer(type, out _, out var target) && PairBinder.Qualifies(this.LayerAdmitted(type)))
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

    // SPEC 8.5.3, 8.3.2, the one match of a fact with a Type: `fact` as it states `type`, or null where it does not. It states its own subject, a
    // negation its atom's, and one of a family's pattern each application of the pattern, where it is read whole at the Origins there; in a look-up each Type
    // of the application's class (SPEC 8.2.3; SameClass), such as one whose Contract argument an identity gives another name.
    private BoundConstraint? FactAt(BoundConstraint fact, BoundType type)
    {
        var pattern = fact.Kind == ConstraintKind.Not ? fact.Left!.Subject : fact.Subject;
        if (ReferenceEquals(pattern, type) || !this.IsFamilyPattern(pattern))
        {
            return ReferenceEquals(pattern, type) ? fact : null;
        }

        var start = this.familyParameters.Count;
        var application = this.ApplicationOf(pattern!, type);
        var stated = application is null ? null : this.ConstraintAt(fact, type.Symbol!.Declaration, [], this.FamilyImages(start));
        this.LeaveFamily(start);
        return application is not null && this.SameClass(application, type) ? stated : null;
    }

    // `pattern` at the Origins that stand in `type`, null where a family link of it has none there: the parameters of the pattern's family links and the
    // Origins there are appended to familyParameters and familyOrigins, which the caller leaves (LeaveFamily). Whether it is `type` the classes say.
    private BoundType? ApplicationOf(BoundType pattern, BoundType type)
    {
        var start = this.familyParameters.Count;
        var (link, at) = (pattern, type);
        for (; link.Kind == BoundTypeKind.AssociatedProjection && at.Kind == BoundTypeKind.AssociatedProjection && ReferenceEquals(link.Symbol, at.Symbol); (link, at) = (link.Components[0], at.Components[0]))
        {
            if (this.IsFamily(link) && link.OriginArguments.Count == at.OriginArguments.Count)
            {
                this.familyParameters.AddRange((BoundOrigin[])link.OriginArguments);
                this.familyOrigins.AddRange((BoundOrigin[])at.OriginArguments);
            }
        }

        return !this.IsFamilyPattern(link) ? this.SubstituteStoredOrigins(pattern, pattern.Symbol!.Declaration, [], this.FamilyImages(start)) : null;
    }

    private PerCallImages FamilyImages(int start)
        => new([], null, null, CollectionsMarshal.AsSpan(this.familyParameters)[start..], CollectionsMarshal.AsSpan(this.familyOrigins)[start..]);

    private void LeaveFamily(int start)
    {
        this.familyParameters.RemoveRange(start, this.familyParameters.Count - start);
        this.familyOrigins.RemoveRange(start, this.familyOrigins.Count - start);
    }

    // What a fact or a class says beside a family, at the family's application `type`: `type`'s Origins for the parameters that `family` stands at.
    private BoundType AtApplication(BoundType stated, BoundType family, BoundType type)
        => this.SubstituteStoredOrigins(stated, type.Symbol!.Declaration, [], new PerCallImages([], null, null, (BoundOrigin[])family.OriginArguments, (BoundOrigin[])type.OriginArguments));

    // SPEC 8.5.3, 8.3.2: a Contract's clause as the premise `self is C` supplies it. Where `self` names Origin parameters of a family that the clause
    // states, they are given Origins there, or a link's of the pattern that `self` is: the clause holds at every Origin beside them, so its family stands at
    // the next depth of its parameters.
    private BoundConstraint ClauseOver(BoundConstraint clause, BoundType self) => self.CarriesOrigin ? this.ClauseOver(clause, this.SummaryOf(self).Nodes) : clause;

    // SPEC 8.5.4: so does a declaration's clause for every Origin, as `substitution` gives its slots Types and Origins that may name these parameters.
    private BoundConstraint ClauseOver(BoundConstraint clause, in CallSubstitution substitution)
    {
        foreach (var type in substitution.Types)
        {
            clause = type is null ? clause : this.ClauseOver(clause, type);
        }

        clause = substitution.Declaring is { } declaring ? this.ClauseOver(clause, declaring) : clause;
        clause = substitution.Self is { } self ? this.ClauseOver(clause, self) : clause;
        return this.ClauseOver(clause, substitution.Origins);
    }

    private BoundConstraint ClauseOver(BoundConstraint clause, ReadOnlySpan<BoundOrigin> named)
    {
        var (start, forming) = (this.familyParameters.Count, this.formingBody);
        this.formingBody = default; // a declaration's parameters, whichever body asks for them first
        Shift(clause, named);
        this.formingBody = forming;
        var fresh = this.familyParameters.Count == start ? clause : this.ConstraintAt(clause, this.familyParameters[start].Binder!, [], this.FamilyImages(start));
        this.LeaveFamily(start);
        return fresh;

        void Shift(BoundConstraint? part, ReadOnlySpan<BoundOrigin> named)
        {
            for (var link = part?.Subject; link is { Kind: BoundTypeKind.AssociatedProjection }; link = link.Components[0])
            {
                if (!this.IsFamily(link))
                {
                    continue;
                }

                var (family, count) = (link.Symbol!.Declaration, link.OriginArguments.Count);
                var depth = FamilyDepth(named, family, count);
                for (var i = 0; depth != 0 && i < count; i++)
                {
                    var origin = link.OriginArguments[i];
                    this.familyParameters.Add(origin);
                    this.familyOrigins.Add(this.OriginAtom(family, OriginKind.Parameter, origin.Slot + (depth * count), origin.Name));
                }
            }

            if (part is not null)
            {
                Shift(part.Left, named);
                Shift(part.Right, named);
            }
        }
    }

    // Whether `origin` is an Origin parameter of a family or a meet with one: it stands for every Origin and is none itself (SPEC 8.5.4).
    private bool NamesFamilyParameter(BoundOrigin origin)
    {
        var named = origin is { Kind: OriginKind.Parameter, Binder: { } binder } && this.AssociatedParameters(binder).Length != 0;
        for (var i = 0; origin.Kind == OriginKind.Intersection && !named && i < origin.Operands.Count; i++)
        {
            named = this.NamesFamilyParameter(origin.Operands[i]); // By index: each call that is bound asks it (OverFamily), and a warm one allocates nothing.
        }

        return named;
    }

    // SPEC 8.5.4, 15.6.1 (PLAN G4435): whether a relation that a Type of a declaration's clause needs is over an Origin of a family: one of a clause for every Origin. That
    // such a clause holds says that its Types are formed at these Origins, so no definition assumes the relation and no use owes it beside the clause. Each reader of what
    // the Types of a clause need asks it: one that assumed it would relate two given Origins through one that the family need not admit (`k outlives x`, `x outlives static`).
    private bool OverFamily(BoundOrigin longer, BoundOrigin shorter) => this.NamesFamilyParameter(longer) || this.NamesFamilyParameter(shorter);

    private ReadOnlySpan<BoundOrigin> AssociatedParameters(Koto declaration)
        => this.associatedOrigins.TryGetValue(declaration, out var origins) && AssociatedHead(declaration) is OriginApplicationKoto ? origins : [];

    // A constraint with Origins substituted in each of its Types, its Contract's arguments and each operand (SubstituteStoredOrigins). SPEC 8.5.3: a fact
    // of a family at an application (FactAt), a supplied clause at the next depth of its parameters (ClauseOver), and what a clause of a family says in the
    // family's parameters, for those that the clause binds (`associate Fam.X{origin o} is S<Self.(Fam).Z{o}>`).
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
    // writes it, as is one with entries for every Origin beside a given one. The name rests on the first failure, or on the record of a refused list, a
    // group's by the parser included; so does the writer, since the projection's own use is judged at the name later and may record there what the
    // application's reader caused. A name without a list has no parameters (UnappliedFamily). On a Constraint's subject an application for every Origin stands
    // at the family's own parameters (OpenParameter), as what a refining Contract states of it does, and its formation is known, not owed.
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

        var open = Array.Exists(entries, static x => x.Kind != OriginEntryKind.Reference) && OnSubject(writer);
        var fits = this.AssociatedParameters(projection.Symbol!.Declaration).Length == entries.Length;
        var arguments = this.originScratch.Rent(entries.Length);
        try
        {
            Koto? failed = null;
            for (var i = 0; i < entries.Length; i++)
            {
                var given = entries[i].Kind == OriginEntryKind.Reference;
                fits &= entries[i].Slot is null && !(open && given);
                if ((open && !given ? this.OpenParameter(entries[i], i, projection, scope) : this.WrittenOrigin(entries[i], scope)) is { } origin)
                {
                    arguments[i] = origin;
                }
                else
                {
                    failed ??= entries[i].Value;
                }
            }

            if (!fits)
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

        if (open)
        {
            return projection;
        }

        this.associatedApplications.Add((writer, projection, this.formingBody));

        // A short name stands in a Contract, which has no body.
        if (this.formingBody.IsBody && name is MemberAccessKoto member)
        {
            this.FormAtSite(projection, member.Right, static (binding, applied, site) => binding.FormApplicationRows(applied, site));
        }

        return projection;
    }

    // SPEC 8.5.4: what the entry at `at` of an application for every Origin is: the family's parameter there, at a depth of them that the subject below names
    // none at (ClauseOver), which the name that it declares means, a refused one too (PrepareAssociatedOrigins). Null where the family has none there.
    private BoundOrigin? OpenParameter(in OriginEntry entry, int at, BoundType projection, BindingScope scope)
    {
        var family = projection.Symbol!.Declaration;
        var parameters = this.AssociatedParameters(family);
        if (at >= parameters.Length)
        {
            return null;
        }

        var (count, forming) = (parameters.Length, this.formingBody);
        this.formingBody = default; // As ClauseOver.
        var parameter = this.OriginAtom(family, OriginKind.Parameter, at + (FamilyDepth(this.SummaryOf(projection).Nodes, family, count) * count), parameters[at].Name);
        this.formingBody = forming;
        Complete(entry.Value, BoundType.Unit);
        HirTables.WriteMeaning(entry.Value, parameter);
        if (entry.Kind == OriginEntryKind.Declaration)
        {
            this.WrittenOrigin(entry, scope); // Its name may hide none (BeginOriginDeclaration).
        }

        return parameter;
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
        var context = this.TypeContext(OutsideRoot(application) ?? application);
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
