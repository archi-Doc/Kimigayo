// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// A5's destructions (SPEC 15.6.4, 16.3.1–16.3.3, 16.4; DECISIONS BU-47, R4-M150): a Drop the view keeps retains as a call of each
// `drop` its destruction runs, whose `self` is a `uniq/Self` receiver referring to the destroyed part: the value a Reborrow of the
// destroyed Place carries, the drop's input written through, of which its store keeps only what reads through it carry (SPEC 15.6.4's
// rule A: never the own value of the input written through; BU-47: input 0 has no Value row). Where the Place lies in its root's storage
// (no borrow or raw Deref, Through), that value is the destroyed root's receiver entry (ReceiverEntry), formed in the pre-pass for each
// Drop whose destruction may run a drop (Dropping: Observe), so every reader of a direct Loan reads it as a reference to that root; it is
// never a conflict candidate and cannot be stored. Past a Deref it is the Reborrow's parents (MirBorrows.Values' Issued: the Loans
// of the references dereferenced to reach the part), so a read through it reads the referent's holders, never the reference's own
// Loans, as the drop's call over that Reborrow (`r.flush()`) does (DECISIONS D-918's entry). The drops are the destruction walk's
// (MirTypes.Destruction): a struct's declared drop, then its parts (16.3.2, MirTypes.Parts); a Sealed handle's payload, walked on (an rc
// or arc release may be final; MirTypes.SealedPayload, A4's one test); an erased destruction where the walk cannot see the drop (an
// abstract part not proven Copy, a Function value, a handle whose payload is not proven Sealed, Copy or not;
// TyCtxt.RetainsErasedDestruction). Each drop's retention (TyCtxt.Retains over the drop and
// its declaring layer) stores through its output as a Call's does (MirBorrows.Calls' Keep, W from the receiver, so an abstract part's
// store reaches what R4-M170's reach rule lets it write, SPEC 15.6.4); a Limit retention, and a Deep one's part past the bound beside
// the rows it stores through, is the depth limit at the location (R4-M153). A row with no output at its receiver (OutputAt) takes route 1
// there as a Call's no-output input does (R4-M221's site 5, MirBorrows.Reach's CarriedInput, with the row as the plan) at the row's TyCtxt
// receiver key folded at 0: ErasedReceiverKey for an erased row, whose one hidden part is the erased part, DestructionReceiverKey,
// unmarked, for a declared drop, which hides nothing; the receiver's referent is the whole holder (SPEC 15.6 Holders), so a nested part
// composes as a direct one, through every receiver path alike.
// A published operation's cleanup is the destruction its row lists (SPEC 4.9.6; PublishedRow.Destroys, DECISIONS BU-70), composed at the
// call after its own rows over the receiver a kept Drop of the destroyed part would have (Destroying; R4-M226's rule): below a borrow
// parameter the destroying argument's value, at a by-value one its Place's receiver entry (DestroyedInput), which replaces C3's referent
// guard (R4-M143).
// Input: the view's kept Drops, what A2's groups destroy (Droppings), Binding's drop retention, the published rows and A4's Type below
// a parameter with the layer that selects it (MirEffects.Below).
// Output: by block, the receiver entry of its Drop or its Call's by-value destroyed input (Reborrowed past a Deref, -1: none); at the
// Drop's or the Call's plan, the drops' stores.
// Invariants: the retentions of a case Type are walked once per definition and program version (the destructions memo's key).
// Must not derive retention (TyCtxt), compute W (MirBorrows.Reach) or record a problem (MirBorrows.Locations).
internal sealed partial class MirBorrows
{
    private const int Reborrowed = -2; // receivers: a destroyed Place past a borrow or raw Deref, whose receiver is its Reborrow (DropReceiver).

    // By case Type and the view's cases of the binders it reads (TyCtxt.CasesOf), both by reference.
    private readonly Dictionary<(BoundType Type, PairCase[] Cases), (int Start, int Count)> dropsOf = [];
    private readonly List<(CallRetention Row, PlaceKey Receiver)> dropRows = []; // The composed retentions and receiver keys, dropsOf's ranges.
    private readonly MirTable<int> receiverOf = new(); // By destroyed root: its receiver entry (ReceiverEntry).
    private (BindingSymbol? Definition, ulong Version) dropsFor; // The definition and program version dropsOf answers.
    private int[] receivers = []; // By block: its Drop's or DestroyedInput's receiver entry, Reborrowed past a Deref, -1 for none.
    private int receiverCount; // The receiver entries, after the Loans in the Loan table.

    // The receivers of the view's destructions (pre-pass, after the Loans and before the holders): a Drop of a local whose destruction
    // may run a drop (Dropping: Observe), and a Call's by-value destroyed input (DestroyedInput), get the root's receiver entry where the
    // destroyed Place lies in its root's storage, else Reborrowed (Through).
    private void Receivers()
    {
        this.receiverOf.Clear();
        this.receiverCount = 0;
        MirDataflow.Grow(ref this.receivers, this.body.Blocks.Length);
        for (var block = 0; block < this.body.Blocks.Length; block++)
        {
            ref readonly var data = ref this.body.Blocks[block];
            this.receivers[block] = -1;
            var site = this.OpenAt(this.Location(block, data.Count));
            MirPlace? destroyed = data.Terminator.Kind switch
            {
                MirTerminatorKind.Drop when data.Terminator.Place.Root >= 0 && this.Dropping(block) == AccessKind.Observe => data.Terminator.Place,
                MirTerminatorKind.Call => this.DestroyedInput(data.Terminator),
                _ => null,
            };
            if (destroyed is { } place)
            {
                this.receivers[block] = this.Through(place) ? Reborrowed : this.ReceiverEntry(place.Root, this.Location(block, data.Count));
            }

            types.CloseSite(site);
        }

        this.Work += this.body.Blocks.Length;
    }

    // A destroyed root's receiver entry (SPEC 16.3.3; DECISIONS R4-M226), at its first destruction: an entry of the Loan table with mode
    // Raw after the Loans (MirBorrows.Holders reads loanCount + receiverCount), which names the root as a direct Loan does, is never a
    // conflict candidate (MirBorrows.Candidates) and exposes the root (Exposed: a drop's `self` may write it where A5 reads no store).
    private int ReceiverEntry(int root, int location)
    {
        if (this.receiverOf.TryGetValue(root, out var entry))
        {
            return entry;
        }

        var place = new MirPlace(root);
        var count = this.placeSteps.Walk(place, reborrow: false, ref this.walk);
        var receiver = new Loan
        {
            Root = this.Key(root),
            Place = place,
            Group = -1,
            Mode = MirRefKind.Raw,
            Holder = -1,
            Named = root,
            Direct = true,
            ReceiverSteps = count,
            Location = location,
        };
        entry = this.Record(this.loanCount + this.receiverCount++, receiver, count);
        this.named[root] |= NamedHolder | ExposedHolder;
        this.receiverOf.Add(root, entry);
        return entry;
    }

    // A Call's by-value destroyed input (SPEC 4.9.6, 15.6.4, 16.3.3): the argument Place at the Destroys slot whose parameter is by value
    // (MirEffects.Below's layer Value: the destroyed part is the argument itself) and whose operand has one (a Const holds nothing); null for
    // none. The one gate of a receiver: the destruction may run a drop, no A5 access reports its depth, and the operand is a local's Place
    // (`Root >= 0`), never a static's. A Drop's access reports Deep (MirBorrows.Locations' Limit(Deep)), so a Drop takes Observe; at a call
    // A4's row Drop item reports it (MirEffects' Function and Enter, R4-M153), so a call takes Destruction not Destroy. A block has one
    // receiver entry, so a row names at most one by-value slot (PublishedRow's Destroys, pinned by KimiLibraryShapeTest's
    // PublishedRowsAreFixed); a second is a broken contract.
    private MirPlace? DestroyedInput(in MirTerminator call)
    {
        if (call.Callee is not { Kind: MirCalleeKind.Fn, Arg: 0, Symbol: { } symbol } || types.Published(symbol) is not { Destroys: not 0 } row)
        {
            return null;
        }

        MirPlace? input = null;
        var byValue = false;
        for (var destroys = row.Destroys; destroys != 0; destroys &= destroys - 1)
        {
            var slot = BitOperations.TrailingZeroCount(destroys);
            if (effects.Below(symbol, call.Callee.Subst, slot, out var layer) is not { } type || layer != HirPlaceKind.Value)
            {
                continue;
            }

            if (byValue)
            {
                throw new InvalidOperationException($"`{symbol.Name}`'s row destroys a second by-value slot, {slot} (InternalInvariant).");
            }

            var operand = this.body.Operands[call.Start + MirCallee.Position(symbol, slot)];
            byValue = true;
            input = operand.Kind != MirOperandKind.Const && operand.Place.Root >= 0 && this.Destruction(type) != AccessKind.Destroy ? operand.Place : null;
        }

        return input;
    }

    // The receiver of the drops destroying a Place (SPEC 15.6.4, 16.3.1; DECISIONS R4-M226): the value a Reborrow of it carries, the
    // destroyed root's receiver entry (ReceiverEntry), or past a Deref the Reborrow's parents.
    private int DropReceiver(ulong[] state, MirPlace place, int entry)
        => entry == Reborrowed ? this.Issued(state, place, reborrow: false, -1).Value : this.sets.Add(0, this.loanBase + entry);

    // A Drop's stores (SPEC 15.6.4, 16.3.1, 16.3.2): the destruction of each Type its group destroys whole (Droppings: the parts R5
    // destroys) composed over the destroyed Place's receiver (DropReceiver).
    private void Destroyed(ulong[] state, in MirTerminator drop, int block)
    {
        var entry = this.receivers[block];
        if (entry != -1)
        {
            var call = drop with { Operand = MirOperand.Copy(drop.Place) };
            var receiver = this.DropReceiver(state, drop.Place, entry);
            var (_, start, count) = this.droppings[block];
            for (var i = start; i < start + count; i++)
            {
                this.Compose(state, call, receiver, this.droppedTypes[i]);
            }
        }
    }

    // A published operation's cleanup (SPEC 4.9.6, 15.6.4; DECISIONS BU-70, R4-M226): the destruction of the Type below each parameter slot
    // its row's Destroys names, composed at the call after its own rows over the receiver a kept Drop of the destroyed part has. Below a
    // borrow parameter (Below's layer Deref or PairLayer: `clear`, `truncate`, `replace`, `removeAll`'s target) the part lies past the
    // argument, whose value is that Reborrow's parents; at a by-value parameter (`insertOrReplace`'s unused key, `removeAll`'s `matching`,
    // `sort(by:)`'s `by`, which the callee destroys after its last call, SPEC 16.3.3) the part is the argument itself, so the receiver is
    // its Place's (DropReceiver over the block's entry; none where DestroyedInput's gate gives none). The slots compose in ascending order:
    // Compose rewrites argValues[0], which the lowest slot, a receiver at position 0, reads first.
    private void Destroying(ulong[] state, in MirTerminator call, int block)
    {
        if (call.Callee is not { Kind: MirCalleeKind.Fn, Arg: 0, Symbol: { } symbol } || types.Published(symbol) is not { Destroys: not 0 } row)
        {
            return;
        }

        for (var destroys = row.Destroys; destroys != 0; destroys &= destroys - 1)
        {
            var slot = BitOperations.TrailingZeroCount(destroys);
            if (effects.Below(symbol, call.Callee.Subst, slot, out var layer) is { } type)
            {
                var position = MirCallee.Position(symbol, slot);
                var input = call with { Count = 0, Operand = this.body.Operands[call.Start + position] };
                if (layer != HirPlaceKind.Value)
                {
                    this.Compose(state, input, this.argValues[position], type);
                }
                else if (this.receivers[block] is not -1 and var entry)
                {
                    this.Compose(state, input, this.DropReceiver(state, input.Operand.Place, entry), type);
                }
            }
        }
    }

    // A destruction of a case Type over a receiver value: each drop it runs, as a call whose input 0 is the receiver (the view's operand
    // `call.Operand`, position 0 = call.Count), through each output (Keep, with the drop row's retention as the plan: the drop composes
    // as its own call does, whatever call or terminator destroys the value), and with no output there route 1 at the row's receiver key
    // (CarriedInput; a no-output input's key is folded at 0, as a Call's site 5 is, MirBorrows.Calls); a Limit retention is the depth limit at the location,
    // an Unsupported one (a Limited premise table, F's ruling 10) the located Unsupported_Kd there.
    private void Compose(ulong[] state, in MirTerminator call, int receiver, BoundType type)
    {
        var (start, count) = this.DropRows(type);
        MirDataflow.Grow(ref this.argValues, 1);
        MirDataflow.Grow(ref this.argReferents, 1);
        MirDataflow.Grow(ref this.slotPositions, 1);
        (this.argValues[0], this.argReferents[0], this.slotPositions[0], this.referentCount) = (receiver, Unread, 0, 0);
        for (var i = start; i < start + count; i++)
        {
            var (retention, key) = this.dropRows[i];
            this.deep |= this.replaying && ((retention.IsLimit && !retention.IsUnsupported) || retention.IsDeep);
            this.limit |= this.replaying && retention.IsUnsupported;
            if (retention.IsLimit)
            {
                continue; // The depth limit at the location (R4-M153): it states no Writes.
            }

            if (this.writeCount > 0 && !retention.Writes.IsEmpty)
            {
                this.SourceSlots(call, retention.Result.Kinds.Length, 0); // Its receiver at position 0, for Keep's Sourcing.
            }

            foreach (var written in retention.Writes)
            {
                this.Keep(state, call, retention, written);
            }

            if (this.OutputAt(retention, 0) is null)
            {
                this.CarriedInput(state, receiver, this.Key(key, 0, cases.View), retention); // Site 5 at the receiver (R4-M221).
            }
        }
    }

    // The retentions of the drops destroying a value of a case Type runs, walked once per definition and program version.
    private (int Start, int Count) DropRows(BoundType type)
    {
        if (this.dropsFor != (this.body.Key.Decl, this.program.Version))
        {
            this.dropsFor = (this.body.Key.Decl, this.program.Version);
            this.dropsOf.Clear();
            this.dropRows.Clear();
        }

        ref var range = ref CollectionsMarshal.GetValueRefOrAddDefault(this.dropsOf, (type, types.CasesOf(type, cases.View)), out var known);
        if (!known)
        {
            var start = this.dropRows.Count;
            this.entered.Clear();
            var composer = new Composer(this);
            MirTypes.Destruction(types, type, cases.View, ref composer);
            range = (start, this.dropRows.Count - start);
        }

        return range;
    }

    // A part the destruction walk reports (SPEC 16.3): a declared drop over its layer, then the struct's parts (16.3.2); a Sealed handle's
    // payload walked on; an erased destruction where the walk cannot see the drop (an abstract part not proven Copy, a Function value, a
    // handle whose payload is not proven Sealed, MirTypes.SealedPayload). A string's or a sequence's own release runs none; its elements
    // are parts of their own.
    private bool Composing(ref Composer composer, BoundType type, int depth)
    {
        var definition = this.body.Key.Decl;
        BoundType? erased = null;
        if (type.IsAbstract || type.Kind == BoundTypeKind.Function)
        {
            erased = type.Kind == BoundTypeKind.Function || !types.Copies(definition).Copy(type) ? type : null;
        }
        else if (type.Kind == BoundTypeKind.Semantics)
        {
            if (MirTypes.SealedPayload(type, types, definition) is { } payload)
            {
                return MirTypes.Destruction(types, payload, cases.View, ref composer, depth + 1);
            }

            erased = type.Components[0];
        }
        else if (AdtDef.DestructorSymbol(type) is { } destructor)
        {
            this.Work++;
            this.dropRows.Add((types.Retains(destructor, types.Synthesized(destructor, type, [], []), definition, cases.View), types.DestructionReceiverKey(type)));
            return MirTypes.Parts(types, type, cases.View, ref composer, depth);
        }

        if (erased is not null)
        {
            this.Work++;
            this.dropRows.Add((types.RetainsErasedDestruction(erased, definition, cases.View), types.ErasedReceiverKey(erased)));
        }

        return false;
    }

    // The destruction walk's visitor for the drops it runs (Composing).
    private struct Composer(MirBorrows owner) : IMirDestruction
    {
        public readonly bool First(BoundType type, int depth) => MirDepths.Enter(owner.entered, type, depth);

        public bool Visit(BoundType type, int depth) => owner.Composing(ref this, type, depth);

        public readonly bool Deep(BoundType type)
        {
            MirDepths.Meet(owner.entered, type);
            return false;
        }
    }
}
