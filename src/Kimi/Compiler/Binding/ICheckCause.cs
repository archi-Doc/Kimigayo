// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Owns what a failing check rests on (SPEC 23.1.1, 23.1.2): a cause a proof met, whose Use the check's record is derived from, and,
// when the cause is a location-only limit, the mark by which Binding.Check publishes that limit's one Unsupported_Kd.
// Input: a producer met while a check proved its requirement: a conformance path resting on its specification or limited by OCC-X; a
// component summary's site (a limit, L, which a proof carries until its answer is no longer combined, DECISIONS BU-22); an analysis a
// reached implementation limit refused (Binding.RefuseProof: an L whose Use takes the limit's Resource record); the node a
// component summary's Error rests on (a stored Type that failed, its failed operand context, or the rejected binding or failed
// conformance path a component summary's node read; DECISIONS R7-M233); an Invalid Constraint environment, whose Use is the node whose
// failure made it Invalid (ConstraintEnvironment, read by Binding.InvalidEnvironment; PLAN G651 U1).
// Output: the Use a failing check's record rests on; Rest, which records that a failing check needed it.
// Invariants: a check clears Binding's one channel before its proof and takes the cause after it (Binding.TakeFailedCause); only that
// keeps a cause a reader did not fail on from being taken by a later check; each pass starts with the channel clear; a limit is
// published once per pass, only when a failing check rested on it; a Use is failed by its owner by the end of Binding.Check's Final
// prologue, where the derived uses resting on it are settled (DECISIONS BU-76): a Type node by the Definition deadline, a limit when the
// prologue fails it (OCC-X limits, then the summaries' sites; the loop publishes each once), after the erasure that holds a cause ran
// in body binding (FailOwnedConversion's only caller is RecordMismatch); a refused analysis's node where an answer resting on it is
// no longer combined (EndProof) or where an ancestor conformance's own judgment fails on it in its refinement's verdict scope
// (Binding.FailOnLimit).
// Must not publish a record itself or decide a proof.
internal interface ICheckCause
{
    /// <summary>Gets the syntax the failing check's record rests on: the cause's one node.</summary>
    Koto Use { get; }

    /// <summary>Records that a failing check rested on this cause.</summary>
    void Rest();
}
