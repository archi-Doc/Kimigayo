// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// BoundContracts (G705): the one path from a Contract reference written in source to its bound reference. SPEC 8.4.3, 8.5, 8.6, 9.7.
// - Responsibility: BindContractReference forms every written Contract reference: a parent (BuildContract), an associate selector
//   (BindAssociatedName), a projection qualifier (ProjectionQualifier), an effect target (EffectTarget)
//   and a requirement's Contract (BindRequirement); QualifierReference is its entry for a qualifier whose selection may be no Contract. It
//   owns every check of the written reference: the arity of its own list (`C<>` is parsed as one error argument), its own Type arguments
//   in the use-site context, its outer arguments from its path or the environment (9.7.1), its Origins, and the completion of its syntax.
// - Inputs: the reference's syntax, the declaration its lookup selected, the use-site scope. Outputs: the bound reference (the declaration
//   itself when it has no parameters, or for its own parameters inside it), each level completed with it; null with the reference
//   holding its failure (SPEC 23.1.2): a record of its own, or its rest on the part that failed.
// - BoundContractReference interns the symbol of a reference Type already formed, and reads no syntax; a reference the library layer's
//   part holds is current (Version Frozen) from the library's seal and never rebuilt (PLAN G949 Stage 2 U4: the internal-invariant form). Its callers: that path, internal
//   Type substitution, a compiler-made reference of a library Contract (arithmetic operators), and readers of a formed reference
//   (ContractReferenceOf). A Contract symbol's Type is its inverse, for the declaration's own symbol too.
//   IdentityContractUnder is the one form of a Requirement Identity's declaring Contract under a reference (SPEC 8.9.2), read by its
//   rebuild and the effect bound reads.
// - Prohibitions: no other member forms a Contract's Constructed Type from Type-argument syntax. The path reads no subject, substitutes
//   nothing and answers no question by declaration.
public sealed partial class Binding
{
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

    // SPEC 9.7: the own Type-argument application of a written reference (a Contract's, or a Type's in DiscoverWritten), below a root-name
    // form and its transparent wrappers; null when no list is written. BindContractReference reads the list from it; BuildContract asks it
    // only to keep a generic parent from deferral.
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

    // Whether the Contract reference `syntax` is the `(C)` of a projection `X.(C).A`, whose Type does not hold it (SPEC 8.2.3).
    private static bool QualifiesProjection(Koto syntax)
    {
        while (syntax.Parent is TypeSemanticsKoto { IsTransparentWrapper: true } wrapper)
        {
            syntax = wrapper;
        }

        return syntax.Parent is ParenthesizedTypeKoto { Parent: MemberAccessKoto path } reference && ReferenceEquals(path.Right, reference);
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
            this.Record(syntax, BindingRequirement.TypeMismatch, []);
            return null;
        }

        if (declaration.Schema is not { GenericSlots.Count: > 0 } and not { Origins.Count: > 0 })
        {
            return declaration;
        }

        // SPEC 23.1.2 (rule W): the reference binds in a frame of its own, as a written Type does (BindType), so a null one leaves `syntax`
        // with its outcome: a record of its own, or its rest on what failed at another node (a Type argument, the qualifier, the member
        // path's 9.7.3 ambiguity). The arity check above stays outside: its record is its own and reads no argument.
        var frame = this.BeginSite(syntax);
        BoundType? reference;
        try
        {
            reference = this.FormContractReference(syntax, unwrapped, generic, declaration, scope);
            if (reference is null)
            {
                this.CompleteUntyped(syntax, this.UntypedPart(syntax)); // A lookup's Resolved (PublishQualifier) yields to its binder's outcome.
            }
        }
        finally
        {
            this.EndSite(frame);
        }

        if (reference is null)
        {
            return null;
        }

        var site = this.OpenQuerySite(syntax); // IMPL 21.3.2: an ancestor's image past the height limit is refused at the written reference.
        var bound = this.BoundContractReference(reference);
        this.CloseQuerySite(site);
        return bound;
    }

    // The Type of a written Contract reference whose arity holds, completed on its syntax levels; null where a part of it failed at that
    // part, or a check of its own recorded at `syntax`: BindContractReference, its one caller, gives `syntax` the outcome.
    private BoundType? FormContractReference(Koto syntax, Koto unwrapped, GenericsKoto? generic, BindingSymbol declaration, BindingScope scope)
    {
        var context = this.TypeContext(syntax, scope) with { SuppressOuter = true, Projected = QualifiesProjection(syntax) };
        BoundType? own = null;
        if (generic is not null)
        {
            PublishQualifier(generic.Identifier, declaration);
            own = this.BindTypeList(generic.TypeArguments, scope, context.Nested, BoundTypeKind.Constructed, declaration);
            if (own is null)
            {
                return null;
            }
        }

        var reference = this.BindContainerReference(syntax, declaration, scope, context, own is null ? [] : (BoundType[])own.Components);
        if (reference is null)
        {
            return null;
        }

        // SPEC 15.3.2: a Contract declares no Origin slots, so CompleteOrigins returns null only after recording at `syntax` itself
        // (a binding set, TypeOrigins 109; B-4).
        reference = this.CompleteOrigins(reference, syntax as TypeSemanticsKoto, syntax, scope, context);
        if (reference is null)
        {
            return null;
        }

        if (reference.OriginArguments.Count != declaration.Schema!.Origins.Count || reference.OriginArguments.Contains(null!))
        {
            this.Record(syntax, BindingRequirement.InvalidOrigin, []);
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
        return Complete(syntax, reference);
    }

    // SPEC 8.4.1, 8.6.1, 9.7.1 (PLAN G837, G2646): a Contract symbol stands for one bound reference, its Type, and each reference Type has
    // one symbol, interned here. The declaration's symbol stands for its own reference, the declaration applied to its and its enclosing
    // declarations' parameters (`R<A>` written in R, `G<T>.K` for the K written in `struct G<T>`; BindSchemas). So a symbol is never a
    // question about the declaration, which asks for any arguments: that is one of the members that take the declaration node
    // (ConformancesTo, OnlyConformanceTo, RefinesDeclaration, PremiseRefinesDeclaration), and no written Contract asks it.
    private BindingSymbol BoundContractReference(BoundType reference)
    {
        if (ReferenceEquals(reference.Symbol!.Type, reference))
        {
            return reference.Symbol;
        }

        var found = PassPart.Find(PassPart.Parts(this.Library.Layer.Part.BoundContracts, this.boundContracts), reference, out var cached);
        if (found is not null && Current(cached!.Contract!.Version, this.storageVersion))
        {
            return cached;
        }

        // PLAN G949 Stage 2 U4: every entry of the library's part is current from the seal on (FreezeBoundContracts), so a rebuild in place
        // of one is a broken contract.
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
        shape.Version = this.storageVersion;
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

    // PLAN G949 S1-1's freeze of the library's bound references (FreezeLibrary): one that the run formed is current in every later pass.
    private void FreezeBoundContracts()
    {
        foreach (var bound in this.boundContracts.Values)
        {
            if (bound.Contract!.Version == this.storageVersion)
            {
                bound.Contract.Version = Frozen;
            }
        }
    }

    // SPEC 8.4.3, 8.9.2 (R7-M164): a Requirement Identity's declaring Contract under a bound Contract reference of the declaration: the
    // declaration itself becomes the reference, and any other (an ancestor's) is substituted under the reference's Type arguments. The one
    // form of the rule: BoundContractReference's requirements and associated Types and the effect bound reads (Bounds) read it.
    private BindingSymbol IdentityContractUnder(BindingSymbol contract, BindingSymbol declaration, BindingSymbol reference)
        => ReferenceEquals(contract, declaration) ? reference : this.SubstituteRequirementContract(contract, reference.Type!);

    // A Contract of a declaration's terms at `reference`, an occurrence of the declaring Type (a bound Contract reference, a base, a
    // subject): an ancestor, a declaring Contract, a conformance's. The declaration's own reference is bound like any other
    // (its Type): in `struct G<T>`, the K of `contract K2: K` is `G<T>.K`, so under `G<B>.K2` it is `G<B>.K` (SPEC 9.7.1, 8.9).
    // Its image is a table's key, in its Contract's terms: the Contract's Self stays, so no question asks with it (ReferenceAt, PLAN G2646).
    private BindingSymbol SubstituteRequirementContract(BindingSymbol contract, BoundType reference)
        => contract.Type is { } written && this.StoredType(written, reference) is { } substituted &&
            !ReferenceEquals(substituted, written) ? this.BoundContractReference(substituted) : contract;

    // The caller supplies the requirement's exact declaring reference. Substituting every ancestor would give an
    // arbitrary binding to a parameter shared by P<i32> and P<i64> in the same refinement. `self`, where given, is the conforming Type
    // that the declaration writes as Self, in the same pass. W4: Provisional where the pass's null (a height refusal, or no image) is
    // absorbed.
    private BoundType SubstituteContractReference(BoundType type, BindingSymbol contract, out Completion completion, BoundType? self = null)
    {
        completion = Completion.Complete;
        if (self is null && !IsBoundContractReference(contract))
        {
            return type;
        }

        if (this.StoredType(type, contract.Type!, self) is { } stored)
        {
            return stored;
        }

        completion = Completion.Provisional;
        return type;
    }
}
