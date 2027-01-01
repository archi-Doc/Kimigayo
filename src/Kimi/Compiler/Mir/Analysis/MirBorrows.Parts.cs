// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;

namespace Kimi.Compiler.Mir;

// What the bits of the Move Paths stand for (SPEC 15.6; MirBorrows.Liveness, by MirMoveData's numbers). A location uses the part that its Place
// names, up to its first dereference or index other than a constant one (Inline), with every path below it: one touch of a range, and none where no
// Loan can stand in the part's Type, as in a raw pointer's. The own bit of a path stands for what no path below it names: of a Tuple the components
// without a path, of a fixed array whose elements all have one nothing, and of every other Type all of its positions, for that carries its slots and
// Type arguments itself: a raw layer shows none of them, and a private Field changes no verdict.
// A destruction uses all of a part that runs a `drop` of its own, and of any other each component that it observes (SPEC 16.3.2), a struct's too: there
// the own bit stands for the components without a path, as a Tuple's does.
// Input: the paths, the view, the maps of positions (Reaching's Compose), how a destruction accesses a Type (MirBorrows.Accesses' Destruction).
// Output: by path, the positions of its local that its own bit stands for (Shown), of a use and of a destruction, and whether those of a use are all of
// its Type's (IsWhole); by Drop, the paths that it uses (dropUses), whose locals are told apart where their `drop`s are not given every position.
// Invariants: each is formed once for a path and a view, where it is first asked; a warm view allocates nothing.
// Must not: number a path, say where a part is initialized (MirInit), or read a state.
internal sealed partial class MirBorrows
{
    private readonly List<DropUse> dropUses = []; // What the view's Drops use, a run for each (droppings).
    private readonly List<int> shownAt = []; // By path a run: each a Reading of a position of the local (Shown).
    private readonly HashSet<int> named = []; // The arguments of a path's components with a path of their own, a base's -1 (Named).
    private PathPart[] parts = []; // By path.

    // Whether the components of a Type do not show what its destruction uses: a handle's, and those of a Type with a `drop`, which is given all of the value; a
    // library Type's too, for it destroys what its arguments hold behind raw pointers (MirTypes.LibraryDrop).
    private static bool DropsWhole(BoundType type) => type.Kind == BoundTypeKind.Semantics || AdtDef.DestructorSymbol(type) is not null;

    // The part of its root that a Place names, up to its first dereference or index other than a constant one.
    private MirPlace Inline(MirPlace place) => this.Until(place, static x => x != MirStepClass.Inline);

    // What its root owns that a Place names, up to its first borrow, raw Deref or index: an object that the root holds too (SPEC 3.4.1, 15.6.2).
    private MirPlace Owned(MirPlace place) => this.Until(place, static x => x is not (MirStepClass.Inline or MirStepClass.Own));

    // A Place before its first step of a class.
    private MirPlace Until(MirPlace place, Predicate<MirStepClass> ends)
    {
        var count = this.placeSteps.Walk(place, reborrow: false, ref this.walk);
        for (var i = 0; i < count; i++)
        {
            if (ends(this.walk[i].Class))
            {
                return place with { Projection = this.walk[i].Prefix };
            }
        }

        return place;
    }

    // The path whose value a write of a Place replaces; -1 for none: through a reference, at a runtime index, of a static, or of a local that holds no Loan.
    private int Replaced(MirPlace place)
    {
        if (place.Root < 0 || !this.holding[place.Root] || this.Inline(place) != place)
        {
            return -1;
        }

        var path = moves.Find(place, out var access);
        return access == MirMoveData.Direct ? path : -1;
    }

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
        => this.parts[path].Type ??= moves.Paths[path] is { Parent: >= 0 } at ? cases.KnownType(this.body.ProjectedType(types, this.TypeAt(at.Parent), at.Kind, at.Arg))
            : cases.KnownTypeOf(new MirPlace(moves.Paths[path].Local));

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

    // Whether a path's own bit stands for all the positions of its Type; `drops`: in a destruction.
    private bool IsWhole(int path, bool drops)
        => moves.Paths[path].End == path + 1 || this.TypeAt(path) switch
        {
            { Kind: BoundTypeKind.Tuple } => false,
            { Kind: BoundTypeKind.FixedArray } array => array.LengthExpression is not null || this.Named(path).Count < array.Length,
            { } type when drops => DropsWhole(type),
            _ => true,
        };

    // The positions of its local that a path's own bit stands for, each a Reading of the position as the part has it; `drops`: in a destruction, where a
    // component that observes nothing has none.
    private ReadOnlySpan<int> Shown(int path, bool drops)
    {
        ref var part = ref this.parts[path];
        var known = drops ? part.Dropped : part.Shown;
        if (known is null)
        {
            var first = this.shownAt.Count;
            var type = this.TypeAt(path);
            if (this.IsWhole(path, drops))
            {
                this.ShowAt(path, type, this.MapAt(path));
            }
            else
            {
                var taken = this.Named(path);
                for (var rank = 0L; rank < MirTypes.LevelCount(types, type!); rank++)
                {
                    var (step, arg) = MirTypes.LevelPart(types, type!, rank);
                    if (!taken.Contains(step == MirProjectionKind.Base ? -1 : (int)arg) && cases.KnownType(this.body.ProjectedType(types, type!, step, (int)arg)) is { } component &&
                        !(drops && this.Destruction(component) is AccessKind.Destroy))
                    {
                        this.ShowAt(path, component, this.Compose(this.MapAt(path), this.flows.PartPositions(type!, step, (int)arg, component)));
                    }
                }
            }

            known = new(first, this.shownAt.Count - first);
            part = drops ? part with { Dropped = known } : part with { Shown = known };
        }

        return CollectionsMarshal.AsSpan(this.shownAt).Slice(known.Value.Start, known.Value.Count);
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
            this.Observing(place);
        }
        else if (step.Row >= 0)
        {
            this.Observing(path);
        }
        else if (this.Holds(step.Type))
        {
            this.Use(path, path + 1);
        }

        foreach (ref var use in CollectionsMarshal.AsSpan(this.dropUses)[first..])
        {
            use = use with { Asks = path >= 0 && moves.Paths[path].Parent >= 0 };
        }
    }

    // Destroying a value at a Place without a row of its own.
    private void Observing(MirPlace place)
    {
        if (place.Root >= 0)
        {
            var path = moves.Find(this.Inline(place), out _);
            this.Use(path, moves.Paths[path].End);
        }
    }

    // Destroying what is at a path: all of it where that runs a `drop` of its own; else each component that it observes, those without a path by the own bit.
    private void Observing(int path)
    {
        if (this.TypeAt(path) is not { } type || this.Destruction(type) is AccessKind.Destroy || !this.Holds(type))
        {
            return;
        }

        var end = moves.Paths[path].End;
        var whole = DropsWhole(type);
        this.Use(path, whole ? end : path + 1);
        for (var part = path + 1; !whole && part < end; part = moves.Paths[part].End)
        {
            this.Observing(part);
        }
    }

    private void Use(int first, int end)
    {
        this.dropUses.Add(new(first, end, Asks: false));
        if (this.producing && this.TypeAt(first) is { } type && this.DropBodies(types.Numbered(type)).Spares)
        {
            this.TellApart(moves.Paths[first].Local);
        }
    }

    /// <summary>What a Drop uses: the paths [First, End), and whether only where they may be initialized (<see cref="MirInit.Ask"/>).</summary>
    private readonly record struct DropUse(int First, int End, bool Asks);

    /// <summary>What is known of a path under the view, null where nobody asked: TypeAt, IsWhole, MapAt, and Shown's runs in shownAt.</summary>
    private record struct PathPart(BoundType? Type, bool? Whole, int? Map, SlotRun? Shown, SlotRun? Dropped);
}
