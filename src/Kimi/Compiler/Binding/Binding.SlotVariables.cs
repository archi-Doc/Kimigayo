// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Slot variables (SPEC 10.8 as revised, 15.3.5, 15.3.6; G1128): a slot's Origins as variables of the call's one Origin solve.
// - Responsibility: the skeleton of an open slot's bindings (SlotSkeleton, SkeletonOf): the structure they agree in, with each Origin
//   position a slot variable of the call (SkeletonOrigin; the key family SlotVariable, Binding.OpenOrigins.cs), one per distinct
//   (bindings' sub-Type tuple, polarity) query, and one per covariant place where a part of the call waits; whether a position is one,
//   decided over every binding (BecomesSlotVariable); after the
//   solve, a skeleton with its variables' values (SubstituteSlotVariables, SlotValuesOf, SlotValue) and the inference with the values
//   in place of its variables (SettleSlotVariables); the per-query tables of the skeleton walk, of the substitution and of the
//   bindings' collection (slotCollectMemo, which CollectOriginInference reads), and the work counters the scaling tests read.
// - Inputs: a slot's bindings or its Type without one (SlotBinding, newest first, each at its composed polarity), the call and its OriginInference; after the
//   solve, its slot values, one per variable index.
// - Outputs: the skeleton the slot's frame keeps during the solve; the skeleton substituted with the values; the settled inference.
// - Invariants: a variable's bounds are a function of its key (design R1.3 (b)'s theorem), so positions with one key share one
//   variable exactly, that of the first one's place, the same in each solve of the call; a variable never leaves its call's solve: after SettleSlotVariables
//   no bound, premise or variable of the inference names one and SlotVariableCount is 0; one without a value goes on as a region. Each table is cleared when its walk ends (pooled, BU-55).
// - Prohibitions: no Origin relation is judged here, and no binding's order chooses a variable or a value any check reads;
//   opening a slot's variables and reading their values is the slot step's (SlotSolution.OpenSlotVariables, RestoreSlotValues),
//   solving them the call's one solve's (OriginInference).
public sealed partial class Binding
{
    // The places of a slot that a part of the call waits for, up to which each has a variable of its own (SkeletonOf).
    private const int WaitingPlaces = 1 << 10;

    // G1128 (B2; BU-55): the per-query tables of a slot's skeleton walk (SkeletonOf: the bindings' sub-Type tuples and the skeleton per
    // tuple, polarity and whether a part waits there), of a skeleton's substitution (SlotValuesOf) and of its bindings', an argument's and the expected result's collection (slotCollectMemo while
    // OpenSlotVariables or CollectOnce collects), pooled and cleared per walk.
    private readonly Dictionary<(int Prefix, BoundType Part), int> slotTupleIds = new();
    private readonly Dictionary<(int Tuple, int Polarity, bool Waits), (BoundType Skeleton, int Places)> slotSkeletons = new();
    private readonly HashSet<(BoundType, BoundType, int)> slotCollectTable = new();
    private readonly Dictionary<BoundType, BoundType> slotSubstituted = new(ReferenceEqualityComparer.Instance);
    private HashSet<(BoundType, BoundType, int)>? slotCollectMemo;
    private int slotWalks;
    private int slotVariables;

    /// <summary>Gets the steps G1128's slot walks took in the latest pass: a SkeletonOf node entered past its (tuple, polarity) table, a
    /// CollectOriginInference query past its table, where it has one, and a SlotValuesOf node; read by the scaling tests (Q20).</summary>
    internal int SlotWalkWork => this.slotWalks;

    /// <summary>Gets the slot variables of the latest pass's calls (SlotVariable), each once for all solves of its call; read by the scaling tests.</summary>
    internal int SlotVariableWork => this.slotVariables;

    // Whether a skeleton's Origin position, the Types' own Origin (`index` -1) or Origin argument `index`, is a slot variable (SPEC 10.8
    // as revised: each Origin of the solution is a variable bounded by every binding's Origin at its position): some binding has an
    // Origin there that is no region of this call (HoldsOpenFrom), which a later run gives back: a fixed one, the caller's pair outer Origin `o`
    // included, a region that another call opened, whose value may differ by Semantics case (PLAN G2000, G2017), or a meet of such; other than a nested Function Type's
    // per-call input, which that Type binds (SPEC 15.3.4) and which bounds no variable (CollectOriginInference's quantifiers); or the call's evidence
    // variable (EvidenceVariable, a place's included), which the slot variable values and never the other way (PLAN G2342: no binding's evidence variable
    // stands for the slot); or a place that an earlier solve of the candidate opened (OriginInference.OpensRegion), as the Type of a part completed there names it: it stays
    // open, whatever else binds the slot now. So no binding's order decides whether a position is solved, or by which variable.
    private bool BecomesSlotVariable(ReadOnlySpan<BoundType> parts, int index, Koto call, OriginInference inference)
    {
        foreach (var part in parts)
        {
            if ((index < 0 ? part.Origin : this.PartsOf(part) is var row && index < row.Origins.Count ? row.Origins[index] : null) is { } origin &&
                ((!HoldsOpenFrom(origin, call) && origin is not { Kind: OriginKind.Input, Binder: FunctionTypeKoto }) ||
                (ReferenceEquals(origin.Binder, call) && this.StandsFor(origin) is { Occurrence: not null }) || Opened(origin)))
            {
                return true;
            }
        }

        return false;

        bool Opened(BoundOrigin origin)
        {
            var opened = false;
            for (var i = 0; !opened && i < AtomCount(origin); i++)
            {
                opened = inference.OpensRegion.Contains(AtomAt(origin, i));
            }

            return opened;
        }
    }

    // G1128 (SPEC 10.8 as revised, 15.3.6): the skeleton of a slot's bindings, or of `held`, the Type that the expected result alone gave it: the structure
    // they agree in, with each Origin position a slot variable of the call, one per distinct (bindings' sub-Types, polarity) query (B2), so a DAG-shaped binding gives
    // one variable per distinct part. `waits`: a part of the call that waits binds the slot too, and its Origins are not known yet, so each covariant place, but inside a
    // Function Type, whose own quantification the walk does not track, is a variable of its own, which waits (OriginInference.OpensRegion); past WaitingPlaces equal parts
    // share theirs as well, which joins their bounds: a Tuple doubled n times has 2^n places. Those of `held` share from the first: the expected result asks the same of each.
    private BoundType? SlotSkeleton(BoundType held, SlotBinding? head, bool waits, Koto call, OriginInference inference, int slot)
    {
        var count = head is null ? 1 : 0;
        for (var node = head; node is not null; node = node.Next)
        {
            count++;
        }

        var parts = this.RentTypes(count);
        try
        {
            var k = 0;
            parts[0] = held; // Until a binding takes its place.
            for (var node = head; node is not null; node = node.Next)
            {
                parts[k++] = node.Type;
            }

            var at = (Slot: slot, Place: 0, Own: head is null ? 0 : WaitingPlaces, Opens: false);
            var skeleton = this.SkeletonOf(parts.AsSpan(0, count), 1, waits, call, inference, ref at);
            return at.Opens ? skeleton : null;
        }
        finally
        {
            this.typeScratch.Return(parts, clearArray: true);
            this.slotTupleIds.Clear();
            this.slotSkeletons.Clear();
        }
    }

    private BoundType SkeletonOf(Span<BoundType> parts, int polarity, bool waits, Koto call, OriginInference inference, ref (int Slot, int Place, int Own, bool Opens) at)
    {
        // The bindings agree in structure; a pair layer's Origin may be written in one and the original's implicit `o` in another (SPEC
        // 8.1.2), so a node carries Origins when any binding's does, and its Origin position is then written with its variable.
        var type = parts[0];
        var carries = false;
        foreach (var part in parts)
        {
            carries |= part.CarriesOrigin;
        }

        if (!carries)
        {
            return type;
        }

        waits &= polarity == 1 && type.Kind != BoundTypeKind.Function;
        var tuple = 0;
        foreach (var part in parts)
        {
            if (!this.slotTupleIds.TryGetValue((tuple, part), out var id))
            {
                this.slotTupleIds.Add((tuple, part), id = this.slotTupleIds.Count + 1);
            }

            tuple = id;
        }

        if ((!waits || at.Place >= at.Own) && this.slotSkeletons.TryGetValue((tuple, polarity, waits), out var known))
        {
            at.Place += known.Places;
            return known.Skeleton;
        }

        this.slotWalks++;

        var first = at.Place;
        var origin = this.SkeletonOrigin(parts, -1, polarity, waits, call, inference, ref at) ?? type.Origin;
        var typeParts = this.PartsOf(type);
        var origins = this.originScratch.Rent(typeParts.Origins.Count);
        var components = this.RentTypes(typeParts.Types.Count);
        var below = this.RentTypes(parts.Length);
        try
        {
            var changed = !ReferenceEquals(origin, type.Origin);
            for (var i = 0; i < typeParts.Origins.Count; i++)
            {
                origins[i] = this.SkeletonOrigin(parts, i, OriginArgumentPolarity(type, i, polarity, this), waits, call, inference, ref at) ?? typeParts.Origins[i];
                changed |= !ReferenceEquals(origins[i], typeParts.Origins[i]);
            }

            for (var i = 0; i < typeParts.Types.Count; i++)
            {
                for (var j = 0; j < parts.Length; j++)
                {
                    below[j] = this.PartsOf(parts[j]) is var row && i < row.Types.Count ? row.Types[i] : typeParts.Types[i];
                }

                components[i] = this.SkeletonOf(below.AsSpan(0, parts.Length), this.ComponentPolarity(type, i, polarity, default), waits, call, inference, ref at);
                changed |= !ReferenceEquals(components[i], typeParts.Types[i]);
            }

            var skeleton = changed ? this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, origins.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, typeParts.Types.Count), origins.AsSpan(0, typeParts.Origins.Count)) : type;
            this.slotSkeletons[(tuple, polarity, waits)] = (skeleton, at.Place - first);
            return skeleton;
        }
        finally
        {
            this.typeScratch.Return(below, clearArray: true);
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }
    }

    // The slot variable at an Origin position of a slot's skeleton, or null where it is none (BecomesSlotVariable): the call's one for that place of the slot
    // (SlotVariable). Each place counts, a variable or not, and a part met again as many as it had: a later solve has more bindings, so more variables.
    private BoundOrigin? SkeletonOrigin(ReadOnlySpan<BoundType> parts, int index, int polarity, bool waits, Koto call, OriginInference inference, ref (int Slot, int Place, int Own, bool Opens) at)
    {
        var place = at.Place++;
        if (!this.BecomesSlotVariable(parts, index, call, inference))
        {
            return null;
        }

        at.Opens = true;
        var variable = this.SlotVariable(call, null, at.Slot, place);
        inference.SlotVariableCount = Math.Max(inference.SlotVariableCount, SlotVariableIndex(variable) + 1);
        if (waits && polarity == 1)
        {
            inference.OpensRegion.Add(variable);
        }

        return variable;
    }

    // The skeleton with each of the call's slot variables replaced by its value; one without a value stays the call's region (15.3.6).
    private BoundType SubstituteSlotVariables(BoundType type, OriginInference inference, ReadOnlySpan<BoundOrigin> slotValues)
    {
        try
        {
            return this.SlotValuesOf(type, inference, slotValues);
        }
        finally
        {
            this.slotSubstituted.Clear();
        }
    }

    private BoundType SlotValuesOf(BoundType type, OriginInference inference, ReadOnlySpan<BoundOrigin> slotValues)
    {
        if (!type.CarriesOrigin)
        {
            return type;
        }

        if (this.slotSubstituted.TryGetValue(type, out var done))
        {
            return done;
        }

        this.slotWalks++;

        var origin = type.Origin is { } outer ? this.SlotValue(outer, inference, slotValues) : null;
        var parts = this.PartsOf(type);
        var origins = this.originScratch.Rent(parts.Origins.Count);
        var components = this.RentTypes(parts.Types.Count);
        try
        {
            var changed = !ReferenceEquals(origin, type.Origin);
            for (var i = 0; i < parts.Origins.Count; i++)
            {
                origins[i] = this.SlotValue(parts.Origins[i], inference, slotValues);
                changed |= !ReferenceEquals(origins[i], parts.Origins[i]);
            }

            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = this.SlotValuesOf(parts.Types[i], inference, slotValues);
                changed |= !ReferenceEquals(components[i], parts.Types[i]);
            }

            var result = changed ? this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, origins.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), origins.AsSpan(0, parts.Origins.Count)) : type;
            this.slotSubstituted[type] = result;
            return result;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }
    }

    // An Origin with each of the solve's slot variables in it replaced by its value, itself or an operand of a meet; one without a value
    // stays the call's region (15.3.6).
    private BoundOrigin SlotValue(BoundOrigin origin, OriginInference inference, ReadOnlySpan<BoundOrigin> slotValues)
    {
        if (inference.SolvesSlotVariable(origin) || inference.SolvesDeclaringSlot(origin))
        {
            return slotValues[SlotVariableIndex(origin, slotValues)] ?? origin;
        }

        if (origin.Projection is { } projection)
        {
            return this.AtomsAtUse(this.ProjectionAtom(this.SlotValuesOf(projection, inference, slotValues)), inference.Use); // SPEC 8.2.3: one projection.
        }

        var image = new SlotValueImage(this, inference, slotValues);
        return origin.Kind != OriginKind.Intersection ? origin : this.MeetImage(origin, ref image, out _);
    }

    private readonly ref struct SlotValueImage(Binding binding, OriginInference inference, ReadOnlySpan<BoundOrigin> slotValues) : IOriginImage
    {
        private readonly ReadOnlySpan<BoundOrigin> slotValues = slotValues;

        public BoundOrigin Of(BoundOrigin atom) => binding.SlotValue(atom, inference, this.slotValues);
    }

    // G1128 R1.3 (e) 3: after the call's solve its slot variables leave the inference with their values: each end of a bound or a
    // premise and each partner that names one names its value (SlotValue), and they leave the solve's variables, so what reads the inference after the
    // solve (the selected call's checks) sees none. A bound's flags stay: a value resolves to itself.
    private void SettleSlotVariables(OriginInference inference, ReadOnlySpan<BoundOrigin> slotValues)
    {
        for (var i = 0; i < inference.Bounds.Count; i++)
        {
            var bound = inference.Bounds[i];
            (bound.Longer, bound.Shorter) = (this.SlotValue(bound.Longer, inference, slotValues), this.SlotValue(bound.Shorter, inference, slotValues));
            inference.Bounds[i] = bound;
        }

        for (var i = 0; i < inference.WellFormed.Count; i++)
        {
            var (longer, shorter, substitute, condition) = inference.WellFormed[i];
            inference.WellFormed[i] = (this.SlotValue(longer, inference, slotValues), this.SlotValue(shorter, inference, slotValues), substitute, condition);
        }

        for (var i = 0; i < inference.Partners.Count; i++)
        {
            inference.Partners[i] = inference.Partners[i] with { Partner = this.SlotValue(inference.Partners[i].Partner, inference, slotValues) };
        }

        this.slotSubstituted.Clear(); // What a projection in an end was read through (SlotValue).

        var kept = 0;
        for (var i = 0; i < inference.Variables.Count; i++)
        {
            if (!inference.SolvesSlotVariable(inference.Variables[i].Origin))
            {
                inference.Variables[kept++] = inference.Variables[i];
            }
        }

        inference.Variables.RemoveRange(kept, inference.Variables.Count - kept);
        inference.SlotVariableCount = 0;
    }
}
