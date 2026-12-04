// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

/// <summary>A borrow a raw Origin belonged to (SPEC 5.7; DECISIONS BU-24), which nothing produces since raw-c C1c P2b removed the member
/// walk: a temporary structure that HoldsLoans' unread `members` argument keeps until C1c P3 removes both (raw C A3b; DECISIONS
/// R7-M223).</summary>
internal readonly record struct RawMember(int Input, BoundType Referent, bool Exclusive);
