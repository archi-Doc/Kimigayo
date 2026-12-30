// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly Dictionary<(BoundType Left, BoundType Right), bool> completeTypeIdentities = new();

    // Complete Types keep exact free Origins. Function Types quantify their own input Origins, which are compared by number (Spelled): two that
    // convert into each other are not one for that, as `(Sink) -> i32` and `(Sink{static}) -> i32` over a contravariant slot do (SPEC 8.2.3).
    // Memoize pairs so nested constructions over shared graphs do not expand into trees.
    private bool SameCompleteType(BoundType left, BoundType right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        var pair = (left, right);
        if (this.completeTypeIdentities.TryGetValue(pair, out var equal))
        {
            return equal;
        }

        var (a, b) = (this.PartsOf(left), this.PartsOf(right));
        equal = this.types.SameExceptOrigins(left, right) && ReferenceEquals(left.Origin, right.Origin);
        for (var i = 0; equal && i < a.Origins.Count; i++)
        {
            equal = ReferenceEquals(a.Origins[i], b.Origins[i]);
        }

        if (equal && left.Kind == BoundTypeKind.Function)
        {
            (a, b) = (this.PartsOf(this.Spelled(left)), this.PartsOf(this.Spelled(right)));
        }

        for (var i = 0; equal && i < a.Types.Count; i++)
        {
            equal = this.SameCompleteType(a.Types[i], b.Types[i]);
        }

        this.completeTypeIdentities[pair] = equal;
        return equal;
    }
}
