// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1402, CS1591 // Shared enum declaration and construction vocabulary.

/// <summary>A stable Case identity. Payload syntax is shared with storage/capability validation.</summary>
public sealed class BoundEnumCase
{
    internal BoundEnumCase(BindingSymbol symbol, BindingSymbol owner)
    {
        this.Symbol = symbol;
        this.Owner = owner;
    }

    public BindingSymbol Symbol { get; }

    public BindingSymbol Owner { get; internal set; }

    /// <summary>Gets declaration order, not a numeric discriminant or physical layout.</summary>
    public int Ordinal { get; internal set; }

    public ReadOnlySpan<Koto> Payload => ((SyntaxFormKoto)((SyntaxFormKoto)this.Symbol.Declaration).Operands[1]).Operands;
}

/// <summary>A committed construction in payload evaluation order. It is not an ownership certificate, nor a formed Type's: an acquisition
/// that carries its Type (<see cref="FormsType"/> false, PLAN G1278) publishes a valid plan whatever that Type's verdict at its formation
/// site, so a reader of a rejected program's model can read the plan of a refuted Type (HasFacts, the HIR adjust, MirBuilder's Aggregate,
/// the lints). A resting construction's plan (a payload failed, PLAN G418 (2)) holds only its completed payloads and is judged only by the
/// pass-end formation and acquisitions (CompleteEnumAcquisitions); no consumer reads it, since
/// <see cref="Binding.TryGetEnumConstruction"/> returns a resolved use's plan.</summary>
public sealed class BoundEnumConstruction
{
    private BoundArgumentOperation[] operations = [];

    public BoundEnumCase Case { get; private set; } = null!;

    public BoundType Type { get; private set; } = null!;

    public ReadOnlySpan<BoundArgumentOperation> PayloadOperations => this.operations;

    internal bool IsValid { get; set; }

    /// <summary>Gets a value indicating whether the acquisition forms its Type (PLAN G1278, SPEC 6.5.2): it inferred an own slot or an
    /// Origin, so its clause proof and its formation (CompleteEnumAcquisitions) judge that Type; otherwise its qualifier and expected Type
    /// fixed every slot and Origin, and it carries a Type their formation site judges.</summary>
    internal bool FormsType { get; private set; }

    /// <summary>Gets the construction of the enum Case value a node with the Aggregate Op makes, or null for another node.</summary>
    /// <param name="binding">The reader's Binding.</param>
    /// <param name="use">The node.</param>
    /// <returns>The construction the latest pass selected.</returns>
    internal static BoundEnumConstruction? Of(Binding binding, Koto use) => binding.TryGetEnumConstruction(use, out var construction) ? construction : null;

    internal void Set(BoundEnumCase enumeration, BoundType type, ReadOnlySpan<BoundArgumentOperation> operations, bool formsType)
    {
        this.Case = enumeration;
        this.Type = type;
        this.FormsType = formsType;
        if (this.operations.Length != operations.Length)
        {
            this.operations = new BoundArgumentOperation[operations.Length];
        }

        operations.CopyTo(this.operations);
        this.IsValid = true;
    }
}

public sealed partial class Binding
{
    private readonly EnumConstructionRows enumConstructions;

    /// <summary>Gets this pass's construction plan; failed, resting and replaced uses never expose a plan (the Resolved gate).</summary>
    /// <param name="use">The construction expression.</param>
    /// <param name="construction">The committed plan, or null if unavailable.</param>
    /// <returns>Whether a valid construction was selected in the latest pass.</returns>
    public bool TryGetEnumConstruction(Koto use, out BoundEnumConstruction? construction)
    {
        if (HirTables.State(use) == BindingState.Resolved && this.enumConstructions.TryGetValue(use, out var plan) && plan.IsValid)
        {
            construction = plan;
            return true;
        }

        construction = null;
        return false;
    }

    private static bool NeedsEnumContext(Koto node)
    {
        node = KotoHelper.UnwrapParentheses(node);
        return node is SyntaxFormKoto { Akind: KotoKind.InferredCase } || node is InvocationKoto { Method: SyntaxFormKoto { Akind: KotoKind.InferredCase } };
    }

    private static bool EnumArityMatches(int payloadCount, InvocationKoto? call)
        => payloadCount == (call is null ? 0 : PartCount(call)) && (call is null) == (payloadCount == 0);

    // SPEC 6.5.1, 6.5.2: whether an application constructs the Case its callee selected: a qualified or leading-dot Case name written
    // without generic arguments. A Case reached any other way (the value of a construction, a generic name) is not callable. The one test
    // of BindCallCore's construction branch, and of KindOp's Aggregate arm for an application, resolved or failed.
    private static bool ConstructsCase(InvocationKoto call, BindingSymbol? selected)
        => selected?.EnumCase is not null && call.Method is MemberAccessKoto or SyntaxFormKoto { Akind: KotoKind.InferredCase };

    // SPEC 6.5.2 steps 2-3, 9.7: whether a construction qualifier writes its own Type-argument list (a list or Semantics).
    private static bool WritesOwnList(Koto qualifier)
        => qualifier is TypeSemanticsKoto { Type: not null } or GenericsKoto ||
            (qualifier is SyntaxFormKoto { Akind: KotoKind.RootName } root && root.Operands.Length == 1 && UnwrapTypeSyntax(root.Operands[0]) is GenericsKoto);

    // SPEC 9.7, 9.7.1: whether a qualifier that omits its own list (OmitsOwnList) keeps an environment from its path (ConstructionTargetType): a structure, a member access,
    // or a nested Container with slots or Origins; otherwise it is the supplied Type or, open in every slot, its declaration Type.
    private static bool FormedByPath(Koto qualifier, BindingSymbol symbol)
        => symbol.Declaration is StructKoto || qualifier is MemberAccessKoto ||
            (symbol.Schema is { GenericSlots.Count: > 0 } or { Origins.Count: > 0 } && symbol.Declaration.Parent is DeclarationContainerKoto { IsRoot: false });

    // SPEC 6.5.2 steps 2-3, 9.1, 9.7: whether a construction qualifier omits its own Type-argument list, so the expected owned Type of the
    // same enum supplies it: it writes none and is no Self and no named alias, which have all their bindings (SPEC 9.1, 18.2.2; Binding publishes a
    // Self as the symbol's SelfOf).
    private bool OmitsOwnList(Koto qualifier, BindingSymbol symbol) => !WritesOwnList(qualifier) && symbol.SelfOf is null && this.NamedAliasOf(qualifier) is null;

    // SPEC 6.5.2, 9.7.2, 15.3.1, 15.4.4: whether the path of the construction `use` omits a slot of the Type that it forms, in which the slot has
    // `origin`: such a slot is inferred. It has none; or an Origin that a local's initializer infers for an omitted slot of a segment, itself or in a
    // meet, which a projection carries there (NamesOmitted); or a parameter that an open qualifier kept, on the path or in an alias's target: the
    // substitution that forms a name of a base clause below it has no image for the slot (SlotImage). The body cannot name that parameter
    // (ClassedIn) but in its own declaration (`D.E.Some(v)` in a member of D), where the path tells. Temporary: it goes once a qualifier's open slots
    // are completed before the lookup (DECISIONS R7-M745 names the PLAN row).
    private bool PathOmits(Koto use, BoundOrigin? origin)
    {
        if (origin is null || this.NamesOmitted(origin) || !this.ClassedIn(origin, this.formingBody))
        {
            return true;
        }

        var name = KotoHelper.UnwrapParentheses(use is InvocationKoto call ? call.Method! : use);
        for (name = (name as MemberAccessKoto)?.Left; name is not null && ContainerPath(name) is MemberAccessKoto { Left: { } qualifier }; name = qualifier)
        {
            if (HirTables.TypeOf(qualifier) is not { Symbol: { Schema: { } schema } container } type ||
                ReferenceEquals(HirTables.TypeOf(name)?.Symbol?.Declaration.Parent, container.Declaration))
            {
                continue; // The qualifier declares the name: its arguments are the name's, an open one null.
            }

            for (var i = 0; i < schema.Origins.Count; i++)
            {
                if ((i >= type.OriginArguments.Count || type.OriginArguments[i] is null) && ContainsOrigin(origin, schema.Origins[i].Origin))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // SPEC 6.5.2 item 2, 9.7.1, 10.8.1: the owned Type of `symbol` that an expected Type supplies to a construction qualifier (U at an
    // expected `ref/U`), or null.
    private BoundType? SuppliedOwner(BindingSymbol symbol, BoundType? expected)
        => this.ExpectedTypeOf(expected) is { Semantics: SemanticsKind.Owner } result && ReferenceEquals(result.Symbol, symbol) ? result : null;

    private BoundType? EnumQualifierType(Koto qualifier, BindingSymbol symbol, BindingScope scope, BoundType? expected)
    {
        BoundType? type;
        if (qualifier is TypeSemanticsKoto { Type: not null } || this.NamedAliasOf(qualifier) is not null || (symbol.SelfOf is not null && BracedName(qualifier) is not null))
        {
            type = this.BindType(qualifier, scope, this.TypeContext(qualifier, scope) with { SuppressOuter = true });
        }
        else if (WritesOwnList(qualifier))
        {
            // Only nested complete Type arguments carry annotations here. Enum Origin slots
            // are determined by the construction's expected Type and payloads. The written list forms the qualifier's Type (FormedTypeRows).
            FormedTypeRows.Add(qualifier, this.formingBody);
            type = this.BindTypeStructure(qualifier, scope, this.TypeContext(qualifier, scope));
        }
        else if (symbol.SelfOf is not null)
        {
            FormedTypeRows.Add(qualifier, this.formingBody);
            type = symbol.Type; // SPEC 9.1: a Self (the published SelfOf) names its declaration with all its bindings.
        }
        else
        {
            // SPEC 6.5.2 steps 2-3, 9.7: an omitted own list takes the expected owned Type of the same enum. A top-level enum is that Type
            // or, open in every slot, its declaration Type; a nested one (or a structure, which reaches here without own slots) keeps its
            // environment from the path (ConstructionTargetType).
            var supplied = this.SuppliedOwner(symbol, expected);
            type = FormedByPath(qualifier, symbol) ? this.ConstructionTargetType(qualifier, symbol, scope, supplied) : supplied ?? symbol.Type;
        }

        HirTables.WriteSymbol(qualifier, symbol);
        return type is { } formed ? Complete(qualifier, formed) : this.CompleteUntyped(qualifier, this.UntypedPart(qualifier));
    }

    // SPEC 6.5.2 step 2, 9.7.1 (PLAN G924 AF-3b, design-casepath 1): the enum Type a qualified Case construction's qualifier fixes at an
    // expected Type, read without a write: the qualifier's published Type, which the probe bound once with no expectation, where it
    // depends on no expected Type; for an omitted own list the supplied Type (top-level) or the published open reference with its own
    // arguments from the supplied Type (formed by its path, FormReference). Reads neither memberSelections nor
    // inferredConstructionTargets (C3).
    private BoundType? QualifiedEnumAt(Koto qualifier, BindingSymbol symbol, BoundType expected)
    {
        var published = HirTables.TypeOf(qualifier);
        if (!this.OmitsOwnList(qualifier, symbol) || this.SuppliedOwner(symbol, expected) is not { } supplied)
        {
            return published;
        }

        var declaration = (DeclarationContainerKoto)symbol.Declaration;
        var own = declaration.GenericParameterNodes.Count;
        if (!FormedByPath(qualifier, symbol))
        {
            return supplied;
        }

        if (published is null || own == 0)
        {
            return published;
        }

        // N3: the probe's open reference keeps the declaration's own parameters; a stale Type (a completion's) is a broken contract.
        var open = this.SelfType(symbol).Components;
        for (var i = 0; i < own; i++)
        {
            if (!ReferenceEquals(published.Components[i], open[i]))
            {
                throw new InvalidOperationException("A queried construction qualifier lost its open own arguments (InternalInvariant; PLAN G924 AF-3b).");
            }
        }

        var origins = published.OriginArguments.Count == 0 ? default : ((BoundOrigin[])published.OriginArguments).AsSpan(declaration.OriginNames.Count);
        return this.FormReference(symbol, ((BoundType[])supplied.Components).AsSpan(0, own), ((BoundType[])published.Components).AsSpan(own), origins);
    }

    // SPEC 9.7.2, 10.8.1, 15.4.4: the name of a construction, a structure's or a Case's enum, has the constructed Type `type`, whatever part of it the
    // name writes: a part that it leaves out is open or the declaration's own parameter until then. A segment that encloses it has its part of that Type;
    // one before a base clause keeps its open slot (temporary: PLAN G3752). A projection stands for a Type of its own (SPEC 8.5.2), which may be
    // nested in another Type of the container that the segment before it names: that segment stays as it is formed.
    // Where a Type argument of it still holds an Origin with no value, the Constraints of the name are judged as it is written, before it is completed
    // (temporary: PLAN G2771, until that Origin has its value).
    private void CompleteConstructionName(Koto name, BoundType type)
    {
        while (HirTables.TypeOf(name) is not null)
        {
            for (var i = 0; i < type.Components.Count; i++)
            {
                if (this.HoldsInferenceAtom(type.Components[i]))
                {
                    this.JudgeOccurrence(name, this.capabilityMode); // Its limit reads the slots that the name leaves out (InfersConditionOrigin).
                    break;
                }
            }

            Complete(name, type);
            this.CompleteLevels(name, type);
            if (ContainerPath(name) is not MemberAccessKoto { Left: { } qualifier } path || HirTables.LookupOf(path) == PathEnd.Projection || HirTables.TypeOf(qualifier) is not { } outer ||
                type.Symbol?.Declaration is not DeclarationContainerKoto declaration || !ReferenceEquals(outer.Symbol?.Declaration, declaration.Parent))
            {
                return;
            }

            (name, type) = (qualifier, this.WithOrigins(outer, outer.Origin, ((BoundOrigin[])type.OriginArguments).AsSpan(declaration.OriginNames.Count)));
        }
    }

    private BindingSymbol? InferredCase(SyntaxFormKoto reference, BindingScope scope, BoundType? expected)
    {
        if (expected is null && this.MissingExpectationCause(reference) is { } cause)
        {
            this.CompleteDependent(reference, cause);
            return null;
        }

        // SPEC 10.2, 10.8.1: the expected enum of a contextual Case at `ref/U` is U's.
        if (this.CaseAt(reference, scope, this.ExpectedTypeOf(expected), out var missing) is not { } member)
        {
            _ = missing == BindingRequirement.MissingType ? this.RecordPending(reference, missing, []) : this.Record(reference, missing, []);
            return null;
        }

        var name = (IdentifierNameKoto)reference.Operands[0];
        HirTables.WriteSymbol(name, member);
        HirTables.WriteSymbol(reference, member);
        Complete(name, BoundType.Unit);
        return member;
    }

    // SPEC 6.5.2: the Case that a contextual `.Name` names in the expected Type, a lookup that writes no node (InferredCase publishes
    // it). Null with why there is none: MissingType when the expected Type is no owned enum Type, MissingName when that enum has no
    // such Case.
    private BindingSymbol? CaseAt(SyntaxFormKoto reference, BindingScope scope, BoundType? expected, out BindingRequirement missing)
    {
        missing = BindingRequirement.MissingType;
        if (expected is not { Semantics: SemanticsKind.Owner, Symbol.Declaration: EnumKoto } || reference.Operands.Length != 1 || reference.Operands[0] is not IdentifierNameKoto name)
        {
            return null;
        }

        missing = BindingRequirement.MissingName;
        return this.LookupMember(expected, name.IdentifierName, scope, LookupRole.EnumCase).Member;
    }

    // SPEC 6.5.2: what a Case reference names where it is published: the Case its lookup selected, and for a qualified reference the
    // declaring Type that lookup recorded, for a contextual one the expected Type (U at an expected `ref/U`, SPEC 10.8.1).
    private ConstructionTarget PublishedTarget(Koto reference, BindingSymbol symbol, BoundType? expected)
        => new(symbol, reference is MemberAccessKoto access && this.memberSelections.TryGetValue(access, out var selection) ? selection.DeclaringType : this.ExpectedTypeOf(expected));

    // SPEC 6.5.1, 6.5.2 (design-casepath 2.2 step 2): whether a referenced Case takes a construction's arguments: no labelled argument, its
    // arity, its and its enum's declarations not invalid, a qualified reference's member on the Type side and every payload Type
    // bound. E-free; the publisher's TypeMismatch otherwise, whose input `failed` is where the test that refused read one (SPEC 23.1.2): an
    // argument at which the parser lost the list (the arity is then its guess), an invalid declaration, a payload Type that did not form.
    private bool CaseTakes(Koto reference, BindingSymbol symbol, InvocationKoto? call, out Koto? failed)
    {
        var enumeration = symbol.EnumCase!;
        var payload = enumeration.Payload;
        failed = null;
        for (var i = 0; call is not null && i < PartCount(call); i++)
        {
            if (call.GetArgumentLabel(i) is not null)
            {
                return false;
            }
        }

        if (!EnumArityMatches(payload.Length, call))
        {
            failed = call is null || payload.Length == 0 ? null : GuessedPart(call, payload.Length); // A payload-free Case takes no parentheses.
            return false;
        }

        failed = HirTables.State(symbol.Declaration) == BindingState.Invalid ? symbol.Declaration
            : HirTables.State(enumeration.Owner.Declaration) == BindingState.Invalid ? enumeration.Owner.Declaration : null;
        if (failed is not null || (reference is MemberAccessKoto member && this.MemberSideOf(member) != MemberSide.Type))
        {
            return false;
        }

        for (var i = 0; i < payload.Length; i++)
        {
            if (HirTables.TypeOf(payload[i]) is null)
            {
                failed = payload[i];
                return false;
            }
        }

        return true;
    }

    // SPEC 6.5.2 item 2, 10.8, 10.8.1 (DECISIONS BU-2 U5; design-casepath 2.2 step 3): the slots a construction's qualifier and expected
    // Type fix before any evidence: the owner's components (an inferred qualifier's own slots left open), then every slot still open and
    // the Origins from the expected Type, an owned Type of the enum (none at no expected Type or Never). A qualifier's explicit argument
    // is kept and the expected Type fills only the open slots; the result's fit judges the kept argument (a structure or Semantics
    // difference is its Type mismatch, an Origin-only difference its Origin relation). False when the expected Type is no owned Type of
    // the enum or too short.
    private bool FixConstructionSlots(in ConstructionTarget target, bool inferred, BoundType? expected, SlotFrame frame, BoundOrigin[] origins)
    {
        var enumeration = target.Case.EnumCase!;
        var declaration = (EnumKoto)enumeration.Owner.Declaration;
        var slots = HirTables.Symbol(declaration)!.Schema!.GenericSlots.Count;
        if (target.Owner is { } owner)
        {
            for (var i = 0; i < Math.Min(slots, owner.Components.Count); i++)
            {
                if (!OpenConstructionSlot(declaration, owner, inferred, i))
                {
                    frame.SetType(i, owner.Components[i]);
                }
            }

            // SPEC 6.5.2, 9.7.2: the qualifier's Type keeps its Origins, the enum's own and those of the Containers that enclose it, as it keeps
            // its Type arguments; only a slot that the path omits is inferred (15.3.6).
            for (var i = 0; i < owner.OriginArguments.Count; i++)
            {
                if (!this.PathOmits(frame.Node, owner.OriginArguments[i]))
                {
                    origins[i] = owner.OriginArguments[i];
                }
            }
        }

        if (expected is null || ReferenceEquals(expected, BoundType.Never))
        {
            return true;
        }

        if (IsOpenAtom(expected))
        {
            // Binding.OpenSlots (SPEC 10.8.1, 10.5.1; design v3-A 11.8.7 B1): an atom is no owner Type of the declaration, so it fills
            // nothing and holds against the result; each own slot left unbound is its open atom at the next owner level while the outer
            // candidates are compared (as OpenType forms a call's), so a payload is checked at it as at any unbound slot.
            for (var i = 0; i < slots; i++)
            {
                if (frame.Types[i] is null)
                {
                    frame.SetType(i, this.types.OpenSlot(HirTables.Symbol(declaration)!.Schema!.GenericSlots[i].Symbol, this.infer.OwnerCount));
                }
            }

            return true;
        }

        if (ExpectedConstructionOrigins(expected, enumeration.Owner) is not { } supplied || expected.Components.Count < slots)
        {
            return false;
        }

        for (var i = 0; i < slots; i++)
        {
            if (frame.Types[i] is null)
            {
                frame.SetType(i, expected.Components[i]);
            }
        }

        for (var i = 0; i < Math.Min(HirTables.Symbol(declaration)!.Schema!.Origins.Count, supplied.Count); i++)
        {
            origins[i] ??= supplied[i];
        }

        return true;
    }

    // SPEC 6.5.2, 9.7.2, 15.6.4: the occurrence at which a construction's solve reads the enum's clauses, formation and payloads, as a member's
    // call does at its declaring Type (CallSubstitution.Declaring): the Origins of the enclosing Containers are the construction's (`origins`), the
    // enum's own its own parameters, the variables of the solve. Null where no enclosing Container has an Origin.
    private BoundType? ConstructionOccurrence(BindingSymbol enumeration, BoundOrigin[] origins)
    {
        var (own, count) = (((EnumKoto)enumeration.Declaration).OriginNames.Count, enumeration.Schema!.Origins.Count);
        if (own == count)
        {
            return null;
        }

        var self = this.SelfType(enumeration);
        return this.WithOrigins(self, null, [.. ((BoundOrigin[])self.OriginArguments).AsSpan(0, own), .. origins.AsSpan(own, count - own)]);
    }

    // SPEC 6.5.2: the constructed Type of an enum from its solved slots and Origins.
    private BoundType FormConstruction(BindingSymbol enumeration, SlotFrame frame, BoundOrigin[] origins)
    {
        var schema = enumeration.Schema!;
        var slots = schema.GenericSlots.Count;
        return this.types.Intern(slots == 0 ? BoundTypeKind.Nominal : BoundTypeKind.Constructed, enumeration, SemanticsKind.Owner, frame.Types[..slots]!, originArguments: origins.AsSpan(0, schema.Origins.Count));
    }

    // SPEC 6.5.2, 10.5.1, 10.2 (PLAN G924 AF-3b; design-casepath 2): whether a Case construction that awaits its call checks at an
    // expected Type, as a query that writes nothing (Binding.ArgumentKinds.Checked): at the construction's expected result (U at
    // `ref/U`, 10.8.1) its target (CaseAt, QualifiedEnumAt), its arguments (CaseTakes), its result formed from the fixed slots
    // (FixConstructionSlots, FormConstruction) and fitted structurally, and each payload fitted at its payload Type (PartTypeIn,
    // FitArgumentPart: a payload awaiting its own call recurses through the memo). Origin relations, the payloads' own errors and the
    // Constraints are judged by the selected candidate's completion (SPEC 10.1, 15.6.1). A Case construction is an owner value.
    private CheckedVerdict FitConstructionAt(Koto node, BoundType expected, BindingScope scope)
    {
        var result = this.ExpectedTypeOf(expected);
        var call = node as InvocationKoto;
        var reference = KotoHelper.UnwrapParentheses(call is null ? node : call.Method!); // Written parts only: a call without a callee is no argument part.
        var target = reference switch
        {
            SyntaxFormKoto { Akind: KotoKind.InferredCase } contextual when this.CaseAt(contextual, scope, result, out _) is { } member => new ConstructionTarget(member, result),
            MemberAccessKoto qualified when HirTables.Symbol(qualified) is { EnumCase: not null } && HirTables.Symbol(qualified.Left) is { } enumeration =>
                new ConstructionTarget(HirTables.Symbol(qualified)!, this.QualifiedEnumAt(qualified.Left, enumeration, result)),
            _ => default(ConstructionTarget?),
        };
        var query = this.BeginSelectionQuery(); // A payload's fit may defer an acquisition or query its own parts.
        try
        {
            var misfit = ComponentPath.AtShape; // SPEC 6.5.2: the Case does not resolve in the Type's enum or take its arguments.
            if (target is not { } found || !this.CaseTakes(reference, found.Case, call, out _) || !this.FitsConstructionAt(found, call, result, scope, node, out misfit))
            {
                return new(CallSelection.NoneApplicable, default, Selection: CallSelection.NoneApplicable, Misfit: misfit);
            }

            var (selection, below) = this.UnprovenWaiting() is { } unproven ? (CallSelection.Unproven, unproven.Unproven) : default;
            return new(null, OwnsResult: true, reference is MemberAccessKoto ? found.Owner : null, selection, below);
        }
        finally
        {
            this.EndSelectionQuery(query);
        }
    }

    // The result and payload steps of FitConstructionAt, over a rented frame returned before it returns: `misfit` the components down to
    // a failing payload's failure, within its slot of the enum (PayloadSlot), else none (the formed result's own). The waiting parts the
    // payloads' fits meet are kept (FitArgumentPart) within their payload's slot, for the obligations below the Case (UnprovenWaiting).
    private bool FitsConstructionAt(in ConstructionTarget target, InvocationKoto? call, BoundType result, BindingScope scope, Koto use, out ComponentPath misfit)
    {
        misfit = default;
        var enumeration = target.Case.EnumCase!;
        var schema = enumeration.Owner.Schema!;
        var frame = this.infer.Rent(schema.GenericSlots.Count, use, scope);
        var origins = this.originScratch.Rent(schema.Origins.Count);
        Array.Clear(origins, 0, schema.Origins.Count);
        try
        {
            if (!this.FixConstructionSlots(target, inferred: false, result, frame, origins))
            {
                return false;
            }

            var formed = this.FormConstruction(enumeration.Owner, frame, origins);
            if (!this.FitsType(formed, result) && !this.FitsStructurallyAt(formed, result, use, out _))
            {
                return false;
            }

            for (var i = 0; i < enumeration.Payload.Length; i++)
            {
                var source = PartAt(call!, i);
                var met = this.waitingParts.Count;
                var fit = this.PartTypeIn(enumeration.Payload[i], formed, scope) is { } stored
                    ? this.FitArgumentPart(source, this.ReadHolder(stored), scope, source.Location, out _) : CandidateApplicability.Pending;
                var index = PayloadSlot(formed, enumeration, i);
                this.WaitingWithin(met, index);

                // Only a misfit fails the check (Rd1); a payload whose Type is not yet known (Pending), or whose declared Type failed
                // here, keeps it, as at a call argument.
                if (fit == CandidateApplicability.Inapplicable)
                {
                    misfit = index >= 0 ? this.argumentMisfit.Within(index) : default;
                    return false;
                }
            }

            return true;
        }
        finally
        {
            this.originScratch.Return(origins, clearArray: true);
            this.infer.Return(frame);
        }
    }

    private BoundType? BindEnumConstruction(Koto use, Koto reference, in ConstructionTarget target, InvocationKoto? call, BindingScope scope, BoundType? expected)
    {
        if (call is not null)
        {
            HirTables.WriteHolderWrite(call, false); // SPEC 5.7: each binding writes the fact, false until its judgment (CompletePayloads).
        }

        var symbol = target.Case;
        var enumeration = symbol.EnumCase!;
        if (reference is MemberAccessKoto && expected is not null && this.dependentChecks.TryGetValue((SourceRef.Written(use), expected), out var queried) &&
            queried.Owner is { } queriedOwner && !ReferenceEquals(queriedOwner, target.Owner))
        {
            // design-casepath B4: the query of this qualified construction at this expected Type fixed another enum Type than its
            // publisher reaches: a broken contract between the two, never a second answer.
            return this.Record(use, BindingRequirement.Internal, []);
        }

        expected = this.ExpectedTypeOf(expected); // SPEC 10.2, 10.8.1: a Case construction is an owner value; its expected result at `ref/U` is U.
        var declaration = (EnumKoto)enumeration.Owner.Declaration;
        var payload = enumeration.Payload;
        var count = call is null ? 0 : PartCount(call);
        if (!this.CaseTakes(reference, symbol, call, out var failed))
        {
            return this.Record(use, BindingRequirement.TypeMismatch, this.FailedInput(failed) is { } input ? [input] : []);
        }

        var owner = target.Owner;
        var inferred = reference is MemberAccessKoto qualified && this.inferredConstructionTargets.Contains(qualified.Left);
        var slots = HirTables.Symbol(declaration)!.Schema!.GenericSlots.Count;
        var originCount = CallOriginCount(declaration);
        var frame = this.infer.Rent(slots, use, scope);
        var origins = this.originScratch.Rent(2 * originCount); // The construction's, then those fixed before any evidence (SlotSolution.Given).
        var operations = this.argumentOperationScratch.Rent(count);
        var settled = this.RentSlotSet(count);
        var adapted = this.typeScratch.Rent(count);
        var rows = this.rowScratch.Rent(count);
        var childSlice = this.indexScratch.Rent(2);
        var mapping = this.indexScratch.Rent(count); // SPEC 6.5.1: payload i is input i (no name, default or variadic form).
        var kept = this.inferenceScratch.Rent(1);
        var childBase = this.childRows.Count;
        var positionBase = this.positionOperations.Count;
        Array.Clear(origins, 0, 2 * originCount);
        for (var i = 0; i < count; i++)
        {
            mapping[i] = i;
        }

        try
        {
            if (!this.FixConstructionSlots(target, inferred, expected, frame, origins))
            {
                return this.Record(use, BindingRequirement.TypeMismatch, []);
            }

            // SPEC 6.5.2 step 2, 9.7.1, 10.8: the slots the qualifier and the expected Type fix before any evidence; each payload's adaptation
            // reads them. An inferred qualifier fixes its environment and leaves its own slots open, each as its own parameter (FixedSlots);
            // otherwise the qualifier and the expected Type each supply every slot (SPEC 8.1.3); none fixed is no Types. A slot or an Origin
            // they leave open is inferred, so the acquisition forms its Type (BoundEnumConstruction.FormsType; an open Origin slot below).
            // An own slot left open is marked in the frame here, where it is decided (SlotFrame.OpenMarks, R7-M40); the fixed bindings and
            // lengths are the frame's (SlotFrame.FixedTypes, FixedLengths).
            var anyFixed = false;
            var forms = false;
            for (var i = 0; i < slots; i++)
            {
                var open = frame.Types[i] is null && inferred;
                frame.SetFixedType(i, open ? owner!.Components[i] : frame.Types[i]);
                frame.SetFixedLength(i, frame.Lengths[i]);
                if (open)
                {
                    frame.SetOpen(i);
                }

                anyFixed |= frame.Types[i] is not null;
                forms |= frame.Types[i] is not { } fixedSlot || IsOpenAtom(fixedSlot);
            }

            origins.AsSpan(0, originCount).CopyTo(origins.AsSpan(originCount));
            for (var i = 0; i < originCount; i++)
            {
                forms |= origins[i] is null;
                if (i >= declaration.OriginNames.Count)
                {
                    origins[i] ??= this.CallRegion(use, i); // No variable of the solve (ConstructionOccurrence): the region of OpenUnsolvedOrigins, before it.
                }
            }

            var solution = this.Solution(use, call, enumeration, scope, frame, origins);
            solution.Fixed = new(declaration, anyFixed ? frame.FixedTypes[..slots] : default, frame.FixedLengths[..slots]) { Open = frame.OpenMarks[..slots] };
            solution.Rows = rows.AsSpan(0, count);
            solution.Mapping = mapping.AsSpan(0, count);
            solution.ChildSlice = ResetSlice(childSlice);
            solution.Kept = kept.AsSpan(0, 1);
            solution.Given = origins.AsSpan(originCount, declaration.OriginNames.Count);
            if (!this.SolveConstruction(use, payload, ref solution, expected, ref settled, ref forms))
            {
                return null;
            }

            if (!solution.IsComplete())
            {
                // SPEC 10.8, 23.1.2: an unbound slot is the construction's own record; its waiting payloads depend on it.
                if (call is not null)
                {
                    this.MarkWaitingHeaders(call);
                }

                return this.RecordPending(use, BindingRequirement.MissingType, call is not null && this.FailedInput(this.FirstFailedPart(call)) is { } input ? [input] : []);
            }

            // SPEC 15.6.4 steps 1, 3, 15.3.6 (J2; PLAN G2808 piece 3): as every call's judgment, the openings of its solve (SolveCallOrigins)
            // become the region graph's records before its relations (RecordOpenings, JudgeSelectedCall's first step), and its regions are fixed
            // after its last relation, its own clauses' (FixCallRegions, below).
            this.RecordOpenings(use, solution);
            var result = this.FormConstruction(enumeration.Owner, frame, origins);
            if (expected is not null && !this.FitsType(result, expected))
            {
                // SPEC 15.6.1, 10.8: a construction that fits only structurally fails in its Origin relations, never as a Type mismatch, its
                // pair layers read at the use's scope; a Function component's failed contract is the construction's contract record, whose
                // fact its walk gives, else the structural walk's failure. Both are the fit's one writer's (FailMismatch: a fit whose walk
                // held a rested side and failed nowhere else, its failure none, rests, 8.3.3 Limits).
                if (!this.FitsStructurallyAt(result, expected, use, out var structural))
                {
                    var decided = !this.FitsTypeAt(result, expected, use, out var contract) && contract.IsCondition ? contract : structural;
                    return this.FailMismatch(use, use, result, expected, decided);
                }

                if (!this.FitsValueAt(result, expected, use, out var failure))
                {
                    return this.FailMismatch(use, use, result, expected, failure);
                }
            }

            // SPEC 23.1.2, 10.8 (PLAN G418 (2), DECISIONS BU-96): a failed payload stops the payloads after it (PLAN G262 F2), not the
            // judgments over the solution SolveConstruction fixed, since completing a payload fills no slot: the completed payloads'
            // premises, the Constraints and the plan's formation are judged, and then the construction rests on the payload's record.
            var completed = this.CompletePayloads(use, payload, result, scope, operations, adapted, settled);

            // SPEC 15.6.4 step 3: the call's walk over the instantiated inputs, each payload by its rows (JudgePositionRows) where it has
            // child rows, else by its contribution (RequireInputPremises; R4, DECISIONS BU-104).
            var done = 0;
            for (; done < count && operations[done].Source is { } source; done++)
            {
                this.ChildGroup(solution, done, out var childStart, out var childEnd);
                if (childStart != childEnd)
                {
                    this.JudgePositionRows(source, rows[done] with { Type = operations[done].ParameterType }, solution, solution.Pairs, solution.OriginInference);
                }
                else
                {
                    this.RequireInputPremises(source, HirTables.TypeOf(payload[done])!, solution.Pairs, operations[done].ParameterType!, adapted[done], this.OwnContribution(source), solution.Binder, solution.OriginInference, call: null);
                }

                this.SupplyInput(HirTables.TypeOf(payload[done])!, solution.Pairs, operations[done].ParameterType!, source, solution.Binder, solution.OriginInference); // The value holds it.
            }

            if (forms)
            {
            this.FormOwnClauses(result, use, stated: true); // SPEC 15.6.4 step 3: the Enum's own clauses.
            }

            if (call is not null)
            {
                this.FixCallRegions(call, result, null, operations.AsSpan(0, done), []);
            }

            if (forms)
            {
                this.RequireSlotSolutions(solution, use); // SPEC 15.6.4 step 3 (PLAN G2225): owed, checked against the fixed solution, as a call's.
            }

            // A construction that holds its own record (a payload's Type mismatch or acquisition) has no second one: R7-E1's one record
            // per node, whose removal removes this gate (PLAN G418).
            if (!completed && this.RecordedFailure(use) != BindingRequirement.None)
            {
                return null;
            }

            // PLAN G1278: an acquisition judges the Enum's clauses only where it forms its Type; else it carries a Type its site judges.
            Span<BoundOrigin> single = [BoundOrigin.Static];
            var proof = forms ? this.CheckConstraints(declaration.ConstraintNodes, OccurrenceOf(result, single), scope, use) : ConstraintProof.Proven;
            if (proof != ConstraintProof.Proven)
            {
                return proof == ConstraintProof.Unknown ? this.FailUnprovenConstraint(use, this.TakeUnknownFact(), BindingState.Unresolved) : this.RecordConstraint(use, proof, [], BindingState.Invalid);
            }

            if (!this.enumConstructions.TryGetValue(use, out var plan))
            {
                EnumConstructionRows.Slot(use) = plan = new();
            }

            // A resting construction's plan holds its completed payloads: its formation (the Origin clauses) and their acquisitions are
            // judged as every plan's (CompleteEnumAcquisitions), and no consumer reads it (TryGetEnumConstruction reads a resolved use's).
            plan.Set(enumeration, result, operations.AsSpan(0, done), forms);
            if (!completed)
            {
                return null;
            }

            if (call is not null)
            {
                HirTables.WriteCallStorage(call, null);
            }

            if (reference is MemberAccessKoto { Left: { } name })
            {
                this.CompleteConstructionName(name, result);
            }

            HirTables.WriteSymbol(reference, symbol);
            HirTables.WriteSymbol(use, symbol);
            Complete(reference, result);
            return Complete(use, result);
        }
        finally
        {
            this.rowScratch.Return(rows, clearArray: true);
            this.ReturnInferences(kept, 1);
            this.indexScratch.Return(mapping);
            this.indexScratch.Return(childSlice);
            this.childRows.RemoveRange(childBase, this.childRows.Count - childBase);
            this.positionOperations.RemoveRange(positionBase, this.positionOperations.Count - positionBase);
            this.typeScratch.Return(adapted, clearArray: true);
            this.argumentOperationScratch.Return(operations, clearArray: true);
            this.ReturnSlotSet(settled);
            this.originScratch.Return(origins, clearArray: true);
            this.infer.Return(frame);
        }
    }

    // SPEC 6.5.2 item 2, 10.8.1, 10.5.1: a Case construction's own slots after those its qualifier and expected Type fix. A payload whose
    // payload Type those fixed slots settle (`settled`) is bound only at it, on completion; every other payload is prepared as an argument
    // is and is evidence by its kind (SlotSolution.InferArgument). Under the argument probe a construction with a slot that no evidence
    // binds waits; otherwise the parts' own Types apply step by step (OwnTypeSteps: the literals' defaults, then the waiting nested
    // calls) to the slots that neither evidence nor a waiting callable at an F binds (SPEC 10.5, TakeWaiting), and are evidence once
    // applied, each step over the slots the steps before it left unsolved. Once every other slot is bound, the waiting callables at an
    // F are completed with S and are evidence (SPEC 10.5.4), as a call's are after selection: once the Origins are solved, so that S and the enum's own
    // clauses, which are proven after it, are read at the same ones. False when the construction is complete: failed or waiting.
    private bool SolveConstruction(Koto use, ReadOnlySpan<Koto> payload, ref SlotSolution solution, BoundType? expected, ref SlotSet settled, ref bool forms)
    {
        for (var i = 0; i < payload.Length; i++)
        {
            // Before any evidence the frame holds exactly the fixed bindings, an open slot unbound: a payload is settled when they complete it.
            if (solution.FrameType(HirTables.TypeOf(payload[i])!) is { } fixedType &&
                !this.LacksImage(fixedType, solution.SlotOwner, solution.Origins.Slice(0, solution.OriginCount)))
            {
                settled.Add(i);
                _ = this.RecordsWaitingForm(PartAt(solution.Call, i).Node!); // Recorded as a named call's argument is (P1), unbound.
            }
            else if (!this.PrepareArgument(PartAt(solution.Call, i), solution.Scope, default, callableContext: true))
            {
                this.CompleteUntyped(use, PartAt(solution.Call, i).Node); // The payload's own failure, on which the construction rests.
                return false;
            }
        }

        var unsolved = this.RentSlotSet(CallSlotCount(solution.Binder));
        var left = this.RentSlotSet(CallSlotCount(solution.Binder));
        var solved = this.RentSlotSet(payload.Length);
        var sources = this.RentSlotSet(solution.First(5)); // The sources still open (SettleSources).
        (solution.WholesFrom, solution.OwnTypesFrom) = (this.wholes.Count, this.ownTypes.Count);
        try
        {
            if (!this.InferPayloads(use, payload, ref solution, settled, ref sources, false))
            {
                return false;
            }

            if (solution.IsComplete())
            {
                this.SolveConstructionOrigins(use, ref solution, expected, ref forms);
                return true;
            }

            this.UnsolvedSlots(solution.Call, solution.Signature, solution.Types, solution.Lengths, solution.Mapping, ref unsolved);

            // SPEC 10.5.1 (D4): at a classified position a construction waits while its result, which holds all its slots, holds one
            // that neither evidence nor a waiting callable fixes, as a nested call does.
            if (solution.ResultHoldsUnsolved() && this.DeferNestedCall(use, expected, solution.AloneType()))
            {
                this.CompleteUntyped(use, solution.Call);
                return false;
            }

            solution.LeaveUnbound(ref left);
            foreach (var row in OwnTypeSteps)
            {
                if (unsolved.IsEmpty)
                {
                    break;
                }

                if (solution.DefaultArguments(row, out _) is { } misfit)
                {
                    this.CompleteDependent(use, misfit); // SPEC 12.3: the literals' own records, on which the construction rests.
                    return false;
                }

                // The late pass with the own Types applied so far, over the slots still unsolved.
                if (!this.InferPayloads(use, payload, ref solution, settled, ref sources, true))
                {
                    return false;
                }

                if (solution.IsComplete())
                {
                    this.SolveConstructionOrigins(use, ref solution, expected, ref forms);
                    return true;
                }

                this.UnsolvedSlots(solution.Call, solution.Signature, solution.Types, solution.Lengths, solution.Mapping, ref unsolved);
            }

            if (!unsolved.IsEmpty)
            {
                return true;
            }

            this.SolveConstructionOrigins(use, ref solution, expected, ref forms);
            for (var i = 0; i < payload.Length; i++)
            {
                if (!solution.IsOpen(HirTables.TypeOf(payload[i])!))
                {
                    solved.Add(i); // It holds no F: its evidence is in the solve.
                }

                var taken = this.TakeWaiting(PartAt(solution.Call, i), HirTables.TypeOf(payload[i])!, solution.SlotOwner, solution);
                if (!taken)
                {
                    this.CompleteUntyped(use, PartAt(solution.Call, i).Node); // The callable's own failure, on which the construction rests.
                    return false;
                }
            }

            // This pass binds F alone: S was formed at the solved Origins, and each payload is judged at them by its own fit (CompletePayloads).
            var origins = solution.Origins[..solution.OriginCount];
            var solvedOrigins = this.originScratch.Rent(origins.Length);
            origins.CopyTo(solvedOrigins);
            var inferred = this.InferPayloads(use, payload, ref solution, solved, ref sources, false);
            solvedOrigins.AsSpan(0, origins.Length).CopyTo(origins);
            this.originScratch.Return(solvedOrigins, clearArray: true);
            solution.Contribute(); // F's rows.
            return inferred;
        }
        finally
        {
            this.wholes.RemoveRange(solution.WholesFrom, this.wholes.Count - solution.WholesFrom);
            this.ownTypes.RemoveRange(solution.OwnTypesFrom, this.ownTypes.Count - solution.OwnTypesFrom);
            this.ReturnSlotSet(sources);
            this.ReturnSlotSet(solved);
            this.ReturnSlotSet(left);
            this.ReturnSlotSet(unsolved);
        }
    }

    // SPEC 15.6.4 steps 1, 3, 15.3.6 (Rule C; J2, PLAN G2808 piece 3): the call's solve of the construction's Origins, which the enum's
    // clauses and each leaf row's premises over its payload's instantiated sub-Type bound (CollectPositionPremises; PLAN G1115), through
    // the one step list of a call's solve, J2's opening included (SolveCallOrigins), as SolveLate's for a candidate. Evidence that
    // carries an Origin began the inference (InferAdapted); without it or a Signature row nothing bounds them. An own slot that is fixed
    // already (SlotSolution.Given) is a variable with that value, so the clauses, the evidence and the premises are judged at it.
    // A construction is a call (F1, DECISIONS R4-M164 U4): its one solve, once each slot but a waiting callable's F is bound. An expected Type gives
    // every Origin but a slot variable's. `forms`: the acquisition forms the Type, as a slot variable's value makes it.
    private void SolveConstructionOrigins(Koto use, ref SlotSolution solution, BoundType? expected, ref bool forms)
    {
        solution.OpenSlotVariables(); // G1128: before the rows read the slots.
        solution.Contribute();
        this.RetainChildRows(ref solution); // R3: the payloads' composition, before their completion.
        var slotted = solution.OriginInference?.SlotVariableCount > 0; // G1128 R1.3 (e) 2, as SolveLate's.
        forms |= slotted;
        if (expected is null || ReferenceEquals(expected, BoundType.Never) || slotted)
        {
            this.CollectPositionPremises(ref solution);
            solution.BeginDeclaredInference(); // The enum's clauses bound and close its Origins with no evidence too, as a callee's (SolveLate).
            for (var i = 0; solution.OriginInference is { } inference && i < solution.Given.Length; i++)
            {
                if (solution.Given[i] is { } value)
                {
                    var variable = HirTables.Symbol(solution.Binder)!.Schema!.Origins[i].Origin;
                    inference.Given.Add(variable, value);
                    AddStaticClause(inference.StaticClauses, variable, value, false, null); // One at `static` closes the clauses over it.
                }
            }

            this.SolveCallOrigins(ref solution); // The payload walk and the Type-formation check judge what it gives.
        }

        // SPEC 6.5.2, 15.3.6 (O-1054 (L)): as every call's, an Origin the solve leaves unsolved (neither the expected Type, a payload nor
        // the enum's clauses determine it) is, in an executable body, the construction's own region, never static (OpenUnsolvedOrigins),
        // keyed by the construction: the call that RecordOpenings and FixCallRegions read, or a payload-free Case's member or leading-dot
        // node. A stored Property's initializer and a default value are executable bodies for their own regions (O-1066 (B)).
        this.OpenUnsolvedOrigins(use, solution.Origins[..solution.OriginCount], []);
    }

    // SPEC 15.6.4 step 3, 10.8 (PLAN G2242): what the enum's formation needs beside its clauses, its rows and the conditions of the conformances
    // that it uses as evidence, shortens the construction's own Origins, as a struct's does (JoinOwnerBounds); one on a Type parameter's
    // Origins bounds none (O-831 (B)). The construction owes the same list (FormOwnClauses).
    private void CollectFormationBounds(OriginInference inference, InvocationKoto call, in CallSubstitution pairs)
    {
        var self = pairs.Declaring ?? this.SelfType(HirTables.Symbol(inference.Binder)!);
        for (var (i, rows) = (0, this.BoundingEvidence(self, inference.Binder, pairs, call, default)); i < rows?.Count; i++)
        {
            this.BoundOrigins(inference, (rows[i].Longer, false, rows[i].Shorter, false), rows[i].Equality, result: false, rows[i].Cases);
        }

        var cursor = ClausesOf(self);
        while (this.NextClause(self, ref cursor, call, default, out var clause))
        {
            if (this.FormationOf(cursor) is not null && !BoundsNone(clause.Longer, clause.Shorter))
            {
                this.BoundOrigins(inference, (clause.Longer, false, clause.Shorter, false), clause.Equality, result: false, clause.Cases);
            }
        }
    }

    // SPEC 10.8: each payload but a settled one is evidence by its kind, in the early or the late pass, beside the payloads still open
    // (SettleSources); a payload that refutes the slots is the construction's Type mismatch.
    private bool InferPayloads(Koto use, ReadOnlySpan<Koto> payload, ref SlotSolution solution, SlotSet settled, ref SlotSet sources, bool late)
    {
        solution.Late = late;
        solution.OpenArguments(ref sources, late ? 2 : 0, settled);
        var inferred = this.SettleSources(ref solution, ref sources, out _);
        for (var i = 0; inferred && i < payload.Length; i++)
        {
            inferred = settled.Contains(i) || this.TakeWaiting(PartAt(solution.Call, i), HirTables.TypeOf(payload[i])!, solution.SlotOwner, new WrittenHeaders(solution));
        }

        if (!inferred)
        {
            this.RecordNumbered(use, BindingRequirement.TypeMismatch, []); // Numbered, as a payload's below: the construction's own fit may have recorded a mismatch with its sides here.
        }

        return inferred;
    }

    // SPEC 6.5.2, 10.5.1, 10.2: each payload in source order fits its decided payload Type as an argument does (a settled one is bound at
    // it instead), is completed at it (ErasePart where a Closure or Function Item completes at a Function Type: the conversion, by the
    // Types it completes, as CompleteValueCallPart's, never by a fit's operation; ArgFlow ruling 181) and adapted to it. The
    // construction judges the fit once: a misfit is its Type mismatch, one only in Origin relations fails at the payload (SPEC 15.6.1),
    // and a bare Place without a plan names its required spelling (SPEC 6.5.2) beside the fit's record (SPEC 23.1.2); a payload's own
    // failure while bound (PartFailed, as at a call argument; an erasure's Owned failure is its value's, DECISIONS BU-107) is its record,
    // on which the construction rests. False at the first failing payload: the payloads after it are not completed (PLAN G262 F2, R7-E1)
    // and keep no operation, those before it keep theirs, and no slot is filled.
    private bool CompletePayloads(
        Koto use,
        ReadOnlySpan<Koto> payload,
        BoundType result,
        BindingScope scope,
        BoundArgumentOperation[] operations,
        BoundType?[] adapted,
        SlotSet settled)
    {
        var writes = false;
        for (var i = 0; i < payload.Length; i++)
        {
            var source = PartAt((InvocationKoto)use, i).Node!;
            if (this.PartTypeIn(payload[i], result, scope) is not { } stored)
            {
                this.CompleteUntyped(use, payload[i]); // SPEC 23.1.2: a declared Type that failed here (KeptType) has its own record, on which the construction rests.
                return false;
            }

            var type = this.ReadHolder(stored); // SPEC 5.7: a Case holding `raw{own}` is constructed through no dereference.

            // SPEC 10.5.1: a payload checked against the expected Type that a probe prepared (a nested call or Case awaiting its call) is
            // checked at its payload Type, settled or not; any other settled payload is bound at it below (its independent binding with
            // no expected Type would publish other Origins: Kimi's `.Ok(WriteWindow.init(..))`, AF-3b phase 2).
            // A payload whose fit fails at a part checked against its Type (a failed check: the part's own resolution there has no
            // applicable candidate or is ambiguous) is bound at it, where that failure is its own record, on which the construction
            // rests (SPEC 23.1.2, rule W; ArgFlow ruling 152 C3); any other misfit is the construction's Type mismatch.
            var fit = settled.Contains(i) && this.AwaitedKind(source) is not (PartKind.Call or PartKind.Case) ? CandidateApplicability.Applicable
                : this.FitArgument(source, type, scope, source, out _);
            if (this.TakeTrialChecked(use) is not null && fit == CandidateApplicability.Inapplicable)
            {
                fit = CandidateApplicability.Applicable;
            }

            if (fit is CandidateApplicability.Inapplicable or CandidateApplicability.Pending)
            {
                this.RecordNumbered(use, BindingRequirement.TypeMismatch, []);
                return false;
            }

            this.acquisitionFailure = null;
            var completed = fit == CandidateApplicability.Error ? null : this.PropagateBound(source, type) ?? this.BindNode(source, scope, type);

            // SPEC 5.7 Writing a Field, 23.1.2 (DECISIONS R7-M195): the construction writes each payload's layers, so one putting a pointer
            // in a layer makes it need an unsafe context (JudgeHolderWrite at the construction, its first such payload deciding; a payload
            // that is no layer writes none, a failed part being no evidence: WritesHolder).
            if (!writes)
            {
                writes = this.JudgeHolderWrite(stored, source, use);
            }

            if (completed is null || this.PartFailed(source) ||
                (type.Kind == BoundTypeKind.Function && completed is { Kind: BoundTypeKind.Closure or BoundTypeKind.FunctionItem } &&
                !this.ErasePart(source, completed, type)))
            {
                this.CompleteUntyped(use, source); // The payload's own failure, on which the construction rests.
                return false;
            }

            var actual = this.ArgumentType(source, completed); // An erased payload adapts as its erasure (AdaptInput, rule E; BU-83).
            var failure = default(ComparisonFailure);

            // SPEC 7.3.3, 15.6.1 (R7-M95 E4a-4, superseding PLAN G262's fit beside it): an acquisition is deferred, and a refused one
            // whose structure fits fails the construction, as a candidate's does (TryCandidate): its lent Type is read for structure only,
            // so neither its limits nor its fit are judged (rule W). Otherwise a payload's located limits (JudgeSelectedInput) are recorded
            // beside it and its fit is judged.
            var adapts = this.AdaptInput(source, FixedPattern.Open(type), actual, scope, null, null, out var adaptedType, out var quality, out var kind, deferAcquisition: true);
            if (adapts && this.acquisitionFailure is { } refused && this.FitsStructuralPartAt(adaptedType, type, source, scope))
            {
                this.FailAcquisition(use, refused.Kind, source, refused.Object);
                return false;
            }

            if (adapts)
            {
                this.JudgeSelectedInput(source, kind, actual, adaptedType);
            }

            var fits = adapts && this.FitsValueAt(adaptedType, type, source, out failure);
            var acquisition = this.acquisitionFailure is { } deferred && (fits || this.FitsStructuralPartAt(adaptedType, type, source, scope))
                ? deferred : default(AcquisitionFailure?);
            if (acquisition is { } failed)
            {
                this.FailAcquisition(use, failed.Kind, source, failed.Object);
            }

            var structural = default(ComparisonFailure);
            if (!fits && (failure.IsCondition || this.FitsStructurallyAt(adaptedType, type, source, out structural)))
            {
                this.RecordMismatch(source, source, adaptedType, type, failure);
                this.CompleteUntyped(use, source);
            }
            else if (!fits)
            {
                // A Case construction reports its own failure, with its sides (ruling 14), by the fit's one writer at the structural walk's
                // failure (FailMismatch; OE-419: held where that walk held a rested side and failed nowhere else). B1 none: a kept
                // acquisition beside a misfit takes the condition arm above, never this one (the Front's C-439 c3a-c3c), so no record
                // joins TransferRequired_Kd here.
                this.FailMismatch(use, use, adaptedType, type, structural);
            }

            if (!fits || acquisition is not null)
            {
                return false;
            }

            operations[i] = new(source, actual, type, kind, quality, ParameterIndex: i, AdaptedType: adaptedType);
            adapted[i] = adaptedType;
        }

        return true;
    }

    private void CompleteEnumAcquisitions()
    {
        // D2b-d's d8 order: the source modules by ordinal, then the library, each by ascending id (the walk's order on a cold compile).
        for (var rows = this.enumConstructions.Values.In(this.pass); rows.MoveNext();)
        {
            var (use, plan) = (rows.Node, rows.Current!);
            if (!plan.IsValid)
            {
                continue;
            }

            this.CompleteEnumOrigins(use, plan);

            // SPEC 23.1.2: a construction of a Case whose declaration, enum or declaration context failed has that failed node as its input.
            if ((HirTables.State(plan.Case.Symbol.Declaration) != BindingState.Resolved ? plan.Case.Symbol.Declaration
                : HirTables.State(plan.Case.Owner.Declaration) != BindingState.Resolved ? plan.Case.Owner.Declaration
                : this.InvalidDeclarationContextCause(plan.Case.Owner.Declaration)) is { } failed)
            {
                plan.IsValid = false;
                this.Record(use, BindingRequirement.InvalidTypeFormation, this.FailedInput(failed) is { } input ? [input] : []);
                continue;
            }

            // SPEC 15.6.4 step 3 (PLAN G464): the construction forms its own Type; its instantiated payloads are its inputs, whose premises
            // are RequireInputPremises' (BindEnumConstruction), as a call's. PLAN G1278: only an acquisition that forms its Type
            // (BoundEnumConstruction.FormsType) judges it; one that carries it judges nothing.
            var scope = this.ConstraintScope(use);
            var formation = plan.FormsType ? this.CheckTypeConstraints(plan.Type, scope, use) : ConstraintProof.Proven;
            if (formation != ConstraintProof.Proven)
            {
                plan.IsValid = false;
                this.RecordConstraint(use, formation, [], formation == ConstraintProof.Unknown ? BindingState.Unresolved : BindingState.Invalid);
                continue;
            }

            for (var i = 0; i < plan.PayloadOperations.Length; i++)
            {
                // SPEC 3.5, 8.3.3 (R7-C6 a, F's C8 ruling 7): only a payload acquired from a Place by value is judged here, from the
                // Place (the Copy query's site); a moved, borrowed or temporary payload needs no Copy, so none is asked.
                var operation = plan.PayloadOperations[i];
                if (operation.Kind != ArgumentOperationKind.Value || operation.Source is not { } payloadSource || !this.IsBarePlace(payloadSource))
                {
                    continue;
                }

                if (this.ProveCopy(operation.ParameterType!, scope, payloadSource) == ConstraintProof.Error)
                {
                    plan.IsValid = false;
                    this.RequireConstraint(use, ConstraintProof.Error, this.capabilityMode);
                }
                else if (this.BareAcquire(operation.SourceType!, payloadSource, out _) == HirAcquire.Move)
                {
                    // SPEC 6.5.2, 3.5, 8.14: a payload Place is acquired by its bare acquisition, by case for a pair layer; one without a
                    // plan never Moves into a payload; write value@move.
                    plan.IsValid = false;
                    this.FailAcquisition(use, BindingRequirement.TransferRequired, payloadSource);
                }
            }
        }
    }

    // The enclosing local has now solved all acquisition bounds. Complete this plan against those solutions without
    // changing the source expressions' own call/adaptation certificates or their acquired source Types.
    private void CompleteEnumOrigins(Koto use, BoundEnumConstruction construction)
    {
        for (var node = use.Parent; node is not null; node = node.Parent)
        {
            if (this.initializerOrigins.TryGetValue(node, out var initializer))
            {
                Apply(initializer);
            }

            if (node is VariableKoto && this.originDeclarations.TryGetValue(node, out var local))
            {
                Apply(local);
            }
        }

        void Apply(OriginDeclaration declaration)
        {
            if (!declaration.Resolves || declaration.Substitutions == 0)
            {
                return;
            }

            var source = construction.PayloadOperations;
            var operations = this.argumentOperationScratch.Rent(source.Length);
            try
            {
                for (var i = 0; i < source.Length; i++)
                {
                    operations[i] = source[i] with { ParameterType = this.RewriteOrigins(source[i].ParameterType!, declaration) };
                }

                var type = this.RewriteOrigins(construction.Type, declaration);
                construction.Set(construction.Case, type, operations.AsSpan(0, source.Length), construction.FormsType);

                // A resting construction forms no result (DECISIONS BU-96 amended; whether it publishes one is PLAN G495's), so only a
                // published result Type is rewritten.
                if (HirTables.TypeOf(use) is not null)
                {
                    HirTables.WriteMeaning(use, type);
                }
            }
            finally
            {
                this.argumentOperationScratch.Return(operations, clearArray: true);
            }
        }
    }

    /// <summary>The `enumConstructions` family's one accessor (DECISIONS BU-220): a kept family, a construction expression's plan kept in its
    /// node's module's NodeColumns at its SyntaxId, made once and reset in place by each pass (ResetPass's IsValid). Its members keep the
    /// names its readers use.</summary>
    private readonly struct EnumConstructionRows(Binding binding)
    {
        internal FamilyRows<BoundEnumConstruction?> Values => new(binding, static (table, _) => HirTables.In(table).Families.EnumConstructions.Enumerate());

        internal static ref BoundEnumConstruction? Slot(Koto use) => ref HirTables.Of(use).Families.EnumConstructions.Ref(use.SyntaxId);

        internal bool TryGetValue(Koto use, [NotNullWhen(true)] out BoundEnumConstruction? plan)
            => (plan = use.SyntaxOwner is { } table ? HirTables.In(table).Families.EnumConstructions.Get(use.SyntaxId) : null) is not null;
    }

    // SPEC 6.5.2: the Case a reference names and the enum Type that its qualifier and the expected Type fix (its declaring Type for a
    // qualified reference, the expected Type for a contextual one): what a Case construction is bound from.
    private readonly record struct ConstructionTarget(BindingSymbol Case, BoundType? Owner);
}
