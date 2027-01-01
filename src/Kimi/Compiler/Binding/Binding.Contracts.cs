// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly ScratchBuffers<ConstraintProof> conformanceProofScratch = new();
    private readonly List<(Koto Use, BoundType Type, BindingSymbol Contract, bool Proven)> projectionUses = new(); // Proven: that ValidateConformances proved it, for the pass's later checks
    private readonly List<(ForKoto Loop, BoundType Subject, BoundType Iterator, BindingSymbol Entry)> userIterations = new();
    private bool contractHeadersReady;
    private bool bindingContainerHeader; // The running BindHeader binds a Container declaration's header (ProofsAnswer).

    // The questions that got no judgment of the program (SPEC 8.3.2, 8.5.5): a conformance or a built-in row where no proof answers
    // (ProofsAnswer; ConformanceEvidence), but of an abstract Type only while clauses are open, a capability that needs storage there (RequestCapability), a conformance's check that
    // answered Unknown or, in an inference request, anything but Proven (VerifyConformance). A reader that compares it around a proof tells
    // one that rests on such a question from one that is the verdict (CollectRun, SettleUndecided).
    private int unreadyReads;

    // SPEC 8.3.3 (R7-E3 E3e ruling 20): whether the pass's final conformance decision has begun (ValidateConformances' start;
    // ResetContracts clears it). Before it a program path's Unknown waits on the bound bodies' validations (readsBodyBinding's second source,
    // ResolveConformance), so an answer reading it is held pending; from it every answer is the verdict.
    private bool conformancesDecided;
    private bool bindingConstraintTypes;
    private int contractClauses; // The clauses of Contracts bound so far, which can add to any scope's supply (SupplyOpenScopes).

    // Whether the proofs answer: once the Container declarations' headers, slots and Contracts are formed (contractHeadersReady), and in no
    // Container declaration's header, which is formed without them whenever it is bound. One that waited for a value (Withheld) is bound by a
    // conformance's check (CompatibleRequirement): asked there, the conformance that a part of it uses would be checked inside that check, one
    // after another as deep as the program is long. What its Types owe is judged behind the headers, as every header's is
    // (ValidateDeclarationProjectionInputs; TypeFormation's obligations; AlsoAssociated's early reads).
    private bool ProofsAnswer => this.contractHeadersReady && !this.bindingContainerHeader;

    private bool ConformancesAnswer => this.ProofsAnswer || this.InferenceRequestOpen;

    /// <summary>Gets legacy unconditional definition metadata. Use ResolveConformance for use-site evidence.</summary>
    /// <param name="type">The nominal or constructed conforming Type.</param>
    /// <param name="contract">The required Contract identity.</param>
    /// <returns>The verified unconditional definition, or null. Type-formation prerequisites are not discharged.</returns>
    public BoundConformance? GetConformance(BoundType type, BindingSymbol contract)
        => type.Symbol is { } symbol && this.ConformanceOf(symbol, contract) is { } result && result.UnconditionalPath is not null ? result : null;

    /// <summary>Gets definition metadata, without asserting availability for any substitution.</summary>
    /// <param name="type">The nominal or constructed Type identifying the declaration.</param>
    /// <param name="contract">The Contract declaration identity.</param>
    /// <returns>The registered definition and paths, or null if absent.</returns>
    public BoundConformance? GetConformanceDefinition(BoundType type, BindingSymbol contract)
        => type.Symbol is { } symbol ? this.ConformanceOf(symbol, contract) : null;

    /// <summary>Proves a declared conformance's use-site availability and returns a definition-verified evidence path. A conformance that
    /// no declaration states (SPEC 13.3.3, 13.4.1, 22.1) has no path and is Unknown here: <see cref="Prove(BoundConstraint, Koto)"/> judges it.</summary>
    /// <param name="type">The actual Type, including its generic arguments.</param>
    /// <param name="contract">The required Contract identity.</param>
    /// <param name="context">The use site supplying lexical proof assumptions.</param>
    /// <param name="path">A verified definition path only when the judgment is Proven; its Types retain declaration slots.</param>
    /// <returns>The four-valued use-site proof result.</returns>
    public ConstraintProof ResolveConformance(BoundType type, BindingSymbol contract, Koto context, out BoundConformancePath? path)
        => this.ResolveConformance(type, contract, this.ConstraintScope(context), context, out path);

    private static bool IsRefinement(BindingSymbol child, BindingSymbol parent)
    {
        if (ReferenceEquals(child, parent))
        {
            return true;
        }

        if (child.Contract is not { } shape)
        {
            return false;
        }

        for (var i = 0; i < shape.AncestorStorage.Count; i++)
        {
            if (ReferenceEquals(shape.AncestorStorage[i], parent))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 8.3.3, 8.4.3: whether `child` is a reference of the Contract `declaration`, with any arguments, or refines one: the compiler's
    // own question, which no written Contract asks (a written one is a reference, IsRefinement).
    private static bool RefinesDeclaration(BindingSymbol child, Koto declaration)
    {
        if (ReferenceEquals(child.Declaration, declaration))
        {
            return true;
        }

        for (var i = 0; child.Contract is { } shape && i < shape.AncestorStorage.Count; i++)
        {
            if (ReferenceEquals(shape.AncestorStorage[i].Declaration, declaration))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBoundContractReference(BindingSymbol contract)
        => contract.Type is { } reference && !ReferenceEquals(reference.Symbol, contract);

    // Whether a Contract symbol's reference has arguments, its own or its enclosing declarations': without any a declaration has one reference.
    private static bool HasArguments(BindingSymbol contract)
        => contract.Type is { } reference && (reference.Components.Count != 0 || reference.OriginArguments.Count != 0);

    // SPEC 8.4.3, F.5: whether a parent is written as a Contract reference: a path whose segments alone may have Origins, for a Contract has none.
    private static bool IsRefinementName(Koto syntax) => syntax is not TypeSemanticsKoto { HasOrigin: true } && IsPath(syntax);

    // SPEC F.5: Names from end to end, each with its own Type arguments and Origins.
    private static bool IsPath(Koto path) => path switch
    {
        TypeSemanticsKoto { IsTransparentWrapper: true, Type: { } inner } => IsPath(inner),
        IdentifierNameKoto and not BaseReferenceKoto or TypeSemanticsKoto { Type: null, SemanticsKind: SemanticsKind.Owner, SemanticsParameter: null } => true,
        MemberAccessKoto member => IsPath(member.Left) && IsPath(member.Right),
        SyntaxFormKoto { Akind: KotoKind.RootName, Operands.Length: 1 } root => IsPath(root.Operands[0]),
        GenericsKoto { Identifier: var identifier } => IsPath(identifier), // SPEC 8.4.3: a parent with Type arguments.
        _ => false,
    };

    // A parameter, a pair target or a projection of one, no identity making it another Type (ConformanceInput): what a premise does not say of it, no declaration will.
    private static bool ByPremiseAlone(BoundType type)
    {
        while (type.Kind == BoundTypeKind.AssociatedProjection)
        {
            type = type.Components[0];
        }

        return type.IsProofDecided;
    }

    /// <summary>
    /// SPEC 8.6.1, 8.4.3, 8.9 (R7-C3 b, PLAN G302, G2646): the one selection of a Type's conformance by a bound Contract reference
    /// (SPEC 8.6.1's pair), folding the conformances to its declaration (ConformancesTo) whose reference at `receiver` is `reference`
    /// (NamesReference). Candidates naming one bound reference are one conformance (SPEC 8.6.1: an explicit one and those implied by
    /// refinement; 8.9.2: merging paths, PLAN G798's `Gx&lt;i32&gt;`), so any member represents its reference: their bindings and mappings
    /// must agree, and a disagreement is the declaration's error (8.9.2). The selection returns the first member in declaration order
    /// (ConformancesOf's registration order), the set's representative, not a preference among members. It stands for no conditions: each
    /// member has its own, so what the set proves, runs or owes is read over every member (ResolveConformance, WitnessPath, WaysTo; PLAN G2658).
    /// Two declared directly are distinct conformances that collide (SPEC 8.9.1; the clause has its DuplicateBinding_Kd): ambiguous, none
    /// is selected, and each reader says what an ambiguity is for it. `candidates` counts the candidates read: 0 for none; with a
    /// selection, the members of the one conformance it represents, whose associated Types are one (PrepareAssociatedBindings keys the
    /// set's binding by each); without one, more than one, an ambiguity.
    /// </summary>
    private BoundConformance? SelectConformance(BoundType receiver, BoundType reference, BindingScope scope, QuerySite site, out int candidates)
    {
        candidates = 0;
        BoundConformance? found = null;
        var direct = false;
        foreach (var identity in new ConformancesTo(this, receiver, reference.Symbol!.Declaration))
        {
            if (!this.NamesReference(identity.Contract.Type!, receiver, reference, scope, site))
            {
                continue;
            }

            candidates++;
            if (direct && identity.DirectClause is not null)
            {
                return null;
            }

            direct |= identity.DirectClause is not null;
            found ??= identity;
        }

        return found;
    }

    // SPEC 4.7.1 step 1 (PLAN G2646, G3665): the one conformance of `receiver` to the Contract `declaration`, with any arguments: the index's
    // question before it has a key. Of several, one whose condition `view` refutes is none (Unavailable); the last stands where each is refuted.
    // One alone is not asked: the index's call rests on it and says why it does not hold. `candidates` as SelectConformance's; two or more are
    // distinct, so none is selected.
    private BoundConformance? OnlyConformanceTo(BoundType receiver, Koto declaration, BindingScope view, out int candidates)
    {
        candidates = 0;
        BoundConformance? found = null;
        foreach (var identity in new ConformancesTo(this, receiver, declaration))
        {
            if (found is null || this.Unavailable(found, receiver, view))
            {
                (found, candidates) = (identity, 1);
            }
            else if (!this.Unavailable(identity, receiver, view))
            {
                candidates++;
            }
        }

        return candidates == 1 ? found : null;
    }

    private void ResetContracts()
    {
        this.ResetAssociatedInference();
        this.failedCause = null;
        (this.dependence, this.readsBodyBinding) = (int.MaxValue, false);
        this.heldObligations = 0;
        this.evidenceQuery = 0;
        this.contractHeadersReady = false;
        this.conformancesDecided = false;
        (this.keptReady, this.keptAsked) = (false, false);
        (this.bindingConstraintTypes, this.bindingLaterClauses) = (false, false);
        this.impls.Begin(this.storageVersion, this.pass); // Every identity and path is stale (DECISIONS BU-220); the pass view is the pass's.

        this.projectionUses.Clear();
        this.userIterations.Clear();
        this.associatedApplications.Clear();
        this.ambiguousAssociatedMatches?.Clear();
        this.memberSelections.Clear();
        this.receiverOperations.Clear();
        this.requirementCursor = 0;
    }

    private void PrepareContracts()
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is not ContractKoto contract)
            {
                continue;
            }

            var shape = HirTables.Symbol(contract)!.Contract ??= new(HirTables.Symbol(contract)!);
            shape.HasUnresolvedParents = false;
            shape.AncestorStorage.Clear();
            shape.RequirementStorage.Clear();
            shape.AssociatedStorage.Clear();
            shape.ClauseStorage.Clear();
            shape.HoldsIdentity = false;
            shape.ImpliesOwned = false;
            shape.Seen.Clear();
            shape.SeenRequirements.Clear();
            foreach (var members in shape.MembersByName.Values)
            {
                members.Clear();
            }

            for (var i = 0; i < contract.Members.Count; i++)
            {
                if (contract.Members[i] is SyntaxFormKoto { Akind: KotoKind.AssociatedType, Operands.Length: > 0 } declaration)
                {
                    this.DeclareAssociatedType(declaration, contract);
                }
            }

            for (var i = 0; i < contract.ConstraintNodes.Count; i++)
            {
                var clause = contract.ConstraintNodes[i];
                if (clause.IsAssociatedConstraint)
                {
                    this.DeclareAssociatedType(clause, contract);
                }
            }
        }

        this.contractShapes.Clear();
        this.stepMembers.Clear(); // A run that a throw ended left its own.
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is ContractKoto contract)
            {
                this.BuildContract(HirTables.Symbol(contract)!.Contract!);
                this.contractShapes.Add(HirTables.Symbol(contract)!.Contract!);
            }
        }
    }

    // G1406-17 (e2-7 R3.5 form (ii), G1406-16 C5; SPEC 8.2.3's grounds): each of the pass's Contract declarations publishes once
    // whether it holds a Type-identity clause (BoundContract.HoldsIdentity), the least fixpoint over its edges: its own bound clauses
    // (an identity clause holds; a Contract clause, an associate's bound included, holds where its Contract's declaration does; `and`
    // through its parts), and its ancestors. Rounds over the pass's Contracts until none changes; an earlier pass's Contract keeps its
    // own (a library or earlier-layer Contract never refers to a later one). Once per BindConstraints, after every Contract clause is
    // bound and before the supply (ExpandContractPremises), so ConstraintEnvironment.Add reads it for every supplied fact; a written
    // Contract premise added before it is read through its supply's facts. Beside it, with no round, whether `A is K` supplies
    // `A is Owned` (BoundContract.ImpliesOwned; o757 C1 CS, DECISIONS R7-M424): K or one of its Ancestors (transitive) is the library's
    // Owned, required of a Contract's Self only as a parent (SPEC 8.7.1).
    private void PublishIdentityClauses()
    {
        for (var c = 0; c < this.contractShapes.Count; c++)
        {
            var shape = this.contractShapes[c];
            shape.ImpliesOwned = IsRefinement(shape.Symbol, this.Library.Owned);
        }

        for (var changed = true; changed;)
        {
            changed = false;
            for (var c = 0; c < this.contractShapes.Count; c++)
            {
                var shape = this.contractShapes[c];
                if (!shape.HoldsIdentity && Holds(shape))
                {
                    shape.HoldsIdentity = changed = true;
                }
            }
        }

        static bool Holds(BoundContract shape)
        {
            for (var i = 0; i < shape.Ancestors.Count; i++)
            {
                if (HirTables.Symbol(shape.Ancestors[i].Declaration)?.Contract is { HoldsIdentity: true })
                {
                    return true;
                }
            }

            for (var i = 0; i < shape.ClauseStorage.Count; i++)
            {
                if (HirTables.Constraint(shape.ClauseStorage[i]) is { } clause && HoldsClause(clause))
                {
                    return true;
                }
            }

            return false;
        }

        static bool HoldsClause(BoundConstraint clause) => clause.Kind switch
        {
            ConstraintKind.TypeIdentity => clause.RequiredType is not null,
            ConstraintKind.Contract => clause.Contract is { } reference && HirTables.Symbol(reference.Declaration)?.Contract is { HoldsIdentity: true },
            ConstraintKind.And => HoldsClause(clause.Left!) || HoldsClause(clause.Right!),
            _ => false,
        };
    }

    private void DeclareAssociatedType(Koto declaration, ContractKoto contract)
    {
        var head = AssociatedHead(declaration);
        var name = head is OriginApplicationKoto application ? UnwrapTransparentType(application.Type)! : head!;

        // Only a declaration reaches here, and its head is a Name: the parser places every specification among the members.
        var spelling = TypeSpelling(name) ?? throw new InvalidOperationException($"`{declaration}` declares no Name (InternalInvariant; G683).");
        var symbol = this.Declare(declaration, spelling, BindingSymbolKind.AssociatedType, declaration, this.scopes[contract]);
        symbol.Type = this.types.Intern(BoundTypeKind.AssociatedProjection, symbol, SemanticsKind.Owner, [this.ContractSelfType(HirTables.Symbol(contract)!), HirTables.Symbol(contract)!.Type!], originArguments: this.AssociatedParameters(declaration));
        var shape = HirTables.Symbol(contract)!.Contract!;
        shape.SeenRequirements.Add(new(symbol, shape.Symbol));
        shape.AssociatedStorage.Add(new(symbol, shape.Symbol)); // From the start: an argument of a parent names it too.
        HirTables.WriteSymbol(name, symbol);
        Complete(name, symbol.Type);
        if (head is OriginApplicationKoto)
        {
            HirTables.WriteSymbol(head, symbol);
            Complete(head, symbol.Type);
        }
    }

    private bool BuildContract(BoundContract shape)
    {
        var contract = (ContractKoto)shape.Symbol.Declaration;
        Debug.Assert(!IsBoundContractReference(shape.Symbol), "A bound reference's shape is BoundContractReference's.");
        if (this.BeginQuery(shape.Symbol, DeclQueryKind.Refinement) is var state and not DeclState.NotStarted)
        {
            if (state == DeclState.Running)
            {
                this.Record(contract, BindingRequirement.Cycle, []); // SPEC 8.4.3: a refinement cycle (Binding.DeclQuery, the Refinement row's re-entry).
            }

            return state == DeclState.Done;
        }

        var valid = HirTables.State(contract) != BindingState.Invalid;
        Koto? failed = null; // The first base, parent Contract or member that failed.
        var own = shape.AssociatedStorage.Count; // Its own associated Types (DeclareAssociatedType): each inherited one goes before them.
        var (parents, start) = (contract.Bases, this.stepMembers.Count);
        for (var i = 0; i < parents.Count; i++)
        {
            this.stepMembers.Add((parents[i], this.scopes[contract]));
        }

        for (var walk = new ListWalk(start, start, start, false); this.NextMember(ref walk) is { Member: var syntax };)
        {
            if (!IsRefinementName(syntax))
            {
                this.Record(syntax, BindingRequirement.InvalidConstraint, []);
                (valid, failed) = (false, failed ?? syntax);
                continue;
            }

            var name = UnwrapUnbraced(syntax);
            var generic = ContractApplication(name);
            var parentPath = this.NamePath(name, this.scopes[contract]);
            var parent = parentPath.Symbol;
            if (parent is null && this.PendingReference(syntax, null, this.scopes[contract]))
            {
                // A missing parent, generic or not, is pending (BU-151, O-216 (a)): a later source may declare it.
                shape.HasUnresolvedParents = true;
                continue;
            }

            if (parent is not { IsContract: true } || parent.Contract is not { } inherited)
            {
                // A failed parent forms no reference; its Type arguments keep their own records (SPEC 23.1.2), as BindConstructedType's do.
                // One no lookup selects is the resolver's miss, which an inaccessible qualifier explains (FailMissing, SPEC 9.4, 9.5; PLAN
                // G1207), at the site a Type use's miss takes (UnselectedTypeSite), on which the Name rests; a selected declaration that is
                // no Contract is no parent (SPEC 8.4.3).
                this.BindUnappliedArguments(generic, this.scopes[contract], this.TypeContext(syntax).Nested);
                if (parent is null)
                {
                    var site = this.UnselectedTypeSite(name, out var recorded);
                    this.FailMissing(site, this.scopes[contract], BindingRequirement.MissingType, null, recorded);
                    RestOnInner(name, site);
                    RestOnInner(syntax, name);
                }
                else
                {
                    this.Record(syntax, BindingRequirement.InvalidConstraint, []);
                }

                (valid, failed) = (false, failed ?? syntax);
                continue;
            }

            if (!this.BuildContract(inherited))
            {
                HirTables.WriteSymbol(syntax, parent);
                Complete(syntax, BoundType.Unit);
                HirTables.WriteSymbol(name, parent);
                Complete(name, BoundType.Unit);
                (valid, failed) = (false, failed ?? parent.Declaration);
                continue;
            }

            // SPEC 8.4.3, 9.7.1: a parent is a written Contract reference, formed as every one is (BindContractReference: its arity, its
            // own Type arguments and its outer ones), so its requirements carry the child's own parameters
            // (contract UniqIndexable<Key>: Indexable<Key>).
            var selection = parent;
            parent = this.BindContractReference(name, selection, this.scopes[contract]);
            if (parent is null && this.PendingReference(syntax, selection, this.scopes[contract]))
            {
                shape.HasUnresolvedParents = true; // A Type argument is missing (SPEC 9.7.1): pending as a missing parent is.
                continue;
            }

            if (parent is null)
            {
                // SPEC 23.1.2: the reference holds its failure, its own record or a part's (BindContractReference); the parent, which only
                // reads it, adds none.
                RestOnInner(syntax, name);
                (valid, failed) = (false, failed ?? syntax);
                continue;
            }

            CompleteQualifier(syntax, selection, parent);
            inherited = parent.Contract!;

            shape.HasUnresolvedParents |= inherited.HasUnresolvedParents;

            Add(parent, shape.AncestorStorage);
            for (var j = 0; j < inherited.Ancestors.Count; j++)
            {
                Add(inherited.Ancestors[j], shape.AncestorStorage);
            }

            for (var j = 0; j < inherited.Requirements.Count; j++)
            {
                AddRequirement(inherited.Requirements[j]);
            }

            for (var j = 0; j < inherited.AssociatedTypes.Count; j++)
            {
                AddAssociated(inherited.AssociatedTypes[j]);
            }
        }

        for (var i = 0; i < contract.Members.Count; i++)
        {
            var member = contract.Members[i];
            if (member is FunctionKoto { IsRequirement: true } or PropertyKoto { IsContractRequirement: true })
            {
                AddRequirement(new(HirTables.Symbol(member)!, shape.Symbol));
            }
            else if (member is SyntaxFormKoto { Akind: KotoKind.AssociatedType } && HirTables.Symbol(member) is not null)
            {
                Complete(member, BoundType.Unit);
            }
            else if (member is IsKoto { IsAssociatedConstraint: true } specification)
            {
                // SPEC 8.5.3: a specification constrains an inherited associated Type; its bound requirement (BindAssociatedSpecification)
                // is one of the Contract's clauses, inherited and checked as they are.
                shape.ClauseStorage.Add(specification);
            }
            else if (member is not EffectBoundKoto && member is not FunctionKoto { Placement: not null })
            {
                // An effect specification is checked with the bounds of the Contract (BindEffectBound); a misplaced specialization
                // (SPEC F.6.2) is no member: it stands for its placement Error, so the Contract's verdict does not rest on it.
                this.Record(member, BindingRequirement.InvalidConstraint, []);
                (valid, failed) = (false, failed ?? member);
            }
        }

        for (var i = 0; i < contract.ConstraintNodes.Count; i++)
        {
            shape.ClauseStorage.Add(contract.ConstraintNodes[i]);
        }

        // Every ancestor has fewer ancestors than any of its descendants. This gives
        // conformance verification one order in which inherited proofs are available.
        shape.AncestorStorage.Sort(static (left, right) => left.Contract!.Ancestors.Count.CompareTo(right.Contract!.Ancestors.Count));
        for (var i = 0; i < shape.Requirements.Count; i++)
        {
            var member = shape.Requirements[i];
            if (!shape.MembersByName.TryGetValue(member.Symbol.Name, out var list))
            {
                shape.MembersByName.Add(member.Symbol.Name, list = new());
            }

            list.Add(member);
        }

        if (!valid)
        {
            // SPEC 23.1.2: invalid over a failed base or member, each with its record, or over its own cycle, a same-node input (probe c1).
            if (failed is not null)
            {
                this.Record(contract, BindingRequirement.InvalidConstraint, [this.Cause(failed)]);
            }

            this.FailQuery(shape.Symbol, DeclQueryKind.Refinement);
            return false;
        }

        this.CompleteQuery(shape.Symbol, DeclQueryKind.Refinement);
        return true;

        // SPEC 23.1.2: a written layer rests on the one below it that failed: a transparent wrapper on its Name, a Name on its path's step.
        void RestOnInner(Koto outer, Koto inner)
        {
            if (!ReferenceEquals(outer, inner))
            {
                this.CompleteDependent(outer, inner);
            }
        }

        void AddRequirement(BoundRequirement requirement)
        {
            if (shape.SeenRequirements.Add(requirement))
            {
                shape.RequirementStorage.Add(requirement);
            }
        }

        void AddAssociated(BoundRequirement requirement)
        {
            if (shape.SeenRequirements.Add(requirement))
            {
                shape.AssociatedStorage.Insert(shape.AssociatedStorage.Count - own, requirement);
            }
        }

        void Add(BindingSymbol symbol, List<BindingSymbol> destination)
        {
            if (shape.Seen.Add(symbol))
            {
                destination.Add(symbol);
            }
        }
    }

    // SPEC 8.4.3, 8.5.2, 23.1.2: the failed parent that a search for `name` in the table of `contract`, a Contract or a reference to it, read,
    // null for none: at any level above it, a written reference that names no Contract, a reference whose arguments failed where its Contract
    // has `name`, or the declaration of a parent that failed itself, where its own table has `name` or it closed a cycle, which left its
    // table open. Every other table is known without `name`, which answers the search whatever failed there.
    private Koto? FailedParent(BindingSymbol contract, string name)
    {
        if (this.QueryRecord(HirTables.Symbol(contract.Declaration)!, DeclQueryKind.Refinement) is not { } searched)
        {
            return null;
        }

        var (pending, visits) = (this.prerequisitePending, this.prerequisiteVisits);
        Koto? found = null;
        pending.Push(searched);
        while (found is null && pending.TryPop(out var failed))
        {
            if (!visits.Add(failed))
            {
                continue;
            }

            if (this.RecordedFailure(failed) == BindingRequirement.Cycle || (!ReferenceEquals(failed, searched) && HirTables.Symbol(failed)!.Contract!.HasAssociated(name)))
            {
                found = failed;
                break;
            }

            var parents = ((ContractKoto)failed).Bases;
            for (var i = 0; found is null && i < parents.Count; i++)
            {
                var reference = parents[i];
                var parent = HirTables.Symbol(UseNode(reference))?.Contract;
                if (parent is null || (this.ReadFailed(reference) && parent.HasAssociated(name)))
                {
                    found = reference;
                }
                else if (this.QueryRecord(parent.Symbol, DeclQueryKind.Refinement) is { } declaration)
                {
                    pending.Push(declaration);
                }
            }
        }

        pending.Clear();
        visits.Clear();
        return found;
    }

    // The intake of `type is contract` in `scope`, the proof's (ProveConformance) and its evidence's (Binding.ConformanceConditions): the
    // subject is its class's Member (R7-C2c2 c2-4, design R1.1), in its class's form in the judging view (SPEC 8.2.3, 8.3.1), and the
    // demanded reference is read by NormalizeProofConstraint's Contract arm (R7-C2c2 c2-5c: completed, then formed, as every Type of a
    // Contract proof); the Completion unthreaded (ClassForm's contract).
    private void ConformanceInput(ref BoundType type, ref BindingSymbol contract, BindingScope scope)
    {
        type = this.ClassForm(this.OwnerTarget(this.MemberOf(type, scope, out _, out _), scope), scope, out _);
        contract = HasArguments(contract) ? this.NormalizedContract(contract, scope, out _) : contract;
    }

    // The evidence for `type is contract`, for the judge alone (JudgeConstraintAtom). Who relies on the conformance asks ProveConstraint, which
    // finds a premise's `not` beside it (SPEC 8.3.2; ArchitectureRulesTest).
    private ConstraintProof ProveConformance(BoundType type, BindingSymbol contract, BindingScope scope, QuerySite site)
    {
        if (this.UnprovenInputRead(type, contract, scope) is { } failed)
        {
            return this.JoinOrSettle(ConstraintProof.Error, failed, null); // R7-C3 (B1')
        }

        this.ConformanceInput(ref type, ref contract, scope);

        // SPEC 8.7.4: a proven PrimitiveInteger supplies PrimitiveIntegerSupplies. Wrapping<T>'s comparison and Utf8Format conformances are
        // built-in rows, for an abstract T too, which ConformanceEvidence reads; it is never a Position (SPEC 3.1.1).
        var premise = contract.LibraryDeclaration is { } supplied && Array.IndexOf(PrimitiveIntegerSupplies, supplied) >= 0 && this.IsGenericInteger(type, scope, site);

        // Refinement assumptions are input evidence, not in-progress registrations (Supply).
        premise = premise || this.Supply(this.Proposition(type, contract), scope).Positive;

        // Definition evidence is still resolved so that its errors are never hidden by an assumption (PremiseJoin, by polarity).
        return PremiseJoin(premise, this.ConformanceEvidence(type, contract, scope, site));
    }

    // SPEC 8.3, 8.6.1: the evidence of `type is contract` that is no premise, for ProveConformance and JudgeContractSelves alone: what no declaration states, else the
    // declared conformances (ResolveConformance). The first is the built-in row (ImplTable.Builtin, read by BuiltinConformance; SPEC 13.3.3,
    // 13.4.1, 4.6.1, 22.1), a composed comparison holding by its parts, and the closed world of a Type whose known head is no declaration, a
    // primitive, a Semantics layer, a Tuple or a callable (SPEC 8.3.2): its conformances are its intrinsic capabilities and its rows, and no
    // declaration adds another (SPEC 8.7.1), so at Final a Contract without a row is Refuted as an Absent row is; Never has no row (SPEC 3.1.3).
    // A row that fixes its reference's argument is evidence as that argument is proven (SPEC 8.3.2: an unbound Type is no negative result).
    private ConstraintProof ConformanceEvidence(BoundType type, BindingSymbol contract, BindingScope scope, QuerySite site)
    {
        if (this.ConformancesAnswer)
        {
            var row = this.BuiltinConformance(type, contract, scope, site, out var named).Kind;
            if (row != ImplTable.BuiltinKind.None ||
                (this.capabilityMode == BindingMode.Final && IdentityClasses.Known(type) && !HasDeclaredHead(type) && contract.Intrinsic == IntrinsicKind.None))
            {
                return this.DeclarationFailed(contract.Declaration) ? ConstraintProof.Error : row switch
                {
                    ImplTable.BuiltinKind.None or ImplTable.BuiltinKind.Absent => ConstraintProof.Refuted,
                    ImplTable.BuiltinKind.Composed => this.ComparisonProof(type, contract, scope, site, operators: false, out _),
                    _ => named,
                };
            }
        }
        else if (this.ClausesOpen || !ByPremiseAlone(type))
        {
            this.unreadyReads++;
        }

        return this.ResolveConformance(type, contract, scope, site, out _);
    }

    private BoundConstraint ContractConstraint(BoundConstraint constraint, BindingScope scope, BoundType? self, bool normalize = true, BindingSymbol? reference = null)
    {
        if (constraint.Kind == ConstraintKind.Not)
        {
            return this.NegateConstraint(this.ContractConstraint(constraint.Left!, scope, self, normalize, reference));
        }

        if (constraint.Kind is ConstraintKind.And or ConstraintKind.Or)
        {
            var left = this.ContractConstraint(constraint.Left!, scope, self, normalize, reference);
            return this.InternConstraint(new(constraint.Kind, left: left, right: this.ContractConstraint(constraint.Right!, scope, self, normalize, reference)));
        }

        var contract = constraint.Contract is { } written ? this.InstantiatedContract(written, scope, self, normalize, reference) : null;
        if (constraint.Subject is null)
        {
            return constraint;
        }

        var subject = this.InstantiatedType(constraint.Subject, scope, self, normalize, reference);
        var required = constraint.RequiredType is { } stated ? this.InstantiatedType(stated, scope, self, normalize, reference) : null;
        return this.InternConstraint(new(constraint.Kind, subject, required, contract, constraint.Mask));
    }

    // SPEC 8.6, 8.6.1 (PLAN G3021): every path of the pass verified at its own use before any body, no verdict required there: the publication
    // of the conformances' conditions reads what each verification maps (the witnesses, PublishEvidence) and demands none, and a pass that
    // published verifies again with them (SettlePublishedConformances). The verdicts and their records are ValidateConformances'.
    private void VerifyConformances()
    {
        this.PublishSourceStates();
        for (var i = 0; i < this.impls.InPass.Paths.Count; i++)
        {
            _ = this.VerifyAtItsUse(this.impls.InPass.Paths[i]);
        }
    }

    // The verdict of `path` at its use as it is now, which requires none.
    private ConstraintProof VerifyAtItsUse(BoundConformancePath path)
    {
        this.failedCause = null;
        var frame = this.BeginSite(path.Use);
        var proof = this.VerifyConformance(path);
        this.EndSite(frame);
        return proof;
    }

    // SPEC 8.6, 23.1.2: every program path's verdict with its records, after the bodies: their validation may invalidate a declaration-side
    // witness of the sources, so what an earlier demand proved is withdrawn first. The Kimi library's declarations are valid and fixed (a
    // malformed library fails the pass), so a library conformance stays proven: the sources' are the program part (ImplTable's store rule).
    // From here a program path's answer is its verdict (conformancesDecided).
    private void ValidateConformances(BindingMode mode)
    {
        this.conformancesDecided = true;
        this.WithdrawConformances();
        this.PublishSourceStates();
        for (var i = 0; i < this.impls.InPass.Paths.Count; i++)
        {
            this.JudgeConformancePath(this.impls.InPass.Paths[i], mode);
        }

        for (var i = 0; mode == BindingMode.Final && i < this.impls.InPass.Paths.Count; i++)
        {
            var path = this.impls.InPass.Paths[i];
            for (var w = 0; path.InheritedFrom is null && (path.IsVerified || path.Invalid) && w < path.WitnessStorage.Count; w++)
            {
                if (path.WitnessStorage[w].Requirement.Declaration is FunctionKoto requirement && this.HidesLoans(requirement))
                {
                    this.OweLoans(path, path.WitnessStorage[w]); // Their contracts' graphs ask the other paths' verdicts.
                }
            }
        }

        this.InvalidateAssociatedEvidence();
        this.VerifyAgreements(mode); // ContractAgreement (SPEC 8.9.2).
        for (var i = 0; i < this.projectionUses.Count; i++)
        {
            var use = this.ProjectionUse(i);
            this.failedCause = null;
            var frame = this.BeginSite(use.Use); // The proof's reads of other nodes (RequireConstraintInFrame).
            var proof = this.ProveProjection(use.Use, use.Type, use.Contract, use.Use);
            this.projectionUses[i] = this.projectionUses[i] with { Proven = proof == ConstraintProof.Proven };
            this.RequireConformance(use.Use, proof, mode, frame);
        }
    }

    // SPEC 8.5.4, 8.6.1, 8.6.2 (PLAN G3096): a pass that publishes conditions judges every program path again with them, before anything reads a verdict:
    // its first verification knew none, so an inherited path was proven whatever its mapping owes at its placed conditions.
    // An inherited path whose verdict is not the one that the columns were read by (PublishColumns) is a limit: they may owe less than it.
    private void SettlePublishedConformances()
    {
        this.WithdrawConformances();
        this.ClearCapabilityResults();
        this.VerifyConformances();
        foreach (var path in this.impls.InPass.Paths)
        {
            if (path.InheritedFrom is { IsVerified: true } && path.IsVerified == this.refusedWays.Contains(path))
            {
                this.Record(path.Use, BindingRequirement.Unsupported, []);
            }
        }
    }

    private void WithdrawConformances()
    {
        foreach (var identity in this.impls.Identities.Program)
        {
            identity.IsVerified = false;
        }

        foreach (var path in this.impls.Paths.Program)
        {
            path.IsVerified = false;
        }
    }

    // One conformance path's judgment at its use, ValidateConformances' step (R7-D2 R-b): the path is verified in a frame at its use that
    // takes the proof's reads of other nodes. An explicit path's verdict is required in that frame, except an Unsupported path in Final
    // mode, whose frame is dropped and whose use fails as the limit's one location (SPEC 12.7, 23.1.1); an inherited path's frame is dropped,
    // and what its heir says about the bindings is judged (JudgeHeirSpecifications).
    private void JudgeConformancePath(BoundConformancePath conformance, BindingMode mode)
    {
        this.failedCause = null;
        var frame = this.BeginSite(conformance.Use); // The proof's reads of other nodes (RequireConstraintInFrame).
        var proof = this.VerifyConformance(conformance);
        if (conformance.InheritedFrom is null && !(conformance.Unsupported && mode == BindingMode.Final))
        {
            if (this.RequireConformance(conformance.Use, proof, mode, frame))
            {
                HirTables.WriteClauseFailed(conformance.Declaration, true); // G1141-B2 W1b: the clause's requirement failed its use
            }

            return;
        }

        this.EndSite(frame);
        if (conformance.InheritedFrom is null)
        {
            this.RecordConstraint(conformance.Use, BindingRequirement.Unsupported, [], BindingState.Invalid); // SPEC 12.7, 23.1.1: the limit's one location
            HirTables.WriteClauseFailed(conformance.Declaration, true);
        }
        else
        {
            this.JudgeHeirSpecifications(conformance, mode);
        }
    }

    // SPEC 8.5.1, 8.6.2 (PLAN G3588): an `associate` line of an heir about a binding that it inherits is judged on the inherited path as a declared
    // conformance's is on its own (ProveSpecification), and recorded at the line; a conformance that the heir does not inherit, by the base's condition
    // or its mapping, has no binding to speak of (Refuted). Of the paths that Specified gives the line to, the one to the Contract that declares the associated
    // Type judges it: a declaration, never a symbol, since the line's reference and the path's may be two spellings of one (SPEC 8.6.1), and no Contract refines itself (8.9.2).
    private void JudgeHeirSpecifications(BoundConformancePath path, BindingMode mode)
    {
        var members = ((DeclarationContainerKoto)path.Type.Declaration).Members;
        for (var i = 0; i < members.Count; i++)
        {
            if (members[i] is IsKoto clause && HirTables.State(clause) != BindingState.Invalid && this.Specified(path, clause, out _) is { } identity &&
                ReferenceEquals(identity.Contract.Declaration, path.Contract.Declaration))
            {
                var self = this.ConformanceSelf(path);
                var frame = this.BeginSite(clause);
                var proof = this.ProveConstraint(self, path.Contract, this.scopes[path.Type.Declaration], clause);
                proof = proof == ConstraintProof.Refuted ? proof : this.ProveSpecification(HirTables.Constraint(clause)!, path.Scope, self, null, clause);
                this.RequireConstraintInFrame(clause, proof, mode, frame);
            }
        }
    }

    // The declarations of the ranks lowest to highest (InRanks).
    private void ValidateContractDeclarations(int lowest, int highest)
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is not (FunctionKoto or DeclarationContainerKoto) || !InRanks(HirTables.Symbol(this.nodes[n]), lowest, highest))
            {
                continue;
            }

            var scope = this.scopes[this.nodes[n]];
            // PLAN G651 a2 (C1, BU-161; IMPL 21.3.2): the element's checks form the pairs and the members' signatures in a site frame at
            // its owner where none is open (the agreement's proofs and the member loop's record name it), so a Type past the limit formed
            // there is refused at the owner.
            var site = this.OpenQuerySite(scope.Owner);
            this.ValidateAssociatedOverlapAgreement(scope); // SPEC 8.2.3's premise error is the identity classes' (Binding.TypeIdentity).
            if (scope.Owner is not ContractKoto contract || HirTables.Symbol(contract)!.Contract is not { } shape)
            {
                this.CloseQuerySite(site);
                continue;
            }

            for (var i = 0; i < shape.Ancestors.Count; i++)
            {
                if (!this.AccessCovers(shape.Ancestors[i], shape.Symbol, shape.Symbol))
                {
                    // The Contract is the location: its base references are read only where BuildContract binds them (R7-N2a).
                    this.RecordAccess(contract, shape.Ancestors[i], null);
                }

                if (this.ReadsParentsOtherwise(shape.Ancestors[i], shape.Symbol, scope))
                {
                    this.Record(contract, BindingRequirement.Unsupported, []);
                }
            }

            foreach (var members in shape.MembersByName.Values)
            {
                for (var i = 0; i < members.Count; i++)
                {
                    if (members[i].Symbol.Declaration is not FunctionKoto a)
                    {
                        continue;
                    }

                    var declaringContract = members[i].Contract;
                    var sa = new FnSig(a);
                    if (sa.Result is { } result && this.InaccessibleType(result, declaringContract, declaringContract) is { } inaccessibleResult)
                    {
                        this.RecordAccess(a, inaccessibleResult, a.ReturnType);
                    }

                    for (var p = 0; p < sa.InputCount; p++)
                    {
                        if (sa.Input(p) is { } parameter && this.InaccessibleType(parameter, declaringContract, declaringContract) is { } inaccessible)
                        {
                            this.RecordAccess(a, inaccessible, a.Parameters[p].Type);
                        }
                    }

                    for (var p = 0; p < a.TypeConstraints.Count; p++)
                    {
                        if (HirTables.Constraint((IsKoto)a.TypeConstraints[p]) is { } constraint && this.InaccessibleConstraint(constraint, declaringContract) is { } inaccessible)
                        {
                            this.RecordAccess(a, inaccessible, a.TypeConstraints[p]);
                        }
                    }

                    for (var j = 0; j < i; j++)
                    {
                        if (members[j].Symbol.Declaration is not FunctionKoto b)
                        {
                            continue;
                        }

                        var sb = new FnSig(b);
                        if (sa.GenericCount != sb.GenericCount || sa.InputCount != sb.InputCount)
                        {
                            continue;
                        }

                        var differentLabels = false;
                        for (var p = 0; p < sa.InputCount; p++)
                        {
                            differentLabels |= a.Parameters[p].ExternalName != b.Parameters[p].ExternalName;
                        }

                        var (ra, rb) = this.SignaturesAsRead(a, b);
                        if ((SameSignature(ra, rb) || (this.SignaturesAsWritten(a, b) is var (wa, wb) && SameSignature(wa, wb))) && (differentLabels || !SameGenericShape(a, b)))
                        {
                            this.Record(contract, BindingRequirement.InvalidConstraint, []);
                        }

                        // SPEC 9.1: two whole Signatures (SharesSignature), at the references through which `contract` has the two.
                        bool SameSignature(FnSig x, FnSig y)
                        {
                            for (var p = 0; p < x.InputCount; p++)
                            {
                                if (x.Input(p) is not { } ta || y.Input(p) is not { } tb ||
                                    !this.SignatureEquals(this.ContractType(this.SubstituteContractReference(ta, members[i].Contract, out _), scope), this.ContractType(this.SubstituteContractReference(tb, members[j].Contract, out _), scope), x.Binder, y.Binder))
                                {
                                    return false;
                                }
                            }

                            return true;
                        }
                    }
                }
            }

            for (var i = 0; i < shape.ClauseStorage.Count; i++)
            {
                if (HirTables.Constraint(shape.ClauseStorage[i]) is { } constraint && (this.InaccessibleConstraint(constraint, shape.Symbol) ??
                    (HirTables.TypeOf(shape.ClauseStorage[i].Left) is { } subject ? this.InaccessibleType(subject, shape.Symbol, shape.Symbol) : null)) is { } inaccessible)
                {
                    this.RecordAccess(shape.ClauseStorage[i], inaccessible, null);
                    this.RecordAccessOwner(contract, shape.ClauseStorage[i]);
                }
            }

            this.CloseQuerySite(site);
        }
    }

    // SPEC 8.9.1 step 1 (PLAN G2646): the conformances of `receiver`'s declaration to one Contract `declaration`, whatever their
    // arguments, in declaration order (ConformancesOf). It judges nothing. A question by a written Contract names a reference and is
    // SelectConformance's; the readers of all of them are a projection's rivals (SelectedBindings), a specification's qualifier
    // (BindAssociatedName) and the index (OnlyConformanceTo).
    private ref struct ConformancesTo(Binding binding, BoundType receiver, Koto declaration)
    {
        private readonly List<BoundConformance>? identities = receiver.Symbol is { } owner ? binding.ConformancesOf(owner) : null;
        private int next;

        public readonly BoundConformance Current => this.identities![this.next - 1];

        public readonly ConformancesTo GetEnumerator() => this;

        public bool MoveNext()
        {
            while (this.identities is not null && this.next < this.identities.Count)
            {
                if (ReferenceEquals(this.identities[this.next++].Contract.Declaration, declaration))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
