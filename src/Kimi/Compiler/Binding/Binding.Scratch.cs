// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly ScratchBuffers<BoundType?> typeScratch = new();
    private readonly ScratchBuffers<BoundOrigin> originScratch = new();
    private readonly ScratchBuffers<int> indexScratch = new();
    private readonly ScratchBuffers<bool> flagScratch = new();
    private readonly ScratchBuffers<PairCase> caseScratch = new();

    // The region solver's per-call scratch (PLAN G2214, G2220): one RegionScratch per open renting call, created only beyond the deepest
    // earlier rent, kept across calls and runs and emptied at its rent. Every per-call scratch of the region solver is rented here and
    // returned in reverse renting order; whatever a call opens rents above it, so no set is passed down.
    private readonly List<RegionScratch> regionScratch = new();
    private int regionScratchDepth;

    // Nullability describes the caller's view: argument inference leaves holes, while Type
    // construction fills every slot before publishing a span. Both share the same stack.
    private BoundType[] RentTypes(int count) => (BoundType[])(object)this.typeScratch.Rent(count);

    // The region solver's next set (above), emptied; each rent is followed at once by `try`, whose `finally` returns it.
    private RegionScratch RentRegionScratch()
    {
        if (this.regionScratchDepth == this.regionScratch.Count)
        {
            this.regionScratch.Add(new());
        }

        var scratch = this.regionScratch[this.regionScratchDepth++];
        scratch.Clear();
        return scratch;
    }

    // Returns `scratch`, the last set rented; a return out of that order is a broken contract in every configuration (ScratchBuffers').
    private void ReturnRegionScratch(RegionScratch scratch)
    {
        if (!ReferenceEquals(this.regionScratch[--this.regionScratchDepth], scratch))
        {
            throw new InvalidOperationException("Scratch must be returned in nested order.");
        }
    }

    /// <summary>Binding-owned nested scratch, independent of other compilations' pool traffic: arrays of a count known at the rent
    /// (ScratchBuffers) and the region solver's sets (RegionScratch), whose collections grow during the call. Both return in reverse
    /// renting order; a return out of that order is a broken contract in every configuration.</summary>
    private sealed class ScratchBuffers<T>
    {
        private readonly List<Buffer> buffers = new();
        private int depth;

        internal int RetainedCapacity
        {
            get
            {
                var count = 0;
                foreach (var buffer in this.buffers)
                {
                    count += buffer.Values.Length;
                }

                return count;
            }
        }

        internal T[] Rent(int count)
        {
            if (count == 0)
            {
                return [];
            }

            if (this.depth == this.buffers.Count)
            {
                this.buffers.Add(new(new T[Math.Max(16, count)], count));
            }

            var buffer = this.buffers[this.depth];
            if (buffer.Values.Length < count)
            {
                buffer = new(new T[Math.Max(count, buffer.Values.Length * 2)], count);
            }

            buffer.Used = count;
            this.buffers[this.depth++] = buffer;
            return buffer.Values;
        }

        internal void Return(T[] values, bool clearArray = false)
        {
            if (values.Length == 0)
            {
                return;
            }

            var buffer = this.buffers[--this.depth];
            if (!ReferenceEquals(buffer.Values, values))
            {
                throw new InvalidOperationException("Scratch must be returned in nested order.");
            }

            if (clearArray)
            {
                Array.Clear(values, 0, buffer.Used);
            }
        }

        private record struct Buffer(T[] Values, int Used);
    }

    // A set of the region solver's scratch (above): Nodes, Open, Path and Index, the binders walk's (RegionBinders); Work, the call's
    // Origins (the walk's edges, a fill's work list, Choices' operand's own ends); Sets, GatheredEnds' linked sets; Reads, the
    // entries a call has read (EntriesInTurn's regions by joined Condition; PathRegions' by the case asked); Atoms, Own, Met and Choices, Choices' ends as sets of the
    // numbers Index gives: each atom with its own ends' range of Own, the ends met, the ends still to read, the next one last; Apart,
    // Joined's proofs by the atoms' numbers; Placed, of a call's regions, the covariant places of its inputs and the contravariant ones of its result (PlaceBelow).
    // In AddBodyRelations' ways, Work holds the Origins entered, Open each one's way (Down or Up)
    // and Index the ways each was entered on.
    private sealed class RegionScratch
    {
        internal List<BinderNode> Nodes { get; } = new();

        internal List<BoundOrigin> Work { get; } = new();

        internal List<int> Open { get; } = new();

        internal List<int> Path { get; } = new();

        internal Dictionary<BoundOrigin, int> Index { get; } = new();

        internal Dictionary<BoundOrigin, RegionRow> Placed { get; } = new();

        internal HashSet<int> Sets { get; } = new();

        internal HashSet<RegionEntry> Reads { get; } = new();

        internal List<(BoundOrigin Atom, int Start, int End)> Atoms { get; } = new();

        internal List<OrdinalSet> Own { get; } = new();

        internal List<OrdinalSet> Met { get; } = new();

        internal List<OrdinalSet> Choices { get; } = new();

        internal Dictionary<(int Longer, int Shorter), bool> Apart { get; } = new();

        internal Dictionary<BoundOrigin, bool> Outlived { get; } = new(ReferenceEqualityComparer.Instance);

        internal void Clear()
        {
            this.Nodes.Clear();
            this.Work.Clear();
            this.Open.Clear();
            this.Path.Clear();
            this.Index.Clear();
            this.Placed.Clear();
            this.Sets.Clear();
            this.Reads.Clear();
            this.Atoms.Clear();
            this.Own.Clear();
            this.Met.Clear();
            this.Choices.Clear();
            this.Apart.Clear();
            this.Outlived.Clear();
        }
    }
}
