// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the positions of a Type (SPEC 15.6.4, 15.3.5; PLAN G3008): where an Origin that may carry a Loan stands in it, which positions of a Type
// the positions of one of its parts stand for, and which ones of two Types that agree modulo Origins stand at one place. TyCtxt.Positions.cs is
// their one door.
// Input: interned Types after Bind, a Closure Type's captures as the Type itself states them; variances (PartVariance,
// OriginArgumentVariance); a declared Type's stored parts and its own parts as its declaration writes them (AdtDef over SelfType), and what
// its declaration puts at each slot (GenericSlot.Layers, OriginParameter.Layers) and keeps by a projection (DeclarationSchema.Kept).
// Output: Positions, in Type order: a borrow layer's, Slice's or pair layer's own Origin, then its target's; a declared Type's Origin arguments,
// then its Type arguments', every written one, whatever the declaration does with it, then those of what each projection that the declaration keeps is at the Type (KeptParts), as if
// it were one argument more; an abstract part's one hidden position, then its Origin arguments and those of the projections that its subject is (NamedArgument); every other Type's
// components'. None in a callable's signature, and none behind a raw layer but one of a kept projection (KeptPointer). Two places with one Origin, or one abstract
// part, are one position (OriginPlace.Joins) where everything that a reader asks of an entry agrees: a fact that it is to ask is a member of the
// entry. A Loan at one is at both, and a store into one ends none. Many: this exclusive position stands at more than one place of the Type; whoever
// asks whether something came from another place counts the position itself as another place. PositionMap: per position of a part, the positions of
// the whole it stands for: one, `static` (a value of its own), a meet's operands', all of an argument's where an identity premise gives the part another form
// or nothing is kept for a projection over it (Grows), or none (behind a raw layer). PairPositions: of two Types
// that agree modulo Origins (MirTypes.Agree), each position of one with each of the other at a common place: a relation, for places that are one
// position in one Type may be several in the other (a `let` local opens a shared part once, a reassignable one at each place).
// Invariants: each position of either Type is in a pair. What a declaration keeps is read only once the conformances stand (keptReady), and of no Type that grows without
// end by it (Grows), which is read as if its declaration kept nothing: a list that meets one is short, which a contract asks (TypePositions.IsShort). A Type without a place of its own has its list from its parts' lists, which are formed first;
// one with a place of its own by one walk from the whole down, which carries what stands above each part (AbovePart), takes a part's list that is
// there and forms none. Pairs and maps are found by the same walk, which asks parts' lists only where the whole has a layer that states no Origin, to
// count those before a part (Below). No walk goes into a part without a position (HasPosition), and each takes a shared part once more where it
// stands at a second place, and a pairing takes two parts once for each place of both, so a list, a map and a relation grow with the distinct parts and
// positions, not with the paths; only layers that state no Origin are a position at each place. A list is whole or none: a Type past PositionLimit has
// none, which PastPositionLimit says and every other member throws at. Rows are kept by the Type's dense id and formed once per positionsVersion,
// so a warm pass allocates nothing. A Type kind without a row, and an Origin that a declaration
// writes and its own Type does not have, throw (InternalInvariant): no position would lose a Loan; a stored part without one throws where Binding is complete (Unplaced). IsCalleeOrigin: which Origins of a callee's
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
/// <param name="Naming">The abstract part in whose name the Origin stands; null for every other position.</param>
internal readonly record struct OriginPlace(
    BoundOrigin? Origin, BoundType? Hidden, OriginVariance Variance, bool Exclusive, PositionLayers Layers, BindingSymbol? Pair = null, int ExclusiveLayers = 0, bool Repeated = false, BoundType? Naming = null)
{
    /// <summary>Gets the abstract part whose value has what stands there, at its hidden position or at an Origin of its name: what is proven of the part (that it is Owned, or Copy) is proven of
    /// both. Null for every other position.</summary>
    internal BoundType? Part => this.Hidden ?? this.Naming;

    /// <summary>Gets a value indicating whether only shared layers stand there, by what the declarations show: a raw layer past a shared one is none that is written
    /// through (SPEC 15.6.2), a `uniq` is one at any depth.</summary>
    internal bool Shared => (this.Layers & (PositionLayers.Exclusive | PositionLayers.Written)) == 0;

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
    /// place is both written through and past no shared layer (<see cref="PositionLayers.Written"/>).</summary>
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
    private readonly List<BoundType> reached = []; // What a walk of Grows has met, one's inside another's after it.
    private TypePositions?[] typePositions = []; // By BoundType.Id.
    private ulong[] held = []; // By BoundType.Id, of a Type without a place of its own: twice the version, and one more where it has a position.
    private int rowsFormed;
    private string? unplaced; // The Bind's first stored part without a position (Unplaced).

    /// <summary>Gets the parts that the walks forming the lists have taken, a whole among its parts, and those of Grows; a list that is there already costs none.</summary>
    internal long PositionWork { get; private set; }

    /// <summary>Gets the pairs of parts that the walks of the pairings and of the maps have taken.</summary>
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

    // The number of the Origin arguments that a Type names itself: its own, then those of each projection that its subject is. SPEC 15.2.3: what an unresolved projection may
    // store has an Origin of any of them, so a Loan at one is the part's at any depth.
    internal static int NamedArguments(BoundType type)
        => type.OriginArguments.Count + (type is { Kind: BoundTypeKind.AssociatedProjection, Components: [{ Kind: BoundTypeKind.AssociatedProjection } subject, ..] } ? NamedArguments(subject) : 0);

    // Whether a Type has too many positions to list, which is not to have none.
    internal bool PastPositionLimit(BoundType? type) => type is not null && this.PositionsOf(type).IsPast;

    // Whether a Type has a position, which its list is not formed for: a place of its own is one, else a part's. One whose declaration keeps a projection counts as one that
    // has: what it keeps may hold the Type itself, and no walk ends by this answer alone. So does `p@s` before a case of it is chosen, for a list is of one case: in one of them it borrows.
    internal bool HasPosition(BoundType type)
    {
        if (type.Kind == BoundTypeKind.SemanticsAdaptation)
        {
            return true;
        }

        var (own, parts) = PlacesOf(type);
        if (own > 0 || this.Keeper(type) is not null)
        {
            return true;
        }

        if (parts == 0)
        {
            return false;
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

    // The positions of a Type as those of the whole of it, each standing for itself.
    internal PositionMap OwnPositions(BoundType type) => new(null, this.OrdinalsTo(this.Listed(type).Count), 0, this.Listed(type).Count);

    // Adds each position of `given` with each one at the same place of `taken`, or of what `taken` is a reference to (`behind`). Where two parts are not
    // one form, as a premise may give one of them, nothing shows which positions are one place: each of the one is added with each of the other, and
    // the answer is false. The parts that two Types name say whether they are one; what a declaration keeps is no part of that, for the Origins alone may decide
    // which path of the subject gives its form, and some are open in one of the two (SPEC 8.9.2; PLAN G4280).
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
        var (from, to) = (PlacesOf(given).Own, PlacesOf(taken).Own);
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
            var written = this.OwnPartOf(self, part, index) is { } own ? this.StoredForm(own, this.scopes[type.Symbol!.Declaration]) : null;
            this.partPairs.Clear();
            this.BeginPairs(row, this.Listed(stored));
            if (written is not null)
            {
                this.MapWritten(new(self, type, cases), written, stored, AbovePart.Whole);
            }

            this.EndPairs();
            map.Set(this.PositionsOf(stored).Count, this.partPairs);
            for (var i = 0; written is not null && i < map.Count; i++)
            {
                // No position reads as one behind a raw layer: only a layer that states no Origin, one that Binding left unbound, and what a callable's signature alone names stand for none.
                if (map.Starts[i] == map.Starts[i + 1] && this.Listed(stored).Positions[i] is { Joins: true, Held: true, Origin: not { Kind: OriginKind.Unbound } } place)
                {
                    this.Unplaced($"`{place.Origin?.Name ?? place.Hidden!.ToString()}` of `{stored}` stands at no position of `{type}`, whose declaration stores `{written}` (InternalInvariant).");
                }
            }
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
            ((RoleOf(origin) == ProjectionRole.ClosureValue || SolvedAtCalls(origin)) && !RunsIn(origin, body));
    }

    // Whether a Type is a borrow or a pair layer, whose position a pair binder's own Origin is where the Type is the binder's argument.
    private static bool HasBorrowLayer(BoundType type) => type.IsPairLayer || (type.Kind == BoundTypeKind.Semantics && IsBorrow(type.Semantics));

    // Whether a Type of the kind has its Origin arguments' and its components' positions: a list of the kinds that do, so a new kind states its row.
    private static bool IsWalked(BoundTypeKind kind) => kind switch
    {
        BoundTypeKind.Primitive or BoundTypeKind.Nominal or BoundTypeKind.Constructed or BoundTypeKind.Semantics => true,
        BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Array or BoundTypeKind.Slice => true,
        BoundTypeKind.Dictionary or BoundTypeKind.Range or BoundTypeKind.Closure or BoundTypeKind.KeptPointer => true,
        _ => false,
    };

    // How many places of its own a Type has, which come first, and how many parts that it names itself its other ones are in.
    private static (int Own, int Parts) PlacesOf(BoundType type)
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
            return (1 + NamedArguments(type), 0);
        }

        // A Closure's components are its captures; its Origin arguments are what its signature names, no part of the value.
        return IsWalked(type.Kind) ? ((HasOwnPosition(type) ? 1 : 0) + (type.Kind == BoundTypeKind.Closure ? 0 : type.OriginArguments.Count), type.Components.Count)
            : throw new InvalidOperationException($"`{type}` ({type.Kind}) has no row of positions (InternalInvariant).");
    }

    // One of the Origin arguments that a Type names itself, by its number (NamedArguments).
    private static BoundOrigin NamedArgument(BoundType type, int index)
        => index < type.OriginArguments.Count ? type.OriginArguments[index] : NamedArgument(type.Components[0], index - type.OriginArguments.Count);

    // The slots of a struct's or an enum's declaration, which a Type of it gives its arguments to; null for every other Type.
    private static DeclarationSchema? DeclaredSlots(BoundType type) => type.Kind is BoundTypeKind.Nominal or BoundTypeKind.Constructed ? type.Symbol?.Schema : null;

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
    // A signature that names the slot stays beside them (Named); where it alone does, it is all there is.
    private static PositionLayers AtSlot(PositionLayers slot)
    {
        var kept = slot & WrittenThrough;
        kept |= (slot & PositionLayers.Signature) != 0 ? (slot & Signed) | PositionLayers.Named : PositionLayers.None;
        return (slot & PositionLayers.BelowExclusive) != 0 ? kept | PositionLayers.BelowExclusive
            : (slot & PositionLayers.Inline) != 0 ? kept
            : (slot & PositionLayers.BelowShared) != 0 ? kept | PositionLayers.BelowShared : slot;
    }

    // SPEC 23.1.2, DECISIONS BU-102: a stored part without a position rests on a Binding failure, and no Loan is in it; in a complete compilation it throws, here or at the end of the Bind that read it (ComposeResult).
    private void Unplaced(string part)
    {
        this.unplaced ??= part;
        if (this.Result.IsComplete)
        {
            throw new InvalidOperationException(part);
        }
    }

    // The part of an instance that a Type which its declaration writes names: an own parameter, or the target of an own pair, or a projection that it keeps; -1 for none.
    private int ArgumentOf(in MappedInstance whole, BoundType? written)
    {
        var self = whole.Self;
        if (written is { Kind: BoundTypeKind.AssociatedProjection } && this.KeptSlots(whole.Type) is { } schema)
        {
            for (var i = 0; i < schema.Kept.Count; i++)
            {
                if (ReferenceEquals(schema.Kept[i].Projection, written))
                {
                    return self.Components.Count + i;
                }
            }
        }

        var index = self.Components.Count - 1;
        while (index >= 0 && !ReferenceEquals(self.Components[index], written) &&
            !(TryPairLayer(self.Components[index], out _, out var target) && ReferenceEquals(target, written)))
        {
            index--;
        }

        return index;
    }

    // SPEC 15.3.5, 15.6 (PLAN G4072): the declaration of a Type where it has projections to keep (DeclarationSchema.Keeps); null for every other Type, and before the conformances stand.
    private DeclarationSchema? Keeper(BoundType type) => this.keptReady && DeclaredSlots(type) is { Keeps: true } schema ? schema : null;

    // The same where the Type has what its declaration keeps, each one more part of it, after its components: not where it grows.
    private DeclarationSchema? KeptSlots(BoundType type) => this.Keeper(type) is { } schema && !this.Grows(type) ? schema : null;

    // SPEC 15.6, 8.15.3 (PLAN G4072): whether what declarations keep leads from a declared Type to ever new ones: to a kept part that is higher than a key may be, to more Types that
    // keep something than there may be keys of one definition, or to a declaration that says so itself (DeclarationSchema.IsKeptPast). It is asked of the Type's general form, so
    // two Types that differ in their Origins alone have one answer, and the same parts; and each leads to no more Types than that form does, so every walk ends. One that grows is
    // read as if its declaration kept nothing, and a list that meets it says that it is short (TypePositions.IsShort).
    private bool Grows(BoundType type)
    {
        var row = this.RowOf(type);
        if (row.GrowthVersion != this.positionsVersion)
        {
            var general = this.GeneralForm(type);
            var grows = general is null || (ReferenceEquals(general, type) ? this.LeadsOn(type) : this.Grows(general));
            (row.GrowthVersion, row.Grows) = (this.positionsVersion, grows);
        }

        return row.Grows;
    }

    // A Type with an Origin of its own at every place where one stands, whatever stands there: one form for all Types that differ in their Origins alone, each of which is an image of
    // it. Null for a Type with too many places, which counts as one that grows.
    private BoundType? GeneralForm(BoundType type)
    {
        var places = new OwnPlaces(this);
        var general = places.Part(type, OriginVariance.Covariant);
        return places.Count > TyCtxt.FlowBound ? null : general;
    }

    // Grows of a Type in its general form, by one walk over what is reached from it, which a chain of kept parts makes long, not deep. Where that does not grow, what a Type
    // among it reaches is a part of it: each that is its own general form is noted. Any other is asked by its form, which may lead to more.
    private bool LeadsOn(BoundType type)
    {
        var (start, kept, grows) = (this.reached.Count, 0, false);
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            Reach(type);
            for (var next = start; !grows && next < this.reached.Count; next++)
            {
                this.PositionWork++;
                var part = this.reached[next];
                for (var i = 0; i < PlacesOf(part).Parts; i++)
                {
                    Reach(Part(part, i));
                }

                // SPEC 8.9.2 (PLAN G4280, G4307): a projection that its Self's paths leave open, for the Origins or for what a path waits for, leads on as each one gives it.
                foreach (var item in part.Kind == BoundTypeKind.AssociatedProjection ? this.PathItems(part, this.EffectPremises(null)) : [])
                {
                    if (item is not null)
                    {
                        grows |= item.Height > TyCtxt.KeyHeightLimit;
                        Reach(this.WithRawLayers(item, BoundTypeKind.KeptPointer));
                    }
                }

                if (this.Keeper(part) is { } schema)
                {
                    grows = schema.IsKeptPast || ++kept > TyCtxt.KeyCountLimit;
                    for (var i = 0; !grows && i < schema.Kept.Count; i++)
                    {
                        grows = this.KeptParts(part, schema)[i].Height > TyCtxt.KeyHeightLimit;
                        Reach(this.KeptParts(part, schema)[i]);
                    }
                }
            }

            for (var i = start; !grows && i < this.reached.Count; i++)
            {
                if (this.Keeper(this.reached[i]) is not null && ReferenceEquals(this.GeneralForm(this.reached[i]), this.reached[i]))
                {
                    (this.RowOf(this.reached[i]).GrowthVersion, this.RowOf(this.reached[i]).Grows) = (this.positionsVersion, false);
                }
            }

            return grows;
        }
        finally
        {
            this.visitedParts.End(query);
            this.reached.RemoveRange(start, this.reached.Count - start);
        }

        void Reach(BoundType part)
        {
            if (!this.visitedParts.TryGet(part, query, out _))
            {
                this.visitedParts.Set(part, query, 1);
                this.reached.Add(part);
            }
        }
    }

    // How many parts a Type has: those that it names itself, then what its declaration keeps.
    private int PartsIn(BoundType type) => PlacesOf(type).Parts + (this.KeptSlots(type)?.Kept.Count ?? 0);

    private BoundType PartOf(BoundType type, int index)
        => this.KeptSlots(type) is { } schema && index >= type.Components.Count ? this.KeptParts(type, schema)[index - type.Components.Count] : Part(type, index);

    // What the projections that the declaration keeps are at a Type of it. Every borrow layer in one states its Origin, as a declaration's Types and a use's arguments do (SPEC 15.4;
    // MissingOriginBinding_Kd): only a borrow that MIR makes for itself states none, the outermost layer of a whole. So a walk keeps its note of a part that is met in itself (WalkPart).
    private BoundType[] KeptParts(BoundType type, DeclarationSchema schema)
    {
        var row = this.RowOf(type);
        if (row.KeptVersion != this.positionsVersion)
        {
            row.Kept = row.Kept.Length == schema.Kept.Count ? row.Kept : new BoundType[schema.Kept.Count];
            for (var i = 0; i < row.Kept.Length; i++)
            {
                row.Kept[i] = this.KeptPart(schema.Kept[i].Projection, type, reader: null);
            }

            row.KeptVersion = this.positionsVersion;
        }

        return row.Kept;
    }

    // What a kept projection is at `type`, as the declaration `reader` reads it, where there is one: a Type without a position where it names none there. Each raw layer in it is a
    // KeptPointer, for what stands behind it counts as what a Field writes there; one in a Type argument shows nothing.
    private BoundType KeptPart(BoundType projection, BoundType type, Koto? reader)
    {
        var part = this.KeptType(projection, this.WithRawLayers(type, BoundTypeKind.Semantics));
        return part is null ? BoundType.Unit : this.WithRawLayers(reader is null ? part : this.StoredForm(part, this.scopes[reader]), BoundTypeKind.KeptPointer);
    }

    // A Type with each raw layer that a value of it has as one of `kind`, a raw pointer's or KeptPointer.
    private BoundType WithRawLayers(BoundType type, BoundTypeKind kind)
    {
        var query = this.rewrittenParts.Begin(this.storageVersion);
        try
        {
            return this.RawLayersIn(type, kind, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
        }
    }

    private BoundType RawLayersIn(BoundType type, BoundTypeKind kind, uint query)
    {
        if (type.Components.Count == 0 || (type.IsAbstract && !type.IsPairLayer) || type.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem or BoundTypeKind.Closure)
        {
            return type;
        }

        if (this.rewrittenParts.TryGet(type, query, out var known))
        {
            return known!;
        }

        var components = this.RentTypes(type.Components.Count);
        try
        {
            for (var i = 0; i < type.Components.Count; i++)
            {
                components[i] = this.RawLayersIn(type.Components[i], kind, query);
            }

            var parts = components.AsSpan(0, type.Components.Count);
            var result = type.IsPointer || type.Kind == BoundTypeKind.KeptPointer ? this.types.Intern(kind, null, SemanticsKind.Raw, parts)
                : this.types.Rebuild(type, parts, type.Origin, (BoundOrigin[])type.OriginArguments);
            this.rewrittenParts.Set(type, query, result);
            return result;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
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
        var (own, named) = PlacesOf(given);
        var parts = this.PartsIn(given);
        var (gives, takes) = (this.HasPosition(given), this.HasPosition(taken));
        if (!gives || !takes)
        {
            return !gives && !takes;
        }

        if (!this.metParts.Add((given.Id, from, taken.Id, to)))
        {
            return true;
        }

        this.PairingWork++;
        if ((own, parts) != (PlacesOf(taken).Own, this.PartsIn(taken)))
        {
            this.formedFrom.Clear();
            this.formedTo.Clear();
            this.Stands(this.givers, given, from, this.formedFrom);
            this.Stands(this.takers, taken, to, this.formedTo);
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

        var agree = true;
        for (var i = 0; i < parts; i++)
        {
            agree &= this.PairParts(this.PartOf(given, i), this.Below(this.givers, from, given, i), this.PartOf(taken, i), this.Below(this.takers, to, taken, i), pairs) || i >= named;
        }

        return agree;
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

    // What stands above part `index` of a part that stands at `at` in a whole.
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
            unstated += this.PositionsOf(this.PartOf(type, i)).Unstated;
        }

        return below with { Unstated = unstated };
    }

    private AbovePart Below(in AbovePart at, BoundType type, int index)
    {
        var schema = type.IsPairLayer ? null : DeclaredSlots(type);
        var (variance, layers) = index >= schema?.GenericSlots.Count ? (schema.Kept[index - schema.GenericSlots.Count].Variance, AtSlot(schema.Kept[index - schema.GenericSlots.Count].Layers))
            : (!type.IsPairLayer ? this.PartVariance(type, index, this, null, default) : IsInvariantLayer(type, this, null, default) ? OriginVariance.Invariant : OriginVariance.Covariant,
                schema is null ? this.LayersOf(type) : AtSlot(schema.GenericSlots[index].Layers));
        var exclusive = variance == OriginVariance.Invariant && type.Semantics != SemanticsKind.Obj ? 1 : 0; // `obj` owns its target.
        return new(ComposeVariance(at.Variance, variance), Under(at.Layers, layers), Math.Min(at.ExclusiveLayers + exclusive, 2), 0);
    }

    // What stands at an own place of a Type, in the Type alone.
    private OriginPlace OwnPlace(BoundType type, int place)
    {
        if (type.IsAbstract && !type.IsPairLayer)
        {
            return place == 0 ? new(null, type, OriginVariance.Covariant, true, WrittenThrough) // It may hold a layer that is written through.
                : new(NamedArgument(type, place - 1), null, OriginVariance.Invariant, true, WrittenThrough, Naming: type);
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

    private TypePositions RowOf(BoundType type)
    {
        if (type.Id >= this.typePositions.Length)
        {
            Array.Resize(ref this.typePositions, Math.Max(type.Id + 1, this.typePositions.Length * 2));
        }

        return this.typePositions[type.Id] ??= new();
    }

    private TypePositions PositionsOf(BoundType type)
    {
        var row = this.RowOf(type);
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
    // cost the square of the levels: it is one walk from the whole down, where what stands above a part is known as the part is met. So is what a declaration
    // keeps, which may hold the Type itself.
    private void FormList(BoundType type, TypePositions row)
    {
        var (own, parts) = PlacesOf(type);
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
        this.WalkKept(type, AbovePart.Whole);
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

    private void WalkKept(BoundType type, in AbovePart at)
    {
        this.forming.Row.IsShort |= this.Keeper(type) is not null && this.Grows(type);
        for (var i = PlacesOf(type).Parts; i < this.PartsIn(type); i++)
        {
            this.WalkPart(this.PartOf(type, i), this.Below(at, type, i));
        }
    }

    // A part of the whole: a second time where it stands at a second place, for its positions then stand at two, and no more, but where a layer in it
    // states no Origin, a position at each place. One that is met in itself stands at a second place too. A list that it has is taken as it is.
    private void WalkPart(BoundType type, in AbovePart at)
    {
        var row = this.forming.Row;
        var (own, parts) = PlacesOf(type);
        var again = this.walked.TryGetValue((type.Id, at), out var twice);
        if (row.IsPast || twice || !this.HasPosition(type))
        {
            return;
        }

        var unstated = row.Unstated;
        this.walked[(type.Id, at)] = again;
        if (type.Id < this.typePositions.Length && this.typePositions[type.Id] is { IsPast: false } listed && listed.Version == this.positionsVersion)
        {
            row.IsShort |= listed.IsShort;
            foreach (ref readonly var position in listed.Positions)
            {
                this.forming.Add(at.Lift(position));
            }
        }
        else
        {
            this.PositionWork++;
            this.WalkOwn(type, at, own);
            for (var i = 0; i < parts; i++)
            {
                this.WalkPart(Part(type, i), this.Below(at, type, i));
            }

            this.WalkKept(type, at);
        }

        if (row.Unstated != unstated)
        {
            this.walked.Remove((type.Id, at));
        }
    }

    // The positions that those of each component stand for, of a Type with a position at two places.
    private void FormPlaces(BoundType type, TypePositions row)
    {
        var parts = PlacesOf(type).Parts;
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

    // The Type that decides a written layer in the instance: the argument of an own pair or Type parameter, with the outer Origin that the declaration gives it, or what the projection
    // that a made selector stands for (SPEC 8.1.2) is there, kept or not: its layer writes its Origin. Null for none.
    private BoundType? FilledAt(in MappedInstance whole, BoundType pair, out BoundOrigin? outer)
    {
        var argument = pair.NamesAssociatedProjection ? -1 : this.ArgumentOf(whole, pair);
        outer = argument >= 0 ? this.OuterOrigin(whole.Self.Components[argument]) : null;
        return argument >= 0 ? whole.Type.Components[argument] : pair.NamesAssociatedProjection ? this.KeptPart(pair, whole.Type, reader: null) : null;
    }

    // The one walk of a written Type: the positions of `part`, which stands at `at` in the stored part, over `written`, any Type that the declaration writes over
    // its own parameters, of which `part` is the Type in the instance. An own parameter's are its argument's, or behind the argument's layer for a pair's
    // target; a pair layer's own position is its argument's layer's, where the instance has that layer (a pair slot keeps one in every case, which its
    // part has as the case gives it, unless that is a pair slot's too: Binding.CaseType), so an own pair whose argument is a layer goes layer by layer
    // too: in the owner case its part is the target alone; a projection's are what the declaration keeps it as; a constructor both sides share is walked part by
    // part. Else an identity premise gives the written part a form of its own in the instance: each position stands for every one of what it names.
    private void MapWritten(in MappedInstance whole, BoundType written, BoundType part, in AbovePart at)
    {
        if (!this.HasPosition(part) || !this.metParts.Add((written.Id, default, part.Id, at)))
        {
            return;
        }

        this.PairingWork++;
        var argument = this.ArgumentOf(whole, written);
        if (argument < 0 && written.Kind == BoundTypeKind.AssociatedProjection && this.keptReady && !this.Grows(whole.Type))
        {
            // No declaration keeps what a callable's signature alone names (KeptSlot), and no Loan is there.
            if (OriginPlace.Holds(at.Layers))
            {
                this.Unplaced($"`{whole.Self}` stores `{written}`, which its declaration does not keep (InternalInvariant).");
            }

            return;
        }

        if ((argument < 0 || this.PartOf(whole.Type, argument).IsPairLayer) &&
            TryPairLayer(written, out var pair, out var target) && this.FilledAt(whole, pair, out var outer) is { } filled)
        {
            var cased = filled.IsPairLayer && !part.IsPairLayer ? PairCase.Of(whole.Cases, filled.Symbol!)?.Semantics : null;
            if (cased is { } semantics ? IsBorrow(semantics) : HasBorrowLayer(filled))
            {
                this.MapOrigin(whole, written.Origin ?? outer, this.Stand(this.takers, part, at, 0));
            }

            var layer = cased is { } selected ? selected != SemanticsKind.Owner : filled is { Kind: BoundTypeKind.Semantics or BoundTypeKind.KeptPointer } or { IsPairLayer: true };
            this.MapWritten(whole, target, layer ? Part(part, 0) : part, layer ? this.Below(this.takers, at, part, 0) : at);
            return;
        }

        var (given, from) = (whole.Type, AbovePart.Whole);
        if ((argument >= 0 ? argument : this.ArgumentOf(whole, written.AtomRoot)) is >= 0 and var named)
        {
            (given, from) = (this.PartOf(whole.Type, named), this.Below(this.givers, from, whole.Type, named));
        }

        if (argument >= 0)
        {
            if (written.Kind == BoundTypeKind.TargetProjection && given is { Kind: BoundTypeKind.Semantics, IsPointer: false } or { IsPairLayer: true })
            {
                (given, from) = (Part(given, 0), this.Below(this.givers, from, given, 0));
            }

            var formed = this.partPairs.Count;
            if (this.PairParts(given, from, part, at, this.partPairs))
            {
                return;
            }

            this.partPairs.RemoveRange(formed, this.partPairs.Count - formed);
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

            var parts = PlacesOf(part).Parts;
            for (var i = 0; i < this.PartsIn(part); i++)
            {
                var one = i < parts ? Part(written, i) : this.KeptPart(DeclaredSlots(written)!.Kept[i - parts].Projection, written, whole.Self.Symbol!.Declaration);
                this.MapWritten(whole, one, this.PartOf(part, i), this.Below(this.takers, at, part, i));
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

    // GeneralForm's rewrite: a numbered Origin at each place, by their order. One that a call of a part chooses is no place of the Type.
    private struct OwnPlaces(Binding binding) : IPartRewrite
    {
        internal int Count { get; private set; }

        public BoundOrigin Origin(BoundOrigin origin, OriginVariance variance, int place = -1) => origin.IsPerCall ? origin : binding.types.Placeholder(this.Count++, atStatic: false);

        public BoundType Part(BoundType part, OriginVariance variance, in PartSite at = default)
            => !part.RelatesOrigin || this.Count > TyCtxt.FlowBound ? part
                : part.Kind == BoundTypeKind.Parameter ? binding.OpenPart(part, variance, ref this) : binding.RebuildEachPart(part, variance, ref this);
    }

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

        // What the projections that the Type's declaration keeps are at it (KeptParts), of the version KeptVersion.
        internal BoundType[] Kept { get; set; } = [];

        internal ulong KeptVersion { get; set; }

        internal bool Grows { get; set; } // Binding.Grows, of the version GrowthVersion.

        internal ulong GrowthVersion { get; set; }

        // Whether the Type has more positions than the limit; its list is then not one to read.
        internal bool IsPast { get; set; }

        // Whether a Type in it grows (Binding.Grows), so that no position shows what its declaration keeps.
        internal bool IsShort { get; set; }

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
            (this.mapCount, this.Count, this.Unstated, this.IsPast, this.IsShort, this.Joined, this.IsPlaced) = (0, 0, 0, false, false, false, false);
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
