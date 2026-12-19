// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns whether a virtual slot exists for a declaring instance (Applies; DECISIONS R5-M62; R5 package F 4.1-4.3, S2-S4 X5), beside its
// struct's VTableDef.
// Input: an original and the layer of an instance at static Origins (TyCtxt.AtStatic) that declares it.
// Output: whether the slot exists by Binding.VirtualApplicability under the public premises (SPEC 6.4.3: it never does where they are
// Refuted; one left Unknown, as over an Origin that the instance fixes and the premise's Function Type quantifies, is the assumption that a
// call proves), else null: for an open declaring Type, and where the premises rest on a failure, which its reader records as
// InternalInvariant_Kd in a complete compilation (DECISIONS R5-M151); false makes the slot's entry null (VTableDef's consumer rule). One
// answer per (original, declaring), discarded at an edit (ResetDispatch).
// Must not: write a diagnostic, HIR or pass state, or prove on an erased value.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

internal sealed partial class TyCtxt
{
    private readonly Dictionary<(BindingSymbol Original, BoundType Declaring), bool?> applicability = new();

    // SPEC 6.4.3: whether an original's slot exists for the declaring instance, the layer of the representative that declares the original
    // (Binding.VirtualApplicability under the public premises): Refuted is false, Error and an open instance none, any other true.
    internal bool? Applies(BindingSymbol original, BoundType declaring)
    {
        if (!this.applicability.TryGetValue((original, declaring), out var applies))
        {
            applies = declaring.ContainsParameter ? null : binding.VirtualApplicability(new((FunctionKoto)original.Declaration, declaring), Binding.QuerySite.AfterPass) switch
            {
                ConstraintProof.Refuted => false,
                ConstraintProof.Error => null,
                _ => true,
            };
            this.applicability.Add((original, declaring), applies);
        }

        return applies;
    }
}
