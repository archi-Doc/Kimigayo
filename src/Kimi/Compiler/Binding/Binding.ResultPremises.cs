// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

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
    // signature verdict, so every part is compared, one that failed where written too (DECISIONS Q13 rule W).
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

        return this.ContractFits(use, symbol, this.ContractComparison(required, use, rows, MinimumReceiver(item)), null, item, null);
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

        if (IsOwnVariable(origin, inference.Binder))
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
    // there), else the callee itself.
    private static Koto CalleeDefinition(Koto callee) => (callee is FunctionKoto function ? (Koto?)HirTables.Accessor(function)?.Declaration : null) ?? callee;

    // A premise as a row of the forming body at `at`: a Type's declared clause, or a borrow layer's stored relation (WellFormed).
    private static BindingObligation WellFormedRow(in WellFormedPremise premise, Koto at)
        => new(BindingObligationKind.OriginOutlives, at, BindingDeadline.BodyOrigins, null, premise.Value, premise.Substituted, Equality: premise.Equality, Clause: premise.Clause, WellFormed: premise.Clause is null) { Cases = premise.Cases };

    // A Type's declared clause as a row of the forming body at `use`, the site that forms the Type.
    private static BindingObligation ClauseRow(Koto use, in OriginRelation clause)
        => new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, clause.Longer, clause.Shorter, Equality: clause.Equality, Clause: clause.Syntax) { Cases = Required(clause.Cases), OnOpenPath = clause.OnOpenPath };

    private static bool CarriesResultPremises(FunctionKoto function) => AssumedResult(CalleeDefinition(function)) is { StoresOrigin: true };

    // SPEC 15.6.5, 15.6.4 step 3 (RS-6h c3): a result premise bounds the call's solve only in its cases stated in the call's terms, which
    // the walk under the call's binding (`frame`) gives. The callee's own walk states a Condition and what a Type argument gives (an end without a pattern end)
    // in the callee's terms, so there neither a conditional premise nor one over such an Origin bounds the solve, and the selected call's obligation
    // (FormResultPremises) keeps it.
    private static bool BoundsCallSolve(in WellFormedPremise premise, BoundType? frame)
        => frame is not null || (premise.Cases.Fixed.IsNone && premise.Stored is not null && premise.Outer is not null);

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

    // R2' (SPEC 15.3.6; DECISIONS BU-99): a position that gives no evidence, a Signature leaf row or a default the call uses, makes each
    // Origin parameter of the callee that its instantiated Type `type` names a variable of the solve, which its premises then bound from above.
    private void DiscoverPremiseOrigins(OriginInference inference, BoundType type)
    {
        foreach (var origin in this.SummaryOf(type).Nodes)
        {
            if (origin.Kind == OriginKind.Parameter ? IsOwnVariable(origin, inference.Binder) : inference.SolvesDeclaringSlot(origin))
            {
                inference.Discover(origin, 0);
            }
        }
    }

    // As CollectDeclaredRelations does for a declared relation, a result premise's relation is a bound, and a signature Origin becomes a
    // variable, also a result-only one; an input's relation shortens only Origins that the call already solves (OriginInference.WellFormed);
    // both in the Semantics cases `cases` that require them. A relation over an Origin that this inference does not solve is no bound,
    // and one the call's input premises carry in the same cases is read once, as theirs (OriginInference.CarriesInput; SPEC 15.6.4 step 3).
    // An own end (CallBound) is the call's: known, never discovered, and substituted only where it names one of the call's slot variables.
    // An `equality` is two relations, one each way, so the solve reads its ends as one (SPEC 15.3.6, "connected by a cycle").
    private void BoundOrigins(OriginInference inference, (BoundOrigin Longer, bool LongerOwn, BoundOrigin Shorter, bool ShorterOwn) bound, bool equality, bool result, RegionCases cases = default)
    {
        if (equality)
        {
            this.BoundOrigins(inference, (bound.Shorter, bound.ShorterOwn, bound.Longer, bound.LongerOwn), equality: false, result, cases);
        }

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
            // An owned atom is a fixed Origin of the use (DECISIONS R7-M422): its input premise in some cases bounds no region of the call
            // there; the selected call's row judges it in its cases (RequireInputPremises).
            if (cases.Fixed.IsNone || !HoldsOwnedAtom(longer))
            {
                inference.WellFormed.Add((longer, shorter, longerVariable, cases));
                inference.Conditional |= !cases.Fixed.IsNone;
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

        inference.Add(longer, shorter, longerVariable, !bound.ShorterOwn || inference.NamesSlotVariable(shorter), cases);
    }

    // SPEC 15.6.4 step 3, 15.3.6 (PLAN G2130, G2105): a premise as a call's solve bounds it. A pattern end (Longer, Outer: the callee's
    // terms) is the call's through `owner`, a member's declaring occurrence (AtCall); an own end (Value, Substituted: no pattern end), read inside a
    // slot's solution or given by a Type argument (NextOperand), is the call's own Origin, which in recursion is the same object as the callee's; inside a
    // bound projection the stored end is the callee's where the projection names it (WellFormedPremise.Stored). A shorter end that is a meet of both stays
    // the callee's, unknown to the solve (KnownToInference), so it bounds nothing (SPEC 15.3.6: a meet on the right is never split).
    private (BoundOrigin Longer, bool LongerOwn, BoundOrigin Shorter, bool ShorterOwn) CallBound(in WellFormedPremise premise, BoundType? owner)
        => this.CallBound((premise.Stored, premise.Outer), (premise.Value, premise.Substituted), owner);

    // The same of a relation that the callee states over `declared`, whose image at the use is `own`: an end that a Type argument gives is null there.
    private (BoundOrigin Longer, bool LongerOwn, BoundOrigin Shorter, bool ShorterOwn) CallBound(in (BoundOrigin? Longer, BoundOrigin? Shorter) declared, in (BoundOrigin Longer, BoundOrigin Shorter) own, BoundType? owner)
        => (declared.Longer is { } longer ? this.AtCall(longer, owner) : own.Longer, declared.Longer is null, declared.Shorter is { } shorter ? this.AtCall(shorter, owner, shorter: true) : own.Shorter, declared.Shorter is null);

    // An end that a member's declaration writes, of an input's or a result's premise or of a declared relation, as its use sees it (a call
    // of the member; an inherited definition's contract, BindContractOrigin): the container's stored Origins are the images that the Type
    // `owner` gives them (OccurrenceOrigins: its arguments, a Slice's layer Origin; PLAN G3603), and a pair's `o` its Type argument's slot, as the call's clauses are (FormCallClauses).
    private BoundOrigin AtCall(BoundOrigin end, BoundType? owner, bool shorter = false)
        => owner?.Symbol is null ? end : this.Substitute(end, OccurrenceOf(owner, [BoundOrigin.Static]) with { Shorter = shorter });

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

    // SPEC 15.6.4 step 3, 8.15.2 (PLAN G1945; DECISIONS R7-M358): the result premises of `callee` as bounds of a call's solve (BoundsCallSolve,
    // BoundOrigins), each in its cases, as its inputs' premises and declared relations: a result over body-local borrows is bounded by every Origin it holds, and
    // the selected call owes what the solution does not satisfy; a premise never decides applicability (SPEC 15.6.1). A run adds them once;
    // a whole-contract comparison's solve reads them in that comparison (OriginInference.Comparison), as its proofs do (OweResult). A clause of theirs
    // fixes its ends whether or not the premise bounds the solve (OriginInference.StaticClauses, AddPremiseClause; SPEC 15.3.6).
    // What the Type that a constructor or a Case constructs needs bounds its own Origins likewise (SPEC 6.5.2); `callee` is then the constructor or the enum.
    private void AddResultBounds(Koto callee, OriginInference inference, BoundType? declaringType, in CallSubstitution pairs, BoundType? frame)
    {
        var type = this.ResultPattern(callee)!;
        foreach (var premise in new WellFormedPremises(this, type, frame is null ? default : pairs, frame ?? type, null, WellFormedSubject.Bounds, CalleeDefinition(callee), inference.Use, inference.Comparison))
        {
            var bound = this.CallBound(premise, declaringType);
            if (BoundsCallSolve(premise, frame))
            {
                inference.Source = (0, inference.Binder, premise.Equality);
                this.BoundOrigins(inference, bound, premise.Equality, result: premise.Rule != OriginPremiseRule.Evidence, premise.Cases); // A conformance's condition shortens, as an input's, and never fails the solve.
            }

            AddPremiseClause(inference, premise, bound);
        }

        inference.Source = default;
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
        this.LeaveFormations(result, use);
        var definition = CalleeDefinition(function);
        foreach (var premise in new WellFormedPremises(this, pattern, pairs, result, null, WellFormedSubject.CallResult, AssumesResult(definition) ? definition : null, use, default))
        {
            this.RequireCallPremise(premise, use);
        }
    }

    // A premise a selected call owes of a Type it forms (a result's, FormResultPremises; a slot solution's, RequireFormation, which
    // names no variable of the call): a clause (RequireClause) or a borrow layer's relation, its rows the Type's obligations.
    private void RequireCallPremise(in WellFormedPremise premise, Koto use, bool own = false)
    {
        if (premise.Clause is { } clause)
        {
            this.RequireClause(use, new(premise.Value, premise.Substituted, premise.Equality, clause, premise.Cases, premise.Rule) { OnOpenPath = premise.OnOpenPath }, stated: false, own);
        }
        else
        {
            this.RequireResultOutlives(premise.Type, premise.Value, premise.Substituted, use, premise.Cases.Fixed, own);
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

            if (nested && premise is { Clause: { } clause, Rule: not OriginPremiseRule.Evidence })
            {
                this.FormBodyRelation(ClauseRow(use, new(premise.Value, premise.Substituted, premise.Equality, clause, premise.Cases, premise.Rule) { OnOpenPath = premise.OnOpenPath }) with { Own = true });
            }
            else
            {
                this.RequireCallPremise(premise, use, own: true);
            }
        }

        bool Given(BoundOrigin longer, BoundOrigin shorter, in WellFormedPremise premise)
            => this.ProvesOriginOutlives(longer, shorter, use, this.formingBody, around, premise.Cases);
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

    // A Type's clause at the site `use` that forms the Type, where a formation proof reads the Type too: a row of the body where it is a
    // relation of the body (ConstrainsRegions: an end is a region, a finite Origin or an anchor of it), which that proof leaves exactly
    // (CheckTypeOriginRelations). The sites: a selected call's result (FormResultPremises) and a construction (FormOwnClauses).
    // Every clause is a row of the other sites: a written occurrence's
    // (FormWrittenClauses), of a path the node that forms its Type alone; an input's (RequireInputPremises), a written Type's of a local,
    // a nested result or a projection's part (AddTypeClauseObligations), an inferred nested result's (RequireFormation) and an inferred binding's (PLAN G1995).
    // Every other Type of a body holds its Origins through one of these, so no derived position asks again. A conformance's condition is no
    // formation proof's (it takes no part in applicability; SPEC 8.6.1), so it is owed here whole. Of a Type whose own relations these are (`own`) it only checks: it bounds no
    // Origin of a Type argument, one that the call leaves open for a use included (SPEC 10.8, 15.6.4 step 3; the owner's O-831 (B)).
    private void RequireClause(Koto use, in OriginRelation clause, bool stated, bool own = false)
    {
        if (clause.Rule == OriginPremiseRule.Evidence || ConstrainsRegions(clause.Longer, clause.Shorter, this.formingBody))
        {
            var row = ClauseRow(use, clause) with { Stated = stated };
            if (own && clause.Rule == OriginPremiseRule.Evidence)
            {
                this.AddObligation(row with { OnlyChecks = true });
            }
            else
            {
                this.FormBodyRelation(row with { Own = own });
            }
        }
    }

    // SPEC 15.3.7, 15.6.4 step 3, 15.3.6: an input's well-formedness, its parameter pattern beside the Type `instantiated` that a call
    // collects for that input, a slot's solution included (PLAN G1115), shortens the call's solution where the arguments alone would leave
    // an instantiated input ill formed: every premise is an upper bound of its layer's Origin, and the selected
    // call requires those the argument's own Type does not satisfy (RequireInputPremises). A whole-contract comparison collects the
    // implementation's inputs too, under the comparison (OriginInference.Comparison: a pair layer's cases are read in its scope, PLAN G801),
    // so that its solve shortens the implementation's call Origins by them (the owner's O-802 (A)), and owes each after it (OweInput).
    // `evidence`, the input's own Type where it has one (a comparison's: its required input), is the walk's argument
    // (WellFormedPremises.ArgumentIsEvidence). `pattern` is the parameter's Type as the callee writes it (null for a slot's solution), so that a relation is read as
    // declared (HoldsAsDeclared), and `pairs` the callee's binding, whose declaring Type maps a member's ends (CallBound), as a result's.
    // `known`: the argument whose known signature writes `pattern`, whose own Origins are the call's evidence variables (OpenKnownOrigin); none for the call's callee.
    private void CollectInputPremises(BoundType? pattern, BoundType instantiated, BoundType? evidence, OriginInference inference, Koto use, in CallSubstitution pairs, SignatureEvidence? known)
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
            var bound = this.CallBound(premise, pairs.Declaring);
            if (known is { Binder: var binder, Source: var source })
            {
                (bound.Longer, bound.Shorter) = (this.OpenKnownOrigin(bound.Longer, binder, source, use), this.OpenKnownOrigin(bound.Shorter, binder, source, use));
            }

            if (premise.Clause is not null && (Foreign(premise.Type, bound.Longer) || Foreign(premise.Type, bound.Shorter)))
            {
                throw new InvalidOperationException("A clause over a slot's skeleton relates only its own Type's Origins (InternalInvariant).");
            }

            this.BoundOrigins(inference, bound, premise.Equality, result: false, premise.Cases);
            AddPremiseClause(inference, premise, bound);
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
    // 7.2.3). The enumeration walks the parameter's Type as the callee writes it, `pattern` (null inside a slot, whose solution is the
    // call's own), beside `parameter`, a pair application or an annotated original as the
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
    // what OweOverMarks gives in its place; one over a family, which a clause's Type alone names, is not owed (OverFamily). `definition`: the callee, which states what its signature's Types use as evidence (StateEvidence).
    // `call`: the selected call that may have opened the Origins of its receiver's Type (OpenOccurrence), whose Type arguments' no condition of a conformance
    // bounds (OpenedInArgument); null for any other.
    private void RequireInputPremises(Koto at, BoundType? pattern, in CallSubstitution pairs, BoundType parameter, BoundType? supplied, Contribution contribution, Koto? definition, OriginInference? solved, Koto? call)
    {
        this.SupplyHanded(parameter, at);
        if (parameter.StoresOrigin && (supplied is null || this.RecordedFailure(at) == BindingRequirement.None))
        {
            var actual = contribution == Contribution.Evidence ? supplied : null;
            foreach (var premise in new WellFormedPremises(this, pattern, pairs, parameter, actual, WellFormedSubject.Input, definition, at, default))
            {
                // What a Type argument of the opened occurrence needs is abstract to the callee, which assumes nothing of it: the call only states it (SPEC 15.8.2).
                var stated = call is not null && (pairs.Self ?? pairs.Declaring) is { } occurrence && OpenedInArgument(premise.Substituted, occurrence, call);
                if ((!stated || premise.Rule != OriginPremiseRule.Evidence) && !this.OverFamily(premise.Value, premise.Substituted))
                {
                    this.OweOverMarks(solved, premise.Longer, premise.Outer, WellFormedRow(premise, at) with { OfSignature = actual is null, Stated = stated });
                }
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
    // slot takes no Borrow but one at `static`, and a shared borrow, a Tuple, an array, fixed or not, and a struct or enum, each over such parts. A struct or enum is one by itself
    // where a slot with an argument that stores an Origin is not covariant (SPEC 15.3.5: below an exclusive or raw layer, in a callable, a projection, or Phantom, 15.6's argument that
    // no Field shows to be stored); a covariant one is only read. An exclusive layer over any other Type, a raw pointer, an abstract Type, a callable, a view and a handle count as one.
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
            var declared = AdtDef.IsStruct(part) || AdtDef.IsEnum(part);
            var open = declared || part is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref } or { Kind: BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Array } ||
                (part is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Uniq } && !part.Components[0].StoresOrigin);
            var place = !open;
            for (var i = 0; !place && i < part.Components.Count; i++)
            {
                place = part.Components[i] is { StoresOrigin: true } inner &&
                    ((declared && part.Symbol!.Schema!.GenericSlots[i].OriginVariance != OriginVariance.Covariant) || (this.FirstVisit(inner, query) && Place(inner)));
            }

            for (var i = 0; !place && i < part.OriginArguments.Count; i++)
            {
                place = !IsTop(part.OriginArguments[i]) && part.Symbol!.Schema!.Origins[i].Variance != OriginVariance.Covariant;
            }

            return place;
        }
    }

    // SPEC 15.8.2 ("a callable by its contract"), 15.6.4: a callee's body assumes each premise of its input, also one that the argument's own Type proves, so that no row asks it,
    // and may store by it.
    private void SupplyInput(BoundType pattern, in CallSubstitution pairs, BoundType input, Koto at, Koto? definition, OriginInference? solved)
    {
        if (!input.StoresOrigin || !this.formingBody.IsBody || this.RecordedFailure(at) != BindingRequirement.None)
        {
            return;
        }

        foreach (var premise in new WellFormedPremises(this, pattern, pairs, input, null, WellFormedSubject.Supplied, definition, at, default))
        {
            this.OweOverMarks(solved, premise.Longer, premise.Outer, WellFormedRow(premise, at) with { SupplyOnly = true });
        }
    }

    // SPEC 15.6.4 ("the relations of the declarations around the callee, and those that prove its Constraints"), 15.8.2 (PLAN G3920): what the body of `callee`, whose contract may store
    // (MayStore), assumes beside its inputs, whose walk stops at a slot (SupplyInput), and may store by, itself or by what it calls: what the Type that declares it gives as a well-formed one
    // (GivenClauses: the clauses of its declaration and its Containers, and the conditions of the conformances that prove their Constraints), and for each Constraint `T is C` of the callee, its
    // block, that Type and its Containers, what each Type inside T gives so, which the members of the conformance assume. The conformances that prove the callee's own Constraints and its block's
    // have their conditions owed by the use, which supplies them (OweMemberEvidence). Nothing is supplied for an `or`, by which no body calls, for a Type argument without a Constraint, nor for
    // what only a borrow layer in T needs, since no conformance is a borrow's.
    private void SupplyConditions(BindingSymbol callee, in CallSubstitution pairs, BoundType? declaring, BindingScope scope, Koto use)
    {
        foreach (var atom in this.MemberAtoms(callee, pairs, declaring, scope))
        {
            this.SupplySubjects(atom, use);
        }

        if (declaring?.Symbol?.Declaration is DeclarationContainerKoto)
        {
            var clauses = this.GivenClauses(declaring, use, default);
            while (this.NextClause(declaring, ref clauses, use, default, out var clause))
            {
                this.FormBodyRelation(ClauseRow(use, clause) with { SupplyOnly = true });
            }

            foreach (var atom in new FormationAtomWalk(this, declaring))
            {
                this.SupplySubjects(this.ContractConstraint(atom, scope, null), use);
            }
        }
    }

    private void SupplySubjects(BoundConstraint constraint, Koto use)
    {
        if (constraint is { Kind: ConstraintKind.And, Left: { } left, Right: { } right })
        {
            this.SupplySubjects(left, use);
            this.SupplySubjects(right, use);
        }
        else if (constraint is { Kind: ConstraintKind.Contract, Subject: { FormsRelation: true, StoresOrigin: true } subject })
        {
            foreach (var premise in new WellFormedPremises(this, subject, default, subject, null, WellFormedSubject.Supplied, null, use, default))
            {
                if (premise.Clause is not null)
                {
                    this.FormBodyRelation(WellFormedRow(premise, use) with { SupplyOnly = true });
                }
            }
        }
    }

    // SPEC 15.8.2 ("a callable that either calls, hands on or converts may supply, a callable by its contract"): each Function Type in `type`, the Type of an input or
    // of a place that `at` is given to, is the contract of a value that whoever takes it may call, whoever converted it, so it supplies what a call of it supplies: also an
    // assignment (PLAN G3445), after which its holder names no callable. A value that holds one by a Field supplies nothing more: it was given to it here. Each distinct part once.
    private void SupplyHanded(BoundType type, Koto at)
    {
        var start = this.comparisonRows.Count;
        this.AddHanded(type, at);
        this.RecordHanded(start);
    }

    // Records the relations added to `comparisonRows` from `start` on as what whoever is called may store by, and takes them from there.
    private void RecordHanded(int start)
    {
        for (var i = start; i < this.comparisonRows.Count; i++)
        {
            this.RecordContractSupply(this.Stamped(this.comparisonRows[i]));
        }

        this.DropComparisonRows(start);
    }

    // The relations of that supply, added to `comparisonRows`: also of a Type that a condition of the callee names (AddHandedBy).
    private void AddHanded(BoundType? type, Koto at)
    {
        if (type is not { CarriesOrigin: true } || !this.formingBody.IsBody || this.RecordedFailure(at) != BindingRequirement.None)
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
                if (part.Components[0].Components[i] is { FormsRelation: true, StoresOrigin: true } input)
                {
                    foreach (var premise in new WellFormedPremises(this, input, default, input, null, WellFormedSubject.Supplied, null, at, default))
                    {
                        this.comparisonRows.Add(WellFormedRow(premise, at) with { SupplyOnly = true });
                    }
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
    // solve (JudgeSelectedCall), a Function Item where it is formed (CompleteFunctionItem) but for one that names a call Origin,
    // which is open there (CallSubstitution.OpensCallOrigins): each fit (Owe) and each call of the value (RequireCallOriginWhereTypes) proves it,
    // as such a Constraint. A requirement's Self is the substitution's column (PLAN G2798; SPEC 15.6.1, 8.6.1: Self's image is in the caller's
    // terms), as CheckConstraints and OweEvidence read the same clause.
    private void RequireWhereTypes(Koto use, FunctionKoto callee, in CallSubstitution substitution, BindingScope scope, OriginInference? solved)
    {
        if (this.scopes.GetValueOrDefault(callee)?.Constraints is not { } clauses)
        {
            return;
        }

        foreach (var fact in clauses.DirectFacts)
        {
            if (WhereType(fact) is { } named && clauses.Stated(named) is var type && !(substitution.OpensCallOrigins && this.NamesCallOrigin(type, callee)))
            {
                this.RequireWhereType(use, callee, type, substitution, scope, solved);
            }
        }
    }

    // SPEC 15.3.7, 15.6.4 step 3: a value's call proves the where Types that the reference left open, those that name a call Origin, under its solve.
    private void RequireCallOriginWhereTypes(Koto use, FunctionKoto callee, in CallSubstitution substitution, BindingScope scope, OriginInference? solved)
    {
        if (this.scopes.GetValueOrDefault(callee)?.Constraints is not { } clauses)
        {
            return;
        }

        foreach (var fact in clauses.DirectFacts)
        {
            if (WhereType(fact) is { } named && clauses.Stated(named) is var type && this.NamesCallOrigin(type, callee))
            {
                this.RequireWhereType(use, callee, type, substitution, scope, solved);
            }
        }
    }

    private void RequireWhereType(Koto use, FunctionKoto callee, BoundType type, in CallSubstitution substitution, BindingScope scope, OriginInference? solved)
    {
        if (this.DeclaredImage(type, substitution, scope) is { } instance)
        {
            this.RequireInputPremises(use, type, substitution, instance, null, Contribution.Signature, callee, solved, call: null);
        }
    }

    // SPEC 15.6.1 ("Every written or inferred Type must be well-formed"), 15.4.4, 14.8.2, 15.6.5 (DECISIONS R7-M310, PLAN G1995): where
    // `owner`, an unannotated local, a Pattern binding or a for slot of the forming body, takes `type` from `value`, the body states each
    // relation that the Type needs, as a written Type's occurrences do (AddTypeClauseObligations, RetainLayerOutlives): a Closure body that
    // carries the binding and a callee that takes it assume them (AddReceiverPremises; RequireInputPremises' Evidence), and a chain from a
    // fixed or finite Origin to a fixed one runs through them. Returns `type`, which no relation changes. A relation is a row at `value`,
    // in the Semantics cases that its layer exists in, less those where it is held (HeldByValue), both ends read at `value` in each case alone (a `let` region
    // and a region fixed at its call as its value there; SPEC 8.15.2):
    // - to an Origin fixed in the body, from an end that is no region of `owner`: the value's own, whose failure has its one record there;
    // - from a fixed Origin to no region of `owner`: the value states it. A fixed Origin above a `var`'s own region, as a held Function Type's
    //   (LocalBorrowType keeps it), has its row: the region takes a raw Borrow's anchor too, which states nothing;
    // - to a finite Origin with no raw anchor in it, a local's Borrow or a meet with one: a chain past it to a fixed Origin is its own
    //   Refuted relation, and a Loan follows the values, which a call keeps by the premises its callee's body was checked under
    //   (OwnPremises, HandedPremises);
    // - to a raw anchor, which EndsAtAnchor alone reads (an inferred region, 15.6.5): each call that takes the Borrow and a Closure's
    //   creation state it (EndsAtAnchor's readers), so an end whose call's value meets an anchor that no reader states (a slot over an anchor
    //   read through a clause of the call) is a row.
    // A value that failed is no instance (SPEC 23.1.2), as for an input (RequireInputPremises). Each row, RelateCarriedAnchors' too, has a
    // region or an anchor of the body at an end, so it is a row whatever a fit says of it (FormBodyRelation (3)): AddObligation takes it, as
    // it takes a written Type's. `initializer`: an unannotated local's initializer Type, which `type` is part by part and which is well
    // formed, so it is the walk's argument (WellFormedPremises.ArgumentIsEvidence); null for a Pattern binding and a for slot, whose
    // Type is not their value's.
    private BoundType FormInferredType(BoundType type, Koto owner, Koto value, BoundType? initializer = null)
    {
        if (this.RecordedFailure(value) != BindingRequirement.None)
        {
            return type;
        }

        this.LeaveFormations(type, value);
        var formed = ReferenceEquals(owner, value) && this.placeRoots.GetValueOrDefault(SourceRef.Written(value)).Formed;
        foreach (var origin in type.FormsClause ? this.SummaryOf(type).Nodes : [])
        {
            // No source had it: a place formed it of parts that differ, or a later use may bound a region of it. Its clauses are judged once every body is bound (JudgeInferredTypes).
            if (formed || (SlotRegion(origin) && VarRegion(origin) && ReferenceEquals(origin.Binder, owner)))
            {
                this.AddObligation(new(BindingObligationKind.TypeFormation, KotoHelper.UnwrapParentheses(value), BindingDeadline.BodyOrigins, type));
                break;
            }
        }

        if (type.FormsRelation)
        {
            var body = BodyOwner(value);
            foreach (var premise in new WellFormedPremises(this, type, default, type, initializer, WellFormedSubject.InferredType, null, value, default))
            {
                var (bits, inCase) = (this.EntryConditions(premise.Value, body) | this.EntryConditions(premise.Substituted, body), BorrowPattern.None);
                var varying = bits.WithinCaseBound ? bits : BorrowPattern.None; // beyond it the definition failed CheckCaseBound
                do
                {
                    var cases = premise.Cases.And(RegionCases.Exact(inCase, varying));
                    if (!cases.IsEmpty && (!this.HeldByValue(premise.Value, premise.Substituted, owner, value, inCase) || (premise.Equality && !this.HeldByValue(premise.Substituted, premise.Value, owner, value, inCase))))
                    {
                        this.AddObligation(WellFormedRow(premise, value) with { Cases = cases });
                    }
                }
                while (!(inCase = inCase.Next(varying)).IsNone);
            }
        }

        return type;
    }

    // Whether a relation of the Type that `owner` takes from `value` is held, so stated elsewhere (FormInferredType's list), in the case whose borrows are `inCase`.
    // Whether an anchor's reader states it is asked as that reader asks it (EndsAtAnchor), of every case at once. One whose end as written is a region
    // of `owner` is its own, so not held, whatever value that region has by now (EndPlace).
    private bool HeldByValue(BoundOrigin longer, BoundOrigin shorter, Koto owner, Koto value, BorrowPattern inCase)
    {
        if (HoldsOpenFrom(longer, owner) || HoldsOpenFrom(shorter, owner))
        {
            return false;
        }

        var (read, end) = (this.ReadInCase(longer, BodyOwner(value), inCase), this.ReadInCase(shorter, BodyOwner(value), inCase));
        return FixedIn(end, this.formingBody) ? !Own(read) : this.EndsAtAnchor(shorter, value) || (FixedIn(read, this.formingBody) && !Own(end)) || BodyLocalIn(end, this.formingBody);

        bool Own(BoundOrigin origin) => SlotRegion(origin) && ReferenceEquals(origin.Binder, owner);
    }

    // SPEC 15.6.1, 15.8.2, 5.2.2, 15.6.5 (DECISIONS R7-M310): a Closure's body assumes the Type of each binding it carries well formed
    // (AddReceiverPremises). A relation of one that ends at a raw anchor of the evaluating body has no statement yet (EndsAtAnchor): the
    // Closure's creation states it, a row at `literal` in the layer's Semantics cases, so what the body gives back at the anchor is judged
    // (A5's chains read an anchor as an inner node). Every other relation is its binding's (FormInferredType).
    private void RelateCarriedAnchors(ClosureDef plan, FunctionKoto literal)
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
    private bool EndsAtAnchor(BoundOrigin end, Koto use) => this.RegionValueAtUse(end, use, RegionCases.Every) is var read && HasAnchor(read) && !FixedIn(read, this.formingBody);

    // SPEC 10.2 row 2, 15.3.6 (PLAN G585): a part that waits at `ref{a}/U` for a value call's solve is a borrowed owner temporary,
    // of U (Materialization) or of its own Type (a fill, a mixed range), at a root or nested row: its Place Origin is an input bound of
    // `a`, by the key of a named call's evidence walk (InferComposite's Aggregate part, InferLiteral: InferTemporary). A part of Join
    // kind at `ref/(...)`, which InferComposite borrows too, is PLAN G729's exception and no key here: whether a value call takes it
    // is the question of a temporary carried out of its arm.
    private void AddTemporaryBound(Koto part, BoundType pattern, OriginInference inference, BindingScope scope)
    {
        if (pattern is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref, Origin: { } origin } &&
            (this.KindOf(part) == PartKind.Aggregate || this.Materialization(part, pattern, scope) is not null))
        {
            this.AddInputBound(inference, origin, this.PlaceOrigin(part, PlaceUse.Shared));
        }
    }

    // SPEC 15.6.4, 15.3.6: the input `i` of the callable value `binder`, its result after the last, as its declaration writes it, which
    // `pairs`, its Item's binding (ItemSubstitution), instantiates; null for a Closure and for one known by its Function Type alone, whose
    // formed part is the contract's own.
    private BoundType? WrittenItemPart(Koto? binder, in CallSubstitution pairs, int i)
        => pairs.Binder is null || binder is not FunctionKoto function ? null
            : i < function.Parameters.Count ? this.ParameterOf(new(function), i) : HirTables.Symbol(function)!.Type;

    // SPEC 15.6.4, 8.1.2 (PLAN G457 (R2)): that part of a named function's Item as `call`, the Item's binding with the call's solution, gives it in one pass and
    // the calling code at `scope` reads it, as a named call's (CallType): the formed signature has read a call Origin of the function's own body as that body's.
    // In that signature's form (TryCallable; SPEC 8.2.3, PLAN G4089): what the call fitted there, a Tuple literal at a `T` that a premise makes a Tuple, is completed at one Type with it.
    // Null for any other callable value, and for a requirement's Item, whose Self the pass does not hold yet (PLAN G2852).
    private BoundType? ItemPartImage(Koto? binder, in CallSubstitution pairs, in CallSubstitution call, int i, BindingScope scope)
        => binder is FunctionKoto { IsRequirement: false } && this.WrittenItemPart(binder, pairs, i) is { } written && this.DeclaredImage(written, call, scope) is { } image
            ? this.CallableContractType(image, scope) : null;

    // A value call instantiates the same nested input/signature Origins and result premises as an ordinary call.
    // The selected contract supplies structure; Origin relations are checked after solving, at their supplying values. A waiting part,
    // which has no actual yet, and a failed one (rule W, DECISIONS BU-79) are no evidence (SPEC 10.5.1). An argument is read by its rows
    // (R3, DECISIONS BU-104; PLAN G504): a root without child rows by its Type, a waiting Typed one's adaptation (PLAN G537); a Tuple or
    // array literal or a join its call classifies, which waits, by each Evidence leaf whose Typed part adapts at the leaf's pattern as the
    // named call's evidence walk adapts a typed part (InferAdapted; SPEC 10.5.1, 14.9.2), whether or not it waits (WaitsForValueCallSolve
    // is its completion, no evidence question; PLAN G2058), an erasure's pair (IsErasure) only as its place's one part (IsOnePart): the
    // meet search never erases (SPEC 7.7.4, 10.5.1), so distinct callables give none, and the same callable's meet is G537's rest. The
    // solve judges no Origin relation (SPEC 15.6.1; SolveCall).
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
        // PLAN G1078: the solve's state is the call's (Kept, at the call: `use`), which its rows read after it (BindValueCall). A function
        // binder's signature is the solve's Signature, as a candidate's is (DECISIONS R7-M132).
        var function = binder as FunctionKoto;
        var waited = solution with { Binder = binder, Signature = function is null ? default : new(function), FirstSolve = true };
        var inference = waited.BeginInference();
        for (var i = 0; i < actuals.Length; i++)
        {
            this.ChildGroup(solution, i, out var start, out var end);
            if (start == end && actuals[i] is { } actual)
            {
                CollectEvidence(parameters.Components[i], actual);
                this.CollectProjections(parameters.Components[i], parameters.Components[i], actual, solution.Rows[i].Part, ref waited, scope);
            }
            else if (solution.Rows[i].Part.Node is { } root)
            {
                // A default row has no node; a value call's row (clause (iv)), never a prepared part.
                this.AddTemporaryBound(root, parameters.Components[i], inference, scope);
                if (start == end)
                {
                    this.CollectProjections(parameters.Components[i], parameters.Components[i], null, root, ref waited, scope);
                }
            }

            for (var j = start; j < end; j++)
            {
                if (this.IsEvidenceLeaf(solution, j, end) && this.childRows[j] is { Pattern: { } pattern, Part: var part } &&
                    BoundTypeOf(Core(part)) is { } typed &&
                    this.KindOf(part.Node!) == PartKind.Typed && (!IsErasure(typed, pattern) || this.IsOnePart(solution, j, start, end)) &&
                    this.AdaptInput(part, FixedPattern.Of(this, pattern, solution.Fixed, default), this.ArgumentType(part, typed), scope, null, null, out var adapted, out _, out _, deferAcquisition: true))
                {
                    CollectEvidence(pattern, adapted);
                    this.CollectProjections(pattern, pattern, adapted, part, ref waited, scope);
                }
                else if (this.childRows[j] is { Pattern: { } borrowed, Part: var temporary })
                {
                    this.AddTemporaryBound(temporary.Node!, borrowed, inference, scope);
                    if (this.IsLeaf(solution.ChildSlice[0], j, end))
                    {
                        this.CollectProjections(borrowed, borrowed, null, temporary, ref waited, scope);
                    }
                }
            }

            this.CollectInputPremises(this.WrittenItemPart(binder, pairs, i) ?? parameters.Components[i], parameters.Components[i], actuals[i], inference, use, pairs, null);
        }

        if (expected is not null)
        {
            // SPEC 10.8, 15.3.6: the expected result is evidence as at a named call (ExpectedResultRead, CollectExpectedResult).
            var read = this.ExpectedResultRead(waited, result, expected);
            this.MatchResultOrigins(result, read, binder, origins, inputs);
            this.CollectExpectedResult(ref waited, scope, result, result, result, read);
        }

        this.CollectDeclaredRelations(inference, null, pairs);
        if (function is not null && CarriesResultPremises(function))
        {
            this.AddResultBounds(function, inference, null, pairs, result);
        }

        // The rows of the solve's variables (OriginInference.Positions), as a named call's (CollectPositions): this value's
        // signature, whose Type slots the callee's reference fixed.
        inference.NamePositions();
        for (var i = 0; i < parameters.Components.Count; i++)
        {
            this.PlacePositions(inference, parameters.Components[i], result: false);
        }

        this.PlacePositions(inference, result, result: true);

        // J2 (SPEC 15.3.6, 15.2.2; PLAN G936; R7-O1 b1, the Middle's ruling of 2026-11-19): the direct call's rule, one member for both
        // paths (SlotSolution.OpenWaited): an Origin that a waiting part's position names is a variable the waiting part's
        // check bounds too, solved as `(E and region)` with the call's region, so the waiting part is completed over the region and its
        // Type's clauses are the call's rows (RequireClause), never a second judgment of its formation. A Function Type's per-call Origin is one
        // too: another input may stand at it (SPEC 15.3.4). A value call has no Type slot to open: its callee's
        // reference fixed them, and a Type parameter that its signature names is the caller's, also where the callee is the caller.
        waited.OpenWaited();
        this.SolveCall(inference, origins, inputs, []);
        this.RecordOpenings(waited.Call, waited);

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

    // A meet outlives an Origin exactly when each operand does, so each failing operand is its own chain (SPEC 15.6.1 Identity).
    private void RequireResultOutlives(BoundType result, BoundOrigin value, BoundOrigin substituted, Koto use, BorrowPattern condition, bool own = false)
    {
        if (value.Kind == OriginKind.Intersection)
        {
            for (var i = 0; i < value.Operands.Count; i++)
            {
                this.RequireResultOutlives(result, value.Operands[i], substituted, use, condition, own);
            }
        }
        else if (!HeldAlone(value, substituted))
        {
            this.AddObligation(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, result, value, substituted, WellFormed: true) { Cases = new(condition), Own = own });
        }
    }
}
