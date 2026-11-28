// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Name binding (SPEC 9; SPEC 10.5 for explicit Type arguments): a written name resolved to its symbol, and its value use bound.
// - Boundary: Names resolves a written name (BindName; BindExplicitReferenceName for `name<T...>`, whose selection it hands to
//   Binding.FunctionReferences.cs) and binds its use (BindReference). Binding.FunctionReferences.cs selects a function group under a
//   required Function Type (ExplicitReferenceAgrees there); Binding.MemberLookup.cs finds a Type's member.
public sealed partial class Binding
{
    // SPEC 10.5: a function Name with explicit Type arguments in a value position is a reference whose candidates take
    // those arguments. It is resolved here and selected as a value, or against the fixed expected call signature.
    private BoundType? BindExplicitReferenceName(GenericsKoto reference, BindingScope scope)
    {
        var name = reference.Identifier!;
        this.BindNodeCore(name, scope, null);
        if (name.BindingState != BindingState.Resolved || name.BoundSymbol is not { Kind: BindingSymbolKind.Function } group)
        {
            // SPEC 7.7, 10.5: a value has no Type parameters, so explicit Type arguments select nothing, as at a value call; at an
            // unresolved name the reference rests on the name's own record (SPEC 23.1.2).
            this.BindUnknownChildren(reference, scope);
            return name.BindingState == BindingState.Resolved
                ? this.Record(reference, BindingFailure.NoApplicableCandidate, [])
                : this.Fail(reference, BindingFailure.Unsupported, true);
        }

        // SPEC 23.1.2, 10.5 (R7-N6, G535): every explicit Type argument binds; the reference rests on the first failed one.
        Koto? failed = null;
        for (var i = 0; i < reference.TypeArguments.Count; i++)
        {
            var syntax = reference.TypeArguments[i];
            var bound = this.IsLengthArgument(syntax, scope) ? this.BindLength(syntax, scope) is not null : this.BindType(syntax, scope) is not null;
            failed ??= bound ? null : syntax;
        }

        if (failed is not null)
        {
            return this.CompleteDependent(reference, failed);
        }

        reference.BoundSymbol = group;
        reference.BindingState = BindingState.Resolved;
        return null;
    }

    private BoundType? BindName(IdentifierNameKoto node, BindingScope scope)
    {
        var symbol = this.Lookup(node.IdentifierName, scope, node);
        if (symbol is null)
        {
            return this.FailUnselected(node, BindingFailure.MissingName);
        }

        return this.BindReference(node, symbol, scope);
    }

    // A value's declaration queried for its Type as a use reads it: a Property's header (its and its storage's Types belong there; a
    // use never re-enters accessor bodies; a demand of the header while it is computed is its re-entry, which the Signature kind's rule
    // answers in BindHeader: DECISIONS BU-105, G812 ruling 167), another variable's declaration.
    private void QueryValueType(BindingSymbol symbol)
    {
        if (symbol.Type is not null || symbol.Declaration is not VariableKoto variable)
        {
            return;
        }

        if (variable is not PropertyKoto)
        {
            // A use binds a declaration this pass has not bound yet (BindReference), which consults it there (BindVariable); a bound one
            // without a Type is the failed slot, which its use consults and rests on (SPEC 23.1.2; PLAN G1110, D-865).
            if (this.RecordedState(variable) == BindingState.Unvisited)
            {
                this.BindVariable(variable, symbol.Scope);
            }
            else
            {
                this.Consulted(variable);
            }

            return;
        }

        this.BindHeader(variable.BoundSymbol!);
    }

    // A value's declared Type for a member step (SPEC 9.6): its declaration queried (QueryValueType); none for a Property its header
    // refused, or whose header is re-entered before its Type is formed (its cycle, recorded at the declaration); the Type only after.
    private BoundType? DeclaredValueType(BindingSymbol symbol)
    {
        this.QueryValueType(symbol);
        return symbol.Property?.Refusal is null ? symbol.Type : null;
    }

    private BoundType? BindReference(Koto node, BindingSymbol symbol, BindingScope scope)
    {
        node.BoundSymbol = symbol;
        if (Receiver(node) is { } receiver && ((symbol.Declaration is FunctionKoto { BaseInitializer: { } initializer } && IsWithin(node, initializer)) ||
            (!receiver.Whole && (node.Parent is not MemberAccessKoto access || !ReferenceEquals(access.Left, node)))))
        {
            return this.Record(node, BindingFailure.InvalidAssignment, []);
        }

        if (symbol.ConditionalDeclaration is not null && symbol.Kind != BindingSymbolKind.Function)
        {
            var conditionalType = node is MemberAccessKoto conditionalMember && this.memberSelections.TryGetValue(conditionalMember, out var memberSelection) ? memberSelection.DeclaringType : null;
            var proof = this.ProveMemberConditions(symbol, conditionalType, scope, node);
            if (proof != ConstraintProof.Proven)
            {
                this.RequireConstraint(node, proof, this.capabilityMode);
                return null;
            }
        }

        // SPEC 7.7.2: a static Property's storage there is a static access, never a capture (StaticStorageAccess).
        if (IsRuntimeBinding(symbol) && scope.Function != symbol.Scope.Function &&
            !StaticStorageAccess(symbol, scope))
        {
            if (this.CaptureOuterUse(node, symbol, scope) is not { } capture)
            {
                return null; // Its refusal is recorded at the use (CaptureOuterUse).
            }

            symbol = capture;
            node.BoundSymbol = symbol;
        }

        if (symbol.Kind == BindingSymbolKind.Function)
        {
            this.BindHeader(symbol);
            if (IsValueUse(node))
            {
                var group = this.GroupOf(node, symbol);
                if (this.GatheredGroupFails(node, group))
                {
                    return null;
                }

                if (group.Single is { } single && this.LacksRequirementSubject(node, single))
                {
                    return this.FailUnselected(node, BindingFailure.MissingName); // A group of one is its selection (N1-13 B3).
                }

                if (group.Single is { Declaration: FunctionKoto { IsAnonymous: false } named } && DirectCallOnly(named))
                {
                    // SPEC 7.6, 22.6: such a function supports direct calls only. An overload group is checked after selection.
                    return this.Record(node, BindingFailure.DirectCallFunctionValue, []);
                }
            }

            // A function group is resolved for call selection, but not an inferred first-class value.
            node.BindingState = BindingState.Resolved;
            return null;
        }

        if (symbol.Type is null && symbol.Declaration is VariableKoto variable)
        {
            // SPEC 23.1.2 (DECISIONS BU-105): a use of a failed header (Error, its re-entry's cycle) rests on the declaration's record in
            // every binding of the pass; one of a header without a Type, on the part that gives it.
            this.QueryValueType(symbol);
            if (symbol.Type is null && variable is PropertyKoto)
            {
                this.Consulted(this.QueryRecord(variable.BoundSymbol!, DeclQueryKind.Signature) ?? variable.TypeKoto ?? variable.InitializerKoto ?? variable);
            }
        }

        // SPEC 23.1.2 (DECISIONS BU-73): a use of a Property its header refused consults the refusal and completes without a Type.
        if (symbol.Property?.Refusal is { } refusal)
        {
            this.Consulted(refusal);
            return Complete(node, null);
        }

        if (symbol.Kind == BindingSymbolKind.Storage && symbol.Scope.Owner is PropertyAccessorKoto storageAccessor)
        {
            this.BindStorageProjection(node, Accessor(storageAccessor));
        }

        if (symbol.Property is { } property)
        {
            var target = Grouped(node);
            var update = IsWriteTarget(node, out var write) && !write;
            if (IsSpecialField(node, out var specialFunction) && specialFunction.IsConstructor)
            {
                if (!ReferenceEquals(symbol.Scope.Owner, specialFunction.BoundSymbol!.Scope.Owner) || !property.IsStored ||
                    (!write && (!property.Getter.IsStandard || (update && !property.Setter.IsStandard))))
                {
                    // SPEC 6.3.4, 11.7: construction forbids inherited Field and computed access and custom accessor calls on self.
                    return this.Record(node, BindingFailure.InvalidAssignment, []);
                }

                return Complete(node, this.MemberRead(node, symbol, scope));
            }

            var operation = write ? property.Setter : property.Getter;
            var sourceReceiver = (node as MemberAccessKoto)?.Left;
            var storedDestination = (write || update) && DirectAccess(node, property);
            // SPEC 7.3.3, 11.3.1 (rule D): an accessor's receiver is acquired as uniq/Self, which ExclusiveAcquisitionDenial decides, the
            // acquired receiver related as its record relates it (AcquisitionFacts); a stored destination is CheckDestination's.
            // Transitional (R7-P9 U4b, PLAN G331): only a receiver whose own outer layer is shared is refused here, before its call, until
            // P3's c judges a refused receiver's call (its value fit) beside the denial.
            if ((write || update) && !storedDestination && sourceReceiver is not null && this.SharesOwnLayer(sourceReceiver))
            {
                return this.RecordWrite(node, this.ExclusiveAcquisitionDenial(sourceReceiver) ?? throw new InvalidOperationException("A receiver whose own layer is shared has no exclusive-acquisition denial (InternalInvariant; R7-P9 U4)."), sourceReceiver);
            }

            // SPEC 9.4, 11.3.2: an absent or inaccessible accessor at a use: the use located, the Property related (an accessor's access
            // word is part of its Property's declaration). SPEC 13.7.1, 23.1.2 (R7-M75 E3d, R7-M151): a stored destination's Types stand
            // whatever its permission, so its path and route are judged beside this record; an accessor use's Types wait for U4b.
            if (!operation.IsPresent || !this.Accessible(symbol, scope, operation.Access, sourceReceiver?.BoundType) ||
                (update && (!property.Setter.IsPresent || !this.Accessible(symbol, scope, property.Setter.Access, sourceReceiver?.BoundType))))
            {
                this.RecordAccess(node, symbol, null);
                if (!storedDestination)
                {
                    return null;
                }
            }

            if (!DirectAccess(node, property))
            {
                if (node is MemberAccessKoto projected && sourceReceiver?.BoundType is { } sourceType && this.memberSelections.TryGetValue(projected, out var pathSelection) &&
                    (pathSelection.Path is not null || this.ObjectCases(sourceType, scope, out _) != SemanticsMask.None) && operation.Receiver is { } declaredReceiver && this.MemberType(declaredReceiver, pathSelection.DeclaringType) is { } required)
                {
                    // SPEC 7.3, 13.7: an accessor receiver is a Receiver Expression and is acquired implicitly.
                    if (!this.AdaptInput(sourceReceiver, FixedPattern.Open(required), sourceType, scope, pathSelection.Path, pathSelection.DeclaringType, out var projectedReceiver, out var quality, out var kind, explicitBorrow: update, receiver: true))
                    {
                        // SPEC 11.3: a receiver that only the accessor's wrongly shaped written receiver rejects rests on that declaration.
                        if (this.ReceiverRestsOnAccessorShape(node, operation, sourceReceiver, sourceType, pathSelection.DeclaringType, pathSelection.Path, scope, update))
                        {
                            return null;
                        }

                        var objectProjection = this.ObjectCases(sourceType, scope, out _) != SemanticsMask.None;
                        return this.Fail(node, objectProjection ? BindingFailure.Unsupported : BindingFailure.TypeMismatch, objectProjection);
                    }

                    var compatibility = kind == ArgumentOperationKind.PayloadProjection ? ConstraintProof.Proven : this.ProjectedReceiverProof(symbol, operation);
                    this.receiverOperations[node] = new(sourceReceiver, sourceType, projectedReceiver, kind, quality, pathSelection.Path, 0, compatibility);
                }

                var input = target.Parent is BinaryKoto parentBinary ? parentBinary.Right : target.Parent;
                if (update && target.Parent is { } updateExpression)
                {
                    input = this.PropertyUpdateInput(node, updateExpression);
                }

                if ((!StorageAccess(node, operation) && !this.BindPropertyCall(node, operation, scope, write ? input : null)) ||
                    (update && !StorageAccess(node, property.Setter) && (input is null || !this.BindPropertyCall(node, property.Setter, scope, input))))
                {
                    return null;
                }

                return update ? this.BindPropertyUpdate(node, scope) : Complete(node, this.AccessorUseType(node, operation));
            }

            if (node is MemberAccessKoto stored && sourceReceiver?.BoundType is { } storedSource && this.memberSelections.TryGetValue(stored, out var storageSelection) && storageSelection.Path is not null)
            {
                this.receiverOperations[node] = new(sourceReceiver, storedSource, storageSelection.DeclaringType, ArgumentOperationKind.StorageProjection, ArgumentAdaptation.Exact, storageSelection.Path);
            }
        }

        if (symbol.Type is null)
        {
            this.ConsultTypeSource(symbol);
        }

        return Complete(node, node is MemberAccessKoto ? this.MemberRead(node, symbol, scope) : symbol.Type);
    }
}
