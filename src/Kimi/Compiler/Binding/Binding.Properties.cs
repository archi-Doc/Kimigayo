// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private PropertyTypeVisitor? propertyTypeVisitor;

    internal static BoundAccessor Accessor(PropertyAccessorKoto syntax)
    {
        var property = HirTables.Symbol((PropertyKoto)syntax.Parent!)!.Property!;
        return syntax.AccessorKind == PropertyAccessorKind.Get ? property.Getter : property.Setter;
    }

    private static bool NarrowerAccess(ModifierKind inner, ModifierKind outer) => outer switch
    {
        ModifierKind.Public => inner is ModifierKind.ProtectedOrInternal or ModifierKind.Protected or ModifierKind.Internal or ModifierKind.ProtectedAndInternal or ModifierKind.Private,
        ModifierKind.ProtectedOrInternal => inner is ModifierKind.Protected or ModifierKind.Internal or ModifierKind.ProtectedAndInternal or ModifierKind.Private,
        ModifierKind.Protected or ModifierKind.Internal => inner is ModifierKind.ProtectedAndInternal or ModifierKind.Private,
        ModifierKind.ProtectedAndInternal => inner == ModifierKind.Private,
        _ => false,
    };

    private static Koto? PropertySignatureOwner(Koto use)
    {
        for (var node = use; node.Parent is { } parent; node = parent)
        {
            if (parent is PropertyAccessorKoto accessor)
            {
                return ReferenceEquals(node, accessor.ReceiverType) || ReferenceEquals(node, accessor.ValueType) || ReferenceEquals(node, accessor.ReturnType) ? accessor : null;
            }

            if (parent is PropertyKoto property)
            {
                return ReferenceEquals(node, property.TypeKoto) ? property : null;
            }

            if (parent is FunctionKoto)
            {
                return null;
            }
        }

        return null;
    }

    // SPEC 11.3: an instance get reads through ref/Self and an instance set writes through uniq/Self. The shape is the outer
    // Semantics of the normalized receiver, so Origin annotations are free; the Core is judged by IsReceiverType.
    private static bool AccessorReceiverShapeMismatch(BoundAccessor accessor)
        => accessor.Receiver is { } receiver && receiver.Semantics != (accessor.Kind == PropertyAccessorKind.Get ? SemanticsKind.Ref : SemanticsKind.Uniq);

    // The Type an accessor's use takes: a `get` result or a stored `set` input; none for a computed `set`.
    private static BoundType? UsedType(BoundAccessor accessor)
        => accessor.Kind == PropertyAccessorKind.Get ? accessor.Result : accessor.Property.IsStored ? accessor.Input : null;

    // SPEC 11.3: the written Type in which a stored accessor restates its Property's.
    private static Koto? RestatedType(BoundAccessor accessor)
        => !accessor.Property.IsStored ? null : accessor.Kind == PropertyAccessorKind.Set ? accessor.Declaration!.ValueType : accessor.Declaration!.ReturnType;

    // SPEC 11.3, 11.4: the Type an accessor's use takes, a `get` result or a stored `set` input, is its Property's Type. A mismatch is
    // judged between formed Types only (one whose formation fails or that holds a value a limit left open judges nothing), once per pass, so the
    // declaration check that reports it (ValidateAccessor) and the uses that take the Property's Type instead (BindPropertyCall) agree. Where an
    // Origin of either rests on a failed entry (FormsOverFailure), that position holds and every other is compared, both ways (FitOrigin; SPEC 23.1.2).
    private bool AccessorTypeMismatch(BoundAccessor accessor)
        => accessor.TypeMismatch ??= accessor.Declaration is { } syntax && UsedType(accessor) is { } used &&
            accessor.Property.Type is { } type && !this.SameType(used, type, this.scopes[syntax]) &&
            (!(this.Rests(type) || this.Rests(used)) || !this.IsSubtypeAt(used, type, syntax, default) || !this.IsSubtypeAt(type, used, syntax, default)) &&
            !this.ContractType(used, this.scopes[syntax]).ContainsRested && !this.ContractType(type, this.scopes[syntax]).ContainsRested &&
            this.CheckTypeConstraints(used, this.scopes[syntax], syntax) == ConstraintProof.Proven && this.CheckTypeConstraints(type, this.scopes[syntax], syntax) == ConstraintProof.Proven;

    private void IndexAccessor(PropertyAccessorKoto syntax, BindingScope scope)
    {
        var accessor = Accessor(syntax);
        var property = accessor.Property;
        accessor.TypeMismatch = null;
        if (accessor.SignatureSymbol is not { } signature || !ReferenceEquals(signature.Declaration, syntax))
        {
            accessor.SignatureSymbol = new(syntax.AccessorText, BindingSymbolKind.PropertyAccessor, syntax, property.Symbol.Scope);
        }

        accessor.SignatureSymbol.Scope = property.Symbol.Scope;
        accessor.SignatureSymbol.Type = null;
        HirTables.WriteSymbol(syntax, accessor.SignatureSymbol);
        if (syntax.ReceiverType is not null || (!accessor.IsStandard && IsInstanceMember(property.Symbol)))
        {
            if (accessor.SelfSymbol is null || !ReferenceEquals(accessor.SelfSymbol.Declaration, syntax))
            {
                accessor.SelfSymbol = new("self", BindingSymbolKind.Parameter, syntax, scope) { Slot = 0 };
            }

            accessor.SelfSymbol.Scope = scope;
            scope.Values.Add("self", accessor.SelfSymbol);
        }

        if (syntax.AccessorKind == PropertyAccessorKind.Set && !accessor.IsStandard)
        {
            if (accessor.ValueSymbol is null || !ReferenceEquals(accessor.ValueSymbol.Declaration, syntax))
            {
                accessor.ValueSymbol = new("value", BindingSymbolKind.Parameter, syntax, scope) { Slot = 1 };
            }

            accessor.ValueSymbol.Scope = scope;
            scope.Values.Add("value", accessor.ValueSymbol);
        }

        if (property.IsStored && syntax.Body is not null)
        {
            accessor.StorageSymbol ??= new("storage", BindingSymbolKind.Storage, property.Declaration, scope);
            accessor.StorageSymbol.Scope = scope;
            scope.Values.Add("storage", accessor.StorageSymbol);
        }
    }

    private bool BindPropertyHeader(BoundProperty property)
    {
        var syntax = property.Declaration;
        var scope = this.DeclarationScope(property.Symbol);
        this.BindAccessorReceiver(property.Getter);
        this.BindAccessorReceiver(property.Setter);
        var getterScope = property.Getter.Declaration is { } get ? this.scopes[get] : scope;
        property.Symbol.Type = this.BindType(syntax.TypeKoto!, property.IsStored ? scope : getterScope); // SPEC 11.6: stated, or the parser's recovery Type.
        this.BindAccessorSignature(property.Getter); // SPEC 11.3: they read the Property's Type, a withheld one's formed value as a function's symbols do.
        this.BindAccessorSignature(property.Setter);
        if (Withheld(syntax.TypeKoto, property.Symbol.Type))
        {
            return false;
        }

        this.CompleteAccessorSignature(property.Getter);
        this.CompleteAccessorSignature(property.Setter);
        return true;
    }

    private void BindAccessorReceiver(BoundAccessor accessor)
    {
        if (!accessor.IsPresent)
        {
            return;
        }

        var property = accessor.Property;
        var syntax = accessor.Declaration;
        var declaredAccess = syntax is null ? ModifierKind.NoModifier : syntax.Modifier.ExtractAccessibilityModifiers();
        accessor.Access = declaredAccess == ModifierKind.NoModifier ? DeclarationAccess(property.Symbol) : declaredAccess;
        if (accessor.IsStandard)
        {
            return;
        }

        var scope = this.scopes[syntax!];
        if (RestatedType(accessor) is not null)
        {
            this.OriginDeclarationFor(syntax!); // What it omits is a pending slot (BindAccessorSignature).
        }

        this.BeginOriginDeclaration(syntax!, scope);
        if (syntax!.ReceiverType is { } receiver)
        {
            accessor.Receiver = this.BindType(receiver, scope);
        }
        else if (IsInstanceMember(property.Symbol))
        {
            var self = this.DeclarationSelf(HirTables.Symbol(property.Symbol.Scope.Owner)!);
            accessor.Receiver = this.types.Intern(BoundTypeKind.Semantics, null, accessor.Kind == PropertyAccessorKind.Get ? SemanticsKind.Ref : SemanticsKind.Uniq, [self], origin: this.OriginAtom(syntax, OriginKind.Input, 0));
        }

        if (accessor.SelfSymbol is { } symbol)
        {
            symbol.Type = accessor.Receiver;
        }
    }

    private void BindAccessorSignature(BoundAccessor accessor)
    {
        if (!accessor.IsPresent)
        {
            return;
        }

        var property = accessor.Property;
        var syntax = accessor.Declaration;
        if (accessor.IsStandard)
        {
            return; // Its signature is its Property's Type (BoundAccessor).
        }

        var scope = this.scopes[syntax!];
        if (accessor.Kind == PropertyAccessorKind.Set)
        {
            accessor.Input = syntax!.ValueType is { } input ? this.BindType(input, scope) : this.BindImplicitSetterInput(property, accessor, scope);
            if (accessor.ValueSymbol is { } symbol)
            {
                symbol.Type = accessor.Input;
            }
        }

        accessor.Result = syntax!.ReturnType is { } result ? this.BindType(result, scope) : accessor.Kind == PropertyAccessorKind.Get ? property.Type : BoundType.Unit;
        accessor.SignatureSymbol!.Type = accessor.Result;
    }

    // SPEC 11.3, 15.3.3: the Origins of a written accessor's signature, completed once, and the Types that take them; what a stored one omits is its
    // Property's Origin at the same place.
    private void CompleteAccessorSignature(BoundAccessor accessor)
    {
        if (!accessor.IsPresent || accessor.IsStandard)
        {
            return;
        }

        var syntax = accessor.Declaration!;
        var declaration = this.originDeclarations.GetValueOrDefault(syntax);
        if (accessor.Property.Type is { } storage && RestatedType(accessor) is { } restated && HirTables.TypeOf(restated) is { } written)
        {
            this.InheritPlaces(declaration!, restated, 1, storage, written);
        }

        this.CompleteOriginDeclaration(declaration);
        accessor.Receiver = (syntax.ReceiverType is null ? null : HirTables.TypeOf(syntax.ReceiverType)) ?? accessor.Receiver;
        accessor.Input = (syntax.ValueType is null ? null : HirTables.TypeOf(syntax.ValueType)) ?? accessor.Input;
        accessor.Result = (syntax.ReturnType is null ? null : HirTables.TypeOf(syntax.ReturnType)) ?? accessor.Result;
        accessor.SignatureSymbol!.Type = accessor.Result;
        if (accessor.SelfSymbol is { } self)
        {
            self.Type = accessor.Receiver;
        }

        if (accessor.ValueSymbol is { } value)
        {
            value.Type = accessor.Input;
        }
    }

    private BoundType? BindImplicitSetterInput(BoundProperty property, BoundAccessor setter, BindingScope scope)
    {
        var syntax = property.Declaration.TypeKoto!;
        if (property.Type is { } completed && !completed.CarriesAnyOrigin)
        {
            return completed;
        }

        // The shared header has two position-sensitive meanings. Reuse syntax temporarily,
        // retaining only the getter's annotation on it and the setter's complete semantic Type.
        var visitor = this.propertyTypeVisitor ??= new(this);
        var start = visitor.Snapshots.Count;
        visitor.Visit(syntax);
        try
        {
            var result = this.BindType(syntax, scope, new(TypePosition.Parameter, setter.Binder, 1, true));
            for (var i = start; i < visitor.Snapshots.Count; i++)
            {
                var node = visitor.Snapshots[i].Node;
                if (this.RecordedFailure(node) != BindingRequirement.None)
                {
                    this.RecordCopy(setter.Binder, node);
                }
            }

            return result;
        }
        finally
        {
            visitor.Restore(start);
        }
    }

    private void ValidateProperties(BindingMode mode)
    {
        // Projection normalization must not erase signature access or input constraints.
        // Check before publishing Property verification or building conformance witnesses.
        for (var i = 0; i < this.projectionUses.Count; i++)
        {
            var use = this.ProjectionUse(i);
            var declaration = PropertySignatureOwner(use.Use);
            var syntax = declaration as PropertyKoto ?? declaration?.Parent as PropertyKoto;
            if (syntax is null || HirTables.Symbol(syntax)?.Property is not { } property)
            {
                continue;
            }

            var domain = syntax.IsContractRequirement ? HirTables.Symbol(property.Symbol.Scope.Owner)! : HirTables.Symbol(declaration!)!;
            if (this.InaccessibleProjection(use.Use, use.Type, use.Contract, domain) is { } inaccessible)
            {
                this.RecordAccess(declaration!, inaccessible, use.Use);
            }

            this.RequireOutcome(declaration!, this.CheckTypeConstraints(use.Type, this.ConstraintScope(use.Use), declaration!), mode, use.Use); // The projection states its subject's requirement.
        }

        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is not PropertyKoto syntax || HirTables.Symbol(syntax)?.Property is not { } property)
            {
                continue;
            }

            // The header/storage Type belongs to the Property domain even when
            // every accessor has narrower access. Requirements inherit the Contract domain.
            var domain = syntax.IsContractRequirement ? HirTables.Symbol(property.Symbol.Scope.Owner)! : property.Symbol;
            if (property.Type is { } type && this.InaccessibleType(type, domain, domain) is { } inaccessible)
            {
                this.RecordAccess(syntax, inaccessible, syntax.TypeKoto);
            }

            // SPEC 23.1.2 (E3e Revision 2): a Property whose written Type holds a failed occurrence rests on it at its certificate.
            var failedType = this.RecordedFailure(syntax) == BindingRequirement.None ? this.FailedWrittenType(syntax) : null;
            if (failedType is not null)
            {
                this.CompleteDependent(syntax, failedType);
            }

            var proof = this.ValidateAccessor(property.Getter);
            proof = CombineProof(proof, this.ValidateAccessor(property.Setter), true);
            property.IsVerified = proof == ConstraintProof.Proven && this.RecordedFailure(syntax) == BindingRequirement.None && failedType is null && !this.InvalidDeclarationContext(syntax);

            // SPEC 23.1.2: an accessor's own declaration Error explains the Property's failed verification; a second record at
            // the Property would restate it, as one of a Property that already failed for want of a Type would. Every other failure is the
            // Property's own problem, or names the failed declaration context its accessors read.
            var explainedByAccessor = proof == ConstraintProof.Error &&
                ((property.Getter.Declaration is { } getter && (HirTables.State(getter) == BindingState.Invalid || this.HasUnresolvedPrerequisite(getter))) ||
                (property.Setter.Declaration is { } setter && (HirTables.State(setter) == BindingState.Invalid || this.HasUnresolvedPrerequisite(setter))));
            if (proof != ConstraintProof.Proven && !explainedByAccessor && (property.Type is not null || this.RecordedFailure(syntax) == BindingRequirement.None))
            {
                this.RequireConstraint(syntax, proof, mode, proof == ConstraintProof.Error ? this.ConformanceDiagnosticCause(property.Symbol.Scope.Owner) ?? this.InvalidDeclarationContextCause(syntax) : null);
            }
        }
    }

    private ConstraintProof ValidateAccessor(BoundAccessor accessor)
    {
        if (!accessor.IsPresent)
        {
            return ConstraintProof.Proven;
        }

        var property = accessor.Property;
        var syntax = accessor.Declaration;
        if (syntax is not null && HirTables.State(syntax) == BindingState.Invalid)
        {
            return ConstraintProof.Error;
        }

        // SPEC 11.3, 11.4, 23.1.2: the accessor's own checks read neither its declaration context nor a formation proof, so they run
        // before both and report beside their failures: its access, its receiver's Type and shape, then the Type a use takes, the
        // Property's. One node holds one failure, so a mismatch beside another of them goes unreported.
        if (syntax is not null && syntax.Modifier.ExtractAccessibilityModifiers() != ModifierKind.NoModifier && !NarrowerAccess(accessor.Access, DeclarationAccess(property.Symbol)))
        {
            // SPEC 11.3.2: a word broader than its Property's: no declaration's accessibility fails to cover a use, so no fact (the
            // Property bounds the word, not RecordAccess' role 0).
            this.RecordNumbered(syntax, BindingRequirement.Access, []);
            return ConstraintProof.Error;
        }

        var owner = property.Symbol.Scope.Owner;
        if (!accessor.IsStandard && (syntax?.ReceiverType is null || accessor.Receiver is not null))
        {
            var instance = IsInstanceMember(property.Symbol);
            if (instance
                ? !this.IsReceiverType(accessor.Receiver, HirTables.Symbol(owner)!)
                : accessor.Receiver is not null)
            {
                this.Record(syntax!, BindingRequirement.InvalidTypeFormation, []);
                return ConstraintProof.Error;
            }

            // SPEC 11.3: the receiver has the shape of its operation. The body was checked with the written receiver, so this
            // declaration error adds no body errors; a use that only the written shape rejects rests on it (ReceiverRestsOnAccessorShape).
            if (instance && AccessorReceiverShapeMismatch(accessor))
            {
                this.Record(syntax!, BindingRequirement.AccessorReceiverShape, []);
                return ConstraintProof.Error;
            }
        }

        if (!accessor.IsStandard && this.AccessorTypeMismatch(accessor))
        {
            this.RecordTypeMismatch(syntax!, syntax!, UsedType(accessor)!, accessor.Property.Type!, ComparisonFailure.Shape);
            return ConstraintProof.Error;
        }

        if (syntax is not null)
        {
            // Header failures leave the operation unavailable, not a disproven receiver or conformance.
            var missing = accessor.Receiver is null ? syntax.ReceiverType : null;
            missing ??= accessor.Kind == PropertyAccessorKind.Set && accessor.Input is null ? syntax.ValueType : null;
            missing ??= accessor.Result is null ? syntax.ReturnType : null;
            if (missing is not null)
            {
                this.CompleteDependent(syntax, missing);
                return ConstraintProof.Error;
            }
        }

        if (this.InvalidDeclarationContextCause(property.Declaration) is { } context)
        {
            this.AddPrerequisite(property.Declaration, context); // The Property's proof rests on its invalid declaration context.
            return ConstraintProof.Error;
        }

        if (property.Type is null || accessor.Result is null || UnresolvedTypeDeclarationContext(property.Declaration))
        {
            return ConstraintProof.Unknown;
        }

        // A resolved signature can still contain a constructed Type whose input
        // constraints fail. Validate before publishing a Property certificate.
        var scope = syntax is null ? this.DeclarationScope(property.Symbol) : this.scopes[syntax];
        var site = (Koto?)syntax ?? property.Declaration; // The accessor's declaration judges its Types (QuerySite).
        var formation = CombineProof(this.CheckTypeConstraints(property.Type, scope, site), this.CheckTypeConstraints(accessor.Result, scope, site), true);
        if (accessor.Input is { } inputType)
        {
            formation = CombineProof(formation, this.CheckTypeConstraints(inputType, scope, site), true);
        }

        if (accessor.Receiver is { } receiverSignature)
        {
            formation = CombineProof(formation, this.CheckTypeConstraints(receiverSignature, scope, site), true);
        }

        if (formation != ConstraintProof.Proven)
        {
            return formation;
        }

        if (accessor.IsStandard)
        {
            return ConstraintProof.Proven;
        }

        var compared = accessor.Kind == PropertyAccessorKind.Get ? accessor.Result : accessor.Input;
        if (compared is null)
        {
            return ConstraintProof.Unknown;
        }

        if (accessor.Kind == PropertyAccessorKind.Set && !ReferenceEquals(accessor.Result, BoundType.Unit))
        {
            this.RecordTypeMismatch(syntax!, syntax!, accessor.Result!, BoundType.Unit, ComparisonFailure.Shape);
            return ConstraintProof.Error;
        }

        var domain = property.Declaration.IsContractRequirement ? HirTables.Symbol(property.Symbol.Scope.Owner)! : accessor.SignatureSymbol!;
        // SPEC 9.4.4: each accessor component is its own part (one problem each).
        var exposed = false;
        if (this.InaccessibleType(accessor.Result, domain, domain) is { } result)
        {
            this.RecordAccess(syntax!, result, syntax!.ReturnType);
            exposed = true;
        }

        if (accessor.Input is { } input && this.InaccessibleType(input, domain, domain) is { } value)
        {
            this.RecordAccess(syntax!, value, syntax!.ValueType);
            exposed = true;
        }

        if (accessor.Receiver is { } receiverType && this.InaccessibleType(receiverType, domain, domain) is { } receiver)
        {
            this.RecordAccess(syntax!, receiver, syntax!.ReceiverType);
            exposed = true;
        }

        if (exposed)
        {
            return ConstraintProof.Error;
        }

        return property.IsStored && accessor.Kind == PropertyAccessorKind.Get ? this.ProveCopy(property.Type, property.Declaration) : ConstraintProof.Proven;
    }

    private BoundType? BindAccessorBody(PropertyAccessorKoto syntax, BindingScope scope)
    {
        var accessor = Accessor(syntax);
        this.BindHeader(accessor.Property.Symbol);
        if (syntax.Body is { } body)
        {
            var saved = this.EnterBody(AccessorBody(syntax)); // The accessor's own body (DECISIONS R4-M101 E1).
            try
            {
                var discards = ReferenceEquals(accessor.Result, BoundType.Unit);
                var actual = this.BindNode(body, scope, discards ? null : accessor.Result);
                var structural = this.ResultStructure();
                // SPEC 15.3.4, 15.6.5 (R7-O3 O3-A): the result fit is at the value, inside the accessor's body, as a function's (BindFunctionParts).
                if (!discards && body is not CodeBlockKoto && (KotoHelper.IsBodyExpression(body) || structural.CanComplete(body)) &&
                    actual is not null && accessor.Result is { } result && !this.FitsValueAt(actual, result, body, out var failure))
                {
                    this.FailMismatch(body, body, actual, result, failure);
                }
            }
            finally
            {
                this.LeaveBody(saved);
            }
        }

        return accessor.Result is { } stated ? Complete(syntax, stated) : this.CompleteUntyped(syntax, syntax.ReturnType, accessor.Property.Declaration.TypeKoto, accessor.Property.Declaration);
    }

    // SPEC 11.3, 23.1.2: a receiver rejected under an accessor's wrongly shaped written receiver, but accepted under the shape
    // its operation fixes, fails only because of that declaration error and rests on it; every other rejection stays direct.
    private bool ReceiverRestsOnAccessorShape(Koto node, BoundAccessor accessor, Koto receiver, BoundType actual, BoundType? declaringType, BoundMemberPath? path, BindingScope scope, bool explicitBorrow)
    {
        if (!AccessorReceiverShapeMismatch(accessor) || accessor.Declaration is not { } declaration)
        {
            return false;
        }

        var owner = HirTables.Symbol(accessor.Property.Symbol.Scope.Owner)!;
        var shaped = this.types.Intern(BoundTypeKind.Semantics, null, accessor.Kind == PropertyAccessorKind.Get ? SemanticsKind.Ref : SemanticsKind.Uniq, [this.DeclarationSelf(owner)], origin: this.OriginAtom(declaration, OriginKind.Input, 0));
        var required = declaringType is null ? shaped : this.MemberType(shaped, declaringType);
        if (required is null || !this.AdaptInput(receiver, FixedPattern.Open(required), actual, scope, path, declaringType, out _, out _, out _, explicitBorrow: explicitBorrow, receiver: true))
        {
            return false;
        }

        this.CompleteDependent(node, declaration);
        return true;
    }

    private sealed class PropertyTypeVisitor(Binding binding) : KotoVisitor
    {
        // Type and Origin share one semantic slot; restoring them separately would erase the saved Type.
        internal List<Snapshot> Snapshots { get; } = new();

        public override void Visit(Koto node)
        {
            this.Snapshots.Add(new(node, HirTables.Meaning(node), HirTables.Symbol(node), HirTables.State(node), binding.UnlinkProblems(node)));
            HirTables.WriteMeaning(node, null);
            HirTables.WriteState(node, BindingState.Unvisited);
            node.VisitChildren(this);
        }

        internal void Restore(int start)
        {
            for (var i = this.Snapshots.Count - 1; i >= start; i--)
            {
                var saved = this.Snapshots[i];
                HirTables.WriteMeaning(saved.Node, saved.Meaning);
                HirTables.WriteSymbol(saved.Node, saved.Symbol);
                HirTables.WriteState(saved.Node, saved.State);
                binding.RestoreProblems(saved.Node, saved.Problems);
            }

            this.Snapshots.RemoveRange(start, this.Snapshots.Count - start);
        }

        internal readonly record struct Snapshot(
            Koto Node, object? Meaning, BindingSymbol? Symbol, BindingState State, (int First, int Last, int Slot) Problems);
    }
}
