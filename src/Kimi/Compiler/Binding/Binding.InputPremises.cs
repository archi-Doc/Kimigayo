// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The one enumeration of what a definition is given of one input (InputPremises; SPEC 15.6.1, 15.3.3, 8.1.1, 15.6.5; G2213).
// Responsibility: the premises a body assumes of a well-formed input Type: each of its Types' declared clauses after substitution
// (NextClause; an equality one item), and each Origin stored below a well-formedness layer (WellFormedLayer: a borrow or Slice layer in
// every case, a pair layer in its binder's borrow cases, SPEC 15.6.5) outliving that layer's Origin, the implicit `o` of an original pair
// included (StoredSlot) and a held Function Type read as its closed signature (StoredSignature); each Type slot stored there (a Type
// parameter or a pair's target) is one item, `OwnedOrigins(T)` outliving the layer's Origin. A nested Function Type adds none: its
// inputs' well-formedness is that signature's premise and its result is judged where it is written (SPEC 15.3.4; DECISIONS R4-M137,
// R4-M162). The stored walk of every other premise (a result's, a local Place's, a Closure environment's) is StoredPremisePart's.
// Inputs: the input Type; the Types already entered, under the instance the walk is read in (each entered once); the use whose
// constraint scope gives a pair layer's cases (UseScope) and the comparison the walk belongs to (RelationScope).
// Outputs: InputPremise items in the order the walk meets them: a relation (Longer, Shorter, Equality) or a slot (Slot, Shorter), with
// the Semantics cases it holds in (Condition).
// Consumers: AddTypePremises (a premise environment's edges; a slot names no Origin the premise graph holds) and the premise scan
// (declaration variance, SPEC 15.3.5, Input premises; Binding.SlotProperties.Premises.cs).
// Invariants: lazy: an item is formed when MoveNext reaches it, so a consumer's work between items is done before the next one. A relation
// that holds by itself is an item too: each consumer applies its own contract to it. One visitedParts query per layer's stored walk,
// begun at its layer and ended when the walk ends; a consumer's queries end between items, so the table's queries stay LIFO. The frames
// are Binding's scratch (inputFrames), one stack per enumeration, returned at Dispose.
// Must not: judge, record, oblige, form an edge or join a variance; read a Closure's body or call receiver.
public sealed partial class Binding
{
    // The enumerations' frame stacks: a consumer may begin another enumeration between the items of one.
    private readonly ScratchBuffers<InputFrame> inputFrames = new();

    // A premise of an input: `Longer outlives Shorter` (both ways where Equality), or `OwnedOrigins(Slot) outlives Shorter` for a Type
    // slot stored below a layer, in the Semantics cases Condition (None for every case).
    private readonly record struct InputPremise(BoundOrigin? Longer, BoundType? Slot, BoundOrigin Shorter, bool Equality, BorrowPattern Condition);

    // A part of the walk: above a layer, with the next of its Type's clauses (Clauses), or below one (Stored), its stored walk's first part
    // (Root) ending the layer's query; the step it resumes at.
    private record struct InputFrame(BoundType Type, bool Stored, bool Root)
    {
        internal (Koto? Declaration, int Next) Clauses;

        internal int Step { get; set; }
    }

    private ref struct InputPremises
    {
        private readonly Binding binding;
        private readonly HashSet<(BoundType Type, BoundType? Instance)> entered;
        private readonly BoundType? instance;
        private readonly ref UseScope at;
        private readonly CallableInstance comparison;
        private InputFrame[] frames;
        private int depth;

        // The layer whose stored walk runs: its Origin, the cases it exists in and its query.
        private (BoundOrigin Outer, BorrowPattern Condition, uint Query) layer;

        internal InputPremises(
            Binding binding, BoundType input, HashSet<(BoundType Type, BoundType? Instance)> entered, BoundType? instance, ref UseScope at, in CallableInstance comparison)
        {
            this.binding = binding;
            this.entered = entered;
            this.instance = instance;
            this.at = ref at;
            this.comparison = comparison;
            this.frames = binding.inputFrames.Rent(16);
            this.EnterPart(input);
        }

        public InputPremise Current { readonly get; private set; }

        public readonly InputPremises GetEnumerator() => this;

        public bool MoveNext()
        {
            while (this.depth > 0)
            {
                ref var frame = ref this.frames[this.depth - 1];
                if (frame.Stored ? this.NextStored(ref frame) : this.NextPart(ref frame))
                {
                    return true;
                }
            }

            return false;
        }

        // Ends a stored walk's query left open by an enumeration stopped early, and returns the frames.
        public readonly void Dispose()
        {
            if (this.layer.Query != 0)
            {
                this.binding.visitedParts.End(this.layer.Query);
            }

            this.binding.inputFrames.Return(this.frames, clearArray: true);
        }

        // A Type slot as a stored part: a Type parameter or a pair's target (an original pair is a layer, its target a part).
        private static bool IsSlot(BoundType type) => type.Kind == BoundTypeKind.TargetProjection || (type.Kind == BoundTypeKind.Parameter && !TryPairLayer(type, out _, out _));

        // A part above a layer, entered once under the walk's instance; a nested Function Type adds none.
        private void EnterPart(BoundType type)
        {
            if (type.Kind != BoundTypeKind.Function && this.entered.Add((type, this.instance)))
            {
                this.Push(new(type, Stored: false, Root: false) { Clauses = ClausesOf(type) });
            }
        }

        // A part below a layer, a held Function Type as its closed signature; one that carries no Origin and no Type slot adds none.
        private bool EnterStored(BoundType type, bool root)
        {
            type = this.binding.StoredSignature(type);
            if (!type.CarriesOriginOrSlot)
            {
                return false;
            }

            this.Push(new(type, Stored: true, root));
            return true;
        }

        // One step of a part above a layer: its Type's next clause, then the stored walk of the layer it forms, then its parts (a pair
        // layer's target, every other Type's components); whether the step formed an item.
        private bool NextPart(ref InputFrame frame)
        {
            var type = frame.Type;
            if (this.binding.NextClause(type, ref frame.Clauses, out var clause))
            {
                this.Current = new(clause.Longer, null, clause.Shorter, clause.Equality, BorrowPattern.None);
                return true;
            }

            var step = frame.Step++;
            if (step == 0)
            {
                if (this.binding.WellFormedLayer(type, ref this.at, this.comparison) is { } formed)
                {
                    // The frame moves where the stored walk enters its target.
                    this.layer = (formed.Outer, formed.Condition, this.binding.visitedParts.Begin(this.binding.storageVersion));
                    if (!this.EnterStored(formed.Target, root: true))
                    {
                        this.EndLayer();
                    }
                }

                return false;
            }

            if (step - 1 < PartCount(type))
            {
                this.EnterPart(Part(type, step - 1)); // The frame moves.
                return false;
            }

            this.depth--;
            return false;
        }

        // One step of a part below a layer: the Origin it stores itself, the Type slot it is, its Origin arguments, then its parts, each
        // distinct part once per layer; whether the step formed an item.
        private bool NextStored(ref InputFrame frame)
        {
            var type = frame.Type;
            var step = frame.Step++;
            if (step == 0)
            {
                return this.binding.StoredSlot(type, ref this.at, out var slot, this.comparison) is { } origin && this.Stored(origin, slot);
            }

            if (step == 1)
            {
                if (!IsSlot(type))
                {
                    return false;
                }

                this.Current = new(null, type, this.layer.Outer, Equality: false, this.layer.Condition);
                return true;
            }

            var i = step - 2;
            if (i < type.OriginArguments.Count)
            {
                return this.Stored(type.OriginArguments[i], BorrowPattern.None);
            }

            i -= type.OriginArguments.Count;
            if (i < PartCount(type))
            {
                var part = Part(type, i);
                if (this.binding.FirstVisit(part, this.layer.Query))
                {
                    this.EnterStored(part, root: false); // The frame moves.
                }

                return false;
            }

            var root = frame.Root;
            this.depth--;
            if (root)
            {
                this.EndLayer();
            }

            return false;
        }

        private bool Stored(BoundOrigin longer, BorrowPattern slot)
        {
            this.Current = new(longer, null, this.layer.Outer, Equality: false, this.layer.Condition | slot);
            return true;
        }

        private void EndLayer()
        {
            this.binding.visitedParts.End(this.layer.Query);
            this.layer = default;
        }

        private void Push(in InputFrame frame)
        {
            if (this.depth == this.frames.Length)
            {
                // The top of the scratch: every enumeration a consumer began between items has returned its frames.
                var frames = this.frames;
                this.binding.inputFrames.Return(frames);
                this.frames = this.binding.inputFrames.Rent(2 * frames.Length);
                frames.AsSpan(0, this.depth).CopyTo(this.frames);
            }

            this.frames[this.depth++] = frame;
        }
    }
}
