// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly ScratchBuffers<ulong> slotWordScratch = new();
    private ulong[] allSlotWords = [];

    // The words a set of `count` slots holds beyond its inline word (RentSlotSet's and AllSlots').
    private static int TailWords(int count) => count > 64 ? ((count - 1) >> 6) : 0;

    // An empty set that is not returned: only one of more than 64 slots allocates.
    private static SlotSet NewSlotSet(int count)
    {
        var words = TailWords(count);
        return new(words == 0 ? [] : new ulong[words], words);
    }

    // Most calls fit in the inline word. Larger declarations borrow only the additional words;
    // scratch lifetime follows candidate nesting, not a language limit; the one shared form is AllSlots' read-only all-ones words.
    private SlotSet RentSlotSet(int count)
    {
        var words = TailWords(count);
        var tail = this.slotWordScratch.Rent(words);
        tail.AsSpan(0, words).Clear();
        return new(tail, words);
    }

    private void ReturnSlotSet(SlotSet set) => this.slotWordScratch.Return(set.Tail);

    // Every slot below `count` (a declaration's CallSlotCount), read-only: an all-ones inline word and Binding's one tail of all-ones
    // words, grown to the largest count and never written otherwise, so an Add, Remove or Clear on it would write the shared words.
    // Both cover the slots up to the end of their last word; MentionsSlots reads only IsEmpty and the slots the declaration owns, each
    // below `count`.
    private SlotSet AllSlots(int count)
    {
        var words = TailWords(count);
        if (this.allSlotWords.Length < words)
        {
            this.allSlotWords = new ulong[words];
            Array.Fill(this.allSlotWords, ulong.MaxValue);
        }

        return SlotSet.All(this.allSlotWords, words, count);
    }

    // J2 (SlotSolution.OpenWaited, OpenWaitedSlots): the waited positions of a candidate (CollectPositionNames): a position opens when
    // it is waiting and not blocked, a Type slot only where evidence names it covariantly too. Returned in reverse rent order.
    private readonly record struct WaitedNames(SlotSet Waiting, SlotSet Covariant, SlotSet Blocked)
    {
        internal bool Opens(int index) => this.Waiting.Contains(index) && !this.Blocked.Contains(index);

        internal bool OpensSlot(int slot) => this.Opens(slot) && this.Covariant.Contains(slot);

        internal void Return(Binding binding)
        {
            binding.ReturnSlotSet(this.Blocked);
            binding.ReturnSlotSet(this.Covariant);
            binding.ReturnSlotSet(this.Waiting);
        }
    }

    private struct SlotSet(ulong[] tail, int words)
    {
        private ulong head;
        private int count;

        internal readonly ulong[] Tail => tail;

        internal readonly bool IsEmpty => this.count == 0;

        // AllSlots' form: the inline word and the tail's `words` words all ones; exact below `count` (IsEmpty, Contains).
        internal static SlotSet All(ulong[] ones, int words, int count) => new(ones, words) { head = ulong.MaxValue, count = count };

        internal readonly bool Contains(int slot)
            => slot >= 0 && (slot < 64 ? (this.head & (1UL << slot)) != 0 :
                ((slot >> 6) - 1) < words && (tail[(slot >> 6) - 1] & (1UL << (slot & 63))) != 0);

        internal void Add(int slot)
        {
            if (this.Contains(slot))
            {
                return;
            }

            if (slot < 64)
            {
                this.head |= 1UL << slot;
            }
            else
            {
                tail[(slot >> 6) - 1] |= 1UL << (slot & 63);
            }

            this.count++;
        }

        internal void Remove(int slot)
        {
            if (!this.Contains(slot))
            {
                return;
            }

            if (slot < 64)
            {
                this.head &= ~(1UL << slot);
            }
            else
            {
                tail[(slot >> 6) - 1] &= ~(1UL << (slot & 63));
            }

            this.count--;
        }

        internal void Clear()
        {
            this.head = 0;
            this.count = 0;
            tail.AsSpan(0, words).Clear();
        }

        internal readonly int First()
        {
            if (this.head != 0)
            {
                return BitOperations.TrailingZeroCount(this.head);
            }

            for (var i = 0; i < words; i++)
            {
                if (tail[i] != 0)
                {
                    return ((i + 1) << 6) + BitOperations.TrailingZeroCount(tail[i]);
                }
            }

            return -1;
        }
    }
}
