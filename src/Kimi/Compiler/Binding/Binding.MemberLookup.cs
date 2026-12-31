// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly Dictionary<(BoundMemberPath? Parent, SourceRef Base, BoundType Type), BoundMemberPath> memberPaths = new();
    private readonly MemberSelectionRows memberSelections;
    private readonly Dictionary<BindingSymbol, byte> inheritanceStates = new(ReferenceEqualityComparer.Instance);
    private int memberWalks;
    private int unreadIdentityWork;

    /// <summary>Gets the layers LookupMember searched in the latest pass, read by the scaling tests.</summary>
    internal int MemberWalkWork => this.memberWalks;

    /// <summary>Gets the number of interned member paths, read by the scaling and removal tests.</summary>
    internal int MemberPathCount => this.memberPaths.Count;

    /// <summary>Gets the clauses UnreadIdentity read in the latest pass, read by the scaling tests.</summary>
    internal int UnreadIdentityWork => this.unreadIdentityWork;

    // SPEC 6.2.2: the base clause that gave a member lookup no further layer (Pending: LookupMember); null for a lookup that ended otherwise.
    private static Koto? EndingClause(in MemberSelection selection)
        => selection is { Pending: true, DeclaringType.Symbol.Declaration: StructKoto structure } ? structure.BaseClause : null;

    // SPEC 23.1.2: the inputs of a use whose lookup a base clause ended: that clause and those of its path, which give its layer's Type. Each
    // is judged after the bodies (ValidateBaseDeclarations), so the use names them whatever their state is now (Cause).
    private ReadOnlySpan<ProblemFact> EndingInputs(in MemberSelection selection)
    {
        if (EndingClause(selection) is not { } clause)
        {
            return [];
        }

        List<ProblemFact> inputs = [this.Cause(clause)];
        for (var path = selection.Path; path is not null; path = path.Parent)
        {
            inputs.Add(this.Cause(path.Declaration));
        }

        return CollectionsMarshal.AsSpan(inputs);
    }

    private void ValidateBaseDeclarations(BindingMode? mode = null)
    {
        this.inheritanceStates.Clear();
        // Bind all bases before checking retained projections, then propagate
        // invalid bases through the ordinary inheritance walk.
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is StructKoto { BaseClause: { } syntax } structure)
            {
                var scope = this.scopes[structure];
                var type = this.BindType(syntax, scope);
                if (mode is { } bindingMode && type is not null)
                {
                    this.RequireBaseClauseConstraints(syntax, UnwrapTransparentType(syntax)!, type, scope, bindingMode);
                }
            }
        }

        this.ValidateBaseProjections(mode);

        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is StructKoto structure)
            {
                this.ValidateBaseDeclaration(structure);
            }
        }
    }

    // The base clause's own check, Validity's for one struct (R7-D2 R-a): a Type its base clause names, the clause's own or a retained
    // projection's qualifier, has its constraints proven in the struct's scope (`scope`), recorded at the clause (`clause`, the struct's
    // BaseClause) in `mode`, resting on the written Type that states the same requirement (`part`), whose own judgment comes first: it reads
    // the struct's context, which this outcome fails. ValidateBaseDeclarations and ValidateBaseProjections call it in their walks' order;
    // the SPEC 9.5 base rule (ValidateBaseDeclaration) is not this check.
    private void RequireBaseClauseConstraints(Koto clause, Koto part, BoundType type, BindingScope scope, BindingMode mode)
    {
        this.JudgeOccurrence(clause, mode);
        this.RequireOutcome(clause, this.CheckTypeConstraints(type, scope, clause), mode, part);
    }

    // SPEC 6.2.2, 9.5, 23.1.2 (PLAN G1141, G1141-in B1): the base rule of a struct, by the walk's state of each declaration (1 in progress,
    // 2 available, 3 failed). The clause's own requirements (an open accessible struct whose access covers the heir) record at the clause
    // with no input, the base declaration it judged its Related fact, which the record shows (ReportProblem's role 0, "declaration"); a
    // clause whose binding formed no Type or failed rests on its own record and records nothing. The parent's base rule is read whatever
    // the clause's own requirements gave, since an inheritance cycle is a failure of its own: a parent in progress closes the cycle at this
    // clause (rule C: one record per cycle, no input, numbered beside the clause's own, at the clause that closes the walk in logical
    // declaration order); a failed parent is this clause's input (Cause), where the clause's own requirements held. A struct whose clause
    // failed keeps its own failure, which names the clause as its input (Cause), so it is derived; its other readers, such as a use judged
    // against it, read that failure (G1141-13). A clause whose recorded failure is a reached limit's record (ResourceFailed: an inherited
    // conformance path's AnalysisLimit at its use, the clause) fails no base rule: the base rule holds with the limited judgment pending
    // (SPEC 8.3.3 Finality), and a limit's record at a declaration is no failed context (8.3.3 Limits, 23.1.2; OE-200, as RefusedAt), so
    // the struct keeps its context and its heirs, and the clause keeps the limit's one record (O-639 (e) A4-2, DECISIONS R7-M275).
    private bool ValidateBaseDeclaration(StructKoto structure)
    {
        var symbol = HirTables.Symbol(structure)!;
        if (this.inheritanceStates.TryGetValue(symbol, out var state))
        {
            return state == 2;
        }

        this.inheritanceStates.Add(symbol, 1);
        var valid = true;
        var scope = this.scopes[structure];
        if (structure.BaseClause is { } syntax)
        {
            var type = this.BindType(syntax, scope);
            var parent = type is { Kind: BoundTypeKind.Nominal or BoundTypeKind.Constructed, Symbol.Declaration: StructKoto declaration } ? declaration : null;
            valid = type is not null && ((HirTables.State(syntax) != BindingState.Invalid && this.RecordedFailure(syntax) == BindingRequirement.None) || this.ResourceFailed(syntax));
            if (valid && (parent is null || (parent.Modifier & ModifierKind.Open) == 0 || !this.TypeAccessCovers(type!, symbol, symbol)))
            {
                this.Record(syntax, BindingRequirement.InvalidTypeFormation, parent is null ? [] : [new(ProblemFactKind.Related, this.FactSite(parent), 0)]);
                valid = false;
            }

            if (parent is not null && !this.ValidateBaseDeclaration(parent))
            {
                if (this.inheritanceStates[HirTables.Symbol(parent)!] == 1)
                {
                    this.RecordNumbered(syntax, BindingRequirement.InvalidTypeFormation, []);
                }
                else if (valid)
                {
                    this.Record(syntax, BindingRequirement.InvalidTypeFormation, this.FailedInput(parent) is { } input ? [input] : []);
                }

                valid = false;
            }

            if (!valid)
            {
                this.RecordNumbered(structure, BindingRequirement.InvalidTypeFormation, this.FailedInput(syntax) is { } input ? [input] : []);
            }
            else if (HirTables.State(structure) != BindingState.Invalid && !this.ValidateInheritedNames(structure, type!, scope))
            {
                valid = false;
            }
        }

        // An earlier rejection prevents use of the declaration; it does not fail a base rule.
        var available = valid && HirTables.State(structure) != BindingState.Invalid;
        this.inheritanceStates[symbol] = available ? (byte)2 : (byte)3;
        return available;
    }

    // SPEC 9.5 (PLAN G602): a projection T.(C).X in a struct's base clause is an unresolvable dependency cycle when T is the struct or
    // derives from it, with any Type arguments, since T's paths to C through the struct's base must agree with its others (8.6.2, 8.9.2).
    // Decided at the projection from its subject's declaration chain, which stops at the struct, so never from the clause's progress.
    private bool ProjectsThroughItsOwnClause(Koto projection, BoundType subject, BindingScope scope)
    {
        if (scope.Owner is not StructKoto { BaseClause: { } clause } structure || HirTables.Symbol(structure) is not { } own || !IsWithin(projection, clause) || subject.Symbol is not { } start)
        {
            return false;
        }

        if (ReferenceEquals(start, own))
        {
            return true;
        }

        foreach (var layer in new BaseChain(this, start))
        {
            if (ReferenceEquals(layer, own))
            {
                return true;
            }
        }

        return false;
    }

    private bool ValidateInheritedNames(StructKoto structure, BoundType baseType, BindingScope scope)
    {
        foreach (var entry in scope.Types)
        {
            var nested = entry.Value;
            while (nested.Next is { } earlier)
            {
                nested = earlier;
            }

            // Any inherited Type member reserves the name (Qualifier: every Type member but a pair binder, which no struct declares) against a
            // nested Container and an alias, whatever its arity. SPEC 9.7.1: the later is the nested one, related to the inherited declaration;
            // the struct fails with it, and its record rests on the member's (Cause; SPEC 23.1.2).
            if (this.LookupMember(baseType, entry.Key, scope, LookupRole.Qualifier).Member is { } inherited)
            {
                this.RecordNumbered(nested.Declaration, BindingRequirement.Duplicate, [new(ProblemFactKind.Related, this.FactSite(inherited.Declaration), 0)]);
                this.RecordNumbered(structure, BindingRequirement.Duplicate, this.FailedInput(nested.Declaration) is { } input ? [input] : []);
                return false;
            }
        }

        foreach (var entry in scope.Values)
        {
            var member = entry.Value;
            while (member is not null && member.Declaration is FunctionKoto { IsConstructor: true } or FunctionKoto { IsDestructor: true } or FunctionKoto { IsSpecialization: true })
            {
                member = member.Next;
            }

            if (member?.Kind is not (BindingSymbolKind.Function or BindingSymbolKind.Property))
            {
                continue;
            }

            // Names reserve the declaration layer regardless of signatures or conditions.
            // The original derived receiver supplies protected access, including Properties.
            // SPEC 6.2.2: the later is the member, related to the inherited one; the struct's record as above.
            if (this.LookupMember(baseType, entry.Key, scope, LookupRole.Value, this.SelfType(HirTables.Symbol(structure)!)).Member is { } inherited)
            {
                this.RecordNumbered(member.Declaration, BindingRequirement.Duplicate, [new(ProblemFactKind.Related, this.FactSite(inherited.Declaration), 0)]);
                this.RecordNumbered(structure, BindingRequirement.Duplicate, this.FailedInput(member.Declaration) is { } input ? [input] : []);
                return false;
            }
        }

        return true;
    }

    // SPEC 9.6: the member of a member access, selected and published. Where it selects none, `recorded` says where the failure is
    // recorded, which the miss reads (FailUnselected; DECISIONS R7-M231): the access itself, another node it rests on (the left, the
    // head's conflict, a projection, a failed clause, an emptied set), or none (null: the miss records).
    private BindingSymbol? Member(MemberAccessKoto member, BindingScope scope, out Koto? recorded, BoundType? expected = null)
    {
        recorded = null;
        if (member.Left is BaseReferenceKoto baseReference)
        {
            return this.BaseMember(member, baseReference, scope, out recorded);
        }

        if (member.Right.Akind == KotoKind.ConstructorReference)
        {
            return this.ConstructorMember(member, scope, out recorded);
        }

        if (member.Right is not IdentifierNameKoto right)
        {
            return null;
        }

        // SPEC 9.6: the left's reading is decided before either publishes (ReadLeft); its former then selects the member.
        var name = right.IdentifierName;
        switch (this.ReadLeft(member, name, scope, out var qualifierPath))
        {
            case LeftReading.Value:
                if (this.ValueSideMember(member, name, scope) is not { } valueSide)
                {
                    recorded = member; // The access rests on the emptied set's record (RestOnEmptiedSet).
                    return null;
                }

                return this.SelectMember(member, null, default, valueSide, scope, out recorded);
            case LeftReading.Unsupported:
                // A member-access left of both readings: its value is its own access's selection, which publishes as it selects, so the
                // value path is not evaluated first (BU-117's remainder, PLAN's row: until a member access's value Type is evaluated
                // before publication).
                this.Record(member.Left, BindingRequirement.Unsupported, []);
                this.CompleteDependent(member, member.Left);
                recorded = member;
                return null;
            case LeftReading.Ambiguous:
                this.RecordPending(member, BindingRequirement.Ambiguous, []); // ReadLeft keeps the reading, not both members.
                recorded = member;
                return null;
            case LeftReading.ValueFailure:
                recorded = qualifierPath.Recorded; // The head's conflict; its stop records nothing (the miss's QualificationRequired).
                return null;
        }

        // SPEC 9.7.2: an expression's group forms its Type, whose containers' clauses the member assumes; a slot that the path leaves unwritten is completed
        // first: valid, not read yet (temporary: PLAN G2771). The constant of a length needs no Origin, so its path asks none of it (BindLengthName).
        if (qualifierPath.Symbol is { Declaration: GroupKoto container } group && (!container.IsRoot || BracedName(member.Left) is not null))
        {
            recorded = member.Left;
            if (this.BindContainerQualifier(member.Left, group, scope, this.TypeContext(member.Left, scope) with { SuppressOuter = true }) is not { } formed)
            {
                return null;
            }

            if (formed.OriginArguments.Count != (group.Schema?.Origins.Count ?? 0) || formed.OriginArguments.Contains(null!))
            {
                this.Record(member.Left, BindingRequirement.Unsupported, []);
                return null;
            }

            this.FormWrittenClauses(formed, member.Left);
        }

        return this.TypePath(member, name, qualifierPath, scope, expected, out recorded);
    }

    // SPEC 9.6: the member of `member` by its Type path, selected and published: an expression's whose left has that reading (Member), and the one path
    // of a length's constant (SPEC 4.2, BindLengthName). `recorded` is Member's.
    private BindingSymbol? TypePath(MemberAccessKoto member, string name, in ResolvedPath qualifierPath, BindingScope scope, BoundType? expected, out Koto? recorded)
    {
        recorded = null;
        var qualifier = qualifierPath.Symbol;
        var aliased = qualifier?.Declaration is AliasKoto; // A named alias of a Type that no container is: its members are read as a projection's.
        var projectionRecorded = aliased ? member.Left : null;
        if ((aliased ? this.BindType(member.Left, scope) : qualifierPath.End == PathEnd.Projection && UseNode(member.Left) is MemberAccessKoto projection
            ? this.BindAssociatedProjection(projection, scope, this.TypeContext(projection, scope), out projectionRecorded) : null) is { } projected)
        {
            // SPEC 8.5.2, 9.6 (PLAN G724 (a)): a projection qualifier is a Type whose members are its normal form's and its Constraints'
            // requirements: the Type path over the formed projection; construction (`.init`) is ConstructorMember's. A member missing
            // through a projection that stays one rests on the projection's use (SPEC 23.1.2; as ConstructorMember, DECISIONS BU-184):
            // an unsatisfied conformance is that use's record, the miss's input whatever its state is now (FailUnselected).
            this.PublishLevels(member.Left, projected);
            var selected = this.SelectMember(member, null, this.QualifierSelection(member, null, name, scope, projected), default, scope, out recorded);
            if (selected is null && projected.Kind == BoundTypeKind.AssociatedProjection)
            {
                recorded ??= UseNode(member.Left);
            }

            return selected;
        }

        if (this.TypeSideMember(member, qualifier, name, scope, expected) is not { } typeSide)
        {
            recorded = member.Left; // The qualifier's formation failed at the left.
            return null;
        }

        var found = this.SelectMember(member, qualifier, typeSide, default, scope, out recorded);
        recorded = found is null ? projectionRecorded ?? recorded : null; // A projection left that formed nothing: the miss rests on its record.
        return found;
    }

    // SPEC 9.6: the Type path of `qualifier.name`: a requirement member of the qualifier's Type, a member of the Type or group the
    // qualifier forms, or a nested declaration. Null when the qualifier's formation failed (its record).
    private SideSelection? TypeSideMember(MemberAccessKoto member, BindingSymbol? qualifier, string name, BindingScope scope, BoundType? expected)
    {
        if (qualifier is null || !this.FormsOwnType(qualifier))
        {
            // SPEC 15.3.1: such a left forms no Type for its member; the lists on its path are read all the same.
            return qualifier is not null && HasBracedSegment(member.Left) &&
                this.BindContainerQualifier(member.Left, qualifier, scope, this.TypeContext(member.Left, scope) with { SuppressOuter = true }) is null
                ? null : this.QualifierSelection(member, qualifier, name, scope, null);
        }

        if (qualifier.Type is not null)
        {
            var originQualifier = qualifier.Declaration is not EnumKoto && qualifier.Named.Schema is { Origins.Count: > 0 };
            var callQualifier = originQualifier && IsCallee(member);
            if ((qualifier.Declaration is EnumKoto ? this.EnumQualifierType(member.Left, qualifier, scope, expected)
                : this.BindType(member.Left, scope, this.TypeContext(member.Left, scope) with { CallQualifier = callQualifier })) is not { } qualifiedType)
            {
                return null;
            }

            // SPEC 6.1.3, 6.1.4: what a member reached through the Type assumes of it, where the qualifier forms the Type (FormedTypeRows);
            // one that takes the expected Type (EnumQualifierType's supplied owner) carries what that Type's site formed.
            if (FormedTypeRows.Contains(member.Left))
            {
                this.FormWrittenClauses(qualifiedType, member.Left);
            }

            var selection = this.QualifierSelection(member, qualifier, name, scope, qualifiedType);
            return originQualifier && this.RejectedOriginQualifier(member, qualifiedType, callQualifier && !selection.Selection.Ambiguous ? selection.Selection.Member : null)
                ? null : selection;
        }

        if (qualifier.Declaration is GroupKoto group && (!group.IsRoot || BracedName(member.Left) is not null))
        {
            return this.BindContainerQualifier(member.Left, qualifier, scope, this.TypeContext(member.Left, scope) with { SuppressOuter = true }) is { } groupType ? this.QualifierSelection(member, qualifier, name, scope, groupType) : null;
        }

        return this.QualifierSelection(member, qualifier, name, scope, null);
    }

    // SPEC 9.6, 8.6.4: the Type path's member of `qualifier.name` over `type`, the qualifier's Type or group (formed, a projection's, or its
    // declaration's own when PickReading compares the readings: arguments never change the selection): a nominal member over a
    // requirement member of the Type; without a Type, a nested declaration of the qualifier's scope. The member step reads the Type in its
    // class's form in the use's view (ClassForm, SPEC 8.2.3: a Type's members are those of the Type its identities make it; R7-N1 c-b).
    private SideSelection QualifierSelection(MemberAccessKoto member, BindingSymbol? qualifier, string name, BindingScope scope, BoundType? type)
    {
        var side = this.QualifierFinding(member, qualifier, name, scope, type);
        var formed = this.Formed(side.Selection, side.Over);
        return new(side.Selection.Member is null ? side.Member : formed.Member, formed, side.Over);
    }

    // The same, its member found and no layer formed: what a Type path's verdict reads (TypePathMember).
    private SideSelection QualifierFinding(MemberAccessKoto member, BindingSymbol? qualifier, string name, BindingScope scope, BoundType? type)
    {
        type = type is null ? null : this.ClassForm(type, scope, out _);
        var requirementType = qualifier is null ? type : qualifier.IsContract ? null : qualifier.Named.Type;
        var requirement = requirementType is null ? null : this.RequirementMember(member, scope, requirementType);
        if (type is not null && (qualifier is null || qualifier.Type is not null || qualifier.Declaration is GroupKoto))
        {
            var selection = this.FindMember(type, name, scope, LookupRole.Value);
            return new(selection.Member ?? (qualifier is null || qualifier.Type is not null ? requirement : null), selection, type);
        }

        var nested = qualifier is not null && qualifier.Declaration is not ContractKoto && this.scopes.TryGetValue(qualifier.Declaration, out var typeScope) &&
            typeScope.Values.TryGetValue(name, out var candidate) ? candidate : null;
        return new(nested ?? requirement, default);
    }

    // SPEC 9.6, 3.4.3: the value path of `qualifier.name`, bound: the qualifier's value and its receiver layers, then ReceiverMember.
    // Null when the selection rests on an emptied admitted set.
    private SideSelection? ValueSideMember(MemberAccessKoto member, string name, BindingScope scope)
    {
        var receiverType = this.BindNode(member.Left, scope);
        this.ReceiverElement(member.Left, receiverType, this.ReceiverThroughLayers(member.Left, receiverType));
        var side = this.ReceiverMember(member, name, scope, receiverType, out var emptied);
        if (emptied is not null)
        {
            this.RestOnEmptiedSet(member, emptied, scope);
            return null;
        }

        return side;
    }

    // SPEC 9.6, 3.4.3: a member of a receiver Type: at the referent of each safe value-reference layer, the payload of an object handle
    // or view and the target of a qualifying pair layer; `emptied` is the whole of the pair layer whose emptied admitted set it rests on.
    private SideSelection ReceiverMember(MemberAccessKoto member, string name, BindingScope scope, BoundType? receiverType, out BoundType? emptied)
    {
        emptied = null;
        BindingSymbol? valueMember = null;
        MemberSelection valueSelection = default;
        while (true)
        {
            while (receiverType is not null && this.ViewBelow(receiverType, scope) is { } below)
            {
                receiverType = below;
            }

            if (receiverType is not null)
            {
                // A nominal member takes priority over a requirement member of the same receiver. A requirement Property its group (just
                // gathered) reaches through several identities is not implemented: the path takes none (MissingFailure's Unsupported_Kd).
                valueMember = this.RequirementMember(member, scope, receiverType);
                if (valueMember is { Kind: BindingSymbolKind.Property } && this.requirementGroups.TryGetValue(member, out var group) && group.Properties.Count > 1)
                {
                    valueMember = null;
                }

                valueSelection = this.LookupMember(receiverType, name, scope, LookupRole.Value, receiverType);
                valueMember = valueSelection.Member ?? valueMember;
            }

            // SPEC 3.4.3: a qualifying pair layer without the member, declared or published, continues at its target; one admitting no
            // case rests the selection on the emptying environment (SPEC 8.3.4).
            if (valueMember is not null || receiverType is null || this.FollowablePair(receiverType, scope, out var pairTarget) is not { } followed)
            {
                return new(valueMember, valueSelection);
            }

            if (followed == SemanticsMask.None)
            {
                _ = TryPairLayer(receiverType, out emptied, out _);
                return default;
            }

            receiverType = pairTarget;
        }
    }

    // SPEC 9.6: selects the member of `qualifier.name` from the left's one reading and publishes it through PublishPath (a MemberAccess
    // step): the member, its selection, its side and, for a Type-side member, the qualifier. With none, `recorded` is Member's.
    private BindingSymbol? SelectMember(MemberAccessKoto member, BindingSymbol? qualifier, SideSelection typeSide, SideSelection valueSide, BindingScope scope, out Koto? recorded)
    {
        recorded = member;
        var typeMember = typeSide.Member;
        var valueMember = valueSide.Member;
        if (typeSide.Selection.Ambiguous || valueSide.Selection.Ambiguous)
        {
            this.RecordPending(member, BindingRequirement.Ambiguous, []); // A side's selection keeps a flag, not the candidates.
            return null;
        }

        var selected = typeMember ?? valueMember;
        if (selected is null)
        {
            if ((typeSide.Selection.Hidden ?? valueSide.Selection.Hidden) is { } hidden)
            {
                this.PublishHiddenMember(member, hidden);
            }
            else if (this.TypePathFailure(typeSide, scope, out var restsOn) == BindingRequirement.Unsupported)
            {
                this.Record(member, BindingRequirement.Unsupported, []); // TypePathFailure's unread identity: the located Unsupported_Kd.
            }
            else if (restsOn is not null)
            {
                this.CompleteDependent(member, restsOn); // A failed clause of the bound's supply might give it: the use rests on it.
                recorded = restsOn;
            }
            else
            {
                // SPEC 23.1.2 (G144-6): the value lookup read the qualifier's container (a Type path's: PublishUse); the miss records. Its
                // input is the failed base clause at which a lookup ended, else a receiver that failed or has no Type yet.
                this.ReadForFailure(member, qualifier?.Declaration);
                var receiver = qualifier is null ? member.Left : null;
                recorded = this.FailedRead(EndingClause(typeSide.Selection) ?? EndingClause(valueSide.Selection) ?? receiver)
                    ?? (receiver is not null && HirTables.TypeOf(receiver) is null ? receiver : null);
            }

            return null;
        }

        if (typeMember?.EnumCase is not null && qualifier?.Declaration is EnumKoto && BracedName(member.Left) is not null)
        {
            // SPEC 6.5.2: a Case reference writes no Origins on its enum, whose own slots are inferred; the segments before it may.
            this.Record(member.Left, BindingRequirement.InvalidOrigin, []);
            recorded = member.Left;
            return null;
        }

        var typeSelection = typeSide.Selection;
        if (typeMember is not null && selected.EnumCase is null && qualifier?.Declaration is EnumKoto)
        {
            // Only Case construction may infer the enum qualifier's missing arguments.
            var qualifiedType = this.BindTypeStructure(member.Left, scope, this.TypeContext(member.Left, scope));
            if (qualifiedType is null || this.CompleteOrigins(qualifiedType, member.Left as TypeSemanticsKoto, member.Left, scope, this.TypeContext(member.Left, scope)) is not { } completeType)
            {
                recorded = member.Left;
                return null;
            }

            typeSelection = typeSelection with { DeclaringType = completeType };
            this.PublishType(member.Left, completeType);
        }

        // Each side's verdict is its path's (TypePathFailure, ValuePathFailure), which PickReading reads too.
        var failure = typeMember is not null ? this.TypePathFailure(typeSide, scope, out _) : this.ValuePathFailure(valueSide, member, HirTables.TypeOf(member.Left), scope);
        if (failure == BindingRequirement.QualificationRequired)
        {
            // SPEC 9.6 ¶2 (F's N1c rulings 38, 41, 44; O-569 (a)): a member its path cannot use, an instance member a Type path reaches (no
            // receiver) or a Type function group a value path reaches (a receiver none takes): QualificationRequired_Kd at the access with its
            // path's cause, TypePath or ValuePath, its Container the scope declaring the member, with no repair (the use is qualified, and a
            // value path's receiver is evaluated): one record in QualificationRequired's layout, Related 0-2 and the cause (R7-M239).
            var at = SourceRef.Of(member);
            var cause = typeMember is not null ? QualificationCause.TypePath : QualificationCause.ValuePath;
            this.Record(member, failure, [new(ProblemFactKind.Related, at, 0), new(ProblemFactKind.Related, this.FactSite(selected.Declaration), 1), new(ProblemFactKind.Related, this.FactSite(selected.Scope.Owner), 2), new(ProblemFactKind.Reason, at, (long)cause)]);
            return null;
        }

        if (failure == BindingRequirement.Access)
        {
            this.RecordAccess(member, selected, null); // SPEC 9.4: the use located, the selected member related.
            return null;
        }

        if (failure != BindingRequirement.None)
        {
            this.Record(member, failure, []);
            return null;
        }

        if (this.Supported(member, selected) is null)
        {
            return null;
        }

        recorded = null;
        return typeMember is not null
            ? this.PublishMemberAccess(member, selected, qualifier, LookupRole.Qualifier, typeSelection)
            : this.PublishMemberAccess(member, selected, null, LookupRole.Value, valueSide.Selection);
    }

    // SPEC 9.6, 9.6.1: a Type path's verdict at a member step, the one rule PickReading (TypePathMember) and SelectMember read: the
    // failure the path stops at, else None. An ambiguous member (Ambiguous), none (MissingName), a member that needs a receiver and is no
    // function (its static or instance use: the path supplies no receiver, QualificationRequired; a Type-qualified instance function
    // takes its receiver as an argument), an inaccessible member that is no function (Access).
    // A member missing over a projection whose identity this use does not read (UnreadIdentity) is the located Unsupported (F's N1c
    // rulings 42-44); where only a failed clause of the bound's supply might give it, the use rests on that clause (`restsOn`).
    private BindingRequirement TypePathFailure(SideSelection side, BindingScope scope, out Koto? restsOn)
    {
        restsOn = null;
        return side.Selection.Ambiguous ? BindingRequirement.Ambiguous
            : side.Member is not { } found ? (this.UnreadIdentity(side.Over, scope, out restsOn) ? BindingRequirement.Unsupported : BindingRequirement.MissingName)
            : IsInstanceMember(found) && found.Kind != BindingSymbolKind.Function ? BindingRequirement.QualificationRequired
            : found.Kind != BindingSymbolKind.Function && !this.Accessible(found, scope) ? BindingRequirement.Access
            : BindingRequirement.None;
    }

    // SPEC 9.6 ¶2, 7.3.2 (O-569 (a)): a value path's verdict at a member step over `receiver`, the Type of the step's left (published or
    // declared), the one rule ValueStepMember (PickReading's, LeftValue's and ValueWalk's evaluation) and SelectMember's value branch
    // read: the failure the path stops at, else None. An ambiguous member (Ambiguous), none (MissingName), a function group with no
    // receiver shape (its static use through a receiver, which none of its candidates takes, called or not: QualificationRequired; the
    // group the use's call measures, never its head alone), an inaccessible member that is no function (Access, against the receiver).
    // A group with a receiver shape passes uncalled too: SPEC 7.3.4's bound method is ValueStepMember's arm and FunctionItems' record.
    private BindingRequirement ValuePathFailure(SideSelection side, MemberAccessKoto step, BoundType? receiver, BindingScope scope)
        => side.Selection.Ambiguous ? BindingRequirement.Ambiguous
            : side.Member is not { } found ? BindingRequirement.MissingName
            : found.Kind == BindingSymbolKind.Function && this.GroupOf(step, found).ReceiverShape is null ? BindingRequirement.QualificationRequired
            : found.Kind != BindingSymbolKind.Function && !this.Accessible(found, scope, receiverType: receiver) ? BindingRequirement.Access
            : BindingRequirement.None;

    // SPEC 8.3.2, 8.4, 8.5.3 (O-441 (a)'s L1 class; F's N1c rulings 42-44): whether a Type path's receiver is a projection `S.(Q).X` still
    // in its class form whose identity a declared Contract bound of its subject may give but this use's evaluation does not read: S is an
    // associated Type whose declaring Contract bounds it by a Contract B (`associate Item is B`) that strictly refines Q, and B's supply
    // (ContractSupply: B and every Contract it inherits, each Self-dependent clause as S makes it) holds a Type identity of S's X. Reads
    // declared facts only, applying and proving nothing. A Contract of that supply whose declaration failed (its clause set's published
    // failure, InvalidConstraint) gives no identity; the use rests on the first one (`restsOn`, SPEC 23.1.2) when no identity is found. Removal: PLAN G3285's order-free
    // step, in which every use reads its subject's bounds' supply whatever the written qualifier, so the class is accepted (PLAN's L1 row).
    private bool UnreadIdentity(BoundType? receiver, BindingScope scope, out Koto? restsOn)
    {
        restsOn = null;
        if (receiver is not { Kind: BoundTypeKind.AssociatedProjection, Symbol: { } associated, Components: [{ Kind: BoundTypeKind.AssociatedProjection, Symbol: { } subject } self, { Symbol: { } written }] } ||
            subject.Scope.Owner is not ContractKoto declaring)
        {
            return false;
        }

        var qualifier = HirTables.Symbol(written.Declaration) ?? written;
        var bounds = declaring.ConstraintNodes;
        for (var i = 0; i < bounds.Count; i++)
        {
            this.unreadIdentityWork++;
            if (HirTables.Constraint(bounds[i]) is { Kind: ConstraintKind.Contract, Subject.Symbol: { } boundSubject, Contract: { Contract: { } shape } refined } &&
                ReferenceEquals(boundSubject, subject) && HirTables.Symbol(refined.Declaration) is { } child && !ReferenceEquals(child, qualifier) &&
                RefinesDeclaration(child, qualifier.Declaration) && this.SuppliesIdentity(shape, self, associated, scope, ref restsOn))
            {
                restsOn = null;
                return true;
            }
        }

        return false;
    }

    // Whether a Contract premise `self is shape` supplies a Type identity of self's associated Type (UnreadIdentity's second fact), read
    // through ContractSupply, the one enumeration of the shape and its ancestors; the first failed declaration met is kept in `failed`.
    private bool SuppliesIdentity(BoundContract shape, BoundType self, BindingSymbol associated, BindingScope scope, ref Koto? failed)
    {
        foreach (var (_, declaration, premise, _) in new ContractSupply(this, shape, self, scope))
        {
            this.unreadIdentityWork++;
            if (premise is null)
            {
                failed ??= this.RecordedFailure(declaration.Symbol.Declaration) != BindingRequirement.None ? declaration.Symbol.Declaration : null;
            }
            else if (premise.Kind == ConstraintKind.TypeIdentity && (OfSubject(premise.Subject) || OfSubject(premise.RequiredType)))
            {
                return true;
            }
        }

        return false;

        bool OfSubject(BoundType? side) => side is { Kind: BoundTypeKind.AssociatedProjection, Components: [{ } owner, ..] } && ReferenceEquals(side.Symbol, associated) &&
            ReferenceEquals(owner, self);
    }

    // SPEC 9.6: the layer walk of a member lookup in a role (SPEC 9.2), its namespace the role's: the first layer with accessible,
    // role-compatible declarations. Receiver/argument/accessor checks never reopen it.
    private MemberSelection LookupMember(BoundType type, string name, BindingScope use, LookupRole role, BoundType? receiver = null, BoundMemberPath? path = null)
        => this.Formed(this.FindMember(type, name, use, role, receiver, path), type);

    // A finding with the layers it walked formed, each clause's Type substituted into the one below and its step added to the path; pending
    // where a clause gives none, a miss too, which read that clause.
    private MemberSelection Formed(in MemberSelection found, BoundType? type)
    {
        var (layer, path) = (type, found.Path);
        for (var depth = found.Layers; depth > 0; depth--)
        {
            var structure = (StructKoto)layer!.Symbol!.Declaration;
            if (this.BaseType(structure, structure.BaseClause!) is not { } formed || this.KeptType(formed, layer) is not { } substituted)
            {
                return new(null, layer, path, Pending: true);
            }

            path = this.MemberPath(path, structure.BaseClause!, substituted);
            layer = substituted;
        }

        return found.Layers == 0 || found.Member is null ? found : new(found.Member, layer, path);
    }

    // SPEC 9.6: the member found, by declarations alone: a verdict that needs no Type of a layer asks this.
    private MemberSelection FindMember(BoundType type, string name, BindingScope use, LookupRole role, BoundType? receiver = null, BoundMemberPath? path = null)
    {
        // SPEC 22.1 (PLAN G32): a fixed array has no declaration; its members are the functions of the Kimi member group.
        var values = InValueNamespace(role);
        if (type is { Kind: BoundTypeKind.FixedArray, Semantics: SemanticsKind.Owner } && values && this.Library.FixedArrayMembers is { } fixedMembers &&
            this.scopes.TryGetValue(fixedMembers, out var fixedScope))
        {
            return fixedScope.Values.TryGetValue(name, out var fixedMember) && this.Accessible(fixedMember, use, receiverType: receiver)
                ? new(fixedMember, null, path) : new(null, type, path); // Group functions substitute no declaring Type.
        }

        if (type.Symbol is not { } start || !this.scopes.ContainsKey(start.Declaration))
        {
            return default;
        }

        // SPEC 6.2.2, 9.6: the layers are a chain of declarations, searched by the declarations that the base clauses name (DirectBase); the
        // Types up to the layer that has the member are formed then, so a name that no layer has asks for no base's Type.
        BindingSymbol? hidden = null;
        var walk = new BaseWalk(start);
        for (var (symbol, depth) = (start, 0); ; depth++)
        {
            this.memberWalks++;
            var scope = this.scopes[symbol.Declaration];
            for (var candidate = (values ? scope.Values : scope.Types).GetValueOrDefault(name); candidate is not null; candidate = candidate.Next)
            {
                if (!this.HasLookupRole(candidate, role))
                {
                    continue;
                }

                if (this.Accessible(candidate, use, receiverType: receiver))
                {
                    return new(candidate, type, path, Layers: depth);
                }

                // Inaccessible declarations are diagnostic evidence, never a layer that stops lookup (SPEC 9.4).
                hidden ??= candidate;
            }

            if (symbol.Declaration is not StructKoto structure)
            {
                return new(null, type, path, Hidden: hidden);
            }

            if (structure.BaseClause is not { } clause)
            {
                return new(null, null, null, Hidden: hidden, Layers: depth);
            }

            if (this.DirectBase(structure) is not { } next)
            {
                return this.BaseType(structure, clause) is null ? new(null, type, path, Pending: true) : new(null, null, null, Hidden: hidden);
            }

            if (walk.Repeats(next))
            {
                return new(null, type, path, true);
            }

            symbol = next;
        }
    }

    internal readonly record struct MemberSelection(BindingSymbol? Member, BoundType? DeclaringType, BoundMemberPath? Path, bool Ambiguous = false, bool Pending = false, BindingSymbol? Hidden = null, int Layers = 0);

    // One path of a member access (SPEC 9.6): the member it found (a requirement member or a nested declaration when its lookup found
    // none), its member lookup and, for a Type path's lookup over a Type, that Type in its class form (Over); default when the path is not
    // formed.
    private readonly record struct SideSelection(BindingSymbol? Member, MemberSelection Selection, BoundType? Over = null);

    // A member access's side (PLAN G724, B4): its qualifier is a Type, with no receiver, or a value, the call's receiver.
    internal enum MemberSide : byte
    {
        Type,
        Value,
    }

    // The published side of a member access whose member was selected; a reader of one without it breaks the formers' contract.
    private MemberSide MemberSideOf(MemberAccessKoto member)
        => this.memberSelections.SideOf(member) ?? throw new UnreachableException("A member access without a published side.");

    // The member path of a base clause reached with a Type under a parent path, interned (DECISIONS BU-220: an interner stays a
    // content-hash table): one object per key while no edit intervenes, so a warm rebind finds the paths of the Bind before it. The key
    // names the clause by its value identity, which only a renumbering changes, and every edit, which a renumbering follows, empties the
    // table (Invalidate): no key outlives its numbering and no removed clause stays reachable.
    private BoundMemberPath MemberPath(BoundMemberPath? parent, Koto syntax, BoundType type)
    {
        ref var path = ref CollectionsMarshal.GetValueRefOrAddDefault(this.memberPaths, (parent, SourceRef.Of(syntax), type), out _);
        path ??= new(parent, syntax, type);
        Debug.Assert(ReferenceEquals(path.Declaration, syntax), "A member path's key outlived its numbering.");
        return path;
    }

    /// <summary>The `memberSelections` family's one accessor (DECISIONS BU-220): a working-state family, each member access whose member
    /// was selected, published by PublishPath's MemberAccess step of the former that selected it (SelectMember, BaseMember,
    /// ConstructorMember) and read by the pass's later steps; a row in the access's module's
    /// NodeColumns at its SyntaxId with two slots (PLAN G724, B4): its side, and its lookup's selection, absent for a constructor access,
    /// which has a side and no selection. A row of an earlier pass reads none, and the library's rows are released at its freeze
    /// (NodeColumns.Freeze). Its selection members keep the names its readers use. The column's slot is the row's index in the pass's
    /// rows plus 1 (0 absent), since accesses are sparse in a module's ids (about one per page) and a row is 56 bytes.</summary>
    private readonly struct MemberSelectionRows(Binding binding)
    {
        // The pass's rows in first-publication order (precedent: duplicateOrder). Reset: ResetContracts' Clear, its capacity kept, so a
        // warm rebind allocates nothing. The column's slots read absent over the cleared list because every ResetPass, the one clear,
        // follows BeginRun's advance or FreezeLibrary's release of the columns its pass wrote, so no current slot names a cleared row;
        // the refused library's StartPass calls (Binding.Passes.cs) are excepted, after which no pass binds and no reader asks.
        // Invariant: a slot is present iff it names a row; one site writes both (Publish).
        private readonly List<(MemberSide? Side, MemberSelection? Selection)> rows = [];

        internal MemberSelection this[MemberAccessKoto member]
            => this.Row(member).Selection ?? throw new KeyNotFoundException($"`{member}` has no member selection in this pass.");

        internal bool TryGetValue(MemberAccessKoto member, out MemberSelection selection)
        {
            var row = this.Row(member).Selection;
            selection = row.GetValueOrDefault();
            return row.HasValue;
        }

        internal MemberSelection GetValueOrDefault(MemberAccessKoto member) => this.Row(member).Selection.GetValueOrDefault();

        internal MemberSide? SideOf(MemberAccessKoto member) => this.Row(member).Side;

        internal void Clear() => this.rows.Clear();

        // The one writer, PublishPath's MemberAccess step: one side per access in a pass (R7-N1c); a selection replaces the earlier one.
        internal void Publish(MemberAccessKoto access, MemberSide side, MemberSelection? selection)
        {
            ref var slot = ref HirTables.Of(access).Families.MemberSelections.Ref(access.SyntaxId, binding);
            if (slot == 0)
            {
                this.rows.Add(default);
                slot = this.rows.Count;
            }

            ref var row = ref CollectionsMarshal.AsSpan(this.rows)[slot - 1];
            if (row.Side is { } published && published != side)
            {
                throw new InvalidOperationException($"`{access}` was published as a {published} member, then as a {side} member (InternalInvariant; R7-N1c).");
            }

            row.Selection = selection ?? row.Selection;
            row.Side = side;
        }

        private (MemberSide? Side, MemberSelection? Selection) Row(MemberAccessKoto member)
            => (member.SyntaxOwner is { } table ? HirTables.In(table).Families.MemberSelections.Get(member.SyntaxId, binding) : 0) is > 0 and var slot ? this.rows[slot - 1] : default;
    }
}
