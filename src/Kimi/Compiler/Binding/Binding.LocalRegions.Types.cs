// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The Types of locals over the local-region graph (SPEC 15.4.4): a Type inferred per part opened into region slots, a local's, `let` or
// `var`, a var Pattern binding's and a var for slot's alike (LocalBorrowType), a reassignable one's Closure environment as the definition states it
// under the opened Origin arguments that the signature reads (LocalOpening.Stated), a result's own body's regions resolved to their values at
// their positions in the result (ResolveLocalResultOrigins: LocalRegions' PositionOf and PositionValue, a call's open region through
// SourcesValue), and the queries on the regions of a Type's parts (HasLocalRegion, which also counts a pending atom,
// HasRegionBounds, CarrierOf).
public sealed partial class Binding
{
    // What a part-by-part rewrite of a Type (RebuildEachPart) makes of each Origin position, `place` its number among the Type's parts (PartsOf;
    // -1: the Type's own layer), and of each component Type, at its row.
    private interface IPartRewrite
    {
        BoundOrigin Origin(BoundOrigin origin, OriginVariance row, int place = -1);

        BoundType Part(BoundType part, OriginVariance row, in PartSite at = default);
    }

    // Where RebuildEachPart meets a component Type: the Type it is a part of, that Type's row, its Origin arguments as rewritten, and the part's
    // number among its parts (PartsOf).
    private readonly record struct PartSite(BoundType? Whole, OriginVariance Row, BoundOrigin[] Arguments, int Place);

    // Whether an Origin of the Type's parts, a raw layer's included, is a local region or a pending atom; a Function or Function Item part
    // keeps its own, so no Origin summary answers it, and each distinct part is visited once per query (DECISIONS BU-19, BU-63).
    internal bool HasLocalRegion(BoundType type)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return this.LocalRegionPart(type, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    // SPEC 15.3.6 (O-799 (P); O-1066 (B)): the state of the local regions a Type read at their body's published values (RegionValuesAt)
    // still names: Undecided where one's value is pending, not answered yet: a `var` region's candidate, read once its body is bound
    // (VarRegion), a waiting close (FixedBy Pending) or a pending atom; else Absent: a region with no value, a value naming a local region,
    // or a value per Semantics case, which no one Origin of a Type can name (SPEC 8.15.2); else None. Each distinct part is visited once
    // per query (DECISIONS BU-19).
    internal RegionValueState ReadRegionState(BoundType read)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return this.RegionStatePart(read, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    // SPEC 15.6, 15.6.5: the Origin, read at a use, through which a value of a Type carries `origin`, judged without flow: one the Type
    // names (a meet operand included) or a local region with `origin` among its sources; null when the value does not carry it. Each
    // distinct part is visited once per query (DECISIONS BU-19, BU-63): a part met again carried nothing, since a carrier ends the walk.
    internal BoundOrigin? CarrierOf(BoundType type, BoundOrigin origin, Koto use)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return this.CarrierPart(type, origin, use, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    // Whether an Origin of the Type's parts has region bounds; each distinct part is visited once per query (DECISIONS BU-19).
    internal bool HasRegionBounds(BoundType type)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return this.RegionBoundsPart(type, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    // SPEC 15.3.6, 15.4.4, 10.8 (PLAN G492-a (ii) revision 2): a Type as a selection reads it at `use`, an argument's Type its evidence,
    // with each `let` region of the use's own body read as its value (RegionValueAtUse), and a place's region left as it is, since a call that takes the
    // place may ask one more bound of it (AsksPlace); one call is one query of rewrittenParts, each
    // distinct part rebuilt once. A Function or Function Item part is a contract and keeps its own Origins.
    internal BoundType RegionValuesAt(BoundType type, Koto use)
    {
        if (this.regionValues == 0 || !this.HasLocalRegion(type))
        {
            return type;
        }

        var query = this.rewrittenParts.Begin(this.storageVersion);
        try
        {
            return this.RegionValuesPart(type, use, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
        }
    }

    // SPEC 15.4.4, 15.6.5 (PLAN G492-a (ii) revision 2): whether a local region of a body takes part in a fit at `use`, each Type read
    // there (RegionValuesAt), so a `let` region of the use's own body takes part as its value: the fit then leaves its Origin positions
    // as rows at the use (FitsValueAt, its one reader), and otherwise is judged where it is formed.
    internal bool RegionalAt(BoundType actual, BoundType expected, Koto use)
        => this.HasLocalRegion(this.RegionValuesAt(actual, use)) || this.HasLocalRegion(this.RegionValuesAt(expected, use));

    // A pending atom (SPEC 15.6.5; DECISIONS R4-M126 §2.5) is fitted as a local region is: the fit checks the structure now and leaves
    // its Origin positions as obligations, judged once the Closure is classified.
    private static bool HasLocalRegion(BoundOrigin origin)
    {
        if (IsLocalRegion(origin) || PendingAtom(origin))
        {
            return true;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (HasLocalRegion(origin.Operands[i]))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.6.5, 14.8.3 (DECISIONS BU-197): the region owners whose whole stored Type is inferred per part, opened at the declaration
    // (LocalBorrowType): a local and a reassignable binding. A `let` Pattern binding or for slot stores the bound T as it is; only the
    // layer its reach adds is its own region (BindingTypeOf).
    private static bool InfersStoredType(Koto declaration) => declaration is VariableKoto || IsMutableDeclaration(declaration);

    // A Type's own Origin layer, resolved or still raw: the one read of the raw role for the region walks of this file (LocalRegionPart,
    // RegionStatePart).
    private static BoundOrigin? OwnOrigin(BoundType type) => type.Origin ?? type.RawOrigin;

    private BoundOrigin? CarrierPart(BoundType type, BoundOrigin origin, Koto use, uint query)
    {
        if (this.RegionCarrier(type.Origin, origin, use) is { } own)
        {
            return own;
        }

        var typeParts = this.PartsOf(type);
        for (var i = 0; i < typeParts.Origins.Count; i++)
        {
            if (this.RegionCarrier(typeParts.Origins[i], origin, use) is { } argument)
            {
                return argument;
            }
        }

        for (var i = 0; i < typeParts.Types.Count; i++)
        {
            if (this.FirstVisit(typeParts.Types[i], query) && this.CarrierPart(typeParts.Types[i], origin, use, query) is { } part)
            {
                return part;
            }
        }

        return null;
    }

    // An Origin of a Type read at a use, when it carries `origin` (CarrierOf).
    private BoundOrigin? RegionCarrier(BoundOrigin? expression, BoundOrigin origin, Koto use)
        => expression is not null && this.OriginAtUse(expression, use, RegionCases.Every) is var read && this.RegionContains(read, origin) ? read : null;

    private bool LocalRegionPart(BoundType type, uint query)
    {
        if (!type.CarriesAnyOrigin || type.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem)
        {
            return false;
        }

        if (OwnOrigin(type) is { } origin && HasLocalRegion(origin))
        {
            return true;
        }

        var parts = this.PartsOf(type);
        for (var i = 0; i < parts.Origins.Count; i++)
        {
            if (HasLocalRegion(parts.Origins[i]))
            {
                return true;
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (this.FirstVisit(parts.Types[i], query) && this.LocalRegionPart(parts.Types[i], query))
            {
                return true;
            }
        }

        return false;
    }

    private RegionValueState RegionStatePart(BoundType type, uint query)
    {
        if (!type.CarriesAnyOrigin || type.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem)
        {
            return RegionValueState.None;
        }

        var parts = this.PartsOf(type);
        var state = OwnOrigin(type) is { } own ? this.RegionState(own) : RegionValueState.None;
        for (var i = 0; i < parts.Origins.Count; i++)
        {
            state = (RegionValueState)Math.Max((int)state, (int)this.RegionState(parts.Origins[i]));
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            state = this.FirstVisit(parts.Types[i], query) ? (RegionValueState)Math.Max((int)state, (int)this.RegionStatePart(parts.Types[i], query)) : state;
        }

        return state;
    }

    private RegionValueState RegionState(BoundOrigin origin)
    {
        var state = !IsLocalRegion(origin) ? (PendingAtom(origin) ? RegionValueState.Undecided : RegionValueState.None)
            : (RegionVariable(origin) && VarRegion(origin)) || this.Region(origin) is { FixedBy: RegionFixing.Pending } ? RegionValueState.Undecided
            : RegionValueState.Absent;
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            state = (RegionValueState)Math.Max((int)state, (int)this.RegionState(origin.Operands[i]));
        }

        return state;
    }

    private bool RegionBoundsPart(BoundType type, uint query)
    {
        if (!type.CarriesOrigin || type.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem)
        {
            return false;
        }

        if (type.Origin is { } origin && this.HasRegionBounds(origin))
        {
            return true;
        }

        var parts = this.PartsOf(type);
        for (var i = 0; i < parts.Origins.Count; i++)
        {
            if (this.HasRegionBounds(parts.Origins[i]))
            {
                return true;
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (this.FirstVisit(parts.Types[i], query) && this.RegionBoundsPart(parts.Types[i], query))
            {
                return true;
            }
        }

        return false;
    }

    // `slot` is the local's next region slot (BindVariableCore; a Pattern binding's or for slot's first, BindingTypeOf). SPEC 15.4.2,
    // 15.6.5, 15.3.4 (PLAN G492-a (ii)): the unwritten slots of a Type inferred per part (InfersStoredType) are its regions, `let` and
    // `var` alike, opened at its declaration (15.4.4), one per stored part and place: each path of a reassignable binding's storage is a
    // place a store writes apart (IsMutableDeclaration), so its paths are opened apart; a `let` local is one place, so a stored part met on
    // several of its paths is opened once, in one query of rewrittenParts. The fit records each region's bound from the value
    // (CheckTypeUse). Each slot's row is its position's variance in the local's Type, composed as RelationWalk composes it; a `let` local's
    // part met again keeps its first row, which no reader reads (its value is published), and its regions, which merge its paths
    // (DECISIONS R8-M56), are marked so (MarkMerged; PLAN G922 U1).
    private BoundType LocalBorrowType(BoundType type, Koto owner, Koto value, int slot)
    {
        if (!InfersStoredType(owner) || !type.RelatesOrigin)
        {
            return type;
        }

        var opening = new LocalOpening(this, owner, value, slot, IsMutableDeclaration(owner) ? 0u : this.rewrittenParts.Begin(this.storageVersion));
        BoundType result;
        try
        {
            result = opening.Part(type, OriginVariance.Covariant);
        }
        finally
        {
            if (opening.Merged != 0)
            {
                this.visitedParts.End(opening.Merged);
            }

            if (opening.Query != 0)
            {
                this.rewrittenParts.End(opening.Query);
            }
        }

        _ = this.CheckTypeUse(type, result, value, OriginVariance.Covariant, out _);
        return result;
    }

    // SPEC 15.4.2, 6.1.3 (O-560 (a); design-b23-stop7 §1): `current` rebuilt over every part, its held row's included (PartsOf), each at
    // its variance (OriginArgumentVariance, PartVariance) composed with `variance`, through `rewrite` and RebuildParts: the one walk of a
    // Type opened into regions (LocalBorrowType's LocalOpening, PlaceWaited's PartForm, FormBindingTypes' HeldOpening), whose callers decide
    // which parts it enters.
    private BoundType RebuildEachPart<T>(BoundType current, OriginVariance variance, ref T rewrite)
        where T : struct, IPartRewrite
    {
        var parts = this.PartsOf(current);
        var components = this.RentTypes(parts.Types.Count);
        var arguments = this.originScratch.Rent(parts.Origins.Count);
        try
        {
            var origin = current.Origin is { } own ? rewrite.Origin(own, variance) : null;
            for (var i = 0; i < parts.Origins.Count; i++)
            {
                arguments[i] = rewrite.Origin(parts.Origins[i], ComposeVariance(variance, this.OriginArgumentVariance(current, i)), i);
            }

            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = rewrite.Part(parts.Types[i], ComposeVariance(variance, this.PartVariance(current, i, this, null, default)), new(current, variance, arguments, i));
            }

            return this.RebuildParts(
                current,
                this.types.Rebuild(current, components.AsSpan(0, current.Components.Count), origin, arguments.AsSpan(0, current.OriginArguments.Count)),
                components.AsSpan(0, parts.Types.Count),
                arguments.AsSpan(0, parts.Origins.Count));
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(arguments, clearArray: true);
        }
    }

    // The parts that an opening of a Type's storage slots enters (LocalOpening, PartForm), at `variance`.
    private BoundType OpenPart<T>(BoundType current, OriginVariance variance, ref T rewrite)
        where T : struct, IPartRewrite
    {
        // SPEC 15.6.5, 8.1.2 (PLAN G758): a pair layer's outer-Origin slot, the original's implicit `o` included (OuterOrigin), is a
        // slot of the opened Type as a concrete layer's Origin is; its target stays the binder's.
        if (current.Kind == BoundTypeKind.Parameter && this.OuterOrigin(current) is { } outer)
        {
            return this.types.Rebuild(current, (BoundType[])current.Components, rewrite.Origin(outer, variance), (BoundOrigin[])current.OriginArguments);
        }

        // A complete generic binding and a callable's quantified signature are contracts, not local storage slots. A projection is one
        // atom, which its Origins name (SPEC 8.2.3; PLAN G2414): the opened Type names them as the value does, as the fit, at that
        // invariant position, makes them equal (15.3.6, 15.6.5).
        return !current.RelatesOrigin || current.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem or BoundTypeKind.Parameter or BoundTypeKind.AssociatedProjection
            ? current : this.RebuildEachPart(current, variance, ref rewrite);
    }

    // OpenPart, a part holding parts with Origins once for each variance (`query`, a partForms query), so the work, and the regions of a form, are
    // linear in the Type's distinct parts.
    private BoundType OpenPartOnce<T>(BoundType current, OriginVariance variance, uint query, ref T rewrite)
        where T : struct, IPartRewrite
    {
        if (!this.HoldsOriginPart(current))
        {
            return this.OpenPart(current, variance, ref rewrite);
        }

        if (!this.partForms.TryGet((current, variance), query, out var opened))
        {
            opened = this.OpenPart(current, variance, ref rewrite);
            this.partForms.Set((current, variance), query, opened);
        }

        return opened;
    }

    // SPEC 14.9.2 steps 2-3, 15.3.6 (PLAN G2947): a place's Type as the form a waited part of `core` is checked against (PlaceWaited): its
    // structure, with regions of the part's own in place of its Origins (PartForm). `whole`: the place's site.
    private BoundType FormOfPlace(BoundType place, Koto core, PlaceSite whole)
    {
        var query = this.partForms.Begin(this.storageVersion);
        try
        {
            return new PartForm(this, core, whole.Root, query).Part(place, OriginVariance.Covariant);
        }
        finally
        {
            this.partForms.End(query);
        }
    }

    // SPEC 15.3.6, 14.9.2 step 2 (PLAN G2947): the Type `own` with which the bound part `core` takes part in its place's Type
    // (PlaceWaited): each region of the part's own read as its candidate (PartCandidate). Every bound of the region is recorded, as the part is bound.
    private BoundType CandidateOfPart(BoundType own, Koto core)
    {
        var query = this.partForms.Begin(this.storageVersion);
        try
        {
            return new PartCandidate(this, core, query).Part(own, OriginVariance.Covariant);
        }
        finally
        {
            this.partForms.End(query);
        }
    }

    // Whether a part of the Type, not its own Origin positions, relates Origins (PartsOf, a held row's too).
    private bool HoldsOriginPart(BoundType type)
    {
        var parts = this.PartsOf(type).Types;
        for (var i = 0; i < parts.Count; i++)
        {
            if (parts[i].RelatesOrigin)
            {
                return true;
            }
        }

        return false;
    }

    // DECISIONS R8-M56 (PLAN G922 U1, the owner's O-534 (a) interim): the regions of `owner`'s opened part that its opening met again on
    // another path merge those paths, each marked Merged for the name limit (UnmergedSelection); each distinct part is walked once per
    // opening (visitedParts). A contract part keeps its own Origins, which are no regions of `owner`. A region that a binding set of the
    // declaration names (LocalRegion.Named) is one variable at each place of the Type, in the annotated spelling too, so it merges no paths.
    private void MarkMerged(BoundType part, Koto owner, uint query)
    {
        if (!part.RelatesOrigin || part.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem)
        {
            return;
        }

        Mark(part.Origin);
        var parts = this.PartsOf(part);
        for (var i = 0; i < parts.Origins.Count; i++)
        {
            Mark(parts.Origins[i]);
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (this.FirstVisit(parts.Types[i], query))
            {
                this.MarkMerged(parts.Types[i], owner, query);
            }
        }

        void Mark(BoundOrigin? origin)
        {
            if (origin is not null && SlotRegion(origin) && ReferenceEquals(origin.Binder, owner) && this.Region(origin) is { Named: false } row)
            {
                row.Merged = true;
            }
        }
    }

    private BoundType RegionValuesPart(BoundType type, Koto use, uint query)
    {
        if (this.rewrittenParts.TryGet(type, query, out var read))
        {
            return read!;
        }

        read = type;
        if (type.CarriesAnyOrigin && type.Kind is not (BoundTypeKind.Function or BoundTypeKind.FunctionItem))
        {
            var parts = this.PartsOf(type);
            var components = this.RentTypes(parts.Types.Count);
            var arguments = this.originScratch.Rent(parts.Origins.Count);
            try
            {
                for (var i = 0; i < parts.Types.Count; i++)
                {
                    components[i] = this.RegionValuesPart(parts.Types[i], use, query);
                }

                for (var i = 0; i < parts.Origins.Count; i++)
                {
                    arguments[i] = IsPlaceRegion(parts.Origins[i]) ? parts.Origins[i] : this.RegionValueAtUse(parts.Origins[i], use, RegionCases.Every);
                }

                var origin = type.Origin is { } own ? this.RegionValueAtUse(own, use, RegionCases.Every) : null;
                read = this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, arguments.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), arguments.AsSpan(0, parts.Origins.Count));
            }
            finally
            {
                this.typeScratch.Return(components, clearArray: true);
                this.originScratch.Return(arguments, clearArray: true);
            }
        }

        this.rewrittenParts.Set(type, query, read);
        return read;
    }

    // SPEC 15.3.6, 15.8.2, 8.15.2 (DECISIONS: G570, R7-M249, R7-M251): a Closure's result with the regions of its own body resolved: each
    // as its value at its position in the result (PositionValue at PositionOf: a local region's value, a call's open region's sources'
    // meet, the value at its occurrences' weakest cases where it is one in every case containing them, or the located limit), each in
    // turn at that position until no region of the body is left. An enclosing region is fixed in `body` (BU-28), so it stays: the result
    // and the environment name one Origin, solved over all its bounds. One call is one query of rewrittenParts (DECISIONS BU-19), as
    // PublishedResult is: a part's resolution is a function of the part and `body`, so each distinct part is resolved once (PLAN G492-a
    // (ii)). `result` is the body's published inferred result, whose inputs bring the arguments that ArgumentOrigin reads, whichever root is
    // resolved; null where the body publishes none yet.
    private BoundType ResolveLocalResultOrigins(BoundType type, ExecutableBody body, BoundType? result)
    {
        var query = this.rewrittenParts.Begin(this.storageVersion);
        this.regionPositions.Clear(); // positions are the root's (PositionOf)
        this.argumentOrigins.Clear(); // ArgumentOrigin's collection's scratch, with SourcesAbove's readings
        this.sourcesAbove.Clear();
        this.sourceReadings.Clear();
        this.unnamedSupplies.Clear();
        Debug.Assert(this.operandPath.Count == 0, "OperandAt's path is empty between reads (InTurn pops what it pushed; rs-reader re-read N4).");
        this.publishedType = result;
        try
        {
            return this.ResolveLocalResultOrigins(type, type, body, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
        }
    }

    // A part of `root`, whose positions give each region's (PositionOf): one position per region per root, so a part's resolution is still a
    // function of the part within the query.
    private BoundType ResolveLocalResultOrigins(BoundType root, BoundType type, ExecutableBody body, uint query)
    {
        if (!this.rewrittenParts.TryGet(type, query, out var resolved))
        {
            resolved = this.ResolveLocalResultPart(root, type, body, query);
            this.rewrittenParts.Set(type, query, resolved);
        }

        return resolved!;
    }

    private BoundType ResolveLocalResultPart(BoundType root, BoundType type, ExecutableBody body, uint query)
    {
        if (!type.CarriesAnyOrigin)
        {
            return type;
        }

        var reading = new LocalResultReading(this, root, body);
        var parts = this.PartsOf(type);
        var components = this.RentTypes(parts.Types.Count);
        var arguments = this.originScratch.Rent(parts.Origins.Count);
        try
        {
            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = this.ResolveLocalResultOrigins(root, parts.Types[i], body, query);
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                arguments[i] = At(type, i, parts.Origins[i]);
            }

            var origin = type.Origin is { } outer ? At(type, null, outer) : null;
            if (type.RawOrigin is { } raw)
            {
                origin = Noted(raw, reading.Resolve(raw));
            }

            return this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, arguments.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), arguments.AsSpan(0, parts.Origins.Count));
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(arguments, clearArray: true);
        }

        // `named`, the Origin at `part`'s place `argument` (an Origin argument in PartsOf's numbering, null for its own Origin), read at that place
        // in `root` (SPEC 15.8.2: each Origin of the result is published per position; DECISIONS R7-M259): a region that no meet names at this place
        // at its whole occurrences in `root` (OperandAt); else Resolve's fold, each region at its groups in `root`, so every limit is R7-M254's and a
        // fold resting on a failure stays (Q13 rule W). Where a meet names a region at this place (OriginPosition, keyed by the place, never by
        // `named`: another place of the part holding the same Origin is its own position), and the place's keys all hold one meet (CommonMeet:
        // `named` itself where it is a meet, else the meet naming the region that every key holds; a meet in a returned literal's signature is such a
        // key of the literal's argument), that meet's value where it is one Origin at the place's every occurrence (PositionValue's Exact, the proof
        // OperandAt publishes, read in turn there to the body's fixed Origins: a meet the part's Type images through a `let` region holds that
        // region, whose value names the body's, tw-meet-arg; a per-call input of the literal the meet names reads as no bound, since each slot meets
        // it again per call, tw-c3-leak; DECISIONS R7-M265): each key holds `named` and the meet, so each slot reads that value in every case that
        // has it, whatever `named`'s values at other places of `root`. Elsewhere at such a place the region is read at its place (OneOrigin): `named`
        // with the region at the place's one Origin, or the located limit where it has none (RegionLimit; DECISIONS R7-M251, R7-M276).
        BoundOrigin At(BoundType part, int? argument, BoundOrigin named) => Noted(named, Read(part, argument, named));

        BoundOrigin Noted(BoundOrigin named, BoundOrigin value)
        {
            this.NoteSupplies(named, value, body);
            return value;
        }

        BoundOrigin Read(BoundType part, int? argument, BoundOrigin named)
        {
            if (FirstRegion(named) is not { } region)
            {
                return named;
            }

            var position = this.PositionOf(root, region);
            if (OriginPosition.Find(position.Positions, part, argument) is not { } place)
            {
                return ReferenceEquals(named, region) ? reading.OperandAt(region, position) : reading.Resolve(named);
            }

            if (reading.Resolve(named) is var resolved && this.Rests(resolved))
            {
                return resolved;
            }

            if (place.CommonMeet is { } common && this.PositionValue(common, place.Position.Every, body) is ({ } exact, true, _))
            {
                return reading.OperandAt(exact, place.Position.Every);
            }

            return OneOrigin(region, place.Position) is { } one ? reading.With(named, region, one) : this.RegionLimit(region);
        }

        // SPEC 15.8.2, 8.15.2 (DECISIONS R7-M251, R7-M276; K's (L) within the owner's O-656 (A) and O-669 (a), and the owner's O-676 (b);
        // PLAN G1819): `region`'s one Origin at a place (`place`: its whole group and each meet's, OriginPosition), PositionValue's reading
        // of one group lifted to the place's groups. A group Exact there (PositionValue) is served by an Origin X where its key with X for
        // the region, its other operands read in turn at each of its weakest cases as ValueAt reads them, is its exact value there (Same,
        // SameAt); a whole group that Differs is served by none (R7-M251's Differs fact at the place, tw-cm). The candidates are Resolve's
        // fold, then each Exact group's value (no third Origin is searched for, as in PositionValue). The fold stays where it serves. Else,
        // where every group at the place is Exact, the first candidate that serves decides, so each slot there reads its group's value in every
        // case that has it (tw-p-n1). A comparison over an unresolved value proves none. Null, the located limit (At), where every candidate fails, or
        // where a group there is not Exact (a covariant one, no answer, or one that Differs; O-676 (b), tw-pk-covwhole): the place has no
        // single Origin across the cases. Proof premise: a slot's published key is KeyAt's image where each other operand is published no
        // longer than its ValueAt at the case: a fixed atom, a literal's per-call input (met again per call), and a second region of the
        // body (`(r and r2)`), which At publishes at its own place as its fold (below every case's value), its own X or the common meet's
        // value (tw-p-r2key); two whole groups at incomparable cases (two binders) are not covered by this, and no program has them.
        BoundOrigin? OneOrigin(BoundOrigin region, RegionPosition place)
        {
            var fold = reading.Resolve(region);
            if (this.Rests(fold) || Serves(fold))
            {
                return fold;
            }

            var everyExact = (place.At == OriginVariance.Unused && place.Pairs == default) || Exact(region, place) is not null;
            for (var meet = place.Meets; everyExact && meet is not null; meet = meet.Next)
            {
                everyExact = Exact(meet.Meet, meet.Position) is not null;
            }

            if (!everyExact)
            {
                return null;
            }

            if (Decides(Exact(region, place)) is { } whole)
            {
                return whole;
            }

            for (var meet = place.Meets; meet is not null; meet = meet.Next)
            {
                if (Decides(Exact(meet.Meet, meet.Position)) is { } value)
                {
                    return value;
                }
            }

            return null;

            BoundOrigin? Decides(BoundOrigin? x) => x is not null && Serves(x) ? x : null;

            bool Serves(BoundOrigin x)
            {
                var serves = Exact(region, place) is { } own ? Same(x, region, own, place) : !this.PositionValue(region, place, body).Differs;
                for (var meet = place.Meets; serves && meet is not null; meet = meet.Next)
                {
                    if (Exact(meet.Meet, meet.Position) is { } value)
                    {
                        serves &= Same(x, meet.Meet, value, meet.Position);
                    }
                }

                return serves;
            }

            BoundOrigin? Exact(BoundOrigin key, RegionPosition group) => this.PositionValue(key, group, body) is ({ } value, true, _) ? value : null;

            // Whether `key` with `x` for the region is `value` at each weakest case of its group.
            bool Same(BoundOrigin x, BoundOrigin key, BoundOrigin value, RegionPosition group)
            {
                var (binders, zero) = this.WeakestCases(group.Pairs, SlotScope.In(body));
                var same = zero ? In(BorrowPattern.None) : true;
                for (var rest = binders; same && !rest.IsNone; rest = rest.Less(rest.Lowest))
                {
                    same &= In(rest.Lowest);
                }

                return same;

                bool In(BorrowPattern borrows) => KeyAt(key, x, borrows, group.At) is { } image && this.SameAt(image, value, region, borrows) is true;
            }

            // `key` with `x` for the region in the case whose borrows are `borrows`, each other operand read in turn there (ValueAt, as an
            // Exact value reads it: a per-call input of a returned literal as `static`, tw-l-ownw-v); null where one has no value there.
            BoundOrigin? KeyAt(BoundOrigin key, BoundOrigin x, BorrowPattern borrows, OriginVariance at)
            {
                if (ReferenceEquals(key, region))
                {
                    return x;
                }

                var image = new KeyImage(this, region, x, borrows, at, body);
                var read = this.MeetImage(key, ref image, out var none);
                return none ? null : read;
            }
        }

        // The first region of the body `origin` names, itself or a meet's first such operand (whose walk holds the meet's positions,
        // PositionOf); null with none.
        BoundOrigin? FirstRegion(BoundOrigin origin)
        {
            if (origin.Kind != OriginKind.Intersection)
            {
                return RegionIn(origin, body) ? origin : null;
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (RegionIn(origin.Operands[i], body))
                {
                    return origin.Operands[i];
                }
            }

            return null;
        }
    }

    // ResolveLocalResultPart's reading of a part's Origins over `body`'s regions, each at its position in `root` (PositionOf): Resolve
    // and With, which At and OneOrigin read, and the reads at an occurrence they make.
    private readonly struct LocalResultReading(Binding binding, BoundType root, ExecutableBody body)
    {
        // `named` with `region` read as `one` (OneOrigin's), each other operand as Resolve reads it: Resolve(named) where `one` is the fold.
        // An atom `named` is `one`: At's `region` is FirstRegion(named), which for an atom is `named` itself.
        internal BoundOrigin With(BoundOrigin named, BoundOrigin region, BoundOrigin one)
        {
            var image = new WithOneImage(this, region, one);
            return binding.MeetImage(named, ref image, out _);
        }

        // A part's Origin at a place where a meet names a region: each region of the body read at its own position in `root`, each group of its
        // occurrences judged at its own weakest cases (PLAN G1801 (14); DECISIONS R7-M254). Where a meet that names it differs by case and the
        // region's own values differ there, the region is the located limit (RegionLimit, once per binder), as where no Origin ends it at a
        // covariant one; another region of that meet, whose values agree, is read by itself. A region that a contravariant or an invariant meet with
        // no one Origin names is read at every occurrence at once; one that a covariant meet names so where that is one Origin, else as the
        // sources of every case, which that meet may hold (15.8.2). Where each meet has one Origin the region is read at its whole occurrences,
        // case-free with none: the reader (At) reads such a meet by itself or proves what this gives against it (OneOrigin).
        internal BoundOrigin Resolve(BoundOrigin origin)
        {
            if (origin.Kind == OriginKind.Intersection)
            {
                var image = new ResolvedPartImage(this);
                return binding.MeetImage(origin, ref image, out _);
            }

            if (!RegionIn(origin, body))
            {
                return origin;
            }

            var position = binding.PositionOf(root, origin);
            var (operand, covariant) = (false, false);
            for (var meet = position.Meets; meet is not null; meet = meet.Next)
            {
                var (_, exact, differs) = binding.PositionValue(meet.Meet, meet.Position, body);
                var ends = meet.Position.At == OriginVariance.Covariant;
                if ((differs || ends) && binding.PositionValue(origin, meet.Position, body).Differs)
                {
                    return binding.RegionLimit(origin);
                }

                operand |= !exact && !ends;
                covariant |= ends;
            }

            position = operand || (covariant && binding.PositionValue(origin, position.Every, body) is var every &&
                (every.Exact || (every is { Value: null, Differs: false } && position.Types.Has(OriginVariance.Contravariant)))) ? position.Every
                : covariant ? position.Every with { At = OriginVariance.Covariant } : position;
            return this.OperandAt(origin, position);
        }

        // `origin` read at `position` (PositionValue): a region of the body as its value there, each region that value names read at the same
        // position in turn (InTurn), itself where no case gives it one, or the located limit at the region whose own read Differs (RegionLimit;
        // DECISIONS R7-M251); a meet as its operands'. A region met again on its own path stays itself (InTurn), so one that stands, whose value
        // names it (PositionValue's WithStanding), is itself there, and the reads end.
        internal BoundOrigin OperandAt(BoundOrigin origin, RegionPosition position)
        {
            if (origin.Kind == OriginKind.Intersection)
            {
                var image = new OperandAtImage(this, position);
                return binding.MeetImage(origin, ref image, out _);
            }

            if (!RegionIn(origin, body) || OnPath(binding.operandPath, origin))
            {
                return origin;
            }

            var (value, _, differs) = binding.PositionValue(origin, position, body);
            return differs ? binding.RegionLimit(origin) : value is null ? origin : this.InTurn(origin, value, position);

            static bool OnPath(List<BoundOrigin> path, BoundOrigin region)
            {
                for (var i = 0; i < path.Count; i++)
                {
                    if (ReferenceEquals(path[i], region))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        // SPEC 15.3.6 ("whose own candidate is read in turn"; on a reading cycle "a bound that is another of them stays that variable"), 15.8.2
        // (PLAN G2722; rs-reader's ending rule): `value`, the value published for `origin` at `position`, read in turn, each region at most once on a
        // path: `origin` is on the path while its value is read, so a region met again on its own path stays itself, the per-call Origin that
        // AdmissibleSources gives a region of the body still named. The one ending rule of a published value read in turn; the walks over bounds keep
        // their visited sets (SourcesAbove's open mark), and the table's chains never meet their path (R7-M510's InternalInvariant in LastInTurn).
        // The path is one list on Binding, empty between reads, as each read pops what it pushed.
        private BoundOrigin InTurn(BoundOrigin origin, BoundOrigin value, RegionPosition position)
        {
            var path = binding.operandPath;
            path.Add(origin);
            try
            {
                return this.OperandAt(value, position);
            }
            finally
            {
                path.RemoveAt(path.Count - 1);
            }
        }
    }

    private readonly struct WithOneImage(LocalResultReading reading, BoundOrigin region, BoundOrigin one) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => ReferenceEquals(atom, region) ? one : reading.Resolve(atom);
    }

    private readonly struct ResolvedPartImage(LocalResultReading reading) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => reading.Resolve(atom);
    }

    private readonly struct OperandAtImage(LocalResultReading reading, RegionPosition position) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => reading.OperandAt(atom, position);
    }

    // ResolveLocalResultPart's KeyAt: the region read as `x`, each other atom as ValueAt reads it in the case whose borrows are `borrows`;
    // none where one has no value there.
    private readonly struct KeyImage(Binding binding, BoundOrigin region, BoundOrigin x, BorrowPattern borrows, OriginVariance at, ExecutableBody body) : IOriginImage
    {
        public BoundOrigin? Of(BoundOrigin atom) => ReferenceEquals(atom, region) ? x : binding.ValueAt(atom, new(borrows), at, body);
    }

    // LocalBorrowType's opening of `owner`'s Type: a `let` local opens each distinct part once (Query, its rewrittenParts query; 0 for a
    // reassignable one, whose paths are opened apart) and marks a part met again Merged; each Origin position takes the next slot, but a
    // reassignable local's in a Closure's environment that the Closure's signature names is what the signature names there (Stated). A `let` local's two slots
    // there have one value but where a nested body supplies one of them (RecordSupply): one Origin has two names then, which a reader of a call asks by the
    // signature's (TyCtxt.SignatureOrigin). They are not made one here, since `stated` opens a part once for each path to it: a `let` local that shares its
    // parts along n levels took 6,291,738 steps in place of 1,608.
    private struct LocalOpening(Binding binding, Koto owner, Koto value, int slot, uint query) : IPartRewrite
    {
        internal readonly uint Query = query;
        internal uint Merged; // MarkMerged's visitedParts query, begun at the first part met again.
        private int slot = slot;
        private PartSite closure; // The innermost Closure whose environment is being opened, and what its definition has at the part being opened;
        private BoundType? stated; // none outside an environment, and in a part that an instance or a premise made of a Type parameter or a projection.

        // A `let` region's value is the initializer's Origin at its slot (SPEC 15.3.6, 15.4.4: its one bound, fixed at the declaration); an Origin
        // the initializer omits that is a region of the local already (ResolveInitializerOrigins) stays that region.
        public BoundOrigin Origin(BoundOrigin initial, OriginVariance row, int place = -1)
            => this.Stated(row, place) is { } stated ? stated : SlotRegion(initial) && ReferenceEquals(initial.Binder, owner) ? initial : this.Query != 0 ? binding.ValuedRegion(owner, this.slot--, RegionRow.Of(row), initial, value) : binding.LocalRegionSlot(owner, this.slot--, RegionRow.Of(row));

        public BoundType Part(BoundType current, OriginVariance variance, in PartSite at = default)
        {
            if (this.Query == 0)
            {
                var outer = (this.closure, this.stated);
                if (BoundClosure.Of(at.Whole) is { Signature: not null, EnvironmentType: { } definition })
                {
                    (this.closure, this.stated) = (at, definition);
                }

                this.stated = this.stated is { } whole && binding.PartsOf(whole).Types[at.Place] is var part && part.Kind == current.Kind ? part : null;
                var path = binding.OpenPart(current, variance, ref this);
                (this.closure, this.stated) = outer;
                return path;
            }

            if (current.Kind == BoundTypeKind.Closure)
            {
                return current; // SPEC 15.4.2, 15.6.5: a captured binding has the Origins of its own Type, which no inference fills
            }

            if (!binding.rewrittenParts.TryGet(current, this.Query, out var opened))
            {
                opened = binding.OpenPart(current, variance, ref this);
                binding.rewrittenParts.Set(current, this.Query, opened);
            }
            else
            {
                this.Merged = this.Merged == 0 ? binding.visitedParts.Begin(binding.storageVersion) : this.Merged;
                if (binding.FirstVisit(opened!, this.Merged))
                {
                    binding.MarkMerged(opened!, owner, this.Merged);
                }
            }

            return opened!;
        }

        // SPEC 15.8.2, 15.3.6 (PLAN G2664): a Closure's captured binding has, at the use, the Type its definition states under the Closure's
        // Origin arguments, and the signature is read under the same ones (ClosureSignature): an Origin that both name is one fact, not two regions.
        private readonly BoundOrigin? Stated(OriginVariance row, int place)
        {
            if (this.stated is not { } part || (place < 0 ? binding.OuterOrigin(part) : binding.PartsOf(part).Origins[place]) is not { } origin)
            {
                return null;
            }

            var image = new StatedImage(binding, this.closure, row);
            return binding.MeetImage(origin, ref image, out var none) is var read && none ? null : read;
        }
    }

    // FormOfPlace's opening for the waited part `core`: each Origin position takes the part's next region (PartRegion), but a contravariant one of
    // nobody's place (`root` null), which keeps the place's Origin: no candidate is formed there (PlaceCandidate's Limit), so a region would turn a
    // fit judged today into that limit.
    private struct PartForm(Binding binding, Koto core, Koto? root, uint query) : IPartRewrite
    {
        private int next;

        public BoundOrigin Origin(BoundOrigin origin, OriginVariance row, int place = -1)
            => row == OriginVariance.Contravariant && root is null ? origin : binding.PartRegion(core, this.next++, row, origin);

        // The regions of a part met again merge its paths, as a `let` local's do (LocalOpening; PLAN G2951).
        public BoundType Part(BoundType current, OriginVariance variance, in PartSite at = default) => binding.OpenPartOnce(current, variance, query, ref this);
    }

    // CandidateOfPart's reading of the bound part `core`: each region of the part's own at a covariant position (PartRegion) as its
    // candidate, the meet of the bounds recorded on it (CandidateMeet), as the common Type of a join of typed sources names their Origins; one
    // without a bound, or with a bound of some Semantics cases alone, stays the region, as one at a contravariant position does, which its solve valued.
    private readonly struct PartCandidate(Binding binding, Koto core, uint query) : IPartRewrite, IOriginImage
    {
        public BoundOrigin Origin(BoundOrigin origin, OriginVariance row, int place = -1)
        {
            var image = this;
            return row == OriginVariance.Contravariant ? origin : binding.MeetImage(origin, ref image, out _);
        }

        public BoundOrigin Of(BoundOrigin atom)
        {
            BoundOrigin? candidate = null;
            foreach (var bound in IsPartRegion(atom) && ReferenceEquals(atom.Binder, core) ? binding.Region(atom)?.Parents ?? [] : [])
            {
                if (!bound.Cases.IsEvery)
                {
                    return atom;
                }

                candidate = candidate is null ? bound.Origin : binding.CandidateMeet(candidate, bound.Origin);
            }

            return candidate ?? atom;
        }

        public BoundType Part(BoundType current, OriginVariance variance, in PartSite at = default)
        {
            var image = this;
            return binding.OpenPartOnce(current, variance, query, ref image);
        }
    }
}

/// <summary>The state of the local regions a read Type still names (Binding.ReadRegionState), in the order a combination keeps the
/// greatest: none, a pending value (not answered yet), a region with no value one Origin can name.</summary>
internal enum RegionValueState : byte
{
    None,
    Undecided,
    Absent,
}
