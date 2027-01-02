// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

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

    // The members of the lists that a step binds together (NextMember), Constraint clauses or a Contract's parents, each with its scope: a stack of ranges, one for each walk.
    private readonly List<(Koto Member, BindingScope Scope)> stepMembers = new();

    // The runs of AddConjuncts' readers (AddConstraintFact, AddSupply), each removed by its reader.
    private readonly List<BoundConstraint> conjuncts = new();

    // PLAN G2497: how far each document-local function's Constraints are in their step this pass: 1 once its pass 0 began, 2 once its
    // pass 2 began, 3 once its clauses are bound (BindBodyFunctionConstraints writes it, BindConstraints clears it, UnreachedClause reads it).
    private readonly Dictionary<BindingSymbol, int> constraintPasses = new();
    private ConstraintSyntaxVisitor? constraintSyntaxVisitor;
    private OriginUseWalk? originUseWalk;

    // A clause's pre-binding decisions (DeferredConstraint; the DeferredConstraints column's rows): its binding order, the first pass
    // (None) or after the conformances, or before every other clause as a Semantics premise; and whether its requirement names a
    // non-intrinsic Contract, read only by PairSlotCases' W. Semantics and NamesContract stay with clausesBindable (DECISIONS R7-M372,
    // R7-M640).
    [Flags]
    internal enum ClauseOrder : byte
    {
        None = 0,
        AfterConformances = 1,
        Semantics = 2,
        NamesContract = 4,
    }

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

    internal static bool IsSelfConstraint(IsKoto clause)
        => clause.Left is IdentifierNameKoto { IdentifierName: "Self" };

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

    // SPEC 8.3.3 (an instance repeats no judgment), 8.8.2: the one reading of a condition in an instance, a Type with no abstract part read
    // after the judgment that proved its use: only a structure that refutes it selects nothing; it holds otherwise. What is left Unknown
    // there is a relation of Origins that the use proved and the instance does not hold (a body's region, a premise of the calling function,
    // an Origin of the function around a Closure, DECISIONS R4-M159). It never chooses: a conformance's condition is positive (8.8.1) and
    // tells no two conformances or paths of a Type apart (8.9.1, 8.9.2). Readers: the path of a requirement's witness (WitnessPath) and a virtual
    // slot (VirtualApplicability).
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
    // conjunct's supply, appended to `into` in that order. The one split of a premise's supply; its readers are the environment's two intakes
    // (AddConstraintFact; AddSupply), each over its own run of `conjuncts`, so a
    // reader nested in another appends above it and removes its run before returning.
    private static void AddConjuncts(ICollection<BoundConstraint> into, BoundConstraint constraint)
    {
        into.Add(constraint);
        if (constraint.Kind == ConstraintKind.And)
        {
            AddConjuncts(into, constraint.Left!);
            AddConjuncts(into, constraint.Right!);
        }
    }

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

    // SPEC 8.5.2: whether the clauses supply what a projection's path, whose lookup is published, names: a short name over an input. One behind a written `.(C)` is
    // searched in C, one of a declared Type among its conformances, and `T.(C)` itself is no name.
    private static bool ClausesSupply(MemberAccessKoto path)
        => path is { Left: not MemberAccessKoto { Right: ParenthesizedTypeKoto }, Right: not ParenthesizedTypeKoto } &&
            HirTables.Symbol(SubjectBase(path)) is { Kind: BindingSymbolKind.TypeParameter or BindingSymbolKind.SemanticsTarget or BindingSymbolKind.AssociatedType };

    // SPEC 8.5.2: the short name that a projection's use asks what its scope supplies for, `Name` alone in a Contract too; null for one that clauses do not supply.
    private static string? ShortName(Koto use) => use is not MemberAccessKoto path ? TypeSpelling(use) : ClausesSupply(path) ? TypeSpelling(path.Right) : null;

    // SPEC 8.7.1: `not ObjectPayload`, all that a Contract-wide `Self` clause may state; a Contract is required of `Self` as a parent.
    private static bool IsObjectPayloadNegation(BoundConstraint constraint)
        => constraint.Kind == ConstraintKind.Not && constraint.Left?.Contract?.Intrinsic == IntrinsicKind.ObjectPayload;

    // Whether a clause's requirement is the parser's guess of a rejected form (BindRequirement's Error of it).
    private static bool RequirementIsGuess(IsKoto clause, BoundConstraint requirement)
        => requirement.Kind == ConstraintKind.Error && IsRecovery(clause.Right, out _);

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

    // J1's one test (R7-C2c2 c2-5c, CC-36 C4): a reading can differ from what is written only through a part of it (`readsView`: a constraint's
    // ReadsView, or an environment's, any of its facts') or an identity premise in the view (`typeIdentity`: HasTypeIdentity). Its readers:
    // NormalizeProofConstraint's early return, Supply's consult (per environment) and IndexNormalized (per environment, then per fact).
    private static bool ReadingCanDiffer(bool readsView, bool typeIdentity) => readsView || typeIdentity;

    // A node's clause list, the one BindConstraints' passes bind (they enumerate a function's and a Container's themselves, each kind with
    // its pass filter): a function's or a Container's; none for any other node. The sweep and W read it beside ConditionalPremises, a
    // conditional conformance's premise list (BindConditionalPremises').
    private static IReadOnlyList<Koto> ClauseList(Koto node)
        => node is FunctionKoto function ? function.TypeConstraints : node is DeclarationContainerKoto container ? container.ConstraintNodes : [];

    // SPEC 14.8.2: the scope of the arm of `match` whose body is `body`, its pattern's; null when `body` is no arm's body.
    private BindingScope? ArmScope(MatchKoto match, Koto body)
        => KotoHelper.IsSelectionBody(match, body) ? this.scopes.GetValueOrDefault(match.Arms[body.SelectionArm].Pattern) : null;

    // Whether a Type depends on a generic input other than a Contract's Self: its column's Inputs (BoundType.NamedInputs; DECISIONS
    // BU-302), and with `unresolvedProjection` an associated projection among its parts (NamesAssociatedProjection).
    private bool DependentType(BoundType type, bool unresolvedProjection = true)
        => (type.NamedInputs & ConstraintDependence.Inputs) != 0 || (unresolvedProjection && type.NamesAssociatedProjection);

    // SPEC 6.1.4: whether a Type names an input of its declaration, a Contract's Self included; an absent Type names none. An Origin that a
    // Function Type quantifies is bound there (SPEC 15.3.4) and no input, though the column that Role reads counts it (TypeInputs), as it
    // counts every Origin but `static`. PendingAssociatedType and ProjectionSpecification read it for a projection's subject and reference.
    private bool NamesInputs(BoundType? type)
        => type is { NamedInputs: not ConstraintDependence.None } && (this.types.Erase(type).NamedInputs != ConstraintDependence.None ||
            Array.Exists(this.SummaryOf(type).Nodes, static x => x.Kind is not (OriginKind.Static or OriginKind.Intersection) && !x.IsPerCall));

    // SPEC 6.1.4 (BoundConstraint.Dependence): the inputs a proposition's own Types name, joined at insertion from the columns
    // (BoundType.NamedInputs) of its subject, its required Type and its Contract reference; the constructor joins its operands'.
    private ConstraintDependence TypeInputs(in ConstraintKey key)
        => (key.Subject?.NamedInputs ?? ConstraintDependence.None) | (key.RequiredType?.NamedInputs ?? ConstraintDependence.None) |
            (key.Contract?.Type?.NamedInputs ?? ConstraintDependence.None);

    // SPEC 6.1.4, 8.3.1: the readers' one entry, the conjunction, in order, of the conditions of `clause` in `condition` (requirement
    // precedence splits `and`; `or` and `not` are one condition each) whose row (Role) holds `column`; null when none does, `condition`
    // itself when all do. Formation reads Formed (CheckConstraints), closedness Closed (ValidateClosedTypeConstraints, SourceStates), the
    // supply Supplied (ContractSupply, a Type declaration's own premises in BindConstraint).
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
        // so its Constraint is not judged: the prover's one intake guard (UnsolvedSlots keeps a candidate's own Constraints from it). A
        // Semantics atom asks its subject's outermost layer alone, which no slot inside a subject that is no atom itself can change.
        if ((proposition.Subject is { ContainsOpenSlot: true } open && (proposition.Kind != ConstraintKind.Semantics || IsOpenAtom(open))) ||
            proposition.RequiredType is { ContainsOpenSlot: true })
        {
            return ConstraintProof.Unknown;
        }

        // R7-C2c2 c2-4 (SPEC 8.2.3, 8.3.2; design R1.1): an identity, Callable or Semantics atom is judged on its subject's Member
        // (MemberOf); the Contract and capability judges read it at their own entries (ProveConformance, RequestCapability). It is read
        // once, as theirs is: the members of a class are one Type, so any one decides (IdentityClasses.Member), and the table that a
        // Member's own reading forms may name another one (PLAN G3573).
        if (proposition.Kind is ConstraintKind.TypeIdentity or ConstraintKind.Callable or ConstraintKind.Semantics &&
            proposition.Subject is { } held && this.MemberOf(held, scope, out _, out _) is var member && !ReferenceEquals(member, held))
        {
            proposition = this.InternConstraint(new(proposition.Kind, member, proposition.RequiredType, proposition.Contract, proposition.Mask));
            if (this.OperandContexts(member).Invalid)
            {
                return ConstraintProof.Error;
            }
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
                // SPEC 8.2.3, 8.3.2 ("Refuted ... also with unbound Type arguments"): a difference known at a corresponding position, each side
                // normalized. Two Types whose only inputs are Origins differ where they do without them (Erase), whatever these are and
                // whatever failed elsewhere. Of two with another input, one that may still make them one is no difference, and a part that
                // rests on a recorded failure, as a projection whose binding failed, has no Type to differ in (IdentityPremiseErrorRead).
                var (left, right) = (this.types.Erase(subject), this.types.Erase(required));
                if ((!this.DependentType(left) && !this.DependentType(right) && this.IdentityRefuted(left, right, scope, out _)) ||
                    (this.IdentityRefuted(subject, required, scope, out _) &&
                    this.IdentityPremiseErrorRead(scope, this.ContractType(subject, scope), this.ContractType(required, scope)) is null))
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
            var closure = ClosureDef.Of(subject);
            if (closure is { Signature: null })
            {
                // A Closure value proved Callable has a Signature; a definition without one (a failed slot) is no value (PLAN G1110).
                throw new InvalidOperationException("A Callable subject's Closure definition has no Signature (InternalInvariant; ClosureDef.Of).");
            }

            var signature = this.ClosureSignature(subject) ?? this.FunctionItemSignature(subject) ?? (subject.Kind == BoundTypeKind.Function ? subject : null);
            if (signature is null)
            {
                if (!this.DependentType(this.types.Erase(subject)))
                {
                    return ConstraintProof.Refuted; // No function, whatever its Origins are.
                }

                if (this.LeftToBody(proposition, scope))
                {
                    return ConstraintProof.Proven;
                }

                // G1406-65 12a (i) (SPEC 8.3.3): the judge's own Unknown reads the subject's reading, the one MemberOf formed above (a memo
                // hit: ClassesOf's), on this arm alone; a Limited one is refused.
                this.ReadIdentityLimit(null, scope, HasTypeIdentity(scope) ? this.ClassesOf(scope, out _) : null);
                return ConstraintProof.Unknown;
            }

            var receiver = MinimumReceiver(subject);
            if (!this.permitClosureReceivers && !CallableReceiverFits(receiver, proposition.Mask))
            {
                return ConstraintProof.Refuted;
            }

            if (proposition.RequiredType is null)
            {
                return ConstraintProof.Unknown; // SPEC 10.8: S holds an unbound slot; its closed parts are the candidate's (ClosedPartsRefuted).
            }

            // SPEC 10.1 "Selection reads no Origin": in a selection's view the contract's Origin part holds; the selected call proves it.
            if (scope.ReadsNoOrigin && this.FitsStructuralPartAt(signature, this.CompatibleSignature(signature, proposition.RequiredType), JudgedAt(scope), scope))
            {
                return ConstraintProof.Proven;
            }

            // SPEC 15.6.4 step 1: so does it over the regions that the asking call opened for its receiver (openingCall), for that question alone.
            if (this.openingCall is { } opening && this.OverDeclaringSlots(subject, proposition.RequiredType, opening) &&
                this.FitsStructuralPartAt(signature, this.CompatibleSignature(signature, proposition.RequiredType), JudgedAt(scope), scope))
            {
                this.readsUnboundedRegion = true;
                this.ReadBodyBinding();
                return ConstraintProof.Proven;
            }

            // SPEC 15.6.1, 8.3: once the structural part of the whole-contract comparison holds, its Origin part is Proven or Unknown,
            // never Refuted (CallableOriginFailure explains it), over an open region too, where a call asks its per-call stand-in after the
            // Unknown (SPEC 15.3.6, PerCallCallables). A Function Item's Origin conditions, its clauses and result premises, are
            // proven from the required contract and belong to that Origin part (SPEC 15.3.7).
            // The Unknown's comparison failure joins the proof as its U fact (design-r2 Amendment 4).
            // The comparison is made in the scope's own body, whoever asks and when (JudgedAt, BindingScope.Body), as an Owned proof is.
            ComparisonFailure failure;
            var saved = this.EnterBody(scope.Body);
            try
            {
                if (subject.Kind is BoundTypeKind.FunctionItem or BoundTypeKind.Closure)
                {
                    var owed = this.DefinitionContractFits(subject, proposition.RequiredType!, JudgedAt(scope), null);
                    if (owed.Proof == ConstraintProof.Proven)
                    {
                        return ConstraintProof.Proven;
                    }

                    failure = owed.Failure;
                }
                else if (this.CallableSignatureFits(signature, proposition.RequiredType!, JudgedAt(scope), out failure))
                {
                    return ConstraintProof.Proven;
                }
            }
            finally
            {
                this.formingBody = saved;
            }

            if (this.LeftToBody(proposition, scope))
            {
                return ConstraintProof.Proven;
            }

            if (!this.SameStructuralPart(proposition.RequiredType!, signature, JudgedAt(scope), scope, out _))
            {
                // SPEC 8.3.2, 10.7: only a known difference from the required signature, as compatibility compares it (a Never result
                // fits any; Origins by subtyping, 15.6.1, never a difference, so both sides with every Origin static), refutes.
                if (this.CallableSignatureRefuted(signature, proposition.RequiredType!, scope, out var read))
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
            result = new(key, this.TypeInputs(key));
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
        this.closedContracts.Clear();
        this.bindingConstraintTypes = true;
        this.BindSemanticsPremises();
        // Collect ordinary facts, then complete outer Type/Contract constraints, then P.
        // Dependent function constraints may use P only through their declaration scope.
        for (var pass = 0; pass < 3; pass++)
        {
            if (pass == 2)
            {
                this.BindConditionalPremises();
            }

            for (var i = 0; i < this.nodes.Count; i++)
            {
                var node = this.nodes[i];
                if (node is FunctionKoto function)
                {
                    if (pass != 1 && function.TypeConstraints.Count != 0 && !BodyFunction(function))
                    {
                        this.ListClauses(function, this.scopes[function], pass); // A body's function's: BindBodyFunctionConstraints.
                    }
                }
                else if (node is DeclarationContainerKoto container && pass != 2)
                {
                    // SPEC 8.4, Appendix D: a Contract declares Type parameters; Contract-owned Origin parameters are not introduced.
                    if (container is ContractKoto && container.OriginNames.Count != 0)
                    {
                        this.Record(container, BindingRequirement.InvalidConstraint, []);
                    }

                    this.ListClauses(container, this.scopes[container], pass);
                }
            }

            this.BindClauses(0);
            if (pass == 0)
            {
                this.RegisterConformances();
                this.BindCopyDeclarations();
                this.RegisterConditionalConformances();
                this.RegisterInheritedConformances();
            }
        }

        this.BindConditionalAssociatedSpecifications();

        // SPEC 8.5.1, 8.5.3: every owner's specifications are its members (Parser.ParseAssociatedTypeItem); a Contract's are bound with its clauses (ListClauses).
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is StructKoto or EnumKoto)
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

        this.CheckRecursiveContracts(); // SPEC 8.3.3: every Contract clause is bound, and no premise supplied yet but for a clause's own question (SupplyOpenScopes).
        this.PublishIdentityClauses();
        this.ExpandContractPremises();
        this.PublishSourceStates();
        this.PrepareAssociatedBindings();
        this.bindingConstraintTypes = false;
        this.ValidateConstraintProjectionAccess(0);
    }

    // SPEC 9.3 (PLAN G2426): a body's functions' Constraints bind with their rank (HeaderRank), after the formations are published and before their
    // headers: BindConstraints' per-function work for those functions, in its own state (bindingConstraintTypes: a clause keeps its projections as
    // written; PLAN G2437): passes 0
    // and 2, their scopes' Contract premises that no demand expanded (SupplyOwnPremises), the Types that the clauses name (PublishStatedTypes),
    // what waited for the clauses (ClausesOpen: layer rows, object forms and 9.7.3's judgments, VerifyEarlyProjections; G2588 r2.4) and their
    // projections' access (ValidateConstraintProjectionAccess').
    // The functions of laterHeaders are exactly those that BindConstraints leaves out (BodyFunction).
    // SPEC 9.6, 8.3.3 Finality (PLAN G2497): a length in a Constraint whose path begins with the Name of a group and of an outer local reads that
    // local's Type, which binds the local now. A clause that its body reads and whose pass has not begun is a located limit (UnreachedClause).
    private void BindBodyFunctionConstraints(int rank)
    {
        var uses = this.projectionUses.Count;
        (this.bindingConstraintTypes, this.bindingLaterClauses) = (true, true);
        for (var pass = 0; pass < 3; pass += 2)
        {
            for (var i = 0; i < this.laterHeaders.Count; i++)
            {
                if (this.laterHeaders[i].Declaration is FunctionKoto function && HeaderRank(this.laterHeaders[i]) == rank)
                {
                    this.constraintPasses[this.laterHeaders[i]] = pass == 0 ? 1 : 2;
                    var start = this.stepMembers.Count;
                    this.ListClauses(function, this.scopes[function], pass);
                    this.BindClauses(start);
                }
            }
        }

        (this.bindingConstraintTypes, this.bindingLaterClauses) = (false, false);
        for (var i = 0; i < this.laterHeaders.Count; i++)
        {
            if (this.laterHeaders[i].Declaration is FunctionKoto { TypeConstraints.Count: not 0 } function && HeaderRank(this.laterHeaders[i]) == rank)
            {
                this.constraintPasses[this.laterHeaders[i]] = 3;
                _ = this.SupplyOwnPremises(function);
            }
        }

        // The rank's final publication, once every premise around a function is supplied: a form that a demand published before
        // (SupplyOwnPremises) may lack one of an enclosing function's.
        for (var i = 0; i < this.laterHeaders.Count; i++)
        {
            if (this.laterHeaders[i].Declaration is FunctionKoto function && HeaderRank(this.laterHeaders[i]) == rank)
            {
                this.PublishStatedTypes(this.scopes[function]);
            }
        }

        this.FormDeferredLayers();
        this.VerifyEarlyObjectForms();
        this.VerifyEarlyProjections();
        this.ValidateConstraintProjectionAccess(uses);
    }

    // PLAN G2497's residue: whether a read of a document-local function's unbound clause comes before the clause's pass (BindsConstraint's: 2 for
    // a clause after the conformances, its DeferredConstraint row) began for its function in its step (constraintPasses). Only a body that a
    // length demands ahead reads such a clause (SPEC 9.6): one in a Constraint of the step (BindBodyFunctionConstraints), or any in a root function's
    // header, an input's too, whose local's initializer holds a body with a function of the next rank. The read is its reader's located limit
    // (UnboundClause). A clause whose pass began is in binding (a cycle keeps its path). Once its function's clauses are bound, only a recovery
    // clause or one that failed with its own record is unbound: any other is a broken contract.
    private bool UnreachedClause(FunctionKoto function, IsKoto clause)
    {
        if (!BodyFunction(function) || IsRecovery(clause, out _) || this.RecordedFailure(clause) != BindingRequirement.None)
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

    // A walk over stepMembers from Start on (NextMember): the next member stands at At, and the next that waits is kept at Kept. Rest: those left wait for what nothing supplies.
    private record struct ListWalk(int Start, int At, int Kept, bool Rest);

    // Lists the clauses of a function, a Container or a conditional conformance's premises that BindConstraints' pass `pass` binds, for BindClauses.
    private void ListClauses(Koto node, BindingScope scope, int pass)
    {
        var (clauses, first) = (ClauseList(node), this.stepMembers.Count);
        for (var i = 0; i < clauses.Count; i++)
        {
            List(clauses[i]);
        }

        foreach (var premise in ConditionalPremises(node) is { } premises ? premises.Operands : [])
        {
            List(premise);
        }

        for (var i = 0; pass == 1 && node is ContractKoto contract && i < contract.Members.Count; i++)
        {
            if (contract.Members[i] is IsKoto { IsAssociatedConstraint: true } specification)
            {
                this.stepMembers.Add((specification, scope));
            }
        }

        void List(Koto written)
        {
            if (written is IsKoto clause && this.BindsConstraint(clause, scope, pass))
            {
                // One that names no Contract supplies no name, but an identity among them says which members write one: it goes first.
                this.stepMembers.Insert(pass != 0 && (this.DeferredConstraint(clause, scope) & ClauseOrder.NamesContract) == 0 ? first++ : this.stepMembers.Count, (clause, scope));
            }
        }
    }

    // Binds the listed clauses from `start` on.
    private void BindClauses(int start)
    {
        for (var walk = new ListWalk(start, start, start, false); this.NextMember(ref walk) is { } next;)
        {
            var clause = (IsKoto)next.Member;
            if (clause.IsAssociatedConstraint && UnwrapTransparentType((AssociatedHead(clause) as OriginApplicationKoto)?.Type ?? clause.Left) is MemberAccessKoto)
            {
                this.BindAssociatedSpecification(clause, next.Scope);
            }
            else
            {
                this.BindConstraint(clause, next.Scope);
            }
        }
    }

    // SPEC 8.3.2, 8.4.3, 8.5.2: the next member of a walk to bind, null when all are. A short name is asked of the whole list, whatever its order, so a member waits while a name in it
    // has no one supplier among those bound so far (AwaitsName): what stands for a name only grows with them (KeepStanding), so no order binds one to another supplier. When a walk
    // binds none, those left name what nothing supplies, or two do, and each fails. ValidateConstraintProjectionAccess asks each name once more when the list is whole.
    private (Koto Member, BindingScope Scope)? NextMember(ref ListWalk walk)
    {
        while (this.stepMembers.Count != walk.Start)
        {
            if (walk.At == this.stepMembers.Count)
            {
                this.stepMembers.RemoveRange(walk.Kept, walk.At - walk.Kept);
                walk = new(walk.Start, walk.Start, walk.Start, walk.Kept == walk.At);
                continue;
            }

            var next = this.stepMembers[walk.At++];
            if (walk.Rest || !this.AwaitsName(next.Member, next.Scope))
            {
                return next;
            }

            this.stepMembers[walk.Kept++] = next;
        }

        return null;
    }

    // A recovery clause binds in each pass of its list; any other in the first, or in the later one when it waits for the
    // conformances, and a Semantics premise in none (BindSemanticsPremises bound it).
    private bool BindsConstraint(IsKoto clause, BindingScope scope, int pass)
        => IsRecovery(clause, out _) || (this.DeferredConstraint(clause, scope) is var order && (order & ClauseOrder.Semantics) == 0 &&
            ((order & ClauseOrder.AfterConformances) != 0) == (pass != 0));

    // SPEC 8.3, 8.8.1 (DECISIONS R7-M372; kept: R7-M640, Q39): the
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
                var scope = this.GetScope(node, this.scopes[node.Parent!]); // BindConditionalPremises' conditional scope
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
    // declaration (DeclaresConformance): RegisterConformances registers it after pass 0, so it binds in pass 0. It is
    // a Semantics premise when its subject's one lookup (BindConstraintClause's) selects a Semantics parameter;
    // else it names a non-intrinsic Contract when a requirement leaf does (NamesContract), never a conformance declaration, which is no
    // premise. Neither is asked of an associate item (a Contract's, whose scope W refuses) or a recovery clause, whose subject
    // BindConstraintClause never looks up. The query's TypeName lookups publish import and qualifier facts as every lookup does,
    // and a base is found by its names alone (DirectBase), so the decision cannot disagree with the final names.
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
    private bool ContainsProjection(Koto node, BindingScope scope) => this.AnyProjection(node, scope, static (_, _, _) => true);

    // SPEC 8.5.2: whether a short name in `node` names no associated Type by what is bound so far, or several.
    private bool AwaitsName(Koto node, BindingScope scope)
        => this.AnyProjection(node, scope, static (binding, path, scope) => ClausesSupply(path) && binding.WrittenProjection(path, scope) is null);

    // Whether `asked` holds of an associated projection in `node` (ContainsProjection's), the inner ones first, a written Contract reference's among them.
    private bool AnyProjection(Koto node, BindingScope scope, Func<Binding, MemberAccessKoto, BindingScope, bool> asked)
    {
        // Each PathSuffix is asked in its position's row (UseRow), the row its Type former reads (R7-N1e2-1R).
        var projection = node is MemberAccessKoto path && this.TypeName(path, scope) is null ? path : null;
        switch (node)
        {
            case MemberAccessKoto { Right: ParenthesizedTypeKoto reference } when this.AnyProjection(reference.Type, scope, asked):
                return true;
            case IsKoto clause:
                return !IsRecovery(clause, out _) && (this.AnyProjection(clause.Left, scope, asked) || this.AnyProjection(clause.Right, scope, asked));
            case ParenthesizedKoto group:
                return this.AnyProjection(group.Operand, scope, asked);
            case UnaryKoto { Akind: KotoKind.Not } not:
                return this.AnyProjection(not.Operand, scope, asked);
            case BinaryKoto { Akind: KotoKind.And or KotoKind.Or } binary:
                return this.AnyProjection(binary.Left, scope, asked) || this.AnyProjection(binary.Right, scope, asked);
        }

        for (var i = 0; i < node.TypeComponentCount; i++)
        {
            if (this.AnyProjection(node.TypeComponent(i), scope, asked))
            {
                return true;
            }
        }

        return projection is not null && asked(this, projection, scope);
    }

    // SPEC 8.2.1 (PLAN G567-a; the owner's O-249 Q2 (a)): whether the path of a subject that bound to no projection writes Type arguments
    // (`W<Z>.Inner`, `A.B<i32>.C`, `::W<Z>.Inner`, `Outer<Z>{o}.Cell`), read from its syntax; no fact is published for it. Such a path
    // is F.5's ContainerPath in either tree: Names, Type arguments, `::`, `. Name` and `.(C). Name` suffixes and a Contract's
    // group, each below its transparent wrappers (UnwrapTransparentType, that rule's owner, as SubjectBase reads them). A Core head (F.5)
    // is the base of a projection only, so it or any other node here is a broken contract: the clause's InternalInvariant_Kd, its one
    // record, and no subject, never "writes none".
    private bool WritesTypeArguments(Koto? syntax, IsKoto? clause)
    {
        while (true)
        {
            switch (UnwrapTransparentType(syntax))
            {
                case GenericsKoto:
                    return true;
                case IdentifierNameKoto or TypeSemanticsKoto { Type: null } when this.NamedAliasOf(syntax!) is { } alias:
                    (syntax, clause) = (alias.TargetSyntax, null); // SPEC 18.2.2: a subject where its target, written there, is one.
                    break;
                case IdentifierNameKoto or TypeSemanticsKoto { Type: null }:
                    return false;
                case SyntaxFormKoto { Akind: KotoKind.RootName } rooted:
                    syntax = rooted.Operands[0];
                    break;
                case ParenthesizedTypeKoto group:
                    syntax = group.Type;
                    break;
                case MemberAccessKoto path:
                    if (this.NamedAliasOf(path) is { } member ? this.WritesTypeArguments(member.TargetSyntax, null) : this.WritesTypeArguments(path.Right, clause))
                    {
                        return true;
                    }

                    syntax = path.Left;
                    break;
                default:
                    if (clause is not null)
                    {
                        this.Record(clause, BindingRequirement.Internal, []);
                    }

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
            this.Record(clause, BindingRequirement.InvalidConstraint, []);
            if (IsRecovery(clause.Left, out _))
            {
                // A rejected subject (SPEC F.6) supplies none, and the requirement's own records stay (SPEC 23.1.2), as a failed selector's below.
                this.BindRequirement(clause.Right, BoundType.Unit, false, this.NodeScope(clause, scope));
            }

            return;
        }

        if (clause.FormationType is not null && !IsAssociatedRequirement(clause))
        {
            this.Record(clause, BindingRequirement.InvalidConstraint, []); // SPEC 8.5: only a requirement may end with a formation Type.
            return;
        }

        var bindingScope = this.NodeScope(clause, scope);
        var subjectProjections = this.projectionUses.Count; // The projection uses the subject's binding registers: from here to subjectEnd.
        var symbol = this.TypeName(clause.Left, bindingScope); // The subject's one lookup (Requirement, SPEC 8.2.1).
        var semantics = symbol?.Kind == BindingSymbolKind.SemanticsParameter;
        var subject = semantics ? symbol!.Pair!.WholeType : this.SubjectType(clause.Left, symbol, bindingScope, this.TypeContext(clause.Left));
        HirTables.WriteSymbol(clause.Left, symbol ?? HirTables.Symbol(clause.Left));
        this.PublishType(clause.Left, subject);
        symbol = this.NamedAliasOf(clause.Left) is null ? symbol : subject?.Symbol;
        var subjectEnd = this.projectionUses.Count; // The requirement's own projection uses come after it and stay its own (SPEC 23.1.2).
        // SPEC 23.1.2: a subject that formed no Type because of a failure in it, its own or a part's (the published HasFailureCauses),
        // supplies none: the requirement binds against no subject, and a rejecting verdict rests on the subject.
        var failedSubject = subject is null &&
            (this.RecordedFailure(clause) != BindingRequirement.None || this.RecordedState(clause.Left) == BindingState.Invalid || this.HasFailureCauses(clause.Left));
        // Closed subjects are valid in a struct's, an enum's and, Self apart, a Contract's region.
        var closedScope = scope.Owner is StructKoto or EnumKoto || (scope.Owner is ContractKoto && !IsSelfConstraint(clause));
        // A subject that formed nothing for a missing name is pending when a later source can complete it into a subject valid here,
        // as a formed one is below: its root (RootedInput) is the base its projection chain published (SPEC 7.5, 8.8.1: `T.(D).Item`,
        // D missing), and whether it is closed is not known yet, so any subject is pending where closed subjects are valid. A root no
        // source can make an input (`U is Copy` in a function) is decided now.
        var pendingRoot = subject is null ? HirTables.Symbol(SubjectBase(clause.Left)) : null;
        var unresolvedSubject = subject is null && this.HasUnresolvedConstraintSyntax(clause.Left) &&
            (RootedInput(pendingRoot is { IsGenericInput: true }, pendingRoot) || closedScope);
        // A failed selector supplies no subject. Check the independent requirement syntax, then discard the provisional
        // proposition; its valid Type or Contract must not become another failure merely because the selector failed.
        var requirement = this.BindRequirement(clause.Right, unresolvedSubject || failedSubject ? BoundType.Unit : subject, semantics, bindingScope);
        var open = this.IsFamilyPattern(subject); // SPEC 8.5.4: it states what a specification of the family does.
        for (var link = open ? clause.Left : null; link is not null; link = SubjectLink(link))
        {
            this.JudgeUses(clause, EntriesOf(link));
        }

        if ((open || AssociatedHead(clause) is OriginApplicationKoto) && this.HasUnsupportedAssociatedIdentity(requirement))
        {
            this.RecordPending(clause, BindingRequirement.Unsupported, []);
            return;
        }

        if (AssociatedHead(clause) is OriginApplicationKoto && subject?.Symbol is { Kind: BindingSymbolKind.AssociatedType } associated)
        {
            requirement = this.ConstraintAt(requirement, clause, this.AssociatedParameters(associated.Declaration));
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
        // supplied part is a premise (`typeInput`, RolePart), a closed conjunct staying a declaration obligation; in a Contract,
        // `Self is not ObjectPayload`. A Contract's other premises come from its own supply (ExpandContractPremises), never
        // from here. Closed propositions are independently checked declaration obligations.
        // SPEC 8.7.1, 8.7.3: inside a Contract, `Self is not ObjectPayload` is a Self-dependent implementation requirement: a premise for
        // the Contract's own signatures, derived for every Type that the Contract is available for, and an obligation of every conformer.
        // A requirement that failed (a guessed one included), or waits, holds nothing against the subject: the two propositions that read it are taken to hold.
        var contractSelfClause = scope.Owner is ContractKoto && IsSelfConstraint(clause) && (requirement.HasError || requirement.HasUnresolved || IsObjectPayloadNegation(requirement));
        var typeInput = scope.Owner is StructKoto or EnumKoto && !IsSelfConstraint(clause) && (requirement.Kind == ConstraintKind.Error || requirement.ReadsInput);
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
            if (!failedSubject)
            {
                // A projection of the formed subject is proved in the environment this verdict makes invalid: it rests on the clause.
                for (var i = subjectProjections; i < subjectEnd; i++)
                {
                    this.AddPendingPrerequisite(this.projectionUses[i].Use, clause);
                }
            }

            this.Record(clause, BindingRequirement.InvalidConstraint, failedSubject && this.FailedInput(clause.Left) is { } named ? [named] : []);
        }
        else
        {
            this.RestsOnRequirement(clause, requirement); // After the subject, whose own failure is independent of the guess (SPEC 23.1.2).
        }

        HirTables.WriteConstraint(clause, requirement);
        this.contractClauses += scope.Owner is ContractKoto ? 1 : 0;
        Complete(clause, BoundType.Boolean);
        if (input || requirement.Kind == ConstraintKind.Error)
        {
            // R7-C3 gate 2: a clause that failed, or holds a recovery, adds its Error fact; the environment writer fails that premise
            // alone (ValidateConstraintEnvironments, FailPremise), so nothing else in the environment reads it.
            var environment = scope.Constraints ??= new();
            var premise = typeInput && requirement.Kind != ConstraintKind.Error ? this.RolePart(clause, requirement, RoleColumn.Supplied)! : requirement;
            this.AddConstraintFact(environment, premise, origin: requirement.Kind == ConstraintKind.Error ? clause : null); // its origin (R7-E5 c1)

            if (requirement.Kind == ConstraintKind.Error && this.RecordedFailure(clause) != BindingRequirement.None)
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
                (rootSymbol?.Scope is { Owner: DeclarationContainerKoto } declaring && ReferenceEquals(declaring, HirTables.Symbol(member)?.Scope)));

        // Self clauses remain implementation obligations, never assumptions.
    }

    // A clause with a guessed requirement fails resting on its syntax Error, as a recovery clause does, its subject and the requirement's
    // operands checked on their own (DIAGNOSTICS.md §4.3): asked once the subject holds.
    private bool RestsOnRequirement(IsKoto clause, BoundConstraint requirement)
    {
        if (!RequirementIsGuess(clause, requirement))
        {
            return false;
        }

        this.Record(clause, BindingRequirement.InvalidConstraint, this.FailedInput(clause.Right) is { } input ? [input] : []);
        return true;
    }

    // R7-C3 (F's C2 rulings 272-273; PLAN G2437 B7): each failed atom of a requirement's conjunction, the whole requirement included, keeps
    // the clause's bound subject, so each failed fact the environment holds of the clause (AddConjuncts) is a premise of that subject, which
    // every judgment of it consults (the rows, RowKinds). An atom under `not` or `or` is no fact of its own and stays as bound.
    private BoundConstraint WithSubject(BoundConstraint requirement, BoundType subject) => requirement switch
    {
        { Kind: ConstraintKind.Error, Subject: null } => this.InternConstraint(new(ConstraintKind.Error, subject, left: requirement.Left)),
        { Kind: ConstraintKind.And, Left: { } left, Right: { } right } when this.WithSubject(left, subject) is var l && this.WithSubject(right, subject) is var r &&
            (!ReferenceEquals(l, left) || !ReferenceEquals(r, right)) => this.InternConstraint(new(ConstraintKind.And, left: l, right: r)),
        _ => requirement,
    };

    // Adds a fact and its conjuncts; true when one of them is an Error. BindConstraints and BindAssociatedSpecification name their clause
    // as the environment's failed node. The witness scope (ContractMatching) and an inherited path's scope (InheritedConformances) can add one
    // too, a failed clause's Error passed through or a null substitution, and name no node, so such an environment stays valid (PLAN G651's open
    // item). What a Contract premise supplies is no written fact: AddSupply.
    private bool AddConstraintFact(ConstraintEnvironment environment, BoundConstraint fact, IsKoto? origin = null)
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
            environment.Add(this.conjuncts[i], origin);
            error |= this.conjuncts[i].Kind == ConstraintKind.Error;
        }

        this.conjuncts.RemoveRange(start, this.conjuncts.Count - start);
        return error;
    }

    // `left and right` (SPEC 8.3.2), one conjunction (JoinPart), after what the proof in progress read before it.
    private ConstraintProof ProveBoth(BoundConstraint left, BoundConstraint right, BindingScope scope)
    {
        var (outer, rests) = (this.SetAsideLimit(), default((int Rank, ICheckCause? Limit)));
        var proof = this.JoinPart(ConstraintProof.Proven, this.ProveConstraint(left, scope, QuerySite.Nested), ref rests);
        proof = this.JoinPart(proof, this.ProveConstraint(right, scope, QuerySite.Nested), ref rests);
        this.ScopeReads.Limit = outer ?? rests.Limit;
        return proof;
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
            (normalized.Contract is { } contract && HasArguments(contract) ? this.ContractRestRead(scope, contract.Type, null) : null)) is { } rest)
        {
            this.ScopeReads.Limit ??= rest;
        }

        var evidence = this.Supply(normalized, scope);
        var positive = evidence.Positive || (!ReferenceEquals(proposition, normalized) && this.HoldsPremise(proposition, scope)); // A premise is proven by its own assumption.
        var negative = evidence.Negative;

        // Always validate both operands, even when an exact compound assumption is available.
        var structural = proposition.Kind switch
        {
            ConstraintKind.Error => ConstraintProof.Error,
            ConstraintKind.Unresolved => ConstraintProof.Unknown,
            ConstraintKind.Not => NegateProof(this.ProveConstraint(proposition.Left!, scope, QuerySite.Nested)),
            ConstraintKind.And => this.ProveBoth(proposition.Left!, proposition.Right!, scope),
            ConstraintKind.Or => CombineProof(this.ProveConstraint(proposition.Left!, scope, QuerySite.Nested), this.ProveConstraint(proposition.Right!, scope, QuerySite.Nested), false),
            // R7-C3 (C7; J1): the written atom is checked for its operands' contexts only; the judge forms at its own intake, so judging it
            // again would be the normalized judgment twice (two outermost requests per projection-input proof).
            _ => !ReferenceEquals(proposition, normalized) && this.OperandContexts(proposition).Invalid ? ConstraintProof.Error
                : this.JudgeConstraintAtom(normalized, scope),
        };
        if (proposition.Kind == ConstraintKind.Not && this.ScopeReads.Limit is UnknownBesideLimit { Limit: var beside })
        {
            this.ScopeReads.Limit = beside; // SPEC 8.3.3 Limits: `not (P and Q)` rests on the limit of `P`, which Refuted would prove it, whatever `Q` is.
        }

        if (structural != ConstraintProof.Error && normalized.Kind is ConstraintKind.And or ConstraintKind.Or or ConstraintKind.Not &&
            SemanticsSubject(normalized) is { } whole)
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

        if (positive && negative)
        {
            if (scope.ReadsNoOrigin)
            {
                // SPEC 10.1: Types that differ in an Origin contradict nothing; one Type's premises do in the view's own scope too (Parent).
                return this.ProveProposition(proposition, scope.Parent!) == ConstraintProof.Error ? ConstraintProof.Error : ConstraintProof.Unknown;
            }

            // SPEC 8.2.3, 8.3.2, 23.1.2: contradictory evidence is a failure of its own: valid facts give both answers, so it rests on no
            // failed declaration that this proof read beside them, whatever the order of the premises.
            this.ScopeReads.Error = null;
        }

        var verdict = structural == ConstraintProof.Error || (positive && negative) ? ConstraintProof.Error : positive ? ConstraintProof.Proven : negative ? ConstraintProof.Refuted : ConstraintProof.Unknown;
        // R7-C3 (F's C2 ruling 278): the Failed premises that speak to it; an invalid proposition rests on its own operands (SPEC 8.2.3, "never again at uses").
        return normalized.HasError ? verdict : this.SpokenVerdict(normalized, scope, verdict);
    }

    // W1 (ContractSolver's Completion): Complete with nothing to normalize, else the meet of the parts'; a Callable fact's required
    // Type (CallableContractType) is Provisional.
    private BoundConstraint NormalizeProofConstraint(BoundConstraint constraint, BindingScope scope, out Completion completion)
    {
        completion = Completion.Complete;
        if (!ReadingCanDiffer(constraint.ReadsView, HasTypeIdentity(scope)))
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
        // its class's form in the proposition's view, so request and formed facts meet here. A supplied Contract reference
        // is not formed (ContractSupply, normalize off): it meets the formed request through J2 (RowStates: IdentityClasses.Same,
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
        if (contract is not null && HasArguments(contract))
        {
            contract = this.NormalizedContract(contract, scope, out var part);
            completion = Meet(completion, part);
        }

        return ReferenceEquals(subject, constraint.Subject) && ReferenceEquals(required, constraint.RequiredType) && ReferenceEquals(contract, constraint.Contract) ? constraint : this.InternConstraint(new(constraint.Kind, subject, required, contract, constraint.Mask));
    }

    // J1's reading of a bound Contract reference (NormalizeProofConstraint's Contract arm): its arguments read as a proposition's Types
    // (NormalizedForm), so a completed projection there is its binding (SPEC 8.2.3; R7-C2c2 c2-5a). Read by NormalizeProofConstraint and
    // ConformanceInput (R7-C2c2 c2-5c).
    private BindingSymbol NormalizedContract(BindingSymbol reference, BindingScope scope, out Completion completion)
    {
        var form = this.NormalizedForm(reference.Type!, scope, out completion);
        return ReferenceEquals(form, reference.Type) ? reference : this.BoundContractReference(form);
    }

    // J1's one reading of a proposition's Type (SPEC 8.3.1's normalized complete Types; 8.2.3 Structure): its Contract environment read
    // and each completed projection interpreted in the scope (ContractType), then its class's form in the scope's view (ClassForm); W4
    // met with W7. Read by NormalizeProofConstraint and NormalizedContract.
    private BoundType NormalizedForm(BoundType type, BindingScope scope, out Completion completion)
    {
        var (image, formed) = this.ContractTypeAnswer(type, scope);
        var form = this.ClassForm(image, scope, out var classed);
        completion = Meet(formed, classed);
        return form;
    }

    private bool HasUnresolvedConstraintSyntax(Koto node)
    {
        if (this.capabilityMode != BindingMode.Provisional)
        {
            return false;
        }

        this.constraintSyntaxVisitor ??= new(this);
        this.constraintSyntaxVisitor.Missing = false;
        this.constraintSyntaxVisitor.Invalid = false;
        this.constraintSyntaxVisitor.Visit(node);
        return this.constraintSyntaxVisitor.Missing && !this.constraintSyntaxVisitor.Invalid;
    }

    private sealed class ConstraintSyntaxVisitor(Binding binding) : KotoVisitor
    {
        internal bool Missing { get; set; }

        internal bool Invalid { get; set; }

        public override void Visit(Koto node)
        {
            // A missing name is pending whatever the role excluded (SPEC 9.2, 9.5): a declaration that is no candidate decides nothing.
            this.Missing |= HirTables.State(node) == BindingState.Unresolved && binding.RecordedFailure(node) is BindingRequirement.MissingType or BindingRequirement.MissingName;
            this.Invalid |= HirTables.State(node) == BindingState.Invalid;
            node.VisitChildren(this);
        }
    }

    // SPEC 8.5.4, 15.3.4: where a part of a declaration writes the Name `name` of an Origin, null for any, in Origin braces and in clauses. By the text
    // (OriginParts): what each such Name finds is the caller's question.
    private sealed class OriginUseWalk : KotoVisitor
    {
        private readonly List<Koto> uses = [];
        private string? name;
        private bool refused;

        public override void Visit(Koto node)
        {
            this.refused |= IsRecovery(node, out _);
            foreach (ref readonly var entry in EntriesOf(node))
            {
                this.Read(entry.Value);
            }

            if (node is OriginRelationKoto clause)
            {
                this.Read(clause.Left);
                this.Read(clause.Right);
            }

            node.VisitChildren(this);
        }

        // SPEC 8.5.4: whether a specification uses its Origin parameter `name`: in its right-hand side or a clause attached to it; or another Constraint one that
        // its subject declares: in its requirement, or in the subject once more. No declaration may hide the name (SPEC 15.3.4), and what the parser refused
        // counts as a use.
        internal bool Uses(IsKoto clause, string name)
        {
            var used = this.Find(name, clause.Right) is not { Count: 0 } || (!clause.IsAssociatedConstraint && this.Find(name, clause.Left) is not { Count: < 2 });
            var relations = OriginClauses.Get(clause);
            for (var i = 0; i < relations.Count && !used; i++)
            {
                used = this.Find(name, relations[i]) is not { Count: 0 };
            }

            return used;
        }

        // The places, or null where the parser refused some of the part, which may hold any. The next question empties the list.
        internal List<Koto>? Find(string? name, Koto part)
        {
            this.uses.Clear();
            (this.name, this.refused) = (name, false);
            this.Visit(part);
            return this.refused ? null : this.uses;
        }

        private void Read(Koto expression)
        {
            if (OriginParts(expression, out var first, out var second, out _) is { } written && (this.name is null || written == this.name))
            {
                this.uses.Add(expression);
                return;
            }

            if (first is not null)
            {
                this.Read(first);
            }

            if (second is not null)
            {
                this.Read(second);
            }
        }
    }

    /// <summary>The `deferredConstraints` family's one accessor (DECISIONS BU-220): a pass family, a clause's pre-binding decisions
    /// (DeferredConstraint): its binding order and whether its requirement names a non-intrinsic Contract, kept in its module's NodeColumns
    /// at the clause's SyntaxId as a <see cref="ClauseOrder"/>? (null, all-zero, is no decision). It is decided once per Bind run: every
    /// write is BindConstraints' and every read is made while it runs (its passes, BindConditionalPremises' and PairSlotCases' W),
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
