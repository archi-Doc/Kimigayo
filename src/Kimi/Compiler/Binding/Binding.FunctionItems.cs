// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly Dictionary<BoundType, CallPlan> functionItemContexts = new(ReferenceEqualityComparer.Instance);

    // SPEC 10.5.3, 7.7.4, 7.3.4: a Function Item reference's kinds, in its binding's order (ClassifyItemReference).
    private enum ItemReference : byte
    {
        Requirement,
        BoundMethod,
        Explicit,
        Independent,
        Unfixed,
    }

    internal readonly record struct ReferenceConstraintFailure(IsKoto Clause, BoundConstraint Constraint, ConstraintProof Proof, BindingSymbol? Declaration = null, BoundConformance? Conformance = null, ulong Cases = 0);

    // ClassifyItemReference's one outcome: the reference's kind with its witness, a Requirement's group (Requirements), a BoundMethod's
    // stating candidate or an Independent reference's one closed declaration (Found); none for the other kinds.
    private readonly record struct ItemClassification(ItemReference Kind, RequirementGroup? Requirements, BindingSymbol? Found);

    // The declaring Type of an Item: a generic container member's follows the bound function arguments as the last Component; the Item of
    // a function declared in a body holds it in its context: the Type instance it was formed in, with its Origins (TyCtxt.HeldType; SPEC
    // 3.2.1, 6.1.3, DECISIONS BU-60 under the owner's O-560 (a)), or the Container occurrence of the holder's instance a function's
    // instance made (R7-M153); an open Item has none.
    internal static BoundType? ItemDeclaringType(BoundType item, FunctionKoto function)
        => function.IsRequirement ? null : item.Components.Count > ItemTypeArgumentCount(function) ? item.Components[^1]
            : item.InstanceContext?.Declaring;

    // The Item layout (SPEC 7.3, 10.5; FunctionItemType and BindRequirementItem form it): an Item's first Components are its function's own
    // Type arguments, one per generic slot that is no length slot, in slot order, and a generic member's declaring Type follows them
    // (ItemDeclaringType); a requirement Item's are its Self and Contract reference only, since it is formed only for a requirement without
    // generic slots (a generic one's is Unsupported_Kd), so it holds no slot's argument. The Component holding the argument of the Type or
    // pair slot `slot`; at the slot count, the number of own Type arguments.
    internal static int ItemComponent(FunctionKoto function, int slot)
    {
        var component = 0;
        for (var i = 0; i < slot; i++)
        {
            component += function.GenericArguments[i] is LengthParameterKoto ? 0 : 1;
        }

        return component;
    }

    // An Item's own Type arguments in its function's generic-slot order (a length slot's entry is null), its first Components.
    internal static void CopyItemArguments(BoundType item, FunctionKoto function, BoundType?[] arguments)
    {
        for (var i = 0; i < function.GenericArguments.Count; i++)
        {
            arguments[i] = function.GenericArguments[i] is LengthParameterKoto ? null : item.Components[ItemComponent(function, i)];
        }
    }

    // A declaration and its bound generic arguments are the complete identity of its zero-sized Item. Its signature is a
    // call contract, not stored environment data; in particular, per-call input Origins do not make the Item borrow anything.
    internal BoundType? FunctionItemSignature(BoundType type)
    {
        if (type.Kind != BoundTypeKind.FunctionItem || type.Symbol is not { Type: { } result, Declaration: FunctionKoto function })
        {
            return null;
        }

        var parameters = this.RentTypes(function.Parameters.Count);
        var signature = new FnSig(function);
        try
        {
            for (var i = 0; i < function.Parameters.Count; i++)
            {
                if (this.ParameterOf(signature, i) is not { } parameter || this.ItemType(parameter, type, function) is not { } bound)
                {
                    return null;
                }

                parameters[i] = bound;
            }

            if (this.ItemType(result, type, function) is not { } boundResult)
            {
                return null;
            }

            var inputs = function.Parameters.Count == 0 ? BoundType.Unit : this.types.Tuple(parameters.AsSpan(0, function.Parameters.Count));
            return this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [inputs, boundResult]);
        }
        finally
        {
            this.typeScratch.Return(parameters, clearArray: true);
        }
    }

    // The call context of an Item, whose arguments may be symbolic: public effect checks inspect symbolic contracts. One context per
    // Item Type lets repeated preparation reuse both operands and substitutions.
    internal CallPlan? FunctionItemContext(BoundType type)
    {
        if (type.Kind != BoundTypeKind.FunctionItem ||
            type.Symbol is not { Type: { } result, Declaration: FunctionKoto function })
        {
            return null;
        }

        if (this.functionItemContexts.TryGetValue(type, out var context))
        {
            return context;
        }

        if (this.ItemType(result, type, function) is not { } boundResult)
        {
            return null;
        }

        // The entry's result keeps the Item's per-call Origins, so no body binds that Type itself: its storage, such as the cases of an
        // Option or the fields of a struct over a borrow, is completed here, as an instantiated parameter's is. A Type whose storage
        // cannot be completed keeps no representation, and the entry reports that.
        this.PrepareTypeStorage(boundResult);
        if (function.IsRequirement)
        {
            var requirement = this.RequirementItemContext(type, function, boundResult);
            if (requirement is not null)
            {
                this.functionItemContexts.Add(type, requirement);
            }

            return requirement;
        }

        var created = new CallPlan();
        var own = this.typeScratch.Rent(function.GenericArguments.Count);
        try
        {
            CopyItemArguments(type, function, own);
            // Compiler entries (a served function) and virtual Items consume already-acquired logical parameters. Their public contract
            // operands serve effect checks without inventing a source invocation.
            var compiler = type.Symbol.Definition.Kind != DispositionKind.Body;
            var operations = !compiler && !function.IsVirtual ? [] : new BoundArgumentOperation[function.Parameters.Count];
            for (var i = 0; i < operations.Length; i++)
            {
                var parameter = this.ItemType(HirTables.TypeOf(function.Parameters[i].Type)!, type, function)!;
                operations[i] = new(function.Parameters[i].Type, parameter, parameter, ArgumentOperationKind.Value, ArgumentAdaptation.Exact, ParameterIndex: i);
            }

            created.Set(this, type.Symbol, boundResult, null, [], own.AsSpan(0, function.GenericArguments.Count), declaringType: ItemDeclaringType(type, function), operations: operations, lengthArguments: type.LengthArguments);
        }
        finally
        {
            this.typeScratch.Return(own, clearArray: true);
        }

        this.functionItemContexts.Add(type, created);
        return created;
    }

    // SPEC 7.3, 10.5: a member of a generic container is referenced through a Type that binds the container's slots.
    private static bool ContainerBound(BindingSymbol symbol, BoundType? declaringType)
        => declaringType is not null && ReferenceEquals(declaringType.Symbol, HirTables.Symbol(symbol.Scope.Owner));

    private static int ItemTypeArgumentCount(FunctionKoto function) => ItemComponent(function, function.GenericArguments.Count);

    private static bool ReferenceSlotsComplete(FunctionKoto function, ReadOnlySpan<BoundType?> arguments, ReadOnlySpan<BoundLength?> lengths)
    {
        for (var i = 0; i < function.GenericArguments.Count; i++)
        {
            if (function.GenericArguments[i] is LengthParameterKoto ? lengths[i] is null : arguments[i] is null)
            {
                return false;
            }
        }

        return true;
    }

    // The referenced Name, inside parentheses and an explicit Type-argument list.
    private static Koto ReferenceName(Koto use)
        => KotoHelper.UnwrapParentheses(use) is GenericsKoto { Identifier: var name } ? name : KotoHelper.UnwrapParentheses(use);

    // Components hold Type slots followed by a generic member's declaring Type; LengthArguments retain declaration-slot
    // positions. Substitution uses the same aligned argument lists as an ordinary call; per-call Origins stay in place.
    // A requirement Item's declaring Type is its Contract reference (RequirementItems), a conforming Self beside it. The image is what an
    // ordinary selected call's signature reads (DeclaredImage), for the signature's consumers and the entry's ABI.
    private BoundType? ItemType(BoundType type, BoundType item, FunctionKoto function)
    {
        var reader = this.ModuleScope(function); // No use: DeclaredImage.
        if (function.IsRequirement && item.Components is [var self, var reference])
        {
            return this.DeclaredImage(type, OccurrenceOf(reference, [BoundOrigin.Static]), reader, self);
        }

        if (item.Components.Count == 0 && item.LengthArguments.Length == 0 && item.InstanceContext is null)
        {
            return this.ContractType(type, this.ConstraintScope(function)); // No argument: as declared; a generic function's too, where a reference leaves a slot unbound (SPEC 10.5.3).
        }

        // PLAN G457 (b): the item's own arguments and its declaring occurrence's in one pass, as a call's (CallSubstitution), so an
        // argument naming the enclosing callable's own slot (the item formed in its own body) is kept.
        var arguments = this.typeScratch.Rent(function.GenericArguments.Count);
        try
        {
            CopyItemArguments(item, function, arguments);
            return this.DeclaredImage(type, SubstitutionOf(function, ItemDeclaringType(item, function), arguments.AsSpan(0, function.GenericArguments.Count), item.LengthArguments), reader);
        }
        finally
        {
            this.typeScratch.Return(arguments, clearArray: true);
        }
    }

    // The Type through which a member reference names its container, when member lookup established it.
    private BoundType? ReferenceDeclaringType(Koto use)
        => ReferenceName(use) is MemberAccessKoto member && this.memberSelections.TryGetValue(member, out var selection) ? selection.DeclaringType : null;

    // The declaring Type that binds the slots of a generic container whose member is referenced.
    private BoundType? ReferenceContainer(Koto use, BindingSymbol candidate)
        => this.ReferenceDeclaringType(use) is { } declaring && HirTables.Symbol(candidate.Scope.Owner)?.Schema is { GenericSlots.Count: > 0 } && ContainerBound(candidate, declaring) ? declaring : null;

    // A fixed Function or Callable signature can select a function reference after the outer candidate is determined.
    private bool TakesCallableContext(FunctionGroup group)
    {
        foreach (var candidate in group)
        {
            if (candidate.Declaration is FunctionKoto function)
            {
                for (var i = 0; i < function.Parameters.Count; i++)
                {
                    if (HirTables.TypeOf(function.Parameters[i].Type) is { } type && this.TryCallable(type, this.ConstraintScope(function), out _, out _))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    // SPEC 7.3: a Type-qualified instance function reference is unbound; its self is an ordinary parameter.
    private bool UnboundMemberReference(Koto use)
        => ReferenceName(use) is MemberAccessKoto member && this.CallReceiver(member) is null;

    // SPEC 7.3.4, 7.3.2: value.method without invocation forms no bound-method value: a value-qualified use of a group with a receiver
    // shape, whatever its head (FunctionGroup.ReceiverShape), whose stating candidate the record relates; else none.
    private BindingSymbol? BoundMethodReference(Koto use, BindingSymbol symbol)
        => ReferenceName(use) is MemberAccessKoto member && this.CallReceiver(member) is not null ? this.GroupOf(use, symbol).ReceiverShape : null;

    // SPEC 7.3.4: the family's one record (R7-E3 E3c-2), the method the value names as Related role 0, whose declaration shows the receiver
    // it would need; fact-less when no method is at hand. B1 none at each site: each returns at once, and BoundMethodReference fails nothing.
    private BoundType? FailBoundMethodValue(Koto use, Koto? method)
        => method is FunctionKoto declaration ? this.Record(use, BindingRequirement.BoundMethodValue, [new(ProblemFactKind.Related, this.FactSite(declaration), 0)])
            : this.Record(use, BindingRequirement.BoundMethodValue, []);

    // SPEC 10.5.3: the one closed declaration of a group whose reference needs no S, or none.
    private BindingSymbol? IndependentFunctionItem(Koto use, BindingSymbol? head)
    {
        var declaring = this.ReferenceDeclaringType(use);
        return this.GroupOf(use, head).Single is { Declaration: FunctionKoto { GenericArguments.Count: 0 } function } single &&
            (function.TypeConstraints.Count == 0 || ContainerBound(single, declaring)) && !UnsupportedReference(single, this.UnboundMemberReference(use), declaring) ? single : null;
    }

    // SPEC 10.5.3, 10.5.1 (R7-M221; F's ruling 10:34): whether a function reference needs S, by its classification
    // (ClassifyItemReference): an unfixed one; an explicit list unless it selects one candidate whose slots it binds
    // (ExplicitReferenceValue; a partly written list still needs it); a requirement reference only where its binding selects among
    // members by an expected Type (RequirementNeedsSignature). A bound-method value and the group's one closed declaration need none.
    // One that needs none is independently typable, bound as its Function Item at every classified position. The one predicate of the
    // gates that keep a reference waiting (P1 PrepareArgument, P2 AtArgumentPosition), whose Reference record the waiting readers trust
    // (FixesWithoutExpectation).
    private bool NeedsCallSignature(Koto use, BindingSymbol head, BindingScope scope)
        => this.ClassifyItemReference(use, head) switch
        {
            { Kind: ItemReference.Requirement } reference => this.RequirementNeedsSignature(use, reference.Requirements!),
            { Kind: ItemReference.Explicit } => !this.ExplicitReferenceValue(use, head, scope),
            { Kind: ItemReference.Unfixed } => true,
            _ => false,
        };

    // SPEC 10.5.3, 7.7.4, 7.3.4 (R7-M221): the one classification of a Function Item reference, read by its binders (BindFunctionItem,
    // and BindFunctionReference at S) and by NeedsCallSignature, so that they cannot diverge. In that order: a requirement reference
    // through a constrained Type (its group, ReferenceRequirements), a value-qualified method, which forms no bound-method value (its
    // group's stating candidate), an explicit Type-argument list, the group's one closed declaration (IndependentFunctionItem), else
    // unfixed. It reads published facts only and records nothing.
    private ItemClassification ClassifyItemReference(Koto use, BindingSymbol symbol)
    {
        if (this.ReferenceRequirements(use) is { } requirements)
        {
            return new(ItemReference.Requirement, requirements, null);
        }

        if (this.BoundMethodReference(use, symbol) is { } method)
        {
            return new(ItemReference.BoundMethod, null, method);
        }

        if (KotoHelper.UnwrapParentheses(use) is GenericsKoto)
        {
            return new(ItemReference.Explicit, null, null);
        }

        return this.IndependentFunctionItem(use, symbol) is { } single ? new(ItemReference.Independent, null, single) : new(ItemReference.Unfixed, null, null);
    }

    private BoundType? BindFunctionItem(Koto use, BindingSymbol symbol, BindingScope scope)
    {
        var reference = this.ClassifyItemReference(use, symbol);
        switch (reference.Kind)
        {
            case ItemReference.Requirement:
                return this.BindRequirementItem(use, reference.Requirements!, scope);
            case ItemReference.BoundMethod:
                return this.FailBoundMethodValue(use, reference.Found!.Declaration);
            case ItemReference.Explicit:
                return this.BindExplicitFunctionItem(use, (GenericsKoto)KotoHelper.UnwrapParentheses(use), symbol, scope);
            case ItemReference.Unfixed:
                return this.FailUnfixedReference(use, symbol);
        }

        return this.FormFunctionItem(use, reference.Found!, [], [], scope); // Independent: the group's one closed declaration.
    }

    // SPEC 10.5, 8.3.3 Finality, 15.3.6: the Item of a reference whose declaration is known, its declared signature and its Constraints
    // proven over the bound arguments. While a body is bound, an Unknown that read a region with no answer yet (ValueIn's deferral fact), or that a relation of the body may prove (RelatesOrigins; the Item
    // leaves it, OweMemberEvidence), is no verdict, as an erasure's Owned part is none (DecideErasure): the Item stands, and the reference that waits owes its obligation
    // whatever its Type names (AddRow keeps one), so its arguments are judged once every body is bound (JudgeErasedOwned,
    // ProveItemArguments; PLAN G2331). That judgment leaves its own facts, so this one's are dropped.
    private BoundType? FormFunctionItem(Koto use, BindingSymbol symbol, ReadOnlySpan<BoundType?> arguments, ReadOnlySpan<BoundLength?> lengths, BindingScope scope)
    {
        var (function, container) = ((FunctionKoto)symbol.Declaration, this.ReferenceContainer(use, symbol));
        this.failedCause = null;
        var proof = this.CheckSignatureTypeConstraints(function, use);
        var signed = proof == ConstraintProof.Proven;
        var held = this.readsUnboundedRegion;
        this.readsUnboundedRegion = false;
        proof = CombineProof(proof, this.ReferenceArgumentProof(function, arguments, scope, container, use, lengths), true);
        var waits = signed && proof == ConstraintProof.Unknown && this.formingBody.IsBody && (this.readsUnboundedRegion || this.RelatesOrigins(symbol));
        this.readsUnboundedRegion = held;
        if (waits)
        {
            _ = this.TakeClauseFact(use);
            _ = this.TakeUnknownFact();
        }
        else if (proof != ConstraintProof.Proven)
        {
            this.RequireClauses(use, proof, this.capabilityMode);
            return null;
        }

        var item = this.CompleteFunctionItem(use, symbol, arguments, container, lengths);
        if (waits && item is not null)
        {
            this.AddObligation(new(BindingObligationKind.Owned, KotoHelper.UnwrapParentheses(use), BindingDeadline.BodyOrigins, item));
        }

        return item;
    }

    // SPEC 10.5: without a fixed expected call signature, a reference is a value only when one candidate remains and that
    // candidate has no unbound own slots. Forms whose references are not yet selected stay explicitly unsupported.
    private BoundType? FailUnfixedReference(Koto use, BindingSymbol symbol)
    {
        var unbound = this.UnboundMemberReference(use);
        var declaring = this.ReferenceDeclaringType(use);
        var group = this.GroupOf(use, symbol);
        if (UnsupportedGroup(group, unbound, declaring))
        {
            return this.Record(use, BindingRequirement.Unsupported, []); // No later context makes the form a value (SPEC 23.1.1).
        }

        var count = 0;
        FunctionKoto? only = null;
        FunctionKoto? duplicate = null;
        foreach (var candidate in group)
        {
            this.BindHeader(candidate);
            var function = (FunctionKoto)candidate.Declaration;
            if (function.GenericArguments.Count == 0 && function.TypeConstraints.Count != 0 && !ContainerBound(candidate, declaring))
            {
                return this.RecordPending(use, BindingRequirement.Unsupported, []);
            }

            (only, count, duplicate) = this.RepeatsAnother(function) ? (only, count, function) : (function, count + 1, duplicate);
        }

        if (duplicate is not null && count <= 1 && only is not { GenericArguments.Count: > 0 })
        {
            return this.CompleteDependent(use, duplicate); // SPEC 9.1, 23.1.2: without the Duplicate it names the one that is left.
        }

        if (count == 1)
        {
            // SPEC 10.5: its first Type parameter is the slot nothing binds (role 0), as at a call (FailUnboundSlots).
            return only!.GenericArguments.Count != 0
                ? this.Record(use, BindingRequirement.UnboundTypeArgument, [new(ProblemFactKind.Related, this.FactSite(only.GenericArguments[0]), 0)])
                : this.Record(use, BindingRequirement.UnboundTypeArgument, []);
        }

        // A reference use, no call: each earlier failure returns, so the record is always written (R7-E3 E3b delta 2.4).
        foreach (var candidate in group)
        {
            var item = this.types.Intern(BoundTypeKind.FunctionItem, candidate, SemanticsKind.Owner, []);
            this.CandidateFacts((FunctionKoto)candidate.Declaration, null, CandidateFlags.UnfixedReference, this.FunctionItemSignature(item) is { } signature ? (use, signature, null) : null);
        }

        this.Record(use, BindingRequirement.Ambiguous, CollectionsMarshal.AsSpan(this.candidateFacts));
        this.candidateFacts.Clear();
        return null;
    }

    // SPEC 10.5: a reference whose explicit Type arguments select exactly one candidate does not need the call's signature; it
    // is an independently typable argument whose Item signature is evidence (SPEC 10.8). Nothing is reported here.
    private bool ExplicitReferenceValue(Koto argument, BindingSymbol symbol, BindingScope scope)
    {
        if (KotoHelper.UnwrapParentheses(argument) is not GenericsKoto explicitReference)
        {
            return false;
        }

        var count = explicitReference.TypeArguments.Count;
        var candidates = 0;
        foreach (var candidate in this.GroupOf(argument, symbol))
        {
            this.BindHeader(candidate);
            if (candidate.Declaration is FunctionKoto function && function.GenericArguments.Count == count && this.ReferenceArgumentKinds(explicitReference, function, scope) && this.Accessible(candidate, scope))
            {
                candidates++;
            }
        }

        return candidates == 1;
    }

    // SPEC 10.5: without a fixed expected call signature, a reference with explicit Type arguments is a value when exactly one
    // candidate takes those arguments; its Constraints are proven for them.
    private BoundType? BindExplicitFunctionItem(Koto use, GenericsKoto explicitReference, BindingSymbol symbol, BindingScope scope)
    {
        var unbound = this.UnboundMemberReference(use);
        var declaring = this.ReferenceDeclaringType(use);
        var count = explicitReference.TypeArguments.Count;
        BindingSymbol? selected = null;
        FunctionKoto? duplicate = null;
        var candidates = 0;
        foreach (var candidate in this.GroupOf(use, symbol))
        {
            this.BindHeader(candidate);
            if (candidate.Declaration is not FunctionKoto function || function.GenericArguments.Count != count || !this.ReferenceArgumentKinds(explicitReference, function, scope) || !this.Accessible(candidate, scope))
            {
                continue;
            }

            if (UnsupportedReference(candidate, unbound, declaring))
            {
                return this.Record(use, BindingRequirement.Unsupported, []);
            }

            (selected, candidates, duplicate) = this.RepeatsAnother(function) ? (selected, candidates, function) : (candidate, candidates + 1, duplicate);
        }

        if (duplicate is not null && candidates <= 1)
        {
            return this.CompleteDependent(use, duplicate); // SPEC 9.1, 23.1.2: as FailUnfixedReference's.
        }

        if (candidates != 1)
        {
            return this.Record(use, candidates == 0 ? BindingRequirement.NoApplicableCandidate : BindingRequirement.Ambiguous, []);
        }

        var target = (FunctionKoto)selected!.Declaration;
        if (DirectCallOnly(target))
        {
            return this.Record(use, BindingRequirement.DirectCallFunctionValue, []);
        }

        var arguments = this.typeScratch.Rent(count);
        var lengths = this.lengthScratch.Rent(count);
        try
        {
            if (!this.ExplicitReferenceArguments(explicitReference, target, scope, arguments, lengths))
            {
                return this.RecordPending(use, BindingRequirement.NoApplicableCandidate, []);
            }

            return this.FormFunctionItem(use, selected, arguments.AsSpan(0, count), lengths.AsSpan(0, count), scope);
        }
        finally
        {
            this.typeScratch.Return(arguments, clearArray: true);
            this.lengthScratch.Return(lengths, clearArray: true);
        }
    }

    // The same declaration slots as a direct call: each slot holds a Type or a checked length, never a dummy Type.
    private bool ReferenceArgumentKinds(GenericsKoto reference, FunctionKoto function, BindingScope scope)
    {
        for (var i = 0; i < reference.TypeArguments.Count; i++)
        {
            if ((function.GenericArguments[i] is LengthParameterKoto) != this.IsLengthArgument(reference.TypeArguments[i], scope))
            {
                return false;
            }
        }

        return true;
    }

    private bool ExplicitReferenceArguments(GenericsKoto explicitReference, FunctionKoto function, BindingScope scope, BoundType?[] arguments, BoundLength?[] lengths)
    {
        for (var i = 0; i < explicitReference.TypeArguments.Count; i++)
        {
            var syntax = explicitReference.TypeArguments[i];
            var length = function.GenericArguments[i] is LengthParameterKoto;
            arguments[i] = length ? null : HirTables.TypeOf(syntax);
            lengths[i] = length ? this.BindLength(syntax, scope) : null;
            if (length ? lengths[i] is null : arguments[i] is null)
            {
                return false;
            }
        }

        return true;
    }

    private BoundType? CompleteFunctionItem(Koto use, BindingSymbol symbol, ReadOnlySpan<BoundType?> typeArguments = default, BoundType? declaringType = null, ReadOnlySpan<BoundLength?> lengthArguments = default)
        => this.CompleteFunctionItem(use, this.FunctionItemType(symbol, typeArguments, declaringType, lengthArguments));

    // A function item completed on its use, or null with the use failed when the selected function is `#Unsupported` (SPEC 7.3, 22.1).
    private BoundType? CompleteFunctionItem(Koto use, BoundType type)
    {
        var symbol = type.Symbol!;
        if (!this.SupportedFunction(use, symbol))
        {
            return null;
        }

        while (use is ParenthesizedKoto parentheses)
        {
            HirTables.WriteSymbol(use, symbol);
            Complete(use, type);
            use = parentheses.Operand;
        }

        HirTables.WriteSymbol(use, symbol);
        var name = use is GenericsKoto { Identifier: var identifier } ? identifier : use;
        if (!ReferenceEquals(name, use))
        {
            HirTables.WriteSymbol(name, symbol);
            Complete(name, type);
        }

        if (name is MemberAccessKoto member)
        {
            HirTables.WriteSymbol(member.Right, symbol);
            Complete(member.Right, type);
        }

        Complete(use, type);
        if (this.formingBody.IsBody && type.MayNameOrigin)
        {
            this.AddObligation(new(BindingObligationKind.Owned, use, BindingDeadline.BodyOrigins, type));
        }

        if (symbol.Declaration is FunctionKoto function && this.types.SubstOfItem(type) is { } bound)
        {
            // SPEC 8.6.1, 10.5.3, 15.6.1: forming the reference proves the function's Constraints and its where Types; a fit or a call of the
            // value owes those alone that name a call Origin (SPEC 15.3.7).
            var scope = this.ConstraintScope(use);
            var substitution = this.ReferenceSubstitution(bound);
            this.RequireWhereTypes(use, function, substitution, scope, null);
            this.OweMemberEvidence(symbol, substitution, ItemDeclaringType(type, function), scope, use);
            if (this.FunctionItemSignature(type) is { } signature && this.MayStore(signature, SemanticsKind.Ref))
            {
                this.SupplyConditions(symbol, substitution, ItemDeclaringType(type, function), scope, use);
            }
        }

        return type;
    }

    // SPEC 10.5, 8.3.3, 15.3.6 (PLAN G2297): the Constraints of a referenced function over its Item's bound arguments, judged again once
    // every body is bound (JudgeErasedOwned), as a call's are (RequireCallVerdicts): a later line may bound a region an argument names. It is
    // the first verdict of a reference that waited (FormFunctionItem).
    private ConstraintProof ProveItemArguments(BoundType item, Koto use)
    {
        var function = (FunctionKoto)item.Symbol!.Declaration;
        var arguments = this.typeScratch.Rent(function.GenericArguments.Count);
        try
        {
            CopyItemArguments(item, function, arguments);
            return this.ReferenceArgumentProof(function, arguments, this.ConstraintScope(use), ItemDeclaringType(item, function), use, item.LengthArguments);
        }
        finally
        {
            this.typeScratch.Return(arguments, clearArray: true);
        }
    }

    private BoundType FunctionItemType(BindingSymbol symbol, ReadOnlySpan<BoundType?> typeArguments, BoundType? declaringType = null, ReadOnlySpan<BoundLength?> lengthArguments = default)
    {
        if (typeArguments.IsEmpty && declaringType is null && lengthArguments.IsEmpty)
        {
            return this.types.Intern(BoundTypeKind.FunctionItem, symbol, SemanticsKind.Owner, []);
        }

        var components = this.RentTypes(typeArguments.Length + (declaringType is null ? 0 : 1));
        var count = 0;
        var hasLength = false;
        try
        {
            for (var i = 0; i < typeArguments.Length; i++)
            {
                if (typeArguments[i] is { } argument)
                {
                    components[count++] = argument;
                }

                hasLength |= i < lengthArguments.Length && lengthArguments[i] is not null;
            }

            if (declaringType is not null)
            {
                components[count++] = declaringType;
            }

            return this.types.Intern(BoundTypeKind.FunctionItem, symbol, SemanticsKind.Owner, components.AsSpan(0, count), lengthArguments: hasLength ? lengthArguments : default);
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }
}
