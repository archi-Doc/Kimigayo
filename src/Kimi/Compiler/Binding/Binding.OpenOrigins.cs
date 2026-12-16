// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 10.8, 15.3.6: a known call signature as evidence for an outer candidate's slots. Binder quantifies the signature's own Origins
// (the Function Item or closure declaration, or the Function Type's own syntax); Source is the argument that supplied it.
internal readonly record struct SignatureEvidence(Koto? Binder, Koto Source);

public sealed partial class Binding
{
    // The key of a call's own open region for the callee's i-th Origin, apart from the keys of argument evidence.
    private const int UnsolvedKey = int.MinValue / 2;

    // The top of the keys of a call's regions for its Type slots' Origins (SlotRegion), below UnsolvedKey / 2.
    private const int SlotRegionKey = (UnsolvedKey / 2) - 1;

    // G1128: the top of the keys of a call's slot variables (SlotVariable), below SlotRegion's range.
    private const int SlotVariableKey = SlotRegionKey - (1 << 28) - 1;

    // B1 (C-488 C1, D-C1): the key of a value call's call result region (CallResultRegion), the one key of the call-region family
    // between SlotRegion's range (SlotRegionKey - 2^28, SlotRegionKey] and SlotVariable's (SlotVariableKey - 2^26, SlotVariableKey]: below
    // UnsolvedKey / 2 (IsCallRegion), above UnsolvedKey, so no input key UnsolvedKey - 1 - i of any arity, and reached by a parameter key
    // UnsolvedKey + i only past i = 2^28 - 1, beyond the parameters that already stay below SlotVariable's range. Below SlotVariable's
    // range, ConstructionRegion's keys run down from ConstructionSlotKey.
    private const int CallResultKey = SlotRegionKey - (1 << 28);

    // G1128 (C1): the count of a call's slot variables its key range holds (IsSlotVariable); past it the call is the located limit.
    private const int MaxSlotVariables = 1 << 26;

    // PLAN G1862 (SPEC 10.8.1): the top of the keys of a construction's regions for its declaring Type's own slots (ConstructionRegion), just
    // below SlotVariable's range (SlotVariableKey - MaxSlotVariables, SlotVariableKey], far above the CallRegion keys of any arity.
    private const int ConstructionSlotKey = SlotVariableKey - MaxSlotVariables;

    // J2: the polarity of a walk that names every callee variable a Type holds, whatever its position's polarity: a position without
    // evidence's and a Constraint's (CollectPositionNames), beside 1, -1 and 0.
    private const int EveryPosition = 2;

    // One open region per argument and per Origin the argument's known call signature quantifies (Input slot, or -1 - Parameter slot).
    private readonly OpenOriginRows openOrigins;

    // The Function Types an OpenKnownOrigins walk is inside, whose own Origins stay their own (QuantifiesInputsOf; DECISIONS R7-M387).
    private readonly List<BoundType> ownQuantifiers = new();

    // PLAN G2342 (SPEC 10.8, 15.3.4): the Function Type pairs an Infer walk is inside, each the actual side's binder and the callee's
    // (pattern) Function Type it meets, whose per-call inputs a slot reads across their quantifier (EnterInferPair). A Function Type the
    // walk never entered, such as a function reference's required signature S around the parameter part it matches, keeps its own: the
    // reference's per-call rule reads them (PerCallReferenceSlot; DIAGNOSTICS "Inference boundaries and function references").
    private readonly List<(Koto Actual, Koto Pattern)> inferPairs = new();

    // PLAN G2342 (SPEC 10.8, 15.3.6): the pass's evidence variables (EvidenceVariable), each (call, the callee's Function Type, input)'s
    // index among its call's slot variables, and each call's count, which opens them in its solve (SlotSolution.OpenSlotVariables);
    // cleared with the pass's work counters, so a later pass mints the same indices in the same walk.
    private readonly Dictionary<(Koto Call, Koto Pattern, int Input), int> evidenceVariables = new();
    private readonly Dictionary<Koto, int> evidenceVariableCounts = new();

    // SPEC 10.8: an Origin that the evidence's own binder quantifies, such as a per-call input, never becomes the solution of an Origin
    // inside a slot. The slot keeps the structure and Semantics, and each such Origin is replaced by an open region of the call (SPEC
    // 15.3.6): a local region that holds no Loans, is never displayed, and that other evidence for the slot fills.
    internal bool HasOpenOrigin(BoundType type)
    {
        if (!type.CarriesOrigin)
        {
            return false;
        }

        if (type.Origin is { } origin && IsOpen(origin))
        {
            return true;
        }

        var parts = this.PartsOf(type);
        for (var i = 0; i < parts.Origins.Count; i++)
        {
            if (IsOpen(parts.Origins[i]))
            {
                return true;
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (this.HasOpenOrigin(parts.Types[i]))
            {
                return true;
            }
        }

        return false;

        bool IsOpen(BoundOrigin origin)
        {
            if (origin.Open)
            {
                return true;
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (origin.Operands[i].Open)
                {
                    return true;
                }
            }

            return false;
        }
    }

    // An Origin that a known call signature's binder quantifies, or that a nested Function Type's own syntax binds per call.
    private static bool QuantifiedBy(BoundOrigin origin, Koto binder)
    {
        if (origin.Kind is OriginKind.Input or OriginKind.Parameter)
        {
            return ReferenceEquals(origin.Binder, binder) || origin.Binder is FunctionTypeKoto;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (QuantifiedBy(origin.Operands[i], binder))
            {
                return true;
            }
        }

        return false;
    }

    // Whether an Origin is a call's own region (OpenUnsolvedOrigins), keyed from UnsolvedKey, far from every argument evidence key.
    private static bool IsCallRegion(BoundOrigin origin) => origin is { Kind: OriginKind.Inference, Open: true } && origin.Slot < UnsolvedKey / 2;

    // J2: whether an Origin is a call's region for a Type slot's Origin (SlotRegion's key range, the 2^28 keys down from
    // SlotRegionKey): the region of a solved variable, never an open position that later evidence fills (FillOpenOrigins). A call's
    // unsolved region (CallRegion), keyed from UnsolvedKey below that range, is not one: later evidence fills it (DECISIONS BU-104).
    private static bool IsSlotRegion(BoundOrigin origin) => IsCallRegion(origin) && origin.Slot is <= SlotRegionKey and > SlotRegionKey - (1 << 28);

    // G1128: whether an Origin is a call's slot variable, the `index`-th distinct (bindings' sub-Types, polarity) query.
    private static bool IsSlotVariable(BoundOrigin origin) => IsCallRegion(origin) && origin.Slot is <= SlotVariableKey and > SlotVariableKey - MaxSlotVariables;

    private static int SlotVariableIndex(BoundOrigin origin) => SlotVariableKey - origin.Slot;

    // G1128 R1.3 (e) 1: a slot variable's index in its solve's span, whose width is the count measured at the slot step; an index past
    // it is a broken contract (Release check).
    private static int SlotVariableIndex(BoundOrigin origin, ReadOnlySpan<BoundOrigin> slotValues)
        => SlotVariableIndex(origin) is var index && (uint)index < (uint)slotValues.Length ? index
            : throw new InvalidOperationException("A slot variable is read only within its solve's span of SlotVariableCount values (InternalInvariant).");

    // Whether `origin` is `part` or a meet holding it.
    private static bool HoldsOrigin(BoundOrigin origin, BoundOrigin part)
    {
        if (ReferenceEquals(origin, part))
        {
            return true;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (HoldsOrigin(origin.Operands[i], part))
            {
                return true;
            }
        }

        return false;
    }

    // Whether `source`, a bound of the solution `(E and region)`, is a bound of `region` of its own: neither an operand of the
    // solution (E outlives the meet by SPEC 15.3.6's law, which bounds nothing) nor an Origin holding the region.
    private static bool BoundsSolved(BoundOrigin source, BoundOrigin solution, BoundOrigin region)
    {
        for (var i = 0; i < solution.Operands.Count; i++)
        {
            if (ReferenceEquals(source, solution.Operands[i]))
            {
                return false;
            }
        }

        return !HoldsOrigin(source, region);
    }

    // J2: the polarity of Origin argument `index` of `type` at `polarity` (SlotComponentPolarity's), by its variance.
    private static int OriginArgumentPolarity(BoundType type, int index, int polarity, Binding binding)
        => polarity == EveryPosition ? EveryPosition : ComposePolarity(polarity, binding.OriginArgumentVariance(type, index, binding));

    // The polarity of a position of `variance` at `polarity` (1, -1 or 0), the one composition of an Origin solve's walks.
    private static int ComposePolarity(int polarity, OriginVariance variance)
        => variance == OriginVariance.Covariant ? polarity : variance == OriginVariance.Contravariant ? -polarity : 0;

    // Whether an Origin the evidence of `call` supplied at a position of `polarity` is opened there, by J2 (OpenSlotOrigins) or as a slot
    // variable (BecomesSlotVariable): a fixed Origin (static, a parameter's or an input's, a local's region, a borrow's, an anonymous
    // function's omitted nested input Origin, fixed in its enclosing body), or a meet; an open stand-in is kept (BU-223; PLAN G1127 R1:
    // a local input is no stand-in, so `keep(.Some(a@ref), q)` with a Closure's `q: ref/(ref/i32)` opens it as rc3v's captures are).
    // At a covariant position a meet is opened unless it holds a region of this call: its candidate is the meet of every binding's Origin
    // (SPEC 10.8, 15.3.6), so a region that another call opened and its `let` fixed is an operand like any other (PLAN G2000: kept, it
    // left a binding's Origin out). Elsewhere a meet is opened only where each operand is: the other candidates compare bounds by premises,
    // which relate no region, so two bindings `(p and r1)` and `(p and r2)` with r1 = r2 = p would give none (conc2-v, pc2-v). Removed
    // when that comparison reads a region fixed at its call as its value; PLAN G1921's fixing alone does not (conc2-v, conc2m-v, pc2-v).
    private static bool OpensAsSlotRegion(BoundOrigin origin, int polarity, Koto call)
    {
        switch (origin.Kind)
        {
            case OriginKind.Static or OriginKind.Parameter or OriginKind.Input or OriginKind.Inference or OriginKind.Projection:
                return !origin.IsOpenStandIn;
            case OriginKind.Intersection when polarity == 1:
                return !HoldsOpenFrom(origin, call);
            case OriginKind.Intersection:
                for (var i = 0; i < origin.Operands.Count; i++)
                {
                    if (!OpensAsSlotRegion(origin.Operands[i], polarity, call))
                    {
                        return false;
                    }
                }

                return origin.Operands.Count != 0;
            default:
                return false;
        }
    }

    // Whether `origin` is an open region that `source` supplied or a meet holding one.
    private static bool HoldsOpenFrom(BoundOrigin origin, Koto source)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (HoldsOpenFrom(origin.Operands[i], source))
            {
                return true;
            }
        }

        return origin.Open && ReferenceEquals(origin.Binder, source);
    }

    // Whether `type` holds an open region that the known call signature of `source` supplied.
    private bool HasOpenOriginFrom(BoundType type, Koto source)
    {
        if (!type.CarriesOrigin)
        {
            return false;
        }

        if (type.Origin is { } origin && HoldsOpenFrom(origin, source))
        {
            return true;
        }

        var parts = this.PartsOf(type);
        for (var i = 0; i < parts.Origins.Count; i++)
        {
            if (HoldsOpenFrom(parts.Origins[i], source))
            {
                return true;
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (this.HasOpenOriginFrom(parts.Types[i], source))
            {
                return true;
            }
        }

        return false;
    }

    // Whether `type` names the Origin parameter `slot` of `binder` (EvidenceNames): a node of its Origin summary, a meet's operand included.
    private bool MentionsOriginSlot(BoundType type, Koto binder, int slot)
    {
        foreach (var origin in this.SummaryOf(type).Nodes)
        {
            if (origin.Kind == OriginKind.Parameter && ReferenceEquals(origin.Binder, binder) && origin.Slot == slot)
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.3.6, 15.6.4 steps 1, 3 (DECISIONS BU-104, superseding BU-51's region clause): after a candidate's solve, every Origin of
    // the callee that the solve leaves unsolved (no evidence, no equality, no result and no representative), whatever names it, a
    // supplied parameter's premise included, is a local region of the call, solved with the body's other local regions by its uses
    // until a `let` declaration fixes it (SPEC 15.4.4: the local's own region then, with no candidate where none is recorded, Reaches)
    // where its call recorded no upper bound on it, and fixed at its call where it did
    // (FixCallRegions, PLAN G1862); the premises the call's judgment visits over it, the waiting part's fit
    // included, are that region's bounds, recorded on its row (a result-only `s` of `constant() -> ref/i32 during s`, one only a default
    // names, the Origins only a join's or an aggregate's `.None` leaves name), and whether it has a candidate (SPEC 15.3.6) is read
    // from those bounds: one with none recorded has none. One that a `let` declaration or its call fixes (LocalRegion.FixedBy) is no
    // call region still forming (OriginClasses' FormingCallRegion), so a Closure body that carries it reads it through those bounds, or
    // as a fixed Origin with no premise where none is recorded (15.6.5).
    // It needs no annotation and is never replaced by static. It is the call's open region (CallRegion); the input Origins are opened
    // too (an elided parameter Origin a Never argument leaves without one, SPEC 10.8; PLAN G410). `origins` and `inputs` are the callee
    // binder's slots, a Function Type's none and its per-call inputs.
    private void OpenUnsolvedOrigins(Koto call, Span<BoundOrigin> origins, Span<BoundOrigin> inputs)
    {
        for (var i = 0; i < origins.Length; i++)
        {
            origins[i] ??= this.CallRegion(call, i);
        }

        for (var i = 0; i < inputs.Length; i++)
        {
            inputs[i] ??= this.CallRegion(call, -1 - i);
        }
    }

    // SPEC 15.3.6, 15.6.4 step 1: the region of `call` for a callee Origin no evidence supplies: Origin parameter `index` (from 0) or
    // input Origin `-1 - index`, or a Never `$tryWrite` writer's Origin argument `index` (BindTryWrite). Keyed apart from argument
    // evidence by UnsolvedKey, parameters up and inputs down, all below UnsolvedKey / 2, so IsCallRegion holds for every one.
    private BoundOrigin CallRegion(Koto call, int index) => this.OpenOrigin(call, UnsolvedKey + index);

    // The region of `call` for an opened variable (OriginInference.OpensRegion), an Origin parameter or a per-call input of the callee. By
    // design it is BU-104's region for the call's unsolved Origins (OpenUnsolvedOrigins), so the call has one region per (call, Origin): an
    // input that J2 opens and the solve leaves unsolved (a Never argument's) is that one region.
    private BoundOrigin CallRegion(Koto call, BoundOrigin variable) => this.CallRegion(call, variable.Kind == OriginKind.Input ? -1 - variable.Slot : variable.Slot);

    // SPEC 10.8.1, 15.3.6, 15.6.4 step 1 (PLAN G1862): the region of construction `call` for its declaring Type's own slot `index` that
    // no argument and no expected owner Type fixes (ConstructorType), keyed by the call, so that the call is its binder as for every other
    // region of the call (CallRegionComplete, FixCallRegions); apart from the constructor's own Origin parameters'
    // keys (CallRegion). IsCallRegion holds; IsSlotRegion and IsSlotVariable do not.
    private BoundOrigin ConstructionRegion(InvocationKoto call, int index) => this.OpenOrigin(call, ConstructionSlotKey - index);

    // SPEC 15.3.6, 15.4.4, 15.6.4 (R1-a, PLAN G2334; Binding.LocalRegions' RegionBounded reads it): whether a call's region has every bound
    // its candidate reads, so that the candidate has an answer before the body is bound. Three answers. **Its value:** the region is fixed at
    // its call, which published its value (FixCallRegions, CompleteMeet). **No candidate:** the region is open, with no recorded upper
    // bound, at covariant positions alone, so no later use bounds it (below). **None yet** (false): an open region at an invariant or a
    // contravariant position, which later uses bound, or with a recorded upper bound; and a region fixed at its call whose bounds are not
    // complete. The last holds also where they reach nothing, a shared raw borrow's anchor or a `let` region with no candidate alone: that
    // region is told apart from a waiting one only where the body is bound, as the body still bounds an anchor (AnchorSources), and until
    // then a reader takes the safe answer, undecided.
    // No candidate: its binder node is bound and its bound Type names the
    // region only at covariant positions (OccurrenceVariance), and the region has no recorded upper bound. The binder node is the call
    // (its result; a construction's unsupplied slot too, ConstructionRegion), or for the regions keyed
    // elsewhere: an interpolation's segment call (Binding.Interpolation), a function reference's use (Binding.OriginInference); the
    // composition of variances keeps each safe: a callee's Function Type composes its result covariantly and its inputs contravariantly, and
    // a region its node's Type does not name is Unused, not complete. Such a region is no destination: a later use relates it as the longer
    // end, a lower bound, which no covariant candidate reads (15.3.6); a later slot solve keeps it only beside another open region
    // (FillOpenOrigins), within the expression or after a `let` declaration fixed it (15.4.4). With no bound it has no answer (DECISIONS
    // BU-127): Owned over it is Unknown, never Refuted (8.3.1), so step 5 leaves the candidate applicable (10.1). A region a later write or
    // call can bound (an invariant or contravariant position), or one with a recorded upper bound, waits for the body (PLAN G1030).
    // OccurrenceVariance begins a `visitedParts` query on RegionBounded's path, which may run inside another `visitedParts` walk (CarryPart,
    // the existence walks HasLocalRegion and HasRegionBounds): a nested query has its own frame (Binding.TypeMemo's invariant), so the
    // nesting changes no answer; no memo (the window's RP8 Bind reading decides whether one is needed).
    private bool CallRegionComplete(BoundOrigin region)
    {
        if (this.Region(region) is { FixedBy: RegionFixing.Call } row)
        {
            return !row.Published.IsEmpty;
        }

        var result = region.Binder is { } binder ? HirTables.TypeOf(binder) : null;
        return IsCallRegion(region) && result is not null && !this.HasRecordedBound(region) &&
            this.OccurrenceVariance(result, region, null, this) == OriginVariance.Covariant;
    }

    // SPEC 15.8.2, 15.6.4, 15.3.6 (B1; DECISIONS BU-104): a value call's instance of its callee Closure's call result atom, the per-call
    // result Origin P8 publishes where a source was left out: a region of the calling body that only the call's result names, so with no
    // source it has no answer (CallRegionComplete reads it once the call is bound). Binding.ValueCalls' ValueCallResult builds it.
    private BoundOrigin CallResultRegion(Koto call) => this.OpenOrigin(call, CallResultKey);

    // SPEC 8.1.2, 10.8: the open region of a solve's node (a call, a function reference's use) for the outer Origin that an annotated
    // occurrence of pair slot `slot`'s original leaves to other evidence; keyed apart from argument evidence and from CallRegion.
    private BoundOrigin AnnotatedOuterRegion(Koto source, int slot) => this.OpenOrigin(source, (UnsolvedKey / 4) - slot);

    // J2 (SPEC 10.8, 15.3.6; the owner's O-358 (a); PLAN G936): the region of `call` for the `ordinal`-th Origin position of its callee's
    // Type slot `slot`'s solution (OpenSlotOrigins), keyed down from SlotRegionKey, between the CallRegion keys and UnsolvedKey / 2, so
    // IsCallRegion holds for every one; slots and positions past 2^14 share a region, which only joins their bounds.
    private BoundOrigin SlotRegion(Koto call, int slot, int ordinal) => this.OpenOrigin(call, SlotRegionKey - (((slot & 0x3FFF) << 14) | (ordinal & 0x3FFF)));

    // J2 (SlotSolution.OpenWaited): a Type slot's solution with each Origin E at a covariant position (`polarity` 1 at the root;
    // SlotComponentPolarity) that its evidence supplied written as SPEC 15.3.6's covariant candidate, the meet `(E and region)` of the
    // evidence's bound and the call's region for that position (SlotRegion), which stands for the bounds the waiting part gives after
    // selection; in pre-order (a Type's own Origin, its Origin arguments, then each component's), so every run of the candidate opens
    // the same regions, and E is kept beside its region in the candidate's openings (`opened`, OriginInference.Open). The meet is
    // the fixpoint of SPEC 10.8's covariant binding: a later run's evidence and its completed waiting part give it back, and it is
    // kept, as every meet holding a region of this call. A contravariant Origin's candidate is a lower bound and an invariant one's the
    // equality, which keep the evidence's binding. Kept also: an open region (already a region the body's solve decides: a call's,
    // an argument's per-call stand-in), an Origin that no substitution replaces (a raw anchor, a Constraint set's slot), a raw layer's
    // Origin, and a Function Type as the evidence binds it: its Origins include its own per-call quantification (SPEC 15.3.4), which
    // this walk does not track (PLAN G942's slot form).
    private BoundType OpenSlotOrigins(BoundType type, Koto call, int slot, int polarity, ref int ordinal, OriginInference opened)
    {
        if (!type.CarriesOrigin || polarity != 1 || type.Kind == BoundTypeKind.Function)
        {
            return type;
        }

        var origin = type.Origin is { } outer && OpensAsSlotRegion(outer, polarity, call) ? this.OpenSlotOrigin(outer, this.SlotRegion(call, slot, ordinal++), opened) : type.Origin;
        var parts = this.PartsOf(type);
        var components = this.RentTypes(parts.Types.Count);
        var origins = this.originScratch.Rent(parts.Origins.Count);
        try
        {
            var changed = !ReferenceEquals(origin, type.Origin);
            for (var i = 0; i < parts.Origins.Count; i++)
            {
                var own = OriginArgumentPolarity(type, i, polarity, this);
                origins[i] = own == 1 && OpensAsSlotRegion(parts.Origins[i], own, call)
                    ? this.OpenSlotOrigin(parts.Origins[i], this.SlotRegion(call, slot, ordinal++), opened) : parts.Origins[i];
                changed |= !ReferenceEquals(origins[i], parts.Origins[i]);
            }

            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = this.OpenSlotOrigins(parts.Types[i], call, slot, this.SlotComponentPolarity(type, i, polarity), ref ordinal, opened);
                changed |= !ReferenceEquals(components[i], parts.Types[i]);
            }

            return changed ? this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, origins.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), origins.AsSpan(0, parts.Origins.Count)) : type;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }
    }

    // An opened slot Origin: the evidence's bound, kept in the candidate's openings, met with its region.
    private BoundOrigin OpenSlotOrigin(BoundOrigin bound, BoundOrigin region, OriginInference opened) => this.Meet(opened.Open(this, region, bound), region);

    // J2: the polarity of component `index` of `type` at `polarity` (1 covariant, -1 contravariant, 0 invariant), as an Origin solve
    // collects it (ComponentPolarity), a Function Type's interior included: there a callee variable's polarity is the direction of the
    // bound its position gives (SPEC 15.3.6, 10.8), the composition the solve's walk reads (CollectOriginInference); EveryPosition stays.
    // Shared by the solution's walk (OpenSlotOrigins) and the positions' (CollectPositionNames).
    private int SlotComponentPolarity(BoundType type, int index, int polarity)
        => polarity == EveryPosition ? EveryPosition : this.ComponentPolarity(type, index, polarity, default);

    // G1128: the call's `index`-th slot variable (IsSlotVariable).
    private BoundOrigin SlotVariable(Koto call, int index) => this.OpenOrigin(call, SlotVariableKey - index);

    private BoundOrigin OpenOrigin(Koto source, int key, bool localInput = false)
    {
        if (!this.openOrigins.TryGetValue((source, key), out var origin))
        {
            origin = new(OriginKind.Inference, source, key) { Open = true, InputIndex = -1, IsLocalInput = localInput, Body = this.formingBody };
            this.openOrigins.Add((source, key), origin);
        }

        return origin;
    }

    // SPEC 10.8 ("a per-call Origin never solves an Origin inside a slot"), 15.3.4: the evidence Type a slot takes, with each Origin
    // that a Function Type around it quantifies replaced: the known call signature's own (`binder`'s, an Item's or a Closure's or its
    // Function Type's) by the open region of `source`, which other evidence fills, and the per-call input of a Function Type whose pair the
    // walk entered at a covariant position (inferPairs: one the evidence nests in a container, a Field's Type or a Function result; PLAN
    // G2342) by the call's inference variable for it (EvidenceVariable). An Origin that a Function Type inside `type` quantifies stays its
    // own: the slot then holds that whole Type.
    private BoundType OpenKnownOrigins(BoundType type, Koto? binder, Koto? source, Koto call)
    {
        if (!type.CarriesOrigin || !this.HoldsQuantified(type, binder))
        {
            return type;
        }

        var enclosing = this.ownQuantifiers.Count;
        if (type.Kind == BoundTypeKind.Function)
        {
            this.ownQuantifiers.Add(type);
        }

        var origin = type.Origin is { } outer ? this.OpenKnownOrigin(outer, binder, source, call) : null;
        var parts = this.PartsOf(type);
        var components = this.RentTypes(parts.Types.Count);
        var origins = this.originScratch.Rent(parts.Origins.Count);
        try
        {
            var changed = !ReferenceEquals(origin, type.Origin);
            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = this.OpenKnownOrigins(parts.Types[i], binder, source, call);
                changed |= !ReferenceEquals(components[i], parts.Types[i]);
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                origins[i] = this.OpenKnownOrigin(parts.Origins[i], binder, source, call);
                changed |= !ReferenceEquals(origins[i], parts.Origins[i]);
            }

            return changed ? this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, origins.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), origins.AsSpan(0, parts.Origins.Count)) : type;
        }
        finally
        {
            this.ownQuantifiers.RemoveRange(enclosing, this.ownQuantifiers.Count - enclosing);
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }
    }

    // Whether `type` names an Origin that OpenKnownOrigin would replace, before the walk rebuilds anything.
    private bool HoldsQuantified(BoundType type, Koto? binder)
    {
        foreach (var node in this.SummaryOf(type).Nodes)
        {
            if ((node.Kind is OriginKind.Input or OriginKind.Parameter && ReferenceEquals(node.Binder, binder)) || this.EnteredPattern(node) is not null)
            {
                return true;
            }
        }

        return false;
    }

    private BoundOrigin OpenKnownOrigin(BoundOrigin origin, Koto? binder, Koto? source, Koto call)
    {
        if (origin.Kind is OriginKind.Input or OriginKind.Parameter && origin.Binder is { } quantifier && !this.QuantifiedInside(quantifier))
        {
            if (ReferenceEquals(quantifier, binder))
            {
                return this.OpenOrigin(source!, origin.Kind == OriginKind.Input ? origin.Slot : -1 - origin.Slot);
            }

            if (this.EnteredPattern(origin) is { } pattern)
            {
                return this.EvidenceVariable(call, pattern, origin.Slot);
            }
        }

        if (origin.Kind == OriginKind.Intersection && origin.Operands.Count != 0)
        {
            var result = this.OpenKnownOrigin(origin.Operands[0], binder, source, call);
            for (var i = 1; i < origin.Operands.Count; i++)
            {
                result = this.Meet(result, this.OpenKnownOrigin(origin.Operands[i], binder, source, call));
            }

            return result;
        }

        return origin;
    }

    // Whether a Function Type the OpenKnownOrigins walk is inside quantifies `quantifier`'s Origins.
    private bool QuantifiedInside(Koto quantifier)
    {
        foreach (var inside in this.ownQuantifiers)
        {
            if (QuantifiesInputsOf(inside, quantifier))
            {
                return true;
            }
        }

        return false;
    }

    // PLAN G2342 (SPEC 10.8, 15.3.6, 10.7): the call's one inference variable for per-call input `slot` of an actual Function Type that
    // the walk met with the callee's Function Type `pattern`, wherever a slot reads across that Type's quantifier: a slot variable of
    // `call`'s solve (SlotVariable, counted with the others and under MaxSlotVariables' limit), one per evidence occurrence and input, so
    // the slots that one occurrence's input and result bind (A and B of `(A) -> B`, retfn-v) name one variable and two occurrences two.
    // Every binding and fit bounds it at its polarity (CollectOriginInference), none rewrites it (FillOpenOrigins), and the call's solve
    // values it once for all its slots; without a candidate it stays the call's region (SlotValue).
    private BoundOrigin EvidenceVariable(Koto call, Koto pattern, int slot)
    {
        if (!this.evidenceVariables.TryGetValue((call, pattern, slot), out var index))
        {
            index = this.evidenceVariableCounts.GetValueOrDefault(call);
            this.evidenceVariableCounts[call] = index + 1;
            this.evidenceVariables.Add((call, pattern, slot), index);
            this.slotVariables++;
        }

        return this.SlotVariable(call, index);
    }

    // Whether `type` names one of the slot variables `inference` values (an evidence variable among them).
    private bool NamesSlotVariable(BoundType type, OriginInference inference)
    {
        foreach (var node in this.SummaryOf(type).Nodes)
        {
            if (inference.SolvesSlotVariable(node))
            {
                return true;
            }
        }

        return false;
    }

    // Enters an Infer walk's Function Type pair (inferPairs) at `polarity` and returns the depth to leave it at. Only a pair at a covariant
    // position is entered: there the fit instantiates the actual Type's per-call inputs; at any other the callee supplies them, so they are
    // rigid and propose nothing (DECISIONS BU-221; SPEC 10.7, 15.3.7).
    private int EnterInferPair(BoundType pattern, BoundType actual, int polarity)
    {
        var enclosing = this.inferPairs.Count;
        if (polarity == 1 && pattern.Kind == BoundTypeKind.Function && actual.Kind == BoundTypeKind.Function && actual.Binder is { } own)
        {
            this.inferPairs.Add((own, pattern.Binder ?? own));
        }

        return enclosing;
    }

    private void LeaveInferPair(int enclosing) => this.inferPairs.RemoveRange(enclosing, this.inferPairs.Count - enclosing);

    // The callee's Function Type that the walk met the actual Function Type quantifying `origin` with, a per-call input of an entered pair
    // (a rigid Origin is none: its comparison quantifies it); null for any other Origin.
    private Koto? EnteredPattern(BoundOrigin origin)
    {
        for (var i = this.inferPairs.Count - 1; origin is { Kind: OriginKind.Input, IsRigid: false } && i >= 0; i--)
        {
            if (ReferenceEquals(this.inferPairs[i].Actual, origin.Binder))
            {
                return this.inferPairs[i].Pattern;
            }
        }

        return null;
    }

    // SPEC 15.3.6, 10.8: after selection, a slot that only the argument's own per-call Origin would satisfy is MissingOriginBinding_Kd
    // at the call (ReportPerCallOrigin), with the argument related (role 1) and, for the Type parameter that slot is, the selected
    // declaration (role 2, read for the parameter's name and not shown) and its ordinal; with no such parameter ("the Type argument")
    // the argument alone, so no Reason is -1.
    private BoundType? FailPerCallOrigin(InvocationKoto call, FunctionKoto selected, ReadOnlySpan<BoundType?> slots, Koto argument)
    {
        for (var g = 0; g < selected.GenericArguments.Count; g++)
        {
            if (slots[g] is { } solution && this.HasOpenOriginFrom(solution, argument))
            {
                return this.Record(
                    call,
                    BindingFailure.MissingOrigin,
                    [new(ProblemFactKind.Related, this.FactSite(argument), 1), new(ProblemFactKind.Related, this.FactSite(selected), 2), new(ProblemFactKind.Reason, SourceRef.Of(call), g)]);
            }
        }

        return this.Record(call, BindingFailure.MissingOrigin, [new(ProblemFactKind.Related, this.FactSite(argument), 1)]);
    }

    // SPEC 15.3.6, 10.8: `type` with each open region that the known call signature of `source` put in place of its k-th per-call input
    // replaced by the outer Origin of the k-th input of `signature`, the required call signature at that parameter: the per-call Origin
    // that alone would satisfy the slot. Null when `type` holds no such open region. With `fixedOnly`, only a required input over a
    // fixed Origin, such as the callee's `x` of `(ref/i32 during x) -> T`, replaces its open region: SPEC 10.7 instantiates the
    // argument's per-call input to that Origin, which is then a solution of the slot, not a per-call Origin.
    private BoundType? PerCallStandIn(BoundType type, Koto source, BoundType signature, bool fixedOnly = false)
    {
        var replaced = this.ReplaceOpenOrigins(type, source, signature, fixedOnly);
        return ReferenceEquals(replaced, type) ? null : replaced;
    }

    // SPEC 10.7, 10.8: the slot solutions with each open region of `source` at a required input over a fixed Origin instantiated to that
    // Origin, once the fit holds with it (PerCallStandIn with `fixedOnly`).
    private void InstantiateOpenOrigins(SlotFrame frame, int count, Koto source, BoundType signature)
    {
        for (var g = 0; g < count; g++)
        {
            if (frame.Types[g] is { } solution)
            {
                frame.SetType(g, this.ReplaceOpenOrigins(solution, source, signature, true));
            }
        }
    }

    private BoundType ReplaceOpenOrigins(BoundType type, Koto source, BoundType signature, bool fixedOnly = false)
    {
        if (!type.CarriesOrigin)
        {
            return type;
        }

        var origin = type.Origin is { } outer ? this.ReplaceOpenOrigin(outer, source, signature, fixedOnly) : null;
        var parts = this.PartsOf(type);
        var components = this.RentTypes(parts.Types.Count);
        var origins = this.originScratch.Rent(parts.Origins.Count);
        try
        {
            var changed = !ReferenceEquals(origin, type.Origin);
            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = this.ReplaceOpenOrigins(parts.Types[i], source, signature, fixedOnly);
                changed |= !ReferenceEquals(components[i], parts.Types[i]);
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                origins[i] = this.ReplaceOpenOrigin(parts.Origins[i], source, signature, fixedOnly);
                changed |= !ReferenceEquals(origins[i], parts.Origins[i]);
            }

            return changed ? this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, origins.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), origins.AsSpan(0, parts.Origins.Count)) : type;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }
    }

    private BoundOrigin ReplaceOpenOrigin(BoundOrigin origin, Koto source, BoundType signature, bool fixedOnly)
    {
        if (origin.Open && ReferenceEquals(origin.Binder, source))
        {
            // A required input's own per-call Origin is the outer Origin of a direct borrow that the signature's binder
            // (BoundType.Binder) quantifies at that position (SPEC 8.10); any other Origin there is fixed.
            var inputs = signature.Components[0];
            return origin.Slot >= 0 && origin.Slot < inputs.Components.Count && inputs.Components[origin.Slot].Origin is { Open: false } perCall &&
                !(fixedOnly && perCall is { Kind: OriginKind.Input, Occurrence: null } && ReferenceEquals(perCall.Binder, signature.Binder) && perCall.Slot == origin.Slot) ? perCall : origin;
        }

        if (origin.Kind == OriginKind.Intersection && origin.Operands.Count != 0)
        {
            var result = this.ReplaceOpenOrigin(origin.Operands[0], source, signature, fixedOnly);
            for (var i = 1; i < origin.Operands.Count; i++)
            {
                result = this.Meet(result, this.ReplaceOpenOrigin(origin.Operands[i], source, signature, fixedOnly));
            }

            return result;
        }

        return origin;
    }

    // SPEC 10.8 ("another argument's Origin at an open position solves it"): the open regions that later evidence fills are an
    // argument's per-call stand-in and a call's unsolved region (CallRegion), the stand-ins (BoundOrigin.IsOpenStandIn); a slot region
    // (IsSlotRegion) stands for a solved variable and is neither (J2), and a local input is fixed in its body (PLAN G1127 R1). Nor is a
    // region that its own call has fixed (TakesNoLaterBound): it has its bounds, so it is evidence as any other Origin, in either order:
    // the slot's Origin is the meet of both at a covariant position and is equal to both at an invariant one, at a contravariant one the
    // strongest lower bound (SPEC 15.3.6); filled, its bound would be lost (`last(p, pick(p, .Some(n@ref)))`).
    // Nor is a region of an enclosing body, a call's that still forms around this Closure included: it is fixed here (SPEC 15.3.4, 15.6.5).
    // Nor is a call's slot variable (an evidence Function Type's per-call Origin, EvidenceVariable): its solve values it (PLAN G2342).
    // `type` with each open region replaced by the Origin that `other` has at the same position, when that one is an ordinary Origin,
    // or also an open region of `other` (`takeOpen`), so that two open positions keep the earlier region. Unequal structure is left to
    // the caller's ordinary comparison.
    private BoundType FillOpenOrigins(BoundType type, BoundType other, bool takeOpen)
    {
        if (ReferenceEquals(type, other) || !type.CarriesOrigin || !other.CarriesOrigin || type.Kind != other.Kind || type.Components.Count != other.Components.Count ||
            type.OriginArguments.Count != other.OriginArguments.Count)
        {
            return type;
        }

        var (parts, otherParts) = (this.PartsOf(type), this.PartsOf(other));
        if (parts.Types.Count != otherParts.Types.Count || parts.Origins.Count != otherParts.Origins.Count)
        {
            return type;
        }

        var origin = Fill(type.Origin, other.Origin, takeOpen);
        var components = this.RentTypes(parts.Types.Count);
        var origins = this.originScratch.Rent(parts.Origins.Count);
        try
        {
            var changed = !ReferenceEquals(origin, type.Origin);
            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = this.FillOpenOrigins(parts.Types[i], otherParts.Types[i], takeOpen);
                changed |= !ReferenceEquals(components[i], parts.Types[i]);
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                origins[i] = Fill(parts.Origins[i], otherParts.Origins[i], takeOpen)!;
                changed |= !ReferenceEquals(origins[i], parts.Origins[i]);
            }

            return changed ? this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, origins.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), origins.AsSpan(0, parts.Origins.Count)) : type;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }

        BoundOrigin? Fill(BoundOrigin? origin, BoundOrigin? supplied, bool takeOpen)
            => origin is { IsOpenStandIn: true } && !IsSlotRegion(origin) && !IsSlotVariable(origin) && !this.TakesNoLaterBound(origin) && !EnclosingAtom(origin, this.formingBody) && supplied is not null &&
                (supplied.Kind != OriginKind.Inference || (takeOpen && supplied.Open)) ? supplied : origin;
    }

    /// <summary>The `openOrigins` family's one accessor (DECISIONS BU-220): a kept interner, a source's open regions (Inference atoms whose
    /// slot is the key) in its module's NodeColumns at its SyntaxId, one KeyedRow of them, never reset; a renumbering moves the row with
    /// its source. Its members keep the names and the tuple key its readers use.</summary>
    private readonly struct OpenOriginRows(Binding binding)
    {
        internal bool TryGetValue((Koto Source, int Key) key, [NotNullWhen(true)] out BoundOrigin? origin)
            => (origin = key.Source.SyntaxOwner is { } table ? KeyedRow.Find(HirTables.In(table).Families.OpenOrigins.Get(key.Source.SyntaxId), new(OriginKind.Inference, key.Key, false, key.Source), AtomKey, ref binding.originRowProbes) : null) is not null;

        internal void Add((Koto Source, int Key) key, BoundOrigin origin)
        {
            if (this.TryGetValue(key, out _))
            {
                throw new ArgumentException($"An open region is already interned at {key}.", nameof(key));
            }

            KeyedRow.Put(ref HirTables.Of(key.Source).Families.OpenOrigins.Ref(key.Source.SyntaxId), Interned(origin, key.Source, new(OriginKind.Inference, key.Key, false, key.Source)), AtomKey, ref binding.originRowProbes);
        }
    }
}
