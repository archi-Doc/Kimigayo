// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A written Origin name's selection of a region that a `let` local's opening merged (SPEC 14.8.3, 15.4.4, 15.6.5; DECISIONS R8-M56,
// BU-273; PLAN G922).
// Responsibility: the selection a written name outside the merged region's body reads (UnmergedSelection).
// Inputs: the selected Origin (SelectedOrigin's result), the use and the selecting symbol; the region's row (LocalRegion.Merged, Body).
// Outputs: the selected Origin, or null with the located Unsupported_Kd at the name.
// Invariants: a selection that meets no merged region, or one the name's own body or Closure reads (Body, CarriesBinding), is unchanged.
// Must not: change a local's opening or a region's row.
public sealed partial class Binding
{
    // Interim, the owner's O-534 (a) (PLAN G922 U1; DECISIONS R8-M56 as amended): a written name whose selection (SelectedOrigin's
    // result, a plain name's and a projection's alike) is or meets a region that a `let` local's opening merged (LocalRegion.Merged),
    // outside that local's body, through a binding the name's Closure does not carry (CarriesBinding), is the located Unsupported_Kd at
    // the name, with no Origin; any other selection is `origin`. Removed once PLAN G922 U2/U3 give each merged part its own regions. The
    // name's body (BodyOwner) is found only at a merged region.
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
            => SlotRegion(region) && this.Region(region) is { Merged: true } row && !ReferenceEquals(row.Body, body ??= BodyOwner(use));
    }
}
