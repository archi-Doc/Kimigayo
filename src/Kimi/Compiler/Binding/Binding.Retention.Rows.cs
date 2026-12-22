// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The records of TyCtxt.Retains (Binding.Retention.cs computes the atoms and premises they are read from, Binding.Retention.Storage.cs
// the storages and positions, Binding.Retention.Sources.cs the sources and fits): per storage, what the premise closure from its
// positions reaches, and per output what its hold walk meets.
public sealed partial class Binding
{
    // The cases a pair layer may admit, in SemanticsMask order (CaseFits).
    private static readonly SemanticsKind[] PairCases =
    [
        SemanticsKind.Owner, SemanticsKind.Ref, SemanticsKind.Uniq, SemanticsKind.Obj, SemanticsKind.Rc, SemanticsKind.Arc, SemanticsKind.ObjRef,
        SemanticsKind.ObjUniq, SemanticsKind.Raw,
    ];

    // The positions the hold walk of an output has met (Held: a Type with the Type its declaration writes there and, where it writes one,
    // the instance holding it, all interned, so compared by reference, and where it is met, HeldIn), the reached nodes of each closure made
    // (by target node: the start and count of its run in retentionClosureNodes), and the storages' kinds, reused.
    private readonly Dictionary<BoundType, RetentionKind[]> retentionHidden = new(ReferenceEqualityComparer.Instance); // HiddenKinds' per Type, per Storages.
    private readonly HashSet<(BoundType Type, PairCase[] Cases)> retentionCarried = new(); // MayCarry's walk, per query: the Types met, each with its view's cases (by reference).
    private readonly List<BoundType> retentionHoldParts = new(); // MayHold's parts, per CallMayCarry: an input's, then a holder's.
    private readonly HashSet<(BoundType Type, bool Held)> retentionHoldSeen = new(); // HoldParts' walk, per side: the Types met, each held or not.
    private readonly List<BoundType> retentionPremiseForms = new(); // FormRun's forms of one Type, emptied before it returns.
    private readonly HashSet<BoundType> retentionFormed = new(ReferenceEqualityComparer.Instance); // InForm's walk, call scratch emptied before it returns (PLAN G949 S1-e).
    private readonly List<BoundType> retentionArguments = new(); // The contract's instantiated inputs, per computation.
    private readonly HashSet<(HoldAt At, HeldIn In, int Storage)> retentionMet = new();
    private readonly Dictionary<(int Target, OriginPremiseRules Excluded), (int Start, int Count)> retentionClosures = new();
    private readonly List<int> retentionClosureNodes = new();
    private readonly List<RetentionKind[]> retentionKinds = new();
    private readonly List<RetentionKind[]> retentionKindPool = new(); // retentionKinds' arrays, by storage, for the computation's input count.
    private readonly List<RetentionKind[]> retentionKept = new(); // What the hold walk keeps, by storage (Hold), arrays as retentionKindPool's.
    private readonly List<(BoundType? Type, StorageRetention Retention)> retentionEntries = new();
    private readonly List<OutputRetention> retentionWrites = new();
    private readonly List<BoundType> retentionHandedTypes = new(); // HandedTypes' answer for the output being written, reused.
    private readonly List<(int Storage, int Input, int Start, int Count)> retentionPairs = new(); // Each a run of retentionConjuncts.
    private readonly List<(BoundOrigin Longer, BoundOrigin Shorter)> retentionConjuncts = new();
    private int[] retentionFirst = []; // The links of RetentionRows by node and by atom or source, and the closure marks by node, reused.
    private int[] retentionNext = [];
    private int[] retentionSourceFirst = [];
    private int[] retentionSourceNext = [];
    private int[] retentionMarks = [];
    private int[] retentionWholeMarks = []; // Lends' and StandingBound's marks of a position's or place's closure, beside their caller's (retentionMarks).
    private Holding[] retentionHolding = []; // What each storage's holds met (Hold), reused.
    private bool retentionParametric; // The computation reads its callee's kept abstract Types in the callee's terms (Parametric).
    private bool retentionFilled; // An erased callee's fill keeps a row in the Abstract storage of the walk made (Storages), whose entry Written then forms.
    private (RetentionKind Raw, RetentionKind Free)[] retentionUndecided = []; // Per input, what the premise closure does not decide (Storages' erased fill, Bring's gate), reused.
    // The computation's callee (ResetRetention's; null: an erased one): whose own abstract Types those are (Parametric), a Closure's
    // enclosing function's being the caller's; and the body that runs in the call: a region of it or of a body nested in it with no value
    // is outlived by its sources (AddRegionMeet).
    private FunctionKoto? retentionCallee;

    // The scope that wrote the abstract parts of the computation's Types, the only one in which a premise of such a part is asked
    // (TyCtxt.InstanceScope; PLAN G2606): the instantiated view's, an erased signature's `scope`, which has no view (ResetRetention).
    private BindingScope? retentionWriter;
    private bool[] retentionNamed = []; // Per storage of the walk made and input (stride: the input count): R's Origin test of its targets, MayRetain; reused.
    private bool[] retentionAssigned = []; // Written's storages already in an entry, and the storages whose pairs Pairs reads, reused.
    private bool[] retentionMembers = [];
    private int retentionStamp;

    // What an output's hold walk met per storage (SPEC 15.7): a raw layer stating no Origin that the call may write (Unstated), where
    // `exchange` and `swap` move a target's old value (Moved); a raw layer stating no Origin that the result lends (below a borrow in the
    // result) is not written and meets nothing. Such a layer retains no row of its own (past it no storage is retained: SPEC 15.6.4, "a
    // raw layer is no borrow here") and unties nothing (it reaches no storage the body does not own: SPEC 15.6, S2-h4).
    [Flags]
    private enum Holding : byte
    {
        None = 0,
        Unstated = 1,
    }

    // Where the hold walk meets a part (Held): in storage the output holds (Storage), below a borrow in the result (Lent: lent, not
    // written; SPEC 15.6.4), or in a Type argument (Dependency): a Type argument has no Places (SPEC 15.3.5; G416's D'), so no raw layer
    // in it is one the call may write or lend, as the storage walk's Parts gives it only targets.
    private enum HeldIn : byte
    {
        Storage,
        Lent,
        Dependency,
    }

    // Whether a reader may read a Type whose storage has this verdict (SPEC 23.1.2; DECISIONS BU-36, R4-M139): Prepared, and Rejected, whose
    // parts that do not substitute hold, place and destroy nothing, so what holds whatever they are stays; not a Limit (retention's
    // CallRetention.Limit, the MIR's own limit). Rejected storage rests on a Binding failure (DIAGNOSTICS rule 8: a part Binding did not
    // bind makes it incomplete), so in a complete compilation it is a broken contract. TyCtxt.ReadableInstance reads it for the MIR.
    internal bool Readable(BoundType type, StorageOutcome storage)
    {
        if (storage == StorageOutcome.Rejected && this.Result.IsComplete)
        {
            throw new InvalidOperationException($"The storage of {TyCtxt.Name(type)} is Rejected in a complete compilation.");
        }

        return storage != StorageOutcome.Limit;
    }

    // SPEC 15.6.4 (PLAN G2301): whether a handed callable's record can matter, so TyCtxt.RecordOf asks it: something that can carry a
    // Loan or an address (MayCarry) may leave a direct call of it by its instantiated `signature`: its result, or a parameter that is no
    // shared borrow (an exclusive layer through its referent, any other itself), a bound's call receiver among them (its parameter 0,
    // Binding.Hand; SPEC 7.7.3, 8.10); or an input's own value has a holder among the call's outputs that can hold a
    // value of its Type (MayHold; 15.6 Holders: a value read from a part carries the holder's Loans, so an Origin-free `u64` may carry
    // them): the inputs a by-value parameter and an exclusive one's referent, the holders the result and what a parameter that is no
    // shared borrow refers to past an exclusive layer. `==(ref/Self, ref/Self)`, `hash(ref/Self) -> u64`, `less(Self, Self) -> bool` at
    // i32, a predicate: none. Asked in the handing contract's Handed phase, outside any computation: its walk state is cleared before and
    // after, and it sets no field; `complete` is false where MayCarry or MayHold met Binding's Limit, that record's Limit.
    internal bool CallMayCarry(BoundType signature, PairCase[] cases, out bool complete)
    {
        this.retentionCarried.Clear();
        complete = true;
        var carries = this.MayCarry(signature.Components[1], cases, ref complete);
        var parameters = signature.Components[0].Components;
        for (var i = 0; !carries && i < parameters.Count; i++)
        {
            carries = this.ParameterMayCarry(parameters[i], cases, ref complete);
        }

        for (var i = 0; !carries && i < parameters.Count; i++)
        {
            if (Shared(parameters[i]))
            {
                continue;
            }

            this.retentionHoldParts.Clear();
            this.retentionHoldSeen.Clear();
            var whole = this.HoldParts(Referent(parameters[i]), true, false, cases, ref complete);
            var inputs = this.retentionHoldParts.Count;
            carries = !whole || this.MayHold(signature.Components[1], true, inputs, cases, ref complete);
            for (var j = 0; !carries && j < parameters.Count; j++)
            {
                carries = !Shared(parameters[j]) && this.MayHold(Referent(parameters[j]), Exclusive(parameters[j]) && j != i, inputs, cases, ref complete); // An input's own storage is no holder of itself.
            }
        }

        this.retentionCarried.Clear();
        this.retentionHoldParts.Clear();
        this.retentionHoldSeen.Clear();
        this.retentionApart.Clear();
        return carries;

        static bool Shared(BoundType parameter) => parameter is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref or SemanticsKind.ObjRef };
        static bool Exclusive(BoundType parameter) => parameter is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Uniq or SemanticsKind.ObjUniq };
        static BoundType Referent(BoundType parameter) => Exclusive(parameter) ? parameter.Components[0] : parameter;
    }

    // A reused array of at least `length` elements (grown, never shrunk); its caller sets what it reads.
    private static T[] Reused<T>(ref T[] array, int length)
    {
        if (array.Length < length)
        {
            array = new T[Math.Max(length, array.Length * 2)];
        }

        return array;
    }

    // Joins one storage's kinds into another's, Chain over Content (Chain closes over every read, so it covers one).
    private static void Join(RetentionKind[] into, RetentionKind[] kinds)
    {
        for (var i = 0; i < into.Length; i++)
        {
            into[i] |= kinds[i];
            into[i] = (into[i] & RetentionKind.Chain) != 0 ? into[i] & ~RetentionKind.Content : into[i];
        }
    }

    // Whether an entry passes a holding walk on to a part holding its own Type (Hold.PassesOn, which MirTypes.HoldsLoans reads alone, with
    // Binding's narrowing Holds Its, or Owned, whose hidden values carry no Loan): every other entry is a layer, an erased or abstract part
    // or a part no Type states, which may carry a Loan or an address itself. The hold walk's Loans fact (Held) and CanCarryLoan read it.
    private static bool Passes(in Hold entry) => entry.PassesOn && entry.Holds is HoldContent.Its or HoldContent.Owned;

    // SPEC 15.6.4 (DECISIONS R4-M154): the records of the contract being computed. The result is one storage, every position of its Type
    // (StorageWalk); each input's writable storage is its root (Own) and the storages past its exclusive layers (Reached, by contract Type,
    // and Abstract). A storage retains an input by Content where the premise closure (OriginPremiseClosure, every Semantics case's
    // premises followed) from one of its targets reaches an occurrence of the input, by Value where the closure from a position's node
    // reaches one of the input's sources that the position can hold (CanHold), and by what the output's hold walk keeps (Held from its
    // holds, the result's whole Type or each position the storage walk names for input j, DECISIONS BU-52; each position once per
    // HeldIn, BU-35, BU-40; and HiddenFills at an abstract part that is no position, BU-225): a raw source's own value (an input holding
    // a raw layer by value) at a raw layer the output may write, not lent (a raw layer stating no Origin among them: SPEC 15.6.4, "the
    // argument's own value ... is retained only by a result or storage that can hold a value of its Type"), and where a callable may
    // retain it at an abstract part (DECISIONS BU-66); no walk goes past a raw layer stating no Origin, and none unties (SPEC 15.6, S2-h4).
    // A result position stating a non-static Origin no input reaches, outside a `during self` storage, unties the result, with its mode
    // (R1, R2; DECISIONS BU-278). A result the call forms within a raw parameter's storage
    // (`within`) retains that argument's own value. The transfer key by declaring identity
    // also gives the stores written only where the receiver refers (ReferentStores). The work is one closure per node a target names, each
    // node with its incoming premises once, and the walks; the identity key is read once per contract. CallRetention.Limit where a walk meets
    // storage past its limits; else CallRetention.Unsupported where a walk read a Limited premise table (retentionUnsupported); the rows
    // with CallRetention.IsDeep where a finding a walk left past its bound can carry (G408B-17).
    private CallRetention RetentionRows(
        OriginPremiseEnvironment environment,
        int[] nodes,
        ReadOnlySpan<BoundType> inputs,
        BoundType result,
        FunctionKoto? callee)
    {
        // The input occurrences and the sources at a node, linked indexes.
        var atoms = this.retentionAtoms;
        var parametric = this.BeginRows(inputs);
        this.retentionParametric = parametric;
        var (first, next) = (Reused(ref this.retentionFirst, environment.Closure.NodeCount + 1), Reused(ref this.retentionNext, atoms.Count));
        Array.Fill(first, -1);
        for (var i = 0; i < atoms.Count; i++)
        {
            if (atoms[i].Input >= 0)
            {
                (next[i], first[nodes[i]]) = (first[nodes[i]], i);
            }
        }

        this.retentionClosures.Clear();
        this.retentionClosureNodes.Clear();
        this.BeginStorages();
        this.RetentionSources(environment, inputs);
        var sources = this.retentionSources;
        var undecided = Reused(ref this.retentionUndecided, inputs.Length);
        Array.Clear(undecided, 0, inputs.Length);
        this.BeginLent(inputs.Length);
        foreach (var (input, kind) in this.retentionRawSources)
        {
            undecided[input].Raw |= kind ?? RetentionKind.Value; // A raw source: its own value at its own layer, else its entry's kind (BU-66, A2).
        }

        var sourceFirst = Reused(ref this.retentionSourceFirst, environment.Closure.NodeCount + 1);
        var sourceNext = Reused(ref this.retentionSourceNext, sources.Count);
        Array.Fill(sourceFirst, -1);
        for (var i = 0; i < sources.Count; i++)
        {
            // A source that names no Origin (R) is matched at every position, never through a node.
            if (sources[i].Node >= 0)
            {
                (sourceNext[i], sourceFirst[sources[i].Node]) = (sourceFirst[sources[i].Node], i);
            }
            else
            {
                undecided[sources[i].Input].Free = RetentionKind.Value;
            }
        }

        var links = (first, next, sourceFirst, sourceNext, Reused(ref this.retentionMarks, environment.Closure.NodeCount + 1));
        this.Compose(environment, inputs.Length);
        var within = KimiLibraryCatalog.Within(callee is null ? null : HirTables.Symbol(callee));
        var key = this.TransferKey(callee);
        if (this.retentionKindPool.Count > 0 && this.retentionKindPool[0].Length != inputs.Length)
        {
            this.retentionKindPool.Clear();
        }

        this.BeginStorages();
        var site = this.OpenRetentionSite(callee, -1); // PLAN G651 U2b R11 OP1: the result's walk, and the leaves it reads (ResultLeaves).
        this.ResultLeaves(result);
        this.StorageWalk(environment, result, StorageAt.Output(ResultStorage, writable: true) with { Signature = this.SignatureResult });
        this.Restore(site);
        var kept = this.Kept(inputs.Length);
        var whole = (new HoldAt(result, null, null, this.SignatureResult), ResultStorage);
        this.Hold(CallRetention.ResultOutput, new(in whole), key);
        if (within >= 0)
        {
            kept[ResultStorage][within] |= RetentionKind.Value;
        }

        var untie = RetentionUntie.None;
        foreach (var (storage, node, _, _, position, _, _) in this.storagePositions)
        {
            untie = storage == ResultStorage && position > untie && !this.Reaches(environment, node, links) ? position : untie;
        }

        site = this.OpenRetentionSite(callee, -1); // The fits asked at the positions the result's walk names (CanHold) read its owner.
        this.Storages(environment, links, kept, CallRetention.ResultOutput);
        this.Restore(site);
        var resultKinds = this.retentionKinds[ResultStorage];
        var resultRecord = new StorageRetention([.. resultKinds], this.Pairs(resultKinds, ResultStorage), untie);
        this.ResultWrites(environment, links, inputs.Length, result, (key, callee));
        var writes = this.retentionWrites;
        writes.Clear();
        for (var output = 0; output < inputs.Length; output++)
        {
            if (!this.OutputWalk(environment, output, inputs[output], callee, parametric))
            {
                continue;
            }

            this.StoredWalk(environment);
            kept = this.Kept(inputs.Length);
            this.Hold(output, CollectionsMarshal.AsSpan(this.storageHolds), key);
            this.Storages(environment, links, kept, output);
            if (this.Written(output) is { } written)
            {
                writes.Add(written);
            }
        }

        // Deep is read first: its CanCarryLoan walks may leave a carrier walk incomplete (MayCarry), which is the Limit.
        var deep = !this.retentionLimit && this.retentionPast.Count > 0 && this.HolderCarries(result) && this.AnyCarries(this.retentionPast);
        if (this.retentionLimit || this.retentionUnsupported)
        {
            return this.retentionLimit ? CallRetention.Limit : CallRetention.Unsupported;
        }

        return new(resultRecord, [.. writes], this.ReferentStores(key, callee is null ? null : HirTables.Symbol(callee), inputs), composes: !this.StatesWrites(callee), deep);
    }

    // Begins a computation's rows (RetentionRows, SPEC 15.5's LendingRows): its inputs (retentionArguments); whether its callee's
    // (retentionCallee, ResetRetention's) rows are read in its own terms (parametric, OutputWalk's per output): SPEC states a transfer
    // operation's rows (TransferKey), and every other callee's are read from its declared signature.
    private bool BeginRows(ReadOnlySpan<BoundType> inputs)
    {
        this.retentionArguments.Clear();
        this.retentionArguments.AddRange(inputs);
        return this.retentionCallee is { } callee && this.TransferKey(callee) == Transfer.None;
    }

    // The result walked as an Own root, the walk an input's output takes, for its Limit and `deep` reads alone; it publishes no record.
    // Two of its reads have no other walk (B1d §1.6): the kept Type of a binding root that only an Own result root lists (storageBound,
    // HiddenKinds: retentionPast and the Limit) and the Abstract holder of a fill written at a by-value root (AbstractHolder). A temporary
    // structure (PLAN open issue, F's RC-F18 item 2): removal when the main result walk publishes every bound root of the result.
    private void ResultWrites(
        OriginPremiseEnvironment environment,
        (int[] First, int[] Next, int[] SourceFirst, int[] SourceNext, int[] Marks) links,
        int inputs,
        BoundType result,
        (Transfer Key, FunctionKoto? Callee) call)
    {
        this.OutputWalk(environment, CallRetention.ResultOutput, result, call.Callee, this.retentionParametric);
        var kept = this.Kept(inputs);
        this.Hold(CallRetention.ResultOutput, CollectionsMarshal.AsSpan(this.storageHolds), call.Key);
        var site = this.OpenRetentionSite(call.Callee, -1); // As in RetentionRows: the fits read the result's walk's owner.
        this.Storages(environment, links, kept, CallRetention.ResultOutput);
        this.Restore(site);
        this.AbstractHolder();
    }

    // An output's storage walk from fresh storages (BeginStorages): input `output`'s from its root (RootWalk), read in the callee's terms
    // where `parametric` (retentionParametric, per output), or the result's walked as an Own root (CallRetention.ResultOutput, ResultWrites'
    // walk, under the result's site); false for an input through which the contract stores no value (NoStore: SPEC 5.2 Placement, 5.6,
    // 4.9.6), which writes no storage.
    private bool OutputWalk(OriginPremiseEnvironment environment, int output, BoundType type, FunctionKoto? callee, bool parametric)
    {
        if (output == CallRetention.ResultOutput)
        {
            this.retentionParametric = parametric;
            this.BeginStorages();
            var site = this.OpenRetentionSite(callee, -1); // PLAN G651 U2b R11 OP1: the result's walk.
            this.StorageWalk(environment, type, StorageAt.Output(OwnStorage, writable: true) with { Signature = this.SignatureResult });
            this.Restore(site);
            return true;
        }

        if (!this.BeginInputWalk(output, callee, parametric))
        {
            return false;
        }

        this.RootWalk(environment, type, this.SignatureInput(output));
        return true;
    }

    // Output 0 of SPEC 15.5's fact of a Closure literal whose call receiver (R, not Owner) is not formed: OutputWalk's input walk over the
    // receiver by RootWalk's receiver rule (ReceiverWalk) from the literal's Closure Type `env`, with no receiver Origin.
    private bool ReceiverOutputWalk(OriginPremiseEnvironment environment, FunctionKoto literal, SemanticsKind receiver, BoundType env, bool parametric)
    {
        if (!this.BeginInputWalk(0, literal, parametric))
        {
            return false;
        }

        this.ReceiverWalk(environment, literal, IsExclusive(receiver), env);
        return true;
    }

    // An input output's walk from fresh storages (OutputWalk, ReceiverOutputWalk): false for an input through which the contract stores no
    // value (NoStore: SPEC 5.2 Placement, 5.6, 4.9.6), which writes no storage; else its parametric reading set. A by-value input that is
    // the callee's own kept Type (x: T): the callee may destroy it, and its cleanup runs the binding's own `drop` (SPEC 15.6.4 "including
    // callee cleanup"), so that binding's storage is read instantiated, not in the callee's terms.
    private bool BeginInputWalk(int output, FunctionKoto? callee, bool parametric)
    {
        if (NoStore(callee is null ? null : HirTables.Symbol(callee), output))
        {
            return false;
        }

        this.retentionParametric = parametric && !Hides(this.SignatureInput(output));
        this.BeginStorages();
        return true;
    }

    // Each storage's kinds for the walk made (retentionKinds, by storage): Content where the closure from one of its targets reaches an
    // occurrence of an input (none for a raw input's own layer), Value where the closure from a position's node reaches a source the
    // position can hold (CanHold), Content for one it cannot, Value over Content, each Content where the target or position keeps a read
    // of that input (KeepsRead); then the hold walk's kinds of that storage (`kept`, by storage), Chain over Content.
    // A position whose Origin the call's Subst brings can also hold a source whose fit relates such Origins the premises do not prove: the
    // conjunction (retentionPairs) of a pair per layer of the source's path the closure misses and the position (Conjunction) is the
    // solved Origins' to judge (DECISIONS R4-M154, Revisions 2 and 10).
    private void Storages(
        OriginPremiseEnvironment environment,
        (int[] First, int[] Next, int[] SourceFirst, int[] SourceNext, int[] Marks) links,
        List<RetentionKind[]> kept,
        int output)
    {
        var kinds = this.retentionKinds;
        kinds.Clear();
        this.retentionHoldAnswers.Clear(); // Holds' and Borrows' answers hold for one output's positions (CanHold), in its view.
        this.retentionBorrowAnswers.Clear();
        for (var s = 0; s < this.storageTypes.Count; s++)
        {
            if (s == this.retentionKindPool.Count)
            {
                this.retentionKindPool.Add(new RetentionKind[kept[0].Length]);
            }

            Array.Clear(this.retentionKindPool[s]);
            kinds.Add(this.retentionKindPool[s]);
        }

        this.retentionHidden.Clear();
        this.retentionFilled = false;
        var (inputs, named) = (this.retentionArguments.Count, Reused(ref this.retentionNamed, this.storageTypes.Count * this.retentionArguments.Count));
        Array.Clear(named, 0, this.storageTypes.Count * inputs);
        if (this.retentionComposed.Count > 0)
        {
            this.Gates(environment, links);
        }

        foreach (var (storage, node, type, signature, reads) in this.storageTargets)
        {
            foreach (var reached in this.Closure(environment, node, OriginPremiseRules.Of(OriginPremiseRule.Handed)))
            {
                for (var atom = reached < links.First.Length ? links.First[reached] : -1; atom >= 0; atom = links.Next[atom])
                {
                    var input = this.retentionAtoms[atom].Input;
                    var admitted = input < 0 || this.Admits(signature, input); // In the callee's kept Type's binding, an admitted input only.
                    var occurs = this.retentionAtoms[atom].Kind is not null && admitted;
                    named[(storage * inputs) + input] |= occurs;
                    kinds[storage][input] |= occurs && this.KeepsRead(environment, reads, type, input) ? RetentionKind.Content : RetentionKind.None;
                }
            }
        }

        foreach (var (slot, carried) in this.storageCarried)
        {
            for (var i = 0; i < inputs; i++)
            {
                named[(carried * inputs) + i] |= named[(slot * inputs) + i]; // What a slot may retain is asked of its whole Type, as a result's is.
            }
        }

        this.retentionPairs.Clear();
        this.retentionConjuncts.Clear();
        foreach (var (storage, node, type, signature, _, reads, _) in this.storagePositions)
        {
            var (excluded, hidden) = (this.Excluded(storage, output), this.Whole(storage) ? storage : AbstractStorage); // Past a shared layer the part hides nothing that the call writes.
            for (var i = 0; this.retentionErased && type is not null && storage != AbstractStorage && Abstract(type) && i < inputs; i++)
            {
                // BU-66's fill: an erased callee may retain at an abstract part, whatever its node, each source the closure does not decide.
                var free = i == excluded || !this.MayRetain(kinds[storage], storage, i) ? RetentionKind.None : this.retentionUndecided[i].Free;
                kinds[storage][i] |= free;
                kinds[hidden][i] |= free;
                this.retentionFilled |= free != RetentionKind.None && hidden == AbstractStorage;
            }

            if (node < 0)
            {
                this.UnnamedKinds(storage, type, signature, excluded);
                continue;
            }

            var stamp = this.Mark(environment, node, OriginPremiseRules.Of(OriginPremiseRule.Handed), links.Marks);
            foreach (var reached in this.Closure(environment, node, OriginPremiseRules.Of(OriginPremiseRule.Handed)))
            {
                for (var source = reached < links.SourceFirst.Length ? links.SourceFirst[reached] : -1; source >= 0; source = links.SourceNext[source])
                {
                    var found = this.retentionSources[source];
                    if (!this.Admits(signature, found.Input))
                    {
                        continue;
                    }

                    var held = this.Fitted(environment, found, links.Marks, stamp) && this.CanHold(type, found);
                    kinds[storage][found.Input] |= held ? RetentionKind.Value : this.KeepsRead(environment, reads, type, found.Input) ? RetentionKind.Content : RetentionKind.None;
                }
            }

            var position = this.Instantiated(environment, node);
            for (var s = 0; position is not null && s < this.retentionSources.Count; s++)
            {
                var found = this.retentionSources[s];
                if (this.Admits(signature, found.Input) &&
                    this.Conjunction(environment, found, links.Marks, stamp, position) is var (start, count) && count > 0)
                {
                    this.Conjoined(storage, found.Input, start, count, this.CanHold(type, found));
                }
            }
        }

        foreach (var (storage, _, type, signature, _, _, _) in this.storagePositions)
        {
            // What the handed callables give a position outside a kept binding, by its declared Type (Bring).
            var brought = this.Parametric(signature) ? [] : this.Bring(environment, storage, storage == AbstractStorage ? null : signature, type, this.Excluded(storage, output), output);
            for (var i = 0; i < brought.Length; i++)
            {
                kinds[storage][i] |= brought[i];
            }
        }

        foreach (var (storage, signature, bound) in this.storageBound)
        {
            this.HiddenKinds(environment, storage, signature, bound, output); // The root of a binding of the callee's kept Type: its rows in the callee's terms, once.
        }

        this.JoinCarried(output);
        for (var s = 0; s < kinds.Count; s++)
        {
            var (storage, held) = (kinds[s], kept[s]);
            for (var i = 0; i < storage.Length; i++)
            {
                var kind = ((storage[i] & RetentionKind.Value) != 0 ? RetentionKind.Value : storage[i]) | held[i];
                storage[i] = (kind & RetentionKind.Chain) != 0 ? kind & ~RetentionKind.Content : kind;
            }
        }
    }

    // Joins what the values stored in each slot carry (StoredWalk) into the slot's storage, its kinds and its pairs. Of `output`, the input it is
    // written through, the value alone: what a read through it gives is the storage's own content, which the slot's targets keep (Past).
    // Where the caller's region cannot outlive that part, the closure gives no such value (BarFinite; SPEC 15.6.4's `lentPlace`).
    private void JoinCarried(int output)
    {
        foreach (var (slot, carried) in this.storageCarried)
        {
            this.retentionKinds[carried][output] &= RetentionKind.Value;
            Join(this.retentionKinds[slot], this.retentionKinds[carried]);
            for (var p = 0; p < this.retentionPairs.Count; p++)
            {
                this.retentionPairs[p] = this.retentionPairs[p].Storage == carried ? this.retentionPairs[p] with { Storage = slot } : this.retentionPairs[p];
            }
        }
    }

    // SPEC 15.6.4's abstract-storage sentence in the callee's terms (the owner's O-353 (a), O-360 (a); PLAN G935): the storage that holds
    // the root of a binding of the called function's own abstract Type `hidden` (BU-202's kept Type, StorageAt.Signature; storageBound)
    // holds input i where i's declared Type, or a part it holds by value, is that Type (Value), where i's declared referent or pointee
    // holds it (Content; Chain further), or where a callable the contract hands the body may retain i there (FilledKinds); never by the
    // binding's Origins, which are the caller's, and no storage past a layer of the binding gets one (a raw layer the abstract Type does
    // not show adds no reach of its own). The Type the call binds it to, `bound`, bounds only the reads (SPEC 15.6.4's first sentence,
    // "determined by the instantiated public contract"; the owner's O-353 (a)): a read or chain of reads through an input is retained
    // only by a storage that may retain an Origin inside the input's referent or pointee, or by a raw layer the call writes, so where no
    // value of `bound` can carry a Loan or an address (CanCarryLoan, SPEC 15.6's predicate) the storage keeps no Content or Chain row, and
    // where `bound` is an exclusive borrow in every admitted case, none of an input that lends no exclusive borrow (KeepsRead by `bound`'s
    // layer, LayerReads; O-843 (A), PLAN G2347: the instantiated signature decides, as for a concrete callee); an input's own value (Value: it is, or holds by value, that Type) and a handed callable's fill it keeps whatever `bound` is: what the
    // abstract slot can hold is the callee's terms' question (15.6.4's argument sentence; the owner's O-359 (a), O-360 (a); F's G935
    // ruling 16 (2): mkConcWnBad), and whether it may retain a read the instantiated one (O-353 (a); the owner's C-527 Q1 (a)).
    // `excluded`, the input this storage is written through (its output), keeps nothing here: its own value never (15.6.4: a pointer is
    // never part of its own pointee), and what a read or chain of reads through it gives is that storage's own content.
    private void HiddenKinds(OriginPremiseEnvironment environment, int storage, BoundType hidden, BoundType bound, int excluded)
    {
        var kinds = this.retentionKinds[storage];
        var known = this.Hidden(hidden, kinds.Length);
        var reads = this.CanCarryLoan(bound) ? RetentionKind.Value | RetentionKind.Content | RetentionKind.Chain : RetentionKind.Value;
        var run = this.HeldRun(bound, null, null, this.retentionViews.Instantiated, out _);
        var root = this.LayerReads(run); // The binding's root as a position of `bound` (KeepsRead): an exclusive borrow keeps a read only where it lends.
        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        var brought = this.Bring(environment, storage, hidden, bound, this.Excluded(storage, excluded), excluded); // What the handed callables give the binding's root, under the same bound.
        for (var i = 0; i < kinds.Length; i++)
        {
            // An input with sources takes its own value's row from the instantiated tests that Admits lets through (their Origin fits and
            // pairs stand); a raw input, or one holding a raw part by value, the hold walk's source, takes it here.
            var kind = (i == excluded ? RetentionKind.None : this.RawInput(i) ? known[i] : known[i] & ~RetentionKind.Value) | brought[i];
            kinds[i] |= kind & (this.KeepsRead(environment, root, bound, i) ? reads : RetentionKind.Value);
        }
    }

    // R's exclusion (SPEC 15.6.4): the storage input `output`'s own value is or points to (OwnStorage, not entered past a borrow) never
    // retains that value: a pointer is never part of its own pointee. A storage past a layer inside the value (a Reached entry, the
    // Abstract storage) may hold a part read through it (design-t 14.1).
    private int Excluded(int storage, int output) => output >= 0 && storage == OwnStorage && !this.storageBorrowed.Contains(storage) ? output : -1;

    // How each input's declared Type holds one kept abstract Type, in the callee's view (each computed once per Storages: retentionHidden):
    // over the input's Parts (design-t 13.4), Value where a part with no read is that Type (Identical), Content one read below, Chain
    // deeper; a walk cut at the bound leaves the input's argument a subject (retentionPast): no yes decides the kinds not found.
    private RetentionKind[] Hidden(BoundType hidden, int inputs)
    {
        ref var known = ref CollectionsMarshal.GetValueRefOrAddDefault(this.retentionHidden, hidden, out var met);
        if (!met)
        {
            known = new RetentionKind[inputs];
            for (var i = 0; i < inputs; i++)
            {
                if (this.SignatureInput(i) is not { } declared)
                {
                    continue;
                }

                var (from, count, cut) = this.Parts(declared);
                for (var p = from; p < from + count; p++)
                {
                    var (part, reads, _, _, _) = this.retentionPartList[p];
                    known[i] |= !this.Identical(part, hidden, this.retentionViews.Kept) ? RetentionKind.None
                        : reads == 0 ? RetentionKind.Value : reads == 1 ? RetentionKind.Content : RetentionKind.Chain;
                }

                if (cut)
                {
                    this.retentionPast.Add((this.retentionArguments[i], this.retentionViews.Instantiated.Cases));
                }
            }
        }

        return known!;
    }

    // SPEC 15.6's Type-level predicate (HiddenKinds' bound; the owner's C-527 Q1 (a)): whether a value of a Type can carry a Loan or an
    // address, that is, whether some part of it, through its own storage, its Type arguments and the storage its owning handles own
    // (Holdings' entries that pass a walk on, Passes), is a borrow, a raw pointer, a callable value other than a Function Item or a value
    // of an abstract Type: an entry that does not pass on (a borrow or raw layer, an erased environment, an abstract part) or a part
    // Binding did not bind (it may be any Type). A concrete Closure carries what its captures hold (Holdings' Closure row; SPEC 3.2.1,
    // 15.8.2; the owner's C-527 Q2 (b)); a Function Item and a Scalar hold no entry. It folds the same SPEC 15.6 predicate as
    // MirTypes.HoldsLoans' Loan fact, which Binding does not read (MIR); HoldsLoans keeps its own walk for its modes and its write fact.
    // They disagree only at a part Binding did not bind (HoldsLoans: no Loan; here: carries, failing closed); PLAN's open issue: one
    // publisher, TyCtxt, that both read. It decides no Loan, holder or write. At Binding's Limit it answers true and makes the contract
    // the Limit (retentionLimit, as Parts). A walk over a Type's storage, it has no bound (G408B-9 R1, G408B-16): each Type is
    // walked once per query (retentionCarried), so a recursive Type ends; its repeat adds nothing its first meeting lacks.
    private bool CanCarryLoan(BoundType type)
    {
        this.retentionCarried.Clear();
        var complete = true;
        var carries = this.MayCarry(type, this.retentionViews.Instantiated.Cases, ref complete); // Both callers read an instantiated Type.
        this.retentionLimit |= !complete; // Undecided at Binding's Limit: the contract's Limit (F's C-527 ruling 2, C2).
        return carries;
    }

    // G408B-6 (3), G408B-16: whether a holder the rows name can carry a Loan or an address (CanCarryLoan), where a walk of the computation
    // was undecided past its bound (retentionPast): the result and each holder the output walks entered (retentionHolders). Where none
    // can, no retention verdict reads the undecided answer, and the rows decide.
    private bool HolderCarries(BoundType result) => this.CanCarryLoan(result) || this.AnyCarries(this.retentionHolders);

    // G408B-17 (SPEC 15.6.4: retention is per argument): whether a value of one of a list's Types can carry a Loan or an address
    // (CanCarryLoan): the holders (HolderCarries), or the subjects of the findings a walk left undecided past its bound (retentionPast),
    // where none that can carry means that what a holder would retain there carries nothing, whatever the walk would have found, so the
    // rows decide. One query: a Type met for one entry, a repeated one included, adds nothing for another. Each entry is read in the
    // cases of the view it was read in.
    private bool AnyCarries(List<(BoundType? Type, PairCase[] Cases)> subjects)
    {
        this.retentionCarried.Clear();
        var (carries, complete) = (false, true);
        for (var i = 0; !carries && i < subjects.Count; i++)
        {
            carries = this.MayCarry(subjects[i].Type, subjects[i].Cases, ref complete);
        }

        this.retentionLimit |= !complete; // As CanCarryLoan's.
        return carries;
    }

    // SPEC 15.6.4 ("retained only by a result or storage that can hold a value of its Type"), 15.6 Holders (t-restart R2.3): whether
    // `holder` (where `rooted`: the result, an exclusive parameter's referent) or a part it holds by value or past an exclusive layer can
    // hold a value of an input's Type or of a part the input holds by value (retentionHoldParts' first `inputs`): one Type, Origins erased
    // (Fits), or an abstract part. A may-filter for CallMayCarry and a sound over-approximation of CanHold's test at the instance, which
    // stays the judgment (CanHold reads a computation's state; CallMayCarry runs outside any). Past StorageBound Types it answers true, and
    // the record decides; at Binding's Limit it also clears `complete`, as MayCarry.
    private bool MayHold(BoundType holder, bool rooted, int inputs, PairCase[] cases, ref bool complete)
    {
        var parts = this.retentionHoldParts;
        this.retentionHoldSeen.Clear();
        var whole = this.HoldParts(holder, rooted, true, cases, ref complete);
        var holds = !whole;
        for (var h = inputs; !holds && h < parts.Count; h++)
        {
            for (var i = 0; !holds && i < inputs; i++)
            {
                holds = Abstract(parts[h]) || this.Fits(parts[h], parts[i], default);
            }
        }

        parts.RemoveRange(inputs, parts.Count - inputs);
        return holds;
    }

    // MayHold's fold, MayCarry's over HeldRun: `type` where `held`, and the parts it holds by value (the entries that pass on), on a
    // holder's side (`layers`) also past an exclusive layer, held from there, appended to retentionHoldParts, each Type once per state;
    // false past StorageBound Types or at Binding's Limit (the latter clears `complete`).
    private bool HoldParts(BoundType type, bool held, bool layers, PairCase[] cases, ref bool complete)
    {
        if (!this.retentionHoldSeen.Add((type, held)))
        {
            return true;
        }

        if (held)
        {
            this.retentionHoldParts.Add(type);
        }

        var run = this.HeldRun(type, null, null, new(null, cases), out var whole);
        complete &= whole;
        whole &= this.retentionHoldSeen.Count <= StorageBound;
        for (var i = run.Start; whole && i < run.End; i++)
        {
            var entry = this.retentionHeld[i];
            if (entry.Part is { } part && (Passes(entry) || (layers && entry.Step == HoldStep.Exclusive)))
            {
                whole = this.HoldParts(part, held || entry.Step == HoldStep.Exclusive, layers, cases, ref complete);
            }
        }

        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        return whole;
    }

    // CallMayCarry's parameter: nothing passes through a shared borrow; an exclusive one passes what its referent can carry; any other, itself.
    private bool ParameterMayCarry(BoundType parameter, PairCase[] cases, ref bool complete)
        => parameter is not { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref or SemanticsKind.ObjRef } &&
            this.MayCarry(parameter is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Uniq or SemanticsKind.ObjUniq } ? parameter.Components[0] : parameter, cases, ref complete);

    // CanCarryLoan's fold over Holdings: a Type and, through the entries that pass on, its parts, read in `cases` (the producer reads each
    // entry in them, so the recursion's read is the identity). Undecided at Binding's Limit, it answers true and clears `complete`, which its
    // caller reads: a computation's caller makes the contract the Limit; it sets no field itself.
    private bool MayCarry(BoundType? type, PairCase[] cases, ref bool complete)
    {
        if (type is null)
        {
            return true;
        }

        if (!this.retentionCarried.Add((type, cases)))
        {
            return false;
        }

        var run = this.HeldRun(type, null, null, new(null, cases), out var whole);
        complete &= whole;
        var carries = !whole;
        for (var i = run.Start; !carries && i < run.End; i++)
        {
            var entry = this.retentionHeld[i];
            carries = !Passes(entry) || this.MayCarry(entry.Part, cases, ref complete);
        }

        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        return carries;
    }

    // Whether input i is a raw pointer or holds a raw layer stating no Origin by value (a hold-walk source, retentionRawSources; RawSource).
    private bool RawInput(int input)
    {
        foreach (var (raw, _) in this.retentionRawSources)
        {
            if (raw == input)
            {
                return true;
            }
        }

        return this.retentionArguments[input] is { IsPointer: true };
    }

    // Whether the instantiated tests (the closure, CanHold, pairs) may give a position input `input`'s row: anywhere but in the callee's kept
    // abstract Type's binding (Parametric), where only an input the callee's terms admit (Hidden: it is, holds or reads that Type) keeps it,
    // with the instantiated Origin fits and pairs (R1.3); a handed callable's rows come by Bring at the binding's root. It reads
    // the walk state's Signature, the kept Type, never the instantiated part there: every binding admits the same inputs.
    private bool Admits(BoundType? signature, int input)
        => !this.Parametric(signature) || this.Hidden(signature!, this.retentionArguments.Count)[input] != RetentionKind.None;

    // SPEC 8.2.3 ("identity is closed under replacement inside any Type"), 15.6.4 ("only where the premises make it one"): whether a Type
    // is the Type `hidden`, whatever their Origins: one Type with Origins erased (Fits, a pair layer by one of its admitted cases), or one
    // that a body of `view` can make it, by Binding.TypeIdentity over the view's whole premises (OneButForOrigins), `view` being the body
    // the comparison stands in (retentionViews): the callee's in its kept reading, whose own premises hold there also for Types naming an
    // enclosing function's parameters (nestIdBad: `(T, E)` and `(T, D)` under g's `E is D`, T outer's), the calling definition's in the
    // instantiated one; rvPremBad `T is V`, structIdBad `Bx<E>` and `Bx<D>` under `E is D`. The one Type test of the walks that judge a
    // kept Type: Hidden's and Meets' (over Parts) and the write test's (Writes: HandedTypes). View keeps two
    // own abstract Types of one class distinct, so erased reference identity alone does not decide it; a view without an identity premise
    // is decided by Fits alone (OneButForOrigins' own guard). A `hidden` that a body can give a form holding the Type by value counts as
    // the Type (InForm): its storage holds the value as that part.
    private bool Identical(BoundType declared, BoundType hidden, RetentionView view)
        => this.Fits(declared, hidden, view) || (view.Premises is { } premises &&
            (this.OneButForOrigins(declared, hidden, premises) || (hidden.IsAbstractType && this.CanCarryLoan(declared) && this.InForm(declared, hidden, premises, view))));

    // Whether a form of `whole` (FormRun) holds a value of `part`'s Type by value (HeldByValue, an rc or arc payload's included: SPEC
    // 15.6.4's "a part it holds by value", PLAN G2082), at any depth of forms and parts, each Type entered once (retentionFormed); past
    // StorageBound Types it may (SPEC 15.6.4: an unproven absence of retention never permits access).
    private bool InForm(BoundType part, BoundType whole, BindingScope premises, RetentionView view)
    {
        var found = Walk(whole);
        this.retentionFormed.Clear();
        return found;

        bool Walk(BoundType type)
        {
            if (!this.retentionFormed.Add(type))
            {
                return false;
            }

            var run = this.FormRun(type, view, out var complete);
            this.retentionLimit |= !complete;
            var found = this.retentionFormed.Count > StorageBound;
            for (var i = run.Start; !found && i < run.End; i++)
            {
                found = this.retentionHeld[i] is { Part: { } held } entry && this.HeldByValue(type, entry) &&
                    (this.Fits(part, held, view) || this.OneButForOrigins(part, held, premises) || Walk(held));
            }

            this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
            return found;
        }
    }

    // Whether a handed callable may write a position's Type (Fill.Writes; SPEC 15.6.4 "through its writes", "never through a shared
    // Loan", 5.2.1 condition 3): a value that a call of it writes (WrittenParts) is of that Type, Origins erased and under the identity
    // premises of the reading's view (Identical; SPEC 8.2.3: under `T is U` a writer of U writes T). Each part met before it that is
    // undecided (WrittenPart) makes the contract the Limit, or Unsupported, never "writes nothing".
    private bool Writes(BoundType callable, BoundType position, RetentionView view)
    {
        var within = this.WrittenParts(callable, view);
        foreach (var part in this.retentionWritten)
        {
            if (this.Identical(part.Type, position, view))
            {
                return true;
            }

            this.retentionLimit |= !part.Complete;
            this.retentionUnsupported |= part.Unsupported;
        }

        if (!within)
        {
            this.retentionPast.Add((position, view.Cases)); // Undecided past the bound (Enters). Its subject: the Type written, in its view.
        }

        return false;
    }

    // BU-225's one walk: every value that a call of a Function Type writes or is given by value, from each parameter's own value
    // (WriteWalk), into retentionWritten in preorder; whether it met none past StorageBound (Past).
    private bool WrittenParts(BoundType callable, RetentionView view)
    {
        this.retentionReaches.Clear();
        this.retentionWritten.Clear();
        foreach (var parameter in TyCtxt.Inputs(callable))
        {
            this.WriteWalk(parameter, HoldStep.Inline, 0, view);
        }

        return !Past(this.retentionReaches, StorageBound);
    }

    // WrittenParts' walk: a value of a Type and the values that a call writes through it, by the entries the hold walk steps through
    // (Holdings). Two facts, each decided by its own predicate at every layer (WriteReach): the call writes what the Type hides
    // wherever the walk meets it through no shared layer (BU-225, HiddenWritableBelow: a part held by value, the parameter's own value
    // included, so a by-value `set: (T, E)` writes T; an exclusive layer's referent; a raw layer's pointee), and it writes a value of the
    // Type wherever the walk meets it in a value the call stores anew (BU-1, FreshBelow: past an owning handle in storage the call writes,
    // a fresh handle brings a new payload, `set: (uniq/(rc/T) during u, E)`; never past a borrow, `set: (uniq/(ref/T during a) during u,
    // E)`, whose referent is never fresh, PLAN G993). `reach` is the step into the storage the walk stands in: Inline in the parameter's
    // own value, Exclusive in storage the call writes, Own in a value it stores there anew. Each (Type, reach) entered at the shallowest
    // depth it is met at (Enters, retentionReaches). A Type's entries are FormRun's, whose incomplete run leaves the part undecided.
    private void WriteWalk(BoundType? type, HoldStep reach, int depth, RetentionView view)
    {
        if (type is null)
        {
            return;
        }

        ref var shallowest = ref CollectionsMarshal.GetValueRefOrAddDefault(this.retentionReaches, (type, reach), out var met);
        if (!Enters(ref shallowest, ref met, depth, StorageBound))
        {
            return;
        }

        // A part is undecided for its reader alone (Writes), which may have its answer before it: the computation's own fact is kept.
        var unsupported = this.retentionUnsupported;
        this.retentionUnsupported = false;
        var run = this.FormRun(type, view, out var complete);
        this.retentionWritten.Add(new(type, complete, this.retentionUnsupported));
        this.retentionUnsupported = unsupported;
        for (var i = run.Start; i < run.End; i++)
        {
            var entry = this.retentionHeld[i];
            if (this.WriteReach(type, entry, reach) is { } next)
            {
                this.WriteWalk(entry.Part, next, depth + 1, view);
            }
        }

        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
    }

    // The reach past one entry of WriteWalk's walk, null where the walk stops; only Inline, Exclusive and Own occur: in a value stored
    // anew, Own where FreshBelow passes; elsewhere, where HiddenWritableBelow passes, the same reach past a part held by value and Exclusive
    // past an exclusive or raw layer; in storage the call writes, Own past an owning handle (rc, arc; HiddenWritableBelow stops there: its
    // payload is read only).
    private HoldStep? WriteReach(BoundType type, in Hold entry, HoldStep reach)
    {
        if (reach == HoldStep.Own)
        {
            return this.FreshBelow(type, entry) ? HoldStep.Own : null;
        }

        var through = this.HiddenWritableBelow(type, entry.Step);
        return this.ByValue(type, entry) && through ? reach
            : (entry.Step == HoldStep.Exclusive || (entry.Flags & HoldFlags.Raw) != 0) && through ? HoldStep.Exclusive
            : reach == HoldStep.Exclusive && entry.Step == HoldStep.Own && (entry.Flags & HoldFlags.ReadOnly) != 0 ? HoldStep.Own
            : null;
    }

    // R (PLAN G935; the owner's O-359 (a); SPEC 15.6.4 "decided per argument, never per Origin"): a position that names no Origin holds each
    // source that names none (a part an input holds by value) where it can hold its value and R's Origin test lets the storage keep the
    // input (MayRetain): both are leaves (R1.2), so the position is the source's Type, Origins erased (Fits); an abstract part keeps such a
    // source by a callable's fill (FilledKinds), whatever its node; never by a raw layer's pointee holding any Type (CanHold's RawStorage
    // arm is a borrow formed within raw storage, not a value stored at the layer: keeperTupOk); `excluded` (an input written through, R's
    // exclusion) none.
    private void UnnamedKinds(int storage, BoundType? type, BoundType? signature, int excluded)
    {
        var kinds = this.retentionKinds[storage];
        foreach (var source in this.retentionSources)
        {
            if (source.Node < 0 && source.Input != excluded && (kinds[source.Input] & RetentionKind.Value) == 0 && type is not null &&
                this.MayRetain(kinds, storage, source.Input) && this.Admits(signature, source.Input) && this.Fits(type, source.Own!, this.retentionViews.Instantiated))
            {
                kinds[source.Input] |= RetentionKind.Value;
            }
        }
    }

    // R's Origin test (SPEC 15.6.4: "one that may retain any other Origin of an argument carries the argument's Loans where it can hold a
    // value of its Type, of a part it holds by value, or a borrow formed through it"; the owner's O-435 (a), F's G935 rulings 81, 83):
    // 15.6.4 decides "may retain" for the result or storage as a whole and "where it can hold" for the positions inside it, so a storage
    // may keep an input by a source that names no Origin always where the input's Type states none (O-364 (a) (2): CanHold alone), else
    // only where the storage as a whole may retain one of the input's Origins by the contract. So an Origin-free result or storage keeps none
    // of such an input's parts (pr's i32 result, `*y: i32`). The test reads the storage's targets' Origin test (retentionNamed: the closure
    // from one of them reaching an occurrence of the input, whatever Content the target keeps, KeepsRead), made before any position, and
    // `kinds`, the storage's row built so far: what its positions and fills walked earlier added; so it holds in either walk order (each
    // position's node is also a target of its storage: Position, Admitted, AbstractPositions; the rows of sources that name no Origin are
    // gated here; RetentionTest.AResultOrStorageThatMayRetainAnArgumentsOriginKeepsEveryPartItCanHold's mk2o, putSo); in HiddenKinds' fill,
    // also HiddenKinds' rows in the callee's terms. Read by both readers of such a source: UnnamedKinds and FilledKinds.
    private bool MayRetain(RetentionKind[] kinds, int storage, int input)
        => kinds[input] != RetentionKind.None || this.retentionNamed[(storage * this.retentionArguments.Count) + input] || !this.retentionArguments[input].CarriesAnyOrigin;

    // The hold walk's kinds of the walk made (retentionKept, one array per storage, none set), for the computation's input count.
    private List<RetentionKind[]> Kept(int inputs)
    {
        var kept = this.retentionKept;
        if (kept.Count > 0 && kept[0].Length != inputs)
        {
            kept.Clear();
        }

        for (var s = 0; s < this.storageTypes.Count; s++)
        {
            if (s == kept.Count)
            {
                kept.Add(new RetentionKind[inputs]);
            }

            Array.Clear(kept[s]);
        }

        return kept;
    }

    // An output's record from the storages' kinds and pairs (Storages): its root's, the storages past it joined by Origin-erased Type, each
    // storage in one entry (an Origin-only difference between them is in their pairs, DECISIONS R4-M154, Revision 2), the Abstract one
    // where the walk met an abstract part or a handed callable's write keeps a row there (retentionFilled), and All, their join with every
    // one of their pairs; none untied (only a result position unties, DECISIONS BU-278); null where the call keeps nothing there. Read in
    // the callee's terms, it names the callee (Kept) and which kept Types the walk met a handed callable writes (Handed, HandedTypes).
    private OutputRetention? Written(int output)
    {
        var kinds = this.retentionKinds;
        var inputs = kinds[OwnStorage].Length;
        var all = new RetentionKind[inputs];
        var reached = this.retentionEntries;
        reached.Clear();
        var assigned = Reused(ref this.retentionAssigned, kinds.Count);
        Array.Clear(assigned, 0, kinds.Count);
        for (var s = ResultStorage + 1; s < kinds.Count; s++)
        {
            if (assigned[s] || this.Whole(s))
            {
                continue;
            }

            var (erased, join, members) = (this.types.Erase(this.storageTypes[s]!), new RetentionKind[inputs], this.Members());
            for (var t = s; t < kinds.Count; t++)
            {
                if (!assigned[t] && !this.Whole(t) && ReferenceEquals(this.types.Erase(this.storageTypes[t]!), erased))
                {
                    (assigned[t], members[t]) = (true, true);
                    Join(join, kinds[t]);
                }
            }

            Join(all, join);
            reached.Add((erased, new(join, this.Pairs(join, members), RetentionUntie.None)));
        }

        var hidden = this.AbstractHolder();
        if (hidden)
        {
            reached.Add((null, new([.. kinds[AbstractStorage]], this.Pairs(kinds[AbstractStorage], AbstractStorage), RetentionUntie.None)));
            Join(all, kinds[AbstractStorage]);
        }

        var any = false;
        for (var i = 0; i < inputs; i++)
        {
            any |= kinds[OwnStorage][i] != RetentionKind.None || all[i] != RetentionKind.None;
        }

        if (!any)
        {
            return null;
        }

        var own = new StorageRetention([.. kinds[OwnStorage]], this.Pairs(kinds[OwnStorage], OwnStorage), RetentionUntie.None);
        var joined = this.Members();
        Array.Fill(joined, true, ResultStorage + 1, kinds.Count - ResultStorage - 1);
        joined[AbstractStorage] = hidden;
        var kept = this.retentionParametric ? this.retentionCallee : null;
        return new(output, own, [.. this.storageOwn.Distinct()], [.. reached], new(all, this.Pairs(all, joined), RetentionUntie.None), kept, kept is null ? [] : this.HandedTypes());
    }

    // Whether the walk made has an Abstract storage (an abstract part it met at a position, or a handed callable's write kept there): its
    // holder, what that part hides, may be any Type, so it is named for HolderCarries (Written's entry, ResultWrites' read).
    private bool AbstractHolder()
    {
        var hidden = this.storagePositions.Exists(static x => x.Storage == AbstractStorage) || this.retentionFilled;
        if (hidden)
        {
            this.retentionHolders.Add((null, this.retentionViews.Instantiated.Cases));
        }

        return hidden;
    }

    // OutputRetention.Handed (SPEC 15.6.4 "or where a callable the instantiated contract hands the callee's body ... through its result
    // or its writes"; PLAN G935, C-370, the owner's O-398 (a)): each kept Type the output's walk met (storageKept) that a callable the
    // callee's declaration hands its body (retentionHanded's Declared) writes, by
    // the write test (Writes), erased as TyCtxt.EntryType names it; input-agnostic. One Writes walk per (kept Type,
    // callable) until one writes it; none where the contract hands no callable; an array only where one does.
    private BoundType[] HandedTypes()
    {
        var written = this.retentionHandedTypes;
        written.Clear();
        foreach (var kept in this.storageKept)
        {
            if (this.HandWrites(kept))
            {
                written.Add(this.types.Erase(kept));
            }
        }

        return written.Count == 0 ? [] : [.. written];
    }

    // Whether a callable the callee's declaration hands its body (retentionHanded's Declared) writes a kept Type (Writes): the one test of
    // OutputRetention.Handed (HandedTypes).
    private bool HandWrites(BoundType kept)
    {
        foreach (var entry in this.retentionHanded)
        {
            if (entry.Declared is { Kind: BoundTypeKind.Function } callable && this.Writes(callable, kept, this.retentionViews.Kept))
            {
                return true;
            }
        }

        return false;
    }

    // Whether every layer of a source's path (RetentionSource.Path: the layers the premise catalog's well-formedness rule does not relate to
    // the layer above, Revision 10) outlives a position's Origin by its closure (marked `stamp`; OriginPremiseClosure.Outlives), the
    // conjunction its fit is.
    private bool Fitted(OriginPremiseEnvironment environment, in RetentionSource source, int[] marks, int stamp)
    {
        for (var i = source.Path.Start; i < source.Path.Start + source.Path.Count; i++)
        {
            if (!environment.Closure.Outlives(this.retentionPaths[i], marks, stamp))
            {
                return false;
            }
        }

        return true;
    }

    // The pairs of a source's path layers a position's closure (marked `stamp`) misses with the position's Origin, appended to
    // retentionConjuncts as a run (Start, Count): the conjunction the call's solved Origins judge, where each such layer's Origin the
    // call's Subst brings (Instantiated); none (Count 0) where the closure reaches each layer or a missed one is no Subst Origin, whose
    // relation no solved Origin decides.
    private (int Start, int Count) Conjunction(OriginPremiseEnvironment environment, in RetentionSource source, int[] marks, int stamp, BoundOrigin position)
    {
        var start = this.retentionConjuncts.Count;
        for (var i = source.Path.Start; i < source.Path.Start + source.Path.Count; i++)
        {
            var layer = this.retentionPaths[i];
            if (environment.Closure.Outlives(layer, marks, stamp))
            {
                continue;
            }

            if (this.Instantiated(environment, layer) is not { } longer)
            {
                this.retentionConjuncts.RemoveRange(start, this.retentionConjuncts.Count - start);
                return (start, 0);
            }

            this.retentionConjuncts.Add((longer, position));
        }

        return (start, this.retentionConjuncts.Count - start);
    }

    // A storage's conjunction for an input (the run of retentionConjuncts from `start`), kept where the position can hold the source
    // (`holds`) and the storage does not already list it, else dropped.
    private void Conjoined(int storage, int input, int start, int count, bool holds)
    {
        var listed = !holds;
        foreach (var (s, i, from, n) in this.retentionPairs)
        {
            listed |= s == storage && i == input && this.SameConjunction(from, n, start, count);
        }

        if (listed)
        {
            this.retentionConjuncts.RemoveRange(start, count);
            return;
        }

        this.retentionPairs.Add((storage, input, start, count));
    }

    // Whether two runs of retentionConjuncts are one conjunction.
    private bool SameConjunction(int a, int count, int b, int other)
    {
        var same = count == other;
        for (var k = 0; same && k < count; k++)
        {
            same = this.retentionConjuncts[a + k] == this.retentionConjuncts[b + k];
        }

        return same;
    }

    // A node's Origin where the call's Subst brings it (retentionInstantiated), else null.
    private BoundOrigin? Instantiated(OriginPremiseEnvironment environment, int node)
        => environment.Closure.Origin(node) is { } origin && this.retentionInstantiated.Contains(origin) ? origin : null;

    // The conjunctions of one storage (retentionPairs) whose input `kinds` does not already give Value, each once.
    private (int Input, BoundOrigin Longer, BoundOrigin Shorter, bool Joined)[] Pairs(RetentionKind[] kinds, int storage)
    {
        if (this.retentionPairs.Count == 0)
        {
            return [];
        }

        var members = this.Members();
        members[storage] = true;
        return this.Pairs(kinds, members);
    }

    // The conjunctions of the storages marked in `members` (retentionPairs) whose input `kinds` does not already give Value, each once, as a
    // record's pairs (a pair after the first of its conjunction Joined).
    private (int Input, BoundOrigin Longer, BoundOrigin Shorter, bool Joined)[] Pairs(RetentionKind[] kinds, bool[] members)
    {
        List<(int Input, int Start, int Count)>? listed = null;
        foreach (var (storage, input, start, count) in this.retentionPairs)
        {
            var open = members[storage] && (kinds[input] & RetentionKind.Value) == 0;
            if (open && !(listed ??= []).Exists(x => x.Input == input && this.SameConjunction(x.Start, x.Count, start, count)))
            {
                listed.Add((input, start, count));
            }
        }

        var pairs = new List<(int Input, BoundOrigin Longer, BoundOrigin Shorter, bool Joined)>();
        foreach (var (input, start, count) in listed ?? [])
        {
            for (var k = 0; k < count; k++)
            {
                pairs.Add((input, this.retentionConjuncts[start + k].Longer, this.retentionConjuncts[start + k].Shorter, k > 0));
            }
        }

        return pairs.Count == 0 ? [] : [.. pairs];
    }

    // The storages of the walk made, none marked (Pairs' members), reused.
    private bool[] Members()
    {
        var members = Reused(ref this.retentionMembers, this.storageTypes.Count);
        Array.Clear(members, 0, this.storageTypes.Count);
        return members;
    }

    // What the untie test leaves out (Reaches; SPEC 15.6 Holders, 15.6.4): the relations that a Type's well-formedness gives, a domain's
    // (OriginPremiseRule.Domain) among them, and the equal Origins of one Type read by its identity (Associated; PLAN G2515). They say what a
    // position may keep (the other closures follow them), never that its value is an argument's, which alone ties it. Nor does an abstract part's owned
    // atom (StatesOrigins): no premise makes a value one of such a part's, so Reaches counts no occurrence of one.
    private static OriginPremiseRules TieLeavesOut => OriginPremiseRules.Of(OriginPremiseRule.Associated).With(OriginPremiseRule.Domain).With(OriginPremiseRule.Evidence);

    // The nodes the premise closure from a node reaches without the edges of `excluded`, once per computation and rule (OriginPremiseClosure.Close's
    // work, OriginProofMetrics measured; SPEC 15.6.4, PLAN G2301): the Own closure leaves out OriginPremiseRule.Handed, the relations of the
    // callables the contract hands its body, the Whole closure (the empty set: none left out) follows them; where the graph holds no edge
    // of `excluded` both are one closure. A result may keep what a relation of any Semantics case lets it: the case of every borrow follows each edge that
    // needs borrows, and an edge that needs a binder to be none (OwnerCases) is followed in the cases where it is, each with its own edges alone.
    private ReadOnlySpan<int> Closure(OriginPremiseEnvironment environment, int target, OriginPremiseRules excluded)
    {
        excluded = environment.Closure.HasEdges(excluded) ? excluded : default; // Nothing to leave out: one closure (F8).
        if (!this.retentionClosures.TryGetValue((target, excluded), out var run))
        {
            var closure = environment.Closure;
            var start = this.OriginProofMetrics is null ? 0 : Stopwatch.GetTimestamp();
            var (pattern, first) = (BorrowPattern.None, this.retentionClosureNodes.Count);
            do
            {
                if (!closure.IsCase(closure.OwnerCases.Less(pattern)))
                {
                    continue;
                }

                closure.Close(target, -1, CaseSet(BorrowPattern.All.Less(pattern), BorrowPattern.All), excluded);
                this.OriginProofMetrics?.Closure(closure, this.originPremiseDepth > 1, Stopwatch.GetTimestamp() - start);
                for (var k = 0; k < closure.LastWork.Insertions; k++)
                {
                    if (pattern.IsNone || this.retentionClosureNodes.IndexOf(closure.ReachedNode(k), first) < 0)
                    {
                        this.retentionClosureNodes.Add(closure.ReachedNode(k));
                    }
                }
            }
            while (!(pattern = pattern.Next(closure.OwnerCases)).IsNone);
            run = (first, this.retentionClosureNodes.Count - first);

            this.retentionClosures.Add((target, excluded), run);
        }

        return CollectionsMarshal.AsSpan(this.retentionClosureNodes).Slice(run.Start, run.Count);
    }

    // Marks, in a reader's own array, the nodes a position's closure reaches (Closure), with the stamp returned: what Fitted, Conjunction and
    // Lasts ask of it (OriginPremiseClosure.Outlives).
    private int Mark(OriginPremiseEnvironment environment, int node, OriginPremiseRules excluded, int[] marks)
    {
        var stamp = ++this.retentionStamp;
        foreach (var reached in this.Closure(environment, node, excluded))
        {
            if (reached < marks.Length)
            {
                marks[reached] = stamp;
            }
        }

        return stamp;
    }

    // Whether the Whole closure from a node, without the rules of TieLeavesOut, reaches an occurrence of an input (the untie test).
    private bool Reaches(OriginPremiseEnvironment environment, int node, (int[] First, int[] Next, int[] SourceFirst, int[] SourceNext, int[] Marks) links)
    {
        foreach (var reached in this.Closure(environment, node, TieLeavesOut))
        {
            if (reached < links.First.Length && links.First[reached] >= 0 && environment.Closure.Origin(reached)?.OwnedType is null)
            {
                return true;
            }
        }

        return false;
    }

    // An output's hold walk (Held from each of its holds: the result's whole Type, or each position of input j's storages the storage walk
    // emits with the Type its declaration writes there and the instance holding it, DECISIONS BU-52; each position once per HeldIn and
    // storage) and what it keeps, by storage (retentionKept; C-352: the rows of a raw layer belong to the storage holding it, never to
    // every storage of the output): at a raw layer the output may write, not lent, the raw sources' own values (Held), and at an abstract
    // part the walk met at no position rule 3's fill alone, in the Abstract storage (HiddenFills; BU-225); and at a storage where it met a
    // raw layer stating no Origin that the output writes, the old value `exchange` or `swap` (`transfer`, the declaring-identity key)
    // moves there (Moved, SPEC 15.7). It unties nothing: a raw layer reaches no storage the body does not own (SPEC 15.6, S2-h4).
    private void Hold(int output, ReadOnlySpan<(HoldAt At, int Storage)> holds, Transfer transfer)
    {
        this.retentionMet.Clear();
        var count = this.storageTypes.Count;
        var met = Reused(ref this.retentionHolding, count);
        Array.Clear(met, 0, count);
        foreach (var (at, storage) in holds)
        {
            met[storage] |= this.Held(at, output, storage, HeldIn.Storage);
        }

        this.HiddenFills(output);
        for (var s = 0; s < count; s++)
        {
            if ((met[s] & Holding.Unstated) != 0)
            {
                Moved(transfer, output, this.retentionKept[s]); // SPEC 15.7: the old value a target moves here.
            }
        }

        for (var s = 0; s < count; s++)
        {
            Join(this.retentionKept[AbstractStorage], this.retentionKept[s]); // What an abstract part hides may be any Type: every storage's rows.
        }
    }

    // SPEC 15.6.4, 5.7 Calls (DECISIONS R4-M116 items 2 and 5, R-B2, BU-30, BU-35, BU-40), the hold walk: a position of `output` the call may
    // write or lend, a hold (Hold's: the result's whole Type, or a position of input j's writable storage) or a position below one, in
    // `storage` (the hold's: a value stored at a position brings its whole Type there), with `written`, the Type a struct's Field or an enum's
    // Case payload declares there while it is a Tuple, a fixed array or a raw layer (Written; null elsewhere: off a declaration, or below a
    // Type parameter or another part it does not write inline), the instance holding it there (`holder`, whose case a declared slot's step
    // reads, SPEC 15.3.5; DECISIONS BU-44), and where it is met (`held`): Lent below a borrow in the result (BorrowReferent: a borrow layer, a pair
    // layer admitting only borrows, a Slice's or UniqSlice's elements), Dependency in a Type argument that is no part by value (ByValue: a
    // Loan entry, row 3b), whose layers give nothing. Each raw source of an input other than `output` is kept at a `during self` layer or
    // a pair layer's raw case, which state no Origin the closure judges, and an input at an abstract part only where the computation is an
    // erased callee's (HiddenFill: rule 3, DECISIONS BU-66; a handed callable's by its composed record, Bring; no premise makes an abstract
    // part such storage); at a raw layer without
    // an Origin the output may write, not lent, each raw source by its own value (SPEC 15.6.4, "the argument's own value ... is retained
    // only by a result or storage that can hold a value of its Type"), at a lent one nothing (the call writes nothing there, and a borrow's
    // referent is no stored content, 15.3.5); a pointer is never part of its own pointee. A raw layer steps by StepOf (its Origin,
    // DECISIONS BU-24): Unstated is what the call writes there, not lent (Holding.Unstated, which Moved reads); no raw layer unties
    // (SPEC 15.6, S2-h4). A value stored at a writable position brings its whole Type (BU-1), so the walk goes below every layer that
    // stores (IsCallable), as RetentionParts' writable positions do, and into a struct's or enum's stored content, never past a raw layer stating no Origin (no borrow: past it no
    // storage is retained, SPEC 15.6.4). What a position gives depends on its Type, `written`, its holder, `held` and `storage` alone and
    // only accumulates, so each position is walked once per HeldIn, storage and output (retentionMet): the work is linear in the
    // distinct positions per storage, not in the paths to them through the interned Types (V16). A struct or enum whose storage is a Limit, a
    // growing one among them (PrepareTypeStorage's limits, DECISIONS BU-12), makes the contract CallRetention.Limit; Rejected storage is
    // walked as far as it substitutes (Readable, BU-36), and a part that does not (null) holds nothing.
    private Holding Held(in HoldAt at, int output, int storage, HeldIn held)
    {
        if (at.Type is not { } type)
        {
            return Holding.None; // A part that does not substitute (BU-36).
        }

        var written = Written(at.Written);
        var holder = written is null ? null : at.Holder;
        if (!this.retentionMet.Add((new(type, written, holder), held, storage)))
        {
            return Holding.None;
        }

        var run = this.HeldRun(type, written, holder, this.retentionViews.Instantiated, out var complete);
        if (!complete)
        {
            this.retentionLimit = true;
            return Holding.None;
        }

        HoldStep? step = null;
        var refers = run.End > run.Start;
        var stepped = false;
        var hidden = false;
        var places = held != HeldIn.Dependency; // A Type argument's layers and abstract parts are no storage.
        for (var i = run.Start; i < run.End; i++)
        {
            var entry = this.retentionHeld[i];
            var layer = (entry.Flags & HoldFlags.Raw) != 0;
            step ??= layer && places ? entry.Step : null;
            refers &= Dereference(entry);
            stepped |= layer && places && (entry.Step != HoldStep.Address || held != HeldIn.Lent);
            hidden |= places && entry.Step == HoldStep.Abstract;
        }

        foreach (var (input, kind) in this.retentionRawSources)
        {
            this.retentionKept[storage][input] |= input != output && stepped ? kind ?? RetentionKind.Value : RetentionKind.None;
        }

        if (hidden)
        {
            this.HiddenFill(storage, type, output); // An abstract part: a callable's fill, per input (R1.3).
        }

        var met = step == HoldStep.Address && held != HeldIn.Lent ? Holding.Unstated : Holding.None;
        var below = held == HeldIn.Storage && output == CallRetention.ResultOutput && refers ? HeldIn.Lent : held;
        if (type.Symbol?.LibraryDeclaration == KimiDeclarationId.UniqSlice)
        {
            this.retentionLimit |= !this.StoredRun(type, holder, this.retentionViews.Instantiated); // Its raw Field, until U3b reads entries.
            run.End = this.retentionHeld.Count;
        }

        for (var i = run.Start; i < run.End; i++)
        {
            var part = this.retentionHeld[i];
            if ((part.Flags & HoldFlags.Raw) != 0 && part.Step == HoldStep.Address)
            {
                continue; // A raw layer stating no Origin: no borrow, so past it no storage is retained (SPEC 15.6.4).
            }

            var next = part.Step == HoldStep.Loan && !this.ByValue(type, part) ? HeldIn.Dependency : below;
            met |= part.Step == HoldStep.Abstract ? this.HeldComponents(at, type, output, storage, below)
                : this.Held(new(part.Part, part.Written, part.Holder), output, storage, next);
        }

        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        return met;
    }

    // Rule 3's fill of what each abstract part an input's walk meets at no position hides (storageHidden; PLAN G963, DECISIONS BU-225),
    // in the Abstract storage, the storage it hides (HiddenFill, as the hold walk's at an abstract part). The part's own value is the
    // callee's, not written, so no hold walk of the part: nothing at a raw layer among its components (SPEC 15.6.4: a raw layer the
    // abstract Type does not show adds no reach of its own).
    private void HiddenFills(int output)
    {
        foreach (var part in this.storageHidden)
        {
            this.HiddenFill(AbstractStorage, part, output);
        }
    }

    // SPEC 15.6.4's abstract-Type sentence (rule 3; DECISIONS BU-66; PLAN G935 R1.3, per input): at an abstract part, each raw source but
    // `output` keeps its own value in `storage` where the computation is an erased callee's (retentionErased: its implementation may retain any input there); the one fill of a
    // raw source at an abstract part, whether the part is a position (Held) or not (HiddenFills).
    private void HiddenFill(int storage, BoundType part, int output)
    {
        foreach (var (input, kind) in this.retentionRawSources)
        {
            this.retentionKept[storage][input] |= input != output && this.retentionErased ? kind ?? RetentionKind.Value : RetentionKind.None;
        }
    }

    // An abstract part's components (a projection's base and Contract, an adaptation's cases), which the hold walk goes through though
    // row 17 publishes none: dev's answer, removed at U3b (G416).
    private Holding HeldComponents(in HoldAt at, BoundType type, int output, int storage, HeldIn held)
    {
        var met = Holding.None;
        for (var i = 0; i < type.Components.Count; i++)
        {
            met |= this.Held(new(this.RetentionType(type.Components[i]), null, null), output, storage, held);
        }

        return met;
    }
}
