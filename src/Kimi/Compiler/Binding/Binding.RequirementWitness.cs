// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The requirement-witness core (SPEC 8.6.1, 8.11.3, 11.9.2, 22.1; IMPL 21.3.1; DECISIONS R5-M22).
// - Responsibility: the one rule from a requirement, a Self that is not abstract, the Contract reference the call selected and a premise
//   scope to what the requirement runs, and the premise that the call's use proves for it (RequirementPremise).
// - Inputs: verified conformance paths under the caller's scope; the built-in row of the requirement's own Contract (ImplTable.Builtin),
//   its built-in target, which takes its requirement's signature once per pass after headers (BuiltinTarget, PrepareBuiltinTargets), or
//   its library group (Binding.LibraryWitnesses).
// - Outputs: Builtin; Conformance (the witness, its declaring instance and verified mapping with its base path); Property (the
//   verified path and operation, the implementing Type's instance); LibraryWitness (a group's function and its row); Refused (a
//   base-path witness whose requirement receiver is not `ref`, OCC-X); Joined (paths that map the requirement to different members hold at
//   one key, WitnessPath); None.
// - Invariants: a caller forwards an abstract Self before it calls the core (SPEC 8.15) and keeps its own premise scope: the
//   Binding's selection its call's ConstraintScope (ProjectReceiver), TyCtxt.Witness the library root's, or the reading
//   definition's EffectPremises for a Self with an abstract part. The use proves the conformance (RequirementPremise) and the core proves it
//   no second time: a Self with no abstract part is read after the pass at its key, which holds no declared Origin of its use (KeyScope).
// - Beside it: what a form of syntax takes from the conformance it selected, before any proof (ConformancePathAt): the member it maps a
//   requirement to (ConformanceMember) and its binding of the Contract's associated Type (ConformanceBinding).
// - Prohibitions: no member lookup, CallPlan, Origin translation, receiver projection, bridge or diagnostic; no written state beyond
//   interning, proof caches and instance storage preparation.
public sealed partial class Binding
{
    // What the core selects for a requirement on a Self (ResolveRequirementWitness).
    internal enum RequirementWitnessKind : byte
    {
        None,
        Builtin,
        Conformance,
        Property,
        LibraryWitness,
        Refused,
        Joined,
    }

    // Target: the built-in target, the conformance witness or the group's function; Declaring: a conformance or Property witness's declaring
    // instance; Function: a conformance witness's verified mapping; Path and Property: a Property requirement's verified path and operation;
    // Group: a library witness's row.
    internal readonly record struct RequirementWitness(
        RequirementWitnessKind Kind, BindingSymbol? Target, BoundType? Declaring = null, BoundFunctionWitness? Function = null)
    {
        internal BoundConformancePath? Path { get; init; }

        internal BoundPropertyWitness Property { get; init; }

        internal LibraryWitnessGroup Group { get; init; }
    }

    // SPEC 8.11.3: what a requirement runs on a Self that is not abstract, under the Contract reference the call selected (null when it
    // recorded none) and the caller's premise scope.
    internal RequirementWitness ResolveRequirementWitness(BindingSymbol requirement, BoundType self, BindingSymbol? contract, BindingScope scope, QuerySite site)
    {
        if (requirement.Declaration is FunctionKoto view && HirTables.Accessor(view) is { } accessor)
        {
            return this.PropertyRequirementWitness(requirement, accessor, self, contract, scope, site);
        }

        // The built-in row of the requirement's own Contract (ImplTable.Builtin), keyed on it: a built-in Type's conformance has no
        // declaration for a selected reference to name.
        var row = ImplTable.Builtin(self, HirTables.Symbol(requirement.Scope.Owner));
        if (this.BuiltinTarget(row) is { } builtin)
        {
            return new(RequirementWitnessKind.Builtin, builtin);
        }

        if (row.Kind == ImplTable.BuiltinKind.Library)
        {
            return this.GroupWitness(row.Group, requirement.Name) is { Declaration: FunctionKoto } member
                ? new(RequirementWitnessKind.LibraryWitness, member) { Group = row.Group } : default;
        }

        if (contract is null)
        {
            return default;
        }

        var (path, joined) = this.WitnessPath(requirement, self, contract.Type!, scope, site);
        if (path is null || !path.WitnessMap.TryGetValue(new(requirement, path.Contract), out var witness) ||
            witness.Function is not { ObjectCompatibility: ConstraintProof.Proven } function || this.StoredType(function.DeclaringType, self) is not { } declaring)
        {
            return joined ? new(RequirementWitnessKind.Joined, null) : default;
        }

        return Refused(function.BasePath, witness.Implementation.ReceiverIndex >= 0, function.RequirementReceiver)
            ? new(RequirementWitnessKind.Refused, null) : new(RequirementWitnessKind.Conformance, witness.Implementation, declaring, function);
    }

    // OCC-X: an inherited witness with a receiver lends only its base prefix, which preserves no exclusive or owning requirement receiver.
    private static bool Refused(BoundMemberPath? basePath, bool receives, BoundType? requirementReceiver)
        => basePath is not null && receives && requirementReceiver is not { Semantics: SemanticsKind.Ref };

    // SPEC 8.6.4, 13.4.1: the premise a requirement call rests on, that its Self conforms to the Contract reference the call selected: a
    // composite comparison's by its parts (ComparisonProof), any other's as one proposition; and the premise of an index, whose call
    // names a conformance's member (SPEC 4.7.1; ConformanceMember; PLAN G2927). `judged` is that proposition, or by parts the one that the
    // answer first failed on (null: none). An operator asks it first when it is bound, to know whether it applies (OperatorRequirement,
    // ComparisonApplicability); a call that rests on a conformance is judged by it at Final (CheckCallObligation, CallPlan.Rests), when each
    // bound of a body's region is known: that is the proof that the call's instances rest on (WitnessPath). An abstract Self has no
    // evidence but a premise (8.2.3), which the call's binding read as a row; the proposition is asked here, against its opposite too
    // (8.3.2), and its caller forwards the call (8.15).
    private ConstraintProof RequirementPremise(BoundType self, BindingSymbol contract, bool byParts, BindingScope scope, QuerySite site, out BoundConstraint? judged)
    {
        if (byParts)
        {
            return this.ComparisonProof(self, contract, scope, site, operators: true, out judged);
        }

        judged = this.Proposition(self, contract);
        return this.ProveConstraint(judged, scope, site);
    }

    // SPEC 8.3.3, 8.6.1, 8.8.2: the verified path whose mapping a requirement runs on a Self that is not abstract, of every conformance that the
    // Type and the reference name (NamesReference; PLAN G2658). Its conditions choose none: the call's check proved them (RequirementPremise), so on a Self with
    // no abstract part they are read as in an instance (InstanceProof); on one with an abstract part the definition's premises prove them
    // here, since a conformance that only a premise states has no known mapping (8.2.3, 8.11.3). Several paths to one reference that may
    // meet agree on its mapping (8.9.2, VerifyConformanceAgreement), so the first stands for them. A Proven that an open request only holds
    // (HeldFact, an inherited path's eligibility) is no evidence here: its mapping is readable once the path IsVerified.
    // At a key (KeyScope) a path holds if it holds for a Type of the key, and the reference may name several conformances. So paths may hold
    // there whose conditions exclude each other in every Type, and which 8.9.2 lets map `requirement` to different members. All are read: where
    // they name one member, a path is given; where not, the key cannot tell its Types apart and none is, Joined, whatever their order. An Item's
    // reader names no requirement: any path that holds has the one Item (DeclaredItem).
    private (BoundConformancePath? Path, bool Joined) WitnessPath(BindingSymbol? requirement, BoundType self, BoundType reference, BindingScope scope, QuerySite site)
    {
        var key = this.IsKeyView(scope);
        BoundConformancePath? found = null;
        foreach (var identity in new ConformancesTo(this, self, reference.Symbol!.Declaration))
        {
            if (identity.Invalid || !this.NamesReference(identity.Contract.Type!, self, reference, scope, site))
            {
                continue;
            }

            foreach (var path in this.impls.PathsOf(identity))
            {
                if (this.VerifyConformance(path) != ConstraintProof.Proven || !path.IsVerified ||
                    (this.PathEvidence(path, self, scope, site) is var condition && (self.HasAbstractPart ? condition : InstanceProof(condition)) != ConstraintProof.Proven))
                {
                    continue;
                }

                if (!key || requirement is null)
                {
                    return (path, false);
                }

                if (found is not null && !ReferenceEquals(Mapped(found, requirement), Mapped(path, requirement)))
                {
                    return (null, true);
                }

                found ??= path;
            }
        }

        return (found, false);

        static BindingSymbol? Mapped(BoundConformancePath path, BindingSymbol requirement)
            => requirement.Declaration is FunctionKoto view && HirTables.Accessor(view) is { } accessor
                ? path.PropertyWitnessMap.TryGetValue((new(accessor.Property.Symbol, path.Contract), accessor.Kind), out var operation) ? operation.Implementation.Property.Symbol : null
                : path.WitnessMap.TryGetValue(new(requirement, path.Contract), out var witness) ? witness.Implementation : null;
    }

    // SPEC 8.8.2, 8.9.2: the path to the reference of `conformance` that a form of syntax reads at `self`, of every conformance that names it (NamesReference;
    // PLAN G2658), as the path that declares it and the Type of `self` that declares it (DeclaredPathAt). Of several the first whose conditions
    // `self` does not refute stands for those that may meet, which agree (VerifyConformanceAgreement), else the last. An inherited path that
    // fails at the derived Type owes no agreement; no use reads it beside a path of the Type's own, which stand first. It proves nothing: the
    // use proves the conformance at Final, that condition included (RequirementPremise, CallPlan.Rests). No Type where the declaring one does not form.
    private (BoundConformancePath Path, BoundType? Type) ConformancePathAt(BoundConformance conformance, BoundType self, BindingScope scope, QuerySite site)
    {
        var reference = this.ConformanceInstance(conformance.Contract.Type!, self);
        BoundConformancePath? found = null;
        var stands = false;
        foreach (var own in (ReadOnlySpan<bool>)[true, false])
        {
            foreach (var identity in new ConformancesTo(this, self, conformance.Contract.Declaration))
            {
                if (stands || !(ReferenceEquals(identity, conformance) || (reference is not null && this.NamesReference(identity.Contract.Type!, self, reference, scope, site))))
                {
                    continue;
                }

                var paths = this.impls.PathsOf(identity);
                for (var i = 0; i < paths.Count && !stands; i++)
                {
                    if (paths[i].InheritedFrom is null == own)
                    {
                        found = paths[i];
                        stands = this.ProveConformanceConditions(found, self, scope, site) != ConstraintProof.Refuted;
                    }
                }
            }
        }

        return this.DeclaredPathAt(found!, self) is var (path, type) ? (path, type) : (found!, null);
    }

    // SPEC 4.7.1 step 3, 8.6.1: the member `conformance` maps a function requirement of its Contract to (IdentifyRequirement), for a form of
    // syntax that calls it on `self`; none where no one member is identified, which is the record of `path`, the one read.
    private MemberSelection ConformanceMember(BoundConformance conformance, BindingSymbol requirement, BoundType self, BindingScope scope, QuerySite site, out BoundConformancePath path)
    {
        (path, var type) = this.ConformancePathAt(conformance, self, scope, site);
        return type is not null && this.IdentifyRequirement(path, new(requirement, path.Contract)) is { State: RequirementMatchState.Unique, Member: { } member }
            ? this.InheritedWitnessSelection(self, member) : default;
    }

    // SPEC 4.7.1, 8.5.5: the binding of its Contract's one associated Type that `conformance` gives at `self`, which a member's own result may
    // refine; none where it has no Type, which is the record of `path`, the one read.
    private BoundType? ConformanceBinding(BoundConformance conformance, BoundType self, BindingScope scope, QuerySite site, out BoundConformancePath path)
    {
        (path, var type) = this.ConformancePathAt(conformance, self, scope, site);
        return type is not null && this.FormedBinding(path, path.Contract.Contract!.AssociatedStorage[0]) is { } binding && this.StoredType(binding, type) is { } stored
            ? this.ContractType(stored, scope) : null;
    }

    // SPEC 11.9.2: the verified operation a conformance maps a Property requirement's accessor to, and the instance of the Type that
    // implements it. A standard witness is a member of the conforming Type itself, so only an accessor call can be inherited (OCC-X as above).
    private RequirementWitness PropertyRequirementWitness(BindingSymbol requirement, BoundAccessor accessor, BoundType self, BindingSymbol? contract, BindingScope scope, QuerySite site)
    {
        var (path, joined) = contract is null ? default : this.WitnessPath(requirement, self, contract.Type!, scope, site);
        if (path is null || !path.PropertyWitnessMap.TryGetValue((new(accessor.Property.Symbol, path.Contract), accessor.Kind), out var witness))
        {
            return joined ? new(RequirementWitnessKind.Joined, null) : default;
        }

        if (witness.ObjectCompatibility != ConstraintProof.Proven || this.StoredType(witness.ImplementationType, self) is not { } declaring)
        {
            return default;
        }

        return witness.Kind == PropertyWitnessKind.AccessorCall && Refused(witness.BasePath, witness.Implementation.Receiver is not null, witness.ReceiverType)
            ? new(RequirementWitnessKind.Refused, null) : new(RequirementWitnessKind.Property, null, declaring) { Path = path, Property = witness };
    }
}
