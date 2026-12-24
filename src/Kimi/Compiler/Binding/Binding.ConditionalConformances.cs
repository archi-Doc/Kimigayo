// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 8.3.3 Finality, 15.3.6 (R7-O2 A1+A2; the owner's O-471 (a)): the depth of a bound body's binding, below every obligation's: an
    // answer that read a local region with no answer yet (StaticOrigin, through ValueIn's deferral fact), an Unknown, or a Proven by the bounds
    // that the region has so far (SolvedStatic), depends on that binding (EndAnswer),
    // so its work is forgotten after its outermost request (ForgetDependentCapabilities) and its asker judges it once the body is bound
    // (JudgeErasedOwned). Its second source (SPEC 8.3.3 "held pending"; R7-E3 E3e ruling 20): a program path's Unknown read before the
    // pass's final conformance decision (ResolveConformance; conformancesDecided), a verdict that waits on the bound bodies' validations
    // (ValidateConformances' final reset), so a written occurrence's judgment that read it gives no verdict yet (JudgeOccurrence).
    private const int BodyBinding = -1;

    // SPEC 8.3.3 Recursion (R7-C2e2 e2-3b): the obligations being proven, each open at its depth (the number open when it opened; they
    // nest, every open and close a try/finally pair): a nominal `T is C` while ResolveConformance proves it, keyed by the obligation,
    // not the requester, and a declaration path while VerifyConformance verifies it (every instance), keyed by the path. A request
    // reaching an open one reads no evidence (Unknown).
    private readonly Dictionary<Obligation, int> openObligations = new();

    // SPEC 8.3.3 Finality: the least depth of an open obligation the answers in progress read (int.MaxValue: none), which an answer's
    // reader asks at its boundary (BeginAnswer, EndAnswer).
    private int dependence = int.MaxValue;

    // SPEC 8.6.3, 8.3.3 Finality (R7-C2e2 e2-3b Revision 4, e2-5b): how many of the open obligations the innermost evidence holds pending:
    // those open when it began (BeginEvidence: a requirement's evidence, and an implementation's identification and compatibility, 8.6.3's
    // table); 0 in a formation read (a verification's body, the binding cache's formation, the inferred bindings' collection outside
    // identification: what it forms is judged where written, after the conformance holds). No projection route reads it since O-639 (e)
    // A4-2 (the route reads the gate's rows, SelectedBindings, with no proof); its remaining readers (FormationRead's and the open
    // obligations' reads) go in A4c. Written only by this file's brackets (BeginEvidence, BeginVerification, BeginFormation and their ends)
    // and ResetContracts; read only through HeldPending.
    private int heldObligations;

    // An open obligation's key: an instance's (Type, Contract), or a declaration path being verified.
    private readonly record struct Obligation(BoundType? Type, BindingSymbol? Contract, BoundConformancePath? Path);

    // R7-C3 C3-1b (F's C2 rulings 289-290, 302; SPEC 8.3.2, 8.9.1, 23.1.2): the failed input a path is where evidence or a binding is
    // taken from it: the path when it or its conformance is Invalid (a failed verification, a duplicate or colliding clause, a
    // disagreement: the identity's Invalid, which ResolveConformance, VerifyConformanceAgreement and VerifyInheritedConformance read as
    // Error), else the declared path an inherited path's binding is (DeclaredPath, SPEC 8.6.2) when Invalid; none otherwise. Read by
    // PathEvidence (ResolveConformance's witnesses, after its own identity test) and ProjectionSpecification's route (every selected row,
    // O-639 (e) A4-2), each joining Error resting on it.
    private static BoundConformancePath? FailedPath(BoundConformancePath path)
        => path.Invalid || path.Identity.Invalid ? path : path.DeclaredPath is { Invalid: true } declared ? declared : null;

    // SPEC 8.8.1, F.6: the premise list of a conditional conformance in a struct's or enum's body, after its head (`Self is C`); null for
    // any other node and for a form BindConditionalDeclarations records, whose premises bind in no pass.
    private static SyntaxFormKoto? ConditionalPremises(Koto node)
        => node is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: StructKoto or EnumKoto } syntax && syntax.Operands.Length is 2 or 3 &&
            syntax.Operands[0] is IsKoto && syntax.Operands[1] is SyntaxFormKoto premises ? premises : null;

    private bool SameConformanceType(BoundType? a, BoundType? b, BindingScope scope, QuerySite site)
        => ReferenceEquals(a, b) || (a is not null && b is not null && this.ProveConstraint(this.InternConstraint(new(ConstraintKind.TypeIdentity, this.ContractType(a, scope), this.ContractType(b, scope))), scope, site) == ConstraintProof.Proven);

    // SPEC 8.6.1, 8.2.3: a conformance's bound Contract reference `formal`, in its declaration's terms, names the bound reference
    // `required` of the same Contract for `receiver` when its instance (ConformanceInstance) is one Type with `required` in `scope`, judged
    // as two paths are (SameConformanceType): the substitution can leave a projection over the receiver's arguments that names a Type
    // (`Iter<S.(HasItem).Item>` of `B<SrcI>` is `Iter<i32>`), or a premise of `scope` names one, so the substituted form's reference
    // decides no identity.
    private bool NamesReference(BoundType formal, BoundType receiver, BoundType required, BindingScope scope, QuerySite site)
        => ReferenceEquals(formal.Symbol, required.Symbol) && this.ConformanceInstance(formal, receiver) is { } instance &&
            this.SameConformanceType(instance, required, scope, site);

    private void BindConditionalDeclarations(bool conditions)
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is not SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: DeclarationContainerKoto container } syntax)
            {
                continue;
            }

            if (ConditionalPremises(syntax) is not { } premises)
            {
                this.Record(syntax, BindingFailure.InvalidConstraint, []);
                continue;
            }

            var target = (IsKoto)syntax.Operands[0];
            var outer = this.scopes[container];
            var scope = this.GetScope(syntax, outer);
            if (IsRecovery(target, out _) || IsRecovery(target.Right, out _))
            {
                // SPEC 23.1.2: a head whose subject or ContractReference Parsing rejected (F.6.2) explains the conformance's verdicts.
                this.AddPrerequisite(syntax, IsRecovery(target, out _) ? target : target.Right);
            }

            if (!conditions)
            {
                this.ValidateConditionalBlock(syntax);
                this.BindConstraint(target, outer);
                // A subject other than Self is Parsing's record (F.6.2, ParseConformanceConditions); its head rests (the prerequisite above).
                if (HirTables.Symbol(container)!.Schema!.GenericSlots.Count == 0 || HirTables.Constraint(target) is not { Kind: ConstraintKind.Contract or ConstraintKind.Unresolved } head || premises.Operands.Length == 0)
                {
                    this.Record(syntax, BindingFailure.InvalidConstraint, []);
                    continue;
                }

                if (head.Kind == ConstraintKind.Unresolved)
                {
                    continue; // A pending Contract reference (SPEC 9.2, 9.5) registers nothing yet; the pending loop leaves the conformance and its Type pending (PendingDeclaration).
                }

                var contract = head.Contract!;
                HirTables.WriteClauseFailed(target, false); // G1141-B2: the target clause's own verdict in this pass

                if (this.IsClosedContractGrant(contract, HirTables.Symbol(container)!))
                {
                    this.Record(target, BindingFailure.ClosedContractConformance, []); // SPEC 8.7: the conforming Types of a closed Contract are fixed.
                }
                else if (IntrinsicContract.Of(contract.Intrinsic).Declaration is not BindingFailure.None and var failure)
                {
                    this.Record(target, failure, []); // SPEC 8.7.1: decided by the Type's structure alone.
                }
                else
                {
                    this.RegisterConformanceDeclaration(HirTables.Symbol(container)!, contract, target, scope, premises);
                    if (ReferenceEquals(contract, this.Library.Copy))
                    {
                        this.RegisterCopy(target, container, scope, premises);
                    }
                }

                continue;
            }

            var valid = HirTables.State(syntax) != BindingState.Invalid;
            // Bind ordinary parameter facts before projections, independent of clause order.
            for (var pass = 0; pass < 2; pass++)
            {
                for (var i = 0; i < premises.Operands.Length; i++)
                {
                    if (premises.Operands[i] is not IsKoto condition)
                    {
                        valid = false;
                        continue;
                    }

                    var order = this.DeferredConstraint(condition, scope);
                    if (((order & ClauseOrder.AfterConformances) != 0) != (pass != 0))
                    {
                        continue;
                    }

                    if ((order & ClauseOrder.Semantics) == 0)
                    {
                        this.BindConstraint(condition, scope); // A Semantics premise is bound already (BindSemanticsPremises).
                    }

                    this.AddPrerequisite(syntax, condition);
                    this.AddPrerequisite(target, condition);
                    var subject = HirTables.Constraint(condition)?.Subject ?? HirTables.TypeOf(condition.Left);
                    while (subject?.Kind == BoundTypeKind.AssociatedProjection)
                    {
                        subject = subject.Components[0];
                    }

                    // A pending subject (BindConstraint) is judged by its root, the base its projection chain published.
                    valid &= HirTables.Constraint(condition) is { } requirement && PositiveRequirement(requirement) &&
                        (subject?.Symbol ?? HirTables.Symbol(SubjectBase(condition.Left))) is { } parameter && ContainerSlot(container, parameter) >= 0;
                }

                this.ExpandScopeContractPremises(scope);
            }

            Complete(premises, BoundType.Boolean);
            if (valid)
            {
                Complete(syntax, BoundType.Unit);
            }
            else
            {
                this.Record(syntax, BindingFailure.InvalidConstraint, []);
                this.FailFacts(scope, syntax); // R7-C3: an invalid condition's premises fail with its judgment, never the environment
            }
        }
    }

    private ConstraintProof ResolveConformance(BoundType type, BindingSymbol contract, BindingScope scope, QuerySite site, out BoundConformancePath? evidence)
    {
        evidence = null;

        // SPEC 13.3.3, 13.4.1, 4.6.1, 8.7, 22.1: the built-in row of the Type and the reference's Contract (BuiltinConformance); a
        // composed comparison holds by its parts (R7-C9's Prove).
        if (this.contractHeadersReady && this.BuiltinConformance(type, contract, scope, site) is { Kind: not ImplTable.BuiltinKind.None } builtin)
        {
            return this.DeclarationFailed(contract.Declaration) ? ConstraintProof.Error
                : builtin.Kind == ImplTable.BuiltinKind.Absent ? ConstraintProof.Refuted
                : builtin.Kind == ImplTable.BuiltinKind.Composed ? this.ComparisonProof(type, contract, scope, site, false, out _) : ConstraintProof.Proven;
        }

        // SPEC 8.3: a primitive's conformances are its intrinsic capabilities and the built-in comparison and formatting
        // conformances above; no declaration can add another (SPEC 8.7.1), so its fixed environment refutes the rest. Never
        // has none of the built-in ones (SPEC 3.1.3).
        if (this.contractHeadersReady && this.capabilityMode == BindingMode.Final && type.Kind == BoundTypeKind.Primitive &&
            contract.Intrinsic == IntrinsicKind.None)
        {
            return this.DeclarationFailed(contract.Declaration) ? ConstraintProof.Error : ConstraintProof.Refuted;
        }

        // SPEC 22.1: the standard collections declare their conformances in Kimigayo behind their compiler-managed kinds.
        if (!this.contractHeadersReady || type.Kind is not (BoundTypeKind.Nominal or BoundTypeKind.Constructed or BoundTypeKind.Array or BoundTypeKind.Dictionary or BoundTypeKind.Slice) || type.Symbol is not { } symbol)
        {
            return ConstraintProof.Unknown;
        }

        if (this.OperandContexts(type).Invalid || this.DeclarationFailed(contract.Declaration))
        {
            return ConstraintProof.Error;
        }

        // SPEC 8.6.1, 8.9, 9.7.1: the one conformance the Contract's reference selects, the own reference of the Contract that a member of its
        // outer Type names included; an ambiguous selection (two colliding direct conformances) stays undecided here.
        var identity = this.SelectConformance(type, contract.Type!, scope, site, out var candidates);
        if (identity is null)
        {
            return candidates == 0 && this.capabilityMode == BindingMode.Final && !this.PathNotRuledOut(type, symbol, contract, scope, site) ? ConstraintProof.Refuted : ConstraintProof.Unknown;
        }

        if (identity.Invalid)
        {
            return ConstraintProof.Error;
        }

        var key = new Obligation(type, contract, null);
        if (!this.OpenObligation(key))
        {
            return ConstraintProof.Unknown;
        }

        try
        {
            this.BeginProof(site); // The paths are one disjunction (DECISIONS BU-22).
            this.ScopeReads.Conformance = identity; // The R fact a Refuted answer hands on (PLAN G1386), before any its paths' proofs read.
            var result = ConstraintProof.Refuted;
            for (var i = 0; i < this.impls.PathsOf(identity).Count; i++)
            {
                var path = this.impls.PathsOf(identity)[i];
                var definition = this.VerifyConformance(path);
                if (definition == ConstraintProof.Unknown && path.InProgram && !this.conformancesDecided)
                {
                    this.ReadBodyBinding(); // BodyBinding's second source: a program path before the pass's final conformance decision.
                }

                if (path.Unsupported && this.conformanceChecks == 0)
                {
                    // SPEC 23.1.1, 23.1.2: a check that needs a conformance limited by OCC-X rests on its one record (TakeFailedCause).
                    this.failedCause ??= path;
                    definition = ConstraintProof.Error;
                }

                // SPEC 8.3.2 Closed world: a path's evidence is its definition and its condition (CombineProof, R7-M286), except that a
                // path whose definition is unverified (Unknown) stays Unknown whatever its condition: the rule before R7-M286, kept.
                var condition = this.PathEvidence(path, type, scope, QuerySite.Nested);
                var available = definition == ConstraintProof.Unknown ? definition : CombineProof(definition, condition, true);
                result = CombineProof(result, available, false);
                if (available == ConstraintProof.Proven)
                {
                    evidence ??= path;
                }
            }

            if (result == ConstraintProof.Proven)
            {
                result = CombineProof(result, this.InstanceFormation(type, scope, QuerySite.Nested), true);
            }

            if (result != ConstraintProof.Proven)
            {
                evidence = null;
            }

            return this.EndProof(result);
        }
        finally
        {
            this.openObligations.Remove(key);
        }
    }

    // SPEC 13.3.3, 8.7.4, 8.2.3 (R7-V2c): the built-in row (ImplTable.Builtin, keyed on the reference's Contract declaration) of a Type
    // in `scope` and a bound Contract reference, None where none applies: the reference's argument SPEC fixes (the row's column,
    // ImplTable.FixedArgument: an arithmetic reference's is Self, `C<Self>`) is judged first, once: one Type with it in `scope`
    // (SameConformanceType), as a projection naming it is (`i32 is Addable<U.(HasItem).Item>` with SrcI for U); then the row applies
    // (`Wrapping<T>`'s Entailed row by its head: `T is PrimitiveInteger` is its formation, SPEC 3.1.1, O-639 (e) A3; an abstract T's
    // arithmetic is PrimitiveInteger's refinement, SPEC 8.7.4, no row).
    private ImplTable.BuiltinRow BuiltinConformance(BoundType type, BindingSymbol contract, BindingScope scope, QuerySite site)
        => ArithmeticContractSyntax.Identity(contract) is { } id && ImplTable.FixedArgument(id, type) is { } fixedArgument &&
            (contract.Type is not { Components: [var counterpart] } || !this.SameConformanceType(counterpart, fixedArgument, scope, site))
            ? default : ImplTable.Builtin(type, contract);

    // The start of an answer whose dependence a reader asks: the depth now, and the dependence and the deferral fact of the answers
    // enclosing it.
    private (int Depth, int Enclosing, bool Unbounded) BeginAnswer()
    {
        var mark = (this.openObligations.Count, this.dependence, this.readsUnboundedRegion);
        (this.dependence, this.readsUnboundedRegion) = (int.MaxValue, false);
        return mark;
    }

    // SPEC 8.3.3 Finality ("a fact depends on a judgment when it does not hold with that judgment's result held pending"): whether the
    // answer begun at `mark`, with `verdict`, depends on an obligation open before it began: it read one (an obligation opened and closed
    // inside it reads at or above its depth) and is Unknown. A re-entry reads Unknown, so the answer already holds the obligation pending,
    // and the proof rules are monotone in an Unknown operand: a Proven or Refuted answer stays decided whatever the obligation settles to
    // (Error absorbs, but a failed obligation has its own record: record selection, Q13), so it depends on none; but on the
    // body's binding where a region gave it by the bounds recorded so far (StaticOrigin's deferral fact). The enclosing answers keep what
    // it read.
    private bool EndAnswer((int Depth, int Enclosing, bool Unbounded) mark, ConstraintProof verdict)
    {
        var (read, soFar) = (this.dependence < mark.Depth, this.readsUnboundedRegion);
        this.dependence = Math.Min(mark.Enclosing, this.dependence);
        this.readsUnboundedRegion |= mark.Unbounded;
        return verdict == ConstraintProof.Unknown ? read : soFar;
    }

    // SPEC 8.6.3: the start of an evidence, an answer holding pending every obligation open when it began (heldObligations): a requirement's
    // (ProveRequirement), or an implementation's identification or compatibility with a requirement (R7-C2e2 e2-5b: MatchesRequirement,
    // CompatibleRequirement, VerifyPropertyRequirement). Inside a formation read it raises that read's 0 to the open count; its end restores it.
    // It begins its query of contractParts (evidenceQuery, design R3.1.1), which every ContractType call inside it continues and its
    // end ends (EndEvidence, in its caller's finally).
    private (int Depth, int Enclosing, bool Unbounded, int Held, uint Evidence) BeginEvidence()
    {
        var mark = this.BeginAnswer();
        var (held, evidence) = (this.heldObligations, this.evidenceQuery);
        this.heldObligations = mark.Depth;
        this.evidenceQuery = this.contractParts.Begin(this.storageVersion);
        return (mark.Depth, mark.Enclosing, mark.Unbounded, held, evidence);
    }

    // The evidence's verdict: Unknown when it depends on an obligation it held pending (EndAnswer; `held`), since it then supplies none.
    private ConstraintProof EndEvidence((int Depth, int Enclosing, bool Unbounded, int Held, uint Evidence) mark, ConstraintProof verdict, out bool held)
    {
        this.contractParts.End(this.evidenceQuery);
        (this.heldObligations, this.evidenceQuery) = (mark.Held, mark.Evidence);
        held = this.EndAnswer((mark.Depth, mark.Enclosing, mark.Unbounded), verdict) && verdict == ConstraintProof.Unknown;
        return verdict;
    }

    // Whether the evidence in progress holds pending the obligation at `depth` (int.MaxValue: none).
    private bool HeldPending(int depth) => depth < this.heldObligations;

    // Whether no evidence in progress holds an obligation pending: a formation read (the outermost obligation not held).
    private bool FormationRead => !this.HeldPending(0);

    // Opens an obligation at the next depth; when it is open already, the request reads no evidence there: false, and the answers in
    // progress read it.
    private bool OpenObligation(Obligation key)
    {
        ref var depth = ref CollectionsMarshal.GetValueRefOrAddDefault(this.openObligations, key, out var open);
        if (open)
        {
            this.dependence = Math.Min(this.dependence, depth);
            this.unkeyedReads++; // Held or not: the evidence holding it can begin inside the formation that reads it.
            return false;
        }

        depth = this.openObligations.Count - 1;
        this.evidenceReads++; // A fresh open: the same throughout the evidence in progress (CC-77 P1).
        return true;
    }

    // The answers in progress read a local region with no answer yet, or a program path's pending Unknown: they depend on the body's
    // binding (BodyBinding), which moves on apart from every evidence, so an image over it holds for its call only (unkeyedReads).
    private void ReadBodyBinding()
    {
        this.dependence = Math.Min(this.dependence, BodyBinding);
        this.unkeyedReads++;
    }

    // Whether a request reaching `key` finds it open (it then reads no evidence, and the answers in progress read it).
    private bool ReadOpen(Obligation key)
    {
        if (!this.openObligations.TryGetValue(key, out var depth))
        {
            return false;
        }

        this.dependence = Math.Min(this.dependence, depth);
        this.unkeyedReads++; // As OpenObligation's open arm.
        return true;
    }

    // SPEC 8.3.3 Recursion, 8.6.3 (R7-C2e2 e2-3b Revision 4, e2-5b): opens a declaration path's verification (VerifyConformance,
    // VerifyInheritedConformance); false when it is open already. Its body is a formation read (a specification's identity atom, the
    // signatures' formation: judged where written, after the conformance holds), so it holds no obligation pending (`held`, the enclosing
    // count, which EndVerification restores); its requirements' evidence and each implementation's identification and compatibility do
    // (BeginEvidence).
    private bool BeginVerification(BoundConformancePath path, out (int Held, uint Evidence) held)
    {
        var opened = this.OpenObligation(new(null, null, path));
        held = opened ? this.BeginFormation() : (this.heldObligations, this.evidenceQuery);
        return opened;
    }

    private void EndVerification(BoundConformancePath path, (int Held, uint Evidence) held)
    {
        this.openObligations.Remove(new(null, null, path));
        this.EndFormation(held);
    }

    // SPEC 8.6.3: a formation read inside whatever answer reads it (a verification's body, the binding cache's formation, the inferred
    // bindings' collection outside identification): what it forms is judged where written, so it holds no obligation pending and reads
    // no evidence query (evidenceQuery: each ContractType call its own, as outside every evidence); EndFormation restores both.
    private (int Held, uint Evidence) BeginFormation()
    {
        var held = (this.heldObligations, this.evidenceQuery);
        (this.heldObligations, this.evidenceQuery) = (0, 0);
        return held;
    }

    private void EndFormation((int Held, uint Evidence) held) => (this.heldObligations, this.evidenceQuery) = held;

    // Whether a declaration path is being verified (its obligation open).
    private bool Verifying(BoundConformancePath path) => this.openObligations.ContainsKey(new(null, null, path));

    // SPEC 8.6.1, 8.6.3, 8.3.1: evidence about an instance of a generic declaration (a conformance, a capability, a stored instance)
    // holds only for the bindings the declaration's Constraints allow, so it rests on those Constraints at the instance's arguments (the
    // formation step's declaration context and Constraints, EndTypeFormation; R7-C2e2 e2-3b R2.5), each proven with SPEC 8.3.3's re-entry
    // rule: a Constraint whose obligation is open supplies none. An argument's own formation is its written site's, judged there. SPEC
    // 15.3.3, 15.6.1 (owner O-866 (A)): the declaration's Origin clauses and formation rows are each use's obligations, proven where the
    // Type is used, and decide no evidence, so the step's Origin part (BeginTypeFormation, PLAN G1459's temporary judge) is not run.
    private ConstraintProof InstanceFormation(BoundType type, BindingScope scope, QuerySite site)
    {
        if (type.Symbol is not { Declaration: DeclarationContainerKoto declaration, Schema.GenericSlots.Count: > 0 } symbol)
        {
            return ConstraintProof.Proven;
        }

        if (type.Components.Count != symbol.Schema.GenericSlots.Count)
        {
            return ConstraintProof.Unknown;
        }

        if (this.InvalidDeclarationContext(declaration))
        {
            return ConstraintProof.Error;
        }

        this.BeginProof(site);
        return this.EndProof(this.EndTypeFormation(type, scope, UnresolvedTypeDeclarationContext(declaration) ? ConstraintProof.Unknown : ConstraintProof.Proven));
    }

    // SPEC 8.3.2's closed world before ResolveConformance refutes: a conformance to the required reference's Contract declaration is a
    // path not ruled out unless its instance (ConformanceInstance) is known to differ from the required one, both in the scope's terms
    // (IdentityRefuted), or each of its paths' own conditions is Refuted (PLAN G866). The walk opens the obligation as
    // ResolveConformance does (openObligations); a request reaching it open reads no evidence and rules out nothing.
    private bool PathNotRuledOut(BoundType type, BindingSymbol symbol, BindingSymbol contract, BindingScope scope, QuerySite site)
    {
        if (!HasArguments(contract) || contract.Type is not { } required || this.ConformancesOf(symbol) is not { } bindings)
        {
            return false;
        }

        var key = new Obligation(type, contract, null);
        if (!this.OpenObligation(key))
        {
            return true;
        }

        try
        {
            for (var i = 0; i < bindings.Count; i++)
            {
                if (bindings[i].Contract.Type is { } formal && ReferenceEquals(formal.Symbol, required.Symbol) && this.ConformanceInstance(formal, type) is { } instance &&
                    !this.IdentityRefuted(instance, required, scope, out var read))
                {
                    for (var p = 0; p < this.impls.PathsOf(bindings[i]).Count; p++)
                    {
                        if (this.ProveConformanceConditions(this.impls.PathsOf(bindings[i])[p], type, scope, site) != ConstraintProof.Refuted)
                        {
                            this.ReadIdentityLimit(null, scope, read); // G1406-11 C-a: an answer resting on a Limited reading's Unknown is refused
                            return true;
                        }
                    }
                }
            }

            return false;
        }
        finally
        {
            this.openObligations.Remove(key);
        }
    }

    // R7-C3 C3-1b (F's C2 rulings 289-290; SPEC 8.3.2, 23.1.2): where evidence is taken from a path (ResolveConformance), a failed input
    // (FailedPath) rests on the path (its Use failed, derived where linked), so no witness of it is read; otherwise the path's conditions.
    // A test of whether a path can apply reads the conditions alone
    // (ProveConformanceConditions): an Invalid path is never evidence that the conformance does not apply (8.3.2 closed world).
    private ConstraintProof PathEvidence(BoundConformancePath path, BoundType type, BindingScope scope, QuerySite site)
        => FailedPath(path) is { } failed ? this.JoinOrSettle(ConstraintProof.Error, failed, null) : this.ProveConformanceConditions(path, type, scope, site);

    // SPEC 8.8.2: the declared path's conditions at the declared Self at this Type (DeclaredPathAt); Unknown where it does not form.
    private ConstraintProof ProveConformanceConditions(BoundConformancePath path, BoundType type, BindingScope scope, QuerySite site)
        => this.DeclaredPathAt(path, type) is { } declared ? this.ProveConditionalPremises(declared.Path.Premises, declared.Type, scope, site) : ConstraintProof.Unknown;

    // SPEC 8.9.2, 8.8.2 (PLAN G2242, G2923): whether no use has the path at this Type, so that it is none of the available ones, over which
    // what a conformance's evidence gives is read: the one question of a well-formed Type's (AddEvidenceRows, Given) and of a record's
    // (PathWays). Its conditions are Refuted there; where they are Unknown a use may have proven them, so it counts. A premise judges
    // nothing: the question names no site and leaves what the judgment in progress, and the last one, read as it is.
    private bool Unavailable(BoundConformancePath path, BoundType type, BindingScope scope)
    {
        var (reads, unknown, clause, cause) = (this.ScopeReads, this.failedUnknown, this.failedClause, this.failedCause);
        var proof = this.ProveConformanceConditions(path, type, scope, QuerySite.Nested);
        (this.ScopeReads, this.failedUnknown, this.failedClause, this.failedCause) = (reads, unknown, clause, cause);
        return proof == ConstraintProof.Refuted;
    }

    private ConstraintProof ProveConditionalPremises(SyntaxFormKoto? premises, BoundType type, BindingScope scope, QuerySite site)
    {
        if (premises is null)
        {
            return ConstraintProof.Proven;
        }

        // The conditional conformance's own failure, as its owner decides it: a premise error keeps the context (SPEC 8.2.3), so the
        // conditions are judged and the error is the scope's one record, not the target's again: the reading check rests on it.
        if (premises.Parent is { } conditional && this.ReadFailedDeclaration(conditional) is not null)
        {
            return ConstraintProof.Error;
        }

        this.BeginProof(site);
        var result = ConstraintProof.Proven;
        ClauseFact? conditions = null;
        for (var i = 0; i < premises.Operands.Length; i++)
        {
            var condition = (IsKoto)premises.Operands[i];
            var bound = this.SubstitutedPremise(condition, type, scope);
            var limit = this.ScopeReads.Limit;
            var proof = bound is null ? ConstraintProof.Unknown : this.ProveConstraint(bound, scope, QuerySite.Nested);
            if (proof != ConstraintProof.Proven)
            {
                var onLimit = proof == ConstraintProof.Unknown && this.ScopeReads.Limit is { } read && !ReferenceEquals(read, limit);
                conditions = FirstAtVerdict(conditions, new(condition, bound, proof, onLimit));
            }

            result = CombineProof(result, proof, true);
        }

        var verdict = this.EndProof(result);
        this.LeaveClause(conditions, result); // The conditions are a clause list (G351a).
        return verdict;
    }

    // SPEC 8.8.2 "a proof of P for the substituted arguments": a condition at `type`'s arguments in `scope`, as ProveConditionalPremises
    // proves it and an inferred header's walk follows it (DemandPremiseHeaders). A Type's clause writes no Contract's Self, so one in it here
    // is of `type`'s arguments, the Self of the Contract around `scope`, never `type` (PLAN G2956).
    private BoundConstraint? SubstitutedPremise(IsKoto condition, BoundType type, BindingScope scope)
        => HirTables.Constraint(condition) is { } written ? this.ContractConstraint(this.StoredConstraint(written, type), scope, null) : null;
}
