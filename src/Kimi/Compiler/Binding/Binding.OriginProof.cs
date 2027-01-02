// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The Origin proof and the relation judge (SPEC 15.3.3, 15.3.6, 15.4.4, 15.6.1, 15.6.5; PLAN G74; DECISIONS R7-M66, R7-M120).
// - Responsibility: the pure proof (ProvesOriginOutlives; Final's IsVerifiedOriginObligation) and an Origin's one resolution at its
//   use (OriginAtUse); a fit's Origin part (FitOrigin, FitConjunct) and the bounds it gives an open initializer's omitted Origins
//   (FitOriginOutlives, BoundedInitializer) and a proven body chain's bound in the region graph (FitOrigin); a Type's clauses,
//   its containers' included (NextClause), proven (CheckTypeOriginRelations) or obligations at an occurrence
//   (AddTypeClauseObligations), a callee's in a comparison (ContractRelations.OweClauses) and Type declarations' Origin contracts
//   (BindTypeOriginContracts); a comparison's region rows (LeavesBodyRows, ComparedRegionLimit); and the relation judge
//   (JudgeOriginRelation, JudgeOriginObligation) for OJ1, OJ3 and OJ4 alone: the declaration frame (JudgeDeclarationPosition,
//   FailedDeclaredRelation), Owned's static check (RefutedStatic) and a Callable comparison (PositionFits, ComparedRegionLimit,
//   LeavesBodyRows); and for one question about a refused use (RestsOnAnother, Prohibitions).
// - Inputs: the premises at a use (EntailsOrigin, Binding.OriginPremises.cs), the Origin declarations and local initializers, the
//   classes (Binding.OriginClasses.cs) and the region graph.
// - Outputs: a proof's answer, a judgment (OriginJudgment), the obligations a fit or a Type's clauses form (AddObligation), an open
//   initializer's declaration and bounds (InitializerDeclaration, BoundInitializerOrigin), the Type declarations' Origin declarations
//   (BindTypeOriginContracts), a proven body chain's bound in the region graph with no obligation (RecordLocalRegionBound) and a
//   comparison's rows in its query's row sink (comparisonRows).
// - Invariants: a proof request leaves originStateVersion unchanged (PLAN G74's throw), and a session environment reused at it finds
//   regionVersion unchanged (BeginRequest's throw; DECISIONS R7-M120 F-1); between fixed Origins the judge reads premises alone, so a
//   relation they do not prove is Unknown.
// - Prohibitions: no body relation is judged here (FormBodyRelation forms its row and A5 judges it), except that RestsOnAnother asks of the
//   rows of a use that fails whether another way holds: a record or the limit, never an acceptance; no record (its callers record);
//   no message text.
public sealed partial class Binding
{
    // The row sink of every reader of a comparison's region conjuncts (CallableInstance.Rows; LeavesBodyRows): one reused list (warm
    // 0 B), each reader's segment from the end it found when it built its query, formed or dropped and truncated when it returns.
    private readonly List<BindingObligation> comparisonRows = new();

    // SPEC 15.6.1 ("one of that body's relations and is judged with them"): each relation over a region that a Callable condition of a use left as a row
    // of its body (CallableRows), with the key of that row. Its one reader is the clause's proof, which forms no row (LeftToBody).
    private readonly Dictionary<(ExecutableBody Body, BoundOrigin Longer, BoundOrigin Shorter, RegionCases Cases), ObligationKey> callableRows = new();

    // SPEC 8.2.3, 15.3.6: the relations over a region that an identity or a Contract's arguments of a use left as rows of its body (OwePlaces), by that body and the condition as its proof normalizes it:
    // a range of the rows' keys. Its one reader is the step of a clause list of that body, which forms no row (JudgeClause, NotOwed).
    private readonly Dictionary<(ExecutableBody Body, BoundConstraint Clause), (int Start, int Count)> owedRows = new();
    private readonly List<ObligationKey> owedKeys = new();

    // The places of the two Types that PlacesAgree compares, reused.
    private readonly List<(BoundOrigin Reference, BoundOrigin Conformance)> identityPlaces = new();
    private readonly HashSet<(BoundType Reference, BoundType Conformance)> identityMet = new();

    // The one version of the Origin state that premise environments are built from: Origin declarations' formation and replacements,
    // local initializer inference (each bound it takes: RecordInitializerBound), inherited declarations, every new obligation (AddObligation; R5 and
    // J1 read their region bounds) and every new supply (RecordSupply).
    // A reused environment (a premise session's, a Callable comparison's, a body's oracle) is valid only at the version it was built at,
    // and a proof request leaves it unchanged (PLAN G74). It stays while a session's judge changes that state between its requests.
    // Within an open premise session, regionVersion does not move between a session environment's build and its reuse at the same
    // version; a reuse that finds it moved is InternalInvariant without recovery (BeginRequest's throw; DECISIONS R7-M120 F-1). Outside
    // a comparison an environment reads no region bound (LocalRegionBound is read only by a comparison's R5 and J1,
    // AddComparisonPlaces), so a bound's move there is caught conservatively; the contract forbids it there too.
    private int originStateVersion;

    // The candidate evaluations in progress (EvaluateCallCandidates): the Origin part of a fit there is the pure answer, since only the
    // selected candidate's bounds are recorded, after selection (FitsOriginOutlives); a refusal read there is held for the selection
    // in the same way (Refusal.Settle, SettleSelected).
    private int candidateTrials;

    // Set while a selected call's fits are collected (CollectFitBounds): the Origin part of a fit is then the pure answer, and the
    // bounds of Origins omitted in open initializers are recorded for that call (FitsOriginOutlives).
    private bool collectingFits;

    // How one conjunct of a fit held (FitConjunct): not by its ordinary answer (None), by bounding an Origin omitted in an open initializer
    // with the value (Initializer; BoundedInitializer, SPEC 15.4.4), or by the premises' proof (Proven).
    private enum ConjunctFit : byte
    {
        None,
        Initializer,
        Proven,
    }

    // Whether a fit records its facts now (its Origin bounds and rows, a rested fit's record):
    // outside candidate trials and collected fits, whose facts are the selected candidate's, recorded when its node is bound; a
    // collected fit records only the bounds of its open initializers' omitted Origins (FitsOriginOutlives).
    private bool RecordsFacts => this.candidateTrials == 0 && !this.collectingFits;

    internal bool IsVerifiedOriginObligation(in BindingObligation obligation)
    {
        if (obligation.Kind == BindingObligationKind.OriginInference && obligation.Longer is { } pending)
        {
            // SPEC 15.3.6: an Origin resolved to an open region is that local region; it needs no annotation.
            var resolved = this.OriginAtUse(pending, obligation.Use, new(obligation.Cases.Fixed));
            return resolved.Kind is not (OriginKind.Inference or OriginKind.Unbound) || IsLocalRegion(resolved);
        }

        if (obligation.Kind == BindingObligationKind.OriginOutlives && obligation.Longer is { } longer && obligation.Shorter is { } shorter)
        {
            return this.ProvesOriginOutlives(longer, shorter, obligation.Use, obligation.Body, new(obligation.Cases.Fixed)) &&
                (!obligation.Equality || this.ProvesOriginOutlives(shorter, longer, obligation.Use, obligation.Body, new(obligation.Cases.Fixed)));
        }

        return false;
    }

    // SPEC 15.6.1, 15.6.5: the judgment of an Origin obligation's relation; `==` holds when both directions do, and otherwise takes
    // the worse direction (Severity). `reversed` tells that the reverse direction decides it, so a record names that direction's longer end
    // first.
    internal OriginJudgment JudgeOriginObligation(in BindingObligation obligation, out bool reversed)
    {
        reversed = false;
        var forward = this.JudgeOriginRelation(obligation.Longer!, obligation.Shorter!, obligation.Use, obligation.Body, obligation.Cases.Fixed);
        if (!obligation.Equality || forward == OriginJudgment.Refuted)
        {
            return forward;
        }

        var backward = this.JudgeOriginRelation(obligation.Shorter!, obligation.Longer!, obligation.Use, obligation.Body, obligation.Cases.Fixed);
        reversed = Severity(backward) > Severity(forward);
        return reversed ? backward : forward;
    }

    // SPEC 15.6.5: local storage regions carry their source bounds to ownership; a finite-to-local-to-fixed chain is refuted
    // even in checking code. Fixed contracts still need established premises; finite relations carry their actual Loans
    // through the same reaching-value graph as inferred local regions. `body` formed the relation; an enclosing body's atom, which only
    // its Closure's environment brings in, is fixed there and never judged through its sources (SPEC 15.6.5). `comparison`: none, or the
    // literal alone of a comparison whose request asks without its required sides (CallableInstance.LiteralAlone), handed on to every proof.
    internal OriginJudgment JudgeOriginRelation(BoundOrigin longer, BoundOrigin shorter, Koto use, ExecutableBody body, BorrowPattern condition = default, in CallableInstance comparison = default)
    {
        longer = this.OriginAtUse(longer, use, new(condition));
        shorter = this.OriginAtUse(shorter, use, new(condition));
        if (this.SourcesIn(longer, body))
        {
            return this.JudgeLocalRegion(longer, shorter, use, body, condition, comparison);
        }

        if (longer.Kind != OriginKind.Intersection || this.ProvesOriginOutlives(longer, shorter, use, body, comparison, new(condition)))
        {
            return this.JudgeOriginAtoms(longer, shorter, use, body, condition, comparison);
        }

        // SPEC 15.6.5: a meet outlives an Origin when each of its operands does, each the end of its own chain (as OriginOutlives
        // reads it): a raw Place borrow's anchor is an inferred region (SPEC 5.2.2), a local region is judged through its sources; the
        // worst operand decides.
        var worst = OriginJudgment.Proven;
        for (var i = 0; i < longer.Operands.Count; i++)
        {
            var judgment = this.JudgeOriginRelation(longer.Operands[i], shorter, use, body, condition, comparison);
            worst = Severity(judgment) > Severity(worst) ? judgment : worst;
        }

        return worst;
    }

    // The atom that supplies an Origin at its use (DECISIONS R4-M133): the Origin declarations and local initializers that enclose the use
    // applied, innermost first, completed (CompletedOrigin), and no receiver resolution: a Borrow's own atom, which a classified Closure's
    // receiver resolution alone turns into ρ (ResolveReceiver, the step after this one). A record's Supplier is this, at its use. A `let`
    // region, written or a declaration's replacement, reads as its value in its own body, in the cases the caller's judgment holds in
    // (RegionValueAtUse; PLAN G492-a (ii)). A meet is
    // normalized there under the premises at the use (PremiseMeet), entered for a meet alone: this is a hot path, and an Origin of any
    // other kind returns with no further call (PLAN G2108; DECISIONS R7-M312).
    internal BoundOrigin SuppliedAtUse(BoundOrigin origin, Koto use, RegionCases cases)
    {
        var supplied = this.CompletedOrigin(this.RegionValueAtUse(this.DeclaredAtUse(origin, use), use, cases));
        return supplied.Kind == OriginKind.Intersection ? this.PremiseMeet(supplied, use) : supplied;
    }

    // O-400 (b) (PLAN G492-a (ii) Revision 5): a failed condition of a Callable comparison is the located limit where a direction its
    // ends' values do not prove has, at its shorter end, a region of the use's body published as an inclusion (ReadsLetValue: a `let`
    // region, or a slot an equality fixes to one, FixedRegion): the comparison reads that end as the region (O-363 (a)), which may lie
    // inside its value, so only the region reading decides the condition, and the uses of the compared Type read values (LeavesBodyRows
    // leaves no row their values do not prove), until (a) or (a') designs the region reading at uses. A direction with a fixed shorter end
    // keeps its record: a `let` region outlives nothing its value does not, so the readings agree; so does a region equal to its value (a
    // slot fixed by equality to an Origin through which no inclusion is read, FixedRegion; SPEC 15.3.6) at either end.
    // Valid and invalid programs alike: no fact at the comparison separates them, since each verdict is decided at the uses of the
    // compared Type (us2 and us2n are identical through the comparison). So the invalid us family is rejected at the comparison by
    // this limit at dev's UnprovenOriginContract_Kd site, a record that differs from the one O-400 (b) states (Q13; no acceptance move).
    // The class of every failed condition whose check calls LeavesBodyRows (DECISIONS R4-M222's owners: a member position,
    // RelationWalk.PositionFits; a Function component's well-formedness, RelationWalk.FunctionFits; a declared clause, ContractFits; an
    // input's well-formedness or a result premise, ContractRelations' Owed), so a conjunct the gate refused for such an end is the limit at every
    // one (the owner's O-661 (C); PLAN G1815). Its ends arrive as written and are read as LeavesBodyRows reads them (ComparedEnd), a
    // direction's shorter end as its row names it: a required per-call Origin lifted to its bound (LiftedShorter, in the condition's
    // cases; the end itself where no lift applies). Which directions the comparison cannot decide is ComparedAtRegion's answer.
    internal bool ComparedRegionLimit(BoundOrigin longer, BoundOrigin shorter, bool equality, Koto use, in CallableInstance comparison, BorrowPattern condition)
    {
        (longer, shorter) = (this.ComparedEnd(longer, use, comparison, condition), this.ComparedEnd(shorter, use, comparison, condition));
        return this.RegionLimit(longer, shorter, equality, use, comparison, condition);
    }

    // ComparedRegionLimit's class over ends already read (ComparedEnd): also a comparison row's at its close (ComparedRowHolds), whose ends the
    // comparison read and lifted, in no comparison.
    internal bool RegionLimit(BoundOrigin longer, BoundOrigin shorter, bool equality, Koto use, in CallableInstance comparison, BorrowPattern condition)
    {
        var atShorter = this.ComparedAtRegion(longer, shorter, use, comparison, condition);
        var atLonger = equality && this.ComparedAtRegion(shorter, longer, use, comparison, condition);
        return (atShorter || atLonger) && (atShorter || this.JudgeCompared(longer, shorter, use, comparison, condition) == OriginJudgment.Proven) &&
            (!equality || atLonger || this.JudgeCompared(shorter, longer, use, comparison, condition) == OriginJudgment.Proven);
    }

    // Whether `end` holds a region of the use's body that may lie inside the value a use reads for it (RegionValueAtUse): a value published
    // as an inclusion (LocalRegion.Equality false): a `let` region's, or that of a `let` or `var` slot an equality fixes to such an end
    // (the name, C-548's, says its `let` case). A region whose value is an equality equals it, so it is none and the value reading
    // decides (SPEC 15.3.6 "Unless fixed by equality"; DECISIONS R8-M56 as amended, C-548, C-554). Read by O-400 (b)'s limit
    // (ComparedRegionLimit) and by FixedRegion, whose region equal to such an end lies inside its value too.
    internal bool ReadsLetValue(BoundOrigin end, Koto use)
    {
        for (var i = 0; this.regionValues != 0 && i < (end.Kind == OriginKind.Intersection ? end.Operands.Count : 1); i++)
        {
            if (this.ValueRow(end.Kind == OriginKind.Intersection ? end.Operands[i] : end, BodyOwner(use)) is { EqualsValue: false })
            {
                return true;
            }
        }

        return false;
    }

    // Whether `end`, as a comparison reads it, holds a region of the use's body with a published value, an inclusion (EqualValue has read an
    // equality), which any other use reads as that value (RegionValueAtUse changes it): the comparison leaves a row over it only where the
    // values prove it (LeavesBodyRows, O-400 (b)).
    internal bool ReadsAsValue(BoundOrigin end, Koto use, BorrowPattern least) => !ReferenceEquals(this.RegionValueAtUse(end, use, new(least)), end);

    // The answer of two relations that must both hold.
    private static OriginEntailment Least(OriginEntailment a, OriginEntailment b) => a < b ? a : b;

    // The order in which a judgment fails a relation: Refuted before Unknown before Undecided before Unrepresentable.
    private static int Severity(OriginJudgment judgment) => judgment switch
    {
        OriginJudgment.Refuted => 4,
        OriginJudgment.Unknown => 3,
        OriginJudgment.Undecided => 2,
        OriginJudgment.Unrepresentable => 1,
        _ => 0,
    };

    private static bool IsWithin(Koto use, Koto declaration)
    {
        for (var current = use; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, declaration))
            {
                return true;
            }
        }

        return false;
    }

    // A cursor before the first of a Type's clauses (NextClause), the declared relations and formation rows alone: a Function Item's and a
    // Closure's Type state none (SPEC 15.6.1, 15.6.4 step 3): its function's relations are conditions of each call of it and of each
    // comparison (FormCallClauses, OweClauses), over per-call Origins that no Type fixes.
    private static ClauseCursor ClausesOf(BoundType type) => new(type.Kind is BoundTypeKind.FunctionItem or BoundTypeKind.Closure ? null : type.Symbol?.Declaration, 0, 0);

    // Whether each Origin argument of `type` itself is formed.
    private static bool StatesOriginArguments(BoundType type)
        => type.OriginArguments.Count == (type.Symbol?.Schema?.Origins.Count ?? type.OriginArguments.Count) && !type.OriginArguments.Contains(null!);

    // Whether a use of `type` may owe a clause (NextClause): its Origin arguments are complete, so a slot left open (an omitted Origin that
    // a construction or an annotation binds later, SPEC 10.8, 15.4.4) owes nothing here and its clauses are owed where it is bound, and it
    // has Origin arguments, which its declaration's and containers' clauses relate, or its clauses read its Type arguments
    // (ReadsTypeArguments).
    private bool StatesClauses(BoundType type)
        => StatesOriginArguments(type) && (OccurrenceOrigins(type, [BoundOrigin.Static]).Length != 0 || this.ReadsTypeArguments(type));

    // Whether `type`'s clauses (NextClause) read its Type arguments: its declaration publishes a formation, which its Type arguments alone
    // may instantiate (O-757 (A): `Z<ref{o}/i32>`). Its declared relations and its containers' clauses read its Origin arguments alone.
    private bool ReadsTypeArguments(BoundType type)
        => type.Symbol?.Declaration is { } declaration && this.originDeclarations.TryGetValue(declaration, out var stated) && stated.FormationRows.Length != 0;

    // The declaration of the clause NextClause last gave at `cursor` where that clause is a row of its formation (its rows after its
    // Relations), the one kind that reads the Type's Type arguments (ReadsTypeArguments); null for a declared relation, its own or a
    // container's, and for a conformance's condition.
    private OriginDeclaration? FormationOf(in ClauseCursor cursor)
        => cursor.Declaration is { } declaration && this.originDeclarations.TryGetValue(declaration, out var stated) && cursor.Next > stated.Relations.Length ? stated : null;

    // ComparedRegionLimit's one question of a direction, its ends read (ComparedEnd): whether its shorter end is a region that the comparison
    // cannot decide. Where a later use of the compared Type decides, a `let` region read as the region is one (ReadsLetValue, O-400 (b)). In a
    // Constraint's proof (CallableInstance.Proof) it is one that the relation judge, reading both ends as the body reads them, leaves to the
    // body: neither Refuted nor, between fixed Origins, unproven by the premises. So a `let` region is read as the Origin its declaration fixes
    // (SPEC 15.6.1: "is no such region, but is read as that Origin"), and a region of a body around this one is
    // fixed (15.6.5). Two qualifiers: one whose own body is still bound stays open, since 15.6.5 makes it "a fixed Origin equal to its
    // candidate" and that candidate has no answer yet (OuterUnanswered); and a longer end
    // that no relation of the body names, operand by operand (OneIn), is decided, since 15.6.1 says of the required signature's per-call
    // Origin: "it follows from premises alone". Nor does the comparison decide a direction that fails only at an Origin that stands for one not
    // inferred: at the shorter end the literal's own result Origin (FixedByResult), which is only too long, and at the longer end a conformance
    // clause's that the call took as a bound (BoundByQuantified), which is only too short. Every other direction is decided here: its failure
    // keeps its record.
    private bool ComparedAtRegion(BoundOrigin longer, BoundOrigin shorter, Koto use, in CallableInstance comparison, BorrowPattern condition)
    {
        var bound = this.LiftedShorter(shorter, use, comparison, condition);
        var valued = this.ReadsLetValue(bound ?? shorter, use);
        if (!comparison.Proof || !this.formingBody.IsBody)
        {
            return valued;
        }

        if (shorter.Kind != OriginKind.Static && HasTop(shorter))
        {
            return true;
        }

        var region = bound is not null && (valued || this.NamesCallRegion(bound, use) || HasLocalRegionIn(this.OriginAtUse(bound, use, new(condition)), this.formingBody) || this.Anchored(bound));
        var open = region && this.OuterUnanswered(this.OriginAtUse(bound!, use, new(condition)));
        var quantified = false;
        var conjuncts = longer.Kind == OriginKind.Intersection ? longer.Operands.Count : 1;
        for (var i = 0; i < conjuncts; i++)
        {
            var operand = conjuncts == 1 ? longer : longer.Operands[i];
            if (this.ProvesOriginOutlives(operand, shorter, use, this.formingBody, comparison, new(condition)))
            {
                continue;
            }

            if (this.BoundByQuantified(operand, this.formingBody))
            {
                quantified = true;
                continue;
            }

            if (!region)
            {
                return false;
            }

            var judgment = this.JudgeCompared(operand, bound!, use, comparison, condition);
            if (!this.OneIn(operand, this.formingBody) || judgment == OriginJudgment.Refuted || (judgment is OriginJudgment.Unknown or OriginJudgment.Undecided && !open))
            {
                return false;
            }
        }

        return region || quantified;
    }

    // SPEC 15.6.5: whether `origin` names a region of a body around the one being bound whose candidate that body's later statements can still change.
    private bool OuterUnanswered(BoundOrigin origin)
    {
        for (var i = 0; i < AtomCount(origin); i++)
        {
            if (OuterRegion(AtomAt(origin, i), this.formingBody) && this.NoAnswerYet(AtomAt(origin, i)))
            {
                return true;
            }
        }

        return false;
    }

    // ComparedRegionLimit's one question to the relation judge (OJ4), of a whole direction or of a conjunct: what the body that forms the
    // comparison answers for it from the literal's own side alone (LiteralAlone).
    private OriginJudgment JudgeCompared(BoundOrigin longer, BoundOrigin shorter, Koto use, in CallableInstance comparison, BorrowPattern condition)
        => this.JudgeOriginRelation(longer, shorter, use, this.formingBody, condition, comparison.LiteralAlone);

    // An end of a Callable comparison's condition, as its row names it: resolved at the use with a region that its declaration
    // published as an inclusion kept as the slot (OriginAtUse with the comparison, O-363 (a)); the implementation's per-call inputs are its
    // image's already. A region that a call of the body fixed is kept too, though it equals its value: it is a local region of that body (SPEC 15.6.1), and
    // an Origin of its own for Loans, however it is read (15.6). The one reading of LeavesBodyRows and ComparedRegionLimit.
    private BoundOrigin ComparedEnd(BoundOrigin end, Koto use, in CallableInstance comparison, BorrowPattern least)
        => this.DeclaredAtUse(end, use) is var stated && this.NamesCallRegion(stated, use) ? this.ResolveReceiver(stated) : this.OriginAtUse(end, use, comparison, new(least));

    // Whether `end` is, or has as a meet's operand, a region that a call of the use's body fixed (OwnCallRegion).
    private bool NamesCallRegion(BoundOrigin end, Koto use)
    {
        for (var i = 0; i < AtomCount(end); i++)
        {
            if (this.OwnCallRegion(AtomAt(end, i), BodyOwner(use)))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.6.1: the judge reads premises alone, so a relation between two fixed Origins it does not prove is Unknown, a region at a fixed
    // end included, whose value is no premise: no reader takes it as holding; one the case bound leaves undecided is Undecided. A caller that
    // leaves a row asks ConstrainsRegions first.
    private OriginJudgment JudgeOriginAtoms(BoundOrigin longer, BoundOrigin shorter, Koto use, ExecutableBody body, BorrowPattern condition, in CallableInstance comparison)
    {
        if (RegionIn(shorter, body))
        {
            return OriginJudgment.Proven;
        }

        var answer = this.AnswerRequired(longer, shorter, use, body, comparison, condition);
        if (answer == OriginEntailment.Proven)
        {
            return OriginJudgment.Proven;
        }

        longer = this.OriginAtUse(longer, use, new(condition));
        shorter = this.OriginAtUse(shorter, use, new(condition));
        if (RefutesOriginRelation(longer, shorter, body))
        {
            return OriginJudgment.Refuted;
        }

        return longer.Kind == OriginKind.Unbound || shorter.Kind == OriginKind.Unbound ? OriginJudgment.Unrepresentable
            : FixedIn(longer, body) && FixedIn(shorter, body) ? (answer == OriginEntailment.Undecided ? OriginJudgment.Undecided : OriginJudgment.Unknown)
            : OriginJudgment.Proven;
    }

    // The declaration of the Origins a local's initializer infers, created with the first Origin its initializer omits or bounds. Its owner is
    // a local: the position rule gives no other initializer an inferred Origin (TypeContext; a Property's are at its storage position), and
    // only a local's declaration fixes such Origins as its regions (FixDeclaredRegions).
    private OriginDeclaration InitializerDeclaration(VariableKoto local)
    {
        if (local is not FieldKoto)
        {
            throw new InvalidOperationException($"`{local}`'s initializer infers an Origin, but it is no local (InternalInvariant; SPEC 15.4.2, 15.4.4).");
        }

        if (!this.initializerOrigins.TryGetValue(local, out var declaration))
        {
            this.initializerOrigins.Add(local, declaration = new(local));
            this.originStateVersion++;
        }

        return declaration;
    }

    // The local whose initializer still infers `atom` at `use`, by lookup alone: a local's omitted Origins remain open while its initializer
    // acquires values, whether written in its annotation or in a construction qualifier, and published contracts and later uses of the local
    // never open inference again. A local whose declaration does not exist yet is open, since its declaration would start unresolved.
    private VariableKoto? OpenInitializer(BoundOrigin atom, Koto use)
    {
        // A body's stable storage slot is already owned by its declaration. In particular, an enclosing closure initializer
        // must not solve that slot as one of its own omitted Origins.
        if (IsLocalRegion(atom))
        {
            return null;
        }

        for (var node = atom.Binder; node is not null; node = node.Parent)
        {
            if (node is VariableKoto { InitializerKoto: { } initializer } variable && IsWithin(use, initializer) &&
                (IsWithin(atom.Binder!, initializer) || (variable.TypeKoto is { } annotation && IsWithin(atom.Binder!, annotation))))
            {
                return this.initializerOrigins.TryGetValue(variable, out var declaration) && declaration.Resolves ? null : variable;
            }
        }

        return null;
    }

    // The one resolution of an Origin at its use (2a0-D D4), which every judgment, record, the old reporter and the C1-F4 view read: the
    // atom that supplies it there (SuppliedAtUse; a deferred result slot's atom Final proved first read as its completion, R7-O2 O2-F),
    // then the receiver resolution (ResolveReceiver): DECISIONS R4-M133's composition.
    private BoundOrigin OriginAtUse(BoundOrigin origin, Koto use, RegionCases cases) => this.ResolveReceiver(this.SuppliedAtUse(origin, use, cases));

    // SPEC 15.3.7, 15.4.4 under the owner's O-363 (a): an end of a relation of the Callable comparison `comparison` (InComparison) at its
    // use, in its walk and in its conditions alike. A comparison is a later use that constrains a `let` local's slot, so a region of the
    // use's own body that may lie inside its value, one published as an inclusion, stays the region, an inference variable, never its
    // value: RegionValueAtUse's one exception. A region equal to its value is read as it (EqualValue). Outside a comparison it is
    // OriginAtUse, and so in the fit of a Closure's own result (FitResultSources names its body in completedBody; the close of a body's regions,
    // which names it too, reads no comparison): that fit constrains no region of the body and no use of the body follows it, so the region is
    // the Origin that its declaration fixed, as at every other position of the result (SPEC 15.8.2, 15.6.5). PLAN G1100 keeps the exception
    // everywhere else.
    private BoundOrigin OriginAtUse(BoundOrigin origin, Koto use, in CallableInstance comparison, RegionCases cases)
        => InComparison(comparison) && !(this.formingBody.IsBody && this.formingBody == this.completedBody) ? this.ComparedAtUse(origin, use, cases) : this.OriginAtUse(origin, use, cases);

    // That reading by itself: what the paths of a conformance state is compared so too (Common), since a use may have chosen any of them.
    private BoundOrigin ComparedAtUse(BoundOrigin origin, Koto use, RegionCases cases) => this.ResolveReceiver(this.EqualValue(this.DeclaredAtUse(origin, use), use, cases));

    // An end of a body row at its use, as the row's producer read it (the owner's O-385 (a): one reading per stored Origin): a Callable
    // comparison's row (Compared) as the comparison does, the slot unless it equals its value (EqualValue), every other row as its value
    // in its Cases (SuppliedAtUse). The one reading of a row's ends and the one reader of Compared: every reader of a row (the C1-F4
    // view, the local-region graph, the pending list) reads its ends so, and what it stores from them it keeps as read.
    private BoundOrigin SuppliedAtUse(BoundOrigin origin, in BindingObligation obligation)
        => obligation.Compared ? this.EqualValue(this.DeclaredAtUse(origin, obligation.Use), obligation.Use, new(obligation.Cases.Fixed))
            : this.SuppliedAtUse(origin, obligation.Use, new(obligation.Cases.Fixed));

    // A row's end as its producer read it (SuppliedAtUse with the row), its receivers resolved: OriginAtUse's composition for a row.
    private BoundOrigin OriginAtUse(BoundOrigin origin, in BindingObligation obligation)
        => this.ResolveReceiver(this.SuppliedAtUse(origin, obligation));

    // An Origin at its use as written: OriginAtUse with a region kept as the slot, not its value (RegionValueAtUse), but where its
    // initializer's own Origin names it (InitializerValue). A written Origin binds so (BindOrigin); Binding.LocalRegions.cs's contract.
    private BoundOrigin SlotAtUse(BoundOrigin origin, Koto use) => this.ResolveReceiver(this.DeclaredAtUse(origin, use));

    // SPEC 15.3.6 ("equal and solved as one"; the owner's O-725 (a); PLAN G2255): `origin`, resolved at its use, with each region of the
    // use's body whose value is an equality (LocalRegion.Equality), itself or a meet's operand, read as that value in `cases`, completed:
    // the two are one variable, so a relation on the region, at either end, is one on the value, and one written on the region's row alone
    // would reach nobody (every walk reads the value in its place). A region published as an inclusion stays, as it may lie inside its value
    // (O-363 (a)), and so does any other Origin. The one decision for what a Callable comparison reads: its ends (OriginAtUse), its rows'
    // (SuppliedAtUse with the row) and its premises' (PremiseNode).
    private BoundOrigin EqualValue(BoundOrigin origin, Koto use, RegionCases cases)
    {
        if (this.regionValues != 0 && origin.Projection is { } projection)
        {
            // The owner's O-363 (a): an atom is read through its projection where an equality fixed each region of the body it names. Never split
            // into its parts here (AtomsAtUse): a premise and a row's first reading at the function around it pass through this.
            foreach (var node in this.SummaryOf(projection).Nodes)
            {
                if (this.ValueRow(node, BodyOwner(use)) is { EqualsValue: false })
                {
                    return origin;
                }
            }

            return this.ProjectionAtom(this.RegionValuesAt(projection, use));
        }

        if (this.regionValues == 0 || origin.Kind is not (OriginKind.Inference or OriginKind.Intersection))
        {
            return origin;
        }

        if (origin.Kind == OriginKind.Inference)
        {
            return this.ValueRow(origin, BodyOwner(use)) is { EqualsValue: true } ? this.CompletedOrigin(this.RegionValueAtUse(origin, use, cases)) : origin;
        }

        var image = new EqualValueImage(this, use, cases);
        return this.MeetImage(origin, ref image, out _);
    }

    private readonly struct EqualValueImage(Binding binding, Koto use, RegionCases cases) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.EqualValue(atom, use, cases);
    }

    private readonly struct ResolvedReceiverImage(Binding binding) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.ResolveReceiver(atom);
    }

    // The Origin declarations and local initializers that enclose the use applied, innermost first, then, of an Origin that an initializer omitted and the use names from outside it, by a
    // kept function's own contract or a call's solution, what the local's declaration made of it (InitializerValue; PLAN G4210).
    private BoundOrigin DeclaredAtUse(BoundOrigin origin, Koto use)
    {
        origin = this.CompletedOrigin(origin);
        for (var node = use; node is not null; node = node.Parent)
        {
            if (this.originDeclarations.TryGetValue(node, out var declaration) && declaration.Resolves)
            {
                origin = this.ResolveOrigin(origin, declaration);
            }

            if (this.initializerOrigins.TryGetValue(node, out var inferred) && inferred.Resolves)
            {
                origin = this.ResolveOrigin(origin, inferred);
            }
        }

        return this.InitializerValue(origin, use);
    }

    // SPEC 15.2.2, 15.2.3 (PLAN G2080): a meet read at `use` is normalized under the premises of the declaration being checked: an
    // operand they prove equal to `static` (`t outlives static`; their published fact, PremisesProveStatic) outlives every other
    // operand, so it leaves while another remains, as a written `static` leaves in Meet, which forms one Origin for every declaration and
    // reads no premise. So `x outlives (u and t)` records x as u's source, which every reader of u then reads. `origin` is a meet
    // (SuppliedAtUse's one call).
    private BoundOrigin PremiseMeet(BoundOrigin origin, Koto use)
    {
        var image = new PremiseImage(this, use);
        return this.MeetImage(origin, ref image, out _) is { Kind: not OriginKind.Static } kept ? kept : origin;
    }

    // PremiseMeet's image of an operand: `static` where it leaves (Meet drops it), else itself.
    private readonly struct PremiseImage(Binding binding, Koto use) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom)
            => atom.Kind is OriginKind.Parameter or OriginKind.Input && binding.PremisesProveStatic(atom, use) ? BoundOrigin.Static : atom;
    }

    // SPEC 15.8.2, 15.6.5 (DECISIONS R4-M126 P5, R4-M133; PLAN G922 envr R1.4, ruling G922-43): the receiver resolution, the step after
    // SuppliedAtUse that alone turns an environment Borrow's atom into ρ, one row read per atom from its Binder and that Closure's Classify
    // result. In a classified Closure's body an environment binding is a Field of the call receiver's referent, so its atom, its own or a
    // Borrow's of it, reads as the receiver Origin ρ under a borrowed receiver, and ρ, no borrow under `owner/Self`, as static (the binding
    // is then the call's own storage); an unclassified Closure's atom stays pending (PendingAtom), any other atom as it is, and a meet is
    // read operand by operand. A judging reader reads it over CompletedOrigin (OriginAtUse, the region graph's bounds as stored,
    // RegionValue, a Closure's published result); a record's Supplier and the displays read the end before it.
    private BoundOrigin ResolveReceiver(BoundOrigin origin)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            var image = new ResolvedReceiverImage(this);
            return this.MeetImage(origin, ref image, out _);
        }

        if (!ReceiverAtom(origin) || origin.Binder is not FunctionKoto closure || HirTables.ClosureStorage(closure) is not { Classified: true } plan)
        {
            return origin;
        }

        var read = (RoleOf(origin), plan.Receiver == SemanticsKind.Owner) switch
        {
            (ProjectionRole.ClosureValue, true) => BoundOrigin.Static,
            (ProjectionRole.Environment, false) => this.OriginAtom(closure, OriginKind.Projection, ClosureValueSlot),
            _ => origin,
        };
        this.OriginProofMetrics?.ClosureRow(origin, read);
        return read;
    }

    // SPEC 15.3.6 (PLAN G74): a pure question: whether the premises visible at `use` entail `longer outlives shorter`
    // (EntailsOrigin). A request leaves inference, obligation and declaration state unchanged, which every request checks
    // (originStateVersion). `condition` is the Semantics case the relation is required in (SPEC 15.6.5). `body` is the body the request
    // is made in: an obligation's Body for the judge, a scope's body for Owned's static check, an oracle's own body, and the forming body
    // for every other request.
    private bool ProvesOriginOutlives(BoundOrigin longer, BoundOrigin shorter, Koto use, ExecutableBody body, RegionCases cases = default)
        => this.ProvesOriginOutlives(longer, shorter, use, body, default(CallableInstance), cases);

    // The request made in the Callable comparison `comparison`, which assumes its required signatures' own well-formedness too (the
    // owner's (a)); outside a comparison it is the default instance. `excluded` holds the premise rules the relation may not rest on
    // (EntailsOrigin; a definition's set-aside, WellFormedPremises.DefinitionProves).
    private bool ProvesOriginOutlives(
        BoundOrigin longer, BoundOrigin shorter, Koto use, ExecutableBody body, in CallableInstance comparison, RegionCases cases = default, OriginPremiseRules excluded = default)
        => this.AnswerOriginOutlives(longer, shorter, use, body, comparison, cases, excluded) == OriginEntailment.Proven;

    // SPEC 15.2.2: whether the meet `longer` outlives `shorter`, where each operand does, proven by the same request.
    private bool ProvesByOperands(
        BoundOrigin longer, BoundOrigin shorter, Koto use, ExecutableBody body, in CallableInstance comparison, RegionCases cases, OriginPremiseRules excluded)
    {
        for (var i = 0; i < longer.Operands.Count; i++)
        {
            if (!this.ProvesOriginOutlives(longer.Operands[i], shorter, use, body, comparison, cases, excluded))
            {
                return false;
            }
        }

        return longer.Operands.Count != 0;
    }

    // The question's answer, for the readers that record a failure, which a limit is not (JudgeOriginAtoms and
    // AnswerFormation); every other reader needs the proof alone.
    private OriginEntailment AnswerOriginOutlives(
        BoundOrigin longer, BoundOrigin shorter, Koto use, ExecutableBody body, in CallableInstance comparison, RegionCases cases, OriginPremiseRules excluded)
    {
        var version = this.originStateVersion;
        longer = this.OriginAtUse(longer, use, comparison, cases);
        shorter = this.OriginAtUse(shorter, use, comparison, cases);
        this.OriginProofMetrics?.Enter(this.originPremiseDepth);
        var answer = this.EntailsOrigin(longer, shorter, use, body, comparison, cases, excluded);

        // A projection's atom at the longer end needs no step of its own: its parts are edges of the graph (AddProjectionPremises).
        if (answer != OriginEntailment.Proven && longer.Kind == OriginKind.Intersection && this.ProvesByOperands(longer, shorter, use, body, comparison, cases, excluded))
        {
            answer = OriginEntailment.Proven;
        }

        if (version != this.originStateVersion)
        {
            throw new InvalidOperationException($"The Origin proof of `{longer} outlives {shorter}` changed inference or obligation state (PLAN G74).");
        }

        return answer;
    }

    // SPEC 15.6.5, 5.2.2: whether `longer outlives shorter`, a relation that `body` requires and leaves as its row, holds at the use: the
    // premises prove it, or each end left begins no chain. A raw Borrow's region in the body that formed it is such an end
    // (AnchorsTopIn): the requirement asks nothing of it. It proves nothing else: what A5 finds on the chains through the region decides.
    // A request that leaves no row asks the proof (ProvesOriginOutlives), where the region is as any inferred region, one that a use may narrow.
    private OriginEntailment AnswerRequired(BoundOrigin longer, BoundOrigin shorter, Koto use, ExecutableBody body, in CallableInstance comparison, BorrowPattern condition)
    {
        var answer = this.AnswerOriginOutlives(longer, shorter, use, body, comparison, new(condition), default);
        longer = answer == OriginEntailment.Proven ? longer : this.OriginAtUse(longer, use, comparison, new(condition));
        if (answer == OriginEntailment.Proven || !HasAnchor(longer))
        {
            return answer;
        }

        if (longer.Kind != OriginKind.Intersection)
        {
            return AnchorsTopIn(longer, body) ? OriginEntailment.Proven : answer;
        }

        var least = OriginEntailment.Proven;
        for (var i = 0; i < longer.Operands.Count && least != OriginEntailment.Unproven; i++)
        {
            least = Least(least, this.AnswerRequired(longer.Operands[i], shorter, use, body, comparison, condition));
        }

        return least;
    }

    // SPEC 15.4.4 (PLAN G74 U1): the constraint a fit collects. A fit that requires a value to outlive an Origin omitted in a local's
    // annotation or initializer, while that initializer is still bound, bounds the Origin with the value, and the relation is proven
    // again once the Origin is resolved; any other requirement is the pure proof.
    private ConjunctFit FitOriginOutlives(BoundOrigin longer, BoundOrigin shorter, Koto use, in CallableInstance comparison, BorrowPattern condition = default)
    {
        if (this.BoundedInitializer(longer, shorter, use) is { } local)
        {
            this.BoundInitializerOrigin(local, shorter, longer, use, condition, comparison.IsNeed);
            return ConjunctFit.Initializer;
        }

        return this.AnswerRequired(longer, shorter, use, this.formingBody, comparison, condition) == OriginEntailment.Proven ? ConjunctFit.Proven : ConjunctFit.None;
    }

    // SPEC 15.4.4, 10.1: the answer of FitOriginOutlives without its side effects, for applicability. The requirement that a value
    // outlive an Origin omitted in an open initializer is satisfiable (the asymmetry of plan T4 is kept), and only while a selected
    // call's fits are collected (collectingFits) is the value recorded as the Origin's bound; any other requirement is the pure proof.
    private ConjunctFit FitsOriginOutlives(BoundOrigin longer, BoundOrigin shorter, Koto use, in CallableInstance comparison, BorrowPattern condition = default)
    {
        if (this.BoundedInitializer(longer, shorter, use) is { } local)
        {
            if (this.collectingFits)
            {
                this.BoundInitializerOrigin(local, shorter, longer, use, condition, comparison.IsNeed);
            }

            return ConjunctFit.Initializer;
        }

        return this.AnswerRequired(longer, shorter, use, this.formingBody, comparison, condition) == OriginEntailment.Proven ? ConjunctFit.Proven : ConjunctFit.None;
    }

    // SPEC 15.4.4, 15.3.4, 15.3.7 (PLAN G2269): the local whose open initializer omits `shorter`, where a fit bounds that Origin with
    // `longer`; null where the fit is the pure proof. A bound is one Origin of the body making the fit (OneIn, a meet by its
    // operands), never a Function Type's per-call Origin: no Origin outside that signature is outlived by every call's. A body inside the
    // initializer bounds the Origin with what it publishes, once it is complete (FormBodyRows). An open region holds no Loans, so a value fitted into
    // it would lose its Loans: such a fit bounds none.
    private VariableKoto? BoundedInitializer(BoundOrigin longer, BoundOrigin shorter, Koto use)
        => shorter is { Kind: OriginKind.Inference, Open: false } && !HeldAlone(longer, shorter) && this.OneIn(longer, this.formingBody) ? this.OpenInitializer(shorter, use) : null;

    // SPEC 10.1: the Origin part of a fit (RelationWalk). During candidate evaluation and while a selected call's fits are collected
    // it is the pure answer; any other fit records its bounds at once (FitOriginOutlives). `comparison` is the Callable comparison the
    // fit is part of, whose premises its proof assumes; a comparison reaches it through its own leaf (ContractRelations' ComparedFit) for
    // every end that leaf does not read itself. Its ends arrive as written: they are resolved here, once (OriginAtUse, as the comparison
    // reads them), and the comparison's one decision for a region conjunct reads them as written (LeavesBodyRows).
    // SPEC 23.1.2 (DECISIONS Q13 rule W; PLAN G739): a conjunct one of whose ends rests on a failed part holds and gives no evidence
    // (HoldsResting, after the ordinary answer). A recording fit that held so publishes it (fitLeavesRows): its entry leaves the fit's
    // positions as rows of its body (CheckTypeUse), which A5 judges with the atom Dependent (a chain through it between its ends;
    // DECISIONS R4-M118), or the declaration judge rests (JudgeDeclarationRows). The walks entered through IsSubtypeAt (a callable
    // contract) and CallableSignatureFits set it too and form no row: no entry reads it there, and the next fit's entry clears it.
    private bool FitOrigin(BoundOrigin writtenLonger, BoundOrigin writtenShorter, Koto use, in CallableInstance comparison, BorrowPattern condition = default)
    {
        var longer = this.OriginAtUse(writtenLonger, use, comparison, new(condition));
        var shorter = this.OriginAtUse(writtenShorter, use, comparison, new(condition));
        var fit = this.FitConjunct(longer, shorter, use, comparison, condition);
        if (fit == ConjunctFit.None && this.HoldsResting(longer, shorter, condition, new FitLeaf(this, use, comparison)))
        {
            this.fitLeavesRows |= this.RecordsFacts;
            return true;
        }

        // SPEC 15.6.1 (DECISIONS R7-M516, PLAN G2819): a comparison's conjunct over a body region is that body's relation whether or not
        // the premises at the use prove it, unless the requirement's own premises do: LeavesBodyRows decides it for every conjunct, and
        // the premises decide only one that leaves no row. An open initializer's bound keeps its place (BoundedInitializer; PLAN G74 U1,
        // G2269): that bound is the fit's one row.
        if (fit != ConjunctFit.Initializer && this.LeavesBodyRows(writtenLonger, writtenShorter, use, comparison, condition))
        {
            return true;
        }

        // SPEC 15.3.6, 8.15.2 (OpenUnsolvedOrigins' contract; FormBodyRelation's rule (3); PLAN G1544 2a): a recording fit's body chain
        // bounds the region graph whether or not the premises prove it, since a variable's candidate is formed from its bounds as
        // recorded. The bound takes the row's writer with no obligation, as an equality of a local's open slots does (FixDeclaredRegions). Where the fit
        // forms a row (a local region takes part, FitsValueAt's RegionalAt; PLAN G1526 P2a), the row writes the same entry and this
        // write is MergeEntry's no-op. A comparison's conjuncts are its query's reader's (SPEC 15.6.1: a selection forms none;
        // LeavesBodyRows above, DECISIONS R4-M222, R7-M516): one LeavesBodyRows declined (exempt, no body relation, refused by O-400 (b)'s
        // gate, or a query with no sink) is never recorded here. The bound exists in the Semantics cases its fit requires (`condition`,
        // SPEC 15.6.5), as a row's does: RecordLocalRegionBound tests it in the body (InBody). The candidate's CaseValue and CaseStrongest test
        // it (BorrowPattern.PresentIn), LocalRegionSources carries it as a source's minimal Condition, and the body oracle judges it under
        // `k | C` (R7-M186). The fit leaves the row too (fitLeavesRows) where an end is an inner node of the body's chains, one not fixed in
        // the body: the premises prove a raw anchor above every Origin, not the Origins that the body's own relations put above the
        // anchor, which only A5's chains read (SPEC 15.6.5; PLAN G1997).
        if (fit != ConjunctFit.None && this.RecordsFacts && !InComparison(comparison))
        {
            var (from, to) = (this.RegionValueAtUse(writtenLonger, use, new(condition)), this.RegionValueAtUse(writtenShorter, use, new(condition)));
            if (ConstrainsRegions(from, to, this.formingBody))
            {
                this.RecordLocalRegionBound(this.Stamped(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, writtenLonger, writtenShorter) { Cases = new(condition) }));
                this.fitLeavesRows |= !FixedIn(from, this.formingBody) || !FixedIn(to, this.formingBody);
            }
        }

        return fit != ConjunctFit.None;
    }

    // SPEC 15.6.1 under the owner's O-261 Q2 (a) and O-655 (a) (DECISIONS <G492-a (iii)>, R7-M252, R7-M257, R7-M516): the one decision for
    // every condition of a comparison, proven at the use or not, asked first by the condition's owning check (the walk's leaf, the clause
    // check, the well-formedness visit; never the solve), whose premises decide only a condition that leaves no row. Split at its longer
    // end into one conjunct per operand of a meet (SPEC 15.3.6), a conjunct is that body's relation, a row A5 judges by SPEC 15.6.5,
    // unless the requirement's own premises prove it (CallableInstance.RequirementAlone; SPEC 15.6.1: "unless the requirement's own
    // premises prove it"; PLAN G2819, G2827): the premises of the place (the enclosing definitions' clauses and well-formedness) and the
    // body's relations (J1, the owner's O-264 Q5 (a); R5; the owed rows) may prove it but never exempt it. It is one when RegionChain
    // holds for it: a local region of the body or of an enclosing body at either end, or as an operand of a meet at the shorter end; a body inference
    // variable (solved, SPEC 15.3.7) or a local's region (a later use that constrains it, SPEC 15.4.4) among them. A shorter end a use
    // reads as its value (ReadsAsValue, itself or a meet's operand: any region published as an inclusion in the use's body, a `let` local's
    // region with a candidate among them, SPEC 15.3.6) is none of them, and a relation that requires an Origin to outlive a `let` local's
    // region with a candidate is no body relation (SPEC 15.6.1): a row over it would bound a region no later use reads (leakLet). The
    // longer end alone decides there, R4-M222's row under O-400 (b)'s gate as before, until the gate's fix (PLAN G1815); that row also
    // stands for such a region at the longer end against a fixed shorter end, which SPEC 15.6.1 leaves to premises alone (PLAN G1100,
    // G1815). The other regions published so (a `let` Pattern binding's or a `for` slot's layer, a Subject borrowed in place, a slot an
    // equality fixes to such a region) keep that path too: the located limit. A slot equal to its value arrives as it (EqualValue). A meet at the
    // shorter end arrives whole from every caller (FitOrigin hands it whole) and is never split
    // (15.3.6): A5's meet law judges its row. The row bounds the body's own region (15.3.6), and A5 reads an enclosing body's as SPEC
    // 15.6.5 does. A nested body's region is none (no relation of the body names it), and every other conjunct keeps the premises alone;
    // the condition fails with it. This member owns which ends leave a row (DECISIONS R4-M222, R7-M252, R7-M257, R7-M516).
    // The comparison forms no row: it publishes each to its query's row sink (CallableInstance.Rows), whose reader forms or drops them; a
    // query without one (a Constraint's proof, conformance, specialization, a contract match) reads the conjunct as not proven: premises
    // alone.
    // A row's every end is one A5 judges in the body (the Middle's option (b), board C-400), so an end, operand by operand, that the body's
    // view does not class (ClassedIn: another declaration's atom, ForeignDeclarationAtom, or another body's root, a nested body's region)
    // keeps the comparison's own record (SPEC 15.6.1, premises alone); another declaration's is one the comparison decides by SPEC: at the
    // shorter end a Function Item's universal or an anonymous function's per-call Origin, both of
    // which it solves (SPEC 15.3.7, DefinitionContractFits; board D-822), or an enclosing comparison's required per-call Origin, which is
    // rigid (a30: g's result compared under the outer required j0); at the longer end any of them, the receiver of a Closure's value, which
    // the view does class (OneIn: each call chooses it, SPEC 8.10), and this comparison's required per-call
    // Origins included, which no lift bounds from below (n8i, e1n; no valid program is known to reach that record, and one that did would
    // need the located Unsupported_Kd instead). A required per-call Origin of this comparison at the shorter end, a meet's operand there
    // included, is the L1 lift's (LiftedShorter). A condition naming a deferred result slot's atom not yet completed, at either end
    // (DeferredIn, R7-O2 O2-F), is one row before that guard: its premises cannot decide it before Final (SPEC 15.4.4), so A5 judges it
    // with the atom completed or reads a refuted atom's Dependent end, never a record judged without the fact; a row with another
    // declaration's end as written is that signature's declaration row (Stamped). A deferred slot's provisional Origin is its meet with its
    // pending atom, so a call images the meet's operands and the completion names no other declaration's atom (one that did is BU-102's
    // broken contract). The ends arrive as written; the comparison reads them here (ComparedEnd), as ComparedRegionLimit classes a failure.
    private bool LeavesBodyRows(BoundOrigin longer, BoundOrigin shorter, Koto use, in CallableInstance comparison, BorrowPattern condition)
    {
        if (comparison.Rows is not { } rows || comparison.MeetOperand)
        {
            return false;
        }

        longer = this.ComparedEnd(longer, use, comparison, condition);
        shorter = this.ComparedEnd(shorter, use, comparison, condition);
        if (this.formingBody.IsBody && (this.DeferredIn(longer) is not null || this.DeferredIn(shorter) is not null))
        {
            rows.Add(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, longer, shorter, Clause: comparison.Clause, WellFormed: comparison.WellFormed) { Cases = new(condition), Compared = true });
            return true;
        }

        var (valued, requirement) = (this.ReadsAsValue(shorter, use, condition), comparison.RequirementAlone);
        if (!Chained(longer) || this.LiftedShorter(shorter, use, comparison, condition) is not { } bound)
        {
            return false;
        }

        // A condition that fails at one operand leaves none of its rows: they are taken back.
        var (start, conjuncts) = (rows.Count, longer.Kind == OriginKind.Intersection ? longer.Operands.Count : 1);
        for (var i = 0; i < conjuncts; i++)
        {
            var operand = conjuncts == 1 ? longer : longer.Operands[i];
            var row = Row(operand);

            // O-400 (b): a row over a region of the use's body with a value only where its ends' values prove it too, as every use of
            // the compared Type reads them; otherwise the condition fails (ComparedRegionLimit classes it). Where the shorter end is a
            // `let` region read as its value (ReadsLetValue), which the comparison reads as the region (O-363 (a)), only fixed values
            // prove it: values that take part in region inference (ConstrainsRegions) need bounds and classes the comparison does not
            // have yet (a later use, the Closure's classification), so the judge's Proven there fails the condition too (the owner's
            // O-661 (C); PLAN G1815) until PLAN G1100 removes the gate. A row over regions with no value at the use (`var` regions,
            // an enclosing body's regions) alone needs no gate.
            if (row ? !this.ValuesProve(operand, bound, use, condition, comparison) : !this.ProvesOriginOutlives(operand, shorter, use, this.formingBody, comparison, new(condition)))
            {
                rows.RemoveRange(start, rows.Count - start);
                return false;
            }

            if (row)
            {
                rows.Add(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, operand, bound, Clause: comparison.Clause, WellFormed: comparison.WellFormed) { Cases = new(condition), Compared = true });
            }
        }

        return true;

        // A conjunct the body judges: its ends chain (RegionChain; the longer end alone where the shorter end reads as its value), or the shorter end is
        // not fixed in the body, as a Borrow's own Origin (a finite longer end over a fixed one is Refuted, SPEC 15.6.5: the comparison's own record), a
        // longer end that is one Origin there (OneIn; the shorter end's class is the guard's, above), and the requirement's own premises do not prove it.
        bool Chained(BoundOrigin end) => RegionChain(end, valued ? end : shorter, this.formingBody) || this.Anchored(end) || (!valued && this.formingBody.IsBody && !FixedIn(shorter, this.formingBody));
        bool Row(BoundOrigin operand) => Chained(operand) && this.OneIn(operand, this.formingBody) && !this.ProvesOriginOutlives(operand, shorter, use, this.formingBody, requirement, new(condition));
    }

    // SPEC 15.6.5: a raw Borrow's Origin is an inferred region of the body that formed it, so it chains as a local region does (PLAN G2005), and what a comparison
    // cannot decide of a region it cannot decide of one (ComparedAtRegion).
    private bool Anchored(BoundOrigin end) => this.formingBody.IsBody && HasAnchor(end) && !FixedIn(end, this.formingBody);

    // O-400 (b)'s gate on a comparison's row `operand outlives bound` (LeavesBodyRows, above): false where an end reads as a value of the
    // use's body and the values do not prove the row (or, at a `let` value read as its region, take part in region inference).
    private bool ValuesProve(BoundOrigin operand, BoundOrigin bound, Koto use, BorrowPattern condition, in CallableInstance comparison)
        => !((this.ReadsAsValue(operand, use, condition) || this.ReadsAsValue(bound, use, condition)) &&
            (this.JudgeOriginRelation(this.OriginAtUse(operand, use, new(condition)), this.OriginAtUse(bound, use, new(condition)), use, this.formingBody, condition, comparison.LiteralAlone) != OriginJudgment.Proven ||
            (this.ReadsLetValue(bound, use) && ConstrainsRegions(this.OriginAtUse(operand, use, new(condition)), this.OriginAtUse(bound, use, new(condition)), this.formingBody))));

    // O-799 (P), O-400 (b) (M's G2188 ruling 9.2): a comparison's row over a `Pending` region, left at the comparison as the region had no
    // value (ReadsAsValue), is gated at its close, once the value is published, by the same rule (ValuesProve; its comparison asked with no
    // required sides, as the row keeps none). Where the values do not prove it, the comparison's condition fails there, classed once by
    // ComparedRegionLimit's class (RegionLimit) over the row's ends, which the comparison read and lifted, an equality where the condition's
    // other direction is a row too (obligationSet): a limit is recorded at the use as the comparison records one (RecordComparisonFacts), and
    // the condition's rows record no bound. Another failure keeps its rows, which the view judges at their place (A5's
    // UnprovenOriginRelation_Kd: the comparison's own kind, which needs its Types, is not formed again).
    private bool ComparedRowHolds(in BindingObligation row)
    {
        var (longer, shorter) = (row.Longer!, row.Shorter!);
        var equality = row.Compared && this.obligationSet.Contains(new(row with { Longer = shorter, Shorter = longer }));
        if (!row.Compared || (this.ValuesProve(longer, shorter, row.Use, row.Cases.Fixed, default) && (!equality || this.ValuesProve(shorter, longer, row.Use, row.Cases.Fixed, default))) ||
            !this.RegionLimit(longer, shorter, equality, row.Use, default, row.Cases.Fixed))
        {
            return true;
        }

        this.Record(row.Use, BindingRequirement.Unsupported, []);
        return false;
    }

    // The shorter end as a row names it (the L1 lift): a required per-call Origin j of `comparison`, the end or a meet's operand, is rigid:
    // the comparison holds for every j its premises allow (SPEC 15.3.7), so `R outlives j` holds exactly when R outlives the meet of the
    // body's Origins those premises put above j, `static` when they put none (j may be any Origin then), and the row names that bound
    // (RequiredSlotBound). Any other operand stays when the body's view classes it (ClassedIn); null when one is neither, which keeps the
    // comparison's record. A meet is lifted operand by operand and never split (SPEC 15.3.6): for every j at once, `R outlives (j and k)`
    // holds exactly when R outlives the meet with j at its bound.
    private BoundOrigin? LiftedShorter(BoundOrigin shorter, Koto use, in CallableInstance comparison, BorrowPattern condition)
    {
        if (shorter.Kind != OriginKind.Intersection)
        {
            return this.IsRequiredSlot(shorter, comparison) ? this.RequiredSlotBound(shorter, use, comparison, condition) : this.ClassedIn(shorter, this.formingBody) ? shorter : null;
        }

        var image = new LiftedImage(this, use, comparison, condition);
        var lifted = this.MeetImage(shorter, ref image, out var none);
        return none ? null : lifted;
    }

    // Whether `origin` is a per-call Origin of the comparison's required signature, which its inputs name; an enclosing comparison's is not this one's.
    private bool IsRequiredSlot(BoundOrigin origin, in CallableInstance comparison)
        => origin.Kind == OriginKind.Input && comparison.Expected is { } required && ReferenceEquals(origin.Binder, comparison.ExpectedBinder) &&
            Array.IndexOf(this.SummaryOf(required.Components[0]).Nodes, origin) >= 0;

    private readonly struct LiftedImage(Binding binding, Koto use, in CallableInstance comparison, BorrowPattern condition) : IOriginImage
    {
        private readonly CallableInstance comparison = comparison;

        public BoundOrigin? Of(BoundOrigin atom) => binding.LiftedShorter(atom, use, this.comparison, condition);
    }

    // The L1 lift's bound: the meet of the Origins of the body that the comparison's premises entail to outlive the required per-call
    // Origin `slot` (the closure from it; a per-call Origin of a Function Type, a top-like node, a projection's atom (OwnedOrigin), which no
    // row names, or an unnamed node is no bound), `static`
    // when none; `slot` itself where the premises cannot be read (MaxOriginPremiseDepth); a row naming it is that signature's declaration
    // row (Stamped), judged by the declaration judge.
    private BoundOrigin RequiredSlotBound(BoundOrigin slot, Koto use, in CallableInstance comparison, BorrowPattern condition)
    {
        if (this.BeginRequest(use, this.formingBody, comparison, slot, null) is not { } environment)
        {
            return slot;
        }

        BoundOrigin bound = BoundOrigin.Static;
        try
        {
            var closure = environment.Closure;
            var target = closure.Node(slot, out _);
            _ = closure.Close(target, -1, new(condition), OriginPremiseRules.Of(OriginPremiseRule.Anchor));
            var first = true;
            for (var node = 0; node < closure.NodeCount; node++)
            {
                if (node != target && closure.Reached(node) && closure.Origin(node) is { Kind: not (OriginKind.Static or OriginKind.Anchor or OriginKind.Intersection), Projection: null } origin &&
                    origin.Binder is not FunctionTypeKoto)
                {
                    bound = first ? origin : this.Meet(bound, origin);
                    first = false;
                }
            }
        }
        finally
        {
            this.EndRequest(environment);
        }

        return bound;
    }

    // A fit at a value that read its comparisons with the row sink from `start` (comparisonRows): outside a trial or a collected fit, the
    // region conjuncts of its comparisons that held are the body's rows (AddObligation, the one writer), also when another part of the
    // fit failed (SPEC 23.1.2: each an independent requirement; a failed comparison kept none, RelationWalk); the segment is then dropped. What the
    // comparison published as a supply alone (SupplyOnly) asks nothing: the conversion supplies it (RecordContractSupply).
    private void FormComparisonRows(int start)
    {
        for (var i = start; this.RecordsFacts && i < this.comparisonRows.Count; i++)
        {
            if (this.comparisonRows[i].SupplyOnly)
            {
                this.RecordContractSupply(this.Stamped(this.comparisonRows[i]));
            }
            else
            {
                this.AddObligation(this.comparisonRows[i]);
            }
        }

        this.DropComparisonRows(start);
    }

    // SPEC 15.6.1: a selection, or a re-reading of comparisons that a fit at the value judged and formed, takes the region conjuncts from
    // `start` and forms none.
    private void DropComparisonRows(int start) => this.comparisonRows.RemoveRange(start, this.comparisonRows.Count - start);

    // The ordinary answer of one conjunct, its ends resolved at the use: pure in a candidate trial or a collected fit, recording otherwise;
    // it says how the conjunct held, so no reader asks BoundedInitializer again.
    private ConjunctFit FitConjunct(BoundOrigin longer, BoundOrigin shorter, Koto use, in CallableInstance comparison, BorrowPattern condition)
        => this.RecordsFacts ? this.FitOriginOutlives(longer, shorter, use, comparison, condition) :
            this.FitsOriginOutlives(longer, shorter, use, comparison, condition);

    // Records `bound` for the Origin `variable` that `local`'s initializer infers, on its record (RecordInitializerBound). The obligation is
    // the fit's one row and keeps the bound whole. What a body inside the initializer publishes of it is known only once that body is bound
    // and its receiver classified, so that body's completion forms it then, as a row of the body around (FormBodyRows).
    private void BoundInitializerOrigin(VariableKoto local, BoundOrigin variable, BoundOrigin bound, Koto use, BorrowPattern condition, bool own)
    {
        this.InitializerDeclaration(local);
        if (this.formingBody == variable.Body)
        {
            this.RecordInitializerBound(variable, bound, use, condition, own);
        }

        this.AddObligation(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, bound, variable) { Cases = new(condition), Own = own });
    }

    // SPEC 15.3.2, 15.3.3, 6.1.3, 6.1.4 (DECISIONS R7-M320, PLAN G2014): the one enumeration of the clauses that a use of `type` owes and
    // that a well-formed `type` gives: the declared relations of its declaration and of each container enclosing it, innermost first,
    // substituted with the Type's Origin arguments, which hold the slots it inherits. A container's clause is an input condition that
    // the members of its nested Types assume (AddDeclarationPremises), so each use of a nested Type supplies it, as it does the
    // containers' Constraints (EndTypeFormation). The obligations and the premises read it here alike: a premise read without its
    // obligation is a leak. A Type without Origin arguments inherits no slot, and a symbol that is no container (an associated Type, a
    // function's Item) has no container's clause.
    // SPEC 15.3.2, 15.6.1, 8.5.4 (O-757 (A); DECISIONS R7-M422): after its own declaration's clauses, its formation (PublishFormations),
    // each read at the occurrence (RelationAt), its pair slots after the row (cursor.Slot). A container's formation is no condition of a
    // nested Type's use. SPEC 15.6.1, 8.6.1 (O-820 (B'), O-826 (A); DECISIONS R7-M460; PLAN G2242): last, the Origin conditions of the
    // conformances that the Type's formation uses as evidence (cursor.Evidence), already at the occurrence: what a well-formed Type gives where
    // the reader assumes it (GivenEvidence), and what a use owes where the reader proves it (OwedEvidence). A reader that fixes a slot or decides
    // applicability has none (ClausesOf; O-831 (B)). The relation scope of `comparison`, or else the use's, gives the Semantics cases. A clause's
    // Condition is raw, as WellFormedLayer's: under All it is no premise in any case, and a reader that owes the clause takes RequiredCondition.
    private bool NextClause(BoundType type, ref ClauseCursor cursor, Koto use, in CallableInstance comparison, out OriginRelation clause)
    {
        while (this.NextRow(type, ref cursor, out var row))
        {
            var found = this.RelationAt(OccurrenceOf(type, [BoundOrigin.Static]), row, cursor.Slot, use, comparison, out clause, out var next);
            cursor.Slot = next;
            if (found)
            {
                return true;
            }
        }

        clause = cursor.Next < (cursor.Evidence?.Count ?? 0) ? cursor.Evidence![cursor.Next++] : default;
        return clause.Syntax is not null;
    }

    // The next of the relations that the declarations of NextClause's clauses state, as declared: the row before it again while its reader has left a part
    // of it to read (the cursor's Slot).
    private bool NextRow(BoundType type, ref ClauseCursor cursor, out OriginRelation row)
    {
        for (; cursor.Declaration is { } declaration; cursor = cursor with { Declaration = Enclosing(declaration), Next = 0, Slot = 0 })
        {
            if (!this.originDeclarations.TryGetValue(declaration, out var stated) || !stated.Completed)
            {
                continue;
            }

            var formation = ReferenceEquals(declaration, type.Symbol!.Declaration) ? stated.FormationRows : default;
            if (cursor.Slot != 0 || cursor.Next < stated.Relations.Length + formation.Length)
            {
                var i = cursor.Slot == 0 ? cursor.Next++ : cursor.Next - 1;
                row = i < stated.Relations.Length ? stated.Relations[i] : formation[i - stated.Relations.Length];
                return true;
            }
        }

        row = default;
        return false;

        Koto? Enclosing(Koto declaration)
            => OccurrenceOrigins(type, [BoundOrigin.Static]).Length != 0 && declaration is DeclarationContainerKoto { Parent: DeclarationContainerKoto { IsRoot: false } container } ? container : null;
    }

    // The clause of `type` that NextClause just read, `cursor` as it left it, as `pattern`, the same Type in a declaration's own terms,
    // states it: one declaration, one position (a formation row the use selects no case of is skipped at both, since the pattern's argument
    // for its binder is the use's own or what the call's binding replaces); none where the pattern states no clause (a slot). A pair-slot
    // clause's counterpart is the pattern's row (R7-M422 S6): its longer end holds the owned atom whose image at the use the slot is an
    // operand of. A solve's bounds read the row itself at both (NextRelation).
    private OriginRelation? StatedClause(BoundType pattern, BoundType type, in ClauseCursor cursor, Koto use, in CallableInstance comparison)
    {
        if (ClausesOf(pattern).Declaration is null)
        {
            return null;
        }

        var at = new ClauseCursor(cursor.Declaration, cursor.Next - 1, 0);
        return this.NextClause(pattern, ref at, use, comparison, out var stated) && at.Next == cursor.Next ? stated
            : throw new InvalidOperationException($"The pattern `{pattern}` does not state the clause of `{type}` at its position (InternalInvariant; O-757).");
    }

    // SPEC 15.6.1, 15.2.3, 8.5.4 (O-757 (A); DECISIONS R7-M422; PLAN G2242): the one image of a relation published over a declaration (a
    // declared clause, a formation row, a conformance's condition) at an occurrence of it: a Type (OccurrenceOf), or a use of a callable,
    // whose clauses and published conditions (StateEvidence) its call, its comparison and a reading of its contract take under its
    // substitution. A pair's `o` is substituted through the occurrence's arguments, an owned atom by the meet of the stored Origins of its
    // parameter's Type argument (OwnedMeet), in the Semantics cases those arguments select in the relation scope of `use` and `comparison` (FormationCase, which
    // splits `s/V`): a row whose case they never select is none (false, `next` 0). SPEC 15.6.1, 8.1.1, 8.1.2 (DECISIONS R7-M422 S6): the longer end's image is per
    // case (RowImage), so each pair slot that only its binder's borrow cases hold, at any depth, is stated after the row as its own row
    // under its own binder's Bit: `slot` 0 reads the row, k > 0 its k-th slot, and `next` is the slot to read after it (0: none), as the
    // premises give it; an equality's ends and the shorter end are read in every case (OwnedMeet; SPEC 15.3.6: a meet on the right is never
    // split). SPEC 15.6.1, 15.6.4 step 3, 15.3.6 (o757 ruling 39.3): an empty owned image (OwnedOrigins of the argument is empty, as for `u8`)
    // forms no row (false), never `static outlives o`, so no reader (a call's rows, FixCallRegions through them) takes it as a
    // limit or a candidate; its slots still follow. A non-empty image's row is the instantiated well-formedness of 15.6.4 step 3: an upper
    // bound of a fresh region, solved by 15.3.6, never a lower bound or a fixed value. A written `static` makes the image non-empty (as for
    // `ref{static}/i32`): its row holds by itself, and gives the region its candidate. Its readers: NextClause and RelationImages;
    // the bounds of a call's solve are read from the row, as a layer's (WellFormedPremises.NextRelation).
    private bool RelationAt(in CallSubstitution occurrence, in OriginRelation relation, int slot, Koto use, in CallableInstance comparison, out OriginRelation image, out int next)
    {
        image = default;
        next = 0;
        var read = occurrence;
        if (this.FormationCase(ref read, relation, use, comparison) is not { } cases)
        {
            return false;
        }

        var slots = (List<(BoundOrigin Slot, BorrowPattern Case)>?)null;
        var longer = this.Substitute(relation.Longer, read);
        var owned = relation.Equality ? this.OwnedMeet(longer, read, use, comparison) : this.RowImage(relation, longer, read, use, comparison, ref slots);
        next = slot < (slots?.Count ?? 0) ? slot + 1 : 0;
        if (slot == 0 && owned is null)
        {
            return false;
        }

        image = relation with
        {
            Longer = slot == 0 ? owned! : slots![slot - 1].Slot,
            Shorter = this.OwnedMeet(this.Substitute(relation.Shorter, read with { Shorter = true }), read, use, comparison),
            Cases = slot == 0 ? cases : cases.And(new(slots![slot - 1].Case)),
            Layer = OwnLayer(LayerArgument(relation, read)),
        };
        return image.Cases.Fixed == BorrowPattern.All || !image.Cases.IsEmpty; // A slot of the borrow cases has no row in the others.
    }

    // SPEC 15.3.3, 15.6.1: the declared Origin relations of an instantiated Type, proven from the premises at `at` (a scope's owner for
    // a Type formed in a scope, the occurrence for an associated formation, whose walk reaches a header's getter, HeaderGetter); Unknown
    // when one is not. A relation of `body`, the one that judges the Type (ConstrainsRegions: an end is a region, a finite Origin or an
    // anchor of it), is not this proof's: premises never decide it, also where they prove an end alone (an anchor is above every Origin of
    // its body, and x -> anchor -> t still needs x outlives t), and it never decides applicability. It is the row of the site that forms
    // the Type there (RequireClause; DECISIONS R7-M318, PLAN G2002).
    private OriginEntailment CheckTypeOriginRelations(BoundType type, Koto at, ExecutableBody body, in CallableInstance comparison)
    {
        var (cursor, least) = (ClausesOf(type), OriginEntailment.Proven);
        while (least != OriginEntailment.Unproven && this.NextClause(type, ref cursor, at, comparison, out var clause))
        {
            var (a, b) = (clause.Longer, clause.Shorter);
            if (!ConstrainsRegions(a, b, body))
            {
                least = Least(least, this.AnswerFormation(a, b, at, body, comparison, RequiredCondition(clause.Cases.Fixed)));
                least = clause.Equality ? Least(least, this.AnswerFormation(b, a, at, body, comparison, RequiredCondition(clause.Cases.Fixed))) : least;
            }
        }

        return least;
    }

    // The answer to one relation that a Type's formation owes at `at`. One that fails by an end that rests holds here (SPEC 23.1.2, rule W;
    // HoldsResting): its record stands where the end rests, and the formation's other relations are judged.
    private OriginEntailment AnswerFormation(BoundOrigin longer, BoundOrigin shorter, Koto at, ExecutableBody body, in CallableInstance comparison, BorrowPattern condition)
    {
        var answer = this.AnswerOriginOutlives(longer, shorter, at, body, comparison, new(condition), default);
        return answer == OriginEntailment.Unproven && this.HoldsResting(longer, shorter, condition, new ProofLeaf(this, at, body, comparison)) ? OriginEntailment.Proven : answer;
    }

    // SPEC 15.3.3, 15.6.1: a Type's own clauses are premises of its definition and obligations of each use, so a local annotation
    // proves them substituted with the Origins its Type binds, also for a Type nested in it. A fixed-fixed one (no body chain) that the
    // premises at the occurrence entail (PublishedPremise: the enclosing declarations' and, inside a nested signature, its own inputs',
    // its per-call Origins fixed, so for every choice of them) is Binding's direct proof and forms no row (2a0-D D1; as
    // CollectDeclarationRows); each other, a body chain included (a local's inferred Origin, which region inference reads), is an
    // obligation at the Type occurrence that ownership judges and reports as a declared relation with the Type's clause related; it is
    // never a premise of the body. A Function Type's inputs are its callee's premises, judged at each call's input (RequireInputPremises), so they are not entered,
    // but for the domains of the associated Types they apply, which count as outside it, as a signature's (StateDomains; PLAN G2498): each is
    // asked of the premises that stand where the outermost written Type does (PublishedPremise), so of the inputs of the signature whose
    // result it is, which alone can prove one on that signature's own per-call Origin;
    // a nested signature's written result, a Function Type's or an anonymous function's, is formed at its own occurrence (DECISIONS
    // R4-M162). Its callers: a local's entry (BindVariable), FormNestedResult, a literal's inputs (BindClosureHeader, `at` 2), and the
    // declaration judge's roots (ValidateOriginRelations).
    // DECISIONS BU-19: one call is a query of `visitedParts`, its occurrence and frame fixed, so each distinct part is decided once. A part
    // met again forms nothing new: its rows are a function of the part, the occurrence and the frame (the obligation set keeps one), and
    // the premises at the occurrence only grow during the walk (a row adds a region bound), so a clause its first visit proved stays proven.
    private void AddTypeClauseObligations(BoundType type, Koto occurrence, byte at = Outside)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.ClauseObligationPart(type, occurrence, query, at);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    // `at`, where the part stands and its bit in `visitedParts` (NestedPart): outside it owes every clause, among a nested signature's inputs a
    // domain alone (CountsOutside), which a container's formation keeps as one (BindingObligation.Domain).
    private void ClauseObligationPart(BoundType type, Koto occurrence, uint query, byte at)
    {
        this.termWalks++;
        var cursor = at == Outside ? this.OwedClauses(type, occurrence, stated: true) : this.StatesClauses(type) && CountsOutside(type, at) ? ClausesOf(type) : default;
        while (this.NextClause(type, ref cursor, occurrence, default, out var clause))
        {
            if (clause.Rule == OriginPremiseRule.Evidence)
            {
                this.RequireClause(occurrence, clause, stated: true);
                continue;
            }

            var (a, b) = (clause.Longer, clause.Shorter);
            if (this.AwaitsPublication(cursor))
            {
                // A row of `type`'s formation, for the one that PublishFormations builds. SPEC 15.3.6: a longer meet is a condition for each operand, so the others stay; one that `b` or an equality loses would state another relation.
                if (Given(a) is not { } given || (clause.Equality && !ReferenceEquals(given, a)) || !ReferenceEquals(Given(b), b))
                {
                    continue;
                }

                a = given;
            }

            var obligation = new BindingObligation(BindingObligationKind.OriginOutlives, occurrence, BindingDeadline.BodyOrigins, null, a, b, Equality: clause.Equality, Clause: clause.Syntax, Domain: at == NestedInput) { Cases = new(RequiredCondition(clause.Cases.Fixed)), Stated = true, Layer = clause.Layer };
            if (!ReferenceEquals(a, b) &&
                (ConstrainsRegions(this.OriginAtUse(a, occurrence, RegionCases.Every), this.OriginAtUse(b, occurrence, RegionCases.Every), this.formingBody) || !this.PublishedPremise(obligation, a, b)))
            {
                this.AddObligation(obligation);
            }
        }

        if ((at != Outside || type.Kind == BoundTypeKind.Function) && !type.NamesAssociatedProjection)
        {
            return;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            var part = NestedPart(type, i, at);
            if (FirstVisit(this.visitedParts, type.Components[i], query, part))
            {
                this.ClauseObligationPart(type.Components[i], occurrence, query, part);
            }
        }

        // `end` without the operands that are no Type where `occurrence` stands (HasEvidence): null where nothing is left.
        BoundOrigin? Given(BoundOrigin end)
        {
            if (end.Kind != OriginKind.Intersection)
            {
                return end.Projection is { } projection && FormationOwner(occurrence) is { } owner && !this.HasEvidence(projection, this.ConstraintScope(occurrence), owner.Declaration) ? null : end;
            }

            BoundOrigin? given = null;
            var whole = true;
            for (var i = 0; i < end.Operands.Count; i++)
            {
                var operand = Given(end.Operands[i]);
                whole &= operand is not null;
                given = given is null ? operand : operand is null ? given : this.Meet(given, operand);
            }

            return whole ? end : given;
        }
    }

    private void BindTypeOriginContracts()
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is DeclarationContainerKoto container && this.scopes.TryGetValue(container, out var scope) &&
                this.BeginOriginDeclaration(container, scope) is { } declaration)
            {
                for (var b = 0; container is not ContractKoto && b < container.Bases.Count; b++)
                {
                    this.BindType(container.Bases[b], scope); // A Contract's parents are its registration's (BindNode).
                }

                this.CompleteOriginDeclaration(declaration);
            }
            else if (AssociatedHead(this.nodes[i]) is OriginApplicationKoto)
            {
                var node = this.nodes[i];
                var associatedScope = this.scopes[node];
                var associatedOrigins = this.BeginOriginDeclaration(node, associatedScope);
                this.BindAssociatedFormation(node, associatedScope);
                this.CompleteOriginDeclaration(associatedOrigins);
            }
        }
    }

    // The place of a reader in the list of a Type's clauses (NextClause): the declaration and its row to read next, the part of the row before it
    // to read next (0: none; RelationAt's pair slots, NextRelation's operands), and the conditions read after the last declaration.
    private record struct ClauseCursor(Koto? Declaration, int Next, int Slot, List<OriginRelation>? Evidence = null);

    // The images of `relations`, published over a declaration, at `occurrence` of it (RelationAt), each pair slot after its row.
    private ref struct RelationImages(Binding binding, CallSubstitution occurrence, ReadOnlySpan<OriginRelation> relations, Koto use, CallableInstance comparison)
    {
        private readonly CallSubstitution occurrence = occurrence;
        private readonly ReadOnlySpan<OriginRelation> relations = relations;
        private int next;
        private int slot;

        public OriginRelation Current { get; private set; }

        public readonly RelationImages GetEnumerator() => this;

        public bool MoveNext()
        {
            while (this.slot != 0 || this.next < this.relations.Length)
            {
                var relation = this.relations[this.slot == 0 ? this.next++ : this.next - 1];
                if (binding.RelationAt(this.occurrence, relation, this.slot, use, comparison, out var image, out this.slot))
                {
                    this.Current = image;
                    return true;
                }
            }

            return false;
        }
    }

    // The fit's leaf of HoldsResting: one conjunct's ordinary answer at the fit's use (FitConjunct).
    private readonly struct FitLeaf(Binding binding, Koto use, CallableInstance comparison) : IOriginConjunct
    {
        public bool Holds(BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition)
            => binding.FitConjunct(longer, shorter, use, comparison, condition) != ConjunctFit.None;
    }

    // The proof's leaf of HoldsResting: one conjunct's proof at `use` in `body` and `comparison` (ProvesOriginOutlives), for a comparison's
    // solve (SolveComparison) and an implementation's claims (ClaimHolds).
    private readonly struct ProofLeaf(Binding binding, Koto use, ExecutableBody body, CallableInstance comparison) : IOriginConjunct
    {
        public bool Holds(BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition)
            => binding.ProvesOriginOutlives(longer, shorter, use, body, comparison, new(condition));
    }
}
