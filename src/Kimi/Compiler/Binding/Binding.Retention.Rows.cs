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
    private readonly Dictionary<(BoundType Type, RetentionKind Kind), int> retentionHiddenSeen = new(); // HiddenKind's walk, per input: Enters' depths.
    private readonly HashSet<(BoundType Type, PairCase[] Cases)> retentionCarried = new(); // MayCarry's walk, per query: the Types met, each with its view's cases (by reference).
    private readonly List<BoundType> retentionPremiseForms = new(); // FormRun's forms of one Type, emptied before it returns.
    private readonly HashSet<BoundType> retentionFormed = new(ReferenceEqualityComparer.Instance); // InForm's walk, call scratch emptied before it returns (PLAN G949 S1-e).
    private readonly List<BoundType> retentionArguments = new(); // The contract's instantiated inputs (Filled), per computation.
    private readonly Dictionary<(BoundType Position, int Input, bool Own), Fill> retentionFills = new(); // Filled's answers, per computation.
    private readonly Dictionary<(BoundType Callable, int Input, bool Own), bool> retentionTakes = new(); // Takes' answers, per computation (cleared with retentionFills).
    private readonly HashSet<(HoldAt At, HeldIn In, int Storage)> retentionMet = new();
    private readonly Dictionary<int, (int Start, int Count)> retentionClosures = new();
    private readonly List<int> retentionClosureNodes = new();
    private readonly List<RetentionKind[]> retentionKinds = new();
    private readonly List<RetentionKind[]> retentionKindPool = new(); // retentionKinds' arrays, by storage, for the computation's input count.
    private readonly List<RetentionKind[]> retentionKept = new(); // What the hold walk keeps, by storage (Hold), arrays as retentionKindPool's.
    private readonly List<(BoundType? Type, StorageRetention Retention)> retentionEntries = new();
    private readonly List<OutputRetention> retentionWrites = new();
    private readonly List<BoundType> retentionHandedTypes = new(); // HandedTypes' answer for the output being written, reused.
    private readonly List<(int Storage, int Input, int Start, int Count)> retentionPairs = new(); // Each a run of retentionConjuncts.
    private readonly List<(BoundOrigin Longer, BoundOrigin Shorter)> retentionConjuncts = new();
    private readonly List<(int Output, BoundType Layer, BoundType Referent, int Input, bool Punned)> retentionSharedLent = new(); // CallRetention.SharedLent, per computation (SharedLending).
    private int[] retentionFirst = []; // The links of RetentionRows by node and by atom or source, and the closure marks by node, reused.
    private int[] retentionNext = [];
    private int[] retentionSourceFirst = [];
    private int[] retentionSourceNext = [];
    private int[] retentionMarks = [];
    private Holding[] retentionHolding = []; // What each storage's holds met (Hold), reused.
    private bool retentionParametric; // The computation reads its callee's kept abstract Types in the callee's terms (Parametric).
    private bool retentionFilled; // A callable's write keeps a row in the Abstract storage of the walk made (FilledKinds), whose entry Written then forms.
    private (RetentionKind Raw, RetentionKind Free)[] retentionUndecided = []; // Per input, what the premise closure does not decide (FilledKinds), reused.
    private FunctionKoto? retentionCallee; // Whose own abstract Types those are (Parametric): a Closure's enclosing function's are the caller's.
    private RetentionKind[] retentionGate = []; // HiddenKinds' row in the callee's terms, which its fill's R gate reads (FilledKinds), reused.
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

    // How a handed callable may retain an input at a position (Filled; SPEC 15.6.4 "through its result or its writes"): in the value of
    // the position's Type its result holds (Result), or through a parameter that holds the position's Type (Writes: a Self receiver, a
    // borrow of it), which also stores where a value of that Type reaches past its own hidden references (the Abstract storage; SPEC
    // 15.6.4's routes, its `later`).
    private enum Fill : byte
    {
        None,
        Result,
        Writes,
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

    // The k-th callable a contract hands the body, from its two lists (the Callable bounds' and requirements' signatures, then the
    // Function parts its Types hold; Filled, HandedTypes): false past the last; `callable` null for one that is no Function Type, which
    // neither takes nor writes an input.
    private static bool HandedAt(List<BoundType> handed, List<BoundType> callables, int k, out BoundType? callable)
    {
        var listed = k < handed.Count + callables.Count;
        var found = !listed ? null : k < handed.Count ? handed[k] : callables[k - handed.Count];
        callable = found is { Kind: BoundTypeKind.Function } ? found : null;
        return listed;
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
        // SPEC states a transfer operation's rows (TransferKey); every other callee's are read from its declared signature.
        var parametric = callee is not null && this.TransferKey(callee) == Transfer.None;
        this.retentionParametric = parametric;
        this.retentionCallee = callee;
        this.retentionArguments.Clear();
        this.retentionFills.Clear();
        this.retentionTakes.Clear();
        foreach (var input in inputs)
        {
            this.retentionArguments.Add(input);
        }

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
        this.retentionSharedLent.Clear();
        this.BeginStorages();
        this.RetentionSources(environment, inputs);
        var sources = this.retentionSources;
        var undecided = Reused(ref this.retentionUndecided, inputs.Length);
        Array.Clear(undecided, 0, inputs.Length);
        Array.Clear(Reused(ref this.retentionLends, inputs.Length), 0, inputs.Length);
        this.retentionLentLayers.Clear();
        this.retentionLendAnswers.Clear();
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
        var within = KimiLibraryCatalog.Within(callee is null ? null : HirTables.Symbol(callee));
        var key = this.TransferKey(callee);
        if (this.retentionKindPool.Count > 0 && this.retentionKindPool[0].Length != inputs.Length)
        {
            this.retentionKindPool.Clear();
        }

        this.BeginStorages();
        this.storageResultLeaves.Clear();
        this.storageResultSeen.Clear();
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

        return new(resultRecord, [.. writes], this.ReferentStores(key, callee is null ? null : HirTables.Symbol(callee), inputs), composes: !this.StatesWrites(callee), deep, this.retentionSharedLent.ToArray());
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

        if (NoStore(callee is null ? null : HirTables.Symbol(callee), output))
        {
            return false;
        }

        // A by-value input that is the callee's own kept Type (x: T): the callee may destroy it, and its cleanup runs the binding's own
        // `drop` (SPEC 15.6.4 "including callee cleanup"), so that binding's storage is read instantiated, not in the callee's terms.
        this.retentionParametric = parametric && !Hides(this.SignatureInput(output));
        this.BeginStorages();
        this.RootWalk(environment, type, this.SignatureInput(output));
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
        foreach (var (storage, node, type, signature, reads) in this.storageTargets)
        {
            foreach (var reached in this.Closure(environment, node))
            {
                for (var atom = reached < links.First.Length ? links.First[reached] : -1; atom >= 0; atom = links.Next[atom])
                {
                    var input = this.retentionAtoms[atom].Input;
                    var admitted = input < 0 || this.Admits(signature, input); // In the callee's kept Type's binding, an admitted input only.
                    var occurs = this.retentionAtoms[atom].Kind is not null && admitted;
                    named[(storage * inputs) + input] |= occurs;
                    kinds[storage][input] |= occurs && this.KeepsRead(reads, type, input) ? RetentionKind.Content : RetentionKind.None;
                }
            }
        }

        this.retentionPairs.Clear();
        this.retentionConjuncts.Clear();
        foreach (var (storage, node, type, signature, _, reads, noAccess) in this.storagePositions)
        {
            // R's exclusion (SPEC 15.6.4): storage written through a raw layer input `output` holds never retains that input's own value.
            var excluded = output >= 0 && !this.storageBorrowed.Contains(storage) ? output : -1;
            if (type is not null && storage != AbstractStorage && Abstract(type) && !this.Parametric(signature))
            {
                this.FilledKinds(storage, kinds[storage], type, null, excluded); // An abstract part outside the kept Type's binding, whatever its node.
            }

            if (node < 0)
            {
                this.UnnamedKinds(storage, type, signature, excluded);
                continue;
            }

            var stamp = ++this.retentionStamp;
            foreach (var reached in this.Closure(environment, node))
            {
                if (reached < links.Marks.Length)
                {
                    links.Marks[reached] = stamp;
                }
            }

            foreach (var reached in this.Closure(environment, node))
            {
                for (var source = reached < links.SourceFirst.Length ? links.SourceFirst[reached] : -1; source >= 0; source = links.SourceNext[source])
                {
                    var found = this.retentionSources[source];
                    if (!this.Admits(signature, found.Input))
                    {
                        continue;
                    }

                    var held = this.Fitted(found, links.Marks, stamp) && this.CanHold(type, found);
                    kinds[storage][found.Input] |= held ? RetentionKind.Value : this.KeepsRead(reads, type, found.Input) ? RetentionKind.Content : RetentionKind.None;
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

            // SPEC 15.5 (G2348's rule over G2375's walk): an exclusive position (reads Exclusive: an exclusive borrow in every admitted
            // case) of the result's own walk or of a storage an input's write reaches, where the output gives write access to it (R1,
            // StorageAt.NoAccess; ResultWrites' walk of the result as an Own root publishes no record).
            if (reads == PositionReads.Exclusive && !noAccess && (output >= 0 || storage == ResultStorage))
            {
                this.SharedLending(environment, output, type!, signature, links.Marks, stamp);
            }
        }

        foreach (var (storage, signature, bound) in this.storageBound)
        {
            this.HiddenKinds(storage, signature, bound, output); // The root of a binding of the callee's kept Type: its rows in the callee's terms, once.
        }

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

    // SPEC 15.5 as the owner's O-853 (I) reads it (CallRetention.SharedLent; DECISIONS R7-M<m>): an input lends an exclusive position
    // (`layer`, of output `output`'s storage or the result's) on one path of its Lent walk that gives access, Type and lifetime together.
    // Lifetime: the path's bounding layer (Lender.Life) lasts the position's own Origin, every node of it in the position's closure (marked
    // `stamp`); never an Origin the input only shares. Access and Type: an own-authority lender met with write authority, or an exclusive
    // layer met with it (the input's own one included) whose referent can hold the position's by the shown fit alone (LayerHolds: a must
    // fact, which hides a row, reads no Punnable May), lends it through no shared layer, as does an undecided part (it rests on its
    // failure, or Binding's Limit); an own-authority lender met only without write authority lends it past a shared layer. Nothing met past
    // a Type argument counts (C-b).
    // The output whose storage holds the position never lends it past a shared layer: what it holds there it holds already. Through no
    // shared layer it lends as any input does, each path bounded by its own layer's Life (Lasts): SPEC 15.5's letter, O-861 (B). Until the
    // owner's O-861 decides whether it lends the position's own pointee (C-c, B's ruling 1, (A)), this is the interim that refuses no
    // program either answer accepts; removal condition: O-861's answer ((A) adds the written graph held in restart/commits/; under (B)
    // this rule is final). A row (output, layer, referent, input, Punned) forms for each input that lends the position past a shared layer
    // where no input lends it through no shared layer. Punned where the referent is punnable for every binding (TyCtxt.Punnable Every) and
    // an exclusive layer some input met with write authority, outside a Type argument, on a path that lasts the position, could hold it as
    // a punned Place (SPEC 5.2), which only G562's sized fit decides: the position keeps its first row alone, which the declaration check
    // records as the located Unsupported_Kd.
    private void SharedLending(OriginPremiseEnvironment environment, int output, BoundType layer, BoundType? signature, int[] marks, int stamp)
    {
        if (this.PositionReferent(layer) is not { Part: { } referent } target)
        {
            return; // A referent Binding did not bind rests on its failure.
        }

        var (rows, punned) = (this.retentionSharedLent.Count, false);
        for (var input = 0; input < this.retentionArguments.Count; input++)
        {
            if (!this.Admits(signature, input))
            {
                continue;
            }

            var own = input == output;
            var run = this.LentRun(input);
            var (through, shared) = (false, false);
            for (var i = run.Start; !through && i < run.End; i++)
            {
                var lender = this.retentionLentLayers[i];
                if (lender.Loan || !this.Lasts(environment, lender.Life, marks, stamp))
                {
                    continue;
                }

                var layered = lender.Kind is LenderKind.Exclusive or LenderKind.Own;
                through = lender.Kind is LenderKind.Authority or LenderKind.Undecided || (layered && this.LayerHolds(target, lender.Layer));
                shared |= lender.Kind == LenderKind.Shared;
                punned |= layered;
            }

            if (through)
            {
                this.retentionSharedLent.RemoveRange(rows, this.retentionSharedLent.Count - rows);
                return;
            }

            if (shared && !own)
            {
                this.retentionSharedLent.Add((output, layer, referent, input, false));
            }
        }

        if (punned && this.retentionSharedLent.Count > rows && this.types.Punnable(referent) == Punning.Every)
        {
            var (_, _, _, first, _) = this.retentionSharedLent[rows];
            this.retentionSharedLent[rows] = (output, layer, referent, first, true);
            this.retentionSharedLent.RemoveRange(rows + 1, this.retentionSharedLent.Count - rows - 1);
        }
    }

    // Whether a path's bounding layer (`life`; null: none) lasts a position's Origin: the position's closure (marked `stamp`) reaches every
    // node naming the layer's own value (OwnNodes).
    private bool Lasts(OriginPremiseEnvironment environment, BoundType? life, int[] marks, int stamp)
    {
        if (life is null)
        {
            return true;
        }

        foreach (var (node, _) in this.OwnNodes(environment, life))
        {
            if (node >= marks.Length || marks[node] != stamp)
            {
                return false;
            }
        }

        return true;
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
    private void HiddenKinds(int storage, BoundType hidden, BoundType bound, int excluded)
    {
        var kinds = this.retentionKinds[storage];
        var known = this.Hidden(hidden, kinds.Length);
        var reads = this.CanCarryLoan(bound) ? RetentionKind.Value | RetentionKind.Content | RetentionKind.Chain : RetentionKind.Value;
        var run = this.HeldRun(bound, null, null, this.retentionViews.Instantiated.Cases, out _);
        var root = this.LayerReads(run); // The binding's root as a position of `bound` (KeepsRead): an exclusive borrow keeps a read only where it lends.
        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        var gate = Reused(ref this.retentionGate, kinds.Length);
        for (var i = 0; i < kinds.Length; i++)
        {
            // An input with sources takes its own value's row from the instantiated tests that Admits lets through (their Origin fits and
            // pairs stand); a raw input, or one holding a raw part by value, the hold walk's source, takes it here.
            var kind = i == excluded ? RetentionKind.None : this.RawInput(i) ? known[i] : known[i] & ~RetentionKind.Value;
            gate[i] = kinds[i] | kind;
            kinds[i] |= kind & (this.KeepsRead(root, bound, i) ? reads : RetentionKind.Value);
        }

        this.FilledKinds(storage, gate, null, hidden, excluded); // The fill's R gate reads the callee's-terms row: the fill stays (F's C-527 ruling 2, B1).
    }

    // The one fills arm (Revision 1's R1.3; SPEC 15.6.4 "or where a callable the instantiated contract hands the callee's body ... may
    // retain the argument there ..., through its result or its writes"): at an abstract part, the storage `kinds` is of keeps each
    // source the premise closure does not decide (retentionUndecided: a source that names no Origin by its own value, R, where R's Origin
    // test lets the storage keep its input, MayRetain; a raw source by its kind) where a handed callable may retain that input there
    // (Filled), and through a write also where a value of the Type reaches past its hidden references (the Abstract storage, whose entry
    // Written then forms). Outside the kept Type's binding a raw source's fill is the hold walk's (Held), which walks no hidden binding.
    // R's Origin test reads `gate`: the storage's row so far (`kinds`, with its targets' Origin test, retentionNamed: the Content they gave
    // before KeepsRead, so the gate is unchanged by it), and at the root of a kept Type's binding HiddenKinds' row in the callee's terms
    // before the bound Type bounds its reads, so a fill stays for every binding (G935 ruling 16 (2); F's C-527 ruling 2).
    private void FilledKinds(int storage, RetentionKind[] gate, BoundType? type, BoundType? signature, int excluded)
    {
        var (kinds, reached, own) = (this.retentionKinds[storage], this.retentionKinds[AbstractStorage], this.Parametric(signature));
        for (var i = 0; i < kinds.Length; i++)
        {
            var free = this.MayRetain(gate, storage, i) ? this.retentionUndecided[i].Free : RetentionKind.None;
            var kind = own ? this.retentionUndecided[i].Raw | free : free;
            var fill = kind == RetentionKind.None || i == excluded ? Fill.None : this.Filled(type, signature, i);
            if (fill != Fill.None)
            {
                kinds[i] |= kind;
                reached[i] |= fill == Fill.Writes ? kind : RetentionKind.None;
                this.retentionFilled |= fill == Fill.Writes;
            }
        }
    }

    // HiddenKind per input for one kept abstract Type (each computed once per Storages: retentionHidden).
    private RetentionKind[] Hidden(BoundType hidden, int inputs)
    {
        ref var known = ref CollectionsMarshal.GetValueRefOrAddDefault(this.retentionHidden, hidden, out var met);
        if (!met)
        {
            known = new RetentionKind[inputs];
            for (var i = 0; i < inputs; i++)
            {
                known[i] = this.InputHolds(i, this.SignatureInput(i), hidden, static (binding, hidden, part, view) => binding.Identical(part, hidden, view), this.retentionViews.Kept);
            }
        }

        return known!;
    }

    // HiddenKind's walk of input `input`'s Type `declared` in `view`, from its own value (HiddenKinds', Takes'): a walk cut at the bound
    // leaves the input's argument a subject (retentionPast).
    private RetentionKind InputHolds(int input, BoundType? declared, BoundType target, Func<Binding, BoundType, BoundType, RetentionView, bool> holds, RetentionView view)
    {
        this.retentionHiddenSeen.Clear();
        var kind = this.HiddenKind(declared, target, holds, RetentionKind.Value, 0, view);
        if (Past(this.retentionHiddenSeen, StorageBound))
        {
            this.retentionPast.Add((this.retentionArguments[input], this.retentionViews.Instantiated.Cases)); // A kind set: no yes decides the kinds not found. Its subject: the argument.
        }

        return kind;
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
    // the Limit (retentionLimit, as HiddenKind). A walk over a Type's storage, it has no bound (G408B-9 R1, G408B-16): each Type is
    // walked once per query (retentionCarried), so a recursive Type ends; its repeat adds nothing its first meeting lacks.
    private bool CanCarryLoan(BoundType type)
    {
        this.retentionCarried.Clear();
        return this.MayCarry(type, this.retentionViews.Instantiated.Cases); // Both callers read an instantiated Type.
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
        var carries = false;
        for (var i = 0; !carries && i < subjects.Count; i++)
        {
            carries = this.MayCarry(subjects[i].Type, subjects[i].Cases);
        }

        return carries;
    }

    // CanCarryLoan's fold over Holdings: a Type and, through the entries that pass on, its parts, read in `cases` (the producer reads each
    // entry in them, so the recursion's read is the identity).
    private bool MayCarry(BoundType? type, PairCase[] cases)
    {
        if (type is null)
        {
            return true;
        }

        if (!this.retentionCarried.Add((type, cases)))
        {
            return false;
        }

        var run = this.HeldRun(type, null, null, cases, out var complete);
        this.retentionLimit |= !complete; // Undecided at Binding's Limit: the contract's Limit (F's C-527 ruling 2, C2).
        var carries = !complete;
        for (var i = run.Start; !carries && i < run.End; i++)
        {
            var entry = this.retentionHeld[i];
            carries = !Passes(entry) || this.MayCarry(entry.Part, cases);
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
    // abstract Type's binding (Parametric), where only an input the callee's terms admit (HiddenKind: it is, holds or reads that Type) or a
    // callable the contract hands the body may retain there (Filled) keeps it, with the instantiated Origin fits and pairs (R1.3). Both
    // read the walk state's Signature, the kept Type, never the instantiated part there: every binding admits the same inputs.
    private bool Admits(BoundType? signature, int input)
        => !this.Parametric(signature) || this.Hidden(signature!, this.retentionArguments.Count)[input] != RetentionKind.None ||
            this.Filled(null, signature, input) != Fill.None;

    // How a declared Type holds a Type `holds` picks out against `target` (HiddenKinds: one Identical with the abstract Type `target`; Takes:
    // one a parameter of the callable `target` holds), read in `view`: `kind` where it is one; through a part held by value (HeldByValue,
    // an rc or arc payload's included, PLAN G2082) the same kind, through a borrow or raw layer a read (Content), and past a second layer a
    // chain (Chain), never past a raw layer stating no Origin (HoldStep.Address: no borrow, so nothing below it is held, SPEC 15.6.4); each
    // (Type, kind) entered at the shallowest depth it is met at (Enters), so the depth bound cuts no row a shallower route reaches.
    private RetentionKind HiddenKind(BoundType? declared, BoundType target, Func<Binding, BoundType, BoundType, RetentionView, bool> holds, RetentionKind kind, int depth, RetentionView view)
    {
        if (declared is null)
        {
            return RetentionKind.None;
        }

        ref var shallowest = ref CollectionsMarshal.GetValueRefOrAddDefault(this.retentionHiddenSeen, (declared, kind), out var met);
        if (!Enters(ref shallowest, ref met, depth, StorageBound))
        {
            return RetentionKind.None; // Entered at this depth or shallower: what lies below it is counted there (the bounded walks' rule).
        }

        if (holds(this, target, declared, view))
        {
            return kind;
        }

        var found = RetentionKind.None;
        var run = this.FormRun(declared, view, out var complete); // A declared Type: its view's reading, with the forms its premises give.
        this.retentionLimit |= !complete; // Undecided at Binding's Limit: the contract's Limit.
        for (var i = run.Start; i < run.End; i++)
        {
            var entry = this.retentionHeld[i];
            var layer = ((entry.Flags & HoldFlags.Raw) != 0 && entry.Step != HoldStep.Address) || entry.Step is HoldStep.Shared or HoldStep.Exclusive;
            var next = this.HeldByValue(declared, entry) ? kind : layer ? (kind == RetentionKind.Value ? RetentionKind.Content : RetentionKind.Chain) : RetentionKind.None;
            found |= next == RetentionKind.None ? RetentionKind.None : this.HiddenKind(entry.Part, target, holds, next, depth + 1, view);
        }

        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        return found;
    }

    // SPEC 8.2.3 ("identity is closed under replacement inside any Type"), 15.6.4 ("only where the premises make it one"): whether a Type
    // is the Type `hidden`, whatever their Origins: one Type with Origins erased (Fits, a pair layer by one of its admitted cases), or one
    // that a body of `view` can make it, by Binding.TypeIdentity over the view's whole premises (OneButForOrigins), `view` being the body
    // the comparison stands in (retentionViews): the callee's in its kept reading, whose own premises hold there also for Types naming an
    // enclosing function's parameters (nestIdBad: `(T, E)` and `(T, D)` under g's `E is D`, T outer's), the calling definition's in the
    // instantiated one; rvPremBad `T is V`, structIdBad `Bx<E>` and `Bx<D>` under `E is D`. The one Type test of the walks that judge a
    // kept Type: HiddenKind's, the write test's (WrittenThrough: Filled, Handed) and Occurs' (Filled's Takes and Returns). View keeps two
    // own abstract Types of one class distinct, so erased reference identity alone does not decide it; a view without an identity premise
    // is decided by Fits alone (OneButForOrigins' own guard). A `hidden` that a body can give a form holding the Type by value counts as
    // the Type (InForm): its storage holds the value as that part.
    private bool Identical(BoundType declared, BoundType hidden, RetentionView view)
        => this.Fits(declared, hidden) || (view.Premises is { } premises &&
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
                    (this.Fits(part, held) || this.OneButForOrigins(part, held, premises) || Walk(held));
            }

            this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
            return found;
        }
    }

    // SPEC 15.6.4 ("or where a callable the instantiated contract hands the callee's body ... may retain the argument there by this section
    // applied to that callable's signature, through its result or its writes"; Revision 1's R1.3, per input): how a callable the contract
    // hands the body (a Callable bound or a requirement; a Function part of an input or the result) that takes input `input` (Takes) may
    // retain it at a position. The Types read are the walk state's (D1): at a position in the binding of the callee's kept Type
    // (`signature`, Parametric) that Type, the input's declared Type and the callables as the callee's declaration states them
    // (retentionOwnHanded, retentionOwnCallables), so the answer is the declared record's for every binding of the Type; elsewhere the
    // instantiated position `type`, input and callables (retentionHanded, retentionCallables); each compared in its reading's view
    // (retentionViews, Identical). Each (position, input) once per computation.
    private Fill Filled(BoundType? type, BoundType? signature, int input)
    {
        if (this.retentionErased)
        {
            return Fill.Writes; // The computation's own erased callee may retain any input at any abstract part (BU-66's `null` fill).
        }

        var own = this.Parametric(signature);
        var (position, argument, view) = own ? (signature, this.SignatureInput(input), this.retentionViews.Kept)
            : (type, this.retentionArguments[input], this.retentionViews.Instantiated);
        if (position is null || argument is null)
        {
            return Fill.None;
        }

        if (!this.retentionFills.TryGetValue((position, input, own), out var fill))
        {
            var (handed, callables) = own ? (this.retentionOwnHanded, this.retentionOwnCallables) : (this.retentionHanded, this.retentionCallables);
            for (var k = 0; fill != Fill.Writes && HandedAt(handed, callables, k, out var callable); k++)
            {
                if (callable is not null && this.Takes(callable, input, own, argument, view))
                {
                    fill = this.Writes(callable, position, view) ? Fill.Writes : this.Returns(callable, position, view) ? Fill.Result : fill;
                }
            }

            this.retentionFills.Add((position, input, own), fill);
        }

        return fill;
    }

    // Whether a handed callable takes input `input` of Type `argument` in Filled's reading `own` (its view `view`): the input holds the
    // callable itself (what its environment keeps, its result or writes may keep), or names Origins (the closure decides it: the handed
    // signature's relations, R4-M52, Revision 3), or one of the callable's parameters is a raw pointer as the input is (BU-66), or holds the
    // input's Type or a part it holds by value (SPEC 15.6.4 "of a part it holds by value"; PLAN G1080), Origins erased: HiddenKind's walk of
    // the input's Type, its Value kind. The answer reads only the callable, the input and the reading, so it is kept per (callable, input,
    // own) for the computation (retentionTakes, cleared with retentionFills): every position Filled asks reuses it, and a walk cut at the
    // bound adds the input's argument to retentionPast once.
    private bool Takes(BoundType callable, int input, bool own, BoundType argument, RetentionView view)
    {
        if (this.retentionTakes.TryGetValue((callable, input, own), out var takes))
        {
            return takes;
        }

        var pointer = argument is { IsPointer: true };
        takes = this.Hands(argument, callable) || (argument.CarriesAnyOrigin && !pointer);
        var parameters = callable.Components[0].Components; // Unit's are none.
        for (var j = 0; !takes && pointer && j < parameters.Count; j++)
        {
            takes = parameters[j] is { IsPointer: true };
        }

        takes = takes || (this.InputHolds(input, argument, callable, static (binding, callable, part, view) => binding.TakesPart(callable, part, view), view) & RetentionKind.Value) != 0;
        this.retentionTakes.Add((callable, input, own), takes);
        return takes;
    }

    // Whether one of a handed callable's parameters holds a Type, Origins erased (Occurs).
    private bool TakesPart(BoundType callable, BoundType part, RetentionView view)
    {
        var parameters = callable.Components[0];
        for (var j = 0; !ReferenceEquals(parameters, BoundType.Unit) && j < parameters.Components.Count; j++)
        {
            this.retentionWalked.Clear();
            if (this.Occurs(parameters.Components[j], part, view))
            {
                return true;
            }
        }

        return false;
    }

    // Whether a value of an input's Type hands the body a callable (Filled; SPEC 15.6.4 "a callable value an input holds"): one of the
    // callables TyCtxt.HandedCallables lists for the Type, Origins erased: a Function part at any depth, a nominal Field's included
    // (`Maker<E, T>`'s `make: (E) -> T`), which the Type's components alone do not name. `argument` is an input or its declared Type,
    // which HandedPremises has handed (Handed), so the parts it leaves unentered past HandedBound are already subjects (retentionPast).
    private bool Hands(BoundType argument, BoundType callable)
    {
        var erased = this.types.Erase(callable);
        foreach (var handed in this.types.HandedCallables(argument, out _))
        {
            if (ReferenceEquals(this.types.Erase(handed), erased))
            {
                return true;
            }
        }

        return false;
    }

    // Whether a handed callable's result holds a position's Type (Fill.Result): the position occurs in it, or it occurs in the position
    // (an associated projection's base: BU-66's fill at a carrier that occurs in the part).
    private bool Returns(BoundType callable, BoundType position, RetentionView view)
    {
        this.retentionWalked.Clear();
        if (this.Occurs(callable.Components[1], position, view))
        {
            return true;
        }

        this.retentionWalked.Clear();
        return this.Occurs(position, callable.Components[1], view);
    }

    // Whether a handed callable may write a position's Type (Fill.Writes; SPEC 15.6.4 "through its writes", "never through a shared
    // Loan", 5.2.1 condition 3): one of its parameters reaches it so (WrittenThrough), starting in the parameter's own value.
    private bool Writes(BoundType callable, BoundType position, RetentionView view)
    {
        var parameters = callable.Components[0];
        this.retentionReaches.Clear();
        for (var j = 0; !ReferenceEquals(parameters, BoundType.Unit) && j < parameters.Components.Count; j++)
        {
            if (this.WrittenThrough(parameters.Components[j], position, HoldStep.Inline, 0, view))
            {
                return true;
            }
        }

        if (Past(this.retentionReaches, StorageBound))
        {
            this.retentionPast.Add((position, view.Cases)); // Undecided past the bound (Enters). Its subject: the Type written, in its view.
        }

        return false;
    }

    // Whether a value of a Type is, or reaches, a value of `position`'s Type that a call writes, Origins erased and under the identity
    // premises of the reading's view (Identical; SPEC 8.2.3: under `T is U` a writer of U writes T), by the entries the hold walk steps
    // through (Holdings). Two facts, each decided by its own predicate at every layer (WriteReach): the call writes what the Type hides
    // wherever the walk meets it through no shared layer (BU-225, HiddenWritableBelow: a part held by value, the parameter's own value
    // included, so a by-value `set: (T, E)` writes T; an exclusive layer's referent; a raw layer's pointee), and it writes a value of the
    // Type wherever the walk meets it in a value the call stores anew (BU-1, FreshBelow: past an owning handle in storage the call writes,
    // a fresh handle brings a new payload, `set: (uniq/(rc/T) during u, E)`; never past a borrow, `set: (uniq/(ref/T during a) during u,
    // E)`, whose referent is never fresh, PLAN G993). `reach` is the step into the storage the walk stands in: Inline in the parameter's
    // own value, Exclusive in storage the call writes, Own in a value it stores there anew. Each (Type, reach) entered at the shallowest
    // depth it is met at (Enters, retentionReaches). A Type's entries are HeldRun's, so a write the walk cannot decide (Binding's Limit)
    // makes the contract the Limit, never "writes nothing".
    private bool WrittenThrough(BoundType? type, BoundType position, HoldStep reach, int depth, RetentionView view)
    {
        if (type is null)
        {
            return false;
        }

        ref var shallowest = ref CollectionsMarshal.GetValueRefOrAddDefault(this.retentionReaches, (type, reach), out var met);
        if (!Enters(ref shallowest, ref met, depth, StorageBound))
        {
            return false;
        }

        if (this.Identical(type, position, view))
        {
            return true;
        }

        var found = false;
        var run = this.FormRun(type, view, out var complete);
        this.retentionLimit |= !complete; // Undecided at Binding's Limit: the contract's Limit.
        for (var i = run.Start; !found && i < run.End; i++)
        {
            var entry = this.retentionHeld[i];
            found = this.WriteReach(type, entry, reach) is { } next && this.WrittenThrough(entry.Part, position, next, depth + 1, view);
        }

        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        return found;
    }

    // The reach past one entry of WrittenThrough's walk, null where the walk stops; only Inline, Exclusive and Own occur: in a value stored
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
                this.MayRetain(kinds, storage, source.Input) && this.Admits(signature, source.Input) && this.Fits(type, source.Own!))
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
            if (assigned[s])
            {
                continue;
            }

            var (erased, join, members) = (this.types.Erase(this.storageTypes[s]!), new RetentionKind[inputs], this.Members());
            for (var t = s; t < kinds.Count; t++)
            {
                if (!assigned[t] && ReferenceEquals(this.types.Erase(this.storageTypes[t]!), erased))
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
        return new(output, own, [.. reached], new(all, this.Pairs(all, joined), RetentionUntie.None), kept, kept is null ? [] : this.HandedTypes());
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
    // callee's declaration hands its body (the list Filled reads in a kept binding: retentionOwnHanded, retentionOwnCallables) writes, by
    // the one test Filled's writes take (Writes), erased as TyCtxt.EntryType names it; input-agnostic. One Writes walk per (kept Type,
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

    // Whether a callable the callee's declaration hands its body (retentionOwnHanded, retentionOwnCallables) writes a kept Type (Writes):
    // the one test of OutputRetention.Handed (HandedTypes).
    private bool HandWrites(BoundType kept)
    {
        for (var k = 0; HandedAt(this.retentionOwnHanded, this.retentionOwnCallables, k, out var callable); k++)
        {
            if (callable is not null && this.Writes(callable, kept, this.retentionViews.Kept))
            {
                return true;
            }
        }

        return false;
    }

    // Whether a position's closure (marked `stamp`) reaches every layer of a source's path (RetentionSource.Path: the layers the premise
    // catalog's well-formedness rule does not relate to the layer above, Revision 10), the conjunction its fit is.
    private bool Fitted(in RetentionSource source, int[] marks, int stamp)
    {
        for (var i = source.Path.Start; i < source.Path.Start + source.Path.Count; i++)
        {
            if (this.retentionPaths[i] is var layer && (layer >= marks.Length || marks[layer] != stamp))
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
            if (layer < marks.Length && marks[layer] == stamp)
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

    // The nodes the premise closure from a node reaches, once per computation (OriginPremiseClosure.Close's work, OriginProofMetrics measured).
    private ReadOnlySpan<int> Closure(OriginPremiseEnvironment environment, int target)
    {
        if (!this.retentionClosures.TryGetValue(target, out var run))
        {
            var closure = environment.Closure;
            var start = this.OriginProofMetrics is null ? 0 : Stopwatch.GetTimestamp();
            closure.Close(target, -1, CaseSet(BorrowPattern.All, BorrowPattern.None));
            this.OriginProofMetrics?.Closure(closure, this.originPremiseDepth > 1, Stopwatch.GetTimestamp() - start);
            run = (this.retentionClosureNodes.Count, closure.LastWork.Insertions);
            for (var k = 0; k < run.Count; k++)
            {
                this.retentionClosureNodes.Add(closure.ReachedNode(k));
            }

            this.retentionClosures.Add(target, run);
        }

        return CollectionsMarshal.AsSpan(this.retentionClosureNodes).Slice(run.Start, run.Count);
    }

    // Whether the closure from a node reaches an occurrence of an input.
    private bool Reaches(OriginPremiseEnvironment environment, int node, (int[] First, int[] Next, int[] SourceFirst, int[] SourceNext, int[] Marks) links)
    {
        foreach (var reached in this.Closure(environment, node))
        {
            if (reached < links.First.Length && links.First[reached] >= 0)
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
    // a pair layer's raw case, which state no Origin the closure judges, and an input at an abstract part only where a callable the call
    // may run may retain it there (Filled, per input: rule 3, DECISIONS BU-66, PLAN G935 R1.3; no premise makes an abstract part such
    // storage); at a raw layer without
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

        var run = this.HeldRun(type, written, holder, this.retentionViews.Instantiated.Cases, out var complete);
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
            this.retentionLimit |= !this.StoredRun(type, holder, this.retentionViews.Instantiated.Cases); // Its raw Field, until U3b reads entries.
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
    // `output` keeps its own value in `storage` where a callable the call may run may retain that input there (Filled); the one fill of a
    // raw source at an abstract part, whether the part is a position (Held) or not (HiddenFills).
    private void HiddenFill(int storage, BoundType part, int output)
    {
        foreach (var (input, kind) in this.retentionRawSources)
        {
            this.retentionKept[storage][input] |= input != output && this.Filled(part, null, input) != Fill.None ? kind ?? RetentionKind.Value : RetentionKind.None;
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
