// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the coverage vocabulary of a match: its state and what a non-exhaustive match lacks.
// Input: the coverage written on PatternPlan.Coverage: Binding.Patterns' proof, or Exhaustive for an iteration's synthetic Some/None
// match, exhaustive by construction (Binding.Sequences). Output: the state its consumers read and, for a non-exhaustive match, the
// requirement its diagnostic reports.
// Only a non-exhaustive match carries a reason; a missing Case or whole-payload reason names the Case's declaration index. A lack at the
// payload element of a Case, not at the Subject, names that Case's Pattern (Within).
// Must not prove coverage itself: Binding.Patterns decides it.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

#pragma warning disable SA1402, CS1591 // Shared match analysis vocabulary.

public enum MatchCoverageState : byte
{
    Pending,
    Invalid,
    NonExhaustive,
    Exhaustive,
}

public enum MatchCoverageReason : byte
{
    None,
    MissingCase,
    WholePayloadRequired,
    CatchAllRequired,
    BooleanValuesRequired,
}

public readonly record struct MatchCoverage(MatchCoverageState State, MatchCoverageReason Reason = MatchCoverageReason.None, int CaseIndex = -1, Koto? Within = null)
{
    /// <summary>Gets what a non-exhaustive match lacks; an unexplained one lacks a catch-all.</summary>
    public MatchCoverageReason Requirement => this.Reason == MatchCoverageReason.None ? MatchCoverageReason.CatchAllRequired : this.Reason;
}
