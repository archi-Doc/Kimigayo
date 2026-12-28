// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The limit of a written Origin name (SPEC 14.8.3, 15.4.4; DECISIONS BU-273, the owner's O-534 (a) interim): one that selects a region which a `let`
// local's opening merged, outside that local's body and through a binding that the name's Closure does not carry, is the located Unsupported_Kd at
// the name. A named nested function names no local around it and nothing of a Closure around it (SPEC 15.3.4, OriginTargetOf), so the name's body is a
// Closure's.
public sealed partial class Binding
{
    // The selection `origin` (SelectedOrigin's result, a plain name's and a projection's alike), or null with the limit recorded where it is or meets
    // such a region (LocalRegion.Merged, CarriesBinding). The name's body (ReadingBody) is found only at a merged region.
    private BoundOrigin? UnmergedSelection(BoundOrigin origin, Koto use, BindingSymbol? symbol)
    {
        Koto? body = null;
        var merged = MergedElsewhere(origin);
        for (var i = 0; !merged && i < origin.Operands.Count; i++)
        {
            merged = MergedElsewhere(origin.Operands[i]);
        }

        if (!merged || CarriesBinding(body, symbol))
        {
            return origin;
        }

        this.RecordLocated(use, use.Span);
        return null;

        bool MergedElsewhere(BoundOrigin region)
            => SlotRegion(region) && this.Region(region) is { Merged: true } row && !ReferenceEquals(row.Body, body ??= ReadingBody(use));
    }
}
