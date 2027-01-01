// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// A5's positions of a view (SPEC 15.6.4, 15.6 rule R; PLAN G3008): where a Loan can stand. A spot is a position of a local's case Type, spot 0
// the storage that the caller sees (E); a local that several webs share (MirBorrows.Webs) has its spots once per web.
// Input: the flows of each location that the view reaches (MirFlows.At) and the part maps (MirFlows.PartPositions), of a body that has a Loan
// or another input of a producer (Run); the positions of a Type and whether a Loan can stand at a hidden one (TyCtxt.Positions, Carries); the
// Loan of a location (Loans) and the whole stores (Refer); what the early walk noted of a local's parts (Loans, Ask).
// Output: Reaching, the slots of a position, the one reader of the lists; by location, which spots a value goes from and to (SpotFlow); leaders,
// the webs that lead to a group's own slot where two or more do.
// Slots: E is slot 0. A position that is not exclusive has a slot of its own: what is there leaves with the holder. An exclusive one leads to a
// storage that others can write, so it has none: it has a list, of each storage that a value which came there leads to (MirBorrows.Lists).
// Positions are told apart where someone can ask one alone (SPEC 15.6: "A part of a value carries by the part's own Type"): a write through one of
// them and a read past a reference (`let c = h@follow`), by the declarations (Divides); a Place that names a part and a call's graph, by the body; and a
// holder whose whole value goes into one that is told apart, so one more `let` changes no verdict (Ask). Any other holder has ONE spot and slot for
// all its positions (SpotOf), which only whole values ask: N copies of one that carries K Loans cost N + K.
// Invariants: no slot comes from a name: an Origin is never read here (the owner's O-1120 (B)). A warm view allocates nothing.
// Must not: hold, add or end a Loan, read a premise, a Constraint or a callee's declaration, or judge an Origin.
internal sealed partial class MirBorrows
{
    private const int IssuedHere = -1; // SpotFlow.From: the Loan that the location issues.
    private const int Undivided = -1; // Show: the value goes from one spot to one.

    private readonly MirFlows flows = new(types, cases);
    private readonly MirReach viewed = new(); // In a body with a case branch, the blocks that the view reaches.
    private readonly List<int> given = []; // Pass: the spots that a position of the value stands for where it is read.
    private readonly List<int> taking = []; // Pass: those that it stands for where it goes.
    private readonly List<PositionPair> pairs = []; // Pass: a flow's, by the position that takes (PairUp).
    private readonly List<PositionPair> landing = []; // Pass: a formed value's and its target's, by the value's position (Land).
    private readonly List<MirPlace> layers = []; // The references that a borrow of a Place goes through (Layers).
    private readonly List<int> divided = []; // The locals of apart, as they came (TellApart).
    private readonly List<(int Giver, int Next)> givers = []; // The locals whose whole values go into a local, a list for each taker (Ask).
    private int[] landed = []; // By position of the formed value: its first pair in landing.
    private Standing[] shown = []; // By position of a value's Type (Show).
    private int shownCount;
    private int[] ordinals = []; // i at i: the map of a whole local.
    private int[] mapFirst = []; // By projection: its last entry in maps, -1 for none.
    private RootMap[] maps = []; // Each Place's map, by its projection and its root's Type.
    private int mapCount;
    private int[] mapStarts = []; // The maps' positions, each where its run in mapItems begins, a map's end after its last one.
    private int mapStartCount;
    private int[] mapItems = [];
    private int mapItemCount;
    private bool[] holding = []; // By local: whether a Loan can stand at one of its positions.
    private bool[] apart = []; // By local: whether each position has a spot of its own (Divides, Ask).
    private int[] giverFirst = []; // By local: its last entry in givers, -1 for none.
    private int[] spotFirst = []; // By web: its first spot; web L is local L's first.
    private int[] webLocal = []; // By web.
    private int webCount;
    private Spot[] spots = [];
    private int spotCount;
    private SpotFlow[] spotFlows = [];
    private int spotFlowCount;
    private SlotRun[] spotFlowsAt = []; // By location: its run in spotFlows.
    private SlotRun[] runs = []; // By spot: its slots, a run in slotLists.
    private int[] slotLists = [];

    /// <summary>What a spot is, and what its group has.</summary>
    [Flags]
    private enum SpotKind : byte
    {
        /// <summary>No Loan stands there: a hidden position proven Owned, or a pair layer's in its owner case.</summary>
        None = 0,

        /// <summary>A position with a slot of its own.</summary>
        Slot = 1,

        /// <summary>An exclusive position: a member of a group.</summary>
        Group = 2,

        /// <summary>A slot that an exclusive position leads to, or a group that a holder which crosses heads has: it crosses heads.</summary>
        Flow = 4,

        /// <summary>The group has a slot of its own (its root's).</summary>
        Own = 8,

        /// <summary>The group has E (its root's), and so no slot of its own.</summary>
        Escapes = 16,
    }

    /// <summary>What a value's own Type shows of an exclusive position, at any of the places where it stands (Show): the bits of all are joined.</summary>
    [Flags]
    private enum Standing : byte
    {
        /// <summary>One exclusive layer alone: no write through the value changes which storage the position leads to where the value was read.</summary>
        None = 0,

        /// <summary>Two or more exclusive layers stand above it, or how many is not shown.</summary>
        Deeper = 1,

        /// <summary>It is inside a declared, abstract, Closure, Array or Dictionary part that the value has by value: the value alone shows no
        /// storage for it.</summary>
        Within = 2,
    }

    /// <summary>What a value does at a location, by position (SpotFlow).</summary>
    private enum SpotFlowKind : byte
    {
        /// <summary>The Loans at a position go to another one.</summary>
        Value,

        /// <summary>An exclusive position of a value, below one exclusive layer that the value shows: where it goes also leads to what it leads to
        /// where it is read.</summary>
        Bring,

        /// <summary>One below two or more, or as many as the value does not show: a write through the value can put a pointer there that its giver has
        /// too, so the two lead to the same.</summary>
        Group,

        /// <summary>No spot gives it: what it leads to is the group's own storage.</summary>
        Own,
    }

    /// <summary>Gets the slots of a position of a root in its current web: the one reader of the lists.</summary>
    /// <param name="root">A local, or a static, which has E at each position.</param>
    /// <param name="position">The position in the root's case Type.</param>
    /// <returns>The slots, none where no Loan stands.</returns>
    internal ReadOnlySpan<int> Reaching(int root, int position) => this.SlotsOf(root < 0 ? Escaped : this.SpotOf(this.current[root], position));

    /// <summary>Gets whether a slot is a group's own and two or more webs lead to it.</summary>
    /// <param name="slot">The slot.</param>
    /// <returns>Whether another holder can have it.</returns>
    internal bool HasOthers(int slot) => this.leaders[slot] >= 0;

    // Whether a holder's one slot could not tell a position apart: a write through it or a Loan of what it leads to reaches it alone (an exclusive
    // one, as in a local that the view lends exclusively), and a read past a reference takes what lies behind its shared layer alone (a position that
    // only a callable's signature names does not say what it lies behind). By the declarations alone: a holder has its spots whether or not the body
    // may write there (IsExclusive), or what one part of it carries would leave by another's relation (SPEC 15.6.4).
    private static bool Divides(in OriginPlace at) => at.Exclusive || (at.Layers & (PositionLayers.BelowShared | PositionLayers.Signature)) != 0;

    private ReadOnlySpan<int> SlotsOf(int spot) => this.slotLists.AsSpan(this.runs[spot].Start, this.runs[spot].Count);

    // The spot of a position of a web: each its own where the holder can be written through (apart), else one for all.
    private int SpotOf(int web, int position) => this.spotFirst[web] + (this.apart[this.webLocal[web]] ? position : 0);

    // The view's spots, what each location does with them, the webs, then the lists.
    private void Reach()
    {
        this.Spots();
        MirDataflow.Grow(ref this.webStarts, this.body.Blocks.Length + 1);
        for (var block = 0; block < this.body.Blocks.Length; block++)
        {
            this.webStarts[block] = this.webEventCount;
            for (var i = 0; i <= this.body.Blocks[block].Count; i++)
            {
                this.Pass(block, i, this.Location(block, i));
            }
        }

        this.webStarts[this.body.Blocks.Length] = this.webEventCount;
        this.Webs();
        this.MakeLists();
    }

    // The spots of the view's locals, each alone.
    private void Spots()
    {
        var locals = this.body.Locals;
        MirDataflow.Grow(ref this.spotFirst, locals.Length);
        MirDataflow.Grow(ref this.webLocal, locals.Length);
        MirDataflow.Grow(ref this.grouped, locals.Length);
        MirDataflow.Grow(ref this.holding, locals.Length);
        MirDataflow.Grow(ref this.current, locals.Length);
        MirDataflow.Grow(ref this.spotFlowsAt, this.body.Statements.Length + this.body.Blocks.Length);
        MirDataflow.Grow(ref this.mapFirst, this.body.Projections.Length);
        MirDataflow.Grow(ref this.deliveries, this.body.Statements.Length + this.body.Blocks.Length);
        Array.Clear(this.spotFlowsAt, 0, this.body.Statements.Length + this.body.Blocks.Length);
        Array.Clear(this.deliveries, 0, this.body.Statements.Length + this.body.Blocks.Length);
        this.placeSpots.Clear();
        this.placeEnds.Clear();
        Array.Fill(this.mapFirst, -1, 0, this.body.Projections.Length);
        (this.mapCount, this.mapStartCount, this.mapItemCount, this.spotFlowCount, this.webEventCount, this.spotCount) = (0, 0, 0, 0, 0, 0);
        foreach (ref readonly var loan in this.loans.AsSpan(0, this.loanCount))
        {
            if (loan is { Named: >= 0, Mode: not MirRefKind.Shared })
            {
                this.TellApart(loan.Named);
            }
        }

        for (var i = 0; i < locals.Length; i++)
        {
            (this.holding[i], this.grouped[i]) = (false, false);
            var (path, end) = this.PathsOf(i); // Each part with a path can be asked alone.
            var divides = this.MarkerOf(i) == Marker.Guard || end > path + 1; // A guard's own Origin is its first position's alone (E7).
            foreach (ref readonly var at in types.Positions(cases.KnownType(locals[i].Type)))
            {
                var stands = this.Stands(at);
                this.holding[i] |= stands;
                this.grouped[i] |= stands && this.IsExclusive(at);
                divides |= stands && Divides(at);
            }

            if (divides)
            {
                this.TellApart(i);
            }
        }

        for (var next = 0; next < this.divided.Count; next++)
        {
            for (var entry = this.giverFirst[this.divided[next]]; entry >= 0; entry = this.givers[entry].Next)
            {
                this.TellApart(this.givers[entry].Giver);
            }
        }

        this.Work += this.givers.Count;
        for (var own = Escaped; own <= this.carried; own++)
        {
            this.AddSpot(-1, SpotKind.Slot | SpotKind.Flow); // E, then what each marked input had behind its exclusive positions (MirBorrows.Inputs).
        }

        this.webCount = locals.Length;
        for (var i = 0; i < locals.Length; i++)
        {
            (this.spotFirst[i], this.webLocal[i], this.current[i]) = (this.spotCount, i, i);
            var positions = types.Positions(cases.KnownType(locals[i].Type));
            var flowing = positions.Length > 0 && moves.Find(new(i), out _) < moves.FlowCount ? SpotKind.Flow : SpotKind.None;
            if (this.apart[i])
            {
                foreach (ref readonly var at in positions)
                {
                    var kind = this.IsExclusive(at) ? SpotKind.Group : SpotKind.Slot;
                    this.AddSpot(i, this.Stands(at) ? flowing | kind : SpotKind.None);
                }
            }
            else if (positions.Length > 0)
            {
                this.AddSpot(i, this.holding[i] ? flowing | SpotKind.Slot : SpotKind.None); // One for all (SpotOf).
            }

            var known = this.ordinals.Length;
            MirDataflow.Grow(ref this.ordinals, positions.Length);
            for (; known < this.ordinals.Length; known++)
            {
                this.ordinals[known] = known; // All that Grow made: it may be more than was asked.
            }
        }

        this.viewed.Clear(this.body.Blocks.Length);
        if (this.body.CaseSwitches > 0)
        {
            this.viewed.Walk(this.body, 0, checks: true, cases);
        }
    }

    // What a location of the early walk (Loans) does with a Place: names a part of its holder, or gives its whole value to a taker, a local or (-1) a
    // call or a `static`, which ask each position. A use that is not noted leaves the holder one spot, so all its Loans.
    private void Ask(MirPlace place, int taker)
    {
        if (place.IsStatic || place == new MirPlace(taker) || types.Positions(cases.KnownType(this.body.Locals[place.Root].Type)).Length < 2)
        {
            return;
        }

        if (place.Projection != 0 || taker < 0)
        {
            this.TellApart(place.Root);
        }
        else
        {
            this.givers.Add((place.Root, this.giverFirst[taker]));
            this.giverFirst[taker] = this.givers.Count - 1;
        }
    }

    private void Ask(ReadOnlySpan<MirOperand> values, int taker)
    {
        foreach (ref readonly var value in values)
        {
            if (value.Kind != MirOperandKind.Const)
            {
                this.Ask(value.Place, taker);
            }
        }
    }

    private void TellApart(int local)
    {
        if (!this.apart[local])
        {
            this.apart[local] = true;
            this.divided.Add(local);
        }
    }

    // Whether a value at a position may be written through in this body, by its premises.
    private bool IsExclusive(in OriginPlace at) => types.Copies(this.body.Key.Decl).Exclusive(at);

    // Whether a Loan can stand at a position in the view.
    private bool Stands(in OriginPlace at) => cases.Has(at) && (at.Part is not { } part || types.Carries(part, this.body.Key.Decl));

    private void AddSpot(int web, SpotKind kind)
    {
        MirDataflow.Grow(ref this.spots, this.spotCount + 1);
        this.spots[this.spotCount] = new() { Web = web, Kind = kind, Parent = this.spotCount, First = -1, Last = -1, Slot = -1, Class = -1, Brought = -1 };
        this.spotCount++;
    }

    // What a location's flows do with each position (the spots' groups and values), its whole Moves and its whole store among the webs' events.
    private void Pass(int block, int index, int location)
    {
        if (this.body.CaseSwitches > 0 && !this.viewed[block])
        {
            return; // MirFlows.At reads a location that the view reaches.
        }

        ref readonly var data = ref this.body.Blocks[block];
        var first = this.spotFlowCount;
        var at = this.flows.At(block, index);
        foreach (ref readonly var flow in at)
        {
            if (flow is { Kind: MirFlowKind.Value or MirFlowKind.Fit, Operand: >= 0 } && this.body.Operands[flow.Operand] is { Kind: MirOperandKind.Move, Place: { Root: >= 0, Projection: 0 } moved })
            {
                this.AddWebEvent(moved.Root, location, stores: false);
            }
        }

        if (index == data.Count)
        {
            var site = this.OpenAt(location); // What a graph asks of the program's relations is the location's.
            if (at.Length > 0 && data.Terminator is { Kind: MirTerminatorKind.Call } call)
            {
                if (at[^1] is { Kind: MirFlowKind.Value, From: not null, To: not null } result && at[^2].Kind == MirFlowKind.Call)
                {
                    this.Results(result);
                }

                this.WholeStore(call.Place, location);
                this.Called(call, location);
            }
            else if (at.Length > 0 && data.Terminator is { Kind: MirTerminatorKind.Drop, Place: { Root: >= 0 } dropped } drop)
            {
                this.Dropped(dropped, this.body.Subject(drop.Source), block, location);
            }

            types.CloseSite(site);
        }
        else if (this.body.Statements[data.Start + index] is { Kind: MirStatementKind.Assign } statement)
        {
            // A callable taken as a Function Type (Fit) joins no position.
            if (at.Length > 0 && at[^1] is { Kind: MirFlowKind.Value, From: not null, To: not null } last)
            {
                var rvalue = statement.Rvalue.Kind == MirRvalueKind.Adapt ? cases.Adapt(statement.Rvalue, out _) : statement.Rvalue;
                if (rvalue.Kind == MirRvalueKind.Aggregate)
                {
                    this.Aggregated(rvalue, at, location);
                }
                else if (at[0].Kind == MirFlowKind.Borrow)
                {
                    this.Borrowed(at[0], last, location);
                }
                else if (this.body.Operands[last.Operand].Kind != MirOperandKind.Const)
                {
                    this.Moved(last);
                }
            }

            this.WholeStore(statement.Place, location);
        }
        else if (this.body.Statements[data.Start + index] is { Kind: MirStatementKind.StorageDead, Place: { Root: >= 0 } dead })
        {
            this.AddWebEvent(dead.Root, location, stores: false);
        }

        this.spotFlowsAt[location] = new(first, this.spotFlowCount - first);
        this.Work += this.spotFlowCount - first;
    }

    // A value read at a Place goes to another, by the positions that stand at one place of both (MirFlows.Pairs).
    private void Moved(in MirFlow flow)
    {
        var positions = types.Positions(flow.To!);
        var source = this.Map(flow.Source);
        var target = this.Map(flow.Target);
        var shown = this.Show(flow.Source, flow.Target, flow.To!);
        var first = this.spotFlowCount;
        this.PairUp(flow);
        for (var at = 0; at < this.pairs.Count && this.IsApart(shown, first);)
        {
            var i = this.pairs[at].Taken;
            for (; at < this.pairs.Count && this.pairs[at].Taken == i; at++)
            {
                this.Give(flow.Source, source, this.pairs[at].Given);
            }

            this.Take(flow.Target, target, i);
            this.Pair(this.Joining(positions[i], shown, i), flow.Target.Projection != 0);
        }
    }

    // A Borrow of a Place K goes, by the reference, to another: its own Loan, and what K is reached through, at the reference's own position; K's
    // positions behind it.
    private void Borrowed(in MirFlow borrow, in MirFlow last, int location)
    {
        var reference = borrow.To!;
        var target = last.Target;
        var reborrow = borrow.Operand >= 0;
        var positions = types.Positions(reference);
        var source = this.Map(borrow.Source);
        var into = this.Map(target);
        var part = target.Projection != 0;
        var shown = this.Show(borrow.Source, target, reference);
        this.Land(last);
        if (Binding.HasOwnPosition(reference))
        {
            this.Layers(borrow.Source, reborrow);
            foreach (var layer in this.layers)
            {
                this.Give(layer, this.Map(layer), 0);
            }

            this.TakeLanded(target, into, 0);
            if (this.loanAt[location] >= 0)
            {
                foreach (var spot in this.taking)
                {
                    this.Flow(IssuedHere, spot, SpotFlowKind.Value, part);
                }
            }

            this.Pair(SpotFlowKind.Value, part);
        }

        var first = this.spotFlowCount;
        this.PairUp(borrow);
        for (var at = 0; at < this.pairs.Count && this.IsApart(shown, first);)
        {
            var i = this.pairs[at].Taken;
            for (; at < this.pairs.Count && this.pairs[at].Taken == i; at++)
            {
                this.Give(borrow.Source, source, reborrow ? i : this.pairs[at].Given); // A reborrow's Source is the pair itself.
            }

            this.TakeLanded(target, into, i);
            this.Pair(this.Joining(positions[i], shown, i), part);
        }
    }

    // The references that a borrow of a Place K goes through: from K outward, each layer that K dereferences, up to the first shared one: what is
    // behind a raw one has no Loan of a layer above.
    private void Layers(MirPlace place, bool reborrow)
    {
        this.layers.Clear();
        var shared = false;
        for (var i = this.placeSteps.Walk(place, reborrow, ref this.walk) - 1; i >= 0 && !shared && this.walk[i].Class != MirStepClass.Raw; i--)
        {
            shared = this.walk[i].Class == MirStepClass.Shared;
            if (shared || this.walk[i].Class == MirStepClass.Uniq)
            {
                this.layers.Add(place with { Projection = this.walk[i].Prefix });
            }
        }
    }

    // An aggregate's operands go to its components' positions, and with it to its target. Two values at one exclusive position have one Origin
    // there, which neither gives (an Array literal's element, two slots of one name): the group keeps its Origins.
    private void Aggregated(in MirRvalue rvalue, ReadOnlySpan<MirFlow> at, int location)
    {
        var whole = at[^1].From!;
        var target = at[^1].Target;
        var shape = MirFlows.Shape(types, rvalue);
        var into = this.Map(target);
        var payload = shape.Parts is { } parts && shape.Base is null && !ReferenceEquals(parts, rvalue.Type)
            ? cases.KnownType(MirTypes.Premised(types, this.body, parts)) : null;
        var held = payload is null ? default : this.flows.PartPositions(whole, MirProjectionKind.Downcast, rvalue.Arg, payload);
        this.Land(at[^1]);
        for (var k = 0; k < rvalue.Count; k++)
        {
            ref readonly var operand = ref at[k];
            if (this.body.Operands[operand.Operand].Kind == MirOperandKind.Const || operand is not { From: not null, To: { } component })
            {
                continue;
            }

            var positions = types.Positions(component);
            var map = this.flows.ComponentPositions(payload ?? whole, shape, k, component);
            var source = this.Map(operand.Source);
            var shown = this.Show(operand.Source, target, component);
            var first = this.spotFlowCount;
            this.PairUp(operand);
            for (var next = 0; next < this.pairs.Count && this.IsApart(shown, first);)
            {
                var i = this.pairs[next].Taken;
                for (; next < this.pairs.Count && this.pairs[next].Taken == i; next++)
                {
                    this.Give(operand.Source, source, this.pairs[next].Given);
                }

                foreach (var p in map.Of(i))
                {
                    if (payload is null)
                    {
                        this.TakeLanded(target, into, p);
                        continue;
                    }

                    foreach (var h in held.Of(p))
                    {
                        this.TakeLanded(target, into, h);
                    }
                }

                var second = false;
                foreach (var spot in this.taking)
                {
                    second |= this.spots[spot].Brought == location;
                }

                foreach (var spot in this.taking)
                {
                    this.spots[spot].Brought = location;
                }

                this.Pair(this.Joining(positions[i], shown, i), target.Projection != 0 || second);
            }
        }
    }

    // A call's result: no spot gives what its exclusive positions lead to. What stands at the others the delivery brings (MirBorrows.Deliveries).
    private void Results(in MirFlow result)
    {
        var positions = types.Positions(result.To);
        var into = this.Map(result.Target);
        for (var i = 0; i < positions.Length; i++)
        {
            if (this.IsExclusive(positions[i]))
            {
                this.Take(result.Target, into, i);
                this.Pair(SpotFlowKind.Group, part: true);
            }
        }
    }

    // Whether a value's next position has a flow of its own: always where a holder tells its positions apart (Show); else the value has one flow in
    // all, of the first position that gives, for one behind a raw layer or at a `static` gives none.
    private bool IsApart(int shown, int first) => shown != Undivided || this.spotFlowCount == first;

    // How a position of a value is joined with the one that it goes to: by its own Type, whatever the target's is. `shown`: Show's for the Type.
    private SpotFlowKind Joining(in OriginPlace at, int shown, int position)
    {
        if (shown == Undivided || !this.IsExclusive(at))
        {
            return SpotFlowKind.Value;
        }

        // One inside a part that shows no storage has a slot of its holder's own: one for all that the value moves through, not one more for each.
        return this.shown[shown + position] == Standing.None ? SpotFlowKind.Bring : SpotFlowKind.Group;
    }

    // What the Type of a value that goes from a Place to another shows of its positions, for each in turn from the result on: one walk of its parts
    // by value and of what a shared layer lends, each component by its map. Undivided where neither root tells its positions apart, so no one asks.
    // Read before the next Show. A part without an exclusive position shows nothing that is asked.
    private int Show(MirPlace from, MirPlace to, BoundType type)
        => (!from.IsStatic && this.apart[from.Root]) || (!to.IsStatic && this.apart[to.Root]) ? this.Show(type) : Undivided;

    private int Show(BoundType type)
    {
        this.shownCount = 0;
        return this.Show(type, asked: false);
    }

    // `asked`: a layer above makes each position exclusive, though the part alone has none (`obj/Cup<ref/i32>`).
    private int Show(BoundType type, bool asked)
    {
        var positions = types.Positions(type);
        var first = this.shownCount;
        this.shownCount += positions.Length;
        MirDataflow.Grow(ref this.shown, this.shownCount);
        this.shown.AsSpan(first, positions.Length).Clear();
        var lends = Binding.HasOwnPosition(type);
        if (positions.Length == 0 || type.IsPairLayer)
        {
            this.shown.AsSpan(first, positions.Length).Fill(Standing.Deeper); // How many layers a pair layer is, its case says.
            return first;
        }

        if (!lends && !this.IsBuilt(type))
        {
            this.shown.AsSpan(first, positions.Length).Fill(Standing.Deeper | Standing.Within);
            return first;
        }

        var exclusive = lends && (positions[0].Layers & PositionLayers.Exclusive) != 0;
        for (var k = 0; k < type.Components.Count; k++)
        {
            var map = types.ComponentPositions(type, k);
            var inner = types.Positions(type.Components[k]);
            var deep = asked; // Whether what the component shows is asked for.
            for (var i = 0; i < map.Count; i++)
            {
                deep |= inner[i].Exclusive || (!lends && map.Of(i) is [>= 0 and var at, ..] && positions[at].Exclusive);
            }

            var below = deep && !exclusive ? this.Show(type.Components[k], asked: !lends) : -1;
            for (var i = 0; i < map.Count; i++)
            {
                var shown = below < 0 ? Standing.Deeper : this.shown[below + i];
                shown &= inner[i].Exclusive ? ~Standing.None : ~Standing.Deeper;
                shown &= lends ? ~Standing.Within : ~Standing.None;
                foreach (var at in map.Of(i))
                {
                    this.shown[first + at] |= shown;
                }
            }

            this.shownCount = first + positions.Length;
        }

        return first;
    }

    // Whether a Type without a layer of its own is built of its components, each a part that one sees; what a declared, an abstract, a Closure, an
    // Array and a Dictionary part holds is behind its declaration.
    private bool IsBuilt(BoundType type)
    {
        switch (type.Kind)
        {
            case BoundTypeKind.Semantics or BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Range:
                return true;
            case BoundTypeKind.Nominal or BoundTypeKind.Constructed or BoundTypeKind.Closure:
            case BoundTypeKind.Array or BoundTypeKind.Dictionary:
            case var _ when type.IsAbstract:
                return false;
            default:
                throw new InvalidOperationException($"`{type}` ({type.Kind}) has positions and no row here (InternalInvariant).");
        }
    }

    // One position of a value, from the spots given to those taking it, which then begin anew. `part`: it goes into a part or past a Deref, or is
    // the second value at one position, so the taker keeps its Origins; so it does where no spot gives an exclusive one (behind a raw layer).
    private void Pair(SpotFlowKind kind, bool part)
    {
        foreach (var to in this.taking)
        {
            foreach (var from in this.given)
            {
                this.Flow(from, to, kind, part);
            }

            if (kind != SpotFlowKind.Value && this.given.Count == 0)
            {
                this.Flow(to, to, SpotFlowKind.Own, part: true);
            }
        }

        this.given.Clear();
        this.taking.Clear();
    }

    // A flow whose two ends are not one form would lose a Loan without a word; a Never value arrives nowhere.
    private void Agree(in MirFlow flow, bool agree)
    {
        if (!agree && !ReferenceEquals(flow.From, BoundType.Never))
        {
            throw new InvalidOperationException($"A flow of {this.body.Key} from `{flow.From}` to `{flow.To}` is no flow of one form (InternalInvariant).");
        }
    }

    // The pairs of a flow (MirFlows.Pairs) in the order of the positions that take: those that one position is given stand together.
    private void PairUp(in MirFlow flow)
    {
        this.Agree(flow, this.flows.Pairs(flow, this.pairs));
        this.pairs.Sort(static (x, y) => x.Taken.CompareTo(y.Taken));
    }

    // Where each position of a formed value stands in the Place that it goes to, for TakeLanded: the two Types can have other positions.
    private void Land(in MirFlow last)
    {
        this.Agree(last, this.flows.Pairs(last, this.landing));
        this.landing.Sort(static (x, y) => x.Given.CompareTo(y.Given));
        var count = types.Positions(last.From!).Length;
        MirDataflow.Grow(ref this.landed, count + 1);
        for (int p = 0, at = 0; p <= count; p++)
        {
            while (at < this.landing.Count && this.landing[at].Given < p)
            {
                at++;
            }

            this.landed[p] = at;
        }
    }

    // Nothing for a written `static` (position below 0).
    private void TakeLanded(MirPlace target, int into, int position)
    {
        for (var at = position < 0 ? 0 : this.landed[position]; position >= 0 && at < this.landed[position + 1]; at++)
        {
            this.Take(target, into, this.landing[at].Taken);
        }
    }

    private void Give(MirPlace place, int map, int position) => this.At(this.given, place, map, position);

    private void Take(MirPlace place, int map, int position) => this.At(this.taking, place, map, position);

    // The spots a position of a Place stands for: E for a static's; none behind a raw layer or where the declaration writes `static`.
    private void At(List<int> into, MirPlace place, int map, int position)
    {
        if (place.IsStatic)
        {
            into.Add(Escaped);
        }
        else if (position >= 0)
        {
            foreach (var root in this.Roots(map, position))
            {
                var spot = this.SpotOf(place.Root, root);
                if (this.spots[spot].Kind != SpotKind.None && (into.Count == 0 || into[^1] != spot))
                {
                    into.Add(spot);
                }
            }
        }
    }

    private void Flow(int from, int to, SpotFlowKind kind, bool part)
    {
        MirDataflow.Grow(ref this.spotFlows, this.spotFlowCount + 1);
        this.spotFlows[this.spotFlowCount++] = new(from, to, kind, part);
    }

    // The positions of a Place's root that a position of the Place stands for, by its map.
    private ReadOnlySpan<int> Roots(int map, int position)
        => map < 0 ? this.ordinals.AsSpan(position, 1) : this.mapItems.AsSpan(this.mapStarts[map + position], this.mapStarts[map + position + 1] - this.mapStarts[map + position]);

    // A Place's map, step by step from its root (MirFlows.PartPositions), once per projection and root Type; -1 for a whole local's, each
    // position its own, and for a static's, which no reader asks.
    private int Map(MirPlace place)
    {
        if (place.Projection == 0 || place.IsStatic)
        {
            return -1;
        }

        var root = cases.TypeOf(place with { Projection = 0 });
        for (var known = this.mapFirst[place.Projection]; known >= 0; known = this.maps[known].Next)
        {
            if (ReferenceEquals(this.maps[known].Root, root))
            {
                return this.maps[known].Start;
            }
        }

        var step = this.body.Projections[place.Projection];
        var prefix = place with { Projection = step.Prefix };
        var start = this.Compose(this.Map(prefix), this.flows.PartPositions(cases.TypeOf(prefix), step.Kind, step.Arg, cases.TypeOf(place)));
        MirDataflow.Grow(ref this.maps, this.mapCount + 1);
        this.maps[this.mapCount] = new(root, start, this.mapFirst[place.Projection]);
        this.mapFirst[place.Projection] = this.mapCount++;
        return start;
    }

    // The map of a part to a root, by the part's map to what it is a part of and that one's to the root.
    private int Compose(int outer, PositionMap part)
    {
        MirDataflow.Grow(ref this.mapStarts, this.mapStartCount + part.Count + 1);
        var start = this.mapStartCount;
        for (var i = 0; i < part.Count; i++)
        {
            this.mapStarts[this.mapStartCount++] = this.mapItemCount;
            foreach (var at in part.Of(i))
            {
                var roots = at < 0 ? 0 : this.Roots(outer, at).Length;
                MirDataflow.Grow(ref this.mapItems, this.mapItemCount + roots);
                for (var r = 0; r < roots; r++)
                {
                    this.mapItems[this.mapItemCount++] = this.Roots(outer, at)[r];
                }
            }
        }

        this.mapStarts[this.mapStartCount++] = this.mapItemCount;
        return start;
    }

    /// <summary>A Place's map: its root's Type, its first position in mapStarts, and the entry before it of the same projection.</summary>
    private readonly record struct RootMap(BoundType Root, int Start, int Next);

    /// <summary>What goes from a spot to another at a location (<see cref="SpotFlowKind"/>); From is IssuedHere for the location's Loan; Part where
    /// the taker keeps its Origins (Pair).</summary>
    private readonly record struct SpotFlow(int From, int To, SpotFlowKind Kind, bool Part);

    private readonly record struct SlotRun(int Start, int Count);

    /// <summary>A position of a holder.</summary>
    private struct Spot
    {
        /// <summary>Gets or sets the web of its local, -1 for E.</summary>
        internal int Web { get; set; }

        /// <summary>Gets or sets what it is and, at a group's root, what the group has.</summary>
        internal SpotKind Kind { get; set; }

        /// <summary>Gets or sets the spot toward its group's root, itself at a root and outside groups.</summary>
        internal int Parent { get; set; }

        /// <summary>Gets or sets, at a group's root, the first entry of its list in listEntries, -1 for none.</summary>
        internal int First { get; set; }

        /// <summary>Gets or sets, at a group's root, the last entry of its list, -1 for none.</summary>
        internal int Last { get; set; }

        /// <summary>Gets or sets its slot, at a group's root the group's own; -1 for none.</summary>
        internal int Slot { get; set; }

        /// <summary>Gets or sets, at a group's root, the group toward its class's root, itself at that one; -1 for no class (Relations).</summary>
        internal int Class { get; set; }

        /// <summary>Gets or sets, at a group's root, its place in Condense's walk: 0 for none yet, Closed once its list's givers are known.</summary>
        internal int Visit { get; set; }

        /// <summary>Gets or sets, at a group's root, the first place in Condense's walk that it leads to.</summary>
        internal int Low { get; set; }

        /// <summary>Gets or sets, at a group's root, the entry of its list that Condense reads next, -1 for none.</summary>
        internal int Next { get; set; }

        /// <summary>Gets or sets the location whose aggregate brought it a value last, -1 for none.</summary>
        internal int Brought { get; set; }
    }
}
