// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly PropertyCallRows propertyCalls;
    private readonly StorageProjectionRows storageProjections;
    private readonly PropertyUpdateInputRows propertyUpdateInputs;

    // SPEC 13.7.1: whether a node, taken as its outermost group (Grouped), is the target of `=` (write) or of a compound assignment (an
    // update): a Property use's write role, read by its binding and IsGetterResult, and a target's own operation, read by UseOf whatever
    // the write's verdict (SPEC 7.7.3; R7-M151).
    internal static bool IsWriteTarget(Koto node, out bool write)
    {
        var target = Grouped(node);
        var assignment = target.Parent is BinaryKoto binary && ReferenceEquals(binary.Left, target) && binary.Akind is >= KotoKind.Equals and <= KotoKind.GreaterThanGreaterThanEquals;
        write = assignment && target.Parent!.Akind == KotoKind.Equals;
        return assignment;
    }

    // SPEC 15.6.4, DECISIONS R4-M154 r2.1: the declaration whose syntax binds a function's Origins and its inputs' Origins, an erased
    // signature's Binder: an accessor view's BoundAccessor.Binder, else the function.
    internal static Koto OriginBinder(FunctionKoto function) => (Koto?)HirTables.Accessor(function)?.Binder ?? function;

    // SPEC 11.3: the function a custom accessor executes. A library accessor's is made once, by the library steps
    // (MakeLibraryAccessorFunctions) or an earlier use after its header, and read from then on without a write (census §8 item 1): what
    // it writes is the library's syntax and its header's interned Types, the same in every pass. A program accessor's is refreshed at each use.
    internal FunctionKoto AccessorFunction(BoundAccessor accessor)
    {
        if (accessor.ExecutionFunction is { } made && ReferenceEquals(made.CodeContext.Kotonoha, this.Library.Kotonoha))
        {
            return made;
        }

        var inputs = (accessor.Receiver is null ? AccessorInputs.None : AccessorInputs.Receiver) | (accessor.Input is null ? AccessorInputs.None : AccessorInputs.Input);
        var function = accessor.ExecutionFunction ??= new(accessor.Declaration!, accessor.Property.Symbol.Name + "." + accessor.Kind, inputs);
        function.RefreshAccessor(accessor.Declaration!);
        for (var i = 0; i < function.Parameters.Count; i++)
        {
            var type = function.Parameters[i].Type;
            HirTables.WriteMeaning(type, i == 0 && accessor.Receiver is not null ? accessor.Receiver : accessor.Input);
            HirTables.WriteState(type, BindingState.Resolved);
        }

        if (HirTables.Symbol(function) is null)
        {
            HirTables.WriteSymbol(function, new BindingSymbol(function.Name, BindingSymbolKind.Function, function, accessor.Property.Symbol.Scope));
        }

        HirTables.WriteAccessor(function, accessor);
        HirTables.Symbol(function)!.Type = accessor.Result;
        HirTables.Symbol(function)!.ConditionalDeclaration = accessor.Property.Symbol.ConditionalDeclaration; // SPEC 8.8.2: its Property's condition, which its calls' verdicts ask (ProveMemberConditions).
        HirTables.Symbol(function)!.ReceiverIndex = accessor.Receiver is null ? -1 : 0;
        function.IsRequirement = accessor.Property.Declaration.IsContractRequirement;
        HirTables.WriteState(function, BindingState.Resolved);
        return function;
    }

    internal InvocationKoto? PropertyCall(Koto node, PropertyAccessorKind kind)
    {
        node = KotoHelper.UnwrapParentheses(node);
        if (HirTables.State(node) != BindingState.Resolved || HirTables.Symbol(node)?.Property is not { } property)
        {
            return null;
        }

        return !StorageAccess(node, kind == PropertyAccessorKind.Get ? property.Getter : property.Setter) &&
            this.propertyCalls.GetValueOrDefault((node, kind)) is { } call && HirTables.State(call) == BindingState.Resolved ? call : null;
    }

    internal MemberAccessKoto? StorageProjection(Koto node)
        => HirTables.Symbol(node)?.Kind == BindingSymbolKind.Storage && this.storageProjections.GetValueOrDefault(node) is { } projection && HirTables.State(projection) == BindingState.Resolved ? projection : null;

    // SPEC 6.3.4, 11.2, 11.7: whether an accessor is the storage at a node, no call: a constructor's own Field (its first placement writes
    // the storage, a custom setter included) or a standard accessor. Read per accessor by PropertyCall (its guard), the access binding
    // (Binding.Names), BindPropertyUpdate's two sides, CallsAccessor and DirectAccess.
    private static bool StorageAccess(Koto node, BoundAccessor accessor) => (IsSpecialField(node, out var special) && special.IsConstructor) || accessor.IsStandard;

    // Whether Binding accesses a stored Property's storage directly at a node (a stored destination its access refuses included,
    // R7-M151): the operation's accessor (an update's `get`), and an update's `set`, are the storage there (StorageAccess); otherwise
    // the access binding binds their calls. Read by the access binding and by FailedField, for which it is the Field Op's storage fact,
    // not an Op decision.
    private static bool DirectAccess(Koto node, BoundProperty property)
    {
        var update = IsWriteTarget(node, out var write) && !write;
        return StorageAccess(node, write ? property.Setter : property.Getter) && (!update || StorageAccess(node, property.Setter));
    }

    // SPEC 11.3.1, 13.7.1, 13.7.2: whether a write's or an update's target calls an accessor of its Property, each present one its
    // operation uses that is no storage access (StorageAccess): the `set` of a write or an update, and an update's `get` (step 2; a write
    // calls no `get`, 13.7.1 step 2); each call takes its receiver whole.
    private static bool CallsAccessor(Koto node, BoundProperty property) => IsWriteTarget(node, out var write) &&
        ((property.Setter.IsPresent && !StorageAccess(node, property.Setter)) || (!write && property.Getter.IsPresent && !StorageAccess(node, property.Getter)));

    // SPEC 11.5, 13.7.1, 13.7.2 (D-818): whether a node is a custom getter's result, a temporary rather than the Field's Place: a use of
    // a Property with a custom `get`, unless it is the synthesized direct storage or the final target of a write or an update whose `set`
    // is standard. That target locates the Field's Place, and the target's own getter is not called for it; an update's read by the
    // getter is a value, which no Place walk takes. A getter result, and every path rooted in it, stays a root (11.5). Read by
    // NextPathStep, Writes (a getter result offers no Write), PlaceOriginSource, ElementAccess's path roots and ClosureEffects'
    // owned-part climb; NextPathStep's InlinePart case, IsBarePlace, IsStaticField and TakeJudgment still decide the Field's Place on
    // their own (D-827).
    private static bool IsGetterResult(Koto node)
        => KotoHelper.UnwrapParentheses(node) is var place && (place is not MemberAccessKoto access || !HirTables.IsDirectStorage(access)) &&
            HirTables.Symbol(place)?.Property is { Getter.IsStandard: false } property && !(property.Setter.IsStandard && IsWriteTarget(place, out _));

    // PLAN G949 S1-e: every library accessor with a body gets its executing function, numbered, by the last declaration step, after the
    // headers gave its Types: the set the MIR builder executes (MirBuilder.Module), so no later phase numbers a library node (c17).
    private void MakeLibraryAccessorFunctions()
    {
        var library = this.Library.Kotonoha;
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is PropertyAccessorKoto { Body: not null } syntax && ReferenceEquals(syntax.CodeContext?.Kotonoha, library) &&
                HirTables.Symbol(syntax)?.Kind == BindingSymbolKind.PropertyAccessor)
            {
                this.AccessorFunction(Accessor(syntax));
            }
        }
    }

    private bool ValidPropertyWritePath(Koto node, BindingScope scope)
    {
        node = KotoHelper.UnwrapParentheses(node);
        while (node is BinaryKoto projection && (projection is MemberAccessKoto || this.IsSyntax(projection)))
        {
            node = KotoHelper.UnwrapParentheses(projection.Left);
            if (HirTables.TypeOf(node)?.Semantics != SemanticsKind.Owner)
            {
                break; // A reference reaches a separate referent with its own authority.
            }

            if (HirTables.Symbol(node)?.Property is { } parent &&
                (!parent.Getter.IsStandard || !parent.Setter.IsStandard ||
                    !this.Accessible(parent.Symbol, scope, parent.Setter.Access, node is MemberAccessKoto accessed ? HirTables.TypeOf(accessed.Left) : null)))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 13.7.1, 13.7.2 (DECISIONS BU-50): an update with a custom accessor completes its two sides once, as a read and a write
    // complete theirs: the read Type (the node's) and the destination Type (its propertyUpdateInputs row, PropertyUpdateDestination), to which
    // the update's operation fits its result. A standard `get` reads and a standard `set` writes the Field's Place as the body reads it
    // (MemberRead), which also types the storage node; a custom accessor's Type is its call's. A side without a Type leaves the update
    // unresolved, as the read is. The storage is reached through the receiver the target names, located once as an exclusive borrow of
    // the referent below its safe value-reference layer (LayerBelow; a pair layer followed as its accessor calls follow it, PLAN G1112);
    // a static Property has no receiver (SPEC 11.3.1), so its bare and its qualified name update one Place, its slot.
    private BoundType? BindPropertyUpdate(Koto target, BindingScope scope)
    {
        var property = HirTables.Symbol(target)!.Property!;
        var stored = this.MemberRead(target, property.Symbol, scope);
        var result = StorageAccess(target, property.Getter) ? stored : this.AccessorUseType(target, property.Getter);
        var destination = StorageAccess(target, property.Setter) ? stored : this.AccessorUseType(target, property.Setter);
        if (result is null || destination is null)
        {
            return this.CompleteUntyped(target, this.propertyCalls.GetValueOrDefault((target, PropertyAccessorKind.Get)), this.propertyCalls.GetValueOrDefault((target, PropertyAccessorKind.Set)), property.Symbol.Declaration);
        }

        this.propertyUpdateInputs[target] = destination;
        if (IsStatic(property.Symbol))
        {
            return Complete(target, result);
        }

        var node = (MemberAccessKoto)target;
        var owner = HirTables.TypeOf(node.Left)!;
        var referent = this.LayerBelow(owner, scope) ?? owner;
        var type = this.types.Reference(SemanticsKind.Uniq, referent, this.PlaceOrigin(node.Left, PlaceUse.Exclusive));
        // SPEC 13.7.2, 11.3.1: the storage write's receiver; a denied one is the stored destination's (CheckDestination).
        var enclosing = this.acquisitionFailure;
        this.acquisitionFailure = null;
        var adapts = this.AdaptInput(node.Left, FixedPattern.Open(type), owner, scope, null, null, out var adapted, out var quality, out var kind, receiver: true, deferAcquisition: true);
        this.acquisitionFailure = enclosing;
        if (!adapts)
        {
            this.FailWrite(node, node);
            return null;
        }

        this.receiverOperations[node] = new(node.Left, owner, adapted, kind, quality, ParameterIndex: 0);
        return Complete(node, result);
    }

    // SPEC 13.7.1: the destination Type of an update with a custom accessor (BindPropertyUpdate, in this pass), to which its operation fits the result.
    private BoundType? PropertyUpdateDestination(Koto target) => this.propertyUpdateInputs[KotoHelper.UnwrapParentheses(target)];

    // SPEC 13.7.1: the Type a custom accessor's bound call gives its use at `node`: a `set`'s value input (the destination Type), a
    // `get`'s result (the read Type).
    private BoundType? AccessorUseType(Koto node, BoundAccessor accessor)
        => accessor.Kind != PropertyAccessorKind.Set ? HirTables.TypeOf(this.propertyCalls[(node, accessor.Kind)])
            : this.propertyCalls.GetValueOrDefault((node, accessor.Kind)) is { } setter && this.CallOf(setter) is { ArgumentOperations.Length: > 0 } call
                ? call.ArgumentOperations[0].ParameterType : null;

    private void BindStorageProjection(Koto node, BoundAccessor accessor)
    {
        if (accessor.SelfSymbol is not { } self)
        {
            return;
        }

        if (!this.storageProjections.TryGetValue(node, out var projection))
        {
            var receiver = new IdentifierNameKoto(node, "self");
            projection = new(node, receiver, accessor.Property.Declaration.NameKoto);
            HirTables.WriteIsDirectStorage(projection, direct: true);
            this.storageProjections.Add(node, projection);
        }

        HirTables.WriteSymbol(projection.Left, self);
        _ = self.Type is { } receiverType ? Complete(projection.Left, receiverType) : this.CompleteUntyped(projection.Left, TypeSource(self));
        HirTables.WriteSymbol(projection, accessor.Property.Symbol);
        _ = accessor.Property.Type is { } stored ? Complete(projection, stored) : this.CompleteUntyped(projection, accessor.Property.Declaration);
    }

    private bool BindPropertyCall(Koto node, BoundAccessor accessor, BindingScope scope, Koto? input)
    {
        // Accessors use the same complete declaring Type as methods (CallDeclaringType), including nominal Types with only Origin slots and a
        // requirement's bound Contract reference; a static's bare name has it too (SPEC 9.5, 9.7.1: DeclaringOccurrence, for every spelling).
        var selection = node is MemberAccessKoto selected && this.memberSelections.TryGetValue(selected, out var memberSelection) ? memberSelection : default;
        var receiver = accessor.Receiver is null ? null : (node as MemberAccessKoto)?.Left;
        var requirement = accessor.Property.Declaration.IsContractRequirement && node is MemberAccessKoto requirementUse &&
            this.requirementGroups.TryGetValue(requirementUse, out var requirementGroup) && requirementGroup.Properties.Count == 1 ? requirementGroup : null;
        var declaringType = requirement is null ? this.DeclaringOccurrence(node, accessor.Property.Symbol, scope) : this.ContractType(requirement.PropertyContracts[0].Type!, scope);

        // SPEC 11.3, 11.4, 23.1.2: a use of an accessor whose stored `set` input is not its Property's Type (the
        // declaration's TypeMismatch_Kd) takes the Type those rules fix, so what reads the use is judged against it; once validation
        // has failed the declaration, the use rests on it (Check, CallPlan.Called).
        var mistyped = this.AccessorTypeMismatch(accessor);
        var inputType = accessor.Input is { } declaredInput ? Signature(mistyped ? accessor.Property.Type! : declaredInput) : null;
        // An input that names an Origin, other than one that a Function Type inside it quantifies (SPEC 15.3.4), retains its own execution
        // milestone (PLAN G79). An owning or object-form written receiver is the declaration error of SPEC 11.3, not a limit of this path.
        // A receiver's Type comes from the declaring Type the member selection published (LookupMember), as a method call's does
        // (CallDeclaringType): any struct, the compiler-managed Array, Dictionary and Slice included; a requirement member selected without
        // one stays Unsupported.
        var receiverUnsupported = requirement is null && accessor.Receiver is { } receiverType && (receiverType.SafeReferent is null || declaringType is null);
        if ((requirement is null && accessor.Declaration?.Body is null) || accessor.Result is not { } declaredResult ||
            Signature(declaredResult) is not { } result ||
            (accessor.Input is not null && inputType is null) ||
            (inputType is not null && Array.Exists(this.SummaryOf(inputType).Nodes, static x => !x.IsPerCall)) ||
            receiverUnsupported)
        {
            if (!(receiverUnsupported && receiver is not null && HirTables.TypeOf(receiver) is { } shapedActual && this.ReceiverRestsOnAccessorShape(node, accessor, receiver, shapedActual, declaringType, null, scope, false)))
            {
                this.RecordPending(node, BindingRequirement.Unsupported, this.FailedInput(accessor.Property.Declaration) is { } property ? [property] : []);
            }

            return false;
        }

        // SPEC 13.7.1, 13.7.2 step 4: an update's set takes the result the update computed, which has no node: the operation at the
        // call's Prepared position (0), Source null, which the expansion gives (MirBuilder.Expansions); a write's input is its source operand.
        var evaluated = accessor.Kind == PropertyAccessorKind.Set && IsWriteTarget(node, out var write) && !write;
        if (!this.propertyCalls.TryGetValue((node, accessor.Kind), out var call) ||
            call.ArgumentNodes.Count != (input is null ? 0 : 1) + (receiver is null ? 0 : 1) ||
            (input is not null && !ReferenceEquals(call.ArgumentNodes[0], input)) ||
            (receiver is not null && !ReferenceEquals(call.ArgumentNodes[^1], receiver)))
        {
            var method = new IdentifierNameKoto(node, accessor.Property.Symbol.Name + "." + accessor.Kind);
            Koto[] arguments = input is null ? receiver is null ? [] : [receiver] : receiver is null ? [input] : [input, receiver];
            call = new(node, method, arguments);
            HirTables.WriteCallStorage(call, new() { Prepared = evaluated ? 0 : -1 });
            this.propertyCalls[(node, accessor.Kind)] = call;
        }

        var function = this.AccessorFunction(accessor);
        HirTables.WriteSymbol(call.Method!, HirTables.Symbol(function)); // The accessor call's own name (above).
        this.CompleteUntyped(call.Method!);

        // SPEC 11.5, 12.7, 15.6.4 step 1: an accessor's call opens its receiver's Origins as a method's does.
        if (requirement is null)
        {
            declaringType = this.SelectedOccurrence(call, declaringType, HirTables.Symbol(function)!);
            result = Signature(declaredResult)!;
        }

        BoundArgumentOperation receiverOperation = default;
        if (accessor.Receiver is { } declaredReceiver && Signature(declaredReceiver) is { } required)
        {
            if (receiver is null || HirTables.TypeOf(receiver) is not { } actual)
            {
                this.FailWrite(node, node);
                return false;
            }

            // SPEC 7.3.3, 11.3, 23.1.2 (rule D): the call's receiver row records a denied acquisition once and the call is judged on;
            // a use that only the accessor's wrongly shaped written receiver rejects rests on that declaration.
            var enclosing = this.acquisitionFailure;
            this.acquisitionFailure = null;
            var adapts = this.AdaptInput(receiver, FixedPattern.Open(required), actual, scope, selection.Path, declaringType, out var adapted, out var quality, out var kind, receiver: true, deferAcquisition: true);
            var refused = this.acquisitionFailure;
            this.acquisitionFailure = enclosing;
            if (!adapts || refused is not null)
            {
                if (this.ReceiverRestsOnAccessorShape(node, accessor, receiver, actual, declaringType, null, scope, false))
                {
                    return false;
                }

                if (!adapts)
                {
                    this.FailWrite(node, node);
                    return false;
                }
            }

            var proof = selection.Path is null ? ConstraintProof.Proven : ProjectedReceiverProof(accessor.Property.Symbol, accessor);
            if (refused is { } denial)
            {
                this.FailAcquisition(node, denial.Kind, denial.Place, denial.Object); // R7-M95 E4a-4: its limits are not judged.
            }
            else if ((proof != ConstraintProof.Proven ||
                (this.ObjectCases(this.LayersTerminal(actual, scope), scope, out _) != SemanticsMask.None && required.Semantics != SemanticsKind.Ref)) &&
                this.InvalidDeclarationContextCause(accessor.Declaration ?? (Koto)accessor.Property.Declaration) is null)
            {
                // SPEC 23.1.2: a failed declaration silences this limit alone: the use goes on as its direct twin and rests on it at Check.
                this.RecordPending(node, BindingRequirement.Unsupported, []);
                return false;
            }

            receiverOperation = new(receiver, actual, adapted, kind, quality, selection.Path, 0, proof);
        }

        var length = call.ArgumentNodes.Count + (evaluated ? 1 : 0); // The written operands and an update's prepared value (no node).
        var operations = this.argumentOperationScratch.Rent(length + 1);
        operations[length] = default; // Common call judgment's separate receiver slot.
        Span<int> mapping = stackalloc int[2];
        var count = 0;
        if (inputType is not null)
        {
            // The setter's value input: a write's source operand, or the update's checked Output (Source null), never the original RHS.
            var slot = receiver is null ? 0 : 1;
            mapping[count] = slot;
            operations[count++] = new(input, inputType, inputType, ArgumentOperationKind.Value, ArgumentAdaptation.Exact, ParameterIndex: slot);
        }

        if (receiver is not null)
        {
            mapping[count] = 0;
            operations[count++] = receiverOperation;
        }

        var originCount = accessor.Declaration!.Origins.Count;
        var inputCount = InputOriginCount(accessor.Binder);
        var origins = this.originScratch.Rent(originCount);
        var inputs = this.originScratch.Rent(inputCount);
        var rows = this.rowScratch.Rent(count);
        Array.Clear(origins);
        Array.Clear(inputs);
        try
        {
            if (receiver is not null && accessor.Receiver is { } receiverPattern && receiverOperation.ParameterType is { } acquired)
            {
                var receiverContract = Signature(receiverPattern)!;
                this.MatchInputOrigins(receiverContract, acquired, accessor.Binder, origins, inputs);
                operations[count - 1] = receiverOperation with
                {
                    ParameterType = this.SubstituteStoredOrigins(receiverContract, accessor.Binder, origins.AsSpan(0, originCount), new(inputs.AsSpan(0, inputCount), null, null, call: call)),
                    AdaptedType = acquired,
                };
            }

            if (this.LacksImage(result, accessor.Binder, origins.AsSpan(0, originCount), inputs.AsSpan(0, inputCount)))
            {
                this.RecordPending(node, BindingRequirement.Unsupported, []);
                return false;
            }

            result = this.SubstituteStoredOrigins(result, accessor.Binder, origins.AsSpan(0, originCount), new(inputs.AsSpan(0, inputCount), null, null, call: call));

            var plan = HirTables.CallStorage(call)!;
            plan.Set(this, HirTables.Symbol(function)!, result, null, mapping[..count], [], conformingType: requirement?.Self, declaringType: declaringType, origins: origins.AsSpan(0, originCount), inputOrigins: inputs.AsSpan(0, inputCount), operations: operations.AsSpan(0, count));
            plan.RequirementContract = requirement?.PropertyContracts[0];
            // A written value and the receiver are typed parts: Evidence rows at their operations' parameter Types. An update's computed
            // value (Prepared 0) is no part: the update fits it to the destination (FitsUpdateResult), so the call judges the parts after it.
            // The Signature is the accessor's header (FnSig): its executing function declares no parameter symbols (ParameterSymbol).
            var (signature, judged) = (new FnSig(accessor), evaluated ? 1 : 0);
            for (var i = judged; i < count; i++)
            {
                rows[i] = new(i - judged, -1, 0, operations[i].Source!, this.ParameterOf(signature, operations[i].ParameterIndex), operations[i].ParameterType, Contribution.Evidence);
            }

            var solution = new SlotSolution
            {
                Binding = this, Call = call, Scope = scope, Binder = function, Signature = signature, Origins = origins, Inputs = inputs, DeclaringType = declaringType,
                Rows = rows.AsSpan(judged, count - judged),
            };
            this.JudgeSelectedCall(call, solution, operations.AsSpan(judged, count + 1 - judged), []);
            this.RequireResultPremises(function, result, call, SubstitutionOf(function, declaringType, default, default)); // SPEC 15.6.1, 15.6.4 step 3: the getter's result premises.
            this.BoundOccurrence(declaringType, scope, call);
            this.FixCallRegions(call, result, declaringType, operations.AsSpan(0, count), []);
            this.OweOccurrence(declaringType, call);
            this.OweMemberEvidence(accessor.Property.Symbol, default, declaringType, scope, node); // SPEC 8.8.2: a conditional Property's read or write.
            this.AddSynthesizedCall(node, call); // SPEC 11.3, 15.6.4 step 3: its Types' formation, judged as every call's, at the use (Check).
            Complete(call, result);
            return true;
        }
        finally
        {
            this.rowScratch.Return(rows, clearArray: true);
            this.originScratch.Return(inputs, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
            this.argumentOperationScratch.Return(operations, clearArray: true);
        }

        BoundType? Signature(BoundType type) => this.DeclaredImage(type, SubstitutionOf(accessor.Binder, declaringType, default, default), scope, requirement?.Self);
    }

    /// <summary>The `propertyCalls` family's one accessor (DECISIONS BU-220): a kept family, a property access's synthesized accessor calls
    /// (SPEC 13.7), its composite key (the source node, its accessor kind) kept in the source's module's NodeColumns at its SyntaxId as a
    /// row of two calls indexed directly by its accessor kind. Each call is made once and reset in place by each pass
    /// (ResetSyntheticCalls). Its members keep the names its readers use.</summary>
    private readonly struct PropertyCallRows(Binding binding)
    {
        internal FamilyRows<InvocationKoto?[]?> Values => new(binding, static (table, _) => HirTables.In(table).Families.PropertyCalls.Enumerate());

        internal InvocationKoto this[(Koto Source, PropertyAccessorKind Kind) key]
        {
            get => this.GetValueOrDefault(key) ?? throw new KeyNotFoundException($"No `propertyCalls` row at `{key.Source}`.");
            set => (HirTables.Of(key.Source).Families.PropertyCalls.Ref(key.Source.SyntaxId) ??= new InvocationKoto?[2])[(int)key.Kind] = value;
        }

        internal InvocationKoto? GetValueOrDefault((Koto Source, PropertyAccessorKind Kind) key)
            => key.Source.SyntaxOwner is { } table && HirTables.In(table).Families.PropertyCalls.Get(key.Source.SyntaxId) is { } row ? row[(int)key.Kind] : null;

        internal bool TryGetValue((Koto Source, PropertyAccessorKind Kind) key, [NotNullWhen(true)] out InvocationKoto? value)
            => (value = this.GetValueOrDefault(key)) is not null;
    }

    /// <summary>The `storageProjections` family's one accessor (DECISIONS BU-220): a kept family, an accessor body's synthesized `self`
    /// storage projection (SPEC 13.7.2), made once and reset in place by each pass (ResetSyntheticCalls), kept in its key node's module's
    /// NodeColumns at its SyntaxId. Its members keep the names its readers use.</summary>
    private readonly struct StorageProjectionRows(Binding binding)
    {
        internal FamilyRows<MemberAccessKoto?> Values => new(binding, static (table, _) => HirTables.In(table).Families.StorageProjections.Enumerate());

        internal void Add(Koto node, MemberAccessKoto value)
        {
            ref var row = ref HirTables.Of(node).Families.StorageProjections.Ref(node.SyntaxId);
            row = row is null ? value : throw new ArgumentException($"`storageProjections` already holds a row at `{node}`.", nameof(node));
        }

        internal MemberAccessKoto? GetValueOrDefault(Koto node)
            => node.SyntaxOwner is { } table ? HirTables.In(table).Families.StorageProjections.Get(node.SyntaxId) : null;

        internal bool TryGetValue(Koto node, [NotNullWhen(true)] out MemberAccessKoto? value)
            => (value = this.GetValueOrDefault(node)) is not null;
    }

    /// <summary>The `propertyUpdateInputs` family's one accessor (DECISIONS BU-220): a work family, a property update's destination Type
    /// (SPEC 13.7.1: its custom set's input, else its storage's), written by BindPropertyUpdate and read by the update's fit in the same
    /// pass, kept in its key node's module's NodeColumns at its SyntaxId.</summary>
    private readonly struct PropertyUpdateInputRows(Binding binding)
    {
        internal BoundType? this[Koto node]
        {
            get => node.SyntaxOwner is { } table ? HirTables.In(table).Families.PropertyUpdateInputs.Get(node.SyntaxId, binding) : null;
            set => HirTables.Of(node).Families.PropertyUpdateInputs.Ref(node.SyntaxId, binding) = value;
        }
    }
}
