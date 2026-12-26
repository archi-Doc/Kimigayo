// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the positions of a Type (SPEC 15.6.4, 15.3.5; PLAN G3008): where an Origin that may carry a Loan stands in it, which positions of a Type
// the positions of one of its parts stand for, and which ones of two Types that agree modulo Origins stand at one place. TyCtxt.Positions.cs is
// their one door.
// Input: interned Types after Bind, a Closure Type's captures as the Type itself states them; variances (PartVariance,
// OriginArgumentVariance); a declared Type's stored parts and its own parts as its declaration writes them (AdtDef over SelfType), and what
// its declaration puts at each slot (GenericSlot.Layers, OriginParameter.Layers).
// Output: Positions, in Type order: a borrow layer's, Slice's or pair layer's own Origin, then its target's; a declared Type's Origin arguments,
// then its Type arguments', every written one, whatever the declaration does with it; an abstract part's one hidden position, then the
// Origins that it shows (ShownOrigins); every other Type's components'. None behind a raw layer or in a callable's signature. Two places with one Origin, or one abstract
// part, are one position (OriginPlace.Joins) where everything that a reader asks of an entry agrees: a fact that it is to ask is a member of the
// entry. A Loan at one is at both, and a store into one ends none. Many: this exclusive position stands at more than one place of the Type; whoever
// asks whether something came from another place counts the position itself as another place. PositionMap: per position of a part, the positions of
// the whole it stands for: one, `static` (a value of its own), a meet's operands', all of an argument's where the instance normalizes a projection
// over it or an identity premise gives the part another form, or none (behind a raw layer). PairPositions: of two Types
// that agree modulo Origins (MirTypes.Agree), each position of one with each of the other at a common place: a relation, for places that are one
// position in one Type may be several in the other (a `let` local opens a shared part once, a reassignable one at each place). Two parts of which an
// identity premise makes one the other's form are one place: each position of the one is with each of the other, once per pair of parts.
// Invariants: each position of either Type is in a pair. A Type without a place of its own has its list from its parts' lists, which are formed first;
// one with a place of its own by one walk from the whole down, which carries what stands above each part (AbovePart), takes a part's list that is
// there and forms none. Pairs and maps are found by the same walk, which asks parts' lists only where the whole has a layer that states no Origin, to
// count those before a part (Below). No walk goes into a part without a position (HasPosition), and each takes a shared part once more where it
// stands at a second place, and a pairing takes two parts once for each place of both, so a list, a map and a relation grow with the distinct parts and
// positions, not with the paths; only layers that state no Origin are a position at each place. A list is whole or none: a Type past PositionLimit has
// none, which PastPositionLimit says and every other member throws at. Rows are kept by the Type's dense id and formed once per positionsVersion,
// so a warm pass allocates nothing. A Type kind without a row, and an Origin that a declaration
// writes and its own Type does not have, throw (InternalInvariant): no position would lose a Loan. IsCalleeOrigin: which Origins of a callee's
// signature are no atoms of the calling body.
// Must not: judge a relation, resolve an Origin at a use, read a body, or decide which positions a Loan is in. A hidden position is exclusive
// whatever its Type's Owned proof says: a Type gives no scope to prove it in, and exclusive is the answer that only joins more.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

/// <summary>A place in a Type where an Origin stands, or an abstract part (SPEC 15.6.4).</summary>
/// <param name="Origin">The Origin; null for a hidden position, and for a layer that states none.</param>
/// <param name="Hidden">The abstract part, whose Origins the Type does not show; null for an Origin's position.</param>
/// <param name="Variance">The position's variance in the whole Type (SPEC 15.3.5), never Unused.</param>
/// <param name="Exclusive">Whether a value there may be written through the whole: an invariant position, or a hidden one.</param>
/// <param name="Layers">What else than shared layers stands there.</param>
/// <param name="Pair">The pair binder whose layer's own Origin stands there, only in its borrow cases (SPEC 8.1.2; <see cref="Mir.MirCases.Has"/>); null
/// for a position in every case.</param>
/// <param name="ExclusiveLayers">How many exclusive layers stand above it in the whole Type, 2 for two or more: `uniq`, `objuniq`, and an invariant pair layer or
/// slot of a declared Type, which can be or hold one; not `obj`, which owns its target.</param>
/// <param name="Repeated">Whether it stands at more than one place of the Type, exclusive or not: a layer above can make it exclusive.</param>
/// <param name="Part">The abstract part that shows the Origin (Binding.ShownOrigins), which holds no Loan there where it is proven Owned; null for any other position.</param>
internal readonly record struct OriginPlace(
    BoundOrigin? Origin, BoundType? Hidden, OriginVariance Variance, bool Exclusive, PositionLayers Layers, BindingSymbol? Pair = null, int ExclusiveLayers = 0, bool Repeated = false, BoundType? Part = null)
{
    /// <summary>Gets a value indicating whether only shared layers stand there, by what the declarations show.</summary>
    internal bool Shared => (this.Layers & PositionLayers.Exclusive) == 0;

    /// <summary>Gets a value indicating whether a value has a Loan that stands there: not at what the declarations name in the signature of a stored
    /// callable alone, which no storage has. A call still passes Loans on at it.</summary>
    internal bool Held => Holds(this.Layers);

    /// <summary>Gets a value indicating whether a call that is given the whole may leave a Loan there: an exclusive position, below an outermost shared
    /// layer only one that the signature of a stored callable names which gives a value at an Origin of the call (<see cref="PositionLayers.Gives"/>).
    /// That a part is abstract, or that no declaration shows how it is stored, makes it none there: a call puts nothing at what stands in the target
    /// of a shared layer alone (SPEC 15.6). It joins the ways to the place: one may make it exclusive and another be the one past no shared
    /// layer.</summary>
    internal bool Takes => this.Exclusive && !this.PastShared;

    /// <summary>Gets a value indicating whether a callable that is given the whole may write there (SPEC 15.6.4): <see cref="Takes"/> where one way to the
    /// place is both written through, by an unsafe body behind a raw layer too, and past no shared layer (<see cref="PositionLayers.Written"/>).</summary>
    internal bool Written => this.Takes && (this.Layers & (PositionLayers.Written | PositionLayers.Gives)) != PositionLayers.None;

    /// <summary>Gets a value indicating whether it stands past a shared layer alone, where no call keeps anything (SPEC 15.6).</summary>
    internal bool PastShared => (this.Layers & (PositionLayers.BelowShared | PositionLayers.Gives)) == PositionLayers.BelowShared;

    /// <summary>Gets a value indicating whether this exclusive position stands at more than one place of the Type: whoever asks whether something came
    /// from another place counts the position itself as another place.</summary>
    internal bool Many => this.Exclusive && this.Repeated;

    /// <summary>Gets a value indicating whether an equal place of the Type is this position too: it states an Origin or a part.</summary>
    internal bool Joins => this.Origin is not null || this.Hidden is not null;

    // Held, of what stands above a place: the storage that it names, not a stored callable's signature alone.
    internal static bool Holds(PositionLayers layers) => (layers & (PositionLayers.Signature | PositionLayers.Named)) != PositionLayers.Signature;
}

/// <summary>Two positions at one place: a value's and one of what takes it, or a whole Type's and one of a part that stands for it.</summary>
/// <param name="Given">The value's or the whole's position, or <see cref="PositionMap.Static"/>.</param>
/// <param name="Taken">The position of what takes the value, or of the part.</param>
internal readonly record struct PositionPair(int Given, int Taken);

/// <summary>Per position of a part, the positions of the whole Type it stands for, or <see cref="Static"/>; valid until the next pass.</summary>
/// <param name="starts">Where each position's run begins in <paramref name="items"/>, the last one's end after it; null for a part each of whose
/// positions stands for one.</param>
/// <param name="items">The positions of the whole.</param>
/// <param name="first">Where the part's begin in <paramref name="items"/> without <paramref name="starts"/>; -1 where they stand for none (behind a raw layer).</param>
/// <param name="count">The part's position count.</param>
internal readonly struct PositionMap(List<int>? starts, List<int> items, int first, int count)
{
    /// <summary>What a position of a part stands for where its declaration writes `static`: no position of the whole, and no Loan is in it.</summary>
    internal const int Static = -1;

    /// <summary>Gets the part's position count.</summary>
    internal int Count => count;

    /// <summary>Gets the positions of the whole that a position of the part stands for.</summary>
    /// <param name="position">The part's position, below <see cref="Count"/>.</param>
    /// <returns>The whole's positions, <see cref="Static"/> among them for a written `static`; empty behind a raw layer.</returns>
    internal ReadOnlySpan<int> Of(int position)
        => first < 0 ? [] : starts is null ? CollectionsMarshal.AsSpan(items).Slice(first + position, 1)
            : CollectionsMarshal.AsSpan(items)[starts[position]..starts[position + 1]];
}

public sealed partial class Binding
{
    private const int PositionLimit = 1 << 16;

    private readonly WholePlaces forming = new(); // What the Type whose list is formed has.
    private readonly Dictionary<(int Part, AbovePart At), bool> walked = []; // The parts that its walk has taken, by Id, each with whether it was twice.
    private readonly WholePlaces givers = new(); // Of a pairing: the whole that gives, or an instance.
    private readonly WholePlaces takers = new(); // The whole that takes, or a stored part.
    private readonly HashSet<(int Given, AbovePart From, int Taken, AbovePart To)> metParts = []; // The parts a pairing has taken, by Id.
    private readonly List<PositionPair> partPairs = []; // StoredPositions' pairs.
    private readonly List<int> formedFrom = []; // MapWritten, and PairParts' unlike parts: the positions of the whole that a part of its own form names.
    private readonly List<int> formedTo = []; // MapWritten: the part's.
    private readonly List<int> ordinals = []; // i at i, which the map of a part whose positions stand together reads.
    private TypePositions?[] typePositions = []; // By BoundType.Id.
    private ulong[] held = []; // By BoundType.Id, of a Type without a place of its own: twice the version, and one more where it has a position.
    private int rowsFormed;

    /// <summary>Gets the parts that the walks forming the lists have taken, a whole among its parts, and the Origins listed for the projections that show them (<see cref="ShownOrigins"/>);
    /// a list that is there already costs none.</summary>
    internal long PositionWork { get; private set; }

    /// <summary>Gets the pairs of parts that the walks of the pairings and of the maps have taken, and the pairs of places that two parts of unlike form give.</summary>
    internal long PairingWork { get; private set; }

    /// <summary>The stored part of a declared Type that a <see cref="PositionMap"/> is of.</summary>
    internal enum OwnPart : byte
    {
        Field,
        Case, // A Case's payload Tuple.
        Base, // The base, an index of steps up.
    }

    // Whether a Type's first position is its own layer's: a borrow layer, or a Slice.
    internal static bool HasOwnPosition(BoundType type) => type.Kind == BoundTypeKind.Slice || HasBorrowLayer(type);

    // Whether a Type has too many positions to list, which is not to have none.
    internal bool PastPositionLimit(BoundType? type) => type is not null && this.PositionsOf(type).IsPast;

    internal ReadOnlySpan<OriginPlace> Positions(BoundType? type) => type is null ? [] : this.Listed(type).Positions;

    // The position at one of a Type's own places, which come before its components': a layer's own Origin or an abstract part, then the Origin arguments.
    internal int OwnPosition(BoundType type, int place)
    {
        var position = 0;
        for (var wanted = this.OwnPlace(type, place); place > 0 && this.Listed(type).Positions[position] with { Repeated = false } != wanted;)
        {
            position++; // One of the first: an own place before it, or it, has the entry.
        }

        return position;
    }

    // The positions of component `index`, a layer's target the first; behind a raw layer they stand for none.
    internal PositionMap ComponentPositions(BoundType type, int index)
    {
        if (type.IsPointer)
        {
            return new(null, this.ordinals, -1, this.Listed(type.Components[index]).Count);
        }

        var row = this.Listed(type);
        if (row is { Joined: true, IsPlaced: false })
        {
            this.FormPlaces(type, row);
        }

        var (first, count) = row.RunOf(index);
        return new(null, row.IsPlaced ? row.Places : this.OrdinalsTo(row.Count), first, count);
    }

    // The Origins that a Type shows beside its components: its Origin arguments, then those of the projections in its subject, the outer one's first
    // (SPEC 15.6: a projection gives its Loans to each Origin of its subject and arguments). Its summary has the list (SummaryOf).
    internal ReadOnlySpan<BoundOrigin> ShownOrigins(BoundType type) => this.SummaryOf(type).Shown;

    // The positions of a Type as those of the whole of it, each standing for itself.
    internal PositionMap OwnPositions(BoundType type) => new(null, this.OrdinalsTo(this.Listed(type).Count), 0, this.Listed(type).Count);

    // Adds each position of `given` with each one at the same place of `taken`, or of what `taken` is a reference to (`behind`). Where two parts are not one
    // form, as a premise may give one of them (SPEC 8.2.3), nothing shows which positions are one place: each of the one is added with each of the other, and
    // the parts beside them pair as they are. False where the two themselves are not one form, with the same pairs, or where only one of them has a position.
    internal bool PairPositions(BoundType given, BoundType taken, bool behind, List<PositionPair> pairs)
    {
        this.BeginPairs(this.Listed(given), this.Listed(taken));
        var agree = behind ? this.PairParts(given, AbovePart.Whole, Part(taken, 0), this.Below(this.takers, AbovePart.Whole, taken, 0), pairs)
            : this.PairParts(given, AbovePart.Whole, taken, AbovePart.Whole, pairs);
        this.EndPairs();
        return agree;
    }

    // PairPositions of an upcast, whose target's payload is a base of the value's (`bases`, its StoredPositions): a position of the base that stands for
    // several of the payload's comes with each, one after the other.
    internal bool PairUpcast(BoundType given, BoundType taken, in PositionMap bases, List<PositionPair> pairs)
    {
        var (from, to) = (this.PlacesOf(given).Own, this.PlacesOf(taken).Own);
        for (var i = 0; i < Math.Min(from, to); i++)
        {
            pairs.Add(new(this.OwnPosition(given, i), this.OwnPosition(taken, i)));
        }

        var (givers, takers) = (this.ComponentPositions(given, 0), this.ComponentPositions(taken, 0));
        for (var i = 0; i < bases.Count; i++)
        {
            foreach (var j in bases.Of(i))
            {
                pairs.Add(new(j == PositionMap.Static ? j : givers.Of(j)[0], takers.Of(i)[0]));
            }
        }

        return from == to;
    }

    // The positions of a stored part of a declared Type (SPEC 6.2.2, 8.15): the part as the declaration writes it over its own parameters
    // beside `stored`, the part in the instance as the reader's scope and its case (`view`) make it, both walked in the one order.
    internal PositionMap StoredPositions(BoundType type, OwnPart part, int index, BoundType stored, ReadOnlySpan<PairCase> view)
    {
        var row = this.Listed(type);
        var cases = this.types.CasesOf(type, view);
        ref var map = ref row.Map(part, index, stored.Id, cases, out var formed);
        if (!formed)
        {
            var self = this.SelfType(type.Symbol!);
            this.partPairs.Clear();
            this.BeginPairs(row, this.Listed(stored));
            if (this.OwnPartOf(self, part, index) is { } written)
            {
                this.MapWritten(new(self, type, cases), written, stored, AbovePart.Whole);
            }

            this.EndPairs();
            map.Set(this.PositionsOf(stored).Count, this.partPairs);
        }

        return new(map.Starts, map.Items, 0, map.Count);
    }

    // Whether an Origin that a call's signature names (its callee's declared Types under the call's Subst) is the callee's own: an Origin of the
    // callee's declaration, also where the call is in that declaration's body (a recursive one, whose own Origins are other ones than the call's),
    // the call receiver, call result or solved result Origin (SolvedResultOrigins) of a Closure that neither is `body` nor encloses it, or one
    // that the view of `body` gives no class (another declaration's or a Function Type's); a meet when an operand is.
    internal bool IsCalleeOrigin(BoundOrigin origin, BindingSymbol? callee, ExecutableBody body)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.IsCalleeOrigin(origin.Operands[i], callee, body))
            {
                return true;
            }
        }

        return (origin.Declaration is { } declaration && ReferenceEquals(declaration, callee?.Declaration)) || !this.ClassedIn(origin, body) ||
            ((RoleOf(origin) is ProjectionRole.ClosureValue or ProjectionRole.CallResult || SolvedAtCalls(origin)) && !RunsIn(origin, body));
    }

    // Whether a Type is a borrow or a pair layer, whose position a pair binder's own Origin is where the Type is the binder's argument.
    private static bool HasBorrowLayer(BoundType type) => type.IsPairLayer || (type.Kind == BoundTypeKind.Semantics && IsBorrow(type.Semantics));

    // Whether a Type of the kind has its Origin arguments' and its components' positions: a list of the kinds that do, so a new kind states its row.
    private static bool IsWalked(BoundTypeKind kind) => kind switch
    {
        BoundTypeKind.Primitive or BoundTypeKind.Nominal or BoundTypeKind.Constructed or BoundTypeKind.Semantics => true,
        BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Array or BoundTypeKind.Slice => true,
        BoundTypeKind.Dictionary or BoundTypeKind.Range or BoundTypeKind.Closure => true,
        _ => false,
    };

    // The slots of a struct's or an enum's declaration, which a Type of it gives its arguments to; null for every other Type.
    private static DeclarationSchema? DeclaredSlots(BoundType type) => type.Kind is BoundTypeKind.Nominal or BoundTypeKind.Constructed ? type.Symbol?.Schema : null;

    // The slot of a declaration's own Type (SelfType) that a Type it writes names: an own parameter, or the target of an own pair; -1 for none.
    private static int ArgumentOf(BoundType self, BoundType? written)
    {
        var index = self.Components.Count - 1;
        while (index >= 0 && !ReferenceEquals(self.Components[index], written) &&
            !(TryPairLayer(self.Components[index], out _, out var target) && ReferenceEquals(target, written)))
        {
            index--;
        }

        return index;
    }

    // What stands at a place of a part, `inner` in the part, below `outer`: the outermost layer that lends or shares stays, and past a shared one nothing is
    // Written. What stands in an argument that only a signature names, only that signature names; what only a signature in it names stands where the
    // argument stands.
    private static PositionLayers Under(PositionLayers outer, PositionLayers inner)
    {
        const PositionLayers first = PositionLayers.BelowShared | PositionLayers.BelowExclusive;
        var under = outer | ((outer & first) == PositionLayers.None ? inner : inner & ~first);
        under &= (under & PositionLayers.BelowShared) == PositionLayers.None ? under : ~PositionLayers.Written;
        return !OriginPlace.Holds(outer) ? outer : OriginPlace.Holds(inner) ? under : under & ~(WrittenThrough | PositionLayers.Named);
    }

    // What a declaration puts above an argument of its slot (SPEC 15.6), by the ways to it that its storage shows: one past an exclusive layer
    // first decides; then one with no layer first, below which the argument's own layers count; past a shared layer first is then each one.
    // A signature that names the slot stays beside them (Named); where it alone does, it is all there is. What a raw layer has written (BehindRaw) stays
    // but where every way that the storage shows is past a shared layer.
    private static PositionLayers AtSlot(PositionLayers slot)
    {
        var kept = slot & WrittenThrough;
        kept |= (slot & PositionLayers.Signature) != 0 ? (slot & Signed) | PositionLayers.Named : PositionLayers.None;
        return (slot & PositionLayers.BelowExclusive) != 0 ? kept | PositionLayers.BelowExclusive
            : (slot & PositionLayers.Inline) != 0 ? kept
            : (slot & PositionLayers.BelowShared) != 0 ? (kept & ~PositionLayers.Written) | PositionLayers.BelowShared : slot;
    }

    // Whether the Origins that two Types show stand at the same places: of two abstract parts, in the same projections.
    private static bool ShowAlike(BoundType one, BoundType other)
    {
        while (one.Kind == BoundTypeKind.AssociatedProjection && other.Kind == BoundTypeKind.AssociatedProjection && ReferenceEquals(one.Symbol, other.Symbol))
        {
            (one, other) = (one.Components[0], other.Components[0]);
        }

        return one.Kind != BoundTypeKind.AssociatedProjection && other.Kind != BoundTypeKind.AssociatedProjection;
    }

    // How many places of its own a Type has, which come first, and how many parts its other ones are in.
    private (int Own, int Parts) PlacesOf(BoundType type)
    {
        if (type.IsPointer || type.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem)
        {
            return default; // SPEC 15.6, 5: a raw pointer's value carries no Loan; SPEC 15.6.4: a callable carries none in its signature's Origins.
        }

        if (TryPairLayer(type, out _, out _))
        {
            return (1, 1);
        }

        if (type.IsAbstract && !type.IsPairLayer)
        {
            return (1 + this.ShownOrigins(type).Length, 0);
        }

        // A Closure's components are its captures; its Origin arguments are what its signature names, no part of the value.
        return IsWalked(type.Kind) ? ((HasOwnPosition(type) ? 1 : 0) + (type.Kind == BoundTypeKind.Closure ? 0 : type.OriginArguments.Count), type.Components.Count)
            : throw new InvalidOperationException($"`{type}` ({type.Kind}) has no row of positions (InternalInvariant).");
    }

    // Whether a Type has a position, which its list is not formed for: a place of its own is one, else a part's.
    private bool HasPosition(BoundType type)
    {
        var (own, parts) = this.PlacesOf(type);
        if (own > 0 || parts == 0)
        {
            return own > 0;
        }

        if (type.Id >= this.held.Length)
        {
            Array.Resize(ref this.held, Math.Max(type.Id + 1, this.held.Length * 2));
        }

        if (this.held[type.Id] >> 1 != this.positionsVersion)
        {
            var has = false;
            for (var i = 0; !has && i < parts; i++)
            {
                has = this.HasPosition(Part(type, i));
            }

            this.held[type.Id] = (this.positionsVersion << 1) | (has ? 1UL : 0);
        }

        return (this.held[type.Id] & 1) != 0;
    }

    // The abstract parts whose owned atom stands at a place of one of `types` (PlaceOrigin), each once. A walk, no list (Positions): the analysis of a program
    // asks it of the library's own Types, and no step after the library's own writes the library layer (NoLaterStepWritesTheLibraryLayer).
    private HashSet<BoundType> PartsAtPlaces(List<BoundType> types)
    {
        var (met, parts) = (new HashSet<BoundType>(ReferenceEqualityComparer.Instance), new HashSet<BoundType>(ReferenceEqualityComparer.Instance));
        foreach (var type in types)
        {
            Walk(type);
        }

        return parts;

        void Walk(BoundType type)
        {
            if (!this.HasPosition(type) || !met.Add(type))
            {
                return;
            }

            var (own, below) = this.PlacesOf(type);
            for (var i = 0; i < own; i++)
            {
                if (this.PlaceOrigin(this.OwnPlace(type, i)) is { OwnedType: { } part })
                {
                    parts.Add(part);
                }
            }

            for (var i = 0; i < below; i++)
            {
                Walk(Part(type, i));
            }
        }
    }

    private TypePositions Listed(BoundType type)
        => this.PositionsOf(type) is { IsPast: false } row ? row : throw new InvalidOperationException($"The positions of `{type}` are past the limit, which its reader did not ask (InternalInvariant).");

    private List<int> OrdinalsTo(int count)
    {
        for (var i = this.ordinals.Count; i < count; i++)
        {
            this.ordinals.Add(i);
        }

        return this.ordinals;
    }

    private void BeginPairs(TypePositions given, TypePositions taken)
    {
        this.givers.Begin(given);
        this.takers.Begin(taken);
        this.metParts.Clear();
    }

    private void EndPairs()
    {
        this.givers.End();
        this.takers.End();
    }

    // PairPositions' walk of two parts, at `from` and `to` in the wholes of `givers` and `takers`; two that it has taken at such places give nothing new.
    private bool PairParts(BoundType given, in AbovePart from, BoundType taken, in AbovePart to, List<PositionPair> pairs)
    {
        var (own, parts) = this.PlacesOf(given);
        var (gives, takes) = (this.HasPosition(given), this.HasPosition(taken));
        if (!gives || !takes)
        {
            return !gives && !takes;
        }

        var agree = (own, parts) == this.PlacesOf(taken) && (own <= 1 || ShowAlike(given, taken));
        if (!this.metParts.Add((given.Id, from, taken.Id, to)))
        {
            return agree;
        }

        this.PairingWork++;
        if (!agree)
        {
            this.formedFrom.Clear();
            this.formedTo.Clear();
            this.Stands(this.givers, given, from, this.formedFrom);
            this.Stands(this.takers, taken, to, this.formedTo);
            this.PairingWork += (long)this.formedFrom.Count * this.formedTo.Count;
            foreach (var one in this.formedFrom)
            {
                foreach (var other in this.formedTo)
                {
                    pairs.Add(new(one, other));
                }
            }

            return false;
        }

        for (var i = 0; i < own; i++)
        {
            pairs.Add(new(this.Stand(this.givers, given, from, i), this.Stand(this.takers, taken, to, i)));
        }

        for (var i = 0; i < parts; i++)
        {
            this.PairParts(Part(given, i), this.Below(this.givers, from, given, i), Part(taken, i), this.Below(this.takers, to, taken, i), pairs);
        }

        return true;
    }

    // The position of a whole at an own place of its part that stands at `at`.
    private int Stand(WholePlaces whole, BoundType part, in AbovePart at, int place) => whole.Find(at.Lift(this.OwnPlace(part, place)), at.Unstated);

    // Adds the positions of a whole that those of its part at `at` stand for, in the part's order.
    private void Stands(WholePlaces whole, BoundType part, in AbovePart at, List<int> into)
    {
        var unstated = at.Unstated;
        foreach (ref readonly var position in this.Listed(part).Positions)
        {
            into.Add(whole.Find(at.Lift(position), unstated));
            unstated += position.Joins ? 0 : 1;
        }
    }

    // What stands above component `index` of a part that stands at `at` in a whole.
    private AbovePart Below(WholePlaces whole, in AbovePart at, BoundType type, int index)
    {
        var below = this.Below(at, type, index);
        if (whole.Row.Unstated == 0)
        {
            return below;
        }

        var unstated = at.Unstated + (HasOwnPosition(type) && this.OuterOrigin(type) is null ? 1 : 0);
        for (var i = 0; i < index; i++)
        {
            unstated += this.PositionsOf(type.Components[i]).Unstated;
        }

        return below with { Unstated = unstated };
    }

    private AbovePart Below(in AbovePart at, BoundType type, int index)
    {
        var pair = type.IsPairLayer;
        var variance = !pair ? this.PartVariance(type, index, this, null, default)
            : IsInvariantLayer(type, this, null, default) ? OriginVariance.Invariant : OriginVariance.Covariant;
        var layers = !pair && DeclaredSlots(type) is { } schema ? AtSlot(schema.GenericSlots[index].Layers) : this.LayersOf(type);
        var exclusive = variance == OriginVariance.Invariant && type.Semantics != SemanticsKind.Obj ? 1 : 0; // `obj` owns its target.
        return new(ComposeVariance(at.Variance, variance), Under(at.Layers, layers), Math.Min(at.ExclusiveLayers + exclusive, 2), 0);
    }

    // What stands at an own place of a Type, in the Type alone.
    private OriginPlace OwnPlace(BoundType type, int place)
    {
        if (type.IsAbstract && !type.IsPairLayer)
        {
            return place == 0 ? new(null, type, OriginVariance.Covariant, true, WrittenThrough) // It may hold a layer that is written through.
                : new(this.ShownOrigins(type)[place - 1], null, OriginVariance.Invariant, true, WrittenThrough, Part: type);
        }

        if (HasOwnPosition(type) && place-- == 0)
        {
            return new(this.OuterOrigin(type), null, OriginVariance.Covariant, false, this.LayersOf(type) & PositionLayers.Exclusive, TyCtxt.PairBinder(type));
        }

        var at = ComposeVariance(OriginVariance.Covariant, this.OriginArgumentVariance(type, place));
        return new(type.OriginArguments[place], null, at, at == OriginVariance.Invariant, DeclaredSlots(type) is { } schema ? AtSlot(schema.Origins[place].Layers) : PositionLayers.None);
    }

    private BoundType? OwnPartOf(BoundType type, OwnPart part, int index)
    {
        switch (part)
        {
            case OwnPart.Field:
                return AdtDef.FieldType(this.types, type, index);
            case OwnPart.Case:
                return AdtDef.CaseTypes(this.types, type)![index];
            case OwnPart.Base:
                var parent = (BoundType?)type;
                for (; index > 0 && parent is not null; index--)
                {
                    parent = AdtDef.Base(this.types, parent);
                }

                return parent;
            default:
                throw new InvalidOperationException($"A declared Type has no stored part of kind {part} (InternalInvariant).");
        }
    }

    private TypePositions PositionsOf(BoundType type)
    {
        if (type.Id >= this.typePositions.Length)
        {
            Array.Resize(ref this.typePositions, Math.Max(type.Id + 1, this.typePositions.Length * 2));
        }

        var row = this.typePositions[type.Id] ??= new();
        if (row.Version != this.positionsVersion)
        {
            this.FormList(type, row);
            row.Version = this.positionsVersion;
            this.rowsFormed++;
        }

        return row;
    }

    // A Type's list. One without a place of its own adds nothing to its parts' lists: these are formed first, so whoever goes down such Types, level by
    // level, has each from the one below. One with a place of its own has one more position than its part at each level, so a list for each part would
    // cost the square of the levels: it is one walk from the whole down, where what stands above a part is known as the part is met.
    private void FormList(BoundType type, TypePositions row)
    {
        var (own, parts) = this.PlacesOf(type);
        var past = false;
        for (var i = 0; own == 0 && i < parts; i++)
        {
            past |= this.PositionsOf(Part(type, i)).IsPast;
        }

        row.Clear(parts);
        row.IsPast = past;
        this.forming.Begin(row);
        this.walked.Clear();
        this.PositionWork++;
        this.WalkOwn(type, AbovePart.Whole, own);
        for (var i = 0; i < parts; i++)
        {
            row.BeginRun(i, this.forming.List.Count);
            this.WalkPart(Part(type, i), this.Below(AbovePart.Whole, type, i));
        }

        row.BeginRun(parts, this.forming.List.Count);
        row.Keep(this.forming.List);
        this.forming.End();
    }

    private void WalkOwn(BoundType type, in AbovePart at, int own)
    {
        for (var i = 0; i < own; i++)
        {
            this.forming.Add(at.Lift(this.OwnPlace(type, i)));
        }
    }

    // A part of the whole: a second time where it stands at a second place, for its positions then stand at two, and no more, but where a layer in it
    // states no Origin, a position at each place. A list that it has is taken as it is.
    private void WalkPart(BoundType type, in AbovePart at)
    {
        var row = this.forming.Row;
        var (own, parts) = this.PlacesOf(type);
        var again = this.walked.TryGetValue((type.Id, at), out var twice);
        if (row.IsPast || twice || !this.HasPosition(type))
        {
            return;
        }

        var unstated = row.Unstated;
        if (type.Id < this.typePositions.Length && this.typePositions[type.Id] is { IsPast: false } listed && listed.Version == this.positionsVersion)
        {
            (own, parts) = (0, 0);
            foreach (ref readonly var position in listed.Positions)
            {
                this.forming.Add(at.Lift(position));
            }
        }
        else
        {
            this.PositionWork++;
        }

        this.WalkOwn(type, at, own);
        for (var i = 0; i < parts; i++)
        {
            this.WalkPart(Part(type, i), this.Below(at, type, i));
        }

        if (row.Unstated == unstated)
        {
            this.walked[(type.Id, at)] = again;
        }
    }

    // The positions that those of each component stand for, of a Type with a position at two places.
    private void FormPlaces(BoundType type, TypePositions row)
    {
        var parts = this.PlacesOf(type).Parts;
        var places = row.Place();
        this.givers.Begin(row);
        for (var i = 0; i < parts; i++)
        {
            row.BeginRun(i, places.Count);
            this.Stands(this.givers, Part(type, i), this.Below(this.givers, AbovePart.Whole, type, i), places);
        }

        row.BeginRun(parts, places.Count);
        this.givers.End();
    }

    // The one walk of a written Type: the positions of `part`, which stands at `at` in the stored part, over `written`, any Type that the declaration writes over
    // its own parameters, of which `part` is the Type in the instance. An own parameter's are its argument's, or behind the argument's layer for a pair's
    // target; a pair layer's own position is its argument's layer's, where the instance has that layer (a pair slot keeps one in every case, which its
    // part has as the case gives it, unless that is a pair slot's too: Binding.CaseType), so an own pair whose argument is a layer goes layer by layer
    // too: in the owner case its part is the target alone; a constructor both sides share is walked part by part. Else the
    // instance gives the written part a form of its own, a projection's or an identity premise's: each position stands for every one of what it names.
    private void MapWritten(in MappedInstance whole, BoundType written, BoundType part, in AbovePart at)
    {
        if (!this.HasPosition(part) || !this.metParts.Add((written.Id, default, part.Id, at)))
        {
            return;
        }

        this.PairingWork++;
        var argument = ArgumentOf(whole.Self, written);
        if ((argument < 0 || whole.Type.Components[argument].IsPairLayer) &&
            TryPairLayer(written, out var pair, out var target) && ArgumentOf(whole.Self, pair) is >= 0 and var layered)
        {
            var filled = whole.Type.Components[layered];
            var cased = filled.IsPairLayer && !part.IsPairLayer ? PairCase.Of(whole.Cases, filled.Symbol!)?.Semantics : null;
            if (cased is { } semantics ? IsBorrow(semantics) : HasBorrowLayer(filled))
            {
                this.MapOrigin(whole, written.Origin ?? this.OuterOrigin(whole.Self.Components[layered]), this.Stand(this.takers, part, at, 0));
            }

            var layer = cased is { } selected ? selected != SemanticsKind.Owner : filled is { Kind: BoundTypeKind.Semantics } or { IsPairLayer: true };
            this.MapWritten(whole, target, layer ? Part(part, 0) : part, layer ? this.Below(this.takers, at, part, 0) : at);
            return;
        }

        var (given, from) = (whole.Type, AbovePart.Whole);
        if ((argument >= 0 ? argument : ArgumentOf(whole.Self, written.AtomRoot)) is >= 0 and var named)
        {
            (given, from) = (whole.Type.Components[named], this.Below(this.givers, from, whole.Type, named));
        }

        if (argument >= 0)
        {
            if (written.Kind == BoundTypeKind.TargetProjection && given is { Kind: BoundTypeKind.Semantics, IsPointer: false } or { IsPairLayer: true })
            {
                (given, from) = (Part(given, 0), this.Below(this.givers, from, given, 0));
            }

            this.PairParts(given, from, part, at, this.partPairs);
            return;
        }
        else if (!written.IsAbstract && written.Kind == part.Kind && written.Semantics == part.Semantics && ReferenceEquals(written.Symbol, part.Symbol) &&
            written.Components.Count == part.Components.Count && written.OriginArguments.Count == part.OriginArguments.Count)
        {
            var own = 0;
            if (HasOwnPosition(part))
            {
                this.MapOrigin(whole, written.Origin, this.Stand(this.takers, part, at, own++));
            }

            for (var i = 0; i < written.OriginArguments.Count; i++)
            {
                this.MapOrigin(whole, written.OriginArguments[i], this.Stand(this.takers, part, at, own++));
            }

            for (var i = 0; i < part.Components.Count; i++)
            {
                this.MapWritten(whole, written.Components[i], part.Components[i], this.Below(this.takers, at, part, i));
            }

            return;
        }

        this.formedFrom.Clear();
        this.formedTo.Clear();
        this.Stands(this.givers, given, from, this.formedFrom);
        this.Stands(this.takers, part, at, this.formedTo);
        foreach (var to in this.formedTo)
        {
            foreach (var one in this.formedFrom)
            {
                this.partPairs.Add(new(one, to));
            }

            foreach (var shown in this.ShownOrigins(written))
            {
                this.MapOrigin(whole, shown, to);
            }
        }
    }

    // The positions of the whole at which an Origin that its declaration writes stands, for `position` of the part: a parameter's, a pair's outer Origin's
    // (its argument's own layer, where it has one), each operand's of a meet, or PositionMap.Static; none for a layer without an Origin, and for one that
    // Binding left unbound, whose declaration has its record. Any other is no Origin of the declaration: no position would read as one behind a raw layer.
    private void MapOrigin(in MappedInstance whole, BoundOrigin? origin, int position)
    {
        if (origin is null or { Kind: OriginKind.Unbound })
        {
            return;
        }

        if (origin.Kind == OriginKind.Static)
        {
            this.partPairs.Add(new(PositionMap.Static, position));
            return;
        }

        for (var k = 0; k < whole.Self.OriginArguments.Count; k++)
        {
            if (ReferenceEquals(whole.Self.OriginArguments[k], origin))
            {
                this.partPairs.Add(new(this.Stand(this.givers, whole.Type, AbovePart.Whole, k), position));
                return;
            }
        }

        for (var j = 0; j < whole.Self.Components.Count; j++)
        {
            if (whole.Self.Components[j].IsPairLayer && ReferenceEquals(this.OuterOrigin(whole.Self.Components[j]), origin))
            {
                if (HasBorrowLayer(whole.Type.Components[j]))
                {
                    this.partPairs.Add(new(this.Stand(this.givers, whole.Type.Components[j], this.Below(this.givers, AbovePart.Whole, whole.Type, j), 0), position));
                }

                return;
            }
        }

        if (origin.Operands.Count == 0)
        {
            throw new InvalidOperationException($"`{origin.Name}` ({origin.Kind}) is no Origin of `{whole.Self}`, whose stored part names it (InternalInvariant).");
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            this.MapOrigin(whole, origin.Operands[i], position);
        }
    }

    // Where a part stands in a whole Type: its variance there, what stands above it, and how many layers that state no Origin come before it (Below).
    private readonly record struct AbovePart(OriginVariance Variance, PositionLayers Layers, int ExclusiveLayers, int Unstated)
    {
        internal static AbovePart Whole => new(OriginVariance.Covariant, PositionLayers.None, 0, 0);

        // A position of the part, as the whole has it.
        internal OriginPlace Lift(in OriginPlace position)
        {
            var at = ComposeVariance(this.Variance, position.Variance);
            return position with
            {
                Variance = at,
                Exclusive = position.Exclusive || at == OriginVariance.Invariant,
                Layers = Under(this.Layers, position.Layers),
                ExclusiveLayers = Math.Min(this.ExclusiveLayers + position.ExclusiveLayers, 2),
            };
        }
    }

    // A declared Type whose part is mapped: its declaration's own Type, the instance and the view's cases that it reads.
    private readonly record struct MappedInstance(BoundType Self, BoundType Type, PairCase[] Cases);

    // A stored part's map: where each of its positions' runs begins in Items; its arrays are kept across passes.
    private struct PartMap
    {
        internal OwnPart Part;
        internal int Index;
        internal int Stored; // The part's Type, by its dense id.
        internal PairCase[] Cases; // The view's cases that the whole reads (TyCtxt.CasesOf's one array).
        internal int Count;
        internal List<int> Starts;
        internal List<int> Items;

        internal void Clear(OwnPart part, int index, int stored, PairCase[] cases)
        {
            (this.Part, this.Index, this.Stored, this.Cases, this.Count) = (part, index, stored, cases, 0);
            this.Starts ??= [];
            this.Items ??= [];
        }

        // The map of `count` positions, each with the positions of the whole it is in a pair with, once each and in order.
        internal void Set(int count, List<PositionPair> pairs)
        {
            pairs.Sort(static (a, b) => a.Taken != b.Taken ? a.Taken.CompareTo(b.Taken) : a.Given.CompareTo(b.Given));
            this.Starts.Clear();
            this.Items.Clear();
            this.Count = count;
            var next = 0;
            for (var i = 0; i <= count; i++)
            {
                this.Starts.Add(this.Items.Count);
                for (; next < pairs.Count && pairs[next].Taken == i; next++)
                {
                    if (next == 0 || pairs[next] != pairs[next - 1])
                    {
                        this.Items.Add(pairs[next].Given);
                    }
                }
            }
        }
    }

    // The positions of a whole by what stands there: of one whose list is being formed, or of one that is read. Its storage is kept across passes.
    private sealed class WholePlaces
    {
        private readonly Dictionary<OriginPlace, int> stated = []; // By what stands there, Repeated apart.
        private readonly List<int> unstated = []; // Those of the layers that state no Origin, one at each place.

        internal TypePositions Row { get; private set; } = null!;

        // The list that is formed.
        internal List<OriginPlace> List { get; } = [];

        internal void Begin(TypePositions row)
        {
            this.End();
            this.Row = row;
            for (var i = 0; i < row.Count; i++)
            {
                this.Enter(row.Positions[i], i);
            }
        }

        // Nothing of a Type stays past the walk: the tables of the library are shared by the programs after it.
        internal void End()
        {
            this.Row = null!;
            this.List.Clear();
            this.stated.Clear();
            this.unstated.Clear();
        }

        internal void Add(in OriginPlace position)
        {
            if (position.Joins && this.stated.TryGetValue(position with { Repeated = false }, out var at))
            {
                this.List[at] = position with { Repeated = true };
                this.Row.Joined = true;
                return;
            }

            this.Row.IsPast |= this.List.Count == PositionLimit;
            this.Row.Unstated += position.Joins ? 0 : 1;
            this.Enter(position, this.List.Count);
            this.List.Add(position);
        }

        internal int Find(in OriginPlace position, int before) => position.Joins ? this.stated[position with { Repeated = false }] : this.unstated[before];

        private void Enter(in OriginPlace position, int at)
        {
            if (position.Joins)
            {
                this.stated.Add(position with { Repeated = false }, at);
            }
            else
            {
                this.unstated.Add(at);
            }
        }
    }

    // A Type's positions and the maps of its parts asked so far this pass; its storage is kept across passes.
    private sealed class TypePositions
    {
        private OriginPlace[] positions = [];
        private int[] runs = []; // Where each component's positions begin, in Places where there are; then the end.
        private PartMap[] maps = [];
        private int mapCount;

        internal ulong Version { get; set; }

        // Whether the Type has more positions than the limit; its list is then not one to read.
        internal bool IsPast { get; set; }

        // Whether a position stands at two places: only then do the positions of a component not stand together, in its order.
        internal bool Joined { get; set; }

        // How many positions are a layer's that states no Origin.
        internal int Unstated { get; set; }

        // Whether Places are formed: of a Joined one, once a component's are asked.
        internal bool IsPlaced { get; private set; }

        // The positions that the components' positions stand for, one component's after the other.
        internal List<int> Places { get; private set; } = null!;

        internal int Count { get; private set; }

        internal ReadOnlySpan<OriginPlace> Positions => this.positions.AsSpan(0, this.Count);

        internal void Clear(int parts)
        {
            (this.mapCount, this.Count, this.Unstated, this.IsPast, this.Joined, this.IsPlaced) = (0, 0, 0, false, false, false);
            if (this.runs.Length <= parts)
            {
                this.runs = new int[parts + 1];
            }
        }

        internal void Keep(List<OriginPlace> list)
        {
            if (this.positions.Length < list.Count)
            {
                this.positions = new OriginPlace[list.Count];
            }

            this.Count = list.Count;
            list.CopyTo(this.positions);
        }

        internal List<int> Place()
        {
            this.Places ??= [];
            this.Places.Clear();
            this.IsPlaced = true;
            return this.Places;
        }

        internal void BeginRun(int component, int at) => this.runs[component] = at;

        internal (int First, int Count) RunOf(int component) => (this.runs[component], this.runs[component + 1] - this.runs[component]);

        internal ref PartMap Map(OwnPart part, int index, int stored, PairCase[] cases, out bool formed)
        {
            formed = true;
            for (var i = 0; i < this.mapCount; i++)
            {
                if (this.maps[i].Part == part && this.maps[i].Index == index && this.maps[i].Stored == stored && ReferenceEquals(this.maps[i].Cases, cases))
                {
                    return ref this.maps[i];
                }
            }

            if (this.mapCount == this.maps.Length)
            {
                Array.Resize(ref this.maps, Math.Max(2, this.mapCount * 2));
            }

            formed = false;
            this.maps[this.mapCount].Clear(part, index, stored, cases);
            return ref this.maps[this.mapCount++];
        }
    }
}
