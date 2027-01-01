// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // A semantic slot is the original declaration and its complete declaring binding.
    // The checked inheritance path is retained separately; physical indices belong to generation.
    internal readonly record struct VirtualSlot(FunctionKoto Original, BoundType DeclaringType);

    internal readonly record struct VirtualOverride(VirtualSlot Slot, BoundType ImplementingType, BoundMemberPath? Path);

    private readonly VirtualOverrideRows virtualOverrides;
    // Single inheritance gives each original declaration one bound path per derived Type.
    // Duplicate checking and direct-base selection share this index; virtualOverrides retains the full contract.
    private readonly OverrideEntryRows overrideEntries;
    private readonly HashSet<BoundConstraint> virtualHeaderCommon = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<BoundConstraint> virtualHeaderCandidate = new(ReferenceEqualityComparer.Instance);
    private readonly ScratchBuffers<BoundConstraint> virtualHeaderScratch = new();
    // One struct's virtual and override functions in member order while its VTableDef is filled.
    private readonly List<FunctionKoto> slotMembers = new();
    // An override problem's facts while its site records them (OverrideFacts, RecordOverride): emptied after each record, so a warm
    // rebind of a rejected program reuses it.
    private readonly List<ProblemFact> overrideFacts = [];

    // SPEC 6.4.2: whether two functions may be compared input by input at all.
    private static bool SameInputShape(FunctionKoto original, FunctionKoto implementation)
        => new FnSig(original) is var overridden && new FnSig(implementation) is var declared &&
            overridden.InputCount == declared.InputCount && overridden.ReceiverIndex == declared.ReceiverIndex;

    // The virtual and override functions among members in member order, a conditional-conformance Block's in its place, added to `into`.
    private static void AddSlotMembers(IReadOnlyList<Koto> members, List<FunctionKoto> into)
    {
        for (var i = 0; i < members.Count; i++)
        {
            if (members[i] is FunctionKoto function && (function.IsVirtual || function.IsOverride))
            {
                into.Add(function);
            }
            else if (members[i] is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance } syntax && TryConditionalBlock(syntax, out var block))
            {
                AddSlotMembers(block.Items, into);
            }
        }
    }

    // Header names must be independent of slot selection. Only premises common to the accessible
    // virtual group can supply an unqualified associated name; a qualified name needs no guess. The scope the header binds in: an
    // override's header layer holding those premises (SPEC 6.4.2 step 2), else the function's scope. The layer serves the header only:
    // the body's premises are the selected slot's, decided once at SettleVirtualOverridePremises, so a condition Refuted for the
    // instance is the override's one declaration error however it is spelled (SPEC 6.4.3; R7-C2c2 c2-4a; C2 ruling 164).
    private BindingScope PrepareVirtualHeaderPremises(FunctionKoto function, BindingScope scope)
    {
        if (!function.IsOverride || HirTables.Symbol(function)?.Scope.Owner is not StructKoto { BaseClause: { } clause } structure || HirTables.Symbol(structure) is not { } symbol ||
            this.BindType(clause, this.scopes[structure]) is null)
        {
            return scope;
        }

        var self = this.SelfType(symbol);
        if (AdtDef.Base(this.types, self) is not { } baseType)
        {
            return scope;
        }

        var selection = this.LookupMember(baseType, function.Name, scope, LookupRole.Value, self);
        if (selection.Pending || selection.DeclaringType?.Symbol is null)
        {
            return scope;
        }

        // The premises are read of each original's closed header, whose lines may make two of them one (SPEC 6.4.2 step 2, 15.2.2). An original
        // whose header is running (it demands this one) or stays pending (an associated Type of it is not known yet) gives them as bound so far.
        for (var candidate = selection.Member; candidate is not null; candidate = candidate.Next)
        {
            if (Original(candidate) is not null)
            {
                this.BindHeader(candidate);
            }
        }

        var header = scope.HeaderPremises ??= new(function) { Parent = scope, Function = function };
        (header.Constraints ??= new()).Reset(); // Bound again when a pending associated Type reopens the header.

        // Lookup, base binding and the originals' headers are complete before these buffers are used. Collecting the
        // finite declared facts performs substitution only: no header/body recursion.
        var first = true;
        var common = this.virtualHeaderCommon;
        var current = this.virtualHeaderCandidate;
        try
        {
            for (var candidate = selection.Member; candidate is not null; candidate = candidate.Next)
            {
                if (Original(candidate) is not { } original)
                {
                    continue;
                }

                current.Clear();
                Collect(this.scopes[original]);
                if (candidate.ConditionalDeclaration is { } block)
                {
                    Collect(this.scopes[block]);
                }

                if (first)
                {
                    foreach (var fact in current)
                    {
                        common.Add(fact);
                    }

                    first = false;
                }
                else
                {
                    common.IntersectWith(current);
                }
            }

            var count = common.Count;
            var facts = this.virtualHeaderScratch.Rent(count);
            common.CopyTo(facts);
            common.Clear();
            current.Clear();
            try
            {
                for (var i = 0; i < count; i++)
                {
                    // Judge against the derived declaration, before assuming any slot premise.
                    if (this.ProveConstraint(facts[i], HirTables.Symbol(function)!.Scope, function) is ConstraintProof.Proven or ConstraintProof.Unknown)
                    {
                        this.AddConstraintFact(header.Constraints!, facts[i]);
                    }
                }

                this.ExpandScopeContractPremises(header);
            }
            finally
            {
                this.virtualHeaderScratch.Return(facts, clearArray: true);
            }
        }
        finally
        {
            common.Clear();
            current.Clear();
        }

        return header;

        FunctionKoto? Original(BindingSymbol candidate)
            => candidate.Declaration is FunctionKoto { IsVirtual: true } original && this.Accessible(candidate, scope, receiverType: self) ? original : null;

        void Collect(BindingScope source)
        {
            if (source.Constraints is not { } environment)
            {
                return;
            }

            foreach (var fact in environment.DirectFacts)
            {
                // In the original's own Origins: no slot is selected yet, and the header's Types are matched by structure, Origins excluded.
                var bound = this.StoredConstraint(fact, selection.DeclaringType);
                // Closed propositions are obligations, not assumptions (SPEC 8.3.3); one on Contract arguments reads an input (ReadsInput).
                if (!bound.HasUnresolved && bound.Kind != ConstraintKind.Error && bound.ReadsInput)
                {
                    current.Add(bound);
                }
            }
        }
    }

    private enum OverrideFailureCause : byte
    {
        NoBase,
        NoInheritedGroup,
        NoMatchingInputs,
        AmbiguousInputs,
        DuplicateSlot,
        ExternalName,
        ResultType,
        OriginBinders,
        Condition,
    }

    // Correspondence alone is not a verified implementation or permission to execute it.
    internal bool TryGetVirtualOverride(FunctionKoto function, out VirtualOverride result)
    {
        result = default;
        return (this.IsRunning || this.Result != default) && this.virtualOverrides.TryGetValue(function, out result);
    }

    // SPEC 6.4.3: whether a slot exists at a closed declaring Type, by its original's public premises read at the Type's key (KeyScope, InstanceProof).
    // A slot that no Type of the key has is null; one that some have is filled for all, since a call can reach it on another Type of the key by a
    // subtype view (SPEC 3.8).
    internal ConstraintProof VirtualApplicability(VirtualSlot slot, QuerySite site)
    {
        if (slot.DeclaringType.ContainsParameter)
        {
            return ConstraintProof.Unknown;
        }

        var (original, scope) = (slot.Original, this.KeyScope(slot.DeclaringType, null));
        return InstanceProof(CombineProof(
            this.CheckConstraints(original.TypeConstraints, SubstitutionOf(original, slot.DeclaringType, [], default), scope, site),
            this.ProveMemberConditions(HirTables.Symbol(original)!, slot.DeclaringType, scope, site),
            true));
    }

    // Called by the common call-plan setter (CallPlan.Set) on the Binding its writer passes, including instantiated calls and Function Item
    // contexts.
    // Target and its defaults always remain the original public contract.
    internal void SelectVirtualCall(CallPlan call, FunctionKoto original)
    {
        var declaring = call.DeclaringType ?? this.SelfType(HirTables.Symbol(HirTables.Symbol(original)!.Scope.Owner)!);
        call.VirtualSlotType = declaring;
        call.VirtualBaseLookupType = null;
        call.VirtualImplementation = null;
        call.VirtualImplementingType = null;
        if (call.VirtualIsDirect && call.ReceiverOperation.Source is { } receiverSource && this.ViewTarget(call.ReceiverOperation.SourceType, receiverSource) is { } receiver)
        {
            call.VirtualBaseLookupType = AdtDef.Base(this.types, receiver);
            for (var current = call.VirtualBaseLookupType; current is not null; current = AdtDef.Base(this.types, current))
            {
                if (current.Symbol is { } symbol && OverrideEntryRows.TryGetValue((symbol, original), out var implementation) &&
                    this.virtualOverrides.TryGetValue(implementation, out var entry) && ReferenceEquals(this.MemberType(entry.Slot.DeclaringType, current), declaring))
                {
                    // An invalid implementation remains selected; later proof checks must not fall back.
                    call.VirtualImplementation = implementation;
                    call.VirtualImplementingType = current;
                    break;
                }

                if (ReferenceEquals(current, declaring))
                {
                    call.VirtualImplementation = original;
                    call.VirtualImplementingType = declaring;
                    break;
                }
            }
        }
    }

    private void PrepareVirtualOverrides()
    {
        foreach (var function in this.virtualDeclarations)
        {
            if (!function.IsOverride || this.RecordedFailure(function) != BindingRequirement.None || HirTables.Symbol(function)?.Scope.Owner is not StructKoto structure || HirTables.Symbol(structure) is not { } typeSymbol)
            {
                continue;
            }

            var self = this.SelfType(typeSymbol);
            // PLAN G651 a2 (F2, BU-161; IMPL 21.3.2): the base's instance, the lookup and the inputs' match form in a site frame at the
            // override where none is open, so a Type past the limit formed there is refused at it.
            var site = this.OpenQuerySite(function);
            var baseType = AdtDef.Base(this.types, self);
            if (HirTables.State(structure) == BindingState.Invalid || AdtDef.BaseNotStored(this.types, self))
            {
                this.CloseQuerySite(site);
                this.CompleteDependent(function, structure);
                continue;
            }

            if (this.FailedInputType(function) is { } failedInput)
            {
                this.CloseQuerySite(site);
                this.CompleteDependent(function, failedInput);
                continue;
            }

            var selection = baseType is null ? default : this.LookupMember(baseType, function.Name, this.scopes[function], LookupRole.Value, self, this.MemberPath(null, structure.BaseClause!, baseType));
            FunctionKoto? first = null;
            FunctionKoto? second = null;
            var count = 0;
            var pending = selection.Pending;
            Koto? failedOriginal = null;
            for (var candidate = selection.Member; candidate is not null; candidate = candidate.Next)
            {
                if (candidate.Declaration is not FunctionKoto { IsVirtual: true } original || !this.Accessible(candidate, this.scopes[function], receiverType: self))
                {
                    continue;
                }

                if (this.RecordedFailure(original) != BindingRequirement.None)
                {
                    failedOriginal ??= original;
                    pending = true;
                    continue;
                }

                if (selection.DeclaringType is { } declaring && this.VirtualInputsMatch(original, function, declaring))
                {
                    first ??= original;
                    if (count == 1)
                    {
                        second = original;
                    }

                    count++;
                }
                else if (SameInputShape(original, function))
                {
                    failedOriginal ??= this.FailedInputType(original);
                }
            }

            this.CloseQuerySite(site);
            if (pending)
            {
                this.RecordPending(function, BindingRequirement.Unsupported, this.FailedInput(failedOriginal) is { } input ? [input] : this.EndingInputs(selection));
                continue;
            }

            if (count == 0 && failedOriginal is not null)
            {
                this.CompleteDependent(function, failedOriginal); // SPEC 23.1.2: the comparison read an input of the original's that failed.
                continue;
            }

            if (count != 1)
            {
                var cause = count != 0 ? OverrideFailureCause.AmbiguousInputs
                    : baseType is null ? OverrideFailureCause.NoBase
                    : selection.Member is null ? OverrideFailureCause.NoInheritedGroup : OverrideFailureCause.NoMatchingInputs;
                this.RecordOverride(
                    function,
                    count == 0 ? BindingRequirement.MissingOverrideTarget : BindingRequirement.AmbiguousOverrideTarget,
                    this.OverrideFacts(function, cause, first ?? selection.Member?.Declaration as FunctionKoto, second));
                continue;
            }

            var slot = new VirtualSlot(first!, selection.DeclaringType!);
            this.virtualOverrides.Add(function, new(slot, self, selection.Path));
            var key = (typeSymbol, slot.Original);
            if (OverrideEntryRows.TryGetValue(key, out var previous))
            {
                this.RecordOverride(function, BindingRequirement.DuplicateOverride, this.OverrideFacts(function, OverrideFailureCause.DuplicateSlot, slot.Original, previous));
                continue;
            }

            OverrideEntryRows.Add(key, function);
            if (IncompleteSignature(slot.Original) is { } prerequisite)
            {
                this.CompleteDependent(function, prerequisite); // The settle point skips it (SettleVirtualOverridePremises).
            }
        }
    }

    // SPEC 6.4.1-6.4.3, 6.2.1: every struct's dispatch shape once slot selection is complete (VTableDef, DECISIONS R5-M62).
    private void FillVTables()
    {
        foreach (var container in this.storageDeclarations)
        {
            if (container is StructKoto structure)
            {
                this.FillVTable(structure);
            }
        }
    }

    // A struct's table, its base's first; null when its declaration, its base's table, a virtual or an override did not resolve.
    private VTableDef? FillVTable(StructKoto structure)
    {
        var symbol = HirTables.Symbol(structure)!;
        var table = symbol.Adt!.VTable ??= new();
        if (Current(table.Version, this.storageVersion))
        {
            return table.Resolved ? table : null;
        }

        table.Version = this.storageVersion;
        table.Resolved = false;
        // PLAN G651 a2 (F2, BU-161; IMPL 21.3.2): the base's instance forms in a site frame at the struct where none is open, so a Type past
        // the limit it forms is refused at the struct whose table reads it.
        var site = this.OpenQuerySite(structure);
        var parent = structure.BaseClause is null ? null : AdtDef.Declaration(AdtDef.Base(this.types, this.SelfType(symbol)));
        this.CloseQuerySite(site);
        var inherited = parent is null ? null : this.FillVTable(parent);
        if (HirTables.State(structure) == BindingState.Invalid || (structure.BaseClause is not null && inherited is null))
        {
            return null;
        }

        this.slotMembers.Clear();
        AddSlotMembers(structure.Members, this.slotMembers);
        var own = 0;
        foreach (var function in this.slotMembers)
        {
            // A failed function, or one completed as the dependent of a failed part (CompleteDependent), did not resolve.
            if (this.RecordedFailure(function) != BindingRequirement.None || HirTables.State(function) == BindingState.Unresolved)
            {
                return null;
            }

            own += function.IsVirtual ? 1 : 0;
        }

        table.Refill(inherited, own);
        var next = table.BaseCount;
        foreach (var function in this.slotMembers)
        {
            if (function.IsVirtual)
            {
                table.Originals[next] = HirTables.Symbol(function)!;
                table.Implementations[next++] = HirTables.Symbol(function)!;
            }
            else
            {
                // Slot selection gave every resolved override its original in a base's own range.
                table.Implementations[VTableDef.Slot(HirTables.Symbol(this.virtualOverrides[function].Slot.Original)!)] = HirTables.Symbol(function)!;
            }
        }

        table.Resolved = true;
        return table;
    }

    // The overrides' inherited conditions are decided once, when the proofs answer (after VerifyEarlyProjections; before it every
    // conformance proof is Unknown): a condition Refuted or Error for the slot's instance is a declaration error at the override,
    // since the slot never exists for that instance (SPEC 6.4.3), and no premise; a Proven or Unknown one is the body's
    // premise. The override's signature check reads those premises (its result names complete through them:
    // `U.Element` under the slot's `T is First`), so it and the Origin completion run here, after them; the dispatch tables,
    // which read the overrides' failures, are filled later (BindDeclarations). Every override that selected its slot inherits its premises (SPEC 6.4.2
    // step 3), a duplicate and one over an incomplete slot signature included, since its containing condition is proved from them
    // (ValidateVirtualOverrideConditions); one over a complete signature is checked and completed, once per pass.
    private void SettleVirtualOverridePremises()
    {
        // D2b-d's d8 order: the source modules by ordinal, then the library, each by ascending id (the walk's order on a cold compile).
        for (var rows = this.virtualOverrides.Values.In(this.pass); rows.MoveNext();)
        {
            var (function, implementation) = ((FunctionKoto)rows.Node, rows.Current);
            var (slot, self) = (implementation.Slot, implementation.ImplementingType);
            var frame = this.BeginSite(function); // A site frame: the override's premises are its facts.
            this.PrepareVirtualOverridePremises(function, slot);
            this.EndSite(frame);
            if (IncompleteSignature(slot.Original) is not null)
            {
                continue;
            }

            var resultHeld = this.CheckVirtualOverrideSignature(function, slot);

            // SPEC 6.4.2 (3), 23.1.2 (rule W; R7-E5 c2-decl): the completion reads the slot's Types formed through the override's inherited
            // premises (s4's form) and the two results the signature check compared, whose Origins it pairs by position. Over a failed
            // premise or a failed result comparison (resultHeld) it records nothing, a same-node input (s4, x2t, x2o). Kept limits: Origin
            // binders it compared without reading that premise (s3, s6) stay unrecorded, as the declared result the signature check compares
            // (s1, x2), until PLAN G1141 (a); beside the override's own result mismatch its other comparisons (binders, inputs,
            // clauses) stay unrecorded, as on dev, until it pairs Origins only within equal layers. Any other failure of the override is no
            // input of it (s3o).
            if (!resultHeld || this.HoldsFailedPremise(function))
            {
                continue;
            }

            var restated = this.CompleteImplementationOrigins(function, slot.Original, [], [], out var incompatible, out var failed, slot.DeclaringType, self);
            if (incompatible is { } contract)
            {
                this.RecordOrigin(function, new(null, contract)); // A located Origin difference: its own requirement.
            }
            else if (!restated)
            {
                this.RecordOverride(function, BindingRequirement.OverrideContractMismatch, this.OverrideFacts(function, OverrideFailureCause.OriginBinders, slot.Original));
            }
            else if (failed is not null)
            {
                this.CompleteDependent(function, failed); // SPEC 23.1.2: what bound restates the contract, and a part failed at a name.
            }
        }
    }

    // SPEC 6.4.3, 8.2.3, 23.1.2 (R7-E5 c2-decl): whether the override's body environment, its inherited premises, holds a failed premise:
    // any FailPremise writer's (FailRefuted's Refuted or Error premise, a contradiction's, an expansion's), each the override's own
    // declaration error, which the two checks reading the slot's Types formed through those premises read as a same-node input.
    private bool HoldsFailedPremise(FunctionKoto function)
        => this.scopes[function].ImplementationPremises?.Constraints is { FailedPremises.Count: > 0 };

    private void PrepareVirtualOverridePremises(FunctionKoto function, VirtualSlot slot)
    {
        var bodyScope = this.scopes[function];
        var premises = bodyScope.ImplementationPremises ??= new(function, function);
        premises.Parent = HirTables.Symbol(function)!.Scope;
        (premises.Function, premises.Body) = (function, bodyScope.Body);
        // ResetPass owns this shared environment. Resetting premises would also erase the body's facts.
        premises.Constraints = bodyScope.Constraints ??= new();
        Koto? resting = null;
        var (count, names) = (InputOriginCount(slot.Original), HirTables.Symbol(slot.Original)!.Schema?.Origins.Count ?? 0);
        var inputs = this.originScratch.Rent(count);
        var binders = this.originScratch.Rent(names);
        try
        {
            // The premises are the original's contract in the override's terms, as its Types are (InheritOrigins).
            this.InheritOrigins(function, slot.Original, binders.AsSpan(0, names), inputs.AsSpan(0, count));
            var inherited = new CallSubstitution(slot.Original, [], origins: binders.AsSpan(0, names)) { Declaring = slot.DeclaringType, Images = inputs.AsSpan(0, count) };
            this.InheritVirtualConstraints(function, this.scopes[slot.Original], inherited, premises, ref resting);
            if (HirTables.Symbol(slot.Original)!.ConditionalDeclaration is { } block)
            {
                this.InheritVirtualConstraints(function, this.scopes[block], inherited, premises, ref resting);
            }
        }
        finally
        {
            this.originScratch.Return(binders, clearArray: true);
            this.originScratch.Return(inputs, clearArray: true);
        }

        // G2196 (JudgeFacts' rule): the override's record rests on the first resting premise's part only when no inherited premise of
        // either source failed on its own.
        if (resting is not null && this.RecordedFailure(function) == BindingRequirement.None)
        {
            this.FailConstraint(function, resting);
        }

        this.ExpandScopeContractPremises(premises);
        this.PublishStatedTypes(premises);
    }

    // `resting`: the missing-information part the first premise failing on one rests on (FindConformanceDiagnosticCause; never what
    // an Error proof read, since another conjunct may be Refuted by itself), held by the caller across both sources.
    private void InheritVirtualConstraints(FunctionKoto function, BindingScope source, in CallSubstitution inherited, BindingScope premises, ref Koto? resting)
    {
        if (source.Constraints is not { } environment)
        {
            return;
        }

        foreach (var fact in environment.DirectFacts)
        {
            var bound = this.SubstituteConstraint(fact, inherited);
            // SPEC 6.4.3: a substituted premise Refuted or Error for the derived Type makes the override one declaration error at the
            // override (the slot never exists for that Type; the owner's O-370); it supplies no evidence. The body's Binding-time records
            // stand (SPEC 23.1.2); a rejected definition publishes no body (DECISIONS R4-M18). R7-C3 (F's C2 rulings 313, 271 (1), 255):
            // the refuted premise is the override's failed premise, it and its conjuncts in the one Failed state (FailPremise), so a body
            // proof that reads it rests on the override's record and none of it is evidence.
            var proof = this.ProveConstraint(bound, premises, function);
            this.AddConstraintFact(premises.Constraints!, bound);
            premises.Constraints!.AddStatement(bound, source.Owner, fact); // the slot's premise as written (SPEC 6.4.2 step 3, 8.11.4)
            if (proof is ConstraintProof.Refuted or ConstraintProof.Error)
            {
                if (this.FindConformanceDiagnosticCause(source.Owner, fact) is { } part)
                {
                    resting ??= part;
                }
                else
                {
                    this.FailConstraint(function);
                }

                FailRefuted(bound);
            }
        }

        void FailRefuted(BoundConstraint part)
        {
            this.FailPremise(premises.Constraints!, part, function);
            if (part.Kind == ConstraintKind.And)
            {
                FailRefuted(part.Left!);
                FailRefuted(part.Right!);
            }
        }
    }

    // SPEC 6.4.3 (PLAN G1141, G1141-B3): an override's containing condition follows from its premises (every override that selected
    // its slot has them, SettleVirtualOverridePremises), judged whatever else failed the override, since no other check's failure is an
    // input of its proof. Its record names the inputs the check
    // read (UnprovenOverrideCondition is Stated, DECISIONS R7-M243): a condition its block does not hold as a valid premise (no
    // Constraint, or Failed by the block's own premise error, SPEC 8.2.3) names the block; an Error proof names the failed premise it
    // consulted (the channel's cause), and records nothing where that premise is the override's own (FailRefuted), a same-node input
    // whose record stands. So an Error proof it records always derives (ReportOverrideFailure renders an Unknown or Refuted proof only).
    private void ValidateVirtualOverrideConditions()
    {
        // D2b-d's d8 order: the source modules by ordinal, then the library, each by ascending id (the walk's order on a cold compile).
        for (var rows = this.virtualOverrides.Values.In(this.pass); rows.MoveNext();)
        {
            var (function, implementation) = ((FunctionKoto)rows.Node, rows.Current);
            if (HirTables.Symbol(function)!.ConditionalDeclaration is not { } block)
            {
                continue;
            }

            var premises = this.scopes[function].ImplementationPremises!;
            var conditions = (SyntaxFormKoto)block.Operands[1];
            for (var i = 0; i < conditions.Operands.Length; i++)
            {
                var condition = (IsKoto)conditions.Operands[i];
                var bound = HirTables.Constraint(condition);
                this.failedCause = null; // The channel's contract: a check clears it before its proof and takes the cause after it.
                var proof = bound is null ? ConstraintProof.Error : this.ProveConstraint(bound, premises, function);
                if (proof == ConstraintProof.Proven)
                {
                    continue;
                }

                var read = proof == ConstraintProof.Error ? this.TakeFailedCause().Use : null;
                if (!ReferenceEquals(read, function))
                {
                    var input = bound is null || this.scopes[block].Constraints?.IsFailed(bound) == true ? block : read;
                    var facts = this.OverrideFacts(function, OverrideFailureCause.Condition, implementation.Slot.Original, proof: proof);
                    facts.Add(new(ProblemFactKind.Related, this.FactSite(condition), 0));
                    if (this.FailedInput(input) is { } named)
                    {
                        facts.Add(named);
                    }

                    this.RecordOverride(function, BindingRequirement.UnprovenOverrideCondition, facts);
                }

                break;
            }
        }
    }

    // SPEC 23.1.2: the first input of a function that failed or has a failed part, on which a comparison of the inputs rests; it reads no Origin.
    private Koto? FailedInputType(FunctionKoto function)
    {
        var failed = this.FailedSignaturePart(function, static (_, node) => IsInvalid(node) && EntryKindOf(node) is null);
        for (var p = 0; failed is null && p < function.Parameters.Count; p++)
        {
            failed = HirTables.State(function.Parameters[p].Type) != BindingState.Resolved ? function.Parameters[p].Type : null;
        }

        return failed;
    }

    // Selection deliberately ignores results, external labels, Origins, conditions and body facts.
    private bool VirtualInputsMatch(FunctionKoto original, FunctionKoto implementation, BoundType declaring)
    {
        if (!SameInputShape(original, implementation))
        {
            return false;
        }

        var overridden = new FnSig(original);
        var declared = new FnSig(implementation);
        for (var i = 0; i < overridden.InputCount; i++)
        {
            var required = overridden.Input(i);
            var actual = declared.Input(i);
            if (required is null || actual is null)
            {
                return false;
            }

            if (i == overridden.ReceiverIndex)
            {
                if (required.Semantics != actual.Semantics)
                {
                    return false;
                }
            }
            else if (this.MemberType(required, declaring) is not { } bound || !this.SameRestatedType(bound, actual, overridden.Binder, declared.Binder, implementation))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 8.2.3, 8.13.1, 11.x (R7-C3 C-f2): an original's Type and the one that an override or a specialization restates are compared in the
    // implementation's view, each in its form there (the judge's reader, CallableContractType), then by structure with each function's own
    // parameters corresponding (SignatureEquals).
    private bool SameRestatedType(BoundType original, BoundType actual, Koto originalBinder, Koto actualBinder, FunctionKoto implementation)
        => this.SignatureEquals(this.CallableContractType(original, this.scopes[implementation]), this.CallableContractType(actual, this.scopes[implementation]), originalBinder, actualBinder);

    // SPEC 6.4.1's table, 6.4.2 (3): the override's external names and result against its slot's, two requirements, each recorded beside
    // the other. True unless the result comparison failed, the verdict the Origin completion reads (SettleVirtualOverridePremises).
    private bool CheckVirtualOverrideSignature(FunctionKoto implementation, VirtualSlot slot)
    {
        var original = slot.Original;
        for (var i = 0; i < original.Parameters.Count; i++)
        {
            if (original.Parameters[i].ExternalName != implementation.Parameters[i].ExternalName)
            {
                var facts = this.OverrideFacts(implementation, OverrideFailureCause.ExternalName, original);
                facts.Add(LocatedFact(implementation, implementation.Parameters[i].ExternalNameSpan));
                this.RecordOverride(implementation, BindingRequirement.OverrideContractMismatch, facts);
                break;
            }
        }

        var overridden = new FnSig(original);
        var declared = new FnSig(implementation);
        if (overridden.Result is { } required && declared.Result is { } actual && this.MemberType(required, slot.DeclaringType) is { } bound &&
            !this.SameRestatedType(bound, actual, overridden.Binder, declared.Binder, implementation))
        {
            // SPEC 6.4.2 (3), 23.1.2 (rule W; R7-E5 c2-decl): the slot's result is formed through the override's inherited premises
            // (`T.(First).Element` under a refuted `Plain is First`, probe s4): over a failed premise the mismatch records nothing, a
            // same-node input; kept limit: a declared result the comparison compared without reading that premise (s1, x2) stays
            // unrecorded, as the Origin binders at the completion (s3, s6), until PLAN G1141 (a). Any other failure of the override
            // is no input of this comparison (s5n's rule for the names, above).
            if (!this.HoldsFailedPremise(implementation))
            {
                var facts = this.OverrideFacts(implementation, OverrideFailureCause.ResultType, original);
                var site = this.FactSite(implementation.ReturnType!);
                facts.Add(new(ProblemFactKind.Related, site, 0));
                facts.Add(new(ProblemFactKind.Expected, site, this.report.Keep(bound)));
                facts.Add(new(ProblemFactKind.Actual, site, this.report.Keep(actual)));
                this.RecordOverride(implementation, BindingRequirement.OverrideContractMismatch, facts);
            }

            return false;
        }

        return true;
    }

    // SPEC 6.4.2-6.4.4: an override problem's facts (ReportOverrideFailure renders them): the closed cause and a condition's proof (its
    // Reason row), the original or first candidate (Related, role 1) and a conflicting declaration (role 2); a site adds the record's own
    // location (role 0), a renamed external name (Span) or a result's two Types (Expected, Actual). A failure path only.
    private List<ProblemFact> OverrideFacts(FunctionKoto function, OverrideFailureCause cause, FunctionKoto? first, FunctionKoto? second = null, ConstraintProof proof = default)
    {
        var facts = this.overrideFacts;
        facts.Add(new(ProblemFactKind.Reason, SourceRef.Of(function), (long)cause | ((long)proof << 8)));
        if (first is not null)
        {
            facts.Add(new(ProblemFactKind.Related, this.FactSite(first), 1));
        }

        if (second is not null)
        {
            facts.Add(new(ProblemFactKind.Related, this.FactSite(second), 2));
        }

        return facts;
    }

    // Its own record beside the function's other failures (SPEC 23.1.2), numbered by the one rule (RecordNumbered): a further failure of
    // one requirement takes the next condition. The kept list empties for the next record.
    private void RecordOverride(FunctionKoto function, BindingRequirement failure, List<ProblemFact> facts)
    {
        this.RecordNumbered(function, failure, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(facts));
        facts.Clear();
    }

    /// <summary>The `virtualOverrides` family's one accessor (DECISIONS BU-220): a pass family, an override's verified slot, implementing
    /// Type and path, kept in the overriding function's module's NodeColumns at its SyntaxId (a present row always has its implementing
    /// Type, so the column's default is none); absent after a pass until the column's first write. Its members keep the names its readers
    /// use.</summary>
    private readonly struct VirtualOverrideRows(Binding binding)
    {
        internal FamilyRows<VirtualOverride> Values => new(binding, static (table, b) => HirTables.In(table).Families.VirtualOverrides.Enumerate(b));

        internal VirtualOverride this[FunctionKoto function]
            => this.TryGetValue(function, out var result) ? result : throw new KeyNotFoundException($"`{function}` has no verified override in this pass.");

        internal void Add(FunctionKoto function, VirtualOverride entry)
        {
            ref var row = ref HirTables.Of(function).Families.VirtualOverrides.Ref(function.SyntaxId, binding);
            row = row == default ? entry : throw new ArgumentException($"`{function}` already has an override in this pass.", nameof(function));
        }

        internal VirtualOverride GetValueOrDefault(FunctionKoto function) => this.TryGetValue(function, out var result) ? result : default;

        internal bool TryGetValue(FunctionKoto function, out VirtualOverride result)
            => (result = function.SyntaxOwner is { } table ? HirTables.In(table).Families.VirtualOverrides.Get(function.SyntaxId, binding) : default) != default;
    }

    /// <summary>The `overrideEntries` family's one accessor (DECISIONS BU-220): a Type's implementations of its originals' slots, a composite
    /// key (the Type symbol's declaration, the original) kept in the declaration's module's NodeColumns at its SyntaxId as a list scanned by
    /// the original (an identity key, C-382), the list kept and emptied in place by each pass (ResetVirtualDeclarations). Its members keep
    /// the names its readers use.</summary>
    private readonly struct OverrideEntryRows(Binding binding)
    {
        internal FamilyRows<List<(FunctionKoto Original, FunctionKoto Implementation)>?> Values
            => new(binding, static (table, _) => HirTables.In(table).Families.OverrideEntries.Enumerate());

        internal static void Add((BindingSymbol Type, FunctionKoto Original) key, FunctionKoto implementation)
            => (HirTables.Of(key.Type.Declaration).Families.OverrideEntries.Ref(key.Type.Declaration.SyntaxId) ??= []).Add((key.Original, implementation));

        internal static bool TryGetValue((BindingSymbol Type, FunctionKoto Original) key, [NotNullWhen(true)] out FunctionKoto? implementation)
        {
            var row = key.Type.Declaration.SyntaxOwner is { } table ? HirTables.In(table).Families.OverrideEntries.Get(key.Type.Declaration.SyntaxId) : null;
            for (var i = 0; row is not null && i < row.Count; i++)
            {
                if (ReferenceEquals(row[i].Original, key.Original))
                {
                    implementation = row[i].Implementation;
                    return true;
                }
            }

            implementation = null;
            return false;
        }
    }
}
