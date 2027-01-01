// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly InferredConstructionTargetRows inferredConstructionTargets;

    // A container keeps its own slots first, followed by its parent's effective slots.
    // Slot symbols retain their original binder and ordinal; spelling is not identity.
    internal static int ContainerSlot(Koto binder, BindingSymbol parameter)
    {
        if (ReferenceEquals(parameter.Scope.Owner, binder))
        {
            return parameter.Slot;
        }

        if (binder is DeclarationContainerKoto && HirTables.Symbol(binder)?.Schema is { } schema)
        {
            for (var i = 0; i < schema.GenericSlots.Count; i++)
            {
                if (ReferenceEquals(schema.GenericSlots[i].Symbol, parameter) || ReferenceEquals(schema.GenericSlots[i].Semantics, parameter))
                {
                    return i;
                }
            }
        }

        return -1;
    }

    /// <summary>Gets the named alias that a use's own component selected.</summary>
    /// <param name="use">The use.</param>
    /// <returns>The alias, or null.</returns>
    internal AliasKoto? NamedAliasOf(Koto use) => this.ImportedContainer(use).Declaration is { Name: not null } alias ? alias : null;

    // SPEC 12.5.2: the member is the called function of its invocation, possibly with explicit Type arguments and inside
    // parentheses, as in (Holder.twice)(n@ref).
    private static bool IsCallee(MemberAccessKoto member)
    {
        Koto callee = member;
        while ((callee.Parent is ParenthesizedKoto grouped && ReferenceEquals(grouped.Operand, callee)) ||
            (callee.Parent is GenericsKoto generic && ReferenceEquals(generic.Identifier, callee)))
        {
            callee = callee.Parent;
        }

        return callee.Parent is InvocationKoto call && ReferenceEquals(call.Method, callee);
    }

    // The written part of an expression qualifier that failed although its Type completed: the qualifier itself or a name that
    // its braces stand on (SPEC 15.3.1).
    private static Koto? FailedQualifierPart(Koto qualifier)
    {
        for (Koto? node = qualifier; node is not null; node = (node as TypeSemanticsKoto)?.Type)
        {
            if (HirTables.State(node) == BindingState.Invalid)
            {
                return node;
            }
        }

        return null;
    }

    // A container's slot at an occurrence (OccurrenceOrigins: a Slice keeps its one slot as the Type's own Origin, Binding.TypeOrigins).
    private static BoundOrigin? QualifierSlot(BoundType qualified, int slot)
        => OccurrenceOrigins(qualified, [BoundOrigin.Static]) is var origins && slot < origins.Length ? origins[slot] : null;

    // Whether a Type has no Origin yet in a slot of its declaration, which its place completes.
    private static bool LeavesSlotOpen(BoundType type)
        => type.Symbol?.Schema is { Origins.Count: not 0 and var count } && (type.OriginArguments.Count != count || type.OriginArguments.Contains(null!));

    // The Origin slots of the Type that an alias stands in, those of the Types around it included.
    private static IReadOnlyList<OriginParameter> ScopeSlots(AliasKoto alias) => HirTables.Symbol(alias.Parent!)?.Schema?.Origins ?? [];

    private static BoundOrigin? InferenceAtom(BoundOrigin origin)
    {
        if (origin.Kind == OriginKind.Inference && !IsLocalRegion(origin))
        {
            return origin;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (InferenceAtom(origin.Operands[i]) is { } atom)
            {
                return atom;
            }
        }

        return null;
    }

    // A lookup publishes the qualifier it selected, or an application's head (BindConstructedType, a Contract application's). Its Resolved,
    // without a Type, stands only where no binder has decided the node: a qualifier or head its binder failed (BindContainerReference's
    // 9.7.3 ambiguity at the head), directly or by resting on a part, keeps that outcome when a failed Type is bound again (BindType
    // replaces the lookup's Resolved; AddProblem keeps a recorded failure), so its record is reported and a consumer rests on it (SPEC 23.1.2;
    // PLAN G481, G2588).
    private static void PublishQualifier(Koto qualifier, BindingSymbol symbol)
    {
        HirTables.WriteSymbol(qualifier, symbol);
        if (HirTables.State(qualifier) == BindingState.Unvisited)
        {
            HirTables.WriteState(qualifier, BindingState.Resolved);
        }
    }

    // SPEC 9.7, F.5: the path a container reference is written by: below transparent wrappers, a root name's operand and a Constructed
    // Type's head, the node whose qualifier (a MemberAccess's Left) gives the environment.
    private static Koto ContainerPath(Koto syntax)
    {
        var path = UnwrapTypeSyntax(syntax);
        if (path is SyntaxFormKoto { Akind: KotoKind.RootName, Operands.Length: 1 } root)
        {
            path = UnwrapTypeSyntax(root.Operands[0]);
        }

        return path is GenericsKoto generic ? UnwrapTypeSyntax(generic.Identifier) : path;
    }

    // SPEC 15.3.1 "Path segments": whether a segment of a path, or of the Contract that a projection on it names, writes Origins; those in a Type
    // argument are not the path's.
    private static bool HasBracedSegment(Koto path)
    {
        for (Koto? segment = path; segment is not null;)
        {
            var member = ContainerPath(UseNode(segment)) as MemberAccessKoto;
            if (BracedName(segment) is not null || (member?.Right is ParenthesizedTypeKoto contract && HasBracedSegment(contract)))
            {
                return true;
            }

            segment = member?.Left;
        }

        return false;
    }

    // Whether a part of a Type has an Origin that is left to inference and has no value yet (InferenceAtom), read from the Type's kept summary.
    private bool HoldsInferenceAtom(BoundType type) => Array.Exists(this.SummaryOf(type).Nodes, static origin => InferenceAtom(origin) is not null);

    // SPEC 15.4.4, 9.7.2: an Origin slot that a called member's expression qualifier omits is inferred from the call. Binding has
    // no inference variables in bodies yet, so such a call is one Unsupported at the qualifier, never a failed selection or a
    // missing Origin. A written part of the qualifier that failed explains the member instead (SPEC 23.1.2).
    private bool RejectedOriginQualifier(MemberAccessKoto member, BoundType qualified, BindingSymbol? called)
    {
        if (FailedQualifierPart(member.Left) is { } failed)
        {
            this.CompleteDependent(member, failed);
            return true;
        }

        if (called is null || qualified.Symbol?.Schema is not { } schema)
        {
            return false;
        }

        for (var i = 0; i < schema.Origins.Count; i++)
        {
            if (QualifierSlot(qualified, i) is { } origin && InferenceAtom(origin) is not null)
            {
                this.Record(member.Left, BindingRequirement.Unsupported, []);
                return true;
            }
        }

        return false;
    }

    // SPEC 15.3.4: a declared Origin repeats no name of its scope and hides no visible one. Its Name is the location and the binding that its
    // check hit is related, as its record names it (RecordReusedName): role 2, an Origin slot; role 1, any other declaration of the name; at its
    // part where the record has a Span fact.
    private void ReportReusedOrigin(IdentifierNameKoto declared, DiagnosticCollection? store, int index, in BindingProblem problem, ProblemFact named)
    {
        var name = declared.IdentifierName;
        const string note = "An Origin is declared once in its scope and hides no visible Origin, parameter or local (SPEC 15.3.4)";
        var at = this.compilation.SyntaxOf(named.Site);
        var label = named.Value == 2 ? "Origin slot" : "first declaration";
        if (this.FactOf(index, ProblemFactKind.Span) is { } part)
        {
            declared.ReportIn(store, problem.Requirement, problem.Code, note: note, evidence: [name], condition: problem.Condition, relatedSpans: [("declaration", at, LocatedPart(part), label)]);
        }
        else
        {
            declared.ReportIn(store, problem.Requirement, problem.Code, note: note, evidence: [name], condition: problem.Condition, related: [("declaration", at, label)]);
        }
    }

    // SPEC 9.7, 9.7.1, 10.8.1: a construction qualifier whose own Type-argument list is omitted: its environment from the path, its own
    // arguments those of `supplied`, else its own parameters, open, and the qualifier an inferred construction target, which the
    // construction completes with its solved Type. With no own parameters the path forms the whole Type but its Origin slots, which the
    // construction infers, and the qualifier is its formation site (FormedTypeRows, PLAN G1278; its Origin-slot conditions: G1418-B1).
    private BoundType? ConstructionTargetType(Koto syntax, BindingSymbol symbol, BindingScope scope, BoundType? supplied)
    {
        var own = ((DeclarationContainerKoto)symbol.Declaration).GenericParameterNodes.Count;
        var arguments = own == 0 ? default : ((BoundType[])(supplied ?? this.SelfType(symbol)).Components).AsSpan(0, own);
        var type = this.BindContainerReference(syntax, symbol, scope, this.TypeContext(syntax), arguments);
        if (type is not null && BracedName(syntax) is { } written)
        {
            type = this.FillSlots(type, written, syntax, scope); // SPEC 15.3.1: `Gen{r}.init(r)`; a slot that the list leaves is inferred.
        }

        if (type is not null && own == 0)
        {
            FormedTypeRows.Add(syntax, this.formingBody);
        }
        else if (type is not null && supplied is null)
        {
            this.inferredConstructionTargets.Add(syntax);
        }

        return type;
    }

    private BoundType? BindContainerReference(Koto syntax, BindingSymbol symbol, BindingScope scope, TypeBindingContext context, ReadOnlySpan<BoundType> own)
    {
        BoundType? environment = null;
        var alias = this.NamedAliasOf(syntax);
        if (alias is null && own.Length != ((DeclarationContainerKoto)symbol.Declaration).GenericParameterNodes.Count)
        {
            return this.RecordArity(syntax, symbol, ((DeclarationContainerKoto)symbol.Declaration).GenericParameterNodes.Count, own.Length);
        }

        if (this.ImportedContainer(syntax) is { Declaration: not null } import && (environment = this.ImportEnvironment(syntax, import, BindingRequirement.Ambiguous)) is null)
        {
            return null;
        }

        if (alias is null && ReferenceEquals(environment?.Symbol, symbol) && own.IsEmpty)
        {
            return environment;
        }

        if (!this.PathEnvironment(syntax, symbol, scope, context, ref environment))
        {
            return null;
        }

        if (alias is not null)
        {
            // SPEC 18.2.2: the alias's Type with the bindings of its path, normalized in the use's scope.
            return InBaseClause(syntax) && this.ProjectsThroughClause(syntax, scope) ? this.RecordPending(syntax, BindingRequirement.Cycle, []) : environment is null ? null : this.ContractType(environment, scope);
        }

        var parent = symbol.Declaration.Parent as DeclarationContainerKoto;
        var inherited = (parent is null ? null : HirTables.Symbol(parent))?.Schema;
        if (inherited is not { GenericSlots.Count: > 0 } and not { Origins.Count: > 0 })
        {
            return this.FormReference(symbol, own, default, default);
        }

        if (environment is null)
        {
            for (var current = scope; current is not null; current = current.Parent)
            {
                if (ReferenceEquals(current.Owner, parent))
                {
                    environment = this.SelfType(HirTables.Symbol(parent!)!);
                    break;
                }
            }
        }

        if (environment is null || environment.Components.Count != inherited.GenericSlots.Count)
        {
            return this.RecordArity(syntax, HirTables.Symbol(parent!)!, inherited.GenericSlots.Count, environment?.Components.Count ?? 0);
        }

        return this.FormReference(symbol, own, (BoundType[])environment.Components, (BoundOrigin[])environment.OriginArguments);
    }

    // SPEC 9.7.1: what a reference's written qualifier gives `symbol` (QualifierEnvironment); the given one stands where the reference writes none.
    // False where it fails, with its record.
    private bool PathEnvironment(Koto syntax, BindingSymbol symbol, BindingScope scope, TypeBindingContext context, ref BoundType? environment)
    {
        if (ContainerPath(syntax) is not MemberAccessKoto member)
        {
            return true;
        }

        var qualifier = this.TypeName(member.Left, scope);
        if (qualifier?.Declaration is DeclarationContainerKoto container && (!container.IsRoot || BracedName(member.Left) is not null))
        {
            // SPEC 9.7.2, 15.3.1, 15.4.2: a slot that the segment leaves open is completed here, at the path's position, where no slot of the component states it: one that
            // leads on by a base clause, or an alias's Type. In an expression the use completes it (PLAN G2771), but one that an alias's Type hides (LeavesToUse).
            var alias = this.NamedAliasOf(syntax);
            var completes = context.InExpression ? alias is not null && !this.LeavesToUse(alias) : alias is not null || !ReferenceEquals(container, symbol.Declaration.Parent);
            environment = this.BindContainerQualifier(member.Left, qualifier, scope, context with { SuppressOuter = !completes });
            if (environment is null)
            {
                this.CompleteDependent(syntax, member.Left); // SPEC 23.1.2 (rule W): the qualifier's formation record.
                return false;
            }

            // SPEC 9.2, 9.7: a nested Contract is meant alone in the Contract Reference role, which admits Contracts alone, and where its name has Type arguments, which an
            // associated Type does not take.
            if (IsCore(qualifier) && symbol.Kind is BindingSymbolKind.Type or BindingSymbolKind.Alias &&
                !(symbol.IsContract && (UseRow(UseNode(syntax)) == LookupRole.ContractReference || ContractApplication(syntax) is not null)) &&
                this.AlsoAssociated(environment, TypeSpelling(member.Right)!, member, scope))
            {
                this.RecordPending(member, BindingRequirement.Ambiguous, []); // SPEC 9.7.3: it resolves both ways (a flag).
                return false;
            }

            environment = this.QualifierEnvironment(environment, symbol, container, scope, syntax, UseRow(UseNode(syntax)), out var ended);
            if (ended is not null)
            {
                this.CompleteDependent(syntax, ended); // SPEC 23.1.2 (rule W): a layer's own clause gave no Type.
                return false;
            }
        }
        else if (qualifier?.Declaration is null or AliasKoto && HirTables.TypeOf(UseNode(member.Left)) is { Symbol: { } formed } projected)
        {
            // SPEC 9.6, 8.5.2 (PLAN G724 (b)): after a projection, and an alias of no container, the qualifier is its formed Type (BindAssociatedProjection).
            environment = this.QualifierEnvironment(projected, symbol, formed.Declaration, scope, syntax, LookupRole.Qualifier, out _);
        }

        return true;
    }

    // SPEC 9.7, 9.7.1: a container reference's Type from its own arguments and its environment's components and Origin arguments, the
    // one formation of it: the own arguments, then the environment's; the declaration's own Origin slots empty, then the environment's
    // Origins. Pure: it interns, and writes no node, record or table. With no environment it is the declaration's Type at `own`.
    private BoundType FormReference(BindingSymbol symbol, ReadOnlySpan<BoundType> own, ReadOnlySpan<BoundType> environment, ReadOnlySpan<BoundOrigin> environmentOrigins)
    {
        if (environment.IsEmpty && environmentOrigins.IsEmpty)
        {
            return this.types.Intern(own.IsEmpty ? BoundTypeKind.Nominal : BoundTypeKind.Constructed, symbol, SemanticsKind.Owner, own);
        }

        var declaration = (DeclarationContainerKoto)symbol.Declaration;
        var slots = declaration.OriginNames.Count + HirTables.Symbol((DeclarationContainerKoto)declaration.Parent!)!.Schema!.Origins.Count;
        var count = own.Length + environment.Length;
        var types = this.RentTypes(count);
        var origins = this.originScratch.Rent(slots);
        try
        {
            own.CopyTo(types);
            environment.CopyTo(types.AsSpan(own.Length));
            var originCount = environmentOrigins.IsEmpty ? 0 : slots;
            Array.Clear(origins, 0, originCount);
            environmentOrigins.CopyTo(origins.AsSpan(declaration.OriginNames.Count));
            return this.types.Intern(count == 0 ? BoundTypeKind.Nominal : BoundTypeKind.Constructed, symbol, SemanticsKind.Owner, types.AsSpan(0, count), originArguments: origins.AsSpan(0, originCount));
        }
        finally
        {
            this.typeScratch.Return(types, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }
    }

    // SPEC 6.1.3, 9.6, 9.7.1: what a path's qualifier, a Type of `container`, gives the component `symbol`: for a nested Container the Type that declares
    // it, the qualifier or a base layer's (substituted), of the member that the qualifier's lookup selects in `role`; for one that a named alias
    // gives (NamedAliasOf), the alias's own Type with that of the scope it stands in. None where the lookup selects another, with the base
    // clause at which it `ended` (EndingClause). The one map of a path to its environment, for a Type as bound (PathEnvironment) and as
    // written (WrittenEnvironment).
    private BoundType? QualifierEnvironment(BoundType qualifier, BindingSymbol symbol, Koto container, BindingScope scope, Koto use, LookupRole role, out Koto? ended)
    {
        ended = null;
        var alias = this.NamedAliasOf(use);
        var declared = alias is null ? symbol : HirTables.Symbol(alias)!;
        var environment = qualifier;
        if (!ReferenceEquals(container, declared.Declaration.Parent))
        {
            var selected = this.LookupMember(qualifier, declared.Name, scope, role);
            ended = EndingClause(selected);
            environment = ReferenceEquals(selected.Member, declared) ? selected.DeclaringType : null;
        }

        return alias is null || environment is null ? environment : this.AliasAt(alias, environment);
    }

    // SPEC 9.7.2, 18.2.2: an alias's Type at `environment`, that of the scope it stands in. A slot of it that is an open one there is open too, as in a component that the
    // scope declares (FormReference): the use completes it (temporary: PLAN G2771). A group's is kept, since no use completes it: a static is read through the group, and a
    // length needs none. Without an environment every slot of the scope is open.
    private BoundType? AliasAt(AliasKoto alias, BoundType? environment)
    {
        if (this.AliasType(alias) is not { } type || this.MemberType(type, environment) is not { } formed)
        {
            return null;
        }

        BoundOrigin[]? slots = null;
        var scope = ScopeSlots(alias);
        for (var i = 0; type.Symbol?.Declaration is not GroupKoto && i < scope.Count; i++)
        {
            if (Array.IndexOf((BoundOrigin[])type.OriginArguments, scope[i].Origin) is >= 0 and var at && (environment is null || QualifierSlot(environment, i) is null))
            {
                (slots ??= [.. formed.OriginArguments])[at] = null!;
            }
        }

        return slots is null ? formed : this.WithOrigins(formed, formed.Origin, slots);
    }

    // SPEC 9.7.2, 15.4.4: whether an expression leaves open what a path to `alias` does: the alias's Type names each slot of its scope as one of its own, once, or not at all, so
    // that the use completes it, or is a group. One that it names elsewhere, in a part of it or a second time, is hidden from the use (temporary: PLAN G2771).
    private bool LeavesToUse(AliasKoto alias)
        => this.AliasAt(alias, null) is not { } open || open.Symbol?.Declaration is GroupKoto || !ScopeSlots(alias).Any(x => this.MentionsOrigin(open, x.Origin));

    private BoundType? BindContainerQualifier(Koto syntax, BindingSymbol symbol, BindingScope scope, TypeBindingContext context)
    {
        if (HirTables.TypeOf(syntax) is { } known)
        {
            return known;
        }

        if (syntax is ParenthesizedTypeKoto grouped)
        {
            return this.PublishType(syntax, this.BindContainerQualifier(grouped.Type, symbol, scope, context));
        }

        if (symbol.Declaration is GroupKoto)
        {
            // SPEC 6.1, 9.7: a group has no own parameters, so written arguments meet the one arity check of written arguments.
            var result = UnwrapTypeSyntax(syntax) is GenericsKoto generic ? this.BindConstructedType(generic, symbol, scope, context) : this.BindContainerReference(syntax, symbol, scope, context, []);

            // The qualifier names its group, as BindType names a struct qualifier, so no consumer takes the group's Type as a value.
            HirTables.WriteSymbol(syntax, symbol);
            return result is null ? null : this.PublishType(syntax, this.CompleteOrigins(result, syntax as TypeSemanticsKoto, syntax, scope, context));
        }

        if (symbol.Declaration is ContractKoto)
        {
            // SPEC 8.4, 18.2.1: a Contract reference has no Type role either; the bound Contract reference is formed where every other is,
            // and the qualifier completes with it, as a group's does (a Contract without arguments forms no Type there).
            return this.BindContractReference(syntax, symbol, scope) is { } contract ? this.PublishType(syntax, contract.Type) : null;
        }

        return this.BindType(syntax, scope, context);
    }

    // The alias import that a container reference's own component took (PublishImport), or default (no Declaration).
    private AliasImport ImportedContainer(Koto syntax) => this.importedContainers.TryGetValue(ContainerPath(syntax), out var import) ? import : default;

    /// <summary>The `inferredConstructionTargets` family's one accessor (DECISIONS BU-220): a working-state family, the construction
    /// qualifiers that leave their own slots open (ConstructionTargetType), which the construction completes with its solved Type; a
    /// `bool` row in the qualifier's module's NodeColumns at its SyntaxId. A row of an earlier pass reads none, and the library's rows
    /// are released at its freeze (NodeColumns.Freeze). Its members keep the names its readers use.</summary>
    private readonly struct InferredConstructionTargetRows(Binding binding)
    {
        internal void Add(Koto syntax) => HirTables.Of(syntax).Families.InferredConstructionTargets.Ref(syntax.SyntaxId, binding) = true;

        internal bool Contains(Koto syntax) => syntax.SyntaxOwner is { } table && HirTables.In(table).Families.InferredConstructionTargets.Get(syntax.SyntaxId, binding);
    }
}
