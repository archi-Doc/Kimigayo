// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

#pragma warning disable SA1402, CS1591 // Definition-side callable mapping vocabulary.

/// <summary>Reusable callable correspondence. Availability still requires verification of its conformance path.</summary>
public sealed class BoundFunctionWitness
{
    private BoundOrigin[] origins = [];
    private BoundOrigin[] inputs = [];

    public BoundType DeclaringType { get; internal set; } = null!;

    public BoundType? RequirementReceiver { get; internal set; }

    public BoundType? ImplementationReceiver { get; internal set; }

    public BoundMemberPath? BasePath { get; internal set; }

    public ConstraintProof ObjectCompatibility { get; internal set; }

    // SPEC 8.6.1: whether the comparison with the requirement, made before the pass published any condition, rests on evidence (Binding.TakenEvidence).
    internal bool Awaits { get; set; }

    public ReadOnlySpan<BoundOrigin> Origins => this.origins;

    public ReadOnlySpan<BoundOrigin> InputOrigins => this.inputs;

    internal void SetOrigins(ReadOnlySpan<BoundOrigin> origins, ReadOnlySpan<BoundOrigin> inputs)
    {
        if (this.origins.Length != origins.Length)
        {
            this.origins = new BoundOrigin[origins.Length];
        }

        if (this.inputs.Length != inputs.Length)
        {
            this.inputs = new BoundOrigin[inputs.Length];
        }

        origins.CopyTo(this.origins);
        inputs.CopyTo(this.inputs);
    }
}

public sealed partial class Binding
{
    // The ancestor copy (SPEC 8.6.2): `source`'s witness of `identity` in the reader's view (ProvenWitnesses: the certain set behind
    // IsVerified, or a held Proven state's; O-639 (e) A1e), with its Property operations, into `target`'s.
    private bool CopyRequirementWitness(BoundConformancePath source, BoundConformancePath target, BoundRequirement identity)
    {
        if (this.ProvenWitnesses(source) is not { } witnesses || !witnesses.FunctionMap.TryGetValue(identity, out var witness))
        {
            return false;
        }

        target.WitnessStorage.Add(witness);
        target.WitnessMap.Add(identity, witness);
        if (identity.Symbol.Property is not null)
        {
            for (var i = 0; i < witnesses.Properties.Count; i++)
            {
                var operation = witnesses.Properties[i];
                if (operation.Identity == identity)
                {
                    target.PropertyWitnessStorage.Add(operation);
                    target.PropertyWitnessMap.Add((identity, operation.Requirement.Kind), operation);
                }
            }
        }

        return true;
    }

    private BoundType? ProjectRequirementReceiver(BoundType required, BoundType self, BoundType? declaringType)
        => declaringType is not null && required.SafeReferent is { } referent && ReferenceEquals(referent, self)
            ? this.types.Intern(BoundTypeKind.Semantics, null, required.Semantics, [declaringType], origin: required.Origin) : null;

    // A requirement's correspondence on its path, kept with the path (BoundConformancePath.FunctionWitnesses).
    private BoundFunctionWitness FunctionWitness(BoundConformancePath path, BoundRequirement requirement)
    {
        var witnesses = path.FunctionWitnesses ??= new();
        for (var i = 0; i < witnesses.Count; i++)
        {
            if (witnesses[i].Requirement == requirement)
            {
                return witnesses[i].Witness;
            }
        }

        var witness = new BoundFunctionWitness();
        witnesses.Add((requirement, witness));
        return witness;
    }

    private bool SameFunctionWitness(BoundFunctionWitness? a, BoundFunctionWitness? b, BindingScope scope, QuerySite site)
    {
        if (a is null || b is null)
        {
            return a is null && b is null;
        }

        if (!this.SameMemberPath(a.BasePath, b.BasePath, scope, site) || a.ObjectCompatibility != b.ObjectCompatibility || !this.SameConformanceType(a.DeclaringType, b.DeclaringType, scope, site) || !this.SameConformanceType(a.RequirementReceiver, b.RequirementReceiver, scope, site) || !this.SameConformanceType(a.ImplementationReceiver, b.ImplementationReceiver, scope, site) || a.Origins.Length != b.Origins.Length || a.InputOrigins.Length != b.InputOrigins.Length)
        {
            return false;
        }

        for (var i = 0; i < a.Origins.Length; i++)
        {
            if (!ReferenceEquals(a.Origins[i], b.Origins[i]))
            {
                return false;
            }
        }

        for (var i = 0; i < a.InputOrigins.Length; i++)
        {
            if (!ReferenceEquals(a.InputOrigins[i], b.InputOrigins[i]))
            {
                return false;
            }
        }

        return true;
    }

    private bool SameMemberPath(BoundMemberPath? a, BoundMemberPath? b, BindingScope scope, QuerySite site)
    {
        while (!ReferenceEquals(a, b))
        {
            if (a is null || b is null || !ReferenceEquals(a.Declaration, b.Declaration) || !this.SameConformanceType(a.Type, b.Type, scope, site))
            {
                return false;
            }

            a = a.Parent;
            b = b.Parent;
        }

        return true;
    }
}
