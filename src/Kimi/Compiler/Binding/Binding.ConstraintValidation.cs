// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The causes of each pair occurrence that a final check failed with a Language cause, for its evidence and for the separate record
    // of an unproven target role (Check).
    private readonly FormationCauseRows formationCauses;

    // The written occurrences JudgeOccurrence judged in the running pass, its per-pass query's memo.
    private readonly JudgedOccurrenceRows judgedOccurrences;

    // Conformance verifications and agreements in progress: a limit context, not an obligation (the obligation table holds the paths
    // being verified), read by ResolveConformance alone: inside them a conformance limited by OCC-X stays Unknown.
    private int conformanceChecks;

    // SPEC 23.1.2: the part of a program whose own judgment runs: the declaration whose validation step runs (ValidateConstraintEnvironment),
    // when it entered the step without a failure, or a written projection (ProveProjection). No declaration that it is or stands in is a
    // failed input of it: neither the declaration's failure (DeclarationFailed) nor a failed premise that does not speak to what is asked
    // (DropOwnFailure).
    private Koto? judgedPart;

    // FailedWrittenType's child walk, made once (FailedWrittenChild).
    private FailedWrittenChild? failedWrittenChild;

    // The change signal (invalidations) at the start of the latest walk of the pass's environments, -1 at the pass's start (ResetPass):
    // a walk that changed the binding moved the signal past it (ValidateConstraintEnvironments).
    private int environmentsJudged = -1;

    // The independent causes of an unproven Type role or pair formation (TypeRoleCauses).
    [Flags]
    internal enum TypeRoleCause : byte
    {
        None = 0,

        // SPEC 8.1.2: no outer-Origin slot, although a borrow binding is admitted (MissingOriginBinding_Kd).
        MissingSlot = 1,

        // SPEC 8.7.3: the target is not proven a value Type or an Object Target (UnprovenConstraint_Kd).
        Role = 2,
    }

    /// <summary>Gets the Type about whose Semantics alone a constraint speaks, or null: only such a premise restricts an admitted set (SPEC 8.3).</summary>
    /// <param name="constraint">The constraint.</param>
    /// <returns>Its subject, or null.</returns>
    internal static BoundType? SemanticsSubject(BoundConstraint constraint)
        => constraint.Kind switch
        {
            ConstraintKind.Semantics => constraint.Subject,
            ConstraintKind.And or ConstraintKind.Or => SemanticsSubject(constraint.Left!) is { } subject && ReferenceEquals(subject, SemanticsSubject(constraint.Right!)) ? subject : null,
            ConstraintKind.Not => SemanticsSubject(constraint.Left!),
            _ => null,
        };

    /// <summary>
    /// Computes the admitted set of a Semantics binding from every available premise on it (SPEC 8.3):
    /// names and categories contribute their members, and/or/not intersect, unite and complement,
    /// separate clauses intersect, and no premise admits all nine Semantics. A premise on a Type that the view's classes make one with the pair
    /// speaks of it too (SPEC 8.2.3; SpeaksOf). An Invalid environment's Semantics premises stay premises
    /// (a failed clause's fact is an Error, never a Semantics premise). None admits no case: no error alone (8.3.4), and the Error of each
    /// requirement on the Semantics that is obtained directly (JudgeFacts) or asked over it.
    /// </summary>
    /// <param name="whole">The pair's whole Type.</param>
    /// <param name="scope">The scope whose premises apply.</param>
    /// <returns>The admitted Semantics.</returns>
    internal SemanticsMask AdmittedSemantics(BoundType whole, BindingScope scope)
    {
        var (admitted, classes) = (SemanticsMask.All, this.SemanticsClasses(scope));
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var fact in environment.SemanticsFacts)
            {
                if (SpeaksOf(fact, whole, classes) && (this.AvailableConstraintFact(environment, fact, out _) || environment.IsFailed(fact)))
                {
                    admitted &= SemanticsSet(fact);
                }
            }
        }

        return admitted;
    }

    /// <summary>Gets the Semantics cases that a pair binder gives a body (SPEC 8.15.2): its admitted set, or each of the nine where the premises leave the
    /// set empty, so a body always has cases. Whoever lists cases reads it; whoever asks a requirement on the Semantics reads the set
    /// (<see cref="AdmittedSemantics"/>), whose emptiness is the Error of what it asks (8.3.4).</summary>
    /// <param name="whole">The pair's whole Type.</param>
    /// <param name="scope">The scope whose premises apply.</param>
    /// <returns>The cases, never None.</returns>
    internal SemanticsMask BodyCases(BoundType whole, BindingScope scope)
        => CasesOf(this.AdmittedSemantics(whole, scope));

    private static SemanticsMask CasesOf(SemanticsMask admitted) => admitted == SemanticsMask.None ? SemanticsMask.All : admitted;

    // SPEC 8.2.3, 8.3.4: whether a Semantics fact speaks of the pair `whole`: it is about it, or about a Type that `classes` make one with it
    // (SemanticsClasses). Another pair of the class only where its fact leaves it owner alone, so that it is its target: any other head is a compared
    // attribute, which must agree without that identity (PairHead) and says nothing new where it does.
    private static bool SpeaksOf(BoundConstraint fact, BoundType whole, IdentityClasses? classes)
        => SemanticsSubject(fact) is { } subject && (ReferenceEquals(subject, whole) || (SpeaksByClass(fact, subject) && classes?.MakesOne(subject, whole) == true));

    private static bool SpeaksByClass(BoundConstraint fact, BoundType subject) => !subject.IsPairLayer || SemanticsSet(fact) == SemanticsMask.Owner;

    /// <summary>Computes the Semantics set of a premise that has a <see cref="SemanticsSubject"/>: and/or/not intersect, unite and complement.</summary>
    private static SemanticsMask SemanticsSet(BoundConstraint constraint)
        => constraint.Kind switch
        {
            ConstraintKind.Semantics => constraint.Mask,
            ConstraintKind.And => SemanticsSet(constraint.Left!) & SemanticsSet(constraint.Right!),
            ConstraintKind.Or => SemanticsSet(constraint.Left!) | SemanticsSet(constraint.Right!),
            _ => SemanticsMask.All & ~SemanticsSet(constraint.Left!),
        };

    /// <summary>Gets the subject of one clause's proposition (SPEC 8.3): every atom of `T is A or B`, `T is A and B` or `T is not A`
    /// carries the clause's subject and the composite only its operands; an Error or Unresolved atom has none.</summary>
    private static BoundType? ClauseSubject(BoundConstraint constraint)
        => constraint.Kind switch
        {
            ConstraintKind.And or ConstraintKind.Or => ClauseSubject(constraint.Left!) ?? ClauseSubject(constraint.Right!),
            ConstraintKind.Not => ClauseSubject(constraint.Left!),
            _ => constraint.Subject,
        };

    // The declaration a clause pending in Provisional mode leaves pending (BU-151; SPEC 8.6.2: a conformance is Refuted only when every
    // path fails): its own declaration, or for a conditional conformance's target the Type, whose conformances wait on the Contract
    // (SPEC 8.8.1, 8.8.3). A condition is a premise: a proof applying the conformance reads its pending atom as Unknown
    // (CheckConstraints), so it leaves no declaration pending.
    private static DeclarationKoto? PendingDeclaration(IsKoto clause) => clause.Parent switch
    {
        DeclarationKoto declaration => declaration,
        SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: DeclarationKoto type, Operands: [var target, ..] } when ReferenceEquals(target, clause) => type,
        _ => null,
    };

    private static Koto? ProjectionDeclarationOwner(Koto use)
    {
        if ((FunctionSignatureOwner(use) ?? SpecializedBy(use) ?? PropertySignatureOwner(use)) is { } signature)
        {
            return signature;
        }

        var node = use;
        while (node.Parent is { } parent && node is not (FunctionKoto or PropertyKoto))
        {
            if (node is IsKoto clause)
            {
                if (parent is SyntaxFormKoto premises && premises.Parent is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance } conditional && ReferenceEquals(conditional.Operands[1], premises))
                {
                    return conditional.Operands[0];
                }

                if (clause.IsAssociatedConstraint)
                {
                    return parent is ContractKoto ? parent : clause;
                }

                IReadOnlyList<Koto>? constraints = parent switch
                {
                    FunctionKoto function => function.TypeConstraints,
                    DeclarationContainerKoto container when container is ContractKoto || !IsSelfConstraint(clause) => container.ConstraintNodes,
                    _ => null,
                };
                if (constraints is not null)
                {
                    for (var i = 0; i < constraints.Count; i++)
                    {
                        if (ReferenceEquals(clause, constraints[i]))
                        {
                            return parent;
                        }
                    }
                }
            }

            if (parent is DeclarationContainerKoto)
            {
                break;
            }

            node = parent;
        }

        if (node.Parent is StructKoto structure && ReferenceEquals(node, structure.BaseClause))
        {
            return node;
        }

        return node is SyntaxFormKoto { Akind: KotoKind.EnumCase, Parent: EnumKoto enumeration } ? enumeration : null;
    }

    // SPEC 8.3, 8.3.1: the one table of a proof's outcome to its failure. A Proven outcome is no failure: its record is a broken contract.
    private static BindingRequirement ConstraintFailureOf(ConstraintProof proof) => proof switch
    {
        ConstraintProof.Refuted => BindingRequirement.UnsatisfiedConstraint,
        ConstraintProof.Unknown => BindingRequirement.UnprovenConstraint,
        ConstraintProof.Error => BindingRequirement.InvalidConstraint,
        _ => BindingRequirement.Internal,
    };

    // Whether a node is written Type syntax: a Type-syntax node, or a Type application or a rooted name (a form that
    // publishes a Type component) bound to a Type's declaration; one bound to a function is a reference or a callee.
    private static bool IsWrittenType(Koto node) => node is TypeKoto || (node is GenericsKoto or SyntaxFormKoto { TypeComponentCount: > 0 } && HirTables.Symbol(node) is { Kind: BindingSymbolKind.Type });

    // SPEC 8.1.2: the evidence of a pair occurrence failed with a Language cause, decoded from FailTypeRole's Reason (the admitted
    // set); no scope is read. FailTypeRole records only where TypeRoleCauses read the occurrence's pair, so a node
    // without one is a broken contract.
    private static void ReportFormationCause(Koto node, DiagnosticCollection? store, in BindingProblem problem, long reason)
    {
        if (node is not TypeSemanticsKoto { SemanticsParameter: { } name })
        {
            node.ReportIn(store, DiagnosticRequirement.Binding(BindingRequirement.Internal), DiagnosticCode.InternalInvariant_Kd, condition: problem.Condition);
            return;
        }

        var text = new StringBuilder();
        AppendSemantics(text, (SemanticsMask)reason & SemanticsMask.Borrow, " or ");
        node.ReportIn(store, problem.Requirement, problem.Code, evidence: [$"{name} admits {text}, and a borrow needs an outer-Origin slot"], note: "A pair layer stores an outer Origin in its binder's borrow cases, which this occurrence does not name (SPEC 8.1.2)", condition: problem.Condition);
    }

    // The argument a selected call binds a Callable clause's slot with (CallableOriginFailure's ArgumentBinding).
    private Koto? CallableArgument(Koto use, IsKoto clause)
    {
        if (use is not InvocationKoto invocation || this.SelectionOf(invocation) is not { Target.Declaration: FunctionKoto function } plan ||
            HirTables.Constraint(clause)?.Subject is not { Kind: BoundTypeKind.Parameter, Symbol: { } slot })
        {
            return null;
        }

        foreach (var operation in plan.ArgumentOperations)
        {
            if (operation is { Source: { } source, ParameterIndex: >= 0 and var index } && index < function.Parameters.Count &&
                HirTables.TypeOf(function.Parameters[index].Type) is { } pattern && ReferenceEquals(CallableSlotType(pattern, CallSlotOwner(function))?.Symbol, slot))
            {
                return source;
            }
        }

        return null;
    }

    // R7-C3 (B1'; SPEC 8.2.3, 23.1.2; F's C2 rulings 250, 252, 255): the declarations' premise failures reach their fixpoint before the
    // bodies are bound, so no reader records against a premise whose verdict can still change. A premise fails only on a failed fact (its
    // proof, or a projection input of its clause, answers Error); the failed set only grows (FailPremise), at most a round per premise.
    // An unproven input fails no premise: it is its declaration's own requirement, recorded after the bodies with its uses' records
    // (ValidateDeclarationProjectionInputs, which names it). The scopes of the declarations of the ranks lowest to highest (InRanks): their
    // first walk judges each whatever the change signal, which the latest walk, of other ranks, may have set. The document-local ranks'
    // fixpoint follows the bodies that a length in their headers demands (BindDocumentLocalDeclarations, PLAN G2588): such a body's read of
    // such a premise before it is the remaining exception to "before the bodies". True when a round failed something.
    private bool SettlePremiseFailures(BindingMode mode, int lowest, int highest)
    {
        this.environmentsJudged = -1;
        var any = false;
        var failed = this.ValidateConstraintEnvironments(mode, lowest, highest);
        while (mode == BindingMode.Final && (this.FailPremiseInputs() | failed))
        {
            any = true;
            this.ClearCapabilityResults();
            failed = this.ValidateConstraintEnvironments(mode, lowest, highest);
        }

        return any;
    }

    // SPEC 8.2.3, 8.3.3 (DECISIONS Q70): whether the Type that each Contract's scope makes its Self conforms to the Contract, by what the declarations
    // give alone: `Self is C` is a premise there, which ProveConformance would join, and is held pending. Refuted is the Contract's premise error,
    // used or not. Unknown (an abstract Self too) is left to the uses' proofs, and an Error rests on another record. All are asked before one is
    // recorded, so no order of the declarations decides. Once in a pass: a Contract has one rank (HeaderRank). The error is one of the scope's
    // identity premise errors (identityRecorded), recorded beside those of its classes, so the Contract keeps its context
    // (KeepsPremiseErrorContext): its step, which comes later, judges its other premises as in a valid view. `Self is C` is its failed premise,
    // so what asks it in the Contract rests on that record (SpokenVerdict).
    private void JudgeContractSelves(BindingMode mode)
    {
        List<BindingScope>? refuted = null;
        foreach (var shape in this.contractShapes)
        {
            var (contract, scope) = (shape.Symbol, this.scopes[shape.Symbol.Declaration]);
            var self = this.ContractSelfType(contract);
            this.failedCause = null;
            this.BeginProof(scope.Owner);
            this.ConformanceInput(ref self, ref contract, scope);
            if (this.EndProof(this.ConformanceEvidence(self, contract, scope, QuerySite.Nested)) == ConstraintProof.Refuted)
            {
                (refuted ??= new()).Add(scope);
            }
        }

        for (var i = 0; i < refuted?.Count; i++)
        {
            var owner = refuted[i].Owner;
            var site = this.OpenQuerySite(owner);
            _ = this.RecordIdentityPremiseError(refuted[i], mode);
            _ = this.identityRecorded.TryAdd(refuted[i], (this.RecordedFailure(owner) == BindingRequirement.None, false, null, (this.identityClauses.Count, 0)));
            this.RecordConstraint(owner, BindingRequirement.InvalidConstraint, [], BindingState.Invalid);
            var self = this.Proposition(this.ContractSelfType(HirTables.Symbol(owner)!), HirTables.Symbol(owner)!);
            _ = this.AddConstraintFact(refuted[i].Constraints!, self);
            _ = this.FailPremise(refuted[i].Constraints!, self, owner);
            this.CloseQuerySite(site);
        }
    }

    // The running pass's environments, its own modules' scopes (In, PLAN G949 S1-r2), judged before the bodies and again after them only
    // when a judgment's inputs may have changed since the last walk: a judgment acts on an Error, which rests on a failed input or on
    // contradictory evidence that only a failure changes, and every write of either advances
    // the change signal (invalidations), the walk's own included, so the walk runs again when the signal moved since the last one began.
    // The scopes of the declarations of the ranks lowest to highest (InRanks).
    private bool ValidateConstraintEnvironments(BindingMode mode, int lowest, int highest)
    {
        if (this.environmentsJudged == this.invalidations)
        {
            return false;
        }

        this.environmentsJudged = this.invalidations;
        var changed = false;
        foreach (var scope in this.scopes.Values.In(this.pass))
        {
            if (InRanks(HirTables.Symbol(scope.Owner), lowest, highest))
            {
                changed |= this.ValidateConstraintEnvironment(scope, mode);
            }
        }

        return changed;
    }

    // One scope's declared premises at the validation step, Validity's check for one declaration (R7-D2 R-a; SPEC 8.2.3, 8.3.4, 23.1.2):
    // the direction contradictions, the identity premise error in a site frame at the owner and the facts' proofs, then the enclosing
    // scopes' premises in this view until one fails; the contradictions then fail their pairs' own premises. A scope without an environment
    // is not judged. ValidateConstraintEnvironments' walk calls it in the pass's scope order. True when a judged state changed.
    private bool ValidateConstraintEnvironment(BindingScope scope, BindingMode mode)
    {
        if (scope.Constraints is not { } environment)
        {
            return false;
        }

        var changed = false;
        // SPEC 23.1.2 (F's C2 rulings 320, 324): the direction contradictions and the identity premise error (each recorded once per pass:
        // the direction's record, identityRecorded; SPEC 8.2.3, e2-7 R3.2: its one recorder) and the facts'
        // proofs are independent: all are judged on the premises as the step found them, none reading a failure this step records against
        // the owner as its failed context (judgedPart). The contradictions then fail their pairs' own premises alone
        // (FailDirectionPairs); their report site keeps a member from reporting them again (MetInParent), so every check reading no premise
        // of a pair is judged.
        this.judgedPart = this.RecordedFailure(scope.Owner) == BindingRequirement.None ? scope.Owner : null;
        var state = HirTables.State(scope.Owner);
        var contradictions = this.ValidateArithmeticDirections(scope);
        // PLAN G651 a2 (F2, BU-161; IMPL 21.3.2): the identity classes form in a site frame at the owner, the record's node, where none
        // is open, so a Type past the limit formed there is refused at it.
        var site = this.OpenQuerySite(scope.Owner);
        changed |= this.RecordIdentityPremiseError(scope, mode);
        this.CloseQuerySite(site);
        var judged = this.JudgeFacts(scope, environment, environment, mode, ref changed);

        // SPEC 8.2.3 (F's C2 ruling 282, the owner's O-296 (a)): a premise error is reported where the premises causing it first
        // meet. A scope's own premises meet its enclosing scopes' there, so their premises are judged in this view too: a
        // conditional conformance's conditions against its Type's premises (l2). The enclosing premise stays valid in its own scope.
        for (var enclosing = scope.Parent; !judged && enclosing is not null; enclosing = enclosing.Parent)
        {
            if (enclosing.Constraints is { } inherited)
            {
                judged = this.JudgeFacts(scope, environment, inherited, mode, ref changed);
            }
        }

        if (contradictions > 0)
        {
            changed |= this.FailDirectionPairs(contradictions, scope);
        }

        changed |= state != HirTables.State(scope.Owner); // a direction's record, or a limit that a judgment reached (ReadIdentityLimit)
        this.judgedPart = null;
        return changed;
    }

    // The judgment of `facts`' premises in `scope`'s view, in its owner's frame (SPEC 8.2.3, 23.1.2; G2196): each Error premise is a report
    // of the owner's one premise error, with what it rests on: the missing-information part FindConformanceDiagnosticCause publishes, the
    // failed clause that an Error premise is (G1418 r7), or the failed input its proof read (the cause channel). So the premise error is
    // derived exactly when every premise in error rests on another record (BindingReport.Add). A clause is a cause and never a part: the
    // owner keeps its context (KeepsPremiseErrorContext). A premise of the scope's own environment fails with its Error (FailPremise).
    // A premise stands to be judged where the declaration obtains it directly (SPEC 8.2.3; the owner's O-1255 (A)): it is written, or a Contract
    // that a written one names states it (Obtains). One farther away is an Error where a judgment asks both polarities; a class of identical Types
    // reads the positive rows alone, so such an identity used unasked is accepted (UNSETTLED_CODE: no Type meets both sides, nothing calls it).
    // Whether one failed.
    private bool JudgeFacts(BindingScope scope, ConstraintEnvironment environment, ConstraintEnvironment facts, BindingMode mode, ref bool changed)
    {
        var previous = HirTables.State(scope.Owner);
        var failed = false;
        foreach (var fact in facts.Facts)
        {
            if (!facts.Obtains(fact))
            {
                continue;
            }

            if (facts.IsFailed(fact) || this.DerivedFailure(facts, fact) is not null)
            {
                continue; // The premise's own judgment ran once; its state is Failed (here, or at its origin: ruling 282).
            }

            // The environment's judgment is its owner's, the node its record names: the proof runs in the owner's frame.
            this.failedCause = null;
            var frame = this.BeginSite(scope.Owner);
            var proof = this.ProveConstraint(fact, scope, scope.Owner);
            if (proof != ConstraintProof.Error)
            {
                this.EndSite(frame);
                continue;
            }

            changed |= this.FailPremise(environment, fact, scope.Owner); // R7-C3: the premise's own judgment writes its state Failed
            if (!environment.IsFailed(fact) && this.failedCause is PremiseFailure)
            {
                // SPEC 8.2.3 (G2200f, G2202): an enclosing scope's premise whose Error rests on a failed premise's record is that premise's
                // own failure, reported where its premises first met, whose own judgment fails it; this scope's view met nothing, so it
                // neither records nor fails here, whichever is judged first.
                this.TakeFailedCause();
                this.EndSite(frame);
                continue;
            }

            this.RequireConstraintInFrame(scope.Owner, proof, mode, frame, this.FindConformanceDiagnosticCause(scope.Owner, fact) ?? (fact.HasError ? facts.ClauseOf(fact) : null));
            failed = true;
        }

        changed |= previous != HirTables.State(scope.Owner);
        return failed;
    }

    // SPEC 8.3.4 (F's C2/C3 rulings 332, 333): the owner of the premises that empty a pair's admitted set and are an Error there: of the declarations on the chain
    // whose premises, with their enclosing scopes' (AdmittedSemantics only narrows inward), leave it empty, the outermost one that obtains a premise on it
    // directly, its own or an enclosing one's, which JudgeFacts then proves Error, the set's one record; null where the chain admits a case, or where nothing
    // that it obtains asks, so that who asks has the record. Read before that proof runs too (RecordErrorGroups, a definition's bound that a header
    // demands), so a reader names it whatever its state is now; an error path only.
    private Koto? EmptyingOwner(BindingScope scope, BoundType whole)
    {
        Koto? owner = null;
        for (var current = scope; current is not null && (current.Constraints is null || this.AdmittedSemantics(whole, current) == SemanticsMask.None); current = current.Parent)
        {
            if (current.Constraints is not null && ReferenceEquals(this.scopes.GetValueOrDefault(current.Owner), current) && Obtains(current))
            {
                owner = current.Owner;
            }
        }

        return owner;

        bool Obtains(BindingScope? at)
        {
            var (obtained, classes) = (false, this.SemanticsClasses(at!));
            for (; !obtained && at is not null; at = at.Parent)
            {
                obtained = at.Constraints is { } environment && environment.SemanticsFacts.Any(fact => SpeaksOf(fact, whole, classes) && environment.Obtains(fact));
            }

            return obtained;
        }
    }

    private void ValidateDeclarationProjectionInputs(BindingMode mode)
    {
        for (var i = 0; i < this.projectionUses.Count; i++)
        {
            var use = this.projectionUses[i];
            if (ProjectionDeclarationOwner(use.Use) is { } declaration)
            {
                this.failedCause = null; // the input's own check (InputRestsOnLimit)
                var frame = this.BeginSite(declaration); // The proof's reads of other nodes (RequireConstraintInFrame).
                var proof = this.CheckProjectionInputs(use, declaration);
                if (proof == ConstraintProof.Unknown && this.AwaitingHeader(this.ConstraintScope(use.Use)) is not null)
                {
                    _ = this.TakeUnknownFact(); // SPEC 23.1.2: a header that found no original rests on that record; an API signature is proven alone (ValidateApiAccess).
                    this.EndSite(frame);
                }
                else if (!this.InputRestsOnLimit(proof, frame))
                {
                    this.RecordDeclarationInput(use, declaration, proof, mode, frame);
                }
            }
        }
    }

    // SPEC 8.3.3 Limits and Finality, 23.1.2 (O-639 (e) A4-2; ICheckCause's contract): a declaration's projection input is its own check:
    // its writers clear the cause channel before its proof (as JudgeFacts does) and take the cause after it. An input whose proof is Error
    // resting on a reached limit's record, directly or through rests (RestsOnLimit), is that limit's dependent with no record of its own,
    // and the declaration keeps its context (its facts hold with the limited judgment pending, as a declaration whose own failure is its
    // limit refusal, RefusedAt): true, the cause taken and the frame dropped. Read by the input's two writers
    // (ValidateDeclarationProjectionInputs, FailPremiseInputs).
    private bool InputRestsOnLimit(ConstraintProof proof, QuerySite frame)
    {
        if (proof != ConstraintProof.Error || this.failedCause is not { Use: { } cause } || !this.RestsOnLimit(cause))
        {
            return false;
        }

        this.TakeFailedCause();
        this.EndSite(frame);
        return true;
    }

    // The fixpoint's input writer (SettlePremiseFailures, Final): only a premise clause's projection input that answers Error (a failed
    // fact, which fails the premise) is recorded before the bodies; every other input waits for ValidateDeclarationProjectionInputs,
    // after them.
    private bool FailPremiseInputs()
    {
        var changed = false;
        for (var i = 0; i < this.projectionUses.Count; i++)
        {
            var use = this.projectionUses[i];
            if (ProjectionDeclarationOwner(use.Use) is not { } declaration || this.PremiseClause(use.Use, declaration) is null)
            {
                continue;
            }

            this.failedCause = null; // the input's own check (InputRestsOnLimit)
            var frame = this.BeginSite(declaration);
            var proof = this.CheckProjectionInputs(use, declaration);
            if (this.InputRestsOnLimit(proof, frame))
            {
                continue;
            }

            if (proof != ConstraintProof.Error || this.RestsOnCycleOf(declaration))
            {
                this.EndSite(frame);
                continue;
            }

            changed |= this.RecordDeclarationInput(use, declaration, proof, BindingMode.Final, frame);
        }

        return changed;
    }

    // A declaration's projection input `proof` in its frame: the declaration's requirement, what it gives the declaration's environment at
    // Final (FailInput) and, for a conditional conformance, the block's member applicability. A failed premise rests on the
    // declaration's record (FailPremise), so a part that failed its own clause (JudgeOccurrence) gives the declaration one also where the
    // conformance itself is proven. True when a state or a premise changed.
    private bool RecordDeclarationInput((Koto Use, BoundType Type, BindingSymbol Contract, bool Proven) use, Koto declaration, ConstraintProof proof, BindingMode mode, QuerySite frame)
    {
        var state = HirTables.State(declaration);
        var given = proof == ConstraintProof.Error && this.RestsOnCycleOf(declaration) ? ConstraintProof.Unknown : proof;
        bool failed;
        if ((proof != ConstraintProof.Proven || (this.PremiseClause(use.Use, declaration) is { } clause && HirTables.Constraint(clause) is { } premise && this.ConstraintScope(clause).Constraints?.IsFailed(premise) == true)) &&
            (this.failedSignaturePartVisitor ??= new(this)).Find(use.Use, static (binding, node) => binding.FailsAsOccurrence(node) || binding.HasFailureCauses(node)) is { } part)
        {
            this.EndSite(frame);
            failed = this.RequireOutcome(declaration, proof == ConstraintProof.Proven ? ConstraintProof.Refuted : proof, mode, part); // The use's part, judged on its own, states the same requirement.
        }
        else
        {
            failed = this.RequireConstraintInFrame(declaration, proof, mode, frame);
        }

        var changed = mode == BindingMode.Final && this.FailInput(use, declaration, given);
        if (declaration.Parent is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance } conditional)
        {
            if (failed)
            {
                HirTables.WriteClauseFailed((IsKoto)declaration, true); // SPEC 8.8.2 (G1141-B2 W4): the condition's errors are the conformance's own
            }

            // The target owns conformance/Copy evidence; the block owns member applicability.
            this.RequireOutcome(conditional, proof, mode, declaration);
        }

        return changed | (state != HirTables.State(declaration));
    }

    // R7-C3 (F's C2 rulings 252, 255; SPEC 8.2.3, 23.1.2): what a declaration's projection input that is not proven gives its environment
    // at Final. An Error (a failed fact) fails the premise clause it lies in. An Unknown is the declaration's own requirement: it fails no
    // premise and is named (NameUnprovenInput), so a judgment whose proof reads that input rests on the declaration's record and every
    // other judgment is in the remainder. A Refuted input gives nothing beyond its record. True when a premise newly failed.
    private bool FailInput((Koto Use, BoundType Type, BindingSymbol Contract, bool Proven) use, Koto declaration, ConstraintProof proof)
    {
        if (proof is ConstraintProof.Proven or ConstraintProof.Refuted || !this.scopes.TryGetValue(declaration, out var premises) ||
            premises.Constraints is not { } environment)
        {
            return false;
        }

        if (proof == ConstraintProof.Unknown)
        {
            environment.NameUnprovenInput(this.CompletedSubject(use.Use, use.Type), this.CompletedContract(use.Use, use.Contract), declaration);
            this.premiseFailures++; // The Failed state's census (ConstraintEnvironment's contract).
            return false;
        }

        return this.PremiseClause(use.Use, declaration) is { } clause && HirTables.Constraint(clause) is { } premise && this.FailPremise(environment, premise, declaration);
    }

    // Whether a node stands in a clause, below its declaration, that a cycle refused.
    private bool StandsInCycle(Koto node)
    {
        var current = node.Parent;
        while (current is not null and not DeclarationContainerKoto && this.RecordedFailure(current) != BindingRequirement.Cycle)
        {
            current = current.Parent;
        }

        return current is not null and not DeclarationContainerKoto;
    }

    // Whether an input's Error rests on the cycle that `declaration` itself forms, which fails no premise of it (FailRecursive): what the input
    // misses is the declaration's requirement, as an Unknown one is, and no failed fact.
    private bool RestsOnCycleOf(Koto declaration) => ReferenceEquals(this.failedCause?.Use, declaration) && this.RecordedFailure(declaration) == BindingRequirement.Cycle;

    // The premise clause of `declaration` a node lies in, if any (a projection use in a premise's side).
    private IsKoto? PremiseClause(Koto node, Koto declaration)
    {
        for (var current = node; current.Parent is { } parent; current = parent)
        {
            if (current is IsKoto clause && ReferenceEquals(parent, declaration))
            {
                return clause;
            }
        }

        return null;
    }

    private void ValidateExpressionProjectionInputs(BindingMode mode)
    {
        for (var i = 0; i < this.projectionUses.Count; i++)
        {
            var use = this.projectionUses[i];
            ConstraintProof? proof = null;
            Koto? cause = null; // One proof's, for every use it judges.
            for (var node = use.Use; node.Parent is { } parent && parent is not DeclarationKoto; node = parent)
            {
                // Explicit Type syntax can normalize away the constrained qualifier.
                if (parent is InvocationKoto call && ReferenceEquals(node, call.Method))
                {
                    Prove();
                    this.RequireConstraint(call, proof!.Value, mode, cause);
                }
                else if (parent is IsKoto { IsRuntimeTest: true } test && ReferenceEquals(node, test.Right))
                {
                    Prove();
                    this.RequireConstraint(test, proof!.Value, mode, cause);
                    if (proof != ConstraintProof.Proven)
                    {
                        HirTables.WriteRuntimeTest(test, null);
                    }
                }
            }

            void Prove()
            {
                if (proof is null)
                {
                    proof = this.CheckProjectionInputs(use, use.Use);
                    cause = this.TakeFailedCause().Use;
                }
            }
        }
    }

    // SPEC 8.2.3: that the subject of a projection has the Contract. What the subject itself needs, its Constraints and its Origin relations, is owed
    // where it is written, as any written Type's (JudgeOccurrence, StateDomains, DeclarationTypeRoot, AddTypeClauseObligations).
    private ConstraintProof CheckProjectionInputs((Koto Use, BoundType Type, BindingSymbol Contract, bool Proven) use, QuerySite site)
        => use.Proven ? ConstraintProof.Proven : this.ProveProjection(use.Use, this.CompletedSubject(use.Use, use.Type), this.CompletedContract(use.Use, use.Contract), site);

    // SPEC 8.5.1, 23.1.2: that the subject of a written projection has the Contract it names. The projection is a part of each declaration that
    // it stands in (judgedPart), so none of their failures is an input of this proof: `U.(C).X` without `U is C` is reported beside another
    // clause of its function that failed. A base clause that is a cycle by what it names (InheritsItself) is refused for the projection itself, which rests on it.
    private ConstraintProof ProveProjection(Koto use, BoundType type, BindingSymbol contract, QuerySite site)
    {
        this.judgedPart = this.StandsInCycle(use) ? null : use;
        var proof = this.ProveConstraint(type, contract, this.ConstraintScope(use), site);
        this.judgedPart = null;
        return proof;
    }

    private void ValidateClosedTypeConstraints(BindingMode mode)
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is IsKoto pending && HirTables.Constraint(pending) is { HasUnresolved: true } && PendingDeclaration(pending) is { } owner)
            {
                // In the declaration's scope: a conditional target is bound in its Type's, never under the conformance's premises.
                var pendingFrame = this.BeginSite(pending);
                var pendingProof = this.ProveConstraint(HirTables.Constraint(pending)!, this.ConstraintScope(owner), pending);
                if (pendingProof == ConstraintProof.Proven)
                {
                    pendingProof = ConstraintProof.Unknown;
                }

                // The clause, then a conditional conformance between it and its Type, and the declaration: their outcomes are the clause's.
                this.RequireConstraintInFrame(pending, pendingProof, mode, pendingFrame);
                for (Koto? node = pending.Parent; node is not null; node = ReferenceEquals(node, owner) ? null : node.Parent)
                {
                    this.RequireOutcome(node, pendingProof, mode, pending);
                }
            }

            var failed = this.nodes[i] is IsKoto clause && HirTables.State(clause) == BindingState.Invalid ? clause : null;
            if (failed is { Parent: DeclarationContainerKoto implementation } && HirTables.Constraint(failed) is { } failedConstraint && DeclaresConformance(failed) && this.InvalidConstraintRequirement(failedConstraint))
            {
                // An invalid required declaration invalidates the implementing Type.
                // A path-local witness failure must preserve independent conformances.
                // An owner over its failed part (ruling 16 B1 (a)): the Type records its invalid required declaration's code with that
                // declaration, `failed`, as its one input (RecordCopy).
                this.RecordCopy(implementation, failed);
            }

            this.ValidateClosedClause(this.nodes[i], mode);
        }
    }

    // SPEC 8.4.3: a Contract over an ancestor (transitive) that failed or is pending is its dependent. After the declarations' own clauses, so
    // that its state does not depend on the order of the declarations.
    private void ValidateContractAncestors(BindingMode mode)
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is ContractKoto contract && HirTables.Symbol(contract) is { Contract: { } shape })
            {
                if (shape.HasUnresolvedParents)
                {
                    this.RequireUnproven(contract, mode);
                }

                for (var a = 0; a < shape.Ancestors.Count; a++)
                {
                    if (this.InvalidDeclarationContextCause(shape.Ancestors[a].Declaration) is { } read)
                    {
                        this.RecordConstraint(contract, ConstraintProof.Refuted, this.FailedInput(read) is { } input ? [input] : [], BindingState.Invalid);
                        break;
                    }

                    if (UnresolvedTypeDeclarationContext(shape.Ancestors[a].Declaration))
                    {
                        this.RequireUnproven(contract, mode);
                    }
                }
            }
        }
    }

    // Closed conditions are declaration obligations, never assumptions or new conformances (SPEC 6.1.4): the closed part (RolePart's
    // Closed column) of a struct's, enum's or Contract's own clause is proven in the container's scope, in the clause's frame, and the
    // container's outcome is its clause's. Validity's check for one clause of a declaration (R7-D2 R-a); any other node, or a clause
    // with no closed part, is not judged.
    private void ValidateClosedClause(Koto node, BindingMode mode)
    {
        if (node is not IsKoto { Parent: DeclarationContainerKoto container, Left: { } left } clause || HirTables.TypeOf(left) is not { } subject)
        {
            return;
        }

        if (HirTables.Constraint(clause) is not { } constraint ||
            container is not (StructKoto or EnumKoto or ContractKoto) || this.RolePart(clause, constraint, RoleColumn.Closed) is not { } closed)
        {
            return;
        }

        var scope = this.scopes[container];
        var frame = this.BeginSite(clause);
        var proof = CombineProof(this.CheckTypeConstraints(subject, scope, clause), this.ProveConstraint(closed, scope, clause), true);
        this.RequireConstraintInFrame(clause, proof, mode, frame);
        this.RequireOutcome(container, proof, mode, clause); // The owner's outcome is its clause's.
    }

    private void ValidateConstraintUses(BindingMode mode)
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            var node = this.nodes[i];
            if (node is IsKoto { Parent: not ContractKoto } clause && HirTables.Constraint(clause) is { } constraint && HirTables.TypeOf(clause.Left)?.Kind != BoundTypeKind.AssociatedProjection && !(this.copyDeclarations.TryGetValue(clause, out var copy) && copy.Active) && HirTables.Symbol(clause.Left) is not { IsGenericInput: true })
            {
                var frame = this.BeginSite(clause);
                var proof = this.ProveConstraint(constraint, this.ConstraintScope(clause), clause);
                if (!IsSelfConstraint(clause))
                {
                    this.RequireConstraintInFrame(clause, proof, mode, frame, constraint.HasError ? clause : null); // An Error is the clause's own failure, read again.
                }
                else if (this.RequireConformance(clause, proof, mode, frame))
                {
                    HirTables.WriteClauseFailed(clause, true); // SPEC 8.6.3 (G1141-B2 W-n): the clause's proposition, judged as a constraint use
                }
            }

            this.JudgeOccurrence(node, mode);
        }

        // Compact in place: discharging N obligations never performs N list searches/removals.
        var remaining = 0;
        for (var i = 0; i < this.obligations.Count; i++)
        {
            var obligation = this.obligations[i];
            if (obligation.Deadline == BindingDeadline.Definition && this.TypeRoleCauses(obligation, out _) == TypeRoleCause.None)
            {
                this.obligationSet.Remove(new(obligation));
                continue;
            }

            this.obligations[remaining++] = obligation;
        }

        this.obligations.RemoveRange(remaining, this.obligations.Count - remaining);
    }

    // R7-V1c: one judgment per written Type occurrence (JudgedOccurrence), recorded at the Type node it names; a check that recorded at
    // a node first keeps its record. It is a per-pass query (E3e Revision 2), made once (judgedOccurrences), demanded by the first
    // decision that reads the occurrence (FailedPart, at that decision's binding; a base clause's check, RequireBaseClauseConstraints)
    // or by ValidateConstraintUses, whichever comes first.
    // SPEC 8.3.3 (held pending; E3e ruling 20): before the pass's final conformance decision (conformancesDecided) an answer that depends
    // on a judgment held pending (EndAnswer; a program path's Unknown, readsBodyBinding's second source) is no verdict: it is not kept, its
    // frame is dropped with what it read, so it records nothing and nothing rests on it (FailedPart reads the occurrence as not failed),
    // and ValidateConstraintUses judges the occurrence after that decision. From the decision every answer is the verdict.
    private void JudgeOccurrence(Koto node, BindingMode mode)
    {
        if (this.JudgedOccurrence(node) is not { Symbol.Declaration: DeclarationContainerKoto container } type || this.judgedOccurrences.Contains(node))
        {
            return;
        }

        var written = this.OccurrenceTypeNode(node);
        if (this.NamedAliasOf(written) is { } alias)
        {
            // SPEC 18.2.2: a named alias's Type is judged where it is declared, for every binding of a path to it; the use rests on that judgment.
            if (this.RecordedState(written) != BindingState.Invalid && this.FailedTarget(alias) is { } failed)
            {
                this.RestOnPart(written, failed);
                this.RestLayersOnType(node, written);
            }

            return;
        }

        this.judgedOccurrences.Set(node, true);
        var scope = this.ConstraintScope(node);
        var use = this.VerdictUse(written); // A synthesized call's Type is its consumer's verdict (PLAN G214).
        var frame = this.BeginSite(use);
        var mark = this.BeginAnswer();
        var read = this.RegionValuesAt(type, use); // SPEC 15.3.6, 15.4.4: its Origins read at the use, a `let` region as its value.
        Span<BoundOrigin> single = [BoundOrigin.Static];
        var result = this.CheckConstraints(container.ConstraintNodes, new CallSubstitution(container, (BoundType[])type.Components, origins: OccurrenceOrigins(read, single)), scope, use);
        if (result != ConstraintProof.Proven && ProjectionPath(written) is { Parent: MemberAccessKoto projection } path &&
            HirTables.Symbol(projection)?.Kind == BindingSymbolKind.AssociatedType && HirTables.TypeOf(path) is { } self &&
            this.ProveProjection(projection, self, this.BoundContractReference(type), use) == ConstraintProof.Proven)
        {
            result = ConstraintProof.Proven; // SPEC 8.5.2, 8.3.2: a projection's evidence proves its Contract's Constraints, which are not queried again.
        }

        if (result == ConstraintProof.Unknown && written.Parent is IsKoto stating && HirTables.Constraint(stating) is { } stated && this.FailedClauseRead(stating, stated) is { } refused)
        {
            result = this.JoinOrSettle(ConstraintProof.Error, refused, null); // SPEC 8.3.2: the clause itself supplies what its reference requires, but it is refused.
        }

        if (this.EndAnswer(mark, result) && !this.conformancesDecided)
        {
            this.judgedOccurrences.Set(node, false);
            this.EndSite(frame);
            return;
        }

        if (result == ConstraintProof.Unknown && mode == BindingMode.Final && this.InfersConditionOrigin(read, container))
        {
            // PLAN G1418-B1 (SPEC 6.1.4, 15.3.4, 15.3.6): the final Unknown over a condition's Origin slot that the occurrence leaves to
            // its body's inference is judged only after that Origin's solve (ConstructorType, A5): until then the located limit (as
            // Calls' pending effects), not a Proof record. A Refuted or Error verdict keeps its record.
            this.EndSite(frame);
            this.RecordConstraint(written, BindingRequirement.Unsupported, [], BindingState.Invalid);
        }
        else
        {
            this.RequireConstraintInFrame(use, result, mode, frame);
        }

        if (result != ConstraintProof.Proven)
        {
            this.RestLayersOnType(node, written);
        }

        if (HirTables.State(node) == BindingState.Invalid)
        {
            // Invalid type formation in a clause must not remain available as evidence.
            for (var parent = node.Parent; parent is not null; parent = parent.Parent)
            {
                if (parent is IsKoto clause && HirTables.Constraint(clause) is { } fact && scope.Constraints is { } environment)
                {
                    // R7-C3: the clause's own judgment fails its premise; a conformance binding's clause is no premise (not in Facts:
                    // FailPremise does nothing), its failure being its path's state (design-c31b §3 (c)).
                    this.FailPremise(environment, fact, scope.Owner);
                    break;
                }

                if (parent is DeclarationKoto)
                {
                    break;
                }
            }
        }
    }

    // R7-V1c (SPEC 8.3.1, 8.6.3, 23.1.2; F's V1c rulings 3-4): the Type ValidateConstraintUses judges at `node`, or null. A layer that
    // forms its operand's Type (SameTypeOperand) is that operand's occurrence, so the walk judges a written occurrence once: at its
    // outermost such layer with a constructed Type that has clauses. A layer forming another Type, or none (a wrapper whose
    // annotation failed), is not the occurrence below it, which is judged at its own node.
    private BoundType? JudgedOccurrence(Koto node)
        => this.ConstrainedType(node) is { } type && !(node.Parent is { } layer && ReferenceEquals(this.SameTypeOperand(layer), node) && this.ConstrainedType(layer) is not null) ? type : null;

    // R7-V1c (F's V1c ruling 4): the operand of a layer of Type syntax whose formed Type is its one Type component's, by the identity
    // judge (SameCompleteType: a transparent wrapper, parentheses, an explicit `owner/`, a root, any such layer alike),
    // else null; a layer forming another Type (`ref/`, `uniq/`, a pair layer, `T?`) has none.
    private Koto? SameTypeOperand(Koto node)
    {
        var formed = node is TypeKoto or SyntaxFormKoto && node.TypeComponentCount == 1 ? HirTables.TypeOf(node) : null;
        return formed is not null && node.TypeComponent(0) is { } operand && HirTables.TypeOf(operand) is { } type && this.SameCompleteType(formed, type) ? operand : null;
    }

    // The Type node of the occurrence judged at `node`: the operand below every layer that forms its operand's Type.
    private Koto OccurrenceTypeNode(Koto node)
    {
        while (this.SameTypeOperand(node) is { } operand)
        {
            node = operand;
        }

        return node;
    }

    // PLAN G1278 (SPEC 9.7, 9.7.1, 23.1.2; 8.2.3: a struct or enum without Type arguments is a constructed Type too, its Origin slots'
    // input conditions proven at each use, 6.1.4): an instance of a declaration with clauses, its Type arguments all present (its
    // schema's slots, InstanceFormation's arity), is judged once, at its formation site, the node that forms it as its binder publishes
    // (FormedTypeRows: a written occurrence, a `Self` included, or a Dictionary literal, at the occurrence's Type node); a construction
    // that inferred its target's arguments (its qualifier has no row: ConstructionTargetType writes one only for a target with no own
    // parameters) and an Enum acquisition that inferred an own slot or Origin judge what they formed. Every other node holding the Type
    // (a declaration, a read, a call result, a Pattern position, an acquisition) carries it from a site or a call's own proof and is
    // neither judged nor rested.
    private BoundType? ConstrainedType(Koto node)
        => HirTables.TypeOf(node) is { Symbol: { Declaration: DeclarationContainerKoto { ConstraintNodes.Count: not 0 }, Schema: { } schema } } type &&
            type.Components.Count == schema.GenericSlots.Count && FormedTypeRows.Contains(this.OccurrenceTypeNode(node)) ? type : null;

    // PLAN G1418-B1 (SPEC 15.3.4, 15.3.6): whether the occurrence `type` leaves to its body's inference an Origin slot of its declaration
    // `container` (an omitted Origin argument, as a construction qualifier's; or an Inference atom with no value at the use) that a
    // clause's Formed part names (ConditionNames). Per declaration, not per failing clause: where such a slot exists, an Unknown from a
    // Type-argument clause at the occurrence is the limit too, and the program is still rejected.
    private bool InfersConditionOrigin(BoundType type, DeclarationContainerKoto container)
    {
        if (type.Symbol?.Schema is not { Origins: { Count: not 0 } origins })
        {
            return false;
        }

        for (var i = 0; i < origins.Count; i++)
        {
            if (i < type.OriginArguments.Count && type.OriginArguments[i] is { Kind: not OriginKind.Inference })
            {
                continue;
            }

            for (var j = 0; j < container.ConstraintNodes.Count; j++)
            {
                var clause = container.ConstraintNodes[j];
                if (HirTables.Constraint(clause) is { } bound && this.RolePart(clause, bound, RoleColumn.Formed) is { } formed &&
                    this.ConditionNames(formed, origins[i].Origin))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether a condition's Types (its subject, its required Type, its Contract reference, its operands') name `origin` (MentionsOrigin).
    private bool ConditionNames(BoundConstraint? condition, BoundOrigin origin)
        => condition is not null && ((condition.Subject is { } subject && this.MentionsOrigin(subject, origin)) ||
            (condition.RequiredType is { } required && this.MentionsOrigin(required, origin)) ||
            (condition.Contract?.Type is { } reference && this.MentionsOrigin(reference, origin)) ||
            this.ConditionNames(condition.Left, origin) || this.ConditionNames(condition.Right, origin));

    // SPEC 23.1.2 (rule W): the layers of a written Type occurrence from its judged node down to its Type node `written` are that Type;
    // when the Type's judgment leaves it failed or unproven, a layer with no failure of its own rests on it (RestOnPart) or takes its
    // unproven state, so a reader of the declaration's written Type reads a failed Type.
    private void RestLayersOnType(Koto judged, Koto written)
    {
        var state = this.RecordedState(written);
        for (var layer = written; state != BindingState.Resolved && !ReferenceEquals(layer, judged);)
        {
            layer = layer.Parent!;
            if (this.RecordedState(layer) == BindingState.Invalid)
            {
                continue;
            }

            if (state == BindingState.Invalid)
            {
                this.RestOnPart(layer, written);
            }
            else
            {
                this.SetRecordedState(layer, state);
            }
        }
    }

    // SPEC 23.1.2 (rule W; PLAN G464, O-8 (a), E3e rulings 11, 13 to 15, Revision 2): a failed written Type that a use's published
    // decision reads, as the part that decision rests on. One rule: the written Types a decision reads are the written Type syntax
    // under its own syntax (FailedWrittenChild: its children that are written Types, and their written Type components at any depth,
    // FailedPart), an invocation's through its callee (the callee itself when it is a written Type): a call's, a member call's or a
    // reference's explicit Type arguments (SPEC F.5), a constructor's, a Case's or a static member's Type-application qualifier, a
    // runtime test's target (Appendix F's NamedCoreType), a conversion's target (failed for any cause, E3e ruling 15 (b)), and a
    // Property's written Type, its certificate's. The reader finds the failed occurrence under the layers that hold it, so no layer
    // takes a state the occurrence's judgment did not give it (RestLayersOnType) and a declaration's written Type, read by its other
    // readers (a stored Type's Owned proof), keeps them. A written Type node is no decision (its reader decides), nor is a declaration
    // other than a Property. The decision asks it where it is made (BindNode's end, for a use bound in an executable body; a Property's
    // certificate, ValidateProperties), demanding each occurrence's judgment (FailedPart, JudgeOccurrence), so it rests before any reader
    // of it is bound and each reader rests by its own binding (SPEC 23.1.2), with no late rest. A declaration's own syntax (a clause, an
    // associated Type's binding, a declared Property Type) is bound with no body (R4-M101 E1) and asks nothing at its binding: its
    // occurrences' judgments read declaration verdicts decided after the bodies, so ValidateConstraintUses demands them first.
    private Koto? FailedWrittenType(Koto node)
    {
        // A call's written Types are its written callee's; a pinned call has none (DECISIONS R7-M210).
        if (this.RecordedState(node) == BindingState.Invalid || IsWrittenType(node) || node is DeclarationKoto and not PropertyKoto ||
            (node is InvocationKoto invocation ? invocation.Method : node) is not { } syntax)
        {
            return null;
        }

        if (IsWrittenType(syntax))
        {
            return this.FailedPart(syntax);
        }

        var children = this.failedWrittenChild ??= new(this);
        children.Failed = null;
        syntax.VisitChildren(children);
        return children.Failed;
    }

    // The failed node of the written Type syntax `type` heads, itself or one of its written Type components at any depth, as the part a
    // reader rests on: the part it rests on itself, or the node.
    private Koto? FailedPart(Koto type)
    {
        if (this.FailsAsOccurrence(type))
        {
            return this.UnresolvedPart(type) ?? type;
        }

        for (var i = 0; i < type.TypeComponentCount; i++)
        {
            if (type.TypeComponent(i) is var component && IsWrittenType(component) && this.FailedPart(component) is { } failed)
            {
                return failed;
            }
        }

        return null;
    }

    // Whether the written Type `node` failed, its own judgment demanded first (JudgeOccurrence).
    private bool FailsAsOccurrence(Koto node)
    {
        this.JudgeOccurrence(node, this.capabilityMode);
        return this.RecordedState(node) == BindingState.Invalid;
    }

    // SPEC 23.1.2: an unproven Definition obligation records its Language cause, a missing slot, with the binder's admitted set as its
    // Reason (a SemanticsMask), judged here, and keeps an unproven target role of the same occurrence as a separate record; every final
    // check recomputes the causes. The record is numbered beside an earlier one at the use, and a recheck's equal record adds none. The
    // role is a proof in the use's declaration context, so in a failed one (ReadFailedDeclaration) it rests on that declaration's record
    // and keeps none of its own; a Language cause stays the occurrence's own.
    private void FailTypeRole(BindingObligation obligation)
    {
        var causes = this.TypeRoleCauses(obligation, out var admitted);
        if ((causes & TypeRoleCause.Role) != 0 && this.InvalidDeclarationContextCause(obligation.Use) is { } failed)
        {
            causes &= ~TypeRoleCause.Role;
            if (causes == TypeRoleCause.None)
            {
                this.CompleteDependent(obligation.Use, failed);
                return;
            }
        }

        if ((causes & TypeRoleCause.MissingSlot) == 0)
        {
            this.RecordFirst(obligation.Use, BindingRequirement.UnprovenConstraint);
            return;
        }

        this.formationCauses[obligation.Use] = causes;
        this.RecordNumbered(obligation.Use, BindingRequirement.MissingOrigin, [new(ProblemFactKind.Reason, SourceRef.Of(obligation.Use), (long)admitted)]);

        if ((causes & TypeRoleCause.Role) != 0)
        {
            this.Record(obligation.Use, BindingRequirement.UnprovenConstraint, []);
        }
    }

    // SPEC 23.1.2: the written Type a failed check read whose formation failed only after it, at the Definition deadline: an associated Type
    // clause's specified Type, whose Origins its formation left open, and a Field's that a call or fit reads (UnformedFieldRead).
    private Koto? UnformedInput(Koto node) => this.RecordedFailure(node) switch
    {
        BindingRequirement.InvalidOrigin when node is IsKoto { IsAssociatedConstraint: true, Right: { } specified } => this.formationCauses.ContainsKey(specified) ? specified : null,
        BindingRequirement.NoApplicableCandidate or BindingRequirement.TypeMismatch => this.UnformedFieldRead(node),
        _ => null,
    };

    // The declared pair occurrence, failed with a Language cause, of a Field that a call or fit reads: the Field's Type is what the read
    // could not use.
    private Koto? UnformedFieldRead(Koto node)
    {
        var causes = this.formationCauses.Values.In(this.pass);
        if (node is InvocationKoto call)
        {
            for (var i = 0; i < call.ArgumentNodes.Count; i++)
            {
                if (FieldOccurrence(call.ArgumentNodes[i], causes) is { } argument)
                {
                    return argument;
                }
            }

            return null;
        }

        return FieldOccurrence(node, causes);

        // The failed occurrence whose nearest enclosing declaration is the Field or property that the member read selects.
        static Koto? FieldOccurrence(Koto read, FamilyRows<TypeRoleCause> causes)
        {
            if (KotoHelper.UnwrapParentheses(read) is not MemberAccessKoto access || HirTables.Symbol(access) is not { Declaration: { } member })
            {
                return null;
            }

            while (causes.MoveNext())
            {
                var cause = causes.Node;
                for (var at = cause.Parent; at is not null; at = at.Parent)
                {
                    if (ReferenceEquals(at, member))
                    {
                        return cause;
                    }

                    if (at is DeclarationKoto)
                    {
                        break;
                    }
                }
            }

            return null;
        }
    }

    // The constraint family's one recorder (SPEC 8.3, 23.1.2; R7-E3 E3b delta 2.3): a proof's outcome at a use, through the one mapping
    // (ConstraintFailureOf), with the facts its caller built, a problem of its own beside any other of the use, numbered as
    // RecordNumbered's; one found again is its first (BindingReport.Condition), with its causes (BindingReport.Add). Its callers: RequireConstraint's Refuted arm, FailUnprovenConstraint's fact-less
    // branch, FailConstraint's record and a requirement's named cause (Constraints.Requirements), Enums', Specializations' and
    // FailIterationSubject's outcomes, FunctionReferences' fact-less pending proof and its Error without a held cause, a Pattern Type's
    // check and recheck (Patterns), a construction's late Type formation (Enums; R7-E3 E3c-2), the Owned conversion's record (RecordOwned
    // through RecordErasure) and the Callable Origin-only record of FailUnprovenConstraint's Callable branch and FailCallableSelection
    // (RecordCallableConstraint; R7-E4 E4e), and the limit of a proof at its use (FailUnprovenConstraint, JudgeOccurrence, JudgeConformancePath,
    // PublishNeededLimits; RecordErasure's).
    // FailClauseRecord records always (E2-5b) but at a use that already holds its judged proposition (G1782).
    // CheckConformance's RecordRefuted records always beside the check's own record (S1 C1).
    // `state` is the record's (Invalid, or Unresolved where a later pass may resolve it), passed unchanged to the adder.
    // An Error without a fact rests on what its proof read as failed (TakeFailedCause).
    private BoundType? RecordConstraint(Koto use, ConstraintProof proof, ReadOnlySpan<ProblemFact> facts, BindingState state)
        => proof == ConstraintProof.Error && facts.IsEmpty && this.TakeFailedCause().Use is { } read
            ? this.RecordConstraint(use, ConstraintFailureOf(proof), [this.Cause(read)], state)
            : this.RecordConstraint(use, ConstraintFailureOf(proof), facts, state);

    // The rule above for a failure already mapped (an erasure's Owned record, RecordErasure).
    private BoundType? RecordConstraint(Koto use, BindingRequirement failure, ReadOnlySpan<ProblemFact> facts, BindingState state)
        => this.AddProblem(use, failure, facts, this.NumberOf(use, failure, facts), state);

    // SPEC 23.1.2: the outcome of a proof at an owner whose failed part it judged: the part's requirement again, resting on the part and, for an
    // Error, on what the proof read as failed (TakeFailedCause). True where it failed the owner, as RequireConstraint's.
    private bool RequireOutcome(Koto owner, ConstraintProof proof, BindingMode mode, Koto part)
    {
        if (ReferenceEquals(owner, part))
        {
            return this.RequireConstraint(owner, proof, mode); // The owner states the requirement itself (a base clause that is its Type's Name).
        }

        if (proof == ConstraintProof.Unknown && mode != BindingMode.Final)
        {
            this.RequireUnproven(owner, mode);
            return false;
        }

        if (this.ProofRestsOnLimit(owner, proof))
        {
            return false;
        }

        if (proof != ConstraintProof.Proven)
        {
            var read = proof == ConstraintProof.Error ? this.TakeFailedCause().Use : null;
            this.RecordConstraint(owner, proof, read is null || ReferenceEquals(read, part) ? [this.Cause(part)] : [this.Cause(part), this.Cause(read)], BindingState.Invalid);
        }

        return proof != ConstraintProof.Proven;
    }

    // The one table of a proof at a use: Error is FailConstraint's record (with its cause), unless it rests on a limit's
    // record (ProofRestsOnLimit: the use is that record's dependent, SPEC 23.1.2; R7-C6 a, F's C8 ruling 9 C1), Refuted and the final
    // Unknown the constraint family's (RecordConstraint), the provisional Unknown RequireUnproven's. `proposition`: the caller's
    // proposition, kept as the record's Constraint fact (the erasure's `S is Owned`, SPEC 15.2.3); none for a use whose proposition is
    // its own clauses. True where it failed the use (the Error arm not resting on a limit, the Refuted arm, the final Unknown arm), which a
    // conformance clause's writers read (HirTables.ClauseFailed, G1141-B2); the other callers ignore it.
    private bool RequireConstraint(Koto use, ConstraintProof proof, BindingMode mode, Koto? diagnosticCause = null, BoundConstraint? proposition = null)
    {
        if (proof == ConstraintProof.Error && diagnosticCause is null && this.ProofRestsOnLimit(use, proof))
        {
            return false;
        }

        if (proof == ConstraintProof.Error)
        {
            var cause = diagnosticCause ?? this.TakeFailedCause().Use;
            if (cause is null && this.HoldsLimit(use))
            {
                return true; // SPEC 8.3.3 Limits: a limit refused at the use while it was judged (RefuseHeight) names no cause.
            }

            this.FailConstraint(use, cause);
            return true;
        }
        else if (proof == ConstraintProof.Refuted)
        {
            this.RecordConstraint(use, proof, proposition is null ? [] : [this.PropositionFact(use, proposition)], BindingState.Invalid);
            return true;
        }
        else if (proof == ConstraintProof.Unknown && mode == BindingMode.Final)
        {
            this.FailUnprovenConstraint(use, this.TakeUnknownFact(), BindingState.Invalid, proposition);
            return true;
        }
        else if (proof == ConstraintProof.Unknown)
        {
            this.RequireUnproven(use, mode); // The provisional pass leaves the U fact to the next judgment.
        }

        return false;
    }

    // SPEC 8.6.1, 8.9.2, 23.1.2: a conformance's outcome at its use (its clause, the base clause that inherits it, or a projection), in the
    // use's frame. A failure its judgment recorded there (a closed Contract, its implementation, an agreement, an earlier round's outcome,
    // which failed the owner that this round reads) is a same-node input (DECISIONS R7-M243): that record stands. A Duplicate compares two
    // clauses, so it explains only an Unknown: two colliding clauses leave no conformance to select (ResolveConformance). A limit is
    // RequireConstraint's.
    private bool RequireConformance(Koto use, ConstraintProof proof, BindingMode mode, QuerySite frame)
    {
        for (var i = proof == ConstraintProof.Proven ? -1 : this.FirstProblem(use); i >= 0; i = this.report.Next(i))
        {
            var problem = this.report.Problem(i);
            if (!IsResource(problem.Code) && (proof == ConstraintProof.Unknown || problem.Requirement != DiagnosticRequirement.Binding(BindingRequirement.Duplicate)))
            {
                this.EndSite(frame);
                return true;
            }
        }

        return this.RequireConstraintInFrame(use, proof, mode, frame);
    }

    // A caller's proposition as its record's Constraint fact, sited at the use.
    private ProblemFact PropositionFact(Koto use, BoundConstraint proposition)
        => new(ProblemFactKind.Constraint, this.FactSite(use), this.report.Keep(proposition));

    // SPEC 23.1.2: the outcome of a validation pass's proof at a use, inside the use's frame (opened before the proof): the use's record
    // names what the proof read as failed.
    private bool RequireConstraintInFrame(Koto use, ConstraintProof proof, BindingMode mode, QuerySite frame, Koto? diagnosticCause = null)
    {
        var failed = this.RequireConstraint(use, proof, mode, diagnosticCause);
        this.EndSite(frame);
        return failed;
    }

    // An Unknown Constraint that no judgment of its own proved (an unresolved parent; r2-6, BU's P1) takes no proof's fact: the final
    // pass records the Constraint alone; the provisional pass, which can gain bindings/conformance evidence across the Mod boundary,
    // only marks the use unresolved.
    private void RequireUnproven(Koto use, BindingMode mode)
    {
        if (mode == BindingMode.Final)
        {
            this.FailUnprovenConstraint(use, null, BindingState.Invalid);
        }
        else if (HirTables.State(use) != BindingState.Invalid)
        {
            HirTables.WriteState(use, BindingState.Unresolved);
        }
    }

    // The one record of a Constraint proven Unknown (census #25): with the U fact its judgment left (TakeUnknownFact), the clause and its
    // comparison's failing condition (design-r2 Amendments 4 and 5), or the located Unsupported_Kd where the comparison is a limit; without
    // one, the constraint family's record (RecordConstraint) with the caller's proposition if any; a foreign fact is a broken contract.
    // RequireConstraint, RequireUnproven and the direct sites that settle a clause list themselves (Enums, Specializations) record through it.
    private BoundType? FailUnprovenConstraint(Koto use, CallableUnknown? fact, BindingState state, BoundConstraint? proposition = null)
    {
        if (!this.OwnFrame(use, fact?.Epoch) || this.HoldsLimit(use))
        {
            return null; // SPEC 8.3.3 Limits, 23.1.1: a reached limit at the use explains its Unknown.
        }

        if (fact?.Failure.Kind == ComparisonFailureKind.Limit)
        {
            return this.RecordConstraint(use, BindingRequirement.Unsupported, [], state);
        }

        if (fact is not { Clause: { } clause } || !fact.Failure.IsCondition)
        {
            return this.RecordConstraint(use, ConstraintProof.Unknown, proposition is null ? [] : [this.PropositionFact(use, proposition)], state);
        }

        var at = this.CallableArgument(use, clause) ?? use; // Located as the trial locates it (CallableOriginFailure).
        return this.RecordCallableConstraint(use, new(clause, fact.Proposition, this.ContractFact(at, fact.Failure, use)), state);
    }

    // A proof of a proposition from `site` (QuerySite; PLAN G651 a1), settled where it is no longer combined (EndProof).
    private ConstraintProof ProveConstraint(BoundConstraint proposition, BindingScope scope, QuerySite site)
    {
        this.BeginProof(site);
        return this.EndProof(this.ProveProposition(proposition, scope));
    }

    // The same for the proposition "`subject` is `contract`", formed in this one place where the caller does not keep it (Proposition).
    private ConstraintProof ProveConstraint(BoundType subject, BindingSymbol contract, BindingScope scope, QuerySite site)
        => this.ProveConstraint(this.Proposition(subject, contract), scope, site);

    // SPEC 23.1.1: each conformance limit a failing check rested on, reported once at its location: an inherited conformance limited by
    // OCC-X at the derived Type's base clause (an explicit one was reported at its declaration, ValidateConformances). Runs in
    // Binding.Check's Final prologue, before the summaries' sites (FailNeededSites) and the derived uses resting on either (BU-76).
    private void PublishNeededLimits()
    {
        for (var i = 0; i < this.impls.InPass.Paths.Count; i++)
        {
            if (this.impls.InPass.Paths[i] is { Needed: true } path)
            {
                this.RecordConstraint(path.Use, BindingRequirement.Unsupported, [], BindingState.Invalid);
            }
        }
    }

    // SPEC 8.1.1, 8.1.2, 8.7.3: the independent causes for which a Type occurrence's role or pair formation is not proven, None when
    // it is. A missing outer-Origin slot under an admitted borrow is a Language cause; a target that is not proven a value Type or an
    // Object Target is a Proof cause, judged separately.
    private TypeRoleCause TypeRoleCauses(BindingObligation obligation, out SemanticsMask admitted)
    {
        admitted = SemanticsMask.None;
        if (obligation.Type is not { } type)
        {
            return TypeRoleCause.Role;
        }

        var scope = this.ConstraintScope(obligation.Use);
        var objectTarget = obligation.Use is TypeSemanticsKoto { Type: not null, SemanticsKind: SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc or SemanticsKind.ObjRef or SemanticsKind.ObjUniq };
        if (obligation.Kind == BindingObligationKind.TypeRole)
        {
            return this.HasValueRole(type, scope, obligation.Use, objectTarget) ? TypeRoleCause.None : TypeRoleCause.Role;
        }

        if (obligation.Kind != BindingObligationKind.TypeFormation ||
            obligation.Use is not TypeSemanticsKoto { SemanticsParameter: not null } application || HirTables.TypeOf(application) is not { } applied || HirTables.Symbol(application)?.Pair?.WholeType is not { } whole)
        {
            return TypeRoleCause.Role;
        }

        // SPEC 8.1.1, 8.1.2: every admitted Semantics of `s` must form a valid Type with `U`; object-family bindings additionally need `U`
        // to be an Object Target.
        admitted = this.BodyCases(whole, scope);
        const SemanticsMask objectFamily = SemanticsMask.Object | SemanticsMask.ObjectBorrow;
        var causes = TypeRoleCause.None;
        if (application.OriginExpression is not null || (applied.Kind == BoundTypeKind.SemanticsApplication && applied.Origin is not null))
        {
            // SPEC 8.1.2: an outer-Origin slot, written or recorded for a direct input, is active only for the admitted borrow
            // bindings and contributes nothing for the others.
            if (!(applied.Kind == BoundTypeKind.Parameter || (admitted & ~objectFamily) == 0 || this.HasValueRole(type, scope, obligation.Use, false)) ||
                ((admitted & objectFamily) != 0 && !this.HasValueRole(type, scope, obligation.Use, true)))
            {
                causes |= TypeRoleCause.Role;
            }

            return causes;
        }

        // Without an Origin slot, no borrow binding can be admitted; owning objects need no Origin.
        if ((admitted & SemanticsMask.Borrow) != 0)
        {
            causes |= TypeRoleCause.MissingSlot;
        }

        if (((admitted & SemanticsMask.Object) != 0 && !this.HasValueRole(type, scope, obligation.Use, true)) ||
            ((admitted & (SemanticsMask.Owner | SemanticsMask.Raw)) != 0 && !this.HasValueRole(type, scope, obligation.Use, false)))
        {
            causes |= TypeRoleCause.Role;
        }

        return causes;
    }

    /// <summary>Decides the value-Type role of a generic target, or its Object Target role (SPEC 8.7.3).</summary>
    private bool HasValueRole(BoundType type, BindingScope scope, QuerySite site, bool objectTarget)
    {
        if (objectTarget)
        {
            // A determined Core is judged directly and shallowly, even with unbound Type arguments.
            if (type.Kind is BoundTypeKind.Nominal or BoundTypeKind.Constructed && type.Symbol?.Declaration is StructKoto or EnumKoto)
            {
                return type.Symbol?.ObjectPayloadOptOut is null;
            }

            if (this.ProveConstraint(type, this.Library.ObjectPayload, scope, site) == ConstraintProof.Proven)
            {
                return true;
            }

            // Pair evidence: the caller's valid `s/T` already establishes the target when `s` is object-family.
            if (type.Kind == BoundTypeKind.TargetProjection && type.Symbol?.WholeType is { } pair && this.HasSemanticsRole(pair, SemanticsMask.Object | SemanticsMask.ObjectBorrow, scope))
            {
                return true;
            }
        }
        else if (type.Kind != BoundTypeKind.TargetProjection)
        {
            // SPEC 8.1.1, 8.5.1: only a pair's target needs evidence; an associated Type denotes a complete Type, as every other one does.
            return true;
        }
        else if (this.ProveConstraint(type, this.Library.ObjectPayload, scope, site) == ConstraintProof.Proven)
        {
            // SPEC 8.7.3: ObjectPayload proves the pair's target a complete owner value Type.
            return true;
        }
        else if (type.Symbol?.WholeType is { } whole && this.HasSemanticsRole(whole, SemanticsMask.Owner | SemanticsMask.ValueBorrow | SemanticsMask.Raw, scope))
        {
            return true;
        }

        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var fact in environment.Facts)
            {
                if (fact.Kind == ConstraintKind.TypeIdentity && this.FactAt(fact, type) is { RequiredType: { } required } && required.Kind is not (BoundTypeKind.Parameter or BoundTypeKind.TargetProjection or BoundTypeKind.AssociatedProjection or BoundTypeKind.SemanticsApplication) && (!objectTarget || (required.Kind is BoundTypeKind.Nominal or BoundTypeKind.Constructed && required.Symbol?.Declaration is StructKoto or EnumKoto && required.Symbol.ObjectPayloadOptOut is null)) && this.ProveConstraint(fact, scope, site) == ConstraintProof.Proven)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Tests whether the admitted set of a Semantics binding is contained in <paramref name="allowed"/> (SPEC 8.3).</summary>
    private bool HasSemanticsRole(BoundType whole, SemanticsMask allowed, BindingScope scope)
    {
        var admitted = this.AdmittedSemantics(whole, scope);
        return admitted != SemanticsMask.None && (admitted & ~allowed) == 0;
    }

    /// <summary>The `formationCauses` family's one accessor (DECISIONS BU-220): a kept family, the Language causes a pair occurrence's
    /// Definition obligation failed with (FailTypeRole), kept in the occurrence's module's NodeColumns at its SyntaxId (None for none)
    /// and emptied at each Final check's start over the running pass's modules (ProduceFailures; a re-check, CheckBound, recomputes the
    /// causes in the same pass, so a pass stamp cannot stand for the step). Its members keep the names its readers use; Values is d8's
    /// order (ascending id), which UnformedFieldRead's walk reads.</summary>
    private readonly struct FormationCauseRows(Binding binding)
    {
        internal FamilyRows<TypeRoleCause> Values => new(binding, static (table, _) => HirTables.In(table).Families.FormationCauses.Enumerate());

        internal TypeRoleCause this[Koto use]
        {
            get => this.TryGetValue(use, out var causes) ? causes : throw new KeyNotFoundException($"`{use}` has no formation cause in this pass.");
            set => HirTables.Of(use).Families.FormationCauses.Ref(use.SyntaxId) = value;
        }

        internal bool ContainsKey(Koto use) => this.TryGetValue(use, out _);

        internal bool TryGetValue(Koto use, out TypeRoleCause causes)
            => (causes = use.SyntaxOwner is { } table ? HirTables.In(table).Families.FormationCauses.Get(use.SyntaxId) : TypeRoleCause.None) != TypeRoleCause.None;

        // The Final check's step: the running pass's modules lose every row (a pass judges its own obligations only).
        internal void Empty()
        {
            for (var i = 0; i < binding.pass.Count; i++)
            {
                HirTables.In(binding.pass[i].Syntax).Families.FormationCauses.Empty();
            }
        }
    }

    /// <summary>The `judgedOccurrences` family's one accessor (DECISIONS BU-220): a working-state family, the written Type occurrences
    /// JudgeOccurrence judged in the running pass (its per-pass query's memo), a `bool` row in the occurrence's module's NodeColumns at
    /// its SyntaxId. A row of an earlier pass reads none, and the library's rows are released at its freeze (NodeColumns.Freeze).</summary>
    private readonly struct JudgedOccurrenceRows(Binding binding)
    {
        internal void Set(Koto node, bool judged) => HirTables.Of(node).Families.JudgedOccurrences.Ref(node.SyntaxId, binding) = judged;

        internal bool Contains(Koto node) => node.SyntaxOwner is { } table && HirTables.In(table).Families.JudgedOccurrences.Get(node.SyntaxId, binding);
    }

    // FailedWrittenType's walk over one node's children: the first written Type among them that failed or holds a failed written Type
    // component, as the part it rests on (FailedPart). One instance per Binding, reset before each walk.
    private sealed class FailedWrittenChild(Binding binding) : KotoVisitor
    {
        internal Koto? Failed { get; set; }

        public override void Visit(Koto node)
        {
            if (this.Failed is null && IsWrittenType(node))
            {
                this.Failed = binding.FailedPart(node);
            }
        }
    }
}
