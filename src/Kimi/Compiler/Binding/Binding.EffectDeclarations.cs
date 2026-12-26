// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Binding's effect declarations (SPEC 8.11.1, 8.11.4; DIAGNOSTICS, effect items).
// - Responsibility: the verdict of every effect item and the bound tables its valid items fill: each Contract's bounds
//   (EnsureEffectBounds), the bounded Callable clauses (PrepareCallableEffects) and each original virtual slot's bound
//   (PrepareVirtualEffectBounds), with the reads of those tables (DeclaredEffectBound, AvailableEffectBounds).
// - Inputs: the pass's Contract shapes, bound requirement headers, Constraint facts and validated virtual declarations;
//   PrepareEffectBounds runs once per pass after them and before conformances are verified.
// - Outputs: BoundContract.EffectBounds of each Contract declaration (DeclQueryKind.EffectBounds; a bound reference keeps no table:
//   EffectTable, Bounds), boundedRequirements, callableEffectClauses, virtualEffectBounds, one rejection per invalid item
//   (EffectBoundRejection, which AppliesBound reads), and its problem at the item, a misplaced item's selector's own among them
//   (RecordEffectRejection), published as InvalidEffectBound_Kd (ReportEffectRejection).
// - Invariants: the position of an item is the parser's judgment alone (Parser.ParseEffectItem, EffectBoundKoto.Misplacement),
//   before its position's own checks; an item AppliesBound rejects supplies no bound (SPEC 8.11.3); every table is rebuilt per
//   pass in reused storage; a rejection records facts, its text is formed at publication.
// - Prohibitions: no bound is searched for in implementations; no other component decides an effect item in the tree; no table or
//   state on a bound Contract reference.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The confined bound each original virtual function declares, or null (virtual-dispatch 6).
    private readonly VirtualEffectBoundRows virtualEffectBounds;

    // SPEC 8.11.1: the cause of each rejected effect item, recorded only when one fails. The store is reused across passes, so a warm rebind allocates nothing.
    private readonly EffectBoundRejectionRows effectBoundRejections;

    // SPEC 8.11.3: every bound declared in this pass, for requirement calls whose conforming Type is concrete: the running pass's part
    // (PassPart, EnterPass); a reader outside the pass's own steps reads the composed view.
    private List<BoundEffectBound> boundedRequirements;

    // The Contracts of this pass, recorded when their shapes are built, so the bound tables need no second scan of the nodes: the
    // running pass's part (PassPart, EnterPass).
    private List<BoundContract> contractShapes;

    // SPEC 8.11.4: the Constraint clauses of this pass that carry an effect list: the running pass's part (PassPart, EnterPass).
    private List<IsKoto> callableEffectClauses;

    private EffectSyntaxCompleter? effectSyntax;

    // SPEC 8.11.1: why an effect item declares no bound.
    internal enum EffectRejection : byte
    {
        NotContract,
        NotReference,
        OwnContract,
        NotAncestor,
        AmbiguousAncestor,
        NoRequirement,
        OverloadedRequirement,
        Duplicate,
        CallableForm,
        CallablePosition,
    }

    // The Contract whose bound an effect item declares: the Contract itself, or the Contract of the requirement whose
    // Constraint region holds it.
    internal static ContractKoto? DeclaringContract(EffectBoundKoto effect)
        => effect.Parent switch
        {
            ContractKoto contract => contract,
            FunctionKoto { IsRequirement: true, Parent: ContractKoto contract } => contract,
            _ => null,
        };

    /// <summary>
    /// Gets the bound that a Contract or one of its ancestors declares for a requirement (SPEC 8.11.1): <c>T is C</c>
    /// guarantees exactly these.
    /// </summary>
    /// <param name="shape">The Contract.</param>
    /// <param name="requirement">The bound Requirement Identity.</param>
    /// <returns>The declaring effect item, or <see langword="null"/>.</returns>
    internal EffectBoundKoto? DeclaredEffectBound(BoundContract shape, BoundRequirement requirement)
    {
        if (this.OwnEffectBound(shape, requirement) is { } own)
        {
            return own;
        }

        for (var i = 0; i < shape.Ancestors.Count; i++)
        {
            if (shape.Ancestors[i].Contract is { } ancestor && this.OwnEffectBound(ancestor, requirement) is { } inherited)
            {
                return inherited;
            }
        }

        return null;
    }

    /// <summary>
    /// SPEC 8.11.3: the bounds available to a requirement call: those that the Contracts its premises prove for the conforming
    /// Type declare for the Requirement Identity, through constraint facts in scope or a concrete Type's conformance. Bounds
    /// are never searched for in implementations.
    /// </summary>
    /// <param name="requirement">The Requirement Identity.</param>
    /// <param name="conforming">The conforming Type of the call.</param>
    /// <param name="scope">The scope whose premises hold at the call.</param>
    /// <param name="evidence">Optional complete provenance for an editor projection; ordinary proofs allocate none.</param>
    /// <param name="reference">The requirement's exact declaring Contract reference; virtual functions have none.</param>
    /// <returns>Whether confined is available.</returns>
    internal bool AvailableEffectBounds(FunctionKoto requirement, BoundType? conforming, BindingScope scope, List<EffectEvidence>? evidence = null, BindingSymbol? reference = null)
    {
        if (requirement.IsVirtual)
        {
            if (!this.virtualEffectBounds.TryGetValue(requirement, out var declared) || declared is null)
            {
                return false;
            }

            evidence?.Add(new(declared, requirement));
            return true;
        }

        var bounded = false;
        var bounds = this.boundedRequirementsView; // Every pass's bounds: the requirement may be another pass's (a library Contract's).
        for (var i = 0; !bounded && i < bounds.Count; i++)
        {
            bounded = ReferenceEquals(bounds[i].Requirement.Declaration, requirement);
        }

        if (!bounded || conforming is null)
        {
            return false;
        }

        var confined = false;
        var identity = new BoundRequirement(HirTables.Symbol(requirement)!, reference ?? HirTables.Symbol(HirTables.Symbol(requirement)!.Scope.Owner)!);

        // SPEC 8.11.3, 8.3.2: the Contracts proven by the premises are the available Contract rows they supply for the conforming
        // Type, at every depth and whatever its spelling (ContractSolver's FirstRows). The evidence names a row's Source: the scope
        // stating it and its written premise, or the supplied proposition where a clause or an ancestor gives the row.
        var start = this.premiseRows.Count;
        var classes = this.FirstRows(conforming, scope, this.premiseRows);
        for (var r = start; r < this.premiseRows.Count; r++)
        {
            if (this.premiseRows[r] is not { Available: true, Symbol: { Contract: { } shape } contract } row)
            {
                continue;
            }

            var context = (row.Stated ?? scope).Owner;
            var fact = evidence is null ? null : row.Raw ?? this.InternConstraint(new(ConstraintKind.Contract, conforming, contract: contract));
            Add(shape, context, fact);

            // SPEC 8.7.4: a PrimitiveInteger premise also proves the Contracts it supplies, so their bounds are available.
            if (IsRefinement(contract, this.Library.PrimitiveInteger))
            {
                foreach (var id in PrimitiveIntegerSupplies)
                {
                    if (this.Library.GetSymbol(id)?.Contract is { } supplied)
                    {
                        Add(supplied, context, fact);
                    }
                }
            }
        }

        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);

        if (conforming.Symbol is { Kind: BindingSymbolKind.Type } type && this.ConformancesOf(type) is { } conformances)
        {
            // Use the available bound conformance paths, including conditional and constructed references.
            for (var i = 0; i < conformances.Count; i++)
            {
                var conformance = conformances[i];
                for (var p = 0; p < this.impls.PathsOf(conformance).Count; p++)
                {
                    var path = this.impls.PathsOf(conformance)[p];
                    if (path.IsVerified && this.ProveConformanceConditions(path, conforming, scope, QuerySite.AfterPass) == ConstraintProof.Proven &&
                        this.ReferenceAt(conformance.Contract, conforming, conforming) is { } reached)
                    {
                        Add(reached.Contract!, type.Declaration, null, path.Declaration);
                    }
                }
            }
        }

        if (!confined)
        {
            // e2-7 R3.3: not confined over cut rows is a negative answer. No node: every production caller asks at
            // QuerySite.AfterPass, whose Node is null.
            this.ReadIdentityLimit(null, scope, classes);
        }

        return confined;

        void Add(BoundContract shape, Koto context, BoundConstraint? premise, Koto? clause = null)
        {
            confined |= this.DeclaredEffectBound(shape, identity) is not null;
            if (evidence is not null)
            {
                Capture(shape);
                for (var i = 0; i < shape.Ancestors.Count; i++)
                {
                    if (shape.Ancestors[i].Contract is { } inherited)
                    {
                        Capture(inherited);
                    }
                }
            }

            void Capture(BoundContract declaring)
            {
                var table = this.EffectTable(declaring);
                for (var i = 0; i < table.EffectBounds.Count; i++)
                {
                    var entry = table.EffectBounds[i];
                    if (this.Bounds(declaring, table, entry, identity))
                    {
                        evidence!.Add(new(entry.Declaration, context, premise, clause, clause is null ? null : conforming, clause is null ? null : shape.Symbol));
                    }
                }
            }
        }
    }

    // SPEC 23.1.2: a selector Parsing rejected (F.6.2's ContractSelector, or the ContractReference in its group) is judged there; every
    // reader of the selector's reference (an applying item's target, a misplaced item's own judgment) rests on that record.
    private static bool SelectorRestsOnParsing(Koto selector)
        => IsRecovery(selector, out _) || (selector is ParenthesizedTypeKoto { Type: { } written } && IsRecovery(written, out _));

    private EffectBoundKoto? OwnEffectBound(BoundContract shape, BoundRequirement requirement)
    {
        var table = this.EffectTable(shape);
        var bounds = table.EffectBoundStorage;
        for (var i = 0; i < bounds.Count; i++)
        {
            if (this.Bounds(shape, table, bounds[i], requirement))
            {
                return bounds[i].Declaration;
            }
        }

        return null;
    }

    // SPEC 8.11.1, 8.4.3 (R7-M164): the table a Contract's effect bounds are read from: its declaration's (DeclQueryKind.EffectBounds,
    // computed at its first demand in the pass); a bound Contract reference keeps none and reads its declaration's. Every shape's
    // declaration is the ContractKoto bound to the declaration's own symbol, which holds the shape (PrepareContracts, KimiLibrary's judged
    // Contracts, BoundContractReference's copy of the Declaration), so this reads it, through the declaration's Symbols column
    // (HirTables.Symbol), with `!`, never a fallback.
    private BoundContract EffectTable(BoundContract shape)
    {
        var declared = HirTables.Symbol(shape.Symbol.Declaration)!.Contract!;
        this.EnsureEffectBounds(declared);
        return declared;
    }

    // SPEC 8.9.2: whether a table entry bounds the Requirement Identity read through the shape: the declaration's own read compares the
    // entry's identity, and a bound reference's compares it under the reference (IdentityContractUnder).
    private bool Bounds(BoundContract shape, BoundContract table, BoundEffectBound entry, BoundRequirement identity)
        => entry.Requirement == identity.Symbol
            && (ReferenceEquals(shape, table) ? entry.Identity.Contract : this.IdentityContractUnder(entry.Identity.Contract, table.Symbol, shape.Symbol)) == identity.Contract;

    // SPEC 8.11.1: the bounds of every Contract, checked once per pass after the requirement headers are bound and before
    // conformances are verified against them.
    private void PrepareEffectBounds()
    {
        this.boundedRequirements.Clear();
        for (var i = 0; i < this.contractShapes.Count; i++)
        {
            this.EnsureEffectBounds(this.contractShapes[i]);
        }

        this.callableEffectClauses.Clear();
        this.PrepareCallableEffects(DeclarationRank, DeclarationRank); // The document-local clauses after their ranks (BindDocumentLocalDeclarations).
        this.PrepareVirtualEffectBounds();
    }

    // SPEC 8.11.1 (PLAN G949 S1-1, E3 and w1 (i)): every Contract of the running pass has its effect bounds: each Contract its modules
    // declare (the `symbols` family's rows, the `#Lang` markers included); a bound reference has no table (R7-M164). So no later pass
    // computes the effect bounds of a Contract another pass made (census O5, O15).
    private void CompleteEffectBounds()
    {
        foreach (var symbol in this.symbols.Values.In(this.pass))
        {
            if (symbol.Contract is { } contract)
            {
                this.EnsureEffectBounds(contract);
            }
        }
    }

    // A Contract's ancestors are checked first, so a bound already declared above is known (SPEC 8.11.1). The DeclQueryKind.EffectBounds
    // query of a Contract declaration (R7-M164): its table is cleared and filled only here.
    private void EnsureEffectBounds(BoundContract shape)
    {
        Debug.Assert(!IsBoundContractReference(shape.Symbol), "A bound reference keeps no effect table.");
        if (this.BeginQuery(shape.Symbol, DeclQueryKind.EffectBounds) != DeclState.NotStarted)
        {
            return;
        }

        var contract = (ContractKoto)shape.Symbol.Declaration;
        shape.EffectBoundStorage.Clear();
        shape.HasEffectBounds = false;
        for (var i = 0; i < shape.Ancestors.Count; i++)
        {
            if (shape.Ancestors[i].Contract is { } ancestor)
            {
                shape.HasEffectBounds |= this.EffectTable(ancestor).HasEffectBounds;
            }
        }

        if (!this.scopes.TryGetValue(contract, out var scope))
        {
            this.CompleteQuery(shape.Symbol, DeclQueryKind.EffectBounds); // An intrinsic Contract, such as Copy, declares no effect item.
            return;
        }

        for (var m = 0; m < contract.Members.Count; m++)
        {
            if (contract.Members[m] is FunctionKoto { IsRequirement: true } function && HirTables.Symbol(function) is { } requirement)
            {
                for (var e = 0; e < function.EffectBounds.Count; e++)
                {
                    if (this.AppliesBound(function.EffectBounds[e]))
                    {
                        this.DeclareEffectBound(shape, function.EffectBounds[e], new(requirement, shape.Symbol));
                    }
                }
            }
            else if (contract.Members[m] is EffectBoundKoto effect && this.AppliesBound(effect) && this.EffectTarget(shape, effect, scope) is { } target)
            {
                this.DeclareEffectBound(shape, effect, target);
            }
        }

        this.CompleteQuery(shape.Symbol, DeclQueryKind.EffectBounds);
    }

    // Bounds are attached to clauses, never to interned propositions or applicability facts (SPEC 8.11.4). The clauses of the declarations of
    // the ranks lowest to highest (InRanks), added to the pass's list.
    private void PrepareCallableEffects(int lowest, int highest)
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is not IsKoto { EffectBounds.Count: > 0 } clause || !InRanks(clause.Parent is { } owner ? HirTables.Symbol(owner) : null, lowest, highest))
            {
                continue;
            }

            this.callableEffectClauses.Add(clause);
            EffectBoundKoto? confined = null;
            for (var e = 0; e < clause.EffectBounds.Count; e++)
            {
                var effect = clause.EffectBounds[e];
                if (!this.AppliesBound(effect))
                {
                    // A misplaced item or a recovery has its own cause and supplies no bound, so it is no earlier one (SPEC 8.11.3).
                    this.BindEffectBound(effect);
                    continue;
                }

                EffectRejection? rejection = null;
                if (clause.Right is not GenericsKoto || HirTables.Constraint(clause)?.Kind != ConstraintKind.Callable)
                {
                    rejection = EffectRejection.CallableForm;
                }
                else if (clause.IsAssociatedConstraint || clause.Parent is not (FunctionKoto or StructKoto or EnumKoto))
                {
                    rejection = EffectRejection.CallablePosition;
                }

                if (rejection is { } invalid)
                {
                    this.RejectEffectBound(effect, new(invalid, Target: clause));
                }
                else if (this.ValidateDeclaredEffectBound(effect, clause, confined))
                {
                    confined = effect; // SPEC 8.11.4: confined appears at most once in one Constraint.
                }

                this.BindEffectBound(effect);
            }
        }
    }

    // SPEC 8.11.1: the confined bound of each valid original virtual function, its slot's public guarantee.
    private void PrepareVirtualEffectBounds()
    {
        foreach (var function in this.virtualDeclarations)
        {
            if (!function.IsVirtual || this.RecordedFailure(function) != BindingRequirement.None)
            {
                continue;
            }

            EffectBoundKoto? confined = null;
            for (var i = 0; i < function.EffectBounds.Count; i++)
            {
                var effect = function.EffectBounds[i];
                if (this.AppliesBound(effect) && this.ValidateDeclaredEffectBound(effect, function, confined))
                {
                    confined = effect;
                }
            }

            this.virtualEffectBounds[function] = confined;
        }
    }

    private void DeclareEffectBound(BoundContract shape, EffectBoundKoto effect, BoundRequirement requirement)
    {
        // SPEC 8.11.1: a bound declared twice in one Contract is an error; restating an ancestor's bound forms one guarantee.
        if (!this.ValidateDeclaredEffectBound(effect, requirement.Symbol.Declaration, this.OwnEffectBound(shape, requirement)))
        {
            return;
        }

        shape.EffectBoundStorage.Add(new(requirement, effect));
        shape.HasEffectBounds = true;
        this.boundedRequirements.Add(new(requirement, effect));
    }

    // SPEC 8.11.1, 8.11.4: the one duplicate rule of every bound position; the target is the function requirement, the original
    // virtual function or the Callable Constraint the item bounds, and the earlier item its valid bound there.
    private bool ValidateDeclaredEffectBound(EffectBoundKoto effect, Koto target, EffectBoundKoto? earlier)
    {
        if (earlier is not null)
        {
            this.RejectEffectBound(effect, new(EffectRejection.Duplicate, Target: target, Earlier: earlier));
            return false;
        }

        return true;
    }

    // SPEC F.6.2, 8.4.3, 9.7, 23.1.2 (R7-M150): an effect item's ContractSelector: one lookup in its own row (UseRow), the reference
    // WrittenReference reads (a group holds a NamedReference, so `((A))` names no Contract) and the one former (arity, own and outer Type
    // arguments). Its written Type arguments bind whatever the head. A head that names no Contract, and a reference the former refuses
    // itself (its record at the reference) or leaves resting on a failed qualifier, are the item's own faults; a reference that failed
    // only in its arguments leaves the item resting on the first failed one, with no fault and no reference. It reads no position, so a
    // misplaced item judges it too. The arguments are indexed and publish their own records (Binding.Indexing's Selector context); the
    // selector's other nodes complete with the item.
    private EffectBoundRejection? SelectorReference(EffectBoundKoto effect, BindingScope scope, out BindingSymbol named, out BindingSymbol? reference)
    {
        named = null!;
        reference = null;
        var selector = effect.Selector!;
        if (this.TypeName(selector, scope) is not { IsContract: true, Declaration: ContractKoto } found || WrittenReference(selector) is not { } syntax)
        {
            this.BindUnappliedArguments(ContractApplication(UnwrapTransparentType(selector)!), scope, this.TypeContext(selector, scope).Nested);
            return new(EffectRejection.NotContract);
        }

        named = found;
        if (WritesOrigins(selector))
        {
            this.BindUnappliedArguments(ContractApplication(syntax), scope, this.TypeContext(selector, scope).Nested);
            return new(EffectRejection.NotReference, Symbol: found);
        }

        if (HasUnreadSegment(syntax))
        {
            this.BindUnappliedArguments(ContractApplication(syntax), scope, this.TypeContext(selector, scope).Nested);
            this.Record(effect, BindingRequirement.Unsupported, []);
            return null;
        }

        if (this.QualifierReference(syntax, found, scope) is not { } formed)
        {
            if (this.RecordedFailure(syntax) == BindingRequirement.None && ContractApplication(syntax) is { } written)
            {
                for (var i = 0; i < written.TypeArguments.Count; i++)
                {
                    if (this.HasFailureCauses(written.TypeArguments[i]))
                    {
                        this.CompleteDependent(effect, written.TypeArguments[i]);
                        return null;
                    }
                }
            }

            return new(EffectRejection.NotReference, Symbol: found); // The arity, which reads no argument.
        }

        reference = formed;
        return null;

        // SPEC 15.3.1: whether a level of the selector, down to the Contract's name, writes Origins, which a Contract has no slot for. Its nodes
        // are not indexed, so the gate of the lists that Binding cannot read does not see them.
        static bool WritesOrigins(Koto? level) => level switch
        {
            TypeSemanticsKoto type => (type.HasOrigin && !IsRecovery(type, out _)) || WritesOrigins(type.Type),
            ParenthesizedTypeKoto group => WritesOrigins(group.Type),
            _ => false,
        };

        // The gate's answer (IsUnread) for the segments before the Contract's name (temporary: OB-N10).
        static bool HasUnreadSegment(Koto? node) => node switch
        {
            MemberAccessKoto path => WritesOrigins(path.Left) || HasUnreadSegment(path.Left),
            GenericsKoto generics => HasUnreadSegment(generics.Identifier),
            TypeSemanticsKoto type => HasUnreadSegment(type.Type),
            ParenthesizedTypeKoto group => HasUnreadSegment(group.Type),
            _ => false,
        };
    }

    // SPEC 8.11.1: the selector names an ancestor of the Contract, and Name exactly one function requirement of that ancestor.
    private BoundRequirement? EffectTarget(BoundContract shape, EffectBoundKoto effect, BindingScope scope)
    {
        var selector = effect.Selector!;
        if (SelectorRestsOnParsing(selector))
        {
            return null;
        }

        if (this.SelectorReference(effect, scope, out var named, out var reference) is { } fault)
        {
            this.RejectEffectBound(effect, fault);
            return null;
        }

        if (reference is null)
        {
            return null; // Resting on a failed argument (SelectorReference).
        }

        var declaration = named.Declaration;
        if (this.NamedAncestor(shape, reference, scope, effect, out var matches) is not { } ancestor)
        {
            var kind = matches > 1 ? EffectRejection.AmbiguousAncestor : ReferenceEquals(declaration, shape.Symbol.Declaration) ? EffectRejection.OwnContract : EffectRejection.NotAncestor;
            // The Contract the cause names (none for OwnContract, whose cause is the selector itself).
            this.RejectEffectBound(effect, new(kind, Symbol: kind == EffectRejection.OwnContract ? null : matches > 1 ? named : shape.Symbol, Count: matches));
            return null;
        }

        CompleteQualifier(selector, named, ancestor);
        // The requirement Name: either leaf of one Name (the group reader's or the Type reader's, as IsAssociatedTypeName reads it), or the
        // Error of a path that failed in Parsing (its record is reported). Parsing builds no other form.
        string? name;
        switch (effect.Name)
        {
            case IdentifierNameKoto identifier:
                name = identifier.IdentifierName;
                break;
            case TypeSemanticsKoto { Type: null } leaf:
                name = leaf.Identifier;
                break;
            case ErrorKoto:
                name = null;
                break;
            default:
                this.Record(effect, BindingRequirement.Internal, []);
                return null;
        }

        BoundRequirement? target = null;
        var found = 0;
        var requirements = ancestor.Contract!.Requirements;
        for (var i = 0; i < requirements.Count; i++)
        {
            if (requirements[i].Symbol.Declaration is FunctionKoto && requirements[i].Symbol.Name == name)
            {
                target = requirements[i];
                found++;
            }
        }

        if (target is null || found > 1)
        {
            this.RejectEffectBound(effect, new(target is null ? EffectRejection.NoRequirement : EffectRejection.OverloadedRequirement, Target: target?.Symbol.Declaration, Symbol: ancestor, Count: found));
            return null;
        }

        HirTables.WriteSymbol(effect.Name!, target.Value.Symbol);
        return target;
    }

    private void RejectEffectBound(Koto subject, EffectBoundRejection rejection)
        => this.effectBoundRejections[subject] = rejection;

    // SPEC 8.11.3: whether an effect item supplies its bound. A misplaced item, one a declaration check rejected, one resting on a
    // failed selector argument (SelectorReference) and a recovery, whose checks rest on its syntax Error, supply none; every reader of an
    // item asks this first.
    private bool AppliesBound(EffectBoundKoto bound)
        => bound.Misplacement is null && !this.effectBoundRejections.ContainsKey(bound) && !IsRecovery(bound, out _) && !this.HasFailureCauses(bound);

    private BoundType? BindEffectBound(EffectBoundKoto effect)
    {
        var recovery = effect.CodeContext.RecoveryCause(effect) is not null;
        EffectBoundRejection? own = null;
        var misplaced = effect.Misplacement is not null;
        if (misplaced)
        {
            // SPEC 23.1.2: the selector's reference reads no position, so a misplaced item's selector is judged on its own, its own problem
            // beside the parser's record of the place. No verdict of the item reads that judgment, so it runs with no frame open
            // (SuspendSite), as an applying item's and a Callable list's do: nothing it reads (a syntax Error among its Type
            // arguments) becomes the item's prerequisite.
            if (effect.Selector is { } written && !SelectorRestsOnParsing(written))
            {
                var frame = this.SuspendSite();
                own = this.SelectorReference(effect, this.ConstraintScope(effect), out _, out _);
                this.EndSite(frame);
            }
        }

        if (effect.Selector is { } selector)
        {
            // The selector and Name designate declarations; their failures are the effect item's (SPEC 8.11.1).
            this.effectSyntax ??= new();
            this.effectSyntax.Visit(selector);
            this.effectSyntax.Visit(effect.Name!);
        }

        if (recovery || misplaced)
        {
            // DIAGNOSTICS 4.3: a misplaced item's selector's own is Binding's one problem of the item, its slot's (condition 0); the place's
            // record is the parser's, under its own requirement (Syntax), so the item holds both.
            if (own is { } fault)
            {
                this.RecordEffectRejection(effect, fault);
            }

            return this.CompleteUntyped(effect);
        }

        if (!this.effectBoundRejections.TryGetValue(effect, out var rejection))
        {
            return this.RecordedState(effect) == BindingState.Unresolved ? null : Complete(effect, BoundType.Unit);
        }

        this.RecordEffectRejection(effect, rejection);
        return null;
    }

    // SPEC 8.11.1: a rejection's problem at the item: its kind (Reason), the bounded declaration (Related, role 0: a function requirement,
    // an original virtual slot or a Callable effect list's Constraint), an earlier bound (role 1), the Contract the rejection names (role 2,
    // its declaration) and the count it states (Count).
    private void RecordEffectRejection(EffectBoundKoto effect, in EffectBoundRejection rejection)
    {
        Span<ProblemFact> facts = stackalloc ProblemFact[5];
        var count = 0;
        facts[count++] = new(ProblemFactKind.Reason, SourceRef.Of(effect), (long)rejection.Kind);
        if (rejection.Target is { } target)
        {
            facts[count++] = new(ProblemFactKind.Related, this.FactSite(target), 0);
        }

        if (rejection.Earlier is { } earlier)
        {
            facts[count++] = new(ProblemFactKind.Related, this.FactSite(earlier), 1);
        }

        if (rejection.Symbol?.Declaration is { } contract)
        {
            facts[count++] = new(ProblemFactKind.Related, this.FactSite(contract), 2);
        }

        if (rejection.Count != 0)
        {
            facts[count++] = new(ProblemFactKind.Count, SourceRef.Of(effect), rejection.Count);
        }

        this.Record(effect, BindingRequirement.InvalidEffectBound, facts[..count]);
    }

    // SPEC 8.11.1: a rejection's record from its problem's facts: the Reason names the cause, the Note its path and the related locations
    // the bounded declaration, an earlier bound and the Contract the cause names. The text is formed here, only for published records.
    private void ReportEffectRejection(EffectBoundKoto effect, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        Koto? target = null, earlier = null, contract = null;
        var found = 0;
        foreach (ref readonly var fact in this.report.Facts(index))
        {
            if (fact.Kind == ProblemFactKind.Related)
            {
                var at = this.compilation.SyntaxOf(fact.Site);
                if (fact.Value == 0)
                {
                    target = at;
                }
                else if (fact.Value == 1)
                {
                    earlier = at;
                }
                else
                {
                    contract = at;
                }
            }
            else if (fact.Kind == ProblemFactKind.Count)
            {
                found = (int)fact.Value;
            }
        }

        var kind = (EffectRejection)this.FactOf(index, ProblemFactKind.Reason)!.Value.Value;
        var selector = effect.Selector?.ToString();
        var name = (target as FunctionKoto)?.Name ?? effect.Name?.ToString();
        var spelling = Constants.ConfinedKeyword;
        var (cause, note) = kind switch
        {
            EffectRejection.CallableForm => ("the effect list is not under a single Callable Constraint", "Write other requirements in separate clauses; parentheses and combined requirements accept no effect list"),
            EffectRejection.CallablePosition => ("a Callable effect bound in an excluded position", "Callable bounds belong to function, struct, enum or function-requirement Constraint regions"),
            EffectRejection.NotContract => ($"{selector} names no Contract", "An effect specification names a requirement of an ancestor through the ancestor's Contract selector"),
            EffectRejection.NotReference => ($"{selector} is not a reference to {Named()}", $"This does not form a reference to {Named()}: every generic Contract or Container on its path is named with its Type arguments (SPEC 8.5.1, 9.7.1)"),
            EffectRejection.OwnContract => ($"{selector} is this Contract", "A Contract bounds its own requirement with an effect clause in that requirement's Constraint region"),
            EffectRejection.NotAncestor => ($"{selector} is not an ancestor of {Named()}", "An effect specification bounds a requirement that the Contract inherits"),
            EffectRejection.AmbiguousAncestor => ($"{selector} names {found} ancestors", $"The Contract refines {found} references of {Named()}"),
            EffectRejection.NoRequirement => ($"{Named()} has no function requirement {name}", null),
            EffectRejection.OverloadedRequirement => ($"{name} names {found} function requirements of {Named()}", "An effect specification bounds exactly one function requirement"),
            EffectRejection.Duplicate => target switch
            {
                IsKoto => ($"the Callable Constraint already declares {spelling}", $"A Callable Constraint declares {spelling} at most once"),
                FunctionKoto { IsVirtual: true } => ($"{name} already has {spelling}",
                    $"An original virtual function declares {spelling} for its slot at most once"),
                _ => ($"{name} already has {spelling}", $"{(DeclaringContract((EffectBoundKoto)earlier!) is { } declaring ? HirTables.Symbol(declaring) : null)?.Name} already declares {spelling} for {name}; " +
                    "each declaration supplies a bound once, though a Contract may restate a bound of an ancestor"),
            },
            _ => throw new UnreachableException(),
        };

        var related = new (string Role, Koto At, string? Label)[(target is null ? 0 : 1) + (earlier is null ? 0 : 1) + (contract is null ? 0 : 1)];
        var r = 0;
        if (target is not null)
        {
            related[r++] = target switch
            {
                IsKoto => ("constraint", target, "the Constraint of the effect list"),
                FunctionKoto { IsVirtual: true } => ("declaration", target, "the original virtual slot"),
                _ => ("requirement", target, "the bounded requirement"),
            };
        }

        if (earlier is not null)
        {
            related[r++] = ("bound", earlier, "the bound declared earlier");
        }

        if (contract is not null)
        {
            related[r] = ("contract", contract, $"the Contract {Named()}");
        }

        effect.ReportIn(store, problem.Requirement, problem.Code, note: note, evidence: [cause], related: related.Length == 0 ? null : related, condition: problem.Condition);

        // The kinds that name a Contract hold its declaration (RecordEffectRejection's role 2): a missing one is a broken contract.
        string Named() => (contract as DeclarationContainerKoto)?.Name ?? throw new InvalidOperationException("An effect rejection that names a Contract holds no Contract (InternalInvariant).");
    }

    // Completes the selector and Name syntax of an effect item, which Binding never evaluates, but a selector's Type argument that a path
    // judged (IsSelectorArgument: indexed, its records its own); one no path binds (a recovery item's) is completed too.
    private sealed class EffectSyntaxCompleter : KotoVisitor
    {
        public override void Visit(Koto node)
        {
            if (IsSelectorArgument(node) && HirTables.State(node) != BindingState.Unvisited)
            {
                return;
            }

            if (HirTables.State(node) != BindingState.Resolved)
            {
                Complete(node, BoundType.Unit);
            }

            node.VisitChildren(this);
        }
    }

    // Target: the declaration the item bounds (a function requirement, an original virtual function or a Callable Constraint); Symbol: the
    // Contract the cause names (NotReference, NotAncestor, AmbiguousAncestor, NoRequirement, OverloadedRequirement), a related location.
    internal readonly record struct EffectBoundRejection(EffectRejection Kind, Koto? Target = null, EffectBoundKoto? Earlier = null, BindingSymbol? Symbol = null, int Count = 0);

    /// <summary>The `virtualEffectBounds` family's one accessor (DECISIONS BU-220): a pass family, a virtual function's confining effect bound,
    /// kept in its module's NodeColumns at its SyntaxId; no bound (null) and no row are the same to every reader, so null is the column's
    /// absent row; absent after a pass until the column's first write. Its members keep the names its readers use.</summary>
    private readonly struct VirtualEffectBoundRows(Binding binding)
    {
        internal EffectBoundKoto? this[FunctionKoto function]
        {
            set => HirTables.Of(function).Families.VirtualEffectBounds.Ref(function.SyntaxId, binding) = value;
        }

        internal EffectBoundKoto? GetValueOrDefault(FunctionKoto function)
            => function.SyntaxOwner is { } table ? HirTables.In(table).Families.VirtualEffectBounds.Get(function.SyntaxId, binding) : null;

        internal bool TryGetValue(FunctionKoto function, [NotNullWhen(true)] out EffectBoundKoto? bound) => (bound = this.GetValueOrDefault(function)) is not null;
    }

    /// <summary>The `effectBoundRejections` family's one accessor (DECISIONS BU-220): a pass family, the cause of a rejected effect item, stored with the item's failure by the recorder (RecordedFact); a present row is
    /// Rejected, since a rejection's default is a kind. Its members keep the names its readers use.</summary>
    private readonly struct EffectBoundRejectionRows(Binding binding)
    {
        // The family's column in a NodeColumns, the store the recorder decides (RecordedFact, SetRecordedFact).
        internal static ref StampedColumn<(bool Rejected, EffectBoundRejection Rejection), PassCounter> Family(ref NodeColumns columns) => ref columns.EffectBoundRejections;

        internal EffectBoundRejection this[Koto subject]
        {
            set => binding.SetRecordedFact(subject, Family, (true, value));
        }

        internal bool ContainsKey(Koto subject) => this.TryGetValue(subject, out _);

        internal bool TryGetValue(Koto subject, out EffectBoundRejection rejection)
        {
            var row = binding.RecordedFact(subject, Family);
            rejection = row.Rejection;
            return row.Rejected;
        }
    }
}

// One premise or public guarantee behind an available effect bound, collected only for Hover provenance.
internal readonly record struct EffectEvidence(EffectBoundKoto Bound, Koto Context, BoundConstraint? Premise = null, Koto? Clause = null, BoundType? Conforming = null, BindingSymbol? Contract = null);
