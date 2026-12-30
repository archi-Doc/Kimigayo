// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 9.4: enclosing declaration accessibility comes from functions and Containers. A Pattern scope's owner may
    // bind a local in that same scope; following its symbol would revisit that local forever. Body/guard scopes
    // are lexical scopes, not declarations with their own accessibility.
    private static BindingSymbol? EnclosingAccessDeclaration(BindingSymbol symbol)
    {
        for (var scope = symbol.Scope; scope is not null; scope = scope.Parent)
        {
            if (scope.Owner is DeclarationContainerKoto or FunctionKoto && HirTables.Symbol(scope.Owner) is { } enclosing)
            {
                return enclosing;
            }
        }

        return null;
    }

    private static BoundType EffectiveCore(BoundType type)
        => type.Kind == BoundTypeKind.Semantics && type.Components.Count == 1 ? type.Components[0] : type;

    private static ModifierKind DeclarationAccess(BindingSymbol symbol)
        => (symbol.Declaration switch
        {
            DeclarationContainerKoto container => container.Modifier,
            FunctionKoto function => function.Modifier,
            PropertyAccessorKoto accessor => accessor.Modifier.ExtractAccessibilityModifiers() != ModifierKind.NoModifier ? accessor.Modifier : ((PropertyKoto)accessor.Parent!).Modifier,
            VariableKoto variable => variable.Modifier,
            AliasKoto alias => alias.Modifier,
            _ => ModifierKind.Public,
        }).ExtractAccessibilityModifiers();

    private static bool IsOpenStruct(Koto owner) => owner is StructKoto { Modifier: var modifier } && (modifier & ModifierKind.Open) != 0;

    // SPEC 9.4.4: whether a function's API signature is judged: a Container's function, or `public main`, the one public function of a
    // document's scope (SPEC 6.1.1); no other function of a scope or body is seen outside its document.
    private static bool HasApiSignature(FunctionKoto function)
        => !function.IsGenerated && !function.IsAnonymous && (HirTables.Symbol(function)?.Scope.Owner is DeclarationContainerKoto || IsRootMain(function));

    private static FunctionKoto? FunctionSignatureOwner(Koto use)
    {
        for (var node = use; node.Parent is { } parent; node = parent)
        {
            if (parent is not FunctionKoto function)
            {
                continue;
            }

            if (ReferenceEquals(node, function.ReturnType))
            {
                return function;
            }

            for (var p = 0; p < function.Parameters.Count; p++)
            {
                if (ReferenceEquals(node, function.Parameters[p].Type))
                {
                    return function;
                }
            }

            // Body and default expressions use definition-site access, not API access.
            return null;
        }

        return null;
    }

    // SPEC 9.4.1, 9.4.2: Access(a) ∩ Access(b) ⊆ Access(member), decided on atoms. Each union U of member's chain (AccessUnions) must
    // hold: every intersection of a's and b's unions is empty (atoms of two Kotonoha) or has an atom included in U (UnionCovered); the
    // unions of a chain intersect.
    private bool AccessCovers(BindingSymbol member, BindingSymbol a, BindingSymbol b, ModifierKind? memberAccess = null)
    {
        foreach (var (level, union) in new AccessUnions(member, memberAccess))
        {
            if (!this.UnionCovered(union, level, a, b))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 9.4.2: every intersection of Access(a) ∩ Access(b) is empty or holds an atom included in the union U that `access` gives at
    // `level`. One union of a chain has every atom in U; or a and b belong to two Kotonoha and each chain has a union whose Derived atom
    // is in U, so that every intersection with no atom in U takes a Kotonoha or Body atom of each and is empty.
    private bool UnionCovered(ModifierKind access, BindingSymbol level, BindingSymbol a, BindingSymbol b)
    {
        var chains = 0;
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var (current, own) in new AccessUnions(pass == 0 ? a : b, null))
            {
                if (this.DerivedIncluded(own, current.Scope.Owner, access, level.Scope.Owner))
                {
                    if (this.UnionIncluded(own, current.Scope, access, level))
                    {
                        return true;
                    }

                    chains |= 1 << pass;
                }
            }
        }

        return chains == 3 && !ReferenceEquals(a.Declaration.CodeContext.Kotonoha, b.Declaration.CodeContext.Kotonoha);
    }

    // SPEC 9.4.2: the Derived(S) atom of the union `own` gives in `owner`, if it has one, is included in U: U holds Derived(C) and S is or
    // derives from C. Derived(S) is empty unless S is an open struct.
    private bool DerivedIncluded(ModifierKind own, Koto owner, ModifierKind access, Koto target)
        => !(own is ModifierKind.Protected or ModifierKind.ProtectedOrInternal && IsOpenStruct(owner)) ||
            (access is ModifierKind.Protected or ModifierKind.ProtectedOrInternal && IsOpenStruct(target) && this.DerivesFrom(HirTables.Symbol(owner), HirTables.Symbol(target)!));

    // SPEC 9.4.1, 9.4.2: every atom of the union `own` gives at scope `at` (a declaration's scope, or a use's read as private: a point of
    // Body(its Container)) is included in the union `access` gives at `level`; both are single unions (AccessUnions). A level at the root
    // is Kotonoha(K); Derived(S) is empty unless S is an open struct.
    private bool UnionIncluded(ModifierKind own, BindingScope at, ModifierKind access, BindingSymbol level)
    {
        var owner = at.Owner;
        var target = level.Scope.Owner;
        var sameKotonoha = ReferenceEquals(owner.CodeContext.Kotonoha, level.Declaration.CodeContext.Kotonoha);
        var kotonoha = target is DeclarationContainerKoto { IsRoot: true } || access is ModifierKind.Internal or ModifierKind.ProtectedOrInternal;
        var body = target is not DeclarationContainerKoto { IsRoot: true } && access is not ModifierKind.Internal;
        var derived = body && access is ModifierKind.Protected or ModifierKind.ProtectedOrInternal && IsOpenStruct(target);
        if (owner is DeclarationContainerKoto { IsRoot: true } || own is ModifierKind.Internal or ModifierKind.ProtectedOrInternal)
        {
            if (!(kotonoha && sameKotonoha))
            {
                return false;
            }
        }

        if (owner is not DeclarationContainerKoto { IsRoot: true } && own is not ModifierKind.Internal && !(kotonoha && sameKotonoha))
        {
            var included = false;
            for (var scope = at; scope is not null && !included; scope = scope.Parent)
            {
                included = (body && ReferenceEquals(scope.Owner, target)) ||
                    (derived && scope.Owner is StructKoto structure && this.DerivesFrom(HirTables.Symbol(structure), HirTables.Symbol(target)!));
            }

            if (!included)
            {
                return false;
            }
        }

        return this.DerivedIncluded(own, owner, access, target);
    }

    // SPEC 9.4: whether the accessibility of every Type a Type names covers a and b (InaccessibleType).
    private bool TypeAccessCovers(BoundType type, BindingSymbol a, BindingSymbol b) => this.InaccessibleType(type, a, b) is null;

    // SPEC 9.4: the first Type a Type names whose accessibility does not cover a and b, or null, each distinct part judged once per call
    // (DECISIONS BU-55, BU-58): a part met again was covered, or the walk has ended. An Access record relates it (RecordAccess).
    private BindingSymbol? InaccessibleType(BoundType type, BindingSymbol a, BindingSymbol b)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return this.InaccessiblePart(type, a, b, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    private BindingSymbol? InaccessiblePart(BoundType type, BindingSymbol a, BindingSymbol b, uint query)
    {
        if (type.Symbol is { Kind: BindingSymbolKind.Type } symbol && !this.AccessCovers(symbol, a, b))
        {
            return symbol;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            if (this.FirstVisit(type.Components[i], query) && this.InaccessiblePart(type.Components[i], a, b, query) is { } part)
            {
                return part;
            }
        }

        return null;
    }

    // SPEC 9.4.4: the first Contract or Type a requirement names whose accessibility does not cover the domain, or null, a combination
    // (and the guess an Error stands for) judged left side first; an Access record relates it (RecordAccess).
    private BindingSymbol? InaccessibleConstraint(BoundConstraint constraint, BindingSymbol contract, BindingSymbol? intersection = null)
    {
        if (constraint.Left is { } left)
        {
            return this.InaccessibleConstraint(left, contract, intersection) ??
                (constraint.Right is null ? null : this.InaccessibleConstraint(constraint.Right, contract, intersection));
        }

        var domain = intersection ?? contract;
        if (constraint.Contract is { } required)
        {
            if (!this.AccessCovers(required, contract, domain))
            {
                return required;
            }

            if (required.Type is { } reference && this.InaccessibleType(reference, contract, domain) is { } argument)
            {
                return argument;
            }
        }

        return constraint.RequiredType is { } type ? this.InaccessibleType(type, contract, domain) : null;
    }

    // SPEC 9.4.4: the first of an associated projection's qualifier Types, Contract and requirement whose accessibility does not cover the
    // domain, or null; an Access record relates it (RecordAccess).
    private BindingSymbol? InaccessibleProjection(Koto use, BoundType qualifier, BindingSymbol contract, BindingSymbol domain, BindingSymbol? intersection = null)
    {
        var other = intersection ?? domain;
        return this.InaccessibleType(qualifier, domain, other) ?? (!this.AccessCovers(contract, domain, other) ? contract :
            HirTables.Symbol(use) is { Kind: BindingSymbolKind.AssociatedType } requirement && !this.AccessCovers(requirement, domain, other) ? requirement : null);
    }

    // SPEC 9.4, 23.1.2: an Access problem (R7-E2 E2-4, one form for the family): the declaration whose accessibility does not cover the
    // use (Related, role 0) and, where the subject is a declaration whose API signature exposes it (SPEC 9.4.4), the part inside the
    // subject's own syntax that shows it: its result, parameter, receiver or accessor component Type, its constraint clause, or a
    // projection use whose signature owner is the subject (Related, role 1). A part outside the subject's syntax (a conditional block's
    // premise, shared by its members) is never its location, and a part record (a clause, base clause or enum case) and a use are their
    // own location. So two records at one location belong to one subject, and differ in their part or declaration, or to a declaration
    // and a part nested in its syntax, and differ in depth: the published order is total (DIAGNOSTICS 4.1). One problem per declaration
    // and part (RecordNumbered): a function whose result and parameter are both less accessible records two; the same part judged again
    // keeps its one; a part naming two uncovered Types relates the first its query met.
    private void RecordAccess(Koto subject, BindingSymbol inaccessible, Koto? part)
    {
        Span<ProblemFact> facts = [this.AccessFact(inaccessible), default];
        if (part is not null)
        {
            facts[1] = new(ProblemFactKind.Related, this.FactSite(part), 1);
        }

        this.RecordNumbered(subject, BindingRequirement.Access, part is null ? facts[..1] : facts);
    }

    // SPEC 6.2.2, 9.4: a base is found whatever the access of its path's later names, which is asked once the clause's parts are bound (BindType),
    // of each written name's own selection, an alias's where one was selected: the first component that the clause may not use has the
    // record, and every later one and the clause rest on it. Null for any other Type.
    private Koto? BarredBase(Koto clause, BindingScope scope)
    {
        if (clause.Parent is not StructKoto structure || !ReferenceEquals(structure.BaseClause, clause))
        {
            return null;
        }

        Koto? barred = null;
        BindingSymbol? hidden = null;
        for (Koto? name = clause; name is not null; name = (ContainerPath(name) as MemberAccessKoto)?.Left)
        {
            // A named alias of the struct's own body is private to it (SPEC 9.4.1; a Container there: PLAN G605).
            var (selected, from) = this.NamedAliasOf(name) is { } alias ? (HirTables.Symbol(alias), scope.Parent!) : (HirTables.Symbol(UseNode(name)), scope);
            (barred, hidden) = selected is not null && !this.Accessible(selected, from) ? (ContainerPath(name), selected) : (barred, hidden);
        }

        if (barred is not null)
        {
            this.RecordAccess(barred, hidden!, null);
        }

        return barred;
    }

    // SPEC 9.4.1-9.4.4, 23.1.2 (rule W): the owner of a clause, base clause or enum case whose access failed (`part`, its RecordAccess
    // first) fails only because of it: its own Access record names that part as its cause, so it derives, and what reads the owner finds
    // it failed. A Cause and no part of the owner (RestOnPart), which every other failure of the owner would read as its input too (a
    // struct's contradicting clauses, a function's limit, beside an inaccessible clause).
    private void RecordAccessOwner(Koto owner, Koto part)
        => this.RecordNumbered(owner, BindingRequirement.Access, [new(ProblemFactKind.Cause, this.FactSite(part), -1)]);

    // An Access problem's role 0: the declaration whose accessibility does not cover the use (RecordAccess; ContractMatching's binding).
    private ProblemFact AccessFact(BindingSymbol inaccessible) => new(ProblemFactKind.Related, this.FactSite(inaccessible.Declaration), 0);

    // SPEC 9.4: an Access problem's record (RecordAccess), at the part that shows the inaccessible declaration when it has one, relating
    // that declaration (a declared symbol's node, whose row names it).
    private void ReportInaccessible(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var declaration = this.compilation.SyntaxOf(facts[0].Site);
        var at = facts.Length > 1 ? this.compilation.SyntaxOf(facts[1].Site) : null;
        node.ReportIn(store, problem.Requirement, problem.Code, at: at, related: [("declaration", declaration, $"inaccessible declaration '{HirTables.Symbol(declaration)!.Name}'")], condition: problem.Condition);
    }

    // A library group's function receives what the group states (WitnessReceiver).
    private bool IsReceiverType(BoundType? type, BindingSymbol owner)
        => type is not null && type.Semantics is not (SemanticsKind.Raw or SemanticsKind.Parameter) &&
            (this.Library.MembersOf(owner.Declaration) is { } members
                ? WitnessReceiver(members, type) : ReferenceEquals(EffectiveCore(type), this.DeclarationSelf(owner)));

    // SPEC 9.4.1-9.4.2, 23.1.2: a clause, base clause or enum case whose projection access fails records its own problem (Record), beside
    // any earlier failure of that part; its owner's derives from it (RecordAccessOwner).
    // The access of the Constraint clauses' projections recorded from `from` on (BindConstraints', then a body's functions', PLAN G2426).
    private void ValidateConstraintProjectionAccess(int from)
    {
        for (var i = from; i < this.projectionUses.Count; i++)
        {
            var use = this.ProjectionUse(i);
            var node = use.Use;
            while (node is not (IsKoto or FunctionKoto or DeclarationContainerKoto) && node.Parent is { } parent)
            {
                node = parent;
            }

            if (node is not IsKoto clause)
            {
                continue;
            }

            var scope = this.ConstraintScope(clause);
            var owner = scope.Owner;
            if (owner is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance } conditional && ReferenceEquals(clause.Parent, conditional.Operands[1]))
            {
                for (var p = 0; p < this.impls.InPass.Paths.Count; p++)
                {
                    var path = this.impls.InPass.Paths[p];
                    if (ReferenceEquals(path.Premises, clause.Parent) &&
                        this.InaccessibleProjection(use.Use, use.Type, use.Contract, path.Type, path.Contract) is { } inaccessible)
                    {
                        path.Invalid = true;
                        path.IsVerified = false;
                        path.Overridden();
                        this.RecordAccess(clause, inaccessible, null);
                        this.RecordAccessOwner(conditional, clause);
                        this.RecordAccessOwner(path.Use, clause);
                    }
                }

                if (TryConditionalBlock(conditional, out var block))
                {
                    for (var m = 0; m < block.Items.Count; m++)
                    {
                        var member = block.Items[m];
                        if (member is FunctionKoto or PropertyKoto && HirTables.Symbol(member) is { } memberDomain &&
                            this.InaccessibleProjection(use.Use, use.Type, use.Contract, memberDomain) is { } inaccessible)
                        {
                            this.RecordAccess(member, inaccessible, null); // The premise is the block's, outside the member's syntax.
                        }
                    }
                }

                continue;
            }

            if (clause.IsAssociatedConstraint && owner is not ContractKoto && this.AssociatedIdentity(HirTables.TypeOf(clause.Left)) is { } associated)
            {
                var type = scope.ConformancePath?.Type ?? HirTables.Symbol(owner);
                for (var p = 0; p < this.impls.InPass.Paths.Count; p++)
                {
                    var path = this.impls.InPass.Paths[p];
                    if (!ReferenceEquals(path.Type, type) || !this.IsPathAssociated(path, associated) ||
                        (scope.ConformancePath is { } declaringPath && !ReferenceEquals(path.RootPath, declaringPath.RootPath)))
                    {
                        continue;
                    }

                    // A narrower child Contract cannot narrow an ancestor's domain.
                    // Conditional specifications belong only to their root path.
                    if (this.InaccessibleProjection(use.Use, use.Type, use.Contract, path.Type, path.Contract) is { } inaccessible)
                    {
                        path.Invalid = true;
                        path.IsVerified = false;
                        path.Overridden();
                        this.RecordAccess(clause, inaccessible, null);
                        this.RecordAccessOwner(path.Use, clause);
                    }
                }

                continue;
            }

            IReadOnlyList<Koto> clauses;
            BindingSymbol domain;
            switch (owner)
            {
                case FunctionKoto function when HasApiSignature(function) && HirTables.Symbol(function) is { } symbol:
                    clauses = function.TypeConstraints;
                    domain = function.IsRequirement ? HirTables.Symbol(symbol.Scope.Owner)! : symbol;
                    break;
                case DeclarationContainerKoto container when container is StructKoto or EnumKoto or ContractKoto:
                    // Implementation specifications and Self conformances have their
                    // separate Type/Contract intersection domain, not the Type API domain.
                    if (container is not ContractKoto && (clause.IsAssociatedConstraint || IsSelfConstraint(clause)))
                    {
                        continue;
                    }

                    clauses = container.ConstraintNodes;
                    domain = HirTables.Symbol(container)!;
                    break;
                default:
                    continue;
            }

            for (var c = 0; c < clauses.Count; c++)
            {
                if (ReferenceEquals(clauses[c], clause))
                {
                    if (this.InaccessibleProjection(use.Use, use.Type, use.Contract, domain) is { } inaccessible)
                    {
                        this.RecordAccess(clause, inaccessible, null);
                        this.RecordAccessOwner(owner, clause);
                    }

                    break;
                }
            }
        }
    }

    private void ValidateBaseProjections(BindingMode? mode)
    {
        for (var i = 0; i < this.projectionUses.Count; i++)
        {
            var use = this.ProjectionUse(i);
            var node = use.Use;
            while (node.Parent is { } parent && parent is not DeclarationContainerKoto && node is not (FunctionKoto or PropertyKoto))
            {
                node = parent;
            }

            if (node.Parent is not StructKoto structure)
            {
                continue;
            }

            if (ReferenceEquals(node, structure.BaseClause))
            {
                if (mode is { } bindingMode)
                {
                    // The normalized base may no longer contain its projection qualifier.
                    this.RequireBaseClauseConstraints(node, use.Use, use.Type, this.scopes[structure], bindingMode);
                }
                else if (this.InaccessibleProjection(use.Use, use.Type, use.Contract, HirTables.Symbol(structure)!) is { } inaccessible)
                {
                    this.RecordAccess(node, inaccessible, null);
                    this.RecordAccessOwner(structure, node);
                }
            }
        }
    }

    private void ValidateEnumProjections(BindingMode? mode = null)
    {
        for (var i = 0; i < this.projectionUses.Count; i++)
        {
            var use = this.ProjectionUse(i);
            var node = use.Use;
            while (node.Parent is { } parent && parent is not DeclarationContainerKoto && node is not (FunctionKoto or PropertyKoto))
            {
                node = parent;
            }

            if (node is SyntaxFormKoto { Akind: KotoKind.EnumCase, Parent: EnumKoto enumeration })
            {
                if (mode is { } bindingMode)
                {
                    var proof = this.CheckTypeConstraints(use.Type, this.scopes[enumeration], node);
                    this.RequireOutcome(node, proof, bindingMode, use.Use); // The Case's outcome is its projection's, and the enum's its Case's.
                    this.RequireOutcome(enumeration, proof, bindingMode, node);
                }
                else if (this.InaccessibleProjection(use.Use, use.Type, use.Contract, HirTables.Symbol(enumeration)!) is { } inaccessible)
                {
                    this.RecordAccess(node, inaccessible, null);
                    this.RecordAccessOwner(enumeration, node);
                }
            }
        }
    }

    private void ValidateApiAccess(BindingMode mode)
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is FunctionKoto or PropertyKoto && HirTables.Symbol(this.nodes[i]) is { ConditionalDeclaration: { } conditional } member)
            {
                var premises = (SyntaxFormKoto)conditional.Operands[1];
                for (var p = 0; p < premises.Operands.Length; p++)
                {
                    if (premises.Operands[p] is IsKoto clause && HirTables.Constraint(clause) is { } premise && this.InaccessibleConstraint(premise, member) is { } inaccessible)
                    {
                        this.RecordAccess(this.nodes[i], inaccessible, null); // The premise is the block's, outside the member's syntax.
                    }
                }
            }

            // SPEC 9.4.4: a named alias's API signature is its target with the arguments that it binds.
            if (this.nodes[i] is AliasKoto { Name: not null } alias && this.AliasTarget(alias) is { } target && HirTables.TypeOf(alias) is { } aliased &&
                HirTables.Symbol(alias) is { } name && (this.AccessCovers(target, name, name) ? this.InaccessibleType(aliased, name, name) : target) is { } exposed)
            {
                this.RecordAccess(alias, exposed, alias.TargetSyntax);
            }

            if (this.nodes[i] is DeclarationContainerKoto container && HirTables.Symbol(container) is { } domain && container is StructKoto or EnumKoto)
            {
                this.ValidateClauseExposure(container, domain);
            }

            if (this.nodes[i] is not FunctionKoto function || !HasApiSignature(function) || HirTables.Symbol(function) is not { } symbol)
            {
                continue;
            }

            // Run after body constraints have been bound, even for unused APIs.
            // Named functions retain their declared result (or the Unit default).
            if (symbol.Type is { } result && this.InaccessibleType(result, symbol, symbol) is { } inaccessibleResult)
            {
                this.RecordAccess(function, inaccessibleResult, function.ReturnType);
            }

            for (var p = 0; p < function.Parameters.Count; p++)
            {
                if (HirTables.TypeOf(function.Parameters[p].Type) is { } parameter && this.InaccessibleType(parameter, symbol, symbol) is { } inaccessible)
                {
                    this.RecordAccess(function, inaccessible, function.Parameters[p].Type);
                }
            }

            for (var c = 0; c < function.TypeConstraints.Count; c++)
            {
                if (function.TypeConstraints[c] is IsKoto clause && HirTables.Constraint(clause) is { } constraint && this.InaccessibleConstraint(constraint, symbol) is { } inaccessible)
                {
                    this.RecordAccess(function, inaccessible, function.TypeConstraints[c]);
                }
            }
        }

        // Normalization can replace S.C.Element with its concrete binding. The
        // retained projection use still owns the qualifier and requirement domains.
        for (var i = 0; i < this.projectionUses.Count; i++)
        {
            var use = this.ProjectionUse(i);
            if (FunctionSignatureOwner(use.Use) is not { } function || !HasApiSignature(function) || HirTables.Symbol(function) is not { } symbol)
            {
                continue;
            }

            var domain = function.IsRequirement ? HirTables.Symbol(symbol.Scope.Owner)! : symbol;
            if (this.InaccessibleProjection(use.Use, use.Type, use.Contract, domain) is { } inaccessible)
            {
                this.RecordAccess(function, inaccessible, use.Use);
            }

            // What its subject needs: a header that restates its original's contract is proven beside that contract alone (CheckProjectionInputs). A header
            // that found no original has no contract to be proven beside, so it is proven here, as is any other signature: here first, or a failed part of
            // the subject would take the record of the subject's other needs (RecordDeclarationInput). Temporary: this proof goes when
            // RecordDeclarationInput files those needs beside the part's.
            if (!function.InheritsContract || this.AwaitingHeader(this.ConstraintScope(use.Use)) is not null)
            {
                this.RequireOutcome(function, this.CheckTypeConstraints(use.Type, this.ConstraintScope(use.Use), function), mode, use.Use);
            }
        }

        this.ValidateEnumProjections(mode);
    }

    // SPEC 9.4.4: a struct's or enum's own clauses expose no Contract or Type less accessible than the declaration (`domain`, its
    // symbol): each uncovered clause records its Access problem (RecordAccess), and the container's derives from it. Validity's check
    // for one declaration (R7-D2 R-a); ValidateApiAccess' walk calls it in its order. A Self conformance is not judged here: its
    // domain is the Type's and Contract's intersection, which its witness checks own.
    private void ValidateClauseExposure(DeclarationContainerKoto container, BindingSymbol domain)
    {
        for (var c = 0; c < container.ConstraintNodes.Count; c++)
        {
            var clause = container.ConstraintNodes[c];
            if (!IsSelfConstraint(clause) && HirTables.Constraint(clause) is { } constraint &&
                (this.InaccessibleConstraint(constraint, domain) ?? (HirTables.TypeOf(clause.Left) is { } subject ? this.InaccessibleType(subject, domain, domain) : null)) is { } inaccessible)
            {
                this.RecordAccess(clause, inaccessible, null);
                this.RecordAccessOwner(container, clause);
            }
        }
    }

    private bool DerivesFrom(BindingSymbol? type, BindingSymbol target)
    {
        if (ReferenceEquals(type, target))
        {
            return true;
        }

        if (type?.Declaration is StructKoto structure)
        {
            foreach (var layer in this.BaseLayers(structure))
            {
                if (ReferenceEquals(layer, target))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // `underived` (SPEC 6.2.2, a base clause's first name): without what a derivation gives, so Protected reads as Private and ProtectedOrInternal
    // as Internal, and no base is read.
    private bool Accessible(BindingSymbol symbol, BindingScope use, ModifierKind? operationAccess = null, BoundType? receiverType = null, bool declarationOnly = false, bool underived = false)
    {
        if (symbol.LibraryDeclaration == KimiDeclarationId.TestTempDirectory && (!this.compilation.IsTestBuild || !TestDefinition.IsTestOnly(use.Owner)))
        {
            return false;
        }

        if ((symbol.Declaration is FunctionKoto test && TestDefinition.Marker(test) is not null) ||
            (TestDefinition.IsTestOnly(symbol.Declaration) && !TestDefinition.IsTestOnly(use.Owner)))
        {
            return false;
        }

        if (ReferenceEquals(symbol, this.Library.Module) || symbol.Intrinsic != IntrinsicKind.None || symbol.Kind is BindingSymbolKind.Local or BindingSymbolKind.Parameter or BindingSymbolKind.TypeParameter or BindingSymbolKind.LengthParameter or BindingSymbolKind.AssociatedType || symbol.Declaration is FunctionKoto { IsRequirement: true } or PropertyKoto { IsContractRequirement: true })
        {
            return true;
        }

        foreach (var (level, union) in new AccessUnions(symbol, operationAccess))
        {
            // The fixed-array member group stands for the public built-in Type (PLAN G32): only a member's own modifier applies.
            if (!ReferenceEquals(level, symbol) && this.Library.IsBuiltinMemberGroup(level.Declaration))
            {
                break;
            }

            // SPEC 9.4.1: the use is a point of Body(its Container).
            var asked = !underived ? union : union switch { ModifierKind.Protected => ModifierKind.Private, ModifierKind.ProtectedOrInternal => ModifierKind.Internal, _ => union };
            if (!this.UnionIncluded(ModifierKind.Private, use, asked, level) ||
                !(declarationOnly || this.ReceiverRuleHolds(use, symbol, level, union, receiverType)))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 9.4.3: a protected instance member that the use reaches only through Derived(C), outside Body(C) (and, for protected internal,
    // outside Kotonoha(K)), needs a struct enclosing the use that derives from C and a receiver whose Effective Core derives from it.
    private bool ReceiverRuleHolds(BindingScope use, BindingSymbol symbol, BindingSymbol level, ModifierKind union, BoundType? receiverType)
    {
        var instance = ReferenceEquals(level, symbol) && (symbol.ReceiverIndex >= 0 || symbol.Kind == BindingSymbolKind.Property);
        var exempt = union == ModifierKind.ProtectedOrInternal ? ModifierKind.Internal : ModifierKind.Private;
        if (!instance || union is not (ModifierKind.Protected or ModifierKind.ProtectedOrInternal) ||
            this.UnionIncluded(ModifierKind.Private, use, exempt, level))
        {
            return true;
        }

        for (var scope = use; scope is not null && receiverType is not null; scope = scope.Parent)
        {
            if (scope.Owner is StructKoto derived && this.DerivesFrom(HirTables.Symbol(derived), HirTables.Symbol(level.Scope.Owner)!) &&
                this.DerivesFrom(EffectiveCore(receiverType).Symbol, HirTables.Symbol(derived)!))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 9.4.1: the unions a chain's levels give, below the root, nearest first; their intersection is the declaration's domain. A
    // public level gives none, a private protected level two (Kotonoha(K), then Body(C) ∪ Derived(C)), any other level one. The one reading
    // of the table's rows. The first level reads `specific` when given (an accessor's own access).
    private struct AccessUnions
    {
        private BindingSymbol? next;
        private ModifierKind? specific;
        private bool second;

        internal AccessUnions(BindingSymbol symbol, ModifierKind? specific) => (this.next, this.specific) = (symbol, specific);

        public (BindingSymbol Level, ModifierKind Union) Current { get; private set; }

        public readonly AccessUnions GetEnumerator() => this;

        public bool MoveNext()
        {
            if (this.second)
            {
                (this.second, this.Current) = (false, (this.Current.Level, ModifierKind.Protected));
                return true;
            }

            while (this.next is { Declaration: not DeclarationContainerKoto { IsRoot: true } } level)
            {
                var access = this.specific ?? DeclarationAccess(level);
                (this.next, this.specific) = (EnclosingAccessDeclaration(level), null);
                if (access != ModifierKind.Public)
                {
                    this.second = access == ModifierKind.ProtectedAndInternal;
                    this.Current = (level, this.second ? ModifierKind.Internal : access);
                    return true;
                }
            }

            return false;
        }
    }
}
