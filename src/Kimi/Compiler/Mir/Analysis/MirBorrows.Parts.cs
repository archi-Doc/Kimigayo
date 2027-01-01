// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// What the bits of the Move Paths stand for (SPEC 15.6; MirBorrows.Liveness, by MirMoveData's numbers). A location uses the part that its Place
// names, up to its first dereference or index other than a constant one (Inline), with every path below it: one touch of a range, and none where no
// Loan can stand in the part's Type, as in a raw pointer's. The own bit of a path stands for what no path below it names: of a Tuple the components
// without a path, of a fixed array whose elements all have one nothing, and of every other Type all of its positions, for that carries its slots and
// Type arguments itself: a raw layer shows none of them, and a private Field changes no verdict.
// A destruction uses all of a part that runs a `drop` of its own, and of any other each component that it observes (SPEC 16.3.2).
// Input: the paths, the view, the maps of positions (Reaching's Compose), how a destruction accesses a Type (MirBorrows.Accesses' Destruction).
// Output: by path, the positions of its local that its own bit stands for (Shown) and whether they are all of its Type's (IsWhole); by Drop, the
// paths that it uses (dropUses).
// Invariants: each is formed once for a path and a view, where it is first asked; a warm view allocates nothing.
// Must not: number a path, say where a part is initialized (MirInit), or read a state.
internal sealed partial class MirBorrows
{
    private readonly List<DropUse> dropUses = []; // What the view's Drops use, a run for each (droppings).
    private readonly List<MirDropStep> levelSteps = []; // Rest's level.
    private readonly List<int> shownAt = []; // By path a run: each a Reading of a position of the local (Shown).
    private readonly HashSet<int> named = []; // The arguments of a path's components with a path of their own, a base's -1 (Named).
    private PathPart[] parts = []; // By path.

    // The part of its root that a Place names, up to its first dereference or index other than a constant one.
    private MirPlace Inline(MirPlace place)
    {
        var count = this.placeSteps.Walk(place, reborrow: false, ref this.walk);
        for (var i = 0; i < count; i++)
        {
            if (this.walk[i].Class != MirStepClass.Inline)
            {
                return place with { Projection = this.walk[i].Prefix };
            }
        }

        return place;
    }

    // The path whose value a write of a Place replaces; -1 for none: through a reference, at a runtime index, or of a static.
    private int Replaced(MirPlace place)
        => place.Root >= 0 && this.Inline(place) == place && moves.Find(place, out var access) is var path && access == MirMoveData.Direct ? path : -1;

    private int PathOf(int local) => moves.Find(new(local), out _);

    // The paths of a local: its own, then those below it.
    private (int First, int End) PathsOf(int local) => this.PathOf(local) is var path ? (path, moves.Paths[path].End) : default;

    // Whether a Loan can stand in a value of a Type.
    private bool Holds(BoundType? type)
    {
        foreach (ref readonly var at in types.Positions(type))
        {
            if (this.Stands(at))
            {
                return true;
            }
        }

        return false;
    }

    // A path's case Type; null where its slot failed, or the view makes what is above it a reference.
    private BoundType? TypeAt(int path)
    {
        ref var part = ref this.parts[path];
        if (!part.Typed)
        {
            var at = moves.Paths[path];
            part.Type = at.Parent < 0 ? cases.KnownTypeOf(new MirPlace(at.Local))
                : cases.KnownType(this.body.ProjectedType(types, this.TypeAt(at.Parent), at.Kind, at.Arg));
            part.Typed = true;
        }

        return part.Type;
    }

    // The map of a path's positions to its local's (Roots).
    private int MapAt(int path)
    {
        var at = moves.Paths[path];
        ref var part = ref this.parts[path];
        part.Map ??= at.Parent < 0 ? -1 : this.Compose(this.MapAt(at.Parent), this.flows.PartPositions(this.TypeAt(at.Parent)!, at.Kind, at.Arg, this.TypeAt(path)!));
        return part.Map.Value;
    }

    // The components of a path that have a path of their own.
    private HashSet<int> Named(int path)
    {
        this.named.Clear();
        for (var part = path + 1; part < moves.Paths[path].End; part = moves.Paths[part].End)
        {
            this.named.Add(moves.Paths[part].Kind == MirProjectionKind.Base ? -1 : moves.Paths[part].Arg);
        }

        return this.named;
    }

    // Whether a path's own bit stands for all the positions of its Type.
    private bool IsWhole(int path)
        => this.parts[path].Whole ??= moves.Paths[path].End == path + 1 || this.TypeAt(path) switch
        {
            { Kind: BoundTypeKind.Tuple } => false,
            { Kind: BoundTypeKind.FixedArray, LengthExpression: null } array => this.Named(path).Count < array.Length,
            _ => true,
        };

    // The positions of its local that a path's own bit stands for, each a Reading of the position as the part has it.
    private ReadOnlySpan<int> Shown(int path)
    {
        ref var part = ref this.parts[path];
        if (part.Shown is null)
        {
            var first = this.shownAt.Count;
            if (this.IsWhole(path))
            {
                this.ShowAt(path, this.TypeAt(path), this.MapAt(path));
            }
            else if (this.TypeAt(path) is { Kind: BoundTypeKind.Tuple } tuple)
            {
                var taken = this.Named(path);
                for (var i = 0; i < tuple.Components.Count; i++)
                {
                    if (!taken.Contains(i) && cases.KnownType(this.body.ProjectedType(types, tuple, MirProjectionKind.Field, i)) is { } component)
                    {
                        this.ShowAt(path, component, this.Compose(this.MapAt(path), this.flows.PartPositions(tuple, MirProjectionKind.Field, i, component)));
                    }
                }
            }

            part.Shown = new(first, this.shownAt.Count - first);
        }

        return CollectionsMarshal.AsSpan(this.shownAt).Slice(part.Shown.Value.Start, part.Shown.Value.Count);
    }

    // Lists the positions of a part of a path's local where a value has a Loan, by the part's map.
    private void ShowAt(int path, BoundType? type, int map)
    {
        var positions = types.Positions(type);
        var web = this.spotFirst[moves.Paths[path].Local];
        for (var p = 0; p < positions.Length; p++)
        {
            foreach (var root in positions[p].Held && this.Stands(positions[p]) ? this.Roots(map, p) : [])
            {
                if (root >= 0 && this.spots[web + root].Kind != SpotKind.None)
                {
                    this.shownAt.Add(Reading(root, positions[p].Shared));
                }
            }
        }
    }

    // What a step of a Drop uses: the part that has its row, or for a component without one the own bit of the part that it is in; of a Place without a
    // Move Path the part that it goes through. One that a Drop takes out of a local may be gone by then, which A1 says (Asks).
    private void Observing(MirPlace place, in MirDropStep step)
    {
        var first = this.dropUses.Count;
        var path = this.program.Drops.RowsOf(this.body.Ordinal)[step.Row >= 0 ? step.Row : step.Parent].Path;
        if (path < 0)
        {
            this.Observing(place, step.Type);
        }
        else if (step.Row >= 0)
        {
            this.Observing(path);
        }
        else if (this.Holds(step.Type))
        {
            this.Use(path, path + 1, this.Destruction(step.Type));
        }

        foreach (ref var use in CollectionsMarshal.AsSpan(this.dropUses)[first..])
        {
            use = use with { Asks = path >= 0 && moves.Paths[path].Parent >= 0 };
        }
    }

    // Destroying a value at a Place without a row of its own.
    private void Observing(MirPlace place, BoundType type)
    {
        if (place.Root >= 0)
        {
            var path = moves.Find(this.Inline(place), out _);
            this.Use(path, moves.Paths[path].End, this.Destruction(type));
        }
    }

    // Destroying what is at a path: all of it where that runs a `drop` of its own or no path names a component; else each component that it observes, those
    // without a path by the own bit.
    private void Observing(int path)
    {
        if (this.TypeAt(path) is not { } type || this.Destruction(type) is AccessKind.Destroy || !this.Holds(type))
        {
            return;
        }

        var end = moves.Paths[path].End;
        if (end == path + 1 || type.Kind == BoundTypeKind.Semantics || AdtDef.DestructorSymbol(type) is not null)
        {
            this.Use(path, end, this.Destruction(type));
            return;
        }

        this.Use(path, path + 1, this.Rest(path, type));
        for (var part = path + 1; part < end; part = moves.Paths[part].End)
        {
            this.Observing(part);
        }
    }

    private void Use(int first, int end, AccessKind destruction)
    {
        if (destruction != AccessKind.Destroy)
        {
            this.dropUses.Add(new(first, end, destruction == AccessKind.Observe ? Uses : Unsure, Asks: false));
        }
    }

    // How destroying a path's components without a path of their own accesses them: observing where one's does, else not classified where one's is not.
    private AccessKind Rest(int path, BoundType type)
    {
        ref var part = ref this.parts[path];
        if (part.Rest is null)
        {
            var taken = this.Named(path);
            part.Rest = AccessKind.Destroy;
            MirDropTable.Level(types, type, cases.View, this.levelSteps);
            foreach (ref readonly var step in CollectionsMarshal.AsSpan(this.levelSteps))
            {
                var rests = step.Kind switch
                {
                    MirDropStepKind.Run => taken.Count <= step.Last,
                    MirDropStepKind.Whole => !taken.Contains(step.Step == MirProjectionKind.Base ? -1 : (int)step.Arg),
                    _ => false,
                };
                if (rests && part.Rest != AccessKind.Observe && this.Destruction(step.Type) is not AccessKind.Destroy and var destruction && this.Holds(step.Type))
                {
                    part.Rest = destruction;
                }
            }

            this.levelSteps.Clear();
        }

        return part.Rest.Value;
    }

    /// <summary>What a Drop uses: the paths [First, End) in a lane, and whether only where they may be initialized (<see cref="MirInit.Ask"/>).</summary>
    private readonly record struct DropUse(int First, int End, byte Lane, bool Asks);

    /// <summary>What is known of a path under the view; null where nobody asked.</summary>
    private struct PathPart
    {
        /// <summary>Gets or sets its case Type (TypeAt), once Typed.</summary>
        internal BoundType? Type { get; set; }

        /// <summary>Gets or sets a value indicating whether Type is known.</summary>
        internal bool Typed { get; set; }

        /// <summary>Gets or sets whether its own bit stands for its whole Type (IsWhole).</summary>
        internal bool? Whole { get; set; }

        /// <summary>Gets or sets the map of its positions to its local's (MapAt).</summary>
        internal int? Map { get; set; }

        /// <summary>Gets or sets its run in shownAt (Shown).</summary>
        internal SlotRun? Shown { get; set; }

        /// <summary>Gets or sets how destroying its components without a path accesses them (Rest).</summary>
        internal AccessKind? Rest { get; set; }
    }
}
