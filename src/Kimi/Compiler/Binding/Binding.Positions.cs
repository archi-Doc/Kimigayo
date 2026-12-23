// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the positions of a Type (SPEC 15.6.4, 15.3.5; PLAN G3008): where an Origin that may carry a Loan stands in it, and which positions
// of a Type the positions of one of its parts stand for. TyCtxt.Positions.cs is their one door.
// Input: interned Types after Bind, a Closure Type's captures as the Type itself states them; variances (PartVariance,
// OriginArgumentVariance); a declared Type's stored parts and its own parts as its declaration writes them (AdtDef over SelfType), and what
// its declaration puts at each slot (GenericSlot.Layers, OriginParameter.Layers).
// Output: Positions, in Type order: a borrow layer's, Slice's or pair layer's own Origin, then its target's; a declared Type's Origin arguments,
// then its Type arguments', every written one, whatever the declaration does with it; an abstract part's one hidden position, then its Origin
// arguments; every other Type's components'. None behind a raw layer or in a callable's signature. PositionMap: per position of a part, the
// positions of the whole it stands for: one, `static` (a value of its own), a meet's operands', all of an argument's where the instance
// normalizes a projection over it or an identity premise gives the part another form, or none (behind a raw layer).
// Invariants: two Types that agree modulo Origins (MirTypes.Agree) have lists of one length, position by position the same place; rows are
// kept by the Type's dense id and formed once per pass (storageVersion), so a warm pass allocates nothing. A Type kind without a row, and an Origin that a
// declaration writes and its own Type does not have, throw (InternalInvariant): no position would lose a Loan. IsCalleeOrigin: which Origins of a
// callee's signature are no atoms of the calling body.
// Must not: judge a relation, resolve an Origin at a use, read a body, or decide which positions a Loan is in. A hidden position is exclusive
// whatever its Type's Owned proof says: a Type gives no scope to prove it in, and exclusive is the answer that only joins more.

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
internal readonly record struct OriginPlace(BoundOrigin? Origin, BoundType? Hidden, OriginVariance Variance, bool Exclusive, PositionLayers Layers, BindingSymbol? Pair = null)
{
    /// <summary>Gets a value indicating whether the declarations do not show how what stands there is stored.</summary>
    internal bool Open => (this.Layers & PositionLayers.Open) != 0;

    /// <summary>Gets a value indicating whether only shared layers stand there, and it is not open.</summary>
    internal bool Shared => (this.Layers & (PositionLayers.Exclusive | PositionLayers.Open)) == 0;

    /// <summary>Gets a value indicating whether a value has a Loan that stands there: not at what the declarations name in the signature of a stored
    /// callable alone, which no storage has. A call still passes Loans on at it.</summary>
    internal bool Held => this.Layers != PositionLayers.Signature;

    /// <summary>Gets a value indicating whether a call that is given the whole may write there: an exclusive position, below an outermost shared layer
    /// only one that a stored callable's signature names or that no declaration shows to be stored. That a part is abstract makes it none there:
    /// whatever it is, safe code writes nothing past a shared layer (SPEC 15.6.2).</summary>
    internal bool Written => this.Exclusive && (this.Layers & (PositionLayers.BelowShared | PositionLayers.Signature)) != PositionLayers.BelowShared;
}

/// <summary>Per position of a part, the positions of the whole Type it stands for, or <see cref="Static"/>; valid until the next pass.</summary>
/// <param name="starts">Where each position's run begins in <paramref name="items"/>, the last one's end after it; null for a part whose
/// positions are a run of the whole's.</param>
/// <param name="items">The positions of the whole, or the ordinals where <paramref name="starts"/> is null.</param>
/// <param name="first">The first position of the run; -1 where the part's positions stand for none (behind a raw layer).</param>
/// <param name="count">The part's position count.</param>
internal readonly struct PositionMap(int[]? starts, int[] items, int first, int count)
{
    /// <summary>What a position of a part stands for where its declaration writes `static`: no position of the whole, and no Loan is in it.</summary>
    internal const int Static = -1;

    /// <summary>Gets the part's position count.</summary>
    internal int Count => count;

    /// <summary>Gets the positions of the whole that a position of the part stands for.</summary>
    /// <param name="position">The part's position, below <see cref="Count"/>.</param>
    /// <returns>The whole's positions, <see cref="Static"/> among them for a written `static`; empty behind a raw layer.</returns>
    internal ReadOnlySpan<int> Of(int position)
        => starts is not null ? items.AsSpan(starts[position], starts[position + 1] - starts[position])
            : first < 0 ? [] : items.AsSpan(first + position, 1);
}

public sealed partial class Binding
{
    private TypePositions?[] typePositions = []; // By BoundType.Id.
    private int[] ordinals = []; // i at i, which a run's PositionMap reads.

    /// <summary>The stored part of a declared Type that a <see cref="PositionMap"/> is of.</summary>
    internal enum OwnPart : byte
    {
        Field,
        Case, // A Case's payload Tuple.
        Base, // The base, an index of steps up.
    }

    // Whether a Type's first position is its own layer's: a borrow layer, or a Slice.
    internal static bool HasOwnPosition(BoundType type) => type.Kind == BoundTypeKind.Slice || HasBorrowLayer(type);

    internal ReadOnlySpan<OriginPlace> Positions(BoundType? type) => type is null ? [] : this.PositionsOf(type).Positions;

    // The positions of component `index`, a layer's target the first, which are a run of the whole's; behind a raw layer they stand for none.
    internal PositionMap ComponentPositions(BoundType type, int index)
    {
        if (type.IsPointer)
        {
            return new(null, [], -1, this.PositionsOf(type.Components[index]).Count);
        }

        var (first, count) = this.PositionsOf(type).Run(index);
        return this.RunOf(first, count);
    }

    // The positions of a Type as those of the whole of it, each standing for itself.
    internal PositionMap OwnPositions(BoundType type) => this.RunOf(0, this.PositionsOf(type).Count);

    // The positions of a stored part of a declared Type (SPEC 6.2.2, 8.15): the part as the declaration writes it over its own parameters
    // beside `stored`, the part in the instance as the reader's scope and its case (`view`) make it, both walked in the one order.
    internal PositionMap StoredPositions(BoundType type, OwnPart part, int index, BoundType stored, ReadOnlySpan<PairCase> view)
    {
        var row = this.PositionsOf(type);
        var cases = this.types.CasesOf(type, view);
        ref var map = ref row.Map(part, index, stored.Id, cases, out var formed);
        if (!formed)
        {
            var self = this.SelfType(type.Symbol!);
            if (this.OwnPartOf(self, part, index) is { } written)
            {
                this.MapWritten(new(self, type, row, cases), written, stored, ref map);
            }

            map.End();
        }

        return new(map.Starts, map.Items, 0, map.Count);
    }

    // Whether an Origin that a call's signature names (its callee's declared Types under the call's Subst) is the callee's own: an Origin of the
    // callee's declaration, also where the call is in that declaration's body (a recursive one, whose own Origins are other ones than the call's),
    // the call receiver or call result of a Closure that neither is `body` nor encloses it, or one that the view of `body` gives no class
    // (another declaration's or a Function Type's); a meet when an operand is.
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
            (RoleOf(origin) is ProjectionRole.ClosureValue or ProjectionRole.CallResult && !RunsIn(origin, body));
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

    // What stands at a place of a part, `inner` in the part, below `outer`: the outermost layer that lends or shares stays. What an Open place is
    // below is not asked, and what stands in an argument that only a signature names, only that signature names.
    private static PositionLayers Under(PositionLayers outer, PositionLayers inner)
    {
        const PositionLayers first = PositionLayers.BelowShared | PositionLayers.BelowExclusive;
        var layers = outer | ((outer & first) == PositionLayers.None ? inner : inner & ~first);
        return outer == PositionLayers.Signature || inner == PositionLayers.Signature ? PositionLayers.Signature
            : (layers & PositionLayers.Open) != 0 ? PositionLayers.Open : layers;
    }

    // What a declaration puts above an argument of its slot (SPEC 15.6), by the ways to it that its storage shows: one past an exclusive layer
    // first decides; then one with no layer first, below which the argument's own layers count; past a shared layer first is then each one.
    // A signature that names the slot stays beside them (Named); where it alone does, it is all there is.
    private static PositionLayers AtSlot(PositionLayers slot)
    {
        var kept = slot & PositionLayers.Exclusive;
        kept |= (slot & PositionLayers.Signature) != 0 ? PositionLayers.Signature | PositionLayers.Named : PositionLayers.None;
        return (slot & PositionLayers.Open) != 0 ? PositionLayers.Open
            : (slot & PositionLayers.BelowExclusive) != 0 ? kept | PositionLayers.BelowExclusive
            : (slot & PositionLayers.Inline) != 0 ? kept
            : (slot & PositionLayers.BelowShared) != 0 ? kept | PositionLayers.BelowShared : slot;
    }

    private PositionMap RunOf(int first, int count)
    {
        if (first + count > this.ordinals.Length)
        {
            this.ordinals = new int[Math.Max(8, (first + count) * 2)];
            for (var i = 0; i < this.ordinals.Length; i++)
            {
                this.ordinals[i] = i;
            }
        }

        return new(null, this.ordinals, first, count);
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
        if (row.Version != this.storageVersion)
        {
            row.Clear();
            this.WalkPositions(type, row);
            row.Version = this.storageVersion;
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
            row.Add(new(this.OuterOrigin(type), null, OriginVariance.Covariant, false, layers & (PositionLayers.Exclusive | PositionLayers.Open), TyCtxt.PairBinder(type)));
        }

        if (TryPairLayer(type, out _, out var target))
        {
            this.AddComponent(row, target, IsInvariantLayer(type, this, null, default) ? OriginVariance.Invariant : OriginVariance.Covariant, layers);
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
            this.AddComponent(row, type.Components[i], this.PartVariance(type, i, this, null, default), schema is null ? layers : AtSlot(schema.GenericSlots[i].Layers));
        }
    }

    // The positions of a component below `layers`, its whole's own layer or what stands above the slot that it fills.
    private void AddComponent(TypePositions row, BoundType component, OriginVariance variance, PositionLayers layers)
    {
        row.BeginRun();
        foreach (var position in this.PositionsOf(component).Positions)
        {
            var at = ComposeVariance(variance, position.Variance);
            row.Add(position with { Variance = at, Exclusive = position.Exclusive || at == OriginVariance.Invariant, Layers = Under(layers, position.Layers) });
        }
    }

    // The one walk of a written Type: the positions of `part`, in order, over `written`, any Type that the declaration writes over its own
    // parameters, of which `part` is the Type in the instance. An own parameter's are its argument's run; a pair layer's own position is its
    // argument's layer's, where the instance has that layer (a pair slot keeps one in every case, which its part has as the case gives it,
    // unless that is a pair slot's too: Binding.CaseType); a constructor both sides share is walked part by part. Else the instance gives
    // the written part a form of its own, a projection's or an identity premise's: each position stands for every one of what it names.
    private void MapWritten(in MappedInstance whole, BoundType written, BoundType part, ref PartMap map)
    {
        var count = this.PositionsOf(part).Count;
        if (count == 0)
        {
            return;
        }

        var argument = ArgumentOf(whole.Self, written);
        var (first, length) = argument < 0 ? (0, whole.Row.Count) : whole.Row.Run(argument);
        if (argument < 0 && TryPairLayer(written, out var pair, out var target) && ArgumentOf(whole.Self, pair) is >= 0 and var layered)
        {
            var given = whole.Type.Components[layered];
            var at = given.IsPairLayer && !part.IsPairLayer ? PairCase.Of(whole.Cases, given.Symbol!) : null;
            if (at is { } semantics ? IsBorrow(semantics) : HasBorrowLayer(given))
            {
                map.Begin();
                this.MapOrigin(whole, written.Origin ?? this.OuterOrigin(whole.Self.Components[layered]), ref map);
            }

            var layer = at is { } selected ? selected != SemanticsKind.Owner : given is { Kind: BoundTypeKind.Semantics } or { IsPairLayer: true };
            this.MapWritten(whole, target, layer ? Part(part, 0) : part, ref map);
            return;
        }

        if (argument >= 0 && written.Kind == BoundTypeKind.TargetProjection && HasBorrowLayer(whole.Type.Components[argument]))
        {
            (first, length) = (first + 1, length - 1); // A pair's target: past its layer's own position.
        }

        if (argument >= 0 && length == count)
        {
            for (var i = 0; i < count; i++)
            {
                map.Begin();
                map.Add(first + i, 1);
            }

            return;
        }

        if (argument < 0 && !written.IsAbstract && written.Kind == part.Kind && written.Semantics == part.Semantics && ReferenceEquals(written.Symbol, part.Symbol) &&
            written.Components.Count == part.Components.Count && written.OriginArguments.Count == part.OriginArguments.Count)
        {
            if (HasOwnPosition(part))
            {
                map.Begin();
                this.MapOrigin(whole, written.Origin, ref map);
            }

            for (var i = 0; i < written.OriginArguments.Count; i++)
            {
                map.Begin();
                this.MapOrigin(whole, written.OriginArguments[i], ref map);
            }

            for (var i = 0; i < part.Components.Count; i++)
            {
                this.MapWritten(whole, written.Components[i], part.Components[i], ref map);
            }

            return;
        }

        if (argument < 0 && ArgumentOf(whole.Self, written.AtomRoot) is >= 0 and var root)
        {
            (first, length) = whole.Row.Run(root);
        }

        for (var i = 0; i < count; i++)
        {
            map.Begin();
            map.Add(first, length);
            for (var k = 0; k < written.OriginArguments.Count; k++)
            {
                this.MapOrigin(whole, written.OriginArguments[k], ref map);
            }
        }
    }

    // The positions of the whole at which an Origin that its declaration writes stands: a parameter's, a pair's outer Origin's (its argument's
    // own layer, where it has one), each operand's of a meet, or PositionMap.Static; none for a layer without an Origin. Any other is no Origin
    // of the declaration: no position would read as one behind a raw layer.
    private void MapOrigin(in MappedInstance whole, BoundOrigin? origin, ref PartMap map)
    {
        if (origin is null)
        {
            return;
        }

        if (origin.Kind == OriginKind.Static)
        {
            map.Add(PositionMap.Static, 1);
            return;
        }

        for (var k = 0; k < whole.Self.OriginArguments.Count; k++)
        {
            if (ReferenceEquals(whole.Self.OriginArguments[k], origin))
            {
                map.Add(k, 1);
                return;
            }
        }

        for (var j = 0; j < whole.Self.Components.Count; j++)
        {
            if (whole.Self.Components[j].IsPairLayer && ReferenceEquals(this.OuterOrigin(whole.Self.Components[j]), origin))
            {
                map.Add(whole.Row.Run(j).First, HasBorrowLayer(whole.Type.Components[j]) ? 1 : 0);
                return;
            }
        }

        if (origin.Operands.Count == 0)
        {
            throw new InvalidOperationException($"`{origin.Name}` ({origin.Kind}) is no Origin of `{whole.Self}`, whose stored part names it (InternalInvariant).");
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            this.MapOrigin(whole, origin.Operands[i], ref map);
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
        internal int[] Starts;
        internal int[] Items;
        private int length;

        internal void Clear(OwnPart part, int index, int stored, PairCase[] cases)
        {
            (this.Part, this.Index, this.Stored, this.Cases, this.Count, this.length) = (part, index, stored, cases, 0, 0);
            this.Starts ??= new int[4];
            this.Items ??= [];
        }

        internal void Begin()
        {
            this.End();
            this.Count++;
        }

        // The end of the last run, which the next one begins at.
        internal void End()
        {
            if (this.Count == this.Starts.Length)
            {
                Array.Resize(ref this.Starts, this.Count * 2);
            }

            this.Starts[this.Count] = this.length;
        }

        internal void Add(int first, int count)
        {
            if (this.length + count > this.Items.Length)
            {
                Array.Resize(ref this.Items, Math.Max(this.length + count, this.Items.Length * 2));
            }

            for (var i = 0; i < count; i++)
            {
                this.Items[this.length++] = first + i;
            }
        }
    }

    // A Type's positions and the maps of its stored parts asked so far this pass; its arrays are kept across passes.
    private sealed class TypePositions
    {
        private OriginPlace[] positions = [];
        private int[] runs = []; // Where each component's positions begin.
        private int runCount;
        private PartMap[] maps = [];
        private int mapCount;

        internal ulong Version { get; set; }

        internal int Count { get; private set; }

        internal ReadOnlySpan<OriginPlace> Positions => this.positions.AsSpan(0, this.Count);

        internal void Clear() => (this.Count, this.runCount, this.mapCount) = (0, 0, 0);

        internal void Add(in OriginPlace position)
        {
            if (this.Count == this.positions.Length)
            {
                Array.Resize(ref this.positions, Math.Max(2, this.Count * 2));
            }

            this.positions[this.Count++] = position;
        }

        internal void BeginRun()
        {
            if (this.runCount == this.runs.Length)
            {
                Array.Resize(ref this.runs, Math.Max(2, this.runCount * 2));
            }

            this.runs[this.runCount++] = this.Count;
        }

        internal (int First, int Count) Run(int component)
        {
            var first = component < this.runCount ? this.runs[component] : this.Count;
            return (first, (component + 1 < this.runCount ? this.runs[component + 1] : this.Count) - first);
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
