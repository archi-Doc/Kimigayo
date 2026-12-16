// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// The one walk of the Origins a Type stores (StoredOrigins; SPEC 15.2.3's OwnedOrigins, 15.6.1, 15.6.5, 8.1.1; DECISIONS BU-73, BU-19;
// G2221, M ruling 43).
// Responsibility: each Origin a Type stores, in the order the walk meets them: its stored slot (StoredSlot: a pair layer's slot, the
// implicit `o` of an original `s/T` included, with its binder's raw case), an abstract Type's owned atom (OwnedOrigin, PLAN G2134: the
// one Origin standing for OwnedOrigins of a Type parameter, a pair target or an unresolved projection), the Type slot it is (a Type
// parameter or a pair's target, whose argument's Origins are stored there: `OwnedOrigins(T)`), its Origin arguments, then its parts
// (PartCount, Part). An unresolved projection is one item, its atom for what it stores (SPEC 15.2.3; PLAN G2264), never its Origin
// arguments or what its subject and its Contract reference store. A held Function Type is entered as its closed signature
// (StoredSignature, BU-73's one owner): its fixed Origins are stored, its per-call Origins never are (SPEC 15.2.3, 15.3.4).
// Input: the Type, the use whose binders give a pair slot's case (UseScope) and the Callable comparison the walk belongs to
// (RelationScope; default outside one).
// Output: StoredOrigin items: the stored Type the Origin was met in (the closed signature for a held Function Type), the Origin (null: that
// Type is the Type slot stored there; IsOwnedAtom: that Type's owned atom, which each consumer may leave out where its own contract stores
// none), the raw case of a stored slot (None for an owned atom, an Origin argument and a Type slot: each consumer applies
// its own contract to BorrowPattern.All), whether it was reached through a held Function Type (Held) and whether it is stored in the walked
// Type itself rather than in a part (Direct).
// Consumers: an input's premises (InputPremises, which reads the Type slots too), every other premise's edges (AddStoredPremises) and the
// judged layer rows (RetainInnerOutlives), which relate Origins alone and skip a Type slot; next, the formation meet (StoredMeet) and an
// associated formation outside a body (AssociatedOriginsOutlive), O-757 C1's fold c2. A use's walk (WellFormedPremises.EnterStored) is
// another walk, over a callee's pattern part, the Type at the use and the argument part together: it shares StoredSignature, not this one
// (M ruling 44).
// Invariants: lazy: an item is formed when MoveNext reaches it, so a consumer's work between items is done before the next one. One
// visitedParts query per walk, begun at construction and ended at Dispose; a consumer's queries end between items, so the table's
// queries stay LIFO. Each distinct part with components is entered once per (part, Held) (BU-19): a part met inside and outside a held
// Function Type yields the items of both, and a revisit would yield the same items again; a leaf, a Type parameter included, is read at
// each visit. The frames are Binding's scratch (storedFrames), one stack per walk, returned at Dispose.
// Must not: judge, oblige, add an edge or meet; test an Origin for being per-call (that is BU-73's PerCallImages, read only through
// StoredSignature); read a held Function Type other than through StoredSignature.
public sealed partial class Binding
{
    // The walks' frame stacks: a consumer may begin another walk between the items of one.
    private readonly ScratchBuffers<StoredFrame> storedFrames = new();

    // An Origin `Type` stores: its stored slot (Case its binder's raw case), its owned atom or an Origin argument (Case None); or, with no
    // Origin, the Type slot `Type` itself, stored here. Held where the walk reached it through a held Function Type, Direct where `Type` is the walked Type
    // itself.
    private readonly record struct StoredOrigin(BoundType Type, BoundOrigin? Origin, BorrowPattern Case, bool Held, bool Direct)
    {
        // Whether Origin is Type's own owned atom (OwnedOrigin's step), not an Origin argument or a stored slot.
        internal bool IsOwnedAtom => this.Origin?.OwnedType is { } owned && ReferenceEquals(owned, this.Type);
    }

    // A stored part of the walk, a held Function Type as its closed signature, and the step it resumes at.
    private record struct StoredFrame(BoundType Type, bool Held)
    {
        internal int Step { get; set; }
    }

    private ref struct StoredOrigins
    {
        private readonly Binding binding;
        private readonly ref UseScope use;
        private readonly CallableInstance comparison;
        private readonly uint query;
        private StoredFrame[] frames;
        private int depth;

        internal StoredOrigins(Binding binding, BoundType type, ref UseScope use, scoped in CallableInstance comparison)
        {
            this.binding = binding;
            this.use = ref use;
            this.comparison = comparison;
            this.query = binding.visitedParts.Begin(binding.storageVersion);
            this.frames = binding.storedFrames.Rent(16);
            this.Enter(type, held: false);
        }

        public StoredOrigin Current { readonly get; private set; }

        public readonly StoredOrigins GetEnumerator() => this;

        public bool MoveNext()
        {
            while (this.depth > 0)
            {
                ref var frame = ref this.frames[this.depth - 1];
                var (type, held) = (frame.Type, frame.Held);
                var step = frame.Step++;
                if (step == 0)
                {
                    if (this.binding.StoredSlot(type, ref this.use, out var slot, this.comparison) is { } origin)
                    {
                        this.Current = new(type, origin, slot, held, this.depth == 1);
                        return true;
                    }

                    continue;
                }

                if (step == 1)
                {
                    if (this.binding.OwnedOrigin(type) is { } owned)
                    {
                        this.Current = new(type, owned, BorrowPattern.None, held, this.depth == 1);
                        if (type.Kind == BoundTypeKind.AssociatedProjection)
                        {
                            this.depth--; // The atom is the whole of it (PLAN G2264).
                        }

                        return true;
                    }

                    continue;
                }

                if (step == 2)
                {
                    if (IsTypeSlot(type))
                    {
                        this.Current = new(type, null, BorrowPattern.None, held, this.depth == 1);
                        return true;
                    }

                    continue;
                }

                var i = step - 3;
                if (i < type.OriginArguments.Count)
                {
                    this.Current = new(type, type.OriginArguments[i], BorrowPattern.None, held, this.depth == 1);
                    return true;
                }

                i -= type.OriginArguments.Count;
                if (i < PartCount(type))
                {
                    var part = Part(type, i);
                    if (FirstVisit(this.binding.visitedParts, part, this.query, held ? (byte)2 : (byte)1))
                    {
                        this.Enter(part, held); // The frame moves.
                    }

                    continue;
                }

                this.depth--;
            }

            return false;
        }

        public readonly void Dispose()
        {
            this.binding.visitedParts.End(this.query);
            this.binding.storedFrames.Return(this.frames, clearArray: true);
        }

        // Leaves out the parts of the Type of Current, whose stored slot is its one Origin of its own: a consumer's, between two items, at
        // most once per item (the frame that formed Current is the top until then).
        internal void SkipParts() => this.depth--;

        // A Type slot as a stored part: a Type parameter or a pair's target (an original pair is a layer, its target a part).
        private static bool IsTypeSlot(BoundType type) => type.Kind == BoundTypeKind.TargetProjection || (type.Kind == BoundTypeKind.Parameter && !TryPairLayer(type, out _, out _));

        // A stored part, a held Function Type as its closed signature (BU-73); one that carries no Origin and no Type slot adds none.
        private void Enter(BoundType type, bool held)
        {
            held |= type.Kind == BoundTypeKind.Function;
            type = this.binding.StoredSignature(type);
            if (!type.CarriesOriginOrSlot)
            {
                return;
            }

            if (this.depth == this.frames.Length)
            {
                // The top of the scratch: every walk a consumer began between items has returned its frames.
                var frames = this.frames;
                this.binding.storedFrames.Return(frames);
                this.frames = this.binding.storedFrames.Rent(2 * frames.Length);
                frames.AsSpan(0, this.depth).CopyTo(this.frames);
            }

            this.frames[this.depth++] = new(type, held);
        }
    }
}
