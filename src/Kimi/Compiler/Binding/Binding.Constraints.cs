// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 6.1.4's table (ConstraintRole, in its order): what each row's readers ask of it (RolePart). An input condition is formed at a
    // reference and supplied; an implementation requirement supplied; a closed condition judged at its declaration; a conformance or opt-out
    // none of them (its own check); a specification formed.
    private static readonly RoleColumn[] RoleColumns =
        [RoleColumn.Formed | RoleColumn.Supplied, RoleColumn.Supplied, RoleColumn.Closed, RoleColumn.None, RoleColumn.None, RoleColumn.Formed];

    // The compilation's level of the interned constraints (PLAN G949 Stage 2 U4): those interned after the library's seal; the library's
    // are LibraryLayer.Constraints, found first (InternConstraint).
    private readonly Dictionary<ConstraintKey, BoundConstraint> constraints = new();

    private readonly DeferredConstraintRows deferredConstraints;

    // The images of NormalizeProofType's queries (DECISIONS BU-19, BU-64): one outermost call is a query, its scope fixed, so each
    // distinct part is normalized once per query, a projection leaf's ContractType answer included; a call begun inside it (a proof that
    // a leaf's answer runs) is a nested query in its own frame (TypeMemo's contract). A kept answer is the one recomputing it would give:
    // it is a function of the part and of the solver members' answers it reads, each pure or final in the capability phase
    // (Binding.ContractSolver's W1-W8), and no publication of the source states starts inside a query; a reused answer's Completion meets
    // its reader's (NormalizeProofPart).
    private readonly TypeMemo<BoundType, (BoundType Image, Completion Completion)> proofParts = new();

    // The runs of AddConjuncts' readers (AddConstraintFact, AddSupplyRows), each removed by its reader.
    private readonly List<BoundConstraint> conjuncts = new();

    // PLAN G2497: how far each document-local function's Constraints are in their step this pass: 1 once its pass 0 began, 2 once its
    // pass 2 began, 3 once its clauses are bound (BindBodyFunctionConstraints writes it, BindConstraints clears it, UnreachedClause reads
    // it); and the step's functions whose Constraints enter a body, by their index in laterHeaders (EntersBody, the step's second half).
    private readonly Dictionary<BindingSymbol, int> constraintPasses = new();
    private readonly List<int> enteringConstraints = new();
    private ConstraintSyntaxVisitor? constraintSyntaxVisitor;
    private OriginNameWalk? originNameWalk;

    // A clause's pre-binding decisions (DeferredConstraint; the DeferredConstraints column's rows): its binding order, the first pass
    // (None) or after the conformances, or before every other clause as a Semantics premise; and whether its requirement names a
    // non-intrinsic Contract, read only by PairSlotCases' W. Semantics and NamesContract go at R7-D2 d3 with clausesBindable (DECISIONS
    // R7-M372).
    [Flags]
    internal enum ClauseOrder : byte
    {
        None = 0,
        AfterConformances = 1,
        Semantics = 2,
        NamesContract = 4,
    }

    // The scaling rows' measure: the parts NormalizeProofType normalized in this compilation (its walk's visits that missed the memo).
    internal int ProofPartWork { get; private set; }

    /// <summary>Queries a bound proposition using the lexical input constraints at a syntax node.</summary>
    /// <param name="constraint">The proposition produced by this compilation's Binding.</param>
    /// <param name="context">The use site supplying lexical assumptions.</param>
    /// <returns>The four-valued proof result; Unknown is never permission to proceed.</returns>
    public ConstraintProof Prove(BoundConstraint constraint, Koto context)
        => this.ProveConstraint(constraint, this.ConstraintScope(context), context);

    /// <summary>Substitutes declaration slots and queries the result in a caller's lexical environment.</summary>
    /// <param name="constraint">The bound declaration constraint.</param>
    /// <param name="binder">The declaration owning the substituted slots.</param>
    /// <param name="arguments">Complete type arguments in slot order.</param>
    /// <param name="context">The caller's syntax node.</param>
    /// <returns>The proof result after identity-preserving substitution.</returns>
    public ConstraintProof Prove(BoundConstraint constraint, Koto binder, ReadOnlySpan<BoundType?> arguments, Koto context)
        => this.ProveConstraint(this.SubstituteConstraint(constraint, new CallSubstitution(binder, arguments)), this.ConstraintScope(context), context);

    // The scope a node's names and premises are judged in: its nearest enclosing scope, where a match arm's body is in its pattern's
    // scope (SPEC 14.8.2).
    internal BindingScope ConstraintScope(Koto node)
    {
        Koto? child = null;
        for (Koto? current = node; current is not null; child = current, current = current.Parent)
        {
            if (this.ScopeStop(current, child) is { } scope)
            {
                return scope;
            }
        }

        return this.ModuleScope(node);
    }

    // A function declared in an executable body: its Constraints bind after the formations (BindBodyFunctionConstraints), before its header.
    private static bool BodyFunction(FunctionKoto function) => HirTables.Symbol(function) is { } symbol && HeaderRank(symbol) is RootRank or BodyRank;

    private static ConstraintProof NegateProof(ConstraintProof value) => value switch
    {
        ConstraintProof.Proven => ConstraintProof.Refuted,
        ConstraintProof.Refuted => ConstraintProof.Proven,
        _ => value,
    };

    // R7-C2c2 c2-4 (SPEC 8.3.2): the one join of a premise with a judge's closed world, by polarity: a premise is positive evidence,
    // the closed world's Refuted negative, both contradictory evidence (Error). ProveConformance and the capability judge read it.
    private static ConstraintProof PremiseJoin(bool premise, ConstraintProof proof)
        => !premise || proof == ConstraintProof.Error ? proof : proof == ConstraintProof.Refuted ? ConstraintProof.Error : CombineProof(ConstraintProof.Proven, proof, false);

    // SPEC 8.3.3 (an instance repeats no judgment), 6.4.3, 8.8.2: the one reading of a condition in an instance, a Type with no abstract part
    // read after the judgment that proved its use: only a structure that refutes it selects nothing; it holds otherwise. What is
    // left Unknown there is a relation of Origins that the instance does not name (a Function Type's quantifier that the key drops, an
    // Origin of the function around a Closure, DECISIONS R4-M159), which the use proved. It never chooses: a
    // conformance's condition is positive (8.8.1) and tells no two conformances or paths of a Type apart (8.9.1, 8.9.2), and a slot whose
    // premise no use proves, as a negation left Unknown, is one that no call reaches. Readers: the path of a requirement's witness
    // (WitnessPath) and the existence of a virtual slot (VirtualApplicability).
    private static ConstraintProof InstanceProof(ConstraintProof proof) => proof == ConstraintProof.Unknown ? ConstraintProof.Proven : proof;

    // SPEC 8.3.2's connectives (the owner's O-711 (A); DECISIONS R7-M286, Q13 rule W): an Error operand rests on a failure reported
    // elsewhere and is a wildcard, so in a conjunction a Refuted or Unknown operand fails under every repair of it and decides (its own
    // record stays, SPEC 23.1.2); beside a Proven operand, and in a disjunction (a repair could prove it), Error absorbs. The cost (O-711):
    // `not (P and Q)` with P Error and Q Unknown is `not Unknown`, Unknown, a dependent UnprovenConstraint_Kd beside P's record.
    // An operand is a judgment's verdict: a fold's no-evidence marker (a comparison not made because an input gave no verdict, or a path
    // that is no obligation of the fold, such as an unavailable inherited path; that input's own verdict or record carries it) is not an
    // operand: it withholds a Proven after the fold (VerifyConformanceAgreement).
    private static ConstraintProof CombineProof(ConstraintProof left, ConstraintProof right, bool conjunction)
    {
        if (left == ConstraintProof.Error || right == ConstraintProof.Error)
        {
            var other = left == ConstraintProof.Error ? right : left;
            return conjunction && other is ConstraintProof.Refuted or ConstraintProof.Unknown ? other : ConstraintProof.Error;
        }

        var decisive = conjunction ? ConstraintProof.Refuted : ConstraintProof.Proven;
        var both = conjunction ? ConstraintProof.Proven : ConstraintProof.Refuted;
        return left == decisive || right == decisive ? decisive : left == both && right == both ? both : ConstraintProof.Unknown;
    }

    // SPEC 8.3.1, 8.3.2 Conjunction (8.2.3 grounds: conjunction elimination): a supplied constraint is itself and, a conjunction, each
    // conjunct's supply, appended to `into` in that order. The one split of a premise's supply; its readers are the environment's intake
    // (AddConstraintFact) and the walk's item intake (ContractSolver's AddSupplyRows), each over its own run of `conjuncts`, so a
    // reader nested in another appends above it and removes its run before returning.
    private static void AddConjuncts(List<BoundConstraint> into, BoundConstraint constraint)
    {
        into.Add(constraint);
        if (constraint.Kind == ConstraintKind.And)
        {
            AddConjuncts(into, constraint.Left!);
            AddConjuncts(into, constraint.Right!);
        }
    }

    private static bool IsSelfConstraint(IsKoto clause)
        => clause.Left is IdentifierNameKoto { IdentifierName: "Self" };

    // SPEC 7.5, 8.5.2: the base of a subject's projection chain (`T` of `T.(C).X.(D).Y`), below transparent wrappers; the subject itself
    // when it is no projection. Its published symbol is the root of a subject that formed no Type.
    private static Koto SubjectBase(Koto subject)
    {
        var node = UnwrapTransparentType(subject)!;
        while (node is MemberAccessKoto projection)
        {
            node = UnwrapTransparentType(projection.Left)!;
        }

        return node;
    }

    private static bool IsSelfRequirement(BoundConstraint constraint)
        => (constraint.Contract is { } contract && IntrinsicContract.Of(contract.Intrinsic).SelfRequirement) ||
        (constraint.Kind == ConstraintKind.Not && constraint.Left?.Contract?.Intrinsic == IntrinsicKind.ObjectPayload);

    // SPEC 6.1.4 (8.3.1: one condition of a clause's `and` split): the row of `condition`, a condition of the Contract's or Type
    // declaration's clause `clause`; the one selection. The clause's form first: a Contract's `associate` is an implementation requirement
    // in any binding state (its subject `Self.(C).X`); a `Self` clause whose condition names no Contract's Self (a Type declaration's, or one
    // whose subject failed) is a conformance or opt-out, the declaration's own (8.4.3, 8.7.1). Then the condition's inputs (Dependence): the
    // Contract's Self, an implementation requirement; another input, Contract arguments included, an input condition; none, a closed
    // condition (a declaration obligation), or a Type declaration's specification (8.5.1).
    private static ConstraintRole Role(IsKoto clause, BoundConstraint condition)
        => clause.IsAssociatedConstraint && clause.Parent is ContractKoto ? ConstraintRole.ImplementationRequirement
        : (condition.Dependence & ConstraintDependence.ContractSelf) != 0 ? ConstraintRole.ImplementationRequirement
        : IsSelfConstraint(clause) ? (condition.Kind == ConstraintKind.Not ? ConstraintRole.OptOut : ConstraintRole.Conformance)
        : condition.ReadsInput ? ConstraintRole.InputCondition
        : clause.IsAssociatedConstraint ? ConstraintRole.Specification : ConstraintRole.ClosedCondition;

    // J1's one test (R7-C2c2 c2-5c, CC-36 C4): a reading can differ from what is written only through an associated projection in it
    // (`projection`: a constraint's HasAssociatedProjection, or an environment's, any of its facts') or an identity premise in the view
    // (`typeIdentity`: HasTypeIdentity). Its readers: NormalizeProofConstraint's early return, Supply's consult (per environment) and
    // IndexNormalized (per environment, then per fact).
    private static bool ReadingCanDiffer(bool projection, bool typeIdentity) => projection || typeIdentity;

    // A node's clause list, the one BindConstraints' passes bind (they enumerate a function's and a Container's themselves, each kind with
    // its pass filter): a function's or a Container's; none for any other node. The sweep and W read it beside ConditionalPremises, a
    // conditional conformance's premise list (BindConditionalDeclarations').
    private static IReadOnlyList<Koto> ClauseList(Koto node)
        => node is FunctionKoto function ? function.TypeConstraints : node is DeclarationContainerKoto container ? container.ConstraintNodes : [];

    // SPEC 14.8.2: the scope of the arm of `match` whose body is `body`, its pattern's; null when `body` is no arm's body.
    private BindingScope? ArmScope(MatchKoto match, Koto body)
        => KotoHelper.IsSelectionBody(match, body) ? this.scopes.GetValueOrDefault(match.Arms[body.SelectionArm].Pattern) : null;

    // Whether a Type depends on a generic input other than a Contract's Self: its column's Inputs (BoundType.NamedInputs; DECISIONS
    // BU-302), and with `unresolvedProjection` an associated projection among its parts (NamesAssociatedProjection).
    private bool DependentType(BoundType type, bool unresolvedProjection = true)
        => (type.NamedInputs & ConstraintDependence.Inputs) != 0 || (unresolvedProjection && type.NamesAssociatedProjection);

    // SPEC 6.1.4: whether a Type names an input, a Contract's Self included: the fact Role reads (TypeInputs). An absent Type names none.
    // PendingAssociatedType and ProjectionSpecification read it for a projection's subject and Contract reference.
    private bool NamesInputs(BoundType? type) => type is { NamedInputs: not ConstraintDependence.None };

    // SPEC 6.1.4 (BoundConstraint.Dependence): the inputs a proposition's own Types name, joined at insertion from the columns
    // (BoundType.NamedInputs) of its subject, its required Type and its Contract reference (ContractReferenceType, after its Type is
    // tested as SubstituteConstraint does, so an own reference collapsed to its symbol counts its arguments); the constructor joins its
    // operands'.
    private ConstraintDependence TypeInputs(in ConstraintKey key)
        => (key.Subject?.NamedInputs ?? ConstraintDependence.None) | (key.RequiredType?.NamedInputs ?? ConstraintDependence.None) |
            (key.Contract is { Type: not null } contract ? this.ContractReferenceType(contract).NamedInputs : ConstraintDependence.None);

    // SPEC 6.1.4, 8.3.1: the readers' one entry, the conjunction, in order, of the conditions of `clause` in `condition` (requirement
    // precedence splits `and`; `or` and `not` are one condition each) whose row (Role) holds `column`; null when none does, `condition`
    // itself when all do. Formation reads Formed (CheckConstraints), closedness Closed (ValidateClosedTypeConstraints, SourceStates), the
    // supply Supplied (ContractSupply, ClauseHeads, a Type declaration's own premises in BindConstraint).
    private BoundConstraint? RolePart(IsKoto clause, BoundConstraint condition, RoleColumn column)
    {
        if (condition.Kind != ConstraintKind.And)
        {
            return (RoleColumns[(int)Role(clause, condition)] & column) != 0 ? condition : null;
        }

        var left = this.RolePart(clause, condition.Left!, column);
        var right = this.RolePart(clause, condition.Right!, column);
        return left is null || right is null ? left ?? right
            : ReferenceEquals(left, condition.Left) && ReferenceEquals(right, condition.Right) ? condition : this.InternConstraint(new(ConstraintKind.And, left: left, right: right));
    }

    private ConstraintProof JudgeConstraintAtom(BoundConstraint proposition, BindingScope scope)
    {
        var contexts = this.OperandContexts(proposition);
        if (contexts.Invalid)
        {
            return ConstraintProof.Error;
        }

        if (contexts.Unresolved)
        {
            return ConstraintProof.Unknown;
        }

        // PLAN G924 AF-3b v3-A (Binding.OpenSlots; SPEC 10.8 Unbound slots, 8.3.2): an operand holding an open atom is an unbound slot's,
        // so its Constraint is not judged: the prover's one intake guard (UnsolvedSlots keeps a candidate's own Constraints from it).
        if (proposition.Subject is { ContainsOpenSlot: true } || proposition.RequiredType is { ContainsOpenSlot: true })
        {
            return ConstraintProof.Unknown;
        }

        // R7-C2c2 c2-4 (SPEC 8.2.3, 8.3.2; design R1.1): an identity, Callable or Semantics atom is judged on its subject's Member
        // (MemberOf); the Contract and capability judges read it at their own entries (ProveConformance, RequestCapability).
        if (proposition.Kind is ConstraintKind.TypeIdentity or ConstraintKind.Callable or ConstraintKind.Semantics &&
            proposition.Subject is { } held && this.MemberOf(held, scope, out _, out _) is var member && !ReferenceEquals(member, held))
        {
            return this.JudgeConstraintAtom(this.InternConstraint(new(proposition.Kind, member, proposition.RequiredType, proposition.Contract, proposition.Mask)), scope);
        }

        // SPEC 8.2.3 (F's C2/C3 rulings 333, 334): an identity is decided once, by the identity judge. Over a Type with a part in a
        // recorded erroneous class (IdentityPremiseErrorRead) the atom reads the judge's verdict as it is: Refuted where the judge
        // refutes (IdentityRefuted: a known difference, as heads, whatever the class; one erroneous class is no difference), else
        // Unknown, the read being the proof's limit (IdentityProven's ReadIdentityPremiseError), so an answer the valid facts leave open
        // rests on the judge's record (EndProof). The other atom kinds (Callable, Semantics, a Contract or capability) are judged by
        // their own judges, as before.
        if (proposition.Kind == ConstraintKind.TypeIdentity)
        {
            var (subject, required) = (proposition.Subject!, proposition.RequiredType!);
            if (this.IdentityProven(subject, required, scope, out var read))
            {
                return ConstraintProof.Proven;
            }

            if (this.DependentType(subject) || this.DependentType(required))
            {
                // SPEC 8.2.3 (Refuted): two Types whose only inputs are Origins have a known structure, which no Origin is part of, so the judge
                // reads them erased, as the Callable arm's signatures are. A difference of quantification alone, which no instance's key keeps
                // (SPEC 8.10, 8.13.3), stays Unknown.
                if (!subject.VariesByInstance && !required.VariesByInstance && this.IdentityRefuted(this.types.Erase(subject), this.types.Erase(required), scope, out _))
                {
                    return ConstraintProof.Refuted;
                }

                // G1406-11 C-a (SPEC 8.3.3): a Limited reading is refused; an erroneous class reads its error instead (IdentityProven),
                // and its answer reads no table (IdentityRead, G1406-60).
                this.ReadIdentityLimit(null, scope, read);
                return ConstraintProof.Unknown;
            }

            return this.IdentityPremiseErrorRead(scope, subject, required) is not null && !this.IdentityRefuted(subject, required, scope, out _)
                ? ConstraintProof.Unknown : ConstraintProof.Refuted;
        }

        if (proposition.Kind == ConstraintKind.Callable)
        {
            var subject = proposition.Subject!;
            var closure = BoundClosure.Of(subject);
            if (closure is { Signature: null })
            {
                // A Closure value proved Callable has a Signature; a definition without one (a failed slot) is no value (PLAN G1110).
                throw new InvalidOperationException("A Callable subject's Closure definition has no Signature (InternalInvariant; BoundClosure.Of).");
            }

            var signature = this.ClosureSignature(subject) ?? this.FunctionItemSignature(subject) ?? (subject.Kind == BoundTypeKind.Function ? subject : null);
            if (signature is null)
            {
                if (!subject.IsAbstract)
                {
                    return ConstraintProof.Refuted; // SPEC 8.10: a constructed Type of another head is no callable, whatever it holds.
                }

                // G1406-65 12a (i) (SPEC 8.3.3): the judge's own Unknown reads the subject's reading, the one MemberOf formed above (a memo
                // hit: ReadingOf's), on this arm alone; a Limited one is refused.
                this.ReadIdentityLimit(null, scope, HasTypeIdentity(scope) ? this.ClassesOf(scope, [subject], out _) : null);
                return ConstraintProof.Unknown;
            }

            var receiver = closure?.Receiver ?? SemanticsKind.Ref;
            if (!this.permitClosureReceivers && !CallableReceiverFits(receiver, proposition.Mask))
            {
                return ConstraintProof.Refuted;
            }

            // SPEC 15.6.1, 8.3: once the structural part of the whole-contract comparison holds, its Origin part is Proven or Unknown,
            // never Refuted (CallableOriginFailure explains it). A required signature over an open region is decided by the per-call
            // stand-in instead (SPEC 15.3.6, PerCallCallables). A Function Item's Origin conditions, its clauses and result premises, are
            // proven from the required contract and belong to that Origin part (SPEC 15.3.7).
            // The Unknown's comparison failure joins the proof as its U fact (design-r2 Amendment 4).
            ComparisonFailure failure;
            if (subject.Kind is BoundTypeKind.FunctionItem or BoundTypeKind.Closure)
            {
                var owed = this.DefinitionContractFits(subject, proposition.RequiredType!, scope.Owner, null);
                if (owed.Proof == ConstraintProof.Proven)
                {
                    return ConstraintProof.Proven;
                }

                failure = owed.Failure;
            }
            else if (this.CallableSignatureFits(signature, proposition.RequiredType!, scope.Owner, out failure))
            {
                return ConstraintProof.Proven;
            }

            if (!TyCtxt.StorageMatches(proposition.RequiredType, signature) || this.HasOpenOrigin(proposition.RequiredType!))
            {
                // SPEC 8.3.2, 10.7: only a known difference from the required signature, as compatibility compares it (a Never result
                // fits any; Origins by subtyping, 15.6.1, never a difference, so both sides with every Origin static), refutes; a
                // stand-in decides an open region's (PerCallCallables).
                if (TyCtxt.StorageMatches(proposition.RequiredType, signature) ||
                    this.IdentityRefuted(this.types.Erase(this.CompatibleSignature(signature, proposition.RequiredType!)), this.types.Erase(signature), scope, out var read))
                {
                    return ConstraintProof.Refuted;
                }

                this.ReadIdentityLimit(null, scope, read); // G1406-11 C-a: an Unknown over a Limited reading is refused
                return ConstraintProof.Unknown;
            }

            this.ScopeReads.Unknown ??= new(proposition, failure) { Epoch = this.frameEpoch };
            return ConstraintProof.Unknown;
        }

        if (proposition.Kind == ConstraintKind.Semantics)
        {
            var subject = proposition.Subject!;
            if (subject.IsAbstract)
            {
                // SPEC 8.3: a requirement on a Semantics binding is decided by containment of its admitted set.
                var admitted = this.ResultSemantics(subject, scope, QuerySite.Nested);
                return admitted == SemanticsMask.None ? ConstraintProof.Error :
                    (admitted & ~proposition.Mask) == 0 ? ConstraintProof.Proven :
                    (admitted & proposition.Mask) == 0 ? ConstraintProof.Refuted : ConstraintProof.Unknown;
            }

            return proposition.Mask.Contains(subject.Semantics) ? ConstraintProof.Proven : ConstraintProof.Refuted;
        }

        if (proposition.Contract is { } intrinsic && IntrinsicContract.Of(intrinsic.Intrinsic).Judged)
        {
            return this.RequestCapability(proposition.Subject!, intrinsic, scope, QuerySite.Nested);
        }

        // Registration is not verified conformance. In particular, absence is not refutation.
        return proposition.Contract is { } contract ? this.ProveConformance(proposition.Subject!, contract, scope, QuerySite.Nested) : ConstraintProof.Unknown;
    }

    // The one find over the two levels (PassPart.Levels; PLAN G949 Stage 2 U4; C-380 F3 (a)): content in no level is inserted at the
    // open one, so a program's constraint equal to a frozen one is that object.
    private BoundConstraint InternConstraint(ConstraintKey key)
    {
        var levels = PassPart.Interned(this.Library, this.Library.Layer.Constraints, this.constraints);
        if (PassPart.Find(levels, key, out var result) is null)
        {
            result = new(key, this.ContainsAssociatedProjection(key.Subject) || this.ContainsAssociatedProjection(key.RequiredType) || this.ContainsAssociatedProjection(key.Contract?.Type), this.TypeInputs(key));
            levels.Open.Add(key, result);
        }

        return result!;
    }

    // A frozen constraint's negation is set before the seal (D-4, U2b's eager step), so `??` forms only a compilation-level one: a frozen
    // constraint without it would hold a compilation-level object (U4's invariant), the internal-invariant form.
    private BoundConstraint NegateConstraint(BoundConstraint value)
        => value.Kind == ConstraintKind.Not ? value.Left! : value.Negation ?? (value.Negation = this.FormNegation(value));

    private BoundConstraint FormNegation(BoundConstraint value)
        => this.Library.Frozen && this.Library.Layer.Constraints.ContainsKey(ConstraintKey.Of(value))
            ? throw new InvalidOperationException("A frozen constraint has no negation after the library's seal (InternalInvariant; PLAN G949 Stage 2 U4).")
            : this.InternConstraint(new(ConstraintKind.Not, left: value));

    // D-4 (PLAN G949 Stage 2 U2b; C-380 F3 (b) as O-U2-4 narrows it): the library pass forms the negation of every constraint it interned,
    // so no later pass writes a library constraint's Negation (a Not constraint's negation is its operand, never stored). The library's
    // constraints are the layer's level (PLAN G949 Stage 2 U4), the open level during the library pass, so each negation is inserted
    // there before the seal, which the FormNegation refusal rests on.
    private void CompleteNegations()
    {
        foreach (var constraint in this.Library.Layer.Constraints.Values.ToArray())
        {
            _ = this.NegateConstraint(constraint);
        }
    }

    private void BindConstraints()
    {
        this.ResetSourceStates();
        this.constraintPasses.Clear();
        this.bindingConstraintTypes = true;
        this.BindSemanticsPremises();
        // Collect ordinary facts, then complete outer Type/Contract constraints, then P.
        // Dependent function constraints may use P only through their declaration scope.
        for (var pass = 0; pass < 3; pass++)
        {
            if (pass == 2)
            {
                this.BindConditionalDeclarations(true);
            }

            for (var i = 0; i < this.nodes.Count; i++)
            {
                var node = this.nodes[i];
                if (node is FunctionKoto function)
                {
                    if (pass != 1 && function.TypeConstraints.Count != 0 && !BodyFunction(function))
                    {
                        this.BindFunctionConstraints(function, pass); // A body's function's: BindBodyFunctionConstraints.
                    }
                }
                else if (node is DeclarationContainerKoto container && pass != 2)
                {
                    // SPEC 8.4, Appendix D: a Contract declares Type parameters; Contract-owned Origin parameters are not introduced.
                    if (container is ContractKoto && container.OriginNames.Count != 0)
                    {
                        this.Record(container, BindingFailure.InvalidConstraint, []);
                    }

                    for (var j = 0; j < container.ConstraintNodes.Count; j++)
                    {
                        var clause = container.ConstraintNodes[j];
                        if (this.BindsConstraint(clause, this.scopes[container], pass))
                        {
                            this.BindConstraint(clause, this.scopes[container]);
                        }
                    }
                }
            }

            if (pass == 0)
            {
                this.RegisterConformances();
                this.BindCopyDeclarations();
                this.BindConditionalDeclarations(false);
                this.impls.Advance(ImplTable.AdmissionPoint.ConditionalClauses); // Point 2 (rule (a)).
                this.RegisterInheritedConformances();
            }
        }

        this.BindConditionalAssociatedSpecifications();

        // SPEC 8.5.1, 8.5.3: every owner's specifications are its members (Parser.ParseAssociatedTypeItem), a Contract's included.
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is StructKoto or EnumKoto or ContractKoto)
            {
                var owner = (DeclarationContainerKoto)this.nodes[i];
                for (var j = 0; j < owner.Members.Count; j++)
                {
                    if (owner.Members[j] is IsKoto { IsAssociatedConstraint: true } clause)
                    {
                        this.BindAssociatedSpecification(clause, this.scopes[owner]);
                    }
                }
            }
        }

        this.PublishIdentityClauses();
        this.ExpandContractPremises();
        this.PublishSourceStates();
        this.PrepareAssociatedBindings();
        this.impls.Advance(ImplTable.AdmissionPoint.AssociatedBindings); // Point 3 (rule (a)).
        // SPEC 8.3.3: after point 3, where the arguments' normalization exists ("normalized under K's premises": a binding is admitted
        // from here). Uses read the failure through the failed-context read, the states through ValidateConformances' publication.
        this.CheckExpandingRecursion();
        this.bindingConstraintTypes = false;
        this.ValidateConstraintProjectionAccess(0);
    }

    // SPEC 15.3.4, 9.3 (PLAN G2426): a body's functions' Constraints bind with their rank, after the formations are published and before
    // their headers, since a Type in them may name a body local whose declaration then binds in its body (DECISIONS BU-264): BindConstraints'
    // per-function work for those functions, in its own state (bindingConstraintTypes: a clause keeps its projections as written, and the
    // scope's Contract premises are expanded before any use supplies one, ConstraintEnvironment.Declares; PLAN G2437): passes 0 and 2, their
    // scopes' Contract premises (ExpandContractPremises'), what waited for the clauses (ClausesOpen: layer rows and object forms) and their
    // projections' access (ValidateConstraintProjectionAccess'). The functions of laterHeaders are exactly those that BindConstraints leaves
    // out (BodyFunction).
    // SPEC 8.3.3 Finality, 10.1 (PLAN G2497): a demanded body may read any function's Constraints, so the functions whose Constraints enter
    // a body (EntersBody, read before any clause of the step binds) bind after the others: the first half, then the second, each in
    // declaration order with its passes 0 and 2. A first-half Constraint reads no body, so every Constraint a demanded body reads is bound
    // but a second-half one whose pass has not begun (UnreachedClause: the read is a located limit). Then the scopes' premises, and then
    // the rank's headers (BindLaterHeaders).
    private void BindBodyFunctionConstraints(int rank)
    {
        var uses = this.projectionUses.Count;
        (this.bindingConstraintTypes, this.bindingLaterClauses) = (true, true);
        var entering = this.enteringConstraints;
        entering.Clear();
        for (var i = 0; i < this.laterHeaders.Count; i++)
        {
            if (this.laterHeaders[i].Declaration is FunctionKoto { TypeConstraints.Count: not 0 } function && HeaderRank(this.laterHeaders[i]) == rank &&
                this.EntersBody(function))
            {
                entering.Add(i);
            }
        }

        for (var half = 0; half < 2; half++)
        {
            for (var pass = 0; pass < 3; pass += 2)
            {
                var next = 0;
                for (var i = 0; i < this.laterHeaders.Count; i++)
                {
                    var second = next < entering.Count && entering[next] == i;
                    next += second ? 1 : 0;
                    if (second == (half == 1) && this.laterHeaders[i].Declaration is FunctionKoto function && HeaderRank(this.laterHeaders[i]) == rank)
                    {
                        this.constraintPasses[this.laterHeaders[i]] = pass == 0 ? 1 : 2;
                        this.BindFunctionConstraints(function, pass);
                    }
                }
            }
        }

        for (var i = 0; i < this.laterHeaders.Count; i++)
        {
            if (this.laterHeaders[i].Declaration is FunctionKoto { TypeConstraints.Count: not 0 } function && HeaderRank(this.laterHeaders[i]) == rank)
            {
                this.constraintPasses[this.laterHeaders[i]] = 3;
                this.ExpandScopeContractPremises(this.scopes[function]);
            }
        }

        (this.bindingConstraintTypes, this.bindingLaterClauses, this.suppliedRank) = (false, false, rank);
        this.SupplyHeld();
        this.FormDeferredLayers();
        this.VerifyEarlyObjectForms();
        this.ValidateConstraintProjectionAccess(uses);
    }

    // PLAN G2497 (SPEC 15.3.4, 9.3; review-f C1): whether binding a function's Constraints demands an executable body, by
    // FindOriginCandidate's demand edges over OriginTargetOf's answers: an Origin name of a clause finds a body local, a local's set or a
    // literal's environment still to be formed, or an input or set whose Type is not bound yet (its own function's or one around it) and
    // whose written Type's Origin names do so in turn. It demands and writes nothing.
    private bool EntersBody(FunctionKoto function)
    {
        for (var j = 0; j < function.TypeConstraints.Count; j++)
        {
            if (this.NamesEnterBody(function.TypeConstraints[j], this.scopes[function]))
            {
                return true;
            }
        }

        return false;
    }

    // Whether an Origin name written in `syntax` (OriginNameWalk) enters a body when its Type binds in `scope`. A Type whose walk is
    // already open enters none here: that walk decides it.
    private bool NamesEnterBody(Koto syntax, BindingScope scope)
    {
        var walk = this.originNameWalk ??= new(this);
        if (walk.Open.Contains(syntax))
        {
            return false;
        }

        walk.Open.Add(syntax);
        var (outerScope, outerEnters) = (walk.Scope, walk.Enters);
        (walk.Scope, walk.Enters) = (scope, false);
        walk.Visit(syntax);
        var enters = walk.Enters;
        (walk.Scope, walk.Enters) = (outerScope, outerEnters);
        walk.Open.RemoveAt(walk.Open.Count - 1);
        return enters;
    }

    // A written Origin expression's names, by BindOrigin's decomposition (OriginParts): the name an atom reads, at the atom.
    private bool OriginAtomsEnter(Koto expression, BindingScope scope)
        => OriginParts(expression, out var first, out var second, out _) is { } read ? this.OriginNameEnters(read, expression, scope)
            : (first is not null && this.OriginAtomsEnter(first, scope)) || (second is not null && this.OriginAtomsEnter(second, scope));

    // FindOriginCandidate's demand for the name's answer: the environment's formation, the local a local set's name demands, a set's or an
    // input's Type bound now (each written Type's names in turn), a value's declaration (QueryValueType): a local's, and a parameter's
    // header while its Type is unbound, as an input's. A capture is no demand: it exists once its environment formed, which fixed its
    // Type (SPEC 7.7.2, C-1).
    private bool OriginNameEnters(string name, Koto use, BindingScope scope)
    {
        var target = this.OriginTargetOf(name, use, scope);
        return target.Forms is not null || target.Kind switch
        {
            OriginTargetKind.Environment => true,
            OriginTargetKind.Set => target.Symbol is not null || (HirTables.TypeOf(target.Set!) is null && this.NamesEnterBody(target.Set!, target.Scope!)),
            OriginTargetKind.Input => this.InputEnters(target.Scope!, target.Input),
            OriginTargetKind.Value => target.Symbol is { } value && (value.Kind == BindingSymbolKind.Local
                ? !ReferenceEquals(value.Declaration, OriginOwner(use))
                : value.Kind == BindingSymbolKind.Parameter && this.InputEnters(value.Scope, value.Slot)),
            _ => false,
        };
    }

    // Whether input `index` of a scope's owner binds its written Type now (its Type unbound) and that Type's Origin names enter a body.
    private bool InputEnters(BindingScope scope, int index)
        => (uint)index < (uint)InputCount(scope.Owner) && this.BoundInputType(scope.Owner, index) is null && InputType(scope.Owner, index) is { } input &&
            this.NamesEnterBody(input, scope);

    // PLAN G2497's residue (review-f R1 to R3): whether a read of a document-local function's unbound clause comes before the clause's pass
    // (BindsConstraint's: 2 for a clause after the conformances, its DeferredConstraint row) began for its function in its step
    // (constraintPasses). Only a body that a second-half Constraint demands reads such a clause, a second-half function's: the read is its
    // reader's located limit (CheckConstraints). A clause whose pass began is in binding (a cycle keeps its path). Once its function's
    // clauses are bound, only a recovery clause or one that failed with its own record is unbound: any other is a broken contract.
    private bool UnreachedClause(FunctionKoto function, IsKoto clause)
    {
        if (!BodyFunction(function) || IsRecovery(clause, out _) || this.RecordedFailure(clause) != BindingFailure.None)
        {
            return false;
        }

        return this.constraintPasses.GetValueOrDefault(HirTables.Symbol(function)!) switch
        {
            0 => true,
            1 => this.deferredConstraints.TryGetValue(clause, out var order) && (order & ClauseOrder.AfterConformances) != 0,
            2 => false,
            _ => throw new InvalidOperationException($"A Constraint of `{function.Name}` is unbound after its step bound its clauses (InternalInvariant; PLAN G2497)."),
        };
    }

    // A function's Constraint clauses of BindConstraints' pass `pass` (0 or 2).
    private void BindFunctionConstraints(FunctionKoto function, int pass)
    {
        for (var j = 0; j < function.TypeConstraints.Count; j++)
        {
            var clause = (IsKoto)function.TypeConstraints[j];
            if (this.BindsConstraint(clause, this.scopes[function], pass))
            {
                this.BindConstraint(clause, this.scopes[function]);
            }
        }
    }

    // A recovery clause binds in each pass of its list; any other in the first, or in the later one when it waits for the
    // conformances, and a Semantics premise in none (BindSemanticsPremises bound it).
    private bool BindsConstraint(IsKoto clause, BindingScope scope, int pass)
        => IsRecovery(clause, out _) || (this.DeferredConstraint(clause, scope) is var order && (order & ClauseOrder.Semantics) == 0 &&
            ((order & ClauseOrder.AfterConformances) != 0) == (pass != 0));

    // SPEC 8.3, 8.8.1 (DECISIONS R7-M372; removed at R7-D2 d3 with clausesBindable, when a reader demands the premises it reads): the
    // Semantics premises of every clause list the passes bind, a conditional conformance's premise list included, bind before any other
    // clause, so an admitted set read during clause binding (PairSlotCases) holds them whatever the clause order. Every other clause's
    // order is decided on the way, so W reads each NamesContract row before any clause binds; semanticsBound marks the end. A recovery
    // clause keeps the passes' path.
    private void BindSemanticsPremises()
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            var node = this.nodes[i];
            var clauses = ClauseList(node);
            for (var j = 0; j < clauses.Count; j++)
            {
                this.BindSemanticsPremise((IsKoto)clauses[j], this.scopes[node]);
            }

            if (ConditionalPremises(node) is { } premises)
            {
                var scope = this.GetScope(node, this.scopes[node.Parent!]); // BindConditionalDeclarations' conditional scope
                foreach (var premise in premises.Operands)
                {
                    if (premise is IsKoto condition)
                    {
                        this.BindSemanticsPremise(condition, scope);
                    }
                }
            }
        }

        this.semanticsBound = true;
    }

    private void BindSemanticsPremise(IsKoto clause, BindingScope scope)
    {
        if (!IsRecovery(clause, out _) && (this.DeferredConstraint(clause, scope) & ClauseOrder.Semantics) != 0)
        {
            this.BindConstraint(clause, scope);
        }
    }

    // A clause's pre-binding decisions (ClauseOrder), made once per Bind run before any Constraint binds (BindSemanticsPremises asks every
    // clause first). It waits for the conformances when it names an associated projection (SPEC 8.5, 15.3.1), except a conformance
    // declaration (DeclaresConformance): RegisterConformances registers it after pass 0, so it binds in pass 0 (point 1,
    // ImplTable.Reached). It is a Semantics premise when its subject's one lookup (BindConstraintClause's) selects a Semantics parameter;
    // else it names a non-intrinsic Contract when a requirement leaf does (NamesContract), never a conformance declaration, which is no
    // premise. Neither is asked of an associate item (a Contract's, whose scope W refuses) or a recovery clause, whose subject
    // BindConstraintClause never looks up. The query's TypeName lookups publish import and qualifier facts as every lookup does, and a
    // lookup through a base clause not ready yet is an early read (TypeName's note) that VerifyEarlyReads evaluates again, running the
    // declarations once more on a different answer, so the decision cannot disagree with the final names (Binding.BaseLayers).
    private ClauseOrder DeferredConstraint(IsKoto clause, BindingScope scope)
    {
        if (!this.deferredConstraints.TryGetValue(clause, out var order))
        {
            var conformance = DeclaresConformance(clause);
            order = !conformance && (clause.IsAssociatedConstraint || this.ContainsProjection(clause.Left, scope) || this.ContainsProjection(clause.Right, scope))
                ? ClauseOrder.AfterConformances : ClauseOrder.None;
            if (!clause.IsAssociatedConstraint && !IsRecovery(clause, out _))
            {
                order |= this.TypeName(clause.Left, scope)?.Kind == BindingSymbolKind.SemanticsParameter ? ClauseOrder.Semantics
                    : !conformance && this.NamesContract(clause.Right, scope) ? ClauseOrder.NamesContract : ClauseOrder.None;
            }

            this.deferredConstraints.Add(clause, order);
        }

        return order;
    }

    // The NamesContract row's input (ClauseOrder's contract, read by W): whether a requirement names a Contract that is no intrinsic one at
    // a leaf under its operators (a group, not, and, or: BindRequirement's), by BindRequirement's own lookup of the leaf in its Requirement
    // row (NamePath, published once). It says what the clause names, never what it supplies: ContractSupply owns SPEC 8.3.2's supply.
    private bool NamesContract(Koto node, BindingScope scope)
        => node switch
        {
            ParenthesizedKoto group => this.NamesContract(group.Operand, scope),
            UnaryKoto { Akind: KotoKind.Not } not => this.NamesContract(not.Operand, scope),
            BinaryKoto { Akind: KotoKind.And or KotoKind.Or } binary => this.NamesContract(binary.Left, scope) || this.NamesContract(binary.Right, scope),
            _ => this.TypeName(node, scope) is { IsContract: true, Intrinsic: IntrinsicKind.None },
        };

    // SPEC 8.5, 15.3.1: whether a requirement names an associated projection anywhere: a PathSuffix that names no declared Type, under
    // the requirement's operators (a group, not, and, or: BindRequirement's) or in any Type component a Type node publishes. It decides by
    // name lookup over the written Type's components, never by the top node's shape.
    private bool ContainsProjection(Koto node, BindingScope scope)
    {
        switch (node)
        {
            // Each PathSuffix is asked in its position's row (UseRow), the row its Type former reads (R7-N1e2-1R).
            case MemberAccessKoto when this.TypeName(node, scope) is null:
                return true;
            case ParenthesizedKoto group:
                return this.ContainsProjection(group.Operand, scope);
            case UnaryKoto { Akind: KotoKind.Not } not:
                return this.ContainsProjection(not.Operand, scope);
            case BinaryKoto { Akind: KotoKind.And or KotoKind.Or } binary:
                return this.ContainsProjection(binary.Left, scope) || this.ContainsProjection(binary.Right, scope);
        }

        for (var i = 0; i < node.TypeComponentCount; i++)
        {
            if (this.ContainsProjection(node.TypeComponent(i), scope))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 8.2.1 (PLAN G567-a; the owner's O-249 Q2 (a)): whether the path of a subject that bound to no projection writes Type arguments
    // (`W<Z>.Inner`, `A.B<i32>.C`, `::W<Z>.Inner`, `(Outer<Z>{o}).Cell`), read from its syntax; no fact is published for it. Such a path
    // is F.5's ContainerPath in either tree: Names, Type arguments, `::`, `. Name` and `.(C). Name` suffixes and a BoundContainerQualifier's
    // group, each below its transparent wrappers (UnwrapTransparentType, that rule's owner, as SubjectBase reads them). A Core head (F.5)
    // is the base of a projection only, so it or any other node here is a broken contract: the clause's InternalInvariant_Kd, its one
    // record, and no subject, never "writes none".
    private bool WritesTypeArguments(Koto? syntax, IsKoto clause)
    {
        while (true)
        {
            switch (UnwrapTransparentType(syntax))
            {
                case GenericsKoto:
                    return true;
                case IdentifierNameKoto or TypeSemanticsKoto { Type: null }:
                    return false;
                case SyntaxFormKoto { Akind: KotoKind.RootName } rooted:
                    syntax = rooted.Operands[0];
                    break;
                case ParenthesizedTypeKoto group:
                    syntax = group.Type;
                    break;
                case MemberAccessKoto path:
                    if (this.WritesTypeArguments(path.Right, clause))
                    {
                        return true;
                    }

                    syntax = path.Left;
                    break;
                default:
                    this.Fail(clause, BindingFailure.Internal);
                    return true;
            }
        }
    }

    // PLAN G651 a2 (F2, BU-161; IMPL 21.3.2): a clause binds in a site frame at itself where none is open (OpenQuerySite), so a Type past
    // the limit its subject or requirement forms (a Contract reference's instance) is refused at the clause.
    private void BindConstraint(IsKoto clause, BindingScope scope)
    {
        var site = this.OpenQuerySite(clause);
        this.BindConstraintClause(clause, scope);
        this.CloseQuerySite(site);
    }

    private void BindConstraintClause(IsKoto clause, BindingScope scope)
    {
        if (IsRecovery(clause, out _))
        {
            // Every entry path, including conditional premises, depends on the clause's complete syntax.
            HirTables.WriteConstraint(clause, this.InternConstraint(new(ConstraintKind.Error)));
            this.Record(clause, BindingFailure.InvalidConstraint, []);
            if (IsRecovery(clause.Left, out _))
            {
                // A rejected subject (SPEC F.6) supplies none, and the requirement's own records stay (SPEC 23.1.2), as a failed selector's below.
                this.BindRequirement(clause.Right, BoundType.Unit, false, this.NodeScope(clause, scope));
            }

            return;
        }

        if (clause.FormationType is not null && !IsAssociatedRequirement(clause))
        {
            this.Record(clause, BindingFailure.InvalidConstraint, []); // SPEC 8.5: only a requirement may end with a formation Type.
            return;
        }

        var bindingScope = this.NodeScope(clause, scope);
        var subjectProjections = this.projectionUses.Count; // The projection uses the subject's binding registers: from here to subjectEnd.
        var symbol = this.TypeName(clause.Left, bindingScope); // The subject's one lookup (Requirement, SPEC 8.2.1).
        var semantics = symbol?.Kind == BindingSymbolKind.SemanticsParameter;
        var subject = semantics ? symbol!.Pair!.WholeType : this.SubjectType(clause.Left, symbol, bindingScope);
        clause.Left.BoundSymbol = symbol ?? clause.Left.BoundSymbol;
        this.PublishType(clause.Left, subject);
        var subjectEnd = this.projectionUses.Count; // The requirement's own projection uses come after it and stay its own (SPEC 23.1.2).
        // SPEC 23.1.2: a subject that formed no Type because of a failure in it, its own or a part's (the published HasFailureCauses),
        // supplies none: the requirement binds against no subject, and a rejecting verdict rests on the subject.
        var failedSubject = subject is null &&
            (this.RecordedFailure(clause) != BindingFailure.None || this.RecordedState(clause.Left) == BindingState.Invalid || this.HasFailureCauses(clause.Left));
        // Closed subjects are valid in a struct's, an enum's and, Self apart, a Contract's region.
        var closedScope = scope.Owner is StructKoto or EnumKoto || (scope.Owner is ContractKoto && !IsSelfConstraint(clause));
        // A subject that formed nothing for a missing name is pending when a later source can complete it into a subject valid here,
        // as a formed one is below: its root (RootedInput) is the base its projection chain published (SPEC 7.5, 8.8.1: `T.(D).Item`,
        // D missing), and whether it is closed is not known yet, so any subject is pending where closed subjects are valid. A root no
        // source can make an input (`U is Copy` in a function) is decided now.
        var pendingRoot = subject is null ? SubjectBase(clause.Left).BoundSymbol : null;
        var unresolvedSubject = subject is null && this.HasUnresolvedConstraintSyntax(clause.Left) &&
            (RootedInput(pendingRoot is { IsGenericInput: true }, pendingRoot) || closedScope);
        // A failed selector supplies no subject. Check the independent requirement syntax, then discard the provisional
        // proposition; its valid Type or Contract must not become another failure merely because the selector failed.
        var requirement = this.BindRequirement(clause.Right, unresolvedSubject || failedSubject ? BoundType.Unit : subject, semantics, bindingScope);
        if (AssociatedHead(clause) is OriginApplicationKoto && this.HasUnsupportedAssociatedIdentity(requirement))
        {
            this.Fail(clause, BindingFailure.Unsupported, true);
            return;
        }

        if (AssociatedHead(clause) is OriginApplicationKoto && subject?.Symbol is { Kind: BindingSymbolKind.AssociatedType } associated)
        {
            requirement = this.CanonicalAssociatedOrigins(requirement, clause, this.AssociatedParameters(associated.Declaration));
        }

        if (subject is not null && !unresolvedSubject && !failedSubject)
        {
            requirement = this.WithSubject(requirement, subject);
        }

        if (unresolvedSubject && requirement.Kind != ConstraintKind.Error)
        {
            // Validate the available requirement syntax without inventing a subject identity.
            requirement = this.InternConstraint(new(ConstraintKind.Unresolved));
        }

        var root = subject;
        while (root?.Kind == BoundTypeKind.AssociatedProjection)
        {
            root = root.Components[0];
        }

        // `input`: which propositions this declaration's environment holds as its own premises, decided by the subject, the declaration
        // kind and, in a struct or enum, the condition's inputs (Dependence): a generic-input subject, or a projection rooted in a
        // Parameter or target projection; in a struct or enum, a clause on a subject other than `Self` whose condition reads an input,
        // Contract arguments included (ReadsInput), assumed in the definition and proven at each use (SPEC 6.1.4), of which only the
        // supplied part is a premise (`typeInput`, RolePart), a closed conjunct staying a declaration obligation; in a Contract, a `Self`
        // clause with a table Self requirement. A Contract's other premises come from its own supply (ExpandContractPremises), never
        // from here. Closed propositions are independently checked declaration obligations.
        // SPEC 8.7.3, 8.7: inside a Contract, `Self is K` for the table's Self requirements and `Self is not ObjectPayload` are
        // Self-dependent implementation requirements: premises for the Contract's own signatures, derived for every Type
        // that the Contract is available for, and obligations of every conformer.
        var contractSelfClause = scope.Owner is ContractKoto && IsSelfConstraint(clause) && IsSelfRequirement(requirement);
        var typeInput = scope.Owner is StructKoto or EnumKoto && !IsSelfConstraint(clause) && requirement.ReadsInput;
        var input = symbol is { IsGenericInput: true } || (subject?.Kind == BoundTypeKind.AssociatedProjection && root?.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection);
        input |= typeInput || contractSelfClause;
        var closedSubject = closedScope && subject is not null && !this.DependentType(subject, unresolvedProjection: false);
        // SPEC 8.2.1 (PLAN G567-a; the owner's O-249 Q2 (a)): a subject whose path writes Type arguments is one only as an associated-Type
        // projection (`D<Z>.Item`), never as a nested Type reached through them (`W<Z>.Inner`). It reads the bound subject's kind, a
        // projection whose value is known included (`D<i32>.Item`): a later normalization of subject projections keeps reading "is a
        // projection", not the normalized Type.
        var validSubject = subject is not null && (RootedInput(input, root?.Symbol ?? symbol) || closedSubject ||
            (IsSelfConstraint(clause) && scope.Owner is DeclarationContainerKoto and not (GroupKoto or ContractKoto))) &&
            (subject.Kind == BoundTypeKind.AssociatedProjection || !this.WritesTypeArguments(clause.Left, clause));
        if (!validSubject && !unresolvedSubject)
        {
            requirement = this.InternConstraint(new(ConstraintKind.Error));
            if (failedSubject)
            {
                // SPEC 23.1.2: the clause's verdict reads its failed subject directly; the subject's record is the one.
                this.AddPrerequisite(clause, clause.Left);
            }
            else
            {
                // A projection of the formed subject is proved in the environment this verdict makes invalid: it rests on the clause.
                for (var i = subjectProjections; i < subjectEnd; i++)
                {
                    this.AddPendingPrerequisite(this.projectionUses[i].Use, clause);
                }
            }

            this.Record(clause, BindingFailure.InvalidConstraint, []);
        }

        HirTables.WriteConstraint(clause, requirement);
        Complete(clause, BoundType.Boolean);
        if (input || requirement.Kind == ConstraintKind.Error)
        {
            // R7-C3 gate 2: a clause that failed, or holds a recovery, adds its Error fact; the environment writer fails that premise
            // alone (ValidateConstraintEnvironments, FailPremise), so nothing else in the environment reads it.
            var environment = scope.Constraints ??= new();
            var premise = typeInput && requirement.Kind != ConstraintKind.Error ? this.RolePart(clause, requirement, RoleColumn.Supplied)! : requirement;
            this.AddConstraintFact(environment, premise, origin: requirement.Kind == ConstraintKind.Error ? clause : null); // its origin (R7-E5 c1)

            if (requirement.Kind == ConstraintKind.Error && this.RecordedFailure(clause) != BindingFailure.None)
            {
                this.AddPrerequisite(scope.Owner, clause);
            }
        }

        // A subject's root valid here, the one statement for a formed subject and a pending one: an input, and (SPEC 7.5) in a function
        // its own parameter or one of its declaring Type, the Container whose scope the member is declared in (Indexing; a conditional
        // block's member included), never a local function's enclosing function. A closed subject is the other valid subject, where
        // closed subjects are valid (closedScope: never a function).
        bool RootedInput(bool input, BindingSymbol? rootSymbol)
            => input && (scope.Owner is not FunctionKoto member || ReferenceEquals(rootSymbol?.Scope, scope) ||
                (rootSymbol?.Scope is { Owner: DeclarationContainerKoto } declaring && ReferenceEquals(declaring, member.BoundSymbol?.Scope)));

        // Self clauses remain implementation obligations, never assumptions.
    }

    // R7-C3 (F's C2 rulings 272-273; PLAN G2437 B7): each failed atom of a requirement's conjunction, the whole requirement included, keeps
    // the clause's bound subject, so each failed fact the environment holds of the clause (AddConjuncts) is a premise of that subject, which
    // every judgment of it consults (the rows, RowKinds). An atom under `not` or `or` is no fact of its own and stays as bound.
    private BoundConstraint WithSubject(BoundConstraint requirement, BoundType subject) => requirement switch
    {
        { Kind: ConstraintKind.Error, Subject: null } => this.InternConstraint(new(ConstraintKind.Error, subject)),
        { Kind: ConstraintKind.And, Left: { } left, Right: { } right } when this.WithSubject(left, subject) is var l && this.WithSubject(right, subject) is var r &&
            (!ReferenceEquals(l, left) || !ReferenceEquals(r, right)) => this.InternConstraint(new(ConstraintKind.And, left: l, right: r)),
        _ => requirement,
    };

    // Adds a fact and its conjuncts; true when one of them is an Error. BindConstraints and BindAssociatedSpecification name their clause
    // as the environment's failed node. The witness scope (ContractMatching), an inherited path's scope (InheritedConformances) and a Contract's premises
    // (ContractSolver) can add one too, a failed clause's Error passed through or a null substitution, and name no node, so such an
    // environment stays valid (PLAN G651's open item).
    private bool AddConstraintFact(ConstraintEnvironment environment, BoundConstraint fact, BindingSymbol? source = null, IsKoto? origin = null)
    {
        if (fact.HasUnresolved)
        {
            return false;
        }

        var start = this.conjuncts.Count;
        AddConjuncts(this.conjuncts, fact);
        var error = false;
        for (var i = start; i < this.conjuncts.Count; i++)
        {
            environment.Add(this.conjuncts[i], source, origin);
            error |= this.conjuncts[i].Kind == ConstraintKind.Error;
        }

        this.conjuncts.RemoveRange(start, this.conjuncts.Count - start);
        return error;
    }

    private ConstraintProof ProveProposition(BoundConstraint proposition, BindingScope scope)
    {
        var normalized = this.NormalizeProofConstraint(proposition, scope, out _);

        // SPEC 8.3.3 Limits, 23.1.2 (O-639 (e) A4-2; the owner's O-690 (a), O-691 (a); DECISIONS R7-M233, R7-M275): an atom
        // whose normalized part ContractTypes left unresolved on a record (a rested projection, or a Language rest in its column: a Failed
        // specification's Rest, a rested selection) reads that failed input as its proof's limit (ContractRestRead), as a judgment reads an
        // erroneous class (ReadIdentityPremiseError): an answer the valid facts leave open rests on its record (EndProof: Error, recording
        // nothing of its own), and an answer they decide stands (a premise is proven by its own assumption, so its declaration fails
        // through its input, never as its own premise error: KeepsPremiseErrorContext). The proposition stays as written for every other
        // reader (its capability key, the assumptions that meet it).
        if (normalized.Subject is not null && (this.ContractRestRead(scope, normalized.Subject, normalized.RequiredType) ??
            (normalized.Contract is { } contract && IsBoundContractReference(contract) ? this.ContractRestRead(scope, contract.Type, null) : null)) is { } rest)
        {
            this.ScopeReads.Limit ??= rest;
        }

        var evidence = this.Supply(normalized, this.ViewOf(scope));
        var positive = evidence.Positive;
        var negative = evidence.Negative;

        // Always validate both operands, even when an exact compound assumption is available.
        var structural = proposition.Kind switch
        {
            ConstraintKind.Error => ConstraintProof.Error,
            ConstraintKind.Unresolved => ConstraintProof.Unknown,
            ConstraintKind.Not => NegateProof(this.ProveConstraint(proposition.Left!, scope, QuerySite.Nested)),
            ConstraintKind.And => CombineProof(this.ProveConstraint(proposition.Left!, scope, QuerySite.Nested), this.ProveConstraint(proposition.Right!, scope, QuerySite.Nested), true),
            ConstraintKind.Or => CombineProof(this.ProveConstraint(proposition.Left!, scope, QuerySite.Nested), this.ProveConstraint(proposition.Right!, scope, QuerySite.Nested), false),
            // R7-C3 (C7; J1): the written atom is checked for its operands' contexts only; the judge forms at its own intake, so judging it
            // again would be the normalized judgment twice (two outermost requests per projection-input proof).
            _ => !ReferenceEquals(proposition, normalized) && this.OperandContexts(proposition).Invalid ? ConstraintProof.Error : this.JudgeConstraintAtom(normalized, scope),
        };
        if (structural != ConstraintProof.Error && normalized.Kind is ConstraintKind.And or ConstraintKind.Or or ConstraintKind.Not &&
            ClauseSubject(normalized) is { } whole && SemanticsPremise(normalized, whole))
        {
            // Universal case evidence must judge the whole set: neither disjunct alone need cover every case.
            structural = this.JudgeConstraintAtom(this.InternConstraint(new(ConstraintKind.Semantics, whole, mask: SemanticsSet(normalized))), scope);
        }

        positive |= structural == ConstraintProof.Proven;
        negative |= structural == ConstraintProof.Refuted;
        if (structural != ConstraintProof.Error && (positive || negative) && this.OperandContexts(proposition).Unresolved)
        {
            return ConstraintProof.Unknown;
        }

        var verdict = structural == ConstraintProof.Error || (positive && negative) ? ConstraintProof.Error : positive ? ConstraintProof.Proven : negative ? ConstraintProof.Refuted : ConstraintProof.Unknown;
        return this.SpokenVerdict(normalized, scope, verdict); // R7-C3 (F's C2 ruling 278): the Failed premises that speak to it
    }

    // W1 (ContractSolver's Completion): Complete with nothing to normalize, else the meet of the parts'; a Callable fact's required
    // Type (CallableContractType) is Provisional.
    private BoundConstraint NormalizeProofConstraint(BoundConstraint constraint, BindingScope scope, out Completion completion)
    {
        completion = Completion.Complete;
        if (!ReadingCanDiffer(constraint.HasAssociatedProjection, HasTypeIdentity(scope)))
        {
            return constraint;
        }

        if (constraint.Kind == ConstraintKind.Not)
        {
            return this.NegateConstraint(this.NormalizeProofConstraint(constraint.Left!, scope, out completion));
        }

        if (constraint.Kind is ConstraintKind.And or ConstraintKind.Or)
        {
            var left = this.NormalizeProofConstraint(constraint.Left!, scope, out var a);
            var right = this.NormalizeProofConstraint(constraint.Right!, scope, out var b);
            completion = Meet(a, b);
            return ReferenceEquals(left, constraint.Left) && ReferenceEquals(right, constraint.Right) ? constraint : this.InternConstraint(new(constraint.Kind, left: left, right: right));
        }

        if (constraint.Subject is null)
        {
            return constraint;
        }

        // R7-C2c2 c2-4b (design R4.12b, J1): a proposition is identified by its normalized complete Types (SPEC 8.3.1), its Contract
        // reference's arguments included (R7-C2c2 c2-5a: a completed projection there is interpreted as in the subject, 8.2.3), each in
        // its class's form in the proposition's view, so request and formed facts meet here. Enumerate's row (2) Contract references
        // are not formed (SupplyOf, normalize off): they meet the formed request through J2 (RowsRefine: IdentityClasses.Same,
        // R7-C2c3 P4).
        var subject = this.NormalizedForm(constraint.Subject, scope, out completion);
        var required = constraint.RequiredType;
        if (required is not null)
        {
            var part = Completion.Provisional;
            required = constraint.Kind == ConstraintKind.Callable ? this.CallableContractType(required, scope) : this.NormalizedForm(required, scope, out part);
            completion = Meet(completion, part);
        }

        var contract = constraint.Contract;
        if (contract is not null && IsBoundContractReference(contract))
        {
            contract = this.NormalizedContract(contract, scope, out var part);
            completion = Meet(completion, part);
        }

        return ReferenceEquals(subject, constraint.Subject) && ReferenceEquals(required, constraint.RequiredType) && ReferenceEquals(contract, constraint.Contract) ? constraint : this.InternConstraint(new(constraint.Kind, subject, required, contract, constraint.Mask));
    }

    // J1's reading of a bound Contract reference (NormalizeProofConstraint's Contract arm): its arguments read as a proposition's Types
    // (NormalizedForm), so a completed projection there is its binding (SPEC 8.2.3; R7-C2c2 c2-5a). Both J1 entries read a reference by
    // it: NormalizeProofConstraint and ProveConformance, whose direct callers bypass that intake (R7-C2c2 c2-5c).
    private BindingSymbol NormalizedContract(BindingSymbol reference, BindingScope scope, out Completion completion)
    {
        var form = this.NormalizedForm(reference.Type!, scope, out completion);
        return ReferenceEquals(form, reference.Type) ? reference : this.BoundContractReference(form);
    }

    // J1's one reading of a proposition's Type (SPEC 8.3.1's normalized complete Types): normalized in the scope, a completed projection
    // interpreted (8.2.3, NormalizeProofType), then its class's form in the scope's view (ClassForm); the meet of both Completions (W1).
    // Read by NormalizeProofConstraint and by SPEC 8.3.3's pass walk (Binding.Contracts.Expansion: "normalized under K's premises").
    private BoundType NormalizedForm(BoundType type, BindingScope scope, out Completion completion)
    {
        var form = this.ClassForm(this.NormalizeProofType(type, scope, out completion), scope, out var formed);
        completion = Meet(completion, formed);
        return form;
    }

    // A proof's Type with its parameter identities substituted and its projections' images formed in the scope (proofParts' query).
    private BoundType NormalizeProofType(BoundType type, BindingScope scope, out Completion completion)
    {
        var query = this.proofParts.Begin(this.storageVersion);
        try
        {
            return this.NormalizeProofTypeCore(type, scope, query, out completion);
        }
        finally
        {
            this.proofParts.End(query);
        }
    }

    private BoundType NormalizeProofPart(BoundType type, BindingScope scope, uint query, out Completion completion)
    {
        if (!this.proofParts.TryGet(type, query, out var answer))
        {
            answer.Image = this.NormalizeProofTypeCore(type, scope, query, out answer.Completion);
            this.proofParts.Set(type, query, answer);
        }

        completion = answer.Completion;
        return answer.Image;
    }

    private BoundType NormalizeProofTypeCore(BoundType type, BindingScope scope, uint query, out Completion completion)
    {
        this.ProofPartWork++;
        completion = Completion.Complete;
        if (type.Kind == BoundTypeKind.AssociatedProjection)
        {
            var projected = this.ContractTypeAnswer(type, scope);
            completion = Meet(completion, projected.Completion);
            return projected.Image;
        }

        // Keep symbolic subjects symbolic: share facts within a parameter equivalence class, but do not turn a
        // concrete-Type assumption into an extra proof/refutation rule. Associated identities are reduced as before.
        var count = type.Components.Count;
        if (count == 0)
        {
            return type;
        }

        var components = this.RentTypes(count);
        try
        {
            var changed = false;
            for (var i = 0; i < count; i++)
            {
                components[i] = this.NormalizeProofPart(type.Components[i], scope, query, out var part);
                completion = Meet(completion, part);
                changed |= !ReferenceEquals(components[i], type.Components[i]);
            }

            return changed ? this.types.Rebuild(type, components.AsSpan(0, count), type.Origin, (BoundOrigin[])type.OriginArguments) : type;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }

    private bool HasUnresolvedConstraintSyntax(Koto node)
    {
        if (this.capabilityMode != BindingMode.Provisional)
        {
            return false;
        }

        this.constraintSyntaxVisitor ??= new();
        this.constraintSyntaxVisitor.Missing = false;
        this.constraintSyntaxVisitor.Invalid = false;
        this.constraintSyntaxVisitor.Visit(node);
        return this.constraintSyntaxVisitor.Missing && !this.constraintSyntaxVisitor.Invalid;
    }

    private sealed class ConstraintSyntaxVisitor : KotoVisitor
    {
        internal bool Missing { get; set; }

        internal bool Invalid { get; set; }

        public override void Visit(Koto node)
        {
            // A missing name is pending whatever the role excluded (SPEC 9.2, 9.5): a declaration that is no candidate decides nothing.
            this.Missing |= node.BindingState == BindingState.Unresolved && node.BindingFailure is BindingFailure.MissingType or BindingFailure.MissingName;
            this.Invalid |= node.BindingState == BindingState.Invalid;
            node.VisitChildren(this);
        }
    }

    // PLAN G2497: the written Origins of a syntax tree, at the positions BindType binds them: a layer's (WrittenOrigin's expression; a binding
    // set's name is a declaration) and an Origin application's arguments (AssociatedOrigins). Their names are read by BindOrigin's
    // decomposition (OriginAtomsEnter, OriginParts). Enters once one of them enters a body in Scope; Open holds the Types whose walk is in
    // progress (NamesEnterBody).
    private sealed class OriginNameWalk(Binding binding) : KotoVisitor
    {
        internal List<Koto> Open { get; } = new();

        internal BindingScope? Scope { get; set; }

        internal bool Enters { get; set; }

        public override void Visit(Koto node)
        {
            if (this.Enters)
            {
                return;
            }

            if (node is TypeSemanticsKoto { BindingSetName: null, OriginExpression: { } expression })
            {
                this.Enters = binding.OriginAtomsEnter(expression, this.Scope!);
            }
            else if (node.Parent is OriginApplicationKoto application && !ReferenceEquals(node, application.Type))
            {
                this.Enters = binding.OriginAtomsEnter(node, this.Scope!); // An argument of an Origin application.
            }

            if (!this.Enters)
            {
                node.VisitChildren(this);
            }
        }
    }

    /// <summary>The `deferredConstraints` family's one accessor (DECISIONS BU-220): a pass family, a clause's pre-binding decisions
    /// (DeferredConstraint): its binding order and whether its requirement names a non-intrinsic Contract, kept in its module's NodeColumns
    /// at the clause's SyntaxId as a <see cref="ClauseOrder"/>? (null, all-zero, is no decision). It is decided once per Bind run: every
    /// write is BindConstraints' and every read is made while it runs (its passes, BindConditionalDeclarations' and PairSlotCases' W),
    /// which each run's ResetPass precedes, so the pass counter empties it where BindConstraints cleared it. Its members keep the names its
    /// readers use.</summary>
    private readonly struct DeferredConstraintRows(Binding binding)
    {
        internal void Add(IsKoto clause, ClauseOrder order) => HirTables.Of(clause).Families.DeferredConstraints.Ref(clause.SyntaxId, binding) = order;

        internal bool TryGetValue(IsKoto clause, out ClauseOrder order)
        {
            var row = clause.SyntaxOwner is { } table ? HirTables.In(table).Families.DeferredConstraints.Get(clause.SyntaxId, binding) : null;
            order = row ?? ClauseOrder.None;
            return row.HasValue;
        }
    }
}
