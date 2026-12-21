// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The Types of locals over the local-region graph (SPEC 15.4.4): a Type inferred per part opened into region slots, a local's, `let` or
// `var`, a var Pattern binding's and a var for slot's alike (LocalBorrowType), a result's own body's regions resolved to their values at
// their positions in the result (ResolveLocalResultOrigins: LocalRegions' PositionOf and PositionValue, a call's open region through
// SourcesValue), and the queries on the regions of a Type's parts (HasLocalRegion, which also counts a pending atom,
// HasRegionBounds, CarrierOf).
public sealed partial class Binding
{
    // What a part-by-part rewrite of a Type (RebuildEachPart) makes of each Origin position and each component Type, at its row.
    private interface IPartRewrite
    {
        BoundOrigin Origin(BoundOrigin origin, OriginVariance row);

        BoundType Part(BoundType part, OriginVariance row);
    }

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

    // SPEC 15.3.6, 8.15.2 (O-799 (P); O-1066 (B)): the state of the local regions a Type read at their body's published values
    // (RegionValuesAt) still names: Undecided where one's value is not one Origin yet: a `var` region's candidate, read once its body is
    // bound (VarRegion), a waiting close, a pending atom, or a value that differs by case, its values in its least case and in every case
    // (RegionValue at None and at All: a `let` region's published value, a call-fixed region's sources' meet) present, naming no local
    // region and different; else Absent: no value in some case (a value present in the least case is present in every case above it), or
    // one naming a local region, itself included, so that the stored Type would name a local region there; else None. Each distinct part
    // is visited once per query (DECISIONS BU-19).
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
    // with each `let` region of the use's own body read as its value (RegionValueAtUse); one call is one query of rewrittenParts, each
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
        => expression is not null && this.OriginAtUse(expression, use, BorrowPattern.None) is var read && this.RegionContains(read, origin) ? read : null;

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
            : this.RegionValue(origin, (BorrowPattern.None, BorrowPattern.None)).Value is { } least && !HasLocalRegion(least) &&
                this.RegionValue(origin, (BorrowPattern.All, BorrowPattern.None)).Value is { } every && !HasLocalRegion(every) &&
                !ReferenceEquals(least, every) ? RegionValueState.Undecided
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
    // Type opened into regions (LocalBorrowType's LocalOpening, FormBindingTypes' HeldOpening), whose callers decide which parts it enters.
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
                arguments[i] = rewrite.Origin(parts.Origins[i], ComposeVariance(variance, this.OriginArgumentVariance(current, i, this)));
            }

            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = rewrite.Part(parts.Types[i], ComposeVariance(variance, this.PartVariance(current, i, this, null, default)));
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

    // DECISIONS R8-M56 (PLAN G922 U1, the owner's O-534 (a) interim): the regions of `owner`'s opened part that its opening met again on
    // another path merge those paths, each marked Merged for the name limit (UnmergedSelection); each distinct part is walked once per
    // opening (visitedParts). A contract part keeps its own Origins, which are no regions of `owner`.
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
            if (origin is not null && SlotRegion(origin) && ReferenceEquals(origin.Binder, owner) && this.Region(origin) is { } row)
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
                    arguments[i] = this.RegionValueAtUse(parts.Origins[i], use, BorrowPattern.None);
                }

                var origin = type.Origin is { } own ? this.RegionValueAtUse(own, use, BorrowPattern.None) : null;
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
    // (ii)).
    private BoundType ResolveLocalResultOrigins(BoundType type, ExecutableBody body)
    {
        var query = this.rewrittenParts.Begin(this.storageVersion);
        this.regionPositions.Clear(); // positions and their reads are the root's (PositionOf, PositionValue)
        this.positionReads.Clear();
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
        if (!this.HasLocalRegion(type))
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
                origin = reading.Resolve(raw);
            }

            return this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, arguments.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), arguments.AsSpan(0, parts.Origins.Count));
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(arguments, clearArray: true);
        }

        // `named`, the Origin at `part`'s place `argument` (an Origin argument in PartsOf's numbering, null for its own Origin), read at
        // that place in `root` (SPEC 15.8.2: each Origin of the result is published per position; DECISIONS R7-M259): Resolve's fold,
        // each region at its groups in `root`, so every limit is R7-M254's and a fold resting on a failure stays (Q13 rule W). Where a
        // meet names a region at this place (OriginPosition, keyed by the place, never by `named`: another place of the part holding the
        // same Origin is its own position), and the place's keys all hold one meet (CommonMeet: `named` itself where it is a meet, else
        // the meet naming the region that every key holds; a meet in a returned literal's signature is such a key of the literal's
        // argument), that meet's value where it is one Origin at the place's every occurrence (PositionValue's Exact, the proof ResolveAt
        // publishes, read in turn there to the body's fixed Origins: a meet the part's Type images through a `let` region holds that
        // region, whose value names the body's, tw-meet-arg; a per-call input of the literal the meet names reads as no bound, since each
        // slot meets it again per call, tw-c3-leak; DECISIONS R7-M265): each key holds `named` and the meet, so each slot reads that value
        // in every case that has it, whatever `named`'s values at other places of `root`. Elsewhere at such a place the region is read at
        // its place (OneOrigin): `named` with the region at the place's one Origin, or the located limit where it has none (RegionLimit;
        // DECISIONS R7-M251, R7-M276). A region that StandingRead reads has no place.
        BoundOrigin At(BoundType part, int? argument, BoundOrigin named)
        {
            var resolved = reading.Resolve(named);
            if (this.Rests(resolved) || FirstRegion(named) is not { } region
                || OriginPosition.Find(this.PositionOf(root, region).Positions, part, argument) is not { } place)
            {
                return resolved;
            }

            if (place.CommonMeet is { } common && this.PositionValue(common, place.Position.Every, body) is ({ } exact, true, _))
            {
                return exact;
            }

            return OneOrigin(region, place.Position) is { } one ? reading.With(named, region, one) : this.RegionLimit(region);
        }

        // SPEC 15.8.2, 8.15.2 (DECISIONS R7-M251, R7-M276; K's (L) within the owner's O-656 (A) and O-669 (a), and the owner's O-676 (b);
        // PLAN G1819): `region`'s one Origin at a place (`place`: its whole group and each meet's, OriginPosition), PositionValue's reading
        // of one group lifted to the place's groups. A group Exact there (PositionValue) is served by an Origin X where its key with X for
        // the region, its other operands read in turn at each of its weakest cases as ValueAt reads them, is its exact value there (Same,
        // SameAt); a whole group that Differs is served by none (R7-M251's Differs fact at the place, tw-cm). The candidates are Resolve's
        // fold, then each Exact group's value (no third Origin is searched for, as in PositionValue). The fold stays where it serves, or
        // where a comparison is over an unresolved value (PositionValue's case-free floor). Where it is shown to fail and every group at the place is Exact,
        // the first candidate not shown to fail decides: itself where it serves, so each slot there reads its group's value in every case
        // that has it (tw-p-n1), the fold where a comparison is unresolved. Null, the located limit (At), where every candidate fails, or
        // where a group there is not Exact (a covariant one, no answer, or one that Differs; O-676 (b), tw-pk-covwhole): the place has no
        // single Origin across the cases. Proof premise: a slot's published key is KeyAt's image where each other operand is published no
        // longer than its ValueAt at the case: a fixed atom, a literal's per-call input (met again per call), and a second region of the
        // body (`(r and r2)`), which At publishes at its own place as its fold (below every case's value), its own X or the common meet's
        // value (tw-p-r2key); two whole groups at incomparable cases (two binders) are not covered by this, and no program has them.
        BoundOrigin? OneOrigin(BoundOrigin region, RegionPosition place)
        {
            var fold = reading.Resolve(region);
            if (this.Rests(fold) || Serves(fold) is not false)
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

            BoundOrigin? Decides(BoundOrigin? x) => x is null ? null : Serves(x) switch { false => null, true => x, _ => fold };

            bool? Serves(BoundOrigin x)
            {
                var serves = Exact(region, place) is { } own ? Same(x, region, own, place) : !this.PositionValue(region, place, body).Differs;
                for (var meet = place.Meets; serves is not false && meet is not null; meet = meet.Next)
                {
                    if (Exact(meet.Meet, meet.Position) is { } value)
                    {
                        serves &= Same(x, meet.Meet, value, meet.Position);
                    }
                }

                return serves;
            }

            BoundOrigin? Exact(BoundOrigin key, RegionPosition group) => this.PositionValue(key, group, body) is ({ } value, true, _) ? value : null;

            // Whether `key` with `x` for the region is `value` at each weakest case of its group (SameAt's three values joined).
            bool? Same(BoundOrigin x, BoundOrigin key, BoundOrigin value, RegionPosition group)
            {
                var (binders, zero) = this.WeakestCases(group.Pairs, body);
                var same = zero ? In(BorrowPattern.None) : true;
                for (var rest = binders; same is not false && !rest.IsNone; rest = rest.Less(rest.Lowest))
                {
                    same &= In(rest.Lowest);
                }

                return same;

                bool? In(BorrowPattern borrows) => KeyAt(key, x, borrows, group.At) is { } image ? this.SameAt(image, value, region.Binder!, borrows) : null;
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
        // PositionOf), but one that StandingRead reads; null with none.
        BoundOrigin? FirstRegion(BoundOrigin origin)
        {
            if (origin.Kind != OriginKind.Intersection)
            {
                return RegionIn(origin, body) && reading.StandingRead(origin, this.PositionOf(root, origin).Every) is null ? origin : null;
            }

            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (FirstRegion(origin.Operands[i]) is { } region)
                {
                    return region;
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

        // A part's Origin: each region of the body read at its own position in `root`, each group of its occurrences judged at its own
        // weakest cases (PLAN G1801 (14)): each meet that names it (MeetAt), then its whole occurrences, where it is the slot's whole Origin
        // (ResolveAt); a region named only inside meets, or inside a meet MeetAt does not judge, reads as an operand at every occurrence
        // (OperandAt).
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
            if (this.StandingRead(origin, position.Every) is { } standing)
            {
                return standing;
            }

            var operand = position.At == OriginVariance.Unused && position.Meets is not null;
            for (var meet = position.Meets; meet is not null; meet = meet.Next)
            {
                var (limit, judged) = this.MeetAt(origin, meet);
                if (limit is not null)
                {
                    return limit;
                }

                operand |= !judged;
            }

            return operand ? this.OperandAt(origin, position.Every) : this.ResolveAt(origin, position);
        }

        // SPEC 15.8.2, 8.15.2, 15.3.6 ("in every rule a `let` local's region"): `origin`, a region of the body at `position`, where it is a `let`
        // region without a candidate, or a covariant `var` one (PLAN G2483), or is solved from its lower bounds, itself or the region that is its whole value in turn, and its candidate
        // stands (EachStands): an Origin of the body alone that no position can name. Its sources are published in its place:
        // - at a covariant position the meet of every source ("outlived by every source", each admitted case's); what else its values may hold is
        //   judged by the fit, whose relation of the region to the published Origin leads from each of them;
        // - at a contravariant or invariant one an Origin is published only where it is right in every case that has the position, where it must outlive
        //   the region: the meet of the sources present in each (PositionCases.Common) and of the region itself, which no source's Origin replaces
        //   ("never replaced by `static`": AdmissibleSources puts the fixed Origin in its place, so Owned fails and nothing else is asked); at an
        //   invariant one, sources that give another Origin in some case alone are the located limit, as PositionValue's Differs.
        // Null for any other region, and at any other position without a source, which read the candidate.
        internal BoundOrigin? StandingRead(BoundOrigin origin, RegionPosition position)
        {
            if (!binding.Stands(origin, body) && !binding.CovariantWithNoCandidate(origin) &&
                (binding.LastInTurn(origin, BorrowPattern.All, body) is not ({ } region, { } candidate) || !binding.EachStands(candidate, body) || !binding.ReadsLowers(region, BorrowPattern.All)))
            {
                return null;
            }

            var every = this.StandingSources(origin, BorrowPattern.All);
            if (position.At is not (OriginVariance.Contravariant or OriginVariance.Invariant))
            {
                return every;
            }

            var cases = binding.WeakestCases(position.Pairs, body).Common;
            var common = this.StandingSources(origin, cases);
            return position.At == OriginVariance.Invariant && binding.SameAt(common ?? BoundOrigin.Static, every ?? BoundOrigin.Static, origin.Binder!, cases) is false
                ? binding.RegionLimit(origin) : common is null ? origin : binding.Meet(common, origin);
        }

        // `origin`, an operand of a meet (a region Resolve reads as one, MeetAt's limits aside, or a region's value), read for a region at
        // `position` as ResolveAt reads a whole Origin, but as PositionValue's Value where its values differ, never the limit at its own
        // position: an operand's variation alone is not the slot's, the meet's is (R7-M251, R7-M254; PLAN G1801).
        internal BoundOrigin OperandAt(BoundOrigin origin, RegionPosition position)
        {
            if (origin.Kind == OriginKind.Intersection)
            {
                var image = new OperandAtImage(this, position);
                return binding.MeetImage(origin, ref image, out _);
            }

            return !RegionIn(origin, body) ? origin
                : this.StandingRead(origin, position) is { } standing ? standing
                : binding.PositionValue(origin, position, body).Value is { } value ? this.OperandAt(value, position) : origin;
        }

        // StandingRead's sources present in the case whose borrows are `cases`, met; none where each stands: a shared raw Borrow "gives the published
        // Origin no bound and is not judged against it" (SPEC 15.8.2).
        private BoundOrigin? StandingSources(BoundOrigin origin, BorrowPattern cases)
            => binding.SourcesValue(origin, cases) is { } sources && !binding.EachStands(sources, body) ? sources : null;

        // `origin`, a region `meet` names as an operand: the meet is those slots' Origin, judged case by case at its own occurrences
        // (PositionValue over the meet; K's (a) within O-656 (A), PLAN G1801 (14), DECISIONS R7-M254). Where its values provably differ,
        // the region whose own values differ there is the located limit (RegionLimit: once per binder); a fixed operand, or a region whose
        // values agree there, records nothing (null). A differing meet has a differing region operand: one that passes OneValueAbove passes
        // it against the meet's smaller value too. A meet one Origin there gives that Origin through its operands' values (the case with
        // every borrow has every entry, so an operand's case-free value gives the meet's exact one), but only under that case's premises:
        // OneValueAbove proves an absent entry at its own condition, so a meet exact through one borrow case's premise publishes, through a
        // meet-only region's case-free value (OperandAt), an entry no premise proves in the other cases, where no one meet of a place of a
        // part's Origin holds all its keys (tw-meet-2case, two such meets in one signature; one meet is read at its place, At). A region's
        // one published Origin also serves its whole group and each meet group: where such a meet records nothing, ResolveAt publishes the
        // region at its whole group's exact value at another weakest case, which the meet reads in the cases where that premise does not
        // hold (tw-meet-prem-w). At's OneOrigin makes such a place the located limit where no one Origin serves its groups or a group there
        // is not Exact, and publishes a group's value where one serves and every group there is Exact (R7-M276, O-676 (b); PLAN G1819).
        // Judged is whether the meet is read case by case there (Exact or Differs); a meet left to the case-free floor (a covariant one, Many,
        // no answer) is not, and a region in one reads as an operand at every occurrence (OperandAt over Every, that floor), since its one
        // published Origin also serves that meet: its whole group's exact value would be its value there in cases its whole occurrences
        // never read (tw-m-covx).
        private (BoundOrigin? Limit, bool Judged) MeetAt(BoundOrigin origin, MeetPosition meet)
        {
            var (_, exact, differs) = binding.PositionValue(meet.Meet, meet.Position, body);
            return (differs && binding.PositionValue(origin, meet.Position, body).Differs ? binding.RegionLimit(origin) : null, exact || differs);
        }

        // `origin`, a region of the body that is a slot's whole Origin, read at `position`: its value there, or the located limit where its
        // values provably differ (PositionValue's Differs, RegionLimit; DECISIONS R7-M251), so the limit is at the region whose own read
        // differs; an Exact value as it is (read in turn already, PositionValue's ValueAt; DECISIONS R7-M265), and any other value, its
        // case-free floor or published end (FloorEnd), as operands (OperandAt: the case-free floor can name a region whose values the slot
        // never reads, recheck-r4 C1).
        private BoundOrigin ResolveAt(BoundOrigin origin, RegionPosition position)
        {
            var (value, exact, differs) = binding.PositionValue(origin, position, body);
            return differs ? binding.RegionLimit(origin) : value is null ? origin : exact ? value : this.OperandAt(value, position);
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
        public BoundOrigin? Of(BoundOrigin atom) => ReferenceEquals(atom, region) ? x : binding.ValueAt(atom, CaseSet(borrows, BorrowPattern.None), at, body);
    }

    // LocalBorrowType's opening of `owner`'s Type: a `let` local opens each distinct part once (Query, its rewrittenParts query; 0 for a
    // reassignable one, whose paths are opened apart) and marks a part met again Merged; each Origin position takes the next slot.
    private struct LocalOpening(Binding binding, Koto owner, Koto value, int slot, uint query) : IPartRewrite
    {
        internal readonly uint Query = query;
        internal uint Merged; // MarkMerged's visitedParts query, begun at the first part met again.
        private int slot = slot;

        // A `let` region's value is the initializer's Origin at its slot (SPEC 15.3.6, 15.4.4: its one bound, fixed at the declaration); an Origin
        // the initializer omits that is a region of the local already (ResolveInitializerOrigins) stays that region.
        public BoundOrigin Origin(BoundOrigin initial, OriginVariance row)
            => SlotRegion(initial) && ReferenceEquals(initial.Binder, owner) ? initial : this.Query != 0 ? binding.ValuedRegion(owner, this.slot--, RegionRow.Of(row), initial, value) : binding.LocalRegionSlot(owner, this.slot--, RegionRow.Of(row));

        public BoundType Part(BoundType current, OriginVariance variance)
        {
            if (this.Query == 0)
            {
                return this.OpenPart(current, variance);
            }

            if (!binding.rewrittenParts.TryGet(current, this.Query, out var opened))
            {
                opened = this.OpenPart(current, variance);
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

        private BoundType OpenPart(BoundType current, OriginVariance variance)
        {
            // SPEC 15.6.5, 8.1.2 (PLAN G758): a pair layer's outer-Origin slot, the original's implicit `o` included (OuterOrigin), is a
            // slot of the local's Type as a concrete layer's Origin is; its target stays the binder's.
            if (current.Kind == BoundTypeKind.Parameter && binding.OuterOrigin(current) is { } outer)
            {
                return binding.types.Rebuild(current, (BoundType[])current.Components, this.Origin(outer, variance), (BoundOrigin[])current.OriginArguments);
            }

            // A complete generic binding and a callable's quantified signature are contracts, not local storage slots. A projection is one
            // atom, which its Origins name (SPEC 8.2.3; PLAN G2414): the local's Type names them as the value does, as the fit, at that
            // invariant position, makes them equal (15.3.6, 15.6.5).
            return !current.RelatesOrigin || current.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem or BoundTypeKind.Parameter or BoundTypeKind.AssociatedProjection
                ? current : binding.RebuildEachPart(current, variance, ref this);
        }
    }
}

/// <summary>The state of the local regions a read Type still names (Binding.ReadRegionState), in the order a combination keeps the
/// greatest: none, a value not yet decided (pending, or not one Origin in every case), a region with no value.</summary>
internal enum RegionValueState : byte
{
    None,
    Undecided,
    Absent,
}
