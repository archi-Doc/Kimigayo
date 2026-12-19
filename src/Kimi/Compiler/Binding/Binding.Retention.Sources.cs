// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Call retention, the Value sources and the fits (SPEC 15.6.4 read as (iii) with (β′), 15.6.3; DECISIONS R4-M154; contract in
// TyCtxt.Retention.cs).
// Responsibility: the input fold of the one walk (StorageWalk; DECISIONS R4-M154, r2.3): the Value sources of each input
// (RetentionSources, Source, Through: a value of its Type, of a part it holds by value, or a borrow formed through it, each named by its
// layer's node with the layers it is formed through), whether a position can hold one (CanHold, Holds, Borrows, Fits), whether a read
// through an input may lend an exclusive position's referent (Lends: LentRun, Lent, LayerHolds; PLAN G2375) with the walks past its raw
// layers that only SPEC 15.5's reader resumes (Crossings, PastCrossings; G2404), and whether an abstract part may keep an input by an
// erased callee's fill (Binding.Retention.Rows.cs; DECISIONS BU-66) or a handed callable's composed record (Binding.Retention.Handed.cs;
// PLAN G2301);
// Binding.Retention.Rows.cs reads them into a storage's Value kinds and pairs.
// Inputs: the contract's instantiated inputs, the walk's visits, the nodes of a Type's own layers and arguments (OwnNodes), the parts a
// value holds (Holdings) and the pair layers' admitted cases (LayerAdmitted).
// Outputs: per computation, the sources by node (retentionSources, with their layer paths, retentionPaths) and what a read through each
// input meets (retentionLentLayers: each Lender, its kind, layer, bounding Type and marks); per question, whether a position's Type can
// hold a source or an input lend its referent.
// Invariants: a source is identified by its path (Revision 10): the layers it is formed through but those the premise catalog's
// well-formedness rule relates to the layer above (Related), each of which a fit needs, so a Type is walked once per path; a fit compares
// Origin-erased Types (TyCtxt.Erase), a pair layer by its admitted cases, at an erased callee also what an instance makes one (Fits,
// PLAN G2295); an abstract part, a part Binding did not bind and raw storage a value holds (DECISIONS BU-91) hold any, and so does, for a
// borrow, an object that its view does not show whole (HoldContent.Owned); past a shared layer or a counted handle an exclusive position
// fits these alone, no part that a Type shows (Borrows, Holds); the input fold's walk stops at the depth bound (StorageBound), entering a
// state at the shallowest depth it is met at (Enters), and a state past it that asks leaves the input's sources undecided, the input its
// subject (retentionPast, G408B-17); the fits, asked at a position the output walk names, and Occurs have no bound: each enters a state
// once and ends with the Type (IMPL A.4's height).
// Must not: judge an Origin relation (the premise closure's), walk a value itself (the walk's), or read the call's arguments.
public sealed partial class Binding
{
    // The Value sources of the computation by node, their layer paths (each a run of retentionPaths) and the path being walked, and the
    // parts Holds has met, reused. retentionParts serves two queries, Holds' and Instantiation's, each part once (value 0), never in one
    // query.
    private readonly List<RetentionSource> retentionSources = new();
    private readonly List<int> retentionPaths = new();
    private readonly List<int> retentionPath = new();
    private readonly Dictionary<(int Path, int Layer), int> retentionPathIds = new(); // The paths walked, each by its prefix and last layer.
    private readonly Dictionary<BoundType, int> retentionParts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(BoundType Type, Hold Asked, PairCase[] Cases, BindingScope? Premises), bool> retentionHoldAnswers = new(); // Holds' answers within one output's fits (HoldsFrom), per view, reused.
    private readonly Dictionary<(BoundType Type, BoundType? Written, BoundType? Holder, BoundType? Referent, bool Shared, PairCase[] Cases, BindingScope? Premises), bool> retentionBorrowAnswers = new(); // Borrows', alike.
    private readonly Dictionary<(BoundType Type, BoundType? Written, BoundType? Holder), int> retentionWalked = new(); // Borrows' states, once each, reused.
    private readonly Dictionary<(BoundType Type, HoldStep Reach), int> retentionReaches = new(); // WriteWalk's (Type, reach) depths, reused.
    private readonly List<WrittenPart> retentionWritten = new(); // WrittenParts' answer, reused.
    private readonly HashSet<(int Input, BoundType Type, bool Written, BoundType? Life, bool Loan, bool Raw)> retentionLent = new(); // Lent's walk, per computation: each input's states met.
    private readonly List<Lender> retentionLentLayers = new(); // What Lent met from each input (Lender), up to four runs per input (LentRun, Resume, Crossings, PastCrossings), per computation.
    private readonly Dictionary<(int Input, BoundType Position, PairCase[] Cases), bool> retentionLendAnswers = new(); // Lends' answers per computation, keyed by its view's cases (by reference).
    private LentRuns[] retentionLends = []; // Lent's walk per input of the computation: its runs through no shared layer and past one, each with its crossings.

    // The one visit rule of the walks that stop at a depth bound and key their visits (G416, PLAN G571, G408). The bound counts the parts a
    // walk descends over a contract Type, and Binding and TyCtxt have four such walks, each counting its own steps against its bound: three
    // at StorageBound, which counts Holdings entries (the input fold's StorageWalk, Parts, WriteWalk), and TyCtxt.Handed at
    // HandedBound, which counts Type parts. A walk over a storage's Type takes the output walk's bound, which is none (G408B-9 R1, G408B-16):
    // the output's StorageWalk counts depth 0, and ResultLeaves, the fits asked at the positions it names (Holds, Borrows), MayCarry and
    // Lent (Lends' walk over an input's Type: each (Type, authority, bounding layer, Type argument) once per input; at Binding's Limit,
    // BodyRun's incomplete run, it meets an undecided lender) enter each state once. Viewed, a Type map memoized by depth, is no visit walk. A walk enters a state at the shallowest depth within the bound it is
    // met at, and again where it is met shallower. So what it reaches below a state is a function of the state, not of the route that met
    // it first: within the bound it is the routes' answer, in at most bound + 1 entries per state (G416: a branching recursion has
    // 2^(depth/2) routes). A meeting past the bound enters nothing and marks a state not entered within it (its depth, past the bound):
    // where the walk asks there (its own test at the meeting, or a step below it), the walk is undecided, so unless its answer is a decided
    // yes its top question adds the missing finding's subject to retentionPast where Past(table) holds (the argument for the input fold and
    // Hidden, `position` for Writes, and the unentered parts themselves, which TyCtxt.HandedCallables publishes, for
    // Handed; G408B-17): the contract's Deep beside its rows (CallRetention.IsDeep) where a holder they name and a subject can carry a
    // Loan (HolderCarries, AnyCarries, G408B-16; G408, R4-M153's Join; A5 records it as OwnershipDepthLimit_Kd at the call, R4-M51),
    // elsewhere no verdict reads the undecided answer (G408B-6 (3)).
    // `shallowest` is the state's entry in its walk's own table (`met`: it had one; on return, it was entered within the bound), a
    // reference the caller reads no more once its walk may insert (a resize moves the entry). Each walk keys its own state, all that
    // decides what lies below it: the handed-callable walk's Type (TyCtxt.Handed, handedSeen), and the storage walk's StorageAt, which
    // leaves out the layer above, the Written Type and the holder (StorageWalk): meetings that differ only in those count as one state (the
    // layer above changes no fit, Revision 10; the other two steer raw steps, and a shallower meeting walks below with its own: PLAN G571's
    // design, N1). The fits key theirs alike and enter each once: the borrow fit's (Type, Written, Holder) (Borrows, retentionWalked) and
    // the hold fit's storage Type, its asked entry fixed per query and its run read with neither (Holds, retentionParts). Each keeps its
    // answers for the positions of one output, Holds' per (Type, asked entry), Borrows' per state and referent (HoldsFrom, BorrowsFrom;
    // G408B-10, G408B-12). Holds runs inside Borrows' walk, so their tables stay apart.
    internal static bool Enters(ref int shallowest, ref bool met, int depth, int bound)
    {
        met &= shallowest <= bound;
        if (depth > bound)
        {
            shallowest = met ? shallowest : depth;
            return false;
        }

        if (met && shallowest <= depth)
        {
            return false;
        }

        shallowest = depth;
        return true;
    }

    // Whether a walk's table holds a state met past the bound and never entered within it (Enters): the walk is undecided there.
    internal static bool Past<TKey>(Dictionary<TKey, int> table, int bound)
        where TKey : notnull
    {
        foreach (var depth in table.Values)
        {
            if (depth > bound)
            {
                return true;
            }
        }

        return false;
    }

    // Whether an unconditional `Input` premise edge relates a layer's node to the layer above's (`above`, -1: none), or the two are one
    // node: then the layer adds nothing to a fit, being reached whenever the layer above is (DECISIONS R4-M154, Revision 10). Such edges
    // are the premise catalog's well-formedness rule (R2, AddTypePremises: an Origin stored below a borrow or Slice layer outlives that
    // layer's) and the relations retention writes under that rule (an erased callable's, AddErasedRelations). The
    // edges decide, never a layer's kind: a raw layer's own Origin is stored nowhere (BoundType.Origin), so it stays unless another stored
    // occurrence relates it.
    private static bool Related(OriginPremiseEnvironment environment, int node, int above)
        => above >= 0 && (node == above || environment.Closure.States(node, above, OriginPremiseRule.Input));

    // The one entry test of a lender of its own authority (SPEC 15.6.4 "a borrow of its pointee counts as possible in either mode", 5.2.1
    // condition 3; R7-M396, R7-M397): storage past the entry may hold a Place or run of any Type, a borrow of which the call may form by the
    // pointer's or object's own authority: an abstract part, raw storage a value owns, and the object behind a view of an open struct
    // (HoldContent.Owned). The object holds no value beyond those it shows (15.6.4: an erased payload retains no argument), so Holds counts it
    // only for a borrow ask and only where its storage holds the object by value or leads to it; Lent, which walks what any read
    // reaches, counts each. A library Loan's argument (LoanArgument) is none: SPEC 15.5's lenders read the layers a Type shows.
    private static bool OwnLender(in Hold entry) => entry.Step == HoldStep.Abstract || RawStorage(entry) || (entry.Holds == HoldContent.Owned && !LoanArgument(entry));

    // Whether an entry is a library Loan's argument (Binding.Holdings.TypeArguments): the one entry that holds more than its part shows and
    // is no layer. It lends a borrow of any Type (SPEC 15.3.5, 15.6.4; PLAN G2594), as an own lender's storage does.
    private static bool LoanArgument(in Hold entry) => entry is { Holds: HoldContent.Owned, Step: HoldStep.Loan or HoldStep.Inline };

    // The Value sources of the contract's inputs (SPEC 15.6.4 read as (iii), 15.6.3; DECISIONS R4-M154), by node: a value of an input's
    // Type and of each part it holds by value (a borrowed input's part is its layer; a by-value input's, its parts by value), named by the
    // nodes of its own layer or arguments, and the borrows formed through it (its referent's parts are reads or borrows formed through
    // it): through a borrow layer among those parts (shared or exclusive), a borrow of its referent or of a part the referent holds by
    // value, and through each exclusive layer reached from it before another shared one, its referent's (SPEC 15.6.3: a Ref's region lies
    // within each layer from its last step outward up to the first shared one), each named by the layer's node. A raw input has none
    // here (its own value is the hold walk's, Held). Each input's are the input fold of the one walk from its own value (Source).
    private void RetentionSources(OriginPremiseEnvironment environment, ReadOnlySpan<BoundType> inputs)
    {
        this.retentionSources.Clear();
        this.retentionPaths.Clear();
        this.retentionPathIds.Clear();
        for (var i = 0; i < inputs.Length; i++)
        {
            if (inputs[i] is not { IsPointer: true })
            {
                this.storageSeen.Clear();
                var site = this.OpenRetentionSite(this.retentionCallee, i); // PLAN G651 U2b R11 OP1: the input's storage walk.
                this.StorageWalk(environment, inputs[i], StorageAt.Input(i) with { Signature = this.SignatureInput(i) });
                this.Restore(site);
                foreach (var (depth, _) in this.storageSeen.Values)
                {
                    if (depth > StorageBound)
                    {
                        this.retentionPast.Add((inputs[i], this.retentionViews.Instantiated.Cases)); // A state past the bound that asks (Asks): the input's sources undecided (Enters).
                        break; // Its subject is the argument, never the part past the bound: retention is per argument (SPEC 15.6.4).
                    }
                }
            }
        }
    }

    // The input fold at a Type the walk visits (StorageWalk): the sources of the input there, by node, each with its path (retentionPath,
    // Revision 10): the nodes of the layers it is formed through (a reborrow's region lies within each, SPEC 15.6.3; a borrow of a raw
    // place within the raw layer's Origin, 5.2.2) but those Related to the layer above (`at.Source.Above`). A Type held by value from the
    // input is a source of its own Type; a Type reached through a layer is one only as an exclusive layer, of the borrows formed through it
    // (its referent, Through), as a shared layer held by value is too. Returns the node past which a source goes through the Type's
    // layer (-1: none, also below a shared layer reached through another): each path forms its own sources (form (b)), the walk visiting
    // a Type once per path (`at.Source.Path`, an interned id), so one reached through two layers forms the borrows of both.
    private int Source(OriginPremiseEnvironment environment, BoundType type, StorageAt at, HeldRange run)
    {
        var referent = this.Referent(run, out _);
        if (!this.Asks(at, run))
        {
            return -1;
        }

        var layer = -1;
        foreach (var (node, _) in this.OwnNodes(environment, type))
        {
            var start = this.retentionPaths.Count;
            this.retentionPaths.AddRange(this.retentionPath);
            if (!Related(environment, node, at.Source.Above))
            {
                this.retentionPaths.Add(node);
            }

            var own = at.Source.Held ? type : null;
            this.retentionSources.Add(new(node, at.Source.Input, own, referent, at.Signature, (start, this.retentionPaths.Count - start), at.Source.Shared));
            layer = node;
        }

        // SPEC 15.6.4 (PLAN G2411): an abstract part held by value is a source at its owned atom too (StatesOrigins), but not an Owned one: `static`
        // alone gives no storage the ability to hold a value (O-907).
        if (at.Source.Held && this.StatesOrigins(type) && this.ProveOwned(type, this.retentionWriter!.Owner) != ConstraintProof.Proven)
        {
            var (node, start) = (this.PremiseNode(environment, this.OwnedOrigin(type)!), this.retentionPaths.Count);
            this.retentionPaths.AddRange(this.retentionPath);
            this.retentionPaths.Add(node);
            this.retentionSources.Add(new(node, at.Source.Input, type, null, at.Signature, (start, this.retentionPaths.Count - start), at.Source.Shared));
        }

        // R (PLAN G935; the owner's O-359 (a), O-364 (a) (2)): a part held by value that names no Origin and holds no part by value is a source
        // of its own value with no node, matched by CanHold alone at every position of a storage R's Origin test lets keep its input (MayRetain:
        // where the input's Type states an Origin, a storage that as a whole may retain one of them; O-435 (a), F's G935 ruling 81); a raw
        // layer is no such source (the hold walk's). An rc or arc handle is one (Leaf: no part a write of it writes), its payload's parts,
        // held by value, further sources (PLAN G2082).
        if (layer < 0 && at.Source.Held && referent is null && !type.IsPointer &&
            this.Leaf(type, run))
        {
            this.retentionSources.Add(new(-1, at.Source.Input, type, null, at.Signature, (this.retentionPaths.Count, 0), Shared: false));
        }

        return referent is null ? -1 : layer;
    }

    // Whether the input fold asks at a state (Source; its past test, StorageWalk): at a part held by value, a source of its own Type or,
    // through the parts it holds by value, of theirs (an Origin-free leaf among them, R); and at an exclusive layer, through which borrows
    // are formed (past a shared layer, only there, SPEC 15.6.3; G408B-4 C-M2).
    private bool Asks(StorageAt at, HeldRange run)
    {
        this.Referent(run, out var exclusive);
        return at.Source.Held || exclusive;
    }

    // The input fold past a layer (Past, Admitted): what a source goes through the layer at node `layer` to (-1: none), reached, with the
    // layer on its path unless Related to the layer above.
    private void Through(OriginPremiseEnvironment environment, BoundType referent, int layer, StorageAt at)
    {
        if (at.Source.Input < 0 || layer < 0)
        {
            return;
        }

        var kept = !Related(environment, layer, at.Source.Above);
        if (kept)
        {
            this.retentionPath.Add(layer);
        }

        var path = kept ? this.PathId(at.Source.Path, layer) : at.Source.Path;
        this.StorageWalk(environment, referent, at with { Source = at.Source with { Held = false, Above = layer, Path = path } });
        this.retentionPath.RemoveRange(this.retentionPath.Count - (kept ? 1 : 0), kept ? 1 : 0);
    }

    // The id of a path (Through): its prefix's id with one more layer, interned for the computation (0: the empty path).
    private int PathId(int prefix, int layer)
    {
        if (!this.retentionPathIds.TryGetValue((prefix, layer), out var id))
        {
            id = this.retentionPathIds.Count + 1;
            this.retentionPathIds.Add((prefix, layer), id);
        }

        return id;
    }

    // SPEC 15.6.4 read as (iii) (DECISIONS R4-M154): whether a position can hold a source's value: an abstract part, or a position of no
    // Type (Admitted), any value whose Origin reaches it; else a value of the input's own part, the Origin-erased Types one (a pair layer by
    // an admitted case; an abstract part, any Type an instance makes it, SPEC 15.3.5), or a borrow formed through the source's layer, the
    // position a borrow whose referent's Type is one of the parts the layer's referent holds by value (Shows), or of any Type where the call may
    // form it in storage whose Places no Type shows: the layer a view that does not show its object whole (HoldContent.Owned), or Hides.
    private bool CanHold(BoundType? position, in RetentionSource source)
        => this.Shows(position, source) || (source.Through is { } layer && (layer.Holds == HoldContent.Owned || this.Hides(layer.Part, this.retentionViews.Instantiated)) &&
            this.BorrowsFrom(position!, null, source.Shared, this.retentionViews.Instantiated));

    // CanHold by what the Types show alone: the fit of a relation that only the call's solved Origins decide (Storages' pairs). A borrow formed in
    // storage that no Type shows is tied only where the contract states that its position lies within the borrow of the holder (SPEC 15.6.4, 15.6.3):
    // a pair asks whether the two Origins may be one, and at the holder's own slot Origin nothing ties such a borrow (SPEC 5.2.2; PLAN G2594). No
    // body stores one by a relation that its contract does not state (SPEC 8.15.1), and what a handed callable states is its record's (Bring).
    private bool Shows(BoundType? position, in RetentionSource source)
        => position is null || Abstract(position) ||
            (source.Own is { } own && (Abstract(own) || this.HoldsFrom(position, new(own, HoldStep.Inline, HoldContent.Its, HoldFlags.None, null, null), this.retentionViews.Instantiated))) ||
            (source.Through is { } layer && this.BorrowsFrom(position, layer.Part, source.Shared, this.retentionViews.Instantiated));

    // Whether a referent holds storage whose Places no Type shows (Holds' ask of no Part): a borrow formed there may be of any Type, in either mode
    // and whatever layers lead to it, the Loan kept the borrow of the holder, in that borrow's mode (SPEC 15.6.4).
    private bool Hides(BoundType? referent, RetentionView view)
        => this.HoldsFrom(referent, new(null, HoldStep.Shared, HoldContent.Its, HoldFlags.None, null, null), view);

    // Whether a position, or a part it carries (Holds), is a borrow of a part a referent holds by value (null: of any Type, Hides): one formed
    // through a source's layer. Past a shared layer (`shared`, the source's) no exclusive borrow is formed (SPEC 15.6.2, 15.6.3), so a position exclusive in
    // every admitted case asks there for no part that the referent's Type shows, only for what may lend by an authority of its own (SPEC
    // 15.6.4 "a borrow the call forms within the argument's storage", 5.2.1 condition 3: a foreign import's pointer): raw storage the
    // referent owns, and what its Type does not show: an abstract part, a part Binding did not bind and the object behind a view of an
    // open struct. Read in `view` (design-t 13.5: Compose's Meets reads the kept one, every other reader the instantiated one).
    private bool Borrows(BoundType? position, BoundType? written, BoundType? holder, BoundType? referent, bool shared, RetentionView view)
    {
        if (position is null)
        {
            return false;
        }

        if (this.retentionBorrowAnswers.TryGetValue((position, written, holder, referent, shared, view.Cases, view.Premises), out var known))
        {
            return known;
        }

        if (!this.retentionWalked.TryAdd((position, written, holder), 0))
        {
            return false;
        }

        this.termWalks++;
        var run = this.BodyRun(position, written, holder, view.Cases, out _);
        var borrows = false;
        if (this.Referent(run, out _) is { } target)
        {
            // The layer's entry asks for a Place, or a view's run (Repeated), that a Type shows, by the path's authority.
            borrows = referent is null || (!(shared && this.Steps(run, HoldStep.Exclusive)) && this.HoldsFrom(referent, target, view));
        }
        else
        {
            for (var i = run.Start; !borrows && i < run.End; i++)
            {
                var part = this.retentionHeld[i];
                borrows = (this.HeldByValue(position, part) || RawStorage(part)) &&
                    this.Borrows(part.Part, part.Written, part.Holder, referent, shared, view);
            }
        }

        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        if (borrows)
        {
            this.retentionBorrowAnswers[(position, written, holder, referent, shared, view.Cases, view.Premises)] = true; // A route to a borrow: a yes at every state on it.
        }

        return borrows;
    }

    // Whether a target or position keeps Content of an input by its class (Storages; Reads, PositionReads; SPEC 15.6.4, the owner's O-843
    // (A): what an argument's access path cannot lend, a result does not keep): a position other than an exclusive borrow or a part holding
    // parts by value whatever a read gives; an exclusive borrow (`position`, its Type) only where a read through the input may give a borrow
    // of its referent (Lends); a part holding parts by value none of its own.
    private bool KeepsRead(OriginPremiseEnvironment environment, PositionReads reads, BoundType? position, int input)
        => reads == PositionReads.Any || (reads == PositionReads.Exclusive && this.Lends(environment, input, position!));

    // Whether a read through input `input` may give a borrow of an exclusive position's referent (KeepsRead; SPEC 15.6.2, 15.6.3, 15.6.4,
    // 5.2, 5.2.1 condition 3; PLAN G2375): a Place the read reaches with write authority, through no shared layer, that the referent can be,
    // a part an exclusive layer met there holds by value (LayerHolds) or a punned Place, or, past any layer, what lends by an authority of
    // its own to any position (Lent); or what a holder behind a borrow that the read gives whole (Lender.Whole) lends through it, from storage
    // whose Places no Type shows (Holds' ask of no Part: a Loan Field's), where that borrow lasts the position's Origin (Lasts, by the Whole
    // closure: a callable that the contract hands may be what lends), so never at the holder's own slot Origin (SPEC 5.2.2; PLAN G2594).
    // The walk starts at the input's own run (LentRun). Each input is walked once and each (input, position
    // Type) answered once per computation, in its one instantiated view (the key's cases). It runs at the rows' sites alone, never inside a
    // walk: LayerHolds' HoldsFrom clears Holds' visits, so no run may be open on retentionHeld. The punned Place is read as the referent
    // being punnable (TyCtxt.Punnable: over the bytes of a Place the layer reaches; its size is not tested, which only keeps more). The
    // Punnable clause is temporary (P2, DECISIONS R7-M412): removal when PLAN G562 puts the punned Place into Holds (the one fit).
    private bool Lends(OriginPremiseEnvironment environment, int input, BoundType position)
    {
        Debug.Assert(this.retentionHeld.Count == 0, "Lends runs inside a retention walk.");
        _ = this.Resume(input); // A may-fact: every Past lender, at once (R7-M412), past the input's own run (LentRun).
        var lent = this.retentionLends[input];
        if (lent.Any || lent.PastAny)
        {
            return true;
        }

        var cases = this.retentionViews.Instantiated.Cases;
        if (!this.retentionLendAnswers.TryGetValue((input, position, cases), out var lends))
        {
            var target = this.PositionReferent(position);
            var (marks, stamp) = (Reused(ref this.retentionWholeMarks, environment.Closure.NodeCount + 1), (int?)null);
            Debug.Assert(lent.End == lent.PastStart, "Lends alone walks an input here, so its two runs are one.");
            for (var i = lent.Start; !lends && i < lent.PastEnd; i++)
            {
                // A referent Binding did not bind holds any (DECISIONS BU-36).
                var lender = this.retentionLentLayers[i];
                lends = (lender.Kind == LenderKind.Exclusive && (target is not { } referent || this.LayerHolds(referent, lender.Layer) || this.types.Punnable(referent.Part!) != Punning.No)) ||
                    (target is not null && lender.Whole is { } whole && this.Hides(lender.Layer.Part, this.retentionViews.Instantiated) &&
                        this.OwnNodes(environment, position) is [var (own, _), ..] && this.Lasts(environment, lender with { Life = whole }, marks, stamp ??= this.Mark(environment, own, default, marks)));
            }

            this.retentionLendAnswers.Add((input, position, cases), lends);
        }

        return lends;
    }

    // The referent entry of an exclusive position's layer (Lends, SPEC 15.5's lenders); null for a part Binding did not bind.
    private Hold? PositionReferent(BoundType position)
    {
        var run = this.BodyRun(position, null, null, this.retentionViews.Instantiated.Cases, out _);
        var target = this.Referent(run, out _);
        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        return target;
    }

    // Begins Lent's walks of a computation over `inputs` inputs (RetentionRows, LendingRows): no input walked.
    private void BeginLent(int inputs)
    {
        Array.Clear(Reused(ref this.retentionLends, inputs), 0, inputs);
        this.retentionLent.Clear();
        this.retentionLentLayers.Clear();
        this.retentionLendAnswers.Clear();
    }

    // Whether a run of retentionLentLayers met what lends to any position: an own-authority lender met with any authority, or an undecided
    // part; never a crossing (15.6.4 reaches through no raw layer). Read once per run (LentRun, Resume keep it: LentRuns.Any, PastAny),
    // never per Lends query.
    private bool AnyLends(int start, int end)
    {
        var any = false;
        for (var i = start; !any && i < end; i++)
        {
            any = this.retentionLentLayers[i].Kind is LenderKind.Authority or LenderKind.Shared or LenderKind.Undecided;
        }

        return any;
    }

    // Lent's walk from input `input` through no shared layer, once per input and computation (Lends, LendingRows): its run of
    // retentionLentLayers, each shared step a Past lender its readers resume (Resume). The walk starts at the input's own run (Referent):
    // its own layer's entry is tested as an own-authority lender (an open object's view, HoldContent.Owned); otherwise, where exclusive, it
    // is the input's own lender (LenderKind.Own), no lending layer of Lends', a borrow through it being the input's own Value source, which
    // CanHold judges under its Origin, and where shared, a Past lender. Past an exclusive one, the walk has write authority (exclusive in
    // some admitted case), the layer bounding what it meets; a by-value input walks its Type with write authority, bounded by no layer:
    // storage the body owns, which lasts no Origin of the contract (Lasts).
    private (int Start, int End) LentRun(int input)
    {
        ref var known = ref this.retentionLends[input];
        if (known.Walked)
        {
            return (known.Start, known.End);
        }

        var type = this.retentionArguments[input];
        var own = this.BodyRun(type, null, null, this.retentionViews.Instantiated.Cases, out _);
        var layer = this.Referent(own, out var exclusive);
        this.retentionHeld.RemoveRange(own.Start, own.End - own.Start);
        var start = this.retentionLentLayers.Count;
        if (layer is not { } entry)
        {
            this.Lent(input, type, written: true, life: null, loan: false, raw: false);
        }
        else if (OwnLender(entry))
        {
            this.retentionLentLayers.Add(new(exclusive ? LenderKind.Authority : LenderKind.Shared, entry, type, false, false));
        }
        else if (exclusive)
        {
            this.retentionLentLayers.Add(new(LenderKind.Own, entry, type, false, false));
            this.Lent(input, entry.Part!, written: true, type, loan: false, raw: false);
        }
        else
        {
            this.retentionLentLayers.Add(new(LenderKind.Past, entry, type, false, false));
        }

        known = known with { Walked = true, Start = start, End = this.retentionLentLayers.Count, Any = this.AnyLends(start, this.retentionLentLayers.Count) };
        return (known.Start, known.End);
    }

    // Lent's walk from input `input` past each shared step its run met (LentRun's Past lenders, and those met past them), once per input
    // and computation: its run of retentionLentLayers. Each reader resumes what its question needs (G2348 r4 R4.2): Lends every input at
    // once, LendingRows an input its gate admits.
    private (int Start, int End) Resume(int input)
    {
        var (start, end) = this.LentRun(input);
        ref var known = ref this.retentionLends[input];
        if (!known.Resumed)
        {
            var past = this.retentionLentLayers.Count;
            for (var i = start; i < end; i++)
            {
                this.ResumePast(input, i);
            }

            for (var i = past; i < this.retentionLentLayers.Count; i++)
            {
                this.ResumePast(input, i);
            }

            known = known with { Resumed = true, PastStart = past, PastEnd = this.retentionLentLayers.Count, PastAny = this.AnyLends(past, this.retentionLentLayers.Count) };
        }

        return (known.PastStart, known.PastEnd);
    }

    // Lent's walk past lender `at` of input `input` where it is a shared step (Past): its part read without write authority.
    private void ResumePast(int input, int at)
    {
        if (this.retentionLentLayers[at] is { Kind: LenderKind.Past } past)
        {
            this.Lent(input, past.Layer.Part!, written: false, past.Life, past.Loan, past.Raw);
        }
    }

    // SPEC 15.5's reader alone (PositionRows; O-874 (I)+(R), O-876 (A)): Lent's walk from input `input` past each raw layer its own run
    // crossed (LentRun's Cross lenders, and those met past them), with that run's write authority, once per input and computation: its run
    // of retentionLentLayers. It passes no shared step.
    private (int Start, int End) Crossings(int input)
    {
        var (start, end) = this.LentRun(input);
        ref var known = ref this.retentionLends[input];
        if (!known.Crossed)
        {
            var crossed = this.retentionLentLayers.Count;
            for (var i = start; i < end; i++)
            {
                this.ResumeCross(input, i, written: true);
            }

            for (var i = crossed; i < this.retentionLentLayers.Count; i++)
            {
                this.ResumeCross(input, i, written: true);
            }

            known = known with { Crossed = true, CrossStart = crossed, CrossEnd = this.retentionLentLayers.Count };
        }

        return (known.CrossStart, known.CrossEnd);
    }

    // SPEC 15.5's reader alone (PositionRows): Lent's walk from input `input` past both a shared step and a raw layer, read without write
    // authority: each shared step its crossings met (Crossings), each raw layer met past its shared steps (Resume), and every step met past
    // those, once per input and computation: its run of retentionLentLayers.
    private (int Start, int End) PastCrossings(int input)
    {
        var (crossings, past) = (this.Crossings(input), this.Resume(input));
        ref var known = ref this.retentionLends[input];
        if (!known.PastCrossed)
        {
            var crossed = this.retentionLentLayers.Count;
            for (var i = crossings.Start; i < crossings.End; i++)
            {
                this.ResumePast(input, i);
            }

            for (var i = past.Start; i < past.End; i++)
            {
                this.ResumeCross(input, i, written: false);
            }

            for (var i = crossed; i < this.retentionLentLayers.Count; i++)
            {
                this.ResumePast(input, i);
                this.ResumeCross(input, i, written: false);
            }

            known = known with { PastCrossed = true, PastCrossStart = crossed, PastCrossEnd = this.retentionLentLayers.Count };
        }

        return (known.PastCrossStart, known.PastCrossEnd);
    }

    // Lent's walk past lender `at` of input `input` where it is a raw layer (Cross): its pointee, with the authority `written` of the run
    // that met it (a raw layer grants none and keeps a shared layer's restriction), the Life and Raw mark the crossing published.
    private void ResumeCross(int input, int at, bool written)
    {
        if (this.retentionLentLayers[at] is { Kind: LenderKind.Cross } cross)
        {
            this.Lent(input, cross.Layer.Part!, written, cross.Life, cross.Loan, cross.Raw);
        }
    }

    // Lends' walk over Holdings from an input: a Type read with write authority (`written`) or without, on a path whose borrows the Type
    // `life` bounds by its own Origins (SPEC 15.6.3: a reborrow lies within the outermost exclusive layer it is formed through, a borrow
    // past a shared layer within the last such layer; none for a by-value input's own storage, which the body bounds (SPEC 15.6.5, O-881:
    // an owning raw layer's pointee keeps it); an rc or arc handle states none and changes none, and no step keeps a null Life while it
    // leaves the holder's storage with write authority; SPEC 15.5 with O-878 (R4), O-881 (A): past a raw layer stating no Origin, its
    // pointee Type), past a Type argument or not
    // (`loan`) and past such a raw layer or not (`raw`), each state once per input (retentionLent). It publishes what it meets onto
    // retentionLentLayers (Lender): what lends by an authority of its own (OwnLender: an abstract part, raw storage a value owns, the
    // object behind a view of an open struct), with write authority or without, a part Binding did not bind and Binding's Limit (an
    // incomplete run), each exclusive layer met with write authority, each shared step (a shared borrow, an rc or arc handle's payload:
    // Past, with the Life, Type argument and Raw marks past it) and each raw layer, owning or not (Cross, SPEC 15.5 with O-874 (I)+(R),
    // O-876 (A): past an owning one the bound and the mark as met, owned storage living with its holder; past one stating no Origin the
    // pointee Type and the Raw mark). It goes past neither step: their readers resume them (Resume a shared step, for 15.6.4 and 15.5;
    // Crossings and PastCrossings a crossing, for 15.5 alone, so 15.6.4's retention and reach through raw layers stay unchanged), so no
    // walk forms what lies past a shared or raw layer unless a reader's question needs it. It goes past every other entry but an
    // own-authority lender and an erased environment (a common Function Type's: Owned, its results depending on no receiver, SPEC 7.7.4,
    // 15.6.4), which hold nothing that lends; past a Type argument too (HoldStep.Loan): it has no Places and grants no access (SPEC
    // 15.3.5), but a `Loan<… during s>` part holds its Loan and keeps its source in use, so a read kept through it is kept where the
    // Loan's Type lends (an iterator's `next`, G2375's revision 1).
    private void Lent(int input, BoundType type, bool written, BoundType? life, bool loan, bool raw)
    {
        if (!this.retentionLent.Add((input, type, written, life, loan, raw)))
        {
            return;
        }

        var run = this.BodyRun(type, null, null, this.retentionViews.Instantiated.Cases, out var complete);
        if (!complete)
        {
            this.retentionLentLayers.Add(new(LenderKind.Undecided, default, life, loan, raw));
        }

        for (var i = run.Start; i < run.End; i++)
        {
            var entry = this.retentionHeld[i];
            if (OwnLender(entry))
            {
                this.retentionLentLayers.Add(new(written ? LenderKind.Authority : LenderKind.Shared, entry, life, loan, raw));
                if (RawStorage(entry) && entry.Part is not null)
                {
                    this.retentionLentLayers.Add(new(LenderKind.Cross, entry, life, loan, raw)); // Owned storage lives with its holder.
                }

                continue;
            }

            if (entry.Step is HoldStep.Address)
            {
                var kind = this.OwnNodesOmit(entry.Part!) ? LenderKind.Unsupported : LenderKind.Cross; // O-889 (A'): until PLAN G2415.
                this.retentionLentLayers.Add(new(kind, entry, entry.Part, loan, true)); // O-878 (R4), O-881 (A): the pointee's own Origins.
                continue;
            }

            if (entry.Step is HoldStep.Erased)
            {
                continue;
            }

            if (entry.Part is not { } part)
            {
                this.retentionLentLayers.Add(new(LenderKind.Undecided, entry, life, loan, raw)); // A part Binding did not bind: any.
                continue;
            }

            var borrow = Dereference(entry);
            if (written && entry.Step == HoldStep.Exclusive && borrow)
            {
                this.retentionLentLayers.Add(new(LenderKind.Exclusive, entry, life ?? type, loan, raw, type));
            }

            // A raw layer met here (a pair's raw case, stepped as no crossing) bounds its pointee by the pointee's own Origins, as Address does
            // (O-878 (R4)).
            var step = EntryStep(entry);
            var (bound, argument) = ((entry.Flags & HoldFlags.Raw) != 0 ? part : !borrow ? life : step == HoldStep.Shared ? type : life ?? type, loan || entry.Step == HoldStep.Loan);
            if (!StepWrites(step))
            {
                this.retentionLentLayers.Add(new(LenderKind.Past, entry, bound, argument, raw, borrow ? type : null));
                continue;
            }

            // No step keeps a null Life while it leaves the holder's storage with write authority: a handle's payload is a shared step
            // (EntryStep) resumed without it (ResumePast), and a raw layer is bounded by its pointee. A Life still null with write authority is
            // storage the body owns (Lender, Lasts).
            Debug.Assert(!written || bound is not null || (entry.PassesOn && (entry.Flags & HoldFlags.ReadOnly) == 0), "A step out of the holder's storage keeps a null Life with write authority (SPEC 15.6.2, 15.6.5).");
            this.Lent(input, part, written, bound, argument, raw);
        }

        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
    }

    // Whether an exclusive layer a read meets with write authority (`layer`, Lent's) can lend an exclusive position's referent (`target`,
    // its entry; SPEC 15.6.3, 15.6.4): a part the layer's referent holds by value is a Place of the referent's Type (HoldsFrom, Borrows'
    // fit; any where the layer is a view that does not show its object whole). The shown fit alone: Lends adds the punned Place (P2).
    private bool LayerHolds(in Hold target, in Hold layer)
        => this.HoldsFrom(layer.Holds == HoldContent.Owned ? null : layer.Part, target, this.retentionViews.Instantiated);

    // One Borrows query (CanHold's borrow fit) from a fresh visit set, kept as HoldsFrom keeps Holds': a no is every state's it met. The
    // answer of a state reads the state, the referent and the source's layer alone (its run, ByValue, its parts, the layer entry's
    // HoldsFrom), never the position that asked (G408B-12).
    private bool BorrowsFrom(BoundType position, BoundType? referent, bool shared, RetentionView view)
    {
        this.retentionWalked.Clear();
        if (this.Borrows(position, null, null, referent, shared, view))
        {
            return true;
        }

        foreach (var (met, written, holder) in this.retentionWalked.Keys)
        {
            this.retentionBorrowAnswers[(met, written, holder, referent, shared, view.Cases, view.Premises)] = false;
        }

        return false;
    }

    // Whether a storage holds what an entry asks, as itself or a part held by value (its entries; HeldByValue, an rc or arc payload's
    // included, PLAN G2082), for an exclusive ask a part a write writes (ByValue: past an rc or arc handle no exclusive borrow of a part
    // that a Type shows is formed, SPEC 15.6.2): an Inline entry a value of its Part, a dereference (Referent's) a Place of its Part or,
    // with Repeated, a view's run of it (SPEC 4.8.1: also an empty one), one of no Part only storage whose Places no Type shows
    // (OwnLender, LoanArgument), past an rc or arc handle and a safe reference too, but not an abstract part behind the reference: a body cannot
    // turn an opaque value into another Type, so it lends that part alone, and what a callable that knows the part lends is its record's
    // (Compose, which has none yet for a virtual of an input's open struct: PLAN G2621; PLAN G2636); an Empty part answers at its own level (PartHolds). An
    // abstract part, a part Binding did not bind (Rejected storage keeps the rows that hold whatever it is, BU-36) and raw storage a value
    // holds (RawStorage; SPEC 5.7,
    // 5.2, DECISIONS BU-91) hold any (a referent an abstract part is may hold any part, as an implementation of its Contract may), so a
    // borrow formed within raw storage, punned or not, is one formed through its holder; an object that its view does not show whole holds
    // any for a borrow alone (OwnLender).
    private bool Holds(BoundType? storage, in Hold asked, RetentionView view)
    {
        if (storage is null)
        {
            return true;
        }

        if (this.retentionHoldAnswers.TryGetValue((storage, asked, view.Cases, view.Premises), out var known))
        {
            return known;
        }

        if (!this.retentionParts.TryAdd(storage, 0))
        {
            return false;
        }

        this.termWalks++;
        var holds = asked.Part is { } shown && this.Fits(storage, shown);
        var run = holds ? default : this.BodyRun(storage, null, null, view.Cases, out _);
        for (var i = run.Start; !holds && i < run.End; i++)
        {
            var part = this.retentionHeld[i];
            var byValue = asked is { Step: HoldStep.Exclusive, Part: not null } ? this.ByValue(storage, part) : this.HeldByValue(storage, part);
            var leads = byValue || (asked.Part is null && Dereference(part) && !(part.Part is { } behind && Abstract(behind)));
            holds = (asked.Part is null && LoanArgument(part)) || (leads && this.PartHolds(part, asked, view)) ||
                (OwnLender(part) && (part.Holds != HoldContent.Owned || (leads && asked.Step != HoldStep.Inline)));
        }

        this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        if (holds)
        {
            this.retentionHoldAnswers[(storage, asked, view.Cases, view.Premises)] = true; // A route to a fit: a yes at every route.
        }

        return holds;
    }

    // One Holds query (CanHold's own value, Borrows' layer entry, LayerHolds' layer) from a fresh visit set. A no is every state's it met: with no yes to
    // stop it, the walk met each state below them, and none fits. So a later position's query reads the answers, not the visits (a visit
    // set shared across positions would answer no where a route holds: G408B-9 R2).
    private bool HoldsFrom(BoundType? storage, in Hold asked, RetentionView view)
    {
        this.retentionParts.Clear();
        if (this.Holds(storage, asked, view))
        {
            return true;
        }

        foreach (var met in this.retentionParts.Keys)
        {
            this.retentionHoldAnswers[(met, asked, view.Cases, view.Premises)] = false;
        }

        return false;
    }

    // Holds below a part held by value: an Empty one (SPEC 4.1: no element) holds no Place and no run below it; a view's run of its own Type
    // (4.8.1) and, for a stored value, what lies below it (4.3.3: a fill's value keeps its Loans).
    private bool PartHolds(in Hold part, in Hold asked, RetentionView view)
        => (part.Flags & HoldFlags.Empty) == 0 || asked.Step == HoldStep.Inline
            ? this.Holds(part.Part, asked, view)
            : (asked.Flags & HoldFlags.Repeated) != 0 && part.Part is { } element && asked.Part is { } shown && this.Fits(element, shown);

    // Whether a position's Type and a value's are one, Origins erased (TyCtxt.Erase), a pair layer by one of its admitted cases; at an
    // erased callee (retentionErased) also where an instance may make them one (MayUnify, asked where either varies by instance): its
    // implementation is compared where each abstract part and length is known (SPEC 15.6.4, 8.15.1; DECISIONS BU-66; PLAN G2295), so its
    // `ref/U` may hold a borrow of an i32 and its `ref/[N of i32]` one of a `[2 of i32]`, its `ref/(U, i32)` none. An identity premise is
    // read, as every erased callee's Types are premised in the calling definition's view (`E is Node`: Node never meets an i32); no other
    // Constraint is: a `U is Copy` still meets a `string`. Retention's one Origins-erased Type test, Sites' too (a written storage's
    // parts, Binding.Retention.Handed.cs), and MayHold's (CallMayCarry's filter, outside a computation, so without the MayUnify arm).
    private bool Fits(BoundType position, BoundType value)
        => ReferenceEquals(this.types.Erase(position), this.types.Erase(value)) || this.CaseFits(position, value) || this.CaseFits(value, position) ||
            (this.retentionErased && (position.VariesByInstance || value.VariesByInstance) && this.MayUnify(position, value));

    // Whether one admitted case of a pair layer (SPEC 8.1.1's table, Form) is another Type, Origins erased.
    private bool CaseFits(BoundType pair, BoundType other)
    {
        if (!TryPairLayer(pair, out _, out var target))
        {
            return false;
        }

        var (admitted, erased) = (this.LayerAdmitted(pair), this.types.Erase(other));
        foreach (var semantics in PairCases)
        {
            if ((admitted & semantics.ToMask()) != 0 && ReferenceEquals(this.types.Erase(this.Form(semantics, target, null)), erased))
            {
                return true;
            }
        }

        return false;
    }

    // A Value source of an input (RetentionSources): its node, the part of its own value it is (null: one reached through an exclusive
    // layer), the entry of the borrow layer it is, through which it forms borrows (null: none), the walked signature's declared Type
    // where it was met (StorageAt.Signature, DECISIONS BU-113, BU-202: the input's declared Type at the walk's root; null where none
    // pairs), and its path, the nodes every one of which a position's closure must reach (retentionPaths: the layers it is formed through
    // but those Related to the layer above, its own last unless Related), and whether its layer or one above it is a shared layer in every
    // admitted case: a shared borrow, or an rc or arc handle (SourceAt.Shared).
    private readonly record struct RetentionSource(int Node, int Input, BoundType? Own, Hold? Through, BoundType? Signature, (int Start, int Count) Path, bool Shared);

    // What Lent's walk met from an input (SPEC 15.5, 15.6.3): its kind, its entry (the layer for Exclusive and Own), the Type whose own
    // Origins bound a borrow formed on its path (Life; null: no layer, and a null Life read with write authority, Authority, is storage the
    // body owns; Exclusive and Own never have a null Life), whether it lies past a Type argument (Loan) and whether past a raw layer stating
    // no Origin (Raw: SPEC 15.6.4's raw-layer rules cut retention there; O-874's 15.6.4 sentence: they do not limit 15.5's examination). A
    // step's Life, Loan and Raw are those of what lies past it. Whole: the Type of a borrow layer that a read gives
    // whole, an exclusive one met with write authority (an exchange, an iterator's item) or a shared one past the input's own (a Copy), whose
    // own Origin bounds what is lent through it then; null for any other lender. 15.6.4's Lends alone reads it.
    private readonly record struct Lender(LenderKind Kind, Hold Layer, BoundType? Life, bool Loan, bool Raw, BoundType? Whole = null);

    // A value that a handed callable's call writes or is given (WrittenParts), by its Type; undecided where its entries met Binding's Limit
    // (not Complete) or a Limited premise table (Unsupported: PremiseClassesOf).
    private readonly record struct WrittenPart(BoundType Type, bool Complete, bool Unsupported);

    // Lent's runs from one input (LentRun, Resume, Crossings, PastCrossings): whether each is walked, its range of retentionLentLayers and,
    // for the two 15.6.4 reads, whether it met what lends to any position (AnyLends).
    private readonly record struct LentRuns(bool Walked, int Start, int End, bool Any, bool Resumed, int PastStart, int PastEnd, bool PastAny, bool Crossed, int CrossStart, int CrossEnd, bool PastCrossed, int PastCrossStart, int PastCrossEnd);

    // How Lent met a lender: an exclusive layer with write authority (Exclusive); the input's own exclusive layer (Own); an own-authority
    // lender (OwnLender) with write authority (Authority) or only without it (Shared); a shared step it does not go past (Past: its entry,
    // and the Life, Type argument and Raw marks of what lies past it); a raw layer, owning or not, it does not go past (Cross, SPEC 15.5
    // with O-874 (I)+(R), O-876 (A): past an owning one the bound kept and the Raw mark as met, past one stating no Origin the pointee
    // Type's own Origins, O-878 (R4), and the Raw mark), which only 15.5's reader resumes (Crossings, PastCrossings); a raw layer stating
    // no Origin whose pointee's parts hold Origins its own nodes leave out (OwnNodesOmit), which no walk goes past and which rests the
    // position on one located Unsupported_Kd at the input (Unsupported; O-889 (A'), PLAN G2415 removes it with the crossing bound read as
    // the pointee's OwnedOrigins, with or after G2411); a part Binding did not bind or an incomplete run (Undecided).
    private enum LenderKind : byte
    {
        Exclusive,
        Own,
        Authority,
        Shared,
        Past,
        Cross,
        Unsupported,
        Undecided,
    }
}
