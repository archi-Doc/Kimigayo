// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Owns a bound Type syntax node's Type as written (AsWritten; PLAN G1001; SPEC 8.5.5, 8.6.3): the Type the binder formed for the node
// (BoundType) with each associated projection written in it kept as the projection BindAssociatedProjection formed (the node's `Right`, or
// an Origin application's target), its receiver and its Contract reference as written, as an associated specification's candidate keeps
// them while Constraint Types are bound, and an associated Type named bare as its projection identity. Inputs: a bound Type syntax
// node and its scope. Output: a Type, stored only for a signature's part, a requirement's or an implementation's (writtenParts and
// programParts, WrittenSignaturePart: per signature and position, filled on its first read, kept across unchanged passes and revoked by every edit
// (Binding.Invalidate)), so a warm read walks and allocates nothing. Invariants: a node with no projection written below it is its
// bound Type; a composed Type keeps its bound Type's kind, symbol and Origins and takes the
// written parts in the binder's component order for the form: the Type list a form interns, a container reference's own arguments and
// then its environment (ContainerPath and QualifierEnvironment, the binder's members: the lookup at the qualifier's declared Self, the
// written qualifier's arguments substituted, StoredType), a Wrapping over a written projection the Constructed Wrapping TyCtxt interns.
// Prohibitions: no component position counted from syntax; no lookup but QualifierEnvironment's; no proof, record or obligation.
public sealed partial class Binding
{
    // WrittenSignaturePart's walks, per signature and position. Each key names one syntax node and one scope, so an entry's value is a
    // function of its key: a function's symbol, its parameter's or return Type node in the function's scope; an accessor's own
    // (SignatureSymbol), a Type node its declaration writes, in the accessor's scope; else its Property's symbol, the Property's Type
    // node in the Property's declaration scope, one part, so a getter and a setter that both read it (the Field) share its entry. The
    // frozen layer's rule (DECISIONS BU-220, OriginAtomRows' form; CC-60): writtenParts holds the rows a module's own bind forms, the
    // library's included; from the freeze (PLAN G949 S1-1) a row a later step forms for a signature of the frozen library table (its
    // written node's SyntaxOwner) is a program fact, a row of programParts, found after writtenParts, so the frozen layer holds no row a
    // later step made. Owner Binding.AsWritten; both emptied by Binding.Invalidate with the other facts kept across unchanged passes.
    private readonly Dictionary<(BindingSymbol Signature, int Position), BoundType> writtenParts = [];
    private readonly Dictionary<(BindingSymbol Signature, int Position), BoundType> programParts = [];

    private static bool HasClause(FunctionKoto function) => function.TypeConstraints.Count != 0 || HirTables.Symbol(function)!.ConditionalDeclaration is not null;

    // `syntax`'s Type as written, `bound` where it binds no Type.
    private BoundType AsWritten(Koto? syntax, BindingScope scope, BoundType bound)
        => syntax is not null && HirTables.TypeOf(syntax) is not null ? this.Written(syntax, scope) : bound;

    // SPEC 7.5, 9.1, 13.5.5 (PLAN G2467; DECISIONS Q101): the Signatures of two functions as written, each parameter read in the scope that its function is
    // declared in, which holds none of the function's clauses, so a pair layer that one of them makes its target (WithHead) stands; null where
    // neither has a clause: each reads itself as written.
    private (FnSig A, FnSig B)? SignaturesAsWritten(FunctionKoto a, FunctionKoto b)
        => HasClause(a) || HasClause(b) ? (new(a, this, HirTables.Symbol(a)!.Scope), new(b, this, HirTables.Symbol(b)!.Scope)) : null;

    // SPEC 9.1, 13.5.5 (DECISIONS Q170): the same two as each declaration reads its own pair layers.
    private (FnSig A, FnSig B) SignaturesAsRead(FunctionKoto a, FunctionKoto b)
        => HasClause(a) || HasClause(b) ? (new(a, this, this.scopes[a]), new(b, this, this.scopes[b])) : (new(a), new(b));

    // SPEC 8.6.3, 8.5.5 (R7-C2e2 e2-5b, design R3.2, R3.3.6): a requirement's or an implementation's signature part as written, so a
    // comparison reads both sides in one image: a function's parameter at `position` or its result (position InputCount); an accessor's
    // value input (1) as its declaration writes it, else as its Property's Type writes it where the part is that
    // Type (a standard accessor's, a getter's result at InputCount), and its stored Field at InputCount + 1; an accessor's receiver is formed;
    // the formed Type where nothing is written, none where the header has none. Its readers form it in the comparison's scope
    // (ContractType), as the header's formation forms it in the declaration's (N3).
    private BoundType? WrittenSignaturePart(FnSig signature, int position)
    {
        var accessor = signature.Accessor;
        if ((accessor is not null && position > signature.InputCount ? accessor.Property.Type : position == signature.InputCount ? signature.Result : signature.Input(position)) is not { } formed)
        {
            return null;
        }

        Koto? own;
        Koto? syntax;
        if (signature.Function is { } function)
        {
            syntax = own = position == signature.InputCount ? function.ReturnType : function.Parameters[position].Type;
        }
        else
        {
            // N1: the part its declaration writes; else the Property's Type where the part is it (BoundAccessor: a
            // standard accessor's value, a getter's result, the Field); the receiver and an implicit setter input are formed.
            own = position == 0 || position >= signature.InputCount || accessor!.IsStandard ? null : accessor.Declaration?.ValueType;
            syntax = own ?? (position != 0 && (position > signature.InputCount || (position == signature.InputCount ? accessor!.Kind == PropertyAccessorKind.Get : accessor!.IsStandard)) ? accessor!.Property.Declaration.TypeKoto : null);
        }

        if (syntax is null || HirTables.TypeOf(syntax) is null || signature.IsWritten)
        {
            return formed;
        }

        var key = (signature.Function is { } owner ? HirTables.Symbol(owner)! : own is null ? accessor!.Property.Symbol : accessor!.SignatureSymbol!, position);
        if (!this.writtenParts.TryGetValue(key, out var written) && !this.programParts.TryGetValue(key, out written))
        {
            var scope = signature.Function is { } scoped ? this.scopes[scoped] : own is null ? this.DeclarationScope(accessor!.Property.Symbol) : this.scopes[accessor!.Declaration!];
            (syntax.SyntaxOwner is { Frozen: true } ? this.programParts : this.writtenParts)[key] = written = this.Written(syntax, scope);
        }

        return written;
    }

    private BoundType Written(Koto syntax, BindingScope scope)
    {
        var bound = HirTables.TypeOf(syntax)!;
        switch (syntax)
        {
            case MemberAccessKoto { Right: { } right } member when HirTables.TypeOf(right) is { Kind: BoundTypeKind.AssociatedProjection } projection:
                return this.WrittenProjection(member, projection, scope);
            case IdentifierNameKoto or TypeSemanticsKoto { Type: null } when HirTables.Symbol(syntax) is { Kind: BindingSymbolKind.AssociatedType } associated &&
                this.EnclosingContractSelf(scope) is { Symbol.SelfOf: { } contract } self:
                var identity = this.ProjectionIdentity(self, associated, this.DeclaringReference(associated, contract.Type!, self)); // SPEC 8.6.1 (B3)
                return ListOf(syntax, out _) is not { Items: var entries } ? identity :
                    this.WithOrigins(identity, null, Array.ConvertAll(entries, static x => (BoundOrigin)HirTables.Meaning(x.Value)!));
            case SyntaxFormKoto { Akind: KotoKind.RootName, Operands: [{ } operand] } when HirTables.TypeOf(operand) is not null:
                return this.Written(operand, scope);
            case FunctionTypeKoto function when bound is { Kind: BoundTypeKind.Function, Components: [var inputs, _] }:
                var input = function.Parameters is TupleTypeKoto list ? this.Composed(inputs, list, 0, scope, null)
                    : inputs.Components.Count == 1 ? this.types.Rebuild(inputs, [this.Written(function.Parameters, scope)], inputs.Origin, (BoundOrigin[])inputs.OriginArguments) : inputs;
                return this.Composed(bound, function, 1, scope, null, input);
            case TupleTypeKoto or OptionalTypeKoto or FixedArrayTypeKoto:
                return this.Composed(bound, syntax, 0, scope, null);
            case GenericsKoto generic when bound.IsWrappingInteger:
                var argument = this.Written(generic.TypeArguments[0], scope);
                return ReferenceEquals(argument, HirTables.TypeOf(generic.TypeArguments[0])) ? bound : this.types.Intern(BoundTypeKind.Constructed, HirTables.Symbol(generic), SemanticsKind.Owner, [argument]);
            case GenericsKoto generic:
                return this.Composed(bound, generic, 1, scope, this.WrittenEnvironment(generic, bound, scope));
            case ParenthesizedTypeKoto or TypeSemanticsKoto when TypeKoto.TransparentInner(syntax) is { } inner:
                return this.Written(inner, scope); // it holds the wrapper's completed Type (CompleteOrigins)
            case TypeSemanticsKoto { Type: { } target } when ReferenceEquals(HirTables.TypeOf(target), bound): // a pair layer that is its target where it is written, read in `scope`
                return HirTables.Symbol(syntax)?.Pair is { } pair ? this.WithHead(this.PairApplication(pair, this.Written(target, scope), null), scope) : this.Written(target, scope);
            case TypeSemanticsKoto { Type: not null } when bound.Components.Count == 1:
                return this.WithHead(this.Composed(bound, syntax, 0, scope, null), scope); // never the original `s/T`, which has no part
            case MemberAccessKoto or SyntaxFormKoto { Akind: KotoKind.RootName } when this.NamedAliasOf(syntax) is not null:
                return this.WrittenEnvironment(syntax, bound, scope) ?? bound; // SPEC 18.2.2: the whole Type is the alias's, with the bindings of its path.
            case MemberAccessKoto or SyntaxFormKoto { Akind: KotoKind.RootName } when bound.Symbol?.Declaration is DeclarationContainerKoto:
                return this.Composed(bound, syntax, syntax.TypeComponentCount, scope, this.WrittenEnvironment(syntax, bound, scope));
        }

        return bound;
    }

    // A projection as written (BindAssociatedProjection's composition `[receiver, declaring Contract reference]`): its receiver's Type as
    // written and, where a qualifier `.(C<..>)` writes a Contract reference, the associated Type's declaring reference as that written
    // reference sees it (DeclaringReference: SPEC 8.3.3, a projection's Contract arguments are parts of the Type; 8.5.3, a refining
    // selector's declaring reference). A qualifier naming a Contract without arguments (CompleteQualifier publishes Unit for it) and an
    // unqualified projection write no Contract argument: their declaring reference is the bound one.
    private BoundType WrittenProjection(MemberAccessKoto member, BoundType projection, BindingScope scope)
    {
        // A receiver written as a name (TypeSpelling) that its lookup selected may carry no Type of its own: a name writes no projection,
        // so its Type is the projection's own receiver, the binder's. Any other receiver node is bound with the projection (BindType).
        var written = member.Left is MemberAccessKoto { Right: ParenthesizedTypeKoto } qualified ? qualified.Left : member.Left;
        var receiver = HirTables.TypeOf(written) is not null ? this.Written(written, scope)
            : TypeSpelling(written) is not null ? projection.Components[0]
            : throw new InvalidOperationException($"The receiver of `{projection}` has no Type (InternalInvariant; SPEC 8.5.5).");
        var contract = member.Left is MemberAccessKoto { Right: ParenthesizedTypeKoto selector } && WrittenReference(selector) is { } reference && HirTables.TypeOf(reference) is { } type &&
            !ReferenceEquals(type, BoundType.Unit) ? this.DeclaringReference(projection.Symbol!, this.Written(reference, scope), receiver).Type! : projection.Components[1];
        return ReferenceEquals(receiver, projection.Components[0]) && ReferenceEquals(contract, projection.Components[1]) ? projection
            : this.types.Rebuild(projection, [receiver, contract], projection.Origin, (BoundOrigin[])projection.OriginArguments);
    }

    // SPEC 8.4.3, 8.5.3, 8.6.1: the declaring Contract reference of `associated` as the Contract reference `reference` sees it for
    // `receiver`: the declared identity's, at the reference (the reference itself where its own declaration declares `associated`) and the
    // receiver (ReferenceAt), as SearchAssociatedUse reads it: the projection's Contract component, as BindAssociatedProjection makes it.
    private BindingSymbol DeclaringReference(BindingSymbol associated, BoundType reference, BoundType receiver)
    {
        var identities = HirTables.Symbol(reference.Symbol!.Declaration)!.Contract!.AssociatedTypes;
        for (var i = 0; i < identities.Count; i++)
        {
            if (ReferenceEquals(identities[i].Symbol, associated))
            {
                return this.ReferenceAt(identities[i].Contract, reference, receiver) ?? identities[i].Contract;
            }
        }

        throw new InvalidOperationException($"`{reference}` declares no `{associated.Name}` (InternalInvariant; SPEC 8.5.3).");
    }

    // `bound` with its first components the written Types of `syntax`'s Type components from `from` on (after `first`, a Function Type's
    // inputs, when given) and the rest the written environment's components when one is given; itself where nothing written differs.
    private BoundType Composed(BoundType bound, Koto syntax, int from, BindingScope scope, BoundType? environment, BoundType? first = null)
    {
        var count = bound.Components.Count;
        var offset = first is null ? 0 : 1;
        var parts = syntax.TypeComponentCount - from;
        var components = this.RentTypes(count);
        try
        {
            var changed = first is not null && !ReferenceEquals(first, bound.Components[0]);
            if (first is not null)
            {
                components[0] = first;
            }

            for (var i = 0; i < parts; i++)
            {
                components[offset + i] = this.Written(syntax.TypeComponent(from + i), scope);
                changed |= !ReferenceEquals(components[offset + i], bound.Components[offset + i]);
            }

            for (var i = offset + parts; i < count; i++)
            {
                components[i] = environment is null ? bound.Components[i] : environment.Components[i - offset - parts];
                changed |= !ReferenceEquals(components[i], bound.Components[i]);
            }

            return changed ? this.types.Rebuild(bound, components.AsSpan(0, count), bound.Origin, (BoundOrigin[])bound.OriginArguments) : bound;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    // A container reference's environment as written (ContainerPath, BindContainerReference's path): from a qualifier whose Type as written
    // differs, the lookup at the qualifier's declared Self (QualifierEnvironment) with the written qualifier's arguments substituted
    // (StoredType), the lookup's own substitution normalizing them; none (the bound environment stands) for an environment from the
    // enclosing declaration or an import, which write no projection.
    private BoundType? WrittenEnvironment(Koto syntax, BoundType bound, BindingScope scope)
    {
        if (ContainerPath(syntax) is not MemberAccessKoto member || HirTables.TypeOf(member.Left) is not { } qualifierType ||
            this.Written(member.Left, scope) is not { } qualifier || ReferenceEquals(qualifier, qualifierType) ||
            (HirTables.Symbol(member.Left) ?? qualifierType.Symbol)?.Declaration is not DeclarationContainerKoto container)
        {
            return null;
        }

        return this.QualifierEnvironment(this.SelfType(HirTables.Symbol(container)!), bound.Symbol!, container, scope, syntax, UseRow(UseNode(syntax)), out _) is { } declared
            ? this.StoredType(declared, qualifier) : throw new InvalidOperationException($"`{qualifier}` selects no `{bound.Symbol!.Name}` (InternalInvariant; SPEC 9.6).");
    }
}
