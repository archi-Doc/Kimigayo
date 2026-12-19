// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 3.5.3: a read Type is a Scalar or a Type satisfying Position or PositionRange. Where a read Type is required, safe
// value-reference layers ending in it supply its value by the value read, including an owning receiver (SPEC 7.3).
public sealed partial class Binding
{
    /// <summary>Gets the terminal of safe value-reference layers that ends in a read Type, or null.</summary>
    /// <param name="type">The supplied Type.</param>
    /// <param name="use">The node whose scope supplies the Constraints of a generic terminal.</param>
    /// <returns>The terminal read Type, or null when <paramref name="type"/> is no such chain.</returns>
    private BoundType? ReadTypeReferent(BoundType? type, Koto use)
    {
        if (ScalarReferent(type) is { } scalar)
        {
            return scalar;
        }

        // Only a Type with a layer needs its scope: a ref or uniq layer, or a pair layer, whose admitted set the scope states.
        return type?.SafeReferent is not null || TryPairLayer(type, out _, out _)
            ? this.ReadTypeReferent(type, this.ConstraintScope(use), use) : null;
    }

    /// <summary>Gets the terminal of safe value-reference layers that ends in a read Type, or null.</summary>
    /// <param name="type">The supplied Type.</param>
    /// <param name="scope">The scope that supplies the Constraints of a generic terminal.</param>
    /// <param name="site">The site of the judgment that needs the answer (QuerySite).</param>
    /// <returns>The terminal read Type, or null when <paramref name="type"/> is no such chain.</returns>
    private BoundType? ReadTypeReferent(BoundType? type, BindingScope scope, QuerySite site)
        => this.ReadTerminal(type, scope) is { } terminal && this.IsReadType(terminal, scope, site) ? terminal : null;

    // The terminal of `type`'s safe value-reference layers, or null for a Type with none: a Scalar terminal (ScalarReferent), else
    // the walk below ref, uniq and the qualifying pair layers, in any order (SPEC 3.4.3, LayersTerminal). Whether it is a read Type is
    // IsReadType's own judgment, which ReadTypeReferent composes and AdaptInput asks after the terminal's fit (SPEC 10.2, G1406-75).
    private BoundType? ReadTerminal(BoundType? type, BindingScope scope)
        => ScalarReferent(type) ?? (type is not null && this.LayersTerminal(type, scope) is var terminal && !ReferenceEquals(terminal, type) ? terminal : null);

    // SPEC 3.5.3: a read Type is a Scalar, a Type a proof decides (BoundType.IsProofDecided) proven PrimitiveInteger, or a Type
    // proven to satisfy one of the closed Contracts. Only Kimi declarations conform to them, so any other nominal Type is rejected
    // without a proof.
    private bool IsReadType(BoundType type, BindingScope scope, QuerySite site)
    {
        if (type.Kind == BoundTypeKind.Primitive)
        {
            return type.IsScalar;
        }

        if (type.Kind is BoundTypeKind.Nominal or BoundTypeKind.Constructed)
        {
            if (type.Symbol?.Declaration.Kotonoha.Syntax.IsLibrary is not true)
            {
                return false;
            }
        }
        else if (!type.IsProofDecided)
        {
            return false;
        }

        return this.IsGenericWrapping(type, scope, site) || this.ProvenClosedContract(type, scope, site) is not null;
    }

    // The closed Contract (SPEC 8.7.5) that a Type is proven to satisfy, PrimitiveInteger before the Position it supplies (8.7.4), or null.
    private BindingSymbol? ProvenClosedContract(BoundType type, BindingScope scope, QuerySite site)
        => this.IsGenericInteger(type, scope, site) ? this.Library.PrimitiveInteger
            : this.ProvesClosedContract(type, this.Library.Position, scope, site) ? this.Library.Position
            : this.ProvesClosedContract(type, this.Library.PositionRange, scope, site) ? this.Library.PositionRange : null;

    private bool ProvesClosedContract(BoundType type, BindingSymbol contract, BindingScope scope, QuerySite site)
        => this.ClosedContractProof(type, contract, scope, site) == ConstraintProof.Proven;

    private ConstraintProof ClosedContractProof(BoundType type, BindingSymbol contract, BindingScope scope, QuerySite site)
        => this.ProveConstraint(this.InternConstraint(new(ConstraintKind.Contract, type, contract: contract)), scope, site);

    // SPEC 10.2.2: a parameter whose Type is a read Type under the declaration's Constraints (a Type parameter implying
    // Position, PositionRange or PrimitiveInteger, or Wrapping<T> over such a parameter) binds the terminal referent of safe
    // reference layers; only value Types are read Types, so no other binding exists.
    private bool InfersReadReferent(BoundType parameter, Koto function, QuerySite site)
        => this.scopes.TryGetValue(function, out var scope) &&
            (this.IsGenericWrapping(parameter, scope, site) || this.ProvenClosedContract(parameter, scope, site) is not null);
}
