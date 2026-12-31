// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Converts a failed match's coverage record to its diagnostic. Binding.Patterns alone judges coverage and records what the match lacks
// as a Reason, the Case's declaration index plus one packed above its byte (R7-E3 E3c-2), and as a Related fact the Case Pattern in whose
// payload it lacks it; this adapter reads those facts without visiting Patterns or proving coverage again. Its Notes are pinned
// (PatternBindingTest.CoverageUsesOnlyTheSpecifiedProofs' console row).

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private void ReportMatchCoverage(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem, long reason)
    {
        var requirement = (MatchCoverageReason)(byte)reason;
        var caseIndex = (int)(reason >> 8) - 1;
        var note = requirement switch
        {
            MatchCoverageReason.MissingCase => $"The Case at declaration index {caseIndex} has no arm.",
            MatchCoverageReason.WholePayloadRequired => $"The Case at declaration index {caseIndex} requires an unguarded whole-payload arm.",
            MatchCoverageReason.BooleanValuesRequired => "Unguarded true and false Patterns or a catch-all are required.",
            _ => "An unguarded whole-position catch-all is required.",
        };
        object[] evidence = requirement is MatchCoverageReason.MissingCase or MatchCoverageReason.WholePayloadRequired ? [requirement, caseIndex] : [requirement];
        (string Role, Koto At, string? Label)[]? related = this.FactOf(index, ProblemFactKind.Related) is { } within ? [("context", this.compilation.SyntaxOf(within.Site), "in the payload of this Case")] : null;
        node.ReportIn(store, problem.Requirement, problem.Code, note: note, evidence: evidence, related: related, condition: problem.Condition);
    }
}
