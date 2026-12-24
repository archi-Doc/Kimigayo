// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Binding.ArithmeticDiagnostics: SPEC 13.3's arithmetic records. Responsibility: the typed facts of a fixed provider route's failed
// selection and of an explicitly declared conformance's ineligibility (13.3.3), and SPEC 13.3.4's direction contradiction
// (ValidateArithmeticDirections). Inputs of the direction check, for a scope with premises of its own: every parameter or projection
// occurring in an available premise of its view's chain (AbstractParts; written, or until the phase of repairs one level from a written Contract premise),
// their premises as ContractSolver's rows (FirstRows), the opposite premise likewise (OppositeRow), the pair by Binding.TypeIdentity's
// judge (IdentityProven), and the parent's view for the report site (MetInParent). Output: one ArithmeticDirection record per pair up to
// identity at the owner, once per pass (directionRecorded), with both premises' uses, and the pairs met, whose own written premises the step
// fails (FailDirectionPairs). Invariant: a function of the view and
// its parent's, whatever the premises' order, side or spelling, and at every depth the rows reach. Prohibitions: no premise taken from the
// facts (they give the seeds only), no identity rule of its own, and no premise failed but the pair's own. Limits, until R7-C2e2's
// Closure(view) publishes the view's premises at every depth
// (PLAN dm1's class 1 row; it removes the seed rule): a pair whose two Types occur in no premise of the chain, only inside Contracts'
// clauses below the premises' Types (y3n, y3s; after the phase of repairs also y3d), and an identity supplied only at depth, no ground of the judge (x41i).
// The seeds are exact up to identity only with PLAN G881's row (5) (EnumerateMates): until it lands, a clause instance at a class mate's
// projection prefix is no row of a seed.
public sealed partial class Binding
{
    private readonly List<BoundType> directionSeeds = new(); // ValidateArithmeticDirections' seeds, a stack of ranges

    // The pairs the running direction judgments met, each with its operands and ordinary Contract (MetPair's key), for their step
    // (FailDirectionPairs): a stack of ranges.
    private readonly List<(PremiseRow Row, PremiseRow Other, BoundType Left, BoundType Right, KimiDeclarationId Id)> directionPairs = new();

    // SPEC 13.3.4, 8.2.3: the scopes whose direction judgment recorded in the running pass, judged no more in it (ValidateArithmeticDirections),
    // as the identity premise error is recorded once per pass (identityRecorded): a later walk would meet a recorded pair again through another
    // derivation of its rows once the step failed the written ones (k2n: the Contract's own Self row; k2w: a supply of the pair the scope also
    // writes). ResetPass empties it.
    [Transitional("R7", Reason = "The direction check's own once-per-pass set beside identityRecorded, until R7-E5 a1 publishes the validation step's premise errors at a scope in one per-pass table, which KeepsPremiseErrorContext reads in place of its slot reads (the identity recorder's `owned`, `RecordedFailure(declaration) == ArithmeticDirection`); this set becomes that table's direction column.")]
    private readonly HashSet<BindingScope> directionRecorded = new(ReferenceEqualityComparer.Instance);

    // SPEC 13.3.4: why the fixed provider route selects no unique requirement, in check order; the adapter explains each (DECISIONS
    // BU-111).
    private enum ArithmeticSelectionCause : byte
    {
        Unproven,
        NoFit,
        Ambiguous,
    }

    // The scaling rows' measure: the seeds whose rows this compilation's direction checks asked for (FirstRows), one per seed and view.
    internal int DirectionSeeds { get; private set; }

    private static string ArithmeticOperatorText(KotoKind operation) => operation switch
    {
        KotoKind.Plus => "+",
        KotoKind.Minus or KotoKind.PrefixMinus => "-",
        KotoKind.Asterisk => "*",
        KotoKind.Slash => "/",
        KotoKind.Percent => "%",
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    // SPEC 13.3.3: an explicitly declared arithmetic conformance whose Self or counterpart is not eligible, at the conformance, from its
    // facts (ValidArithmeticConformance): the cause, the Contract declaration (Related, role 0, "contract": the arithmetic Contract the
    // conformance declares) with, for a counterpart cause, the Contract instance the conformance states (Instance), whose argument is the
    // counterpart; a Self cause, which no source reaches, names Self.
    private void ReportArithmeticConformance(Koto use, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var cause = (ArithmeticConformanceCause)this.FactOf(index, ProblemFactKind.Reason)!.Value.Value;
        var contract = this.compilation.SyntaxOf(this.FactOf(index, ProblemFactKind.Related)!.Value.Site);
        var type = this.FactOf(index, ProblemFactKind.Instance) is { } bound ? DiagnosticTypeName(this.report.Value(bound).Components[0]) : "Self";
        var note = cause switch
        {
            ArithmeticConformanceCause.NotUserProvider => "Self must be an ordinary outer-owner struct or enum, not a built-in or compiler-closed Type",
            ArithmeticConformanceCause.LhsNotNumeric => "Every binding must give Lhs a built-in numeric Type",
            ArithmeticConformanceCause.RhsNotOwner => "Every binding must give Rhs outer owner Semantics, excluding string",
            _ => throw new UnreachableException(),
        };
        use.ReportIn(store, problem.Requirement, problem.Code, type, HirTables.Symbol(contract)!.Name, note: note, evidence: [cause], related: [("contract", contract, "arithmetic Contract declaration")], condition: problem.Condition);
    }

    // SPEC 13.3.4 under 8.2.3 and 8.3.2 (PLAN G882, x41n): the premises of a pair are rows. A scope with premises of its own takes as
    // seeds every parameter or projection occurring in an available premise of its view's chain (AbstractParts: one walk, each part once,
    // before any request), one per class key; each seed's available arithmetic rows (FirstRows: at every depth, through its identity
    // class) are a pair's first premise (ValidateArithmeticRows). A scope with none examines nothing: its view is its parent's. The
    // contradiction is reported once, at the scope where its premises first meet (SPEC 8.2.3): a pair its parent's view holds is the
    // parent's (MetInParent), as a premise error's class its parent's table holds is (IdentityClasses.OwnError). R7-E5 c2-ard (SPEC 13.3.4,
    // 23.1.2): the judgment meets every pair of the view, each pair up to identity its own record at the owner beside any other failure of
    // it, and a scope's judgment that records is its one of the pass (directionRecorded). The step then fails the pairs' own premises
    // (FailDirectionPairs, R7-M63's gate 2 over rows) and nothing else (F's C2 ruling 324). Returns the number of pairs met, the top of
    // directionPairs.
    private int ValidateArithmeticDirections(BindingScope scope)
    {
        if (scope.Constraints is not { Facts.Count: > 0 } || this.directionRecorded.Contains(scope))
        {
            return 0;
        }

        // The check's site is its owner (a site frame, Binding.TypeHeight's inputs: an environment's owner), so a Type its requests form
        // past the height limit is refused there; what it reads explains no outcome of the owner (BeginSite).
        var frame = this.BeginSite(scope.Owner);
        var classes = this.RequestClasses(scope, null); // before the query: a build of the view's classes may begin queries of its own
        var start = this.directionSeeds.Count;
        var query = this.visitedParts.Begin(this.storageVersion);
        var unique = start;
        try
        {
            for (var stating = scope; stating is not null; stating = stating.Parent)
            {
                if (stating.Constraints is not { } environment)
                {
                    continue;
                }

                foreach (var fact in environment.Facts)
                {
                    if (this.AvailableConstraintFact(environment, fact, out _))
                    {
                        this.AbstractParts(fact, query, this.directionSeeds);
                    }
                }
            }

            // One request per class key, the requests' own (RequestKey): mates of one identity class have that class's rows (PLAN G881's
            // row (5)), so the seeds are kept once per key (a second state bit of the same query).
            for (var i = start; i < this.directionSeeds.Count; i++)
            {
                var key = this.RequestKey(this.directionSeeds[i], classes);
                this.visitedParts.TryGet(key, query, out var met);
                if ((met & 2) == 0)
                {
                    this.visitedParts.Set(key, query, (byte)(met | 2));
                    this.directionSeeds[unique++] = this.directionSeeds[i];
                }
            }
        }
        finally
        {
            this.visitedParts.End(query);
        }

        var first = this.directionPairs.Count;
        for (var i = start; i < unique; i++)
        {
            this.ValidateArithmeticRows(this.directionSeeds[i], scope, first);
        }

        if (this.directionPairs.Count > first)
        {
            this.directionRecorded.Add(scope);
        }

        this.directionSeeds.RemoveRange(start, this.directionSeeds.Count - start);
        this.ResumeConsultation(frame);
        return this.directionPairs.Count - first;
    }

    // Each available arithmetic row `X is Op<Y>` of `seed` in the view (not Negatable) with its opposite premise (OppositeRow) is a pair met
    // here unless its parent's view holds it (MetInParent). A pair this judgment has not met (MetPair, over directionPairs from `first`) is
    // recorded at the owner, a further pair at one owner under its own key (RecordNumbered); each pair met joins directionPairs, so the step
    // fails every written premise of it (FailDirectionPairs). The record relates each premise's use (PremiseUse) with the Contract instance
    // it states; the adapter reads the pair from the two instances' arguments.
    private void ValidateArithmeticRows(BoundType seed, BindingScope scope, int first)
    {
        this.DirectionSeeds++;
        var start = this.premiseRows.Count;
        this.FirstRows(seed, scope, this.premiseRows);
        var end = this.premiseRows.Count;
        for (var r = start; r < end; r++)
        {
            if (this.premiseRows[r] is not { Available: true, Symbol: { Type.Components: [var counterpart] } contract } row ||
                ArithmeticContractSyntax.Identity(contract) is not { } id || id == KimiDeclarationId.Negatable)
            {
                continue;
            }

            var reversed = KimiLibraryCatalog.IsLeftContract(id);
            var oppositeId = reversed ? id - (KimiDeclarationId.LeftAddable - KimiDeclarationId.Addable) : id + (KimiDeclarationId.LeftAddable - KimiDeclarationId.Addable);
            if (this.OppositeRow(counterpart, seed, oppositeId, scope) is not { Symbol.Type.Components: [_] } other ||
                this.MetInParent(seed, counterpart, id, oppositeId, scope))
            {
                continue;
            }

            // SPEC 13.3.4: `L is Op<R>` (ordinary) and `R is LeftOp<L>` (reverse) for the operand pair (L, R).
            var (ordinary, reverse, left, right, ordinaryId) = reversed ? (other, row, counterpart, seed, oppositeId) : (row, other, seed, counterpart, id);
            if (!this.MetPair(first, left, right, ordinaryId, scope))
            {
                var (here, there) = (this.FactSite(this.PremiseUse(ordinary, scope)), this.FactSite(this.PremiseUse(reverse, scope)));
                this.RecordNumbered(
                    scope.Owner,
                    BindingFailure.ArithmeticDirection,
                    [
                        new(ProblemFactKind.Related, here, 0),
                        new(ProblemFactKind.Instance, here, this.report.Keep(ordinary.Symbol!.Type!)),
                        new(ProblemFactKind.Related, there, 1),
                        new(ProblemFactKind.Instance, there, this.report.Keep(reverse.Symbol!.Type!)),
                    ]);
            }

            this.directionPairs.Add((row, other, left, right, ordinaryId));
        }

        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
    }

    // SPEC 8.2.3 (identical Types are one Type; reported once where the premises first meet, x41n's Reading 1): whether this judgment met
    // the pair already (directionPairs from `first`): the same ordinary Contract over operands each one Type in the view by the identity
    // judge (IdentityProven), so a pair met from either operand's seed (a0n) or through two spellings of an operand is one record: written
    // spellings (d5s) or spellings that only a supply forms (x41p).
    private bool MetPair(int first, BoundType left, BoundType right, KimiDeclarationId id, BindingScope scope)
    {
        for (var p = first; p < this.directionPairs.Count; p++)
        {
            var met = this.directionPairs[p];
            if (met.Id == id && this.IdentityProven(met.Left, left, scope, out _) && this.IdentityProven(met.Right, right, scope, out _))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 8.2.3's report site (x41n's Reading 1; F's C2 ruling 324): a pair `scope`'s parent's view holds met there first, and the parent's
    // step judged it, as a premise error's class its parent's table holds is the parent's (IdentityClasses.OwnError). The parent's pair is
    // this one up to this view's identity: a member of `seed`'s class here (IdentityMembers) has there an available row of the Contract
    // `id` whose argument is `counterpart` here, with that row's opposite premise there (OppositeRow). Asked only for a pair found here.
    // A parent whose chain states no premise was judged by no scope (a Contract's own clauses meet in the Contract, whose parent, its
    // module, supplies the Contract's own Self rows to any view: k2n).
    private bool MetInParent(BoundType seed, BoundType counterpart, KimiDeclarationId id, KimiDeclarationId oppositeId, BindingScope scope)
    {
        if (scope.Parent is not { } parent || !StatesPremises(parent))
        {
            return false;
        }

        var members = this.directionSeeds.Count;
        this.directionSeeds.Add(seed);
        this.IdentityMembers(seed, scope, this.directionSeeds);
        var met = false;
        for (var m = members; !met && m < this.directionSeeds.Count; m++)
        {
            var start = this.premiseRows.Count;
            this.FirstRows(this.directionSeeds[m], parent, this.premiseRows);
            var end = this.premiseRows.Count;
            for (var r = start; !met && r < end; r++)
            {
                met = this.premiseRows[r] is { Available: true, Symbol: { Type.Components: [var argument] } contract } &&
                    ArithmeticContractSyntax.Identity(contract) == id && this.IdentityProven(argument, counterpart, scope, out _) &&
                    this.OppositeRow(argument, this.directionSeeds[m], oppositeId, parent) is not null;
            }

            this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
        }

        this.directionSeeds.RemoveRange(members, this.directionSeeds.Count - members);
        return met;

        static bool StatesPremises(BindingScope? chain)
        {
            for (; chain is not null; chain = chain.Parent)
            {
                if (chain.Constraints is { Facts.Count: > 0 })
                {
                    return true;
                }
            }

            return false;
        }
    }

    // R7-M63's gate 2 over rows (F's C2 ruling 324): the step fails the `count` pairs its judgment met (the top of directionPairs, popped
    // here). A pair's premise that is a fact of `scope`'s own environment (its row's written fact, Raw, stated here) fails with the
    // contradiction. A clause instance or an ancestor is no premise of an environment, and an enclosing scope's premise stays valid in its
    // own scope, so no other premise fails: a check reading none of the pairs' facts is judged. True when a premise's state changed.
    private bool FailDirectionPairs(int count, BindingScope scope)
    {
        var start = this.directionPairs.Count - count;
        var changed = false;
        for (var p = start; p < this.directionPairs.Count; p++)
        {
            changed |= FailWritten(this.directionPairs[p].Row) | FailWritten(this.directionPairs[p].Other);
        }

        this.directionPairs.RemoveRange(start, count);
        return changed;

        bool FailWritten(PremiseRow row) => row is { Raw: { } raw } && ReferenceEquals(row.Stated, scope) && this.FailPremise(scope.Constraints!, raw, scope.Owner);
    }

    // The opposite premise for the pair of `subject` and `counterpart`: an available Contract row of `counterpart` in the view (FirstRows:
    // every depth, through its identity class) of the Contract `oppositeId` whose argument is `subject` by the identity judge.
    private PremiseRow? OppositeRow(BoundType counterpart, BoundType subject, KimiDeclarationId oppositeId, BindingScope view)
    {
        var start = this.premiseRows.Count;
        this.FirstRows(counterpart, view, this.premiseRows);
        PremiseRow? found = null;
        for (var i = start; found is null && i < this.premiseRows.Count; i++)
        {
            if (this.premiseRows[i] is { Available: true, Symbol: { Type.Components: [var argument] } opposite } row &&
                ArithmeticContractSyntax.Identity(opposite) == oppositeId && this.IdentityProven(argument, subject, view, out _))
            {
                found = row;
            }
        }

        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
        return found;
    }

    // SPEC 13.3.4: a fixed provider route's failed selection, recorded at the operation: the requirement it could not prove by one
    // conformance (Constraint: the provider is the route's Contract, applied to the counterpart when it has one), the cause (Reason) and
    // each candidate conformance the route considered (Related, role 0, "conformance": its premise or declaration, then the Contract
    // instance it states as its Instance), in the route's order. A failure path only.
    private BoundType? RecordArithmeticSelection(Koto use, BoundType self, BoundType? counterpart, KimiDeclarationId id, ArithmeticSelectionCause cause, BoundArithmetic plan)
    {
        var contract = counterpart is null ? this.Library.GetSymbol(id)! : this.ArithmeticReference(id, counterpart);
        var at = SourceRef.Of(use);
        var count = plan.Candidates.Count;
        var facts = new ProblemFact[2 + (2 * count)];
        facts[0] = new(ProblemFactKind.Constraint, at, this.report.Keep(this.InternConstraint(new(ConstraintKind.Contract, self, contract: contract))));
        facts[1] = new(ProblemFactKind.Reason, at, (long)cause);
        for (var i = 0; i < count; i++)
        {
            var source = this.FactSite(plan.Sources[i]);
            facts[2 + (2 * i)] = new(ProblemFactKind.Related, source, 0);
            facts[3 + (2 * i)] = new(ProblemFactKind.Instance, source, this.report.Keep(plan.Candidates[i].Type!));
        }

        return this.Record(use, BindingFailure.ArithmeticSelection, facts);
    }

    // The selection's record from its facts (RecordArithmeticSelection): the operator and Contract from the requirement's Contract, the
    // provider its subject, the counterpart its Contract's argument (none for a unary use; a literal operand is not independently typed).
    private void ReportArithmeticSelection(Koto use, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var requirement = this.report.Constraint(facts[0]);
        var cause = (ArithmeticSelectionCause)facts[1].Value;
        var id = ArithmeticContractSyntax.Identity(requirement.Contract)!.Value;
        var related = new (string Role, Koto Node, string? Message)[(facts.Length - 2) / 2];
        for (var i = 0; i < related.Length; i++)
        {
            related[i] = ("conformance", this.compilation.SyntaxOf(facts[2 + (2 * i)].Site), DiagnosticTypeName(this.report.Value(facts[3 + (2 * i)])));
        }

        var counterpartText = !ReferenceEquals(requirement.Contract, this.Library.GetSymbol(id)) && requirement.Contract!.Type is { Components: [var counterpart] }
            ? DiagnosticTypeName(counterpart) : use is UnaryKoto ? "none (unary operation)" : "not independently typed";
        var note = cause switch
        {
            ArithmeticSelectionCause.Unproven => "A structurally fitting conditional conformance remains unproven",
            ArithmeticSelectionCause.NoFit => "No proven conformance fits the counterpart structure",
            ArithmeticSelectionCause.Ambiguous => "Multiple proven conformances fit the counterpart structure",
            _ => throw new UnreachableException(),
        };
        use.ReportIn(
            store,
            problem.Requirement,
            problem.Code,
            ArithmeticOperatorText(ArithmeticContractSyntax.Operator(id)),
            this.Library.GetSymbol(id)!.Name,
            note: note,
            evidence: [DiagnosticTypeName(requirement.Subject!), counterpartText, cause],
            related: related,
            condition: problem.Condition);
    }

    // SPEC 13.3.4: the direction contradiction from its facts (ValidateArithmeticRows): the ordinary premise (Related, role 0,
    // "ordinary") and the reverse one (role 1, "reverse"), each with the Contract instance it states (Instance); the pair is the reverse
    // premise's argument (left) and the ordinary premise's (right).
    private void ReportArithmeticDirection(Koto owner, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var (ordinary, reverse) = (this.report.Value(facts[1]), this.report.Value(facts[3]));
        var id = ArithmeticContractSyntax.Identity(ordinary.Symbol)!.Value;
        owner.ReportIn(
            store,
            problem.Requirement,
            problem.Code,
            ArithmeticOperatorText(ArithmeticContractSyntax.Operator(id)),
            evidence: [DiagnosticTypeName(reverse.Components[0]), DiagnosticTypeName(ordinary.Components[0]), ordinary.Symbol!.Name, reverse.Symbol!.Name],
            related: [("ordinary", this.compilation.SyntaxOf(facts[0].Site), ordinary.Symbol.Name), ("reverse", this.compilation.SyntaxOf(facts[2].Site), reverse.Symbol.Name)],
            condition: problem.Condition);
    }
}
