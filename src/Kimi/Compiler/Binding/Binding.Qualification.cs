// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly QualificationStopRows qualificationStops;

    internal enum QualificationCause : byte
    {
        Receiver,
        Inherited,
        Case,
        TypePath, // SPEC 9.6 (F's N1c rulings 38, 41): an instance member reached through a Type path, which supplies no receiver.
        ValuePath, // SPEC 9.6 ¶2, 7.3.2 (O-569 (a)): a function group with no receiver shape reached through a value path, which supplies one.
    }

    private enum QualificationNamespace : byte
    {
        Type,
        Value,
    }

    // A qualification stop's facts (RecordQualificationStop), provisional until the resolver's miss records them (QualificationFacts).
    internal readonly record struct QualificationFact(
        BindingScope Container,
        BindingScope Scope,
        BindingSymbol Member,
        string Name,
        LookupRole Role,
        int Arity,
        Koto? At = null,
        Koto? BaseClause = null)
    {
        internal bool Type => !InValueNamespace(this.Role);
    }

    // SPEC 6.1, 11.1: a member that takes a receiver: a function with one, or a Property that is not static (IsStatic).
    private static bool IsInstanceMember(BindingSymbol symbol)
        => symbol.ReceiverIndex >= 0 || (symbol.Kind == BindingSymbolKind.Property && !IsStatic(symbol));

    // SPEC 9.5, 18.2.1 (PLAN G632; R7-N1 c2): what an unqualified Name never selects at any stage, opened members included: a Case or a
    // member that needs a receiver (an inherited declaration is InheritedStop's).
    private static bool NeedsQualification(BindingSymbol symbol) => symbol.EnumCase is not null || IsInstanceMember(symbol);

    // A reference name's ordinal among a module's reference names in ordinal order (RootPath's packed reference).
    private static int ReferenceOrdinal(Dictionary<string, Kotonoha> references, string name)
    {
        var ordinal = 0;
        foreach (var key in references.Keys)
        {
            if (string.CompareOrdinal(key, name) < 0)
            {
                ordinal++;
            }
        }

        return ordinal;
    }

    // The `Self.` party's question: whether the nearest Self context a scope is in, the Container whose Self it sees (SPEC 6.1.5, 9.1: a
    // struct, enum or Contract declares its Self; a group declares none), is `container`.
    private static bool IsNearestSelf(BindingScope? scope, BindingSymbol container)
    {
        for (; scope is not null; scope = scope.Parent)
        {
            if (scope.Owner is DeclarationContainerKoto and not GroupKoto)
            {
                return ReferenceEquals(HirTables.Symbol(scope.Owner), container);
            }
        }

        return false;
    }

    // The reference name of an ordinal (ReferenceOrdinal).
    private static string ReferenceName(Dictionary<string, Kotonoha> references, long ordinal)
    {
        foreach (var key in references.Keys)
        {
            if (ReferenceOrdinal(references, key) == ordinal)
            {
                return key;
            }
        }

        throw new InvalidOperationException("A path party's reference names no reference of the use's module (InternalInvariant).");
    }

    // SPEC 9.6, 18.1: whether a `::` path reaches the Container `scope` from the stop's use, each level a generic-free Container the use's
    // scope may access, and, from another module, by which reference: that module's root declaration and the packed reference (0 `Kimi`,
    // else one more than the name's ordinal among the use module's reference names, the dependency graph's ordinal order). Decided once,
    // at the miss (QualificationFacts); the adapter spells the path from it (RootPathText).
    private bool RootPath(BindingScope scope, in QualificationFact fact, out Koto? module, out long reference)
    {
        module = null;
        reference = 0;
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Owner is DeclarationContainerKoto { IsRoot: true })
            {
                var target = current.Owner.CodeContext.Kotonoha;
                var use = fact.At!.CodeContext.Kotonoha;
                if (ReferenceEquals(target, use))
                {
                    return true;
                }

                module = current.Owner;
                if (ReferenceEquals(this.ModuleReference(fact.At, "Kimi")?.Declaration, current.Owner))
                {
                    return true;
                }

                if (this.compilation.References(use) is { } references)
                {
                    foreach (var entry in references)
                    {
                        if (ReferenceEquals(entry.Value, target) && this.TestReferenceAllowed(fact.At, entry.Key))
                        {
                            reference = 1 + ReferenceOrdinal(references, entry.Key);
                            return true;
                        }
                    }
                }

                return false;
            }

            if (current.Owner is not DeclarationContainerKoto { GenericParameterNodes.Count: 0, OriginNames.Count: 0 } declaration ||
                HirTables.Symbol(declaration) is not { } symbol || !this.Accessible(symbol, fact.Scope))
            {
                return false;
            }
        }

        return false;
    }

    // A candidate qualified by its Type (no receiver): the repair's `Self.` or `Container.` (QualificationFacts).
    private bool HasReceiverlessCandidate(BindingSymbol head, BindingScope scope, LookupRole role)
    {
        for (var candidate = head; candidate is not null; candidate = candidate.Next)
        {
            if (!IsInstanceMember(candidate) && HasLookupRole(candidate, role) && this.Accessible(candidate, scope))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 9.5: a candidate an unqualified value Name may select at a Container or import stage: 9.5's stop's one predicate, read by
    // ValueStage and, through AddImport's Selectable, ImportStageEnd (the repair's question is HasReceiverlessCandidate).
    private bool HasUnqualifiedCandidate(BindingSymbol head, BindingScope scope)
    {
        for (var candidate = head; candidate is not null; candidate = candidate.Next)
        {
            if (!NeedsQualification(candidate) && this.Accessible(candidate, scope))
            {
                return true;
            }
        }

        return false;
    }

    private void RecordQualificationStop(Koto use, QualificationFact fact)
        => this.qualificationStops[(use, fact.Type)] = fact with { At = use };

    // Namespace exploration is provisional: report only if the actual binding fails, not when another path succeeds.
    private QualificationFact? QualificationStop(Koto node)
    {
        if (this.qualificationStops.TryGetValue((node, false), out var value))
        {
            return value;
        }

        if (this.qualificationStops.TryGetValue((node, true), out var type))
        {
            return type;
        }

        return node switch
        {
            GenericsKoto generic => this.QualificationStop(generic.Identifier),
            MemberAccessKoto member => this.QualificationStop(member.Left),
            _ => null,
        };
    }

    // SPEC 9.5.1, 9.6: the resolver's miss, the one decision of a Name or Type that no lookup selected: a missing one whose lookup
    // stopped at a declaration requiring qualification (QualificationStop) fails as QualificationRequired, with the stop's facts
    // (QualificationFacts); any other miss fails unresolved as given. It records only where nothing is recorded (R7-M239): `recorded`,
    // the lookup's statement of what it recorded elsewhere (DECISIONS R7-M231), is null, and the site holds no failure (RecordedFailure:
    // a check inside the lookup failed it there, and the miss is that failure's dependent, SPEC 23.1.2). SPEC 23.1.2 rule W (R7-E5 b2-sel):
    // a site with no failure whose lookup recorded at another node with a reported record (FailureReported: its own, or one it rests on)
    // reads that failed input, so it rests on it (Complete's state; no slot) and joins the open frame as Fail's read did; a site that
    // itself only rests (a projection's miss over a limit's refusal, ReadIdentityLimit) keeps that rest. Any other miss is recorded and
    // names the one input it read (R7-E5 c4-node): of the lookup's statement (Member's receiver or projection) and the site's own read
    // (FirstRead) or part, the first that failed (FailedRead), else the first, whose record may be decided later. At a failed site the
    // slot's Fail adds nothing.
    private BoundType? FailUnselected(Koto name, BindingFailure missing, Koto? recorded)
    {
        if (recorded is not null && !ReferenceEquals(recorded, name) && this.RecordedFailure(name) == BindingFailure.None && this.FailureReported(recorded))
        {
            this.CompleteDependent(name, recorded);
            this.Consulted(name);
            return null;
        }

        if (ReferenceEquals(recorded, name) && this.RecordedFailure(name) == BindingFailure.None && this.HasFailureCauses(name))
        {
            return null;
        }

        var stop = missing is BindingFailure.MissingName or BindingFailure.MissingType ? this.QualificationStop(name) : null;
        if (this.RecordedFailure(name) != BindingFailure.None)
        {
            return stop is null ? this.Fail(name, missing, true) : this.Fail(name, BindingFailure.QualificationRequired);
        }

        if (stop is not { } qualification)
        {
            var stated = ReferenceEquals(recorded, name) ? null : recorded;
            var read = this.FirstRead(name) ?? this.UnresolvedPart(name);
            var input = this.FailedRead(stated) ?? this.FailedRead(read) ?? stated ?? read;
            return this.RecordPending(name, missing, input is null ? [] : [this.Cause(input)]);
        }

        // SPEC 23.1.2: the repair candidates are no input of the stopped use, which never read them (the stop ended its lookup), so they
        // are decided with no frame open, as DirectBase binds a clause: a later Container's failed base is not the use's prerequisite.
        var consultation = this.SuspendConsultation();
        try
        {
            this.QualificationFacts(name, qualification);
        }
        finally
        {
            this.ResumeConsultation(consultation);
        }

        this.Record(name, BindingFailure.QualificationRequired, CollectionsMarshal.AsSpan(this.candidateFacts));
        this.candidateFacts.Clear();
        return null;
    }

    // SPEC 9.5, 9.6, 23.3 (R7-M239): a 9.5 stop's facts in QualificationRequired's layout (ProblemFact.cs), decided once at the miss in
    // the selection family's scratch: the subject's Related 0 (the stopped use), 1 (the member), 2 (the Container), 3 (the base clause, an
    // inherited stop) and its Reason, cause | namespace << 8 | instance << 16; then a party per qualifier a repair writes, in the repair
    // order: `self.` (role 4, the use's receiver), `Self.` (5) or the Container's name (6), then the path `::...` (7) to each later
    // lexical Container, opened alias target and default alias target whose qualified path selects a receiverless candidate.
    private void QualificationFacts(Koto node, in QualificationFact fact)
    {
        var at = SourceRef.Of(fact.At!);
        var container = HirTables.Symbol(fact.Container.Owner)!;
        var instance = false;
        for (var member = fact.Member; member is not null; member = member.Next)
        {
            instance |= IsInstanceMember(member) && this.Accessible(member, fact.Scope, declarationOnly: true);
        }

        var cause = fact.BaseClause is not null ? QualificationCause.Inherited : fact.Member.EnumCase is null ? QualificationCause.Receiver : QualificationCause.Case;
        var nameSpace = fact.Type ? QualificationNamespace.Type : QualificationNamespace.Value;
        this.candidateFacts.Add(new(ProblemFactKind.Related, at, 0));
        this.candidateFacts.Add(new(ProblemFactKind.Related, this.FactSite(fact.Member.Declaration), 1));
        this.candidateFacts.Add(new(ProblemFactKind.Related, this.FactSite(fact.Container.Owner), 2));
        if (fact.BaseClause is { } clause)
        {
            this.candidateFacts.Add(new(ProblemFactKind.Related, SourceRef.Of(clause), 3));
        }

        this.candidateFacts.Add(new(ProblemFactKind.Reason, at, (long)cause | (long)nameSpace << 8 | (instance ? 1L : 0) << 16));
        if (instance && this.ReceiverOf(node, fact, container) is { } receiver)
        {
            this.AddQualificationParty(fact, 4, receiver.Declaration, fact.Member, null, 0);
        }

        if (this.HasReceiverlessCandidate(fact.Member, fact.Scope, fact.Role))
        {
            if (IsNearestSelf(fact.Scope, container))
            {
                this.AddQualificationParty(fact, 5, fact.Container.Owner, fact.Member, null, 0);
            }
            else if (container.Declaration is DeclarationContainerKoto { GenericParameterNodes.Count: 0, OriginNames.Count: 0 } &&
                ReferenceEquals(this.ProbePath(container.Name, fact.Scope, node, LookupRole.Qualifier), container) &&
                (fact.Type || this.ProbePath(container.Name, fact.Scope, node, LookupRole.Value) is null))
            {
                this.AddQualificationParty(fact, 6, fact.Container.Owner, fact.Member, null, 0);
            }
        }

        // Later lexical Containers are diagnostic alternatives only; they never become fallback binding targets.
        for (var scope = fact.Container.Parent; scope is not null; scope = scope.Parent)
        {
            this.AddContainerParty(scope, fact);
        }

        if (fact.At!.CodeContext.SourceDocument is { } source && this.aliasesByDocument.TryGetValue(source, out var aliases))
        {
            for (var i = 0; i < aliases.Count; i++)
            {
                this.AddContainerParty(this.AliasTarget(aliases[i].Declaration!), fact);
            }
        }

        foreach (var row in this.compilation.DefaultAliases(fact.At.CodeContext.Kotonoha))
        {
            this.AddContainerParty(this.DefaultAliasTarget(row).Target, fact);
        }
    }

    // The `self.` party's receiver: the receiver its function declares (a `self` parameter, a constructor's or destructor's), read in the
    // use's function's scopes, when its Type's Effective Core is the Container; in a constructor, only for the Container's own stored
    // Field used in the body (SPEC 6.1.4).
    private BindingSymbol? ReceiverOf(Koto node, in QualificationFact fact, BindingSymbol container)
    {
        for (var scope = fact.Scope; scope is not null && ReferenceEquals(scope.Function, fact.Scope.Function); scope = scope.Parent)
        {
            if (scope.Values.GetValueOrDefault("self") is { Type: { } type } receiver && ReferenceEquals(EffectiveCore(type).Symbol, container) &&
                (fact.Scope.Function is not { IsConstructor: true } constructor || (ReferenceEquals(fact.Member.Scope, fact.Container) && fact.Member.Property is { IsStored: true } && (constructor.Body ?? constructor.ExpressionBody) is { } body && IsWithin(node, body))))
            {
                return receiver;
            }
        }

        return null;
    }

    // A path party (role 7, QualificationFacts) for a Container whose `::` path the use may write (RootPath): the candidate that path's
    // member step selects (SPEC 9.6), for a Type the Container's own Types, which AddQualificationParty selects at the stop's arity, for
    // a value the member lookup over a struct's Type, its inherited layers included (LookupMember), or another Container's own Values;
    // receiverless, role-compatible and accessible.
    private void AddContainerParty(BindingScope? scope, in QualificationFact fact)
    {
        if (scope?.Owner is not DeclarationContainerKoto declaration || !this.RootPath(scope, fact, out var module, out var reference))
        {
            return;
        }

        if (fact.Type)
        {
            if (MemberTypes(scope, fact.Name) is { } type)
            {
                this.AddQualificationParty(fact, 7, declaration, type, module, reference);
            }

            return;
        }

        var head = declaration is StructKoto && HirTables.Symbol(declaration) is { } owner
            ? this.LookupMember(this.SelfType(owner), fact.Name, fact.Scope, fact.Role).Member : scope.Values.GetValueOrDefault(fact.Name);
        for (var candidate = head; candidate is not null; candidate = candidate.Next)
        {
            if (!IsInstanceMember(candidate) && HasLookupRole(candidate, fact.Role) && this.Accessible(candidate, fact.Scope))
            {
                this.AddQualificationParty(fact, 7, declaration, candidate, module, reference);
                return;
            }
        }
    }

    // One party (QualificationFacts), once per role and qualifier: Related `role` at the qualifier, Related 8 at the candidate, a Reason
    // verified | required << 8 | reference << 16 and, for another module's path, Related 9 at its root. A Type's candidate group is
    // selected at the stop's arity (verified; else no party); a value's is verified only for a Property read without a call, and requires
    // the use's legality.
    private void AddQualificationParty(in QualificationFact fact, int role, Koto qualifier, BindingSymbol candidate, Koto? module, long reference)
    {
        var site = this.FactSite(qualifier);
        foreach (var known in this.candidateFacts)
        {
            if (known.Kind == ProblemFactKind.Related && known.Value == role && known.Site == site)
            {
                return;
            }
        }

        var selected = candidate.Kind == BindingSymbolKind.Property && fact.At?.Parent is not InvocationKoto;
        if (fact.Type)
        {
            var candidates = default(TypeCandidates);
            this.AddTypeCandidates(ref candidates, MemberTypes(candidate.Scope, fact.Name), fact.Scope, fact.Role, fact.Arity, fact.At);
            if (candidates.Ambiguous || candidates.Match is not { } match)
            {
                return;
            }

            selected = true;
            candidate = match;
        }

        var verified = selected ? RepairConditionSet.Selection : RepairConditionSet.None;
        var required = (selected ? RepairConditionSet.None : RepairConditionSet.Selection) | (fact.Type ? RepairConditionSet.None : RepairConditionSet.UsageLegality);
        var at = SourceRef.Of(fact.At!);
        this.candidateFacts.Add(new(ProblemFactKind.Related, site, role));
        this.candidateFacts.Add(new(ProblemFactKind.Related, this.FactSite(candidate.Declaration), 8));
        this.candidateFacts.Add(new(ProblemFactKind.Reason, at, (long)verified | (long)required << 8 | reference << 16));
        if (module is not null)
        {
            this.candidateFacts.Add(new(ProblemFactKind.Related, this.FactSite(module), 9));
        }
    }

    private QualificationFact? InheritedStop(BindingScope container, BindingScope scope, Koto use, string name, LookupRole role, int arity)
    {
        if (role == LookupRole.TypeSemantics || container.Owner is not StructKoto { BaseClause: { } clause } structure)
        {
            return null;
        }

        if (IsWithin(use, clause))
        {
            return null; // A base clause never searches its own base layers, including its arguments.
        }

        return this.InheritedDeclaration(structure, name, scope, role) is { } member
            ? new(container, scope, member, name, role, arity, BaseClause: clause) : null;
    }

    private BindingSymbol? InheritedDeclaration(StructKoto structure, string name, BindingScope scope, LookupRole role)
    {
        // Declaration names only: no generic argument substitution or conditional proof selects a member.
        foreach (var layer in this.BaseLayers(structure))
        {
            if (layer.Declaration is not StructKoto baseDeclaration || !this.scopes.TryGetValue(baseDeclaration, out var members))
            {
                return null;
            }

            var names = InValueNamespace(role) ? members.Values : members.Types;
            for (var candidate = names.GetValueOrDefault(name); candidate is not null; candidate = candidate.Next)
            {
                if (HasLookupRole(candidate, role) && this.Accessible(candidate, scope, declarationOnly: true))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    // SPEC 9.5, 9.6, 23.3: a QualificationRequired problem's record from its facts by position (QualificationFacts; SelectMember's path
    // causes; ProblemFact.cs): the message located at the stopped use, its evidence and related declarations, and per party the repair's
    // text and edit. Its repairs locate their edits in the store Core's decision gives (PLAN G1083); a node that records nowhere publishes
    // nothing.
    private void ReportQualification(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        if (store is null)
        {
            return;
        }

        var facts = this.report.Facts(index);
        var at = this.compilation.SyntaxOf(facts[0].Site);
        var declaration = this.compilation.SyntaxOf(facts[1].Site);
        var member = HirTables.Symbol(declaration)!;
        var container = HirTables.Symbol(this.compilation.SyntaxOf(facts[2].Site))!;
        var baseClause = facts[3] is { Kind: ProblemFactKind.Related, Value: 3 } inherited ? this.compilation.SyntaxOf(inherited.Site) : null;
        var next = baseClause is null ? 3 : 4;
        var cause = (QualificationCause)(byte)facts[next].Value;
        if (cause is QualificationCause.TypePath or QualificationCause.ValuePath)
        {
            // A path's cause (SPEC 9.6; F's N1c rulings 41, 44; O-569 (a)): the member and the scope declaring it (the Container), the member's
            // declaration related; the cause's own Note and related label and no Label or repair (its evidence alternative is not the 9.5
            // stop's), since the use is qualified and a value path's receiver is evaluated.
            var (note, label) = cause == QualificationCause.TypePath
                ? ($"'{member.Name}' is an instance member of {container.Name} and needs a receiver, which a Type path does not supply", "instance member")
                : ($"'{member.Name}' is a Type function of {container.Name} and takes no receiver, which a value path supplies", "Type function");
            node.ReportIn(store, problem.Requirement, DiagnosticCode.QualificationRequired_Kd, member.Name, container.Name, note: note, at: at, evidence: [cause], related: [("declaration", declaration, label)]);
            return;
        }

        var nameSpace = (QualificationNamespace)(byte)(facts[next].Value >> 8);
        var instance = (facts[next].Value >> 16) != 0;
        List<DiagnosticRepairFact>? repairs = null;
        for (var i = next + 1; i < facts.Length; i += 3)
        {
            var qualifier = this.compilation.SyntaxOf(facts[i].Site);
            var party = facts[i + 2].Value;
            var referenced = i + 3 < facts.Length && facts[i + 3] is { Kind: ProblemFactKind.Related, Value: 9 };
            var prefix = facts[i].Value switch
            {
                4 => "self.",
                5 => "Self.",
                6 => HirTables.Symbol(qualifier)!.Name + ".",
                _ => this.RootPathText(qualifier, at, referenced, party >> 16),
            };

            i += referenced ? 1 : 0;
            (repairs ??= []).Add(new(RepairKind.Qualify, [member.Name, prefix], [store.Edit(new(at.Span.Start, 0), prefix, at.CodeContext.SourceDocument)], (RepairConditionSet)(byte)party, (RepairConditionSet)(byte)(party >> 8)));
        }

        node.ReportIn(
            store,
            problem.Requirement,
            DiagnosticCode.QualificationRequired_Kd,
            member.Name,
            container.Name,
            at: at,
            evidence: baseClause is null ? [nameSpace, cause, instance] : [nameSpace, QualificationCause.Inherited, instance, HirTables.Symbol(member.Scope.Owner)!.Name],
            related: baseClause is null ? [("declaration", declaration, "declaration requiring qualification")] : [("declaration", declaration, "inherited declaration"), ("base", baseClause, "base clause of " + container.Name)],
            repairs: repairs?.ToArray());
    }

    // A path party's text (ReportQualification): `::`, the reference name RootPath packed (from another module), then each Container from
    // the module's root down to the qualifier, each level RootPath decided at the miss.
    private string RootPathText(Koto qualifier, Koto use, bool referenced, long reference)
    {
        var names = new List<string>();
        for (var scope = this.scopes[qualifier]; scope.Owner is not DeclarationContainerKoto { IsRoot: true }; scope = scope.Parent!)
        {
            names.Add(((DeclarationContainerKoto)scope.Owner).Name);
        }

        if (referenced)
        {
            names.Add(reference == 0 ? "Kimi" : ReferenceName(this.compilation.References(use.CodeContext.Kotonoha)!, reference - 1));
        }

        names.Reverse();
        return names.Count == 0 ? "::" : "::" + string.Join('.', names) + ".";
    }

    /// <summary>The `qualificationStops` family's one accessor (DECISIONS BU-220): a working-state family, the provisional stop of a
    /// use's lookup in each namespace (RecordQualificationStop), which the resolver's miss reads (QualificationStop) and a published
    /// head drops (PublishPath); a row of two slots, Value and Type, in the use's module's NodeColumns at its SyntaxId, a slot without
    /// its Container absent. A row of an earlier pass reads none, and the library's rows are released at its freeze
    /// (NodeColumns.Freeze). Its writer refuses a frozen library use (HirTables.Of): a program pass resolves no library use, and
    /// WriteSymbol refuses that use's Selected publication alike. Its members keep the names its readers use.</summary>
    private readonly struct QualificationStopRows(Binding binding)
    {
        internal QualificationFact this[(Koto Use, bool Type) key]
        {
            set
            {
                ref var row = ref HirTables.Of(key.Use).Families.QualificationStops.Ref(key.Use.SyntaxId, binding);
                (key.Type ? ref row.Type : ref row.Value) = value;
            }
        }

        internal bool TryGetValue((Koto Use, bool Type) key, out QualificationFact fact)
        {
            var row = key.Use.SyntaxOwner is { } table ? HirTables.In(table).Families.QualificationStops.Get(key.Use.SyntaxId, binding) : default;
            fact = key.Type ? row.Type : row.Value;
            return fact.Container is not null;
        }

        // A use without the stop is not written, so a head's publication carves no page.
        internal void Remove((Koto Use, bool Type) key)
        {
            if (this.TryGetValue(key, out _))
            {
                this[key] = default;
            }
        }
    }
}
