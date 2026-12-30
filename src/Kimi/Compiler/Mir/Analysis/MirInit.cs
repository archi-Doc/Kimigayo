// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns initialization and moves (A1; SPEC 15.1, 14.10.3, 7.2.3; DECISIONS R4-M21, R4-M6a, R4-M69) per body and Semantics case view.
// Input: a validated body, its move paths (MirMoveData), its dataflow (MirDataflow), the selected view (MirCases) and the report, the
// program's MirReport, the one A2 records into (MirDrops.Begin reads program.Problems; the driver and both harnesses pass the same object).
// Output: the Language problems UninitializedPlace_Kd, MovedPlace_Kd, ReassignedLet_Kd, StaticMovePathRequired_Kd and
// DefaultArgumentMove_Kd through A2's record of them (MirDrops.Problem), which adds each one outside every inline default copy to
// MirReport (a copy's is its template's check, SPEC 7.2.3, R4-M69); a broken contract, InternalInvariant_Kd, to MirReport wherever it
// lies; OwnershipStorageLimit_Kd, the arena limit, through MirDataflow.StorageLimit; to A2, with each problem, its subject in the
// location's scope (R4-M102, R4-M132), the paths its entry initializes (the arguments'; a constructing _0's own bit has no subtree event) and, in its checks replay, the state
// before each Drop, with whether the runtime edges reach it, and each state event the runtime edges reach; to A5, which runs after A4's
// rounds, from a second solve of a view that has a Drop of parts alone, where such a part may be (Ask, Holds; PLAN G4138).
// Six lanes per path, joined by union: MaybeUninit, MaybeMoved, EverInit, for A2 MaybeInit and MaybePartial (a non-root path a Move, a
// Drop or a case test's edge excluding its Case took out of its parent, cleared with the subtree by any event of an ancestor-or-self and
// by an exclusive borrow of one, Lend), and Unplaced, A1's alone: the value the path holds lacks a part no Place names (a construction
// left it unplaced on the path; a Places Call's construction its entry).
// A definition initializes a path's subtree but its Never parts and what a temp it takes left unplaced on the path (MirMoveData's
// NeverParts and Carries, SPEC 14.10.3; a fact on a Move Path is MaybeUninit, its complement Unplaced), clearing Unplaced first: a
// carry gives its destination its fact where its source's own bit is set, and one onto the defined path itself (a Use of a whole temp
// that holds nothing there places nothing) keeps the destination's state instead, which is exact only where the value's construct
// cannot touch the destination, a first placement (a builder temp, or a binding whose lifetime starts at the Use: a let or var
// initialization or binding, the return local): its state is then the same on the paths that hold the value and on those that do
// not, though not on every path (a result temp in a loop keeps what an earlier iteration left),
// a Move or a Drop uninitializes it and clears Unplaced, StorageLive and StorageDead start a fresh binding lifetime; a use needs its whole subtree initialized on
// every incoming path, its own bit being the construction fact, and no Unplaced bit in it; a use through a runtime Index of storage reports on its receiver under
// the selection's subject, its position local's, as the selection's guard, a use where the receiver is located, does (the builder's
// contract, DECISIONS R4-M56), so the two are one problem unless the receiver changed in between. Every root is tracked (A2 reads
// temporaries' states). The state rules report a temp's use as a program Place's but for its own bit: a temp that holds nothing
// holds the Never value, which a consumption takes as it is (SPEC 3.8, 14.10.3), and its parts are what a construction left
// unplaced (R4-M175), a part being a Place in its Temporary Place (SPEC 3.4); a Places Call's construction's own Unplaced bit is read only
// where it is taken (its literal's lookups and insertions are its own steps, SPEC 15.1.2, 12.4.3). A whole temp that a placing location's operand moves is
// transferred, not used (SPEC 3.5.3, 12.4.3): an Assign's Use or aggregate, whose carries give its state to the component, and a
// Places Call, a construction's insertion, whose facts give it its lacking entry (PLAN G442). An Assign transfers only into a
// destination with a Move Path: one without (MirMoveData.Find under the view, or a static Place) has no component to take the temp's
// state, so the temp is used there and the location's facts do not apply (a PairLayer the view makes a reference, which MirMoveData's
// view-independent paths pass), an incomplete value being UninitializedPlace_Kd at the write (SPEC 15.1.3; the owner's O-319 (a));
// a Places Call's construction is a temp, which has its path. A Deliver is checked only where the runtime edges reach it, as only
// they deliver; a Return checks nothing. A Move without a Move Path is reported whatever its
// root: DefaultArgumentMove_Kd for a default template's prepared slot or its owned contents, which the default cannot Move (SPEC 7.2.3),
// else StaticMovePathRequired_Kd. A body no view decides is analyzed once, for every view.
// Invariants: no Unplaced bit is set in a Move Path's subtree at a Drop the runtime edges reach, which A2 destroys whole by its own bit,
// and no definition the runtime edges reach keeps its path's state (a Use of a temp that holds nothing would set MaybeInit, A2's lane,
// where nothing was placed): a construction leaves a part unplaced, and a temp holds nothing, only after a Never form, which ends the
// runtime paths (SPEC 14.9.3, 14.10.3); and no path, assumed too, reaches an overwrite's Use without its value (the Use of a temp
// MirBuilder.Replace published as MirLocalRole.Assigned), as a path without it goes around the overwrite (SPEC 13.7.1; DECISIONS
// R4-M62), so a kept definition is a first placement; a broken one is InternalInvariant_Kd at the location. An edge of a case test
// makes each Case path it excludes vacuous (Edge; PLAN G220), and a tested Place's Case changes only by a definition or a storage event
// of an ancestor-or-self, which clears or sets that vacuity with its subtree, or through an exclusive borrow of one, which ends it (Lend;
// PLAN G4133): MirMoveData lists the Cases of builder temps alone (Subjects, MirBuilder.HoldSubject; try and for Subjects; Formatting's
// Results), which the program reaches through the names its Patterns bind alone, an exclusive one where a pair layer admits owner and uniq
// (a guard candidate is a shared Ref); only the pass edge's Pattern and Bind, and a try's payload moves on its two edges
// (MirBuilder.Try), read a Downcast Place; and a narrowed path lies only under Case payloads and Tuple elements (SPEC 14.8.1), never under
// a struct with a drop, but for the Field of a temporary that a term moves from (SPEC 14.10.2), whose Move leaves such a struct incomplete
// for good. A producer breaking this would let A2 Elide a live payload, so it is a contract.
// Must not judge Take eligibility (Binding's), decide a Drop (A2's), apply a derived-problem rule (MirReport's) or copy the body per view.

using System.Runtime.InteropServices;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Mir;

/// <summary>Initialization and moves (A1, SPEC 15.1): <see cref="Run"/> analyzes a body under the selected view.</summary>
/// <param name="flow">The dataflow, begun with the body.</param>
/// <param name="moves">The move paths, built for the body.</param>
/// <param name="cases">The Semantics case views, a view of the body selected.</param>
/// <param name="drops">Drop elaboration (A2), begun with the body, which the checks replay feeds.</param>
internal sealed class MirInit(MirDataflow flow, MirMoveData moves, MirCases cases, MirDrops drops)
{
    /// <summary>The lanes per path, each set and cleared by its bit 1 &lt;&lt; lane.</summary>
    internal const int Lanes = 6;

    /// <summary>MaybeUninit.</summary>
    internal const int Uninit = 0;

    /// <summary>MaybeInit, which A2 reads.</summary>
    internal const int Init = 3;

    /// <summary>MaybePartial, which A2 reads: the path was taken out of its parent, whose own bit stayed, by a Move, a Drop or a case
    /// test's edge excluding its Case.</summary>
    internal const int Partial = 4;

    private const int Moved = 1; // MaybeMoved.
    private const int Ever = 2; // EverInit.
    private const int Unplaced = 5; // The value lacks a part no Place names; A1's alone.
    private const int Fresh = (1 << Moved) | (1 << Ever) | (1 << Init) | (1 << Partial) | (1 << Unplaced); // Cleared where a binding lifetime starts.

    private readonly List<int> holding = []; // Each location's run: the locals of which a part asked for may be there after it (Answer).
    private (int Start, int Count)[] holdingAt = []; // By location: its run.
    private HashSet<int> asked = []; // The parts asked for (Ask).
    private bool[] held = [];

    /// <summary>Analyzes a body under the selected view; view 0 of a body no view decides analyzes it for every view.</summary>
    /// <param name="body">The body.</param>
    /// <param name="view">The selected view.</param>
    /// <param name="report">The problems of the program version.</param>
    /// <returns>False when the body's state arena exceeds the analyses' limit (R4-M15a), so that no view of it is analyzed.</returns>
    internal bool Run(MirBody body, long view, MirReport report)
    {
        if (view > 0 && !moves.ViewDependent)
        {
            return true;
        }

        var all = MirCases.Every(body);
        var state = flow.Prepare(0, Lanes * ((moves.FlowCount + 63) >> 6), Lanes * ((moves.Paths.Length + 63) >> 6), out var words);
        if (state is null)
        {
            MirDataflow.StorageLimit(report, body, all, MirStorageTable.Initialization, words); // R4-M15a: the driver stops the views.
            drops.Incomplete(DiagnosticCode.OwnershipStorageLimit_Kd, default);
            return false;
        }

        var transfer = this.Solve(body, view, report, state);
        for (var local = 1; local < body.Locals.Length && body.Locals[local].Kind == MirLocalKind.Arg; local++)
        {
            drops.Event(new(0, -1), moves.Find(new(local), out _), set: true, transfer.Views); // A2 sets the arguments' flags at the entry.
        }

        transfer.Checks = true;
        flow.Replay(ref transfer);
        return true;
    }

    /// <summary>Solves the selected view again, recording nothing, for <see cref="Holds"/>. Run cannot publish that: which parts are asked for
    /// is known only when A5 runs, so it would keep every part's state at every location of every body until then.</summary>
    /// <param name="body">A body whose view <see cref="Run"/> completed, its move paths built.</param>
    /// <param name="view">The view.</param>
    /// <param name="report">The problems of the program version.</param>
    /// <param name="parts">The Move Paths asked for.</param>
    internal void Ask(MirBody body, long view, MirReport report, HashSet<int> parts)
    {
        this.asked = parts;
        this.holding.Clear();
        MirDataflow.Grow(ref this.holdingAt, body.Statements.Length + body.Blocks.Length);
        var state = flow.Prepare(0, Lanes * ((moves.FlowCount + 63) >> 6), Lanes * ((moves.Paths.Length + 63) >> 6), out _);
        var transfer = this.Solve(body, view, report, state!); // Within the limit, as Run was.
        transfer.Answers = this;
        flow.Replay(ref transfer);
    }

    /// <summary>Gets whether a part of a local that the last <see cref="Ask"/> asked for may be initialized after a location.</summary>
    /// <param name="location">The location: a statement's index, or a block's <see cref="MirMoveData.Insertion"/>.</param>
    /// <param name="local">The local.</param>
    /// <returns>Whether it may (MaybeInit).</returns>
    internal bool Holds(int location, int local)
        => CollectionsMarshal.AsSpan(this.holding).Slice(this.holdingAt[location].Start, this.holdingAt[location].Count).Contains(local);

    // Whether a SwitchInt's values list a Case ordinal.
    private static bool Lists(ReadOnlySpan<MirSwitchCase> values, int ordinal)
    {
        foreach (var value in values)
        {
            if (value.Value == ordinal)
            {
                return true;
            }
        }

        return false;
    }

    // The converged states of the selected view.
    private Transfer Solve(MirBody body, long view, MirReport report, ulong[] state)
    {
        MirDataflow.Grow(ref this.held, moves.MaxCarried);
        var transfer = new Transfer(body, moves, cases, flow, state, drops)
        {
            Report = report, Views = moves.ViewDependent ? 1UL << (int)view : MirCases.Every(body), Held = this.held,
        };
        flow.Forward(ref transfer);
        return transfer;
    }

    // Records, from the state after a location, the locals of which a part asked for may be there.
    private void Answer(int location, ulong[] state)
    {
        var start = this.holding.Count;
        foreach (var part in this.asked)
        {
            var path = moves.Paths[part];
            if (MirDataflow.Any(state, Lanes, Init, part, path.End) && !CollectionsMarshal.AsSpan(this.holding)[start..].Contains(path.Local))
            {
                this.holding.Add(path.Local);
            }
        }

        this.holdingAt[location] = (start, this.holding.Count - start);
    }

    // The lanes of A1 over the move paths: the entry, each block's statements and terminator, and in Replay the checks and A2's input.
    private struct Transfer(MirBody body, MirMoveData moves, MirCases cases, MirDataflow flow, ulong[] state, MirDrops drops) : IMirFlow, IMirUses
    {
        private SourceRef subject;
        private int scope; // The location's scope.
        private MirLocation at;
        private bool runtime; // Whether the runtime edges reach the block applied.
        private bool placing; // Whether the location places its operands, its facts applying: an Assign of a Use or an aggregate into a Move Path, or a Places Call.
        private bool placed; // Whether the next Place reported is the whole temp an operand of such a location moves.
        private int kept = -1; // The path the location defines that keeps its state: a Use places a temp there that may hold nothing; else -1.
        private MirOpaque site; // The Opaque site the location assigns (MirBody.SiteOf), whose enclosing uses are checked for construction.

        internal required MirReport Report { get; init; }

        internal ulong Views { get; init; }

        internal required bool[] Held { get; init; } // Whether each carry gives its destination its fact, read before an Assign's uses (pooled, MirMoveData.MaxCarried).

        internal bool Checks { get; set; }

        internal MirInit? Answers { get; set; } // In Ask's replay, what records each location's answer; else null.

        // Every path uninitialized; the arguments initialized, and a constructor's object storage, whose Fields are not (SPEC 6.3).
        public readonly void Entry()
        {
            var paths = moves.Paths;
            MirDataflow.Apply(state, Lanes, 0, paths.Length, set: 1 << Uninit, clear: Fresh);
            for (var local = 1; local < body.Locals.Length && body.Locals[local].Kind == MirLocalKind.Arg; local++)
            {
                var path = moves.Find(new(local), out _);
                MirDataflow.Apply(state, Lanes, path, paths[path].End, set: (1 << Ever) | (1 << Init), clear: 1 << Uninit);
            }

            if (moves.Constructing)
            {
                var path = moves.Find(new(0), out _);
                MirDataflow.Apply(state, Lanes, path, path + 1, set: 1 << Init, clear: 1 << Uninit);
            }
        }

        // StorageLive and StorageDead start a fresh binding lifetime; EndBorrow ends Loans only; a Deliver delivers where the runtime
        // edges reach it (SPEC 14.10.3); a Return delivers what the exit requests before it checked (SPEC 6.3.5), so it checks nothing.
        public void Block(int block)
        {
            ref readonly var data = ref body.Blocks[block];
            this.runtime = flow.Runtime(block);
            for (var i = 0; i < data.Count; i++)
            {
                ref readonly var statement = ref body.Statements[data.Start + i];
                (this.subject, this.scope, this.at) = (body.Subject(statement.Source), statement.Source.Scope, new(block, i));
                if (statement.Kind is MirStatementKind.StorageLive or MirStatementKind.StorageDead)
                {
                    var path = moves.Find(statement.Place, out _);
                    MirDataflow.Apply(state, Lanes, path, moves.Paths[path].End, set: 1 << Uninit, clear: Fresh);
                    this.Event(path, set: false);
                }
                else if (statement.Kind != MirStatementKind.EndBorrow && (this.runtime || statement.Kind != MirStatementKind.Deliver))
                {
                    var assign = statement.Kind == MirStatementKind.Assign;
                    this.placing = assign && statement.Rvalue.Kind is MirRvalueKind.Use or MirRvalueKind.Aggregate && this.Tracked(statement.Place);
                    this.site = body.SiteOf(statement);
                    var carries = this.placing ? moves.Carries(data.Start + i) : default;
                    this.Uses(carries, this.placing ? moves.NeverParts(data.Start + i) : default, carries.IsEmpty ? -1 : moves.Find(statement.Place, out _));
                }

                this.Answers?.Answer(data.Start + i, state);
            }

            this.site = default;
            if (data.Terminator.Kind != MirTerminatorKind.Return)
            {
                (this.subject, this.scope, this.at) = (body.Subject(data.Terminator.Source), data.Terminator.Source.Scope, new(block, data.Count));
                this.placing = data.Terminator.Places;
                var key = moves.Insertion(block);
                this.Uses(this.placing ? moves.Carries(key) : default, this.placing ? moves.NeverParts(key) : default, int.MinValue);
            }

            this.Answers?.Answer(moves.Insertion(block), state);
        }

        // SPEC 15.1.6, 16.3.2 (PLAN G220): an edge of a case test (MirMoveData.CaseTest) makes each listed Case path it excludes vacuous, its
        // subtree neither initialized nor uninitialized nor unplaced and itself taken out of its Place (Ever stays): a value edge every one
        // but its Case's, the otherwise edge each Case the test lists. The CheckTarget (-1) and a chain-local Place, which no head stores,
        // keep the scratch.
        public readonly bool Edge(int block, int edge, Span<ulong> into)
        {
            var listed = moves.CaseTest(block);
            if (edge < 0 || listed.IsEmpty || listed[0] >= moves.FlowCount)
            {
                return false;
            }

            var terminator = body.Blocks[block].Terminator;
            var values = body.Cases.Slice(terminator.Start, terminator.Count);
            var narrowed = false;
            foreach (var path in listed)
            {
                var ordinal = moves.Paths[path].Arg;
                if (edge < values.Length ? values[edge].Value == ordinal : !Lists(values, ordinal))
                {
                    continue;
                }

                if (!narrowed)
                {
                    state.AsSpan(0, into.Length).CopyTo(into);
                    narrowed = true;
                }

                MirDataflow.Apply(into, Lanes, path, moves.Paths[path].End, set: 0, clear: (1 << Uninit) | (1 << Moved) | (1 << Init) | (1 << Unplaced));
                MirDataflow.Apply(into, Lanes, path, path + 1, set: 1 << Partial, clear: 0);
            }

            return narrowed;
        }

        // The union join (R4-M34).
        public readonly bool Join(Span<ulong> target, ReadOnlySpan<ulong> incoming) => MirDataflow.Union(target, incoming);

        // A placing location's operand that moves a whole temp transfers it (SPEC 3.5.3, 12.4.3, 14.10.3): it is not checked there; an
        // Assign's carries give its state to the component, checked where that is used. MirUses reports an operand before its Place.
        public void Operand(in MirOperand operand)
            => this.placed = this.placing && operand.Kind != MirOperandKind.Const && operand.Place is { Projection: 0, IsStatic: false } &&
                body.Locals[operand.Place.Root].Kind == MirLocalKind.Temp;

        public readonly void Effect(MirEffect effects, int site)
        {
        }

        // A use of a Place under the view (Path). Through a Deref or an Index only the prefix's path is used, and a Move there has no Move
        // Path (SPEC 15.1.3, 15.1.5); a static Place, never Direct, has no state to check, and only a raw Place behind it may be moved out of
        // (PLAN G3454). A2 judges a Drop from the state before it, by its path (-1: none), and whether the runtime edges reach it; a runtime
        // Drop's Move Path lacks no part (the header's invariant). An Opaque site's undecided use is checked as a read of its own Place, not
        // at MirDescriptors.Judged's root: A1 asks only whether the part is usable (DECISIONS Z17); an enclosing one, whether it is
        // constructed (Z27).
        public void Place(MirPlace place, MirAccess access, MirRefKind kind)
        {
            var transfer = this.placed;
            this.placed = false;
            var path = this.Path(place, out var how);
            if ((access & MirAccess.DropUse) != 0 && this.Checks)
            {
                drops.Record(state, this.at.Block, how == MirMoveData.Direct ? path : -1, this.runtime);
                if (this.runtime && how == MirMoveData.Direct && MirDataflow.Any(state, Lanes, Unplaced, path, moves.Paths[path].End))
                {
                    this.Broken();
                }
            }

            if (how != MirMoveData.Direct)
            {
                if (path >= 0)
                {
                    this.Check(path, this.Selection(place));
                }

                if (this.Checks && how == MirMoveData.NoPath && (access & MirAccess.Moves) != 0)
                {
                    var (code, requirement) = this.Prepared(place) ? (DiagnosticCode.DefaultArgumentMove_Kd, OwnershipRequirement.DefaultArgumentMove)
                        : (DiagnosticCode.StaticMovePathRequired_Kd, OwnershipRequirement.StaticMovePathRequired);
                    this.Add(code, DiagnosticRequirement.Ownership(requirement), this.subject);
                }
            }
            else if ((access & MirAccess.Defines) != 0)
            {
                this.Define(path);
            }
            else if ((access & MirAccess.Moves) != 0)
            {
                if (!transfer)
                {
                    this.Check(path, this.subject);
                }

                this.Take(path, (1 << Uninit) | (1 << Moved));
            }
            else if ((access & MirAccess.DropUse) != 0)
            {
                this.Take(path, 1 << Uninit);
            }
            else if (MirDescriptors.IsUndecided(access) && body.OpaqueUses.Slice(this.site.Start + this.site.Kept, this.site.Enclosing).Contains(place))
            {
                // DECISIONS Z27 (SPEC 13.7.1, 15.1.2): an enclosing use, a Place its site designates strictly within, needs its construction
                // only, as a definition's prefix: its own bit (a temp's is no construction fact) and its ancestors'.
                if (this.Checks && this.Reported(path))
                {
                    this.Constructed(this.Checked(path) == path ? path : -1);
                }
            }
            else
            {
                this.Check(path, this.subject);
                if ((access & MirAccess.Borrows) != 0 && kind != MirRefKind.Shared)
                {
                    this.Lend(path);
                }
            }
        }

        // The location's uses under the view, with its carries and Never parts where it places (SPEC 14.10.3, R4-M175): a construction
        // places nothing into its Never parts, and a temp it takes gives each carry's destination what this path left of the carry's
        // source, its own bit (a Move Path's MaybeUninit, a complement's Unplaced), read before the uses take it: a destination below
        // the path the location defines (defined) gets its fact after the definition; the defined path itself, into which a Use places
        // a temp that holds nothing, keeps its state.
        private void Uses(ReadOnlySpan<int> carries, ReadOnlySpan<int> parts, int defined)
        {
            for (var k = 0; k < carries.Length; k += 2)
            {
                var source = carries[k];
                var held = source >= 0 ? MirDataflow.Any(state, Lanes, Uninit, source, source + 1) : MirDataflow.Any(state, Lanes, Unplaced, ~source, ~source + 1);
                var kept = held && carries[k + 1] == defined;
                (this.Held[k >> 1], this.kept) = (held && !kept, kept ? defined : this.kept);
                if (kept && (this.runtime || body.Locals[moves.Paths[source >= 0 ? source : ~source].Local].Role == MirLocalRole.Assigned) && this.Checks)
                {
                    this.Broken(); // The header's invariants: MaybeInit would be set where nothing was placed; an overwrite's value is placed.
                }
            }

            MirUses.ForEach(cases, this.at, ref this);
            (this.placing, this.kept) = (false, -1);
            foreach (var part in parts)
            {
                this.Lacks(part);
            }

            for (var k = 0; k < carries.Length; k += 2)
            {
                if (this.Held[k >> 1])
                {
                    this.Lacks(carries[k + 1]);
                }
            }
        }

        // The subject a use below its path reports under: through a runtime Index of storage, the innermost one's selection, which its
        // position local carries and its guard reports under (R4-M56); else the location's.
        private readonly SourceRef Selection(MirPlace place)
        {
            var projections = body.Projections;
            var subject = this.subject;
            for (var id = place.Projection; id > 0; id = projections[id].Prefix)
            {
                var receiver = place with { Projection = projections[id].Prefix };
                if (projections[id].Kind == MirProjectionKind.Index && !MirTypes.SelectsByValue(body.TypeOf(receiver)))
                {
                    subject = body.Subject(body.Locals[projections[id].Arg].Source);
                }
            }

            return subject;
        }

        // A Place's path under the view and how the Place is below it (MirMoveData.Find): a PairLayer is the Place itself in the owner
        // case and a Deref in a reference case (SPEC 13.5.5), so the outermost such reference ends the path.
        private readonly int Path(MirPlace place, out int how)
        {
            var used = this.Layer(place);
            var path = moves.Find(used, out how);
            how = used == place ? how : MirMoveData.NoPath;
            return path;
        }

        // Whether a placing Assign's destination is a Move Path, which takes the state of the temps it places (SPEC 15.1.3).
        private readonly bool Tracked(MirPlace destination) => this.Path(destination, out var how) >= 0 && how == MirMoveData.Direct;

        // The Place up to its outermost PairLayer step the view makes a reference, or the Place itself.
        private readonly MirPlace Layer(MirPlace place)
        {
            var projections = body.Projections;
            var layer = place;
            for (var id = place.Projection; id > 0; id = projections[id].Prefix)
            {
                if (projections[id].Kind == MirProjectionKind.PairLayer && cases.Layer(place with { Projection = id }) is not null)
                {
                    layer = place with { Projection = projections[id].Prefix };
                }
            }

            return layer;
        }

        // Whether a Place is a default template's prepared slot or its owned contents (SPEC 7.2.3, R4-M69): rooted at a PreparedInput p_i,
        // through its Deref and then no step into storage the slot does not own: a Deref, a PairLayer the view makes a reference (SPEC
        // 13.5.5) or an Index of a value, a Slice's or a raw pointer's (MirTypes.SelectsByValue).
        private readonly bool Prepared(MirPlace place)
        {
            if (place.IsStatic || body.Locals[place.Root].Role != MirLocalRole.PreparedInput)
            {
                return false;
            }

            var projections = body.Projections;
            for (var id = place.Projection; projections[id].Prefix > 0; id = projections[id].Prefix)
            {
                var borrowed = projections[id].Kind switch
                {
                    MirProjectionKind.Deref => true,
                    MirProjectionKind.PairLayer => cases.Layer(place with { Projection = id }) is not null,
                    MirProjectionKind.Index => MirTypes.SelectsByValue(body.TypeOf(place with { Projection = projections[id].Prefix })),
                    _ => false,
                };
                if (borrowed)
                {
                    return false;
                }
            }

            return true;
        }

        // A definition: every strict ancestor constructed (its own bit initialized), a path admitting one placement initialized once per
        // binding lifetime (SPEC 15.1.1, 11.7), then the subtree initialized; a kept path (Uses) joins that with the state it had, as
        // nothing is placed into it on some path (SPEC 14.10.3).
        private readonly void Define(int path)
        {
            var paths = moves.Paths;
            var checks = this.Checks && this.Reported(path);
            if (checks)
            {
                this.Constructed(paths[path].Parent);
            }

            if (checks && paths[path].Once && MirDataflow.Any(state, Lanes, Ever, path, paths[path].End))
            {
                this.Add(DiagnosticCode.ReassignedLet_Kd, DiagnosticRequirement.Ownership(OwnershipRequirement.ReassignedLet), this.subject);
            }

            var cleared = path == this.kept ? 0 : (1 << Uninit) | (1 << Moved) | (1 << Partial) | (1 << Unplaced);
            MirDataflow.Apply(state, Lanes, path, paths[path].End, set: (1 << Ever) | (1 << Init), clear: cleared);
            this.Event(path, set: true);
        }

        // A path and every ancestor constructed, their own bits initialized on every incoming path (SPEC 15.1.1, 15.1.2): a definition's
        // prefix, from its parent, and an enclosing use's, from its own path; else UninitializedPlace_Kd, or MovedPlace_Kd where it may have
        // been moved, at the location for the first one that is not; nothing from -1.
        private readonly void Constructed(int from)
        {
            var paths = moves.Paths;
            for (var above = from; above >= 0; above = paths[above].Parent)
            {
                if (MirDataflow.Any(state, Lanes, Uninit, above, above + 1))
                {
                    this.Uninitialized(MirDataflow.Any(state, Lanes, Moved, above, above + 1), this.subject);
                    break;
                }
            }
        }

        // A part its definition left unplaced (SPEC 14.10.3): a Never part, or a part a carried temp left so on this path. A Move Path holds
        // no value; a complement's path holds a value that lacks a part no Place names, which only A1 reads.
        private readonly void Lacks(int fact)
        {
            if (fact < 0)
            {
                MirDataflow.Apply(state, Lanes, ~fact, ~fact + 1, set: 1 << Unplaced, clear: 0);
                return;
            }

            MirDataflow.Apply(state, Lanes, fact, moves.Paths[fact].End, set: 1 << Uninit, clear: (1 << Init) | (1 << Partial) | (1 << Unplaced));
        }

        // A Move or a Drop takes the subtree out, uninitialized; a part taken out of its parent leaves the parent's own bit, so it is partial.
        private readonly void Take(int path, int set)
        {
            var paths = moves.Paths;
            MirDataflow.Apply(state, Lanes, path, paths[path].End, set, clear: (1 << Init) | (1 << Partial) | (1 << Unplaced));
            if (paths[path].Parent >= 0)
            {
                MirDataflow.Apply(state, Lanes, path, path + 1, set: 1 << Partial, clear: 0);
            }

            this.Event(path, set: false);
        }

        // SPEC 15.1.6, 16.3.2 (PLAN G4133): an exclusive borrow lets its holder put any value into the Place, another Case too, so what a case
        // test before it found absent (Edge) may be there from here on: the subtree holds what its definition may have put there. Its drop
        // flags say so already: no edge moves one, and a test reads a whole Place, of which no part was moved. A Place that lacks a part keeps
        // its state, as its borrow is a problem (Check).
        private readonly void Lend(int path)
        {
            var end = moves.Paths[path].End;
            if (!MirDataflow.Any(state, Lanes, Uninit, path, end))
            {
                MirDataflow.Apply(state, Lanes, path, end, set: 1 << Init, clear: 1 << Partial);
            }
        }

        // A state event the runtime edges reach, which sets or clears the drop flags of the path's subtree (A2).
        private readonly void Event(int path, bool set)
        {
            if (this.Checks && this.runtime)
            {
                drops.Event(this.at, path, set, this.Views);
            }
        }

        // A use needs the whole subtree initialized, the construction fact included, and lacking no part (SPEC 15.1.2): Moved where it may
        // have been moved.
        private readonly void Check(int path, SourceRef subject)
        {
            var start = this.Checked(path);
            var end = moves.Paths[path].End;
            var lacks = MirDataflow.Any(state, Lanes, Unplaced, this.Lacking(path), end);
            if (this.Checks && this.Reported(path) && (lacks || MirDataflow.Any(state, Lanes, Uninit, start, end)))
            {
                this.Uninitialized(MirDataflow.Any(state, Lanes, Moved, start, end), subject);
            }
        }

        // Whether the state rules report on a path: its root is a Place of the program or a temp (PLAN G442), not a drop flag.
        private readonly bool Reported(int path) => body.Locals[moves.Paths[path].Local].Kind is not MirLocalKind.DropFlag;

        // The first path a use of a path checks: a temp's own bit is no construction fact, as a temp that holds nothing holds the Never
        // value, which a consumption takes as it is (SPEC 3.8, 14.10.3); its parts are what a construction left unplaced (R4-M175).
        private readonly int Checked(int path)
            => moves.Paths[path].Parent < 0 && body.Locals[moves.Paths[path].Local].Kind == MirLocalKind.Temp ? path + 1 : path;

        // The first path whose Unplaced bit a use of a path reads: a construction's own one is its lacking entry, which only the location
        // that takes it reads (SPEC 15.1.2: the aggregate commits after all elements are placed; its later entries are its own steps).
        private readonly int Lacking(int path) => moves.Paths[path].Parent < 0 && moves.IsConstruction(moves.Paths[path].Local) ? path + 1 : path;

        // A use of a Place some incoming path leaves uninitialized: MovedPlace_Kd where it may have been moved, else UninitializedPlace_Kd.
        private readonly void Uninitialized(bool moved, SourceRef subject) => this.Add(
            moved ? DiagnosticCode.MovedPlace_Kd : DiagnosticCode.UninitializedPlace_Kd,
            DiagnosticRequirement.Ownership(moved ? OwnershipRequirement.PossiblyMovedUse : OwnershipRequirement.UninitializedUse),
            subject);

        // A broken contract at the location (the header's invariants; R6-check H3-2: its requirement first), the body's wherever it lies,
        // an inline default copy included: A2's table marks the body.
        private readonly void Broken()
        {
            var requirement = DiagnosticRequirement.Ownership(OwnershipRequirement.Internal);
            var problem = new MirProblem(DiagnosticCode.InternalInvariant_Kd, requirement, this.subject, body.Ordinal, this.Views);
            _ = this.Report.Add(problem);
            drops.Incomplete(problem.Code, new(this.subject, this.scope, StatementStart: false));
        }

        // A Language problem at the location, recorded through A2 (MirDrops.Problem), which marks the body, a copy's included (R4-M102), at
        // its subject in the location's scope and omits a copy's from MirReport (its template's check, R4-M69).
        private readonly void Add(DiagnosticCode code, DiagnosticRequirement requirement, SourceRef subject)
            => drops.Problem(new(code, requirement, subject, body.Ordinal, this.Views), new(subject, this.scope, StatementStart: false));
    }
}
