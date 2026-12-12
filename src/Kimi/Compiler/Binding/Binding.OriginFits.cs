// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Origin fits (SPEC 15.3.5, 15.6.1, 15.6.5): the pass state of a fit's Origin part.
// - Responsibility: whether a recording fit that held leaves its positions as rows (fitLeavesRows): one held by a resting position, or one
//   with an end that is an inner node of the body's chains. A body's relations are rows A5 judges (FormBodyRelation; R7-O1), so no
//   position search or relation record of a fit lives here.
// - Inputs: the fit's walk (FitOrigin) and the obligations.
// - Outputs: the flag the fit's entries read.
// - Invariants: nothing here judges a relation or changes inference, obligation or declaration state.
// - Prohibitions: no message text (the diagnostics adapter writes it from the facts).
public sealed partial class Binding
{
    // SPEC 23.1.2 (PLAN G739), 15.6.5 (PLAN G1997): whether an Origin position of the recording fit being walked held by resting, or has an
    // end that is an inner node of the body's chains (FitOrigin), cleared at the fit's entry (FitsTypeAt, CheckTypeUseWalk); a recording fit
    // that held so forms its rows (FitsValueAt and FitsJoin: CheckTypeUse).
    private bool fitLeavesRows;
}
