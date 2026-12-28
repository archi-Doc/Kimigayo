// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Call retention, per call (contract in TyCtxt.Retention.cs): TyCtxt.Retains over a callee and a call's Subst (a `drop` over its
// destruction receiver), or over a Value callee's declared signature, and RetainsErasedDestruction over a destroyed part, memoized until
// an edit, and the instantiated contract Binding computes it over (Binding.Retention.cs).
internal sealed partial class TyCtxt
{
    // HandedCallables' depth bound on its own steps, Type parts (Handed), where Binding's StorageBound counts Holdings entries (a Dictionary
    // level is one part, two entries): past it a growing recursive Type's parts are the Limit, as MirTypes.Holding's bound reports it.
    internal const int HandedBound = 32;

    // Per callee, signature or erased destruction's receiver, Type instantiation, the view (the premise scope and the view's cases of the
    // pair binders the call reads, CasesOf) or owner the computation reads and a Closure's or bounded value's call receiver (RetentionKey); kept across passes with no edit, whose contracts are the
    // same, and discarded with the source analysis at an edit (Binding.Invalidate). A contract reads its local regions' bounds
    // (Binding.AddRegionMeet), so its key holds Binding.RetentionState: the region graph's version until the pass's bodies are bound and
    // checked, Complete afterwards, so a read while a body binds (Binding.ReceiverIndependence) is kept apart from the whole-body one A5
    // reads (DECISIONS: G570).
    private readonly Dictionary<RetentionKey, CallRetention> retentions = new();

    // SPEC 15.5's fact of a declaration's own contract (Binding.SharedLending), with the same lifetime (ResetRetentions): the declaration
    // check reads it, never the contract (G2348 r4 R4.2). Under no Subst and in no case, so the declaration's symbol, a Closure's Type or an
    // accessor's erased signature (Type; null for a callee) and the retention state fix every other part of its contract's RetentionKey.
    private readonly Dictionary<(BindingSymbol Owner, BoundType? Type, int State), Binding.SharedLendingFact> sharedLending = new();

    // SPEC 8.13.2's bound of a verified specialization's body (Binding.SpecializationBound), per specialization, with the same lifetime: it
    // is a record of the memo above; with the stated Types its check reads (Binding.StatedSignature) and the two questions it asks
    // (Binding.Keeps, StatedParts).
    private readonly Dictionary<BindingSymbol, SpecializationBound?> specializationBounds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(BindingSymbol Function, int Slot), BoundType?> statedSignatures = new();
    private readonly Dictionary<(Binding.Specialization Key, StatedPart Value, bool Lent, StatedPart Place), StatedFit> statedFits = new();
    private readonly Dictionary<(BoundType Type, BindingSymbol Function, BindingSymbol Others, BoundType Other, PairCase[] Cases), StatedPart[]> statedParts = new();

    // Record's fixpoint (PLAN G2301): the records being computed, in Tarjan's order (recordStack), each one's frame while it is computed
    // (recordAt), and the frame whose computation asks (recordAsker; -1: none). Empty between queries; cleared with the memo.
    private readonly List<RecordFrame> recordStack = new();
    private readonly Dictionary<RetentionKey, int> recordAt = new();

    // The list of what a computation hands its body (Binding.HandedCallable), complete before it opens: the callables its premises hand
    // and the Function parts of its declared Types (Binding.HandedSignatures), each instantiated as its inputs (Signature, HandedInstances)
    // beside its declared signature, then the parts of the instance's Types no entry's Signature is (InstanceParts); and the subjects of
    // those walks (HandedSubjects). Binding.Retains and RetainsErased take both; both cleared at each list's start (HandedSignatures,
    // ErasedRetention) and reused.
    private readonly List<Binding.HandedCallable> retentionBounds = new();
    private readonly List<(BoundType? Type, PairCase[] Cases)> retentionSubjects = new();

    // HandedCallables' answers per interned Type (the callables, and the parts left unentered past HandedBound: [] within it), kept as the
    // retentions are, and its walk's scratch.
    private readonly Dictionary<BoundType, (BoundType[] Callables, BoundType[] Past, BoundType[] Bounded)> handedCallables = new(ReferenceEqualityComparer.Instance);
    private readonly List<BoundType> handedFound = new();
    private readonly List<BoundType> handedBounded = new(); // The declared Types met whose declaration states a callable of its arguments (States), empty between queries.
    private readonly Dictionary<BoundType, int> handedSeen = new(ReferenceEqualityComparer.Instance); // Each part's shallowest depth (Binding.Enters).
    private readonly Dictionary<BoundType, bool> handedPast = new(ReferenceEqualityComparer.Instance); // HandedPast's answers, per query.
    private readonly HashSet<BoundType> handedHeld = new(ReferenceEqualityComparer.Instance); // The held Closures HandedFunctions has read, per query.
    private readonly List<BoundType> handedFunctions = new(); // HandedFunctions' answer, reused.
    private readonly Dictionary<BindingSymbol, bool> handing = new(ReferenceEqualityComparer.Instance); // Solved's answers.
    private int recordAsker = -1; // Record's asking frame (recordStack).

    // SPEC 15.6.4, 7.7.4: the parts of a callable's signature that a call of it gives its caller: its result, and each input, where it may write. A Function value
    // that is an input as it is, or past shared layers, is one that the caller gives: it calls none by it, but whoever writes one is given its inputs in turn.
    internal static List<BoundType> Given(BoundType callable)
    {
        var given = new List<BoundType>();
        Signature(callable, called: true);
        return given;

        void Signature(BoundType function, bool called)
        {
            Array.ForEach(Inputs(function), x => Part(x, !called));
            Part(function.Components[1], called);
        }

        void Part(BoundType type, bool comes)
        {
            while (!comes && type is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref or SemanticsKind.ObjRef })
            {
                type = type.Components[0];
            }

            if (comes || type.Kind != BoundTypeKind.Function)
            {
                given.Add(type);
            }
            else
            {
                Signature(type, called: false);
            }
        }
    }

    // A Callable signature's inputs: its first component's, none for `()`; the one reading of a Function Type's parameters (Binding's
    // Compose reads it too).
    internal static BoundType[] Inputs(BoundType signature)
        => ReferenceEquals(signature.Components[0], BoundType.Unit) ? [] : (BoundType[])signature.Components[0].Components;

    // Whether an instance brings an abstract part of the scope that wrote it (InstanceScope; Binding.AddInstancePremises reads it too).
    internal static bool HasAbstractPart(Subst types)
    {
        var found = types.Self?.HasAbstractPart == true || types.Declaring?.HasAbstractPart == true;
        foreach (var type in types.Types)
        {
            found |= type?.HasAbstractPart == true;
        }

        return found;
    }

    // SPEC 15.6.4: the retention of a direct call of a callee under its Subst (a Fn, Requirement or Virtual MIR callee, the function the
    // Subst targets, or an Intrinsic one's library declaration; its default templates are A5's), called in `definition`, in the Semantics
    // case `cases` (SPEC 8.15; none for a case-free reading): the contract of the function the call runs (ContractRetains). A requirement
    // on a Self with no abstract part runs its witness (SPEC 8.15, 9, 15.6.4; DECISIONS R7-M127): the Body RequirementImplementation
    // answers, read under its own instance, whose Self is none, so it runs itself; any other answer keeps the requirement's contract (a
    // shim's declaration is the requirement, a Storage witness's operation has its signature, a failure is the failed input).
    internal CallRetention Retains(BindingSymbol callee, Subst? subst, BindingSymbol? definition, ReadOnlySpan<PairCase> cases)
    {
        Debug.Assert(subst is null || ReferenceEquals(subst.Target, callee));
        var premises = binding.EffectPremises(definition);
        return subst is not null && this.RequirementImplementation(callee, subst) is { Kind: RequirementTargetKind.Body } runs
            ? this.ContractRetains(runs.Target!, runs.Subst, premises, cases, null, this.Solved(runs.Target!, runs.Subst))
            : this.ContractRetains(callee, subst, premises, cases, null, this.Solved(callee, subst));
    }

    // A function's public contract as its own body reads it (Binding.ShownTypes.Own; SPEC 8.15.1), no call's: what a specialization's bound reads of its
    // original (Binding.SpecializationBound), and A5 of a callee whose result a specialization's body takes (MirBorrows.Handed).
    internal CallRetention OwnRetains(BindingSymbol function)
        => this.Record(this.ContractKey(function, null, null, new(binding.ConstraintScope(function.Declaration), [], Binding.ShownTypes.Own)), null);

    // SPEC 8.13.2: a verified specialization's retention bound, which A5 checks its body against (Binding.SpecializationBound); null for
    // any other function. Memoized per specialization.
    internal SpecializationBound? SpecializationBound(BindingSymbol? function)
    {
        if (binding.SpecializationOriginal(function) is null)
        {
            return null;
        }

        if (!this.specializationBounds.TryGetValue(function!, out var bound))
        {
            this.specializationBounds[function!] = bound = binding.SpecializationBound(function);
        }

        return bound;
    }

    internal StatedFit Keeps(SpecializationBound bound, StatedPart value, bool lent, StatedPart place)
    {
        var asked = (bound.Key, value with { Reads = 0, Place = value.Place & StatedPlace.Inside }, lent, place with { Reads = 0, Place = place.Place & StatedPlace.Inside });
        ref var fit = ref CollectionsMarshal.GetValueRefOrAddDefault(this.statedFits, asked, out var known);
        return known ? fit : this.statedFits[asked] = binding.Keeps(bound, value, lent, place);
    }

    internal StatedFit Converts(BoundType value, bool lent, BoundType place, ReadOnlySpan<PairCase> cases) => binding.Converts(null, value, lent, place, this.CasesOf(place, cases));

    internal BoundType? StatedSignature(BindingSymbol function, int slot)
        => this.statedSignatures.TryGetValue((function, slot), out var type) ? type : this.statedSignatures[(function, slot)] = binding.StatedSignature(function, slot);

    // Two statements' parts in a Semantics case, keyed by the cases of the binders the two Types read (CasesOf).
    internal StatedPart[] StatedParts(BindingSymbol function, BoundType type, BindingSymbol others, BoundType other, ReadOnlySpan<PairCase> cases)
    {
        var asked = (type, function, others, other, Cases: this.CasesOf(type, other, cases));
        return this.statedParts.TryGetValue(asked, out var parts) ? parts : this.statedParts[asked] = binding.StatedParts(function, type, others, other, asked.Cases);
    }

    // SPEC 15.6.4, 8.4 (β′, DECISIONS R4-M154): the erased signatures of the requirements that a Contract itself declares, on a Self, each
    // `(inputs) -> result` with Self and the Contract reference's bindings substituted, in the terms of the code at `scope` (Binding.CallerType;
    // PLAN G2883): a function requirement's parameters and result, a Property requirement's present accessors' receiver, input and result, and
    // the declaration binding its per-call Origins (the requirement, or the accessor, else its Property), into `signatures`; whether every one
    // substitutes (false: CallRetention.Limit). An inherited requirement is read at its ancestor's own reference, so the caller hands each ancestor too.
    // Each call of a requirement chooses what its own Type parameters are, so where its signature names one they stand for themselves (AsDeclared): only the contract
    // of a requirement whose body the call does not see reads such a signature (Contract); every other reader stops at the limit (HandedInstances, StatedIn).
    internal bool RequirementSignatures(BoundType self, BindingSymbol contract, BindingScope scope, List<Binding.HandedCallable> signatures)
    {
        for (var i = 0; i < contract.Contract!.Requirements.Count; i++)
        {
            var requirement = contract.Contract!.Requirements[i];
            if (!contract.Contract!.Declares(requirement))
            {
                continue; // An inherited requirement is its ancestor's row's, whose reference is at `self` (DECISIONS R7-M30).
            }

            var subst = this.Synthesized(requirement.Symbol, self, contract.Type);
            subst = requirement.Symbol.Schema is { GenericSlots.Count: > 0 } && Array.Exists(this.Declared(requirement.Symbol), type => type is null || this.Apply(type, subst).Type is null)
                ? this.AsDeclared(requirement.Symbol, self, contract.Type) : subst;
            var substituted = requirement.Symbol.Property is { } property
                ? this.AccessorSignature(property.Getter, subst, scope, signatures) && this.AccessorSignature(property.Setter, subst, scope, signatures)
                : this.FunctionSignature(requirement.Symbol, subst, scope, signatures);
            if (!substituted)
            {
                return false;
            }
        }

        return true;
    }

    // C8: a Value callee's retention, read over the Callable signature it declares, whose abstract Origins are the call's fresh regions
    // (step 1). A closure's or item's is read under the premises of its declaration's body (Binding.SignatureOwner); any other is an
    // erased callable, which reads no declaration's premises: its key is the scope its Types are read under, the calling definition's
    // for a call (InstanceScope's rule), and its call receiver input, a Callable-bounded value's (BoundedReceiver; PLAN G2296), else none.
    // A Closure's contract has its call receiver at input 0 (HasReceiverInput; SPEC 15.8.2, 7.7.3, DECISIONS
    // R4-M148 as Z4-M amends it): the receiver the callee's Type admits (ClosureReceiverIn: a view's case Type its case's, so a by-case
    // call's Shared side reads its environment and writes none of it, SPEC 15.8.2) over the callee (Binding.ClosureReceiver), whose
    // environment the walk reads as the body sees it (ClosureEnvironment); its key holds the instance, its definition (by its symbol),
    // context and that receiver. A callee that a Type's instance holds (HeldType), an item alike, has the walk of its enclosing
    // declarations read under that instance (Binding.ExtractHeldPremises). A closure's or item's instance (its context, SubstOfItem; a held
    // one's holds the holding instance) is read under InstanceScope, as a direct call's Subst is, which its key's View holds (PLAN G2278,
    // G2301). A Closure whose definition did not bind is keyed as an item is, by the signature, its owner and context,
    // the shape of a bound one without a receiver, which is complete: a definition's bound state is fixed for one Binding result, whose
    // edit discards the memo. `cases`: the view the call reads the signature in (SPEC 8.15.2); both keys hold its cases of the binders
    // the callee and the signature read (CasesOf's rule: a Closure's or nested Item's callee, the whole view), so one case's answer
    // never serves another. An Item whose function is erased under its own substitution (ErasedCallee over SubstOfItem: an open key that
    // may select a specialization, a virtual on a varying Declaring, a requirement on an abstract Self) runs what a call of the function by
    // name runs, so it is read as InstanceRetention reads that call: erased, by that answer's Binder, Types and Relates, in the same
    // scope's view, keyed by its function, substitution and that view (SPEC 8.13.3, 6.4.1, 15.6.4; PLAN G2295). A closure's or
    // item's that is not erased is a record that the records of what it hands may ask (Record, ValueRetention); an erased one's is not.
    internal CallRetention Retains(BoundType callee, BoundType signature, BindingSymbol? definition, ReadOnlySpan<PairCase> cases)
        => this.ValueRetains(callee, signature, binding.EffectPremises(definition), cases);

    // SPEC 16.3.3, 15.6.4 (DECISIONS BU-47): an erased destruction's retention, of a destroyed part whose `drop` the destruction walk
    // cannot see (a handle whose View Target is not Sealed, a Function value's environment, an abstract part in its generic body): the
    // erased call `(uniq/P) -> ()` (R4-M52) over its destruction receiver, read and keyed as a Value call's erased signature is, under
    // the calling definition's premises, in the view `cases` of the destruction walk that reached the part (its key holds the
    // view's cases of the binders the receiver reads, CasesOf).
    internal CallRetention RetainsErasedDestruction(BoundType part, BindingSymbol? definition, ReadOnlySpan<PairCase> cases)
    {
        var premises = binding.EffectPremises(definition);
        var receiver = this.DestructionReceiver(part);
        var held = this.CasesOf(receiver, cases);
        var key = this.ContractKey(null, receiver, null, new(premises, held));
        if (this.retentions.TryGetValue(key, out var known))
        {
            return known;
        }

        var retention = this.ErasedRetention(key.View, [receiver], BoundType.Unit, new(null, null, Relates: true, null));
        this.retentions.Add(key, retention);
        return retention;
    }

    // SPEC 15.5's fact (Binding.SharedLending) of a callee's own contract, with no Subst: the contract Retains computes for the callee
    // with no Subst, its signature instantiated as Retains instantiates it (Instances); none where it does not form (SignatureFormed: the
    // check rests on that failure).
    internal Binding.SharedLendingFact SharedLending(BindingSymbol callee)
    {
        (BindingSymbol, BoundType?, int) key = (callee, null, binding.RetentionState);
        if (this.sharedLending.TryGetValue(key, out var known))
        {
            return known;
        }

        var view = new Binding.RetentionView(binding.ConstraintScope(callee.Declaration), []);
        var fact = this.Instances(callee, null, out var inputs) is { } result
            ? binding.SharedLending((FunctionKoto)callee.Declaration, this.InputsInView(inputs, view), binding.InView(result, view), view) : Binding.SharedLendingFact.None;
        this.sharedLending.Add(key, fact);
        return fact;
    }

    // SPEC 15.5's fact of a Closure's own contract over its Value signature, which its Type gives (Binding.ClosureDefinitionSignature), its
    // call receiver at input 0 (Retains' inputs for a bound Closure, in no case); none for a Closure whose definition did not bind.
    internal Binding.SharedLendingFact SharedLending(BoundType callee, BoundType signature)
    {
        if (Closure(callee) is not { } closure)
        {
            return Binding.SharedLendingFact.None;
        }

        var key = (closure.Symbol!, closure, binding.RetentionState);
        if (this.sharedLending.TryGetValue(key, out var known))
        {
            return known;
        }

        var owner = (FunctionKoto)closure.Symbol!.Declaration!;
        var view = new Binding.RetentionView(binding.ConstraintScope(owner), []);
        var fact = binding.SharedLending(owner, closure, this.ClosureReceiverIn(closure), this.InputsInView(Inputs(signature), view), binding.InView(signature.Components[1], view), HeldType(closure), view);
        this.sharedLending.Add(key, fact);
        return fact;
    }

    // SPEC 15.5's fact of a bodyless accessor requirement's own contract: its erased signature as callers read it (RequirementSignatures'
    // AccessorSignature) in the Contract's own terms, with no Subst; keyed by its Property's symbol and that Function Type (a `get`'s or a
    // `set`'s). None for an accessor the requirement does not declare, or one that results in Unit.
    internal Binding.SharedLendingFact SharedLending(BoundAccessor accessor)
    {
        if (accessor is not { IsPresent: true, Result: { } result })
        {
            return Binding.SharedLendingFact.None;
        }

        ReadOnlySpan<BoundType> inputs = (accessor.Receiver, accessor.Input) switch
        {
            ({ } receiver, { } input) => [receiver, input],
            ({ } receiver, null) => [receiver],
            (null, { } input) => [input],
            _ => [],
        };

        var signature = this.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [inputs.IsEmpty ? BoundType.Unit : this.Tuple(inputs), result]);
        var key = (accessor.Property.Symbol, signature, binding.RetentionState);
        if (this.sharedLending.TryGetValue(key, out var known))
        {
            return known;
        }

        var fact = binding.SharedLendingErased(accessor.Binder, inputs, result, new(accessor.Binder, null, Relates: true, accessor.Binder));
        this.sharedLending.Add(key, fact);
        return fact;
    }

    // SPEC 15.8.2, 8.10 (DECISIONS R4-M126 D-6, R4-M148): whether a Value callee's contract has the call receiver input, input 0: the
    // callee, without its acquisition layer (Binding.CallableCore), is a Closure whose definition is bound, or of an abstract Type, whose
    // Callable bound acquires it (BoundedReceiver; PLAN G2296). The one predicate Retains and MirBorrows' slot mapping read; a Function
    // value, whose environment is Owned, and a function item, which has none, have no such input.
    internal bool HasReceiverInput(BoundType callee) => Closure(callee) is not null || this.BoundedReceiver(callee) is not null;

    // Whether a contract of `callee` is that of the very body which runs (ErasedCallee's complement among functions): no implementation chooses a Type for it.
    internal bool Sees(BindingSymbol callee, Subst? types) => callee.Declaration is FunctionKoto { IsRequirement: false } && this.ErasedCallee(callee, types) is null;

    // SPEC 15.8.2 (DECISIONS R4-M148): the environment a Closure Type's value holds as its body sees it, the one reading of every Closure
    // part of a contract input (a Closure callee's receiver, Binding.RetentionInput; one nested in an input, RetentionParts): its definition's
    // environment Type under the Type's closure context (ReadableInstance, DECISIONS BU-36, R4-M139; null where it does not substitute,
    // CallRetention.Limit). A Closure Type a local's initializer inferred names the local's regions, not the Origins its signature and its
    // body name. A Closure whose definition Binding did not bind is read as it is, a dependent of Binding's rejection.
    internal BoundType? ClosureEnvironment(BoundType closure)
    {
        if (ClosureDef.Of(closure)?.EnvironmentType is not { } environment)
        {
            return closure;
        }

        return closure.InstanceContext is { } context ? this.ReadableInstance(environment, context) : environment;
    }

    // SPEC 7.7.3 (DECISIONS R4-M128, R4-M148): the call receiver a Closure Type's case admits, given a case Type of a view or the
    // instance: the definition's case-free receiver unless it is Shared, else Exclusive where a capture whose bare acquisition Reborrows
    // by case (BoundCapture.BareReborrows) has an exclusive layer as its component in this Type (`uniq`, `objuniq`, or a pair layer
    // admitting one), else Shared; the instance gives Receiver. MirCases.Branch decides a by-case call's side by it, MirValidator's case
    // row checks that each view borrows a Closure callee in the receiver it admits, and Retains takes it as a Closure contract's call
    // receiver input (SPEC 7.7.3, 15.8.2, PLAN G13).
    internal SemanticsKind ClosureReceiverIn(BoundType closure)
    {
        var definition = ClosureDef.Of(closure)!;
        if (definition.CaseFreeReceiver != SemanticsKind.Ref)
        {
            return definition.CaseFreeReceiver;
        }

        for (var i = 0; i < definition.Captures.Count; i++)
        {
            if (definition.Captures[i].BareReborrows && closure.Components[i] is var component &&
                (component is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Uniq or SemanticsKind.ObjUniq } ||
                (binding.LayerAdmitted(component) & (SemanticsMask.Uniq | SemanticsMask.ObjUniq)) != 0))
            {
                return SemanticsKind.Uniq;
            }
        }

        return SemanticsKind.Ref;
    }

    /// <summary>Gets the parts the handed-callable walks entered (Handed) and the Types HandedFunctions read, for the scaling tests.</summary>
    internal int HandedWork { get; private set; }

    // SPEC 15.6.4, 8.10 (DECISIONS R4-M52, R4-M154): the callables a value of a Type hands a callee's body that holds it: every Function
    // Type, an erased callable whose relations its retention adds, and held Closure (HandedStep) at any depth of its components, a pair
    // layer's target included, the Type itself among them; a held Closure is one part, whose captures the body that holds it cannot name:
    // its reader takes the Function parts of its environment in its place (HandedFunctions).
    // Walked once per interned Type (each part once) and kept until an edit, as the retentions are. `past`: the parts the walk met past
    // HandedBound where Handed asks and never entered within the bound (Binding.Enters), in the order met, so the list may lack a callable
    // in one of them: its reader (HandedFunctions) makes each a subject of the contract's Limit (G408B-17). It names parts and asks no
    // Binding predicate of them.
    internal ReadOnlySpan<BoundType> HandedCallables(BoundType type, out ReadOnlySpan<BoundType> past)
    {
        if (!this.handedCallables.TryGetValue(type, out var known))
        {
            this.handedFound.Clear();
            this.handedSeen.Clear();
            this.handedPast.Clear();
            this.Handed(type, 0);
            known = (this.handedFound.Count == 0 ? [] : [.. this.handedFound],
                !Binding.Past(this.handedSeen, HandedBound) ? [] : [.. this.handedSeen.Where(static x => x.Value > HandedBound).Select(static x => x.Key)],
                this.handedBounded.Count == 0 ? [] : [.. this.handedBounded]);
            this.handedCallables.Add(type, known);
            this.handedBounded.Clear();
        }

        past = known.Past;
        return known.Callables;
    }

    // The Function parts of a Type (HandedCallables) and, in place of each Closure it holds, those of that Closure's environment as its body
    // sees it (ClosureEnvironment), whose depth is counted from there. That ends: a Closure Type enters a Type only as a Type argument or a
    // capture, so a finite Type holds finitely many, and each is read once (handedHeld). Each part left unentered past HandedBound is added
    // to `subjects` in `cases`. Until the next query.
    internal ReadOnlySpan<BoundType> HandedFunctions(BoundType type, List<(BoundType? Type, PairCase[] Cases)> subjects, PairCase[] cases)
    {
        this.handedHeld.Clear();
        this.handedFunctions.Clear();
        Read(type);
        return CollectionsMarshal.AsSpan(this.handedFunctions);

        void Read(BoundType type)
        {
            this.HandedWork++;
            var callables = this.HandedCallables(type, out var past);
            foreach (var part in past)
            {
                subjects.Add((part, cases));
            }

            foreach (var callable in callables)
            {
                if (callable.Kind == BoundTypeKind.Function)
                {
                    this.handedFunctions.Add(callable);
                    continue;
                }

                var environment = this.handedHeld.Add(callable) ? this.ClosureEnvironment(callable) : null;
                for (var i = 0; environment is not null && i < environment.Components.Count; i++)
                {
                    Read(environment.Components[i]);
                }
            }
        }
    }

    // The subjects of the last list's walks (retentionSubjects: HandedSignatures', InstanceParts'), which the contract computed over the
    // list begins with (Binding.Retains, RetainsErased).
    internal ReadOnlySpan<(BoundType? Type, PairCase[] Cases)> HandedSubjects => CollectionsMarshal.AsSpan(this.retentionSubjects);

    // Whether every Type of a callee's signature formed (Signature). A contract read over one that did not, its own or a handed
    // requirement's, rests on that failure (SPEC 23.1.2): Instances (a call's contract, SPEC 15.5's fact), ValueRetention (a Value callee's)
    // and FunctionSignature read this first and give no retention (CallRetention.Limit) and no fact (SharedLendingFact.None: the
    // declaration check judges nothing, with no record); no call selects such a callee.
    internal bool SignatureFormed(BindingSymbol callee)
    {
        var formed = this.Signature(callee, null, -1, out var count) is not null;
        for (var i = 0; formed && i < count; i++)
        {
            formed = this.Signature(callee, null, i, out _) is not null;
        }

        return formed;
    }

    internal void ResetRetentions()
    {
        this.retentions.Clear();
        this.sharedLending.Clear();
        this.numbered.Clear(); // A Closure's captures are read from its definition.
        this.numberedInstances.Clear();
        this.contracts.Clear();
        this.statedCallables.Clear();
        this.specializationBounds.Clear();
        this.statedSignatures.Clear();
        this.statedFits.Clear();
        this.statedParts.Clear();
        this.handedCallables.Clear();
        this.handing.Clear();
        binding.ForgetRecords();
        this.recordStack.Clear();
        this.recordAt.Clear();
        this.recordAsker = -1;
    }

    // SPEC 15.6.4, O-840 (A) (PLAN G2301): what a handed callable keeps, the record of a direct call of it by its instantiated signature,
    // which the handing callee `definition`'s body makes, decided once, by the instance: null for an entry with no Declared, which the body
    // cannot call by a declaration, or through which nothing that can carry a Loan passes (Binding.CallMayCarry; the Limit where that walk
    // met Binding's Limit); a Closure's and an Item's, the Value path's record (Retains); an entry's whose Member names a function, that
    // function's own contract at the Member (ContractRetains), as a direct call of it reads it, never its witness's, where it is erased
    // (ErasedCallee) with the Origins that the handing callee chooses, and where its Self's atom has evidence (Binding.HasHandedEvidence)
    // through the Contract reference the Self's conformance states (Binding.ConformanceReference); else an erased record, whose
    // Origins the handing callee chooses (ErasedCallee.Host), with no memo of its own (the handing contract's memo holds it): a
    // Function value's by its own Type, its stated result and its per-call Origins with its Binder, also where a Callable bound's instance
    // is that Type (design-t section 2); an accessor's and an abstract F's by the entry's signature.
    // Every record numbers its inputs as the entry's Signature (design-t 13.2): a bound's entry has its call receiver at input 0
    // (Binding.Hand; its Instance is the value the receiver acquires, any other entry's its Signature), which a Closure's record and an
    // abstract F's have; a Function value's or an item's, whose own call has none (HasReceiverInput), gains a row-less one there.
    // ReceiverLift, the entry's receiver lift (Binding.Links): SPEC 8.10: an owner call borrows the value for a Shared or Exclusive body, so that
    // Closure record's input 0 lies one read above the entry's parameter 0: 1 where the record's input 0 is a borrow and the Signature's
    // parameter 0 is not; 0 for every other record, whose input 0 is the Signature's parameter 0 or has no row. The entry with its
    // record, its lift and its row (Binding.HandedRow: Visible, Conformance or Erased), which every entry has, also one with no record.
    // `view`: the reading of the handing contract's instance, whose premises (InstanceScope) the entry's Signature is read under
    // (HandedInstances), so each of its records is read under them too, never under the handing callee's, whose clauses speak of other Types
    // (PLAN G2606). `definition`: the handing callee, which chooses Origins alone (Host).
    internal Binding.HandedCallable RecordOf(in Binding.HandedCallable entry, BindingSymbol definition, Binding.RetentionView view)
    {
        view = this.Handing(entry, definition, view);
        var (scope, cases) = (view.Premises!, view.Cases);
        var value = entry.Instance;
        var closure = value is null ? null : Closure(value);
        var core = value is null ? null : Binding.CallableCore(value);
        var receiverless = value is not null && !ReferenceEquals(value, entry.Signature) && !this.HasReceiverInput(value);
        var (signature, binder) = core is { Kind: BoundTypeKind.Function } ? (core, core.Binder) : (entry.Signature, entry.Binder);
        var recorded = entry with
        {
            Row = this.RowOf(entry),
            Relates = entry.Function is not { } called || this.ErasedCallee(called.Target, called) is not { Relates: false },
        };
        if (entry.Declared is null || !binding.CallMayCarry(signature, cases, out var complete))
        {
            return recorded;
        }

        if (!complete)
        {
            return recorded with { Record = CallRetention.Limit };
        }

        if (recorded.Row == Binding.HandedRow.Visible)
        {
            var lift = 0;
            if (closure is not null)
            {
                var receiver = binding.ClosureReceiver((FunctionKoto)closure.Symbol!.Declaration!, this.ClosureReceiverIn(closure), closure);
                lift = receiver.Kind == BoundTypeKind.Semantics && Inputs(entry.Signature)[0].Kind != BoundTypeKind.Semantics ? 1 : 0;
            }

            var own = closure is not null ? binding.ClosureSignature(closure) : binding.FunctionItemSignature(core!);
            return recorded with { Record = own is null ? CallRetention.Limit : Numbered(this.ValueRetains(value!, own, scope, cases)), ReceiverLift = lift };
        }

        if (entry.Function is { } member)
        {
            // At a Self with evidence, through the reference its conformance states (design-t 13.3; SPEC 8.6.1, 8.2.3).
            var reference = recorded.Row == Binding.HandedRow.Conformance ? binding.ConformanceReference(member.Self!, member.Declaring!) : null;
            return recorded with { Record = this.ContractRetains(member.Target, reference is null ? member : this.Synthesized(member.Target, member.Self!, reference), scope, cases, definition, view.Solved) };
        }

        return recorded with { Record = Numbered(this.ErasedRetention(view, Inputs(signature), signature.Components[1], new(binder, entry.Member, Relates: true, Host(definition)))) };

        CallRetention Numbered(CallRetention record) => receiverless ? record.WithReceiverInput() : record;
    }

    // The Closure Type a Value callee is without its acquisition layer (Binding.CallableCore), with a bound definition; null for any other.
    private static BoundType? Closure(BoundType callee)
        => Binding.CallableCore(callee) is { } closure && ClosureDef.Of(closure) is { EnvironmentType: not null } ? closure : null;

    // The Binder of the Origins that a callee which hands its body an erased callable chooses for it (Binding.ErasedCallee's Host).
    private static Koto Host(BindingSymbol definition) => Binding.OriginBinder((FunctionKoto)definition.Declaration);

    // Which reading a handed callable has (Binding.HandedRow).
    private Binding.HandedRow RowOf(in Binding.HandedCallable entry)
        => entry.Instance is { } value && (Closure(value) is not null || Binding.CallableCore(value) is { Kind: BoundTypeKind.FunctionItem }) ? Binding.HandedRow.Visible
            : binding.HasHandedEvidence(entry) ? Binding.HandedRow.Conformance : Binding.HandedRow.Erased;

    // The callee's own Origins at the call's solved values (Binding.Solve), where its contract hands its body a callable: no other record reads
    // them. `handing` keeps the answer of a formed signature alone.
    private Binding.SolvedOrigins? Solved(BindingSymbol callee, Subst? subst)
    {
        if (subst is null || subst.Origins.Length + subst.Inputs.Length == 0)
        {
            return null;
        }

        if (!this.handing.TryGetValue(callee, out var hands))
        {
            if (!this.SignatureFormed(callee))
            {
                return null;
            }

            for (var scope = binding.ConstraintScope(callee.Declaration); scope is not null && !hands; scope = scope.Parent)
            {
                hands = scope.Constraints is { Facts.Count: > 0 };
            }

            this.Signature(callee, null, -1, out var count);
            for (var i = -1; !hands && i < count; i++)
            {
                hands = !this.HandedCallables(this.Signature(callee, null, i, out _)!, out _).IsEmpty;
            }

            this.handing.Add(callee, hands);
        }

        return hands ? binding.Solve(subst) : null;
    }

    // `view` as the record of a callable that `definition` hands its body reads it: the directly called function's solved Origins (Binding.Solve)
    // stay known, but Unknown where the callable is that function again, whose own Origins each of its calls chooses, or where the
    // callable's Types name own Origins of `definition` that `view` does not hold: where it encloses the calling body, they are also that
    // body's fixed ones.
    private Binding.RetentionView Handing(in Binding.HandedCallable entry, BindingSymbol definition, Binding.RetentionView view)
    {
        var direct = view.Solved?.Callee;
        var again = direct is not null && ReferenceEquals(entry.Binder, Host(direct));
        var names = !ReferenceEquals(direct, definition) && entry.Function is { } member && binding.NamesOwn(member, Host(definition));
        return again || names ? view with { Solved = Binding.SolvedOrigins.Unknown } : view;
    }

    // SPEC 15.6.4 (β′, DECISIONS R4-M154 rule 3, Revision 9): what a call knows of a callee (Binding.ErasedCallee) whose implementation is
    // erased at the call, read as its own instantiated signature (Binding.RetainsErased), else null: a requirement on a Self with an
    // abstract part, whose implementation is any conforming Type's (SPEC 8.15.1; RequirementImplementation's complement); a virtual or
    // overriding function on a declaring Type that varies by instance, whose implementation is any deriving Type's override, bounded by the
    // original's declared contract at that deriving Type's base (SPEC 6.4, 8.13.2: `objref/Base<[N of i32]>` may be a `Base<[2 of i32]>`);
    // or a function whose open key may still select an explicit specialization (Implementation, SPEC 8.13.3: it runs "whether the arguments
    // were known at the call or after generic substitution"), which knows its slots and keeps the original's contract at its key, as an
    // override does (PLAN G2295). The callee's own declaration binds its per-call Origins, an accessor's Binder an accessor's (the `use`
    // Binding.Retains takes). On a concrete Self and a closed key the standard computation reads the contract.
    private Binding.ErasedCallee? ErasedCallee(BindingSymbol callee, Subst? types)
    {
        var declaration = (FunctionKoto)callee.Declaration;
        var binder = Binding.OriginBinder(declaration); // A direct call chooses its own Origins (Host).
        return declaration switch
        {
            { IsRequirement: true } when types?.Self?.HasAbstractPart == true => new(binder, types, Relates: true, binder),
            { IsVirtual: true } or { IsOverride: true } when types?.Declaring?.VariesByInstance == true => new(binder, types, Relates: false, binder),
            _ when types is not null && this.Implementation(callee, types, 1) is not null => new(binder, types, Relates: false, binder),
            _ => null,
        };
    }

    // A callee's declared parameter and result Types, in its own terms: a function's, or a Closure's definition's (each formed: SignatureFormed).
    private BoundType[] Declared(BindingSymbol callee)
    {
        var result = this.Signature(callee, null, -1, out var count)!;
        var declared = new BoundType[count + 1];
        for (var i = 0; i < count; i++)
        {
            declared[i] = this.Signature(callee, null, i, out _)!;
        }

        declared[count] = result;
        return declared;
    }

    // A Value callee's inputs in a retention view (Binding.InView).
    private BoundType[] InputsInView(BoundType[] types, Binding.RetentionView view) => Array.ConvertAll(types, type => binding.InView(type, view));

    // C8: a Value callee's retention (Retains), its Types read under `premises` by InstanceScope's rule: the calling definition's for a
    // call, the handing contract's scope for a callable that it hands (RecordOf).
    private CallRetention ValueRetains(BoundType callee, BoundType signature, BindingScope premises, ReadOnlySpan<PairCase> cases)
    {
        var closure = Closure(callee);
        var core = Binding.CallableCore(callee);
        var owner = closure is null ? (FunctionKoto?)Binding.SignatureOwner(callee) : (FunctionKoto)closure.Symbol!.Declaration!;
        var receiver = closure is null ? default(SemanticsKind?) : this.ClosureReceiverIn(closure);
        var bounded = this.BoundedReceiver(callee);
        Debug.Assert(owner is null || ReferenceEquals(core?.Symbol?.Declaration, owner), "A Value callee's owner key is its owner's symbol: the callee's symbol declares the owner SignatureOwner or Closure reads.");
        var held = this.CasesOf(callee, signature, cases);
        var item = closure is null && core is { Kind: BoundTypeKind.FunctionItem, Symbol: not null } ? this.SubstOfItem(core) : null;
        var erased = item is not null ? this.ErasedCallee(core!.Symbol!, item) : null;
        var instance = item ?? core?.InstanceContext; // The callee's instance (HandedInstances, InstanceScope): an Item's substitution, a Closure's context.
        var key = owner is null ? this.ContractKey(null, signature, null, new(premises, held), bounded: bounded)
            : erased is not null ? this.ContractKey(core!.Symbol, signature, item, new(premises, held))
            : this.ContractKey(null, signature, instance, new(this.InstanceScope(instance, owner, premises), held), core!.Symbol, receiver);
        if (owner is not null && erased is null)
        {
            return this.Record(key, core); // Its records may ask it (ValueRetention).
        }

        if (this.retentions.TryGetValue(key, out var known))
        {
            return known;
        }

        // The erased callable's signature in that scope's view, as a requirement's or a virtual's instance is read (Instance;
        // SPEC 8.2.3): under `E is Node` its `ref/E` is a `ref/Node`, which an i32 never fits (PLAN G2295). Premises change only abstract
        // parts (MirTypes.Premised).
        this.retentionBounds.Clear();
        var view = erased is null ? key.View : this.InstanceView((FunctionKoto)core!.Symbol!.Declaration, this.Declared(core.Symbol), item, key.View);
        var read = this.InputsInView(bounded is null ? Inputs(signature) : [bounded, .. Inputs(signature)], view);
        var output = binding.InView(signature.Components[1], view);
        var retention = this.ErasedRetention(view, read, output, erased ?? new(signature.Binder, null, Relates: true, signature.Binder));
        this.retentions.Add(key, retention);
        return retention;
    }

    // SPEC 15.6.4: a callee's own contract under a Subst, memoized (Record, since the records of what it hands may ask it): every Type the
    // instance hands its contract is read in the case after the call's substitution, never through a cased substitution (InstanceRetention;
    // DECISIONS R4-M246), so its key holds the case-free substitution and the view's cases of the binders it reads (CasesOf), the cases its
    // computation reads. `premises`: those an instance with an abstract part is read under (InstanceScope). `host`: the callee that hands its body the
    // call (RecordOf), which chooses the Origins an erased callee's implementation may relate (ErasedCallee.Host; the key's Host, null where
    // it relates none, so such a call shares the direct call's record); null for a direct call, which chooses its own.
    private CallRetention ContractRetains(BindingSymbol callee, Subst? subst, BindingScope premises, ReadOnlySpan<PairCase> cases, BindingSymbol? host, Binding.SolvedOrigins? solved = null)
    {
        Debug.Assert(subst is null || ReferenceEquals(subst.Target, callee));

        // Steps 1-2: the Types the call instantiates; the callee's own Origins stay its fresh regions, the instance read under InstanceScope.
        // The scope is the computation's instantiated view (Binding.Retains) and part of the key; the callee's own is one per callee, so it
        // splits no key.
        var types = subst is null ? null : this.Intern(subst.Target, subst.Self, subst.Declaring, subst.Types, subst.Lengths, [], []);
        var scope = this.InstanceScope(types, callee.Declaration, premises);
        var held = types is null ? [] : this.CasesOf(types, cases);
        var chooses = host is not null && this.ErasedCallee(callee, types) is { Relates: true } ? host : null;
        return this.Record(this.ContractKey(callee, null, types, new(scope, held, solved: solved), host: chooses), null);
    }

    // SPEC 15.6.4 ("These rules compose through any number of such calls"; PLAN G2301): a record that a record may ask, the memoized contract
    // of a callee under its instance (a Callee key: ContractRetains) or of a Value callee (an Owner key: the Value path, `core`), as the
    // least fixpoint of the records that ask each other (RecordOf): the strongly connected sets over "asks the record of" in Tarjan's order
    // (recordStack, recordAt, recordAsker), each set's members starting from the record that keeps nothing (CallRetention.None) and
    // recomputed in rounds until no record changes (Rounds), then stored final (retentions). A record outside every cycle is computed once
    // and gets no round. A key asked while it is computed answers its current record (Approximation) and marks it asked. A declaration open
    // HandedBound times on the stack (a callee recurring at a growing instance) is the Limit, stored nowhere: a nested Limit is the outer
    // one's.
    private CallRetention Record(in RetentionKey key, BoundType? core)
    {
        if (this.retentions.TryGetValue(key, out var known))
        {
            return known;
        }

        if (this.recordAt.TryGetValue(key, out var at))
        {
            ref var frame = ref CollectionsMarshal.AsSpan(this.recordStack)[at];
            frame.Asked = true;
            this.Lower(at);
            return frame.Approximation;
        }

        var (index, asker, same) = (this.recordStack.Count, this.recordAsker, 0);
        foreach (var other in this.recordStack)
        {
            same += ReferenceEquals(other.Key.Callee ?? other.Key.Owner, key.Callee ?? key.Owner) ? 1 : 0;
        }

        if (same >= HandedBound)
        {
            return CallRetention.Limit;
        }

        this.recordStack.Add(new(key, core, CallRetention.None, index, Asked: false));
        this.recordAt.Add(key, index);
        this.recordAsker = index;
        var record = this.Recompute(index);
        this.recordAsker = asker;
        var (low, asked) = (this.recordStack[index].Low, this.recordStack[index].Asked);
        CollectionsMarshal.AsSpan(this.recordStack)[index].Approximation = record;
        if (low < index)
        {
            this.Lower(low); // A member of a set rooted below: open until its root ends.
            return record;
        }

        if (asked || this.recordStack.Count > index + 1)
        {
            this.Rounds(index);
        }

        for (var i = index; i < this.recordStack.Count; i++)
        {
            this.retentions.Add(this.recordStack[i].Key, this.recordStack[i].Approximation);
            this.recordAt.Remove(this.recordStack[i].Key);
        }

        record = this.recordStack[index].Approximation;
        this.recordStack.RemoveRange(index, this.recordStack.Count - index);
        return record;
    }

    // Record's step for a set rooted at or below frame `at`: the asking frame's Low becomes at most `at`.
    private void Lower(int at)
    {
        if (this.recordAsker >= 0)
        {
            ref var asker = ref CollectionsMarshal.AsSpan(this.recordStack)[this.recordAsker];
            asker.Low = Math.Min(asker.Low, at);
        }
    }

    // Record's rounds over the strongly connected set from frame `index` up: each member recomputed in stack order, reading the others'
    // current records, until a round changes none (CallRetention.Same). Records only grow, and a record is finite, so the rounds end.
    private void Rounds(int index)
    {
        var asker = this.recordAsker;
        for (var changed = true; changed;)
        {
            changed = false;
            for (var i = index; i < this.recordStack.Count; i++)
            {
                this.recordAsker = i;
                var record = this.Recompute(i);
                ref var member = ref CollectionsMarshal.AsSpan(this.recordStack)[i];
                changed |= !record.Same(member.Approximation);
                member.Approximation = record;
            }
        }

        this.recordAsker = asker;
    }

    // A record's computation by its key's closed form (Record), the one dispatch: a Callee key's is the callee's contract under its instance
    // (InstanceRetention), an Owner key's the Value callee's (ValueRetention).
    private CallRetention Recompute(int index)
    {
        var frame = this.recordStack[index];
        return frame.Key.Callee is { } callee
            ? this.InstanceRetention(callee, frame.Key.Types, frame.Key.View, frame.Key.Host) ?? CallRetention.Limit
            : this.ValueRetention(frame.Core!, frame.Key);
    }

    // C8: the contract of a Closure or an Item whose function is not erased (Retains' Value path), from its key and its core alone (Record's
    // computation): its owner, the core's declaration; its call receiver input over a Closure (the key's Receiver); its declared signature,
    // its function's or its definition's (Declared), under its instance (the key's Types: an Item's substitution, a Closure's context),
    // read under the key's scope (InstanceScope), a held one's too (HeldType: the instance that holds the callee is its context's); the
    // records of what it hands asked first (Records).
    private CallRetention ValueRetention(BoundType core, in RetentionKey key)
    {
        var owner = (FunctionKoto)core.Symbol!.Declaration!;
        var signature = key.Signature!;
        var (declared, held) = (this.Declared(core.Symbol!), key.View.Cases);
        var kept = Binding.KeptCases(owner, key.Types, held);
        if (!this.SignatureFormed(core.Symbol!) || !binding.HandedSignatures(owner, declared, this.retentionBounds, this.retentionSubjects, kept))
        {
            return CallRetention.Limit;
        }

        var view = this.InstanceView(owner, [.. declared, .. this.DefinitionEnvironment(owner)], key.Types, key.View);
        var inputs = this.InputsInView(key.Receiver is { } kind ? [binding.ClosureReceiver(owner, kind, core), .. Inputs(signature)] : Inputs(signature), view);
        var result = binding.InView(signature.Components[1], view);
        if (!this.HandedInstances(key.Types, view))
        {
            return CallRetention.Limit;
        }

        this.InstanceParts(inputs, result, null, held);
        return binding.Retains(owner, inputs, result, null, key.Types, HeldType(core), this.Records(core.Symbol!, view), kept, view);
    }

    // SPEC 15.6.4, O-840 (A) (PLAN G2301): the list of what the contract of `definition` hands its body (retentionBounds, complete:
    // HandedSignatures, HandedInstances, InstanceParts), each entry with its record (RecordOf) in list order, read in the contract's `view`. A
    // record's own computation reuses the list and its subjects, so both are copied first and the subjects restored (HandedSubjects, which
    // Binding.Retains takes). No computation is open: each record's opens and ends inside it. An empty list allocates nothing.
    private Binding.HandedCallable[] Records(BindingSymbol definition, Binding.RetentionView view)
    {
        if (this.retentionBounds.Count == 0)
        {
            return [];
        }

        var list = this.retentionBounds.ToArray();
        var subjects = this.retentionSubjects.ToArray();
        for (var i = 0; i < list.Length; i++)
        {
            list[i] = this.RecordOf(list[i], definition, view);
        }

        this.retentionSubjects.Clear();
        this.retentionSubjects.AddRange(subjects);
        return list;
    }

    // The retention of a callee's contract and the callables its premises hand its body (Binding.HandedSignatures, erased callables it may
    // call) as the Types instantiate them, or of an erased callee's own signature and clauses (ErasedCallee), in `key`, the key's view;
    // null where one of them is past Binding's storage limits or does not substitute (CallRetention.Limit; Instance). A `drop` declares no parameter (Signature
    // numbers none): its input 0 is its destruction receiver over the layer the Types instantiate. Each instantiated Type it hands the
    // contract (the result, every input, a bound's signature) is formed in its one view (Binding.InView: in the owner case a pair layer's
    // input is its target by value, SPEC 8.14), with the forms that the callee's own identities give (InstanceView); Binding.Retains keeps the case-free `types` (its target, Origins and declaring Type's clauses).
    // `host`: the key's Host (ContractRetains).
    private CallRetention? InstanceRetention(BindingSymbol callee, Subst? types, Binding.RetentionView key, BindingSymbol? host)
    {
        if (this.Instances(callee, types, out var instances) is not { } instance)
        {
            return null; // First: the walks of the declaration below are bounded by their depth alone, so at a declared Type that grows in n ways they are n^depth.
        }

        var (declaration, declared, bounds, held) = ((FunctionKoto)callee.Declaration, this.Declared(callee), this.retentionBounds, key.Cases);
        var erased = this.ErasedCallee(callee, types);
        bounds.Clear();
        if (erased is null && !binding.HandedSignatures(declaration, declared, bounds, this.retentionSubjects, []))
        {
            return null;
        }

        var view = this.InstanceView(declaration, declaration.IsDestructor ? [AdtDef.ReceiverType(binding, declaration)!] : declared, types, key);
        var (inputs, result) = (this.InputsInView(instances, view), binding.InView(instance, view));
        if (erased is { } called)
        {
            return this.ErasedRetention(view, inputs, result, host is null ? called : called with { Host = Host(host) });
        }

        if (!this.HandedInstances(types, view))
        {
            return null;
        }

        this.InstanceParts(inputs, result, types?.Declaring, held);
        return binding.Retains(declaration, inputs, result, types, types, null, this.Records(callee, view), [], view);
    }

    // The instantiated reading of a callee's contract: `view` (its premises, InstanceScope's, and the key's cases) with the callee's own
    // identities under its instance (Binding.CalleeFormsOf), over the Types that the contract states in the callee's terms: `declared` and what each
    // callable that it hands names (Binding.NamedTypes): those of retentionBounds, as HandedSignatures left them, before HandedInstances, and those that the
    // callee's own clauses state (Stated), which are all that is read of one whose body its call does not see (Contract).
    private Binding.RetentionView InstanceView(FunctionKoto callee, ReadOnlySpan<BoundType> declared, Subst? instance, Binding.RetentionView view)
    {
        var (scope, forms) = (binding.ConstraintScope(callee), (Binding.CalleeForms?)null);
        if (instance is not null && Binding.HasTypeIdentity(scope))
        {
            var handed = this.retentionBounds.Union(this.Stated(callee, scope) ?? []); // Null: past a limit, which its reader meets by itself.
            forms = binding.CalleeFormsOf(scope, [.. declared, .. handed.SelectMany(x => binding.NamedTypes(x with { Member = this.Open(x.Member) }))], instance, view.Premises!);
        }

        return new(view.Premises, view.Cases, view.Whose, forms, view.Solved);
    }

    // The captures that a Closure's definition states beside its declared signature (Declared), in its enclosing declaration's terms; none for a
    // function, or where it did not bind.
    private BoundType[] DefinitionEnvironment(FunctionKoto owner)
        => ClosureDef.Of(owner) is { EnvironmentType: { } type } && this.ClosureEnvironment(type) is { } environment ? [environment] : [];

    // SPEC 8.2.3, 8.15.1 (PLAN G986, G2278, G2606): a premise of a scope is asked only of a Type written in that scope's terms, an image's
    // the scope that wrote the arguments (Binding.DeclaredImage states the rule and makes the image). A container's `T` is one Type in all
    // its members, so no Type says whose terms it is in; the use that forms the instance does, and for a contract this is
    // its one answer: the premise scope a callee's instance is read under, one rule for its four sources (a call's Subst, an Item's
    // SubstOfItem, a Closure's context, and the instance that holds a held callee, HeldType, which that context or substitution holds as
    // its Declaring): `premises`, the calling definition's (EffectPremises), where the instance brings an abstract part (a requirement on an
    // abstract Self: `I.Item`, not `I.LentItem{step}`, under `I is Iterator`; a Closure held in `H<U>`, whose `U.(Acc).Arg` only the
    // calling definition's premises identify), else the callee's own (`declaration`'s constraint scope), whose declaration names every
    // abstract Type left (its declared signature with no Subst, `T is U`: slot's T and y's U; its enclosing function's). TyCtxt.Premised's
    // rule: identical Types are one Type there, so one carrier. ContractRetains and the Value path read it, each into its key's View, the
    // only scope that a record's computation asks of its Types. A handed call's abstract parts are the handing instance's, so its
    // `premises` are that instance's own scope (RecordOf; PLAN G2447: a record is read in the view of the computation that composes it),
    // never the handing callee's, which states nothing of them.
    private BindingScope InstanceScope(Subst? instance, Koto declaration, BindingScope premises)
        => instance is not null && HasAbstractPart(instance) ? premises : binding.ConstraintScope(declaration);

    // SPEC 15.6.4 (PLAN G2301): the Function parts the Types of the instance hand the contract computed over them (HandedFunctions), added
    // to the list (retentionBounds) after its entries where no entry's Signature is the part, each once, Declared null: the parts of each
    // input (a Closure's call receiver first), of the result, of the declaring Type and of each entry's Signature. The body cannot call a
    // part only the instance shows (`T := (A) -> B`) by its declaration, a Closure's environment is listed here alone (PLAN G2311), and an
    // erased signature's are its only entries (ErasedRetention). Each part HandedCallables left unentered past
    // HandedBound is a subject (retentionSubjects) in the instance's cases `cases`: every callable the list may lack there is a Function,
    // its own or one a held Closure there holds, which Binding.MayCarry counts as carrying. The list is complete before the computation opens (Binding.HandedPremises reads it).
    private void InstanceParts(ReadOnlySpan<BoundType> inputs, BoundType result, BoundType? declaring, PairCase[] cases)
    {
        var entries = this.retentionBounds.Count;
        foreach (var input in inputs)
        {
            this.InstancePart(input, cases);
        }

        this.InstancePart(result, cases);
        if (declaring is not null)
        {
            this.InstancePart(declaring, cases);
        }

        for (var i = 0; i < entries; i++)
        {
            Given(this.retentionBounds[i].Signature).ForEach(part => this.InstancePart(part, cases));
        }
    }

    // The Function parts of one instantiated Type (HandedFunctions) into the list, each once among the Signatures (InstanceParts).
    private void InstancePart(BoundType type, PairCase[] cases)
    {
        var handed = this.retentionBounds;
        foreach (var function in this.HandedFunctions(type, this.retentionSubjects, cases))
        {
            var listed = false;
            for (var k = 0; !listed && k < handed.Count; k++)
            {
                listed = ReferenceEquals(handed[k].Signature, function);
            }

            if (!listed)
            {
                handed.Add(new(null, function, function.Binder, function, null, null));
            }
        }
    }

    // An erased signature's retention (Binding.RetainsErased), over its list: the Function parts its Types hand it (InstanceParts), begun
    // empty with its subjects, as HandedSignatures begins a declared callee's. `view`: the reading its Types are formed in, under the premises
    // of InstanceScope's rule.
    private CallRetention ErasedRetention(Binding.RetentionView view, ReadOnlySpan<BoundType> inputs, BoundType result, in Binding.ErasedCallee callee)
    {
        this.retentionBounds.Clear();
        this.retentionSubjects.Clear();
        this.InstanceParts(inputs, result, null, view.Cases);
        return binding.RetainsErased(inputs, result, callee, CollectionsMarshal.AsSpan(this.retentionBounds), view);
    }

    // SPEC 15.6.4 (PLAN G2301): each callable that Binding.HandedSignatures listed (retentionBounds), in the callee's terms, under the
    // callee's instance, one rule for its three callees: a call's Subst, an Item's substitution (SubstOfItem) and a Closure's context
    // (BoundType.InstanceContext; a held callee's holds the holding instance, HeldType); null for none. Its Signature and Instance are read
    // as the instance's inputs are (Instance in `view`), its Member on the Self and declaring
    // Type (a Contract reference) and its own arguments that instance gives, case-free, by the substitution alone (Compose): they key the call (Intern) and hold no
    // storage the record reads, so a Self past Binding's storage bound is no Limit (design-t section 2), and the requirement's record reads
    // its signature under that Self as its direct call does; false where one does not substitute (CallRetention.Limit). Every entry is in
    // the callee's terms here: the instance's own parts come after it (InstanceParts).
    private bool HandedInstances(Subst? instance, Binding.RetentionView view)
    {
        var handed = this.retentionBounds;
        for (var i = 0; i < handed.Count; i++)
        {
            if (handed[i].Member is { Types.IsEmpty: false } || this.HandedInstance(handed[i], instance, view) is not { } entry)
            {
                return false;
            }

            handed[i] = entry;
        }

        return true;
    }

    // HandedInstances' step for one of them.
    private Binding.HandedCallable? HandedInstance(in Binding.HandedCallable entry, Subst? instance, Binding.RetentionView view)
    {
        var signature = this.Instance(entry.Signature, instance, view);
        var value = entry.Instance is null ? null : this.Instance(entry.Instance, instance, view);
        var member = entry.Member is null || instance is null ? entry.Member : this.Compose(entry.Member, instance).Subst;
        return signature is null || (value is null && entry.Instance is not null) || (member is null && entry.Member is not null) ? null
            : entry with { Signature = signature, Instance = value, Member = member };
    }

    // A callee's result and inputs (`inputs`) as the Types instantiate them, which its reader forms in its view (InView, InputsInView); a
    // `drop`'s input 0, its destruction receiver over the layer the Types instantiate; null where its signature did not form (SignatureFormed)
    // or one does not substitute or is past Binding's storage limits (Instance): nothing more is read of such an instance.
    private BoundType? Instances(BindingSymbol callee, Subst? types, out BoundType[] inputs)
    {
        inputs = [];
        if (!this.SignatureFormed(callee) || this.Instance(callee, types, -1, out var count) is not { } result)
        {
            return null;
        }

        var declaration = (FunctionKoto)callee.Declaration;
        if (declaration.IsDestructor)
        {
            if (this.Instance(AdtDef.ReceiverType(binding, declaration)!, types, null) is not { } layer)
            {
                return null;
            }

            inputs = [this.DestructionReceiver(layer)];
            return result;
        }

        var read = new BoundType[count];
        for (var i = 0; i < count; i++)
        {
            if (this.Instance(callee, types, i, out _) is not { } input)
            {
                return null;
            }

            read[i] = input;
        }

        inputs = read;
        return result;
    }

    // SPEC 16.3.1, 15.6.4 (DECISIONS BU-47): the destruction receiver of a destroyed part, input 0 of its destruction's retention: `uniq/P`
    // without an Origin, which no caller names, so the input has no Value atom and its retention no Value row.
    private BoundType DestructionReceiver(BoundType part) => this.Reference(SemanticsKind.Uniq, part);

    // SPEC 8.10, 15.8.2, 15.6.4 (PLAN G2296): the call receiver of a Callable-bounded value's erased contract: `R/F`, R the layer the call
    // acquires the value in, or F itself consumed; null for any other callee. It states no Origin, as a destruction receiver
    // (DestructionReceiver), so it is an Origin-free source (rule R, Binding.Source) that CanHold matches at every position: where a position can
    // hold it, its record keeps it by Value (`uniq/F` beside an abstract argument: `0 Value`, its own storage `own {}`, what it reaches written),
    // and beside an abstract argument a `ref/F` receiver's abstract referent is a store; F's own parts may be written and read.
    private BoundType? BoundedReceiver(BoundType callee)
        => Binding.CallableCore(callee) is not { IsAbstractType: true } core ? null : callee.Kind == BoundTypeKind.Semantics ? this.Reference(callee.Semantics, core) : core;

    // A parameter's Type, or at -1 the result's, as the Types instantiate it (null: CallRetention.Limit). A declared contract without
    // the Type is a broken contract (its readers ask SignatureFormed first): MIR's validator reads the same Signature.
    private BoundType? Instance(BindingSymbol callee, Subst? types, int slot, out int count)
    {
        var declared = this.Signature(callee, null, slot, out count) ?? throw new InvalidOperationException($"{callee.Name}'s signature has no Type at {slot}.");
        return this.Instance(declared, types, null);
    }

    // A declared Type as the Types instantiate it, formed in `view` when given (Binding.InView); null where its storage is a
    // Limit or the substitution does not complete. Rejected storage is read as instantiated: its parts that do not substitute hold nothing
    // (ReadableInstance, DECISIONS BU-36, R4-M139).
    private BoundType? Instance(BoundType declared, Subst? types, Binding.RetentionView? view)
    {
        var type = types is null ? declared : this.ReadableInstance(declared, types);
        return type is null || view is not { } read ? type : binding.InView(type, read);
    }

    // A handed requirement's declared Type at its Subst, in the terms of the callee it is handed to (Binding.CallerType), with Instance's
    // storage rule (Binding.Readable): null where it does not substitute or its storage is a Limit.
    private BoundType? HandedType(BoundType declared, Subst call, BindingScope scope)
        => binding.CallerType(declared, call, scope) is { } type && binding.Readable(type, binding.PrepareTypeStorage(type)) ? type : null;

    // A function requirement's signature under a Subst into `signatures`; whether it substitutes.
    private bool FunctionSignature(BindingSymbol function, Subst subst, BindingScope scope, List<Binding.HandedCallable> signatures)
    {
        if (!this.SignatureFormed(function))
        {
            return false;
        }

        var result = this.HandedType(this.Instance(function, null, -1, out var count)!, subst, scope);
        var inputs = new BoundType[count];
        for (var i = 0; i < count; i++)
        {
            if (this.HandedType(this.Instance(function, null, i, out _)!, subst, scope) is not { } input)
            {
                return false;
            }

            inputs[i] = input;
        }

        return result is not null && this.AddSignature(inputs, result, function.Declaration, subst, signatures);
    }

    // A present Property accessor's signature, `(receiver, input) -> result` with each it declares, under a Subst into `signatures`;
    // whether it substitutes.
    private bool AccessorSignature(BoundAccessor accessor, Subst subst, BindingScope scope, List<Binding.HandedCallable> signatures)
    {
        if (!accessor.IsPresent)
        {
            return true;
        }

        var inputs = new List<BoundType>(2);
        foreach (var declared in (ReadOnlySpan<BoundType?>)[accessor.Receiver, accessor.Input])
        {
            if (declared is not null && this.HandedType(declared, subst, scope) is var input)
            {
                if (input is null)
                {
                    return false;
                }

                inputs.Add(input);
            }
        }

        var result = accessor.Result is null ? BoundType.Unit : this.HandedType(accessor.Result, subst, scope);
        return result is not null && this.AddSignature(CollectionsMarshal.AsSpan(inputs), result, accessor.Binder, subst, signatures);
    }

    // The erased signature of the Function Type `(inputs) -> result` with the Binder of its per-call Origins, of the requirement call
    // `requirement`, into `signatures`, once, in the callee's terms (its Declared and Signature alike).
    private bool AddSignature(ReadOnlySpan<BoundType> inputs, BoundType result, Koto binder, Subst requirement, List<Binding.HandedCallable> signatures)
    {
        var type = this.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [inputs.IsEmpty ? BoundType.Unit : this.Tuple(inputs), result]);
        var signature = new Binding.HandedCallable(type, type, binder, null, requirement, null);
        if (!signatures.Contains(signature))
        {
            signatures.Add(signature);
        }

        return true;
    }

    // HandedCallables' walk, to the depth bound past which a growing recursive Type's parts are a Limit Held reports: each part entered at
    // the shallowest depth it is met at (Binding.Enters, PLAN G571), so a callable within the bound is found whatever route meets its holder
    // first; each callable found once. Its steps at a part are HandedStep's.
    private void Handed(BoundType? type, int depth)
    {
        if (type is null || (depth > HandedBound && !this.HandedPast(type)))
        {
            return; // Past the bound, a part where nothing Handed asks at occurs (HandedPast) gets no state.
        }

        ref var shallowest = ref CollectionsMarshal.GetValueRefOrAddDefault(this.handedSeen, type, out var met);
        if (!Binding.Enters(ref shallowest, ref met, depth, HandedBound))
        {
            return;
        }

        this.HandedWork++;
        if (this.HandedStep(type, out var target, out var parts, out var stored, out var parent) && !met)
        {
            this.handedFound.Add(type);
        }

        if (!met && !stored.IsEmpty && this.States(type.Symbol!))
        {
            this.handedBounded.Add(type);
        }

        this.Handed(target, depth + 1);
        for (var i = 0; parts is not null && i < parts.Components.Count; i++)
        {
            this.Handed(parts.Components[i], depth + 1);
        }

        for (var i = 0; i < stored.Length; i++)
        {
            this.Handed(stored[i], depth + 1);
        }

        this.Handed(parent, depth + 1);
    }

    // The Function parts of a Type that stand in the signature of no other, each once: Handed's steps, but into no Function. It ends where the Type has no part past HandedBound (HandedCallables).
    internal List<BoundType> OuterFunctions(BoundType type)
    {
        var (found, met) = (new List<BoundType>(), new HashSet<BoundType>(ReferenceEqualityComparer.Instance));
        Walk(this.HandedCallables(type, out _).IsEmpty ? null : type);
        return found;

        void Walk(BoundType? part)
        {
            if (part is null || !met.Add(part))
            {
                return;
            }

            if (part.Kind == BoundTypeKind.Function)
            {
                found.Add(part);
                return;
            }

            this.HandedStep(part, out var target, out var parts, out var stored, out var parent);
            Walk(target);
            Walk(parent);
            for (var i = 0; i < parts?.Components.Count; i++)
            {
                Walk(parts.Components[i]);
            }

            for (var i = 0; i < stored.Length; i++)
            {
                Walk(stored[i]);
            }
        }
    }

    // Whether a declared Type's Constraints, or those of what it is nested in, state a callable of its arguments (AddStated).
    private bool States(BindingSymbol symbol)
    {
        for (var scope = binding.ConstraintScope(symbol.Declaration); scope is not null; scope = scope.Parent)
        {
            if (scope.Constraints?.Facts.Any(static x => x.Kind is ConstraintKind.Callable or ConstraintKind.Contract) == true)
            {
                return true;
            }
        }

        return false;
    }

    // Handed's past test (G408B-4 C-B1, C-S1): whether a form HandedStep names occurs at a part or among its components, where Handed
    // would ask: a callable it lists, a pair layer or a part with stored parts or a parent (a plain type parameter has none, C-B2).
    // Memoized per Type for the HandedCallables query (handedPast); a Type's components end with it (IMPL A.4's height).
    private bool HandedPast(BoundType? type)
    {
        if (type is null)
        {
            return false;
        }

        if (this.handedPast.TryGetValue(type, out var known))
        {
            return known;
        }

        var asks = this.HandedStep(type, out var target, out _, out var stored, out var parent) || target is not null || !stored.IsEmpty || parent is not null;
        for (var i = 0; !asks && i < type.Components.Count; i++)
        {
            asks = this.HandedPast(type.Components[i]);
        }

        this.handedPast[type] = asks;
        return asks;
    }

    // Handed's step predicate (G408B-4 C-B1), the one place naming the forms of a part at which Handed's body asks: whether the part is a
    // callable it lists (a Function, or a Closure with a bound environment, G408B-11), and the parts below it: a pair layer's target alone
    // (`target`), none below such a Closure, else the components of the part (`parts`), its stored parts and its parent (StoredParts,
    // TyCtxt.Raw.cs).
    private bool HandedStep(BoundType type, out BoundType? target, out BoundType? parts, out ReadOnlySpan<BoundType?> stored, out BoundType? parent)
    {
        if (Binding.TryPairLayer(type, out _, out target))
        {
            (parts, parent) = (null, null);
            stored = default;
            return false;
        }

        target = null;
        var held = ClosureDef.Of(type)?.EnvironmentType is not null;
        parts = held ? null : type;
        stored = this.StoredParts(type, out parent);
        return held || type.Kind == BoundTypeKind.Function;
    }

    // A contract's memo key (RetentionKey) at the retention state (Binding.RetentionState): the one construction of every key form
    // (a callee under a Subst, a Value callee's signature, an erased destruction's receiver).
    private RetentionKey ContractKey(BindingSymbol? callee, BoundType? signature, Subst? types, Binding.RetentionView view, BindingSymbol? owner = null, SemanticsKind? receiver = null, BoundType? bounded = null, BindingSymbol? host = null)
        => new(callee, signature, types, view, owner, binding.RetentionState, receiver, bounded, host);

    // The retention memo's key (R7-N5 B8b; DECISIONS BU-220), each field compared by reference and null where its form has none: Retains
    // over a callee symbol (Callee) keys its case-free interned Subst (Types) and its view (View: the scope it reads the instance under,
    // the definition's premises where that has an abstract part, else the callee's own constraint scope, with the view's cases of the
    // binders the Subst reads, CasesOf); over a Value callee's declared signature (Signature), an item, or a Closure whose definition
    // did not bind, keys its owner and context (Types), a bound Closure also the call receiver its Type admits (Receiver,
    // Z4-M; by value), and an erased callable the scope its Types are read under (View), each with the view's cases of the binders
    // the callee and its signature read (CasesOf); an erased destruction keys its receiver (Signature) and that view, as an erased call does. The owner is the callee's own symbol (Owner), whose declaration is the owner
    // (Binding.SignatureOwner): the memo outlives a pass and holds library callees, so it keys a declaration by its symbol (MirDefKey's
    // identity), never by its node. A callee symbol and a Type, a premise scope and an owner, each have their own field, and a symbol names
    // one declaration, so two calls share a key exactly when they share the callee or signature, the instantiation, the scope or owner, the
    // receiver and the state: the hits and misses a key by the owner's node would give. An erased callable also keys its call receiver input
    // (Bounded, BoundedReceiver; PLAN G2296): a Function value and Callable-bounded values of one signature differ in it. A callee that a
    // body is handed keys the handing callee by its symbol (Host, ContractRetains) where that decides its record.
    // A record being computed (Record's stack): its key, the core an Owner key's computation reads (ValueRetention), its
    // current record, the lowest frame its computation reached, and whether one asked it open.
    private record struct RecordFrame(RetentionKey Key, BoundType? Core, CallRetention Approximation, int Low, bool Asked);

    private readonly record struct RetentionKey(BindingSymbol? Callee, BoundType? Signature, Subst? Types, Binding.RetentionView View, BindingSymbol? Owner, int State, SemanticsKind? Receiver, BoundType? Bounded, BindingSymbol? Host);
}
