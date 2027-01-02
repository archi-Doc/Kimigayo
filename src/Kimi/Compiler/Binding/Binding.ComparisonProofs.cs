// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly TypeMemo<BoundType, (ConstraintProof Proof, BoundConstraint? Failed, ICheckCause? Limit)> comparedParts = new(); // ComparisonProof's composite parts, each with the limit that its Unknown rests on.

    // SPEC 13.4, 13.4.1, 12.4.3: how a comparison under Equatable or Comparable composes a Type, the one rule of TyCtxt.Comparison and of
    // the comparison built-in rows (ImplTable.Builtin): elementwise over its parts (a Tuple or a safe reference layer, `ref` or `uniq`),
    // natively (a built-in Type; under source operators also a numeric Type, by IEEE), else by the Contract's mapping for the Type: its
    // witness when the Type is closed, its requirement in every instance when it has an abstract part. A pair layer that
    // qualifies is asked in a Semantics case (MirCases.Compared), where it is one of these layers or its target; any other has an abstract part.
    internal static ComparisonKind ComparisonKindOf(BoundType self, KimiDeclarationId? contract, bool operators)
        => TyCtxt.IsComposite(self) ? ComparisonKind.Composite
            : TyCtxt.OperatorTableRuns(self, contract) || (operators && self.IsNumeric) ? ComparisonKind.Builtin
            : self.HasAbstractPart ? ComparisonKind.Requirement : ComparisonKind.Witness;

    // SPEC 13.4.1: whether a comparison under `contract` composes a Type: each part of a composite (ComparisonKindOf) by its own, a
    // numeric one natively under source operators, any other by its conformance; the requirement the answer first failed on. A pair layer
    // that qualifies in `scope` composes as `ref` and `uniq` do, by its target (SPEC 3.4.3). A composite
    // part's answer depends on the part alone in one query (its contract, scope and operators fixed), so each distinct one is composed
    // once (DECISIONS BU-19, BU-55).
    private ConstraintProof ComparisonProof(
        BoundType type, BindingSymbol contract, BindingScope scope, QuerySite site, bool operators, out BoundConstraint? failedRequirement)
    {
        var query = this.comparedParts.Begin(this.storageVersion);
        try
        {
            (var proof, failedRequirement) = this.ComparisonProof(type, contract, scope, site, operators, query);
            return proof;
        }
        finally
        {
            this.comparedParts.End(query);
        }
    }

    private (ConstraintProof Proof, BoundConstraint? Failed) ComparisonProof(
        BoundType type, BindingSymbol contract, BindingScope scope, QuerySite site, bool operators, uint query)
    {
        if (this.comparedParts.TryGet(type, query, out var known))
        {
            return (this.ReadVerdict(known.Proof, known.Limit, null), known.Failed);
        }

        var requirement = this.Proposition(type, contract);
        if (!TyCtxt.IsComposite(type) && this.LayerBelow(type, scope) is null)
        {
            var proof = operators && type.IsNumeric ? ConstraintProof.Proven : this.ProveConstraint(requirement, scope, site);
            return (proof, proof == ConstraintProof.Proven ? null : requirement);
        }

        var result = (Proof: ConstraintProof.Proven, Failed: (BoundConstraint?)null);
        var (outer, rests) = (this.SetAsideLimit(), default((int Rank, ICheckCause? Limit)));
        for (var i = 0; i < PartCount(type); i++)
        {
            var part = this.ComparisonProof(Part(type, i), contract, scope, site, operators, query);
            var combined = this.JoinPart(result.Proof, part.Proof, ref rests);
            result = (combined, combined != result.Proof ? part.Failed : result.Failed);
        }

        this.ScopeReads.Limit = outer ?? rests.Limit;

        // SPEC 8.3.2: what a premise states of the composite itself (`U is s/T`, `U is Equatable`), as ProveConformance joins it to a leaf's evidence.
        if (result.Proof != ConstraintProof.Proven && this.Supply(requirement, scope).Positive)
        {
            result = (PremiseJoin(true, result.Proof), result.Proof == ConstraintProof.Unknown ? null : result.Failed);
        }

        this.comparedParts.Set(type, query, (result.Proof, result.Failed, rests.Limit));
        return result;
    }
}
