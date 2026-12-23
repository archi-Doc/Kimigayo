// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 15.3.7, 15.6.1, 15.6.4 step 3: a signature's intrinsic well-formedness (every Origin stored below a borrow layer outlives that
// layer's Origin, and its Types' own clauses hold), with the Types its where clause names (RequireWhereTypes), is a premise of its
// definition and an obligation at each use. For the
// result, a relation that the callee's inputs and declared relations already prove needs no premise; only the others, which the
// definition would otherwise fail, are carried to the uses: each call solves its Origins with them and proves them for its substituted
// result, and a function reference or a conformance proves them from the required contract. Every input relation is a premise, so each
// is carried: each call shortens its solution with them and judges them at each filled slot by what its position contributes
// (Contribution, the evidence walk's fact: Evidence where its instantiation replaced an Origin, a Signature position at every
// position but inside a slot's solution, which its contributor proves), and a whole-contract comparison proves them where its solve
// replaced a required Origin. One enumeration serves both (WellFormedPremises); each entry here consumes it.
public sealed partial class Binding
{
    // SPEC 15.3.7, 10.7, 15.3.6: the contract comparison of a callable definition, a Function Item's or an anonymous function's (a
    // Closure Type's, board D-822): only the implementation's instantiable call Origins are solved, all together, including an Item's
    // named and result-only universals and every per-call Origin of a direct borrowed input, against the required contract, under the
    // use's premises (DECISIONS BU-93), also for an Item without own Origins, whose signature may name a fixed Origin of an enclosing
    // function (SPEC 15.3.4). Repeated invariant occurrences and declared conditions constrain the same solution. A required signature
    // over an open evidence region (SPEC 10.8) is compared the same way, under the same premises, row sink and well-formedness proof, for
    // both definitions (board D-822's B1: no premise-free known-signature comparison beside it). None of its readers reads the definition's
    // signature verdict, so every part is compared, one that failed where written too (no wildcard; DECISIONS Q13 rule W, ContractFits).
    internal OwedContract DefinitionContractFits(BoundType item, BoundType required, Koto use, List<BindingObligation>? rows)
    {
        if (item.Kind is not (BoundTypeKind.FunctionItem or BoundTypeKind.Closure) || item.Symbol is not { Declaration: FunctionKoto function } symbol)
        {
            return OwedContract.Refused; // A shape no walk decided fails on its own (OE-419).
        }

        if (required is not { Kind: BoundTypeKind.Function, Components.Count: 2 } ||
            (ReferenceEquals(required.Components[0], BoundType.Unit) ? 0 : required.Components[0].Components.Count) != function.Parameters.Count)
        {
            return OwedContract.Refused;
        }

        var origins = this.originScratch.Rent(function.Origins.Count);
        var inputCount = InputOriginCount(function);
        var inputs = this.originScratch.Rent(inputCount);
        Array.Clear(origins, 0, function.Origins.Count);
        Array.Clear(inputs, 0, inputCount);
        try
        {
            return this.ContractFits(use, symbol, this.ContractComparison(required, rows, item), null, item, null, default, origins, inputs, 0);
        }
        finally
        {
            this.originScratch.Return(inputs, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }
    }

    // With `discover`, a signature Origin that no bound mentions yet is known too, and becomes a variable (BoundOrigins).
    private static bool KnownToInference(OriginInference inference, BoundOrigin origin, bool discover = true)
    {
        if (origin.IsOwned)
        {
            return true; // An abstract Type's owned atom is a fixed Origin of its declaring scope in every call (SPEC 15.2.3; PLAN G2134).
        }

        if (origin is { Kind: OriginKind.Input, Binder: FunctionTypeKoto, IsRigid: false } && !ReferenceEquals(origin.Binder, inference.Binder))
        {
            return false; // A nested Function Type's declared per-call input is bound by that Type, never by this solve (SPEC 15.3.4).
        }

        if (origin is { Kind: OriginKind.Parameter, Slot: < 0 })
        {
            return false; // A pair's outer Origin `o` is bound by its Type argument, never solved by a call (SPEC 8.1.1).
        }

        if (!origin.IsRigid && ReferenceEquals(origin.Binder, inference.Binder) && origin.Kind is OriginKind.Parameter or OriginKind.Input)
        {
            if (origin.Kind == OriginKind.Parameter && discover)
            {
                return true; // A signature Origin, also a result-only one, is solved as under a declared relation (Discover).
            }

            for (var i = 0; i < inference.Variables.Count; i++)
            {
                if (ReferenceEquals(inference.Variables[i].Origin, origin))
                {
                    return true;
                }
            }

            return false;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (!KnownToInference(inference, origin.Operands[i], discover))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 15.3.7, 15.6.1, 11.5 (PLAN G214): the result a definition assumes well formed in its body (R3, ExtractOriginPremises) and each
    // use proves for its instantiation (RequireResultPremises): a named function's other than a constructor's, and a getter's, since a
    // custom, computed or Contract `get` produces a function result. A getter is that definition as its accessor syntax, whose result a
    // computed or requirement Property's header is (HeaderGetter), and as the execution view each read calls (AccessorFunction).
    private static BoundType? AssumedResult(Koto definition) => !AssumesResult(definition) ? null : definition switch
    {
        FunctionKoto function when HirTables.Symbol(function) is { Type: { } result } => result,
        PropertyAccessorKoto { Parent: PropertyKoto property } when HirTables.Symbol(property) is { Property.Getter.Result: { } result } => result,
        _ => null,
    };

    // The definitions that assume their result well formed (AssumedResult's set), also while their result Type is being formed. A Closure's
    // is not one: its written result is judged where it is written (DECISIONS R4-M162), and a relation an inferred one needs of the
    // Closure's call result Origin, which no clause can name, is each call's (ValueCallResult, R7-M307).
    private static bool AssumesResult(Koto definition)
        => definition is FunctionKoto { IsAnonymous: false, IsConstructor: false } or PropertyAccessorKoto { AccessorKind: PropertyAccessorKind.Get, Parent: PropertyKoto };

    // The definition a call's callee stands for: a getter's accessor syntax for its execution view (its inputs and its own clauses are
    // there), else the function itself.
    private static Koto CalleeDefinition(FunctionKoto function) => (Koto?)HirTables.Accessor(function)?.Declaration ?? function;

    // A premise as a row of the forming body at `at`: a Type's declared clause, or a borrow layer's stored relation (WellFormed).
    private static BindingObligation WellFormedRow(in WellFormedPremise premise, Koto at)
        => new(BindingObligationKind.OriginOutlives, at, BindingDeadline.BodyOrigins, null, premise.Value, premise.Substituted, Equality: premise.Equality, Clause: premise.Clause, WellFormed: premise.Clause is null, Condition: premise.Condition) { FixedBinders = premise.FixedBinders };

    // A Type's declared clause as a row of the forming body at `use`, the site that forms the Type.
    private static BindingObligation ClauseRow(Koto use, in OriginRelation clause)
        => new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, clause.Longer, clause.Shorter, Equality: clause.Equality, Clause: clause.Syntax, Condition: RequiredCondition(clause.Condition)) { FixedBinders = clause.FixedBinders, OnOpenPath = clause.OnOpenPath };

    private static bool CarriesResultPremises(FunctionKoto function) => AssumedResult(CalleeDefinition(function)) is { StoresOrigin: true };

    // SPEC 15.6.5, 15.6.4 step 3 (RS-6h c3): a result premise bounds the call's solve only in its cases stated in the call's terms, which
    // the walk under the call's binding (`frame`) gives. The callee's own walk states a Condition and a Type parameter's owned atom in the
    // callee's terms, so there neither a conditional premise nor one over an atom bounds the solve, and the selected call's obligation
    // (FormResultPremises) keeps it.
    private static bool BoundsCallSolve(in WellFormedPremise premise, BoundType? frame)
        => frame is not null || (premise.Condition.IsNone && !HoldsOwnedAtom(premise.Value) && !HoldsOwnedAtom(premise.Substituted));

    // SPEC 15.3.4: whether a Function Type the solution holds binds `origin`, an end of a relation of a slot's solution: one of its own per-call
    // inputs; a meet, where it binds every operand.
    private static bool BoundBySignature(BoundOrigin origin)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (!BoundBySignature(origin.Operands[i]))
            {
                return false;
            }
        }

        return origin.Operands.Count != 0 || origin is { Kind: OriginKind.Input, IsRigid: false, Binder: FunctionTypeKoto };
    }

    // As CollectDeclaredRelations does for a declared relation, a result premise's relation is a bound, and a signature Origin becomes a
    // variable, also a result-only one; an input's relation shortens only Origins that the call already solves (OriginInference.WellFormed);
    // both in the Semantics cases `cases` that require them. A relation over an Origin that this inference does not solve is no bound,
    // and one the call's input premises carry in the same cases is read once, as theirs (OriginInference.CarriesInput; SPEC 15.6.4 step 3).
    // An own end (CallBound) is the call's: known, never discovered, and substituted only where it names one of the call's slot variables.
    private void BoundOrigins(OriginInference inference, (BoundOrigin Longer, bool LongerOwn, BoundOrigin Shorter, bool ShorterOwn) bound, bool result, (BorrowPattern Condition, BorrowPattern FixedBinders) cases = default)
    {
        var (longer, shorter) = (bound.Longer, bound.Shorter);
        if (HeldAlone(longer, shorter) || (!bound.LongerOwn && !KnownToInference(inference, longer, result)) ||
            (!bound.ShorterOwn && !KnownToInference(inference, shorter, result)))
        {
            return;
        }

        if (inference.CarriesInput(longer, shorter, cases))
        {
            return;
        }

        var longerVariable = !bound.LongerOwn || inference.NamesSlotVariable(longer) || this.AtomNamesVariable(inference, longer);
        if (!result)
        {
            // An owned atom is a fixed Origin of the use (DECISIONS R7-M422): its input premise in some cases is no case limit of a call
            // region; the selected call's row judges it in its cases (RequireInputPremises).
            if (cases.Condition.IsNone || !HoldsOwnedAtom(longer))
            {
                inference.WellFormed.Add((longer, shorter, longerVariable, cases));
                inference.Conditional |= !cases.Condition.IsNone;
            }

            return;
        }

        if (!bound.LongerOwn)
        {
            inference.Discover(longer, 0);
        }

        this.DiscoverAtom(inference, longer);

        if (!bound.ShorterOwn)
        {
            inference.Discover(shorter, 0);
        }

        inference.Add(longer, shorter, longerVariable, !bound.ShorterOwn || inference.NamesSlotVariable(shorter), cases.Condition);
    }

    // SPEC 15.6.4 step 3, 15.3.6 (PLAN G2130, G2105): a premise as a call's solve bounds it. A pattern end (Longer, Outer: the callee's
    // terms) is the call's through `owner`, a member's declaring occurrence (AtCall); an own end, read inside a slot's solution (Value,
    // Substituted: no pattern end), is the call's own Origin, which in recursion is the same object as the callee's; inside a bound
    // projection the stored end is the callee's where the projection names it (WellFormedPremise.Stored). A pattern end naming a Type
    // parameter's owned atom is the callee's atom, which no substitution maps (OwnedMeet maps it only at the use: G2134's design §10, the
    // call's fixed bound), so the call reads its own end there.
    private (BoundOrigin Longer, bool LongerOwn, BoundOrigin Shorter, bool ShorterOwn) CallBound(in WellFormedPremise premise, BoundType? owner)
        => (premise.Stored is { } longer && !HoldsOwnedAtom(longer) ? this.AtCall(longer, owner) : premise.Value, premise.Stored is null || HoldsOwnedAtom(premise.Stored),
            premise.Outer is { } outer && !HoldsOwnedAtom(outer) ? this.AtCall(outer, owner) : premise.Substituted, premise.Outer is null || HoldsOwnedAtom(premise.Outer));

    // A pattern end of a result premise as a member's call sees it: the container's stored Origins are the receiver Type `owner`'s
    // arguments, and a pair's `o` its Type argument's slot, as the call's declared relations are (FormCallClauses).
    private BoundOrigin AtCall(BoundOrigin end, BoundType? owner)
        => owner?.Symbol is not { } container ? end
            : this.SubstituteStoredOrigin(end, container.Declaration, (BoundOrigin[])owner.OriginArguments, types: (BoundType[])owner.Components);

    // SPEC 8.2.3, 15.6.4 (PLAN G2414): whether an atom's projection names a variable of the solve, itself or as a meet's operand.
    private bool AtomNamesVariable(OriginInference inference, BoundOrigin origin)
    {
        if (origin.Projection is { } projection)
        {
            foreach (var node in this.SummaryOf(projection).Nodes)
            {
                if (inference.NamesVariable(node))
                {
                    return true;
                }
            }
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.AtomNamesVariable(inference, origin.Operands[i]))
            {
                return true;
            }
        }

        return false;
    }

    // The variables that an atom names, itself or as a meet's operand, as the solve's own (OriginInference.Discover).
    private void DiscoverAtom(OriginInference inference, BoundOrigin origin)
    {
        if (origin.Projection is { } projection)
        {
            foreach (var node in this.SummaryOf(projection).Nodes)
            {
                inference.Discover(node, 0);
            }
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            this.DiscoverAtom(inference, origin.Operands[i]);
        }
    }

    // SPEC 15.6.4 steps 1-4: a call's fresh Origins satisfy what its callee's result needs to be well formed, its layers' premises and its
    // Types' clauses, where a solution does, so a result over body-local borrows is bounded by every Origin it holds. Otherwise the call is
    // solved without them and the obligation at the selected call reports the relation; a premise never decides applicability (SPEC
    // 15.6.1). With `select`, candidate applicability, the solve without them judges no bound either (SolveOriginInference). The callee is the inference's binder: a function, or an enum
    // (a Case construction, SolveCallOrigins), which carries none.
    // Their clauses stay in OriginInference.StaticClauses (AddPremiseClause) without the bounds: a clause fixes its ends whether or not the
    // premise bounds the solve (SPEC 15.3.6), and one added again closes the same.
    // A call's result premises are read under its binding (R7-M354): `pairs` beside `frame`, the callee's result under the call's Type slots
    // (a value call's, its Function Item's; a comparison's, its implementation's, under which its rows are read too, so each row has its
    // bound); a call whose frame a slot leaves unformed passes none (the callee's own walk).
    private bool SolveCallOriginInference(
        OriginInference inference,
        Span<BoundOrigin> origins,
        Span<BoundOrigin> inputs,
        Span<BoundOrigin> slotValues,
        BoundType? declaringType,
        in CallSubstitution pairs,
        BoundType? frame,
        bool select = false)
    {
        if (inference.Binder is not FunctionKoto function || !CarriesResultPremises(function))
        {
            return this.SolveOriginInference(inference, origins, inputs, slotValues, select);
        }

        this.RemoveResultBounds(function, inference, declaringType, pairs, frame); // Left by an earlier pass or the opening's (AddResultBounds).
        var count = inference.Bounds.Count;
        var variables = inference.Variables.Count;
        this.AddResultBounds(function, inference, declaringType, pairs, frame);
        if (inference.Bounds.Count != count)
        {
            if (this.SolveOriginInference(inference, origins, inputs, slotValues))
            {
                return true;
            }

            this.RemoveResultBounds(function, inference, declaringType, pairs, frame);
            // The result-only Origins they discovered; none where the opening's AddResultBounds discovered them first (SolveLate, the
            // value call), which stay without a bound, so open (SPEC 15.3.6).
            inference.Variables.RemoveRange(variables, inference.Variables.Count - variables);
        }

        return this.SolveOriginInference(inference, origins, inputs, slotValues, select);
    }

    // SPEC 15.6.4 step 3, 8.15.2 (PLAN G1945; DECISIONS R7-M358): the result premises of `function` as bounds of a call's solve (BoundsCallSolve,
    // BoundOrigins), among the run's bounds that its opening reads (CollectCaseLimits): a call adds them before it opens, as its inputs'
    // premises and declared relations, so an Origin that a result premise limits only in some cases opens for its case limits and each case
    // reads its own (R7-M256); its solve adds them again (SolveCallOriginInference). A whole-contract comparison's solve reads them in that
    // comparison (OriginInference.Comparison), as its proofs do (OweResult).
    private void AddResultBounds(FunctionKoto function, OriginInference inference, BoundType? declaringType, in CallSubstitution pairs, BoundType? frame)
    {
        var type = HirTables.Symbol(function)!.Type!;
        foreach (var premise in new WellFormedPremises(this, type, frame is null ? default : pairs, frame ?? type, null, WellFormedSubject.Bounds, CalleeDefinition(function), inference.Use, inference.Comparison))
        {
            if (BoundsCallSolve(premise, frame))
            {
                var bound = this.CallBound(premise, declaringType);
                this.BoundOrigins(inference, bound, result: premise.Rule != OriginPremiseRule.Evidence, premise.Cases); // A conformance's condition shortens, as an input's, and never fails the solve.
                AddPremiseClause(inference, premise, bound);
            }
        }
    }

    // The bounds the result premises of `function` added to a call's inference, removed again. A premise equal to a declared relation,
    // collected before it (CollectDeclaredRelations), added nothing (OriginInference.Add): that bound is the clause's and stays. Read as
    // the solve read them (the same walk, BoundsCallSolve, CarriesInput, CallBound and flags), each by its ends and Condition: Add keeps
    // bounds with the same ends apart by Condition, and widens one to a premise's cases.
    private void RemoveResultBounds(FunctionKoto function, OriginInference inference, BoundType? declaringType, in CallSubstitution pairs, BoundType? frame)
    {
        var type = HirTables.Symbol(function)!.Type!;
        foreach (var premise in new WellFormedPremises(this, type, frame is null ? default : pairs, frame ?? type, null, WellFormedSubject.Bounds, CalleeDefinition(function), inference.Use, inference.Comparison))
        {
            var (longer, longerOwn, shorter, shorterOwn) = this.CallBound(premise, declaringType);
            var ends = (longer, shorter, !longerOwn || inference.NamesSlotVariable(longer) || this.AtomNamesVariable(inference, longer), !shorterOwn || inference.NamesSlotVariable(shorter));
            var index = BoundsCallSolve(premise, frame) && !inference.CarriesInput(longer, shorter, premise.Cases) ? inference.IndexOf(ends) : -1;
            while (index >= 0 && inference.Bounds[index].Condition != premise.Condition)
            {
                index = inference.IndexOf(ends, index + 1);
            }

            if (index >= 0 && inference.Bounds[index].Clause is null)
            {
                inference.Bounds.RemoveAt(index);
            }
        }
    }

    // SPEC 15.3.7: the selected call's obligations for its substituted result (FormResultPremises), where its callee's definition assumes
    // them.
    private void RequireResultPremises(FunctionKoto function, BoundType result, Koto use, in CallSubstitution pairs)
    {
        if (CarriesResultPremises(function))
        {
            this.FormResultPremises(function, HirTables.Symbol(function)!.Type!, result, use, pairs);
        }
    }

    // SPEC 15.3.7, 15.6.4 step 3: what a call's result, `result` for the callee's `pattern`, needs to be well formed, each relation as the
    // call's obligation; SPEC 15.3.3 (J2, PLAN G936): with them the clauses of the result's Types that are the body's relations, down
    // to its slots, as rows of the call (RequireClause), which A5 judges with the call's other rows (FormBodyRelation). Its callers:
    // RequireResultPremises, and a value call whose result names its Closure's call result Origin (ValueCallResult).
    private void FormResultPremises(FunctionKoto function, BoundType pattern, BoundType result, Koto use, in CallSubstitution pairs)
    {
        var definition = CalleeDefinition(function);
        foreach (var premise in new WellFormedPremises(this, pattern, pairs, result, null, WellFormedSubject.CallResult, AssumesResult(definition) ? definition : null, use, default))
        {
            if (premise.Clause is { } clause)
            {
                this.RequireClause(use, new(premise.Value, premise.Substituted, premise.Equality, clause, premise.Condition, premise.Rule, premise.FixedBinders) { OnOpenPath = premise.OnOpenPath }, stated: false);
            }
            else
            {
                this.RequireResultOutlives(premise.Type, premise.Value, premise.Substituted, use, premise.Condition);
            }
        }
    }

    // SPEC 15.6.1, 15.6.4 step 3 (PLAN G2225, G2342; RR-2 C1's rulings 44 and 48): the Type a call infers for each of its own Type slots is
    // owed at the call, `use`, once, however its signature holds the slot, unless a Type that was itself owed gives or states it
    // (GivesSolution, StatesSolution): the premise walks stop at a slot, and a nested signature's input is that signature's own premise
    // (15.3.4). Its callers: a construction that forms its Type, and a selected call after its regions are fixed (FixCallRegions), as its
    // other owed conditions (OweEvidence), so each row is checked against the fixed solution and fixes no region (SPEC 15.3.6, 10.8). Each
    // row reads the solution after the call's one solve: an evidence Function Type's per-call Origin is there the value of the call's
    // variable for it (EvidenceVariable), or the call's region where it had no candidate, which keeps the row; the rows bound no variable
    // of the solve. A row whose end is a per-call input of a Function Type the solution holds is that Type's own premise
    // (BoundBySignature).
    // SPEC 15.3.4 (PLAN G3121): so is the result of each nested signature in it (PublishedTypes), which the call alone formed, less what the premises
    // there and the inputs around that result give: a comparison with the solution assumes it (AddRequiredPremises), and no argument's walk enters it.
    private void RequireSlotSolutions(in SlotSolution solution, Koto use)
    {
        for (var i = 0; i < CallOwnSlots(solution.Binder).Count; i++)
        {
            if (solution.Types[i] is not { FormsRelation: true } solved || this.GivesSolution(solution, i))
            {
                continue;
            }

            var stated = this.StatesSolution(solution, i);
            if (stated && !solution.Frame.BindsDistinctTypes(i) && ReferenceEquals(solution.Frame.Bindings(i)?.Type, solved))
            {
                continue; // Its one contributor's Type as it is, each nested result owed where that was formed.
            }

            var parts = this.PublishedTypes(solved, null); // The whole is the first.
            for (var p = stated ? 1 : 0; p < parts.Count; p++)
            {
                this.RequireFormation(parts[p].Type, parts[p].Inputs, use, nested: p > 0);
            }
        }
    }

    // What `part` of a solution needs to be well formed, as the call's obligations at `use`: the whole, or a nested signature's result under the
    // `inputs` of the signatures around it. A formation proof reads the whole (RequireClause) and enters no signature, so each clause of a
    // `nested` part is a row, one between fixed Origins too.
    private void RequireFormation(BoundType part, BoundType? inputs, Koto use, bool nested)
    {
        var around = new CallableInstance(inputs, null, null);
        foreach (var premise in new WellFormedPremises(this, part, default, part, null, WellFormedSubject.CallResult, null, use, around))
        {
            if (inputs is null ? BoundBySignature(premise.Value) || BoundBySignature(premise.Substituted)
                : Given(premise.Value, premise.Substituted, premise) && (!premise.Equality || Given(premise.Substituted, premise.Value, premise)))
            {
                continue;
            }

            if (premise.Clause is { } clause)
            {
                var relation = new OriginRelation(premise.Value, premise.Substituted, premise.Equality, clause, premise.Condition, premise.Rule, premise.FixedBinders) { OnOpenPath = premise.OnOpenPath };
                if (nested)
                {
                    this.FormBodyRelation(ClauseRow(use, relation));
                }
                else
                {
                    this.RequireClause(use, relation, stated: false);
                }
            }
            else
            {
                this.RequireResultOutlives(premise.Type, premise.Value, premise.Substituted, use, premise.Condition);
            }
        }

        bool Given(BoundOrigin longer, BoundOrigin shorter, in WellFormedPremise premise)
            => this.ProvesOriginOutlives(longer, shorter, use, this.formingBody, around, premise.Condition, fixedBinders: premise.FixedBinders);
    }

    // Whether the solution of the slot is the Type that the expected result gave, where the judge proves the two identical (SlotFrame.ExpectedTypes;
    // SPEC 8.2.3, its Origins included), or a Type fixed before any evidence: each is owed, with its nested results, where it is written. The seeding of
    // an inferred construction's frame does not say the latter: it is fixed at the Type the call itself formed (ValidateFixedConstruction).
    private bool GivesSolution(in SlotSolution solution, int slot)
    {
        var frame = solution.Frame;
        return (frame.Types[slot] is { } solved && frame.ExpectedTypes[slot] is { } expected && this.IdentityProven(solved, expected, solution.Scope, out _)) ||
            (frame.FixedTypes[slot] is not null && !frame.OpenMarks[slot] && !(solution.Constructor && this.InfersConstruction(solution.Call)));
    }

    // SPEC 15.6.1: whether a Type that was itself owed states the solution of a call's own Type slot `slot`, the one place that names the
    // contributors which do. Every other one owes: a nested signature's input or result (an anonymous function's header, a Function Type's,
    // a Callable bound's), since its inputs are that signature's own premises (SPEC 15.3.4), a default, and a part that takes its Type from the
    // parameter, its completion at a re-trial included (OwnContribution). The contributor beside those of GivesSolution: an input with a Type of
    // its own that holds the slot (HoldsSlot), whose walk goes on over the solution, but into no nested signature, and judges each Origin that the
    // fit replaced (RequireInputPremises), and which was owed where it was formed.
    private bool StatesSolution(in SlotSolution solution, int slot)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        var states = false;
        for (var i = 0; i < solution.Rows.Length && !states; i++)
        {
            this.ChildGroup(solution, i, out var start, out var end);
            states = start == end && this.StatesSlot(solution.Rows[i], solution.SlotOwner, slot, query);
            for (var j = start; j < end && !states; j++)
            {
                states = this.IsLeaf(solution.ChildSlice[0], j, end) && this.StatesSlot(this.childRows[j], solution.SlotOwner, slot, query);
            }
        }

        this.visitedParts.End(query);
        return states;
    }

    private bool StatesSlot(in PositionRow row, Koto owner, int slot, uint query)
        => BoundTypeOf(row.Part) is not null && this.OwnContribution(Core(row.Part)) == Contribution.Evidence &&
            row.Pattern is { } pattern && this.HoldsSlot(pattern, owner, slot, query);

    // SPEC 15.3.3, 15.6.1, 15.6.4 step 3 (DECISIONS R7-M318, PLAN G2002): the clauses of `formed` that are relations of the forming body, as
    // rows at `use`, the site that forms the Type there: a construction (a constructor's call, an Enum Case, a Dictionary literal), an associated
    // application or a Type that stands in a projection. A clause is a premise of its definition alone, so no callee states it.
    // `stated`: no callee's body assumes them there (BindingObligation.Stated).
    private void FormOwnClauses(BoundType formed, Koto use, bool stated)
    {
        var cursor = this.OwedClauses(formed, use, stated);
        while (this.NextClause(formed, ref cursor, use, default, out var clause))
        {
            this.RequireClause(use, clause, stated);
        }
    }

    // SPEC 15.6.1, 15.6.5 (PLAN G3020): the clauses of the Type that the occurrence `use` of a body's expression writes, once every Origin of
    // it is bound: a path that leaves slots open forms no Type, and the construction that solves them does. The occurrence owes each, one
    // between fixed Origins too: a formation proof reads a written Type under a call's method alone, and the readers of a value of the
    // Type take it as well formed, a Closure that captures one (AddReceiverPremises) and a call whose argument it is (RequireInputPremises).
    private void FormWrittenClauses(BoundType formed, Koto use)
    {
        if (this.formingBody.IsBody)
        {
            var cursor = this.OwedClauses(formed, use, stated: true);
            while (this.NextClause(formed, ref cursor, use, default, out var clause))
            {
                this.FormBodyRelation(ClauseRow(use, clause) with { Stated = true });
            }
        }
    }

    // Those of a Type that stands in a projection (TypeBindingContext.Projected): the relations of the body and the conditions of the
    // conformances that it uses (RequireClause). A clause between fixed Origins is asked under a call's method only
    // (ValidateExpressionProjectionInputs), PLAN G3020's limit until a signature's projection is a premise of its body: no Type of a value
    // holds it, so no reader trusts it.
    private void FormProjectedClauses(BoundType formed, Koto use)
    {
        if (this.formingBody.IsBody)
        {
            this.FormOwnClauses(formed, use, stated: true);
        }
    }

    // A Type's clause at the site `use` that forms the Type, where a formation proof reads the Type too: a row of the body where it is a
    // relation of the body (ConstrainsRegions: an end is a region, a finite Origin or an anchor of it), which that proof leaves exactly
    // (CheckTypeOriginRelations). The sites: a selected call's result (FormResultPremises), a construction (FormOwnClauses) and a Type that
    // stands in a projection (FormProjectedClauses). Every clause is a row of the other sites: a written occurrence's
    // (FormWrittenClauses), of a path the node that forms its Type alone; an input's (RequireInputPremises), a written Type's of a local
    // or a nested result (AddTypeClauseObligations), an inferred nested result's (RequireFormation) and an inferred binding's (PLAN G1995).
    // Every other Type of a body holds its Origins through one of these, so no derived position asks again. A conformance's condition is no
    // formation proof's (it takes no part in applicability; SPEC 8.6.1), so it is owed here whole.
    private void RequireClause(Koto use, in OriginRelation clause, bool stated)
    {
        if (clause.Rule == OriginPremiseRule.Evidence || ConstrainsRegions(clause.Longer, clause.Shorter, this.formingBody))
        {
            this.FormBodyRelation(ClauseRow(use, clause) with { Stated = stated });
        }
    }

    // Whether a position with a Type of its own names the callee's Origin parameter `slot` in its pattern: an Evidence leaf row's, an
    // Evidence root's without child rows, or the receiver's (DiscoverPremiseOrigins; R4', DECISIONS BU-104). A root with child rows is
    // read only through its leaves.
    private bool EvidenceNames(in SlotSolution solution, int slot)
    {
        for (var i = 0; i < solution.Rows.Length; i++)
        {
            this.ChildGroup(solution, i, out var start, out var end);
            this.evidenceNameReads += 1 + end - start;
            if (start == end && solution.Rows[i] is { Contribution: Contribution.Evidence, Pattern: { } pattern } &&
                this.MentionsOriginSlot(pattern, solution.Binder, slot))
            {
                return true;
            }

            for (var j = start; j < end; j++)
            {
                if (this.IsEvidenceLeaf(solution, j, end) && this.childRows[j].Pattern is { } leaf && this.MentionsOriginSlot(leaf, solution.Binder, slot))
                {
                    return true;
                }
            }
        }

        return solution.Binder is FunctionKoto binder && HirTables.Symbol(binder) is { ReceiverIndex: >= 0 and var receiver } &&
            this.ParameterOf(solution.Signature, receiver) is { } receiverPattern && this.MentionsOriginSlot(receiverPattern, solution.Binder, slot);
    }

    // R2' (SPEC 15.3.6; DECISIONS BU-99): a position that gives no evidence, a Signature leaf row or a default the call uses, makes each
    // Origin of the callee that its instantiated Type `type` names and no evidence position's pattern names (EvidenceNames) a variable of
    // the solve, published as premise-solved (OriginInference.PremiseSolved): its premise then bounds it from above (SolveOriginInference's
    // WellFormed step). An Origin that evidence names, also one it fixes after this solve, keeps the step's own rule.
    private void DiscoverPremiseOrigins(in SlotSolution solution, OriginInference inference, BoundType type)
    {
        if (!type.CarriesOrigin)
        {
            return;
        }

        DiscoverPremiseOrigin(solution, inference, type.Origin);
        for (var i = 0; i < type.OriginArguments.Count; i++)
        {
            DiscoverPremiseOrigin(solution, inference, type.OriginArguments[i]);
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.DiscoverPremiseOrigins(solution, inference, type.Components[i]);
        }

        static void DiscoverPremiseOrigin(in SlotSolution solution, OriginInference inference, BoundOrigin? origin)
        {
            if (origin is null)
            {
                return;
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                DiscoverPremiseOrigin(solution, inference, origin.Operands[i]);
            }

            if (origin.Kind == OriginKind.Parameter && ReferenceEquals(origin.Binder, inference.Binder) && !inference.PremiseSolved.Contains(origin) &&
                !solution.EvidenceNamed.Contains(origin.Slot))
            {
                inference.Discover(origin, 0);
                inference.PremiseSolved.Add(origin);
            }
        }
    }

    // SPEC 15.3.7, 15.6.4 step 3, 15.3.6: an input's well-formedness, its parameter pattern beside the Type `instantiated` that a call
    // collects for that input, a slot's solution included (PLAN G1115), shortens the call's solution where the arguments alone would leave
    // an instantiated input ill formed (SolveOriginInference): every premise is an upper bound of its layer's Origin, and the selected
    // call requires those the argument's own Type does not satisfy (RequireInputPremises). A whole-contract comparison collects the
    // implementation's inputs too, under the comparison (OriginInference.Comparison: a pair layer's cases are read in its scope, PLAN G801),
    // so that its solve shortens the implementation's call Origins by them (the owner's O-802 (A)), and owes each after it (OweInput).
    // `evidence`, the input's own Type where it has one (a comparison's: its required input), is the walk's argument
    // (WellFormedPremises.ArgumentIsEvidence).
    private void CollectInputPremises(BoundType pattern, BoundType instantiated, BoundType? evidence, OriginInference inference, Koto use, in CallSubstitution pairs)
    {
        if (!instantiated.StoresOrigin)
        {
            return;
        }

        foreach (var premise in new WellFormedPremises(this, pattern, pairs, instantiated, evidence, WellFormedSubject.Bounds, null, use, inference.Comparison))
        {
            // G1128 R1.3 (b), theorem (2): over a slot's skeleton a premise shortens only its own node's Origins (a layer's premise its
            // layer's, by the enumeration; a clause its own Type's: its Origin arguments, and where its clauses read its Type arguments,
            // ReadsTypeArguments, the Origins those hold, a formation row's owned image and pair slot, O-757 (A), O-866 (A)). A component's
            // key is a function of its parent's sub-Types, so the parent's clause holds alike at every position that shares that key, and
            // the variables one key shares have one solution (Release check); any other slot variable is a broken contract.
            var bound = this.CallBound(premise, null); // An input pattern is already the call's (SlotSolution.Pattern): no member mapping.
            if (premise.Clause is not null && (Foreign(premise.Type, bound.Longer) || Foreign(premise.Type, bound.Shorter)))
            {
                throw new InvalidOperationException("A clause over a slot's skeleton relates only its own Type's Origins (InternalInvariant).");
            }

            this.BoundOrigins(inference, bound, result: false, premise.Cases);
            AddPremiseClause(inference, premise, bound);
            if (premise.Equality)
            {
                this.BoundOrigins(inference, (bound.Shorter, bound.ShorterOwn, bound.Longer, bound.LongerOwn), result: false, premise.Cases);
            }
        }

        bool Foreign(BoundType type, BoundOrigin end)
            => inference.SolvesSlotVariable(end) && Array.IndexOf((BoundOrigin[])type.OriginArguments, end) < 0 &&
                !(this.ReadsTypeArguments(type) && this.MentionsOrigin(type, end));
    }

    // SPEC 15.3.7, 15.6.4 step 3: the selected call's obligations for the instantiated parameter Type of a slot it fills (SPEC 10.1 step 2),
    // judged at `at` by what the slot's position proves by its own Type (an argument part's OwnContribution, the receiver's Evidence, a
    // default's Signature). Evidence, a written argument's or the receiver's own Type
    // `supplied`, is well formed, so only a position that the fit replaced, such as an Origin shared with another input, can fail. A
    // Signature position has every position of its Type judged: a default supplies no Type (SPEC 10.1.1) and is judged at the call (SPEC
    // 7.2.3). The enumeration walks the parameter's pattern `pattern` beside `parameter`, a pair application or an annotated original as the
    // call's binding `pairs` forms it over the occurrence's own target (PLAN G2094, G2130), so a premise's pattern ends are the callee's
    // and one over a variable the solve marked is read as such (none inside a slot's solution): at a position that supplies no evidence
    // it stops at a slot of the pattern, whose solution its contributor proves, and at an Evidence position it goes on over the solution,
    // judged where the fit replaced an Origin (SPEC 10.3, 15.6.1; DECISIONS BU-99); a layer around the slot is this call's. Each premise is a row of
    // the body (FormBodyRelation), which A5 judges beside the input's fit rows: a call position's Origin relations never
    // fail the input, and its instantiated well-formedness is a requirement of its own (SPEC 15.6.4 step 3), also where
    // the argument never returns (OwnContribution; SPEC 15.6.5, DECISIONS R7-M599). An input Binding already failed (its fit's
    // structure, SPEC 5.7's raw-layer rules, a located limit, or its conversion's contract: a Function value's, ConvertFunctionValue,
    // whose relations are records beside it, RecordOrigin) is no instance of its parameter, so its well-formedness, read from its
    // supplied Type, would rest on that failure (SPEC 23.1.2); a premise over a variable that `solved`, the call's solve, marked reads
    // what OweOverMarks gives in its place. `definition`: the callee, which states what its signature's Types use as evidence (StateEvidence).
    private void RequireInputPremises(Koto at, BoundType pattern, in CallSubstitution pairs, BoundType parameter, BoundType? supplied, Contribution contribution, Koto? definition, OriginInference? solved)
    {
        this.SupplyHanded(parameter, at);
        if (parameter.StoresOrigin && (supplied is null || at.BindingFailure == BindingFailure.None))
        {
            var actual = contribution == Contribution.Evidence ? supplied : null;
            foreach (var premise in new WellFormedPremises(this, pattern, pairs, parameter, actual, WellFormedSubject.Input, definition, at, default))
            {
                this.OweOverMarks(solved, premise.Longer, premise.Outer, WellFormedRow(premise, at));
            }
        }
    }

    // SPEC 15.8.2 ("may supply"), 15.6.4: whether a call in the mode `receiver` by the contract `signature` may store or give back a Borrow that it is handed, by that
    // contract alone, as every supply by one asks it. No only where nothing that it names could take one: a call in shared mode, a result that stores no Origin and no place in
    // an input (HoldsPlace).
    private bool MayStore(BoundType signature, SemanticsKind receiver)
        => receiver != SemanticsKind.Ref || signature.Components[1].StoresOrigin || this.HoldsPlace(signature.Components[0]);

    // The same question of the selected call of a declaration, by the inputs that it instantiates; a constructor's result holds what it is handed.
    private bool MayStore(in SlotSolution solution, ReadOnlySpan<BoundArgumentOperation> operations, ReadOnlySpan<BoundDefaultArgument> defaults)
    {
        var stores = solution.Function.IsConstructor || solution.Signature.Result is not { StoresOrigin: false };
        for (var i = 0; !stores && i < operations.Length + defaults.Length; i++)
        {
            stores = (i < operations.Length ? operations[i].ParameterType : defaults[i - operations.Length].ParameterType) is { } input && this.HoldsPlace(input);
        }

        return stores;
    }

    // Whether `type` may hold a place that a Borrow could be stored in: a closed list of the parts that hold none, a Type that stores no Origin, an exclusive borrow of one, as its
    // slot takes no Borrow but one at `static`, and a shared borrow, a Tuple, an array, fixed or not, and the library's Option, each over such parts. A declared Type passes only
    // when all that it holds is seen, as it may keep a pointer to a place; Option (the library's known declaration, KimiLibrary.Option) is the one whose Cases this walk opens,
    // and every other counts as a place. Temporary: its entry goes when SPEC 15.5's check walks what a value of a declared Type holds. An exclusive layer over any other Type, an
    // abstract Type, a callable and a handle count as one too.
    private bool HoldsPlace(BoundType type)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return type.StoresOrigin && Place(type);
        }
        finally
        {
            this.visitedParts.End(query);
        }

        bool Place(BoundType part)
        {
            var open = part is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref } or { Kind: BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Array } ||
                (part is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Uniq } && !part.Components[0].StoresOrigin) || ReferenceEquals(part.Symbol, this.Library.Option);
            for (var i = 0; open && i < part.Components.Count; i++)
            {
                open = part.Components[i] is not { StoresOrigin: true } inner || !this.FirstVisit(inner, query) || !Place(inner);
            }

            return !open;
        }
    }

    // SPEC 15.8.2 ("a callable by its contract"), 15.6.4: a callee's body assumes each premise of its input, also one that the argument's own Type proves, so that no row asks it,
    // and may store by it.
    private void SupplyInput(BoundType pattern, in CallSubstitution pairs, BoundType input, Koto at, Koto? definition, OriginInference? solved)
    {
        if (!input.StoresOrigin || !this.formingBody.IsBody || at.BindingFailure != BindingFailure.None)
        {
            return;
        }

        foreach (var premise in new WellFormedPremises(this, pattern, pairs, input, null, WellFormedSubject.Supplied, definition, at, default))
        {
            this.OweOverMarks(solved, premise.Longer, premise.Outer, WellFormedRow(premise, at) with { SupplyOnly = true });
        }
    }

    // SPEC 15.8.2 ("a callable that either calls, hands on or converts may supply, a callable by its contract"): each Function Type in `type`, an input that `at` hands on,
    // is the contract of a value that the callee may call, whoever converted it, so it supplies what a call of it supplies. Each distinct part once.
    private void SupplyHanded(BoundType type, Koto at)
    {
        if (!type.CarriesOrigin || !this.formingBody.IsBody)
        {
            return;
        }

        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            Part(type);
        }
        finally
        {
            this.visitedParts.End(query);
        }

        void Part(BoundType part)
        {
            for (var i = 0; part.Kind == BoundTypeKind.Function && this.MayStore(part, SemanticsKind.Ref) && i < part.Components[0].Components.Count; i++)
            {
                if (part.Components[0].Components[i] is { FormsRelation: true } input)
                {
                    this.SupplyInput(input, default, input, at, null, solved: null);
                }
            }

            for (var i = 0; i < part.Components.Count; i++)
            {
                if (part.Components[i] is { CarriesOrigin: true } component && this.FirstVisit(component, query))
                {
                    Part(component);
                }
            }
        }
    }

    // SPEC 15.6.1, 15.3.7, 8.15.1, 10.5.3 (owner O-789 (P), O-873 (B)): the Types the callee's where clause names (WhereType) are premises
    // of its body, which each use proves under its substitution, as a default's Type (no argument writes them): a selected call under its
    // solve (JudgeSelectedCall), a Function Item where it is formed (CompleteFunctionItem). An Item's substitution has no per-call image,
    // so a per-call Origin a where Type names stays the callee's own and is proven for every choice of it (SPEC 15.3.4), as the Item's
    // Constraints are (ReferenceArgumentProof). A requirement's Self is the substitution's column (PLAN G2798; SPEC 15.6.1, 8.6.1: Self's
    // image is in the caller's terms), as CheckConstraints and OweEvidence read the same clause.
    private void RequireWhereTypes(Koto use, FunctionKoto callee, in CallSubstitution substitution, BindingScope scope, OriginInference? solved)
    {
        if (this.scopes.GetValueOrDefault(callee)?.Constraints is not { } clauses)
        {
            return;
        }

        foreach (var fact in clauses.DirectFacts)
        {
            if (WhereType(fact) is { } named && clauses.Stated(named) is var type && this.DeclaredImage(type, substitution, scope) is { } instance)
            {
                this.RequireInputPremises(use, this.CallMemberPattern(type, substitution.Declaring), substitution, instance, null, Contribution.Signature, callee, solved);
            }
        }
    }

    // SPEC 15.6.1 ("Every written or inferred Type must be well-formed"), 15.4.4, 14.8.2, 15.6.5 (DECISIONS R7-M310, PLAN G1995): where
    // `owner`, an unannotated local, a Pattern binding or a for slot of the forming body, takes `type` from `value`, the body states each
    // relation that the Type needs, as a written Type's occurrences do (AddTypeClauseObligations, RetainLayerOutlives): a Closure body that
    // carries the binding and a callee that takes it assume them (AddReceiverPremises; RequireInputPremises' Evidence), and a chain from a
    // fixed or finite Origin to a fixed one runs through them. Returns `type`, which no relation changes. A relation is a row at `value`,
    // in the Semantics cases that its layer exists in, unless it is held (HeldByValue), both ends read at `value` (a `let` region and a region fixed
    // at its call as its value):
    // - to an Origin fixed in the body, from an end that is no region of `owner`: the value's own, whose failure has its one record there;
    // - from a fixed Origin to no region of `owner`: the value states it. A fixed Origin above a `var`'s own region, as a held Function Type's
    //   (LocalBorrowType keeps it), has its row: the region takes a raw Borrow's anchor too, which states nothing;
    // - to a finite Origin with no raw anchor in it, a local's Borrow or a meet with one: a chain past it to a fixed Origin is its own
    //   Refuted relation, and a Loan follows the values, which a call keeps by the premises its callee's body was checked under
    //   (OwnPremises, HandedPremises);
    // - to a raw anchor of either kind, which EndsAtAnchor alone reads (an exclusive one is finite, but a chain past it is not Refuted,
    //   15.6.5): each call that takes the Borrow and a Closure's creation state it (EndsAtAnchor's readers), so an end whose call's value
    //   meets an anchor that no reader states (a slot over an anchor read through a clause of the call) is a row.
    // A value that failed is no instance (SPEC 23.1.2), as for an input (RequireInputPremises). Each row, RelateCarriedAnchors' too, has a
    // region or an anchor of the body at an end, so it is a row whatever a fit says of it (FormBodyRelation (3)): AddObligation takes it, as
    // it takes a written Type's. `initializer`: an unannotated local's initializer Type, which `type` is part by part and which is well
    // formed, so it is the walk's argument (WellFormedPremises.ArgumentIsEvidence); null for a Pattern binding and a for slot, whose
    // Type is not their value's.
    private BoundType FormInferredType(BoundType type, Koto owner, Koto value, BoundType? initializer = null)
    {
        if (value.BindingFailure != BindingFailure.None)
        {
            return type;
        }

        if (type.FormsRelation)
        {
            foreach (var premise in new WellFormedPremises(this, type, default, type, initializer, WellFormedSubject.InferredType, null, value, default))
            {
                if (!this.HeldByValue(premise.Value, premise.Substituted, owner, value) || (premise.Equality && !this.HeldByValue(premise.Substituted, premise.Value, owner, value)))
                {
                    this.AddObligation(WellFormedRow(premise, value));
                }
            }
        }

        return type;
    }

    // Whether a relation of the Type that `owner` takes from `value` is held, so stated elsewhere (FormInferredType's list).
    private bool HeldByValue(BoundOrigin longer, BoundOrigin shorter, Koto owner, Koto value)
    {
        var (read, end) = (Read(longer), Read(shorter));
        return FixedIn(end, this.formingBody) ? !Own(read) : this.EndsAtAnchor(shorter, value) || (FixedIn(read, this.formingBody) && !Own(end)) || BodyLocalIn(end, this.formingBody);

        bool Own(BoundOrigin origin) => SlotRegion(origin) && ReferenceEquals(origin.Binder, owner);

        BoundOrigin Read(BoundOrigin origin)
            => this.RegionValueAtUse(origin, value, BorrowPattern.None) is var read && this.FixedAtCall(read) ? this.Table.CaseFreeValue(read) ?? read : read;
    }

    // SPEC 15.6.1, 15.8.2, 5.2.2, 15.6.5 (DECISIONS R7-M310): a Closure's body assumes the Type of each binding it carries well formed
    // (AddReceiverPremises). A relation of one that ends at a raw anchor of the evaluating body has no statement yet (EndsAtAnchor): the
    // Closure's creation states it, a row at `literal` in the layer's Semantics cases, so what the body gives back at the anchor is judged
    // (A5's chains read an anchor as an inner node). Every other relation is its binding's (FormInferredType).
    private void RelateCarriedAnchors(BoundClosure plan, FunctionKoto literal)
    {
        for (var i = 0; i < plan.Storage.Count; i++)
        {
            if (plan.Storage[i].Environment.Type is not { FormsRelation: true } type)
            {
                continue;
            }

            foreach (var premise in new WellFormedPremises(this, type, default, type, null, WellFormedSubject.InferredType, null, literal, default))
            {
                if (this.EndsAtAnchor(premise.Substituted, literal) || (premise.Equality && this.EndsAtAnchor(premise.Value, literal)))
                {
                    this.AddObligation(WellFormedRow(premise, literal));
                }
            }
        }
    }

    // SPEC 15.6.5, 5.2.2: whether `end`, read at `use`, is a raw anchor of the forming body. The Type of a raw Borrow is formed without a
    // statement of its layer (PLAN G1995: `let n = (*p)@ref`, `return n.key@ref` assumes none), so a relation that ends there is stated by
    // whoever hands the Borrow to a body that assumes it: a selected call, whatever layer its parameter has, since the argument's own layer is
    // the one that nobody stated (WellFormedPremises.NextPart), and a Closure's creation (RelateCarriedAnchors). The one owner of "a relation
    // ends at a raw anchor": FormInferredType's Held asks it, so a binding's relation is held there exactly where a reader states it, and
    // is a row where none does. Removed with both readers and Held's test when a raw Borrow is a region with a source (RegionSolution).
    private bool EndsAtAnchor(BoundOrigin end, Koto use) => this.RegionValueAtUse(end, use, BorrowPattern.None) is var read && HasAnchor(read) && !FixedIn(read, this.formingBody);

    // SPEC 10.2 row 2, 15.3.6 (PLAN G585): a part that waits at `ref/U during a` for a value call's solve is a borrowed owner temporary,
    // of U (Materialization) or of its own Type (a fill, a mixed range), at a root or nested row: its Place Origin is an input bound of
    // `a`, by the key of a named call's evidence walk (InferComposite's Aggregate part, InferLiteral: InferTemporary). A part of Join
    // kind at `ref/(...)`, which InferComposite borrows too, is PLAN G729's exception and no key here: whether a value call takes it
    // is the question of a temporary carried out of its arm.
    private void AddTemporaryBound(Koto part, BoundType pattern, OriginInference inference, BindingScope scope)
    {
        if (pattern is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref, Origin: { } origin } &&
            (this.KindOf(part) == PartKind.Aggregate || this.Materialization(part, pattern, scope) is not null))
        {
            this.AddInputBound(inference, origin, this.PlaceOrigin(part));
        }
    }

    // A value call instantiates the same nested input/signature Origins and result premises as an ordinary call.
    // The selected contract supplies structure; Origin relations are checked after solving, at their supplying values. A waiting part,
    // which has no actual yet, and a failed one (rule W, DECISIONS BU-79) are no evidence (SPEC 10.5.1). An argument is read by its rows
    // (R3, DECISIONS BU-104; PLAN G504): a root without child rows by its Type, a waiting Typed one's adaptation (PLAN G537); a Tuple or
    // array literal or a join its call classifies, which waits, by each Evidence leaf whose Typed part adapts at the leaf's pattern as the
    // named call's evidence walk adapts a typed part (InferAdapted; SPEC 10.5.1, 14.9.2), whether or not it waits (WaitsForValueCallSolve
    // is its completion, no evidence question; PLAN G2058), an erasure's pair (IsErasure) only as its place's one part (IsOnePart): the
    // meet search never erases (SPEC 7.7.4, 10.5.1), so distinct callables give none, and the same callable's meet is G537's rest. A
    // selection's solve judges no Origin relation and always holds (SPEC 15.6.1; SolveOriginInference with `select`).
    private void SolveValueCallOrigins(
        Koto binder,
        BoundType parameters,
        ReadOnlySpan<BoundType> actuals,
        BoundOrigin[] origins,
        BoundOrigin[] inputs,
        Koto use,
        in SlotSolution solution,
        BindingScope scope,
        BoundType result,
        BoundType? expected,
        in CallSubstitution pairs)
    {
        // PLAN G1078: the solve's state is its own (Kept, at the call: `use`), rented here and returned once its openings are recorded;
        // the value call's later checks read none of it (its solution carries none, D-971). A function binder's signature is the solve's
        // Signature, as a candidate's is (DECISIONS R7-M132).
        var kept = this.inferenceScratch.Rent(1);
        var function = binder as FunctionKoto;
        var waited = solution with { Binder = binder, Signature = function is null ? default : new(function), Kept = kept.AsSpan(0, 1), FirstSolve = true };
        try
        {
            var inference = waited.BeginInference();
            for (var i = 0; i < actuals.Length; i++)
            {
                this.ChildGroup(solution, i, out var start, out var end);
                if (start == end && actuals[i] is { } actual)
                {
                    CollectEvidence(parameters.Components[i], actual);
                }
                else if (solution.Rows[i].Part.Node is { } root)
                {
                    // A default row has no node; a value call's row (clause (iv)), never a prepared part.
                    this.AddTemporaryBound(root, parameters.Components[i], inference, scope);
                }

                for (var j = start; j < end; j++)
                {
                    if (this.IsEvidenceLeaf(solution, j, end) && this.childRows[j] is { Pattern: { } pattern, Part: var part } &&
                        BoundTypeOf(Core(part)) is { } typed &&
                        this.KindOf(part.Node!) == PartKind.Typed && (!IsErasure(typed, pattern) || this.IsOnePart(solution, j, start, end)) &&
                        this.AdaptInput(part, FixedPattern.Of(this, pattern, solution.Fixed, default), this.ArgumentType(part, typed), scope, null, null, out var adapted, out _, out _, deferAcquisition: true))
                    {
                        CollectEvidence(pattern, adapted);
                    }
                    else if (this.childRows[j] is { Pattern: { } borrowed, Part: var temporary })
                    {
                        this.AddTemporaryBound(temporary.Node!, borrowed, inference, scope);
                    }
                }

                this.CollectInputPremises(parameters.Components[i], parameters.Components[i], actuals[i], inference, use, default);
            }

            if (expected is not null)
            {
                // SPEC 10.8, 15.3.6: the expected result is evidence as at a named call (ExpectedResultRead, CollectExpectedResult).
                this.CollectExpectedResult(ref waited, result, this.ExpectedResultRead(waited, result, expected), origins, inputs, use);
            }

            this.CollectDeclaredRelations(inference, null, pairs); // Before the opening, as the result premises' after them (AddResultBounds).
            if (function is not null && CarriesResultPremises(function))
            {
                this.AddResultBounds(function, inference, null, pairs, result);
            }

            // J2 (SPEC 15.3.6, 15.2.2; PLAN G936; R7-O1 b1, the Middle's ruling of 2026-11-19): the direct call's rule, one member for both
            // paths (SlotSolution.OpenWaited): an Origin parameter that a waiting part's position names is a variable the waiting part's
            // check bounds too, solved as `(E and region)` with the call's region, so the waiting part is completed over the region and its
            // Type's clauses are the call's rows (RequireClause), never a second judgment of its formation. Only a function binds Origin
            // parameters (a Function Type's Origins are per-call inputs, SPEC 15.3.4), and a value call's Type slots are fixed at its
            // callee's reference, so only Origin parameters open.
            if (function is not null)
            {
                waited.OpenWaited();
                waited.OpenWaitedSlots();
            }

            _ = function is not null
                ? this.SolveCallOriginInference(inference, origins, inputs, [], null, pairs, result, select: true) // The Function Item's binding.
                : this.SolveOriginInference(inference, origins, inputs, [], select: true);
            if (function is not null)
            {
                this.RecordOpenings(waited.Call, waited);
            }

            // SPEC 15.3.6, 15.6.4 step 1: an Origin without a candidate is a local region of the call, direct or indirect: a Function Item's,
            // or a Function Type's per-call inputs, a Callable bound's or an erased value's (PLAN G410). Selected-call clauses are judged at
            // their supplying arguments, never as applicability.
            this.OpenUnsolvedOrigins(use, origins.AsSpan(0, function?.Origins.Count ?? 0), inputs.AsSpan(0, Math.Min(inputs.Length, InputOriginCount(binder))));

            // SPEC 10.5.1, 10.5.2 (PLAN G537): a typed part's Type at its pattern: a Closure or Function Item at a Function Type by its known
            // call signature, whose own per-call Origins this walk skips (`known:`). Unlike InferFrom, it does not instantiate them as the
            // call's evidence variables: PLAN G2342's staged removal (c), until value calls mint them in this solve.
            void CollectEvidence(BoundType pattern, BoundType actual) => this.CollectOriginInference(
                pattern, this.SignatureAtFunction(pattern, actual), inference, use, known: IsErasure(actual, pattern) ? SignatureOwner(actual) : null);
        }
        finally
        {
            this.ReturnInferences(kept, 1);
        }
    }

    // A meet outlives an Origin exactly when each operand does, so each failing operand is its own chain (SPEC 15.6.1 Identity).
    private void RequireResultOutlives(BoundType result, BoundOrigin value, BoundOrigin substituted, Koto use, BorrowPattern condition)
    {
        if (value.Kind == OriginKind.Intersection)
        {
            for (var i = 0; i < value.Operands.Count; i++)
            {
                this.RequireResultOutlives(result, value.Operands[i], substituted, use, condition);
            }
        }
        else if (!HeldAlone(value, substituted))
        {
            this.AddObligation(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, result, value, substituted, WellFormed: true, Condition: condition));
        }
    }
}
