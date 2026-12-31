// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    /// <summary>The most conformances that the proof of one may evaluate, itself included; one that is kept counts once (SPEC 8.3.3 Limits; PLAN G3461): a Type that
    /// grows at each step by several associated Types asks for a new one without an end, 2^n of them where it is n steps tall (TypeHeightLimit).</summary>
    internal const int ProofLimit = 1 << 10;

    // SPEC 8.3.3 Finality, 15.3.6 (R7-O2 A1+A2; the owner's O-471 (a)): whether the answers in progress read a bound body's binding,
    // apart from the open obligations that they read (dependence), since no body moves inside an inference request (ProofInRequest). An
    // answer that read a local region with no answer yet (StaticOrigin, through ValueIn's deferral fact), an Unknown, or a Proven by the
    // bounds that the region has so far (SolvedStatic), depends on that binding (EndAnswer), so its work is forgotten after its outermost request (ForgetDependentCapabilities) and its asker judges it once the body is bound
    // (JudgeErasedOwned). Its second source (SPEC 8.3.3 "held pending"; R7-E3 E3e ruling 20): a program path's Unknown read before the
    // pass's final conformance decision (ResolveConformance; conformancesDecided), a verdict that waits on the bound bodies' validations
    // (ValidateConformances' start), so a written occurrence's judgment that read it gives no verdict yet (JudgeOccurrence).
    private bool readsBodyBinding;

    // One proof of `T is C` kept while others are open (KeepsProofs, ProofInRequest): its evidence, the facts it left in its proof scope and what it
    // rests on. One that met a state with no answer (AwaitState) is kept for that evaluation alone, GivenUpIn its number (InferenceEvaluations).
    private readonly record struct RequestProof(ConstraintProof Proof, BoundConformancePath? Evidence, ProofReads Reads, bool Body, bool Unbounded, bool Unready, bool Unkeyed, bool Given, int? GivenUpIn);

    // What such a proof may rest on beside its proposition and its scope: the scope's premises (Serial), the hold of the open request (-1 outside one), the states of the Origins and of the region graph, by which
    // a premise environment is versioned too (BeginRequest), the kind of read (FormationRead; Reading: below a reading that forms, where each look-up reads the written facts alone, FormReading), and the question that it is a part of: whether a Type's given conditions are read, a conformance checked (PathsProof), a closure's receiver permitted, an opened receiver asked for, and in which body.
    // Evaluation: that of the capability work which asks it (CapabilityEvaluationWork; 0 outside every work), since the works it reads begin Unknown, rise between
    // two evaluations and requeue only the work that read them (RequestCapability).
    private readonly record struct ProofState(int Serial, int Hold, int Origins, int Regions, bool Formation, bool Reading, bool Given, bool Checked, bool Permitted, SourceRef Opening, ExecutableBody Body, int Evaluation);

    // SPEC 8.3.3 Recursion (R7-C2e2 e2-3b): the obligations being proven, each open at its depth (the number open when it opened; they
    // nest, every open and close a try/finally pair): a nominal `T is C` while ResolveConformance proves it, keyed by the obligation,
    // not the requester, and a declaration path while VerifyConformance verifies it (every instance), keyed by the path. A request
    // reaching an open one reads no evidence (Unknown).
    private readonly Dictionary<Obligation, int> openObligations = new();

    // The conformances that the outermost proof in progress has asked so far (ProveWays), 0 outside every proof. A verification of a declaration's path
    // begins at 0: it is a question of its own, asked once for the path, by whichever proof comes first.
    private int proofSteps;

    /// <summary>Gets the proofs of <c>T is C</c> evaluated in this compilation where proofs are kept (KeepsProofs, ProofInRequest), which the scaling checks read.</summary>
    internal int RequestProofWork { get; private set; }

    // SPEC 8.3.3 Finality: the least depth of an open obligation the answers in progress read (int.MaxValue: none), which an answer's
    // reader asks at its boundary (BeginAnswer, EndAnswer).
    private int dependence = int.MaxValue;

    // The least number of obligations that were open where a table of identity classes began to form which the proof in progress asked for and, since it
    // still forms, did not get (ReadingOf; int.MaxValue: none). Where it began around the proof, the proof reads less than once the table stands.
    private int formingRead = int.MaxValue;

    // SPEC 8.6.3, 8.3.3 Finality (R7-C2e2 e2-3b Revision 4, e2-5b): how many of the open obligations the innermost evidence holds pending:
    // those open when it began (BeginEvidence: a requirement's evidence, and an implementation's identification and compatibility, 8.6.3's
    // table); 0 in a formation read (a verification's body, the binding cache's formation, the inferred bindings' collection outside
    // identification: what it forms is judged where written, after the conformance holds). No projection route reads it since O-639 (e)
    // A4-2 (the route reads the gate's rows, SelectedBindings, with no proof); its remaining readers (FormationRead's and the open
    // obligations' reads) go in A4c. Written only by this file's brackets (BeginEvidence, BeginVerification, BeginFormation and their ends)
    // and ResetContracts; read only through HeldPending.
    private int heldObligations;

    // The scaling rows' measure: the times that a conformance was asked whether it names a reference (NamesReference) in this compilation.
    internal int ReferenceWork { get; private set; }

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
    // any other node and for a form RegisterConditionalConformances records, whose premises bind in no pass.
    private static SyntaxFormKoto? ConditionalPremises(Koto node)
        => node is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: StructKoto or EnumKoto } syntax && syntax.Operands.Length is 2 or 3 &&
            syntax.Operands[0] is IsKoto && syntax.Operands[1] is SyntaxFormKoto premises ? premises : null;

    // SPEC 8.2.3, 8.3.2: whether the head of `type` is a declaration, which alone states conformances. SPEC 22.1: the standard collections declare theirs
    // in Kimigayo behind their compiler-managed kinds.
    private static bool HasDeclaredHead(BoundType type)
        => type.Kind is BoundTypeKind.Nominal or BoundTypeKind.Constructed or BoundTypeKind.Array or BoundTypeKind.Dictionary or BoundTypeKind.Slice;

    // SPEC 23.1.2: an Error over an Invalid conformance (a duplicate or colliding clause, a disagreement) rests on the record that made it
    // so, at its first failed path's use, or at that path's clause where the use inherits it.
    private ConstraintProof ErrorFrom(BoundConformance conformance)
    {
        foreach (var path in this.impls.PathsOf(conformance))
        {
            if ((this.HasFailureCauses(path.Use) ? path.Use : this.HasFailureCauses(path.Declaration) ? path.Declaration : null) is { } failed)
            {
                return this.ErrorFrom(failed);
            }
        }

        return ConstraintProof.Error;
    }

    private bool SameConformanceType(BoundType? a, BoundType? b, BindingScope scope, QuerySite site)
        => ReferenceEquals(a, b) || (a is not null && b is not null && this.ConformanceTypeProof(a, b, scope, site) == ConstraintProof.Proven);

    private ConstraintProof ConformanceTypeProof(BoundType a, BoundType b, BindingScope scope, QuerySite site)
        => ReferenceEquals(a, b) ? ConstraintProof.Proven
            : this.ProveConstraint(this.InternConstraint(new(ConstraintKind.TypeIdentity, this.ContractType(a, scope), this.ContractType(b, scope))), scope, site);

    // SPEC 8.6.1, 8.2.3: a conformance's bound Contract reference `formal`, in its declaration's terms, names the bound reference
    // `required` of the same Contract for `receiver` when its instance (ConformanceInstance) is one Type with `required` in `scope`, judged
    // as two paths are (SameConformanceType): the substitution can leave a projection over the receiver's arguments that names a Type
    // (`Iter<S.(HasItem).Item>` of `B<SrcI>` is `Iter<i32>`), or a premise of `scope` names one, so the substituted form's reference
    // decides no identity.
    private bool NamesReference(BoundType formal, BoundType receiver, BoundType required, BindingScope scope, QuerySite site)
    {
        this.ReferenceWork++;
        return ReferenceEquals(formal.Symbol, required.Symbol) && this.ConformanceInstance(formal, receiver) is { } instance &&
            this.SameConformanceType(instance, required, scope, site);
    }

    // SPEC 8.2.3, 8.3.2: whether `formal` is not known to differ from `required` for `receiver` in `scope` (IdentityRefuted): for some Types it may name it.
    private bool MayNameReference(BoundType formal, BoundType receiver, BoundType required, BindingScope scope, out IdentityClasses? read)
    {
        read = null;
        return this.ConformanceInstance(formal, receiver) is { } instance && !this.IdentityRefuted(instance, required, scope, out read);
    }

    // SPEC 8.8.1: the premises of each conditional conformance, in its own scope, after its head was registered or recorded
    // (RegisterConditionalConformances); a condition is a positive requirement on a parameter of the Type.
    private void BindConditionalPremises()
    {
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is not SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: DeclarationContainerKoto container } syntax ||
                ConditionalPremises(syntax) is not { } premises)
            {
                continue;
            }

            var target = (IsKoto)syntax.Operands[0];
            var scope = this.GetScope(syntax, this.scopes[container]);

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
                    if (HirTables.Constraint(condition) is not { } requirement || !PositiveRequirement(requirement) ||
                        (subject?.Symbol ?? HirTables.Symbol(SubjectBase(condition.Left))) is not { } parameter || ContainerSlot(container, parameter) < 0)
                    {
                        // SPEC 23.1.2: a condition that failed by its own check, or the name it could not resolve, is an input; one that
                        // formed and is no condition of the container's Parameters (SPEC 8.8.1) is the conformance's own failure.
                        this.Record(syntax, BindingRequirement.InvalidConstraint, (this.FailedInput(condition) ?? this.FailedInput(this.FailedRequirementPart(condition))) is { } input ? [input] : []);
                        valid = false;
                    }
                }
            }

            Complete(premises, BoundType.Boolean);
            if (valid)
            {
                Complete(syntax, BoundType.Unit);
            }
            else
            {
                this.FailFacts(scope, syntax); // R7-C3: an invalid condition's premises fail with its judgment, never the environment
            }
        }
    }

    // SPEC 8.3.2, 8.3.3, 8.6.1 (PLAN G2658): what all the ways of a Type to a bound Contract reference say, and a path that gives a Proven one. A way
    // is a path of a declared conformance whose reference is not known to differ from the asked one; the answer is their disjunction, in which no
    // order of the declarations enters: the paths of every conformance that names the reference, then, where these are Refuted, what an undecided
    // reference leaves open (PathNotRuledOut). What no declaration states is ConformanceEvidence's, this member's one judging caller: a built-in
    // Type is Unknown here.
    private ConstraintProof ResolveConformance(BoundType type, BindingSymbol contract, BindingScope scope, QuerySite site, out BoundConformancePath? evidence)
    {
        evidence = null;

        if (!this.ConformancesAnswer || !HasDeclaredHead(type) || type.Symbol is null)
        {
            return ConstraintProof.Unknown;
        }

        if (this.OperandContexts(type).Invalid || this.DeclarationFailed(contract.Declaration))
        {
            return this.ErrorFrom(this.InvalidOperandContext(type) ?? contract.Declaration);
        }

        // SPEC 8.6.1, 8.9, 9.7.1: whether a conformance names the Contract's reference, the own reference of the Contract that a member of its
        // outer Type names included; an ambiguous selection (two colliding direct conformances) stays undecided here. At a key a reference that
        // holds an Origin is one for each declared Origin in its place, so none is known to name it (KeyScope).
        var candidates = 0;
        var joined = this.IsKeyView(scope) && contract.Type is { CarriesOrigin: true };
        var selected = joined ? null : this.SelectConformance(type, contract.Type!, scope, site, out candidates);
        if (selected is null && (candidates != 0 || this.capabilityMode != BindingMode.Final || !HasArguments(contract)))
        {
            return candidates == 0 && this.capabilityMode == BindingMode.Final ? this.NoWay(type, contract, null, scope) : ConstraintProof.Unknown;
        }

        return this.KeepsProofs ? this.ProofInRequest(type, contract, selected, candidates, scope, site, out evidence) : this.ProveWays(type, contract, selected, candidates, scope, site, out evidence);
    }

    // Whether each proof of `T is C` is kept for those that ask it again (ProofInRequest): in an inference request, a walk of evidence (EvidenceOf)
    // or an open obligation.
    private bool KeepsProofs => this.InferenceRequestOpen || this.evidenceWalks != 0 || this.openObligations.Count != 0;

    // SPEC 8.3.3 Finality, 8.5.5 Completion (PLAN G3554, G3923, G3460): ProveWays where proofs are kept (KeepsProofs), each `T is C` evaluated once for
    // a state of what it may rest on (ProofState): a Type whose parts recur, or Contracts that meet again, ask it at every occurrence, a walk at each
    // conformance that rests on it, and a Type that states a clause and conditions its conformance on it for both. An answer that rests on an
    // obligation open around it is not kept, nor one on a table of classes that forms around it (formingRead), nor one past a limit (inferenceLimited, only a request's;
    // ProofLimit), nor one whose cause is in the channel alone (failedCause); one that rests on the body's binding is, in the state of its Origins. The key leaves out the running site: a reader
    // asks it only where a premise or a source has failed, so it moves a cause, no answer. A kept answer and a computed one leave the same facts:
    // what the proof read (ProofReads) and what it rests on; its `evidence` may be another path of the disjunction, which none of its askers reads
    // (ConformanceEvidence). While the evaluation waits (inferenceWaits) nothing is proven: no answer would be kept, so each occurrence would prove
    // its conformance again, 2^n times for n Contracts that each ask the next one twice. The proof that met the state with no answer is kept for that
    // evaluation (GivenUpIn), so a later source of the run (NextSource) waits where the first one did: the state gets its answer in an evaluation of its
    // own alone, a later one (AnswerStates). There the proof is made again, since it may then have an answer.
    private ConstraintProof ProofInRequest(BoundType type, BindingSymbol contract, BoundConformance? selected, int candidates, BindingScope scope, QuerySite site, out BoundConformancePath? evidence)
    {
        this.BeginProof(site); // First, as it may open the site that the key names.
        var (hold, asking) = (this.InferenceRequestOpen ? this.inferenceOpen.Hold : -1, this.openingCall is { } call ? SourceRef.Of(call) : default);
        var state = new ProofState(SerialOf(scope), hold, this.originStateVersion, this.regionVersion, this.FormationRead, this.readingForms, this.readsGiven, this.conformanceChecks != 0, this.permitClosureReceivers, asking, this.formingBody, this.capabilityConsumer is null ? 0 : this.CapabilityEvaluationWork);
        var key = (type, contract, scope, state);
        if (!this.requestProofs.TryGetValue(key, out var known) || (known.GivenUpIn is { } evaluation && evaluation != this.InferenceEvaluations))
        {
            if (this.inferenceWaits)
            {
                evidence = null;
                this.unkeyedReads++; // No answer, as a read of a state with none: what is formed over it is kept for its call only.
                return this.EndProof(ConstraintProof.Unknown);
            }

            var (mark, cause, forming) = (this.BeginAnswer(), this.failedCause, this.formingRead);
            this.formingRead = int.MaxValue;
            var (unready, unkeyed, given, provisional) = (this.unreadyReads, this.unkeyedReads, this.givenReads, this.ProvisionalReads + this.unsettledReads);
            var proof = this.ProveWays(type, contract, selected, candidates, scope, QuerySite.Nested, out evidence);
            known = new(proof, evidence, this.ScopeReads, this.readsBodyBinding, this.readsUnboundedRegion, this.unreadyReads != unready, this.unkeyedReads != unkeyed, this.givenReads != given, this.inferenceWaits ? this.InferenceEvaluations : null);
            var open = (proof == ConstraintProof.Unknown && this.dependence < mark.Depth) || this.formingRead <= mark.Depth;
            this.formingRead = Math.Min(forming, this.formingRead);
            _ = this.EndAnswer(mark, proof);
            this.RequestProofWork++;
            var caused = this.failedCause != cause || (proof == ConstraintProof.Error && known.Reads.Error is null);
            if (!open && !caused && !this.inferenceLimited && this.proofSteps < ProofLimit && this.ProvisionalReads + this.unsettledReads == provisional)
            {
                this.requestProofs[key] = known;
            }

            return this.EndProof(proof);
        }

        evidence = known.Evidence;
        this.inferenceWaits |= known.GivenUpIn is not null;
        this.readsBodyBinding |= known.Body;
        this.readsUnboundedRegion |= known.Unbounded;
        this.unreadyReads += known.Unready ? 1 : 0;
        this.unkeyedReads += known.Unkeyed ? 1 : 0;
        this.givenReads += known.Given ? 1 : 0;
        this.evidenceReads++; // The obligation that the computation opened (OpenObligation).
        this.ScopeReads = known.Reads;
        return this.EndProof(known.Proof);
    }

    // The end of what keeps the proofs, which go with the outermost (KeepsProofs).
    private void EndProofs()
    {
        if (!this.KeepsProofs)
        {
            this.requestProofs.Clear();
        }
    }

    // The ways of ResolveConformance, in its obligation: `selected` stands for the `candidates` conformances that name the reference (SelectConformance).
    private ConstraintProof ProveWays(BoundType type, BindingSymbol contract, BoundConformance? selected, int candidates, BindingScope scope, QuerySite site, out BoundConformancePath? evidence)
    {
        evidence = null;
        var key = new Obligation(type, contract, null);
        if (!this.OpenObligation(key))
        {
            return ConstraintProof.Unknown;
        }

        var asked = this.proofSteps;
        try
        {
            this.BeginProof(site); // The ways are one disjunction (DECISIONS BU-22).
            if (asked == ProofLimit)
            {
                this.RefuseProof(scope, BindingRequirement.AnalysisLimit);
                return this.EndProof(ConstraintProof.Unknown);
            }

            this.proofSteps++;
            this.ScopeReads.Conformance = selected; // The R fact a Refuted answer hands on (PLAN G1386), before any the paths' proofs read.
            var result = ConstraintProof.Refuted;
            foreach (var identity in new ConformancesTo(this, type, contract.Declaration))
            {
                if (candidates > 1 ? this.NamesReference(identity.Contract.Type!, type, contract.Type!, scope, QuerySite.Nested) : ReferenceEquals(identity, selected))
                {
                    result = CombineProof(result, identity.Invalid ? this.ErrorFrom(identity) : this.PathsProof(identity, type, scope, ref evidence), false);
                }
            }

            if (result == ConstraintProof.Refuted)
            {
                result = this.NoWay(type, contract, selected, scope);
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
            this.proofSteps = asked == 0 ? 0 : this.proofSteps;
            this.openObligations.Remove(key);
            this.EndProofs();
        }
    }

    // The disjunction of the paths of `identity`, which names the reference that ResolveConformance proves at `type`, in its proof scope; `evidence`
    // the first path of the ways that is Proven.
    private ConstraintProof PathsProof(BoundConformance identity, BoundType type, BindingScope scope, ref BoundConformancePath? evidence)
    {
        var result = ConstraintProof.Refuted;
        for (var i = 0; i < this.impls.PathsOf(identity).Count; i++)
        {
            var path = this.impls.PathsOf(identity)[i];
            var definition = this.VerifyConformance(path);
            if (path is { InheritedFrom: not null, IsVerified: true } && this.evidenceForming.Contains(new(path)))
            {
                this.evidenceAwaits.Add(new(path)); // Proven until its column stands and it is judged by that (PublishColumns).
                this.unsettledReads++;
            }

            if (definition == ConstraintProof.Unknown && path.InProgram && !this.conformancesDecided)
            {
                this.ReadBodyBinding(); // readsBodyBinding's second source: a program path before the pass's final conformance decision.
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

        return result;
    }

    // SPEC 13.3.3, 4.7.1, 8.7.4, 8.2.3 (R7-V2c): the built-in row (ImplTable.Builtin, keyed on the reference's Contract declaration) of a
    // Type in `scope` and a bound Contract reference, and whether that reference is the row's: Proven, unless the row fixes its argument
    // (ImplTable.FixedArgument: an arithmetic reference's is Self, `C<Self>`; a fixed array's key is isize), which is then judged as one
    // Type with it in `scope`, as a projection naming it is (`i32 is Addable<U.(HasItem).Item>` with SrcI for U). A Refuted argument is no
    // conformance of the row; while it is Unknown (`Indexable<K>`), neither is the conformance known (SPEC 8.3.2). `Wrapping<T>`'s
    // Entailed row applies by its head: `T is PrimitiveInteger` is its formation, SPEC 3.1.1 (O-639 (e) A3); an abstract T's arithmetic is
    // PrimitiveInteger's refinement, SPEC 8.7.4, no row.
    private ImplTable.BuiltinRow BuiltinConformance(BoundType type, BindingSymbol contract, BindingScope scope, QuerySite site, out ConstraintProof named)
    {
        var row = ImplTable.Builtin(type, contract);
        named = row.Kind == ImplTable.BuiltinKind.None || ImplTable.FixedArgument(row.Contract, type) is not { } argument ? ConstraintProof.Proven
            : contract.Type is { Components: [var counterpart] } ? this.ConformanceTypeProof(counterpart, argument, scope, site) : ConstraintProof.Refuted;
        return row;
    }

    // The start of an answer whose dependence a reader asks: the depth now, and the dependence and the deferral fact of the answers
    // enclosing it.
    private (int Depth, int Enclosing, bool Body, bool Unbounded) BeginAnswer()
    {
        var mark = (this.openObligations.Count, this.dependence, this.readsBodyBinding, this.readsUnboundedRegion);
        (this.dependence, this.readsBodyBinding, this.readsUnboundedRegion) = (int.MaxValue, false, false);
        return mark;
    }

    // SPEC 8.3.3 Finality ("a fact depends on a judgment when it does not hold with that judgment's result held pending"): whether the
    // answer begun at `mark`, with `verdict`, depends on an obligation open before it began: it read one (an obligation opened and closed
    // inside it reads at or above its depth) and is Unknown. A re-entry reads Unknown, so the answer already holds the obligation pending,
    // and the proof rules are monotone in an Unknown operand: a Proven or Refuted answer stays decided whatever the obligation settles to
    // (Error absorbs, but a failed obligation has its own record: record selection, Q13), so it depends on none; but on the
    // body's binding where a region gave it by the bounds recorded so far (StaticOrigin's deferral fact). The enclosing answers keep what
    // it read.
    private bool EndAnswer((int Depth, int Enclosing, bool Body, bool Unbounded) mark, ConstraintProof verdict)
    {
        var (read, soFar) = (this.readsBodyBinding || this.dependence < mark.Depth, this.readsUnboundedRegion);
        this.dependence = Math.Min(mark.Enclosing, this.dependence);
        this.readsBodyBinding |= mark.Body;
        this.readsUnboundedRegion |= mark.Unbounded;
        return verdict == ConstraintProof.Unknown ? read : soFar;
    }

    // SPEC 8.6.3: the start of an evidence, an answer holding pending every obligation open when it began (heldObligations): a requirement's
    // (ProveRequirement), or an implementation's identification or compatibility with a requirement (R7-C2e2 e2-5b: MatchesRequirement,
    // CompatibleRequirement, VerifyPropertyRequirement). Inside a formation read it raises that read's 0 to the open count; its end restores it.
    // It begins its query of contractParts (evidenceQuery, design R3.1.1), which every ContractType call inside it continues and its
    // end ends (EndEvidence, in its caller's finally).
    private (int Depth, int Enclosing, bool Body, bool Unbounded, int Held, uint Evidence) BeginEvidence()
    {
        var mark = this.BeginAnswer();
        var (held, evidence) = (this.heldObligations, this.evidenceQuery);
        this.heldObligations = mark.Depth;
        this.evidenceQuery = this.contractParts.Begin(this.storageVersion);
        return (mark.Depth, mark.Enclosing, mark.Body, mark.Unbounded, held, evidence);
    }

    // The evidence's verdict: Unknown when it depends on an obligation it held pending (EndAnswer; `held`), since it then supplies none.
    private ConstraintProof EndEvidence((int Depth, int Enclosing, bool Body, bool Unbounded, int Held, uint Evidence) mark, ConstraintProof verdict, out bool held)
    {
        this.contractParts.End(this.evidenceQuery);
        (this.heldObligations, this.evidenceQuery) = (mark.Held, mark.Evidence);
        held = this.EndAnswer((mark.Depth, mark.Enclosing, mark.Body, mark.Unbounded), verdict) && verdict == ConstraintProof.Unknown;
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
    // binding (readsBodyBinding), which moves on apart from every evidence, so an image over it holds for its call only (unkeyedReads).
    private void ReadBodyBinding()
    {
        this.readsBodyBinding = true;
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
    // (BeginEvidence). Its proofs count from 0 (proofSteps).
    private bool BeginVerification(BoundConformancePath path, out ((int Held, uint Evidence) Formation, int Steps) held)
    {
        var opened = this.OpenObligation(new(null, null, path));
        held = (opened ? this.BeginFormation() : (this.heldObligations, this.evidenceQuery), this.proofSteps);
        this.proofSteps = opened ? 0 : this.proofSteps;
        return opened;
    }

    private void EndVerification(BoundConformancePath path, ((int Held, uint Evidence) Formation, int Steps) held)
    {
        this.openObligations.Remove(new(null, null, path));
        this.proofSteps = held.Steps;
        this.EndProofs();
        this.EndFormation(held.Formation);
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

    // One query of contractParts over a loop that forms the facts of one scope and writes no premise (ExpandScopeContractPremises, IndexNormalized): a projection
    // of a chain is formed over the one before it, never again from its root. An evidence in progress has its own query. Returns what EndParts ends: 0, none.
    private uint BeginParts() => this.evidenceQuery != 0 ? 0 : this.evidenceQuery = this.contractParts.Begin(this.storageVersion);

    private void EndParts(uint query)
    {
        if (query != 0)
        {
            this.contractParts.End(query);
            this.evidenceQuery = 0;
        }
    }

    // Whether a declaration path is being verified (its obligation open).
    private bool Verifying(BoundConformancePath path) => this.openObligations.ContainsKey(new(null, null, path));

    // SPEC 8.6.1, 8.6.3, 8.3.1: evidence about an instance of a generic declaration (a conformance, a capability, a stored instance)
    // holds only for the bindings the declaration's Constraints allow, so it rests on those Constraints at the instance's arguments (the
    // formation step's declaration context and Constraints, EndTypeFormation; R7-C2e2 e2-3b R2.5), each proven with SPEC 8.3.3's re-entry
    // rule: a Constraint whose obligation is open supplies none. An argument's own formation is its written site's, judged there. SPEC
    // 15.3.3, 15.6.1 (owner O-866 (A)): the declaration's Origin clauses and formation rows are each use's obligations, proven where the
    // Type is used, and decide no evidence, so the step's Origin part (BeginTypeFormation, PLAN G1459's temporary judge) is not run.
    // At a key the instance is formed (KeyScope), so it is no question there; nor in a selection's view, which the use's formation and the
    // selected call's follow (SPEC 10.1).
    private ConstraintProof InstanceFormation(BoundType type, BindingScope scope, QuerySite site)
    {
        if (type.Symbol is not { Declaration: DeclarationContainerKoto declaration, Schema.GenericSlots.Count: > 0 } symbol || scope.ReadsNoOrigin || this.IsKeyView(scope))
        {
            return ConstraintProof.Proven;
        }

        if (type.Components.Count != symbol.Schema.GenericSlots.Count)
        {
            return ConstraintProof.Unknown;
        }

        if (this.InvalidDeclarationContextCause(declaration) is { } failed)
        {
            return this.ErrorFrom(failed);
        }

        this.BeginProof(site);
        return this.EndProof(this.EndTypeFormation(type, scope, UnresolvedTypeDeclarationContext(declaration) ? ConstraintProof.Unknown : ConstraintProof.Proven));
    }

    // SPEC 8.3.2's closed world before ResolveConformance refutes, inside its obligation and proof scope: a conformance to the required reference's
    // Contract declaration is a path not ruled out unless it names the reference and so has answered (PathsProof; `selected`, which stands for those that do), its
    // reference is known to differ (MayNameReference), or each of its paths' own conditions is Refuted (PLAN G866).
    private bool PathNotRuledOut(BoundType type, BindingSymbol contract, BoundConformance? selected, BindingScope scope)
    {
        if (!HasArguments(contract))
        {
            return false;
        }

        foreach (var identity in new ConformancesTo(this, type, contract.Declaration))
        {
            if (!this.MayNameReference(identity.Contract.Type!, type, contract.Type!, scope, out var read) ||
                (selected is not null && this.NamesReference(identity.Contract.Type!, type, contract.Type!, scope, QuerySite.Nested)))
            {
                continue;
            }

            for (var p = 0; p < this.impls.PathsOf(identity).Count; p++)
            {
                if (this.ProveConformanceConditions(this.impls.PathsOf(identity)[p], type, scope, QuerySite.Nested) != ConstraintProof.Refuted)
                {
                    this.ReadIdentityLimit(null, scope, read); // G1406-11 C-a: an answer resting on a Limited reading's Unknown is refused
                    return true;
                }
            }
        }

        return false;
    }

    // SPEC 8.3.2 Closed world, 23.1.2: the answer where no way is Proven or open. What the Type, or a base whose conformances it inherits, declares and did
    // not bind (OpenConformance) may give any conformance, so the answer rests on it, whose record is there; else what an undecided reference leaves open is Unknown.
    private ConstraintProof NoWay(BoundType type, BindingSymbol contract, BoundConformance? selected, BindingScope scope)
    {
        var open = type.Symbol!.OpenConformance;
        if (open is null && type.Symbol.Declaration is StructKoto { BaseClause: not null } structure)
        {
            foreach (var layer in this.BaseLayers(structure))
            {
                open ??= layer.OpenConformance;
            }
        }

        return open is not null ? (this.capabilityMode == BindingMode.Final ? this.ErrorFrom(open) : ConstraintProof.Unknown)
            : this.PathNotRuledOut(type, contract, selected, scope) ? ConstraintProof.Unknown : ConstraintProof.Refuted;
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
        var judging = this.JudgingFacts;
        var proof = this.ProveConformanceConditions(path, type, scope, QuerySite.Nested);
        this.JudgingFacts = judging;
        return proof == ConstraintProof.Refuted;
    }

    // Whether no use has any path of the conformance at this Type, so that a selection leaves it out (SPEC 4.7.1 step 1, 8.8.2).
    private bool Unavailable(BoundConformance identity, BoundType type, BindingScope scope)
    {
        foreach (var path in this.impls.PathsOf(identity))
        {
            if (!this.Unavailable(path, type, scope))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 8.6.2, 8.9.2 (PLAN G3127): whether a use can rest on the path at all, by the question of the use's own proof (ResolveConformance): an inherited one that
    // the heir cannot have gives it no evidence, so it frees none. A definition still counts it (Unavailable) and assumes less. It leaves what is read as it is, too.
    // A column is read before any verification can know it, so what waits for one is a way (PublishColumns).
    private bool StandsAtItsType(BoundConformancePath path)
    {
        if (this.publishesConditions is null)
        {
            return !this.refusedWays.Contains(path);
        }

        if (path.InheritedFrom is null || path.IsVerified)
        {
            return true;
        }

        var judging = this.JudgingFacts;
        var proof = this.VerifyConformance(path);
        this.JudgingFacts = judging;
        return proof == ConstraintProof.Proven;
    }

    private ConstraintProof ProveConditionalPremises(SyntaxFormKoto? premises, BoundType type, BindingScope scope, QuerySite site)
    {
        if (premises is null)
        {
            return ConstraintProof.Proven;
        }

        // The conditional conformance's own failure, as its owner decides it: a premise error keeps the context (SPEC 8.2.3), so the
        // conditions are judged and the error is the scope's one record, not the target's again: the reading check rests on it.
        if (premises.Parent is { } conditional && this.ReadFailedDeclaration(conditional) is { } failed)
        {
            return this.ErrorFrom(failed);
        }

        Span<BoundOrigin> single = [BoundOrigin.Static];
        return this.CheckConstraints(premises.OperandList, OccurrenceOf(type, single), scope, site, body: default(ExecutableBody)); // The agreement of a body selects no path (SPEC 8.2.3).
    }

    // SPEC 8.8.2 "a proof of P for the substituted arguments": a condition at `type`'s arguments in `scope`, as ProveConditionalPremises
    // proves it. A Type's clause writes no Contract's Self, so one in it here is of `type`'s arguments, the Self of the Contract around `scope`,
    // never `type` (PLAN G2956).
    private BoundConstraint? SubstitutedPremise(IsKoto condition, BoundType type, BindingScope scope)
        => HirTables.Constraint(condition) is { } written ? this.ContractConstraint(this.StoredConstraint(written, type), scope, null) : null;
}
