// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// InheritedConformances (PLAN G602; DeclQueryKind.InheritedConformances): a struct's inherited conformance paths (SPEC 8.6.2).
// - Responsibility: registering a struct's inherited paths, its base's under the base clause, once its base's are, with each path's
//   declared path and Self composed from its first source's (BoundConformancePath.DeclaredPath); the one by-type read of ImplTable
//   (ConformancesOf, ConformanceOf); verifying an inherited path, its heir's base clause formed as written while the path is open (SPEC
//   8.6.2, 8.1.3), in the certain view or as its eligibility entry's held judge (HeldInheritedVerdict: nothing kept on the path, a Proven
//   state's witness set its own; O-639 (e) A1e), with the one read of a Proven path's witnesses (ProvenWitnesses), and building its
//   conformance scope.
// - Inputs: the struct's base clause read through BaseType, the base's paths in ImplTable. Outputs: the paths in ImplTable.
// - Invariants: once clauses are bindable every by-type read demands the query first; a Done query has filled the table, and a read
//   after an abandoned demand sees it without the struct's inherited paths, which no final reading has given yet. Before, a read sees
//   what pass 0's sweep registered. The accessors' clausesBindable condition and the pass-0 sweep stay (DECISIONS R7-M640): before the
//   clauses are bound a demand by Type would bind a clause with a projection in an argument too early.
// - Prohibitions: no record (ValidateBaseDeclaration and the verifications' callers own them); no read of a query state.
public sealed partial class Binding
{
    // The witness sets that the held evaluations fill (HeldInheritedVerdict; O-639 (e) A1e), one each, and how many the pass has used: all
    // stand until its requests have ended, since a later component's heir reads a published eligibility's (ReleaseWitnessStores).
    private readonly List<WitnessStores> witnessStores = new();
    private int witnessStoresUsed;

    private int inheritedSteps;
    private int inheritedPremiseSteps;

    /// <summary>Gets the clause readings the InheritedConformances query took in the latest pass, read by the scaling tests.</summary>
    internal int InheritedConformanceWork => this.inheritedSteps;

    /// <summary>Gets the steps that read an inherited path's declared premises (its scope's build and its conditions' proofs) and its base
    /// clause's formation in the latest pass, read by the scaling tests.</summary>
    internal int InheritedPremiseWork => this.inheritedPremiseSteps;

    // SPEC 8.6.2: every struct's inherited paths, demanded in node order. Pass 0's demand (BindConstraints) registers the paths through
    // bases named by a struct; this one, once clauses are bindable, the rest.
    private void RegisterInheritedConformances()
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is StructKoto structure && HirTables.Symbol(structure) is { } symbol)
            {
                _ = this.InheritedConformances(symbol);
            }
        }
    }

    // A Type's conformances in this pass: every by-type read of ImplTable. Once clauses are bindable a read demands the Type's inherited
    // paths first (DeclQueryKind.InheritedConformances); before, it reads what pass 0's demand registered.
    private List<BoundConformance>? ConformancesOf(BindingSymbol type)
    {
        if (this.clausesBindable)
        {
            _ = this.InheritedConformances(type);
        }

        return this.impls.OfType(type);
    }

    private BoundConformance? ConformanceOf(BindingSymbol type, BindingSymbol contract)
    {
        if (this.clausesBindable)
        {
            _ = this.InheritedConformances(type);
        }

        return this.impls.Find(type, contract);
    }

    // DeclQueryKind.InheritedConformances (SPEC 8.6.2): a struct's inherited paths, its base's paths under the base clause, registered
    // once its base's are. Not ready: a clause in progress or read too early (BaseType), or a base whose own query is not
    // Done; abandoned. Re-entry (a base cycle): the base reads as not Done. Done with none: no base clause, a final reading that names no
    // struct, or a clause whose Type names none. Each reading of a clause counts in InheritedConformanceWork.
    private bool InheritedConformances(BindingSymbol type)
    {
        if (type.Declaration is not StructKoto declaration)
        {
            return true;
        }

        if (this.BeginQuery(type, DeclQueryKind.InheritedConformances) is not DeclState.NotStarted and var state)
        {
            return state == DeclState.Done;
        }

        if (declaration.BaseClause is not { } syntax)
        {
            this.CompleteQuery(type, DeclQueryKind.InheritedConformances);
            return true;
        }

        // PLAN G651 a2 (F1, BU-161; IMPL 21.3.2): the computation is its declaration's, never the demander's (SPEC 23.1.2, as BaseLayers'
        // clause read): it runs in a site frame at the base clause whatever frame the demander holds, so a Type past the limit formed here
        // (the inherited declared Self) is refused at the clause that forms it, in either declaration order.
        var frame = this.BeginSite(syntax);
        try
        {
            return this.ComputeInheritedConformances(type, declaration, syntax);
        }
        finally
        {
            this.EndSite(frame);
        }
    }

    private bool ComputeInheritedConformances(BindingSymbol type, StructKoto declaration, Koto syntax)
    {
        // A clause in progress, or read too early, registers nothing and is asked again at the next demand, so no heir registers paths
        // through it.
        this.inheritedSteps++;
        var open = this.resolvingTypes.Contains(syntax);
        var written = open ? null : this.BaseType(declaration, syntax);
        var layered = written is not null && this.HoldsApplication(written);
        if (!this.clausesBindable ? written is null || layered : open)
        {
            this.AbandonQuery(type, DeclQueryKind.InheritedConformances);
            return false;
        }

        if (layered)
        {
            // SPEC 8.2.3, 13.5.5 (PLAN G4046): a base bound before the premises that a clause supplies keeps a layer that they make its target. It is read once
            // more, now that every premise stands, before its paths, its own base or its parts take it apart.
            written = this.PublishType(syntax, this.ContractType(written!, this.scopes[declaration], normalize: false));
        }

        if (written?.Symbol?.Declaration is not StructKoto || this.StoredType(written, this.SelfType(type)) is not { Symbol: { } parent } baseType)
        {
            this.CompleteQuery(type, DeclQueryKind.InheritedConformances);
            return true;
        }

        if (!this.InheritedConformances(parent))
        {
            this.AbandonQuery(type, DeclQueryKind.InheritedConformances);
            return false;
        }

        if (this.impls.OfType(parent) is not { } identities)
        {
            this.CompleteQuery(type, DeclQueryKind.InheritedConformances);
            return true;
        }

        for (var i = 0; i < identities.Count; i++)
        {
            var identity = identities[i];
            if (IntrinsicContract.Of(identity.Contract.Intrinsic).Judged)
            {
                continue; // A judged intrinsic's conformance is the judgment's, never inherited (SPEC 8.7.1).
            }

            var contract = this.SubstituteRequirementContract(identity.Contract, baseType);
            for (var j = 0; j < this.impls.PathsOf(identity).Count; j++)
            {
                var source = this.impls.PathsOf(identity)[j];
                var path = this.impls.Register(type, contract, this.SubstituteRequirementContract(source.RootContract, baseType), source.Declaration, this.scopes[declaration], source.Premises);
                path.Use = syntax;
                if (path.InheritedFrom is null)
                {
                    // The declared path and Self from the first source's (BoundConformancePath.DeclaredPath).
                    path.InheritedFrom = source;
                    var declared = source.InheritedFrom is null;
                    path.DeclaredPath = declared ? source : source.DeclaredPath;
                    path.DeclaredSelf = declared ? baseType : source.DeclaredSelf is { } layer ? this.StoredType(layer, baseType) : null;
                }
                else if (!ReferenceEquals(path.InheritedFrom, source))
                {
                    var sources = path.AdditionalInheritedSources ??= new();
                    if (!sources.Contains(source))
                    {
                        sources.Add(source);
                    }
                }

                path.InheritedBase = baseType;
            }
        }

        this.CompleteQuery(type, DeclQueryKind.InheritedConformances);
        return true;
    }

    // Whether an application `s/U` of a pair binder to another Type is a part of `type`.
    private bool HoldsApplication(BoundType type)
    {
        if (!type.ContainsPairLayer || type.Kind == BoundTypeKind.SemanticsApplication)
        {
            return type.ContainsPairLayer;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            if (this.HoldsApplication(type.Components[i]))
            {
                return true;
            }
        }

        return false;
    }

    private ConstraintProof VerifyInheritedConformance(BoundConformancePath path)
    {
        if (this.ReadOpen(new(null, null, path)))
        {
            return ConstraintProof.Unknown;
        }

        if (path.Invalid || path.Identity.Invalid)
        {
            return path.Invalid ? this.JoinOrSettle(ConstraintProof.Error, path, null) : this.ErrorFrom(path.Identity);
        }

        if (this.InvalidDeclarationContextCause(path.Type.Declaration) is { } context)
        {
            return this.ErrorFrom(context);
        }

        if (path.IsVerified)
        {
            return ConstraintProof.Proven;
        }

        this.BeginVerification(path, out var held);
        this.conformanceChecks++;
        path.RejectedSelfSignature = null;
        path.Stores.Clear();
        var completed = false;
        try
        {
            var proof = ConstraintProof.Proven;
            for (var i = 0; i < path.InheritedSourceCount; i++)
            {
                proof = CombineProof(proof, this.VerifyConformance(path.InheritedSource(i)), true);
            }

            if (proof != ConstraintProof.Proven)
            {
                return proof; // An early verdict (R7-C2e2 e2-5b R2.1): every later part copies or reads the sources' witnesses.
            }

            // SPEC 8.6.2, 8.1.3, 8.3.3 (R7-C2e2 e2-5b I): the evidence is the heir's base clause's instance, formed as written in the
            // heir's scope while this path is open, so a base whose arguments need this conformance reads it open (Unknown, R7-M33). It
            // follows the early verdict (a failed source forms nothing); no later part reads it, so each is still judged.
            this.inheritedPremiseSteps++;
            proof = this.CheckTypeConstraints(path.InheritedBase!, this.scopes[path.Type.Declaration!], path.Use);

            if (this.RefusedConformance(path))
            {
                return ConstraintProof.Unknown; // No conformance scope (a refused declared Self, Binding.TypeHeight): every later part reads it.
            }

            var self = this.ConformanceSelf(path);
            var scope = path.Scope; // D and the source's P, built once per pass (PrepareInheritedScopes).
            var shape = path.Contract.Contract!;
            foreach (var ancestor in shape.AncestorStorage)
            {
                var inheritedProof = IntrinsicContract.Of(ancestor.Intrinsic).Judged
                    ? this.ProveConstraint(self, ancestor, scope, path.Use)
                    : this.VerifyConformance(this.impls.Path(path.Type, ancestor, path.Declaration, path.RootContract));
                proof = CombineProof(proof, inheritedProof, true);
            }

            foreach (var associated in shape.AssociatedStorage)
            {
                if (this.ResolveAssociated(path, associated).Type is not { } binding)
                {
                    return ConstraintProof.Unknown; // An early Unknown: every later part reads the path's bindings.
                }

                if (this.StoredBinding(path, associated, binding) is { } stored)
                {
                    path.AssociatedStorage[associated] = stored;
                }

                if (!this.TypeAccessCovers(binding, path.Type, path.Contract))
                {
                    return ConstraintProof.Refuted;
                }
            }

            foreach (var clause in shape.ClauseStorage)
            {
                if (HirTables.Constraint(clause) is not { } constraint)
                {
                    // SPEC 8.3.1, 23.1.2 (R7-C2e2 e2-5b R2.1): an unbound clause supplies no evidence and no later part reads it.
                    proof = CombineProof(proof, ConstraintProof.Unknown, true);
                    continue;
                }

                proof = CombineProof(proof, this.ProveRequirement(constraint, scope, self, this.ReferenceAt(path), path.Use), true);
            }

            for (var s = 0; s < path.InheritedSourceCount; s++)
            {
                // SPEC 8.6.2, 8.3.3 Finality (O-639 (e) A1e): a source's witnesses are those of the verdict read above, in the same view;
                // a source with none gives no evidence. The set is a state's or the certain one, never the source path's scratch, so a
                // nested evaluation of the source at another key during this loop changes nothing it iterates.
                if (this.ProvenWitnesses(path.InheritedSource(s)) is not { } sourceWitnesses)
                {
                    proof = CombineProof(proof, ConstraintProof.Unknown, true);
                    continue;
                }

                foreach (var witness in sourceWitnesses.Functions)
                {
                    var identity = new BoundRequirement(witness.Requirement, this.SubstituteRequirementContract(witness.Identity.Contract, path.InheritedBase!));
                    if (path.WitnessMap.TryGetValue(identity, out var previous))
                    {
                        // The same exact requirement and implementation on this one inline base path have the same
                        // substituted signature, receiver correspondence and Origin map. Every source was verified above.
                        if (!ReferenceEquals(previous.Implementation, witness.Implementation))
                        {
                            return ConstraintProof.Refuted;
                        }

                        continue;
                    }

                    if (!shape.Declares(identity))
                    {
                        var ancestor = this.impls.Path(path.Type, identity.Contract, path.Declaration, path.RootContract);
                        if (!this.CopyRequirementWitness(ancestor, path, identity))
                        {
                            proof = CombineProof(proof, ConstraintProof.Unknown, true);
                        }
                        else if (!ReferenceEquals(path.WitnessMap[identity].Implementation, witness.Implementation))
                        {
                            return ConstraintProof.Refuted;
                        }

                        continue;
                    }

                    var selection = this.InheritedWitnessSelection(self, witness.Implementation);
                    if (selection.Pending)
                    {
                        proof = CombineProof(proof, ConstraintProof.Unknown, true); // No later witness reads this one's selection.
                        continue;
                    }

                    if (witness.Requirement.Property is { } property)
                    {
                        proof = CombineProof(proof, this.VerifyPropertyRequirement(path, property, self, scope, selection), true);
                        continue;
                    }

                    if (witness.Requirement.Declaration is not FunctionKoto requirement || witness.Implementation.Declaration is not FunctionKoto implementation)
                    {
                        proof = CombineProof(proof, ConstraintProof.Unknown, true); // No function to match: no evidence; the others are judged.
                        continue;
                    }

                    var matches = this.MatchesRequirement(requirement, implementation, self, path, selection, out _);
                    if (matches is ConstraintProof.Unknown or ConstraintProof.Error)
                    {
                        proof = CombineProof(proof, matches, true); // Not identified (a held part's included): no compatibility.
                        continue;
                    }

                    if (matches != ConstraintProof.Proven)
                    {
                        // Object receiver projection is a separate implementation limit of the conformance, as OCC-X is
                        // (UnsupportedProof), not evidence of a Self mismatch.
                        var receiver = HirTables.Symbol(requirement)!.ReceiverIndex;
                        if (receiver >= 0 && HirTables.TypeOf(requirement.Parameters[receiver].Type)?.Semantics is SemanticsKind.ObjRef or SemanticsKind.ObjUniq)
                        {
                            path.Unsupported = true;
                            continue;
                        }

                        path.RejectedSelfSignature = witness.Implementation;
                        return matches; // Refuted: the path is decided.
                    }

                    var (compatible, _) = this.CompatibleRequirement(path, requirement, implementation, self, scope, selection);
                    // Incompatibility of the retained mapping rules out this path, not the derived declaration.
                    proof = CombineProof(proof, compatible == ConstraintProof.Error ? ConstraintProof.Refuted : compatible, true);
                    var inherited = new BoundWitness(identity, witness.Implementation, this.FunctionWitness(path, identity));
                    path.WitnessStorage.Add(inherited);
                    path.WitnessMap.Add(identity, inherited);
                }
            }

            foreach (var (at, row) in CollectionsMarshal.AsSpan(path.PlacedConditions))
            {
                if (!this.ProvesPlaced(path, at, row))
                {
                    proof = CombineProof(proof, row.Counted ? ConstraintProof.Unknown : ConstraintProof.Refuted, true); // SPEC 8.6.2: the clauses on a family fail at `Self := D`: no path, and no record at D.
                }
            }

            proof = UnsupportedProof(path, proof);
            path.IsVerified = proof == ConstraintProof.Proven;
            completed = true;
            return proof;
        }
        finally
        {
            this.EndVerification(path, held);
            path.Unsupported &= completed; // An interrupted verification records no limit.
            this.conformanceChecks--;
        }
    }

    // SPEC 8.6.2, 8.3.3 Finality (O-639 (e) A1e; DECISIONS R7-M271): an inherited path's eligibility in a held view (JudgeHeldFact, inside
    // the request of its entry): VerifyInheritedConformance's verdict, keeping nothing on the path. The path's verification state is
    // IsVerified, Unsupported, RejectedSelfSignature, the Contract's AssociatedStorage entries and its witness set: the scalars and entries
    // are restored, and the judge fills a set of its own in place of the path's, which the state keeps when it answers Proven (its reader:
    // ProvenWitnesses). A path verified in the certain view (IsVerified) is Proven at every hold and is
    // not evaluated: its witnesses are the path's set.
    private HeldFactAnswer HeldInheritedVerdict(BoundConformancePath path, (ConstraintProof Proof, ICheckCause? Limit)? inheritedProof = null)
    {
        if (path.IsVerified)
        {
            return new(ConstraintProof.Proven, null);
        }

        var (unsupported, rejected, invalid, limit) = (path.Unsupported, path.RejectedSelfSignature, path.Invalid, path.RootPath.Limit);
        var identities = path.Contract.Contract!.AssociatedStorage;
        var stored = this.typeScratch.Rent(identities.Count);
        for (var i = 0; i < identities.Count; i++)
        {
            stored[i] = path.AssociatedStorage.GetValueOrDefault(identities[i]);
        }

        if (this.witnessStoresUsed == this.witnessStores.Count)
        {
            this.witnessStores.Add(new());
        }

        var certain = path.ExchangeStores(this.witnessStores[this.witnessStoresUsed++]);
        var proof = ConstraintProof.Unknown;
        try
        {
            proof = path.InheritedFrom is null ? this.CheckDeclaredConformance(path, inheritedProof) : this.VerifyInheritedConformance(path);
            return new(proof, proof == ConstraintProof.Proven ? path.Stores : null);
        }
        finally
        {
            path.ExchangeStores(certain);
            (path.IsVerified, path.Unsupported, path.RejectedSelfSignature, path.Invalid) = (false, unsupported, rejected, invalid);
            path.RootPath.Limit = limit;
            for (var i = 0; i < identities.Count; i++)
            {
                if (stored[i] is { } type)
                {
                    path.AssociatedStorage[identities[i]] = type; // present before: put back
                }
                else
                {
                    path.AssociatedStorage.Remove(identities[i]); // absent before: removed
                }
            }

            this.typeScratch.Return(stored, clearArray: true);
        }
    }

    // SPEC 8.6.2 ("its mapping"), 8.6.1, 8.3.3 Finality (O-639 (e) A1e; DECISIONS R7-M271): the witnesses of `path`'s Proven verdict in the
    // reader's view: the certain verification's set (IsVerified), or, inside the request of the path's eligibility entry, the set its held
    // state at the reader's hold proved (the state the reader's own VerifyConformance(path) answered from: the hold has not changed in the
    // reader's frame). Null when the path is Proven in neither: the reader has no evidence. Readers: the heir's source walk
    // (VerifyInheritedConformance) and the ancestor copy (CopyRequirementWitness).
    private WitnessStores? ProvenWitnesses(BoundConformancePath path)
        => path.IsVerified ? path.Stores
            : !this.InferenceRequestOpen ? null
            : this.HeldEntryOf(HeldFactKey.Eligibility(path)) is not { } entry ? this.requestVerdicts.GetValueOrDefault((path, this.inferenceOpen.Hold)).Witnesses
            : entry.Published ? entry.Witnesses : this.HeldAnswerAt(entry)?.Witnesses;

    // SPEC 8.5.5 Completion, 8.6.3, 8.3.3 Finality (PLAN G3554): the check of a conformance with no eligibility entry inside a request: a
    // view under the open hold, as an eligibility's, kept with its witnesses for the request at that hold unless it rests on an obligation
    // open around it, its own or that of the ancestors' answer it was given (`inheritedProof`), or the evaluation is given up (GivenUp).
    private ConstraintProof VerdictInRequest(BoundConformancePath path, (ConstraintProof Proof, ICheckCause? Limit)? inheritedProof)
    {
        var hold = this.inferenceOpen.Hold;
        if (this.requestVerdicts.TryGetValue((path, hold), out var answer))
        {
            return answer.Proof!.Value;
        }

        if (this.ProvenAtLarger(HeldFactKey.Eligibility(path), hold) is >= 0 and var larger)
        {
            this.requestVerdicts.Add((path, hold), answer = this.requestVerdicts[(path, larger)]);
        }
        else
        {
            var mark = this.BeginAnswer();
            answer = this.HeldInheritedVerdict(path, inheritedProof);
            if (!this.EndAnswer(mark, answer.Proof!.Value) && inheritedProof is not { Proof: not ConstraintProof.Proven } && !this.GivenUp)
            {
                this.requestVerdicts.Add((path, hold), answer);
                this.KeepProven(HeldFactKey.Eligibility(path), hold, answer);
            }
        }

        return answer.Proof!.Value;
    }

    // The witness sets of the pass's held evaluations, emptied when its requests have ended (capacity kept).
    private void ReleaseWitnessStores()
    {
        while (this.witnessStoresUsed > 0)
        {
            this.witnessStores[--this.witnessStoresUsed].Clear();
        }
    }

    // SPEC 8.8.2: each inherited path's conformance scope, the heir D and its premises P (Register copies the declared path's) at its
    // declared Self (BoundConformancePath.DeclaredPath), one step per path; none where that Self was refused. Built once per pass at the
    // end of the registrations (after RegisterInheritedConformances, every path registered and every premise bound; ImplTable resets each
    // path, its scope included, at its first access in the pass), before ValidateBaseDeclarations, so a premise the limit refuses at a
    // declared Self fails the heir's base clause before the one availability rule reads it (PLAN G651 a2, form M, C8 ruling 20); a refused
    // path's scope is partial and read by no reader (an unavailable struct's paths rest first). Its readers, the inline layouts' heir nodes
    // and VerifyInheritedConformance, read it and never build it.
    private void PrepareInheritedScopes()
    {
        foreach (var path in this.impls.InPass.Paths)
        {
            if (path.InheritedFrom is null)
            {
                continue;
            }

            this.inheritedPremiseSteps++;
            if (path.Premises is not { } premises || path.DeclaredSelf is not { } self)
            {
                continue;
            }

            // PLAN G651 a2 (B1, BU-161): the premises are formed at the declared Self in a site frame at the path's Use, the heir's base
            // clause, the conformance clause that forms them (IMPL 21.3.2); a premise past the limit fails that clause.
            var frame = this.BeginSite(path.Use);
            var environment = path.Scope.Constraints ??= new();
            foreach (var clause in premises.Operands)
            {
                if (HirTables.Constraint((IsKoto)clause) is { } constraint)
                {
                    this.AddConstraintFact(environment, this.StoredConstraint(constraint, self));
                }
            }

            this.ExpandScopeContractPremises(path.Scope);
            this.EndSite(frame);
        }
    }

    private MemberSelection InheritedWitnessSelection(BoundType self, BindingSymbol implementation)
    {
        BoundMemberPath? path = null;
        for (var type = self; type.Symbol is { } symbol;)
        {
            if (ReferenceEquals(symbol.Declaration, implementation.Scope.Owner))
            {
                return new(implementation, type, path);
            }

            if (symbol.Declaration is not StructKoto { BaseClause: { } clause } || AdtDef.Base(this.types, type) is not { } parent)
            {
                break;
            }

            path = this.MemberPath(path, clause, parent);
            type = parent;
        }

        return new(null, null, null, Pending: true);
    }

    // SPEC 8.6.2, 23.3 (PLAN G1386): the retained implementation whose kept implementation-side Self rejected an inherited path of the
    // conformance a refuted clause's proof selected (its R fact, ClauseFact.Conformance), the location that explains a candidate's refuted
    // clause (CandidateFacts): a read of the paths' verification (RejectedSelfSignature, written only on an inherited path), no selection.
    private Koto? RetainedImplementation(BoundConformance conformance)
    {
        foreach (var path in this.impls.PathsOf(conformance))
        {
            if (path.RejectedSelfSignature is { } implementation)
            {
                return implementation.Declaration;
            }
        }

        return null;
    }
}
