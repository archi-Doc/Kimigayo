// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Checked parts (SPEC 10.5.1, 10.1, 10.4 step 1, 10.6; PLAN G924 AF-3b, design-af3 Revision 2, the owner's O-335 (a) and O-351 (a)):
// a nested call, construction or contextual Case that awaits its call is checked against the expected Type at its position under
// each remaining candidate, once per distinct expected Type.
// - Responsibility: FitArgument's row "checked against the expected Type" (FitChecked) and its memo (dependentChecks): whether such a
//   part checks at a candidate's closed Type E, and its class there; the count of the queries one resolution starts (SPEC 10.6).
// - Inputs: the part (prepared by its call's probe: its callee group, its arguments, its explicit Type arguments, its Case), E and the
//   part's scope. Its verdict at E is its own resolution's, as a query that publishes nothing: a call's selection (SelectCallAt,
//   Binding.CallSelection) and a Case construction's fit (FitConstructionAt, Binding.Enums).
// - Outputs: Inapplicable where the part's resolution at E has no applicable candidate or is ambiguous (Rd1), with the failed check
//   as the trial's fact (LeaveChecked, CheckedPartFailure); otherwise Waiting with the class that its result has there (OwnsResult,
//   CheckedClass) and the Type of that result (CheckedVerdict.Result), a Pending premise, a nested declaration or signature failure and a correlation failure included (O-335 (a): a refusal
//   read in a losing candidate's trial never decides the call; the selected candidate's completion binds the part at E and reports them).
// - Reader (ArgFlow ruling 146, one judge): a candidate trial reads Inapplicable and the failed check (SPEC 10.5.1, R1.7) and never judges
//   the part again.
// - Invariants: dependentChecks keys a part by its core's syntax identity (SourceRef, kindRecords' key) and E by reference (an
//   interned Type), and by whether it is asked in the view of its use, as a selection asks, or in the scope of its use, where the
//   result has its Origins (SPEC 15.3.6 Applications, FitsStated); it lives for one pass (ResetPass) and a query starts only on a miss, so each part is checked once per distinct E;
//   the queries one outermost resolution starts are counted (resolutionWork; BeginResolution: a named call's selection, or a check
//   with no evaluation open) and past ResolutionWorkLimit (IMPL A.4) no query runs: the part is kept unchecked and the resolution's
//   outermost call, or the part whose check began it, is refused (ResolutionWorkLimit_Kd, RefusesResolution), never selected. A verdict
//   is a function of that key only. SPEC 10.4 step 1's exception (an unbound slot takes the argument whole) and step 2's MetOpenSlot read the candidates' declared patterns and the pair at the comparison, never a stored verdict, so
//   the key is the same at an open E (Binding.OpenSlots: no owner is carried into a query).
// - Prohibitions: no binding, record or node write; no reader decides a checked part's fit but through FitArgument. FitsStated, the reader outside the view,
//   gives an Origin alone; the row's own fit at the part so fixed decides.
public sealed partial class Binding
{
    // IMPL A.4 (the owner's O-351 (a)): the distinct (part, expected Type) queries one outermost call's resolution may start.
    internal const int ResolutionWorkLimit = 4096;

    private readonly Dictionary<(SourceRef Part, BoundType Expected, bool ReadsNoOrigin), CheckedVerdict> dependentChecks = new();

    // The queries the current outermost resolution started (memo hits not counted), and whether one was refused past the limit.
    private int resolutionWork;
    private bool resolutionLimited;

    // SPEC 10.4 step 1, 10.2.2 (design-af3 R1.2, ArgFlow ruling 63): the class of a part checked at `expected` by whether its resolution
    // there returns an owner value (null: it decided nothing, Expected-Type fitting): at `ref/U` and `objref/U` an owner value is the one
    // temporary of the position, borrowed (BorrowsOneValue: Cross-Semantics adaptation), and a returned `ref/T` is passed as itself (Expected-Type fitting, 10.2.2 item 2); by value an owner value fits directly (Expected-Type
    // fitting) and a borrow value is value-read (Cross-Semantics adaptation), but at a bare atom, an unbound `T`, which takes a returned
    // value or a returned borrow whole (Expected-Type fitting, 10.2.2 item 2; Binding.OpenSlots). The one class source of a checked
    // part at a closed and at an open position.
    private ArgumentAdaptation CheckedClass(BoundType expected, bool? ownerResult)
        => ownerResult is { } owner && (owner ? this.BorrowsOneValue(expected) : expected.Kind != BoundTypeKind.Semantics && !IsOpenAtom(expected))
            ? ArgumentAdaptation.CrossSemanticsBorrow : ArgumentAdaptation.ExpectedTypeFitting;

    // FitArgument's row for a part that awaits its call as a Call or Case: Inapplicable with the failed check as the trial's fact, else
    // Waiting with its class at the position.
    private CandidateApplicability FitChecked(Koto part, Koto node, PartKind kind, BoundType type, BindingScope scope, out BoundArgumentOperation operation)
    {
        var verdict = this.CheckedAt(node, kind, type, scope.SelectionView);
        if (verdict.Failure is { } failure)
        {
            operation = default;
            this.LeaveChecked(new(node, type, failure));
            return CandidateApplicability.Inapplicable;
        }

        operation = new(part, null, type, ArgumentOperationKind.Value, this.CheckedClass(type, verdict.OwnsResult));
        return CandidateApplicability.Waiting;
    }

    // The memo: the part's verdict at `type`, queried on a miss as a selection's evaluation (candidateTrials: its fits bound no omitted
    // Origin and a refusal it reads is held), counted toward its resolution's limit. A contextual Case and a call whose probe published
    // a Case are constructions (FitConstructionAt); every other call is selected (SelectCallAt). `scope` is the scope its call's
    // arguments are bound in, the one its probe bound the part in, or that scope's view: a selection reads no Origin (SPEC 10.1).
    private CheckedVerdict CheckedAt(Koto part, PartKind kind, BoundType type, BindingScope scope)
    {
        var node = PartCore(part);
        var key = (SourceRef.Of(node), type, scope.ReadsNoOrigin);
        if (this.dependentChecks.TryGetValue(key, out var kept))
        {
            return kept;
        }

        var began = this.BeginResolution();
        if (++this.resolutionWork > ResolutionWorkLimit)
        {
            this.resolutionLimited = true;
            return new(null, null); // SPEC 10.6: decides nothing; the outermost call is refused.
        }

        if (this.MeasureCallInference)
        {
            this.inferenceQueries++;
        }

        CheckedVerdict verdict;
        this.candidateTrials++;
        try
        {
            verdict = IsOperation(node) ? this.FitOperationAt(node, type, scope)
                : kind == PartKind.Call && node is InvocationKoto call && HirTables.Symbol(CheckedCallee(call, out _))?.EnumCase is null
                ? this.SelectCallAt(call, type, scope) : this.FitConstructionAt(node, type, scope);
        }
        finally
        {
            this.candidateTrials--;
        }

        if (this.RefusesResolution(node, began))
        {
            return new(null, null); // The part's own Resource record, on which its consumer rests.
        }

        return this.dependentChecks[key] = verdict;
    }

    // SPEC 12.3.1, 13.3.1, 4.6.2, 10.5.1: whether a waiting operation (IsOperation) checks at an expected Type, as a query that writes
    // nothing: at a bare atom it holds and binds nothing; at a Type it has a value of, each operand checks at the Type that gives it
    // (OperandTypesAt). Its result is an owner value, a written borrow's a borrow value.
    private CheckedVerdict FitOperationAt(Koto operation, BoundType expected, BindingScope scope)
    {
        var borrows = operation is ConversionKoto;
        var type = borrows ? expected : this.ExpectedTypeOf(expected);
        var verdict = new CheckedVerdict(null, OwnsResult: !borrows) { Result = borrows ? null : type };
        if (IsOpenAtom(type))
        {
            return verdict;
        }

        if (!this.OperandTypesAt(operation, type, scope, out var left, out var right))
        {
            return new(CallSelection.NoneApplicable, default);
        }

        var query = this.BeginSelectionQuery(); // As a Case's payloads (FitConstructionAt): an operand's fit may query its own parts.
        try
        {
            var (first, second) = OperandsOf(operation);
            return Fits(first, left) && Fits(second, right) ? verdict : new(CallSelection.NoneApplicable, default);
        }
        finally
        {
            this.EndSelectionQuery(query);
        }

        bool Fits(Koto? operand, BoundType? at) => at is null || this.FitsOperand(operand!, at, scope);
    }

    // SPEC 10.6 (ArgFlow ruling 188): an outermost resolution begins where no evaluation is open, its count afresh: a named call's
    // (BindCallCore, around its selection, which opens no resolution of its own: SelectAt begins none), or a part checked with no evaluation
    // open (CheckedAt: a construction's payload, a value call's argument). True when this entry began it: it reads the limit where its
    // resolution ends (RefusesResolution).
    private bool BeginResolution()
    {
        if (this.candidateTrials > 0)
        {
            return false;
        }

        this.resolutionWork = 0;
        this.resolutionLimited = false;
        return true;
    }

    // SPEC 10.6, 23.1.1 (the owner's O-351 (a); ArgFlow ruling 188): where the resolution an entry began ends: past the limit nothing is
    // selected there; its outermost call or part is refused, a Resource record with its limit as every implementation limit's
    // (ImplementationLimit), not a selection's record of parties (RecordSelection), and a call's waiting parts rest on it. True when
    // refused; the one reader of resolutionLimited.
    private bool RefusesResolution(Koto site, bool began)
    {
        if (!began || !this.resolutionLimited)
        {
            return false;
        }

        if (site is InvocationKoto call)
        {
            this.MarkWaitingHeaders(call);
        }

        this.RecordPending(site, BindingRequirement.ResolutionWorkLimit, []);
        return true;
    }

    // SPEC 10.5.1: the outcome of a part's check against an expected Type: Failure, the part's own resolution there has no applicable
    // candidate or is ambiguous (NoneApplicable, Ambiguous), or null with whether its result there is an owner value (OwnsResult, SPEC
    // 3.4.1; null where it decided nothing), from which a candidate's fit takes its class (CheckedClass) and a join whether it is one
    // value (HoldsOwnerValue), and the result's Type (Result; null for a Case construction, which is what it holds, for a borrow, and where it decided nothing); for a qualified Case construction, the enum Type its qualifier fixes there (Owner), which its publisher
    // must reach too (BindEnumConstruction).
    private readonly record struct CheckedVerdict(CallSelection? Failure, bool? OwnsResult, BoundType? Owner = null)
    {
        internal BoundType? Result { get; init; }
    }

    // SPEC 10.5.1 (design-af3 R1.5): the part checked against its expected Type that made a candidate inapplicable, that Type and its own
    // resolution's outcome there (NoneApplicable or Ambiguous), diagnostic payload only (the record's Checked fact, CheckedFact).
    private readonly record struct CheckedPartFailure(Koto Part, BoundType Expected, CallSelection Outcome)
    {
        // The epoch of the innermost open frame it is read in (design-r2 Amendment 5).
        internal long Epoch { get; init; }
    }
}
