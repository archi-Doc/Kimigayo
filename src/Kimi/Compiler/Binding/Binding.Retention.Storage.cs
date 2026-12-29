// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Call retention, per storage (SPEC 15.6.4 read as (iii) with (β′); DECISIONS R4-M154; contract in TyCtxt.Retention.cs).
// Responsibility: the one walk of what a value holds by value and reaches through its layers (StorageWalk; DECISIONS R4-M154, r2.3),
// which the output fold reads into the storages a call may write through an input and their positions (Position, which also start the
// hold walk, DECISIONS BU-52) and the input fold into an input's sources (Binding.Retention.Sources.cs, Source), over a value's entries
// (Holdings), which the fits read too; Binding.Retention.Rows.cs reads the storages into StorageRetentions.
// Inputs: the contract's instantiated inputs and result, its premise environment's nodes (Binding.Retention.cs), and the stored parts
// Binding's instances keep (Instance), with each raw layer's step its entry's (Holdings: StepOf).
// Outputs: per walk, the storages (the root, Own; the Abstract one, what an abstract part hides, at each hiding part's ReachedNode; one per
// contract Type past an exclusive layer, keyed for its Origin-erased Type), each position's node and the Type its fit reads (Value
// tests: the position's Type; no Type: any value) and its untie (R1, R2: the
// walk's state, Writable, ReadOnly past a layer not written, None inside a `raw{own}` storage, lowered by its own layer's step where
// its own value states a non-static Origin, else None), every Origin occurrence's node (Content targets), and for an input's walk each
// position with the Type its declaration writes there, the instance holding it and its storage (storageHolds: where the hold walk
// starts, in that storage, so a by-value input's Fields, payloads and elements reach it as a borrowed input's referent does) and each
// abstract part whose hidden storage it writes at no position (storageHidden: rule 3's fill alone).
// Invariants: a position is storage the call may write: a part a value of the storage holds by value (Tuple and fixed-array elements, a
// struct's Fields and base, an enum's payloads, a Closure's environment bindings and what a `raw{own}` layer admits, Admitted; never
// what lies past a raw layer stating no Origin, which is no borrow, SPEC 15.6.4), the layer of a borrow, pair or raw layer, an abstract
// part and a callable. What a part hides (an abstract part's storage; what a value a `raw{own}` layer's AnyOf content holds may refer
// to) is the Abstract storage, written wherever an input's walk meets the part (HiddenWritable), whether or not the part is a
// position (PLAN G963). Past an exclusive borrow, pair layer admitting one or UniqSlice lies another storage; past a shared one, what a
// stored value brings (Content targets) but no position there: its parts are positions of a storage of their own, as the result's are (Whole,
// StoredWalk; PLAN G2641). Each state emits once and is walked
// from the shallowest depth it is met at (Enters), so the walk names every storage past the root within the bound, whatever route meets
// a state first; a Type whose storage is past Binding's limits (a growing recursive Type) is the Limit. A state is StorageAt less the
// layer above (BU-108): that layer decides only whether the next one joins a path (Related), and a layer left out is one the premise
// catalog relates to the layer above, which no fit needs (Revision 10), so meetings that differ only there give the same fits. A state
// is also its untie and whether the output gives no write access to it (StorageAt.Untie, NoAccess; they differ only inside a `raw{own}`
// storage or past a Type argument), so a state is entered at most four times in an output's walk. Of the declaration's Type and
// the holding instance, which StorageAt carries for the entries, a state names the instance where the Type holds a `raw{own}` layer
// in its inline storage (HoldsHolder: the layer, or a Tuple or fixed array holding one), as what the layer admits is the instance's
// (SelfAdmitted, row 13); elsewhere neither changes what the Type's entries reach.
// Must not: judge an Origin relation (the premise closure's), decide which source a position can hold (the fits'), or read the call's
// arguments or solved Origins.
// The walk's two by-value criteria: a part held by value (HeldByValue, an rc or arc payload's included) for the input fold's parts, which
// Parts, InForm and the fits read too, and one a write of the value writes (ByValue) for the positions' leaves, which also serves the
// key walk (OwnParts, Binding.Retention.PlaceKeys.cs); the walked signature's declared counterparts are paired by the one rule in
// Binding.Retention.Declared.cs.

public sealed partial class Binding
{
    // The storage walk's root storage, the Abstract one (what an abstract part hides), the result's (every position of its Type, one
    // storage), and Binding's depth bound of the walks over a contract Type (Enters' census), which counts entries: a Dictionary's level
    // is two, (K, V) and then K or V. A storage nest past 32 entries is past it, however few Dictionaries it holds: the Front's named limit
    // (the owner's O-47, O-49; PLAN G408's class).
    private const int OwnStorage = 0;
    private const int AbstractStorage = 1;
    private const int ResultStorage = 2;
    private const int StorageBound = 32;
    private const int NoStorage = -2; // An input fold's walk (RetentionSources), which names no position.

    // The storages of the walk being made (by index: Own, Abstract, the result's, then one per contract Type past an exclusive layer)
    // with each one's contract Type, its index by that Type, the states walked (each with the shallowest depth it was met at and the
    // node its sources go through, Source), the (storage, Type) pairs targeted, the positions (Value tests: a position's node and Type,
    // null for any value), the Content targets (every Origin occurrence's node), an input's holds and its hidden parts; reused.
    private readonly List<BoundType?> storageTypes = new();
    private readonly Dictionary<BoundType, int> storageOf = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(int Storage, bool Writable, RetentionUntie Untie, bool NoAccess, SourceAt Source, BoundType Type, BoundType? Signature, BoundType? Holder), (int Depth, int Layer)> storageSeen = new();
    private readonly HashSet<(int Storage, BoundType Type, BoundType? Signature, PositionReads Reads)> storageTargeted = new();
    private readonly List<(int Storage, int Node, BoundType? Type, BoundType? Signature, RetentionUntie Untie, PositionReads Reads, bool NoAccess)> storagePositions = new(); // Untie: the position's (Position), which only the result's walk reads (ResultStorage, RetentionRows); None at every other emit site. NoAccess: StorageAt's.
    private readonly HashSet<int> storageBorrowed = new(); // The storages the walk entered past a borrow or pair layer (R's exclusion, Storages).
    private readonly HashSet<BoundType> storageResultLeaves = new(ReferenceEqualityComparer.Instance); // ResultLeaves' answer, per computation.
    private readonly List<(int Storage, int Node, BoundType? Type, BoundType? Signature, PositionReads Reads)> storageTargets = new(); // With the position's Type (KeepsRead; null where any) and the walked signature there (Admits).
    private readonly List<PremiseRow> retentionCopyRows = new(); // CopyPart's rows, reused.
    private readonly List<(int Storage, BoundType Signature, BoundType Bound)> storageBound = new(); // The written roots of the kept abstract Type's bindings, by storage, with the Type the call binds it to there (HiddenKinds).
    private readonly HashSet<BoundType> storageKept = new(ReferenceEqualityComparer.Instance); // The kept abstract Types the output's walk met (Written's Handed).
    private readonly List<BoundType> storageOwn = new(); // The Own roots' Types the output's walk entered (Past), erased: Written's OwnTypes.
    private readonly Dictionary<BoundType, int> storageResultSeen = new(ReferenceEqualityComparer.Instance); // ResultLeaves' walk: the Types met, once each (value 0).
    private readonly List<(HoldAt At, int Storage)> storageHolds = new();
    private readonly List<BoundType> storageHidden = new();
    private readonly List<(BoundType Referent, StorageAt At)> storageStored = new(); // Where the walk stopped at a shared layer of a value stored at a position (Past): StoredWalk goes on there.
    private readonly List<(int Slot, int Carried)> storageCarried = new(); // Per storage that holds such a value, the one of what that value carries (StoredWalk), joined into it (Storages).
    private readonly List<(BoundType? Type, PairCase[] Cases)> retentionHolders = new(); // The holders the output walks name, per computation (HolderCarries): an Own root's Type, null for the Abstract storage, each with its view's cases.
    private readonly List<(int Node, bool States)> retentionOwnNodes = new();
    private readonly List<int> retentionOccurrences = new();
    private readonly HashSet<(BoundType Type, bool Callable)> retentionOccurred = new();
    private readonly List<Hold> retentionHeld = new(); // HeldRun's runs, a stack: each caller reads its run and removes it.

    // SPEC 8.2.3, 8.15.1, 8.15.2 (PLAN G2447): a Type as a retention view reads it, the one former: the form that the premises of the scope in
    // whose terms it is written give it, then the view's cases. The instantiated reading's Types are written in the terms of the scope that
    // wrote the instance's arguments (RetentionView.Premises, TyCtxt.InstanceScope's answer), the kept reading's in the callee's own (Viewed,
    // which keeps two own abstract Types that a premise identifies apart). A Type is formed where it enters a walk, as an input, a result or a
    // stored part; below it a component is read in the cases alone (RetentionType).
    internal BoundType InView(BoundType type, RetentionView view)
    {
        if (view.Premises is { } premises && type.HasAbstractPart)
        {
            type = view.Whose != ShownTypes.Kept ? this.CalleeForm(this.CallableContractType(this.KnownForm(type, premises), premises), view) : HasTypeIdentity(premises) ? this.Viewed(type, out _)! : type;
        }

        return this.CaseType(type, view.Cases);
    }

    // A Contract reference as the premises of `view` give it (InView); as it is formed where it has no abstract part, and outside a computation (no view).
    internal BoundType Seen(BoundType reference, in RetentionView view) => reference.HasAbstractPart && view.Premises is not null ? this.InView(reference, view) : reference;

    // SPEC 8.2.3, 15.6.4 step 3 (PLAN G2521): the identities that a contract of `callee` can meet, with the forms that they give the abstract Types
    // of its instance `types`; the one producer for every reading of an instance.
    // Scopes: the constraint scope of `callee` and each that encloses it (its declaring Type's or Contract's, an enclosing function's), never
    // the caller's, which is `premises` (TyCtxt.InstanceScope) and reads the images alone.
    // Callables: any with a declaration and a substitution (TyCtxt.InstanceView's callers): a function, an accessor or a `drop` (visible, virtual
    // or a requirement) under its call's Subst, an Item's function under SubstOfItem, a Closure under its context, its definition's Types being
    // `stated`. Null for one with no substitution, whose Types are its own (InView forms them in its own scope), and where those scopes identify
    // no Type. A Function value and an abstract F have no declaration; their signature is in the terms of the scope that hands them.
    // Identities: each declared Type-identity fact of the scopes, then each abstract Type that the contract states with its form there
    // (StatedClasses), since what `T is C` supplies applies to every projection a query needs, however deep, and no list of facts holds
    // it; never what a use in the body supplied (PLAN G3285). A contract states its own Types (`stated`: its inputs, its result, the
    // signatures of what it hands), the facts' sides, each part that one of them stores (to StorageBound, and none of a Type past its
    // storage's Limit) and what a form shows, at any depth.
    // The call proves an identity whatever Origins its solve fixes: the caller's `W.(Fam).View{c}` is another application than the instance's
    // `W.(Fam).View{o1}`, and no premise of the caller names o1. So each side is read in the callee's scope, where it is written, and its
    // image in `premises`. The images are one Type, so they are one at each same place below a common constructor too: an abstract part is
    // bound to what stands there (Bind), and CalleeForm follows the bindings. Each Type is bound to its form, which is one for a class of the
    // callee's scope, never a fact's side to the other: `X.(Fam).View{z}` and `X.(Fam).View{a}` differ in an Origin alone, which no fit of an
    // abstract part tells apart, so a position that became the second would hold the first.
    internal CalleeForms? CalleeFormsOf(Koto callee, ReadOnlySpan<BoundType> stated, Subst? types, BindingScope premises)
    {
        var own = this.ConstraintScope(callee);
        if (types is null || !HasTypeIdentity(own))
        {
            return null;
        }

        var forms = new CalleeForms(types);
        var (walk, seen) = (new List<(BoundType Type, int Depth)>(), new HashSet<BoundType>(ReferenceEqualityComparer.Instance));
        var met = new HashSet<(BoundType, BoundType)>();
        for (var scope = own; scope is not null; scope = scope.Parent)
        {
            for (var i = 0; scope.Constraints is { } constraints && i < constraints.DeclaredIdentityFacts.Count; i++)
            {
                var (subject, required) = (constraints.DeclaredIdentityFacts[i].Subject!, constraints.DeclaredIdentityFacts[i].RequiredType!);
                forms.Identities.Add((subject, required));
                State(subject, 0);
                State(required, 0);
            }
        }

        foreach (var type in stated)
        {
            State(type, 0);
        }

        // Only the abstract ones are asked for: a constructed Type is what its parts make it, and a part of a Function Type may hold an Origin
        // quantified there, which no table compares outside it (IdentityClasses.OriginMeet).
        var (shown, asked) = (0, new HashSet<BoundType>(ReferenceEqualityComparer.Instance));
        IdentityClasses? classes;
        do
        {
            for (; shown < walk.Count; shown++)
            {
                Parts(walk[shown].Type, walk[shown].Depth);
            }

            asked.UnionWith(walk.Select(static x => x.Type).Where(static x => x.IsAbstractType));
            classes = this.StatedClasses(own, asked);
            for (var i = 0; classes is not null && i < shown; i++)
            {
                if (walk[i].Type.IsAbstractType)
                {
                    State(Form(walk[i].Type), walk[i].Depth);
                }
            }
        }
        while (walk.Count != shown); // What a form shows is stated too, and is asked for with the others.

        forms.Cut = classes is null;
        foreach (var type in classes is null ? [] : asked)
        {
            if (Form(type) is var form && !ReferenceEquals(form, type))
            {
                forms.Identities.Add((type, form));
                Bind(Image(type), Image(form));
            }
        }

        return forms;

        BoundType Form(BoundType type) => this.ClassForm(this.ContractType(type, own), classes!);

        void Parts(BoundType type, int depth)
        {
            for (var k = 0; k < type.Components.Count; k++)
            {
                State(type.Components[k], depth);
            }

            if (!AdtDef.IsStruct(type) && !AdtDef.IsEnum(type))
            {
                return;
            }

            if (depth == StorageBound || !this.Readable(type, this.PrepareTypeStorage(type)))
            {
                forms.Past.Add(type); // As HeldRun reads a struct's or enum's storage: none past its Limit.
                return;
            }

            var start = this.retentionHeld.Count;
            this.StoredHoldings(type, null, this.retentionHeld);
            for (var k = start; k < this.retentionHeld.Count; k++)
            {
                State(this.retentionHeld[k].Part, depth + 1);
            }

            this.retentionHeld.RemoveRange(start, this.retentionHeld.Count - start);
        }

        void State(BoundType? type, int depth)
        {
            if (type is { HasAbstractPart: true } && seen.Add(type))
            {
                walk.Add((type, depth));
            }
        }

        void Bind(BoundType? image, BoundType? form)
        {
            (image, form) = (Bound(image), Bound(form));
            if (image is null || form is null || ReferenceEquals(image, form) || !(image.HasAbstractPart || form.HasAbstractPart))
            {
                return;
            }

            if (image.IsAbstractType || form.IsAbstractType)
            {
                forms.Forms.Add(image.IsAbstractType ? image : form, image.IsAbstractType ? form : image);
            }
            else if (Same(image, form) && met.Add((image, form)))
            {
                for (var i = 0; i < image.Components.Count; i++)
                {
                    Bind(image.Components[i], form.Components[i]);
                }
            }
        }

        BoundType? Bound(BoundType? type)
        {
            while (type is not null && forms.Forms.TryGetValue(type, out var form))
            {
                type = form;
            }

            return type;
        }

        BoundType? Image(BoundType type) => this.Instantiated(type, types) is { } image ? this.CallableContractType(image, premises) : null;
    }

    // Whether a view can give an abstract Type a form: a premise of its scope identifies Types, or the callee's identities left one bound.
    private static bool GivesForms(in RetentionView view)
        => view.Premises is { } premises && (view.Callee is { Forms.Count: > 0 } || HasTypeIdentity(premises));

    // An abstract part a carrier stands for: a Type parameter that is no pair layer, or a pair's target (RetentionWalk's carriers).
    private static bool IsCarrier(BoundType type)
        => type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection && !TryPairLayer(type, out _, out _);

    // An abstract part, a carrier or an associated projection, whose instance's storage the body does not see (SPEC 8.15.1): a position it
    // is holds what reaches it, and a referent it is holds any part by value.
    private static bool Abstract(BoundType type) => type.IsAbstract && !TryPairLayer(type, out _, out _);

    // Whether an entry is a borrow's referent (SPEC 15.6.3): a shared or exclusive dereference, never a raw layer's (a raw layer is no
    // borrow; a pair's raw case states none).
    private static bool Dereference(in Hold entry)
        => entry.Step is HoldStep.Shared or HoldStep.Exclusive && (entry.Flags & HoldFlags.Raw) == 0;

    // Whether an entry is raw storage a value holds: the content a `raw{own}` layer addresses, which holds a value of any Type in the
    // fits (SPEC 5.7, 5.2: raw storage holds what is written there, a punned Place any punnable Type over its bytes). A raw layer stating no
    // Origin holds nothing (SPEC 15.6.4: no result or storage holds a value through it but at an owning raw layer's pointee).
    private static bool RawStorage(in Hold entry) => (entry.Flags & HoldFlags.Raw) != 0 && entry.Step == HoldStep.Own;

    // Through no shared layer (SPEC 5.2.1 condition 3: a pointer read past a shared layer has no write authority): the walk's one per-layer
    // predicate, whether the call may write past a layer of this step (VisitStep), Past's `written`.
    private static bool StepWrites(HoldStep step) => step != HoldStep.Shared;

    // R2's state below a layer: ReadOnly past one the walk does not write (StepWrites); None stays None (inside a `raw{own}` storage).
    private static RetentionUntie UntieBelow(RetentionUntie untie, bool written) => written || untie == RetentionUntie.None ? untie : RetentionUntie.ReadOnly;

    // An entry's step as the walk's predicates read it (VisitStep, Steps, Lent): an rc or arc handle's payload (HoldFlags.ReadOnly) Shared.
    private static HoldStep EntryStep(in Hold entry)
        => entry.Step is not (HoldStep.Shared or HoldStep.Exclusive) && (entry.Flags & HoldFlags.ReadOnly) != 0 ? HoldStep.Shared : entry.Step;

    // Whether OwnNodes names a Type by its own Origins alone (its named branch, after a carrier and a pair layer): its Origin or Origin
    // arguments.
    private static bool NamedByOwnOrigins(BoundType type) => type.Origin is not null || type.OriginArguments.Count != 0;

    // Begins a storage walk: no storage but the three fixed ones.
    private void BeginStorages()
    {
        this.storageTypes.Clear();
        this.storageTypes.AddRange([null, null, null]);
        this.storageOf.Clear();
        this.storageSeen.Clear();
        this.storageTargeted.Clear();
        this.storagePositions.Clear();
        this.storageBorrowed.Clear();
        this.storageTargets.Clear();
        this.storageBound.Clear();
        this.storageKept.Clear();
        this.storageOwn.Clear();
        this.storageHolds.Clear();
        this.storageHidden.Clear();
        this.storageStored.Clear();
        this.storageCarried.Clear();
        this.storageResultLeaves.Clear();
        this.storageResultSeen.Clear();
    }

    // The storage walk from input j's value (DECISIONS R4-M154): the value itself is the callee's, not storage; what its first exclusive
    // layers refer to is its root (Own), a borrowed input's referent among them. A Closure's call receiver's referent holds its environment
    // bindings as Fields where the receiver is exclusive (past a shared one the call writes nothing, SPEC 5.2.1): a `var` binding is a
    // position, a `let` binding never, and what an exclusive layer in either refers to lies past it (SPEC 15.8.2, DECISIONS R4-M148); the
    // receiver by the one test (ReceiverClosure), each binding by its component index.
    private void RootWalk(OriginPremiseEnvironment environment, BoundType input, BoundType? declared)
    {
        if (this.BorrowReferent(input, out var outer, out var exclusive) is { } referent && ReceiverClosure(outer, referent) is { } receiver)
        {
            this.ReceiverWalk(environment, receiver, exclusive, referent);
            return;
        }

        this.StorageWalk(environment, input, StorageAt.Output(-1, writable: false) with { Signature = declared });
    }

    // RootWalk's walk of a Closure literal's call receiver (`literal`, its Closure Type `env`; `exclusive`: the receiver is): past a shared
    // one nothing, past an exclusive one each environment binding (a `var` one a position), by its own Type (Signature, StorageAt); it reads
    // no receiver Origin ρ, so SPEC 15.5's census walks an unformed receiver by it (ReceiverOutputWalk).
    private void ReceiverWalk(OriginPremiseEnvironment environment, FunctionKoto literal, bool exclusive, BoundType env)
    {
        var (captures, bindings) = (ClosureDef.Of(literal)!.Captures, this.ClosureEnvironment(env));
        if (exclusive)
        {
            this.retentionHolders.Add((bindings, this.retentionViews.Instantiated.Cases)); // The receiver's referent: its environment, an Own root.
        }

        for (var i = 0; exclusive && i < bindings.Components.Count; i++)
        {
            var binding = StorageAt.Output(OwnStorage, captures[i].Environment.MutableCapture) with { Signature = bindings.Components[i] };
            this.StorageWalk(environment, this.RetentionType(bindings.Components[i]), binding);
        }
    }

    // The one walk (DECISIONS R4-M154, r2.3): a Type the walk visits, once per state it is in (StorageAt, the path's reduced prefix
    // included). Each visit emits to the fold its state names: the output fold its position where the call writes it (Position; an input's
    // also a hold, storageHolds) and what an abstract part hides (AbstractPositions; at no position the part, storageHidden), the input
    // fold its sources (Source), each once, at the state's first meeting. Then what the Type's
    // entries (Holdings) reach (Reach). An input fold's walk stops at the depth bound, so it enters a state by the bounded walks' rule
    // (Enters: again where it is met shallower; PLAN G571), reusing the node the first meeting's sources go through; an output's walk has
    // no bound, so its state counts depth 0 and is entered once.
    private void StorageWalk(OriginPremiseEnvironment environment, BoundType? type, StorageAt at)
    {
        var source = at.Source.Input >= 0;
        if (type is null)
        {
            return;
        }

        var holder = at.Holder is { } instance && type.CarriesRawOrigin && this.HoldsHolder(type) ? instance : null; // Where the entries read it.
        var visit = (at.Storage, at.Writable, at.Untie, at.NoAccess, at.Source with { Above = -1 }, type, at.Signature, holder); // The layer above is no part of the key.
        ref var seen = ref CollectionsMarshal.GetValueRefOrAddDefault(this.storageSeen, visit, out var met);
        if (!Enters(ref seen.Depth, ref met, source ? at.Depth : 0, StorageBound))
        {
            if (!met)
            {
                var past = this.BodyRun(type, at.Written, at.Holder, this.retentionViews.Instantiated, out _);
                if (!this.Asks(at, past))
                {
                    this.storageSeen.Remove(visit); // Past the bound, asking nothing (Asks): no state.
                }

                this.retentionHeld.RemoveRange(past.Start, past.End - past.Start);
            }

            return;
        }

        var layer = met ? seen.Layer : -1; // `seen` is read no more: the walk below inserts.
        var (named, bound) = (false, this.Parametric(at.Signature));
        var run = this.BodyRun(type, at.Written, at.Holder, this.retentionViews.Instantiated, out var complete);
        this.retentionLimit |= !complete && at.Storage != NoStorage;
        var step = this.VisitStep(type, run); // Once per visit, before the position: Position, Reach and RawReach read it.
        var reads = at.Targets >= 0 ? this.Reads(type, run) : PositionReads.Any;
        var whole = this.Whole(at.Storage);
        if (at.Targets >= 0)
        {
            named = this.Position(environment, type, at, step, reads);
            if (!whole && !bound)
            {
                this.storageHolds.Add((new(type, at.Written, at.Holder, at.Signature), at.Storage)); // A hidden binding's layers add no reach (SPEC 15.6.4).
            }

            // The root of a binding of the callee's kept Type in this storage; in the result's, where the result holds it by value or a
            // node names it (ResultLeaves: past its own borrow or raw layer the result lends a referent or pointee, K2).
            if (bound && !at.Bound && (named || !whole || this.storageResultSeen.ContainsKey(type)))
            {
                this.storageBound.Add((at.Storage, at.Signature!, type));
            }
        }

        // What an abstract part hides is storage the call may write wherever an input's walk meets the part (HiddenWritable), whether the
        // part is a position or the callee's own value (a by-value input's part): its binding may hold an exclusive reference with Origins
        // of its own (SPEC 15.6.4 route 2; PLAN G963, DECISIONS BU-225). So the Abstract storage's positions; at a position the hold above
        // fills it with what a value stored there brings, elsewhere the part takes rule 3's fill alone (storageHidden): its own value is
        // not written. A part that the use's premises make Copy hides none (CopyPart).
        var hides = this.HiddenWritable(at) && Abstract(type) && !this.CopyPart(type, this.retentionWriter!);
        if (hides)
        {
            this.AbstractPositions(environment, type);
        }

        if (hides && at.Targets < 0)
        {
            this.storageHidden.Add(type);
        }

        if (bound && !at.Bound && !whole)
        {
            this.storageKept.Add(at.Signature!); // Entered at any position, written or not (a by-value input's part included).
        }

        at = at with { Bound = bound, Source = at.Source with { Shared = at.Source.Shared || (source && this.Steps(run, HoldStep.Shared)) } };

        if (at.Targets >= 0 && !named && this.Leaf(type, run) && (!whole || this.storageResultLeaves.Contains(type)))
        {
            this.storagePositions.Add((at.Storage, -1, type, at.Signature, RetentionUntie.None, reads, at.NoAccess)); // A part that names no Origin (PLAN G935 R1.2).
        }

        if (source && !met)
        {
            layer = this.Source(environment, type, at, run);
            this.storageSeen[visit] = (at.Depth, layer);
        }

        this.Reach(environment, type, at, run, step, layer);
        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
    }

    // Whether the premises of the use supply Copy for an abstract part (SPEC 3.5, 15.6.4 route 2; PLAN G2560). In a Copy value every exclusive
    // layer lies below a shared borrow, through which nothing is written, or past a raw layer, which adds no reach, so the part reaches no
    // storage that a call may write; its own slot stays a position. Asked of the part itself, never of the Type that carries it (a carrier
    // that is Copy may have a projection that is not). An abstract part is Copy only by a premise, so its rows alone are read (FirstRows): no
    // Type is formed, and a limit they were cut at leaves the part as it was. The premises are those of the scope that wrote the part
    // (an instance's: retentionWriter), so a callable gives one answer where it is called and where it is handed.
    private bool CopyPart(BoundType part, BindingScope scope)
    {
        var classes = this.FirstRows(part, scope, this.retentionCopyRows);
        var copy = this.RowsRefine(this.retentionCopyRows, this.Library.Copy, scope, classes);
        this.retentionCopyRows.Clear();
        return copy;
    }

    // What a Type's entries reach, by the first: a pair layer's one reading, until U3b reads its cases (G416 D2); what a borrow refers to
    // and, for the output fold, an rc or arc handle (Past, written where the layer's step, VisitStep's, StepWrites: a shared layer, its
    // payload no position); what a raw layer reaches as RawReach reads it (a `raw{own}` layer's content, in both folds); its parts held
    // by value (Parts; in the input fold an rc or arc payload's too, an own step, SPEC 15.6.2, 15.6.4; PLAN G2082); an abstract part or a
    // callable, nothing.
    private void Reach(OriginPremiseEnvironment environment, BoundType type, StorageAt at, HeldRange run, HoldStep step, int layer)
    {
        var below = at with { Written = null, Holder = null, Depth = at.Depth + 1, Signature = null };
        if (TryPairLayer(type, out _, out var target))
        {
            var written = this.SignaturePast(at.Signature, type, default);
            this.Borrowed(this.Past(environment, target, at.Targets, StepWrites(step), layer, below with { Signature = written }));
            if (at.Source.Input >= 0 && this.Referent(run, out _) is null)
            {
                this.Parts(environment, type, at, run); // A pair layer admitting no borrow holds its target by value in its owning cases.
            }

            return;
        }

        if (run.Start == run.End)
        {
            return;
        }

        var first = this.retentionHeld[run.Start];
        if ((first.Flags & HoldFlags.Raw) != 0)
        {
            this.RawReach(environment, type, at, run, step);
        }
        else if (first.Step is HoldStep.Shared or HoldStep.Exclusive)
        {
            var written = this.SignaturePast(at.Signature, type, first);
            this.Borrowed(this.Past(environment, first.Part!, at.Targets, StepWrites(step), layer, below with { Signature = written }));
        }
        else if ((first.Flags & HoldFlags.ReadOnly) != 0 && at.Source.Input < 0)
        {
            this.Past(environment, first.Part!, at.Targets, StepWrites(step), layer: -1, below with { Signature = this.SignaturePast(at.Signature, type, first) });
        }
        else if (first.Step is not (HoldStep.Abstract or HoldStep.Erased))
        {
            this.Parts(environment, type, at, run);
        }
    }

    // The step of a Type's own layer (SPEC 5.2.1 condition 3, 5.7; DECISIONS BU-278), evaluated once per visit (StorageWalk; `run`, its
    // entries) for the position's untie and what the walk goes past it to (Position, Reach, RawReach): a pair layer's is Exclusive where it
    // is invariant (admits an exclusive case), else Shared; a raw layer's its entry's (StepOf); an rc or arc handle's Shared (EntryStep);
    // any other Type's its first entry's (a borrow's Shared or Exclusive), Inline where it has none.
    private HoldStep VisitStep(BoundType type, HeldRange run)
    {
        if (TryPairLayer(type, out _, out _))
        {
            return IsInvariantLayer(type, this, null, default) ? HoldStep.Exclusive : HoldStep.Shared;
        }

        if (run.Start == run.End)
        {
            return HoldStep.Inline;
        }

        var first = this.retentionHeld[run.Start];
        return (first.Flags & HoldFlags.Raw) != 0 ? first.Step : EntryStep(first);
    }

    // A raw layer, by its entry's step (`step`, VisitStep's; SPEC 5.2.1 condition 3, 5.7), which its holding instance decides wherever the
    // walk meets it (SPEC 5.7's positions: a Field, a Tuple or fixed-array element there, a Case payload; 15.6.4 "a Tuple element, an
    // Option payload, a Field or a Type argument included"; PLAN G583; the walk meets the layers a value holds at its own address by
    // ByValue, as OwnLayers lists them). Past a `raw{own}` layer (Own) its content, stored content of the holding value (SPEC 5.7,
    // 15.3.5), a part the holder holds by value beside the layer, so at the layer's own depth: for the output fold what it admits
    // (Admitted); for the input fold each Type it states, in the holder's state (OwnContent). Past any other (Address, a layer stating no
    // Origin) neither fold walks anything: it is no borrow, so what lies past it, a raw argument's pointee included, is no storage of the
    // output and no source (SPEC 15.6.4: "a raw argument retains nothing, however many raw layers it has").
    private void RawReach(OriginPremiseEnvironment environment, BoundType type, StorageAt at, HeldRange run, HoldStep step)
    {
        if (step != HoldStep.Own)
        {
            return;
        }

        var signature = this.SignaturePast(at.Signature, type, this.retentionHeld[run.Start]);
        var below = at with { Written = null, Holder = null, Signature = signature };
        if (at.Storage == NoStorage)
        {
            this.OwnContent(environment, run, below with { Signature = null });
            return;
        }

        this.Admitted(environment, run, below);
    }

    // A `raw{own}` layer's content (row 13's entries) for the input fold: each Type it states, read as a part the holder holds by value
    // in the holder's state (SPEC 5.7: stored content of the holding value; 15.6.4 "a part it holds by value"), whatever position of the
    // holder the layer is at. The AnyOf entry states no Type.
    private void OwnContent(OriginPremiseEnvironment environment, HeldRange run, StorageAt at)
    {
        for (var i = run.Start; i < run.End; i++)
        {
            this.StorageWalk(environment, this.retentionHeld[i].Part, at);
        }
    }

    // What a `raw{own}` layer of a stored part admits (row 13's entries, SPEC 5.2.1 Calls, 15.6.4), for the output fold: its pointee and each
    // Type it states in the same storage; an AnyOf entry, the write fact: any value at each Origin argument's node (a position of no Type), in the
    // Abstract storage, what such a value may refer to, wherever the walk meets the layer (HiddenWritable), and in the same storage where
    // the walk writes it (a by-value holder's own content is the callee's; PLAN G963), inside the holder's own storage, so in untie None (R1:
    // the holder's own content unties no result; O-529 (a)). The input fold reads that content as parts the holder holds by value
    // (OwnContent).
    private void Admitted(OriginPremiseEnvironment environment, HeldRange run, StorageAt at)
    {
        at = at with { Untie = RetentionUntie.None };
        for (var i = run.Start; i < run.End; i++)
        {
            if (this.retentionHeld[i].Holds != HoldContent.AnyOf)
            {
                this.StorageWalk(environment, this.retentionHeld[i].Part, i == run.Start ? at : at with { Signature = Below(at.Signature, null) });
                continue;
            }

            var arguments = this.HiddenWritable(at) ? AnyOfOrigins(this.retentionHeld[i].Holder!) : [];
            for (var j = 0; j < arguments.Count; j++)
            {
                var node = this.PremiseNode(environment, arguments[j]);
                this.storagePositions.Add((AbstractStorage, node, null, null, RetentionUntie.None, PositionReads.Any, at.NoAccess));
                this.storageTargets.Add((AbstractStorage, node, null, null, PositionReads.Any));
                if (at.Targets >= 0)
                {
                    this.storagePositions.Add((at.Storage, node, null, null, RetentionUntie.None, PositionReads.Any, at.NoAccess)); // The holder's own content: the callee's own where it is (PLAN G963).
                    this.storageTargets.Add((at.Storage, node, null, at.Signature, PositionReads.Any));
                }
            }
        }
    }

    // What a layer refers to. For the output fold: the storage past it where the call may write through it (the root from before the
    // root), and a whole storage's own past any layer (Whole: a value carries its whole Type); else, below a position (`targets`, its storage;
    // -1 below none), what a value stored there brings, whose parts StoredWalk walks. For the input fold: what a source goes through the
    // layer to (Through, `layer` its node, -1 for none). The storage it walks past the layer, -1 for none.
    private int Past(OriginPremiseEnvironment environment, BoundType referent, int targets, bool written, int layer, StorageAt at)
    {
        var past = -1;
        var whole = this.Whole(at.Storage);
        if (at.Storage != NoStorage && (written || whole))
        {
            past = at.Storage switch
            {
                _ when whole => at.Storage,
                < 0 => OwnStorage,
                _ => this.StorageOf(this.Parametric(at.Signature) ? at.Signature! : referent), // The callee's kept T: its own entry (PLAN G935 R1.2).
            };
            if (at.Storage < 0)
            {
                this.retentionHolders.Add((referent, this.retentionViews.Instantiated.Cases)); // An Own root: the storages past its exclusive layers lie inside it.
                this.storageOwn.Add(this.types.Erase(this.Parametric(at.Signature) ? at.Signature! : referent)); // Named as a Reached storage.
            }

            this.StorageWalk(environment, referent, at with { Storage = past, Writable = true, Untie = UntieBelow(at.Untie, written), NoAccess = at.NoAccess || !written });
        }
        else if (targets >= 0)
        {
            this.Targets(environment, referent, targets, at.Signature, PositionReads.Any);
            this.storageStored.Add((referent, at));
        }

        this.Through(environment, referent, layer, at);
        return past;
    }

    // What the values that a call stores at an output's positions carry past their shared layers (storageStored), for the rows alone
    // (RetentionRows; PLAN G2641): per storage that holds one, a storage of its own, read as the result's is (Whole), since a stored value
    // carries its whole Type as a result does (SPEC 15.6.4); Storages joins it into the slot's (JoinCarried). SPEC 15.5's rows need none: they
    // ask what is lent exclusively, and past a shared layer nothing is.
    private void StoredWalk(OriginPremiseEnvironment environment)
    {
        foreach (var stored in this.storageStored)
        {
            var at = stored.At;
            if (!this.storageCarried.Exists(x => x.Slot == at.Storage))
            {
                this.storageCarried.Add((at.Storage, this.storageTypes.Count));
                this.storageTypes.Add(null);
            }

            this.StorageWalk(environment, stored.Referent, at with { Storage = this.storageCarried.Find(x => x.Slot == at.Storage).Carried, NoAccess = true });
        }
    }

    // Whether a storage is what a value carries, past every layer of its Type, and none of it storage that the call writes: the result's, or
    // what the values stored in a slot carry (StoredWalk; the one storage of no Type past the fixed ones).
    private bool Whole(int storage) => storage == ResultStorage || (storage > ResultStorage && this.storageTypes[storage] is null);

    // Whether what a part hides (an abstract part's storage, what a value an AnyOf content holds may refer to) is storage the call may
    // write: in every state of an output's walk from a storage the call writes (an input's, or the result's walked as an Own root,
    // ResultWrites, kept for its Limit and `deep` reads alone until the main result walk publishes every bound root of the result:
    // PLAN open issue, F's RC-F18 item 2), which meets none past a shared layer, whether or not the part is a position (SPEC 15.6.4 route 2;
    // PLAN G963, DECISIONS BU-225); never in a whole storage's walk (Whole) or an input fold's. The atom walk states the same condition
    // (RetentionAtom.HiddenWritable), and a handed callable's write test reads it per layer (HiddenWritableBelow, WriteWalk).
    private bool HiddenWritable(in StorageAt at) => at.Storage != NoStorage && !this.Whole(at.Storage);

    // A value's parts held by value (StorageWalk; `run`, its entries; HeldByValue, which meets an rc or arc payload in the input fold only,
    // Reach), walked in the same state with the Type each part's declaration writes there and the instance holding it; a Type argument,
    // which has no address (a Loan entry), brings the output fold only targets. A `raw{own}` layer among them, or in a Tuple or fixed
    // array among them, is walked as any part, its content read past it (RawReach).
    private void Parts(OriginPremiseEnvironment environment, BoundType type, StorageAt at, HeldRange run)
    {
        var declared = this.DeclaredRun(at.Signature, type, run, this.retentionViews.Kept);
        for (var i = run.Start; i < run.End; i++)
        {
            var part = this.retentionHeld[i];
            if (this.HeldByValue(type, part))
            {
                var signature = this.DeclaredPart(at.Signature, declared, run, i);
                var holder = type.Kind == BoundTypeKind.Closure ? at.Holder : part.Holder; // A binding lies in the storage holding the Closure.
                var below = at with
                {
                    Written = part.Written, Holder = holder, Depth = at.Depth + 1, Signature = signature, NoAccess = at.NoAccess || part.Step == HoldStep.Loan,
                };
                if (at.Storage > ResultStorage && !this.Whole(at.Storage) && this.Parametric(signature) && !this.Parametric(at.Signature))
                {
                    below = below with { Storage = this.StorageOf(signature!) }; // The T part of a mixed storage: its own entry (PLAN G935 R1.2).
                }

                this.StorageWalk(environment, part.Part, below);
            }
            else if (part.Step == HoldStep.Loan && part.Part is { } argument)
            {
                var held = this.HeldRun(argument, null, null, this.retentionViews.Instantiated, out _);
                var reads = this.LayerReads(held);
                this.retentionHeld.RemoveRange(held.Start, held.End - held.Start);
                this.Targets(environment, argument, at.Targets, at.Signature, reads);
            }
        }

        this.retentionHeld.RemoveRange(declared.Start, declared.End - declared.Start);
    }

    // A position: its Value tests, one per node naming the Type's own layer or its Origin arguments (an abstract part's carrier node), each
    // with the Type its fit reads (the position's own; SPEC 5.7: a `raw{own}` layer reads as itself, what it admits being its entries')
    // and the walked signature's declared Type there, and its own Origins as targets; whether a node names it. The storage an abstract part hides is the visit's (StorageWalk). A position in the binding of the callee's kept abstract
    // Type (Hides) is tested in the callee's terms (Binding.Retention.Rows.cs, Storages), so it has no target: the binding's Origins are
    // the caller's. Each test is with its untie (the visit's state lowered by the layer's step, where OwnNodes says the node's value states
    // a non-static Origin that is bound; DECISIONS BU-278), and with what it holds of a read (`reads`, Reads), which its targets carry.
    private bool Position(OriginPremiseEnvironment environment, BoundType type, in StorageAt at, HoldStep step, PositionReads reads)
    {
        var named = false;
        var untie = UntieBelow(at.Untie, StepWrites(step));
        foreach (var (node, states) in this.OwnNodes(environment, type))
        {
            // A top Origin (IsTop) is tied; an Unbound one states nothing, in both of its cases: a failed part's (R4-M118), which states no
            // Origin, so it has no untie (DECISIONS BU-36), and a deferred result-default slot's that Final proved (R7-M92), which SPEC
            // 15.4.3 rule 4 completes to `static`, so it unties nothing either.
            var position = states && !(environment.Closure.Origin(node) is { } stated && (stated.Kind == OriginKind.Unbound || IsTop(stated))) ? untie : RetentionUntie.None;
            this.storagePositions.Add((at.Storage, node, type, at.Signature, position, reads, at.NoAccess));
            named = true;
            this.storageTargets.Add((at.Storage, node, type, at.Signature, reads));
        }

        this.Targets(environment, type, at.Storage, at.Signature, reads);
        return named;
    }

    // What a position holds of what a read through an input carries (Content; SPEC 15.6.4: "A result's Origin alone makes it retain
    // neither an argument's Loan nor a Loan that a read through the argument carries", the owner's O-843 (A); PLAN G2347): a part that
    // holds parts by value, no layer, holds by them alone (Parts: what its Origins name lies in its parts, and an Origin no part states
    // holds nothing), its targets naming its Origins for R's Origin test alone (MayRetain); a borrow layer exclusive in every admitted
    // case (Steps) what an exclusive borrow can be (Exclusive: Binding.Lends); any other position, a layer, a leaf or what no Type states,
    // what any read gives (Any).
    private PositionReads Reads(BoundType type, HeldRange run)
        => !TryPairLayer(type, out _, out _) && !this.Leaf(type, run) ? PositionReads.Parts : this.LayerReads(run);

    // A Type's class by its own layer alone (`run`, its entries), where no walk enters its parts as positions of the storage: a Type argument,
    // which has no address (Parts), and the root of a kept abstract Type's binding read in the callee's terms (HiddenKinds); Parts there
    // would leave its Origins to parts that nothing decides (Weak<S>'s S, a Contract's Type arguments).
    private PositionReads LayerReads(HeldRange run) => this.Steps(run, HoldStep.Exclusive) ? PositionReads.Exclusive : PositionReads.Any;

    // Whether a Type holds no part by value (ByValue), so a position of it names no Origin of a part below (PLAN G935 R1.2: an aggregate
    // held by value is its parts' positions).
    private bool Leaf(BoundType type, HeldRange run)
    {
        for (var i = run.Start; i < run.End; i++)
        {
            if (this.ByValue(type, this.retentionHeld[i]))
            {
                return false;
            }
        }

        return true;
    }

    // Whether a position lies in the binding of the called function's own abstract Type that the call reads in the callee's terms (PLAN
    // G935; the owner's O-353 (a), O-360 (a)): a kept abstract Type (Hides, BU-202) of a callee whose rows its declared signature gives,
    // every callee but a published transfer operation, whose rows SPEC states and the identity-keyed table holds (TransferKey; 15.6.4,
    // 4.9.6).
    private bool Parametric(BoundType? signature)
        => this.retentionParametric && OwnAbstract(signature) is { } function && ReferenceEquals(function, this.retentionCallee);

    // The Types the result holds by value that hold no part by value (R's node-less positions in the result; PLAN G935, K2): the result
    // holds an input's own value only by value (SPEC 15.6.4), never past its own borrow or raw layer, whose referent or pointee it lends.
    // It serves the result's output walk, which has no bound (StorageWalk), so it has none either: each Type once (G408B-3 Finding 2).
    private void ResultLeaves(BoundType? type)
    {
        if (type is null || !this.storageResultSeen.TryAdd(type, 0))
        {
            return;
        }

        var run = this.BodyRun(type, null, null, this.retentionViews.Instantiated, out _);
        var leaf = true;
        for (var i = run.Start; i < run.End; i++)
        {
            if (this.ByValue(type, this.retentionHeld[i]))
            {
                leaf = false;
                this.ResultLeaves(this.retentionHeld[i].Part);
            }
        }

        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        if (leaf)
        {
            this.storageResultLeaves.Add(type);
        }
    }

    // Marks a storage entered past a borrow or pair layer (Past's answer, -1: none): R's exclusion (SPEC 15.6.4: storage written through a
    // raw layer an input holds never retains that input's own value) holds only for storage entered past raw layers alone.
    private void Borrowed(int past)
    {
        if (past >= 0)
        {
            this.storageBorrowed.Add(past);
        }
    }

    // The storage an abstract part hides (the Abstract one), a position per part that names it (HiddenParts) at that part's ReachedNode,
    // which only an erased writer of the part or a projection's own sources reach (AddErasedRelations, ReachedNode; DECISIONS R4-M154,
    // Revision 3).
    private void AbstractPositions(OriginPremiseEnvironment environment, BoundType position)
    {
        var start = this.retentionHides.Count;
        this.HiddenParts(position);
        for (var i = start; i < this.retentionHides.Count; i++)
        {
            var node = this.ReachedNode(environment, this.retentionHides[i]);
            this.storagePositions.Add((AbstractStorage, node, position, null, RetentionUntie.None, PositionReads.Any, false));
            this.storageTargets.Add((AbstractStorage, node, null, null, PositionReads.Any));
        }

        this.retentionHides.RemoveRange(start, this.retentionHides.Count - start);
    }

    // The parts that name what an abstract part hides, onto retentionHides: a carrier, or an associated projection with Origin arguments,
    // whose storage is its own (ReachedNode); of any other (a projection without, a pair layer), those of its components.
    private void HiddenParts(BoundType? type)
    {
        if (type is null)
        {
            return;
        }

        if (IsCarrier(type) || type is { Kind: BoundTypeKind.AssociatedProjection, OriginArguments.Count: > 0 })
        {
            this.retentionHides.Add(type);
            return;
        }

        if (TryPairLayer(type, out _, out var target))
        {
            this.HiddenParts(target);
            return;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.HiddenParts(this.RetentionType(type.Components[i]));
        }
    }

    // The ReachedNodes of what a value of a Type hides at any part its walk meets through no shared layer (the Abstract positions an
    // input's storage of that Type has), into `nodes`: what a handed callable's result lends (LendRelations); before the rows' walks, each
    // of which begins its own storages, under the result's site.
    private void HiddenNodes(OriginPremiseEnvironment environment, BoundType type, List<int> nodes)
    {
        nodes.Clear();
        if (!type.HasAbstractPart)
        {
            return;
        }

        this.BeginStorages();
        var site = this.OpenRetentionSite(this.retentionCallee, -1);
        this.StorageWalk(environment, type, StorageAt.Output(OwnStorage, writable: true));
        this.Restore(site);
        foreach (var (storage, node, part, _, _, _, _) in this.storagePositions)
        {
            if (storage == AbstractStorage && part is not null)
            {
                nodes.Add(node);
            }
        }
    }

    // The nodes naming a Type's own value, which a Value test closes from (Position) or a source is named by (Source): an abstract part's
    // carriers (its base's, for an associated projection) and Origin arguments; a pair layer's slot; a layer's Origin and a nominal Type's
    // Origin arguments; else, for a value with none of its own (a Tuple, a handle, a callable), every Origin occurrence's, a callable's
    // per-call ones aside, up to the layers it holds (whose own Origins name them); a layer stating none names nothing (a destruction's
    // receiver, which no caller names). And per node whether the value states that Origin (R1): a carrier's, a slot's and a layer's own
    // Origin do; a nominal's Origin arguments and an aggregate's occurrences do not, a callable's or an abstract part's occurrences do.
    private List<(int Node, bool States)> OwnNodes(OriginPremiseEnvironment environment, BoundType type)
    {
        var nodes = this.retentionOwnNodes;
        nodes.Clear();
        if (IsCarrier(type))
        {
            nodes.Add((this.CarrierNode(environment, type), true));
            return nodes;
        }

        if (TryPairLayer(type, out _, out _))
        {
            if (this.OuterOrigin(type) is { } slot)
            {
                nodes.Add((this.PremiseNode(environment, slot), true));
            }

            return nodes;
        }

        if (type.Origin is { } origin)
        {
            nodes.Add((this.PremiseNode(environment, origin), true));
        }

        for (var i = 0; i < type.OriginArguments.Count; i++)
        {
            var argument = type.OriginArguments[i];
            nodes.Add((this.PremiseNode(environment, argument), false));
        }

        if ((!NamedByOwnOrigins(type) && !this.Refers(type)) || Abstract(type))
        {
            var occurrences = this.retentionOccurrences;
            occurrences.Clear();
            this.retentionOccurred.Clear();
            this.OwnOccurrences(environment, type, occurrences, callable: false);
            var states = IsCallable(type) || Abstract(type);
            foreach (var node in occurrences)
            {
                nodes.Add((node, states));
            }
        }

        return nodes;
    }

    // Whether every node naming a Type's own value (OwnNodes) outlives a position's Origin by its closure (a layer that lends, Lends;
    // what stands at a place, StandingBound).
    private bool Lasts(OriginPremiseEnvironment environment, BoundType own, int[] marks, int stamp)
    {
        foreach (var (node, _) in this.OwnNodes(environment, own))
        {
            if (!environment.Closure.Outlives(node, marks, stamp))
            {
                return false;
            }
        }

        return true;
    }

    // O-889 (A'), until PLAN G2415 (the crossing bound read as the pointee's OwnedOrigins): whether a crossing's pointee is a nominal Type
    // OwnNodes names by its Origin arguments whose Type arguments hold an abstract part or an Origin other than those and `static`, which
    // OwnedOrigins counts (SPEC 15.2.3), or a pair layer, which OwnNodes names by its slot, whose target is such a Type argument and which
    // admits a non-borrow case (no well-formedness binds one, 15.6.1; a raw case is U3b's unstepped one). A borrow layer is not one: its
    // well-formedness makes its referent's Origins outlive its own, as OwnOccurrences reads it. Lent's crossing step reads it.
    private bool OwnNodesOmit(BoundType type)
    {
        if (TryPairLayer(type, out _, out var target))
        {
            return (this.LayerAdmitted(type) & ~SemanticsMask.Borrow) != 0 && Beyond(target, type);
        }

        var named = type.Kind is BoundTypeKind.Nominal or BoundTypeKind.Constructed && NamedByOwnOrigins(type);
        for (var i = 0; named && i < type.Components.Count; i++)
        {
            if (Beyond(type.Components[i], type))
            {
                return true;
            }
        }

        return false;

        // Whether a Type argument holds an abstract part or an Origin other than the Type's own and `static`.
        static bool Beyond(BoundType part, BoundType type)
        {
            if (part.HasAbstractPart || (part.CarriesOrigin && part.Origin is { } origin && Other(type, origin)))
            {
                return true;
            }

            for (var i = 0; part.CarriesOrigin && i < part.OriginArguments.Count; i++)
            {
                if (Other(type, part.OriginArguments[i]))
                {
                    return true;
                }
            }

            for (var i = 0; part.CarriesOrigin && i < part.Components.Count; i++)
            {
                if (Beyond(part.Components[i], type))
                {
                    return true;
                }
            }

            return false;
        }

        static bool Other(BoundType type, BoundOrigin origin)
            => !IsTop(origin) && !ReferenceEquals(type.Origin, origin) && !type.OriginArguments.Contains(origin);
    }

    // What a value stored at a position brings past a layer it does not write through: every Origin occurrence's node (Occurrences), each
    // Type once per storage and `reads`, the position's (Reads; a Type argument's by its layer, LayerReads; Any past a layer), with the
    // Type, which KeepsRead reads at an exclusive one.
    private void Targets(OriginPremiseEnvironment environment, BoundType? type, int storage, BoundType? signature, PositionReads reads)
    {
        if (type is null || storage < 0 || !this.storageTargeted.Add((storage, type, signature, reads)))
        {
            return;
        }

        var nodes = this.retentionOccurrences;
        nodes.Clear();
        this.retentionOccurred.Clear();
        this.Occurrences(environment, type, nodes, callable: false);
        foreach (var node in nodes)
        {
            this.storageTargets.Add((storage, node, type, signature, reads));
        }
    }

    // Every Origin occurrence's node of a Type into `nodes` (Named), its parts' too, each Type once.
    private void Occurrences(OriginPremiseEnvironment environment, BoundType? type, List<int> nodes, bool callable)
    {
        if (!this.Named(environment, type, nodes, ref callable))
        {
            return;
        }

        if (TryPairLayer(type!, out _, out var target))
        {
            this.Occurrences(environment, target, nodes, callable);
            return;
        }

        for (var i = 0; i < type!.Components.Count; i++)
        {
            var part = this.RetentionType(type!.Components[i]);
            this.Occurrences(environment, part, nodes, callable);
        }
    }

    // As Occurrences, not below a borrow layer or a raw layer stating a borrow's Origin, and a pair layer that may be a borrow naming its
    // slot instead (a Type's own value, OwnNodes).
    private void OwnOccurrences(OriginPremiseEnvironment environment, BoundType? type, List<int> nodes, bool callable)
    {
        if (type is not null && TryPairLayer(type, out _, out var target) && (this.LayerAdmitted(type) & SemanticsMask.Borrow) != 0)
        {
            if (this.retentionOccurred.Add((type, callable)) && this.OuterOrigin(type) is { } slot)
            {
                nodes.Add(this.PremiseNode(environment, slot));
            }

            return;
        }

        if (!this.Named(environment, type, nodes, ref callable) || this.Refers(type!))
        {
            return;
        }

        if (TryPairLayer(type!, out _, out target))
        {
            this.OwnOccurrences(environment, target, nodes, callable);
            return;
        }

        for (var i = 0; i < type!.Components.Count; i++)
        {
            var part = this.RetentionType(type!.Components[i]);
            this.OwnOccurrences(environment, part, nodes, callable);
        }
    }

    // The nodes a Type itself names, into `nodes`: a carrier's node, else its own Origin (a callable's per-call Origins aside, `callable`:
    // they belong to no value of it, SPEC 15.3.4) and its Origin arguments; false where the walk met it before or it is a carrier, whose
    // parts it skips.
    private bool Named(OriginPremiseEnvironment environment, BoundType? type, List<int> nodes, ref bool callable)
    {
        if (type is null || !this.retentionOccurred.Add((type, callable)))
        {
            return false;
        }

        callable |= IsCallable(type);
        if (IsCarrier(type))
        {
            nodes.Add(this.CarrierNode(environment, type));
            return false;
        }

        if (type.Origin is { } origin && !(callable && origin is { Kind: OriginKind.Input, Binder: FunctionTypeKoto }))
        {
            nodes.Add(this.PremiseNode(environment, origin));
        }

        for (var i = 0; i < type.OriginArguments.Count; i++)
        {
            var argument = type.OriginArguments[i];
            nodes.Add(this.PremiseNode(environment, argument));
        }

        return true;
    }

    // Whether a value of a Type only refers to what it reaches, so its own value has no parts: every entry a dereference (a pair layer
    // admitting only borrows, a Slice or a UniqSlice).
    private bool Refers(BoundType type)
    {
        var run = this.HeldRun(type, null, null, this.retentionViews.Instantiated, out _);
        var refers = run.End > run.Start;
        for (var i = run.Start; refers && i < run.End; i++)
        {
            refers = Dereference(this.retentionHeld[i]);
        }

        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        return refers;
    }

    // What a run's layer refers to, through which a borrow of it is formed (SPEC 15.6.3; a raw layer stating an Origin retains as the borrow
    // that Origin belongs to would, SPEC 5.7), and whether it is exclusive (invariant in its referent, SPEC 15.3.5: a pair layer by any
    // admitted case); null for any other. The entry, which Holds reads as its question; a pair layer's is its first, Owned where the object
    // of any admitted case may be a derived one (HoldContent.Owned).
    private Hold? Referent(HeldRange run, out bool exclusive)
    {
        Hold? referent = null;
        var (invariant, derived) = (false, false);
        for (var i = run.Start; i < run.End; i++)
        {
            var entry = this.retentionHeld[i];
            referent ??= Dereference(entry) && entry.Part is not null ? entry : null;
            derived |= Dereference(entry) && entry.Holds == HoldContent.Owned;
            invariant |= entry.Step == HoldStep.Exclusive || (entry.Flags & HoldFlags.Raw) != 0 || entry is { Step: HoldStep.Own, Flags: HoldFlags.None };
        }

        exclusive = referent is not null && invariant;
        return derived && referent is { } first ? first with { Holds = HoldContent.Owned } : referent;
    }

    // Referent of a Type's own layer, read in `view`: null for a Type with no borrow layer and for a referent Binding did not bind.
    private Hold? BorrowLayer(BoundType type, RetentionView view, out bool exclusive)
    {
        var run = this.BodyRun(type, null, null, view, out _);
        var layer = this.Referent(run, out exclusive);
        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        return layer;
    }

    // Whether a run's layer is of one step in every admitted case (SPEC 8.1.1, 15.5), the step EntryStep reads: Exclusive an exclusive
    // borrow; Shared a shared borrow or an rc or arc handle, past which only reads and shared borrows are possible (SPEC 15.6.2, 15.6.4).
    // A raw case is neither: a raw layer is no borrow here (SPEC 15.6.4) and no shared layer (15.6.2).
    private bool Steps(HeldRange run, HoldStep step)
    {
        var steps = run.End > run.Start;
        for (var i = run.Start; steps && i < run.End; i++)
        {
            steps = (this.retentionHeld[i].Flags & HoldFlags.Raw) == 0 && EntryStep(this.retentionHeld[i]) == step;
        }

        return steps;
    }

    // The storage past an exclusive layer whose contract Type is `referent`, one per Type.
    private int StorageOf(BoundType referent)
    {
        if (!this.storageOf.TryGetValue(referent, out var storage))
        {
            storage = this.storageTypes.Count;
            this.storageTypes.Add(referent);
            this.storageOf.Add(referent, storage);
        }

        return storage;
    }

    // A carrier's node, an abstract part's hidden Origins (AtomNode's).
    private int CarrierNode(OriginPremiseEnvironment environment, BoundType carrier)
        => this.AtomNode(environment, new(CallRetention.ResultOutput, null, Writable: false, null, carrier, null));

    // The producer of every retention walk's entries: a Type's entries (Holdings) as a run on retentionHeld, a stack: its caller reads it
    // and removes it, each entry read in `view` (ViewEntries). At Binding's Limit, none, and false:
    // the verdict of a struct's or enum's storage is asked here, its one reader (PLAN G1854). Pure in its parameters: it reads no
    // retentionViews and sets no retentionLimit.
    private HeldRange HeldRun(BoundType type, BoundType? written, BoundType? holder, RetentionView view, out bool complete)
    {
        var start = this.retentionHeld.Count;
        complete = !this.Holdings(type, written, holder, this.retentionHeld) || this.Readable(type, this.PrepareTypeStorage(type));
        this.retentionHeld.RemoveRange(start, complete ? 0 : this.retentionHeld.Count - start);
        this.ViewEntries(start, view);
        return new(start, this.retentionHeld.Count);
    }

    // HeldRun of a declared Type in `view`, and where it is abstract each form a body of the view can give its value (PremiseForms: a
    // deep or an Origin-bound identity View does not show), as a part at its own address: a body that makes `T` an `(E, i32)` stores the E
    // (SPEC 15.6.4 "a part it holds by value"). Read by the walks that judge a kept Type (Parts, WriteWalk, InForm), Parts serving
    // Compose's links too.
    private HeldRange FormRun(BoundType type, RetentionView view, out bool complete)
    {
        var run = this.HeldRun(type, null, null, view, out complete);
        if (view.Premises is { } premises)
        {
            this.PremiseForms(type, premises, this.retentionPremiseForms);
            foreach (var form in this.retentionPremiseForms)
            {
                this.retentionHeld.Add(new(form, HoldStep.Inline, HoldContent.Its, default, null, null));
            }

            this.retentionPremiseForms.Clear();
        }

        return new(run.Start, this.retentionHeld.Count);
    }

    // HeldRun of a value a contract reads as its body sees it (BodySees); a Closure whose environment does not substitute is the Limit.
    private HeldRange BodyRun(BoundType type, BoundType? written, BoundType? holder, RetentionView view, out bool complete)
    {
        var sees = this.BodySees(type);
        this.retentionLimit |= sees is null;
        return this.HeldRun(sees ?? type, written, holder, view, out complete);
    }

    // HeldRun's sibling over a struct's or enum's stored entries (StoredHoldings), appended to retentionHeld and read in `view`
    // (ViewEntries); false at Binding's Limit.
    private bool StoredRun(BoundType type, BoundType? holder, RetentionView view)
    {
        var start = this.retentionHeld.Count;
        this.StoredHoldings(type, holder, this.retentionHeld);
        var complete = this.Readable(type, this.PrepareTypeStorage(type));
        this.ViewEntries(start, view);
        return complete;
    }

    // A Type with each part that the view's premises leave abstract in the form that the callee's identities give it (CalleeForms.Forms, which
    // keeps each answer, so a part that a Type holds many times is formed once); a projection whose subject takes one is asked of the premises again.
    private BoundType CalleeForm(BoundType type, RetentionView view)
    {
        if (view.Callee is not { Forms: { Count: > 0 } forms } || !type.HasAbstractPart)
        {
            return type;
        }

        var bound = forms.TryGetValue(type, out var form);
        if (ReferenceEquals(form, type) || (!bound && type.Components.Count == 0))
        {
            return type; // Formed already, or a Type parameter, which no interning shares (TyCtxt.Parameter).
        }

        forms[type] = type; // An identity that reaches itself ends here.
        if (!bound)
        {
            var parts = new CalleeRewrite(this, view);
            form = this.RebuildEachPart(type, OriginVariance.Covariant, ref parts);
            if (!ReferenceEquals(form, type))
            {
                this.PrepareTypeStorage(form);
                form = type.IsAbstractType ? this.CalleeForm(this.CallableContractType(form, view.Premises!), view) : form;
            }
        }
        else
        {
            form = this.CalleeForm(form!, view);
        }

        return forms[type] = form;
    }

    // SPEC 8.2.3, 8.6.1, 15.6.4 (PLAN G3192): a Type of a contract's instance with each projection whose Self declares the conformance in the form that its associated Type has there.
    // The call has proven `Self is reference` with the conditions of a path at its own Origins, while the instance names other ones (TyCtxt.NumberedInstance), so there no Origin
    // decides which path it is: each counts whose conditions `premises`, the scope of the use, does not refute (KnownConformance, Unavailable). What the associated Type is, its
    // declaration says where the path's conditions hold (FormedBinding), at the instance's arguments and Origins in one pass. An image may hold a projection of an argument,
    // which is read in turn. Where the paths give no one Type the projection stays, and the graph of its contract is limited (FormContract).
    private BoundType KnownForm(BoundType type, BindingScope premises)
        => type.NamesAssociatedProjection ? new KnownRewrite(this, premises, new(ReferenceEqualityComparer.Instance)).Part(type, OriginVariance.Covariant) : type;

    private BoundType KnownPart(BoundType type, BindingScope premises, KnownRewrite parts)
    {
        var form = this.RebuildEachPart(type, OriginVariance.Covariant, ref parts);
        if (form is not { Kind: BoundTypeKind.AssociatedProjection, Symbol: { } associated, Components: [{ Symbol: not null } self, var reference] })
        {
            return form;
        }

        this.KnownConformance(self, reference, default, out var known);
        BoundType? one = null;
        foreach (var (identity, _) in known)
        {
            foreach (var path in this.impls.PathsOf(identity))
            {
                if (this.Unavailable(path, self, premises))
                {
                    continue;
                }

                var instance = this.FormedBinding(path, new(associated, path.Contract)) is { } binding ? this.StoredType(this.SubstituteStoredOrigins(binding, associated.Declaration, (BoundOrigin[])form.OriginArguments), self) : null;
                if (instance is null || (one is not null && !this.SameCompleteType(one, instance)))
                {
                    return form;
                }

                one = instance;
            }
        }

        return one is null ? form : parts.Part(one, OriginVariance.Covariant);
    }

    // CalleeForm's rewrite of each part; an Origin stays as it is.
    private readonly struct CalleeRewrite(Binding binding, RetentionView view) : IPartRewrite
    {
        public BoundOrigin Origin(BoundOrigin origin, OriginVariance variance, int place = -1) => origin;

        public BoundType Part(BoundType part, OriginVariance variance, in PartSite at = default) => binding.CalleeForm(part, view);
    }

    // KnownForm's rewrite of each part, formed once (forms): a Type may hold one part on many paths.
    private readonly struct KnownRewrite(Binding binding, BindingScope premises, Dictionary<BoundType, BoundType> forms) : IPartRewrite
    {
        public BoundOrigin Origin(BoundOrigin origin, OriginVariance variance, int place = -1) => origin;

        public BoundType Part(BoundType part, OriginVariance variance, in PartSite at = default)
        {
            if (!part.NamesAssociatedProjection)
            {
                return part;
            }

            // A binding that reaches itself ends here.
            return forms.TryAdd(part, part) ? forms[part] = binding.KnownPart(part, premises, this) : forms[part];
        }
    }

    // A run's entries from `start` in `view` (HeldRun, StoredRun): each part as the view forms it (InView). An abstract entry's Part is the Type
    // that was asked, read already; Written and Holder stay the declaration's.
    private void ViewEntries(int start, RetentionView view)
    {
        this.CaseEntries(this.retentionHeld, start, view.Cases);
        for (var i = start; view.Premises is not null && i < this.retentionHeld.Count; i++)
        {
            if (this.retentionHeld[i] is { Step: not HoldStep.Abstract, Part: { HasAbstractPart: true } part } entry)
            {
                this.retentionHeld[i] = entry with { Part = this.InView(part, view) };
            }
        }
    }

    // A component of a Type a computation's walk enters, read in the instance's view (the component loops' one reader; SPEC 8.15.2).
    private BoundType RetentionType(BoundType component) => this.CaseType(component, this.retentionViews.Instantiated.Cases);

    // A part of a contract input as the contract's body sees it (DECISIONS R4-M148, one rule): a Closure's environment
    // (TyCtxt.ClosureEnvironment), null where it does not substitute; any other Type itself. The storage walk (BodyRun) and OwnLayers read it.
    private BoundType? BodySees(BoundType type) => type.Kind == BoundTypeKind.Closure ? this.types.ClosureEnvironment(type) : type;

    // SPEC 15.6.4 "a part it holds by value", read with 15.6's Holders (a value read from a part carries every Loan its holder carries; the
    // storage an obj, rc or arc handle owns is part of the value) and 15.6.2 (a payload step is an own step): an entry that passes a holding
    // walk on (Hold.PassesOn) and has an address (a Type argument has none, SPEC 15.3.5, but Loan<T>'s until U3a, G416 D4; row 10). The
    // retention readers' criterion (G2082): the input fold (Reach, Parts), Compose's Parts, InForm and the fits (Holds, Borrows); it decides no
    // write.
    private bool HeldByValue(BoundType type, in Hold entry)
        => entry.PassesOn && (entry.Step != HoldStep.Loan || type.Symbol?.LibraryDeclaration == KimiDeclarationId.Loan);

    // A part held by value that a write of the value writes: no rc or arc payload (HoldFlags.ReadOnly; SPEC 15.6.2: past a shared layer only
    // reads). The storage walk's leaves (Leaf, ResultLeaves), the key walk (OwnParts, OwnLayers), the write tests (WriteReach, FreshBelow),
    // the raw sources' "through no shared layer" (StoredLayers), an exclusive ask's fit (Holds) and the hold walk's Loan row read it.
    private bool ByValue(BoundType type, in Hold entry) => this.HeldByValue(type, entry) && (entry.Flags & HoldFlags.ReadOnly) == 0;

    // A run of retentionHeld (HeldRun).
    private record struct HeldRange(int Start, int End);

    // What a position holds of what a read through an input carries (Reads; KeepsRead): Content as the premise closure reaches it (Any), only
    // where a read may give a borrow of the position's referent (Exclusive, Lends), or nothing of its own (Parts).
    private enum PositionReads : byte
    {
        Any,
        Exclusive,
        Parts,
    }

    // The walk's state at a Type (StorageWalk; DECISIONS R4-M154, r2.3). For the output fold: the storage (-1 before the root, NoStorage
    // in an input fold's walk) and whether the call writes there; the Type the stored part's declaration writes there and the instance
    // holding it (what a `raw{own}` layer admits); the depth; the walked signature's declared Type at the position (Signature,
    // DECISIONS BU-113: inside the binding of an abstract Type of the walked function's own declaration that abstract Type, Below; in a
    // Closure's environment the binding's own Type, its declared one, as a struct's Field has its own, SPEC 15.8.2, BU-60, PLAN G2464; null
    // inside another Type parameter's image and below a part whose declared counterpart differs), and whether the walk is already inside
    // that kept Type's binding (Bound: below its root, whose storage takes the callee's-terms rows, storageBound); and the walk's untie (Untie, R2:
    // Writable from an output's root, ReadOnly past a layer the walk does not write, Past; None inside a `raw{own}` storage, Admitted;
    // an input fold's None, unread); and whether the output gives no write access to a position there (NoAccess, SPEC 15.5's one reader,
    // SharedLending; G2348's R1): past a layer the walk does not write (a shared borrow or an rc or arc handle, StepWrites, which the
    // result's walk alone goes past, Past) or a Type argument (HoldStep.Loan: no Places, no access, SPEC 15.3.5; Parts).
    // For the input fold, its own state (Source).
    private readonly record struct StorageAt(
        int Storage, bool Writable, BoundType? Written, BoundType? Holder, int Depth, SourceAt Source, RetentionUntie Untie,
        BoundType? Signature = null, bool Bound = false, bool NoAccess = false)
    {
        // The storage a visit in this state names positions and targets of: the written storage of an output's walk, whose state is
        // entered once; -1 for none.
        internal int Targets => this.Writable && this.Storage >= 0 ? this.Storage : -1;

        // An output's walk from a storage.
        internal static StorageAt Output(int storage, bool writable) => new(storage, writable, null, null, 0, new(-1, Held: false, -1, 0), RetentionUntie.Writable);

        // An input fold's walk from input `input`'s own value.
        internal static StorageAt Input(int input) => new(NoStorage, false, null, null, 0, new(input, Held: true, -1, 0), RetentionUntie.None);
    }

    // A position of the hold walk as its declaration states it (Hold, Held; storageHolds): the Type there, the Type a struct's Field or
    // an enum's Case payload declares there while it is a Tuple, a fixed array or a raw layer (Written), the instance holding it
    // (Holder, whose case a declared slot's step reads), and the walked signature's declared Type there (Signature, as StorageAt's:
    // DECISIONS BU-113; null where none pairs). A Type of null is storage no Type states.
    private readonly record struct HoldAt(BoundType? Type, BoundType? Written, BoundType? Holder, BoundType? Signature = null);

    // The input fold's state at a Type (StorageAt): the input (-1 in an output's walk), whether the Type is held by value from the input or
    // reached through a layer, the node of the layer above (Related), the path's id (its reduced prefix, Revision 10) and whether a layer above
    // is shared in every admitted case (Steps: a shared borrow, or an rc or arc handle): what is formed past it is shared (SPEC 15.6.2,
    // 15.6.3, 15.6.4; Borrows).
    private readonly record struct SourceAt(int Input, bool Held, int Above, int Path, bool Shared = false);
}
