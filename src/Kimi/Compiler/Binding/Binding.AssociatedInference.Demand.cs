// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The associated-inference owner's demand side (R7-C4, PLAN G172; design Revision 2 §3.1-§3.4; the owner's O-484 (1 a, 2 x)): how the pass
// determines the inferred bindings and publishes them.
// - Inputs: discovery's components in emission order (Binding.AssociatedInference.Discovery), each inferring definition's paths.
// - Outputs: each hole's binding (AssociatedBinding.Inferred, InferenceConflict, Problem, EvidenceSources), published when its component's
//   request ends; then the paths' AssociatedStorage (StoredBinding) and InferenceStorage, each path's resolved and stored in a site
//   frame at its conformance where none is open (OpenQuerySite; PLAN G651 a2, F2), then the fact that they are stored
//   (inferredBindingsStored, O-639 (e) A4-2), and the inherited paths' inference.
// - The rule (SPEC 8.5.5, 8.3.3 Finality): Value(v | P) is pending when v is held; else a source position supplies its Type when the
//   collection with v held and the collection with v's definition's bindings held give it the same complete Type (HeldValue). A
//   collection under a hold is a run (a batch's run object, InferenceRun): identification, extraction and the usable positions, every
//   read of another binding of the component answered under the run's hold (ResolveAssociated), every answer Provisional; the
//   implementation's written result and each usable source formed in the head the run's binding reads (RunHead: HeadScope(path,
//   key), O-639 (e) AD) and compared there (SameEvidence); identification and the requirement's Type stay in the conformance scope.
// - Work (PLAN Q-1724; SPEC 8.3.3 Limits, IMPL A.4): no state is evaluated inside the evaluation of another, so no program is too deep for
//   the host stack. The request keeps the states with no answer on one list (inferenceStates), and AnswerStates evaluates its top. An
//   evaluation that reads such a state puts it on the list (AwaitState), reads it as pending and is given up (GivenUp): what it computes
//   from there on is kept nowhere beyond it. A run gives up only the source it is at and goes on with the next one (NextSource), so one evaluation
//   names what each of its sources waits for. The states named are answered first, in the order read, then the evaluation is made again:
//   once more at most for each state that it reads. On the list a state waits (HeldState.Waiting) until its own evaluation begins, and is
//   open from then on (HeldState.Open), below the states that it named. So each open state waits for the one at the top: a waiting state
//   that the top reads moves above it, since two sources may read one state, and an open one would read itself.
// - Held facts (O-639 (e) A1c, A1e; DECISIONS R7-M271): a component's held entries (agreements, eligibilities) are its hold space after
//   its bindings; a held fact's state (entry, P n Reach(entry)) is its judge's answer with the entry held (HeldFact), Provisional in its
//   request, with a Proven eligibility's witness set, which the state keeps until the request ends; an entry is published by a request
//   holding no binding, at the empty hold (Final).
// - Invariants: a component's request of its bindings, then, when it holds entries too, a request of its entries alone; none nested in
//   another; a request's tables (values, held facts, runs, holds) are request-local and dropped at its end (capacity kept); a state's runs
//   go back to their batch's pool when its evaluation ends, and a pool keeps at most InferenceRunsKept runs across requests (C4 ruling 15);
//   a binding is written once, at its request's end; problems are recorded by the definition's run (the hold of its bindings, made at
//   publication), never by a held run.
// - Prohibitions: no held answer outside its request; no read of a later component's binding (the validator); no identification made
//   inside a request is kept (a held answer is Provisional; the pass's, made before the request, is read: IdentifyRequirement).
public sealed partial class Binding
{
    // OQ2's items limit (BU-29; the owner's O-484 (2 x); SPEC 8.3.3 Limits): a component's request holds at most this many held states.
    internal const int InferenceStateLimit = 65536;

    // C4 ruling 15 (d): a batch's pool keeps at most this many runs once its request ends, the most a request rents of one definition at
    // once (publication: the definition's run and one binding's two), so a warm rebind of a definition allocates no run.
    internal const int InferenceRunsKept = 3;

    private readonly Dictionary<AssociatedBinding, int> inferenceBindingIndex = new(ReferenceEqualityComparer.Instance);

    private readonly List<InferenceEntry> inferenceBindings = new();

    // The pass's inferred bindings whose evidence no phase could judge when they were published (Undecided, MissingReads), in that order:
    // SettleUndecidedValues' list. None is added once the pass's bindings are stored; ResetAssociatedInference clears it.
    private readonly List<AssociatedBinding> undecidedValues = new();

    // The request's holds (HoldAdd): each its parent and its newest member's order number; interned by both, so a set is one id.
    private readonly List<(int Parent, int Top)> inferenceHolds = new();

    private readonly Dictionary<(int Parent, int Top), int> inferenceHoldIds = new();

    // Per entry its order number (when first held, else -1), and per order number its entry; HoldAdd's and HoldMeet's work list.
    private readonly List<int> inferenceHoldOrder = new();

    private readonly List<int> inferenceHoldEntry = new();

    private readonly List<(int Top, int Hold)> inferenceHoldWork = new();

    private readonly Dictionary<(AssociatedBinding Binding, int Hold), HeldAnswer> inferenceValues = new();

    // The open request's reads of values with no Type, each run's a list through InferenceRead.Next (its head the run's ValueReads);
    // and the states one record's way has asked (ReadsBack).
    private readonly List<InferenceRead> inferenceReads = new();

    private readonly HashSet<(AssociatedBinding Binding, int Hold)> problemStates = new();

    // The holds at which the open request proved an entry's fact or a declared path's verdict, newest first (ProvenAtLarger).
    private readonly List<(int Hold, int Next)> provenHolds = new();
    private readonly Dictionary<HeldFactKey, int> provenNewest = new();

    // The verdicts of the conformances checked in the open request, per hold (VerdictInRequest).
    private readonly Dictionary<(BoundConformancePath Path, int Hold), HeldFactAnswer> requestVerdicts = new();

    // The proofs of `Type is Contract` by declared conformances made since the outermost of what keeps them began (KeepsProofs, ProofInRequest), whose end empties it (EndProofs), as a request's does.
    private readonly Dictionary<(BoundType Type, BindingSymbol Contract, BindingScope Scope, ProofState State), RequestProof> requestProofs = new();

    // The values that one walk over MissingReads has met, in its order (UndecidedRead; problemStates tells one met before).
    private readonly List<AssociatedBinding> missingWay = new();

    // The values that a withheld Type holds, a kept scratch (AwaitsValue).
    private readonly List<AssociatedBinding> heldValues = new();

    // The open request's held entries in hold-space order, after its bindings (HeldEntry.RequestIndex), and their states (HeldFact; O-639
    // (e) A1c): request-local, as the binding states.
    private readonly List<HeldEntry> inferenceHeld = new();

    private readonly Dictionary<(int Entry, int Hold), HeldFactAnswer> heldFacts = new();

    // The open request's states with no answer yet, the next one to evaluate last (the header's Work): a value's binding or, with none, a
    // held fact, its index in the hold space and its hold. One read again stands there twice.
    private readonly List<(AssociatedBinding? Binding, int Index, int Hold)> inferenceStates = new();

    // The held states that the requests of this compilation asked for, each evaluated but those that the limit left (design §6, D2-C3: the cost
    // per state is the time over this count).
    internal int InferenceStates { get; private set; }

    // The evaluations of those states, one given up and made again included (AnswerStates; the plan G172, 4.5).
    internal int InferenceEvaluations { get; private set; }

    // The request's hold space: its bindings' entries, then its held entries.
    private int InferenceEntryCount => this.inferenceBindings.Count + this.inferenceHeld.Count;

    // Whether a component's request is open: an inference's view, where a path may rest (SelectedBindings' gate, O-639 (e) A1c).
    private bool InferenceRequestOpen => this.inferenceRequest >= 0;

    // Whether the open request holds as many states as it may (OQ2's items).
    private bool StatesFull => this.inferenceValues.Count + this.heldFacts.Count == InferenceStateLimit;

    // Whether the open request reached InferenceStateLimit (AwaitState): no state is evaluated after it, and the component is decided at
    // the limit (DecideAtLimit).
    private bool inferenceLimited;

    // Whether the open evaluation, or the source that its run is at (NextSource), read a state with no answer (AwaitState).
    private bool inferenceWaits;

    // The component whose request is open, or -1.
    private int inferenceRequest = -1;

    private int inferenceEmptyHold;

    // Whether SettleUndecidedValues has begun: no check decides one of its values before it (SettleUndecided). ResetAssociatedInference clears it.
    private bool undecidedSettled;

    // The innermost open evaluation (O-639 (e) A1c): the hold its reads answer under, its node (the run's definition, or the held fact),
    // its entry in the hold space (-1: a definition's run) and its run, null for a held fact's; none outside every evaluation. InferenceRun,
    // JudgeHeldFact and SameEvidence set and restore it.
    private (int Hold, InferenceNode? Node, int Owner, AssociatedInference? Run) inferenceOpen;

    // Whether what the open evaluation computes is no answer, for a state that it read has none: past the limit, or not yet (the header's
    // Work). Everything that keeps something of an evaluation beyond it asks this one question first.
    private bool GivenUp => this.inferenceLimited || this.inferenceWaits;

    // A declaration's full name, the order of a limit's one record (SPEC 8.3.3 Finality): the enclosing declarations' names from the
    // outermost, joined by `.` (below every identifier character, so the ordinal order is the names' order part by part, a shorter path
    // first): `GA.R0` before `GB.R0` (C4 ruling 17 C1), whichever is declared first; the module's name breaks a tie.
    private static string FullName(Koto declaration)
    {
        var name = ((DeclarationContainerKoto)declaration).Name;
        for (var outer = declaration.Parent; outer is not null; outer = outer.Parent)
        {
            if (outer is DeclarationContainerKoto { Parent: not null, Name.Length: > 0 } enclosing)
            {
                name = enclosing.Name + "." + name;
            }
        }

        return name;
    }

    private static bool PrecedesByFullName(Koto declaration, Koto other)
        => StringComparer.Ordinal.Compare(FullName(declaration), FullName(other)) is var order
            && (order < 0 || (order == 0 && StringComparer.Ordinal.Compare(declaration.CodeContext.Kotonoha.Name, other.CodeContext.Kotonoha.Name) < 0));

    private void PrepareAssociatedInference()
    {
        foreach (var path in this.impls.InPass.Paths)
        {
            foreach (var identity in path.Contract.Contract!.AssociatedStorage)
            {
                if (this.InferenceHole(path, identity))
                {
                    InferenceBatches.Batch(path.Type).Active = true;
                    break;
                }
            }
        }

        foreach (var path in this.impls.InPass.Paths)
        {
            if (this.associatedInference.TryGetValue(path.Type, out var batch) && batch.Active)
            {
                batch.Paths.Add(path);
            }
        }

        for (var batches = this.associatedInference.Values.In(this.pass); batches.MoveNext();)
        {
            if (batches.Current is { Active: false } inactive)
            {
                InferenceBatches.Remove(inactive);
            }
        }

        this.DiscoverInferenceComponents();
        this.associatedInferenceReady = true;
        foreach (var path in this.askedConformances)
        {
            this.BindRequirements(path); // their declarations name no hole: complete now
        }

        this.InferComponents();
        this.ReleaseWitnessStores();

        // A written binding that a run read was formed before the values of the run's component were published (a projection of one stood
        // unresolved in it), so every binding is formed again from its candidates, for the formation and the verification of projections.
        foreach (var path in this.impls.InPass.Paths)
        {
            if (path.AssociatedBindings is { } bindings)
            {
                foreach (var (_, binding) in bindings)
                {
                    binding.State = 0;
                }
            }
        }

        foreach (var path in this.impls.InPass.Paths)
        {
            // PLAN G651 a2 (F2, BU-161; IMPL 21.3.2): the conformance (PrepareAssociatedBindings' site, R7-M38) is the site of a Type its
            // bindings form past the limit, in a site frame where none is open.
            var site = this.OpenQuerySite(path.Declaration);
            foreach (var identity in path.Contract.Contract!.AssociatedStorage)
            {
                if (this.ResolveAssociated(path, identity).Type is { } result && !this.PendingAssociatedType(result) &&
                    this.StoredBinding(path, identity, result) is { } stored)
                {
                    path.AssociatedStorage[identity] = stored;
                    if (this.AssociatedBindingOf(path.RootPath, identity) is { } binding)
                    {
                        foreach (var evidence in binding.EvidenceSources)
                        {
                            path.InferenceStorage.Add(new(identity, result, evidence.Path, evidence.Source));
                            this.AddInferenceConsumer(evidence.Path, path);
                        }
                    }
                }
            }

            this.CloseQuerySite(site);
        }

        this.inferredBindingsStored = true; // from here an inherited path's eligibility is verified (CheckConformance's inherited arm)
        foreach (var path in this.impls.InPass.Paths)
        {
            this.PublishInheritedInference(path);
        }
    }

    private void AddInferenceConsumer(BoundConformancePath source, BoundConformancePath target)
    {
        if (ReferenceEquals(source, target))
        {
            return;
        }

        var consumers = source.InferenceConsumers ??= new();
        if (consumers.Count == 0)
        {
            this.inferenceSources.Add(source);
        }

        if (!consumers.Contains(target))
        {
            consumers.Add(target);
        }
    }

    private void PublishInheritedInference(BoundConformancePath path)
    {
        if (path.InheritedFrom is null || path.InferencePublished)
        {
            return;
        }

        path.InferencePublished = true;

        for (var i = 0; i < path.InheritedSourceCount; i++)
        {
            var source = path.InheritedSource(i);
            this.PublishInheritedInference(source);
            this.AddInferenceConsumer(source, path);
            foreach (var evidence in source.InferenceStorage)
            {
                var identity = new BoundRequirement(evidence.Identity.Symbol, this.SubstituteRequirementContract(evidence.Identity.Contract, path.InheritedBase!));
                if (path.AssociatedStorage.TryGetValue(identity, out var type))
                {
                    path.InferenceStorage.Add(new(identity, type, source, evidence.Source));
                }
            }
        }
    }

    // SPEC 8.5.5, 8.3.3 Finality (R7-C4; the owner's O-484 (2 x); O-639 (e) A1c): discovery's components in Tarjan's emission order, one
    // request each, and a component holding both bindings and held entries a second request of its entries alone once its bindings are
    // published; a component's bindings and entries are published when their request ends, so a later component reads them as Complete.
    private void InferComponents()
    {
        var start = 0;
        while (start < this.inferenceComponents.Count)
        {
            var component = this.inferenceComponents[start].Component;
            var end = start;
            while (end < this.inferenceComponents.Count && this.inferenceComponents[end].Component == component)
            {
                end++;
            }

            this.BindHeads(start, end);
            if (!this.RunComponent(component, start, end))
            {
                this.RunComponent(component, start, end); // its entries alone, its bindings now published (their answers at ∅ are Final)
            }

            this.BindHeads(start, end); // a later component's runs read these with their values

            start = end;
        }
    }

    // One component's request: the unpublished bindings' root states Value(v | {}) and the held states they reach, in request-local
    // tables, the component's held entries after the bindings in the hold space (O-639 (e) A1c); then publication: its bindings, or,
    // holding none, its entries (each its answer at the empty hold, Final: every binding it reads is written). Returns whether its entries
    // are published (false: a request of its entries alone follows, InferComponents). Nothing else outlives the request.
    private bool RunComponent(int component, int start, int end)
    {
        this.inferenceValues.Clear();
        this.inferenceReads.Clear();
        this.heldFacts.Clear();
        this.provenHolds.Clear();
        this.provenNewest.Clear();
        this.inferenceBindingIndex.Clear();
        this.inferenceBindings.Clear();
        this.inferenceHeld.Clear();
        this.inferenceHolds.Clear();
        this.inferenceHoldIds.Clear();
        this.inferenceHoldOrder.Clear();
        this.inferenceHoldEntry.Clear();
        for (var b = start; b < end; b++)
        {
            if (this.inferenceComponents[b] is not AssociatedInference batch)
            {
                continue;
            }

            batch.FirstEntry = this.inferenceBindings.Count;
            foreach (var path in batch.Paths)
            {
                if (batch.Published || path != path.RootPath || path.InheritedFrom is not null)
                {
                    continue; // a published batch (a request of entries alone) holds none
                }

                foreach (var identity in path.Contract.Contract!.AssociatedStorage)
                {
                    if (this.InferenceHole(path, identity) && this.AssociatedBindingOf(path, identity) is { } binding &&
                        !this.inferenceBindingIndex.ContainsKey(binding))
                    {
                        // One value per definition and identity (SPEC 8.5.5: `Self is C and P` with C: P conforms to P once): the root
                        // paths' bindings of one identity share its hold index, the first such binding's.
                        var index = this.inferenceBindings.Count;
                        for (var i = 0; i < this.inferenceBindings.Count && index == this.inferenceBindings.Count; i++)
                        {
                            if (ReferenceEquals(this.inferenceBindings[i].Batch, batch) && this.inferenceBindings[i].Identity == identity)
                            {
                                index = i;
                            }
                        }

                        this.inferenceBindingIndex.Add(binding, index);
                        this.inferenceBindings.Add(new(binding, batch, path, identity));
                    }
                }
            }

            batch.EntryEnd = this.inferenceBindings.Count;
        }

        for (var b = start; b < end; b++)
        {
            if (this.inferenceComponents[b] is HeldEntry entry)
            {
                entry.RequestIndex = this.InferenceEntryCount;
                this.inferenceHeld.Add(entry);
            }
        }

        this.DiscoverValues(component, start, end);
        this.inferenceRequest = component;
        for (var i = 0; i < this.InferenceEntryCount; i++)
        {
            this.inferenceHoldOrder.Add(-1);
        }

        var empty = this.inferenceEmptyHold = this.HoldNode(-1, -1);
        this.inferenceOpen = (empty, null, -1, null);
        var entries = this.inferenceBindings.Count == 0; // this request publishes its entries
        try
        {
            for (var i = 0; i < this.inferenceBindings.Count; i++)
            {
                this.HeldValue(this.inferenceBindings[i].Binding, empty);
                this.AnswerStates();
            }

            for (var i = 0; entries && i < this.inferenceHeld.Count; i++)
            {
                this.HeldFact(this.inferenceHeld[i], out _);
                this.AnswerStates();
            }

            if (this.inferenceLimited)
            {
                this.DecideAtLimit();
            }
            else
            {
                for (var b = start; b < end; b++)
                {
                    if (this.inferenceComponents[b] is not AssociatedInference batch || batch.FirstEntry == batch.EntryEnd)
                    {
                        continue;
                    }

                    var all = this.HoldWith(empty, -1, batch);
                    var definition = this.InferenceRun(batch, all, -1);
                    while (this.inferenceWaits)
                    {
                        batch.ReturnRun(definition); // It read a state of a source that is no binding's.
                        for (var i = batch.FirstEntry; i < batch.EntryEnd; i++)
                        {
                            this.inferenceBindings[i].Binding.Undecided.Clear();
                        }

                        this.AnswerStates();
                        definition = this.InferenceRun(batch, all, -1);
                    }

                    for (var i = batch.FirstEntry; i < batch.EntryEnd; i++)
                    {
                        this.PublishInferred(this.inferenceBindings[i], definition, empty);
                        if (this.inferenceBindings[i].Binding is { } inferred && (inferred.Undecided.Count != 0 || inferred.MissingReads.Count != 0))
                        {
                            Debug.Assert(!this.inferredBindingsStored, "A value is published before the pass's bindings are stored, so none joins the list that SettleUndecidedValues walks.");
                            this.undecidedValues.Add(inferred);
                        }
                    }

                    batch.ReturnRun(definition);
                }

                for (var i = 0; entries && i < this.inferenceHeld.Count; i++)
                {
                    var entry = this.inferenceHeld[i];
                    var answer = this.heldFacts[(entry.RequestIndex, empty)];
                    (entry.Answer, entry.Published, entry.LimitUse, entry.Witnesses) = (answer.Proof!.Value, true, answer.Limit, answer.Witnesses);
                }
            }
        }
        finally
        {
            this.inferenceRequest = -1;
            (this.inferenceLimited, this.inferenceWaits) = (false, false);
            this.inferenceStates.Clear();
            this.inferenceOpen = (empty, null, -1, null);
            for (var b = start; b < end; b++)
            {
                if (this.inferenceComponents[b] is AssociatedInference batch)
                {
                    batch.Published = true;
                    batch.KeepRuns();
                }
            }

            foreach (var entry in this.inferenceHeld)
            {
                entry.RequestIndex = -1;
            }

            // The stateless vertices' (DiscoverValues), reset with the entries'.
            foreach (var node in this.inferenceStateless)
            {
                node.RequestIndex = -1;
            }

            this.requestVerdicts.Clear();
            this.requestProofs.Clear();
        }

        return entries || this.inferenceHeld.Count == 0;
    }

    // Value(v | P) (design §3.1): pending when v is held; else its state's answer (AnswerValue), pending while it has none (AwaitState). The
    // state is (v, P n Reach(v)) (design §3.3; C4 ruling 11): v's answer reads nothing outside its Reach, so the rest of the hold is not its
    // key.
    private HeldAnswer HeldValue(AssociatedBinding binding, int hold)
    {
        var index = this.inferenceBindingIndex[binding];
        if (this.HoldContains(hold, index))
        {
            return new(null, HeldState.Pending);
        }

        hold = this.HoldMeet(hold, index);
        var listed = this.inferenceValues.TryGetValue((binding, hold), out var known);
        if (listed && known.State < HeldState.Waiting)
        {
            return known;
        }

        if (this.AwaitState(binding, index, hold, listed, known.State == HeldState.Open))
        {
            this.inferenceValues.Add((binding, hold), new(null, HeldState.Waiting));
        }

        return new(null, HeldState.Pending);
    }

    // The open evaluation reads a state with no answer: the state goes on top of the list and the evaluation is given up (the header's Work).
    // One that is given up already names no more: what it would read now rests on the first answer that it lacks. Returns whether the state is
    // new to the request (not `listed`), which its caller then keeps as waiting.
    private bool AwaitState(AssociatedBinding? binding, int index, int hold, bool listed, bool open)
    {
        if (this.GivenUp)
        {
            return false;
        }

        if (open)
        {
            // Each step of a request adds its binding to the hold, and a binding that reads v keeps v in its Reach: a state open here was
            // reached by a read outside a Reach (the validator's broken contract).
            throw new InvalidOperationException("A held state reads itself: a read lies outside its reader's Reach (InternalInvariant; R7-C4).");
        }

        if (!listed && this.StatesFull)
        {
            this.inferenceLimited = true; // SPEC 8.3.3 Limits: past OQ2's items no state is evaluated (DecideAtLimit)
            return false;
        }

        this.inferenceStates.Add((binding, index, hold));
        this.inferenceWaits = true;
        this.InferenceStates += listed ? 0 : 1;
        return !listed;
    }

    // Answers the list's states, from its top, until none is left or the limit is reached (the header's Work).
    private void AnswerStates()
    {
        while (this.inferenceStates.Count is > 0 and var count && !this.inferenceLimited)
        {
            var (binding, index, hold) = this.inferenceStates[count - 1];
            this.InferenceEvaluations++;
            this.inferenceWaits = false;
            if (binding is null ? this.AnswerFact(index, hold) : this.AnswerValue(binding, index, hold))
            {
                this.inferenceStates.RemoveAt(count - 1);
            }
            else
            {
                this.inferenceStates.Reverse(count, this.inferenceStates.Count - count); // The first one read is the next.
            }
        }

        this.inferenceWaits = false;
    }

    // Evaluates the listed state (`binding`, `hold`) of a value v (design §3.1) and keeps its answer: a source position supplies its Type when
    // the run with v held and the run with v's definition's bindings held give it the same complete Type; none: missing; two Types: conflict;
    // else the Type. Two Types the head's Limited reading leaves unproven (SameEvidence's Unknown), with no conflict, leave the component to
    // the limit (SPEC 8.3.3 Limits). False where the evaluation is given up.
    private bool AnswerValue(AssociatedBinding binding, int index, int hold)
    {
        if (this.inferenceValues[(binding, hold)].State < HeldState.Waiting)
        {
            return true; // It stood on the list twice.
        }

        this.inferenceValues[(binding, hold)] = new(null, HeldState.Open);
        var own = index;
        while (!ReferenceEquals(this.inferenceBindings[own].Binding, binding))
        {
            own++; // the binding's own entry (its root path), at or after the hold index it shares (OE-128 For F 2)
        }

        var entry = this.inferenceBindings[own];
        var ownRun = this.InferenceRun(entry.Batch, this.HoldWith(hold, index, null), index);
        var frozenRun = ownRun.Frozen!;
        BoundType? found = null;
        var (conflict, limited) = (false, false);
        if (ownRun.Usable.TryGetValue(binding, out var owned) && frozenRun.Usable.TryGetValue(binding, out var held))
        {
            foreach (var (source, type) in owned)
            {
                if (this.GivenUp)
                {
                    break;
                }

                var supplies = this.SuppliesInBoth(entry, ownRun, source, type, held);
                limited |= supplies == ConstraintProof.Unknown;
                if (supplies != ConstraintProof.Proven)
                {
                    continue;
                }

                if (found is null)
                {
                    found = type;
                }
                else
                {
                    var same = this.SameEvidence(entry, ownRun, found, type, out found); // the representative, as SupplyValue writes it
                    (conflict, limited) = (conflict || same == ConstraintProof.Refuted, limited || same == ConstraintProof.Unknown);
                }
            }
        }

        // C4 ruling 15 (a): the state's runs go back to the pool now its evaluation ends: the own run serves this state only (its hold is the
        // state's with v), and a later state of v collects its frozen run again.
        entry.Batch.ReturnRun(ownRun);
        if (!this.GivenUp && limited && !conflict)
        {
            // SPEC 8.3.3 Limits: a cut head left two supplying Types unproven (SameEvidence's Unknown), so the component is decided as past
            // OQ2's items (DecideAtLimit). DecideAtLimit's InferenceStates record at the component's least use is then the cut's dependent
            // record, reported until the use rests on the declaration's refusal (PLAN G1887, not AD's).
            this.inferenceLimited = true;
        }

        if (this.GivenUp)
        {
            return false;
        }

        this.inferenceValues[(binding, hold)] = conflict ? new(null, HeldState.Conflict) : found is null ? new(null, HeldState.Missing, frozenRun.ValueReads) : new(found, HeldState.Type);
        return true;
    }

    // Judges the listed state (`index`, `hold`) of a held fact, as AnswerValue a value's.
    private bool AnswerFact(int index, int hold)
    {
        if (this.heldFacts[(index, hold)].Proof is not null)
        {
            return true;
        }

        this.heldFacts[(index, hold)] = new(null, null, Open: true);
        var entry = this.inferenceHeld[index - this.inferenceBindings.Count];
        var answer = this.JudgeHeldFact(entry, this.HoldAdd(hold, index));
        if (this.GivenUp)
        {
            return false;
        }

        this.heldFacts[(index, hold)] = answer;
        this.KeepProven(entry.Fact, hold, answer);
        return true;
    }

    // SPEC 8.9.2 as revised, 8.3.3 Finality (R7-M105's held relation; O-639 (e) A1c §3.4; DECISIONS R7-M271): a held fact's answer under
    // the open hold. An entry outside the open request, or read before the request's tables exist (BindHeads), is its published
    // answer, or `held` (Unknown) before its component's request of entries ended (the reader's table Provisional, W7). In the open
    // request every answer is Provisional (`held`): Unknown while the open hold holds the entry; else its state (entry, hold n
    // Reach(entry)), the one memo key, evaluated from the list with the entry added to that hold (AwaitState, AnswerFact), so a read of
    // itself through any gate is held and every inference and entry its judge reads answers under that hold; a state counts toward
    // InferenceStateLimit with the binding states. Its judge keeps nothing outside its evaluation but its answer.
    private ConstraintProof HeldFact(HeldEntry entry, out bool held)
    {
        var index = entry.RequestIndex;
        this.ValidateInferenceRead(entry, index);
        if (index < 0 || this.inferenceRequest < 0)
        {
            held = !entry.Published;
            return entry.Published ? entry.Answer : ConstraintProof.Unknown;
        }

        held = true;
        if (this.HoldContains(this.inferenceOpen.Hold, index))
        {
            return ConstraintProof.Unknown;
        }

        var hold = this.HoldMeet(this.inferenceOpen.Hold, index);
        var listed = this.heldFacts.TryGetValue((index, hold), out var known);
        if (known.Proof is { } proof)
        {
            return proof;
        }

        if (!listed && !this.StatesFull && this.ProvenAtLarger(entry.Fact, hold) is >= 0 and var larger)
        {
            this.heldFacts.Add((index, hold), this.heldFacts[(index, larger)]);
            return ConstraintProof.Proven;
        }

        if (this.AwaitState(null, index, hold, listed, known.Open))
        {
            this.heldFacts.Add((index, hold), default);
        }

        return ConstraintProof.Unknown;
    }

    // SPEC 8.3.3 Finality: a hold of the open request at which `key` (an entry's fact or a declared path's verdict) is Proven, that contains `hold` and
    // adds held entries only, or -1. What is proven with more facts held is proven with fewer (design-a1c's Lemma M), so no smaller hold
    // evaluates it again; a held value is no fact (it makes a view pending), so two holds of different values share nothing.
    private int ProvenAtLarger(HeldFactKey key, int hold)
    {
        for (var i = this.provenNewest.GetValueOrDefault(key, -1); i >= 0; i = this.provenHolds[i].Next)
        {
            var (at, larger) = (hold, this.provenHolds[i].Hold);
            while (at != larger)
            {
                var (own, other) = (this.inferenceHolds[at], this.inferenceHolds[larger]);
                if (other.Top < own.Top || (other.Top > own.Top && this.inferenceHoldEntry[other.Top] < this.inferenceBindings.Count))
                {
                    break; // a member that only `hold` has, or a value that only the other holds
                }

                (at, larger) = (other.Top == own.Top ? own.Parent : at, other.Parent);
            }

            if (at == larger)
            {
                return this.provenHolds[i].Hold;
            }
        }

        return -1;
    }

    private void KeepProven(HeldFactKey key, int hold, HeldFactAnswer answer)
    {
        if (answer.Proof == ConstraintProof.Proven)
        {
            this.provenHolds.Add((hold, this.provenNewest.GetValueOrDefault(key, -1)));
            this.provenNewest[key] = this.provenHolds.Count - 1;
        }
    }

    // A held fact's judge, its kind's owner's (agreement: ContractAgreement's AssociatedTypeAgrees, with the record a limited answer rests
    // on, HeldAgreementAnswer; eligibility: InheritedConformances'
    // HeldInheritedVerdict, with the witness set a Proven evaluation filled; reference: ContractAgreement's ReferencesRelate, its answer as a
    // proof, RelationProof, O-639 (e) A1b), evaluated as the open
    // evaluation of the entry under `hold`: a formation (the bindings as stored, PrepareAssociatedInference's read, whatever evidence is
    // open where the state is first read).
    private HeldFactAnswer JudgeHeldFact(HeldEntry entry, int hold)
    {
        var outer = this.inferenceOpen;
        this.inferenceOpen = (hold, entry, entry.RequestIndex, null);
        var formation = this.BeginFormation();
        try
        {
            return entry.Fact.Kind switch
            {
                HeldKind.Agreement => this.HeldAgreementAnswer(entry.Fact.Path!, entry.Fact.Other!, entry.Fact.Key, entry.Overlap),
                HeldKind.Eligibility => this.HeldInheritedVerdict(entry.Fact.Path!),
                HeldKind.Reference => new(RelationProof(this.ReferencesRelate(entry.Type, entry.Fact.A!, entry.Fact.B!, out _, out _)), null),
                _ => throw new InvalidOperationException("A held fact of no listed kind (InternalInvariant; O-639 (e) A1e)."),
            };
        }
        finally
        {
            this.EndFormation(formation);
            this.inferenceOpen = outer;
        }
    }

    // SPEC 8.6.2, 8.3.3 Finality (O-639 (e) A1e; DECISIONS R7-M271): the state of `entry` the open evaluation's own reads answered from,
    // without evaluating: its answer at (entry, open hold n Reach(entry)), or null outside the entry's request or before its tables exist
    // (HeldFact's first arm); a held key or a state not read at that hold misses, and one with no answer has no proof. Its one reader is
    // ProvenWitnesses.
    private HeldFactAnswer? HeldAnswerAt(HeldEntry entry)
        => entry.RequestIndex < 0 || this.inferenceRequest < 0 ? null
            : this.heldFacts.TryGetValue((entry.RequestIndex, this.HoldMeet(this.inferenceOpen.Hold, entry.RequestIndex)), out var answer) ? answer : null;

    // SPEC 8.9.2 as revised, 8.2.3 Projections revised (4) (O-639 (e) A1c; DECISIONS R7-M271): whether two paths of one Type to one Contract
    // declaration agree on `key`, as the gate reads it: the pair's agreement entry's held answer (HeldFact). A pair with none agrees
    // exactly when it stores one object (OneObject; discovery makes no entry for such a pair); a pair whose references never meet as
    // written has none either, and no gate reads it with one path selected and the other not excluded (its exclusion meets the
    // references' mismatch); `held` while a binding is not stored yet (a pair of two identities: the other path never stores the first's
    // key; also an identity registered after discovery), or before this pass's discovery made its entries (as an
    // inference hole is held before readiness, CC-64), never a certain answer read from a previous pass's entries. `rest`: the record a
    // published answer rests on (the entry's LimitUse: SPEC 8.3.3 Limits, 23.1.2; O-639 (e) A4-2, DECISIONS R7-M275), else null.
    private ConstraintProof HeldAgreement(BoundConformancePath a, BoundConformancePath b, BoundRequirement key, out bool held, out Koto? rest)
    {
        rest = null;
        if (this.associatedInferenceReady && this.HeldEntryOf(HeldFactKey.Agreement(a, b, key)) is { } entry)
        {
            var proof = this.HeldFact(entry, out held);
            rest = held ? null : entry.LimitUse;
            return proof;
        }

        var one = OneObject(a, b, key);
        held = !one && (!this.associatedInferenceReady || !a.AssociatedStorage.ContainsKey(key) || !b.AssociatedStorage.ContainsKey(key));
        return one ? ConstraintProof.Proven : ConstraintProof.Refuted;
    }

    // SPEC 8.5.1 Qualification, 8.6.1 (11), 8.3.3 Finality (O-639 (e) A1b; DECISIONS R7-M271): the relation of two bound references of
    // `type`, as a held clause's grouping reads it (GroupNames): the pair's reference entry's held answer (HeldFact: Proven One, Refuted
    // Apart, Unknown MayMeet). A pair with none is decided by its forms alone (ReadsTypeHead false), or belongs to a clause with no
    // identity atom (Discovery makes no entry), held while its table is not final (ReferencesRelate's `pending`: CheckConformance reads it
    // during completion too); before this pass's discovery made its entries every head-reading pair is held (as HeldAgreement's), never a
    // certain answer read from a previous pass's entries.
    private ConstraintProof HeldReference(BindingSymbol type, BoundType a, BoundType b, out bool held)
    {
        if (this.associatedInferenceReady && this.HeldEntryOf(HeldFactKey.Reference(type, a, b)) is { } entry)
        {
            return this.HeldFact(entry, out held);
        }

        held = !this.associatedInferenceReady && this.ReadsTypeHead(a, b);
        var relation = held ? ReferenceRelation.MayMeet : this.ReferencesRelate(type, a, b, out held, out _);
        return held ? ConstraintProof.Unknown : RelationProof(relation);
    }

    // Whether a position of the own run `run` supplies its value in the other run too (SPEC 8.5.5: "the same value" with the values held
    // pending), decided as the agreement of two sources is (SameEvidence): two holds may write one Type of the head in two forms. A piece of
    // evidence is one in both runs by what no hold changes: its path, its source member, the requirement's part and what the source wrote
    // there, never by its place among the run's usable positions, which a pending one leaves, nor by a formed Type's reference. The positions
    // below a written projection are one piece: that projection gives the value there wherever one of them does.
    private ConstraintProof SuppliesInBoth(InferenceEntry entry, AssociatedInference run, AssociatedEvidence source, BoundType type, List<(AssociatedEvidence Source, BoundType Type)> other)
    {
        var supplies = ConstraintProof.Refuted;
        foreach (var (position, held) in other)
        {
            if (ReferenceEquals(position.Path, source.Path) && ReferenceEquals(position.Source, source.Source) &&
                ReferenceEquals(position.Required, source.Required) && ReferenceEquals(position.Written, source.Written))
            {
                var same = this.SameEvidence(entry, run, held, type, out _);
                if (same == ConstraintProof.Proven)
                {
                    return same;
                }

                supplies = same == ConstraintProof.Unknown ? same : supplies;
            }
        }

        return supplies;
    }

    // A supplying position's Type written to its binding (SPEC 8.5.5 Completion (10c)): the first Type is the value, with its source; a
    // later Type is compared with it in the head the run's binding reads (SameEvidence): one Type makes the value the pair's fixed
    // representative (OE-29 item 2), never the first source's; two Types are a conflict. One rule for both writers, PublishInferred and
    // DecideAtLimit (O-639 (e) AD). False where the head's Limited reading left the pair unproven (SPEC 8.3.3 Limits: the limit's
    // Resource failure, never a conflict); nothing is written then.
    private bool SupplyValue(InferenceEntry entry, AssociatedInference run, AssociatedEvidence source, BoundType type)
    {
        var binding = entry.Binding;
        if (binding.Inferred is { } value)
        {
            var same = this.SameEvidence(entry, run, value, type, out var one);
            if (same == ConstraintProof.Unknown)
            {
                return false;
            }

            if (same == ConstraintProof.Proven)
            {
                binding.Inferred = one;
            }
            else
            {
                binding.InferenceConflict = true;
                binding.Problem = InferenceProblem.Conflict;
                binding.ProblemSource = source.Source;
                binding.ProblemDetail = null;
            }
        }

        binding.Inferred ??= type;
        binding.InferenceSource ??= source.Source;
        binding.EvidenceSources.Add(source);
        return true;
    }

    // SPEC 8.5.5 Completion (10c), 8.3.3 Limits (O-639 (e) AD; DECISIONS R7-M271): whether two usable evidence Types of `entry`'s binding
    // are one Type of the head its run reads (RunHead of the binding's own path, OE-128 For F 2): Proven (one; `one` the pair's fixed
    // representative: `a` where the two are one object, else the least of their head forms (HeadForm) by Order; HeadForm is idempotent
    // on its outputs, so a binding whose sources are not one object stores the least of their head forms whatever their order, which is
    // design §2.5's class form only where that form is the least of them), Refuted (two) or Unknown (the head's Limited reading: the
    // limit's Resource failure, never a conflict). Read under the run's
    // Frozen hold, the hold of the run that formed both Types with the definition's bindings held (no value inferred for the current
    // definition is a premise, 8.5.5 Frozen premises): the compared run has returned, so the open evaluation is set whole (its hold,
    // node and entry), as CollectRun's frozen read sets it, and restored. The head's nodes are its premises' Types and its Types (a
    // per-path head has none); the evidence Types are formed in the head by ContractType first, so they need no seed. ContractType's
    // judgments in the head read its base reading, which no head read marks; SameEvidence reads the head's Limited reading where its
    // table cut a class. The one comparison is HeadIdentityProven, with no domain test: an Origin clause or a pair head the admitted
    // set fixes joins two Types in a head with no identity premise; a re-entered build is InternalInvariant_Kd there (HeadClasses).
    private ConstraintProof SameEvidence(InferenceEntry entry, AssociatedInference run, BoundType a, BoundType b, out BoundType one)
    {
        one = a;
        if (ReferenceEquals(a, b))
        {
            return ConstraintProof.Proven;
        }

        var outer = this.inferenceOpen;
        this.inferenceOpen = (run.Frozen!.Hold, entry.Batch, run.Owner, run.Frozen);
        try
        {
            var head = this.RunHead(run, entry.Path);
            if (!this.HeadIdentityProven(a, b, head, out var read))
            {
                return read is { Limited: true } ? ConstraintProof.Unknown : ConstraintProof.Refuted;
            }

            var (x, y) = (this.HeadForm(head, a), this.HeadForm(head, b));
            one = Order(x, y) <= 0 ? x : y;
            return ConstraintProof.Proven;
        }
        finally
        {
            this.inferenceOpen = outer;
        }
    }

    // The head a run's images and comparisons read (SPEC 8.5.5 (10b, 10c); OE-122 C4, OE-128 For F 1): an own or frozen run's binding's
    // head of `path` (HeadScope(path, key)); the definition's run (no binding, made at publication, its hold every binding of the
    // definition, so no nested run of the definition reaches it) the path's head.
    private BindingScope RunHead(AssociatedInference run, BoundConformancePath path)
        => run.Owner >= 0 ? this.HeadScope(path, this.inferenceBindings[run.Owner].Identity) : this.HeadScope(path.Scope);

    // Design R4 (ruling 6 (ii)): before a component's request, with every earlier component published, the headers its runs read are bound
    // as dev's batch binds them (each path's function requirements and IdentifyRequirement's candidates): a header naming no value of the
    // component completes, one naming one is bound partially and abandoned (BindFunctionHeader), its projections kept for the runs to
    // normalize under their holds. No run binds a header (BindHeader) or keeps a formed binding (ResolveAssociated); the header loop and
    // the reset loop after the requests bind and form them finally. Bound again when the component is published: its open heads complete.
    private void BindHeads(int start, int end)
    {
        for (var b = start; b < end; b++)
        {
            foreach (var path in this.inferenceComponents[b].Asked)
            {
                this.BindRequirements(path);
            }

            if (this.inferenceComponents[b] is not AssociatedInference batch)
            {
                continue; // a held entry or a stateless node
            }

            foreach (var path in batch.Paths)
            {
                this.BindRequirements(path);
            }
        }
    }

    // The heads that the check of a declared conformance reads: its Contract's requirements, and the implementations that they name.
    private void BindRequirements(BoundConformancePath path)
    {
        if (path.InheritedFrom is not null)
        {
            return;
        }

        foreach (var identity in path.Contract.Contract!.RequirementStorage)
        {
            if (!path.Contract.Contract!.Declares(identity))
            {
                continue;
            }

            this.BindHeader(identity.Symbol);
            if (identity.Symbol.Declaration is FunctionKoto)
            {
                if (this.IdentifyRequirement(path, identity).Member is { } implementation)
                {
                    this.BindHeader(implementation); // a kept identification bound no candidate
                }
            }
            else if (this.ConformanceSelf(path) is var self && this.LookupMember(self, identity.Symbol.Name, path.Scope, LookupRole.Value, self).Member?.Property is { } property)
            {
                this.BindHeader(property.Symbol);
            }
        }
    }

    // A collection of `batch`'s evidence under `hold` (a run, rented for the one state or publication it serves and given back when that
    // is answered; C4 ruling 15 (a)): identification, extraction and each hole's usable positions (SPEC 8.5.5 Completion: the source
    // path's premises proven under the run's hold), with every read of another binding of the component answered under the hold
    // (ResolveAssociated). A held state's two runs (`owner`, its binding's entry; C4 rulings 11 and 12) collect only that binding's
    // sources (DiscoverValues), as the rule's judgment reads them; the requirements' Types are read in the run of the hold with the
    // definition's bindings held (as dev's batch held them), rented first. The definition's run (-1), made only at publication, collects
    // every source under the definition's bindings: it records the problems and gives the evidence sources.
    private AssociatedInference InferenceRun(AssociatedInference batch, int hold, int owner)
    {
        var held = this.HoldWith(hold, -1, batch);
        var frozen = held == hold ? null : this.InferenceRun(batch, held, owner);
        var waits = this.inferenceWaits; // The frozen run's: this run names what its own sources wait for beside it.
        this.inferenceWaits = false;
        var run = batch.RentRun();
        run.Hold = hold;
        run.Owner = owner;
        run.Frozen = frozen ?? run;
        run.Records = owner < 0 && hold == this.HoldWith(this.inferenceEmptyHold, -1, batch); // the root's frozen run records the problems

        var outer = this.inferenceOpen;
        this.inferenceOpen = (hold, batch, owner, run);
        var formation = this.BeginFormation(); // SPEC 8.5.5, 8.6.3: the inferred bindings are formed from the signatures, whatever the reader.
        try
        {
            this.CollectRun(batch, run);
            this.inferenceWaits |= waits;
            if (run.Records && !this.GivenUp)
            {
                this.RecordProblemReads(batch, run);
            }
        }
        finally
        {
            this.EndFormation(formation);
            this.inferenceOpen = outer;
            this.pendingAssociatedTypes.Clear();
        }

        return run;
    }

    // The next source of `run`, whose reads rest on no source before it: what the last one waited for stays the run's (the header's Work).
    private void NextSource(AssociatedInference run)
    {
        run.Waits |= this.inferenceWaits;
        this.inferenceWaits = false;
    }

    // The batch driver's collection, per run: identification, extraction, problems (the recording run only), then each hole's usable
    // positions with their normal Types.
    private void CollectRun(AssociatedInference batch, AssociatedInference run)
    {
        var hasHole = false;
        foreach (var path in batch.Paths)
        {
            foreach (var identity in path.Contract.Contract!.AssociatedStorage)
            {
                hasHole |= this.InferenceHole(path, identity);
            }
        }

        if (!hasHole)
        {
            return;
        }

        foreach (var path in batch.Paths)
        {
            if (path.InheritedFrom is not null)
            {
                continue;
            }

            var self = this.ConformanceSelf(path);
            foreach (var identity in path.Contract.Contract!.RequirementStorage)
            {
                if (!path.Contract.Contract!.Declares(identity) || identity.Symbol.Declaration is not FunctionKoto requirement ||
                    (run.Owner >= 0 && !this.SourceOf(run.Owner, path, identity.Symbol)))
                {
                    continue;
                }

                this.NextSource(run);
                this.BindHeader(identity.Symbol);
                var match = this.IdentifyRequirement(path, identity);
                // An identification reading a held part (Unknown) supplies no evidence and refutes nothing (SPEC 8.3.3): no problem.
                if (match.State is not (RequirementMatchState.Unique or RequirementMatchState.Unknown) && run.Records && identity.Symbol.Type is { } waitingResult)
                {
                    run.Pairs.Clear();
                    var input = match.State == RequirementMatchState.Ambiguous ? match.Member?.Declaration : null;
                    var undecided = match.State is RequirementMatchState.Pending or RequirementMatchState.Failed;
                    if (undecided)
                    {
                        // R7-C2e2 e2-5b (design R3.3.6 N4): the first input whose written part is not bound or holds an undecided projection
                        // (UndecidedProjection, the fact the identification read), record selection only.
                        var demanded = new FnSig(requirement);
                        for (var i = 0; i < requirement.Parameters.Count; i++)
                        {
                            if (this.WrittenSignaturePart(demanded, i) is not { } parameter || HoldsUndecided(this.RequirementPart(parameter, path, path.Scope, self)))
                            {
                                input = requirement.Parameters[i].Type;
                                break;
                            }
                        }
                    }

                    this.RecordInferenceProblem(path, this.RequirementPart(waitingResult, path, path.Scope, self), undecided ? InferenceProblem.Input : match.State == RequirementMatchState.Ambiguous ? InferenceProblem.Ambiguous : InferenceProblem.Missing, requirement, input);
                }

                if (match.State != RequirementMatchState.Unique || match.Member!.Declaration is not FunctionKoto implementation ||
                    HirTables.Symbol(requirement)!.Type is not { } required || match.Member.Type is not { } actual)
                {
                    continue;
                }

                // The requirement's Type reads none of the definition's bindings (C4 ruling 11): the frozen run's hold, the same node and entry.
                // It is formed in the conformance scope, where its holes are named (OwnIdentityOf; DECISIONS R4-M253's Self-carrying ancestor
                // key is read there); the result in the head the run's binding reads (RunHead; SPEC 8.5.5 (10b)).
                var head = this.RunHead(run, path);
                (this.inferenceOpen.Run, this.inferenceOpen.Hold) = (run.Frozen, run.Frozen!.Hold);
                required = this.RequirementPart(required, path, path.Scope, self);
                (this.inferenceOpen.Run, this.inferenceOpen.Hold) = (run, run.Hold);
                var written = this.MemberType(this.AsWritten(implementation.ReturnType, this.scopes[implementation], actual), match.Selection.DeclaringType)!;
                actual = this.ContractType(written, head); // the result as written, formed in the head (not the header's Type formed in path.Scope)
                run.Pairs.Clear();
                run.Source = implementation;
                run.Requirement = identity.Symbol;
                this.ExtractAssociatedEvidence(run, path, required, actual, written, null);
            }

            bool HoldsUndecided(BoundType type)
            {
                var undecided = this.UndecidedProjection(type, path.Scope, path.Use);
                for (var i = 0; !undecided && i < type.Components.Count; i++)
                {
                    undecided = HoldsUndecided(type.Components[i]);
                }

                return undecided;
            }
        }

        this.NextSource(run);
        if (run.Waits)
        {
            this.inferenceWaits = true;
            return; // Which positions it has is not known.
        }

        foreach (var path in batch.Paths)
        {
            if (path != path.RootPath || path.InheritedFrom is not null)
            {
                continue;
            }

            foreach (var identity in path.Contract.Contract!.AssociatedStorage)
            {
                if (!this.InferenceHole(path, identity) || !run.Evidence.TryGetValue(identity.Symbol, out var evidence))
                {
                    continue;
                }

                // Per binding (its root path and identity), never per associated symbol: `C<i32> and C<bool>` are two bindings.
                // A set's binding once, at the member it was made for (JoinMembers), not by `run.Usable`'s keys as the registration
                // above tests its index: a rented run keeps its keys with emptied lists.
                var binding = this.AssociatedBindingOf(path, identity)!;
                if (!ReferenceEquals(this.KeyedBinding(path, identity), binding))
                {
                    continue;
                }

                var index = this.inferenceBindingIndex[binding];
                if (run.Owner >= 0 && index != run.Owner)
                {
                    continue;
                }

                if (!run.Usable.TryGetValue(binding, out var usable))
                {
                    run.Usable.Add(binding, usable = new());
                }

                foreach (var source in evidence)
                {
                    this.NextSource(run);
                    if (run.Owner < 0 && !this.SourceOf(index, source.Path, source.Requirement))
                    {
                        // The source list's contract (DiscoverValues): a position of the definition's run outside its binding's sources is
                        // one no own run of the binding collects.
                        throw new InvalidOperationException("A position lies outside its binding's sources (InternalInvariant; R7-C4).");
                    }

                    if (!this.SameConformanceType(source.Identity.Contract.Type!, identity.Contract.Type!, path.Scope, path.Use))
                    {
                        continue;
                    }

                    // SPEC 8.5.5 Completion: evidence from another path is usable when the destination's premises prove the source's; the
                    // proof is one of the source's reads, under the run's hold (design §3.1, B3). One that rests on what no phase has
                    // reached is undecided, never unusable (PLAN G3554): the definition's run, read by the publication, keeps it.
                    var unready = this.unreadyReads;
                    var condition = this.ProveConformanceConditions(source.Path, this.SelfType(path.Type), path.Scope, path.Use);
                    if (condition == ConstraintProof.Proven)
                    {
                        usable.Add((source, this.ContractType(source.Type, this.RunHead(run, path))));
                    }
                    else if (run.Owner < 0 && this.unreadyReads != unready)
                    {
                        binding.Undecided.Add(source);
                    }
                }
            }
        }

        this.inferenceWaits |= run.Waits;
    }

    // Publication (the request's end): the binding is Value(v | {}); its evidence sources the positions of the definition's run (made after
    // every root state, C4 ruling 12) supplying it, read against its root state's own run, collected again (ruling 15 (a)).
    private void PublishInferred(InferenceEntry entry, AssociatedInference definition, int empty)
    {
        var binding = entry.Binding;
        binding.Evidence = null; // The kept evidence answer goes with the sources it was formed from.
        var answer = this.inferenceValues[(binding, empty)];
        var index = this.inferenceBindingIndex[binding];
        var own = this.InferenceRun(entry.Batch, this.HoldWith(empty, index, null), index);
        if (definition.Usable.TryGetValue(binding, out var usable) && own.Usable.TryGetValue(binding, out var owned))
        {
            foreach (var (source, type) in owned)
            {
                var supplies = this.SuppliesInBoth(entry, own, source, type, usable);
                if (supplies == ConstraintProof.Unknown || (supplies == ConstraintProof.Proven && !this.SupplyValue(entry, own, source, type)))
                {
                    // OE-128 For F 3, unreachable: (1) a head has no Contract premise, so its Limited reading is its base table's cut,
                    // one for every pair of that key head; (2) publication runs only where no state reached the limit, and its pairs are
                    // Value(v | {})'s, which HeldValue compared in the same key head under the same hold: a Limited pair there set
                    // inferenceLimited; (3) the value compared here is a source or the representative (a source's head form), all of
                    // one class in that table (Keys' invariant (3)).
                    throw new InvalidOperationException("A published binding's evidence is left unproven past the limit (InternalInvariant; O-639 (e) AD).");
                }
            }
        }

        // Beside a Type or a conflict an undecided source decides nothing: one that would give another Type gives it on its own path, whose
        // disagreement with this one is recorded there (SPEC 8.5.5 Completion, 8.9.2).
        binding.Destination = entry.Path;
        if (answer.State != HeldState.Missing)
        {
            binding.Undecided.Clear();
        }

        entry.Batch.ReturnRun(own);
        if (answer.State == HeldState.Conflict && !binding.InferenceConflict)
        {
            throw new InvalidOperationException("A conflict of Value(v | {}) has no two supplying positions (InternalInvariant; R7-C4).");
        }

        if (this.inferenceWaits)
        {
            // Its run is the one that answered Value(v | {}) and it makes the same comparisons in the same order (AnswerValue).
            throw new InvalidOperationException("The publication of a binding read a state that its value's evaluation did not (InternalInvariant; Q-1724).");
        }
    }

    // SPEC 8.5.5, 8.3.3 Finality (PLAN G3725): every value that the inference left undecided is settled here, once, at its own conformance: the
    // headers, the premises and the conformances' conditions stand, and nothing has read it for a table, a constructor's selection or a
    // body. No other check is open, so no answer waits for one (SettleUndecided's Ask), and its readers find a value or a record whatever
    // the order of the declarations. True where one failed for a Language reason: a premise over it fails with it, while a limit fails
    // none (InputRestsOnLimit).
    private bool SettleUndecidedValues()
    {
        Debug.Assert(this.openObligations.Count == 0 && this.sourceReader is null, "A value is settled with no other check open.");
        this.undecidedSettled = true;
        var failed = false;
        foreach (var binding in this.undecidedValues)
        {
            this.failedCause = null;
            var frame = this.BeginSite(binding.Destination!.Use);
            _ = this.VerifyConformance(binding.Destination);
            this.EndSite(frame);
            failed |= !binding.AtLimit;
        }

        return failed;
    }

    // SPEC 8.5.5 Completion, 23.1.1 (PLAN G3554): whether `binding`, which has no Type, rests on evidence that no phase could judge, for the
    // check of `path`: Refuted, none is left and the binding stands as inferred; Proven, it is the implementation's limit
    // (InferenceProblem.Undecided), at `path` where a condition of its own sources (Undecided) holds, now that the proofs answer, or is still
    // undecided: it rests on a limit's record or reads itself; else at the value that its sources read; Unknown while an answer waits: on
    // an obligation open around the check, a body, or a source state being published. Asked of no site, as Unavailable.
    private ConstraintProof SettleUndecided(BoundConformancePath path, AssociatedBinding binding)
    {
        if (binding is { Undecided.Count: 0, MissingReads.Count: 0 } || binding.AtLimit)
        {
            return ConstraintProof.Refuted;
        }

        if (!this.undecidedSettled)
        {
            return ConstraintProof.Unknown;
        }

        foreach (var source in binding.Undecided)
        {
            var condition = Ask(source.Path, path);
            if (condition != ConstraintProof.Refuted)
            {
                return condition == ConstraintProof.Proven ? Limit(binding, InferenceProblem.Undecided, path.Use) : condition;
            }
        }

        binding.Undecided.Clear();
        while (this.UndecidedRead(binding.MissingReads) is { } value)
        {
            if (!value.AtLimit && Ask(null, value.Destination!) == ConstraintProof.Unknown)
            {
                return ConstraintProof.Unknown;
            }

            if (value.Undecided.Count != 0 && !value.AtLimit && !value.Destination!.Invalid)
            {
                // It reads this binding: the limit is its own, recorded now for every check that rests on it.
                Limit(value, InferenceProblem.Undecided, value.Destination.Use);
                Ask(null, value.Destination);
            }

            if (value.AtLimit)
            {
                return Limit(binding, value.Problem, value.ProblemDetail!);
            }

            if (value.Undecided.Count != 0)
            {
                break; // Its conformance failed before its identities were read, on that failure's own record.
            }
        }

        binding.MissingReads.Clear();
        return ConstraintProof.Refuted;

        static ConstraintProof Limit(AssociatedBinding binding, InferenceProblem limit, Koto use)
        {
            (binding.Problem, binding.ProblemDetail) = (limit, use);
            return ConstraintProof.Proven;
        }

        // Asks the conditions of `source` at the destination `asked`, or, with none, the check of `asked`: Unknown while the answer waits,
        // Proven where a condition holds or is undecided for good, else Refuted.
        ConstraintProof Ask(BoundConformancePath? source, BoundConformancePath asked)
        {
            var own = this.openObligations[new(null, null, path)];
            var (reads, unknown, clause, cause) = (this.ScopeReads, this.failedUnknown, this.failedClause, this.failedCause);
            this.failedCause = null;
            this.BeginProof(QuerySite.Nested);
            var mark = this.BeginAnswer();
            var unready = this.unreadyReads;
            var proof = source is null ? this.VerifyConformance(asked) : this.ProveConformanceConditions(source, this.SelfType(asked.Type), asked.Scope, QuerySite.Nested);
            var waits = proof == ConstraintProof.Unknown && (this.dependence < own || this.sourceReader is not null);
            var undecided = source is not null && proof != ConstraintProof.Refuted &&
                (proof == ConstraintProof.Proven || this.ScopeReads.Limit is not null ||
                (proof == ConstraintProof.Unknown && (this.readsBodyBinding || this.dependence != int.MaxValue || this.unreadyReads != unready)) ||
                ((this.ScopeReads.Error ?? this.failedCause) is { } failed && this.RestHolding(failed.Use, static (binding, node) => binding.Unjudged(node), path.Use) is not null));
            this.EndAnswer(mark, proof);
            this.EndProof(ConstraintProof.Refuted);
            (this.ScopeReads, this.failedUnknown, this.failedClause, this.failedCause) = (reads, unknown, clause, cause);
            return waits ? ConstraintProof.Unknown : undecided ? ConstraintProof.Proven : ConstraintProof.Refuted;
        }
    }

    // Whether a node's record is no refusal of the program: the implementation's limit, an unproven conformance or a reached limit.
    private bool Unjudged(Koto node)
        => this.RecordedFailure(node) is BindingRequirement.Unsupported or BindingRequirement.UnprovenConstraint || this.HoldsLimit(node);

    // The first of `values`, or of those that they rest on by way of the values with no Type that sources read (MissingReads), whose own
    // evidence is undecided or a limit already; null where every way ends at values decided to have no Type.
    private AssociatedBinding? UndecidedRead(List<AssociatedBinding> values)
    {
        var (way, met) = (this.missingWay, this.problemStates);
        way.Clear();
        met.Clear();
        Add(values);
        for (var i = 0; i < way.Count; i++)
        {
            if (way[i].Undecided.Count != 0 || way[i].AtLimit)
            {
                return way[i];
            }

            Add(way[i].MissingReads);
        }

        return null;

        void Add(List<AssociatedBinding> read)
        {
            foreach (var value in read)
            {
                if (met.Add((value, 0)))
                {
                    way.Add(value);
                }
            }
        }
    }

    // SPEC 8.3.3 Limits ("the Proven and Error results it gave stand"; design §3.4; the owner's O-484 (2 x)): past OQ2's items the
    // component is decided without its held states, each binding by its own run under the hold of every binding of the component, where
    // a source reading the component is pending and supplies nothing. A binding whose Reach holds no other binding of the component, and
    // none of whose pairs the head's Limited reading leaves unproven (SameEvidence's Unknown), is its value there (a Type, missing or a
    // conflict, as Value(v | {}) gives it); another is a conflict when two supplying sources differ (an Error that stands), else a Resource
    // failure (InferenceProblem.Limit). The component's one Resource record is decided here, where
    // the limit is reached (C4 ruling 17 B2): at the conformance use of its least definition by full name (SPEC 8.3.3: "may depend on
    // declaration names"), every Resource binding's ProblemDetail; VerifyConformance writes it at its single exit, on every path of that
    // conformance's check (C4 ruling 19; the use is the conformance's declaration: a record written here would fail it before its
    // verification, and the conformance's own Error would be lost), every Resource binding's use rests on it, and a standing binding's
    // Error stays its conformance's record (SPEC 23.1.2). A run records no problem here; every state's runs are back in the pools
    // (ruling 15 (a)), and each binding's run goes back after it.
    private void DecideAtLimit()
    {
        // The hold of every binding, formed in order-number order (each member newer than the last, one node each; in entry order each
        // older member formed every newer node again: O(m^2) nodes, 13.6 GB on the 10,000-definition ring), the never-held ones last.
        var all = this.inferenceEmptyHold;
        var held = this.inferenceHoldEntry.Count;
        for (var o = 0; o < held; o++)
        {
            all = this.HoldAdd(all, this.inferenceHoldEntry[o]);
        }

        for (var i = 0; i < this.InferenceEntryCount; i++)
        {
            if (this.Canonical(i) && this.inferenceHoldOrder[i] < 0)
            {
                all = this.HoldAdd(all, i);
            }
        }

        if (this.inferenceBindings.Count == 0)
        {
            this.DecideHeldAtLimit(all); // a request of held entries alone
            return;
        }

        BoundConformancePath? least = null;
        string? leastName = null;
        for (var i = 0; i < this.inferenceBindings.Count; i++)
        {
            var entry = this.inferenceBindings[i];
            var (binding, batch, path, _) = entry;
            var index = this.inferenceBindingIndex[binding];
            var run = this.InferenceRun(batch, all, index);
            binding.Evidence = null; // Before its writes and its limit reset, as PublishInferred.
            var unproven = false; // a pair the head's Limited reading left unproven (SameEvidence's Unknown): a Resource failure
            if (run.Usable.TryGetValue(binding, out var usable))
            {
                foreach (var (source, type) in usable)
                {
                    unproven |= !this.SupplyValue(entry, run, source, type);
                }
            }

            batch.ReturnRun(run);
            if (!binding.InferenceConflict && (unproven || this.ReachesAnotherEntry(index)))
            {
                binding.Inferred = null;
                binding.InferenceSource = null;
                binding.EvidenceSources.Clear();
                binding.Problem = InferenceProblem.Limit;
                var name = FullName(path.RootPath.Type.Declaration);
                if (least is null || (StringComparer.Ordinal.Compare(name, leastName) is var order && (order < 0 ||
                    (order == 0 && StringComparer.Ordinal.Compare(path.Type.Declaration.CodeContext.Kotonoha.Name, least.Type.Declaration.CodeContext.Kotonoha.Name) < 0))))
                {
                    (least, leastName) = (path.RootPath, name);
                }
            }
        }

        if (least is null)
        {
            return; // every binding is decided (a value, missing or a conflict): no judgment depends on the analysis past the limit
        }

        for (var i = 0; i < this.inferenceBindings.Count; i++)
        {
            if (this.inferenceBindings[i].Binding is { Problem: InferenceProblem.Limit } limited)
            {
                limited.ProblemDetail = least.Use; // the use holding the component's one record (VerifyConformance)
            }
        }
    }

    // SPEC 8.3.3 Limits (O-639 (e) A1c; OE-143 item 2): a request of held entries alone past OQ2's items. Each entry is judged once under
    // `all`, the hold of every entry, where a read of another entry is held: Proven stands (the gate is monotone: a larger table proves no
    // less, Lemma M), anything else is published Unknown (a Refuted under `all` may rest on a held read). The component's one Resource
    // record is decided here, as DecideAtLimit's for bindings: at the path's use of its least limited entry by the Type's full name (a
    // pair's later path, an eligibility's inherited path), kept on every limited entry (LimitUse), and written at that path's judgment
    // (an agreement's by VerifyConformanceAgreement, RecordAgreementLimit; an eligibility's by VerifyConformance, HoldsInferenceLimit; O-639
    // (e) A1e), so it depends on nothing the check found. Known exposure, as a Limit binding's: a certain reader of a
    // limited entry blocks.
    private void DecideHeldAtLimit(int all)
    {
        HeldEntry? least = null;
        foreach (var entry in this.inferenceHeld)
        {
            var (proof, witnesses, _, _) = this.JudgeHeldFact(entry, all);
            (entry.Answer, entry.Published, entry.Witnesses) = (proof == ConstraintProof.Proven ? ConstraintProof.Proven : ConstraintProof.Unknown, true, witnesses);
            if (proof != ConstraintProof.Proven && (least is null || PrecedesByFullName(entry.Type.Declaration, least.Type.Declaration)))
            {
                least = entry;
            }
        }

        foreach (var entry in this.inferenceHeld)
        {
            entry.LimitUse = entry.Answer == ConstraintProof.Proven ? null : least!.Use;
        }
    }

    // Holds (C4 ruling 13 (3); one owner of the hold form): a hold is a set of the component's canonical entries, stored as its parent plus
    // its newest member, the parent being the hold without that member. A member's order number is given when it is first held
    // (inferenceHoldOrder), and each hold is interned by (parent, newest), so a set is one id whichever order formed it (the key compares
    // ids) and a hold that grows by a binding held for the first time, or by one newer than its members, is one node over its parent
    // (structural sharing). Adding an older member, or dropping members (HoldMeet), forms again only the nodes of the newer members.
    private int HoldNode(int parent, int top)
    {
        if (!this.inferenceHoldIds.TryGetValue((parent, top), out var id))
        {
            id = this.inferenceHolds.Count;
            this.inferenceHolds.Add((parent, top));
            this.inferenceHoldIds.Add((parent, top), id);
        }

        return id;
    }

    // `hold` with the binding `index` (when >= 0) and every binding of `batch` (when given).
    private int HoldWith(int hold, int index, AssociatedInference? batch)
    {
        if (index >= 0)
        {
            hold = this.HoldAdd(hold, index);
        }

        for (var x = batch?.FirstEntry ?? 0; batch is not null && x < batch.EntryEnd; x++)
        {
            hold = this.HoldAdd(hold, this.inferenceBindingIndex[this.inferenceBindings[x].Binding]);
        }

        return hold;
    }

    private int HoldAdd(int hold, int index)
    {
        var order = this.inferenceHoldOrder[index];
        if (order < 0)
        {
            this.inferenceHoldOrder[index] = order = this.inferenceHoldEntry.Count;
            this.inferenceHoldEntry.Add(index);
        }

        var work = this.inferenceHoldWork;
        work.Clear();
        var at = hold;
        while (this.inferenceHolds[at].Top > order)
        {
            work.Add((this.inferenceHolds[at].Top, at));
            at = this.inferenceHolds[at].Parent;
        }

        if (this.inferenceHolds[at].Top == order)
        {
            return hold;
        }

        at = this.HoldNode(at, order);
        for (var i = work.Count - 1; i >= 0; i--)
        {
            at = this.HoldNode(at, work[i].Top);
        }

        return at;
    }

    // `hold` n Reach(`index`) (design §3.3: the key of a held state): the members below the lowest one outside Reach stay shared.
    private int HoldMeet(int hold, int index)
    {
        if (this.ReachCoversComponent(index))
        {
            return hold;
        }

        var work = this.inferenceHoldWork;
        work.Clear();
        var dropped = -1;
        for (var at = hold; this.inferenceHolds[at].Top >= 0; at = this.inferenceHolds[at].Parent)
        {
            var top = this.inferenceHolds[at].Top;
            dropped = this.ValueReaches(index, this.inferenceHoldEntry[top]) ? dropped : work.Count;
            work.Add((top, at));
        }

        if (dropped < 0)
        {
            return hold;
        }

        var result = this.inferenceHolds[work[dropped].Hold].Parent;
        for (var i = dropped - 1; i >= 0; i--)
        {
            if (this.ValueReaches(index, this.inferenceHoldEntry[work[i].Top]))
            {
                result = this.HoldNode(result, work[i].Top);
            }
        }

        return result;
    }

    private bool HoldContains(int hold, int index)
    {
        var order = this.inferenceHoldOrder[index];
        var at = hold;
        while (order >= 0 && this.inferenceHolds[at].Top > order)
        {
            at = this.inferenceHolds[at].Parent;
        }

        return order >= 0 && this.inferenceHolds[at].Top == order;
    }

    // Whether the hold-space entry `e` is canonical: a held entry, or the first binding of its definition and identity (RunComponent).
    private bool Canonical(int e) => e >= this.inferenceBindings.Count || this.inferenceBindingIndex[this.inferenceBindings[e].Binding] == e;

    internal enum HeldState : byte
    {
        Type,
        Pending,
        Missing,
        Conflict,

        // The two with no answer, after every answer (the header's Work): on the request's list and not evaluated; or its evaluation has begun,
        // so that only a read outside its reader's Reach reads it.
        Waiting,
        Open,
    }

    // The kinds of held fact beside an inferred value (SPEC 8.3.3 Finality; DECISIONS R7-M105's held relation, R7-M271): each kind's judge
    // is its owner's (JudgeHeldFact; agreement: ContractAgreement's AssociatedTypeAgrees; eligibility: InheritedConformances'
    // HeldInheritedVerdict; reference: ContractAgreement's ReferencesRelate, O-639 (e) A1b). A closed vocabulary: a kind not listed has no
    // state.
    internal enum HeldKind : byte
    {
        Agreement,
        Eligibility,
        Reference,
    }

    // SPEC 8.3.3 Finality (DECISIONS R7-M105's held relation, R7-M271; O-639 (e) A1c, A1e, A1b): the held fact an entry answers, by value:
    // Discovery's index key (a lookup by value, OE-129 item 3), one form for every kind. Every row sets Kind and Type; its operands are its
    // own: Agreement, Path and Other two paths of Type to one Contract declaration that may meet (ContractAgreement's left and right) and
    // Key Path's associated requirement (one identity's, A1c, or two identities' read with the entry's Overlap, A3); Eligibility, Path an
    // inherited path, Other null, Key default (A1e); Reference, A and B two bound references of Type to one Contract declaration, read
    // in the Type head (A1b) and read by its held clause's node (O-639 (e) Reach r2.0). Only a row's own members read its operands (its
    // judge arm, its Reads arm, its gate's lookup and its limit writer); every other member reads Kind, Type and Pair.
    internal readonly record struct HeldFactKey(HeldKind Kind, BindingSymbol Type, BoundConformancePath? Path, BoundConformancePath? Other, BoundRequirement Key, BoundType? A, BoundType? B)
    {
        // The fact read in the other order: a pair is one entry in either order; a fact of one operand is its own.
        internal HeldFactKey Reversed => this with { Path = this.Other ?? this.Path, Other = this.Other is null ? null : this.Path, A = this.B, B = this.A };

        // The fact without its key: the keys of one pair share the pair's Reads (DiscoverEntryReads).
        internal HeldFactKey Pair => this with { Key = default };

        internal static HeldFactKey Agreement(BoundConformancePath path, BoundConformancePath other, BoundRequirement key) => new(HeldKind.Agreement, path.Type, path, other, key, null, null);

        internal static HeldFactKey Eligibility(BoundConformancePath path) => new(HeldKind.Eligibility, path.Type, path, null, default, null, null);

        internal static HeldFactKey Reference(BindingSymbol type, BoundType a, BoundType b) => new(HeldKind.Reference, type, null, null, default, a, b);
    }

    // A held state's answer (design §3.1): a Type, or pending, missing or a conflict. Reads: the values with no Type that a missing one's
    // frozen run read (its ValueReads; those at its own hole exclude it, whatever its definition's other values are), the edges a record of
    // an exclusion follows (ReadsBack); else -1.
    internal readonly record struct HeldAnswer(BoundType? Type, HeldState State, int Reads = -1);

    // A held fact's state answer (HeldFact): its proof, null while it has none (`Open`: its evaluation has begun), and a Proven eligibility's witness set (the set its
    // evaluation filled; ProvenWitnesses), else null; the set goes back to InheritedConformances' pool when the request ends. Limit: the
    // record an agreement's limited answer rests on (HeldAgreementAnswer: the Type declaration's refusal its key reading reached), which
    // the entry publishes (LimitUse); else null.
    internal readonly record struct HeldFactAnswer(ConstraintProof? Proof, WitnessStores? Witnesses, Koto? Limit = null, bool Open = false);

    // A binding of the component under request, numbered for holds: its batch, root path and identity.
    internal readonly record struct InferenceEntry(AssociatedBinding Binding, AssociatedInference Batch, BoundConformancePath Path, BoundRequirement Identity);

    // A held fact (O-639 (e) A1c; DECISIONS R7-M271): a node of discovery's graph (Reads: the inferring definitions and held facts its
    // judge can read); while its component's request is open, its index in the request's hold space (after the bindings), else -1; its
    // answer once published (by a request holding no binding, at the empty hold: Final), and, past a limit, the record its answer rests
    // on (LimitUse). Its kind and operands: HeldFactKey. Discovery's pass list keeps them, reused in place.
    internal sealed class HeldEntry : InferenceNode
    {
        internal override BindingSymbol Type => this.Fact.Type;

        // Its fact, by value (the index key).
        internal HeldFactKey Fact { get; set; }

        // Where its judge reads and its component's one limit record sits (DecideHeldAtLimit): an agreement's Path's use (one identity's
        // later path), an eligibility's path's use.
        internal Koto Use { get; set; } = null!;

        // An agreement's two identities' collision conditions (Discovery's overlap, O-639 (e) A3: the collision substitution and the two
        // references made one, read by its judge's joint head); null within one identity and for every other kind.
        internal BindingScope? Overlap { get; set; }

        internal bool Published { get; set; }

        internal ConstraintProof Answer { get; set; }

        // An eligibility's witness set, of a published answer that is Proven: a later component's heir reads it (ProvenWitnesses) until
        // the pass's requests have ended (ReleaseWitnessStores).
        internal WitnessStores? Witnesses { get; set; }

        // The record a published answer other than Proven rests on (SPEC 8.3.3 Limits, 23.1.2), its two writers: past InferenceStateLimit,
        // the use holding its component's one Resource record (DecideHeldAtLimit); an agreement whose key reading passed PremiseClosureLimit,
        // the node of the Type declaration's refusal (the publication, from HeldAgreementAnswer; O-639 (e) A4-2, DECISIONS R7-M275). Read
        // by the limit records' writers (RecordAgreementLimit, HoldsInferenceLimit, RecordClauseLimit) and the gate's rival (Blocked).
        internal Koto? LimitUse { get; set; }

        // An agreement entry's value bindings (O-639 (e) A3; DiscoverEntryReads): the inferred bindings its judge reads by value, whose
        // batches stay in Reads; its request vertex reads these alone of them (AddReadEdges). Empty for every other entry.
        internal List<AssociatedBinding> ValueBindings { get; } = new();
    }
}
