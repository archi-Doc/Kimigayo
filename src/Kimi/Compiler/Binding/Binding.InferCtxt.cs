// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// InferCtxt (SPEC 10.8; DECISIONS R7-I2): the owner of every solve's slot frames, with an undo log and snapshots.
// - Responsibility: the slot frames (a solve's Type slots, length slots, slot bindings, environment judgments, the own slots its
//   seeding leaves open and the bindings and lengths its seeding fixes before any evidence: a call candidate's, one per candidate, a Case
//   construction's, a fixed construction's re-check, an implicit constructor's, a function reference's), held privately, with each pair
//   slot's selector evidence (SPEC 8.1.2, 10.8: the first source's Type, whose outer Semantics every other source of the slot's binder
//   must have; none for a slot fixed before any evidence; and the stage that gave it, SlotFrame.Since), with the Type that the first
//   evidence gave its bare target while the slot is unbound (SlotFrame.Targets) and the solve's node; their writes,
//   each logged while a snapshot is open; Snapshot and Rollback. A frame lives as long as its solve, so its bindings, judgments, open
//   marks, fixed bindings and selectors are that solve's alone (R7-M40).
// - Inputs: Rent, with the solve's node and the scope of the use the solve judges (no default: each Rent site gives its own), and
//   Return from the solve that owns a frame; writes through a SlotFrame (SetType, SetLength, AddBinding, SetEnvironmentJudgment, SetOpen,
//   SetFixedType, SetFixedLength, SetSelector, SetTarget, ClearTypes, ClearLengths) from the unifier (Infer, InferLength,
//   InferArrayLength), a solve's seeding and clearing and a trial's write-back.
// - Outputs: read-only views (SlotFrame.Types, SlotFrame.Lengths, SlotFrame.Bindings, SlotFrame.EnvironmentJudgment, SlotFrame.OpenMarks,
//   SlotFrame.FixedTypes, SlotFrame.FixedLengths, SlotFrame.Selectors, SlotFrame.Targets) and SlotFrame.Node, which SlotSolution and the
//   other solves read; SlotFrame.View, the frame's scope as given, which only the unifier reads (R7-C2c2 c2-4b, design R4.12c: J4 forms
//   a slot's bindings in that view).
// - Invariants: no array or mutable span of a frame leaves this file, so the compiler admits no unlogged write but the environment
//   judgments', the open marks' and the fixed bindings', which are written only with no snapshot open (asserted); no snapshot is open and the log is empty
//   between two solves; a frame is returned only with no snapshot open (asserted); Rollback undoes in reverse order; the frames and the
//   log are pooled and reused (warm 0 B). PLAN G924 AF-3b v3-A (Binding.OpenSlots' contract): an atom is never bound, so a SetType or SetLength into the
//   frame of an in-flight owner (PushOwner to PopOwner), or one writing a Type or length that holds an atom while no owner is in flight
//   (atoms never outlive their owners), is a broken contract: CheckOpenWrite throws, which ends the check as CheckFaulted_Kd, as the
//   frames' other asserted invariants do (no recorded InternalInvariant_Kd).
// - Prohibitions: no rule is decided here (fit, meet, applicability, formation, an Origin relation); no syntax is read. The Origin and
//   input-Origin slots, the All* saves of a comparison and the slot arrays of solves that infer nothing (explicit arguments of a Function
//   Item, a specialization, a contract match) are not frames.
public sealed partial class Binding
{
    private readonly InferCtxt infer = new();

    private readonly record struct InferSnapshot(int Log, int Depth, int Pool);

    // G1128: one binding of a slot, the Type its evidence gave and the composed polarity of its position (15.3.5: 1, -1,
    // 0); pooled nodes reused across solves (warm 0 B), newest first, the head in the marks column (logged like the other columns).
    // A reference matched at an open S fills its own nodes in place, in the call that added them (HoldReferenceSlots).
    private sealed class SlotBinding
    {
        internal BoundType Type { get; set; } = null!;

        internal int Polarity { get; set; }

        internal int Frame { get; set; }

        internal SlotBinding? Next { get; set; }
    }

    // One solve's slot frame: its Type slots, length slots, slot bindings, environment judgments, open marks, fixed bindings and pair
    // slots' selector evidence and kept targets, and the solve's node, read through read-only views and written only through its operations (logged but
    // the judgments', the open marks' and the fixed bindings', which are written with no snapshot open).
    private readonly struct SlotFrame
    {
        private readonly InferCtxt store;
        private readonly int id;

        internal SlotFrame(InferCtxt store, int id, BindingScope view)
        {
            this.store = store;
            this.id = id;
            this.View = view;
        }

        // The scope that the solve owning the frame is judged in, carried for J4 (design R4.12c): a candidate's row's (EvaluatedCandidate.Scope),
        // else that of its use.
        internal BindingScope View { get; init; }

        internal ReadOnlySpan<BoundType?> Types => this.store.Types(this.id);

        internal bool IsSet => this.store is not null;

        internal ReadOnlySpan<BoundLength?> Lengths => this.store.Lengths(this.id);

        // SPEC 8.1.2, 10.8: per pair slot, the first source of its binder (an occurrence of the original or an application), the
        // evidence every other source is compared with (Binding.IsSource); none for a slot fixed before any evidence.
        internal ReadOnlySpan<BoundType?> Selectors => this.store.Selectors(this.id);

        // SPEC 8.1.1, 10.8: per pair slot, the Type that the first evidence at the pair's bare target gave while the slot is unbound: every
        // other evidence there and the Type that binds the slot agree with it (Infer), and it is the target's Type until then
        // (SlotSolution.FrameType). A bound slot's target is its Type's (Binding.DirectTarget).
        internal ReadOnlySpan<BoundType?> Targets => this.store.Targets(this.id);

        // The node of the solve the frame belongs to (a call, a reference's use, a construction), whose open regions it keys.
        internal Koto Node => this.store.Node(this.id);

        internal int Id => this.id;

        // SPEC 10.5.1, 10.8: while a stage of own Types is read, 1 + the slots fixed when it began (SettleSources); 0 elsewhere. A binder
        // that one of its sources fixes forms no other layer in that stage (Selector).
        internal int Since { get; init; }

        internal bool Holds(int slot) => this.Since != 0 && this.store.FixedSince(this.id, slot) >= this.Since;

        // SPEC 10.8, 15.3.6 (J2, G1128 R1.3 (f)): whether every binding of the slot in this solve is at a covariant position.
        internal bool BindsCovariantly(int slot) => this.store.BindsCovariantly(this.id, slot);

        // G1128 R1.3 (e), F's ruling 38: whether the slot holds two distinct bindings, so that slot variables would add something. The
        // bindings are formed in the solve's view (Infer's head, R7-C3), where identical Types are one object (ClassForm's invariant
        // (2)), so reference identity is the identity judge's verdict.
        internal bool BindsDistinctTypes(int slot)
        {
            var head = this.Bindings(slot);
            for (var node = head?.Next; node is not null; node = node.Next)
            {
                if (!ReferenceEquals(node.Type, head!.Type))
                {
                    return true;
                }
            }

            return false;
        }

        // DECISIONS BU-86: the slot's environment judgment in this solve: a known call signature's result over its closure's hidden
        // environment receiver gave it no evidence (Infer); read by the candidate's trial (EnvironmentJudgment).
        internal PendingJudgment? EnvironmentJudgment(int slot) => this.store.EnvironmentJudgment(this.id, slot);

        // SPEC 10.8.1, 9.7 (R7-M40): per slot, whether the solve's seeding left the own slot open (an inferred construction's, a
        // structure's or a Case's; or a method's or a requirement's, an own slot that no explicit argument supplies, left open beside its
        // container slots seeded fixed from Declaring, SeedDeclaringSlots), so that its FixedSlots binding, its own parameter, fixes nothing;
        // FixedSlots.Open views it (FixedSlots.Fixes).
        internal ReadOnlySpan<bool> OpenMarks => this.store.OpenMarks(this.id);

        // SPEC 10.8, 10.8.1: the slot bindings and lengths the solve's seeding fixed before any evidence, an open own slot as its own
        // parameter (FixCallSlots, a Case's seeding), which SlotSolution.Fixed views.
        internal ReadOnlySpan<BoundType?> FixedTypes => this.store.FixedTypes(this.id);

        internal ReadOnlySpan<BoundLength?> FixedLengths => this.store.FixedLengths(this.id);

        // Whether the seeding fixed the slot (FixedSlots.Fixes over the frame's columns, a selected call's solve included).
        internal bool Fixes(int slot) => new FixedSlots(null, this.FixedTypes, this.FixedLengths) { Open = this.OpenMarks }.Fixes(slot);

        // SPEC 10.1 step 4, 10.8 (PLAN G2225): the Type the expected result gave a slot that no source had bound (InferExpectedResult), kept
        // across the solve's re-trials and its fixed reseeding, where a completed part binds the slot again (StatesSolution). A refused
        // candidate's trial fills it too (TryCandidate); CO reads it after the selection's trials and before any re-trial (SPEC 7.4.4).
        internal ReadOnlySpan<BoundType?> ExpectedTypes => this.store.ExpectedTypes(this.id);

        internal void SetExpectedType(int slot, BoundType value) => this.store.SetExpectedType(this.id, slot, value);

        // SPEC 10.5.1 ("bound from them only when"), 7.4.4: whether the literals and joins a slot takes whole bound it before any default
        // (BindWholes, early: no place of theirs is a hole); kept and read as ExpectedTypes is.
        internal ReadOnlySpan<bool> WholeMarks => this.store.WholeMarks(this.id);

        internal void SetWhole(int slot) => this.store.SetWhole(this.id, slot);

        // SPEC 10.8: how often this solve withheld evidence at an application whose binder no source had fixed (Infer, OriginPattern). Only
        // its change over one reading is read (SettleSources), so it is never undone or cleared.
        internal int OpenLayers => this.store.OpenLayers(this.id);

        internal void MeetOpenLayer() => this.store.MeetOpenLayer(this.id);

        internal void SetType(int slot, BoundType? value) => this.store.SetType(this.id, slot, value);

        internal SlotBinding? Bindings(int slot) => this.store.Bindings(this.id, slot);

        internal void AddBinding(int slot, BoundType type, int polarity) => this.store.AddBinding(this.id, slot, type, polarity);

        // Records the slot's bindings again, oldest first, each with its owner layers read (Binding.ReadLayers) in the solve's view.
        internal void ReadBindings(Binding binding, int slot)
        {
            var head = this.Bindings(slot);
            this.store.ClearBindings(this.id, slot);
            Add(this, head);

            void Add(SlotFrame frame, SlotBinding? node)
            {
                if (node is not null)
                {
                    Add(frame, node.Next);
                    frame.AddBinding(slot, binding.ReadLayers(node.Type, frame.View), node.Polarity);
                }
            }
        }

        internal void SetEnvironmentJudgment(int slot, PendingJudgment value) => this.store.SetEnvironmentJudgment(this.id, slot, value);

        internal void SetOpen(int slot) => this.store.SetOpen(this.id, slot);

        internal void SetFixedType(int slot, BoundType? value) => this.store.SetFixedType(this.id, slot, value);

        internal void SetFixedLength(int slot, BoundLength? value) => this.store.SetFixedLength(this.id, slot, value);

        internal void SetLength(int slot, BoundLength? value) => this.store.SetLength(this.id, slot, value);

        internal void SetSelector(int slot, BoundType value) => this.store.SetSelector(this.id, slot, value, this.Since);

        internal void SetTarget(int slot, BoundType value) => this.store.SetTarget(this.id, slot, value);

        internal void ClearTypes(int count) => this.store.ClearTypes(this.id, count);

        internal void ClearLengths(int count) => this.store.ClearLengths(this.id, count);
    }

    private sealed class InferCtxt
    {
        private SlotBinding?[] pool = new SlotBinding?[16];
        private int poolCount;
        private int rented;
        private BoundType?[][] types = new BoundType?[8][];
        private BoundLength?[][] lengths = new BoundLength?[8][];
        private BoundType?[][] selectors = new BoundType?[8][];
        private BoundType?[][] targets = new BoundType?[8][];
        private int[][] since = new int[8][]; // SlotFrame.Since at each selector evidence's write, read beside it alone.
        private Koto?[] nodes = new Koto?[8];
        private object?[][] marks = new object?[8][];
        // Typed, so outside the object?[] log: written only with no snapshot open (asserted).
        private PendingJudgment?[][] environments = new PendingJudgment?[8][];
        private bool[][] open = new bool[8][];
        private BoundType?[][] fixedTypes = new BoundType?[8][];
        private BoundLength?[][] fixedLengths = new BoundLength?[8][];
        private BoundType?[][] expectedTypes = new BoundType?[8][];
        private bool[][] wholes = new bool[8][];
        private int[] openLayers = new int[8];
        private int[] free = new int[8];
        // PLAN G924 AF-3b v3-A: the in-flight owners' frames by level (an owner's level is its index), and per frame whether it is one.
        private int[] owners = new int[4];
        private bool[] owning = new bool[8];
        private int ownerCount;
        private int frameCount;
        private int freeCount;
        private Undo[] log = new Undo[32];
        private int logCount;
        private int depth;

        // A frame of at least `capacity` Type and length slots, all unbound, for the solve at `node` judged in `view`.
        internal SlotFrame Rent(int capacity, Koto node, BindingScope view)
        {
            int id;
            if (this.freeCount != 0)
            {
                id = this.free[--this.freeCount];
            }
            else
            {
                if (this.frameCount == this.types.Length)
                {
                    Array.Resize(ref this.types, this.frameCount * 2);
                    Array.Resize(ref this.lengths, this.frameCount * 2);
                    Array.Resize(ref this.selectors, this.frameCount * 2);
                    Array.Resize(ref this.targets, this.frameCount * 2);
                    Array.Resize(ref this.since, this.frameCount * 2);
                    Array.Resize(ref this.nodes, this.frameCount * 2);
                    Array.Resize(ref this.marks, this.frameCount * 2);
                    Array.Resize(ref this.environments, this.frameCount * 2);
                    Array.Resize(ref this.open, this.frameCount * 2);
                    Array.Resize(ref this.fixedTypes, this.frameCount * 2);
                    Array.Resize(ref this.fixedLengths, this.frameCount * 2);
                    Array.Resize(ref this.expectedTypes, this.frameCount * 2);
                    Array.Resize(ref this.wholes, this.frameCount * 2);
                    Array.Resize(ref this.openLayers, this.frameCount * 2);
                    Array.Resize(ref this.free, this.frameCount * 2);
                    Array.Resize(ref this.owning, this.frameCount * 2);
                }

                id = this.frameCount++;
                this.types[id] = [];
                this.lengths[id] = [];
                this.selectors[id] = [];
                this.targets[id] = [];
                this.since[id] = [];
                this.marks[id] = [];
                this.environments[id] = [];
                this.open[id] = [];
                this.fixedTypes[id] = [];
                this.fixedLengths[id] = [];
                this.expectedTypes[id] = [];
                this.wholes[id] = [];
            }

            if (this.types[id].Length < capacity)
            {
                this.types[id] = new BoundType?[Math.Max(capacity, 4)];
                this.lengths[id] = new BoundLength?[Math.Max(capacity, 4)];
                this.selectors[id] = new BoundType?[Math.Max(capacity, 4)];
                this.targets[id] = new BoundType?[Math.Max(capacity, 4)];
                this.since[id] = new int[Math.Max(capacity, 4)];
                this.marks[id] = new object?[Math.Max(capacity, 4)];
                this.environments[id] = new PendingJudgment?[Math.Max(capacity, 4)];
                this.open[id] = new bool[Math.Max(capacity, 4)];
                this.fixedTypes[id] = new BoundType?[Math.Max(capacity, 4)];
                this.fixedLengths[id] = new BoundLength?[Math.Max(capacity, 4)];
                this.expectedTypes[id] = new BoundType?[Math.Max(capacity, 4)];
                this.wholes[id] = new bool[Math.Max(capacity, 4)];
            }

            this.nodes[id] = node;
            this.rented++;
            return new(this, id, view);
        }

        // Returns a frame, cleared; never under an open snapshot, whose Rollback would write it. The binding pool is reset when the
        // outermost frame returns (candidate frames interleave their appends).
        internal void Return(SlotFrame frame)
        {
            Debug.Assert(this.depth == 0, "A frame is returned only with no snapshot open.");
            Array.Clear(this.types[frame.Id]);
            Array.Clear(this.lengths[frame.Id]);
            Array.Clear(this.selectors[frame.Id]);
            Array.Clear(this.targets[frame.Id]);
            this.nodes[frame.Id] = null;
            Array.Clear(this.marks[frame.Id]);
            Array.Clear(this.environments[frame.Id]);
            Array.Clear(this.open[frame.Id]);
            Array.Clear(this.fixedTypes[frame.Id]);
            Array.Clear(this.fixedLengths[frame.Id]);
            Array.Clear(this.expectedTypes[frame.Id]);
            Array.Clear(this.wholes[frame.Id]);
            this.free[this.freeCount++] = frame.Id;
            if (--this.rented == 0)
            {
                for (var i = 0; i < this.poolCount; i++)
                {
                    this.pool[i]!.Type = null!;
                    this.pool[i]!.Next = null;
                }

                this.poolCount = 0;
            }
        }

        internal SlotBinding? Bindings(int id, int slot)
        {
            var head = this.marks[id][slot] as SlotBinding;
            for (var node = head; node is not null; node = node.Next)
            {
                if (node.Frame != id)
                {
                    throw new InvalidOperationException("A frame's binding chain reaches only its own frame's nodes (InternalInvariant).");
                }
            }

            return head;
        }

        internal void AddBinding(int id, int slot, BoundType type, int polarity)
        {
            if (this.poolCount == this.pool.Length)
            {
                Array.Resize(ref this.pool, this.poolCount * 2);
            }

            var node = this.pool[this.poolCount++] ??= new();
            var frame = this.marks[id];
            (node.Type, node.Polarity, node.Frame, node.Next) = (type, polarity, id, frame[slot] as SlotBinding);
            this.Push(frame, slot);
            frame[slot] = node;
        }

        internal void ClearBindings(int id, int slot)
        {
            this.Push(this.marks[id], slot);
            this.marks[id][slot] = null;
        }

        internal ReadOnlySpan<BoundType?> Types(int id) => this.types[id];

        internal ReadOnlySpan<BoundLength?> Lengths(int id) => this.lengths[id];

        internal ReadOnlySpan<BoundType?> Selectors(int id) => this.selectors[id];

        internal ReadOnlySpan<BoundType?> Targets(int id) => this.targets[id];

        internal int FixedSince(int id, int slot) => this.since[id][slot];

        internal Koto Node(int id) => this.nodes[id]!;

        internal bool BindsCovariantly(int id, int slot)
        {
            for (var node = this.marks[id][slot] as SlotBinding; node is not null; node = node.Next)
            {
                if (node.Polarity != 1)
                {
                    return false;
                }
            }

            return true;
        }

        internal PendingJudgment? EnvironmentJudgment(int id, int slot) => this.environments[id][slot];

        internal void SetEnvironmentJudgment(int id, int slot, PendingJudgment value)
        {
            Debug.Assert(this.depth == 0, "An environment judgment is written only with no snapshot open.");
            this.environments[id][slot] = value;
        }

        internal ReadOnlySpan<bool> OpenMarks(int id) => this.open[id];

        internal void SetOpen(int id, int slot)
        {
            Debug.Assert(this.depth == 0, "An open mark is written only with no snapshot open.");
            this.open[id][slot] = true;
        }

        internal ReadOnlySpan<BoundType?> FixedTypes(int id) => this.fixedTypes[id];

        internal ReadOnlySpan<BoundLength?> FixedLengths(int id) => this.fixedLengths[id];

        internal ReadOnlySpan<BoundType?> ExpectedTypes(int id) => this.expectedTypes[id];

        internal void SetExpectedType(int id, int slot, BoundType value)
        {
            Debug.Assert(this.depth == 0, "An expected binding is written only with no snapshot open.");
            this.expectedTypes[id][slot] = value;
        }

        internal ReadOnlySpan<bool> WholeMarks(int id) => this.wholes[id];

        internal void SetWhole(int id, int slot)
        {
            Debug.Assert(this.depth == 0, "A whole's mark is written only with no snapshot open.");
            this.wholes[id][slot] = true;
        }

        internal int OpenLayers(int id) => this.openLayers[id];

        internal void MeetOpenLayer(int id) => this.openLayers[id]++;

        internal void SetFixedType(int id, int slot, BoundType? value)
        {
            Debug.Assert(this.depth == 0, "A fixed binding is written only with no snapshot open.");
            this.fixedTypes[id][slot] = value;
        }

        internal void SetFixedLength(int id, int slot, BoundLength? value)
        {
            Debug.Assert(this.depth == 0, "A fixed length is written only with no snapshot open.");
            this.fixedLengths[id][slot] = value;
        }

        // PLAN G924 AF-3b v3-A: the next in-flight owner's level (Binding.OpenSlots: OpenType forms the atoms of that level).
        internal int OwnerCount => this.ownerCount;

        // PLAN G924 AF-3b v3-A: the frame `id` becomes the in-flight owner at the next level, which this returns.
        internal int PushOwner(int id)
        {
            if (this.ownerCount == this.owners.Length)
            {
                Array.Resize(ref this.owners, this.ownerCount * 2);
            }

            this.owners[this.ownerCount] = id;
            this.owning[id] = true;
            return this.ownerCount++;
        }

        // Ends the innermost owner's flight, `id`'s.
        internal void PopOwner(int id)
        {
            Debug.Assert(this.ownerCount > 0 && this.owners[this.ownerCount - 1] == id, "Owners end in reverse order.");
            this.owning[id] = false;
            this.ownerCount--;
        }

        internal void SetType(int id, int slot, BoundType? value)
        {
            this.CheckOpenWrite(id, value is { ContainsOpenSlot: true });
            var frame = this.types[id];
            this.Push(frame, slot);
            frame[slot] = value;
        }

        internal void SetLength(int id, int slot, BoundLength? value)
        {
            this.CheckOpenWrite(id, value is { ContainsOpenSlot: true });
            var frame = this.lengths[id];
            this.Push(frame, slot);
            frame[slot] = value;
        }

        internal void SetSelector(int id, int slot, BoundType value, int since)
        {
            var frame = this.selectors[id];
            this.Push(frame, slot);
            (frame[slot], this.since[id][slot]) = (value, since);
        }

        internal void SetTarget(int id, int slot, BoundType value)
        {
            this.CheckOpenWrite(id, value.ContainsOpenSlot);
            var frame = this.targets[id];
            this.Push(frame, slot);
            frame[slot] = value;
        }

        // A solve's Type slots are cleared with their bindings (the marks column's heads), selector evidence and kept targets: each
        // describes the slot it clears.
        internal void ClearTypes(int id, int count)
        {
            this.Clear(this.types[id], count);
            this.Clear(this.marks[id], count);
            this.Clear(this.selectors[id], count);
            this.Clear(this.targets[id], count);
            this.environments[id].AsSpan(0, count).Clear(); // A judgment describes the solve the slots begin.
            this.open[id].AsSpan(0, count).Clear(); // So does an open mark: a re-seeding writes its own.
            this.fixedTypes[id].AsSpan(0, count).Clear(); // And a fixed binding.
        }

        internal void ClearLengths(int id, int count)
        {
            this.Clear(this.lengths[id], count);
            this.fixedLengths[id].AsSpan(0, count).Clear();
        }

        internal InferSnapshot Snapshot() => new(this.logCount, ++this.depth, this.poolCount);

        // Restores every write since `snapshot` in reverse order.
        internal void Rollback(InferSnapshot snapshot)
        {
            Debug.Assert(snapshot.Depth == this.depth, "Snapshots close in reverse order.");
            while (this.logCount > snapshot.Log)
            {
                ref var undo = ref this.log[--this.logCount];
                undo.Frame[undo.Index] = undo.Old;
                undo = default;
            }

            this.poolCount = snapshot.Pool; // The nodes appended since the snapshot are unreachable once the heads are restored.
            if (--this.depth == 0)
            {
                this.logCount = 0;
            }
        }

        private void Clear<T>(T?[] frame, int count)
            where T : class
        {
            for (var i = 0; i < count; i++)
            {
                this.Push(frame, i);
            }

            frame.AsSpan(0, count).Clear();
        }

        // The contract's open-slot invariant at the one place a slot's Type or length is written.
        private void CheckOpenWrite(int id, bool holdsAtom)
        {
            if (this.owning[id] || (holdsAtom && this.ownerCount == 0))
            {
                throw new InvalidOperationException("An in-flight owner's frame is never written, nor an atom outside its owner's flight (InternalInvariant).");
            }
        }

        private void Push(object?[] frame, int index)
        {
            if (this.depth == 0)
            {
                return;
            }

            if (this.logCount == this.log.Length)
            {
                Array.Resize(ref this.log, this.logCount * 2);
            }

            this.log[this.logCount++] = new(frame, index, frame[index]);
        }

        // One logged frame write: the frame's array, the element and its earlier value.
        private record struct Undo(object?[] Frame, int Index, object? Old);
    }
}
