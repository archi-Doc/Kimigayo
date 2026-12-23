// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the positions of a Type (SPEC 15.6.4, 15.3.5; PLAN G3008): where an Origin that may carry a Loan stands in it, which positions of a Type
// the positions of one of its parts stand for, and which ones of two Types that agree modulo Origins stand at one place. TyCtxt.Positions.cs is
// their one door.
// Input: interned Types after Bind, a Closure Type's captures as the Type itself states them; variances (PartVariance,
// OriginArgumentVariance); a declared Type's stored parts and its own parts as its declaration writes them (AdtDef over SelfType), and what
// its declaration puts at each slot (GenericSlot.Layers, OriginParameter.Layers).
// Output: Positions, in Type order: a borrow layer's, Slice's or pair layer's own Origin, then its target's; a declared Type's Origin arguments,
// then its Type arguments', every written one, whatever the declaration does with it; an abstract part's one hidden position, then its Origin
// arguments; every other Type's components'. None behind a raw layer or in a callable's signature. Two places with one Origin, or one abstract
// part, are one position (OriginPlace.Joins) where everything that a reader asks of an entry agrees: a fact that it is to ask is a member of the
// entry. A Loan at one is at both, and a store into one ends none. Many: this exclusive position stands at more than one place of the Type; whoever
// asks whether something came from another place counts the position itself as another place. PositionMap: per position of a part, the positions of
// the whole it stands for: one, `static` (a value of its own), a meet's operands', all of an argument's where the instance normalizes a projection
// over it or an identity premise gives the part another form, or none (behind a raw layer). PairPositions: of two Types
// that agree modulo Origins (MirTypes.Agree), each position of one with each of the other at a common place: a relation, for places that are one
// position in one Type may be several in the other (a `let` local opens a shared part once, a reassignable one at each place).
// Invariants: each position of either Type is in a pair. A walk takes a shared part once for each position it has in the whole, so a list, a map and a
// relation grow with the distinct parts and positions, not with the paths; only layers that state no Origin are a position at each place. A list is
// whole or none: a Type past PositionLimit has none, which PastPositionLimit says and every other member throws at. Rows are kept by the Type's
// dense id and formed once per pass (storageVersion), so a warm pass allocates nothing. A Type kind without a row, and an Origin that a declaration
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
internal readonly record struct OriginPlace(
    BoundOrigin? Origin, BoundType? Hidden, OriginVariance Variance, bool Exclusive, PositionLayers Layers, BindingSymbol? Pair = null, int ExclusiveLayers = 0, bool Repeated = false)
{
    /// <summary>Gets a value indicating whether only shared layers stand there, by what the declarations show.</summary>
    internal bool Shared => (this.Layers & PositionLayers.Exclusive) == 0;

    /// <summary>Gets a value indicating whether a value has a Loan that stands there: not at what the declarations name in the signature of a stored
    /// callable alone, which no storage has. A call still passes Loans on at it.</summary>
    internal bool Held => Holds(this.Layers);

    /// <summary>Gets a value indicating whether a call that is given the whole may write there: an exclusive position, below an outermost shared layer
    /// only one that the signature of a stored callable names which gives a value at an Origin of the call (<see cref="PositionLayers.Gives"/>). That a
    /// part is abstract, or that no declaration shows how it is stored, makes it none there: a call puts nothing at what stands in the target of a
    /// shared layer alone (SPEC 15.6).</summary>
    internal bool Written => this.Exclusive && !this.PastShared;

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

    private readonly List<int> stands = []; // Of the parts a walk is at, per position the one of the whole there, complemented where it does not join.
    private readonly HashSet<(int Given, int Taken, int From, int To)> metParts = []; // The parts a walk has taken, by Id, each with the position at its Key.
    private readonly List<PositionPair> partPairs = []; // StoredPositions' pairs.
    private readonly List<int> ordinals = []; // i at i, which OwnPositions' map reads.
    private TypePositions?[] typePositions = []; // By BoundType.Id.
    private int rowsFormed;

    /// <summary>Gets the parts that the walks forming the lists have taken, a whole among its parts; a list that is there already costs none.</summary>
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

    // Whether a Type has too many positions to list, which is not to have none.
    internal bool PastPositionLimit(BoundType? type) => type is not null && this.PositionsOf(type).IsPast;

    internal ReadOnlySpan<OriginPlace> Positions(BoundType? type) => type is null ? [] : this.Listed(type).Positions;

    // The position at one of a Type's own places, which come before its components': a layer's own Origin or an abstract part, then the Origin arguments.
    internal int OwnPosition(BoundType type, int place) => this.Listed(type).Place(place);

    // The positions of component `index`, a layer's target the first; behind a raw layer they stand for none.
    internal PositionMap ComponentPositions(BoundType type, int index)
        => type.IsPointer ? new(null, this.ordinals, -1, this.Listed(type.Components[index]).Count) : this.Listed(type).Component(index);

    // The positions of a Type as those of the whole of it, each standing for itself.
    internal PositionMap OwnPositions(BoundType type)
    {
        var count = this.Listed(type).Count;
        for (var i = this.ordinals.Count; i < count; i++)
        {
            this.ordinals.Add(i);
        }

        return new(null, this.ordinals, 0, count);
    }

    // Adds each position of `given` with each one at the same place of `taken`, or of what `taken` is a reference to (`behind`); false where the two are
    // not one form, and then not every one.
    internal bool PairPositions(BoundType given, BoundType taken, bool behind, List<PositionPair> pairs)
    {
        this.BeginWalk();
        var from = this.Enter(this.Listed(given));
        var to = this.Enter(this.Listed(taken));
        return behind ? this.PairParts(given, from, Part(taken, 0), this.Enter(this.Listed(taken), 0, to), pairs) : this.PairParts(given, from, taken, to, pairs);
    }

    // PairPositions of an upcast, whose target's payload is a base of the value's (`bases`, its StoredPositions): a position of the base that stands for
    // several of the payload's comes with each, one after the other.
    internal bool PairUpcast(BoundType given, BoundType taken, in PositionMap bases, List<PositionPair> pairs)
    {
        var (from, to) = (this.Listed(given), this.Listed(taken));
        for (var i = 0; i < Math.Min(from.Own, to.Own); i++)
        {
            pairs.Add(new(from.Place(i), to.Place(i)));
        }

        for (var i = 0; i < bases.Count; i++)
        {
            foreach (var j in bases.Of(i))
            {
                pairs.Add(new(j == PositionMap.Static ? j : from.Component(0).Of(j)[0], to.Component(0).Of(i)[0]));
            }
        }

        return from.Own == to.Own;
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
            this.BeginWalk();
            _ = this.Enter(row);
            if (this.OwnPartOf(self, part, index) is { } written)
            {
                this.MapWritten(new(self, type, row, cases), written, stored, this.Enter(this.Listed(stored)));
            }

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

    // What stands at a place of a part, `inner` in the part, below `outer`: the outermost layer that lends or shares stays. What stands in an
    // argument that only a signature names, only that signature names; what only a signature in it names stands where the argument stands.
    private static PositionLayers Under(PositionLayers outer, PositionLayers inner)
    {
        const PositionLayers first = PositionLayers.BelowShared | PositionLayers.BelowExclusive;
        var under = outer | ((outer & first) == PositionLayers.None ? inner : inner & ~first);
        return !OriginPlace.Holds(outer) ? outer : OriginPlace.Holds(inner) ? under : under & ~(PositionLayers.Exclusive | PositionLayers.Named);
    }

    // What a declaration puts above an argument of its slot (SPEC 15.6), by the ways to it that its storage shows: one past an exclusive layer
    // first decides; then one with no layer first, below which the argument's own layers count; past a shared layer first is then each one.
    // A signature that names the slot stays beside them (Named); where it alone does, it is all there is.
    private static PositionLayers AtSlot(PositionLayers slot)
    {
        var kept = slot & PositionLayers.Exclusive;
        kept |= (slot & PositionLayers.Signature) != 0 ? (slot & Signed) | PositionLayers.Named : PositionLayers.None;
        return (slot & PositionLayers.BelowExclusive) != 0 ? kept | PositionLayers.BelowExclusive
            : (slot & PositionLayers.Inline) != 0 ? kept
            : (slot & PositionLayers.BelowShared) != 0 ? kept | PositionLayers.BelowShared : slot;
    }

    private TypePositions Listed(BoundType type)
        => this.PositionsOf(type) is { IsPast: false } row ? row : throw new InvalidOperationException($"The positions of `{type}` are past the limit, which its reader did not ask (InternalInvariant).");

    private void BeginWalk()
    {
        this.stands.Clear();
        this.metParts.Clear();
    }

    // Adds the positions of a whole Type to `stands`, or those of component `index` of the part whose own begin at `at`; gives where they begin.
    private int Enter(TypePositions whole)
    {
        var begin = this.stands.Count;
        for (var i = 0; i < whole.Count; i++)
        {
            this.stands.Add(whole.Positions[i].Joins ? i : ~i);
        }

        return begin;
    }

    private int Enter(TypePositions part, int index, int at)
    {
        var begin = this.stands.Count;
        var map = part.Component(index);
        for (var i = 0; i < map.Count; i++)
        {
            this.stands.Add(this.stands[at + map.Of(i)[0]]);
        }

        return begin;
    }

    private int Stand(int at) => this.stands[at] is >= 0 and var position ? position : ~this.stands[at];

    // Whether the walk has taken two parts where they have the same positions of the wholes, or one part (`giver` null) beside what its declaration
    // writes. Where each position joins, the one at Key gives the others; a part with one that does not is met anew.
    private bool Met(BoundType given, int from, TypePositions? giver, BoundType taken, int to, TypePositions taker)
        => this.Joined(from, giver?.Count ?? 0) && this.Joined(to, taker.Count) &&
            !this.metParts.Add((given.Id, taken.Id, giver is null ? -1 : this.stands[from + giver.Key], this.stands[to + taker.Key]));

    private bool Joined(int at, int count) => !CollectionsMarshal.AsSpan(this.stands).Slice(at, count).ContainsAnyInRange(int.MinValue, -1);

    // PairPositions' walk of two parts, whose positions begin at `from` and `to` in `stands`.
    private bool PairParts(BoundType given, int from, BoundType taken, int to, List<PositionPair> pairs)
    {
        var (giver, taker) = (this.PositionsOf(given), this.PositionsOf(taken));
        if (giver.Count == 0 || taker.Count == 0 || giver.Own != taker.Own || giver.Components != taker.Components)
        {
            return giver.Count == 0 && taker.Count == 0;
        }

        if (this.Met(given, from, giver, taken, to, taker))
        {
            return true;
        }

        this.PairingWork++;
        for (var i = 0; i < giver.Own; i++)
        {
            pairs.Add(new(this.Stand(from + giver.Place(i)), this.Stand(to + taker.Place(i))));
        }

        var agree = true;
        for (var i = 0; agree && i < giver.Components; i++)
        {
            agree = this.PairParts(Part(given, i), this.Enter(giver, i, from), Part(taken, i), this.Enter(taker, i, to), pairs);
        }

        return agree;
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
            row.Clear();
            this.PositionWork++;
            this.WalkPositions(type, row);
            row.Version = this.positionsVersion;
            this.rowsFormed++;
        }

        return row;
    }

    private void WalkPositions(BoundType type, TypePositions row)
    {
        if (type.IsPointer || type.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem)
        {
            return; // SPEC 15.6, 5: a raw pointer's value carries no Loan; SPEC 15.6.4: a callable carries none in its signature's Origins.
        }

        if (type.IsAbstract && !type.IsPairLayer)
        {
            row.Add(new(null, type, OriginVariance.Covariant, true, PositionLayers.Exclusive)); // It may hold a layer that is written through.
            for (var i = 0; i < type.OriginArguments.Count; i++)
            {
                row.Add(new(type.OriginArguments[i], null, OriginVariance.Invariant, true, PositionLayers.Exclusive));
            }

            return;
        }

        var layers = this.LayersOf(type);
        if (HasOwnPosition(type))
        {
            row.Add(new(this.OuterOrigin(type), null, OriginVariance.Covariant, false, layers & PositionLayers.Exclusive, TyCtxt.PairBinder(type)));
        }

        if (TryPairLayer(type, out _, out var target))
        {
            this.AddComponent(row, target, IsInvariantLayer(type, this, null, default) ? OriginVariance.Invariant : OriginVariance.Covariant, layers, owned: false);
            return;
        }

        var schema = DeclaredSlots(type);
        if (!IsWalked(type.Kind))
        {
            throw new InvalidOperationException($"`{type}` ({type.Kind}) has no row of positions (InternalInvariant).");
        }

        // A Closure's components are its captures; its Origin arguments are what its signature names, no part of the value.
        for (var i = 0; type.Kind != BoundTypeKind.Closure && i < type.OriginArguments.Count; i++)
        {
            var at = ComposeVariance(OriginVariance.Covariant, this.OriginArgumentVariance(type, i, this));
            row.Add(new(type.OriginArguments[i], null, at, at == OriginVariance.Invariant, schema is null ? PositionLayers.None : AtSlot(schema.Origins[i].Layers)));
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.AddComponent(row, type.Components[i], this.PartVariance(type, i, this, null, default), schema is null ? layers : AtSlot(schema.GenericSlots[i].Layers), type.Semantics == SemanticsKind.Obj);
        }
    }

    // The positions of a component below `layers`, its whole's own layer or what stands above the slot that it fills; `owned`: below `obj`, no exclusive layer.
    private void AddComponent(TypePositions row, BoundType component, OriginVariance variance, PositionLayers layers, bool owned)
    {
        var part = this.PositionsOf(component);
        row.BeginRun(part.IsPast);
        for (var i = 0; i < part.Count && !row.IsPast; i++)
        {
            var position = part.Positions[i];
            var at = ComposeVariance(variance, position.Variance);
            var count = variance == OriginVariance.Invariant && !owned ? Math.Min(position.ExclusiveLayers + 1, 2) : position.ExclusiveLayers;
            row.Add(position with { Variance = at, Exclusive = position.Exclusive || at == OriginVariance.Invariant, Layers = Under(layers, position.Layers), ExclusiveLayers = count });
        }
    }

    // The one walk of a written Type: the positions of `part`, which begin at `at` in `stands`, over `written`, any Type that the declaration writes over
    // its own parameters, of which `part` is the Type in the instance. An own parameter's are its argument's, or behind the argument's layer for a pair's
    // target; a pair layer's own position is its argument's layer's, where the instance has that layer (a pair slot keeps one in every case, which its
    // part has as the case gives it, unless that is a pair slot's too: Binding.CaseType); a constructor both sides share is walked part by part. Else the
    // instance gives the written part a form of its own, a projection's or an identity premise's: each position stands for every one of what it names.
    private void MapWritten(in MappedInstance whole, BoundType written, BoundType part, int at)
    {
        var row = this.PositionsOf(part);
        if (row.Count == 0 || this.Met(written, 0, null, part, at, row))
        {
            return;
        }

        this.PairingWork++;
        var argument = ArgumentOf(whole.Self, written);
        if (argument < 0 && TryPairLayer(written, out var pair, out var target) && ArgumentOf(whole.Self, pair) is >= 0 and var layered)
        {
            var given = whole.Type.Components[layered];
            var cased = given.IsPairLayer && !part.IsPairLayer ? PairCase.Of(whole.Cases, given.Symbol!) : null;
            if (cased is { } semantics ? IsBorrow(semantics) : HasBorrowLayer(given))
            {
                this.MapOrigin(whole, written.Origin ?? this.OuterOrigin(whole.Self.Components[layered]), this.Stand(at + row.Place(0)));
            }

            var layer = cased is { } selected ? selected != SemanticsKind.Owner : given is { Kind: BoundTypeKind.Semantics } or { IsPairLayer: true };
            this.MapWritten(whole, target, layer ? Part(part, 0) : part, layer ? this.Enter(row, 0, at) : at);
            return;
        }

        var (from, count) = (0, whole.Row.Count);
        if ((argument >= 0 ? argument : ArgumentOf(whole.Self, written.AtomRoot)) is >= 0 and var named)
        {
            (from, count) = (this.Enter(whole.Row, named, 0), whole.Row.Component(named).Count);
        }

        if (argument >= 0)
        {
            var given = whole.Type.Components[argument];
            if (written.Kind == BoundTypeKind.TargetProjection && given is { Kind: BoundTypeKind.Semantics, IsPointer: false } or { IsPairLayer: true })
            {
                var layer = this.PositionsOf(given);
                (given, from, count) = (Part(given, 0), this.Enter(layer, 0, from), layer.Component(0).Count);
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
                this.MapOrigin(whole, written.Origin, this.Stand(at + row.Place(own++)));
            }

            for (var i = 0; i < written.OriginArguments.Count; i++)
            {
                this.MapOrigin(whole, written.OriginArguments[i], this.Stand(at + row.Place(own++)));
            }

            for (var i = 0; i < part.Components.Count; i++)
            {
                this.MapWritten(whole, written.Components[i], part.Components[i], this.Enter(row, i, at));
            }

            return;
        }

        for (var i = 0; i < row.Count; i++)
        {
            for (var k = 0; k < count; k++)
            {
                this.partPairs.Add(new(this.Stand(from + k), this.Stand(at + i)));
            }

            for (var k = 0; k < written.OriginArguments.Count; k++)
            {
                this.MapOrigin(whole, written.OriginArguments[k], this.Stand(at + i));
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
                this.partPairs.Add(new(whole.Row.Place(k), position));
                return;
            }
        }

        for (var j = 0; j < whole.Self.Components.Count; j++)
        {
            if (whole.Self.Components[j].IsPairLayer && ReferenceEquals(this.OuterOrigin(whole.Self.Components[j]), origin))
            {
                if (HasBorrowLayer(whole.Type.Components[j]))
                {
                    this.partPairs.Add(new(whole.Row.Component(j).Of(0)[0], position));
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

    // A declared Type whose part is mapped: its declaration's own Type, the instance, its positions and the view's cases that it reads.
    private readonly record struct MappedInstance(BoundType Self, BoundType Type, TypePositions Row, PairCase[] Cases);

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

    // A Type's positions, the one at each place, and the maps of its stored parts asked so far this pass; its storage is kept across passes.
    private sealed class TypePositions
    {
        private readonly List<OriginPlace> positions = [];
        private readonly List<int> places = []; // The position at each place: the Type's own, then those of each component's positions.
        private readonly List<int> runs = []; // Where each component's places begin.
        private PartMap[] maps = [];
        private int mapCount;

        internal ulong Version { get; set; }

        // Whether the Type has more positions than the limit; its list is then not one to read.
        internal bool IsPast { get; private set; }

        internal int Count => this.positions.Count;

        internal int Components => this.runs.Count;

        // The position whose place in a whole gives every other one's, for it shows most of what stands above the Type there: one that is not invariant,
        // which has no layer of the Type above it either, else one with the fewest.
        internal int Key { get; private set; }

        // The places that are no component's: a layer's own, Origin arguments, an abstract part.
        internal int Own => this.runs.Count == 0 ? this.places.Count : this.runs[0];

        internal ReadOnlySpan<OriginPlace> Positions => CollectionsMarshal.AsSpan(this.positions);

        internal void Clear()
        {
            this.positions.Clear();
            this.places.Clear();
            this.runs.Clear();
            (this.mapCount, this.IsPast, this.Key) = (0, false, 0);
        }

        internal void Add(in OriginPlace position)
        {
            var at = position.Joins ? Math.Max(this.Positions.IndexOf(position with { Repeated = false }), this.Positions.IndexOf(position with { Repeated = true })) : -1;
            if (at >= 0)
            {
                this.positions[at] = position with { Repeated = true };
            }
            else
            {
                at = this.Count;
                this.IsPast |= at == PositionLimit;
                this.positions.Add(position);
                this.Key = Above(position) < Above(this.positions[this.Key]) ? at : this.Key;
            }

            this.places.Add(at);

            static int Above(in OriginPlace position) => position.Variance == OriginVariance.Invariant ? 1 + position.ExclusiveLayers : 0;
        }

        // Begins the next component's places; one past the limit makes the whole one too.
        internal void BeginRun(bool past)
        {
            this.IsPast |= past;
            this.runs.Add(this.places.Count);
        }

        // The position at one of the Type's own places.
        internal int Place(int own) => this.places[own];

        internal PositionMap Component(int index)
        {
            var first = index < this.Components ? this.runs[index] : this.places.Count;
            return new(null, this.places, first, (index + 1 < this.Components ? this.runs[index + 1] : this.places.Count) - first);
        }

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
