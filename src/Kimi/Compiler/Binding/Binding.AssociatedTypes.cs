// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // How far each inherited binding is judged (InheritsItself): Running while it is held, Error where it is made of itself, Done with whether the inferred bindings were ready then.
    private readonly Dictionary<(BoundConformancePath Path, BoundRequirement Identity), (DeclState State, bool Ready)> inheritedBindings = new();

    // ContractTypeCore's guard: the stack of what it is normalizing (a projection, a Parameter), each with its height there. What one reads of itself meanwhile it takes as written (guardReach).
    private readonly Dictionary<(BoundType Type, BindingScope Scope), int> normalizingAssociated = new();

    // An associated search's candidates (SPEC 8.5.1; O-639 (e) A1b, DECISIONS R7-M271): every associated requirement whose name the search
    // matched, distinct, in the search's order, appended at the list's end; each caller takes the count before the call and removes that
    // range after its last read (the bindingScratch pattern), so a nested search leaves the list as it found it. Its readers: a Type's
    // specification clause (its candidates grouped by the reference relation) and a use's search (SearchAssociatedUse's sameness test).
    private readonly List<BoundRequirement> associatedCandidates = new();

    // KeepStanding's members that write the name, and whether short, and the premises that stand without it. Empty between its runs.
    private readonly List<(Koto Part, IsKoto? Clause, bool Short)> nameHolders = new();
    private readonly HashSet<BoundConstraint> standingPremises = new(ReferenceEqualityComparer.Instance);

    // An ambiguous use's record members (FindAssociated's count, RecordAssociatedAmbiguity): the search's match and each alternative,
    // distinct; cleared at each use's search. Never the candidates (associatedCandidates).
    private HashSet<BoundRequirement>? ambiguousAssociatedMatches;

    // Whether the pass's declaration evidence of conformance bindings is incomplete: before PrepareAssociatedInference has discovered it,
    // or in a request of values, whose answers are a hold's (a state-3 verdict then is provisional; PrepareAssociatedInference resolves every binding again).
    private bool AssociatedEvidencePending => !this.associatedInferenceReady || (this.InferenceRequestOpen && this.inferenceBindings.Count != 0);

    // SPEC 8.4: whether a Type is the Self of a Contract, a Type parameter standing for any conforming Type. It is distinct
    // from every reference to the Contract itself, such as the declaring Contract of a projection.
    internal static bool IsContractSelf(BoundType? type) => type is { Kind: BoundTypeKind.Parameter, Symbol.SelfOf: not null };

    // SPEC 8.4: the dedicated Self Type parameter of a Contract. It has no generic slot, so no substitution of the Contract's
    // own Type parameters replaces it; ContractType substitutes it by the conforming Type.
    internal BoundType ContractSelfType(BindingSymbol contract)
    {
        if (contract.SelfSymbol is { } existing)
        {
            return existing.Type!;
        }

        var symbol = new BindingSymbol("Self", BindingSymbolKind.TypeParameter, contract.Declaration, this.scopes.GetValueOrDefault(contract.Declaration) ?? contract.Scope) { SelfOf = contract, Slot = -1 };
        symbol.WholeType = symbol.Type = this.types.Parameter("Self", BoundTypeKind.Parameter, symbol);
        contract.SelfSymbol = symbol;
        return symbol.Type;
    }

    // SPEC 8.3.2, 8.5.2: a projection's Contract evidence, its written Contract, else the associated Type's declaring reference at the
    // receiver. A use of it supplies nothing: what a conformance supplies is in the list of the scope whose premise it is.
    private static BindingSymbol ProjectionEvidence(in AssociatedSearch search, BindingSymbol? qualifier) => qualifier ?? search.Reference!;

    // The node of a body's expression that owes what the projection `path` needs: the path, or for a family the node that writes its list.
    private static Koto OwingNode(MemberAccessKoto path) => ListOf(path, out var writer) is null ? path : writer;

    // SPEC 8.3.2, 8.4.3, 8.5.2: the part of a Constraint, or the Contract's parent, that holds the name `use` and states nothing before it is known: a requirement (each part
    // of an `and` is one), or for a name in the subject the subject, with its clause; null for a name in no list, such as a conforming Type's specification.
    private static (Koto Part, IsKoto? Clause)? NameHolder(Koto? use)
    {
        Koto? part = null;
        for (; use?.Parent is { } parent; use = parent)
        {
            if (parent is IsKoto clause)
            {
                return clause.IsAssociatedConstraint && clause.Parent is not ContractKoto ? null : (part ?? use, clause);
            }

            if (parent is ContractKoto contract && contract.Bases.Contains(use))
            {
                return (use, null);
            }

            part ??= parent is ParenthesizedKoto or BinaryKoto { Akind: KotoKind.And } ? use : null;
        }

        return null;
    }

    // SPEC 8.5.1 Qualification, 8.4.3, 8.11.1: the proper ancestor of the Contract `shape` that a selector's `reference` names in `scope` (its
    // associate clause's or its effect item's; a Contract is not its own ancestor), compared as two references are (SameConformanceType);
    // `matches` counts them, none selected where several do. A struct's or an enum's selector names the conformances it has, inherited ones
    // too, and their ancestors One with it in the Type head (8.6.2; QualifiedSet, O-639 (e) A1b).
    private BindingSymbol? NamedAncestor(BoundContract shape, BindingSymbol reference, BindingScope scope, QuerySite site, out int matches)
    {
        BindingSymbol? ancestor = null;
        matches = 0;
        for (var i = 0; i < shape.Ancestors.Count; i++)
        {
            var candidate = shape.Ancestors[i];
            if (ReferenceEquals(candidate.Declaration, reference.Declaration) && this.SameConformanceType(candidate.Type, reference.Type, scope, site))
            {
                ancestor = candidate;
                matches++;
            }
        }

        return matches == 1 ? ancestor : null;
    }

    // The Type that `Self` denotes inside a declaration: a Contract's Self parameter, or the declared Type applied to its own
    // Type parameters.
    private BoundType DeclarationSelf(BindingSymbol owner) => owner.Declaration is ContractKoto ? this.ContractSelfType(owner) : this.SelfType(owner);

    private BoundType? EnclosingContractSelf(BindingScope scope)
    {
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Owner is ContractKoto)
            {
                return this.ContractSelfType(HirTables.Symbol(current.Owner)!);
            }
        }

        return null;
    }

    // SPEC 8.3.3, 8.5.2, 15.6.1 (PLAN G2421, G4270): whether `projection`, which stays one where `scope` reads it (StatedType, StoredForm, ProjectionReading), is a Type there: each of
    // its steps has a parameter, a pair target or a projection as its subject, proven to conform to the step's Contract, or a premise gives it through an identity (NamedByPremise). Where the
    // declaration writes one that is none, the subject's conformance or the Constraint that asks for it has the record: it is no inline part, and gives no formation row and nothing to keep.
    // Where nobody writes it there is no record, so that it has no evidence says nothing (StandsAt). No Contract is recursive (DECISIONS R7-M583), so those with evidence in one scope are of
    // finitely many classes.
    private bool HasEvidence(BoundType projection, BindingScope scope, Koto site)
    {
        for (var step = projection; step.Kind == BoundTypeKind.AssociatedProjection; step = step.Components[0])
        {
            var contract = this.AssociatedIdentity(step)!.Value.Contract; // the step's reference, never its declaration's own (PLAN G2646)
            if (!step.Components[0].IsProofDecided || this.ProveConstraint(step.Components[0], contract, scope, site) != ConstraintProof.Proven)
            {
                return this.NamedByPremise(step, scope);
            }
        }

        return true;
    }

    // SPEC 8.2.3, 8.6.1 (PLAN G4270): whether a premise of `scope` gives its subject a projection that stores `projection` there, as written or through an identity: where `T.Load is Named` and
    // `T.Load is Box<U>`, `T.Load.Label` is what Box binds, `U.Tag` or a Type that holds it, though no line says `U is Tagged`. The premises are finitely many, and so is what they give.
    private bool NamedByPremise(BoundType projection, BindingScope scope)
    {
        var at = new UseScope(scope.Owner);
        for (var current = HasTypeIdentity(scope) ? scope : null; current is not null; current = current.Parent)
        {
            if (current.Constraints is { } environment && (environment.DirectFacts.Any(Gives) || environment.DerivedFacts.Exists(x => Gives(x.Fact))))
            {
                return true;
            }
        }

        return false;

        bool Gives(BoundConstraint fact)
        {
            for (var i = 0; fact is { Kind: ConstraintKind.Contract, Subject: not null } && i < fact.Contract!.Contract!.AssociatedTypes.Count; i++)
            {
                var (associated, declaring) = fact.Contract.Contract.AssociatedTypes[i];
                if (!ReferenceEquals(declaring.Declaration, fact.Contract.Declaration))
                {
                    continue; // An ancestor's is given by the fact of that ancestor.
                }

                var given = this.types.Rebuild(this.ProjectionIdentity(fact.Subject, associated, fact.Contract), [fact.Subject, fact.Contract.Type!], null, this.AssociatedParameters(associated.Declaration).ToArray());
                foreach (var stored in new StoredOrigins(this, this.StatedType(given, scope), ref at, default))
                {
                    if (stored.Origin?.Projection is { } named && this.ProvenButForOrigins(named, projection, scope))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    // Projection syntax and the effective shape share one identity.
    private BoundRequirement? AssociatedIdentity(BoundType? projection, BindingSymbol? context = null)
    {
        if (projection is not { Kind: BoundTypeKind.AssociatedProjection, Symbol: { } associated, Components: [_, var reference] })
        {
            return null;
        }

        reference = context is null ? reference : this.SubstituteContractReference(reference, context, out _);
        return new(associated, this.BoundContractReference(reference));
    }

    private BindingSymbol? FindAssociated(BoundType type, BindingScope scope, string name, BindingSymbol? qualifier, Koto use)
        => this.FindAssociated(type, scope, name, qualifier, use, out _);

    // The associated Type `name` of `type`, its search out (the declaring reference, a miss's reading); an ambiguity is recorded at
    // `use` (SPEC 8.5.2). A miss records nothing: its writer reads the search's MissRead (ReadIdentityLimit, G1406-64). SPEC 23.1.1,
    // 23.1.2: a miss whose search read a failed premise or parent that would have supplied the name read it: the use reads the unsupported
    // form that premise rests on, or that parent (Failed), so the writer's record rests on its record.
    private BindingSymbol? FindAssociated(BoundType type, BindingScope scope, string name, BindingSymbol? qualifier, Koto use, out AssociatedSearch search)
    {
        search = this.SearchAssociatedUse(type, scope, name, qualifier, use);
        if (search.Alternative is { } second)
        {
            this.RecordAssociatedAmbiguity(use, new(search.Found!, search.Reference!), second, this.ambiguousAssociatedMatches!.Count);
            return null;
        }

        if (search is { Found: null, Failed: { } failed })
        {
            this.ReadForFailure(use, failed);
        }

        return search.Found;
    }

    // SPEC 8.5.2, 8.4.3-3: an ambiguous associated Type use's problem: each candidate's declaration (Related, role 0) with the declaring
    // Contract's instance it stands for (Instance; one declaration serves both candidates of `Q<U>: C<i32>, C<U>`) and the candidate count
    // (Count).
    private void RecordAssociatedAmbiguity(Koto use, BoundRequirement first, BoundRequirement second, int count)
    {
        var a = this.FactSite(first.Symbol.Declaration);
        var b = this.FactSite(second.Symbol.Declaration);
        this.Record(
            use,
            BindingRequirement.Ambiguous,
            [
                new(ProblemFactKind.Related, a, 0),
                new(ProblemFactKind.Instance, a, this.report.Keep(first.Contract.Type!)),
                new(ProblemFactKind.Related, b, 0),
                new(ProblemFactKind.Instance, b, this.report.Keep(second.Contract.Type!)),
                new(ProblemFactKind.Count, SourceRef.Of(use), count),
            ]);
    }

    // SPEC 8.5.2: an ambiguous associated Type use's record, at its head, its candidates related by their identities (`C<i32>.Item`).
    private void ReportAssociatedAmbiguity(Koto use, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var first = this.compilation.SyntaxOf(facts[0].Site);
        var second = this.compilation.SyntaxOf(facts[2].Site);
        var head = AssociatedHead(use);
        use.ReportIn(
            store,
            problem.Requirement,
            problem.Code,
            at: head is OriginApplicationKoto application ? application.Type : head,
            evidence: [(int)facts[4].Value],
            related: [("candidate", first, this.AssociatedIdentityText(facts[1], first)), ("candidate", second, this.AssociatedIdentityText(facts[3], second))],
            condition: problem.Condition);
    }

    // An associated Type's identity as a record names it: the Contract instance a related party stands for (its Instance fact) and the
    // associated Type's name.
    private string AssociatedIdentityText(in ProblemFact instance, Koto declaration)
        => $"{DiagnosticTypeName(this.report.Value(instance))}.{this.AssociatedName(declaration)}";

    // The name an associated Type's declaration declares (DeclareAssociatedType's spelling): a read of a recorded location.
    private string AssociatedName(Koto declaration)
    {
        var head = AssociatedHead(declaration);
        return TypeSpelling(head is OriginApplicationKoto application ? UnwrapTransparentType(application.Type)! : head!)!;
    }

    // SPEC 8.5.2, 8.5.1 (O-639 (e) A1b; PLAN G2646): a use's search, recording nothing: the associated Types named `name` that `type` has, each
    // by the reference a question about `type` asks with (ReferenceAt), from the qualifier's table, else the Type's own Contract's, its
    // premises' rows (AddSuppliedAssociated) and its conformances' tables (SPEC 9.7.3: a conformance is a candidate as the receiver sees it,
    // in the terms a premise's reference is in, so one conformance reached both ways is one candidate, PLAN G798). The first is Found, its
    // Reference, and Source, the first conformance that supplies it. Alternative is the first candidate that names another associated Type
    // than it (SameFoundReference), and the first with every such candidate are the ambiguity's members (ambiguousAssociatedMatches). For a name in a
    // list the candidates are those that stand without it (KeepStanding). The
    // candidates are a search's scratch, removed here; a struct's or an enum's clause searches the tables' keys (BindAssociatedName).
    private AssociatedSearch SearchAssociatedUse(BoundType type, BindingScope scope, string name, BindingSymbol? qualifier, QuerySite site)
    {
        var start = this.associatedCandidates.Count;
        BoundConformance? source = null;
        IdentityClasses? classes = null;
        Koto? failed = null;
        if (qualifier?.Contract is not null)
        {
            Read(HirTables.Symbol(qualifier.Declaration)!.Contract!, qualifier.Type!, null);
        }
        else
        {
            if ((type.Symbol?.SelfOf ?? type.Symbol) is { Contract: { } own } contract)
            {
                Read(own, contract.Type!, null);
            }

            classes = this.AddSuppliedAssociated(type, scope, name, start, out var supplier);
            failed ??= supplier;
            if (type.Symbol is { } symbol && this.ConformancesOf(symbol) is { } conformances)
            {
                for (var i = 0; i < conformances.Count; i++)
                {
                    Read(conformances[i].Contract.Contract!, type, conformances[i]);
                }
            }

            if (this.associatedCandidates.Count > start)
            {
                this.KeepStanding(type, name, site.Node, classes, start);
            }
        }

        BoundRequirement? found = this.associatedCandidates.Count == start ? null : this.associatedCandidates[start];
        BoundRequirement? alternative = null;
        this.ambiguousAssociatedMatches?.Clear();
        for (var i = start + 1; i < this.associatedCandidates.Count; i++)
        {
            var candidate = this.associatedCandidates[i];
            if (!ReferenceEquals(found!.Value.Symbol, candidate.Symbol) || !this.SameFoundReference(candidate.Contract, found.Value.Contract, scope, site))
            {
                alternative ??= candidate;
                (this.ambiguousAssociatedMatches ??= new()).Add(found.Value);
                this.ambiguousAssociatedMatches.Add(candidate);
            }
        }

        this.associatedCandidates.RemoveRange(start, this.associatedCandidates.Count - start);
        return new(found?.Symbol, found?.Contract, alternative, source, classes, failed);

        // The identities of a declaration's table at `occurrence`, an occurrence of that declaration.
        void Read(BoundContract table, BoundType occurrence, BoundConformance? supplier)
        {
            failed ??= this.FailedParent(table.Symbol, name);
            for (var i = 0; i < table.AssociatedTypes.Count; i++)
            {
                if (table.AssociatedTypes[i] is var key && key.Symbol.Name == name &&
                    this.AddAssociated(new(key.Symbol, this.ReferenceAt(key.Contract, occurrence, type) ?? key.Contract), start) == start)
                {
                    source ??= supplier;
                }
            }
        }
    }

    // A candidate of a search's range from `start` of associatedCandidates, once; its index.
    private int AddAssociated(BoundRequirement identity, int start)
    {
        var index = this.associatedCandidates.IndexOf(identity, start);
        if (index < 0)
        {
            index = this.associatedCandidates.Count;
            this.associatedCandidates.Add(identity);
        }

        return index;
    }

    // SPEC 8.5.2, 8.3.3 Finality: of a search's candidates from `start` for the short name `name` of `type` at `at`, in a list (NameHolder), keeps those that stand without it: no
    // premise counts that every member stating it writes with that name of that Type; any other counts, with what it supplies, once the evidence of each projection in it stands, by
    // itself, by what counts already or by a declaration around the list. So a circle counts for nothing, and the answer is one of what is bound, in no order.
    private void KeepStanding(BoundType type, string name, Koto? at, IdentityClasses? identities, int start)
    {
        if (NameHolder(at) is not { } holder || !ByPremiseAlone(type))
        {
            return;
        }

        var (scope, standing) = (this.ConstraintScope(holder.Part), this.standingPremises);
        var parents = (scope.Owner as ContractKoto)?.Bases;
        var own = parents is null ? null : HirTables.Symbol(scope.Owner);
        var clauses = ClauseList(scope.Owner);
        for (var i = 0; i < clauses.Count; i++)
        {
            // One that writes no projection stands whatever the name is: most names need no more, and no look at the uses of the whole program.
            if (clauses[i] is IsKoto clause && HirTables.Constraint(clause) is { Kind: ConstraintKind.Contract } plain && (this.DeferredConstraint(clause, scope) & ClauseOrder.AfterConformances) == 0)
            {
                standing.Add(plain);
            }
        }

        for (var found = -1; Fallen() >= 0 && found != standing.Count;)
        {
            for (var i = found < 0 ? 0 : this.projectionUses.Count; i < this.projectionUses.Count; i++)
            {
                if (this.ProjectionUse(i) is var use && OneType(use.Type, type) && TypeSpelling((use.Use as MemberAccessKoto)?.Right ?? use.Use) == name && NameHolder(use.Use) is { } other)
                {
                    this.nameHolders.Add((other.Part, other.Clause, ShortName(use.Use) is not null));
                }
            }

            found = standing.Count;
            for (var i = 0; i < parents?.Count; i++)
            {
                // A Contract states `Self is C` of each parent C (SPEC 8.4.3); its own scope files what C supplies as its own supply (ExpandScopeContractPremises).
                if (this.ContractReferenceOf(parents[i]) is { Contract: { } shape } parent && this.ContractSelfType(own!) is var self && Stated(this.Proposition(self, parent)))
                {
                    foreach (var (_, _, given, _) in new ContractSupply(this, shape, self, scope))
                    {
                        if (given is not null)
                        {
                            AddConjuncts(standing, given);
                        }
                    }
                }
            }

            if (scope.Constraints is { } environment)
            {
                foreach (var fact in environment.DirectFacts)
                {
                    _ = Stated(fact);
                }

                foreach (var (fact, from, clause) in environment.DerivedFacts)
                {
                    // Of a Contract's own `Self is C` a row of its own clause stands as the clause does; a parent's came with the parent.
                    _ = ReferenceEquals(from.Contract, own) ? ReferenceEquals(clause?.Parent, scope.Owner) && Stated(fact) : standing.Contains(from) && standing.Add(fact);
                }
            }
        }

        for (var fallen = Fallen(); fallen >= 0; fallen = Fallen())
        {
            this.associatedCandidates.RemoveAt(fallen);
        }

        this.nameHolders.Clear();
        standing.Clear();

        // The last candidate that does not stand, or -1.
        int Fallen()
        {
            var last = this.associatedCandidates.Count - 1;
            while (last >= start && Stands(type, this.associatedCandidates[last].Contract))
            {
                last--;
            }

            return last >= start ? last : -1;
        }

        bool OneType(BoundType left, BoundType right) => ReferenceEquals(left, right) || identities?.OneClass(left, right) == true;

        bool Stated(BoundConstraint premise)
            => premise.Kind == ConstraintKind.Contract && !Held(premise) && EvidenceStands(premise) && standing.Add(premise);

        bool Held(BoundConstraint premise)
        {
            var held = false;
            foreach (var (part, clause, written) in this.nameHolders)
            {
                if ((clause is null || HoldsConjunct(HirTables.Constraint(clause), premise)) &&
                    (ReferenceEquals(premise.Contract, this.ContractReferenceOf(part)) || (clause is not null && IsWithin(part, clause.Left))))
                {
                    held |= written;
                    if (!written && !this.nameHolders.Contains((part, clause, true)))
                    {
                        return false; // This one states it without the short name.
                    }
                }
            }

            return held;
        }

        // Whether a standing premise, or one of a declaration around the list, supplies the conformance.
        bool Stands(BoundType subject, BindingSymbol reference)
        {
            var stands = ReferenceEquals(subject.Symbol?.SelfOf, reference) || Any(standing);
            for (var outer = scope.Parent; !stands && outer is not null; outer = outer.Parent)
            {
                stands = outer.Constraints is { } around && Any(around.Facts);
            }

            return stands;

            bool Any(HashSet<BoundConstraint> facts)
            {
                foreach (var fact in facts)
                {
                    if (Supplies(fact, subject, reference))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        // Whether `fact` states the conformance or one that refines it, of the Type, of another name of it, or of each application of a family's pattern.
        bool Supplies(BoundConstraint fact, BoundType subject, BindingSymbol reference)
            => fact.Kind == ConstraintKind.Contract && (this.FactAt(fact, subject) ?? (OneType(fact.Subject!, subject) ? fact : null)) is { Contract: { } stated } &&
                (IsRefinement(stated, reference) || (ReferenceEquals(stated.Declaration, reference.Declaration) && identities?.Same(stated.Type!, reference.Type!) == true));

        // The conformance that each projection over an input in the premise needs, whether its name was written short or long; the premise may give it itself.
        bool EvidenceStands(BoundConstraint premise)
        {
            var query = this.visitedParts.Begin(this.storageVersion);
            try
            {
                return PartStands(premise.Subject!) && PartStands(premise.Contract!.Type!);
            }
            finally
            {
                this.visitedParts.End(query);
            }

            bool PartStands(BoundType part)
            {
                if (!part.NamesAssociatedProjection || !this.FirstVisit(part, query))
                {
                    return true;
                }

                var stands = part is not { Kind: BoundTypeKind.AssociatedProjection, Components: [var subject, var contract] } || !ByPremiseAlone(subject) ||
                    (this.BoundContractReference(contract) is var needed && (Supplies(premise, subject, needed) || Stands(subject, needed)));
                for (var i = 0; stands && i < part.Components.Count; i++)
                {
                    stands = PartStands(part.Components[i]);
                }

                return stands;
            }
        }
    }

    // SPEC 8.3.2, 8.4.3, 8.5.2, 8.9.2, 9.6: the associated Types named `name` of the Contracts the premises supply for `type`, each non-Alias
    // row of Enumerate's rows (the use is judged), each giving those its own Contract declares: an inherited one is read on its ancestor's
    // row, which ContractSupply supplies at the subject, as RequirementMember reads members (R7-M30). Appended to the search's range from
    // `start`; the answer is the classes the rows were read in, which a miss's writer reads (MissRead). `failed` is the failed parent of a
    // row's Contract (FailedParent), or the unsupported form that a failed premise read (an Error row, R7-C3) rests on, where that premise
    // would have supplied `name` (FailedSupplier), read by a use's miss (FindAssociated).
    private IdentityClasses? AddSuppliedAssociated(BoundType type, BindingScope scope, string name, int start, out Koto? failed)
    {
        failed = null;
        var first = this.premiseRows.Count;
        var classes = this.PremiseRows(type, scope);
        for (var i = first; i < this.premiseRows.Count; i++)
        {
            if (this.premiseRows[i] is { Alias: false, Symbol.Contract: { } shape })
            {
                failed ??= this.FailedParent(shape.Symbol, name);
                for (var j = 0; j < shape.AssociatedTypes.Count; j++)
                {
                    if (shape.AssociatedTypes[j].Symbol.Name == name && shape.Declares(shape.AssociatedTypes[j]))
                    {
                        this.AddAssociated(shape.AssociatedTypes[j], start);
                    }
                }
            }
            else if (this.premiseRows[i] is { Clause.Kind: ConstraintKind.Error, Raw: { } raw, Stated: { } stated })
            {
                failed ??= this.FailedSupplier(raw, stated, name);
            }
        }

        this.premiseRows.RemoveRange(first, this.premiseRows.Count - first);
        return classes;
    }

    // SPEC 8.5.2, 23.1.1, 23.1.2 (PLAN G2437): the unsupported form that the failed fact `raw` of `stated` rests on, where it would have
    // supplied the associated Type `name`: in a clause holding it, a failed atom of the requirement's conjunction (`and` and parentheses,
    // PremiseUse's descent; one under `not` or `or` supplies nothing) whose Contract has `name` (its own or inherited).
    private Koto? FailedSupplier(BoundConstraint raw, BindingScope stated, string name)
    {
        var clauses = ClauseList(stated.Owner);
        for (var i = 0; i < clauses.Count; i++)
        {
            if (clauses[i] is IsKoto clause && HoldsConjunct(HirTables.Constraint(clause), raw) && Supplier(clause.Right) is { } form)
            {
                return form;
            }
        }

        return null;

        Koto? Supplier(Koto node) => node switch
        {
            BinaryKoto { Akind: KotoKind.And } conjunction => Supplier(conjunction.Left) ?? Supplier(conjunction.Right),
            ParenthesizedKoto parentheses => Supplier(parentheses.Operand),
            _ => HirTables.Symbol(node)?.Contract is { } shape && shape.HasAssociated(name) ? this.UnsupportedPart(node) : null,
        };
    }

    // SPEC 8.5.1, 8.6.1: paths with equal bindings count once, so two candidates of one declaration whose references, each at the receiver, are
    // one Type in `scope` (SameConformanceType; PLAN G798) name one associated Type.
    private bool SameFoundReference(BindingSymbol candidate, BindingSymbol found, BindingScope scope, QuerySite site)
        => ReferenceEquals(candidate.Declaration, found.Declaration) && this.SameConformanceType(candidate.Type, found.Type, scope, site);

    // SPEC 9.7.3, 8.5.2, 8.8.2: a nested Type named through a Core qualifier also resolves as an associated Type when the qualifier's
    // applied Type has one of that name with conformance evidence: a premise, or a conformance with a declared path without premises,
    // holds for every binding (8.8.1); a conditional one only where its condition is proven for the written arguments ("Refuted: No
    // conformance from this path"). Judged where the qualifier is applied (9.7.1 step 3), the one former of every nested Type's
    // reference; the path's selection stands. The evidence is complete where the proofs answer (ProofsAnswer: the declared,
    // conditional and inherited conformances are registered and a condition can be proven); a judgment before that that found
    // none, or that a clause asks while its scope's are still bound (ClausesOpen, before and after the proofs answer: a document-local
    // function's clauses bind after them, and a premise written after the clause holds for it too, SPEC 8.3.2), is an early read,
    // noted and judged again by VerifyEarlyProjections (G621's list; PLAN G728, G2437, G2588 r2.4).
    private bool AlsoAssociated(BoundType qualifier, string name, MemberAccessKoto path, BindingScope scope)
    {
        var search = this.SearchAssociatedUse(qualifier, scope, name, null, path);
        var both = search.Found is not null && (search.Alternative is not null || search.Source is not { } source || Unconditional(this.impls.PathsOf(source)) ||
            this.ProveConstraint(this.InternConstraint(new(ConstraintKind.Contract, qualifier, contract: search.Reference!)), scope, path) == ConstraintProof.Proven);
        if ((!both && !this.ProofsAnswer) || this.ClausesOpen)
        {
            this.earlyProjections.Add((path, PathEnd.Selected, qualifier, scope, name, null));
            return false;
        }

        return both;

        static bool Unconditional(List<BoundConformancePath> paths)
        {
            for (var i = 0; i < paths.Count; i++)
            {
                if (paths[i].Premises is null)
                {
                    return true;
                }
            }

            return false;
        }
    }

    // G621: before the conformance declarations register, an unqualified name over a declared Type has no associated candidates yet (they
    // come from the conformance table; a qualified one searches its Contract): a projection that found none is judged again once they
    // register (VerifyEarlyProjections).
    private void NoteEarlyProjection(MemberAccessKoto use, BoundType type, BindingScope scope, string name, BindingSymbol? qualifier)
    {
        if (!this.conformancesRegistered && type.Symbol?.Declaration is StructKoto or EnumKoto)
        {
            this.earlyProjections.Add((use, PathEnd.Projection, type, scope, name, qualifier));
        }
    }

    // SPEC 8.2.3, 15.6.1 (PLAN G3020): the projection that a path writes, as a Type of its own (BindNamedType), a member's or a Case's
    // qualifier (Member) or a constructor's (ConstructorMember). In a body's expression its use owes every clause of the whole Type it
    // resolves to: no node writes that Type's parts, and a Case without a payload has no call that would ask them. The use is the path, or for
    // a family the node that writes its list, which completes the Type. One that stands in a projection (Projected) is not held by the Type
    // that this one resolves to. What a family asks of its own application is FormApplicationRows'.
    private BoundType? BindAssociatedProjection(MemberAccessKoto syntax, BindingScope scope, in TypeBindingContext context, out Koto? recorded)
    {
        var resolved = this.FormAssociatedProjection(syntax, scope, out recorded);
        if (resolved is not null && this.formingBody.IsBody && !context.Projected && StandsInExpression(syntax, context))
        {
            this.AddTypeClauseObligations(resolved, OwingNode(syntax));
        }

        return resolved;
    }

    // The projection's former. Where it forms nothing, `recorded` says where its failure is recorded, which a miss through it reads
    // (FailUnselected): the projection itself (a cycle, a family without Origins that fit it, a hidden member, an ambiguity, the limit's
    // refusal), another node it rests on (the Contract reference or `.(C)`, the receiver's lookup or Type), or none (null: the miss records).
    private BoundType? FormAssociatedProjection(MemberAccessKoto syntax, BindingScope scope, out Koto? recorded)
    {
        recorded = null;
        if (TypeSpelling(syntax.Right) is not { } name)
        {
            return null;
        }

        Koto receiver = syntax.Left;
        BindingSymbol? qualifier = null;
        Koto? written = null; // The Contract reference of `.(C)`.
        if (receiver is MemberAccessKoto { Right: ParenthesizedTypeKoto } qualified)
        {
            // F2 (SPEC 23.1.2): a `.(C)` whose Contract reference failed holds that failure, its own record or a part's
            // (BindContractReference), and the projection rests on it, forming nothing; one naming no Contract is the path's failing step,
            // missing there.
            if (this.ProjectionQualifier(qualified, scope) is not { } contract)
            {
                var reference = WrittenReference(qualified.Right);
                if (reference is not null && this.FailureReported(reference))
                {
                    recorded = reference;
                    return null;
                }

                recorded = qualified;
                return this.FailMissing(qualified, scope, BindingRequirement.MissingType, null, reference);
            }

            qualifier = contract;
            written = WrittenReference(qualified.Right);
            receiver = qualified.Left;
        }

        // The receiver's lookup, published by the path's walk; when it failed, its record is the path's (one, SPEC 23.1.2) and the
        // projection forms nothing from it.
        var receiverPath = this.NamePath(receiver, scope);
        if (receiverPath.End is PathEnd.QualificationStop or PathEnd.Ambiguous)
        {
            recorded = receiverPath.Recorded;
            return null;
        }

        var receiverSymbol = receiverPath.Symbol;
        if (receiverSymbol?.Kind == BindingSymbolKind.Container || receiverSymbol is { IsContract: true })
        {
            return null;
        }

        var type = this.SubjectType(receiver, receiverSymbol, scope, this.TypeContext(receiver) with { Projected = true });
        if (AliasAround(syntax, scope) is { Name: null })
        {
            // SPEC 18.2.1 (O-1292): a target names no projection, a family's application (ApplyFamily) included. Its Contract and
            // its receiver are bound as every Type argument there, for the failures written in them, and no associated Type is searched. The miss
            // rests on a failed receiver only where no path selected one, as a missing member does (ResolveMember; SPEC 23.1.2).
            recorded = type is null && receiverSymbol is null ? receiver : null;
            return null;
        }

        if (type is null || type.Semantics != SemanticsKind.Owner)
        {
            recorded = type is null ? receiver : null; // The receiver's BindType failed there.
            return null;
        }

        if (this.ProjectsThroughItsOwnClause(syntax, type, scope))
        {
            recorded = syntax;
            return this.RecordPending(syntax, BindingRequirement.Cycle, []);
        }

        var associated = this.FindAssociated(type, scope, name, qualifier, syntax, out var search);
        if (associated is null)
        {
            this.NoteEarlyProjection(syntax, type, scope, name, qualifier);

            // SPEC 9.6, 8.5.2 (PLAN G724 (b)): a Name after a projection that names a member Type of the projection's normal form selects
            // it, formed in that normal form (BindContainerReference reads the projection qualifier's formed Type as its environment).
            // One the normal form does not declare stays missing.
            var member = receiverPath.End == PathEnd.Projection || receiverSymbol?.Declaration is AliasKoto ? this.LookupMember(type, name, scope, LookupRole.Qualifier) : default;
            if (member.Member is not { } nested || (AliasAround(syntax, scope) is not null && !ReferenceEquals(nested.Declaration.Parent, type.Symbol!.Declaration)))
            {
                // An alias's target names direct members alone (SPEC 18.2.1).
                if (member.Hidden is { } hidden)
                {
                    this.PublishHiddenMember(syntax, hidden); // SPEC 9.4: a member Type of the normal form inaccessible from the use.
                    recorded = syntax;
                }
                else
                {
                    // SPEC 8.3.3: a miss over cut rows is the limit's; the site rests on the limit's refusal (ReadIdentityLimit's
                    // RestOnPart), so the miss records nothing more (N1D-5); nor does an ambiguity FindAssociated recorded here,
                    // which an access over the projection reads (Member, ConstructorMember; R7-M239). A Name missing through a projection that
                    // stays one rests on that projection's use, as a member does (Member).
                    recorded = this.ReadIdentityLimit(syntax, scope, search.MissRead) || search.Alternative is not null ? syntax
                        : type.Kind == BoundTypeKind.AssociatedProjection ? receiver : null;
                }

                return null;
            }

            // A named alias of the normal form gives its target, as at every path's step.
            var candidates = default(TypeCandidates);
            this.AddTypeCandidates(ref candidates, nested, scope, LookupRole.Qualifier, 0, syntax);
            var selected = (candidates.Match ?? candidates.First)!;
            this.PublishProjectionMember(syntax, selected, candidates.Import);
            return this.BindContainerReference(syntax, selected, scope, this.TypeContext(syntax), []) is { } nestedType ? Complete(syntax.Right, nestedType) : null;
        }

        if (this.UnappliedFamily(syntax, associated.Declaration))
        {
            recorded = syntax;
            return this.Record(syntax, BindingRequirement.InvalidAssociatedType, []);
        }

        var evidence = ProjectionEvidence(in search, qualifier);
        if (!Withheld(receiver, type))
        {
            // SPEC 8.5.5 (C4 rulings 8-9; O-639 (e) Reach r2.2): a withheld receiver (Withheld) is published by no Type (PublishType), so
            // no use either: the binding after the requests forms the projection again and registers it.
            this.projectionUses.Add((syntax, type, evidence, false));
            if (FunctionSignatureOwner(syntax) is { InheritsContract: false, IsAnonymous: false } original && OutsideRoot(syntax) is not null)
            {
                this.OriginDeclarationFor(original).AddProjection(type, evidence); // It closes with its header (BindFunctionHeader).
            }
        }

        if (!this.formingBody.IsBody)
        {
            this.writtenProjections.Add((syntax, type, evidence, this.SignatureOf(syntax))); // Its declaration's contract publishes what it uses (StateProjections).
        }
        else
        {
            // SPEC 15.6.1: in a body the subject and the Contract reference are owed here, whole, since the projection's Type holds neither: in an
            // expression where that Type is, so that a relation both need is one row, elsewhere each at its own node.
            var owing = StandsInExpression(syntax, this.TypeContext(syntax)) ? OwingNode(syntax) : null;
            this.FormAtSite(type, owing ?? receiver, static (binding, subject, site) => binding.AddTypeClauseObligations(subject, site));
            if (written is not null)
            {
                this.FormAtSite(evidence.Type!, owing ?? written, static (binding, reference, site) => binding.AddTypeClauseObligations(reference, site));
            }

            if (this.publishesConditions != false)
            {
                var (contract, premises, use) = (evidence, scope, syntax); // Captured only where a pass publishes a condition.
                this.FormAtSite(type, receiver, (binding, subject, _) => binding.OweEvidence(subject, contract, premises, use)); // SPEC 8.6.1: a projection uses the conformance.
            }
        }

        this.PublishProjectionMember(syntax, associated, default);
        if (!ReferenceEquals(receiver, syntax.Left))
        {
            this.PublishType(syntax.Left, type);
        }

        if (this.ApplyFamily(syntax, this.ProjectionIdentity(type, associated, search.Reference!), scope) is not { } projection)
        {
            recorded = syntax;
            return null;
        }

        Complete(syntax.Right, projection);
        return this.NormalizedProjection(projection, scope);
    }

    // SPEC 8.5.2: the projection that a clause's `path` over an input names, as the clause keeps it (FormAssociatedProjection), searched by the clauses bound so far
    // (AwaitsName). None where a name of it names no associated Type or several, and for a family without its Origins (SPEC 8.5.4); one with them is applied, whose
    // failure has its record as at the clause (ApplyFamily).
    private BoundType? WrittenProjection(MemberAccessKoto path, BindingScope scope)
    {
        var qualified = path.Left is MemberAccessKoto { Right: ParenthesizedTypeKoto } written ? written : null;
        var contract = qualified is null ? null : this.ProjectionQualifier(qualified, scope);
        var receiver = UseNode((qualified ?? path).Left);
        var type = receiver is MemberAccessKoto inner ? this.WrittenProjection(inner, scope) : HirTables.Symbol(receiver)?.Type;
        return type is not null && (qualified is null || contract is not null) && TypeSpelling(path.Right) is { } name &&
            this.SearchAssociatedUse(type, scope, name, contract, path) is { Found: { } associated, Alternative: null, Reference: { } reference } &&
            !this.UnappliedFamily(path, associated.Declaration) ? this.ApplyFamily(path, this.ProjectionIdentity(type, associated, reference), scope) : null;
    }

    // SPEC 8.6.1: a projection's Type, an associated Type identified by its receiver and its declaring Contract reference at that receiver (a
    // bound one, `Indexable<isize>`, or the Contract's own, `Indexable<Key>` inside its declaration): the one identity the former
    // (FormAssociatedProjection) and the evaluation (ResolvePath's EvaluateProjection) form, before NormalizedProjection.
    private BoundType ProjectionIdentity(BoundType type, BindingSymbol associated, BindingSymbol reference)
        => this.types.Intern(BoundTypeKind.AssociatedProjection, associated, SemanticsKind.Owner, [type, reference.Type!]);

    // Whether `scope` is a body's function's whose own premises are still to be expanded (SupplyOwnPremises).
    private bool AwaitsSupply(BindingScope scope)
        => scope.Owner is FunctionKoto { TypeConstraints.Count: not 0 } function && scope.Constraints is not { Supplied: true } && BodyFunction(function);

    // SPEC 8.5.4: whether `name` names a family with Origin parameters, `declaration`, for which no list is written: it names no Type.
    private bool UnappliedFamily(Koto name, Koto declaration) => this.AssociatedParameters(declaration).Length != 0 && ListOf(name, out _) is null;

    // A projection is normalized through the available Constraints, except while Constraint Types are bound. The written Type it
    // publishes holds no rested projection (TyCtxt.Unrested; the owner's O-690 (a)): a declaration keeps the projection as written, and
    // each reader forms it again in its own query.
    private BoundType NormalizedProjection(BoundType projection, BindingScope scope)
        => this.bindingConstraintTypes ? projection : this.StatedType(projection, scope);

    // One associated search (SearchAssociatedUse): the match, its declaring reference at the receiver, a second distinct match, the match's
    // conformance, the classes its premise rows were read in and the failed input a miss read; a struct's or an enum's clause reads the
    // classes alone.
    private readonly record struct AssociatedSearch(BindingSymbol? Found, BindingSymbol? Reference, BoundRequirement? Alternative, BoundConformance? Source, IdentityClasses? Classes, Koto? Failed)
    {
        // A miss's reading (none found; an ambiguity is a match), which the miss's writer reads (ReadIdentityLimit).
        internal IdentityClasses? MissRead => this.Found is null ? this.Classes : null;
    }

    // SPEC 8.5.2: only the suffix `.(C).` names a projection's Contract (its `C` in the Contract Reference row); `T.C.X` is an ordinary
    // path (9.6, 9.7.3), never read as `T.(C).X`.
    private BindingSymbol? ProjectionQualifier(MemberAccessKoto syntax, BindingScope scope)
    {
        if (syntax.Right is not ParenthesizedTypeKoto || this.TypeName(syntax.Right, scope) is not { IsContract: true } selection ||
            WrittenReference(syntax.Right) is not { } referenceSyntax)
        {
            return null;
        }

        var symbol = this.QualifierReference(referenceSyntax, selection, scope);
        if (symbol is not null)
        {
            CompleteQualifier(syntax.Right, selection, symbol);
        }

        return symbol;
    }

    // SPEC 8.5.1, 8.5.3: an associated specification of any owner, a struct's, an enum's, a conditional block's or a Contract's: the one
    // reader of `associate AssociatedTypeName is R` past the parser (which rejected every other head, Parser.IsAssociatedTypeName). A
    // Contract's specification is no Constraint clause, but its bound requirement is a premise of the Contract (8.5.3: a condition on the
    // conforming Self), so it enters the Contract's environment, failed or not, as BuildContract keeps it with the Contract's clauses.
    private void BindAssociatedSpecification(IsKoto clause, BindingScope scope, BindingSymbol? owner = null)
    {
        owner ??= HirTables.Symbol(scope.Owner)!;
        var requirement = this.BindSpecification(clause, scope, owner);
        if (requirement is not null)
        {
            HirTables.WriteConstraint(clause, requirement);
            Complete(clause, BoundType.Boolean);
        }

        if (owner.Declaration is ContractKoto)
        {
            var fact = HirTables.Constraint(clause);
            if (fact is null)
            {
                HirTables.WriteConstraint(clause, fact = this.InternConstraint(new(ConstraintKind.Error)));
            }

            this.contractClauses++;
            this.AddConstraintFact(scope.Constraints ??= new(), fact, origin: fact.Kind == ConstraintKind.Error ? clause : null); // An Error fact fails alone (R7-C3 gate 2), its origin the clause (R7-E5 c1).

            if (requirement is null)
            {
                this.AddPrerequisite(scope.Owner, clause);
            }
        }
    }

    // SPEC 8.5.4: a declared Origin parameter that the rest of `clause` does not use is an Error at the name, unless the name is refused already.
    private void JudgeUses(IsKoto clause, ReadOnlySpan<OriginEntry> entries)
    {
        foreach (ref readonly var entry in entries)
        {
            if (entry is { Kind: OriginEntryKind.Declaration, Value: IdentifierNameKoto name } && this.RecordedFailure(name) == BindingRequirement.None &&
                !(this.originUseWalk ??= new()).Uses(clause, name.IdentifierName))
            {
                this.Record(name, BindingRequirement.InvalidOrigin, []);
            }
        }
    }

    private BoundConstraint? BindSpecification(IsKoto clause, BindingScope scope, BindingSymbol owner)
    {
        var recovered = IsRecovery(clause, out _) || IsRecovery(clause.Left, out _);
        if (recovered)
        {
            this.Record(clause, BindingRequirement.InvalidConstraint, this.FailedInput(clause.Left) is { } head ? [head] : []); // The head failed (SPEC F.6.2): the specification is judged no further.
        }
        else if (clause.FormationType is not null)
        {
            this.Record(clause, BindingRequirement.InvalidConstraint, []); // SPEC 8.5: a specification fixes its Type; only a requirement may end with a formation Type.
            return null;
        }
        else if (AssociatedHead(clause) is OriginApplicationKoto { OriginEntries.Items: var entries })
        {
            this.JudgeUses(clause, entries);
        }

        var pending = false;
        var projection = recovered ? null : this.BindAssociatedName(clause, scope, owner, out pending);
        if (pending || projection is not { Symbol: { } associated })
        {
            // SPEC 23.1.2 (R7-N6, G726): a failed head, or a selector pending or naming nothing, leaves the specified Type a part: it binds
            // against no subject and keeps its own records, as under a pending subject (BindConstraint); only a pending selector is the
            // clause's open verdict.
            var open = this.BindRequirement(clause.Right, BoundType.Unit, false, this.NodeScope(clause, scope));
            return !pending ? null : open.Kind == ConstraintKind.Error ? open : this.InternConstraint(new(ConstraintKind.Unresolved));
        }

        var parameters = this.AssociatedParameters(associated.Declaration);
        var requirement = this.BindRequirement(clause.Right, projection, false, this.NodeScope(clause, scope));
        if (this.RestsOnRequirement(clause, requirement))
        {
            return null;
        }

        if (parameters.Length != 0 && this.HasUnsupportedAssociatedIdentity(requirement))
        {
            this.RecordPending(clause, BindingRequirement.Unsupported, []);
            return null;
        }

        return parameters.Length == 0 ? requirement : this.ConstraintAt(requirement, clause, parameters);
    }

    // SPEC 8.5.1 (Qualification), 8.5.3, 8.5.4: the associated Type that a specification's AssociatedTypeName names, as the projection of
    // its owner's Self, for every owner kind (BindAssociatedSpecification: a struct's, an enum's, a conditional block's, a Contract's). A
    // selector (`C.X`, `(C).X`, `::C.X`) is looked up once in its own row (UseRow) and names, with its Type arguments (QualifierReference
    // on the reference WrittenReference reads), a direct or inherited conformance or an ancestor of one, judged on the selector
    // itself (NamedAncestor); the Name is found among that Contract's associated Types, an unqualified Name among all available ones;
    // the Origin parameters repeat the count. Null after the clause's failure, or with pending set and the clause unfailed when its
    // selector formed no reference for a missing name (PendingReference). A bound reference selecting a conformance of several members
    // (SPEC 8.6.1, 8.9.2) is named by its representative, whose binding is the set's (PrepareAssociatedBindings).
    private BoundType? BindAssociatedName(IsKoto clause, BindingScope scope, BindingSymbol owner, out bool pending)
    {
        pending = false;
        var self = this.DeclarationSelf(owner);
        var head = AssociatedHead(clause);
        var applied = head as OriginApplicationKoto;
        head = applied is null ? head : UnwrapTransparentType(applied.Type);
        var name = head;
        BindingSymbol? qualifier = null;
        if (head is MemberAccessKoto member)
        {
            name = member.Right;
            var selection = this.TypeName(member.Left, scope);
            Koto? written = null;
            if (selection is not { IsContract: true } || (written = WrittenReference(member.Left)) is null ||
                this.QualifierReference(written, selection, scope) is not { } bound)
            {
                pending = this.PendingReference(member.Left, selection, scope);
                if (pending)
                {
                    return null;
                }

                return this.Record(clause, BindingRequirement.InvalidAssociatedType, this.FailedInput(written) is { } input ? [input] : []); // SPEC 23.1.2
            }

            qualifier = owner.Declaration is ContractKoto ? this.NamedAncestor(owner.Contract!, bound, scope, clause, out _) : bound;
            if (qualifier is null)
            {
                return this.Record(clause, BindingRequirement.InvalidAssociatedType, []);
            }

            CompleteQualifier(member.Left, selection, qualifier);
        }

        AssociatedSearch search = default;
        BindingSymbol? associated = null;
        BindingSymbol? contract = null;
        var spelling = TypeSpelling(name!);
        if (spelling is not null && owner.Declaration is ContractKoto)
        {
            associated = this.FindAssociated(self, scope, spelling, qualifier, clause, out search);
            contract = search.Reference ?? qualifier;
        }
        else if (spelling is not null)
        {
            // SPEC 8.5.1 Qualification (O-639 (e) A1b): a struct's or an enum's clause groups every candidate of its name by the reference
            // relation (QualifiedSet over its search's range), never by a use's selection (FindAssociated, SelectConformance). A
            // qualifier names a direct or inherited conformance or an ancestor of one (8.6.2), so a qualified clause's candidates are those of the Type's
            // conformances of the qualifier's declaration (ConformancesTo); an unqualified clause's, those of every Contract the Type has.
            // They are the tables' keys, in their Contract's terms, which the paths they specify are read by (DECISIONS R4-M253). A miss (no
            // candidate) is the shared one below.
            var start = this.associatedCandidates.Count;
            if (qualifier is null)
            {
                search = search with { Classes = this.AddSuppliedAssociated(self, scope, spelling, start, out _) };
                for (var i = 0; this.ConformancesOf(owner) is { } conformances && i < conformances.Count; i++)
                {
                    AddKeys(conformances[i]);
                }
            }
            else
            {
                foreach (var identity in new ConformancesTo(this, self, qualifier.Declaration))
                {
                    AddKeys(identity);
                }
            }

            void AddKeys(BoundConformance identity)
            {
                foreach (var key in identity.Contract.Contract!.AssociatedStorage)
                {
                    if (key.Symbol.Name == spelling)
                    {
                        this.AddAssociated(key, start);
                    }
                }
            }

            if (this.associatedCandidates.Count != start)
            {
                var named = this.QualifiedSet(owner, clause, scope, qualifier, start);
                this.associatedCandidates.RemoveRange(start, this.associatedCandidates.Count - start);
                if (named is not { } representative)
                {
                    return null; // its record (or the limit's refusal) is at the clause
                }

                (associated, contract) = (representative.Symbol, representative.Contract);
            }
        }

        if (associated is null)
        {
            // SPEC 23.1.2: FindAssociated may have recorded the Name's ambiguity at this clause first (SPEC 8.5.2) and found nothing, which
            // this verdict reads (probe q1). A miss over cut rows is the limit's (SPEC 8.3.3).
            return this.ReadIdentityLimit(clause, scope, search.MissRead) ? null : this.RecordFirst(clause, BindingRequirement.InvalidAssociatedType);
        }

        var parameters = this.AssociatedParameters(associated.Declaration);
        if (parameters.Length != (applied?.OriginEntries.Items.Length ?? 0))
        {
            return this.Record(clause, BindingRequirement.InvalidAssociatedType, []);
        }

        // SPEC 8.5.1, 8.5.5, 8.6.1: the projection carries the named group's representative's reference (`Iter<S.(HasItem).Item>` for a
        // written `Iter<i32>` under `S.(HasItem).Item is i32`), the requirement its paths have; a held clause's, its qualifier or its first
        // candidate's.
        var projection = this.types.Intern(BoundTypeKind.AssociatedProjection, associated, SemanticsKind.Owner, [self, contract!.Type!], originArguments: parameters);
        HirTables.WriteSymbol(clause, associated);
        HirTables.WriteSymbol(clause.Left, associated);
        HirTables.WriteSymbol(name!, associated);
        Complete(name!, projection);
        Complete(clause.Left, projection);
        if (head is MemberAccessKoto qualified && !ReferenceEquals(qualified, clause.Left))
        {
            HirTables.WriteSymbol(qualified, associated);
            Complete(qualified, projection); // A qualifier with Type arguments or Origin parameters keeps the head inside a wrapper.
        }

        if (applied is not null)
        {
            HirTables.WriteSymbol(applied, associated);
            Complete(applied.Type, projection);
            Complete(applied, projection);
        }

        return projection;
    }

    // SPEC 8.5.1 Qualification, 8.6.1 (11), 8.3.3 Finality (O-639 (e) A1b; DECISIONS R7-M271): the candidate a struct's or an enum's
    // specification clause names, its group's representative (the first by search order: the Type's conformances in registration order),
    // among its search's candidates [start, end) of associatedCandidates: with a qualifier, the candidates of the qualifier's declaration
    // One with it; without, the candidates, which must form one group of One. Decided at the clause where each pair's relation is final
    // where it stands (Grouping's reads: ReferencesRelate's `pending` false, by their forms or a Type-head table that read no value not yet
    // published; every binding is unpublished here). Otherwise the clause is held (HeldClause, read in completion by ResolveAssociated's
    // held arm; a conditional block's is the located Unsupported_Kd, SPEC 8.8.1) and its projection carries its qualifier or its first
    // candidate's reference. Records at a decided clause: InvalidAssociatedType where nothing is named (a miss over cut rows is the
    // limit's); Ambiguous where the candidates are not one group; the limit's refusal where only a Limited reading leaves them apart. Null
    // after a record.
    private BoundRequirement? QualifiedSet(BindingSymbol owner, IsKoto clause, BindingScope scope, BindingSymbol? qualifier, int start)
    {
        var (end, first) = (this.associatedCandidates.Count, -1);
        var named = qualifier is null ? null : this.ReferenceOf(qualifier, owner);
        for (var i = start; i < end && first < 0; i++)
        {
            first = named is null || ReferenceEquals(this.ReferenceOf(this.associatedCandidates[i].Contract, owner).Symbol, named.Symbol) ? i : -1;
        }

        if (first < 0)
        {
            this.Record(clause, BindingRequirement.InvalidAssociatedType, []); // SPEC 8.5.1: the qualifier names no conformance the search found
            return null;
        }

        var answer = this.Grouping(owner, named, this.associatedCandidates, start, end, clause, scope, null, out var pending);
        if (!pending)
        {
            return answer;
        }

        if (scope.ConformancePath is not null)
        {
            // SPEC 8.8.1 (AGENTS Diagnostics): a held clause of a conditional block is the located Unsupported_Kd: 8.8.1's test reads the
            // identity a clause names at bind time, and a held clause's is known only after completion. PLAN open issue (A1b's D row): held
            // block clauses, removed by 8.8.1's test over the named candidates at the held clause's judgment.
            this.Record(clause, BindingRequirement.Unsupported, []);
            return null;
        }

        this.TakeHeldClause(owner, clause, named, start, end);
        return qualifier is null ? this.associatedCandidates[first] : new(this.associatedCandidates[first].Symbol, qualifier);
    }

    // SPEC 8.5.1 Qualification, 8.3.3 Limits (O-639 (e) A1b; DECISIONS R7-M271): the one grouping rule of a specification clause of `type`
    // over its candidates [start, end) of `candidates` (those of the qualifier's declaration, if qualified), each relation read directly
    // (`pending` where a read is not final: Grouping then answers null and records nothing (QualifiedSet holds the clause; after
    // completion, JudgeHeldClauses, it is a broken contract)): with a qualifier, the first candidate One with it; without, the first
    // candidate, where every candidate is One with it. Otherwise it records at `clause` and answers null: the limit's refusal where only a
    // Limited reading leaves the set open (a qualified clause: any candidate's; an unqualified one: no pair left apart or meeting without
    // the limit); where the candidates are not one group, the associated Type ambiguity's one record (RecordAssociatedAmbiguity, as a
    // use's: the first candidate, the first not One with it, and the count of those not One plus one); InvalidAssociatedType where a
    // qualifier names none (a candidate that may meet it is not named: 8.9.1 and 8.9.2 judge that pair); the located Unsupported_Kd where
    // `held` is the first holder of a candidate Apart from its qualifier that no held clause names (PLAN open issue: clause-sourced batch
    // holes).
    private BoundRequirement? Grouping(BindingSymbol type, BoundType? qualifier, List<BoundRequirement> candidates, int start, int end, IsKoto clause, BindingScope scope, HeldClause? held, out bool pending)
    {
        pending = false;
        BoundRequirement? named = null;
        var anchor = qualifier;
        IdentityClasses? limit = null;
        var (apart, meets, unsupported, other, count) = (false, false, false, -1, 1);
        for (var i = start; i < end; i++)
        {
            var (candidate, reference) = (candidates[i], this.ReferenceOf(candidates[i].Contract, type, scope)); // As the clause reads its qualifier.
            if (qualifier is not null && !ReferenceEquals(reference.Symbol, qualifier.Symbol))
            {
                continue;
            }

            anchor ??= reference;
            var relation = this.ReferencesRelate(type, anchor, reference, out pending, out var read);
            if (pending)
            {
                return null; // no record before the last read (QualifiedSet holds the clause)
            }

            if (relation == ReferenceRelation.One)
            {
                named ??= candidate;
                continue;
            }

            (other, count) = (other < 0 ? i : other, count + 1);
            limit = read is { Limited: true } ? limit ?? read : limit;
            (apart, meets) = read is { Limited: true } ? (apart, meets) : (apart || relation == ReferenceRelation.Apart, meets || relation == ReferenceRelation.MayMeet);
            unsupported |= qualifier is not null && held is not null && relation == ReferenceRelation.Apart && ReferenceEquals(this.HeldClauseNaming(type, candidate), held) &&
                !this.HeldNamed(type, candidate);
        }

        if (qualifier is null && !apart && !meets && limit is null)
        {
            return named; // one group
        }

        if (limit is not null && (qualifier is not null || (!apart && !meets)) && this.ReadIdentityLimit(clause, scope, limit))
        {
            return null;
        }

        if (qualifier is not null && named is not null && !unsupported)
        {
            return named;
        }

        if (qualifier is null)
        {
            this.RecordAssociatedAmbiguity(clause, candidates[start], candidates[other], count); // SPEC 8.5.1, 8.5.2: FindAssociated's record
            return null;
        }

        this.Record(clause, named is null ? BindingRequirement.InvalidAssociatedType : BindingRequirement.Unsupported, []);
        return null;
    }

    // QualifiedSet's held clause (O-639 (e) A1b): the owner's next pooled HeldClause, filled in place: the clause, its qualifier, its
    // candidates (of the qualifier's declaration, if qualified) and its references (the qualifier first, then the candidates' references,
    // distinct).
    private void TakeHeldClause(BindingSymbol owner, IsKoto clause, BoundType? qualifier, int start, int end)
    {
        var holder = this.scopes[owner.Declaration];
        if (holder.HeldClauseCount == (holder.HeldClauses ??= new()).Count)
        {
            holder.HeldClauses.Add(new());
        }

        var held = holder.HeldClauses[holder.HeldClauseCount++];
        (held.Clause, held.Qualifier) = (clause, qualifier);
        held.Candidates.Clear();
        held.References.Clear();
        if (qualifier is not null)
        {
            held.References.Add(qualifier);
        }

        for (var i = start; i < end; i++)
        {
            var (candidate, reference) = (this.associatedCandidates[i], this.ReferenceOf(this.associatedCandidates[i].Contract, owner));
            if (qualifier is null || ReferenceEquals(reference.Symbol, qualifier.Symbol))
            {
                held.Candidates.Add(candidate);
                if (!held.References.Contains(reference))
                {
                    held.References.Add(reference);
                }
            }
        }
    }

    // SPEC 8.5.1 Qualification, 8.3.3 Finality (O-639 (e) A1b; DECISIONS R7-M271): `type`'s live held clause `clause`, or none
    // (BindingScope.HeldClauses on the Type's declaration scope, its first HeldClauseCount).
    private HeldClause? HeldClauseOf(BindingSymbol type, IsKoto clause)
    {
        var scope = this.scopes[type.Declaration];
        for (var c = 0; c < scope.HeldClauseCount; c++)
        {
            if (ReferenceEquals(scope.HeldClauses![c].Clause, clause))
            {
                return scope.HeldClauses[c];
            }
        }

        return null;
    }

    // SPEC 8.5.1, 8.3.3 Finality (O-639 (e) A1b; DECISIONS R7-M271): some held clause holds `identity` of `type`: the first of HoldingClauses
    // (the live held clauses with an identity atom whose candidates hold it, the one filter) (the binding's rest site, SpecificationPart, and
    // the clause that writes the located Unsupported_Kd, JudgeHeldClauses); which clause names the binding is ResolveAssociated's held arm. A
    // Type without held clauses reads none at once.
    private HeldClause? HeldClauseNaming(BindingSymbol type, BoundRequirement identity)
    {
        var at = 0;
        return this.HoldingClauses(type, identity, ref at);
    }

    // SPEC 8.5.1 Qualification, 8.3.3 Finality (O-639 (e) Reach r2.0; DECISIONS R7-M271): the live held clauses of `type` holding the binding
    // `key` (an identity atom, `key` among its candidates), one per call from position `at` in clause order, `at` past it; null after the
    // last. The one list of the clauses a held binding reads: ResolveAssociated's held arm judges them in this order, and Discovery's held
    // binding reads their nodes (DiscoverEntryReads).
    private HeldClause? HoldingClauses(BindingSymbol type, BoundRequirement key, ref int at)
    {
        var scope = this.scopes[type.Declaration];
        while (at < scope.HeldClauseCount)
        {
            if (scope.HeldClauses![at++] is { Atom: not null } held && held.Candidates.Contains(key))
            {
                return held;
            }
        }

        return null;
    }

    // SPEC 8.5.1, 8.5.5 (O-639 (e) Reach r2.1; DECISIONS R7-M271): what a direct path's binding of `associated` rests on (`root` the path's
    // root, `binding` its binding there): the choice among ResolveAssociated's arms for a direct path's binding, after its refusal, inherited
    // and no-binding returns (HeadBinding's written arm is WrittenBinding, whose own test, `Candidates.Count > 0` on a path that stores as
    // written, is the Written basis), and what Discovery's agreement entries read (DiscoverEntryReads): Written, its candidates; Held, the
    // held clauses holding it (HoldingClauses); Inferred, its Type's inferring definition (`batch`, null for every other basis), for every
    // other binding with no candidates, an inference hole or not (a specification that did not bind, an Origin family left unbound: the
    // batch reads no value for it); None, no binding, or none of these. Not an inherited path's: its sources' (InheritedBindingSource).
    private BindingBasis BindingBasisOf(BoundConformancePath root, AssociatedBinding? binding, BoundRequirement associated, out AssociatedInference? batch)
    {
        batch = null;
        if (binding is null)
        {
            return BindingBasis.None;
        }

        if (binding.Candidates.Count > 0)
        {
            return BindingBasis.Written;
        }

        if (this.HeldClauseNaming(root.Type, associated) is not null)
        {
            return BindingBasis.Held;
        }

        batch = this.InferringDefinition(root.Type);
        return batch is null ? BindingBasis.None : BindingBasis.Inferred;
    }

    // SPEC 8.5.1 Qualification, 8.6.1 (11) (O-639 (e) A1b; DECISIONS R7-M271): whether `held`'s grouping names `candidate`, each pair read
    // through HeldReference (`waiting` where a read is held and Unknown): with a qualifier, `candidate`'s reference One with it (one read);
    // without, every reference of the clause One with the first (One is an equivalence in the Type head: r - 1 reads decide "every two One").
    // SPEC 8.5.5, 8.3.3 Finality: a read Proven or Refuted under the open hold holds with its held values pending, so it is the
    // pair's answer at ∅ too (a held value is MayUnify's variable there, and ∅ only adds its Type); only an Unknown one waits. Outside a
    // request a held read is Unknown, so there `waiting` is the read's `held`.
    private bool GroupNames(HeldClause held, BindingSymbol type, BoundRequirement candidate, out bool waiting)
    {
        if (held.Qualifier is { } qualifier)
        {
            var proof = this.HeldReference(type, qualifier, this.ReferenceOf(candidate.Contract, type), out waiting);
            waiting &= proof == ConstraintProof.Unknown;
            return proof == ConstraintProof.Proven;
        }

        (var names, waiting) = (true, false);
        for (var i = 1; i < held.References.Count; i++)
        {
            var proof = this.HeldReference(type, held.References[0], held.References[i], out var wait);
            names &= proof == ConstraintProof.Proven;
            waiting |= wait && proof == ConstraintProof.Unknown;
        }

        return names;
    }

    // SPEC 8.5.1, 8.3.3 Finality (O-639 (e) A1b): whether `held`'s grouping names an associated Type of `conformance` (GroupNames): a held
    // clause is the specification, and the obligation, of the bindings its grouping names, never of its bind-time projection's identity
    // alone. `waiting` where it names none and a read it needs waits (GroupNames: held and Unknown; never a "not named"). Reader:
    // Specified (ContractMatching), for which CheckConformance is Unknown while it waits.
    private bool HeldNames(HeldClause held, BoundConformancePath conformance, out bool waiting)
    {
        waiting = false;
        foreach (var candidate in held.Candidates)
        {
            if (this.IsPathAssociated(conformance, candidate))
            {
                if (this.GroupNames(held, conformance.Type, candidate, out var wait))
                {
                    return true;
                }

                waiting |= wait;
            }
        }

        return false;
    }

    // SPEC 8.3.3 Limits, 23.1.1-23.1.2 (O-639 (e) A1b; as HoldsInferenceLimit and RecordAgreementLimit): at the held clause's judgment's
    // single exit, its pairs' entries read past the limit: the clause holds its component's one held-fact limit record where a limited
    // pair's LimitUse is the clause itself (DecideHeldAtLimit's least entry is one of its pairs), written there once; otherwise it rests on
    // the record its limited pair names (another clause's or an agreement's use), so the bindings it would name (ResolveAssociated's Failed
    // arm, resting on it through SpecificationPart) are derived from that record. Answers whether one of its pairs read past the limit.
    private bool RecordClauseLimit(BindingSymbol owner, HeldClause held)
    {
        if (!this.associatedInferenceReady || held.Atom is null)
        {
            return false;
        }

        Koto? rest = null;
        for (var i = 0; i < held.References.Count; i++)
        {
            for (var j = 0; j < i; j++)
            {
                if (this.HeldEntryOf(HeldFactKey.Reference(owner, held.References[i], held.References[j])) is { LimitUse: { } use })
                {
                    if (ReferenceEquals(use, held.Clause))
                    {
                        this.RecordNumbered(use, BindingRequirement.AnalysisLimit, [new(ProblemFactKind.Reason, this.FactSite(use), (long)AnalysisBound.InferenceStates)]);
                        return true;
                    }

                    rest ??= use;
                }
            }
        }

        if (rest is not null)
        {
            this.Rest(held.Clause, RestRole.Part, rest);
        }

        return rest is not null;
    }

    // SPEC 8.5.1 Qualification after completion (O-639 (e) A1b; DECISIONS R7-M271): each held clause's records at hold ∅ (every value
    // published), by the clause's one grouping rule (Grouping), unless one of its pairs read past the limit, where it records or rests
    // there only (RecordClauseLimit). Once per pass, after VerifyCollisions (Binding.Bind).
    private void JudgeHeldClauses()
    {
        foreach (var identities in this.impls.InPass.ByType)
        {
            var type = identities[0].Type;
            var scope = this.scopes[type.Declaration];
            for (var c = 0; c < scope.HeldClauseCount; c++)
            {
                var held = scope.HeldClauses![c];
                if (!this.RecordClauseLimit(type, held))
                {
                    this.Grouping(type, held.Qualifier, held.Candidates, 0, held.Candidates.Count, held.Clause, scope, held, out var pending);
                    if (pending)
                    {
                        throw new InvalidOperationException("A specification clause's grouping read a value not yet final (InternalInvariant; O-639 (e) A1b).");
                    }
                }
            }
        }
    }

    // Whether some held clause of `type` with an identity atom names `candidate` (GroupNames at ∅): JudgeHeldClauses' "no held clause names it".
    private bool HeldNamed(BindingSymbol type, BoundRequirement candidate)
    {
        var scope = this.scopes[type.Declaration];
        for (var c = 0; c < scope.HeldClauseCount; c++)
        {
            if (scope.HeldClauses![c] is { Atom: not null } held && held.Candidates.Contains(candidate) && this.GroupNames(held, type, candidate, out _))
            {
                return true;
            }
        }

        return false;
    }

    private void PrepareAssociatedBindings()
    {
        for (var i = 0; i < this.impls.InPass.Paths.Count; i++)
        {
            var path = this.impls.InPass.Paths[i];
            if (!ReferenceEquals(path.RootPath, path) || path.InheritedFrom is not null)
            {
                continue;
            }

            var shape = path.RootContract.Contract!;
            // Ancestor paths inherit the root declaration's associated identities, not a
            // separately declared ancestor's conditions or specifications.
            for (var j = 0; j < shape.AssociatedTypes.Count; j++)
            {
                var associated = shape.AssociatedTypes[j];
                if (this.AssociatedBindingOf(path, associated) is not { } binding)
                {
                    (path.AssociatedBindings ??= new()).Add((associated, binding = new()));
                }

                this.JoinMembers(path, associated, binding);
            }

            CollectShape(shape, path);
            if (path.Declaration.Parent is SyntaxFormKoto syntax && TryConditionalBlock(syntax, out var block))
            {
                for (var j = 0; j < block.Items.Count; j++)
                {
                    if (block.Items[j] is not IsKoto { IsAssociatedConstraint: true } clause || HirTables.Constraint(clause) is not { } constraint)
                    {
                        continue;
                    }

                    if (this.AssociatedIdentity(HirTables.TypeOf(clause.Left)) is { } identity && !this.IsPathAssociated(path, identity))
                    {
                        this.Record(clause, BindingRequirement.InvalidAssociatedType, []); // SPEC 8.8.1: a block specifies its conformance's associated Types.
                    }

                    Collect(constraint, path);
                }
            }

            for (var j = 0; j < shape.Ancestors.Count; j++)
            {
                CollectShape(shape.Ancestors[j].Contract!, path);
            }

            var container = (DeclarationContainerKoto)path.Type.Declaration;
            for (var j = 0; j < container.Members.Count; j++)
            {
                // A held clause is no candidate: its bindings are ResolveAssociated's held arm (O-639 (e) A1b).
                if (container.Members[j] is IsKoto { IsAssociatedConstraint: true } clause && HirTables.Constraint(clause) is { } constraint &&
                    this.HeldClauseOf(path.Type, clause) is null)
                {
                    Collect(constraint, path);
                }
            }
        }

        for (var i = 0; i < this.impls.InPass.Paths.Count; i++)
        {
            var path = this.impls.InPass.Paths[i];
            var shape = path.Contract.Contract!;
            for (var j = 0; j < shape.AssociatedTypes.Count; j++)
            {
                var associated = shape.AssociatedTypes[j];
                // The conformance is the site of a Type its associated binding would form past the height limit (Binding.TypeHeight.cs), the
                // stored written Type's included (O-639 (e) U3).
                var frame = this.BeginSite(path.Declaration);
                if (this.ResolveAssociated(path, associated).Type is { } result && !this.PendingAssociatedType(result) &&
                    this.StoredBinding(path, associated, result) is { } stored)
                {
                    path.AssociatedStorage[associated] = stored;
                }

                this.EndSite(frame);
            }
        }

        void CollectShape(BoundContract shape, BoundConformancePath path)
        {
            // The conformance is the site here too (IMPL 21.3.2): a clause's Type under its Contract's reference can pass the height limit.
            var site = this.OpenQuerySite(path.Declaration);
            for (var i = 0; i < shape.ClauseStorage.Count; i++)
            {
                if (HirTables.Constraint(shape.ClauseStorage[i]) is { } constraint)
                {
                    Collect(constraint, path, shape.Symbol);
                }
            }

            this.CloseQuerySite(site);
        }

        void Collect(BoundConstraint constraint, BoundConformancePath path, BindingSymbol? context = null)
        {
            if (constraint.Kind == ConstraintKind.And)
            {
                Collect(constraint.Left!, path, context);
                Collect(constraint.Right!, path, context);
            }
            else if (constraint is { Kind: ConstraintKind.TypeIdentity, RequiredType: { } required } &&
                this.AssociatedIdentity(constraint.Subject, context) is { } identity && this.AssociatedBindingOf(path, identity) is { } binding)
            {
                required = context is null ? required : this.SubstituteContractReference(required, context, out _);
                if (context is null)
                {
                    binding.Specification ??= required; // a specification; an identity Constraint of the Contract or an ancestor (context) is not one
                }

                if (!binding.Candidates.Contains(required))
                {
                    binding.Candidates.Add(required);
                }
            }
        }
    }

    // A conformance path's binding of `associated`, the outcome's Type (its route names the Subject, Path and Identity), or none: Pending
    // while its evidence is incomplete (AssociatedEvidencePending, or the binding revisited while it is being resolved), else none, final
    // (DECISIONS BU-50): nothing specifies the binding, Binding rejected it (state 3), or an inherited path's base gives none, its base
    // clause substitutes none or its sources disagree. Undecided (R7-C2e2 e2-5b, design R3.3.5, CC-63; SPEC 8.5.5): no Type because the
    // binding itself is not decided yet, each arm's own fact, never the pass-wide flag or a hold: an inference hole before the pass's
    // inference is ready or whose batch is not published, a revisit, or an inferred binding's evidence with no image yet. Failed
    // (DECISIONS R7-M233): no Type for good, the owner's fact: its conformance refused, its formation failed (state 3), its published inference
    // names none (a conflict, an inline cycle, no evidence), or nothing specifies or infers it (a specification that did not bind); an
    // inherited path's is its source's.
    private ProjectionOutcome ResolveAssociated(BoundConformancePath path, BoundRequirement associated)
    {
        var pending = this.AssociatedEvidencePending;
        if (this.RefusedConformance(path))
        {
            return Answer(null, false, false) with { Failed = true };
        }

        if (path.InheritedFrom is not null)
        {
            var inherited = this.InheritedBindingSource(path, associated, out var refusal);
            return refusal ?? Answer(inherited?.Type, pending, false);
        }

        // Refinement paths have exactly the root declaration's D + P environment.
        // Share immutable normalized Types and candidate storage within that root only.
        path = path.RootPath;
        if (this.AssociatedBindingOf(path, associated) is not { } binding)
        {
            return Answer(null, pending, false);
        }

        if (binding.InlineCycle)
        {
            return Answer(null, pending, false) with { Failed = true }; // SPEC 6.2, DECISIONS BU-128: it names no Type, written or inferred
        }

        // Its arm is the binding's basis (BindingBasisOf), the one choice Discovery's agreement entries read.
        var basis = this.BindingBasisOf(path, binding, associated, out var inferring);

        // SPEC 8.5.1 Qualification, 8.3.3 Finality (O-639 (e) A1b; DECISIONS R7-M271): a binding held clauses may name is theirs: each held
        // clause of the Type holding it is read in order (GroupNames, through HeldReference); Undecided while an earlier holding clause waits
        // with another atom (before readiness included); the identity atom as written (WrittenBinding's form) of the first clause whose
        // grouping names it, past earlier waiting clauses only where each would give its atom; a later naming clause's atom is that
        // clause's obligation (ContractMatching's grouping test, HeldNames); Failed where none names it (the binding rests on the first
        // holding clause, SpecificationPart, whose judgment records there). The answer is the written form, as storage needs it; a decided
        // clause's answer is the normalized one. Inside its entries' request the grouping is read under the open hold (HeldFact's state), as
        // a binding of the component is (R7-C4; SPEC 8.5.5, held pending): a clause names where Proven there and waits only
        // where a read is Unknown there; a Proven or Refuted read is so at ∅ too (GroupNames), so a Refuted earlier clause lets a later one
        // name, and where none names and none waits the answer is Failed, as at ∅, Provisional as every answer there (`pending &&
        // InferenceRequestOpen`: in a run); before readiness and outside a request Failed rests on final reads alone.
        if (basis == BindingBasis.Held)
        {
            // SPEC 8.5.1, 8.5.5: `waited` is the one atom every earlier waiting or naming clause would give.
            var (waiting, waited) = (false, (BoundType?)null);
            for (var at = 0; this.HoldingClauses(path.Type, associated, ref at) is { } held;)
            {
                var names = this.GroupNames(held, path.Type, associated, out var wait);
                if (names && (!waiting || ReferenceEquals(waited, held.Atom)))
                {
                    return Answer(this.ContractType(held.Atom!, path.Scope, this.ConformanceSelf(path), normalize: false), pending, false);
                }

                waited = !wait && !names ? waited : waiting && !ReferenceEquals(waited, held.Atom) ? null : held.Atom;
                waiting |= wait;
            }

            return waiting ? Answer(null, pending, true) : Answer(null, pending && this.InferenceRequestOpen, false) with { Failed = true };
        }

        if (basis is BindingBasis.Inferred or BindingBasis.None)
        {
            // Inferred: the Type's inferring definition, read for every binding of this basis, an inference hole or not.
            if (this.associatedInferenceReady && inferring is { } batch)
            {
                this.ValidateInferenceRead(batch, this.inferenceRequest >= 0 && this.inferenceBindingIndex.TryGetValue(binding, out var readEntry) ? readEntry : -1);

                // SPEC 8.5.5, 8.6.3 (PLAN G1001): a formation reads an inferred binding as its normal form, a requirement's evidence as its
                // sources wrote it (InferredEvidence). SPEC 6.2, DECISIONS BU-128: one on an inline cycle names no Type to either reader.
                if (this.inferenceRequest >= 0 && batch.Component == this.inferenceRequest && this.inferenceBindingIndex.TryGetValue(binding, out var heldIndex))
                {
                    // R7-C4 (SPEC 8.5.5, 8.3.3): a binding of the component under request is its answer under the reading run's hold, a
                    // Type only when determined there; inside a run every answer is Provisional (AssociatedEvidencePending). Undecided
                    // never reads the hold here (CC-57 item 3, CC-64); the route reads the projection's resting (O-639 (e) A4).
                    return Answer(this.HeldValue(binding, this.inferenceOpen.Hold) is { State: HeldState.Type } held ? held.Type : null, pending, false);
                }

                // An inference hole whose batch is not published yet is undecided, as one whose evidence waits still is (SettleUndecided decides it); one at a
                // limit, with a conflict, on an inline cycle or with no inferred Type is Failed.
                if (!batch.Published || binding.InferenceConflict || binding.Inferred is null)
                {
                    var decided = batch.Published && (binding.AtLimit || binding.InferenceConflict || binding is { Undecided.Count: 0, MissingReads.Count: 0 });
                    return Answer(null, pending, !decided) with { Failed = decided };
                }

                if (this.FormationRead)
                {
                    return Answer(binding.Inferred, pending, false);
                }

                // R7-C2e2 e2-5b 3b3a-2 (CC-77 P1, CC-78; PLAN G1497): the answer is kept, where no cycle of the guard runs through it (EndReach), for every evidence where its computation raised neither
                // counter, for this evidence's query where it raised only evidenceReads, else not at all, and only within the capability epoch it
                // was formed in (SourceStates: no answer computed from a Pending read outlives its round). A computation that raised no
                // unkeyedReads made no hit on an open obligation, so the kept answer depends on none and EndAnswer misses nothing: by induction on
                // formation time, each cached entry it read (contractParts', this value, IsVerified, a binding's Result) was formed earlier and
                // itself made no hit. The arm runs inside an evidence only (heldObligations > 0), so evidenceQuery is nonzero here.
                if (binding.Evidence is { } kept && kept.Epoch == this.capabilityEpoch && (kept.Evidence == 0 || kept.Evidence == this.evidenceQuery))
                {
                    if (kept.Evidence != 0)
                    {
                        this.evidenceReads++; // A value kept for one evidence is that evidence's read.
                    }

                    return Answer(kept.Image, kept.Image is null, kept.Image is null); // The computed answer's outcome (no image: undecided).
                }

                var (unkeyed, scoped, reach) = (this.unkeyedReads, this.evidenceReads, this.BeginReach());
                var evidence = this.InferredEvidence(binding, batch, out var noImage);
                if (this.EndReach(reach) && unkeyed == this.unkeyedReads)
                {
                    // Kept for other scopes and views, so published with no rested projection (TyCtxt.Unrested; the owner's O-690 (a)).
                    binding.Evidence = (evidence is null ? null : this.types.Unrested(evidence), scoped == this.evidenceReads ? 0 : this.evidenceQuery, this.capabilityEpoch);
                }

                return Answer(evidence, noImage, noImage);
            }

            // Pending declaration evidence is not a cached negative result (`pending`). Before the pass's inference is ready no batch is
            // read, so a hole (InferenceHole, the binding's own fact) is undecided (CC-64). Once it is ready a definition with a hole has a
            // batch, so nothing specifies this binding and nothing infers it: Failed here, not when its conformance is refused for it.
            return Answer(null, pending, !this.associatedInferenceReady && this.InferenceHole(path, associated)) with { Failed = this.associatedInferenceReady };
        }

        if (basis != BindingBasis.Written)
        {
            throw new InvalidOperationException("A binding basis of no listed kind (InternalInvariant; O-639 (e) Reach r2.1).");
        }

        var formed = binding.State == 0;
        var revisited = false;
        if (!formed)
        {
            binding.State = binding.State == 1 ? (byte)4 : binding.State; // Revisited while it is being resolved.
            revisited = binding.State == 4;
            pending |= revisited;
        }
        else
        {
            // SPEC 8.6.3: the binding is formed where written, so the cached image is a formation's, whatever the reader.
            var held = this.BeginFormation();
            try
            {
                this.FormBinding(path, binding);
            }
            finally
            {
                this.EndFormation(held);
            }
        }

        // SPEC 8.6.3, 8.3.3 Finality (R7-C2e2 e2-3b Revision 4): a requirement's evidence reads the binding as its first candidate formed in
        // that evidence, so each part rests on its own route there (HeldPending), through every associated Type it names.
        var read = binding.State != 2 ? null : this.FormationRead ? binding.Result : this.ContractType(binding.Candidates[0], path.Scope, this.ConformanceSelf(path));
        if (formed && this.inferenceRequest >= 0)
        {
            // R7-C4 design R4: a binding formed inside an inference request is that read's (it may read a held answer), never kept; the
            // reset loop after the requests forms it finally.
            binding.State = 0;
            binding.Result = null;
        }

        return Answer(read, pending, revisited) with { Failed = binding.State == 3 };

        static ProjectionOutcome Answer(BoundType? type, bool incomplete, bool undecided)
            => new(type, null, incomplete, null, default, Completion.Provisional) { Undecided = undecided };
    }

    // SPEC 8.6.2, 8.9.2 (DECISIONS R7-M232): the source path and original identity an inherited path's binding of `identity` comes from,
    // with that binding on the base clause's instance. Each source's identity the base clause substitutes to `identity` is read
    // (ResolveAssociated): agreeing sources give the first source (the Type as last read), no such identity gives none, and a source with
    // no Type, one the base clause substitutes none for, one that disagrees, or a binding made of itself (InheritsItself) gives none, its outcome with no Type in `refusal`. The one
    // owner of which source and which original identity: the path-level ResolveAssociated reads it, and so do WrittenBinding (the first
    // source's binding as stored, O-639 (e) A2) and the inline walk's heir node.
    private (BoundConformancePath Source, BoundRequirement Original, BoundType Type)? InheritedBindingSource(BoundConformancePath path, BoundRequirement identity, out ProjectionOutcome? refusal)
    {
        (BoundConformancePath Source, BoundRequirement Original, BoundType Type)? agreed = null;
        refusal = null;
        for (var s = 0; s < path.InheritedSourceCount; s++)
        {
            var source = path.InheritedSource(s);
            foreach (var original in source.Contract.Contract!.AssociatedStorage)
            {
                if (original.Symbol != identity.Symbol || this.SubstituteRequirementContract(original.Contract, path.InheritedBase!) != identity.Contract)
                {
                    continue;
                }

                var answer = this.ResolveAssociated(source, original);
                if (answer.Type is not { } inherited || this.StoredType(inherited, path.InheritedBase!) is not { } current ||
                    (agreed is { } first && !this.SameCompleteType(first.Type, current)))
                {
                    refusal = answer with { Type = null };
                    return null;
                }

                agreed = agreed is { } earlier ? earlier with { Type = current } : (source, original, current);
            }
        }

        if (agreed is { } binding && this.InheritsItself(path, identity, binding.Type))
        {
            refusal = new(null, null, false, null, default, Completion.Provisional) { Failed = true };
            return null;
        }

        return agreed;
    }

    // SPEC 9.5, 8.6.2, 8.3.3 Recursion (PLAN G4057): whether the binding `type` that `path` inherits for `identity` is made of itself, by the projections that the
    // base clause names or gives the base's binding. Judged as a written binding is formed (FormBinding), once per pass and once more when the inferred bindings are
    // ready: while it is held it is completed, as every stored part that names it is (CompleteProjections), and a binding read again meanwhile names no Type. A
    // cycle through a written binding ends at that one, whose specification has the record; one of inherited bindings alone has it at the base clause that
    // gives the binding first read.
    private bool InheritsItself(BoundConformancePath path, BoundRequirement identity, BoundType type)
    {
        if (!type.NamesAssociatedProjection)
        {
            return false;
        }

        var key = (path, identity);
        var ready = this.associatedInferenceReady;
        var judged = this.inheritedBindings.GetValueOrDefault(key);
        if (judged.State == DeclState.Running)
        {
            this.inheritedBindings[key] = judged = (DeclState.Error, ready);
            this.RecordFirst(path.Use, BindingRequirement.Cycle);
        }
        else if (judged.State == DeclState.NotStarted || (judged.State == DeclState.Done && judged.Ready != ready))
        {
            this.inheritedBindings[key] = (DeclState.Running, ready);
            _ = this.CompleteProjections(type, path.Type.Declaration);
            judged = this.inheritedBindings[key];
            if (judged.State == DeclState.Running)
            {
                this.inheritedBindings[key] = judged = (DeclState.Done, ready);
            }
        }

        return judged.State == DeclState.Error;
    }

    // The binding's formation from its candidates (ResolveAssociated): one Type, or none.
    private void FormBinding(BoundConformancePath path, AssociatedBinding binding)
    {
        binding.State = 1;
        var scope = path.Scope;
        var self = this.ConformanceSelf(path);
        BoundType? result = null;
        var valid = binding.Candidates.Count != 0;
        for (var i = 0; i < binding.Candidates.Count; i++)
        {
            var type = this.ContractType(binding.Candidates[i], scope, self);
            // R7-C2c2 c2-4b (design R4.12b, J2): the candidates' agreement is the identity proposition in the path's view (SPEC 8.2.3:
            // several bindings of one Type all hold), judged by the identity judge; the binding stores the candidate as written.
            valid &= result is null || this.IdentityProven(result, type, scope, out _);
            result = type;
        }

        // SPEC 8.3.3 Recursion (DECISIONS BU-50): a binding revisited while it is being resolved supplies no evidence to itself, so a
        // Type that stays pending through that revisit (`G<T> { Item is G<G<T>>.Item }`, `A.Item is A.Item`, a cycle through another
        // binding) names no Type: the binding gives none, and its declaration's records stay those its proof gives.
        valid &= binding.State != 4 || result is null || !this.PendingAssociatedType(result);
        binding.State = valid ? (byte)2 : (byte)3;
        binding.Result = valid ? result : null;
    }

    // SPEC 8.6.3 (PLAN G2863): the Type that the associated specification `clause` states by `written`: its conformance's binding as formed (FormBinding,
    // once per pass), read, not formed again. Null where the binding has another candidate or no Type, or where `written` is a part of its Type.
    private BoundType? SpecifiedForm(IsKoto clause, BoundType written)
    {
        var head = clause.Parent is CodeBlockKoto { Parent: SyntaxFormKoto block } ? block : clause.Parent!; // a `when` block's clause states the block's conformance
        var container = head is SyntaxFormKoto ? head.Parent! : head;
        if (this.AssociatedIdentity(HirTables.TypeOf(clause.Left)) is not { } identity || HirTables.Symbol(container) is not { } owner ||
            this.ConformancesOf(owner) is not { } identities)
        {
            return null;
        }

        foreach (var conformance in identities)
        {
            foreach (var path in this.impls.PathsOf(conformance))
            {
                if (path.InheritedFrom is null && ReferenceEquals(path.Declaration.Parent, head) && this.AssociatedBindingOf(path.RootPath, identity) is
                    { Candidates: [var candidate], Result: { } formed } && ReferenceEquals(candidate, written))
                {
                    return this.types.Unrested(formed);
                }
            }
        }

        return null;
    }

    // The first candidate of a conformance's binding of `associated` (the identity atom it is formed from), or null.
    // Not AssociatedBinding.Specification: possibly a Contract's identity Constraint, a conformance-scope read until PLAN G3325 (c).
    private BoundType? SpecifiedBinding(BoundConformancePath path, BoundRequirement associated)
        => this.AssociatedBindingOf(path.RootPath, associated) is { Candidates.Count: > 0 } binding ? binding.Candidates[0] : null;

    // SPEC 8.5.1, 8.5.5 (O-639 (e) U3; DECISIONS R7-M253): what a path stores for `associated` (AssociatedStorage) once `resolved`, its
    // binding read in the conformance scope (ResolveAssociated), is complete. A binding with candidates is stored as written, a Type of the
    // path's head scope: its specification, else its first candidate, an identity Constraint of the Contract or an ancestor, with the
    // Contract's Self and bound reference substituted and nothing normalized. An inferred binding (an inference hole, InferenceHole's
    // answer) is stored as its published value, the fixed head-scope representative (binding.Inferred; O-639 (e) AD); a binding held
    // clauses name, the held arm's atom as written, is stored as resolved. An inherited path's is WrittenBinding's alone, its source's
    // binding at the base clause's instance, and none where that has no Type: a refused instance is no ground, never the resolved Type
    // (O-639 (e) A2; DECISIONS R7-M253). Its callers hold the conformance's frame (a query site), the site of a
    // height refusal of the written image (Binding.TypeHeight.cs), and store only a Type. The agreement checks compare the stored Types in
    // the pair's joint head scope (AssociatedTypesAgree); the selection reads FormedBinding, and CheckConformance's access test reads the
    // binding in the conformance scope. Precondition (the inferred arm's `Inferred!`): the callers
    // store only a Type answer of ResolveAssociated (`resolved`), and an inference hole's binding is stored only after its component's
    // request (PrepareAssociatedInference; PrepareAssociatedBindings runs before readiness, where a hole answers none, and an inherited
    // path is no hole), where ResolveAssociated answers a Type for it only from its published arm, so an inference hole's binding has
    // Inferred here.
    private BoundType? StoredBinding(BoundConformancePath path, BoundRequirement associated, BoundType resolved)
    {
        var written = this.WrittenBinding(path, associated);
        if (written is not null || path.InheritedFrom is not null)
        {
            return written;
        }

        return this.InferenceHole(path, associated) ? this.AssociatedBindingOf(path.RootPath, associated)!.Inferred! : resolved;
    }

    // StoredBinding's written arm, the one inherited arm of its readers (StoredBinding, HeadBinding): a declared path's binding as written
    // where it has candidates, else null (an inferred binding, a binding held clauses name); an inherited path's, its source's binding
    // (HeadBinding; the source and original identity InheritedBindingSource's walk gives) at the base clause's instance (SPEC 8.6.2: the
    // base's binding), null where it gives none or the instance is refused (StoredType, at its caller's frame: a writer's for storage).
    // Discovery's agreement entries walk a declared path's (no binding read: it substitutes, never normalizes) and read an inherited path's
    // sources by name (BindingSources).
    private BoundType? WrittenBinding(BoundConformancePath path, BoundRequirement associated)
    {
        if (path.InheritedFrom is not null)
        {
            return this.InheritedBindingSource(path, associated, out _) is { } source && this.HeadBinding(source.Source, source.Original) is { } binding
                ? this.StoredType(binding, path.InheritedBase!)
                : null;
        }

        var root = path.RootPath;
        return this.AssociatedBindingOf(root, associated) is { Candidates.Count: > 0 } written
            ? this.ContractType(written.Specification ?? written.Candidates[0], root.Scope, this.ConformanceSelf(root), normalize: false)
            : null;
    }

    // SPEC 8.9.2 (14b), 8.2.3 Projections as revised (4), 8.3.3 Finality (O-639 (e) A1c, A2; DECISIONS R7-M271): `path`'s binding of
    // `associated` as a Type of its head scope in the open view: what StoredBinding stores, read now. Readers: the pair's joint head and its
    // agreement (JointHeadScope, AssociatedTypesAgree), and WrittenBinding for an heir's source. Its arms: the stored Type; else
    // WrittenBinding's, whose own test (`Candidates.Count > 0`) is a declared path's Written basis (BindingBasisOf), and an inherited path's
    // only arm (null: held, or a refused instance; never the formed Type); else the binding as formed (FormedBinding), what StoredBinding
    // stores for every other basis. A binding naming an inferred value is stored only when the pass's requests end
    // (PrepareAssociatedInference; a pending result is not stored), so the stored Type, interned, is the same object as the read, and
    // storage only saves it. It reads a written binding whose formation fails (its path is unverified). Null while the read has no Type (an
    // inferred binding held or not inferred): not decided.
    private BoundType? HeadBinding(BoundConformancePath path, BoundRequirement associated)
    {
        if (path.AssociatedStorage.TryGetValue(associated, out var stored))
        {
            return stored;
        }

        var written = this.WrittenBinding(path, associated);
        if (written is not null || path.InheritedFrom is not null)
        {
            return written;
        }

        return this.FormedBinding(path, associated);
    }

    // SPEC 8.6.3, 8.6.1 Finality (O-639 (e) A2; DECISIONS R7-M271): `path`'s binding of `associated` as formed where written, whatever reads
    // it: ResolveAssociated's formation read, the choice among its arms for a direct path's binding after its refusal, inherited and
    // no-binding returns (BindingBasisOf; O-639 (e) Reach r2.1). A written binding is its formed Type (FormBinding's, normalized in the
    // conformance scope once per pass: a Type found there is the answer in every view); inside its entries' request an inferred binding is
    // the held value (ResolveAssociated's HeldValue), once published its representative (binding.Inferred); a binding held clauses name is
    // the held arm's atom as written; never a requirement's evidence image (InferredEvidence). Null while it has no Type. Readers: the
    // selection's grounds (SelectedBindings: a ground is formed once per binding, so an instance never forms again a projection its binding
    // names, which a doubling binding would at every level), HeadBinding's last arm and a path's Origin conditions, published from what its
    // bindings stand for (PublishConformanceConditions; SPEC 8.6.1).
    private BoundType? FormedBinding(BoundConformancePath path, BoundRequirement associated)
    {
        var formation = this.BeginFormation();
        try
        {
            return this.ResolveAssociated(path, associated).Type;
        }
        finally
        {
            this.EndFormation(formation);
        }
    }

    // SPEC 23.1.2 (R7-N6, F's N6-7): an inference hole of `path` with no Type that a candidate of its binding of `associated` names,
    // formed as FormBinding forms it, else null: the binding forms no Type over that failed part (`associate Outer is Option<Inner>` with
    // Inner not inferred), so the verdict comparing its candidates reads it directly. Read only where the check found no Type. A
    // candidate whose first identity with no Type (TypeHole's walk order) is one whose specification fixes none defers nothing, even
    // beside an inference hole: that identity's verdict is its specification's (the identity loop's SpecificationPart branch), and
    // specifications naming each other would otherwise each wait on the other (ConformanceConvergenceTest's cyc1 and c1-g).
    private BoundRequirement? CandidateHole(BoundConformancePath path, BoundRequirement associated)
    {
        if (this.AssociatedBindingOf(path.RootPath, associated) is not { Candidates.Count: > 0 } binding)
        {
            return null;
        }

        var root = path.RootPath;
        var self = this.ConformanceSelf(root);
        var held = this.BeginFormation();
        try
        {
            for (var i = 0; i < binding.Candidates.Count; i++)
            {
                if (this.TypeHole(path, this.ContractType(binding.Candidates[i], root.Scope, self)) is { } hole && this.InferenceHole(path, hole))
                {
                    return hole;
                }
            }
        }
        finally
        {
            this.EndFormation(held);
        }

        return null;
    }

    // SPEC 23.1.2 (R7-N6, F's N6-7, t-k10): the identity of `path` that `formed` names and no Type fills, else null: absent from its
    // AssociatedStorage, an inference hole or one whose explicit specification fixes none (SpecificationPart). A verdict reading
    // `formed` reads that failed part directly and rests on the identity's own verdict (CheckConformance's identity loop, same use):
    // CompatibleRequirement's test of a requirement's written result, and CandidateHole's of a candidate (its inference holes only).
    private BoundRequirement? TypeHole(BoundConformancePath path, BoundType formed)
    {
        if (!this.PendingAssociatedType(formed))
        {
            return null;
        }

        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return Hole(formed, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }

        // An existence walk, each distinct part once per query (DECISIONS BU-19): a part met again found no hole at its first meet.
        BoundRequirement? Hole(BoundType type, uint query)
        {
            if (this.OwnIdentityOf(path, type) is { } hole && path.InheritedFrom is null && !path.AssociatedStorage.ContainsKey(hole) &&
                (this.InferenceHole(path, hole) || this.SpecificationPart(path, hole) is not null))
            {
                return hole;
            }

            for (var i = 0; type.Named(i) is { } part; i++)
            {
                if (this.FirstVisit(part, query) && Hole(part, query) is { } inner)
                {
                    return inner;
                }
            }

            return null;
        }
    }

    // SPEC 8.5.1 Qualification: the identity of `associated` in `path`'s shape that `qualifier` (none: any) names at `receiver` in
    // `scope`, else null, also when two do. Identities the root path keys to one binding (JoinMembers) are one associated Type and count
    // once, as the first; two of distinct bindings are an ambiguity.
    private BoundRequirement? AssociatedInPath(
        BoundConformancePath path, BoundType receiver, BindingSymbol associated, BoundType? qualifier, BindingScope scope, QuerySite site)
    {
        BoundRequirement? found = null;
        foreach (var identity in path.Contract.Contract!.AssociatedStorage)
        {
            if (ReferenceEquals(identity.Symbol, associated))
            {
                if (qualifier is null || this.NamesReference(identity.Contract.Type!, receiver, qualifier, scope, site))
                {
                    if (found is not null)
                    {
                        if (this.AssociatedBindingOf(path.RootPath, found.Value) is { } set && ReferenceEquals(this.AssociatedBindingOf(path.RootPath, identity), set))
                        {
                            continue;
                        }

                        return null;
                    }

                    found = identity;
                }
            }
        }

        return found;
    }

    // SPEC 8.6.1 (11), 8.9.2 (R7-C3 C3b-2; O-639 (e) A1b): the identities of a root path's Type whose references are One with
    // `associated`'s (each read at the Type, ReferenceOf; R4-M253) in the head scope of the Type's Constraints (ReferencesRelate; no path
    // scope, no condition: a block's reference is never the outside one through its condition, owner O-651 (a)) have one associated Type,
    // `binding`, the set's binding: each member's identity of it is keyed on the path, its own binding joining the set's for the pass
    // (AssociatedBinding.Set). Decided only where final: a pair whose relation is pending here (a ground read through a binding not yet
    // stored) is not joined. Two members declared directly are two conformances (8.9.1, VerifyCollisions): they do not join. The keys are
    // the one statement of membership for every reader: a lookup counts a set once (AssociatedInPath, ResolveAssociated), and a
    // specification belongs to each root path whose keys name its identity (the Type-level collection, IsPathAssociated, SpecificationPart;
    // 8.5.5 Completion: a root path's premises prove the clause's).
    private void JoinMembers(BoundConformancePath path, BoundRequirement associated, AssociatedBinding binding)
    {
        if (!HasArguments(associated.Contract) || this.ConformancesOf(path.Type) is not { } identities)
        {
            return;
        }

        var direct = false;
        foreach (var identity in identities)
        {
            direct |= ReferenceEquals(identity.Contract, associated.Contract) && identity.DirectClause is not null;
        }

        var reference = this.ReferenceOf(associated.Contract, path.Type);
        foreach (var member in identities)
        {
            if (ReferenceEquals(member.Contract, associated.Contract) || (direct && member.DirectClause is not null) ||
                this.ReferencesRelate(path.Type, reference, this.ReferenceOf(member.Contract, path.Type), out var pending, out _) != ReferenceRelation.One || pending)
            {
                continue;
            }

            BoundRequirement identity = new(associated.Symbol, member.Contract);
            if (this.KeyedBinding(path, identity) is not { } own)
            {
                path.AssociatedBindings!.Add((identity, own = new()));
            }

            own.Set = ReferenceEquals(own, binding) ? null : binding;
        }
    }

    // A root path's binding of an associated identity, kept with the path (BoundConformancePath.AssociatedBindings): the set's binding it
    // joins in the pass, else its own; null if none.
    private AssociatedBinding? AssociatedBindingOf(BoundConformancePath path, BoundRequirement associated)
        => this.KeyedBinding(path, associated) is { } own ? own.Set ?? own : null;

    // SPEC 8.6.1, 8.9.2 (R7-C3 C3b-2; PLAN G3585): the associated Type of `path`'s Contract that a specification's associated identity names:
    // one of its shape's identities, or a member of one's conformance, keyed to that identity's binding on the root path (JoinMembers); null
    // for none. The one test of the paths a specification belongs to: its projection names the selection's representative, which a path's shape need
    // not declare (a conditional block's specification selects under D and P, SPEC 8.8.2, among the Type's other conformances).
    private BoundRequirement? PathAssociated(BoundConformancePath path, BoundRequirement identity)
    {
        var shape = path.Contract.Contract!;
        if (shape.SeenRequirements.Contains(identity))
        {
            return identity;
        }

        if (this.AssociatedBindingOf(path.RootPath, identity) is not { } binding)
        {
            return null;
        }

        for (var i = 0; i < shape.AssociatedTypes.Count; i++)
        {
            if (ReferenceEquals(this.AssociatedBindingOf(path.RootPath, shape.AssociatedTypes[i]), binding))
            {
                return shape.AssociatedTypes[i];
            }
        }

        return null;
    }

    private bool IsPathAssociated(BoundConformancePath path, BoundRequirement identity) => this.PathAssociated(path, identity) is not null;

    // The binding keyed by an associated identity on a root path, as it was made for that identity.
    private AssociatedBinding? KeyedBinding(BoundConformancePath path, BoundRequirement associated)
    {
        if (path.AssociatedBindings is { } bindings)
        {
            for (var i = 0; i < bindings.Count; i++)
            {
                if (bindings[i].Associated == associated)
                {
                    return bindings[i].Binding;
                }
            }
        }

        return null;
    }

    // What a direct path's binding rests on (BindingBasisOf; O-639 (e) Reach r2.1): a closed set; each reader handles every value and throws on
    // any other.
    private enum BindingBasis : byte
    {
        None,
        Written,
        Held,
        Inferred,
    }

    // A Type's specification clause QualifiedSet could not decide where it stands (SPEC 8.5.1 Qualification, 8.3.3 Finality; O-639 (e) A1b;
    // DECISIONS R7-M271): the clause, its identity atom (null: it specifies nothing; read from the clause's constraint, bound after its
    // name), its qualifier (null: unqualified), its candidates (the associated requirements its name finds) and its references (its
    // qualifier first, if any, then the candidates' bound references, distinct). Pooled on the Type's declaration scope
    // (BindingScope.HeldClauses, its first HeldClauseCount live), refilled in place each pass: a warm pass allocates none.
    internal sealed class HeldClause : InferenceNode
    {
        internal override BindingSymbol Type => this.Owner;

        // The Type whose clause it is (TakeHeldClause): a node of discovery's graph (O-639 (e) Reach r2.0; DECISIONS R7-M271), whose Reads are
        // what the held arm reads of it (DiscoverClauseReads); no state.
        internal BindingSymbol Owner { get; set; } = null!;

        internal IsKoto Clause { get; set; } = null!;

        internal BoundType? Atom => AssociatedIdentityType(HirTables.Constraint(this.Clause));

        internal BoundType? Qualifier { get; set; }

        internal List<BoundRequirement> Candidates { get; } = new();

        internal List<BoundType> References { get; } = new();
    }

    // A root path's binding of an associated identity; its per-pass state is reset in place with the path's (ImplTable).
    internal sealed class AssociatedBinding
    {
        internal BindingScope? FormationScope { get; set; }

        internal List<BoundType> Candidates { get; } = new();

        // SPEC 8.5.1 (O-639 (e) U3): the first candidate a specification wrote (a conditional block's or the conforming Type's `associate`
        // clause), the binding the path stores (StoredBinding); null where only identity Constraints of the Contract and its ancestors
        // determine it. Every other candidate is an obligation that FormBinding's agreement checks.
        internal BoundType? Specification { get; set; }

        internal BoundType? Result { get; set; }

        internal BoundType? Inferred { get; set; }

        // SPEC 8.5.5, 8.6.3 (R7-C2e2 e2-5b 3b3a-2; CC-77 P1, CC-78; PLAN G1497): InferredEvidence's answer, written and read only by
        // ResolveAssociated's inferred arm: its image (null: a pending answer), the evidence it is kept for (0: every evidence; else the
        // evidenceQuery of that one evidence) and the capability epoch it was formed in (capabilityEpoch). Null: none kept. A kept answer
        // read no open obligation, each cached entry it read formed earlier without one (induction on formation time; the arm's comment).
        // Every writer of Inferred and EvidenceSources clears it (Reset, PublishInferred, DecideAtLimit).
        internal (BoundType? Image, uint Evidence, int Epoch)? Evidence { get; set; }

        internal FunctionKoto? InferenceSource { get; set; }

        internal bool InferenceConflict { get; set; }

        // Whether the binding lies on an inline storage cycle (Binding.InlineLayouts, SPEC 6.2), written after the cycles are judged.
        internal bool InlineCycle { get; set; }

        internal InferenceProblem Problem { get; set; }

        // Whether the binding rests on the record of a reached limit, the analysis's or the implementation's (ProblemDetail).
        internal bool AtLimit => this.Problem is InferenceProblem.Limit or InferenceProblem.Undecided;

        internal FunctionKoto? ProblemSource { get; set; }

        internal Koto? ProblemDetail { get; set; }

        // The values on the way from an excluded source (InferenceProblem.Dependency; RecordProblemReads), each with the source that reads it,
        // its binding and its role (InferenceFacts); null until the binding first fails so.
        internal List<(BoundType Read, FunctionKoto Source, AssociatedBinding? Binding, byte Role)>? ProblemReads { get; set; }

        internal List<AssociatedEvidence> EvidenceSources { get; } = new();

        // SPEC 8.5.5 Completion (PLAN G3554): the sources of a binding with no Type whose conditions no phase could judge when it was
        // published (unreadyReads); SettleUndecided asks them again once the proofs answer, and empties the list where each is decided.
        internal List<AssociatedEvidence> Undecided { get; } = new();

        // The values that the excluded sources of a binding with no Type read (RecordProblemReads), on whose Undecided it rests.
        internal List<AssociatedBinding> MissingReads { get; } = new();

        // The path that determines the binding (its root path), once published.
        internal BoundConformancePath? Destination { get; set; }

        internal byte State { get; set; }

        // The set's binding this identity's binding joins in the pass (JoinMembers), read through by AssociatedBindingOf; null: its own.
        internal AssociatedBinding? Set { get; set; }

        internal void Reset()
        {
            this.Set = null;
            this.Candidates.Clear();
            this.Specification = null;
            this.Result = null;
            this.Inferred = null;
            this.Evidence = null;
            this.InferenceSource = null;
            this.InferenceConflict = false;
            this.InlineCycle = false;
            this.Problem = InferenceProblem.None;
            this.ProblemSource = null;
            this.ProblemDetail = null;
            this.ProblemReads?.Clear();
            this.EvidenceSources.Clear();
            this.Undecided.Clear();
            this.MissingReads.Clear();
            this.Destination = null;
            this.State = 0;
            this.FormationScope?.Reset();
        }
    }
}
