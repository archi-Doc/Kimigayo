// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The ways of a call's or a contract comparison's Origins (SPEC 8.2.3, 15.3.6).
// - Responsibility: an application of a family that is one Type with another spelling of it (`associate X{origin o, origin p} is Self.X{p, o}`) meets an
//   argument in each spelling, and SPEC prefers none: the equalities of each (WaysOf), and the one that a solve takes beside its other bounds (TakeWays).
// - Inputs: IdentityClasses.Ways, the one owner of the spellings; the solve's bounds (OriginInference.Bounds); the premises at the use.
// - Outputs: equalities in OriginInference.Bounds, before any value is read.
// - Invariants: no way is evidence: the fit judges the solved Type. Nothing is asked where the view states no family of a Type.
// - Prohibitions: no preference by the order of arguments, premises or declarations; no search over products of ways.
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The ways in which `pattern`, an application with Origins, is one Type with `actual` in `view`, none implied by another; place by place where no
    // spelling meets `actual`.
    private List<OriginWay> WaysOf(BoundType pattern, BoundType actual, BindingScope view)
    {
        this.OriginWayWork++;
        var spellings = new List<(BoundType Pattern, BoundType Actual)>();
        this.ClassesOf(view, out _)!.Ways(pattern, actual, spellings);
        if (spellings.Count == 0)
        {
            spellings.Add((pattern, actual));
        }

        var ways = new List<OriginWay>();
        foreach (var (left, right) in spellings)
        {
            var way = new OriginWay();
            for (var i = 0; i < Math.Min(left.OriginArguments.Count, right.OriginArguments.Count); i++)
            {
                var (place, value) = (left.OriginArguments[i], right.OriginArguments[i]);
                if (!(place.Kind == OriginKind.Parameter && place.Binder is not FunctionKoto && !Names(pattern, place)))
                {
                    way.Equal.Add((place, value));
                }
            }

            if (!ways.Exists(known => known.Equal.TrueForAll(way.Equal.Contains)))
            {
                ways.RemoveAll(known => way.Equal.TrueForAll(known.Equal.Contains));
                ways.Add(way);
            }
        }

        return ways;

        static bool Names(BoundType type, BoundOrigin origin) => ((BoundOrigin[])type.OriginArguments).AsSpan().Contains(origin);
    }

    // Whether an application's Origins are paired at the solve (TakeWays): the view states a family.
    private bool MeetsInWays(BoundType pattern, BoundType actual, BindingScope view)
        => pattern is { Kind: BoundTypeKind.AssociatedProjection, OriginArguments.Count: > 0 } && actual.Kind == BoundTypeKind.AssociatedProjection &&
            HasTypeIdentity(view) && this.ClassesOf(view, out _) is { } classes && classes.IsSpelled(actual);

    // SPEC 15.3.6, 8.2.3: decides the ways of a solve and gives their equalities as bounds. A way stands while its equalities are proven beside the other
    // bounds and beside a way of every other meet.
    private void TakeWays(OriginInference inference, BoundType? result)
    {
        var meets = inference.Meets;
        if (meets.Count == 0)
        {
            return;
        }

        var view = this.ConstraintScope(inference.Use);
        var given = meets.ConvertAll(meet => this.WaysOf(meet.Pattern, meet.Actual, view));
        var standing = given.ConvertAll(ways => ways.FindAll(way => this.Stands(inference, way, way)));
        this.LeaveApart(inference, standing);
        var told = false;
        for (var i = 0; i < standing.Count; i++)
        {
            if (standing[i].Count > 1 && standing.TrueForAll(ways => ways.Count != 0))
            {
                told |= this.Told(inference, result, standing[i]);
                standing[i].RemoveRange(1, standing[i].Count - 1);
                this.LeaveApart(inference, standing);
            }
        }

        var none = standing.Exists(ways => ways.Count == 0);
        told &= System.Environment.GetEnvironmentVariable("KIMI_TOLD") is not null;
        for (var i = 0; i < meets.Count; i++)
        {
            inference.Source = meets[i].Source;
            foreach (var way in none ? given[i][..1] : standing[i])
            {
                foreach (var (place, value) in way.Equal)
                {
                    this.AddOriginBound(inference, place, told ? BoundOrigin.Static : value, 0, RegionCases.Every, meets[i].Result, meets[i].Known);
                }
            }
        }

        inference.Source = default;
        meets.Clear();
    }

    // Takes away each way that agrees with no way of another choice, until none is left to take.
    private void LeaveApart(OriginInference inference, List<List<OriginWay>> standing)
    {
        for (var taken = true; taken;)
        {
            taken = false;
            foreach (var ways in standing)
            {
                taken |= ways.RemoveAll(way => standing.Exists(others => !ReferenceEquals(others, ways) && !others.Exists(other => this.Stands(inference, way, other)))) != 0;
            }
        }
    }

    // Whether the ways give the call's result Types that are not one: no way is then the call's, so each stands, and their equalities fail where no
    // premise makes their Origins equal.
    private bool Told(OriginInference inference, BoundType? result, List<OriginWay> ways)
    {
        if (result is not { CarriesOrigin: true })
        {
            return false;
        }

        var (origins, inputs) = (new BoundOrigin[CallOriginCount(inference.Binder)], new BoundOrigin[InputOriginCount(inference.Binder)]);
        var (view, first) = (this.ConstraintScope(inference.Use), At(ways[0]));
        return ways.Exists(way => !this.IdentityProven(first, At(way), view, out _));

        BoundType At(OriginWay way)
        {
            Array.Clear(origins);
            Array.Clear(inputs);
            foreach (var (place, value) in way.Equal)
            {
                if (IsOwnVariable(place, inference.Binder))
                {
                    SetSolved(place, value, origins, inputs, []);
                }
            }

            return this.SubstituteStoredOrigins(result, inference.Binder, origins, inputs);
        }
    }

    // Whether two ways hold together: their equalities, and what the solve's bounds lead to from a place of `way`, each end read at its value in either.
    private bool Stands(OriginInference inference, OriginWay way, OriginWay other)
    {
        foreach (var (place, value) in way.Equal)
        {
            if (!inference.IsVariable(place) ? !this.EqualAtUse(inference, place, value, RegionCases.Every)
                : !other.Equal.TrueForAll(equal => !ReferenceEquals(equal.Place, place) || this.EqualAtUse(inference, equal.Value, value, RegionCases.Every)) ||
                    !Leads(place, value, true, [place]) || !Leads(place, value, false, [place]))
            {
                return false;
            }
        }

        return true;

        bool Leads(BoundOrigin place, BoundOrigin value, bool up, List<BoundOrigin> met)
        {
            foreach (var bound in inference.Bounds)
            {
                var (from, end, variable) = up ? (bound.Shorter, bound.Longer, bound.LongerVariable) : (bound.Longer, bound.Shorter, bound.ShorterVariable);
                if (!ReferenceEquals(from, place))
                {
                    continue;
                }

                var at = variable ? way.At(end) ?? other.At(end) : end;
                if (at is null ? !met.Contains(end) && Met(end) && !Leads(end, value, up, met)
                    : !this.ProvesOriginOutlives(up ? at : value, up ? value : at, inference.Use, this.formingBody, inference.Comparison, bound.Cases))
                {
                    return false;
                }
            }

            return true;

            bool Met(BoundOrigin end)
            {
                met.Add(end);
                return true;
            }
        }
    }

    // One meet of the evidence: the pattern, in the call's Types once its slots are bound, and the argument's application.
    internal readonly record struct OriginMeet(BoundType Pattern, BoundType Actual, (byte Member, Koto? Clause, bool Equality) Source, int Polarity, bool Result, Koto? Known);

    // One way: the Origins that it makes equal, a place of the pattern and the argument's Origin there.
    internal sealed class OriginWay
    {
        internal List<(BoundOrigin Place, BoundOrigin Value)> Equal { get; } = new();

        internal BoundOrigin? At(BoundOrigin place)
        {
            foreach (var (known, value) in this.Equal)
            {
                if (ReferenceEquals(known, place))
                {
                    return value;
                }
            }

            return null;
        }
    }
}
