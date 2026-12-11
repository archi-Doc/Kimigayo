// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// BoundContracts (G705): the one path from a Contract reference written in source to its bound reference. SPEC 8.4.3, 8.5, 8.6, 9.7.
// - Responsibility: BindContractReference forms every written Contract reference: a parent (BuildContract), an associate selector
//   (BindAssociatedName), a projection qualifier (ProjectionQualifier), an effect target (EffectTarget)
//   and a requirement's Contract (BindRequirement); QualifierReference is its entry for a qualifier whose selection may be no Contract. It
//   owns every check of the written reference: the arity of its own list (`C<>` is parsed as one error argument), its own Type arguments
//   in the use-site context, its outer arguments from its path or the environment (9.7.1), its Origins, and the completion of its syntax.
// - Inputs: the reference's syntax, the declaration its lookup selected, the use-site scope. Outputs: the bound reference (the declaration
//   itself when it has no parameters, or for its own parameters inside it), each level completed with it; null after a located failure.
// - BoundContractReference interns the symbol of a reference Type already formed, and reads no syntax; a reference the library layer's
//   part holds is complete (State 2) from the library's seal and never rebuilt (PLAN G949 Stage 2 U4: the internal-invariant form). Its callers: that path, internal
//   Type substitution, a compiler-made reference of a library Contract (arithmetic operators), and readers of a formed reference
//   (ContractReferenceOf). ContractReferenceType is its inverse: a symbol's reference Type, a declaration's own reference its SelfType.
//   IdentityContractUnder is the one form of a Requirement Identity's declaring Contract under a reference (SPEC 8.9.2), read by its
//   rebuild and the effect bound reads.
// - Prohibitions: no other member forms a Contract's Constructed Type from Type-argument syntax. The path reads no subject, substitutes
//   nothing and answers no declaration query; queries by declaration (SatisfiesDeclaration, SelectConformance, IsRefinement over a
//   library Contract) take symbols the compiler holds, never a written Contract.
public sealed partial class Binding
{
    private readonly Dictionary<CollisionTerm, CollisionTerm> collisionSubstitutions = new();

    // MayUnify's identity input (O-639 (e) A1c): the view's classes met so far as variables, merged (parent per class root) and each with
    // its constructor (a constructed member, checked against the others at the class's first meeting, or the binder side's term it met);
    // cleared per MayUnify, capacity kept.
    private readonly Dictionary<int, int> collisionClassParent = new();

    private readonly Dictionary<int, CollisionTerm?> collisionClassValue = new();

    private readonly HashSet<CollisionTerm> collisionTermsRead = new(); // the occurs check's walk (Occurs): each term (a class's constructor) read once

    // Set by MayUnify; its walk's last reader clears it (MatchHead after its head terms, ReferencesRelate after MayUnify), so no table outlives its walk.
    private IdentityClasses? collisionIdentity;

    // SPEC 8.9.1, 8.2.3 Compared attributes (O-639 (e) A2): the last MayUnify found an exact unifier: it bound no node-side term (a
    // binder's slot bound by the other side's parts is the head's own variable), took no residual or occurs-check exit, and met only
    // compared attributes that are one object (UnifyConstructors). Set per MayUnify; read by MatchHead only. Under `identity` the residual
    // exit is unreached (UnifyTypes binds every projection and Semantics term as a variable).
    private bool collisionExact;

    // MayUnify's top (O-639 (e) A2): a Distinct member pair met (MarksTop); read by MatchHead only. Reset per MayUnify.
    private bool collisionTop;

    // MayUnify's second identity input (O-639 (e) A2): the open walk's own-selection reads, the Binding.projectionReads its head's pass made
    // (OwnRead.InWalk: one path's head, every frame of that pass, a rival's or a nested gate's same-frame records as walk copies; their
    // instances in Binding.readInstances). Binding.ReadProjections makes them before the walk, so unification still calls back into nothing.
    // MatchHead sets it for its walk alone and restores int.MaxValue (no read) after it, so no other MayUnify reads a read and MayUnify's
    // parameters do not grow.
    private int collisionReads = int.MaxValue;

    // The running pass's bound Contract references (PassPart.BoundContracts, EnterPass); a lookup finds the layer's part first.
    private Dictionary<BoundType, BindingSymbol> boundContracts;

    // SPEC 8.6.1, 9.7.1 (R7-N1e2-1R): a Contract use names its declaration, the selection its lookup published (its Symbols entry, written
    // once, never a bound reference), and the bound reference its Type arguments formed is its Type (the Meaning column). This writes
    // both at each level of a qualifier or selector (its parentheses and transparent wrappers down to its use): Unit when the reference is
    // the declaration itself. Readers take the reference through ContractReferenceOf.
    private static void CompleteQualifier(Koto qualifier, BindingSymbol selection, BindingSymbol reference)
    {
        var type = IsBoundContractReference(reference) ? reference.Type! : BoundType.Unit;
        for (Koto? level = qualifier; level is not null; level = level switch { ParenthesizedTypeKoto grouped => grouped.Type, TypeSemanticsKoto { IsTransparentWrapper: true } wrapper => wrapper.Type, _ => null })
        {
            HirTables.WriteSymbol(level, selection);
            Complete(level, type);
        }
    }

    // SPEC 9.7: the own Type-argument application of a written Contract reference, below a root-name form and its transparent wrappers;
    // null when no list is written. BindContractReference reads the list from it; BuildContract asks it only to keep a generic parent from
    // deferral.
    private static GenericsKoto? ContractApplication(Koto name)
    {
        if (name is SyntaxFormKoto { Akind: KotoKind.RootName, Operands: [{ } rooted] })
        {
            name = rooted;
            while (name is TypeSemanticsKoto { IsTransparentWrapper: true, Type: { } inner, OriginName: null, OriginExpression: null, OriginArguments: null })
            {
                name = inner;
            }
        }

        return name as GenericsKoto;
    }

    // SPEC F.5, F.6.2: the reference a Contract selector or a `.(C).` suffix writes, below its transparent wrappers and its own group, for
    // its formation (QualifierReference); a ContractReference is a NamedReference, so a group inside that group (`((C))`) writes none.
    private static Koto? WrittenReference(Koto selector)
    {
        var syntax = UnwrapTransparentType(selector)!;
        if (syntax is ParenthesizedTypeKoto group)
        {
            syntax = UnwrapTransparentType(group.Type)!;
        }

        return syntax is ParenthesizedTypeKoto ? null : syntax;
    }

    // UnifyTypes' variable term: a parameter, or (with MayUnify's identity) a residual term of no class, one variable keyed by its
    // interned Type.
    private static bool IsVariableTerm(BoundType type)
        => type.Kind is BoundTypeKind.Parameter or BoundTypeKind.AssociatedProjection or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication or BoundTypeKind.SemanticsAdaptation;

    // A binder's own variable (NormalizeCollisionTerm keeps a parameter's side only for its binder's slots; MayUnify's header): an overload
    // pair function's slot, or a conformance head's parameter, which the view's member binds.
    private static bool IsBinderSlot(CollisionTerm term)
        => term.Side != CollisionSide.None && term.Type.Kind == BoundTypeKind.Parameter;

    // SPEC 8.2.3 Structure, the compared attributes a BoundType carries: the layer Origin, the Origin arguments, a fixed array's length and
    // the length arguments, each one object on both sides (interned: equal constants are one object). UnifyConstructors' exactness.
    private static bool SameComparedAttributes(BoundType a, BoundType b)
    {
        if (!ReferenceEquals(a.Origin, b.Origin) || !ReferenceEquals(a.LengthExpression, b.LengthExpression) || a.OriginArguments.Count != b.OriginArguments.Count)
        {
            return false;
        }

        for (var i = 0; i < a.OriginArguments.Count; i++)
        {
            if (!ReferenceEquals(a.OriginArguments[i], b.OriginArguments[i]))
            {
                return false;
            }
        }

        for (var i = 0; i < a.LengthArguments.Length; i++)
        {
            if (!ReferenceEquals(a.LengthArguments[i], b.LengthArguments[i]))
            {
                return false;
            }
        }

        return true;
    }

    // The bound Contract reference a Contract use names: the one its Type is (BindContractReference, CompleteQualifier), else its selection.
    private BindingSymbol? ContractReferenceOf(Koto use)
        => HirTables.TypeOf(use) is { Symbol.Declaration: ContractKoto } reference ? this.BoundContractReference(reference) : HirTables.Symbol(use);

    // SPEC 8.4, 8.5.1, 9.7.1: the bound Contract reference a Contract qualifier names, formed from its Type arguments (BindContractReference,
    // which completes the qualifier with its Type and checks the arity, so a Contract with Type parameters named without its arguments
    // names none); a selection that is no Contract is itself; null when the reference fails.
    private BindingSymbol? QualifierReference(Koto qualifier, BindingSymbol selection, BindingScope scope)
        => selection.IsContract ? this.BindContractReference(qualifier, selection, scope) : selection;

    // Provisional mode (BU-151; SPEC 9.2, 9.5): a Contract use that formed no reference is pending when a name in it is missing and none
    // of it is rejected, the constraint visitor's one answer (HasUnresolvedConstraintSyntax). A use whose lookup selected nothing has no
    // mark yet: BindType over the published lookup records its missing name, as at every other Type position.
    private bool PendingReference(Koto use, BindingSymbol? selection, BindingScope scope)
    {
        if (this.capabilityMode != BindingMode.Provisional)
        {
            return false;
        }

        if (selection is null)
        {
            this.BindType(use, scope);
        }

        return this.HasUnresolvedConstraintSyntax(use);
    }

    private BindingSymbol? BindContractReference(Koto syntax, BindingSymbol declaration, BindingScope scope)
    {
        // SPEC 8.4, 9.7: a Contract's own Type parameters are supplied at the reference, as for a constructed struct Type, so every written
        // list, also one on a Contract without parameters, meets the arity check before the fast path. The list is read below a root-name
        // form too (`::C<i32>`, ContractApplication). An empty list `C<>` (F.6: no TypeArguments) is parsed as one error argument
        // (ParseGenericsPostfix), so this check or that argument's own failure rejects it: it is never an application.
        var unwrapped = syntax;
        while (unwrapped is TypeSemanticsKoto { IsTransparentWrapper: true, Type: { } inner })
        {
            unwrapped = inner;
        }

        var container = (DeclarationContainerKoto)declaration.Declaration;
        var generic = ContractApplication(unwrapped);
        if ((generic?.TypeArguments.Count ?? 0) != container.GenericParameterNodes.Count)
        {
            this.BindUnappliedArguments(generic, scope, this.TypeContext(syntax, scope).Nested);
            this.Fail(syntax, BindingFailure.TypeMismatch);
            return null;
        }

        if (declaration.Schema is not { GenericSlots.Count: > 0 } and not { Origins.Count: > 0 })
        {
            return declaration;
        }

        var context = this.TypeContext(syntax, scope) with { SuppressOuter = true };
        BoundType? own = null;
        if (generic is not null)
        {
            HirTables.WriteSymbol(generic.Identifier, declaration);
            HirTables.WriteState(generic.Identifier, BindingState.Resolved);
            own = this.BindTypeList(generic.TypeArguments, scope, context.Nested, BoundTypeKind.Constructed, declaration);
            if (own is null)
            {
                return null;
            }
        }

        var reference = this.BindContainerReference(syntax, declaration, scope, context, own is null ? [] : (BoundType[])own.Components);
        if (reference is null)
        {
            // Transitional, R7-E5 (E4c, B1, n2): a null reference reads BindContainerReference's record (its arity, its qualifier's
            // dependence, or a Core qualifier's Ambiguous at the member path, ContainerReferences.cs:319), so it keeps `Fail` until
            // R7-E5's per-problem inputs.
            this.Fail(syntax, BindingFailure.InvalidOrigin);
            return null;
        }

        // SPEC 15.3.2: a Contract declares no Origin slots, so CompleteOrigins returns null only after recording at `syntax` itself
        // (a binding set, TypeOrigins 109; B-4).
        reference = this.CompleteOrigins(reference, syntax as TypeSemanticsKoto, syntax, scope, context);
        if (reference is null)
        {
            return null;
        }

        if (reference.OriginArguments.Count != declaration.Schema.Origins.Count || reference.OriginArguments.Contains(null!))
        {
            this.Record(syntax, BindingFailure.InvalidOrigin, []);
            return null;
        }

        // The levels between a root-name form and its application resolve with the reference, as a parent's do (BuildContract). Each
        // written level forms the reference (FormedTypeRows, PLAN G1278: this is a written Contract reference's one path, so its formation
        // site), as BindType's completion forms a written Type occurrence.
        for (var level = generic is not null && unwrapped is SyntaxFormKoto { Akind: KotoKind.RootName, Operands: [{ } rooted] } ? rooted : null; level is not null; level = ReferenceEquals(level, generic) ? null : ((TypeSemanticsKoto)level).Type)
        {
            HirTables.WriteSymbol(level, declaration);
            FormedTypeRows.Add(level, this.formingBody);
            Complete(level, reference);
        }

        if (!ReferenceEquals(unwrapped, syntax))
        {
            FormedTypeRows.Add(unwrapped, this.formingBody);
            Complete(unwrapped, reference);
        }

        FormedTypeRows.Add(syntax, this.formingBody);
        Complete(syntax, reference);
        return this.BoundContractReference(reference);
    }

    // SPEC 8.4.1, 8.6.1: BoundContractReference's inverse, the reference Type a Contract symbol stands for: a bound reference's Type, or a
    // declaration symbol's SelfType, the declaration applied to its own parameters (`R<A>` written in R, which BoundContractReference
    // collapses to the symbol). Every reader that instantiates or substitutes a symbol's reference reads it, so the own reference is bound
    // like any other (InstantiatedContract, SubstituteConstraint, ProjectionContract). Precondition: `contract` is a bound reference (its
    // Type set) or a declaration symbol with a schema, which SelfType reads; a caller that may hold another symbol tests it first
    // (SubstituteConstraint and InstantiatedContract test its Type, the expansion walk its nodes).
    private BoundType ContractReferenceType(BindingSymbol contract)
        => IsBoundContractReference(contract) ? contract.Type! : this.SelfType(contract);

    private BindingSymbol BoundContractReference(BoundType reference)
    {
        if (ReferenceEquals(reference.Symbol!.Type, reference) || ReferenceEquals(this.SelfType(reference.Symbol), reference))
        {
            return reference.Symbol;
        }

        var found = PassPart.Find(PassPart.Parts(this.Library.Layer.Part.BoundContracts, this.boundContracts), reference, out var cached);
        if (found is not null && cached!.Contract!.State == 2)
        {
            return cached;
        }

        // PLAN G949 Stage 2 U4: a frozen entry is complete (State 2) at the seal and never reset (ResetContracts resets the running part
        // only), so a rebuild in place of one is a broken contract.
        if (ReferenceEquals(found, this.Library.Layer.Part.BoundContracts) && this.Library.Frozen)
        {
            throw new InvalidOperationException("A frozen bound Contract reference is incomplete after the library's seal (InternalInvariant; PLAN G949 Stage 2 U4).");
        }

        var declaration = reference.Symbol!;
        var bound = cached ?? new BindingSymbol(declaration.Name, declaration.Kind, declaration.Declaration, declaration.Scope);
        bound.Type = reference;
        bound.Schema = declaration.Schema;
        bound.Scope = declaration.Scope;
        var shape = bound.Contract ??= new(bound);
        shape.State = 2;
        shape.RequirementStorage.Clear();
        shape.ClauseStorage.Clear();
        shape.Seen.Clear();
        shape.SeenRequirements.Clear();
        foreach (var members in shape.MembersByName.Values)
        {
            members.Clear();
        }

        shape.AncestorStorage.Clear();
        shape.AssociatedStorage.Clear();
        if (declaration.Contract is { } original)
        {
            // Indexed loops: a warm rebind rebuilds every bound reference without allocating.
            shape.ClauseStorage.AddRange(original.ClauseStorage);
            for (var i = 0; i < original.RequirementStorage.Count; i++)
            {
                var source = original.RequirementStorage[i];
                var requirement = new BoundRequirement(source.Symbol, this.IdentityContractUnder(source.Contract, declaration, bound));
                if (!shape.SeenRequirements.Add(requirement))
                {
                    continue;
                }

                shape.RequirementStorage.Add(requirement);
                if (!shape.MembersByName.TryGetValue(requirement.Symbol.Name, out var members))
                {
                    shape.MembersByName.Add(requirement.Symbol.Name, members = new());
                }

                members.Add(requirement);
            }

            // SPEC 8.4.3, 8.6.1: a bound reference keeps the declaration's associated identities, and its ancestors are the
            // parents' bound references under this reference's substitution (Indexable<Key> of UniqIndexable<isize> is
            // Indexable<isize>); an ancestor without Type arguments keeps its declaration identity.
            for (var i = 0; i < original.AssociatedStorage.Count; i++)
            {
                var source = original.AssociatedStorage[i];
                var associated = new BoundRequirement(source.Symbol, this.IdentityContractUnder(source.Contract, declaration, bound));
                if (shape.SeenRequirements.Add(associated))
                {
                    shape.AssociatedStorage.Add(associated);
                }
            }

            for (var i = 0; i < original.AncestorStorage.Count; i++)
            {
                var ancestor = original.AncestorStorage[i];
                var boundAncestor = this.SubstituteRequirementContract(ancestor, reference);
                if (shape.Seen.Add(boundAncestor))
                {
                    shape.AncestorStorage.Add(boundAncestor);
                }
            }

            shape.AncestorStorage.Sort(static (left, right) => left.Contract!.Ancestors.Count.CompareTo(right.Contract!.Ancestors.Count));
        }

        if (cached is null)
        {
            this.boundContracts.Add(reference, bound);
        }

        return bound;
    }

    // SPEC 8.4.3, 8.9.2 (R7-M164): a Requirement Identity's declaring Contract under a bound Contract reference of the declaration: the
    // declaration itself becomes the reference, and any other (an ancestor's) is substituted under the reference's Type arguments. The one
    // form of the rule: BoundContractReference's requirements and associated Types and the effect bound reads (Bounds) read it.
    private BindingSymbol IdentityContractUnder(BindingSymbol contract, BindingSymbol declaration, BindingSymbol reference)
        => ReferenceEquals(contract, declaration) ? reference : this.SubstituteRequirementContract(contract, reference.Type!);

    private BindingSymbol SubstituteRequirementContract(BindingSymbol contract, BoundType reference)
        => IsBoundContractReference(contract) && this.StoredType(contract.Type!, reference) is { } substituted && !ReferenceEquals(substituted, contract.Type)
            ? this.BoundContractReference(substituted) : contract;

    // A scope's Contract environment: the bound reference of the innermost conformance path in its chain that binds one, null for none;
    // ContractType's outer entry reads it once per query (ContractQuery).
    private BindingSymbol? ContractEnvironment(BindingScope scope)
    {
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.ConformancePath?.Contract is { Type: { } reference } contract && !ReferenceEquals(reference.Symbol, contract))
            {
                return contract;
            }
        }

        return null;
    }

    // The caller supplies the requirement's exact declaring reference. Substituting every ancestor would give an
    // arbitrary binding to a parameter shared by P<i32> and P<i64> in the same refinement. W4: Provisional where StoredType's null
    // (a height refusal, or no image) is absorbed. A substitution query of its own.
    private BoundType SubstituteContractReference(BoundType type, BindingSymbol contract, out Completion completion)
    {
        var query = this.substitutedParts.Begin(this.storageVersion);
        try
        {
            return this.SubstituteContractReference(type, contract, query, out completion);
        }
        finally
        {
            this.substitutedParts.End(query);
        }
    }

    // SubstituteContractReference continuing the substitution query `query` (ContractType's Environment or Requirement frame).
    private BoundType SubstituteContractReference(BoundType type, BindingSymbol contract, uint query, out Completion completion)
    {
        completion = Completion.Complete;
        if (contract.Type is not { } reference || ReferenceEquals(reference.Symbol, contract))
        {
            return type;
        }

        if (this.StoredType(type, reference, query) is { } stored)
        {
            return stored;
        }

        completion = Completion.Provisional;
        return type;
    }

    // SPEC 8.9.1 steps 2-4, shared with the parameter acquisition shape (SPEC 7.4): Type parameters are variables with an
    // occurs check, residual terms unify, and only a fixed-structure mismatch proves two Types apart. Unification calls back into
    // nothing, so one scratch map serves every check (a warm bind allocates none).
    // `identity` (O-639 (e) A1c; SPEC 8.2.3 Projections as revised (a)): the view the test compares in (SelectedBindings' exclusion). A
    // Type of a class (IdentityClasses.ClassOf) is that class's variable, which unifies against each constructed member of the class in
    // the same substitution (a Conflict class has no unifier, whatever member is the root's), with the parameters' occurs check (Occurs,
    // step 2: a class bound or merged with a constructor holding a term of it through free constructors has no unifier); a projection
    // of no class is one variable keyed by the interned Type, as a parameter is. Without it nothing changes: a projection is step 4's
    // residual (8.9.1's verdict on completed headers). A binder names its side's variables: an overload pair function's own slots (its
    // container's are fixed), or every slot, own and inherited, of a conformance head's Type declaration (ContainerSlot; SPEC 6.1),
    // whose parameters are the head's own, never the view's Types (only a view term, side None, reads the identity), however the view's
    // own Types spell them inside that declaration. The open walk's reads (collisionReads, O-639 (e) A2): a projection of no class that the
    // gate read (Binding's own-selection read) is the class of its instances (MeetRead); an unread one stays the variable above. A read
    // differs from a class only in its members: instances, which may be abstract, so they meet by UnifyTypes and the projection is bound to
    // the first (a class's constructed members meet by UnifyConstructors); its occurs check is Occurs. A failed pair has no unifier, and a
    // Distinct one also marks the walk top (MarksTop), which MatchHead alone reads.
    private bool MayUnify(BoundType left, BoundType right, Koto? leftBinder = null, Koto? rightBinder = null, bool shared = false, IdentityClasses? identity = null)
    {
        Debug.Assert(leftBinder is null || !ReferenceEquals(leftBinder, rightBinder), "MayUnify's two binders differ when both are set: a side names one declaration.");
        this.collisionSubstitutions.Clear();
        this.collisionClassParent.Clear();
        this.collisionClassValue.Clear();
        this.collisionIdentity = identity;
        this.collisionExact = true;
        this.collisionTop = false;
        this.collisionLeft = leftBinder;
        this.collisionRight = rightBinder;
        this.collisionShared = shared;
        this.shapeSharedSlots.Clear();
        return this.UnifyTypes(new(left, leftBinder is null ? CollisionSide.None : CollisionSide.Left), new(right, rightBinder is null ? CollisionSide.None : CollisionSide.Right));
    }

    // A candidate identity qualifies only its inferred variables; fixed enclosing variables keep
    // one identity. No synthetic Type tree or declaration is needed for candidate independence.
    private readonly record struct CollisionTerm(BoundType Type, CollisionSide Side);

    // A term's candidate by its side of the unification (R7-N5 B8; DECISIONS BU-220): the two binders are MayUnify's (CollisionBinder),
    // distinct whenever both are set (an overload pair's), so a side names exactly the declaration whose inferred variables the term's
    // are (a conformance head's Type declaration: its parameters; O-639 (e) A1c); None: no candidate (no binder, or a variable not the
    // binder's own).
    private enum CollisionSide : byte
    {
        None,
        Left,
        Right,
    }

    private Koto? CollisionBinder(CollisionSide side)
        => side == CollisionSide.Left ? this.collisionLeft : side == CollisionSide.Right ? this.collisionRight : null;

    // A term naming no Type parameter has no variable of its side: it is the view's own Type (side None).
    private CollisionTerm NormalizeCollisionTerm(CollisionTerm term)
    {
        if (term.Type.Kind != BoundTypeKind.Parameter)
        {
            return term.Type.ContainsParameter ? term : new(term.Type, CollisionSide.None);
        }

        if (this.CollisionBinder(term.Side) is not { } binder || term.Type.Symbol is not { } symbol ||
            (binder is FunctionKoto ? !ReferenceEquals(symbol.Scope.Owner, CallSlotOwner(binder)) || symbol.Slot >= CallOwnSlots(binder).Count : ContainerSlot(binder, symbol) < 0))
        {
            return new(term.Type, CollisionSide.None);
        }

        if (this.collisionShared && this.collisionLeft is FunctionKoto left && this.collisionRight is FunctionKoto right && PermittedSlotSharing(left, right))
        {
            if (!this.shapeSharedSlots.Contains(symbol.Slot))
            {
                this.shapeSharedSlots.Add(symbol.Slot);
            }

            return new(HirTables.Symbol(CallOwnSlots(left)[symbol.Slot])!.WholeType!, CollisionSide.Left);
        }

        return term;
    }

    private CollisionTerm ResolveSubstitution(CollisionTerm term)
    {
        term = this.NormalizeCollisionTerm(term);
        while (this.collisionSubstitutions.TryGetValue(term, out var target))
        {
            term = target;
        }

        return term;
    }

    // SPEC 8.9.1 step 2's occurs check, the one rule for a Type parameter, (MayUnify's identity, O-639 (e) A1c) a class variable and
    // (O-639 (e) A2) a projection the gate read (MeetRead): null where `variable` does not occur in `value`, so its caller binds it; else
    // whether the two may still meet, false where `value` is free (only free constructors prove inequality; a projection never is).
    // `variable` occurs as itself or as a term of its class; both walks read a term as ReadTerm does, so each is linear in the terms it reads.
    private bool? Occurs(CollisionTerm value, CollisionTerm variable)
    {
        var root = this.collisionIdentity is { } identity ? this.ClassVariable(identity, variable) : -1;
        this.collisionTermsRead.Clear();
        if (!this.ContainsVariable(value, variable, root))
        {
            return null;
        }

        this.collisionTermsRead.Clear();
        return !this.IsFreeTerm(value);
    }

    // A term as the occurs check reads it: through the substitution (where a projection the gate read is its first instance once the
    // unifier met it, MeetRead), then (MayUnify's identity) a term of a class the unifier met with a constructor as that constructor, as
    // UnifyTypes reads it; any other term, an unmet read projection included, as itself. `root`: the term's class, else -1. False where the
    // walk read that term before, whose first read answers for it: a shared part is walked once, not once per path to it, and a class
    // cyclic in the view's identity ends.
    private bool ReadTerm(ref CollisionTerm term, out int root)
    {
        term = this.ResolveSubstitution(term);
        root = this.collisionIdentity is { } identity ? this.ClassVariable(identity, term) : -1;
        if (root >= 0 && this.collisionClassValue.TryGetValue(root, out var constructor) && constructor is { } read)
        {
            term = read;
        }

        return this.collisionTermsRead.Add(term);
    }

    private bool ContainsVariable(CollisionTerm value, CollisionTerm variable, int root)
    {
        var first = this.ReadTerm(ref value, out var at);
        if (value == variable || (at >= 0 && at == root))
        {
            return true;
        }

        for (var i = 0; first && i < value.Type.Components.Count; i++)
        {
            if (this.ContainsVariable(new(value.Type.Components[i], value.Side), variable, root))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsFreeTerm(CollisionTerm value)
    {
        if (!this.ReadTerm(ref value, out _))
        {
            return true; // read before in this walk
        }

        if (value.Type.Kind is BoundTypeKind.AssociatedProjection or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication or BoundTypeKind.SemanticsAdaptation)
        {
            return false;
        }

        for (var i = 0; i < value.Type.Components.Count; i++)
        {
            if (!this.IsFreeTerm(new(value.Type.Components[i], value.Side)))
            {
                return false;
            }
        }

        return true;
    }

    private bool UnifyTypes(CollisionTerm left, CollisionTerm right)
    {
        left = this.ResolveSubstitution(left);
        right = this.ResolveSubstitution(right);
        if (left == right)
        {
            return true;
        }

        if (this.collisionIdentity is not null && this.MeetRead(left, right) is { } read)
        {
            return read; // a projection the gate read met (MeetRead)
        }

        if (this.collisionIdentity is { } identity && (this.ClassVariable(identity, left), this.ClassVariable(identity, right)) is var (x, y) && (x >= 0 || y >= 0))
        {
            // A1c's identity input (MayUnify's header): a class meets a class by merging (both constructors then unify), a variable by
            // binding the variable, anything else by its constructor; every class met is met once (a Conflict class has no unifier).
            var (term, other) = x >= 0 ? (left, right) : (right, left);
            var root = x >= 0 ? x : y;
            return x == y ? this.MeetClass(identity, x) : x >= 0 && y >= 0 ? this.MergeClasses(identity, left, right) :
                IsVariableTerm(other.Type) ? this.MeetClass(identity, root) && this.BindVariable(other, term) : this.BindClass(identity, term, other);
        }

        var a = left.Type;
        var b = right.Type;
        if (a.Kind == BoundTypeKind.Parameter || b.Kind == BoundTypeKind.Parameter || (this.collisionIdentity is not null && (IsVariableTerm(a) || IsVariableTerm(b))))
        {
            // Where exactly one side is a binder's slot, the slot is bound (the head's own variable, collisionExact kept).
            var slot = IsBinderSlot(right) && !IsBinderSlot(left);
            var variable = !slot && (a.Kind == BoundTypeKind.Parameter || (b.Kind != BoundTypeKind.Parameter && IsVariableTerm(a))) ? left : right;
            return this.BindVariable(variable, variable == left ? right : left);
        }

        if (IsVariableTerm(a) || IsVariableTerm(b))
        {
            this.collisionExact = false;
            return true; // Residual terms are not injective constructors.
        }

        return this.UnifyConstructors(left, right);
    }

    // Binds `variable` to `value`, with the occurs check (Occurs). Only a binder's slot bound keeps collisionExact.
    private bool BindVariable(CollisionTerm variable, CollisionTerm value)
    {
        if (this.Occurs(value, variable) is { } meets)
        {
            this.collisionExact = false;
            return meets;
        }

        this.collisionExact = this.collisionExact && IsBinderSlot(variable);
        this.collisionSubstitutions.Add(variable, value);
        return true;
    }

    // SPEC 8.2.3 grounds (revised (4); O-639 (e) A2): a projection of no class the gate read, met on either side, is the class of its instances,
    // of every record of it the walk's own pass made (one path's head; OwnRead.InWalk: whichever reads were reused or paths came first, the same
    // records). It is bound to its first instance, a fact of the view and not a node-side binding, so exactness holds, and every other instance
    // is unified with that one (a failed pair: no unifier, MarksTop), then the other side. An instance holding it (8.2.3 Cycles; Occurs, the one
    // occurs rule) leaves it unresolved, so the walk is not exact. Null: neither side is a read projection with an instance.
    private bool? MeetRead(CollisionTerm left, CollisionTerm right)
    {
        var term = left;
        var other = right;
        var at = this.ReadInstance(left);
        if (at < 0)
        {
            term = right;
            other = left;
            at = this.ReadInstance(right);
        }

        if (at < 0)
        {
            return null;
        }

        var first = new CollisionTerm(this.readInstances[at], CollisionSide.None);
        if (this.Occurs(first, term) is { } meets)
        {
            this.collisionExact = false;
            return meets; // an instance holding it (8.2.3 Cycles): unresolved, a residual (8.9.1 step 4); no projection is free, so true
        }

        this.collisionSubstitutions.Add(term, first);
        for (var k = this.collisionReads; k < this.projectionReads.Count; k++)
        {
            var read = this.projectionReads[k];
            for (var i = read.Start; read.InWalk(this.collisionReads, term.Type) && i < read.End; i++)
            {
                if (!this.UnifyTypes(first, new(this.readInstances[i], CollisionSide.None)))
                {
                    this.MarksTop(first.Type, this.readInstances[i]);
                    return false; // no unifier; a Distinct pair also marks the walk top
                }
            }
        }

        return this.UnifyTypes(first, other);
    }

    // The first instance of a side-None projection the open walk's own pass read (one path's head; OwnRead.InWalk), else -1.
    private int ReadInstance(CollisionTerm term)
    {
        if (term.Side != CollisionSide.None || term.Type.Kind != BoundTypeKind.AssociatedProjection)
        {
            return -1;
        }

        for (var k = this.collisionReads; k < this.projectionReads.Count; k++)
        {
            if (this.projectionReads[k] is var read && read.InWalk(this.collisionReads, term.Type) && read.End > read.Start)
            {
                return read.Start;
            }
        }

        return -1;
    }

    // A part's read form (Binding's ReadForm and ReadParts, MeetRead's partition), beside ReadInstance, the other reader of the walk's
    // records: over every record of `projection` the open walk's own pass read (OwnRead.InWalk: every member's and walk copies, the set
    // MeetRead unifies), its one distinct instance; `projection` itself where they give several (MeetRead reads it with them); null where
    // they give none (its parts are read).
    private BoundType? ReadPartForm(BoundType projection)
    {
        BoundType? one = null;
        for (var k = this.collisionReads; k < this.projectionReads.Count; k++)
        {
            for (var i = this.projectionReads[k].Start; this.projectionReads[k].InWalk(this.collisionReads, projection) && i < this.projectionReads[k].End; i++)
            {
                one = one is null || ReferenceEquals(one, this.readInstances[i]) ? this.readInstances[i] : projection;
            }
        }

        return one;
    }

    // SPEC 8.2.3 Conflict, 8.9.1 step 3 (O-639 (e) A2): a member pair that failed to unify, of a class (MeetClass) or of a read projection's
    // instances (MeetRead), each member compared with the first only (a Conflict this misses is counted), has no unifier, as A1c's: the walk
    // answers false for every caller (ContractAgreement's ReferencesRelate reads a contradictory Type head as Apart, as HeadsNeverMeet keeps a
    // contradictory joint head apart). A Distinct pair, which no premise changes, also marks the walk top (collisionTop, reset in MayUnify),
    // which only the head's match reads (MatchHead: Selected and Excluded both).
    private void MarksTop(BoundType first, BoundType member)
        => this.collisionTop |= IdentityClasses.Distinct(this.types, first, member);

    // The class variable of a view term in the identity (its class root, merged as MayUnify's classes merged), else -1: a binder side's
    // term names its declaration's variables, never a Type of the view.
    private int ClassVariable(IdentityClasses identity, CollisionTerm term)
        => term.Side == CollisionSide.None ? this.MergedClass(identity.ClassOf(term.Type)) : -1;

    private int MergedClass(int root)
    {
        while (root >= 0 && this.collisionClassParent.TryGetValue(root, out var parent) && parent != root)
        {
            root = parent;
        }

        return root;
    }

    // A class met for the first time: its constructor is its first constructed member, and every other one must unify with it (a Conflict
    // class has no unifier). Marked before the members are read, so a cyclic class reads its constructor so far.
    private bool MeetClass(IdentityClasses identity, int root)
    {
        if (!this.collisionClassParent.TryAdd(root, root))
        {
            return true;
        }

        this.collisionClassValue[root] = null;
        for (var m = identity.ConstructedMember(root, -1); m >= 0; m = identity.ConstructedMember(root, m))
        {
            if (this.collisionClassValue[root] is not { } first)
            {
                this.collisionClassValue[root] = new CollisionTerm(identity.TypeOf(m), CollisionSide.None);
            }
            else if (!this.UnifyConstructors(first, new(identity.TypeOf(m), CollisionSide.None)))
            {
                this.MarksTop(first.Type, identity.TypeOf(m));
                return false; // a Conflict class has no unifier (the header), for every caller
            }
        }

        return true;
    }

    // Two classes merged before their constructors unify (so a cycle through them ends at the merged class), unless either's constructor
    // holds a term of the other's class through free constructors (8.9.1 step 2: Occurs proves them apart). A first meeting may merge
    // either into another, so both are found again after it.
    private bool MergeClasses(IdentityClasses identity, CollisionTerm left, CollisionTerm right)
    {
        var (x, y) = (this.ClassVariable(identity, left), this.ClassVariable(identity, right));
        if (!this.MeetClass(identity, x) || !this.MeetClass(identity, y))
        {
            return false;
        }

        (x, y) = (this.MergedClass(x), this.MergedClass(y));
        if (x == y)
        {
            return true;
        }

        if (this.Occurs(left, right) is false || this.Occurs(right, left) is false)
        {
            return false;
        }

        this.collisionExact = false; // two of the view's classes joined: a node-side equation
        this.collisionClassParent[y] = x;
        var (first, second) = (this.collisionClassValue[x], this.collisionClassValue[y]);
        this.collisionClassValue[x] = first ?? second;
        return first is not { } one || second is not { } two || this.UnifyConstructors(one, two);
    }

    // A class against a constructor term: the class's constructor unifies with it, or it becomes the constructor unless it holds a term of
    // the class through free constructors (8.9.1 step 2: Occurs).
    private bool BindClass(IdentityClasses identity, CollisionTerm term, CollisionTerm value)
    {
        var root = this.ClassVariable(identity, term);
        if (!this.MeetClass(identity, root))
        {
            return false;
        }

        root = this.MergedClass(root);
        if (this.collisionClassValue[root] is not { } constructor)
        {
            if (this.Occurs(value, term) is false)
            {
                return false;
            }

            this.collisionExact = false; // a class of the view bound: a node-side binding
            this.collisionClassValue[root] = value;
            return true;
        }

        return this.UnifyConstructors(constructor, value);
    }

    // Two constructor terms: one constructor, unified part by part.
    private bool UnifyConstructors(CollisionTerm left, CollisionTerm right)
    {
        var a = left.Type;
        var b = right.Type;
        if (a.Kind != b.Kind || a.Symbol != b.Symbol || a.Semantics != b.Semantics || a.Components.Count != b.Components.Count || a.LengthArguments.Length != b.LengthArguments.Length ||
            (a.Kind == BoundTypeKind.Primitive && a.Name != b.Name) ||
            (a.Kind == BoundTypeKind.FixedArray && a.LengthExpression is null && b.LengthExpression is null && a.Length != b.Length))
        {
            return false;
        }

        for (var i = 0; i < a.LengthArguments.Length; i++)
        {
            if (a.LengthArguments[i] is { IsConstant: true } x && b.LengthArguments[i] is { IsConstant: true } y && !ReferenceEquals(x, y))
            {
                return false;
            }
        }

        // SPEC 8.2.3 Compared attributes: equal heads whose compared attributes agree only by a premise (an Origin a == b, a length
        // relation) are never Apart, and never one Type by the walk alone: not exact.
        this.collisionExact = this.collisionExact && SameComparedAttributes(a, b);
        for (var i = 0; i < a.Components.Count; i++)
        {
            if (!this.UnifyTypes(new(a.Components[i], left.Side), new(b.Components[i], right.Side)))
            {
                return false;
            }
        }

        return true;
    }
}
