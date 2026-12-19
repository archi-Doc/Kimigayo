// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// ContractRelations (SPEC 15.3.3, 15.3.7, 15.6.1, 15.6.4 step 3, 8.6.1; the owner's O-802 (A), O-803 (A), O-805 (A), O-820 (B')).
// Responsibility: the Origin relations each contract states: what its definition may assume and what each use must prove. A comparison
// of two contracts assumes the required one and owes every row of the implementation.
// Inputs: the required signature, opened (OpenedSignature), and those of the comparisons around it (CallableInstance); the
// implementation's parts as the comparison's solution instantiated them; the place whose premises are visible.
// Outputs: premise edges (Assume, AssumeOwed); the comparison's solve (Bound, Solved); whether an Origin of a compared part fits
// (ComparedFit, the leaf of every comparison, its members and its rows, at any depth); the first row not proven, as the comparison's
// failure, or none (Owe, which the walk's Function arm calls once its members fit: default where every row is proven).
// Invariants: a bound is never evidence: Owe asks the premises again. An implementation's row is proven from the place's premises, the
// required sides, per level, and what the same comparison already owes on a region of a call; never from the implementation's own
// contract: an anonymous implementation's frame is no premise of its own comparison, at any level (CallableInstance.Literal), and a named
// one's result rows are set aside only by its other rows (WellFormedPremises.DefinitionProves).
// Must not: choose rows by syntax or by the caller; judge a fit (RelationWalk) or a region (RegionTable); record or explain a failure.
// Temporary (removal condition): calls, constructions, written Types and associated applications still list their rows in their own
// members: RR-2 (calls), RR-3 (the premise side), RR-4 (bodies, formations). A required Function Type's result clauses are no premise
// until RR-2 owes an instantiated result (G2234). A conformance's verification may rest on the conforming Type's well-formedness (its
// declared clauses) and on the Origin conditions of the associated Types that the Contract declaring the requirement declares or
// inherits, never a child's (8.6.1, O-820), what either uses as evidence included (OriginPremiseRule.Evidence); another conformance of the
// Type gives nothing. Today only the result rows that no comparison
// asked before RR-1 read them (ReadsConformingType). They become premises of every row of a conformance, and the choice of rows goes (C7),
// when every use of a conformance as evidence owes its conditions (PLAN G2242) and every occurrence of a Type owes its clauses (PLAN
// G2225). A root comparison (ContractFits, CompareCallableContracts) forms the implementation's signature (ComparedContract) and starts
// the walk at its Function arm, which fits the members and owes the rows (Owe); its verdict is one OwedContract, which only this
// component's files make (CompareContracts, Unsolved, RestsOnSplit and the named values; ArchitectureRulesTest).
public sealed partial class Binding
{
    // DECISIONS BU-240 (temporary, PLAN G886; removed with (R)): an Item whose signature formed a Type no binding represents rests on its
    // split (RestsOnSplitCases, ItemSignatureFits): one that some combination of its cases fits fits here, its writes kept; one that none
    // fits fails by itself, with no failure of the comparison's own.
    private static OwedContract RestsOnSplit(bool fitsSomeCase) => fitsSomeCase ? new OwedContract(ConstraintProof.Proven, default) : OwedContract.Rests;

    // SPEC 15.3.7, the owner's (a): what a request made in a Callable comparison assumes beside the premises at its place: (1) the own
    // well-formedness of the comparison's required signature, a required definition's result clauses included (AddRequiredResultClauses),
    // and (2) of each enclosing comparison's; (3) where the request carries the
    // conformance it judges (CallableInstance.Conforming), what that conformance's comparisons rest on (AddConformingPremises); (4) where it
    // carries the required signature's evidence (CallableInstance.Evidence), that. No other request sees them.
    private void Assume(OriginPremiseEnvironment environment, in CallableInstance comparison)
    {
        this.AddRequiredPremises(environment, comparison.Expected);
        this.AddRequiredResultClauses(environment);
        for (var outer = comparison.Outer; outer is not null; outer = outer.Outer)
        {
            this.AddRequiredPremises(environment, outer.Required);
        }

        if (comparison.Conforming is { } conforming)
        {
            this.AddConformingPremises(environment, conforming);
        }

        this.AddEvidencePremises(environment, CollectionsMarshal.AsSpan(comparison.Evidence));
    }

    // SPEC 15.3.6, 15.6.4 steps 2 and 3 (PLAN G2224; D-1922): (5) a call's region stands for the bounds that the call's waiting parts give its
    // variable (J2, SlotSolution.OpenWaited), and the comparison holds only where what it owes on that region does: the row it left for
    // the body to judge (LeavesBodyRows) is a premise of its later conditions. A region of a local is none (SPEC 15.6.1: no chain
    // through it proves a relation between fixed Origins). The rows are read at each request (the rows grow while the comparison runs),
    // never in the base (a failed comparison drops its own), and from the environment's comparison: a request that sets the sink aside, so
    // as to leave no row for one operand of a meet, reads them too. They add no column to the environment's key.
    private void AssumeOwed(OriginPremiseEnvironment environment)
    {
        if (environment.Shorter is null || environment.Comparison.Rows is not { } rows)
        {
            return;
        }

        foreach (var row in rows)
        {
            if (row is { Longer: { } region, Shorter: { } owed } && IsCallRegion(region))
            {
                AddPremiseEdge(environment, this.PremiseNode(environment, region), this.PremiseNode(environment, owed), OriginPremiseRule.LocalPlace, CaseSet(row.Condition, BorrowPattern.None));
            }
        }
    }

    // A required signature's own well-formedness: its inputs' and its result's.
    private void AddRequiredPremises(OriginPremiseEnvironment environment, BoundType? required)
    {
        if (required is not { Components: [var inputs, var result] })
        {
            return;
        }

        for (var i = 0; i < inputs.Components.Count; i++)
        {
            this.AddTypePremises(environment, inputs.Components[i], OriginPremiseRule.Input);
        }

        this.AddResultPremises(environment, result);
    }

    // SPEC 15.6.1, 15.6.4 step 3, 15.3.7 (PLAN G2138's comparison half): a required definition that assumes its result (AssumesResult:
    // a requirement function or getter, an 8.13 original) publishes that result's clauses (NextClause: declared clauses and published
    // Field conditions), which each call through it proves, so the comparison's requests assume them beside its layers. They are read in
    // the requirement's own terms, the Contract's Type arguments and Origins substituted: a part the requirement writes with its Self or
    // an associated projection gives none (RequiredClausePart), since a Type's clauses and a binding's conditions are the conformance's
    // (AddConformingPremises, under ReadsConformingType until G2225 and G2242). A Function Type's required signature gives its layers
    // alone (DECISIONS R4-M162), as does an enclosing comparison's.
    private void AddRequiredResultClauses(OriginPremiseEnvironment environment)
    {
        if (environment.Comparison is not { ExpectedBinder: { } binder, Expected.Components: [_, var result] } || AssumedResult(binder) is not { } declared)
        {
            return;
        }

        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.RequiredClausePart(environment, declared, result, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    // The clauses of `type`, the required result's part that the requirement writes as `declared`: the whole part's (ResultClausePart)
    // where `declared` names neither its Self nor an associated projection, else its components' in turn; none where the two differ in
    // shape.
    private void RequiredClausePart(OriginPremiseEnvironment environment, BoundType declared, BoundType type, uint query)
    {
        if ((declared.NamedInputs & ConstraintDependence.ContractSelf) == 0 && !declared.NamesAssociatedProjection)
        {
            this.ResultClausePart(environment, type, query);
            return;
        }

        if (!type.StoresOrigin || type.Kind == BoundTypeKind.Function || declared.Kind != type.Kind || declared.Components.Count != type.Components.Count)
        {
            return;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.RequiredClausePart(environment, declared.Components[i], type.Components[i], query);
        }
    }

    // SPEC 8.6.1, 8.6.3, 15.3.3 (the owner's O-820, O-833 (A)): what a conformance's comparisons rest on beside the requirement: its Type's
    // declared clauses (R1), and the Origin conditions of its own associated-Type bindings, written or inferred, and of its bound reference's
    // Type arguments (R4), which each use of it as evidence proves (its column; PLAN G2242, G2256), with what the Type's formation and these
    // bindings use as evidence, as published (Evidence); another conformance of the Type gives none. These are the bindings that the Contract declaring
    // the requirement declares or inherits, never a child's: a path compares only what its own Contract declares (BoundContract.Declares;
    // an inherited requirement has the witness of the ancestor's path, CopyRequirementWitness) and stores that Contract's effective
    // bindings. So the path alone decides what is read here, and the environment's key, which holds it, needs no more. Every binding is
    // stored when a comparison reads it: until the pass stores the inferred ones (PrepareAssociatedInference, inferredBindingsStored), a
    // check of a Type that infers one is Unknown before its comparisons (CheckConformance), and no check after that stores any. A path
    // without one has failed by its own record.
    private void AddConformingPremises(OriginPremiseEnvironment environment, BoundConformancePath conformance)
    {
        this.AddTypeClausePremises(environment, this.SelfType(conformance.Type), OriginPremiseRule.Declaration);
        foreach (var (_, type) in conformance.AssociatedStorage)
        {
            this.AddTypePremises(environment, type, OriginPremiseRule.Associated);
        }

        for (var i = 0; IsBoundContractReference(conformance.Contract) && i < conformance.Contract.Type!.Components.Count; i++)
        {
            this.AddTypePremises(environment, conformance.Contract.Type!.Components[i], OriginPremiseRule.Associated);
        }

        this.AddEvidencePremises(environment, CollectionsMarshal.AsSpan(conformance.OriginConditions));
        if (this.originDeclarations.TryGetValue(conformance.Type.Declaration!, out var stated))
        {
            this.AddEvidencePremises(environment, stated.FormationEvidence);
        }
    }

    // SPEC 15.3.6, 15.3.7, 15.6.4 step 3 (RR-1 c2 design 3.1; the owner's O-802 (A)): the comparison's one solve, over `inference`, whose
    // binder is the implementation's and whose comparison is the query. The implementation's per-call Origins, and a definition's Origin
    // parameters, are solved against the required parts, whose atoms stay rigid: per input `written[i]` its positional proposal
    // (MatchInputOrigins), its fit to `demanded[i]` and its own well-formedness over `instantiated[i]`, its Types under the comparison's
    // correspondence (`pairs`), read in the comparison beside `demanded[i]`, whose own well-formedness is a premise of the comparison
    // (Assume) and so answers for a projection below a layer, as an argument's Type does at a call (CollectInputPremises' evidence; SPEC
    // 15.2.3); the result `produced`'s fit to `expected`; the binder's declared relations under `declaringType`; and a definition's result
    // premises under `pairs` and `bound` (SolveCallOriginInference). `site` is the comparison's judgment, `use` the node its input premises
    // are read at. The solution is in `origins` and `inputs`; false: no solution, the first bound that none satisfies in the inference's
    // failure.
    private bool Bound(
        OriginInference inference,
        ReadOnlySpan<BoundType> written,
        ReadOnlySpan<BoundType> instantiated,
        ReadOnlySpan<BoundType> demanded,
        BoundType? produced,
        BoundType? expected,
        Span<BoundOrigin> origins,
        Span<BoundOrigin> inputs,
        BoundType? declaringType,
        in CallSubstitution pairs,
        BoundType? bound,
        QuerySite site,
        Koto use)
    {
        for (var i = 0; i < written.Length; i++)
        {
            this.MatchInputOrigins(written[i], demanded[i], inference.Binder, origins, inputs);
            inference.Source = ((byte)(i + 1), null, false);
            this.CollectOriginInference(written[i], demanded[i], inference, site);
            // SPEC 8.6.3 (owner O-882, O-885): the input's well-formedness over its Types under the comparison's correspondence, as a call
            // reads its parameter over the instantiated Type, so a method Type parameter's owned atom is the required parameter's (PLAN
            // G2134). Each input has one application, its caller's: CompareCallableContracts' of `pairs`; a ContractFits member and a nested
            // Function Type's input are images already (`written` itself). The pattern stays as written with no binding: each binder is
            // read at its own signature's clauses (PLAN G801; SPEC 8.6.3's example, `M's t is ref joins only the comparison`).
            this.CollectInputPremises(written[i], instantiated[i], demanded[i], inference, use, default);
        }

        if (produced is not null && expected is not null)
        {
            inference.Source = (ComparisonFailure.ResultStep, null, false);
            this.CollectOriginInference(produced, expected, inference, site, result: true);
        }

        inference.Source = default;
        this.CollectDeclaredRelations(inference, declaringType);
        return inference.Binder is FunctionKoto
            ? this.SolveCallOriginInference(inference, origins, inputs, [], declaringType, pairs, bound)
            : this.SolveOriginInference(inference, origins, inputs, []);
    }

    // SPEC 10.7, 15.3.4, 15.3.6 (RR-1 c2 design 2.2 step 2): a Function Type `implementation` under its comparison's solution: the solve
    // (Bound) of its per-call Origins against `comparison`'s required side, each the required input's outer Origin met with what its own
    // input's well-formedness needs, its image taken at its parts (SubstituteSignature); null where no solution exists, the first bound
    // none satisfies in `failure`. A signature that names no per-call Origin of its binder is its own image.
    private BoundType? Solved(BoundType implementation, in CallableInstance comparison, Koto use, QuerySite site, out ComparisonFailure failure)
    {
        failure = default;
        if (implementation.Binder is not { } binder || !this.HasUnsubstitutedInput(implementation, binder))
        {
            return implementation;
        }

        var expected = comparison.Expected!;
        var count = implementation.Components[0].Components.Count;
        var inputCount = InputOriginCount(binder);
        var members = this.RentTypes(count);
        var required = this.RentTypes(count);
        var inputs = this.originScratch.Rent(inputCount);
        Array.Clear(inputs, 0, inputCount);
        var inference = this.BeginOriginInference(this.RentInference(use, binder));
        try
        {
            inference.Comparison = comparison;
            for (var i = 0; i < count; i++)
            {
                (members[i], required[i]) = (implementation.Components[0].Components[i], expected.Components[0].Components[i]);
            }

            if (!this.Bound(inference, members.AsSpan(0, count), members.AsSpan(0, count), required.AsSpan(0, count), implementation.Components[1], expected.Components[1], [], inputs.AsSpan(0, inputCount), null, default, null, site, use))
            {
                failure = inference.Failure;
                return null;
            }

            return this.SubstituteSignature(implementation, binder, new(inputs.AsSpan(0, inputCount), null, null));
        }
        finally
        {
            this.ReturnInference(inference);
            this.originScratch.Return(inputs, clearArray: true);
            this.typeScratch.Return(required, clearArray: true);
            this.typeScratch.Return(members, clearArray: true);
        }
    }

    // SPEC 15.3.7: a whole-contract comparison owes the implementation's instantiated input `implementation` (its `part`-th) well formed
    // from the premises at `use` wherever its solve replaced an Origin of the required input, whose own well-formedness covers every
    // position it kept. A failed clause of the input is a failure too (PLAN G1084's input half).
    private ComparisonFailure OweInput(BoundType implementation, BoundType required, int part, Koto use, in CallableInstance comparison)
        => ReferenceEquals(implementation, required) || !implementation.StoresOrigin ? default
            : this.Owed(
                ComparisonFailureKind.WellFormedness,
                this.FirstUnproven(new(this, implementation, default, implementation, null, required, WellFormedSubject.Input, null, use, comparison), use, comparison),
                use,
                comparison) with { Part = part };

    // SPEC 15.3.7, 15.6.1: a whole-contract comparison owes the implementation's declared clauses under its solution (`origins`,
    // `inputs`), each proven from the premises at `use` or left to the body's rows; the first that is not, with its substituted ends and its
    // syntax, or null.
    private (BoundOrigin Longer, BoundOrigin Shorter, bool Equality, Koto Syntax)? OweClauses(
        Koto function, BoundOrigin[] origins, BoundOrigin[] inputs, Koto use, BoundType? declaringType, in CallableInstance comparison)
    {
        if (!this.originDeclarations.TryGetValue(function, out var declaration))
        {
            return null;
        }

        foreach (var relation in declaration.Relations)
        {
            var a = Substitute(relation.Longer);
            var b = Substitute(relation.Shorter);
            if ((!this.ProvesOriginOutlives(a, b, use, this.formingBody, comparison) && !this.LeavesBodyRows(a, b, use, comparison, BorrowPattern.None, relation.Syntax)) ||
                (relation.Equality && !this.ProvesOriginOutlives(b, a, use, this.formingBody, comparison) && !this.LeavesBodyRows(b, a, use, comparison, BorrowPattern.None, relation.Syntax)))
            {
                return (a, b, relation.Equality, relation.Syntax);
            }
        }

        return null;

        BoundOrigin Substitute(BoundOrigin origin)
            => this.Substitute(origin, SubstitutionOf(function, declaringType, default, default, origins, inputs));
    }

    // SPEC 15.3.7 (the owner's (a)): a whole-contract comparison owes the implementation's result condition for its substituted result
    // from the required contract's premises at `use`: the result premises of a definition that assumes them, a named function's or a
    // getter's (AssumedResult; PLAN G2229), its Types' clauses included (PLAN G2223); an anonymous function's result well-formedness,
    // which is no premise of its body (SPEC 15.3.4, 15.6.1, DECISIONS R4-M162) and which every comparison judges. `pairs` is the binding
    // of the definition's Type slots, so a pair binder's layer is read as the layer it forms (PatternPart; PLAN G2249).
    private ComparisonFailure OweResult(Koto definition, in CallSubstitution pairs, BoundType result, Koto use, in CallableInstance comparison)
    {
        if (definition is not FunctionKoto { IsAnonymous: true })
        {
            return AssumedResult(definition) is not { StoresOrigin: true } assumed ? default
                : this.Owed(
                    ComparisonFailureKind.ResultPremise,
                    this.FirstUnproven(new(this, assumed, pairs, result, null, null, WellFormedSubject.NamedResult, definition, use, comparison), use, comparison),
                    use,
                    comparison);
        }

        return result.StoresOrigin ? this.Owed(ComparisonFailureKind.ResultPremise, this.FirstUnproven(new(this, result, default, result, null, null, WellFormedSubject.Input, null, use, comparison), use, comparison), use, comparison) : default;
    }

    // SPEC 15.3.7, the owner's (a): a nested comparison owes the implementation's own well-formedness, the first part of it, its n-th
    // input's or (Part -1) its result's, that the required signatures' own well-formedness and the premises at `use` do not prove under the
    // instantiation (RelationWalk.FunctionFits), classed as every failed condition of a comparison is.
    private ComparisonFailure OweSignature(BoundType actual, in CallableInstance instance, Koto use)
    {
        var inputs = actual.Components[0];
        for (var i = 0; i <= inputs.Components.Count; i++)
        {
            var part = i < inputs.Components.Count ? inputs.Components[i] : actual.Components[1];
            if (this.FirstUnproven(new(this, part, default, part, null, null, WellFormedSubject.Input, null, use, instance), use, instance) is { } failed)
            {
                return this.Owed(ComparisonFailureKind.WellFormedness, failed, use, instance) with { Part = i < inputs.Components.Count ? i : -1 };
            }
        }

        return default;
    }

    // The first relation of `premises` that the premises at `use` do not prove under `comparison` (ComparedFit, whose proof takes a projection's
    // atom by its parts, SPEC 15.2.3; or left to the body's rows), an equality's failed direction, or null when each holds; it consumes the
    // enumeration.
    // A row the conforming Type's well-formedness may prove (ReadsConformingType) is asked with the comparison's conformance, any other
    // without it. Every row a comparison owes is read here: a definition's inputs and named result, an anonymous implementation's result
    // and a nested comparison's parts (an image part's own well-formedness: its stored relations and its Types' clauses).
    private (BoundOrigin Longer, BoundOrigin Shorter, BorrowPattern Condition)? FirstUnproven(WellFormedPremises premises, Koto use, in CallableInstance comparison)
    {
        foreach (var premise in premises)
        {
            var row = ReadsConformingType(premise, premises.Definition) ? comparison : comparison with { Conforming = null };
            var forward = this.ComparedFit(premise.Value, premise.Substituted, use, row, premise.Condition, premise.Clause);
            if (!forward || (premise.Equality && !this.ComparedFit(premise.Substituted, premise.Value, use, row, premise.Condition, premise.Clause)))
            {
                return forward ? (premise.Substituted, premise.Value, premise.Condition) : (premise.Value, premise.Substituted, premise.Condition);
            }
        }

        return null;
    }

    // The leaf of every comparison (RelationWalk.OriginFits under a required signature, FirstUnproven, the record's operand): `longer` outlives
    // `shorter` in a comparison where the fit says so (FitOrigin), but for the comparison's own readings (F's ruling of 12-17 02:1x, (b)):
    // - SPEC 15.3.6 ("a meet on the right is never split into separate requirements"; `x outlives a` proves `x outlives (a and b)`): a meet
    //   at the shorter end is proven operand by operand by the premises alone (the comparison without its row sink), the longer end operand
    //   by operand, else the meet whole is the body's row (LeavesBodyRows), never proven whole by a premise that names the meet;
    // - SPEC 15.3.7: a required per-call Origin at either end relates to another only through the required signatures' own well-formedness
    //   (ProvesOriginOutlives) or the comparison's row (LeavesBodyRows), so no fit bounds an open initializer with it (FitOrigin's
    //   BoundedInitializer).
    // - a meet at the longer end is read operand by operand, so each operand meets the two readings above.
    // Temporary: it goes when FitOrigin reads these so at every comparison with 0 moves. Measured on 12-17: FitOrigin alone as the rows'
    // leaf accepts rr1c1/p-er/er-inner-v (V, class 3), and as the members' leaf it moves OriginRelationDiagnosticTest's def, eq and con
    // (a deferred pair layer's per-call Origin in a result's meet) from UnprovenOriginContract_Kd to a fit that bounds an open initializer.
    private bool ComparedFit(BoundOrigin longer, BoundOrigin shorter, Koto use, in CallableInstance comparison, BorrowPattern condition, Koto? clause)
    {
        if (ReferenceEquals(longer, shorter) || longer.Kind == OriginKind.Static)
        {
            return true;
        }

        if (shorter.Kind != OriginKind.Intersection && longer.Kind != OriginKind.Intersection)
        {
            return comparison.IsRequiredSlot(longer) || comparison.IsRequiredSlot(shorter)
                ? this.ProvesOriginOutlives(longer, shorter, use, this.formingBody, comparison, condition) || this.LeavesBodyRows(longer, shorter, use, comparison, condition, clause)
                : this.FitOrigin(longer, shorter, use, comparison, condition);
        }

        if (longer.Kind == OriginKind.Intersection)
        {
            for (var i = 0; i < longer.Operands.Count; i++)
            {
                if (!this.ComparedFit(longer.Operands[i], shorter, use, comparison, condition, clause))
                {
                    return false;
                }
            }

            return true;
        }

        var premises = comparison with { Rows = null };
        for (var i = 0; i < shorter.Operands.Count; i++)
        {
            if (this.ComparedFit(longer, shorter.Operands[i], use, premises, condition, clause))
            {
                return true;
            }
        }

        return this.LeavesBodyRows(longer, shorter, use, comparison, condition, clause);
    }

    // The comparison's failure for the relation `failed` that it owes and did not prove, classed as every failed condition of the comparison
    // is (ComparedRegionLimit); none where nothing failed.
    private ComparisonFailure Owed(ComparisonFailureKind kind, (BoundOrigin Longer, BoundOrigin Shorter, BorrowPattern Condition)? failed, Koto use, in CallableInstance comparison)
        => failed is { } relation
            ? new(this.ComparedRegionLimit(relation.Longer, relation.Shorter, false, use, comparison, relation.Condition) ? ComparisonFailureKind.Limit : kind, relation.Longer, relation.Shorter, false, comparison)
            : default;

    // SPEC 15.3.7, 15.6.1 (RR-1 c2 design 1.2, 2.2 step 4): what the implementation `actual`, under its comparison's solution, owes once its
    // members fit (RelationWalk.FunctionFits), in this order: each input's well-formedness, the binder's declared clauses, the result's. A
    // definition's contract owes each input where its solve replaced an Origin of the required input (OweInput), its declared clauses
    // (OweClauses), for a conformance the Types its where clause names, and its result premises (OweResult); a Function Type's owes its parts'
    // own well-formedness (OweSignature). Last, either's parts owe what their formation uses as evidence (OweEvidence). The first failure,
    // default where every row is proven.
    private ComparisonFailure Owe(in ComparedContract implementation, BoundType actual, in CallableInstance comparison, Koto use)
    {
        if (implementation.Definition is not { } function)
        {
            return this.OweSignature(actual, comparison, use) is { Kind: not ComparisonFailureKind.None } unformed ? unformed : this.OweEvidence(actual, comparison, use);
        }

        var (inputs, required) = (actual.Components[0], comparison.Expected!.Components[0]);
        for (var i = 0; i < inputs.Components.Count; i++)
        {
            if (this.OweInput(inputs.Components[i], required.Components[i], i, use, comparison) is { Kind: not ComparisonFailureKind.None } owed)
            {
                return owed;
            }
        }

        if (this.OweClauses(function, implementation.Origins!, implementation.Inputs!, use, implementation.Declaring, comparison) is { } clause)
        {
            return new(
                this.ComparedRegionLimit(clause.Longer, clause.Shorter, clause.Equality, use, comparison, BorrowPattern.None) ? ComparisonFailureKind.Limit : ComparisonFailureKind.Clause,
                clause.Longer,
                clause.Shorter,
                clause.Equality,
                comparison) { Clause = clause.Syntax };
        }

        // SPEC 8.6.3 (Constraints), 15.3.7, 15.6.1 (PLAN G2485): a conformance's premises prove the Types that its implementation's own where clause
        // names (WhereType) well formed, which its body assumes (AddWherePremises); a call and a Function Item prove them where they are made
        // (RequireWhereTypes).
        if (implementation.Conforming is not null && this.scopes.GetValueOrDefault(function)?.Constraints is { } clauses)
        {
            var substitution = SubstitutionOf(function, implementation.Declaring, implementation.Pairs.Types, implementation.Pairs.Lengths, implementation.Origins, implementation.Inputs!);
            foreach (var fact in clauses.DirectFacts)
            {
                if (WhereType(fact) is { } type && this.Substitute(type, substitution) is { } named &&
                    this.Owed(ComparisonFailureKind.WhereType, this.FirstUnproven(new(this, named, default, named, null, null, WellFormedSubject.Input, null, use, comparison), use, comparison), use, comparison) is
                    { Kind: not ComparisonFailureKind.None } unproven)
                {
                    return unproven;
                }
            }
        }

        var judged = implementation.Conforming is { } conforming ? comparison with { Conforming = conforming } : comparison;
        return this.OweResult(function, implementation.Pairs, actual.Components[1], use, judged) is { Kind: not ComparisonFailureKind.None } unformedResult ? unformedResult : this.OweEvidence(actual, judged, use);
    }

    // SPEC 15.3.7, 15.6.1, 8.6.1 (PLAN G2242): the Origin conditions of the conformances that the formation of the implementation's Types uses as
    // evidence (PartsEvidence), which its body assumes (AddEvidencePremises), from what the required signature's Types use, whose
    // well-formedness the comparison assumes (CallableInstance.Evidence). Before the pass publishes its conditions a declaration's comparison
    // owes none: a conformance is verified again after the bodies (ValidateConformances), and a body's is held as its formations' are, for
    // each part that is not the required one at its place (OweFormations).
    // The comparison may prove an atom of another use's walk (a `when` condition on a callable, AddEvidenceRows), so it has its own walk.
    private ComparisonFailure OweEvidence(BoundType actual, in CallableInstance comparison, Koto use)
    {
        if (this.publishesConditions == false || (this.publishesConditions is null && !this.formingBody.IsBody))
        {
            return default;
        }

        var enclosing = (this.evidenceRows, this.evidenceSupplies, this.evidenceRests);
        (this.evidenceRows, this.evidenceSupplies) = (new(), new());
        try
        {
            var (required, scope, count, judged) = (comparison.Expected!, comparison.Scope ?? this.ConstraintScope(use), actual.Components[0].Components.Count, comparison);
            for (var i = 0; i <= count; i++)
            {
                var part = Part(actual, i);
                if (this.publishesConditions is null)
                {
                    this.OweFormations(new WellFormedPremises(this, part, default, part, null, Part(required, i), WellFormedSubject.Input, null, use, comparison), use);
                    continue;
                }

                foreach (var row in this.PartsEvidence(part, scope, use))
                {
                    if (judged.Evidence is null)
                    {
                        List<OriginRelation> given = [];
                        for (var k = 0; k <= count; k++)
                        {
                            Join(given, this.PartsEvidence(Part(required, k), scope, use));
                        }

                        judged = judged with { Evidence = given };
                    }

                    if (!this.ComparedFit(row.Longer, row.Shorter, use, judged, row.Condition, row.Syntax))
                    {
                        return this.Owed(ComparisonFailureKind.WellFormedness, (row.Longer, row.Shorter, row.Condition), use, comparison) with { Part = i < count ? i : -1 };
                    }
                }
            }

            return default;
        }
        finally
        {
            (this.evidenceRows, this.evidenceSupplies, this.evidenceRests) = enclosing;
        }

        // A signature's input at `at`, or its result past them.
        static BoundType Part(BoundType signature, int at)
            => at < signature.Components[0].Components.Count ? signature.Components[0].Components[at] : signature.Components[1];
    }

    // RR-1 c2 design 1.2, 2.3: a root comparison after its solve (ContractFits, CompareCallableContracts): the walk's Function arm fits the
    // members and owes the rows (RelationWalk.Compare), and its verdict is the comparison's token. SPEC 15.3.6, 8.3.3: a verdict that may
    // rest on a held pair read since the root's `heldMark` (RestsOnHeld) is Unknown with no failure of its own (Rests): a pass, and a
    // clause's failure (a clause reads the solution); a held part leaves no failure and is Unknown too; any other failure refutes.
    private OwedContract CompareContracts(in ComparedContract implementation, in CallableInstance comparison, Koto use, OriginPart part, int heldMark)
    {
        var walk = new RelationWalk(this, this, use, part);
        if (walk.Compare(implementation, comparison))
        {
            return this.heldPairs != heldMark ? OwedContract.Rests : new OwedContract(ConstraintProof.Proven, default);
        }

        var failure = walk.Failure;
        return failure.Kind == ComparisonFailureKind.None || (failure.Clause is not null && this.heldPairs != heldMark) ? OwedContract.Rests : new OwedContract(ConstraintProof.Refuted, failure);
    }

    // SPEC 15.3.6: a root comparison whose solve found no solution (Bound): Unknown with no failure where the solve read a held pair since
    // `heldMark` (no candidate and no conflict rests on one) or published no failure (a solve that does not converge exits with Kind None,
    // read as Unknown: PLAN G2394), else refuted at its first unsatisfied bound (OriginInference.Failure).
    private OwedContract Unsolved(int heldMark, in ComparisonFailure failure)
        => this.heldPairs != heldMark || failure.Kind == ComparisonFailureKind.None ? OwedContract.Rests : new OwedContract(ConstraintProof.Refuted, failure);

    // RR-1 c2 design 1.2: a root comparison's verdict (CompareContracts, Unsolved, RestsOnSplit), which its publisher reads in place of a
    // flag and a failure: an erasure's outcome (DecideErasure), a function reference's row, a requirement Item, a Callable proof, a
    // requirement's witness. Only this component's files name its constructor (ArchitectureRulesTest), so no reader makes or changes one.
    // `default` is no verdict: reading its Proof is an internal invariant's violation.
    internal readonly struct OwedContract
    {
        // The comparison rests on a failure reported elsewhere (a held pair, a part that formed no Type, a result one side lacks, a
        // result naming an identity no Type fills): Unknown, with no failure of its own.
        internal static readonly OwedContract Rests = new OwedContract(ConstraintProof.Unknown, default);

        // Refuted before any comparison: an arity, a kind, a Shared receiver, an identification, a part without its counterpart.
        internal static readonly OwedContract Refused = new OwedContract(ConstraintProof.Refuted, ComparisonFailure.Shape);

        private readonly ConstraintProof proof;
        private readonly bool owed;

        internal OwedContract(ConstraintProof proof, in ComparisonFailure failure)
        {
            (this.proof, this.Failure, this.owed) = (proof, failure, true);
        }

        // Proven, Unknown or Refuted.
        internal ConstraintProof Proof => this.owed ? this.proof : throw new InvalidOperationException("A contract comparison's verdict is read only once given (InternalInvariant).");

        // The failure a Refuted verdict publishes for its record (the solve's first unsatisfied bound, the walk's failure, Shape); none otherwise.
        internal ComparisonFailure Failure { get; }
    }

    // RR-1 c2 design 1.2: the implementation of one comparison, the walk's Function arm's operand (RelationWalk.FunctionFits): its signature,
    // a Function Type, and for a definition's contract (a root comparison: ContractFits, CompareCallableContracts) what Owe reads beside
    // it: the definition, the Type instance a member is reached through (Declaring, its clauses' container), the binding of its Type slots
    // (Pairs) and the solution its reader solved before the walk (Origins, Inputs), of which Signature is the image. A nested comparison's
    // is its Function Type alone, which the arm solves (Solved). A ref struct, as CallSubstitution is one.
    private readonly ref struct ComparedContract
    {
        internal ComparedContract(BoundType signature)
        {
            this.Signature = signature;
        }

        internal ComparedContract(BoundType signature, Koto definition, BoundType? declaring, in CallSubstitution pairs, BoundOrigin[] origins, BoundOrigin[] inputs)
        {
            this.Signature = signature;
            this.Definition = definition;
            this.Declaring = declaring;
            this.Pairs = pairs;
            this.Origins = origins;
            this.Inputs = inputs;
        }

        internal BoundType Signature { get; init; }

        internal Koto? Definition { get; }

        internal BoundType? Declaring { get; }

        internal CallSubstitution Pairs { get; }

        internal BoundOrigin[]? Origins { get; }

        internal BoundOrigin[]? Inputs { get; }

        // The conformance a requirement's witness is compared under (CompareCallableContracts), which its result premises read
        // (CallableInstance.Conforming, ReadsConformingType); none for any other comparison.
        internal BoundConformancePath? Conforming { get; init; }
    }
}
