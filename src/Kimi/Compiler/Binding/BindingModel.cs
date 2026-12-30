// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns Binding's result vocabulary, symbols and published pair-binder contracts, the borrow pattern (BorrowPattern) among them.
// Input: declaration and body Binding decisions. Output: semantic results, admitted Semantics cases and their borrow patterns.
// A symbol or pair binder has one meaning shared by all readers; vocabularies remain closed.
// Must not embed MIR state or make downstream phases repeat Binding decisions.

using System.Diagnostics;
using System.Numerics;
using Kimi.Compiler.Parsing;
using Kimi.Compiler.Target;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1402 // Binding contracts share their vocabulary.
#pragma warning disable CS1591 // Enum members are described by their names.

/// <summary>Describes one node's semantic result, independently of its descendants.</summary>
public enum BindingState : byte
{
    Unvisited,
    Resolved,
    Unresolved,
    Invalid,
}

/// <summary>Selects whether missing information is provisional or subject to final checking.</summary>
public enum BindingMode : byte
{
    Provisional,
    Final,
}

/// <summary>Classifies a declaration independently of its syntax spelling.</summary>
public enum BindingSymbolKind : byte
{
    Container,
    Type,
    Function,
    Property,
    Local,
    Parameter,
    TypeParameter,
    SemanticsTarget,
    SemanticsParameter,
    LengthParameter,
    AssociatedType,
    Storage,
    PropertyAccessor,
    EnumCase,
    PatternCandidate,
    Capture,
}

/// <summary>Classifies normalized semantic types.</summary>
public enum BoundTypeKind : byte
{
    Primitive,
    Nominal,
    Parameter,
    Semantics,
    Tuple,
    Function,
    FixedArray,
    Constructed,
    TargetProjection,
    SemanticsApplication,
    SemanticsAdaptation,
    AssociatedProjection,
    Slice,
    Range,
    Closure,
    Array,
    Dictionary,
    FunctionItem,

    // DECISIONS BU-240 (temporary, removed with BU-240's representation (R); the owner's O-428 (a), G812 ruling 143): the canonical case's Type
    // (its one component) at a position a split binding decides, formed only by a split call's completion (Binding.OpenForm); every
    // check that reads it rests, as rule W's failed part does. Never a node's published Type (the split call's completion unmarks what
    // it publishes, CompleteOnSplit; the HIR publisher lists one that holds it as Broken, InternalInvariant_Kd).
    Open,

    // PLAN G924 AF-3b v3-A (the owner's O-499 (a)): an open atom, the slot Symbol of the candidate at owner level Length, which no
    // evidence binds at an open position (Binding.OpenSlots: OpenType forms it, TyCtxt.OpenSlot interns it). No components, no Origin;
    // never a Parameter: identical only to itself, and nothing binds it. Never a node's published Type (the HIR publisher's Broken check).
    OpenSlot,

    // SPEC 8.2.3 Projections, 8.3.3 Limits, 23.1.2 (the owner's O-690 (a) and O-691 (a); DECISIONS R7-M275): a projection unresolved
    // on a reached limit's record, SPEC 8.2.3's abstract Type "an unresolved projection". Its one component is the projection as its query
    // met it, BoundType.Rest the record's node. Formed only by ContractTypeCore where its query leaves the projection resting on a Resource
    // record (TyCtxt.Rested; a Language rest stays the projection, with its column entry), and read as that projection on re-formation, so
    // it never nests. Read per Type (Binding.RestOf) and per part (its kind); never a published Type (TyCtxt.Unrested's four publishers,
    // the HIR publisher's Broken check) and never lowered: its record rejects the program at Bind. After them, so the order of the other
    // kinds (ClassKey's Order) does not move.
    RestedProjection,

    // SPEC 15.6 (PLAN G4072): a raw layer in what a declaration keeps by a projection (DeclarationSchema.Kept), whose pointee, its one component, counts as
    // what a Field writes there, while a raw layer in a Type argument shows nothing. Formed only by Binding.KeptPart, for the walks of Binding.Positions, and never given out.
    KeptPointer,
}

/// <summary>How an explicit capture entry initializes its environment binding, as <c>let x = x</c> or <c>let x = x@op</c> would (SPEC 7.7.2).</summary>
internal enum CaptureAcquisition : byte
{
    /// <summary>A bare entry of a proven-Copy binding.</summary>
    Copy,

    /// <summary><c>x@move</c>: the binding is transferred, even when Copy.</summary>
    Move,

    /// <summary>A bare entry of a binding storing <c>uniq/T</c> or <c>objuniq/T</c>: a Reborrow in the same Semantics.</summary>
    Reborrow,

    /// <summary>A bare entry of a binding storing a pair layer whose every admitted case Copies or Reborrows (SPEC 8.14): each case
    /// run and instance acquires it as the binding's case Type does, a Reborrow for an exclusive reference and a Copy otherwise
    /// (SPEC 8.15).</summary>
    Bare,

    /// <summary><c>x@ref</c>: a shared borrow of the outer binding's slot.</summary>
    SharedSlotBorrow,

    /// <summary><c>x@uniq</c>: an exclusive borrow of the outer binding's slot.</summary>
    ExclusiveSlotBorrow,
}

/// <summary>The pair binders in scope that are borrows in a Semantics case (SPEC 8.15.2, 8.1.2), and those that are neither a borrow nor <c>owner</c>, by
/// <see cref="PairBinder"/>'s one numbering (<see cref="PairBinder.Bit"/>, <see cref="PairBinder.Other"/>: a binder's rank among those that mix in their declaring
/// scopes, one for both). Read as a case (<see cref="IsCase"/>): the Semantics cases with exactly these numbers, which have one region graph. Read as a Condition (SPEC 15.6.5; a bound's, a row's, a premise edge's): every case whose pattern
/// contains it (<see cref="PresentIn"/>), so <see cref="None"/> is every case. A third reading has the same bits and another test: a set of
/// binders each of which is its own weakest case (<c>Binding.PositionCases.Binders</c>), never passed to <see cref="PresentIn"/>; its test is
/// "some binder a borrow", <c>!(set &amp; borrows).IsNone</c>, its walk by <see cref="Lowest"/>.</summary>
/// <remarks>The one representation of a borrow pattern in Binding and MIR. A request never names non-borrows: the one complement is LocalRegions' cycle-walk
/// key (<c>All.Less(cycleConditions)</c>), kept by RS-4b c2 (the owner's O-781 (A); M's rs-4b ruling 18) until u and the key count
/// VarEqual's Parent's Condition (PLAN G2198 removes it). It does not decide the whole-case numbering (<see cref="PairBinder.Case"/>), the
/// case bound, which patterns a judgment analyzes (<c>Binding.VaryingBinders</c>), whether a region exists in a case
/// (<c>Binding.RegionRow</c>, <c>PositionCases</c>) or which cases a closure stands for (its case set, the binders it fixes beside its
/// borrows, RS-6b; F less B, a set of non-borrows, is stated only inside such a set).</remarks>
internal readonly record struct BorrowPattern
{
    private readonly ulong borrows; // Bit n: the n-th binder is a borrow.
    private readonly ulong others; // Bit n: it is neither a borrow nor `owner`, so no case has both.

    private BorrowPattern(ulong borrows, ulong others) => (this.borrows, this.others) = (borrows, others);

    /// <summary>Gets the pattern with no borrow; as a Condition, every case.</summary>
    internal static BorrowPattern None => default;

    /// <summary>Gets the pattern with every pair binder a borrow; as a Condition, a slot whose binder has no number
    /// (<see cref="PairBinder.Bit"/>), present only in <see cref="All"/>.</summary>
    internal static BorrowPattern All => new(ulong.MaxValue, ulong.MaxValue);

    /// <summary>Gets a value indicating whether the pattern has no borrow.</summary>
    internal bool IsNone => (this.borrows | this.others) == 0;

    /// <summary>Gets a value indicating whether some Semantics case has it: none has both numbers of one binder.</summary>
    internal bool IsCase => (this.borrows & this.others) == 0;

    /// <summary>Gets a value indicating whether the cases within it (<see cref="Next"/>'s) are at most <see cref="PairBinder.CaseBound"/>: a binder with both
    /// numbers in it has three, any other two.</summary>
    internal bool WithinCaseBound
        => Math.ScaleB(Math.Pow(3, BitOperations.PopCount(this.borrows & this.others)), BitOperations.PopCount(this.borrows ^ this.others)) <= PairBinder.CaseBound;

    /// <summary>Gets the pattern of its lowest number alone; <see cref="None"/> for <see cref="None"/>.</summary>
    internal BorrowPattern Lowest => this.borrows != 0 ? new(this.borrows & (~this.borrows + 1), 0) : new(0, this.others & (~this.others + 1));

    /// <summary>Joins two patterns: a Condition under another, or a case with a Condition.</summary>
    /// <param name="a">A pattern.</param>
    /// <param name="b">Another.</param>
    /// <returns>The binders of either.</returns>
    public static BorrowPattern operator |(BorrowPattern a, BorrowPattern b) => new(a.borrows | b.borrows, a.others | b.others);

    /// <summary>Gets the borrows two patterns share.</summary>
    /// <param name="a">A pattern.</param>
    /// <param name="b">Another.</param>
    /// <returns>The binders of both.</returns>
    public static BorrowPattern operator &(BorrowPattern a, BorrowPattern b) => new(a.borrows & b.borrows, a.others & b.others);

    /// <summary>Gets the pattern of one binder, the one way a binder's bit is formed; called only by <c>Binding.PairBinders</c>' count,
    /// which writes <see cref="PairBinder.Bit"/>.</summary>
    /// <param name="binder">The binder's number, 0 to 63 (a larger one wraps: the count gives no number from 64 on).</param>
    /// <returns>The pattern.</returns>
    internal static BorrowPattern Of(int binder) => new(1UL << binder, 0);

    /// <summary>Gets the pattern of one binder that is neither a borrow nor <c>owner</c>, the other number that <c>Binding.PairBinders</c>' count forms
    /// (<see cref="PairBinder.Other"/>).</summary>
    /// <param name="binder">The binder's number, 0 to 63.</param>
    /// <returns>The pattern.</returns>
    internal static BorrowPattern OtherOf(int binder) => new(0, 1UL << binder);

    /// <summary>Tests the Condition in a case, the one presence test: every binder it names is a borrow there.</summary>
    /// <param name="case">The case's borrows, or another Condition (whose up-set this one's then contains).</param>
    /// <returns>Whether it is present.</returns>
    internal bool PresentIn(BorrowPattern @case) => this.Less(@case).IsNone;

    /// <summary>Gets its binders outside another pattern.</summary>
    /// <param name="other">The other pattern.</param>
    /// <returns>The binders of this one only.</returns>
    internal BorrowPattern Less(BorrowPattern other) => new(this.borrows & ~other.borrows, this.others & ~other.others);

    /// <summary>Gets its binders' numbers, both of each: which cases stand above a case turns on the one that it has as on the other.</summary>
    internal BorrowPattern Whole => new(this.borrows | this.others, this.borrows | this.others);

    /// <summary>Gets what of <paramref name="numbers"/> a case with this pattern may have beside it: neither its own numbers nor the other number of a binder
    /// that it fixes.</summary>
    /// <param name="numbers">The numbers that vary.</param>
    /// <returns>The numbers left, which a walk (<see cref="Next"/>) joins with this pattern to cases alone.</returns>
    internal BorrowPattern Beside(BorrowPattern numbers) => numbers.Less(this.Whole);

    /// <summary>Gets the next Semantics case (<see cref="IsCase"/>) within <paramref name="within"/> in the one ascending order, from <see cref="None"/> to the
    /// last one, whose successor is <see cref="None"/> again; this pattern is one of them. The one place where cases are formed: every walk over them is by it
    /// or by <see cref="Before"/>, and none meets both numbers of a binder.</summary>
    /// <param name="within">The numbers that vary.</param>
    /// <returns>The successor.</returns>
    internal BorrowPattern Next(BorrowPattern within)
    {
        Debug.Assert(this.IsCase && this.Less(within).IsNone, "A walk over cases starts at one of them (InternalInvariant; SPEC 8.15.2).");
        var free = within.others & ~this.borrows;
        return this.others != free ? new(this.borrows, (this.others - free) & free) : new((this.borrows - within.borrows) & within.borrows, 0);
    }

    /// <summary>Gets the case before this one in <see cref="Next"/>'s order; for <see cref="None"/> the last one within <paramref name="within"/>, where each
    /// binder is a borrow, or the other where it has that number alone.</summary>
    /// <param name="within">The numbers that vary.</param>
    /// <returns>The predecessor.</returns>
    internal BorrowPattern Before(BorrowPattern within)
    {
        Debug.Assert(this.IsCase && this.Less(within).IsNone, "A walk over cases starts at one of them (InternalInvariant; SPEC 8.15.2).");
        var before = this.others != 0 ? this.borrows : (this.borrows - 1) & within.borrows;
        return new(before, (this.others - 1) & within.others & ~before);
    }
}

/// <summary>A set of Semantics cases (SPEC 8.1.2, 8.15.2, 15.3.6), numbered as its owner's body numbers its pair binders: those that have every number of
/// <see cref="Fixed"/> and none of <see cref="Absent"/>. The default is every case.</summary>
/// <remarks>The one representation of the cases that a bound, an entry, a relation or a premise holds in, that an obligation or a row is owed in, and that a request asks.
/// Input: numbers of one body (<c>Binding.InBody</c>), each half as its writer states it. It does not know which numbers the body has: an Absent formed from
/// every number and one formed from the body's are two spellings of one set, and so is an Absent with or without the other number of a binder that Fixed
/// names, which no case has beside it; so <c>==</c> and a key are equality of sets only between sets spelled alike, else finer. A Fixed with both numbers of a
/// binder is <see cref="In"/> no case, which <see cref="IsEmpty"/> does not say (PLAN G3216); <c>new(BorrowPattern.All)</c>, the relation of a binder without a
/// number, is one (<see cref="PairBinder.Bit"/>).
/// Must not: be taken apart to decide a presence (<see cref="In"/>, <see cref="StandsFrom"/>).</remarks>
internal readonly record struct RegionCases(BorrowPattern Fixed, BorrowPattern Absent = default)
{
    /// <summary>Gets the numbers that every case of the set has, its Condition.</summary>
    internal BorrowPattern Fixed { get; } = Fixed;

    /// <summary>Gets the numbers that no case of the set has.</summary>
    internal BorrowPattern Absent { get; } = Absent;

    /// <summary>Gets the set of every case.</summary>
    internal static RegionCases Every => default;

    /// <summary>Gets a value indicating whether the set is every case.</summary>
    internal bool IsEvery => this.Numbers.IsNone;

    /// <summary>Gets a value indicating whether no case is in the set, as one number would be both there and absent.</summary>
    internal bool IsEmpty => !(this.Fixed & this.Absent).IsNone;

    /// <summary>Gets the numbers that the set depends on.</summary>
    internal BorrowPattern Numbers => this.Fixed | this.Absent;

    /// <summary>Gets the cases that have, of <paramref name="numbers"/>, exactly those of a case, and all of the case.</summary>
    /// <param name="case">The case.</param>
    /// <param name="numbers">The numbers told apart.</param>
    /// <returns>The set; with every number, the case alone.</returns>
    internal static RegionCases Exact(BorrowPattern @case, BorrowPattern numbers) => new(@case, numbers.Less(@case));

    /// <summary>Removes the cases of <paramref name="other"/> from each set of <paramref name="sets"/> (SPEC 8.15.2), asked from the case <paramref name="from"/> on
    /// alone (the cases that have every number of it). A set becomes one for each part that is left there: without one of the numbers that the other needs,
    /// or with one that it excludes; one that shares no case with it stays whole. What a part says of a case without every number of <paramref name="from"/> means
    /// nothing: a needed number that <paramref name="from"/> has is not split off. From there on the parts share no case; their order is that of the recorded bounds.</summary>
    /// <param name="sets">The sets; those from <paramref name="first"/> on are replaced by their parts.</param>
    /// <param name="first">The first set.</param>
    /// <param name="other">The cases that go.</param>
    /// <param name="from">The least case asked, or every number at once (<c>Binding.EveryCase</c>), where the sets of every case stand together.</param>
    internal static void Except(List<RegionCases> sets, int first, RegionCases other, BorrowPattern from)
    {
        var count = sets.Count;
        for (var i = first; i < count; i++)
        {
            var part = sets[i];
            var both = part.And(other).And(new(from));
            if (both.IsEmpty || (from.IsCase && !both.Fixed.IsCase))
            {
                sets.Add(part);
                continue;
            }

            for (var needed = other.Fixed.Less(part.Fixed | from); !needed.IsNone; needed = needed.Less(needed.Lowest))
            {
                sets.Add(part.And(new(BorrowPattern.None, needed.Lowest)));
                part = part.And(new(needed.Lowest));
            }

            for (var excluded = (part.Fixed | from).Beside(other.Absent.Less(part.Absent)); !excluded.IsNone; excluded = excluded.Less(excluded.Lowest))
            {
                sets.Add(part.And(new(excluded.Lowest)));
                part = part.And(new(BorrowPattern.None, excluded.Lowest));
            }
        }

        sets.RemoveRange(first, count - first);
    }

    /// <summary>Tests a case, the one test of a presence.</summary>
    /// <param name="case">The case's numbers.</param>
    /// <returns>Whether the case is in the set.</returns>
    internal bool In(BorrowPattern @case) => this.Fixed.PresentIn(@case) && (@case & this.Absent).IsNone;

    /// <summary>Tests whether some case that has every number of <paramref name="case"/> is in the set.</summary>
    /// <param name="case">The case asked from.</param>
    /// <returns>Whether one is.</returns>
    internal bool StandsFrom(BorrowPattern @case) => !this.And(new(@case)).IsEmpty;

    /// <summary>Tests whether each case of the set, which is not empty, is one of another.</summary>
    /// <param name="other">The other set.</param>
    /// <returns>Whether each is.</returns>
    internal bool Within(RegionCases other) => this.And(other) == this;

    /// <summary>Gets the cases that are in both sets.</summary>
    /// <param name="other">The other set.</param>
    /// <returns>The set, which may be empty (<see cref="IsEmpty"/>).</returns>
    internal RegionCases And(RegionCases other) => new(this.Fixed | other.Fixed, this.Absent | other.Absent);

    /// <summary>Gets the numbers of <paramref name="numbers"/> that a case of the set may have beside <see cref="Fixed"/>, so neither one that it names nor the
    /// other number of a binder that Fixed names; a walk joins what it forms within them (<see cref="BorrowPattern.Next"/>) with <see cref="Fixed"/>.</summary>
    /// <param name="numbers">The numbers that vary.</param>
    /// <returns>The numbers left.</returns>
    internal BorrowPattern Beside(BorrowPattern numbers) => this.Fixed.Beside(numbers).Less(this.Absent);
}

/// <summary>A pair binder in scope of a body with its admitted set (SPEC 8.3); it is resolved into Semantics cases (SPEC 8.15) when
/// the admitted set lies within the Semantics for which the specification defines an operation per case.</summary>
/// <param name="Target">The pair's SemanticsTarget symbol, whose <c>WholeType</c> is <c>W</c>.</param>
/// <param name="Admitted">The admitted Semantics of the binder.</param>
/// <param name="Bit">The binder's number in every Condition and case (SPEC 8.1.2, 15.6.5, 8.15.2; DECISIONS R7-M348):
/// <c>Of(n)</c> for the n-th binder of its chain, outer first in slot order, whose admitted set in its own declaring scope mixes a borrow
/// with another Semantics (<see cref="MixesBorrow"/>); <see cref="BorrowPattern.All"/> for such a binder past the 64 numbers of a chain, Others included (no
/// number, the located limit of a definition with parts, <c>Binding.CheckCaseBound</c>); <see cref="BorrowPattern.None"/> for one that does
/// not mix there. Written by <c>Binding.PairBinders</c> alone; one scope for every reader, so an enclosing scope's numbers are a prefix of an
/// inner one's, and a requirement's premises scope lists its own binders after the conforming declaration's.</param>
/// <param name="Other">Its number in the cases where it is neither a borrow nor <c>owner</c> (<c>raw</c>, an object's), by the same rules, where its declared
/// set admits <c>owner</c> and such a one: <c>OtherOf(n)</c>, with the Bit's n, so that a pattern alone tells the two numbers of one binder.</param>
internal readonly record struct PairBinder(BindingSymbol Target, SemanticsMask Admitted, BorrowPattern Bit, BorrowPattern Other)
{
    /// <summary>Gets the numbers that it has.</summary>
    internal BorrowPattern Numbers => (this.Bit == BorrowPattern.All ? BorrowPattern.None : this.Bit) | (this.Other == BorrowPattern.All ? BorrowPattern.None : this.Other);

    /// <summary>Whether an admitted set has a Semantics that is neither a borrow nor <c>owner</c>.</summary>
    /// <param name="admitted">A binder's admitted set.</param>
    /// <returns>True when it admits one.</returns>
    internal static bool AdmitsOther(SemanticsMask admitted) => (admitted & ~(SemanticsMask.Borrow | SemanticsMask.Owner)) != 0;

    /// <summary>Gets the numbers that are absent in its <c>owner</c> case alone (SPEC 8.15.2), the one answer to "is it <c>owner</c>" that a row, a
    /// premise and a view read (<see cref="RegionCases.Absent"/>).</summary>
    /// <param name="admitted">Its admitted set where the relation is judged, which mixes <c>owner</c>.</param>
    /// <returns>The numbers; All where one of them is none.</returns>
    internal BorrowPattern NotOwner(SemanticsMask admitted)
        => ((admitted & SemanticsMask.Borrow) != 0 ? this.Bit : BorrowPattern.None) | (AdmitsOther(admitted) ? this.Other : BorrowPattern.None);

    /// <summary>The finite Semantics cases verified by the shared ownership engine, including object creation and acquisition
    /// (SPEC 8.14, 8.15, 13.6.2). Case substitution does not make an otherwise illegal pair-layer operation legal.</summary>
    internal const SemanticsMask Resolvable = SemanticsMask.All;

    /// <summary>The bound on the Semantics cases of one definition (SPEC 8.15, 23.1.1), a finite resource limit. Binding decides it once per
    /// definition before binding its parts (<c>Binding.CaseLimits</c>), so no body has more cases; MIR validates it.</summary>
    internal const int CaseBound = 64;

    /// <summary>Gets a value indicating whether the binder is analyzed once per admitted Semantics.</summary>
    internal bool Resolved => this.Admitted != SemanticsMask.None && (this.Admitted & ~Resolvable) == 0;

    /// <summary>Whether an admitted set mixes a borrow with another Semantics (SPEC 8.1.2, 15.6.5): its pair layer's outer-Origin slot
    /// exists only in its borrow cases, under the binder's bit (<c>Binding.PairSlotCondition</c>), so the binder varies the borrow patterns
    /// a judgment analyzes (<c>Binding.VaryingBinders</c>).</summary>
    /// <param name="admitted">A binder's admitted set.</param>
    /// <returns>True when it admits a borrow and another Semantics.</returns>
    internal static bool MixesBorrow(SemanticsMask admitted)
        => (admitted & SemanticsMask.Borrow) != 0 && (admitted & ~SemanticsMask.Borrow) != 0;

    /// <summary>Collects the pair binders in scope of a body (SPEC 8.15): those of its own declaration, of its containers and, for a
    /// Closure, an accessor or a static initializer, of the enclosing declarations, outer to inner in slot order, each with its admitted
    /// set; the MIR body's binders, which give its Semantics cases.</summary>
    /// <remarks>The Semantics cases component's published entry for a body's binders, which Mir/Build reads (COMPILER_ARCHITECTURE).</remarks>
    /// <param name="binding">The reader's Binding, whose pass bound the body.</param>
    /// <param name="body">The body's declaration.</param>
    /// <param name="binders">The caller-owned list to fill; it is cleared first.</param>
    internal static void Collect(Binding binding, Koto body, List<PairBinder> binders) => binding.PairBinders(body, binders);

    /// <summary>Counts the Semantics cases of a body without overflowing the resource counter (SPEC 8.15).</summary>
    /// <param name="binders">The body's pair binders and their admitted sets.</param>
    /// <returns>The product of the binders' admitted sets, saturated at the largest representable count; 0 when one admits none (SPEC
    /// 8.3.4: no case), read before any division; only Binding reads 0 (<c>CheckCaseBound</c>, a case adaptation's rows): it publishes no
    /// part of a definition with no case, so a published body's count, which MIR reads, is at least 1.</returns>
    internal static long CaseProduct(IReadOnlyList<PairBinder> binders)
    {
        var product = 1L;
        for (var i = 0; i < binders.Count; i++)
        {
            var count = BitOperations.PopCount((uint)binders[i].Admitted);
            if (count == 0)
            {
                return 0;
            }

            product = product > long.MaxValue / count ? long.MaxValue : product * count;
        }

        return product;
    }

    /// <summary>Decodes one Semantics case of a binder set (SPEC 8.15), the one numbering of cases that Binding's case masks and case
    /// enumeration, MIR's views (<c>MirCases.Select</c>) and every <c>case</c> fact read: case <paramref name="index"/> gives each resolved
    /// binder, outer to inner, one admitted Semantics, the last advancing fastest, each through its admitted set in SemanticsMask order.</summary>
    /// <param name="binders">The pair binders, outer to inner (<see cref="Collect"/>).</param>
    /// <param name="index">The case, below the product of the resolved binders' admitted sets.</param>
    /// <param name="assignment">Filled with the case of each resolved binder, in order; its length is their number.</param>
    internal static void Case(List<PairBinder> binders, long index, Span<PairCase> assignment)
    {
        for (int j = assignment.Length - 1, b = binders.Count - 1; b >= 0; b--)
        {
            if (!binders[b].Resolved)
            {
                continue;
            }

            var admitted = (uint)binders[b].Admitted;
            var size = BitOperations.PopCount(admitted);
            for (var digit = index % size; digit > 0; digit--)
            {
                admitted &= admitted - 1;
            }

            index /= size;
            assignment[j--] = new(binders[b].Target, (SemanticsKind)BitOperations.TrailingZeroCount(admitted)); // Mask bit i is SemanticsKind i.
        }
    }

    /// <summary>Gets the borrows of one Semantics case (SPEC 8.15.2), the one decoder of a whole case into its borrow pattern, which
    /// Binding's case enumeration and MIR's views read: an entry of Condition c is present in the case where <c>c.PresentIn</c> of it holds
    /// (G944). A binder with no number (<see cref="Bit"/> All) adds none: no number is never another binder's bit. Others: the binders that are neither
    /// a borrow nor <c>owner</c> there (<see cref="Other"/>), which MIR's views alone read.</summary>
    /// <param name="binders">The pair binders, outer to inner (<see cref="Collect"/>).</param>
    /// <param name="assignment">The case of each resolved binder, in order (<see cref="Case"/>); empty for no case.</param>
    /// <returns>The binders that are borrows in the case, and those that are neither one nor <c>owner</c>.</returns>
    internal static (BorrowPattern Borrows, BorrowPattern Others) Borrows(List<PairBinder> binders, ReadOnlySpan<PairCase> assignment)
    {
        var (borrows, others) = (BorrowPattern.None, BorrowPattern.None);
        for (int b = 0, j = 0; b < binders.Count && j < assignment.Length; b++)
        {
            if (binders[b].Resolved)
            {
                var semantics = assignment[j++].Semantics;
                borrows |= Binding.IsBorrow(semantics) && binders[b].Bit != BorrowPattern.All ? binders[b].Bit : BorrowPattern.None;
                others |= !Binding.IsBorrow(semantics) && semantics != SemanticsKind.Owner && binders[b].Other != BorrowPattern.All ? binders[b].Other : BorrowPattern.None;
            }
        }

        return (borrows, others);
    }
}

/// <summary>One Semantics case of a pair binder (SPEC 8.15): the Semantics its whole Type takes, and over which target.</summary>
/// <param name="Target">The pair's SemanticsTarget symbol.</param>
/// <param name="Semantics">The admitted Semantics of this case.</param>
/// <param name="Stored">The binder's direct target as the viewed body's premises make it (SPEC 8.2.3: <c>i32</c> under <c>T is i32</c>), so a case Type is
/// in the body's terms, as the Type of each Place, local and flow end is; written by <c>MirCases.Select</c>. Null in a case that views no body, whose target
/// is the declared one.</param>
internal readonly record struct PairCase(BindingSymbol Target, SemanticsKind Semantics, BoundType? Stored = null)
{
    /// <summary>Gets the case an assignment gives a binder (SPEC 8.15), or null where it assigns none.</summary>
    /// <param name="assignment">The case assignment, at most one case per binder.</param>
    /// <param name="target">The binder's SemanticsTarget symbol.</param>
    /// <returns>The binder's assigned case, or null.</returns>
    internal static PairCase? Of(ReadOnlySpan<PairCase> assignment, BindingSymbol target)
    {
        for (var i = 0; i < assignment.Length; i++)
        {
            if (ReferenceEquals(assignment[i].Target, target))
            {
                return assignment[i];
            }
        }

        return null;
    }

    /// <summary>Gets the Semantics cases a binder's pair layers are read in under a case assignment (SPEC 8.15.2): its assigned case,
    /// else its admitted set; the one reading of an assignment, which Binding and MirValidator read.</summary>
    /// <param name="assignment">The case assignment, at most one case per binder.</param>
    /// <param name="target">The binder's SemanticsTarget symbol.</param>
    /// <param name="admitted">The binder's admitted set, read where the assignment assigns it none.</param>
    /// <returns>The assigned case's mask, else <paramref name="admitted"/>.</returns>
    internal static SemanticsMask Cases(ReadOnlySpan<PairCase> assignment, BindingSymbol target, SemanticsMask admitted)
        => Of(assignment, target) is { } assigned ? assigned.Semantics.ToMask() : admitted;
}

// The analysis limits under BindingRequirement.AnalysisLimit (OQ1's one shared record AnalysisLimit_Kd; the owner's O-484 (3 ii); SPEC 8.3.3
// Limits): each a row of Binding.AnalysisLimitOf, its bound and the text naming it.
internal enum AnalysisBound : byte
{
    PremiseClosure,
    InferenceStates,
}

/// <summary>A stable in-memory declaration identity, shared by all resolved references.</summary>
public sealed class BindingSymbol
{
    // Two bits per DeclQueryKind in a uint: a seventeenth kind fails this constant's conversion at compile time.
    private const byte QueryRoom = (byte)(16 - DeclQueryKind.Count);

    // The declaration queries' states (Binding.DeclQuery), valid in the pass queryPass names.
    private uint queries;

    private uint queryPass;

    private BoundType? type;

    internal BindingSymbol(string name, BindingSymbolKind kind, Koto declaration, BindingScope scope)
    {
        this.Name = name;
        this.Kind = kind;
        this.Declaration = declaration;
        this.Scope = scope;
    }

    public string Name { get; }

    public BindingSymbolKind Kind { get; }

    public IntrinsicKind Intrinsic { get; internal init; }

    public Koto Declaration { get; }

    // SPEC 11.3, 11.6 (O-639 (e) A4-2): a stored custom accessor's `storage` denotes the Field itself, so its Type is its Property's, read
    // where that Type is published (its header's or its initializer's, Binding.BindPropertyHeader and the variable binding), never copied;
    // every other symbol's is its own.
    public BoundType? Type
    {
        get => this.Kind == BindingSymbolKind.Storage ? HirTables.Symbol(this.Declaration)?.Type : this.type;
        internal set => this.type = value;
    }

    public DeclarationSchema? Schema { get; internal set; }

    /// <summary>Gets effective requirement metadata for a Contract declaration.</summary>
    public BoundContract? Contract { get; internal set; }

    /// <summary>Gets retained Property operation contracts, when this is a Property.</summary>
    public BoundProperty? Property { get; internal set; }

    /// <summary>Gets the enum Case declaration and its shared payload syntax.</summary>
    public BoundEnumCase? EnumCase { get; internal set; }

    /// <summary>Gets the instance receiver's parameter slot, or -1 for ordinary/type functions.</summary>
    public int ReceiverIndex { get; internal set; } = -1;

    internal KimiDeclarationId? LibraryDeclaration { get; init; }

    // SPEC 22.5.1, IMPL 21.3.4: whether this library function's declaration carries `#CallerLocation`, set by the library's registration
    // on the original declaration's symbol only; a specialization has it through its original (TyCtxt.Original).
    internal bool CallerLocation { get; init; }

    // Plan 5.8, IMPL 21.3.4: how a call of this function is served, set where the symbol is made: a library declaration's
    // `#Intrinsic("Name")` (Fail with its code) by the library's registration on the original declaration's symbol, $abort's
    // Intrinsic, a built-in target's Shim (PrepareBuiltinTargets); otherwise Body.
    internal IntrinsicDisposition Definition { get; init; }

    internal List<BoundOrigin>? AggregateInputOrigins { get; set; }

    internal BoundType? WholeType { get; set; }

    // SPEC 8.1.2, 8.2.3 (PLAN G886): the abstract Type that a layer selector stands for, whose outer Semantics the layers that name it take
    // (TyCtxt.Selector, its one maker); null for every declared symbol, a pair's included, which is the selector of its own layers.
    internal BoundType? Selected { get; init; }

    // The generic parameter (a Contract's Self included) that a made selector's Type is rooted at (BoundType.AtomRoot), which has the slot and
    // the scope that the selector is read in; any other symbol is its own.
    internal BindingSymbol Root => this.Selected?.AtomRoot?.Symbol ?? this;

    // The stored shape of a struct or enum declaration, refilled by each pass.
    internal AdtDef? Adt { get; set; }

    // SPEC 8.4, 9.2: whether this symbol names a Contract: a Contract declaration or a bound reference to one, never a Contract's Self Type
    // parameter, which the Contract declares too.
    internal bool IsContract => this.Declaration is ContractKoto && this.SelfOf is null;

    // SPEC 8.1.1, 8.2.3, 9.1: whether this symbol is a generic input of its declaration: a Type parameter, a pair target or a Semantics
    // parameter. A Contract's Self Type parameter is none: it stands for the conforming Type, so a condition on it is an implementation
    // requirement checked at the conformance, never a reference input condition (SPEC 6.1.4, 8.7.1).
    internal bool IsGenericInput => this.Kind is BindingSymbolKind.TypeParameter or BindingSymbolKind.SemanticsTarget or BindingSymbolKind.SemanticsParameter && this.SelfOf is null;

    // SPEC 6.1.5, 8.4, 9.1: the declaration whose Self this symbol is: a Contract's dedicated Self Type parameter (the conforming-Type
    // binder), a struct's or enum's Self (Kind Type, the declaration with all its bindings); null for any other symbol.
    internal BindingSymbol? SelfOf { get; set; }

    // SPEC 6.1.5, 9.5: the Self this declaration's scope declares beside its formal parameters (BindingScope.Parameters), made once and
    // kept: a Contract's Self Type parameter (Binding.ContractSelfType), a struct's or enum's Self symbol (Binding.DeclareSelf).
    internal BindingSymbol? SelfSymbol { get; set; }

    // SPEC 6.1.5, 9.1: the declaration this selection names: a struct's or enum's Self names its declaration (SelfOf); every other symbol,
    // a Contract's Self (a binder, BU-150) among them, names itself. Read where a selection's declaration facts (its raw Type, Schema or
    // identity) are asked, never its Type as written (a Self symbol's Type is the declaration applied to its own parameters).
    internal BindingSymbol Named => this.SelfOf is { Declaration: not ContractKoto } declaration ? declaration : this;

    // SPEC 9.1, 9.7: the symbol's own generic arity, which a written argument list must match: a Type declaration's generic parameter
    // count (length slots included); none for a Self, which takes no Type arguments, and for every other symbol.
    internal int GenericArity => this.SelfOf is null && this.Declaration is DeclarationContainerKoto container ? container.GenericParameterNodes.Count : 0;

    internal BindingSymbol? Pair { get; set; }

    internal BindingScope Scope
    {
        get => this.Selected is null ? field : this.Root.Scope;
        set;
    }

    /// <summary>Gets or sets the executable body that declares this function or local, which EvaluatingBody returns for a function
    /// (SPEC 15.3.4; Binding.ExecutableBodies.cs): a Closure's evaluating body, which binds its header and captures, written by its header
    /// scope (ClosureHeaderScope) before any header binding; a named function's declaring body (DeclareFunction: a root function's is its
    /// module's top-level statements; none for a Type's member) and a local's, always a body (IndexNode), written by the index walk that
    /// declares it; no body for any other symbol. A local's declaration is formed in it whoever demands it (FormingBodyOf, the one reader
    /// for a local; PLAN G1369). MIR never reads it.</summary>
    internal ExecutableBody DeclaringBody { get; set; }

    internal SyntaxFormKoto? ConditionalDeclaration { get; set; }

    internal BindingSymbol? Next { get; set; }

    /// <summary>Gets or sets a declaration container's published closed-clause check (Binding.SourceStates): Unknown while pending or under check.</summary>
    internal ConstraintProof SourceState { get; set; }

    /// <summary>Gets or sets what <see cref="SourceState"/> rests on (an Unknown's limit, an Error's cause).</summary>
    internal ICheckCause? SourceCause { get; set; }

    /// <summary>Gets or sets the U fact an Unknown <see cref="SourceState"/> rests on, stored with it (design-r2 Amendment 4).</summary>
    internal Binding.CallableUnknown? SourceFact { get; set; }

    internal int Slot { get; set; }

    internal bool MutableCapture { get; set; }

    /// <summary>Gets or sets a value indicating whether a Pattern or iteration binding is a reference because its path is shared or exclusive (SPEC 15.1.6).</summary>
    internal bool BindsReference { get; set; }

    /// <summary>Gets or sets how a capture entry initializes its environment binding (SPEC 7.7.2).</summary>
    internal CaptureAcquisition CaptureAcquisition { get; set; }

    /// <summary>Gets or sets the struct or enum that declared <c>Self is not ObjectPayload</c> for this Type: itself or an ancestor (SPEC 8.7.3), or null when the Type may be an object payload.</summary>
    internal BindingSymbol? ObjectPayloadOptOut { get; set; }

    /// <summary>Gets or sets what leaves open which conformances this struct or enum declares (SPEC 8.3.2), or null: the missing name of the first clause that did not bind, else that clause, or the Contract declared there whose refinement failed.</summary>
    internal Koto? OpenConformance { get; set; }

    /// <summary>Gets a declaration query's state in a pass (Binding.DeclQuery).</summary>
    /// <param name="kind">The query's kind.</param>
    /// <param name="pass">The pass stamp.</param>
    /// <returns>The state, NotStarted when set in another pass.</returns>
    internal DeclState QueryState(DeclQueryKind kind, ulong pass) => Binding.Current(this.queryPass, (uint)pass) ? (DeclState)((this.queries >> ((int)kind * 2)) & 3) : DeclState.NotStarted;

    /// <summary>Gets a value indicating whether the declaration's query states are its library pass's, stamped Frozen by PLAN G949
    /// S1-1's freeze (Binding.DeclQuery's Frozen column); read only by Binding.DeclQuery and SignatureVerdict's per-use path
    /// (Binding.CheckSignatureTypeConstraints), which never completes a frozen verdict.</summary>
    internal bool QueriesFrozen => this.queryPass == Binding.Frozen32;

    /// <summary>Gets whether the declaration's query states were set in a pass, or never (PLAN G949 S1-1's freeze verifies it).</summary>
    /// <param name="pass">The pass stamp.</param>
    /// <returns>Whether no earlier pass set them.</returns>
    internal bool QueriesFrom(ulong pass) => this.queryPass == 0 || Binding.Current(this.queryPass, (uint)pass);

    /// <summary>Stamps the declaration's query states Frozen, kept as they are (PLAN G949 S1-1's freeze; Binding.DeclQuery only).</summary>
    internal void FreezeQueries() => this.queryPass = Binding.Frozen32;

    /// <summary>Sets a declaration query's state in a pass (Binding.DeclQuery only). A declaration of a frozen table (the library's,
    /// PLAN G949 S1-1) is never written: a Running or NotStarted write leaves its states, and a Done write is a broken contract (a library
    /// fact completed in a program pass), whether or not the freeze stamped the symbol (s11-design 3.1, rev. 1 N2).</summary>
    /// <param name="kind">The query's kind.</param>
    /// <param name="pass">The pass stamp.</param>
    /// <param name="state">The state.</param>
    internal void SetQueryState(DeclQueryKind kind, ulong pass, DeclState state)
    {
        if (this.Declaration.SyntaxOwner is { Frozen: true })
        {
            if (state is DeclState.Done or DeclState.Error)
            {
                throw new InvalidOperationException($"A program pass completed the {kind} query of the frozen library declaration `{this.Name}` (InternalInvariant; PLAN G949 S1-1).");
            }

            return;
        }

        if (!Binding.Current(this.queryPass, (uint)pass))
        {
            this.queries = 0;
            this.queryPass = (uint)pass;
        }

        var shift = (int)kind * 2;
        this.queries = (this.queries & ~(3u << shift)) | ((uint)state << shift);
    }
}

/// <summary>An immutable complete type; constructed types are interned within a compilation.</summary>
/// <remarks>Interning makes identity the type equality, so equality and hashing never walk the fields. TyCtxt makes every Type but the
/// static ones below: the interned ones (TyCtxt.Intern) and the parameter Types (TyCtxt.Parameter). Each carries the dense id its
/// maker gave it (DECISIONS BU-220), so the constructors are called only there; an ArchitectureRulesTest row reads the IL for it.</remarks>
public sealed class BoundType : IEquatable<BoundType?>
{
    // DECISIONS BU-220: the static Types hold the ids 1..StaticCount from one fixed list: Unit, Never, Boolean, the sixteen other
    // primitives in CreatePrimitives' order, Range, then the twelve wrapping Scalars; each compilation's TyCtxt numbers its own after them.
    internal const int StaticCount = 32;

    // The width in bits of isize and usize for every Compilation, with or without a target: the profile's (SPEC 22, O-79 (a); IMPL
    // 21.1.3; DECISIONS BU-130), from IrTarget's row for its triple, read once by Row; every reader of their width asks the Type (Width).
    // A target's own width is only the pointerWidth Condition's (SPEC 19.2). Declared before the static Types, whose rows read it.
    private static readonly int SizeWidth = IrTarget.Create(TargetTriple.Parse(TargetProfile.Windows.Target)).PointerWidth;

    private readonly NumericCategory numeric;
    private readonly byte width;

    // The integer Type whose representation a wrapping integer Scalar shares (SPEC 3.1.1); the Type itself otherwise.
    private readonly BoundType underlying;

    // The layer's stated Origin, one slot whose role the Semantics decides (DECISIONS BU-24): a raw layer's raw Origin (RawOrigin), any
    // other layer's Origin (Origin). Each role is read only through its getter.
    private readonly BoundOrigin? origin;

    // Whole-subtree summaries, computed once at construction (see the constructor).
    private readonly bool carriesOrigin;
    private readonly bool carriesRawOrigin;
    private readonly bool storesOrigin;
    private readonly bool storesWritten; // StoresOrigin without abstract Types' owned atoms: what RelatesOrigin reads.
    private readonly bool formsRelation;
    private readonly bool formsClause;
    private readonly bool carriesOriginOrSlot;
    private readonly bool containsParameter;
    private readonly BindingSymbol[] pairLayerBinders = [];
    private readonly bool containsFamily;
    private readonly bool containsNested;
    private readonly bool containsOpen;
    private readonly bool containsOpenSlot;
    private readonly bool containsRested;
    private readonly bool hasAbstractPart;
    private readonly BoundType? atomRoot;
    private readonly bool variesByInstance;
    private readonly ConstraintDependence namedInputs;
    private readonly bool namesAssociatedProjection;
    private readonly int height;

    internal BoundType(int id, string name, BoundTypeKind kind, BindingSymbol? symbol = null, SemanticsKind semantics = SemanticsKind.Owner, BoundType[]? components = null, long length = 0, BoundOrigin? origin = null, BoundOrigin[]? originArguments = null, BoundLength? lengthExpression = null, BoundLength?[]? lengthArguments = null, Subst? instanceContext = null, Koto? binder = null, BoundType? frame = null, Koto? rest = null)
    {
        this.Id = id;
        this.Name = name;
        this.Kind = kind;
        this.Binder = binder;
        this.Rest = rest;
        this.Symbol = symbol;
        this.Semantics = semantics;
        this.Components = components ?? [];
        this.Length = length;
        // DECISIONS BU-24: the slot's role is the layer's. Holder only in the raw role.
        if (!this.IsPointer && origin?.Kind is OriginKind.Holder)
        {
            throw new InvalidOperationException($"An Origin of kind {origin.Kind} is no Origin of a {semantics} layer.");
        }

        this.origin = origin;
        this.OriginArguments = originArguments ?? [];
        this.LengthExpression = lengthExpression;
        this.LengthArguments = lengthArguments ?? [];
        this.InstanceContext = instanceContext;
        (this.numeric, this.width) = kind == BoundTypeKind.Primitive ? Row(name) : default;
        this.underlying = this;

        // Components are complete before interning, so these summaries are exact and never revisited.
        var raw = this.IsPointer && origin is not null;
        var found = (origin is not null && !raw) || originArguments is { Length: > 0 };
        var slot = found || raw || kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection;
        var parameter = kind is BoundTypeKind.Parameter or BoundTypeKind.SemanticsAdaptation;
        var original = kind == BoundTypeKind.Parameter && symbol?.Kind == BindingSymbolKind.SemanticsTarget;
        BindingSymbol[] pair = [];
        var written = found || original;
        var stores = written || kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection or BoundTypeKind.AssociatedProjection or BoundTypeKind.RestedProjection;
        var layer = (origin is not null && !raw) || original || kind is BoundTypeKind.SemanticsApplication or BoundTypeKind.SemanticsAdaptation;
        var relation = originArguments is { Length: > 0 } || (original && origin is not null); // `s{b}/T`: T is its symbol, no component.
        var clause = false;
        var abstractPart = this.IsAbstract;
        var subjectOnly = kind is BoundTypeKind.AssociatedProjection or BoundTypeKind.RestedProjection;
        var root = kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection ? this : null;
        var instance = lengthExpression is { IsConstant: false };
        var family = kind == BoundTypeKind.SemanticsAdaptation;
        var nested = kind == BoundTypeKind.Closure || (kind == BoundTypeKind.FunctionItem && symbol is { Scope.Owner: not DeclarationContainerKoto });
        var open = kind == BoundTypeKind.Open;
        var openSlot = kind == BoundTypeKind.OpenSlot || lengthExpression is { ContainsOpenSlot: true };
        var rested = kind == BoundTypeKind.RestedProjection;
        var height = instanceContext is null ? 0 : instanceContext.Height + 1;
        var perCall = this.Origin is { IsPerCall: true } || (originArguments is not null && Array.Exists(originArguments, static x => x is { IsPerCall: true })) ||
            instanceContext?.Any(static x => x.HoldsPerCall) == true;
        var varies = (kind == BoundTypeKind.Function && components is [{ carriesOrigin: true }, ..]) || instanceContext?.Any(static x => x.IdentityVaries) == true;
        var nesting = 0;
        for (var i = 0; components is not null && i < components.Length; i++)
        {
            perCall |= components[i].HoldsPerCall;
            varies |= components[i].IdentityVaries;
            nesting = Math.Max(nesting, components[i].Nesting);
            found |= components[i].carriesOrigin;
            raw |= components[i].carriesRawOrigin;
            stores |= components[i].storesOrigin;
            written |= components[i].storesWritten;
            relation |= components[i].formsRelation || (layer && components[i].storesOrigin);
            clause |= components[i].formsClause;
            slot |= components[i].carriesOriginOrSlot;
            parameter |= components[i].containsParameter;
            pair = MergeBinders(pair, components[i].pairLayerBinders);
            family |= components[i].containsFamily;
            nested |= components[i].containsNested;
            open |= components[i].containsOpen;
            openSlot |= components[i].containsOpenSlot;
            rested |= components[i].containsRested;
            abstractPart |= components[i].hasAbstractPart;
            root ??= subjectOnly && i > 0 ? null : components[i].atomRoot;
            instance |= components[i].variesByInstance;
            height = Math.Max(height, components[i].height + 1);
        }

        // DECISIONS BU-60: a closure's context its own Type's instance holds (a Field initializer's, target the closure itself) is a part
        // of the Type, open when that instance is; it carries that instance's Origins (the held row, TyCtxt.HeldContext; O-560 (a)), which
        // no stored Type of the Closure holds (SPEC 3.2.1: a Closure stores only its captures, so `stores` reads none). `slot` summarizes
        // the parts as PartsOf reads them (R7-P7b-3), so it reads the held row, and also a context-less Closure's or Item's own frame
        // (`frame`, TyCtxt.OwnFrame), as NamedInputs does (below). No other summary reads the frame: it is the Type's own identity, not an
        // instance it is open in.
        if (instanceContext is { Declaring: { } held } && ReferenceEquals(instanceContext.Target, symbol))
        {
            found |= held.carriesOrigin;
            raw |= held.carriesRawOrigin;
            slot |= held.carriesOriginOrSlot;
            parameter |= held.containsParameter;
            pair = MergeBinders(pair, held.pairLayerBinders);
            family |= held.containsFamily;
            abstractPart |= held.hasAbstractPart;
            instance |= held.variesByInstance;
        }

        slot |= frame is { carriesOriginOrSlot: true };

        // SPEC 6.1.4 (DECISIONS BU-302): the inputs the Type names (NamedInputs), from the one per-part test over the Type and every part
        // PartsOf reads: its own Origin arguments and components, then its held row's (TyCtxt.HeldInstance's rule: the held instance, else
        // the own frame), whose own test is no part of this Type's.
        var inputs = Binding.IsContractSelf(this) ? ConstraintDependence.ContractSelf : ConstraintDependence.None;
        if ((kind == BoundTypeKind.Parameter && inputs == ConstraintDependence.None) ||
            kind is BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication or BoundTypeKind.SemanticsAdaptation ||
            lengthExpression is not null || this.Origin is { Kind: not OriginKind.Static })
        {
            inputs |= ConstraintDependence.Inputs;
        }

        var projection = kind == BoundTypeKind.AssociatedProjection;
        inputs |= PartInputs(this.OriginArguments, this.Components, ref projection);
        if ((TyCtxt.HeldType(this) ?? frame) is { } row)
        {
            inputs |= PartInputs(row.OriginArguments, row.Components, ref projection);
        }

        this.carriesOrigin = found;
        this.carriesRawOrigin = raw;
        this.storesOrigin = stores;
        this.storesWritten = written;
        this.formsRelation = relation;
        this.formsClause = clause || (stores && StatesClause(symbol?.Declaration as DeclarationContainerKoto));
        this.carriesOriginOrSlot = slot;
        foreach (var argument in this.LengthArguments)
        {
            parameter |= argument is { IsConstant: false };
            inputs |= argument is { IsConstant: false } ? ConstraintDependence.Inputs : ConstraintDependence.None;
            openSlot |= argument is { ContainsOpenSlot: true };
            instance |= argument is { IsConstant: false };
        }

        // R8-W2: a fixed array's interpolation-bound term over abstract value Types is an abstract part, open until its instance folds it.
        if (lengthExpression is { HasAbstractPart: true })
        {
            parameter = true;
            abstractPart = true;
        }

        this.containsParameter = parameter;
        this.pairLayerBinders = this.IsPairLayer && !Mentions(pair, symbol!) ? [symbol!, .. pair] : pair;
        this.containsFamily = family;
        this.containsNested = nested;
        this.containsOpen = open;
        this.containsOpenSlot = openSlot;
        this.containsRested = rested;
        this.hasAbstractPart = abstractPart;
        this.atomRoot = root;
        this.variesByInstance = instance || abstractPart;
        this.namedInputs = inputs;
        this.namesAssociatedProjection = projection;
        this.height = height;
        this.HoldsPerCall = perCall;
        this.IdentityVaries = varies;
        this.Nesting = nesting + (kind == BoundTypeKind.Function ? 1 : 0);
    }

    // SPEC 3.1.1: the wrapping integer Scalar Wrapping<T> over one integer Type, which keeps T's representation and
    // signedness. It is a Primitive by Core identity: no declaration, components or storage, and identity by reference.
    private BoundType(int id, string name, BoundType integer)
    {
        this.Id = id;
        this.Name = name;
        this.Kind = BoundTypeKind.Primitive;
        this.Semantics = SemanticsKind.Owner;
        this.Components = [];
        this.OriginArguments = [];
        this.numeric = integer.numeric;
        this.width = integer.width;
        this.underlying = integer;
    }

    private enum NumericCategory : byte
    {
        None,
        Signed,
        Unsigned,
        Float,
    }

    public static BoundType Unit { get; } = new(1, "()", BoundTypeKind.Primitive);

    public static BoundType Never { get; } = new(2, "Never", BoundTypeKind.Primitive);

    public static BoundType Boolean { get; } = new(3, "bool", BoundTypeKind.Primitive);

    /// <summary>Gets the canonical type name.</summary>
    public string Name { get; }

    public BoundTypeKind Kind { get; }

    public BindingSymbol? Symbol { get; }

    public SemanticsKind Semantics { get; }

    public IReadOnlyList<BoundType> Components { get; }

    public long Length { get; }

    public BoundLength? LengthExpression { get; }

    /// <summary>Gets the Origin of a borrow, handle, Slice, pair or Parameter layer; never a raw layer's (its <see cref="RawOrigin"/>).</summary>
    public BoundOrigin? Origin => this.IsPointer ? null : this.origin;

    public IReadOnlyList<BoundOrigin> OriginArguments { get; }

    /// <summary>Gets a value indicating whether this is one of the twelve integer Types (SPEC 3.1), which excludes the
    /// wrapping integer Types; positions, lengths, shift counts and PrimitiveInteger need exactly these.</summary>
    public bool IsInteger => this.numeric is NumericCategory.Signed or NumericCategory.Unsigned && !this.IsWrappingInteger;

    /// <summary>Gets a value indicating whether this is a wrapping integer Type <c>Wrapping&lt;T&gt;</c> (SPEC 3.1.1).</summary>
    public bool IsWrappingInteger => !ReferenceEquals(this.underlying, this);

    /// <summary>Gets a value indicating whether this is an integer or wrapping integer Type: the Types with the integer
    /// operators, integer literals and integer comparison (SPEC 13.3.1).</summary>
    public bool HasIntegerArithmetic => this.numeric is NumericCategory.Signed or NumericCategory.Unsigned;

    /// <summary>Gets a value indicating whether this is a numeric Type: integer, wrapping integer or floating-point.</summary>
    public bool IsNumeric => this.numeric != NumericCategory.None;

    internal static readonly Dictionary<string, BoundType> Primitives = CreatePrimitives();

    // Frequently requested primitives; they are the same instances as the Primitives entries.
    internal static readonly BoundType U8 = Primitives["u8"];
    internal static readonly BoundType I32 = Primitives["i32"];

    internal static readonly BoundType F32 = Primitives["f32"];
    internal static readonly BoundType F64 = Primitives["f64"];

    internal static readonly BoundType ISize = Primitives["isize"];
    internal static readonly BoundType USize = Primitives["usize"];

    internal static readonly BoundType Range = new(20, "Range", BoundTypeKind.Range); // After the sixteen primitives, 4..19.

    internal static readonly BoundType Char = Primitives["char"];

    internal static readonly BoundType String = Primitives["string"];

    /// <summary>The interned wrapping integer Scalar of each integer Type (SPEC 3.1.1), keyed by that integer Type.</summary>
    internal static readonly Dictionary<BoundType, BoundType> WrappingScalars = CreateWrappingScalars();

    /// <summary>Gets the wrapping integer Scalar over an integer Type.</summary>
    /// <param name="integer">One of the twelve integer Types.</param>
    /// <returns>The interned <c>Wrapping&lt;integer&gt;</c>.</returns>
    internal static BoundType WrappingOf(BoundType integer) => WrappingScalars[integer];

    // DECISIONS BU-220: the Type's dense id, a key only (equality stays identity): 1..StaticCount a static's, else the order in which its
    // compilation's TyCtxt made it, from StaticCount + 1; 0 is no Type.
    internal int Id { get; }

    // A closure an instance closed keeps that instance's substitution (SPEC 6.1.3, 8.1.3; DECISIONS R5-M36), interned and shared by the instance's
    // closures, even when none of its slots occupy capture storage; a Field initializer's keeps its Type's instance (TyCtxt.HeldType, BU-60).
    internal Subst? InstanceContext { get; }

    // SPEC 8.10, 15.3.4: a Function Type's per-call binder, the Function Type syntax that declares it, while it quantifies the outer
    // Origin of one of its own direct inputs; null where it quantifies none and on every other kind. An Input Origin of another
    // binder inside it is fixed, even at its own slot index. Part of the Type's identity (TyCtxt.Intern), kept by every rebuild.
    internal Koto? Binder { get; }

    // SPEC 8.2.3, 8.3.3 Limits, 23.1.2 (the owner's O-690 (a)): a rested projection's record node (BoundTypeKind.RestedProjection), the
    // record its readers rest on; null on every other kind. Part of the Type's identity (TyCtxt.Intern), kept by every rebuild.
    internal Koto? Rest { get; }

    // Function Item length bindings use declaration slots; Type slots are null. Components contain only actual Types.
    internal BoundLength?[] LengthArguments { get; } = [];

    /// <summary>Gets the Origin a raw layer states (SPEC 5.7; null: unstated); null on any other layer (DECISIONS BU-24).</summary>
    internal BoundOrigin? RawOrigin => this.IsPointer ? this.origin : null;

    /// <summary>Gets a value indicating whether this Type or any nested component carries an Origin (<see cref="Origin"/>).</summary>
    /// <remarks>Lets Origin-only traversals skip complete Origin-free subtrees in constant time.</remarks>
    internal bool CarriesOrigin => this.carriesOrigin;

    /// <summary>Gets a value indicating whether a raw layer of this subtree states an Origin (<see cref="RawOrigin"/>).</summary>
    internal bool CarriesRawOrigin => this.carriesRawOrigin;

    /// <summary>Gets a value indicating whether this subtree carries any written Origin, a raw layer's included: the gates that ask
    /// whether a use must instantiate, wait for or compare Origins at all read it (DECISIONS BU-24).</summary>
    internal bool CarriesAnyOrigin => this.carriesOrigin || this.carriesRawOrigin;

    /// <summary>Gets a value indicating whether this Type or any nested component stores an Origin in some Semantics case (SPEC 8.1.1,
    /// 15.3.7): a written Origin or Origin argument, the implicit outer Origin <c>o</c> of an original pair layer <c>s/T</c>, which no
    /// Type writes (<see cref="Binding.OuterOrigin"/>), or an abstract Type's owned atom (SPEC 15.2.3, 15.6.1; Binding.OwnedOrigin).</summary>
    /// <remarks>Gates the well-formedness walks, premises and obligations; inference, fits and Loans read only written Origins.</remarks>
    internal bool StoresOrigin => this.storesOrigin;

    /// <summary>Gets a value indicating whether the well-formedness of this Type or a nested component may relate two Origins (SPEC
    /// 15.6.1): it has an Origin argument, which its declaration's clauses may relate (15.3.3), or a layer with an outer Origin over a
    /// component that stores one (<see cref="StoresOrigin"/>, an abstract Type's owned atom included; SPEC 15.2.3), the target of an annotated
    /// original pair layer included (<c>s{b}/T</c>; SPEC 8.1.2). The formation of a Type
    /// without Origin arguments (<c>Z&lt;T&gt;</c>; O-757 (A)) alone gives none: the forming expression proves it.</summary>
    /// <remarks>Gates the walk of the Types a body infers: a binding's, one that a Closure carries, and the solution of a call's own Type slot
    /// (Binding.RequireSlotSolutions), and of the inputs whose premises a callable that the body hands on may store by (Binding.SupplyHanded, Owe).
    /// <c>ref/i32</c> and an <c>Option</c> or a Tuple of it relate nothing.</remarks>
    internal bool FormsRelation => this.formsRelation;

    /// <summary>Gets a value indicating whether the formation of this Type or a nested component proves a Constraint over an Origin that it stores (SPEC 8.2.3, 15.3.6).</summary>
    internal bool FormsClause => this.formsClause;

    // A clause of the declaration or of a Container around it, but one of Self, which the declaration gives and no formation proves.
    private static bool StatesClause(DeclarationContainerKoto? container)
        => container is { IsRoot: false } && (container.ConstraintNodes.Any(static x => !Binding.IsSelfConstraint(x)) || StatesClause(container.Parent as DeclarationContainerKoto));

    /// <summary>Gets a value indicating whether an Origin of this Type takes part in a relation: it stores a written one or a pair's
    /// <c>o</c> (SPEC 8.1.1; <see cref="StoresOrigin"/> without owned atoms) or carries a written one (<see cref="CarriesOrigin"/>). The
    /// one gate of a local's regions (SPEC 15.4.2) and of a call fit's relation (15.6.4; R7-P7b-2 A1).</summary>
    /// <remarks>An own row's carried Origin is a stored one, so on own rows it reads as that stored value.</remarks>
    internal bool RelatesOrigin => this.storesWritten || this.carriesOrigin;

    /// <summary>Gets a value indicating whether this Type's parts as PartsOf reads them (its own, and its held row: a held context's
    /// instance or its own frame, TyCtxt.OwnFrame) carry an Origin, a raw layer's included, a Type Parameter or a pair's target (SPEC
    /// 8.1.1).</summary>
    /// <remarks>Requirement accumulation only reads those two, so everything else is skippable.</remarks>
    internal bool CarriesOriginOrSlot => this.carriesOriginOrSlot;

    /// <summary>Gets a value indicating whether this subtree contains a Type parameter, which a Type-identity premise
    /// may substitute (SPEC 8.2).</summary>
    internal bool ContainsParameter => this.containsParameter;

    /// <summary>Gets the height of this Type as an interned term (DECISIONS BU-71): 0 for a leaf, else 1 + the greatest height of its
    /// children, the parts its identity holds as Types: its components and a Closure's whole context (<see cref="Subst.Height"/>).</summary>
    /// <remarks>SPEC-neutral: a measure of the term, which no language rule reads; the instance collector bounds Type growth by it (PLAN
    /// G332). Its children are not <see cref="ContainsParameter"/>'s, which reads only a held context's instance (BU-60).</remarks>
    internal int Height => this.height;

    /// <summary>Gets a value indicating whether an Origin of this Type, of a component or of a Type its context binds is per call
    /// (<see cref="BoundOrigin.IsPerCall"/>), which the runtime identity keeps (SPEC 3.3.1; <see cref="TyCtxt.Settled(BoundType)"/>).</summary>
    internal bool HoldsPerCall { get; }

    /// <summary>Gets a value indicating whether two runtime identities of this Type may meet at one shared handle (SPEC 3.8, 13.6.2): it, a
    /// component or a Type its context binds is a Function Type with an Origin in an input, which a subtype may have per call and a supertype
    /// fixed. Then an <c>rc</c> or <c>arc</c> handle names its object's structure, and the object's descriptor alone its Type.</summary>
    internal bool IdentityVaries { get; }

    /// <summary>Gets how many Function Types of this Type and its components stand in one another at most, by which a settled Function Type has its
    /// binder (<see cref="TyCtxt.Settled(BoundType)"/>).</summary>
    internal int Nesting { get; }

    /// <summary>Gets a value indicating whether this subtree contains a pair layer (SPEC 13.5.5): the original <c>s/T</c>, an
    /// annotated occurrence of it, an application <c>s/U</c> or an adaptation family (<see cref="IsPairLayer"/>); a Semantics case
    /// substitutes only such Types (SPEC 8.15).</summary>
    internal bool ContainsPairLayer => this.pairLayerBinders.Length != 0;

    /// <summary>Gets a value indicating whether the Type is an adaptation family (<c>p@s</c>, SemanticsAdaptation) or has one as a part, at
    /// any depth: a Type of which only a case has positions (<c>Binding.HeldCase</c>).</summary>
    internal bool ContainsFamily => this.containsFamily;

    /// <summary>Gets the pair binders this Type mentions (SPEC 8.15.2), each once by the symbol <see cref="PairCase.Target"/> names (a
    /// pair layer's binder: a SemanticsTarget Parameter's symbol, a SemanticsAdaptation's or SemanticsApplication's target, as
    /// <see cref="IsPairLayer"/> reads), over its components and a Closure's held context (DECISIONS BU-60), in first-occurrence order.
    /// Computed at construction, a component's array reused where it adds no binder; <c>[]</c> when none. A view's case Type of this Type
    /// depends only on the view's cases of these binders; a reading of a Type containing a nested definition, through its body-seen parts,
    /// may depend on any (TyCtxt.CasesOf).</summary>
    internal BindingSymbol[] PairLayerBinders => this.pairLayerBinders;

    /// <summary>Gets a value indicating whether this Type is itself a pair layer (SPEC 13.5.5: its outer Semantics is a pair binder),
    /// in each of its representations: the original <c>s/T</c> (a Parameter whose symbol is the pair's SemanticsTarget), an
    /// application <c>s/U</c> and an adaptation family <c>p@s</c> (SemanticsAdaptation).</summary>
    internal bool IsPairLayer => this.Kind is BoundTypeKind.SemanticsApplication or BoundTypeKind.SemanticsAdaptation ||
        (this.Kind == BoundTypeKind.Parameter && this.Symbol?.Kind == BindingSymbolKind.SemanticsTarget);

    // Whether this subtree may contain a nested definition's Type, which an instance closes (Binding.CloseNestedTypes; DECISIONS BU-60,
    // PLAN G846): a Closure Type, or the Item of a function that is no Container's member. A gate, a superset of the Items
    // TyCtxt.EnclosingDeclaration gives an enclosing declaration: a root function's Item passes it and the closing step leaves it as it is.
    internal bool ContainsNested => this.containsNested;

    // SPEC 15.2.3: whether this subtree may name an Origin of the body it stands in: one it carries, or one that a nested definition in it
    // names in its signature alone. A Closure's Type states only the atoms of enclosing Closures (ClosureType), so in a named function it
    // carries none of that function's. The gate of the readers that enter such a definition or judge what it names again: CarryPart,
    // JudgeCopiedCaptures, FixedAtoms and the three that owe a proof of Owned to the body's end (DecideErasure, CompleteFunctionItem,
    // RequireObjectErasure).
    internal bool MayNameOrigin => this.CarriesAnyOrigin || this.containsNested;

    // DECISIONS BU-240 (temporary with BoundTypeKind.Open): whether this subtree holds a position a split binding decides.
    internal bool ContainsOpen => this.containsOpen;

    // PLAN G924 AF-3b v3-A (Binding.OpenSlots): whether this subtree holds an open atom, of a Type or of a length (BoundLength.OpenSlot).
    internal bool ContainsOpenSlot => this.containsOpenSlot;

    // The owner's O-690 (a) (Binding.RestOf): whether this subtree holds a rested projection (BoundTypeKind.RestedProjection).
    internal bool ContainsRested => this.containsRested;

    /// <summary>Gets a value indicating whether this Type is a Scalar (SPEC 3.1): an integer or floating-point Core, bool, char or a
    /// wrapping integer Core (SPEC 3.1.1); no layer is followed. The one definition every phase reads: Binding, the MIR builder's
    /// recorded values, MirValidator's testRecordValue row and shutdown's question of a static's slot (MirTypes.PassesOver).</summary>
    internal bool IsScalar => ReferenceEquals(this, Boolean) || ReferenceEquals(this, Char) || this.IsNumeric;

    /// <summary>Gets a value indicating whether this is an integer or wrapping integer Type with a signed representation (SPEC 3.1;
    /// <c>Wrapping&lt;T&gt;</c> has T's, SPEC 3.1.1); false for every other Type.</summary>
    internal bool IsSigned => this.numeric == NumericCategory.Signed;

    /// <summary>Gets the width in bits of an integer or wrapping integer Type (SPEC 3.1's storage size; <c>Wrapping&lt;T&gt;</c> has T's,
    /// SPEC 3.1.1; <c>isize</c> and <c>usize</c> the profile's, <see cref="SizeWidth"/>); 0 for every other Type, among them
    /// a Type whose instance decides its width (SPEC 8.7.4).</summary>
    internal int Width => this.width;

    // Only an unsigned integer Type rejects unary minus; a wrapping integer Type has it for every argument (SPEC 13.3.1).
    internal bool IsUnsignedInteger => this.numeric == NumericCategory.Unsigned && !this.IsWrappingInteger;

    /// <summary>Gets the integer Type whose representation a wrapping integer Type shares, or this Type itself; its signedness and
    /// width are the Type's own, <see cref="IsSigned"/> and <see cref="Width"/>.</summary>
    internal BoundType Underlying => this.underlying;

    internal bool IsFloatingPoint => this.numeric == NumericCategory.Float;

    /// <summary>Gets a value indicating whether this Type stands for any complete Type of an instance: a Type parameter, a
    /// projection (a rested one included) or a dependent Semantics term.</summary>
    internal bool IsAbstract => this.Kind is BoundTypeKind.Parameter or BoundTypeKind.AssociatedProjection or BoundTypeKind.RestedProjection or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication or BoundTypeKind.SemanticsAdaptation;

    /// <summary>Gets a value indicating whether a proof alone decides this Type's built-in conformances and roles (SPEC 8.7.3): an
    /// abstract Type, by a premise, or a pair's own <c>s/T</c>, by its admitted set (one admitted Semantics gives its head, SPEC
    /// 8.2.3). The proof judges the admitted set; no reader of this property does.</summary>
    internal bool IsProofDecided => this.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection or BoundTypeKind.AssociatedProjection or BoundTypeKind.RestedProjection;

    /// <summary>Gets a value indicating whether this is SPEC 8.2.3's abstract Type, whose only evidence is a premise: a Type
    /// parameter, a pair target, a Contract's Self or an unresolved projection. A pair's own <c>s/T</c> is a pair application, not an
    /// abstract Type (Binding.TryPairLayer decomposes every Parameter whose symbol is a pair's).</summary>
    internal bool IsAbstractType => this.IsProofDecided && this is not { Kind: BoundTypeKind.Parameter, Symbol.Kind: BindingSymbolKind.SemanticsTarget };

    /// <summary>Gets a value indicating whether this Type is abstract or has an abstract part, whose Loans its Origins do not show.</summary>
    internal bool HasAbstractPart => this.hasAbstractPart;

    /// <summary>Gets the root of this Type's owned atom (Binding.OwnedOrigin; SPEC 15.2.3; DECISIONS R7-M423): this Type for a Type
    /// parameter, a pair target or a Contract's Self; a projection's subject's root (never its Contract reference's); else the first root
    /// among the Components in order; null where none is. Computed once at construction from the Components' roots, so a chain or a
    /// shared part is walked once per interned Type, never per reader.</summary>
    internal BoundType? AtomRoot => this.atomRoot;

    /// <summary>Gets a value indicating whether an instance may make this Type another (SPEC 8.15.1: a generic body holds for every Type,
    /// length and Origin binding): it has an abstract part (<see cref="HasAbstractPart"/>) or a length that a length parameter names, an
    /// array's or an Item's (SPEC 4.4), at any depth. Premises, projections and dispatch read HasAbstractPart: a premise changes only an
    /// abstract Type (an identity premise may make one a length form, `T is [N of i32]`, but none rewrites a length), and a Type whose only
    /// open term is a length is constructed, with its head's conformances (SPEC 4.4.1: only functions have length slots).
    /// Read where the code behind a call may know what the call does not (Binding.Fits, TyCtxt.ErasedCallee; PLAN G2295, G2615).</summary>
    internal bool VariesByInstance => this.variesByInstance;

    /// <summary>Gets the inputs this Type names (SPEC 6.1.4; DECISIONS BU-302) over its parts as Binding.PartsOf reads them, its held
    /// row's included: <see cref="ConstraintDependence.ContractSelf"/> for a Contract's Self; <see cref="ConstraintDependence.Inputs"/> for
    /// another Type parameter, a target projection, a Semantics application or adaptation, a length expression or non-constant length
    /// argument, and a non-static Origin. Computed once at construction; an associated projection is
    /// <see cref="NamesAssociatedProjection"/>'s.</summary>
    internal ConstraintDependence NamedInputs => this.namedInputs;

    /// <summary>Gets a value indicating whether this Type or a part Binding.PartsOf reads, its held row's included, is an associated
    /// projection: the input Binding.DependentType counts while that projection is unresolved.</summary>
    internal bool NamesAssociatedProjection => this.namesAssociatedProjection;

    /// <summary>Gets the static mode of an obj, rc or arc handle; null for any other Type.</summary>
    internal ObjectHandleMode? HandleMode => this is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc, Components.Count: 1 } ? new(this.Semantics) : null;

    /// <summary>Gets a value indicating whether this is an objref or objuniq borrow of an object.</summary>
    internal bool IsObjectBorrow => this is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.ObjRef or SemanticsKind.ObjUniq, Components.Count: 1 };

    /// <summary>Gets the referent of a safe value reference <c>ref/T</c> or <c>uniq/T</c> (SPEC 3.4), whatever the referent; null for
    /// any other Type, a raw pointer, an object borrow or a pair layer among them. The one test of a safe reference layer every phase
    /// reads; no further layer is followed.</summary>
    internal BoundType? SafeReferent => this is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref or SemanticsKind.Uniq, Components: [var referent] } ? referent : null;

    /// <summary>Gets a value indicating whether this is a raw pointer <c>raw/T</c> (SPEC 5.1: a Copy address value; null is its only
    /// literal), whatever the pointee; false for any other Type, a safe reference or an object borrow among them. The one test of a raw
    /// layer every phase reads; no further layer is followed.</summary>
    internal bool IsPointer => this is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Raw, Components.Count: 1 };

    /// <inheritdoc/>
    public bool Equals(BoundType? other) => ReferenceEquals(this, other);

    /// <inheritdoc/>
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    /// <summary>Gets the Type's diagnostic spelling (Binding.DiagnosticTypeName), which internal-invariant messages print; records
    /// name a Type through the diagnostics adapter.</summary>
    /// <returns>The spelling.</returns>
    public override string ToString() => Binding.DiagnosticTypeName(this);

    // SPEC 3.1's row of a numeric Core, the one table of its category and an integer Core's width in bits; isize and usize have the
    // profile's (SPEC 22; DECISIONS BU-130). A wrapping integer Type copies its argument's row (SPEC 3.1.1).
    private static (NumericCategory Numeric, byte Width) Row(string name) => name switch
    {
        "i8" => (NumericCategory.Signed, 8),
        "i16" => (NumericCategory.Signed, 16),
        "i32" => (NumericCategory.Signed, 32),
        "i64" => (NumericCategory.Signed, 64),
        "i128" => (NumericCategory.Signed, 128),
        "isize" => (NumericCategory.Signed, (byte)SizeWidth),
        "u8" => (NumericCategory.Unsigned, 8),
        "u16" => (NumericCategory.Unsigned, 16),
        "u32" => (NumericCategory.Unsigned, 32),
        "u64" => (NumericCategory.Unsigned, 64),
        "u128" => (NumericCategory.Unsigned, 128),
        "usize" => (NumericCategory.Unsigned, (byte)SizeWidth),
        "f32" or "f64" => (NumericCategory.Float, 0),
        _ => default,
    };

    private static Dictionary<string, BoundType> CreatePrimitives()
    {
        var result = new Dictionary<string, BoundType>(StringComparer.Ordinal)
        {
            ["()"] = Unit,
            ["bool"] = Boolean,
        };
        var id = Boolean.Id;
        foreach (var name in new[] { "char", "string", "i8", "i16", "i32", "i64", "i128", "isize", "u8", "u16", "u32", "u64", "u128", "usize", "f32", "f64" })
        {
            result.Add(name, new(++id, name, BoundTypeKind.Primitive));
        }

        return result;
    }

    private static Dictionary<BoundType, BoundType> CreateWrappingScalars()
    {
        var result = new Dictionary<BoundType, BoundType>(12);
        var id = Range.Id;
        foreach (var primitive in Primitives.Values)
        {
            if (primitive.IsInteger)
            {
                result.Add(primitive, new(++id, "Wrapping<" + primitive.Name + ">", primitive));
            }
        }

        return result;
    }

    // The pair binders of two subtrees, `into`'s first: either array where the other adds none, else one new array (PairLayerBinders).
    private static BindingSymbol[] MergeBinders(BindingSymbol[] into, BindingSymbol[] from)
    {
        if (into.Length == 0 || ReferenceEquals(into, from))
        {
            return from;
        }

        var added = 0;
        foreach (var binder in from)
        {
            added += Mentions(into, binder) ? 0 : 1;
        }

        if (added == 0)
        {
            return into;
        }

        var merged = new BindingSymbol[into.Length + added];
        into.CopyTo(merged, 0);
        var count = into.Length;
        foreach (var binder in from)
        {
            if (!Mentions(into, binder))
            {
                merged[count++] = binder;
            }
        }

        return merged;
    }

    private static bool Mentions(BindingSymbol[] binders, BindingSymbol binder)
    {
        foreach (var mentioned in binders)
        {
            if (ReferenceEquals(mentioned, binder))
            {
                return true;
            }
        }

        return false;
    }

    // The inputs one row of a Type's parts names (NamedInputs): a non-static Origin (an empty slot, a container reference's own Origin
    // slot Binding.FormReference leaves empty, names none), and each Type part's own NamedInputs.
    private static ConstraintDependence PartInputs(IReadOnlyList<BoundOrigin> origins, IReadOnlyList<BoundType> types, ref bool projection)
    {
        var found = ConstraintDependence.None;
        for (var i = 0; i < origins.Count; i++)
        {
            found |= origins[i] is { Kind: not OriginKind.Static } ? ConstraintDependence.Inputs : ConstraintDependence.None;
        }

        for (var i = 0; i < types.Count; i++)
        {
            found |= types[i].namedInputs;
            projection |= types[i].namesAssociatedProjection;
        }

        return found;
    }
}

// A scope's link (Parent, the Constraints object, ConformancePath, and what Lend changes) is written only through its setters, each
// counting a change in LinkVersion, which the view's serial reads (ContractSolver.ViewOf).
internal sealed class BindingScope(Koto owner)
{
    private readonly bool declares;
    private BindingScope? parent;
    private ConstraintEnvironment? constraints;
    private BoundConformancePath? conformancePath;
    private BindingScope? evaluatedPremises;
    private BindingScope? selectionView;
    private List<PremiseFailure>? failedCauses; // SPEC 23.1.2 (G2204): one cause per failed node read here (FailedCause)

    // A scope formed for `declaration`'s own premises (Declaration).
    internal BindingScope(Koto owner, Koto declaration)
        : this(owner)
    {
        this.Declaration = declaration;
        this.declares = true;
    }

    internal Koto Owner { get; private set => this.Link(ref field, value); } = owner;

    // SPEC 8.2.1, 8.3.3: the declaration whose premise closure the requests made in this scope extend, the one that reaches a limit of
    // that closure, published where the scope is formed, never found by a walk: a scope formed for a constrained declaration's own
    // premises names it (the two-argument constructor: a named function's, an accessor's, a Container's or a conditional conformance's
    // scope, Binding.Scopes; a function's implementation premises; the Type's for an overlap of two of its conformances, SPEC 8.9.2),
    // and every other scope extends its Parent's closure and takes its Parent's as it is linked: a block, an `if`, `do`, `while` or
    // `for` body, a match arm and an anonymous function (its body an ExecutableBody, SPEC F.9.1, with no generic parameters, 7.7.1)
    // state no premises, and a conformance path's or a function requirement's premises extend the declaration's whose premises they
    // extend (ImplTable.Register: a conditional conformance's, else the Type's). A scope never linked is a chain's root, its own.
    internal Koto Declaration { get; private set => this.Link(ref field, value); } = owner;

    internal BindingScope? Parent
    {
        get => this.parent;
        set
        {
            this.Link(ref this.parent, value);
            if (!this.declares)
            {
                this.Declaration = value?.Declaration ?? this.Owner;
            }
        }
    }

    // The number of changes of this scope's link.
    internal int LinkVersion { get; private set; }

    // The view this scope last denoted (ContractSolver.SerialOf): its serial and the chain state it named.
    internal int ViewSerial { get; set; }

    internal (int Environment, int Link, int Parent) ViewState { get; set; }

    internal FunctionKoto? Function { get; set; }

    // The scope's Type-namespace members: never a formal parameter (Parameters).
    internal Dictionary<string, BindingSymbol> Types { get; } = new(StringComparer.Ordinal);

    // SPEC 9.1, 9.5, 9.6, 4.4.1: the formal parameters the scope's declaration declares, by namespace as its members are, found by the
    // stage walk at their declaring position and never a member a path or an opening alias reaches; null until the scope declares one
    // (AddParameters), so a scope that declares none allocates no table.
    internal ScopeParameters? Parameters { get; private set; }

    // SPEC 8.8.2: the declared scope of the function requirement whose premises this scope holds (Binding.WitnessScope), whose own formal
    // parameters no conformance binds, so they are in scope here: a comparison made here reads and numbers its pair binders
    // (Binding.AdmittedScope, PairBinders); null for any other scope.
    internal BindingScope? Requirement { get; set; }

    // The scope's Value-namespace members: never a formal parameter (Parameters).
    internal Dictionary<string, BindingSymbol> Values { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, BoundOrigin>? Origins { get; set; }

    // The Origins that the annotations of the scope's locals declare (SPEC 15.3.4), the first of equal names.
    internal Dictionary<string, IdentifierNameKoto>? DeclaredOrigins { get; set; }

    internal ConstraintEnvironment? Constraints
    {
        get => this.constraints;
        set => this.Link(ref this.constraints, value);
    }

    // Retained with the declaration scope; never includes an implementation's own conditional block.
    internal BindingScope? ImplementationPremises { get; set; }

    // An override's header layer (R7-C2c2 c2-4a): the virtual group's common premises its inputs and result bind under (SPEC 6.4.2),
    // its Parent the function's scope; never the body's premises, which the slot's settle point decides.
    internal BindingScope? HeaderPremises { get; set; }

    // A member access's left reading's layer (R7-N1 c-b, Binding.EvaluateProjection; SPEC 8.3.2): its Parent this use scope, it holds
    // what the Contracts of the left's proved projections supply (AddContractPremises), which the former adds to this scope only once
    // the reading is decided; kept with this scope and reset with it each pass, so a warm pass forms none.
    internal BindingScope EvaluatedPremises => this.evaluatedPremises ??= this.Layer(readsNoOrigin: false);

    // SPEC 10.1 "Selection reads no Origin": this scope as a selection reads it. It has this scope's premises and none of its own; the
    // owners of a question about an Origin answer it once here (ReadsNoOrigin). A scope of its own, so every kept answer is kept apart;
    // kept with this scope and reset with it; a library scope's is formed by the library's pass (Binding's SettleViewSerials). The view of a view
    // is itself.
    internal BindingScope SelectionView => this.ReadsNoOrigin ? this : this.selectionView ??= this.Layer(readsNoOrigin: true);

    // Whether this scope is a SelectionView: two Types that differ only in Origins that no signature in them quantifies are one Type here,
    // and an Origin is `static` only where a declaration requires it.
    internal bool ReadsNoOrigin { get; private init; }

    // The head scope of the chain that starts at this scope (Binding.AssociatedTypes.Specification's HeadScope; O-639 (e) A1a), created
    // at its first read and kept with this scope, refilled at its first read after this scope's Reset, which clears HeadFilled (every
    // pass resets a node scope, and a path's scope in its ResetPass): the one freshness rule. A library path's is filled by the library
    // pass (Binding's CompleteHeads), since its scope is never reset after the freeze. Not a link (no LinkVersion): the head is a
    // parentless scope of its own.
    internal BindingScope? Head { get; set; }

    internal bool HeadFilled { get; set; }

    // On a Type's declaration scope (O-639 (e) A1b; DECISIONS R7-M272): the head scopes of the Type's Constraints read by the relation of
    // two of its bound references, one per pair (Binding.AssociatedTypes.Specification's TypeHeadScope), refilled at each read and kept
    // across passes: a warm pass allocates none.
    internal List<(BoundType A, BoundType B, BindingScope Scope)>? TypeHeads { get; set; }

    // On a Type's declaration scope (O-639 (e) A1b; DECISIONS R7-M271): the Type's specification clauses QualifiedSet could not decide where
    // they stand (Binding.AssociatedTypes' HeldClause), a pool whose first HeldClauseCount are this pass's; the count is reset with the
    // scope (Reset), the clauses and their lists kept: a warm pass allocates none.
    internal List<Binding.HeldClause>? HeldClauses { get; set; }

    internal int HeldClauseCount { get; set; }

    internal BoundConformancePath? ConformancePath
    {
        get => this.conformancePath;
        set => this.Link(ref this.conformancePath, value);
    }

    internal ScopeParameters AddParameters() => this.Parameters ??= new();

    /// <summary>The cause a check reading the failed node `node` (a node of the running pass whose record the check rests on: a stored
    /// Type's syntax or the failed operand context it names, the failed part an Origin end rests on, a rested projection's or a Language
    /// rest's record, a definition's CaseLimit; in this scope, ConstraintScope's) rests on (PremiseFailure; SPEC 23.1.2, G2204): made at
    /// its first read and kept across passes and Binds (warm Bind allocates nothing, BU-64), as ConstraintEnvironment.Cause; not state:
    /// no view-keyed table reads it. Every cause that a read makes for such a node is this one (G2588 r2.2).</summary>
    /// <param name="node">The failed node.</param>
    /// <returns>The node's one cause.</returns>
    internal PremiseFailure FailedCause(Koto node)
    {
        foreach (var cause in this.failedCauses ??= new())
        {
            if (ReferenceEquals(cause.Use, node))
            {
                return cause;
            }
        }

        var made = new PremiseFailure(node);
        this.failedCauses.Add(made);
        return made;
    }

    /// <summary>Lends a scope formed for a declaration's own premises to other questions (Binding.LendScope): emptied and linked to no
    /// parent, each change counted, so a table that checks the view's serial reads nothing that it held for the last ones.</summary>
    /// <param name="owner">The questions' owner (Owner).</param>
    /// <param name="declaration">The declaration whose premise closure they extend (Declaration).</param>
    internal void Lend(Koto owner, Koto declaration)
    {
        (this.Owner, this.Declaration, this.Parent) = (owner, declaration, null);
        this.Reset();
    }

    internal void Reset()
    {
        this.Types.Clear();
        this.Parameters?.Types.Clear();
        this.Parameters?.Values?.Clear();
        this.Values.Clear();
        this.Origins?.Clear();
        this.DeclaredOrigins?.Clear();
        this.Constraints?.Reset();
        this.evaluatedPremises?.Reset();
        this.selectionView?.Reset();
        this.HeadFilled = false;
        this.HeldClauseCount = 0;
    }

    // A scope over this one that is kept with it. After the freeze none is formed over a scope of the library, which every compilation of the
    // process reads (PLAN G3970): one kept at its node, since a scope that a program keeps may have a library node as its Owner too (Binding's
    // WitnessScope and LendScope).
    private BindingScope Layer(bool readsNoOrigin)
        => this.Owner.SyntaxOwner is { Frozen: true } && ReferenceEquals(Binding.KeptScopes.Node(this.Owner), this)
            ? throw new InvalidOperationException($"A scope over the frozen library's at {this.Owner} was formed (InternalInvariant; PLAN G3970).")
            : new(this.Owner) { Parent = this, Function = this.Function, ReadsNoOrigin = readsNoOrigin };

    private void Link<T>(ref T field, T value)
        where T : class?
    {
        if (!ReferenceEquals(field, value))
        {
            field = value;
            this.LinkVersion++;
        }
    }
}

// A scope's formal parameters by namespace (BindingScope.Parameters): Type parameters, pair targets and their binders in Types, a
// function's length slots (SPEC 4.4.1) in Values, null until the scope declares one (AddValues), as Parameters itself is.
internal sealed class ScopeParameters
{
    internal Dictionary<string, BindingSymbol> Types { get; } = new(StringComparer.Ordinal);

    internal Dictionary<string, BindingSymbol>? Values { get; private set; }

    internal Dictionary<string, BindingSymbol> AddValues() => this.Values ??= new(StringComparer.Ordinal);
}

/// <summary>How a check judged a repair condition from its own facts (SPEC 23.1.3); a refuted condition withholds the candidate.</summary>
public enum AcquisitionJudgment : byte
{
    /// <summary>The condition is established.</summary>
    Verified,

    /// <summary>The condition cannot be decided without analyzing the edited input.</summary>
    Required,

    /// <summary>The condition does not hold.</summary>
    Refuted,
}

/// <summary>A published problem of a node, or a startup failure, retaining the node's original source context.</summary>
public readonly record struct BindingIssue(Koto Node, DiagnosticCode Code)
{
    /// <summary>Gets the failure that the code reports; its requirement identifies the problem.</summary>
    internal BindingRequirement Failure { get; init; }

    /// <summary>Gets the problem's index in the pass's report, or -1 for a startup issue.</summary>
    internal int Problem { get; init; } = -1;
}

/// <summary>Summarizes the current pass. Provisional completion never certifies a final program; a Final pass is complete when it rejected
/// no part: no node Unresolved or Invalid and no Resolved node with a published problem of its own (LimitedCount: a located limit beside
/// its Resolved node, PLAN G254c, or a report's Defect, an Internal record).</summary>
public readonly record struct BindingResult(BindingMode Mode, int ResolvedCount, int UnresolvedCount, int InvalidCount, int LimitedCount = 0)
{
    public bool IsComplete => this.Mode == BindingMode.Final && this.UnresolvedCount == 0 && this.InvalidCount == 0 && this.LimitedCount == 0;
}

/// <summary>A validated <c>#LibraryImport</c> declaration: the imported function's symbol, its external symbol, the supply kind
/// that selects dllimport (<c>import</c>) or a direct static reference (SPEC 20.4, 22.6), and its physical signature (ImportAbi).</summary>
// R5-M25: the extern names its definition the way MirDefKey does; a syntax reader takes Decl.Declaration.
internal readonly record struct LibraryImport(BindingSymbol Decl, string Library, string Symbol, string Kind, string Signature);

/// <summary>An Origin relation that a fit leaves unproven (SPEC 15.6.1): <c>Longer outlives Shorter</c>, or <c>==</c> at an invariant
/// position, at the value that supplies the longer end; <c>Refuted</c> when the longer end is a body-local finite Origin.</summary>
// SPEC 15.6.5: the judgment of an Origin relation that the solver may not prove.
internal enum OriginJudgment : byte
{
    Proven,
    Refuted,
    Unknown,
    Undecided, // The case bound leaves it open (OriginEntailment.Undecided): a limit, never an Origin relation record.
    Unrepresentable,
}

// SPEC 10.7, 15.6.1, 23.1: the member of a contract whose condition fails, as the check found it: a comparison's by its failure's kind
// (ComparisonFailure: the Path and Depth of an Origin position, with the Part of a well-formedness; the Clause), an implementation's by
// Position, its Part-th input or (Part -1) its result as written, or by Clause without one, the clause at the fact. The adapter words it
// (Binding.MemberText).
internal readonly record struct ContractMember(Binding.ComparisonFailureKind Kind, int Part = 0, ulong Path = 0, byte Depth = 0, Koto? Clause = null);

// SPEC 15.6.1, 23.1: the member of a conversion whose Origin part fails, with its relation; both ends are rigid symbols of the
// comparison, never a call-time Origin of the implementation. `LongerNode` and `ShorterNode`: the node an end that is an unnamed
// stand-in occurs at, named where the check fails (Binding.StandInNode; PLAN G2342), which the adapter shows it by.
internal readonly record struct OriginContractFact(Koto At, ContractMember Member, BoundOrigin Longer, BoundOrigin Shorter, bool Equality, FunctionKoto? Required = null, Koto? LongerNode = null, Koto? ShorterNode = null);

// SPEC 23.1.2: an Origin record of a node, its first included, of either kind: a failed chain of an Origin relation (Relation) or a failed
// condition of a whole-contract comparison (Contract); exactly one is set, and the diagnostics adapter publishes it by its kind. A
// Constraint record keeps one as the Origin relation it shows (an Owned record's, a Callable record's contract; R7-E4 E4e).
internal readonly record struct OriginRecord(OriginRelationFact? Relation, OriginContractFact? Contract);

internal enum ObjectCountingStep : byte
{
    None,
    NonAtomic,
    Atomic,
}

// SPEC 3.2, IMPL 21.1.3: payload authority and reference counting are independent properties of the static mode of an
// obj, rc or arc handle (BoundType.HandleMode).
internal readonly record struct ObjectHandleMode(SemanticsKind Semantics)
{
    internal bool ExclusivePayload => this.Semantics == SemanticsKind.Obj;

    internal ObjectCountingStep Counting => this.Semantics == SemanticsKind.Obj ? ObjectCountingStep.None : this.Semantics == SemanticsKind.Rc ? ObjectCountingStep.NonAtomic : ObjectCountingStep.Atomic;
}

// SPEC 15.6.1: one failed chain of an Origin relation at the value that supplies its longer end. `Clause` is the relation clause of a
// declared relation (source `declared`, related with the role `relation`); null for a fit. When that value's Origin is a meet, `Longer`
// is its failing operand. At a selected call, `Substituted` marks a callee's
// clause in `Clause` that is judged at the caller's input, where the caller's premises cannot remove it, and `FixedBy` is the input
// whose equality made a fresh Origin of the call equal to a fixed one, related with the role `relation` (SPEC 15.6.1, Location).
// `WellFormed` marks the intrinsic relation of an input's instantiated Type (source `wellFormed`, SPEC 15.3.7, 15.6.4 step 3).
// `Supplier` is the atom (or meet operand) that supplied `Longer` at the use: the end after the Origin declarations and local initializers
// and before any Closure's receiver resolution (Binding.SuppliedAtUse); the record's Borrow is the one whose Origin is it, by identity
// (BorrowSource; DECISIONS R4-M133). `LongerNode` and `ShorterNode`: as OriginContractFact's, an unnamed stand-in end's node.
internal readonly record struct OriginRelationFact(
    Koto At, BoundOrigin Longer, BoundOrigin Supplier, BoundOrigin Shorter, bool Equality, BoundType? Destination, bool Refuted, Koto? Clause = null,
    bool Substituted = false, Koto? FixedBy = null, bool WellFormed = false, Koto? LongerNode = null, Koto? ShorterNode = null);
