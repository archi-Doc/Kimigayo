// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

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
// inherits, never a child's (8.6.1, O-820); another conformance of the Type gives nothing. Today only the result rows that no comparison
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

    // SPEC 8.3.3 Limits: the order of what `comparison` owes: `owed` where it ends the search, a failure, but in a Constraint's proof
    // (CallableInstance.Proof) no limit, of which `limit` keeps the first (RelationWalk.PastLimit's rule for the members); none where it holds.
    private static ComparisonFailure? Decides(in ComparisonFailure owed, in CallableInstance comparison, ref ComparisonFailure limit)
    {
        if (owed.Kind != ComparisonFailureKind.None && (owed.Kind != ComparisonFailureKind.Limit || !comparison.Proof))
        {
            return owed;
        }

        limit = limit.Kind == ComparisonFailureKind.None ? owed : limit;
        return null;
    }

    // SPEC 15.3.7, the owner's (a): what a request made in a Callable comparison assumes beside the premises at its place: (1) the own
    // well-formedness of the comparison's required signature, a required definition's result clauses included (AddRequiredResultClauses),
    // and (2) of each enclosing comparison's; (3) where the request carries the
    // conformance it judges (CallableInstance.Conforming), what that conformance's comparisons rest on (AddConformingPremises). No other
    // request sees them.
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
    }

    // SPEC 15.3.6, 15.6.4 steps 2 and 3 (PLAN G2224; D-1922): (4) a call's region stands for the bounds that the call's waiting parts give its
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
            if (row is { SupplyOnly: false, Longer: { } region, Shorter: { } owed } && IsCallRegion(region))
            {
                AddPremiseEdge(environment.Closure, this.PremiseNode(environment, region), this.PremiseNode(environment, owed), OriginPremiseRule.LocalPlace, CaseSet(row.Condition, BorrowPattern.None));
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

    // SPEC 8.6.1, 8.6.3, 15.3.3 (the owner's O-820): what a conformance's comparisons rest on beside the requirement: its Type's declared
    // clauses (R1), and the Origin conditions of its own associated-Type bindings, written or inferred (R4), which each use of it as
    // evidence proves (PLAN G2242, G2256); another conformance of the Type gives none. These are the bindings that the Contract declaring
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
    }

    // SPEC 15.3.6, 15.3.7, 15.6.4 step 3 (RR-1 c2 design 3.1; the owner's O-802 (A)): the comparison's one solve, over `inference`, whose
    // binder is the implementation's and whose comparison is the query. The implementation's per-call Origins, and a definition's Origin
    // parameters, are solved against the required parts, whose atoms stay rigid: per input `written[i]` its positional proposal
    // (MatchInputOrigins), its fit to `demanded[i]` and its own well-formedness over `instantiated[i]`, its Types under the comparison's
    // correspondence (`pairs`), read in the comparison beside `demanded[i]`, whose own well-formedness is a premise of the comparison
    // (Assume) and so answers for a projection below a layer, as an argument's Type does at a call (CollectInputPremises' evidence; SPEC
    // 15.2.3); the result `produced`'s fit to `expected`; the binder's declared relations under `declaringType`; and a definition's result
    // premises under `pairs` and `bound` (AddResultBounds). `site` is the comparison's judgment, `use` the node its input premises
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
        if (inference.Binder is FunctionKoto function && CarriesResultPremises(function))
        {
            this.AddResultBounds(function, inference, declaringType, pairs, bound);
        }

        return this.SolveCallOriginInference(inference, origins, inputs, []);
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
            : this.FirstUnproven(
                ComparisonFailureKind.WellFormedness,
                new(this, implementation, default, implementation, required, WellFormedSubject.Input, null, use, comparison),
                use,
                comparison) with { Part = part };

    // Whether the comparison of `actual` with `required` whose row sink is `rows` publishes supplies to it (CallableInstance.Supplies): a value that is no Closure is called in
    // shared mode, as a nested Function Type is, and a call of a Closure needs its own mode.
    private bool Supplies(BoundType required, List<BindingObligation>? rows, BoundType? actual)
        => rows is not null && this.formingBody.IsBody && this.MayStore(required, actual is null ? SemanticsKind.Ref : BoundClosure.Of(actual)?.Receiver ?? SemanticsKind.Ref);

    // SPEC 15.8.2 ("a callable by its contract"), 15.6.4: what a callable that a body converts or hands on relates by this comparison is a source in that body, also where
    // the comparison's premises prove it, so that no row asks it: each relation that holds is published to the comparison's row sink, marked (SupplyOnly), where the
    // required contract may store at all (CallableInstance.Supplies).
    private void PublishSupply(BoundOrigin longer, BoundOrigin shorter, bool equality, Koto use, in CallableInstance comparison, BorrowPattern condition)
    {
        if (comparison is { Supplies: true, Rows: { } rows } && !ReferenceEquals(longer, shorter))
        {
            rows.Add(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, longer, shorter, Equality: equality, Condition: condition) { Compared = true, SupplyOnly = true });
        }
    }

    // SPEC 15.3.7, 15.6.1: a whole-contract comparison owes the implementation's declared clauses (`declaration`) under its solution
    // (`origins`, `inputs`), each left to the body's rows (LeavesBodyRows, asked first: DECISIONS R7-M516) or proven from the premises at
    // `use`; the first that is neither, with its substituted ends and its syntax, or null.
    private ComparisonFailure OweClauses(
        Koto function, OriginDeclaration declaration, BoundOrigin[] origins, BoundOrigin[] inputs, Koto use, BoundType? declaringType, in CallableInstance comparison)
    {
        var limit = default(ComparisonFailure);
        foreach (var relation in declaration.Relations)
        {
            var a = Substitute(relation.Longer);
            var b = Substitute(relation.Shorter);
            if ((!this.LeavesBodyRows(a, b, use, comparison, BorrowPattern.None, relation.Syntax) && !this.ProvesOriginOutlives(a, b, use, this.formingBody, comparison)) ||
                (relation.Equality && !this.LeavesBodyRows(b, a, use, comparison, BorrowPattern.None, relation.Syntax) && !this.ProvesOriginOutlives(b, a, use, this.formingBody, comparison)))
            {
                var kind = this.ComparedRegionLimit(a, b, relation.Equality, use, comparison, BorrowPattern.None) ? ComparisonFailureKind.Limit : ComparisonFailureKind.Clause;
                if (Decides(new(kind, a, b, relation.Equality, comparison) { Clause = relation.Syntax }, comparison, ref limit) is { } failure)
                {
                    return failure;
                }
            }

            this.PublishSupply(a, b, relation.Equality, use, comparison, BorrowPattern.None);
        }

        return limit;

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
                : this.FirstUnproven(
                    ComparisonFailureKind.ResultPremise,
                    new(this, assumed, pairs, result, null, WellFormedSubject.NamedResult, definition, use, comparison),
                    use,
                    comparison);
        }

        return result.StoresOrigin ? this.FirstUnproven(ComparisonFailureKind.ResultPremise, new(this, result, default, result, null, WellFormedSubject.Input, null, use, comparison), use, comparison) : default;
    }

    // SPEC 15.3.7, the owner's (a): a nested comparison owes the implementation's own well-formedness, the first part of it, its n-th
    // input's or (Part -1) its result's, that the required signatures' own well-formedness and the premises at `use` do not prove under the
    // instantiation (RelationWalk.FunctionFits), classed as every failed condition of a comparison is.
    private ComparisonFailure OweSignature(BoundType actual, in CallableInstance instance, Koto use)
    {
        var (inputs, limit) = (actual.Components[0], default(ComparisonFailure));
        for (var i = 0; i <= inputs.Components.Count; i++)
        {
            var part = i < inputs.Components.Count ? inputs.Components[i] : actual.Components[1];
            var owed = this.FirstUnproven(ComparisonFailureKind.WellFormedness, new(this, part, default, part, null, WellFormedSubject.Input, null, use, instance), use, instance);
            if (Decides(owed with { Part = i < inputs.Components.Count ? i : -1 }, instance, ref limit) is { } failure)
            {
                return failure;
            }
        }

        return limit;
    }

    // The comparison's failure, of `kind`, for the first relation of `premises` that the premises at `use` do not prove under `comparison`
    // (ComparedFit, whose proof takes a projection's atom by its parts, SPEC 15.2.3; or left to the body's rows), an equality's failed
    // direction, classed as every failed condition of the comparison is (ComparedRegionLimit): the first that is no limit, else the first
    // limit (Decides), none when each holds; it consumes the enumeration.
    // A row the conforming Type's well-formedness may prove (ReadsConformingType) is asked with the comparison's conformance, any other
    // without it. Every row a comparison owes is read here: a definition's inputs and named result, an anonymous implementation's result
    // and a nested comparison's parts (an image part's own well-formedness: its stored relations and its Types' clauses).
    private ComparisonFailure FirstUnproven(ComparisonFailureKind kind, WellFormedPremises premises, Koto use, in CallableInstance comparison)
    {
        var limit = default(ComparisonFailure);
        foreach (var premise in premises)
        {
            var row = ReadsConformingType(premise, premises.Definition) ? comparison : comparison with { Conforming = null };
            for (var direction = 0; direction < (premise.Equality ? 2 : 1); direction++)
            {
                var (longer, shorter) = direction == 0 ? (premise.Value, premise.Substituted) : (premise.Substituted, premise.Value);
                if (!this.ComparedFit(longer, shorter, use, row, premise.Condition, premise.Clause))
                {
                    var limited = this.ComparedRegionLimit(longer, shorter, false, use, comparison, premise.Condition);
                    if (Decides(new(limited ? ComparisonFailureKind.Limit : kind, longer, shorter, false, comparison), comparison, ref limit) is { } failure)
                    {
                        return failure;
                    }
                }

                this.PublishSupply(longer, shorter, equality: false, use, comparison, premise.Condition);
            }
        }

        return limit;
    }

    // The leaf of every comparison (RelationWalk.OriginFits under a required signature, FirstUnproven, the record's operand): `longer` outlives
    // `shorter` in a comparison where the fit says so (FitOrigin), but for the comparison's own readings (F's ruling of 12-17 02:1x, (b)):
    // - SPEC 15.3.6 ("a meet on the right is never split into separate requirements"; `x outlives a` proves `x outlives (a and b)`): a meet
    //   at the shorter end is the body's row whole (LeavesBodyRows), else proven by the premises alone (the comparison without its row
    //   sink): by one operand, as the fit reads it, or whole, by a premise that names the meet (ProvesOriginOutlives);
    // - SPEC 15.3.7: a required per-call Origin at either end relates to another only through the comparison's row (LeavesBodyRows) or the
    //   required signatures' own well-formedness (ProvesOriginOutlives), so no fit bounds an open initializer with it (FitOrigin's
    //   BoundedInitializer).
    // - SPEC 15.6.1 (DECISIONS R7-M516, PLAN G2819): each asks LeavesBodyRows first, as FitOrigin does, and the premises decide only a
    //   conjunct that leaves no row.
    // - the ends are read first (ComparedEnd): a region read as a meet is that meet, one end for the steps below (15.3.6).
    // - a meet at the longer end is read operand by operand, so each operand meets the two readings above.
    // Temporary: it goes when FitOrigin reads these so at every comparison with 0 moves. Measured on 12-17: FitOrigin alone as the members'
    // leaf moves OriginRelationDiagnosticTest's def, eq and con (a deferred pair layer's per-call Origin in a result's meet) from
    // UnprovenOriginContract_Kd to a fit that bounds an open initializer.
    private bool ComparedFit(BoundOrigin longer, BoundOrigin shorter, Koto use, in CallableInstance comparison, BorrowPattern condition, Koto? clause)
    {
        (longer, shorter) = (this.ComparedEnd(longer, use, comparison, condition), this.ComparedEnd(shorter, use, comparison, condition));
        if (ReferenceEquals(longer, shorter) || longer.Kind == OriginKind.Static)
        {
            return true;
        }

        if (shorter.Kind != OriginKind.Intersection && longer.Kind != OriginKind.Intersection)
        {
            return comparison.IsRequiredSlot(longer) || comparison.IsRequiredSlot(shorter)
                ? this.LeavesBodyRows(longer, shorter, use, comparison, condition, clause) || this.ProvesOriginOutlives(longer, shorter, use, this.formingBody, comparison, condition)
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

        if (this.LeavesBodyRows(longer, shorter, use, comparison, condition, clause))
        {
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

        return this.ProvesOriginOutlives(longer, shorter, use, this.formingBody, comparison, condition);
    }

    // SPEC 15.3.7, 15.6.1 (RR-1 c2 design 1.2, 2.2 step 4): what the implementation `actual`, under its comparison's solution, owes once its
    // members fit (RelationWalk.FunctionFits), in this order: each input's well-formedness, the binder's declared clauses, the result's. A
    // definition's contract owes each input where its solve replaced an Origin of the required input (OweInput), its declared clauses
    // (OweClauses), for a conformance the Types its where clause names, and its result premises (OweResult); a Function Type's owes its
    // parts' own well-formedness (OweSignature). The first failure that is no limit, else the first limit (Decides); default where every
    // row is proven.
    private ComparisonFailure Owe(in ComparedContract implementation, BoundType actual, in CallableInstance comparison, Koto use)
    {
        if (implementation.Definition is not { } function)
        {
            return this.OweSignature(actual, comparison, use);
        }

        var (inputs, required, limit) = (actual.Components[0], comparison.Expected!.Components[0], default(ComparisonFailure));
        for (var i = 0; i < inputs.Components.Count; i++)
        {
            if (Decides(this.OweInput(inputs.Components[i], required.Components[i], i, use, comparison), comparison, ref limit) is { } owed)
            {
                return owed;
            }

            if (comparison.Supplies && inputs.Components[i].FormsRelation)
            {
                // The implementation's body assumes each premise of its input, also one that the required input's own Type proves, which OweInput spares.
                foreach (var premise in new WellFormedPremises(this, inputs.Components[i], default, inputs.Components[i], null, WellFormedSubject.Input, null, use, comparison))
                {
                    this.PublishSupply(premise.Value, premise.Substituted, premise.Equality, use, comparison, premise.Condition);
                }
            }
        }

        // A conformance is no use of its implementation, so a list still being formed is no limit of it: it is Unknown (CompareCallableContracts).
        if ((implementation.Conforming is null ? this.OwedClauses(function, use) : this.StatedClauses(function)) is { } stated &&
            Decides(this.OweClauses(function, stated, implementation.Origins!, implementation.Inputs!, use, implementation.Declaring, comparison), comparison, ref limit) is { } clause)
        {
            return clause;
        }

        // SPEC 8.6.3 (Constraints), 15.3.7, 15.6.1 (PLAN G2485): a conformance's premises prove the Types that its implementation's own where clause
        // names (WhereType) well formed, which its body assumes (AddWherePremises); a call and a Function Item prove them where they are made
        // (RequireWhereTypes).
        if (implementation.Conforming is not null && this.scopes.GetValueOrDefault(function)?.Constraints is { } clauses)
        {
            var substitution = SubstitutionOf(function, implementation.Declaring, implementation.Pairs.Types, implementation.Pairs.Lengths, implementation.Origins, implementation.Inputs!);
            foreach (var fact in clauses.DirectFacts)
            {
                if (WhereType(fact) is { } type && this.Substitute(clauses.Stated(type), substitution) is { } named &&
                    Decides(this.FirstUnproven(ComparisonFailureKind.WhereType, new(this, named, default, named, null, WellFormedSubject.Input, null, use, comparison), use, comparison), comparison, ref limit) is { } unproven)
                {
                    return unproven;
                }
            }
        }

        var result = implementation.Conforming is { } conforming ? comparison with { Conforming = conforming } : comparison;
        return Decides(this.OweResult(function, implementation.Pairs, actual.Components[1], use, result), comparison, ref limit) ?? limit;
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
