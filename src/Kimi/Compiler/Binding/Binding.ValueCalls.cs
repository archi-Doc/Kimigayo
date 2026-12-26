// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Value calls (SPEC 7.7, 8.10, 15.6.4, 15.8.2; DECISIONS R4-M148, R4-M152): a call of a callable value, a Function value or a Closure.
// - Responsibility: the callee's acquisition by its receiver mode (AcquireValueCallee: its formation, FormValueCallee, then its records),
//   by case where the callee's Closure is Exclusive only in the admitted cases where a capture Reborrows (its decider and Shared
//   acquisition, CallPlan.CaseDecider and SharedReceiver; SPEC 7.7.3, PLAN G13), each argument bound and adapted
//   (AcquireValueCallPart): the evidence parts first (AcquireValueCallArguments), then, the per-call inputs solved from them, the waiting
//   parts at their instantiated parameters (PLAN G494); the substitution, and the result (ValueCallResult). P9: a Closure's result
//   naming its call receiver ρ takes the receiver acquisition's Origin (ReceiverImage), the image of the Closure binder's reserved atom
//   built only where the result names it (CallAtomsOf, PerCallImages); its call result atom, P8's per-call result Origin (SPEC 15.8.2),
//   always takes this call's own call result region in the calling body (CallResultRegion, B1; superseding R7-M66's "published as it
//   is"). P9 makes no Unbound image (R4-M118): an Unbound atom a result names is a deferred result slot's atom Final proved, which the
//   intakes complete (CompletedOrigin, R7-O2 O2-F), or a resting image its Closure published (R7-M277). A Closure value
//   returned from its maker's call is called through its Type's signature (ClosureSignature, DECISIONS R4-M159), and declares its
//   definition's (CallPlan.DeclaredSignature). A Closure's atoms reach a value call's result only through that Closure's own call, which
//   images them, so a result naming an atom of a Closure that does not enclose the call is a broken contract, the located
//   InternalInvariant_Kd (F1's former limit; C-488 C3, R7-M53).
// - Inputs: the call, the callee's call signature (TryCallable; a Closure Type's definition, ClosureDef.Of) and its receiver mode.
//   Outputs: the call's plan (CallPlan.SetValue, SetCaseReceiver) and its result Type, or a failure at the call.
// - Invariants: a bound call's result names no input or reserved atom of its callee's binder (otherwise the call is Unsupported_Kd);
//   the images are this call's alone. A value call selects no callee, so an argument's failed acquisition (a bare Place without its
//   spelling) leaves its Type known and stops none of the call's other judgments (SPEC 3.8, 10, 23.1.2): the other arguments'
//   acquisitions, the solve, each fit's Origin rows, the input premises and the clauses; the call then rests on that record and forms
//   no result. A failed callee stops the call: its record reads no argument, and must not rest on one. A named function, method or
//   constructor call is not one: there a bare Place's Copy proof is its candidate's applicability (SPEC 10.1 step 5), so no candidate
//   is selected and the relations judged after selection rest on it (DECISIONS BU-96).
// - Prohibitions: no judgment of the callee's body; no second copy of the substitution (Binding.Storage's SubstituteStoredOrigins).

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly BorrowAnnotationVisitor borrowAnnotationVisitor = new();

    // The atoms of Closures a value call's result names (CallAtomsOf).
    [Flags]
    private enum CallAtoms : byte
    {
        None = 0,
        Receiver = 1,
        Foreign = 2,
        Result = 4,
    }

    // What one formation of a value call's callee acquisition gives (FormValueCallee): formed; formed, lending the callee's or the handle's
    // Place, whose static root AcquireValueCallee judges in the call's mode (JudgeSelectedInput); or the failure whose record it makes at the
    // call on its callee: a write, an object authority, a required transfer or a located limit. A BindingRequirement cannot carry it:
    // AccessFailure's Unsupported is not RecordLocated's limit.
    private enum CalleeOutcome : byte
    {
        Formed,
        LendsCallee,
        LendsHandle,
        Write,
        ObjectAuthority,
        TransferRequired,
        Located,
    }

    // The checked plan of a callable value's call (SetValue below) of the current pass (IsCurrent); null before selection and for a named
    // callee's call.
    internal CallPlan? ValueCallOf(InvocationKoto call) => this.IsCurrent(call) && HirTables.CallStorage(call) is { Kind: CalleeKind.Value } plan ? plan : null;

    // The unimplemented acquisition of an object callee's payload, as its reason (SPEC 7.3): a temporary handle, a handle reached through
    // a reference or an element, or an Exclusive call of a payload not proven Sealed.

    private BoundConstraint BindCallableRequirement(Koto node, BoundType subject, BindingScope scope, BindingSymbol target)
    {
        var syntax = UnwrapTypeSyntax(node);
        if (syntax is not GenericsKoto { TypeArguments.Count: 1 or 2 } generic)
        {
            return this.InternConstraint(new(ConstraintKind.Error));
        }

        var receiver = SemanticsMask.Ref;
        if (generic.TypeArguments.Count == 2)
        {
            var access = UnwrapTypeSyntax(generic.TypeArguments[0]);
            var name = access is TypeSemanticsKoto type ? type.Identifier : (access as IdentifierNameKoto)?.IdentifierName;
            if (!SemanticsMaskHelper.TryParse(name, out receiver) || receiver is not (SemanticsMask.Ref or SemanticsMask.Uniq or SemanticsMask.Owner))
            {
                return this.InternConstraint(new(ConstraintKind.Error));
            }

            Complete(access, BoundType.Unit);
            Complete(generic.TypeArguments[0], BoundType.Unit);
        }

        var signature = this.BindType(generic.TypeArguments[^1], scope);
        this.borrowAnnotationVisitor.Found = false;
        this.borrowAnnotationVisitor.Visit(generic.TypeArguments[^1]);
        if (signature?.Kind != BoundTypeKind.Function || this.borrowAnnotationVisitor.Found)
        {
            return this.InternConstraint(new(ConstraintKind.Error));
        }

        HirTables.WriteSymbol(generic.Identifier, target);
        Complete(generic.Identifier, BoundType.Unit);
        Complete(generic, BoundType.Boolean);
        return this.InternConstraint(new(ConstraintKind.Callable, subject, signature, mask: receiver));
    }

    private sealed class BorrowAnnotationVisitor : KotoVisitor
    {
        internal bool Found { get; set; }

        public override void Visit(Koto node)
        {
            this.Found |= node is TypeSemanticsKoto { HasOrigin: true, BindingSetName: null };
            if (!this.Found)
            {
                node.VisitChildren(this);
            }
        }
    }

    private static bool CallableReceiverFits(SemanticsKind actual, SemanticsMask required)
        => actual == SemanticsKind.Ref || required == SemanticsMask.Owner || (actual == SemanticsKind.Uniq && required == SemanticsMask.Uniq);

    private static SemanticsMask CallableReceiverMask(SemanticsKind receiver)
        => receiver switch { SemanticsKind.Ref => SemanticsMask.Ref, SemanticsKind.Uniq => SemanticsMask.Uniq, _ => SemanticsMask.Owner };

    // SPEC 15.6.4, 8.10: the binder of a callee's own per-call input Origins: its Item or closure declaration, otherwise the
    // Function Type of the signature, whose own inputs are the only Input atoms it binds at an outer layer.
    private static Koto? CalleeBinder(BoundType? callee, BoundType signature)
    {
        return callee is not null && SignatureOwner(callee) is { } declaration ? declaration : signature.Binder;
    }

    // One node's atom (CallAtomsOf); a meet node is none, its operands being nodes of their own.
    private static CallAtoms CallAtomOf(BoundOrigin node, FunctionKoto closure, Koto call)
    {
        if (node.Kind is not (OriginKind.Projection or OriginKind.Input or OriginKind.Parameter) ||
            node.Declaration is not FunctionKoto { IsAnonymous: true } binder)
        {
            return CallAtoms.None;
        }

        if (!ReferenceEquals(binder, closure))
        {
            return IsWithin(call, binder) ? CallAtoms.None : CallAtoms.Foreign;
        }

        return node.Kind != OriginKind.Projection ? CallAtoms.None : node.Slot switch
        {
            ClosureValueSlot => CallAtoms.Receiver,
            CallResultSlot => CallAtoms.Result,
            _ => CallAtoms.None,
        };
    }

    // An object callee Place the payload lowering reaches only through a reference (the callee's own stored layers included), an object
    // layer or an element; a binding, an owned Field path below one, an object view value and a Temporary Value are reached directly.
    private bool IndirectObjectCallee(Koto handle)
    {
        var node = KotoHelper.UnwrapParentheses(handle);
        if (!ReferenceEquals(ComparisonReferent(HirTables.TypeOf(handle)!), HirTables.TypeOf(handle)))
        {
            return true;
        }

        if ((node is ConversionKoto borrow && HirTables.TypeOf(borrow) is { Semantics: SemanticsKind.ObjRef or SemanticsKind.ObjUniq } && HirTables.Conversion(borrow) == ConversionBinding.Borrow) ||
            (node is not (IdentifierNameKoto or MemberAccessKoto or IndexKoto) &&
                !(node is ConversionKoto selected && HirTables.Conversion(selected) is ConversionBinding.Follow or ConversionBinding.PayloadFollow or ConversionBinding.PairFollow) &&
                !(node is BinaryKoto element && this.IsSyntax(element))))
        {
            return false;
        }

        while (node is MemberAccessKoto member)
        {
            node = KotoHelper.UnwrapParentheses(member.Left);
            if (HirTables.TypeOf(node) is not { } layer || (layer.Kind == BoundTypeKind.Semantics && layer.Semantics != SemanticsKind.Owner))
            {
                return true;
            }
        }

        return node is not IdentifierNameKoto;
    }

    // Whether a declared signature names a per-call input or a universal Origin of `binder` at the binder's own level: LacksImage without
    // images, entered at the signature's members, since the signature itself quantifies `binder`'s inputs (RR-1 c2 design 2.4).
    private bool HasUnsubstitutedInput(BoundType signature, Koto binder)
    {
        var inputs = signature.Components[0].Components;
        for (var i = 0; i < inputs.Count; i++)
        {
            if (this.LacksImage(inputs[i], binder, []))
            {
                return true;
            }
        }

        return this.LacksImage(signature.Components[1], binder, []);
    }

    // Whether a result names an environment binding of the closure `function` or its call receiver Origin ρ, so it depends on the
    // receiver (SPEC 15.8.2, 7.7.4; DECISIONS R4-M126 P12): a test of its Origin summary's Nodes.
    private bool HasEnvironmentOrigin(BoundType type, Koto function)
    {
        var nodes = this.SummaryOf(type).Nodes;
        for (var i = 0; i < nodes.Length; i++)
        {
            if (ReferenceEquals(nodes[i].Binder, function) && ReceiverAtom(nodes[i]))
            {
                return true;
            }
        }

        return false;
    }

    // The atoms of Closures a value call's result names in its Origin positions, raw layers included (SPEC 15.8.2, 5.7; DECISIONS R4-M152,
    // R4-M159): its callee Closure's call receiver ρ and call result, each of which the call substitutes, and F1's residue, an atom of
    // another Closure that does not enclose the call, which no image reached (a broken contract, R7-M53): a Closure value returned from its
    // maker's call reads that call's images through its Type's Origin arguments (ClosureSignature), so only a value that reached the call
    // without passing its maker's call could still name one. The atoms of its Origin summary's Nodes and RawNodes
    // (Binding.OriginSummaries), a meet's operands each a node.
    private CallAtoms CallAtomsOf(BoundType type, FunctionKoto closure, Koto call)
    {
        var summary = this.SummaryOf(type);
        var atoms = CallAtoms.None;
        for (var i = 0; i < summary.Nodes.Length; i++)
        {
            atoms |= CallAtomOf(summary.Nodes[i], closure, call);
        }

        for (var i = 0; i < summary.RawNodes.Length; i++)
        {
            atoms |= CallAtomOf(summary.RawNodes[i], closure, call);
        }

        return atoms;
    }

    // SPEC 7.7.3, 15.8.2 (DECISIONS R4-M152): the Origin of a Closure call's receiver acquisition, which a result naming ρ takes: the
    // acquisition AcquireValueCallee publishes (a payload's borrow, FormPayloadReceiver; a reference callee's Reborrow through its layers);
    // any owned callee's Borrow in the call's mode (PlaceOrigin, LentOrigin), for the Closure literal itself a Borrow of its own
    // temporary (ClosureTemporarySlot's atom), by which the call substitutes ρ, as at a call through a named Closure.
    private BoundOrigin ReceiverImage(InvocationKoto call, SemanticsKind receiver, in BoundArgumentOperation acquisition)
        => acquisition.AdaptedType?.Origin ?? this.LentOrigin(this.PlaceOrigin(call.Method!), IsExclusive(receiver));

    // SPEC 8.10, 15.8.2: the Closure Type a callable value's calls read, the one TryCallable reads its signature from and a value call
    // declares (R4-M159): the value without its acquisition layers (CallableCore), else its normalized Callable contract Type; null for
    // any other callable.
    private BoundType? CallableClosure(BoundType type, BindingScope scope)
    {
        var owner = CallableCore(type)!;
        if (ClosureDef.Of(owner) is not null)
        {
            return owner;
        }

        var normalized = owner.Kind == BoundTypeKind.Function || this.FunctionItemSignature(owner) is not null
            ? owner : this.CallableContractType(owner, scope);
        return ReferenceEquals(normalized, owner) ? null : this.CallableClosure(normalized, scope);
    }

    private bool TryCallable(BoundType type, BindingScope scope, out BoundType signature, out SemanticsKind receiver) => this.TryCallable(type, scope, out signature, out receiver, out _, out _, out _);

    private bool TryCallableRows(BoundType owner, BindingScope scope, out BoundType signature) => this.TryCallableRows(owner, scope, out signature, out _, out _, out _, out _);

    // SPEC 7.3.3, 3.4.3: a callee is called below its acquisition layers (CallableCore) and an object layer in every case (ObjectCases).
    private BoundType CalledThrough(BoundType type, BindingScope scope)
    {
        var core = CallableCore(type)!;
        return this.ObjectCases(core, scope, out var view) != SemanticsMask.None ? view : core;
    }

    // SPEC 8.10, 10.5: the one call signature of a callable value. Distinct Callable signatures on one F are call candidates
    // (`several`); with them there is no single signature S, nor with one found over a cut supply (LinkRowLimit). A Closure Type's
    // signature and receiver are its definition's (ClosureDef.Of), whatever its literal's creation outcome (DECISIONS R5-M63,
    // R4-M152). `read` is the premise rows' reading (FirstRows), which a miss's writer reads (ReadIdentityLimit): a reader, it refuses
    // nothing of its own (G1406-64). `instance`: a Function Item's signature under its binding before that view's class form, which its
    // call's result premises read (WellFormedPremises' input contract).
    private bool TryCallable(BoundType type, BindingScope scope, out BoundType signature, out SemanticsKind receiver, out bool several, out IdentityClasses? read, out BoundType? instance)
    {
        several = false;
        read = null;
        instance = null;
        var owner = this.CalledThrough(type, scope);
        if (this.FunctionItemSignature(owner) is { } itemSignature)
        {
            instance = this.ContractType(itemSignature, scope);
            signature = this.ClassForm(instance, scope, out _); // in the call's view, as a Callable premise's signature (ruling 268; CallableContractType)
            receiver = SemanticsKind.Ref;
            return true;
        }

        if (owner.Kind == BoundTypeKind.Function)
        {
            signature = owner;
            receiver = SemanticsKind.Ref;
            return true;
        }

        if (this.CallableClosure(owner, scope) is { } closureType)
        {
            signature = this.ClosureSignature(closureType)!;
            receiver = ClosureDef.Of(closureType)!.Receiver;
            return true;
        }

        var normalizedOwner = this.CallableContractType(owner, scope);
        if (!ReferenceEquals(normalizedOwner, owner))
        {
            return this.TryCallable(normalizedOwner, scope, out signature, out receiver, out several, out read, out instance);
        }

        if (!this.TryCallableRows(owner, scope, out signature, out _, out receiver, out several, out read))
        {
            return false;
        }

        signature = this.CallableContractType(signature, scope); // in the call's view, as an item's
        return true;
    }

    // SPEC 10.5.2, 8.10, 8.3.2: the one signature that the Callable Constraints on `owner` give, the available Callable rows its premises
    // supply, at every depth and whatever its spelling (ContractSolver's FirstRows), as a Constraint writes it, its projections completed.
    // It is S for a slot F of a callee, whose slots are unknowns (SPEC 10.5.2): an identity premise is evidence neither for F, also where it
    // names a Function Type, nor for a slot in S; it is judged on the solution (SPEC 10.1 step 5; PLAN G3481). It does decide whether
    // the rows give one signature: they are compared in the view's class form. Each Constraint is evidence as it is written, so what binds
    // the slots of S is matched against every spelling, `others` with `signature` (InferCallableSignature, InferClosureHeader). A reader that
    // asks for S itself takes `signature`, the least by Order, whatever the order of the premises: a call binds every slot or is refused, and
    // with every slot bound the spellings are one Type.
    private bool TryCallableRows(BoundType owner, BindingScope scope, out BoundType signature, out List<BoundType>? others, out SemanticsKind receiver, out bool several, out IdentityClasses? read)
    {
        several = false;
        signature = null!;
        others = null;
        receiver = SemanticsKind.Owner;
        var (start, cuts) = (this.premiseRows.Count, this.LinkCuts);
        read = this.FirstRows(owner, scope, this.premiseRows);
        for (var i = start; i < this.premiseRows.Count; i++)
        {
            if (this.premiseRows[i] is not { Available: true, Clause: { Kind: ConstraintKind.Callable } fact })
            {
                continue;
            }

            var currentSignature = this.ContractType(fact.RequiredType!, scope);
            if (signature is not null && !this.SameCallableSignature(this.CallableContractType(signature, scope), this.CallableContractType(currentSignature, scope)))
            {
                several = true;
                break;
            }

            var order = signature is null ? -1 : Order(currentSignature, signature); // 0: written so before
            if (signature is not null && order != 0)
            {
                (others ??= []).Add(order < 0 ? signature : currentSignature);
            }

            signature = order < 0 ? currentSignature : signature!;
            if (fact.Mask == SemanticsMask.Ref)
            {
                receiver = SemanticsKind.Ref;
            }
            else if (fact.Mask == SemanticsMask.Uniq && receiver == SemanticsKind.Owner)
            {
                receiver = SemanticsKind.Uniq;
            }
        }

        this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
        several |= signature is not null && this.LinkCuts != cuts; // SPEC 8.3.3: that it is the only one rests on the rows past the cut
        return !several && signature is not null;
    }

    // SPEC 7.3.3 (object-kind column and check 1), 7.7.3, 13.5.5: a callee reached through an obj/rc/arc handle or an objref/objuniq view,
    // and a written payload follow, is acquired as its complete payload, `h@follow@ref` for a Shared call and `h@follow@uniq` for an
    // Exclusive one, through the same checked projection as the explicit spelling; the payload offers no Take.
    // The checks follow SPEC 7.3's order: the operation's legality and authority (a payload offers no Take and rc/arc/objref only Read),
    // then the acquisition, whose unimplemented forms are located limits; a Shared call needs no Sealed proof, as an open View's
    // shared receiver does not (SPEC 13.5.5). A handle Place is lent as SPEC lends a receiver's (OwnedLending), its refusal failing the
    // handle alone (the outcome AcquireValueCallee judges), the call bound on (SPEC 23.1.2).
    private CalleeOutcome FormPayloadReceiver(Koto handle, SemanticsKind receiver, BindingScope scope, out BoundArgumentOperation operation)
    {
        operation = default;
        var handleType = this.ContractType(HirTables.TypeOf(handle)!, scope);
        // The handle's or view's cases (ObjectCases; a pair layer's too) and the authority of its own layer and path (PlaceAuthority).
        var objects = this.ObjectCases(handleType, scope, out var payload);
        var shared = this.SharesOwnLayer(handle) || this.ReachedThroughShared(handle);
        var view = (objects & ~SemanticsMask.ObjectBorrow) == 0;
        if (receiver != SemanticsKind.Ref && shared)
        {
            return CalleeOutcome.ObjectAuthority;
        }

        if (receiver == SemanticsKind.Owner || (receiver == SemanticsKind.Uniq && !view && this.IsBarePlace(handle) && !this.LendsPlace(handle, scope, true, out _)))
        {
            return CalleeOutcome.Write;
        }

        var unsupported = this.IndirectObjectCallee(handle) || (!view && this.OwnedLending(handle, scope, receiver == SemanticsKind.Uniq, false, receiver: true, fixedExpectation: false) != BindingRequirement.None);
        var adapted = (BoundType?)null;
        if (!unsupported && receiver == SemanticsKind.Ref)
        {
            adapted = this.types.Reference(SemanticsKind.Ref, payload, this.PlaceOrigin(handle));
        }
        else if (!unsupported && !this.TryPayloadProjection(handle, this.types.Reference(receiver, payload), handleType, scope, out adapted))
        {
            unsupported = true;
        }

        if (unsupported)
        {
            return CalleeOutcome.Located;
        }

        operation = new(handle, handleType, adapted, ArgumentOperationKind.PayloadProjection, ArgumentAdaptation.CrossSemanticsBorrow, AdaptedType: adapted);
        return view ? CalleeOutcome.Formed : CalleeOutcome.LendsHandle;
    }

    // SPEC 7.3, 7.7.3: the callee of a value call is a Receiver Expression, acquired in the call's mode on the path of SPEC 3.4.3, which
    // continues below every ref and uniq layer (ComparisonReferent) and stops at a handle's or view's View Target (CallableCore): a
    // reference callee as its Reborrow through its layers, in a Shared call through a concrete handle or view below them too (SPEC 13.5.5:
    // its payload is read through the layer); any other handle or view as its payload (FormPayloadReceiver, whose limit is a handle below a
    // reference); owned only by the value read of a Copy closure; a Shared or Exclusive call borrows an owned callee Place as SPEC lends it
    // (LendsPlace), exclusively only where its lending point is exclusively writable, whose static root is the located limit until P42,
    // final here as a value call selects no other callee: it fails the callee alone, the call bound on (SPEC 23.1.2; JudgeSelectedInput).
    // False when the acquisition fails, its record made: the one place a callee's records are made, of the formation (FormValueCallee),
    // then the static root of the Place it lends, once, in the call's mode.
    private bool AcquireValueCallee(InvocationKoto call, BindingScope scope, SemanticsKind receiver, out BoundArgumentOperation receiverOperation)
    {
        switch (this.FormValueCallee(call, scope, receiver, out receiverOperation, out var copy))
        {
            case CalleeOutcome.Write:
                this.FailWrite(call, call.Method!);
                return false;
            case CalleeOutcome.ObjectAuthority:
                this.FailObjectAuthority(call, call.Method!);
                return false;
            case CalleeOutcome.TransferRequired:
                if (!this.ProofRestsOnLimit(call, copy))
                {
                    this.FailAcquisition(call, BindingRequirement.TransferRequired, call.Method!);
                }

                return false;
            case CalleeOutcome.Located:
                this.RecordLocated(call, call.Method!.Span);
                return false;
            case CalleeOutcome.LendsCallee:
                _ = this.JudgeSelectedInput(call.Method!, ArgumentOperationKind.Borrow, receiver, null, null);
                return true;
            case CalleeOutcome.LendsHandle:
                _ = this.JudgeSelectedInput(receiverOperation.Source!, ArgumentOperationKind.PayloadProjection, receiver, null, null);
                return true;
            default: // Formed.
                return true;
        }
    }

    // The callee's acquisition in a receiver mode as AcquireValueCallee's contract states it, formed only: it records nothing, and returns
    // what it formed or the failure whose record AcquireValueCallee makes, each check in SPEC 7.3's order (authority, legality, then the
    // acquisition), with the Copy verdict a TransferRequired rests on (`copy`; Proven otherwise).
    private CalleeOutcome FormValueCallee(InvocationKoto call, BindingScope scope, SemanticsKind receiver, out BoundArgumentOperation receiverOperation, out ConstraintProof copy)
    {
        var receiverType = HirTables.TypeOf(call.Method!)!;
        receiverOperation = default;
        copy = ConstraintProof.Proven;
        var terminal = ComparisonReferent(receiverType, out var layers);
        var callable = CallableCore(receiverType)!;
        var read = layers != 0 && receiver == SemanticsKind.Ref && !ReferenceEquals(callable, terminal);
        var handle = !read && this.ObjectCases(terminal, scope, out _) != SemanticsMask.None ? call.Method!
            : receiver != SemanticsKind.Owner && KotoHelper.UnwrapParentheses(call.Method!) is ConversionKoto follow && HirTables.Conversion(follow) == ConversionBinding.PayloadFollow ? follow.Left : null;
        if (handle is not null)
        {
            return this.FormPayloadReceiver(handle, receiver, scope, out receiverOperation);
        }

        if (receiver == SemanticsKind.Owner)
        {
            // SPEC 7.3 (owning row), 3.5.3: a reference supplies an owning receiver only by the value read of a read Type, which a
            // callable value never is; `r@follow()` Copies a Copy referent.
            if (layers != 0)
            {
                return CalleeOutcome.Write;
            }

            // SPEC 7.7.3: a Consuming call Copies a Copy closure; a Non-Copy closure Place needs c@move().
            return receiverType.Semantics == SemanticsKind.Owner && this.IsBarePlace(call.Method!) &&
                (copy = this.ProveCopy(receiverType, this.ConstraintScope(call), this.CopySite(call, call.Method!))) != ConstraintProof.Proven ? CalleeOutcome.TransferRequired : CalleeOutcome.Formed;
        }

        if (layers != 0)
        {
            // SPEC 7.7.3, 7.3.3, 3.5.1, 15.6.3 (DECISIONS BU-27): a reference callee is a borrow value, acquired as `p@follow@ref` or
            // `p@follow@uniq` on the path through every layer: one reference in the call's mode to the Callable the layers reach, of the
            // Origin they give (ReferentOrigin, SPEC 10.2), named as every Reborrow is, exclusive only where the path grants exclusive
            // capability (ReferentAuthority: `ref/F` supplies no Exclusive call). One layer in its own mode over the Callable itself is the
            // bare acquisition (SPEC 3.5): a `ref` Copied (a value operation, as AdaptInput's), a stored `uniq` Reborrowed. The MIR builder
            // types the acquisition by the operation's AdaptedType.
            if (receiver == SemanticsKind.Uniq && this.ReferentAuthority(call.Method!) == SemanticsKind.Ref)
            {
                return CalleeOutcome.Write;
            }

            var reborrow = this.BorrowType(receiver, callable, this.ReferentOrigin(call.Method!, receiverType, layers));
            var own = layers == 1 && receiverType.Semantics == receiver && !read;
            receiverOperation = own && receiver == SemanticsKind.Ref
                ? new(call.Method!, receiverType, null, ArgumentOperationKind.Value, ArgumentAdaptation.Exact, AdaptedType: reborrow)
                : new(call.Method!, receiverType, null, ArgumentOperationKind.Reborrow, own ? ArgumentAdaptation.SameSemanticsReborrow : ArgumentAdaptation.CrossSemanticsBorrow, AdaptedType: reborrow);
            return CalleeOutcome.Formed;
        }

        // SPEC 7.3, 7.7.3: the callee is a Receiver Expression, acquired exclusively without a spelling when its lending point is
        // exclusively writable; a let-bound closure Place is never Copied instead.
        if (receiver == SemanticsKind.Uniq && receiverType.Semantics == SemanticsKind.Owner && this.IsBarePlace(call.Method!) && !this.LendsPlace(call.Method!, scope, true, out _))
        {
            return CalleeOutcome.Write;
        }

        return receiverType.Semantics == SemanticsKind.Owner ? CalleeOutcome.LendsCallee : CalleeOutcome.Formed;
    }

    private BoundType? BindValueCall(InvocationKoto call, BindingScope scope, in EvaluatedCandidate row, SemanticsKind receiver, BoundType? expected, BoundType? itemInstance)
    {
        var signature = row.Signature.FunctionType!;
        // A function value has no Type parameters of its own, so explicit Type arguments select nothing (SPEC 7.7, 12.5.2);
        // the receiver checks below read the bound callee, which a generic application never is.
        if (call.Method is GenericsKoto)
        {
            return this.Record(call, BindingRequirement.NoApplicableCandidate, []);
        }

        // SPEC 7.7.3, 10.1.1, 23.1.2: the callee's acquisition and the argument match (MapValueCallArguments) are independent requirements
        // of the call, neither reading an argument part, so the match is judged whatever the acquisition gave, its record beside the
        // callee's, which keeps the node's slot. The parts are then bound on their own, outside the call's site (CompleteUnselected),
        // none a prerequisite of either record.
        var acquired = this.AcquireValueCallee(call, scope, receiver, out var receiverOperation);
        if (!row.ArgumentMap.Valid)
        {
            return this.Record(call, BindingRequirement.NoApplicableCandidate, []);
        }

        if (!acquired)
        {
            return null;
        }

        // SPEC 15.3.4, 15.8.2 (PLAN G2954): a Function Item's signature is its declaration's, so called outside the body that declares it, it names
        // regions of a body that is neither this one nor around it (JudgeItemRows).
        foreach (var origin in this.SummaryOf(signature).Nodes)
        {
            if (IsLocalRegion(origin) && origin.Body.IsBody && origin.Body != this.formingBody && !EnclosingAtom(origin, this.formingBody))
            {
                if (!this.itemRegions.TryGetValue(origin, out var calls))
                {
                    this.itemRegions.Add(origin, calls = []);
                }

                calls.Add(call);
            }
        }

        // SPEC 7.7.3, 8.15.2 (PLAN G13): the Closure Type whose Receiver gave the call's mode (TryCallable's), which the call declares
        // (R4-M159) and which decides its acquisition by case where it is Exclusive only in the admitted cases where a capture Reborrows
        // (CaseFreeReceiver Shared): each case then acquires the callee as that Type's case receiver gives it, the Shared acquisition formed
        // beside the Exclusive one. That formation records nothing and cannot fail where the Exclusive one was formed (a shared lending
        // holds wherever an exclusive one does, SPEC 15.6.2; its static root is judged once, above), so its failure is a broken contract
        // (DECISIONS BU-102).
        var closureType = this.CallableClosure(this.CalledThrough(HirTables.TypeOf(call.Method!)!, scope), scope);
        var decider = receiver == SemanticsKind.Uniq && closureType is not null && ClosureDef.Of(closureType)!.CaseFreeReceiver == SemanticsKind.Ref ? closureType : null;
        var sharedReceiver = default(BoundArgumentOperation);
        if (decider is not null && this.FormValueCallee(call, scope, SemanticsKind.Ref, out sharedReceiver, out _) is not (CalleeOutcome.Formed or CalleeOutcome.LendsCallee or CalleeOutcome.LendsHandle))
        {
            throw new InvalidOperationException("A by-case value call's Shared callee acquisition fails where its Exclusive one was formed (PLAN G13).");
        }

        var parameters = signature.Components[0];
        var count = ReferenceEquals(parameters, BoundType.Unit) ? 0 : parameters.Components.Count;
        // A per-call input is one bound by the callee's own binder; an input written over a fixed Origin of the calling body is fitted
        // as written.
        var ownBinder = CalleeBinder(HirTables.TypeOf(call.Method!), signature);
        var operations = this.argumentOperationScratch.Rent(count + 1);
        operations[count] = default; // Common call-relation helpers reserve the last slot for a receiver.
        var instantiated = this.RentTypes(count);
        var inputCount = ownBinder is null ? 0 : InputOriginCount(ownBinder);
        var originCount = ownBinder is FunctionKoto function ? function.Origins.Count : 0;
        if (originCount != 0 && ownBinder is FunctionKoto { IsAnonymous: true } literal)
        {
            // SPEC 15.8.2, 15.6.4 step 1: the fixed Origin of the literal's result as the parameter that this call solves (SolvedResultOrigins).
            signature = this.SubstituteSignature(
                signature, literal, new([], null, null, [this.FixedResultOrigin(literal)], [this.OriginAtom(literal, OriginKind.Parameter, 0, CallResultName)]));
        }

        var argumentOrigins = this.originScratch.Rent(inputCount);
        var origins = this.originScratch.Rent(originCount);
        var rows = this.rowScratch.Rent(count);
        var childSlice = this.indexScratch.Rent(2);
        var childBase = this.childRows.Count;
        var kept = this.inferenceScratch.Rent(1); // PLAN G1078: the call's one solve, returned once its rows are formed.
        Array.Clear(argumentOrigins, 0, inputCount);
        Array.Clear(origins, 0, originCount);
        try
        {
            // R3 (DECISIONS BU-104): the arguments' root rows at the known parameter Types and their child rows, composed once before the
            // parts' completion and judged after it (JudgePositionRows).
            var solution = new SlotSolution { Binding = this, Call = call, Rows = rows.AsSpan(0, count), ChildSlice = ResetSlice(childSlice), Kept = kept.AsSpan(0, 1) };
            var formed = true;
            this.AcquireValueCallArguments(call, scope, parameters, operations.AsSpan(0, count), instantiated.AsSpan(0, count), ref solution, ref formed);

            // Collect the complete parameter structure, including nested slots, through the ordinary call solver, from the evidence parts;
            // a failed part and a waiting one are no evidence (rule W), but a waiting Typed part's adaptation (PLAN G537). Scratch inputs
            // hold these Types until substitution commits the one selected call's contract.
            // R7-M354 (SPEC 15.6.4 step 3, 10.5.3): its result premises are read under the Function Item's binding of the callee's slots, as
            // a named call's are under its own; a Closure or a Function Type value binds none.
            var pairs = this.ItemSubstitution(HirTables.TypeOf(call.Method!));
            if (ownBinder is not null && this.HasUnsubstitutedInput(signature, ownBinder))
            {
                this.SolveValueCallOrigins(
                    ownBinder, parameters, instantiated.AsSpan(0, count), origins, argumentOrigins, call, solution, scope, signature.Components[1], expected, pairs);
            }

            // SPEC 10.5.1, 10.5.4, 15.6.4 step 2 (PLAN G494): each waiting part is completed at its instantiated parameter, after the solve,
            // as a named call completes its waiting parts and erasures after selection (CompleteAtSelectedParameters, CompleteArguments); every taken
            // part's operation takes its instantiated parameter.
            for (var i = 0; i < count; i++)
            {
                if (operations[i] is not { Source: not null, ParameterType: { } declared })
                {
                    continue;
                }

                var parameter = ownBinder is null ? declared :
                    this.SubstituteStoredOrigins(declared, ownBinder, origins.AsSpan(0, originCount), argumentOrigins.AsSpan(0, inputCount));
                if (operations[i].AdaptedType is null)
                {
                    this.AcquireValueCallPart(call, i, parameter, scope, operations, instantiated, ref formed);
                }
                else
                {
                    operations[i] = operations[i] with { ParameterType = parameter };
                }
            }

            // SPEC 15.6.1, 23.1.2 (rule W, DECISIONS BU-79): each taken part's fit to its instantiated parameter. A fit whose structure holds,
            // or a Closure's or Function Item's erasure, is the argument's own record (RecordMismatch; an erasure is decided at its
            // completion, CompleteValueCallPart, which published its failed outcome and recorded a failed condition there); a structural
            // misfit is the call's. Either way the part is a wildcard for the call's other judgments, and the call rests on it.
            Koto? failedFit = null;
            for (var i = 0; i < count; i++)
            {
                if (operations[i] is not { Source: { } at, ParameterType: { } parameter })
                {
                    continue;
                }

                // An input's located limits (JudgeSelectedInput): a Borrow of a static root fails it, its relations waiting for P42; a
                // Shortened Reborrow is recorded beside it, its fit judged.
                if (!this.JudgeSelectedInput(at, operations[i].Kind, parameter.Semantics, operations[i].SourceType, operations[i].AdaptedType) && !this.CheckTypeUse(instantiated[i], parameter, at, OriginVariance.Covariant, out var failure))
                {
                    // A misfit over a rested parameter is the one rule's (FailMismatch: RestedFit, its rest at the argument).
                    var erasure = instantiated[i] is { Kind: BoundTypeKind.Closure or BoundTypeKind.FunctionItem } && parameter.Kind == BoundTypeKind.Function;
                    if (failure.Kind == ComparisonFailureKind.Shape && !erasure && this.RestedFit(at, parameter, failure) is null)
                    {
                        this.Record(call, BindingRequirement.NoApplicableCandidate, []); // One record, however many parts misfit.
                    }
                    else
                    {
                        this.FailMismatch(at, at, instantiated[i], parameter, failure);
                        failedFit ??= at;
                    }

                    operations[i] = default;
                    formed = false;
                    continue;
                }

                instantiated[i] = parameter;
            }

            // SPEC 15.6.1, 15.6.4 step 3: as at a selected call, each input's instantiated Type is well formed and each clause holds, also
            // where no input is per-call: a written input's well-formedness is its signature's premise, proven at each call (R4-M137).
            // Each reads the call's kept solve (SolveValueCallOrigins; none where the signature names no per-call Origin), as a selected
            // call's does: a check over a failed equality's variable rests (Marked).
            var solved = kept[0];
            var stores = this.MayStore(signature, receiver);
            for (var i = 0; i < count; i++)
            {
                var written = this.WrittenItemPart(ownBinder, pairs, i);
                this.ChildGroup(solution, i, out var childStart, out var childEnd);
                if (childStart != childEnd && operations[i] is { Source: { } whole, ParameterType: { } type })
                {
                    this.JudgePositionRows(whole, rows[i] with { Pattern = written ?? type, Type = type }, solution, pairs, solved); // R4: by its rows.
                }
                else if (operations[i] is { Source: { } at, AdaptedType: { } adapted, ParameterType: { } parameter })
                {
                    this.RequireInputPremises(at, written ?? parameter, pairs, parameter, adapted, this.OwnContribution(at), ownBinder as FunctionKoto, solved);
                }

                if (stores && operations[i] is { Source: { } source, ParameterType: { } input })
                {
                    this.SupplyInput(written ?? input, pairs, input, source, ownBinder as FunctionKoto, solved); // The whole input's, however its argument is judged.
                }
            }

            if (ownBinder is FunctionKoto definition)
            {
                this.FormCallClauses(call, definition, new(definition), operations.AsSpan(0, count + 1), SubstitutionOf(OriginBinder(definition), pairs.Declaring, pairs.Types, pairs.Lengths, origins, argumentOrigins), solved);
            }

            // A call with a part it did not take (failed, misfitting or not acquired) rests on that part's record and forms no result.
            if (!formed)
            {
                return failedFit is null ? this.CompleteUntyped(call) : this.CompleteDependent(call, failedFit);
            }

            var result = this.ValueCallResult(
                call, signature, ownBinder, origins.AsSpan(0, originCount), argumentOrigins.AsSpan(0, inputCount), receiver, receiverOperation, solved);
            if (result is null)
            {
                return null;
            }

            // SPEC 15.3.7, 15.6.4 step 3: the callee's result premises under the Item's binding, as a named call's (RequireResultPremises'
            // CarriesResultPremises): a premise may exist only under the binding (a slot's solution, an annotated original, SPEC 15.6.1, 8.1.2).
            // A Function Item's premises read its instance (TryCallable), imaged as ValueCallResult images an Item's result: by its inputs.
            if (ownBinder is FunctionKoto callee)
            {
                var instance = itemInstance is null ? result
                    : this.SubstituteStoredOrigins(itemInstance.Components[1], ownBinder, origins.AsSpan(0, originCount), argumentOrigins.AsSpan(0, inputCount));
                this.RequireResultPremises(callee, instance, call, pairs);
            }

            // Every relation of the call is formed (its waiting parts completed and fitted above).
            this.FixCallRegions(call, result, null, operations.AsSpan(0, count), []);

            var inputs = count == 0 ? BoundType.Unit : this.types.Tuple(instantiated.AsSpan(0, count));
            // A Closure callee declares its definition's signature, the world retention reads (R4-M159).
            var declaredSignature = closureType is not null ? this.ClosureDefinitionSignature(closureType)! : signature;
            signature = this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [inputs, result]);
            var plan = HirTables.CallStorage(call);
            if (plan is null)
            {
                HirTables.WriteCallStorage(call, plan = new());
            }

            plan.SetValue(call.Method!, signature, operations.AsSpan(0, count), declaredSignature, receiverOperation, receiver);
            plan.SetCaseReceiver(decider, sharedReceiver);
            return Complete(call, result);
        }
        finally
        {
            this.ReturnInferences(kept, 1);
            this.rowScratch.Return(rows, clearArray: true);
            this.indexScratch.Return(childSlice);
            this.childRows.RemoveRange(childBase, this.childRows.Count - childBase);
            this.argumentOperationScratch.Return(operations, clearArray: true);
            this.typeScratch.Return(instantiated, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
            this.originScratch.Return(argumentOrigins, clearArray: true);
        }
    }

    // SPEC 15.6.4, 10.5.1 (PLAN G494): the first pass over a value call's arguments. Each is prepared, its rows composed, and a part whose
    // Type is the solve's evidence is completed and adapted at its declared parameter (AcquireValueCallPart); a part that waits for the
    // solve (WaitsForValueCallSolve) keeps an operation without an adapted Type, which BindValueCall completes at its instantiated
    // parameter, a Typed one its adaptation at its declared parameter as the solve's evidence (PLAN G537, G2058). Rule W (DECISIONS
    // BU-79; SPEC 23.1.2): a failed part and a misfitting one (the call's record) take no operation and are no evidence; the pass goes on,
    // and `formed` tells the call that it forms no result.
    private void AcquireValueCallArguments(
        InvocationKoto call,
        BindingScope scope,
        BoundType parameters,
        Span<BoundArgumentOperation> operations,
        Span<BoundType> instantiated,
        ref SlotSolution solution,
        ref bool formed)
    {
        for (var i = 0; i < instantiated.Length; i++)
        {
            var source = call.ArgumentNodes[i];
            var parameter = parameters.Components[i];
            if (!this.PrepareArgument(source, scope, default, callableContext: true))
            {
                formed = false;
            }
            else
            {
                solution.Rows[i] = new(i, -1, 0, source, parameter, parameter, this.OwnContribution(source)); // Once the part is recorded.
                this.RetainArgumentRows(ref solution, i); // R3: composed while the part is prepared, before its completion.
                if (this.WaitsForValueCallSolve(source, parameter))
                {
                    operations[i] = new(source, null, parameter, ArgumentOperationKind.Value, ArgumentAdaptation.Exact, ParameterIndex: i);
                    // As the named call's evidence (InferAdapted): a Closure or Function Item at a Function Type, erased after the
                    // solve, as its own Type; a join taken through its sources after the solve as one value here.
                    if (this.KindOf(source) == PartKind.Typed && HirTables.TypeOf(source) is { } own &&
                        this.AdaptInput(source, FixedPattern.Open(parameter), this.ArgumentType(source, own), scope, null, null, out var adapted, out _, out _, deferAcquisition: true))
                    {
                        instantiated[i] = adapted;
                    }
                }
                else
                {
                    this.AcquireValueCallPart(call, i, parameter, scope, operations, instantiated, ref formed);
                }
            }
        }
    }

    // SPEC 15.6.4, 15.1.5: a prepared argument of a value call completed at `parameter` (CompleteValueCallPart) and adapted to it: its
    // operation and the Type it acquires, which the call's substitution then instantiates; an unfitted literal, which waits for the
    // solve (WaitsForValueCallSolve), adapts as a Literal. An acquisition is deferred, as a payload's is (CompletePayloads): where the
    // argument fits structurally, a bare Place without its spelling is recorded at the call (the first, SPEC 15.1.5). A part that fails,
    // or misfits (the call's record), takes no operation (rule W), and so does a refused one, whose lent Type is read for structure only
    // (R7-M95 E4a-4, superseding BU-96 for its own relation). `formed` turns false unless the part is taken and acquired.
    private void AcquireValueCallPart(
        InvocationKoto call,
        int i,
        BoundType parameter,
        BindingScope scope,
        Span<BoundArgumentOperation> operations,
        Span<BoundType> instantiated,
        ref bool formed)
    {
        var source = call.ArgumentNodes[i];
        operations[i] = default;
        var literal = IsUnfittedLiteral(source);
        var actual = this.CompleteValueCallPart(source, parameter, scope);
        if (actual is null || HirTables.State(source) != BindingState.Resolved)
        {
            formed = false;
            return;
        }

        actual = this.ArgumentType(source, actual);
        this.acquisitionFailure = null;
        if (!this.AdaptInput(source, FixedPattern.Open(parameter), actual, scope, null, null, out var adapted, out var quality, out var kind, deferAcquisition: true) ||
            (this.acquisitionFailure is not null && !this.FitsStructuralPartAt(adapted, parameter, source)))
        {
            this.Record(call, BindingRequirement.NoApplicableCandidate, []); // One record, however many parts misfit.
            formed = false;
            return;
        }

        if (this.acquisitionFailure is { } acquisition)
        {
            this.RecordNumberedPending(call, acquisition.Kind, this.AcquisitionRecord(call, acquisition.Kind, acquisition.Place, acquisition.Object));
            formed = false;
            return;
        }

        // ArgumentType includes the already selected expected adaptation. Retain the original syntax
        // Type as the source identity, as ordinary calls do; ownership applies that adaptation once.
        operations[i] = new(
            source, HirTables.TypeOf(source), parameter, kind, literal ? ArgumentAdaptation.ExpectedTypeFitting : quality, ParameterIndex: i, AdaptedType: adapted);
        instantiated[i] = adapted;
    }

    // SPEC 15.6.4, 15.8.2 (DECISIONS R4-M152): a value call's result. Fresh input Origins and fixed shared capture results retain their
    // complete call contracts; a result over the per-call inputs takes the arguments' Origins, as an ordinary call's does; one written
    // over a fixed Origin of the calling body stays as written. A Closure's result naming its call receiver ρ takes the receiver
    // acquisition's Origin, and one naming its call result atom (P8's per-call result Origin, SPEC 15.8.2) takes this call's own call
    // result region in the calling body (CallResultRegion, B1; the region of a callee Origin no evidence supplies, 15.6.4, BU-104), each
    // image built only where the result names its atom; one naming another Closure's atom is a broken contract (F1's residue, R7-M53).
    // The relations of that region, and of an Origin parameter that the call solved (SolvedResultOrigins), are the call's rows (RequireClause), so
    // a result naming one is proven well formed here, as a named callee's is (FormResultPremises; 15.6.4 step 3, R7-M307).
    private BoundType? ValueCallResult(
        InvocationKoto call,
        BoundType signature,
        Koto? ownBinder,
        ReadOnlySpan<BoundOrigin> origins,
        ReadOnlySpan<BoundOrigin> inputs,
        SemanticsKind receiver,
        in BoundArgumentOperation acquisition,
        OriginInference? solved)
    {
        var result = signature.Components[1];
        var closure = ownBinder is FunctionKoto { IsAnonymous: true } binder && ClosureDef.Of(binder) is not null ? binder : null;
        var atoms = closure is null ? CallAtoms.None : this.CallAtomsOf(result, closure, call);
        if ((atoms & CallAtoms.Foreign) != 0)
        {
            return this.Record(call, BindingRequirement.Internal, []); // F1's residue (DECISIONS R4-M159, R7-M53, R7-M57; C-488 C3): no form reaches it.
        }

        if (ownBinder is null)
        {
            return result;
        }

        var image = (atoms & CallAtoms.Receiver) != 0 ? this.ReceiverImage(call, receiver, acquisition) : null;
        var resultImage = (atoms & CallAtoms.Result) != 0 ? this.CallResultRegion(call) : null;
        var images = new PerCallImages(inputs, image, resultImage);
        var imaged = this.LacksImage(result, ownBinder, origins, images)
            ? this.Record(call, BindingRequirement.Unsupported, []) : this.SubstituteStoredOrigins(result, ownBinder, origins, images);
        if ((resultImage is not null || (closure is not null && !origins.IsEmpty)) && imaged is not null)
        {
            this.FormResultPremises(closure!, result, imaged, call, default);
        }

        return imaged;
    }
}
