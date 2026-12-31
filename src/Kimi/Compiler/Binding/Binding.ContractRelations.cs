// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// ContractRelations (SPEC 15.3.3, 15.3.7, 15.6.1, 15.6.4 step 3, 8.6.1; the owner's O-802 (A), O-803 (A), O-805 (A), O-820 (B')).
// Responsibility: the Origin relations each contract states: what its definition may assume and what each use must prove. A comparison
// of two contracts assumes the required one and owes every row of the implementation.
// Inputs: the required signature, opened (OpenedSignature), those of the comparisons around it and, for a conformance, the requirement at its
// bound reference (CallableInstance, ComparedRequirement); the implementation's parts as the comparison's solution instantiated them; the
// place whose premises are visible, a conformance's own.
// Outputs: premise edges (Assume, AssumeOwed); the comparison's solve (Bound, Solved); whether an Origin of a compared part fits
// (ComparedFit, the leaf of every comparison, its members and its rows, at any depth); the first row not proven, as the comparison's
// failure, or none (Owe, which the walk's Function arm calls once its members fit: default where every row is proven).
// Invariants: a bound is never evidence: Owe asks the premises again. An implementation's row is proven from the place's premises, the
// required sides, per level, and what the same comparison already owes on a region of a call; never from the implementation's own
// contract: an anonymous implementation's frame is no premise of its own comparison, at any level (CallableInstance.Literal), and a named
// one's result rows are set aside only by its other rows (WellFormedPremises.DefinitionProves).
// Must not: choose rows by syntax or by the caller; judge a fit (RelationWalk) or a region (RegionTable); record or explain a failure.
// Temporary (removal condition): calls, constructions, written Types and associated applications still list their rows in their own
// members: RR-2 (calls), RR-3 (the premise side), RR-4 (bodies, formations). A required Function Type's result gives its layers alone:
// its Types' clauses are proven where that signature occurs, from the premises there and its inputs, and are no premise (15.3.4). A conformance's comparison rests, in every request and in its solve, on what each use of
// the conformance owes and on nothing else (8.6.1, 8.6.3; CallableInstance.Requirement): what its requirement writes, which a call through
// the Contract proves; the well-formedness of the bindings that the Contract declaring the requirement declares or inherits, never a
// child's (O-820), and of its bound reference's arguments, with what these use as evidence, which each use of it as evidence proves
// (AddConformingPremises), never another conformance's; and its place, the conforming declaration's clauses and formation. A root
// comparison (ContractFits, CompareCallableContracts) forms the implementation's signature (ComparedContract) and starts the walk at its
// Function arm, which fits the members and owes the rows (Owe); its verdict is one OwedContract, which only this component's files make
// (CompareContracts, Unsolved and the named values; ArchitectureRulesTest).
public sealed partial class Binding
{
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

    // SPEC 15.3.7, 15.6.1, 8.6.1, the owner's (a): what a request made in a Callable comparison assumes beside the premises at its place: what
    // a use of the compared contract proves. (1) For a conformance's, what its requirement states and what the conformance publishes, in every
    // Semantics case: each call through the Contract, and each use of the conformance, owes it (AddRequirementPremises); (2) the own
    // well-formedness of each other required signature, the comparison's and those around it, which each call of that Function Type owes
    // (AddRequiredPremises); and what the publication gives beside them (PremiseEvidence). No other request sees them.
    private void Assume(OriginPremiseEnvironment environment, in CallableInstance comparison)
    {
        var requirement = comparison.Requirement;
        if (requirement.Declared is not null)
        {
            this.AddRequirementPremises(environment, requirement);
        }

        this.AddRequiredPremises(environment, comparison.Expected, comparison.ExpectedBinder, requirement);
        for (var outer = comparison.Outer; outer is not null; outer = outer.Outer)
        {
            this.AddRequiredPremises(environment, outer.Required, outer.Binder, requirement);
        }

        this.AddDeclarationPremises(environment, CollectionsMarshal.AsSpan(requirement.Evidence?.Rows));
    }

    // Whether what `comparison` assumes of its required signatures alone (Assume) says more than the premises at `use` prove, in `body`.
    private bool SupposesMore(Koto use, ExecutableBody body, in CallableInstance comparison)
    {
        if (this.BeginRequest(use, body, comparison.RequirementAlone, BoundOrigin.Static, null) is not { } environment)
        {
            return true;
        }

        var more = false;
        for (var edge = 0; !more && edge < environment.Closure.EdgeCount; edge++)
        {
            var (longer, shorter, _, _) = environment.Closure.Edge(edge);
            more = environment.Closure.Origin(longer) is not { } outer || environment.Closure.Origin(shorter) is not { } inner ||
                (!ReferenceEquals(outer, inner) && !this.ProvesOriginOutlives(outer, inner, use, body));
        }

        this.EndRequest(environment);
        return more;
    }

    // SPEC 15.3.6, 15.6.4 steps 2 and 3 (PLAN G2224; D-1922): (5) a call's region stands for the bounds that the call's waiting parts give its
    // variable (J2, SlotSolution.OpenWaited), and the comparison holds only where what it owes on that region does: the row it left for
    // the body to judge (LeavesBodyRows) is a premise of its later conditions. A region of a local is none (SPEC 15.6.1: no chain
    // through it proves a relation between fixed Origins). The rows are read at each request (the rows grow while the comparison runs),
    // never in the base (a failed comparison drops its own), and from the environment's comparison, whose sink each request of the comparison
    // carries, that for one operand of a meet too (CallableInstance.MeetOperand). They add no column to the environment's key.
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
                AddPremiseEdge(environment.Closure, this.PremiseNode(environment, region), this.PremiseNode(environment, owed), OriginPremiseRule.LocalPlace, new(row.Cases.Fixed));
            }
        }
    }

    // SPEC 8.4.3, 8.6.1, 8.6.3, 15.3.7, 15.6.1, 8.5.4 (PLAN G2607, G2676): what a conformance's comparison of one requirement assumes. What the
    // requirement states, read at the conformance's bound reference: its signature's own well-formedness, that of the Types its where clause
    // names, and its clauses and domains. It is the requirement's whole contract: no frame of its declaration, nor of the Contract's and its
    // containers', is a premise of the comparison, which is made at the conformance (ExtractOriginPremises). What those containers' clauses
    // give at the reference, the reference's own well-formedness proved. And what the conformance itself rests on and publishes
    // (AddConformingPremises).
    private void AddRequirementPremises(OriginPremiseEnvironment environment, in ComparedRequirement requirement)
    {
        var (declared, binder) = (requirement.Declared!, requirement.Binder!);
        var substitution = RequirementAt(requirement.Reference!, requirement.Self!);
        for (var i = 0; i < declared.Components[0].Components.Count; i++)
        {
            this.AddDeclaredPart(environment, declared.Components[0].Components[i], substitution, requirement.Scope!, OriginPremiseRule.Input);
        }

        this.AddDeclaredPart(environment, declared.Components[1], substitution, requirement.Scope!, OriginPremiseRule.Result);
        if (this.scopes.GetValueOrDefault(binder)?.Constraints is { } clauses)
        {
            foreach (var fact in clauses.DirectFacts)
            {
                if (WhereType(fact) is { } named)
                {
                    this.AddDeclaredPart(environment, clauses.Stated(named), substitution, requirement.Scope!, OriginPremiseRule.Input);
                }
            }
        }

        this.AddStatedPremises(environment, binder, SubstitutionOf(binder, requirement.Reference!, default, default) with { Self = requirement.Self }); // Its own binders number its rows' cases too.
        this.AddDeclarationPremises(environment, CollectionsMarshal.AsSpan(this.GivenEvidence(HirTables.Symbol(binder)!, substitution, requirement.Scope!, environment.Use, environment.Comparison)));
        this.AddConformingPremises(environment, requirement.Conformance!);
    }

    // SPEC 8.6.1, 8.6.3, 15.3.3 (the owner's O-820, O-833 (A)): what a conformance's comparisons rest on beside the requirement and the
    // place, which gives its Type's declared clauses (R1): the Origin conditions of its own associated-Type bindings, written or inferred, and of its bound reference's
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
        foreach (var (identity, type) in conformance.AssociatedStorage)
        {
            // SPEC 8.5.4: not a family's, well formed within its domain alone: at the family's own Origins the domain would prove other rows through
            // them. A comparison's Types apply it at their own, and what names none of them is the conformance's (OriginConditions).
            if (this.AssociatedParameters(identity.Symbol.Declaration).Length == 0)
            {
                this.AddTypePremises(environment, type, OriginPremiseRule.Associated);
            }
        }

        var arguments = this.ReferenceOf(conformance).Components;
        for (var i = 0; i < arguments.Count; i++)
        {
            this.AddTypePremises(environment, arguments[i], OriginPremiseRule.Associated);
        }

        if ((this.publishesConditions == true || environment.Comparison.Requirement.Evidence is not null) && this.SelfType(conformance.Type) is var self && this.DeclaredPathAt(conformance, self) is { } declared)
        {
            // Read at the use as another use's conditions are (PathConditions); while the column forms, what it has already for what an implementation takes (TakenEvidence).
            this.AddDeclarationPremises(environment, CollectionsMarshal.AsSpan(this.ColumnsAt(conformance, self, declared, new(environment.Comparison.Scope!, environment.Use, environment.Comparison))));
        }
    }

    // SPEC 15.6.4 step 3, 15.6.1: the relations that a use owes for the Type a declaration writes as `declared`, under `substitution`: the
    // enumeration its calls prove (WellFormedPremises), so what is assumed is what is owed, in the same Semantics cases. A layer that the
    // declaration writes over a slot, a Self or a projection bounds all that these store (WellFormedSubject.Requirement); what they hold
    // inside is no part of what it writes and gives none (PatternPart): it is a condition of whoever put it there.
    private void AddDeclaredPart(OriginPremiseEnvironment environment, BoundType declared, in CallSubstitution substitution, BindingScope scope, OriginPremiseRule rule)
    {
        if (this.DeclaredImage(declared, substitution, scope) is not { } image)
        {
            return;
        }

        foreach (var premise in new WellFormedPremises(this, declared, substitution, image, null, WellFormedSubject.Requirement, null, environment.Use, environment.Comparison))
        {
            this.AddPremise(environment, premise.Value, premise.Substituted, premise.Equality, rule, premise.Cases);
        }
    }

    // A required signature's own well-formedness, its inputs' and its result's, a Function Type's (its result gives its layers alone,
    // DECISIONS R4-M162), and for a definition `binder` the Semantics cases that its calls read each input in (AddOwnerCase). At the
    // requirement's own signature the well-formedness is AddRequirementPremises' alone.
    private void AddRequiredPremises(OriginPremiseEnvironment environment, BoundType? required, Koto? binder, in ComparedRequirement requirement)
    {
        if (required is not { Components: [var inputs, var result] })
        {
            return;
        }

        var stated = binder is not null && ReferenceEquals(binder, requirement.Binder);
        for (var i = 0; i < inputs.Components.Count; i++)
        {
            if (!stated)
            {
                this.AddTypePremises(environment, inputs.Components[i], OriginPremiseRule.Input);
            }

            if (binder is FunctionKoto or PropertyAccessorKoto)
            {
                this.AddOwnerCase(environment, inputs.Components[i]);
            }
        }

        if (!stated)
        {
            this.AddResultPremises(environment, result);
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
            this.CollectInputPremises(written[i], instantiated[i], demanded[i], inference, use, default, null);
        }

        if (produced is not null && expected is not null)
        {
            inference.Source = (ComparisonFailure.ResultStep, null, false);
            this.CollectOriginInference(produced, expected, inference, site, result: true);
        }

        inference.Source = default;
        this.CollectDeclaredRelations(inference, declaringType, pairs);
        if (inference.Binder is FunctionKoto function && CarriesResultPremises(function))
        {
            this.AddResultBounds(function, inference, declaringType, pairs, bound);
        }

        // SPEC 15.6.1, 15.6.4 step 3: where no solution satisfies what the result needs too, the comparison is solved without it and owes it (OweResult).
        return this.SolveComparison(inference, origins, inputs) || (inference.DropResultPremises() && this.SolveComparison(inference, origins, inputs));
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
    // position it kept: that of a Function Type's signature, which the comparison assumes whole. A requirement states no more than it writes
    // (AddRequirementPremises), so a conformance owes the whole input. A failed clause of the input is a failure too (PLAN G1084's input half).
    private ComparisonFailure OweInput(Koto definition, BoundType implementation, BoundType required, int part, Koto use, in CallableInstance comparison)
    {
        var kept = comparison.Requirement.Conformance is null ? required : null;
        return ReferenceEquals(implementation, kept) || !implementation.StoresOrigin ? default
            : this.FirstUnproven(
                ComparisonFailureKind.WellFormedness,
                new(this, implementation, default, implementation, kept, WellFormedSubject.Input, definition, use, comparison),
                use,
                comparison) with { Part = part };
    }

    // Whether the comparison of `actual` with `required` whose row sink is `rows` publishes supplies to it (CallableInstance.Supplies): a value that is no Closure is called in
    // shared mode, as a nested Function Type is, and a call of a Closure needs its own mode.
    private bool Supplies(BoundType required, List<BindingObligation>? rows, BoundType? actual)
        => rows is not null && this.formingBody.IsBody && this.MayStore(required, actual is null ? SemanticsKind.Ref : ClosureDef.Of(actual)?.Receiver ?? SemanticsKind.Ref);

    // SPEC 15.8.2 ("a callable by its contract"), 15.6.4: what a callable that a body converts or hands on relates by this comparison is a source in that body, also where
    // the comparison's premises prove it, so that no row asks it: each relation that holds is published to the comparison's row sink, marked (SupplyOnly), where the
    // required contract may store at all (CallableInstance.Supplies).
    private void PublishSupply(BoundOrigin longer, BoundOrigin shorter, bool equality, Koto use, in CallableInstance comparison, BorrowPattern condition)
    {
        if (comparison is { Supplies: true, Rows: { } rows } && !ReferenceEquals(longer, shorter))
        {
            rows.Add(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, longer, shorter, Equality: equality) { Cases = new(condition), Compared = true, SupplyOnly = true });
        }
    }

    // SPEC 15.3.7, 15.6.1: a whole-contract comparison owes the implementation's declared `clauses`, the conditions it states of
    // its Types' evidence included (StateEvidence), under its solution, each left to the body's rows (LeavesBodyRows, asked first: DECISIONS
    // R7-M516), proven from the premises at `use`, or held by an end that rests (HoldsResting, as in ComparedFit): the comparison's failure for
    // the first that is none of them, substituted, that is no limit, else the first limit (Decides), none where each holds.
    private ComparisonFailure OweClauses(in ComparedContract implementation, ReadOnlySpan<OriginRelation> clauses, Koto use, in CallableInstance comparison)
    {
        var limit = default(ComparisonFailure);
        var pairs = implementation.Pairs;
        foreach (var row in new RelationImages(this, SubstitutionOf(implementation.Definition!, implementation.Declaring, pairs.Types, pairs.Lengths, implementation.Origins, implementation.Inputs!), clauses, use, comparison))
        {
            var condition = RequiredCondition(row.Cases.Fixed);
            if (!this.HoldsInItsCases(row, use, comparison) && (!Holds(row.Longer, row.Shorter, comparison) || (row.Equality && !Holds(row.Shorter, row.Longer, comparison))))
            {
                var kind = this.ComparedRegionLimit(row.Longer, row.Shorter, row.Equality, use, comparison, condition) ? ComparisonFailureKind.Limit : ComparisonFailureKind.Clause;
                if (Decides(new(kind, row.Longer, row.Shorter, row.Equality, comparison) { Clause = row.Syntax }, comparison, ref limit) is { } failure)
                {
                    return failure;
                }
            }

            this.PublishSupply(row.Longer, row.Shorter, row.Equality, use, comparison, condition);

            bool Holds(BoundOrigin longer, BoundOrigin shorter, in CallableInstance comparison)
                => this.LeavesBodyRows(longer, shorter, use, comparison, condition, row.Syntax) || this.ProvesOriginOutlives(longer, shorter, use, this.formingBody, comparison, new(condition)) ||
                    this.HoldsResting(longer, shorter, condition, new ProofLeaf(this, use, this.formingBody, comparison));
        }

        return limit;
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
    // Every row a comparison owes is read here: a definition's inputs and named result, an anonymous implementation's result and a nested
    // comparison's parts (an image part's own well-formedness: its stored relations and its Types' clauses). A row that it leaves to the body says so (WellFormed; a clause's has the clause): it is no fit.
    private ComparisonFailure FirstUnproven(ComparisonFailureKind kind, WellFormedPremises premises, Koto use, in CallableInstance comparison)
    {
        var limit = default(ComparisonFailure);
        foreach (var premise in premises)
        {
            for (var direction = 0; direction < (premise.Equality ? 2 : 1); direction++)
            {
                var (longer, shorter) = direction == 0 ? (premise.Value, premise.Substituted) : (premise.Substituted, premise.Value);
                var start = comparison.Rows?.Count ?? 0;
                if (!this.ComparedFit(longer, shorter, use, comparison, premise.Cases.Fixed, premise.Clause))
                {
                    if (comparison.Scope is { } scope && longer.OwnedType is { Kind: BoundTypeKind.AssociatedProjection } value &&
                        this.HeldSide(this.ContractType(value, scope), this.UndecidedProjection(value, scope, use), scope))
                    {
                        continue; // SPEC 15.2.3, 8.3.3: what a value that is not known yet stores is not known: held, as a side that is the value.
                    }

                    var limited = this.ComparedRegionLimit(longer, shorter, false, use, comparison, premise.Cases.Fixed);
                    if (Decides(new(limited ? ComparisonFailureKind.Limit : kind, longer, shorter, false, comparison), comparison, ref limit) is { } failure)
                    {
                        return failure;
                    }
                }

                for (var i = start; i < comparison.Rows?.Count; i++)
                {
                    comparison.Rows[i] = comparison.Rows[i] with { WellFormed = premise.Clause is null };
                }

                this.PublishSupply(longer, shorter, equality: false, use, comparison, premise.Cases.Fixed);
            }
        }

        return limit;
    }

    // The leaf of every comparison (RelationWalk.OriginFits under a required signature, FirstUnproven, the record's operand): `longer` outlives
    // `shorter` in a comparison where the fit says so (FitOrigin), but for the comparison's own readings (F's ruling of 12-17 02:1x, (b)):
    // - SPEC 15.3.6 ("a meet on the right is never split into separate requirements"; `x outlives a` proves `x outlives (a and b)`): a meet
    //   at the shorter end is the body's row whole (LeavesBodyRows), else proven by the premises alone: by one operand, as the fit reads
    //   it but with no row (CallableInstance.MeetOperand), or whole, by a premise that names the meet (ProvesOriginOutlives);
    // - SPEC 15.3.7: a required per-call Origin at either end relates to another only through the comparison's row (LeavesBodyRows) or the
    //   required signatures' own well-formedness (ProvesOriginOutlives), so no fit bounds an open initializer with it (FitOrigin's
    //   BoundedInitializer); an end that rests on a failed part holds there as in the fit (HoldsResting).
    // - SPEC 15.6.1 (DECISIONS R7-M516, PLAN G2819): each asks LeavesBodyRows first, as FitOrigin does, and the premises decide only a
    //   conjunct that leaves no row.
    // - the ends are read first (OriginAtUse with the comparison): a region read as a meet is that meet, one end for the steps below (15.3.6). A region that a
    //   call fixed is asked before that as the region, which the body's row names (ComparedEnd).
    // - a meet at the longer end is read operand by operand, so each operand meets the two readings above.
    // - a comparison made with the evidence for its requirement's premises takes what that alone proves, a meet at the shorter end whole (Take).
    // Temporary: it goes when FitOrigin reads these so at every comparison with 0 moves. Measured on 12-17: FitOrigin alone as the members'
    // leaf moves OriginRelationDiagnosticTest's def, eq and con (a deferred pair layer's per-call Origin in a result's meet) from
    // UnprovenOriginContract_Kd to a fit that bounds an open initializer.
    private bool ComparedFit(BoundOrigin longer, BoundOrigin shorter, Koto use, in CallableInstance comparison, BorrowPattern condition, Koto? clause)
    {
        var (from, to) = (this.ComparedEnd(longer, use, comparison, condition), this.ComparedEnd(shorter, use, comparison, condition));
        (longer, shorter) = (this.OriginAtUse(from, use, comparison, new(condition)), this.OriginAtUse(to, use, comparison, new(condition)));
        if (ReferenceEquals(from, to) || longer.Kind == OriginKind.Static || ((!ReferenceEquals(from, longer) || !ReferenceEquals(to, shorter)) && this.LeavesBodyRows(from, to, use, comparison, condition, clause)))
        {
            return true;
        }

        if (ReferenceEquals(longer, shorter))
        {
            return true;
        }

        if (comparison.Requirement.Evidence is not null)
        {
            this.Take(new(longer, shorter, false, use, new(condition)), use, comparison);
            return true;
        }

        if (shorter.Kind != OriginKind.Intersection && longer.Kind != OriginKind.Intersection)
        {
            return this.IsRequiredSlot(longer, comparison) || this.IsRequiredSlot(shorter, comparison)
                ? this.LeavesBodyRows(longer, shorter, use, comparison, condition, clause) || this.ProvesOriginOutlives(longer, shorter, use, this.formingBody, comparison, new(condition)) ||
                    this.HoldsResting(longer, shorter, condition, new ProofLeaf(this, use, this.formingBody, comparison))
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

        var operand = comparison with { MeetOperand = true };
        for (var i = 0; i < shorter.Operands.Count; i++)
        {
            if (this.ComparedFit(longer, shorter.Operands[i], use, operand, condition, clause))
            {
                return true;
            }
        }

        return this.ProvesOriginOutlives(longer, shorter, use, this.formingBody, comparison, new(condition));
    }

    // SPEC 15.3.7, 15.6.1 (RR-1 c2 design 1.2, 2.2 step 4): what the implementation `actual`, under its comparison's solution, owes once its
    // members fit (RelationWalk.FunctionFits), in this order: each input's well-formedness, the binder's declared clauses, the result's. A
    // definition's contract owes each input, for a Function Type's where its solve replaced an Origin of the required input (OweInput), its
    // declared clauses (OweClauses), the Types its where clause names and its result premises (OweResult). A function value's owes first its
    // Constraints that name a call Origin (ProveCallOriginClauses), and of the where Types those that name one. A Function Type's owes its
    // parts' own well-formedness (OweSignature). The first failure that is no limit, else the first limit (Decides); default where every
    // row is proven.
    private ComparisonFailure Owe(in ComparedContract implementation, BoundType actual, in CallableInstance comparison, Koto use)
    {
        if (implementation.Definition is not { } function)
        {
            return this.OweSignature(actual, comparison, use);
        }

        var (inputs, required, limit) = (actual.Components[0], comparison.Expected!.Components[0], default(ComparisonFailure));
        var solved = SubstitutionOf(function, implementation.Declaring, implementation.Pairs.Types, implementation.Pairs.Lengths, implementation.Origins, implementation.Inputs!) with { Self = implementation.Pairs.Self };

        // SPEC 15.3.7, 10.5: a function value's clauses that name a call Origin are conditions of its contract, which the premises at the use prove for the solution.
        if (comparison.Requirement.Conformance is null && function is FunctionKoto named && this.ProveCallOriginClauses(named, solved, this.ConstraintScope(use), use) is { } refused)
        {
            return new(ComparisonFailureKind.Constraint, null, null, false, comparison) { Constraint = new(refused) };
        }

        for (var i = 0; i < inputs.Components.Count; i++)
        {
            if (Decides(this.OweInput(function, inputs.Components[i], required.Components[i], i, use, comparison), comparison, ref limit) is { } owed)
            {
                return owed;
            }

            if (comparison.Supplies && inputs.Components[i].FormsRelation)
            {
                // The implementation's body assumes each premise of its input, also one that the required input's own Type proves, which OweInput spares.
                foreach (var premise in new WellFormedPremises(this, inputs.Components[i], default, inputs.Components[i], null, WellFormedSubject.Supplied, function, use, comparison))
                {
                    this.PublishSupply(premise.Value, premise.Substituted, premise.Equality, use, comparison, premise.Cases.Fixed);
                }
            }
        }

        // A conformance is no use of its implementation, so a list still being formed is no limit of it: it is Unknown or needs none (CompareCallableContracts).
        if ((comparison.Requirement.Conformance is null ? this.OwedClauses(function, use) : this.StatedClauses(function)) is { } stated &&
            Decides(this.OweClauses(implementation, stated.Relations, use, comparison), comparison, ref limit) is { } clause)
        {
            return clause;
        }

        if (comparison.Requirement.Evidence is not null)
        {
            _ = this.OweClauses(implementation, CollectionsMarshal.AsSpan(this.SignatureEvidence(function)), use, comparison); // Its clauses too, once the columns stand (StateEvidence).
        }

        // SPEC 8.6.3 (Constraints), 15.3.7, 15.6.1 (PLAN G2485): a conformance's premises prove the Types that its implementation's own where clause
        // names (WhereType) well formed, which its body assumes (AddWherePremises); a call and a Function Item prove them where they are made
        // (RequireWhereTypes), a function value's fit those that name a call Origin.
        if (this.scopes.GetValueOrDefault(function)?.Constraints is { } clauses)
        {
            foreach (var fact in clauses.DirectFacts)
            {
                if (WhereType(fact) is { } type && (comparison.Requirement.Conformance is not null || this.NamesCallOrigin(clauses.Stated(type), function)) &&
                    this.Substitute(clauses.Stated(type), solved) is { } image &&
                    Decides(this.FirstUnproven(ComparisonFailureKind.WhereType, new(this, image, default, image, null, WellFormedSubject.Input, function, use, comparison), use, comparison), comparison, ref limit) is { } unproven)
                {
                    return unproven;
                }
            }
        }

        // SPEC 8.6.1, 8.6.3 (PLAN G3021): so must they prove each condition that its clauses and the block that holds it use as evidence and that the
        // conformance does not publish as its Type's own: as read when its column stood (PartRows), never by which conformances are verified by now.
        foreach (var (requirement, row) in CollectionsMarshal.AsSpan(comparison.Requirement.Conformance?.PlacedConditions))
        {
            if (ReferenceEquals(requirement, comparison.ExpectedBinder) && !this.HoldsInItsCases(row, use, comparison) && !this.ComparedFit(row.Longer, row.Shorter, use, comparison, RequiredCondition(row.Cases.Fixed), row.Syntax))
            {
                if (row.Counted && comparison.Requirement.Conformance!.InheritedFrom is not null)
                {
                    this.heldPairs++; // SPEC 8.6.2: neither proven nor proven to fail (VerifyInheritedConformance).
                    continue;
                }

                return new(ComparisonFailureKind.Clause, row.Longer, row.Shorter, false, comparison) { Clause = row.Syntax };
            }
        }

        return Decides(this.OweResult(function, implementation.Pairs, actual.Components[1], use, comparison), comparison, ref limit) ?? limit;
    }

    // SPEC 8.6.3 (Loans that a caller is not told of): where the contract graph of an implementation (FormContract) passes Loans from one Origin to another, and that of its requirement, which is all that a caller of it
    // has, does not, the first owes to outlive the second. Where the requirement's own graph is past a limit, so is each call of it, and nothing is asked; nor is it where the
    // implementation's is, which no caller of the requirement needs, unless a projection in an input, which has a form at the conformance, hides what lies past the bound.
    private void OweLoans(BoundConformancePath path, in BoundWitness witness)
    {
        var (requirement, function, self) = (witness.Requirement.Declaration, witness.Implementation, this.ConformanceSelf(path));
        var contract = this.EnclosingContractSelf(this.ConstraintScope(requirement))!;
        var asked = this.types.Premises(witness.Requirement, this.types.AsDeclared(witness.Requirement, contract, contract.Symbol!.SelfOf!.Type), null, []);
        var runs = this.types.Premises(function, null, function, []);
        if (asked.State != FlowState.Whole || runs.State != FlowState.Whole)
        {
            var hidden = asked.State == FlowState.Whole && (runs.State == FlowState.Deep || runs.Origins.IsEmpty) && path.IsVerified &&
                Enumerable.Range(0, asked.Inputs).Any(i => Array.Exists(this.Positions(asked.Type(i)).ToArray(), x => x.Naming is { } part && !this.RequirementPart(part, path, path.Scope, self).IsAbstractType));
            _ = hidden ? this.RecordNumbered(path.Use, BindingRequirement.Unsupported, []) : null;
            return;
        }

        var copies = this.CopiesIn(new(path.Scope, []));
        var (told, passed) = (this.LoansOf(asked, x => copies.Copy(this.RequirementPart(x, path, path.Scope, self))), this.LoansOf(runs, copies.Copy));
        var places = new List<(short Asked, short Runs, bool Given, bool Left, BoundOrigin[] Named)>();
        for (var i = 0; i <= asked.Inputs; i++)
        {
            var at = i < asked.Inputs ? i : ContractFlow.Result;
            this.placePairs.Clear();
            _ = this.PairPositions(asked.Type(at), runs.Type(at), behind: false, this.placePairs);
            foreach (var (x, y) in this.placePairs)
            {
                // What stands in a projection's Type at an Origin that the projection names is beside the projection itself.
                if (this.Positions(asked.Type(at))[x].Naming is null && asked.Nodes(at)[x] is >= 0 and var node && runs.Nodes(at)[y] is >= 0 and var there &&
                    runs.Origins[there] is { Kind: not OriginKind.Static } origin && (origin.OwnedType is not { } part || this.types.Carries(part, function)))
                {
                    // What the call leaves shows in its result, and in an input past an exclusive layer. A projection in the result has what the result has at each Origin that it names; no other part of it does.
                    places.Add((node, there, at >= 0, runs.Exit(at, y) && (at < 0 || this.Positions(runs.Type(at))[y].ExclusiveLayers > 0), at >= 0 ? [] : [.. this.NamedOrigins(asked.Origins[node].OwnedType)]));
                }
            }
        }

        foreach (var from in places)
        {
            foreach (var to in places)
            {
                if (from.Given && to.Left && from.Runs != to.Runs && runs.Has(passed, from.Runs, to.Runs) && !asked.Has(told, from.Asked, to.Asked) &&
                    !Array.Exists(to.Named, x => asked.Node(x) is >= 0 and var named && asked.Has(told, from.Asked, named)))
                {
                    var owed = this.ContractFact(path.Use, new(ComparisonFailureKind.Loans, runs.Origins[from.Runs], runs.Origins[to.Runs], false, default), path.Use);
                    this.RecordNumbered(path.Use, BindingRequirement.IncompatibleImplementation, [new(ProblemFactKind.Related, this.FactSite(requirement), 1), this.OriginFact(path.Use, new(null, owed))]);
                    return;
                }
            }
        }
    }

    // Whether an input of a requirement may hide what passes Loans on: by a projection that stands at an Origin of its own, or by a Type parameter of its own that a clause of it makes one. What the Type of a result
    // alone holds the implementation's body has made, whose own relations are proven.
    private bool HidesLoans(FunctionKoto requirement)
    {
        var hides = false;
        if (this.scopes.GetValueOrDefault(requirement)?.Constraints is { HasTypeIdentity: true } clauses)
        {
            foreach (var fact in clauses.DirectFacts)
            {
                hides |= fact.Kind == ConstraintKind.TypeIdentity && (Names(fact.Subject) || Names(fact.RequiredType));
            }
        }

        for (var i = 0; !hides && i < requirement.Parameters.Count; i++)
        {
            hides = Names(CallableCore(this.ParameterOf(new FnSig(requirement), i)));
        }

        return hides;

        static bool Names(BoundType? type) => type is { CarriesOrigin: true, HasAbstractPart: true };
    }

    // Where a Loan at each node of a contract may stand after a call for one who does not see what runs, whatever the call decides: by the graph; by each callable of which it does not know the contract, the
    // requirement itself among them; and from an Origin that an abstract part names, at which the call leaves something, in that part. Of a part that a caller may know to be Copy it has another one, in which nothing
    // stands that comes to such an Origin.
    private ulong[] LoansOf(ContractFlow flow, Predicate<BoundType> copy)
    {
        _ = this.types.Handed(flow);
        var (groups, linked) = (new List<ulong>(flow.StatedUnseen.ToArray()), flow.Closed(flow.Links ?? flow.Rows, flow.StatedUnseen));
        flow.AddItself(groups, (from, to) => flow.Has(linked, from, to));
        for (var i = 0; i < flow.Inputs; i++)
        {
            for (var at = 0; at < flow.Nodes(i).Length; at++)
            {
                if (this.Positions(flow.Type(i))[at].Naming is { } part && flow.Nodes(i)[at] is >= 0 and var named)
                {
                    var (into, copied) = (flow.Node(this.OwnedOrigin(part)!), copy(part));
                    for (var start = 0; copied && start < groups.Count; start += flow.GroupWords)
                    {
                        groups[start + (named >> 6)] &= (groups[start + (2 * flow.Words) + (into >> 6)] & (1UL << into)) != 0 ? ~(1UL << named) : ulong.MaxValue;
                    }

                    groups.AddRange(!copied && flow.Exit(i, at) ? flow.GroupOf([named], [], [(short)into]) : []);
                }
            }
        }

        return flow.Closed(flow.Rows, groups.ToArray());
    }

    // RR-1 c2 design 1.2, 2.3: a root comparison after its solve (ContractFits, CompareCallableContracts): the walk's Function arm fits the
    // members and owes the rows (RelationWalk.Compare), and its verdict is the comparison's token. SPEC 15.3.6, 8.3.3: a verdict that may
    // rest on a held pair read since the root's `heldMark` (RestsOnHeld) is Unknown with no failure of its own (Rests): a pass. A
    // held part leaves no failure and is Unknown too; any other failure refutes, a clause's too: its own bounds are in the solve
    // (CollectDeclaredRelations), so the bounds of a held part would never satisfy it.
    private OwedContract CompareContracts(in ComparedContract implementation, in CallableInstance comparison, Koto use, OriginPart part, int heldMark)
    {
        var walk = new RelationWalk(this, this, use, part);
        if (walk.Compare(implementation, comparison))
        {
            return this.heldPairs != heldMark ? OwedContract.Rests : OwedContract.Proven;
        }

        var failure = walk.Failure;
        return failure.Kind == ComparisonFailureKind.None ? OwedContract.Rests : new OwedContract(ConstraintProof.Refuted, failure);
    }

    // SPEC 15.3.6: a root comparison whose solve found no solution (Bound): Unknown with no failure where the solve read a held pair since
    // `heldMark` (no candidate and no conflict rests on one) or published no failure (a solve that does not converge exits with Kind None,
    // read as Unknown: PLAN G2394), else refuted at its first unsatisfied bound (OriginInference.Failure).
    private OwedContract Unsolved(int heldMark, in ComparisonFailure failure)
        => this.heldPairs != heldMark || failure.Kind == ComparisonFailureKind.None ? OwedContract.Rests : new OwedContract(ConstraintProof.Refuted, failure);

    // RR-1 c2 design 1.2: a root comparison's verdict (CompareContracts, Unsolved), which its publisher reads in place of a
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

        // Nothing is left unproven: the walk's verdict, and that of a comparison not judged beside its conformance's own limit (CompareCallableContracts).
        internal static readonly OwedContract Proven = new OwedContract(ConstraintProof.Proven, default);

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
    }
}
