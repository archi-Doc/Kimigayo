// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// SPEC 5.7 Fits and claims: the claim verdict of a pointer conversion whose target states a raw Origin, ordered by strength (a
// conversion takes its strongest case); Binding.CheckPointerClaim writes it, the unsafe lint and the Claimed mark read it. None: no
// claim is possible (outside an unsafe context the fit is CheckTypeUse's), or the target states no raw Origin.
internal enum RawClaim : byte
{
    None,
    Fit,
    Unproven,
    Claim,
}
