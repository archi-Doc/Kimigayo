// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The records of a failed common Function conversion (SPEC 7.7.4, 10.7, 15.2.3), a part of the diagnostics adapter.
// - Responsibility: a failed erasure's published outcome (erasureOutcomes); an Owned failure's Constraint record
//   (ReportOwnedConversion), and a failed condition's one record from the comparison's own failure (ContractFact, RecordCondition).
// - Inputs: the comparison's ComparisonFailure, a failed erasure's outcome (ErasureOutcome, published by
//   ErasesToFunction for its two Types) and the Owned record's facts (RecordOwned); the conversion rules are judged in
//   Binding.FunctionTypes and Binding.OwnedConversions.
// - Outputs: the Owned record with its evidence alternative.
// - Invariants: a record is made only for a conversion that already failed.
// - Prohibitions: no new judgment of the conversion; a record reads the judgment's own outcome.
public sealed partial class Binding
{
    // SPEC 7.7.4: a failed erasure's own outcome (ErasesToFunction), keyed by its two Types as they are read at the use
    // (ErasureKey; a join records from Types), for its record;
    // the last erasure of a pair in the pass wins (DECISIONS R4-M161).
    private Dictionary<(BoundType Actual, BoundType Expected), ErasureOutcome>? erasureOutcomes;

    // SPEC 7.7.4: the part of a failed erasure, in the erasure's order.
    private enum ErasurePart : byte
    {
        Receiver,
        Shape,
        Owned,
        Dependence, // The result contract depends on the receiver (ReceiverIndependence).
        Condition,
    }

    // An ordinal's English text ("1st", "22nd", "13th"), for the members the adapter names.
    private static string Ordinal(int n) => n + (n % 100 is >= 11 and <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    // An instantiated end as a comparison's record names it: a meet without its Unbound operands, the implementation's own or a required
    // input's: a deferred slot's atom, which Final judges (JudgeDeferredDefault), or one that rests on a failed part (UnboundCause);
    // neither is a part of another operand's failure (SPEC 23.1.2).
    private BoundOrigin ContractEnd(BoundOrigin origin)
    {
        var image = default(ContractEndImage);
        return this.MeetImage(origin, ref image, out _) is { Kind: not OriginKind.Static } end ? end : origin;
    }

    // ContractEnd's image of an operand: `static` where it is Unbound (Meet drops it), else itself.
    private readonly struct ContractEndImage : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => atom.Kind == OriginKind.Unbound ? BoundOrigin.Static : atom;
    }

    // A failed erasure's outcome for its two Types at `use` (ErasesToFunction), if one was published in this pass.
    private ErasureOutcome? ErasureOf(BoundType actual, BoundType expected, Koto use)
        => this.erasureOutcomes is { } outcomes && outcomes.TryGetValue(this.ErasureKey(actual, expected, use), out var outcome) ? outcome : null;

    private void PublishErasure(BoundType actual, BoundType expected, Koto use, ErasureOutcome outcome) => (this.erasureOutcomes ??= new())[this.ErasureKey(actual, expected, use)] = outcome;

    // SPEC 8.2.3 Structure: one erasure's two Types, whichever spelling its publisher and its reader hold.
    private (BoundType Actual, BoundType Expected) ErasureKey(BoundType actual, BoundType expected, Koto use)
    {
        var scope = this.ConstraintScope(use);
        return (this.ReadLayers(actual, scope), this.ReadLayers(expected, scope));
    }

    // SPEC 10.7, 15.6.1, 23.1: the one record of a whole-contract comparison that failed in a condition, from the failure its walk found:
    // the member from the nearest comparison ("the 1st parameter's 1st parameter's well-formedness"), with both ends as the compared image
    // names them, for every kind without an Unbound operand (ContractEnd), which no record can show. A clause's or a result premise's meet
    // is named by its first operand that does not outlive the other end (SPEC 15.3.6), and naming it leaves the body no row; a member's and
    // a well-formedness' is named whole, as the compared Types write it.
    private OriginContractFact ContractFact(Koto at, in ComparisonFailure failure, Koto use)
    {
        var member = string.Empty;
        for (var depth = failure.Depth - 1; depth >= 0; depth--)
        {
            var step = (byte)(failure.Path >> (8 * depth));
            member += (member.Length == 0 ? "the " : "'s ") + (step == ComparisonFailure.ResultStep ? "result" : $"{Ordinal(step)} parameter");
        }

        member = failure.Kind switch
        {
            ComparisonFailureKind.Clause => $"the clause '{failure.Clause}'",
            ComparisonFailureKind.ResultPremise => "the result's well-formedness",
            ComparisonFailureKind.WhereType => "the well-formedness of a Type its where clause names",
            ComparisonFailureKind.WellFormedness => (member.Length == 0 ? "the " : member + "'s ") + (failure.Part < 0 ? "result" : $"{Ordinal(failure.Part + 1)} parameter") + "'s well-formedness",
            _ => member,
        };

        var (longer, shorter, instance) = (failure.Longer!, failure.Shorter!, failure.Instance);
        if (!failure.Equality && failure.Kind is (ComparisonFailureKind.Clause or ComparisonFailureKind.ResultPremise))
        {
            var rows = this.comparisonRows.Count;
            for (var i = 0; i < longer.Operands.Count; i++)
            {
                if (!this.ComparedFit(longer.Operands[i], shorter, use, instance, default, null))
                {
                    longer = longer.Operands[i];
                    break;
                }
            }

            this.DropComparisonRows(rows);
        }

        var (longerEnd, shorterEnd) = (this.ContractEnd(longer), this.ContractEnd(shorter));
        return new(at, member, longerEnd, shorterEnd, failure.Equality, LongerNode: this.StandInNode(longerEnd), ShorterNode: this.StandInNode(shorterEnd));
    }

    // SPEC 10.7, 15.6.1: the record of an erasure that failed only its signature's fit (ErasesToFunction's Condition part, whose
    // comparison's structure holds): a condition is the comparison's one record at its use (RecordErasure); a structural difference is
    // left to the consumer's Type mismatch (even where the walk met an Origin first), a limit is the located Unsupported_Kd (design-r2
    // A1), and no fact a broken contract (design-r2 §2).
    private void RecordCondition(Koto node, in ComparisonFailure failure)
    {
        if (failure.IsCondition)
        {
            _ = this.RecordErasure(node, BindingFailure.OriginContract, [this.OriginFact(node, new(null, this.ContractFact(node, failure, node)))]);
        }
        else if (failure.Kind == ComparisonFailureKind.Limit)
        {
            _ = this.RecordErasure(node, BindingFailure.Unsupported, []);
        }
        else if (failure.Kind != ComparisonFailureKind.Shape)
        {
            this.Fail(node, BindingFailure.Internal);
        }
    }

    // SPEC 15.2.3, 23.1: an Owned failure of a common Function conversion is a Constraint record whose Reason names the subject, the
    // member through which the Origin enters OwnedOrigins and, when one is displayable, that Origin; a capture borrow is shown by its
    // entry and related there. The record's facts (RecordOwned): the kept `S is Owned` at the converted value, the member row, the
    // judged relation's Origin (its Longer), an inherited member's Type or Origin (Actual) and a captured binding's Borrow; a capture's
    // name is read from the subject and the capture entry from the closure's syntax (CaptureEntryOf).
    private void ReportOwnedConversion(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var at = this.compilation.SyntaxOf(facts[0].Site);
        var subjectType = this.report.Constraint(facts[0]).Subject!;
        var (kind, n) = ((OwnedMemberKind)(byte)facts[1].Value, (int)(facts[1].Value >> 8));
        var relation = this.FactOf(index, ProblemFactKind.OriginRecord) is { } record ? this.report.Origin(record).Relation : null;
        if (kind == OwnedMemberKind.SharedLending)
        {
            // SPEC 15.5 (Binding.Origins.SharedLending.cs): the exclusive layer at `at`, its referent the subject, the Origin through which
            // the referent is not Owned where the proof's work names one, the lending input related.
            var lender = this.FactOf(index, ProblemFactKind.Related) is { } input ? this.compilation.SyntaxOf(input.Site) : at;
            var nonStatic = relation?.Longer;
            var shown = nonStatic is null ? (DiagnosticOrigin?)null : OriginDisplay(nonStatic, null, node: relation?.LongerNode);
            var referent = shown is { } entering ? DiagnosticTypeName(subjectType, nonStatic, entering.Text) : DiagnosticTypeName(subjectType);
            var lending = "Exclusive lending through shared access requires an Owned referent (SPEC 15.5, 15.2.3); " +
                $"input {n + 1} may lend this exclusive layer only past a shared layer, and {referent} " +
                (shown is { } enters ? $"names the Origin {enters.Text}, which is not static" : "is not proven Owned");
            object[] reason = shown is { } shownOrigin ? [referent, "exclusive lending through shared access", shownOrigin] : [referent, "exclusive lending through shared access", "Owned"];
            node.ReportIn(
                store,
                problem.Requirement,
                problem.Code,
                note: lending,
                evidence: reason,
                related: [("input", lender, null)],
                at: at,
                condition: problem.Condition);
            return;
        }

        var failing = relation?.Longer;
        var borrow = this.FactOf(index, ProblemFactKind.Related) is { } source ? this.compilation.SyntaxOf(source.Site) : null;
        var closure = kind is OwnedMemberKind.Capture or OwnedMemberKind.TypeArgument && subjectType is { Kind: BoundTypeKind.Closure, Symbol.Declaration: FunctionKoto declaration } ? declaration : null;
        var inherited = this.FactOf(index, ProblemFactKind.Actual);
        var member = kind switch
        {
            OwnedMemberKind.Capture => BoundClosure.Of(subjectType)!.Captures[n].Environment.Name,
            OwnedMemberKind.TypeArgument => $"{Ordinal(n + 1)} Type argument",
            OwnedMemberKind.InheritedTypeArgument => $"inherited Type argument `{DiagnosticTypeName(this.report.Value(inherited!.Value))}`",
            _ => $"inherited Origin `{this.report.OriginSide(inherited!.Value).Name}`",
        };

        var named = closure is null ? null : CaptureEntryOf(closure, member);
        var subject = DiagnosticTypeName(subjectType);
        var entry = named is { Operation: not null and not Constants.MoveOperation } borrowEntry ? borrowEntry : (CaptureKoto?)null;
        var origin = failing is null ? (DiagnosticOrigin?)null
            : entry is { } written ? new DiagnosticOrigin("borrow", written.Name + "@" + written.Operation) : OriginDisplay(failing, borrow, node: relation?.LongerNode);

        // SPEC 23.1: a borrow end is related at its syntax: a capture entry that borrows, or the Borrow a captured binding was
        // initialized by; otherwise at the capture entry or the converted value. An omitted end is related at its Type occurrence.
        (string Role, Koto Owner, SourceSpan Span, string? Label)[]? spans = null;
        (string Role, Koto At, string? Label)[]? related = null;
        if (origin is { Kind: "borrow" or "omitted" } relatedOrigin)
        {
            if (entry is { } borrowing && closure is not null)
            {
                spans = [("origin", closure, borrowing.Span, null)];
            }
            else if (relatedOrigin.Kind == "omitted" && OmittedAt(failing!) is { } occurrence)
            {
                related = [("origin", occurrence, null)];
            }
            else if (borrow is not null)
            {
                related = [("origin", borrow, null)];
            }
            else if (named is { } capture && closure is not null)
            {
                spans = [("origin", closure, capture.Span, null)];
            }
            else
            {
                related = [("origin", at, null)];
            }
        }

        string note;
        if (closure is not null && PreparedCapture(closure, member) is not null)
        {
            // SPEC 7.2.3: in a default, a capture of a preceding argument can neither move it nor keep a new borrow of it, and the
            // closure always converts to the parameter's Function Type, so only a Copy that holds no borrow or a new parameter remain.
            note = (origin is { } shown
                ? "Common Function conversion requires an Owned environment (SPEC 7.7.4, 15.2.3); " +
                    $"the capture {member} depends on {OriginText(shown)}, which is not static"
                : $"Common Function conversion requires an Owned environment (SPEC 7.7.4, 15.2.3); the capture {member} is not proven Owned") +
                "; a default can neither move a preceding argument nor keep a borrow of it (SPEC 7.2.3)";
            // An exclusive reference is captured by a Reborrow, which no proof makes valid there.
            // A borrowing entry of a Copy Owned argument, such as [k@ref] of k: i32, is repaired by its bare Copy entry, [k].
        }
        else if (closure is not null)
        {
            note = origin is { } shown
                ? "Common Function conversion requires an Owned environment (SPEC 7.7.4, 15.2.3); " +
                    $"the capture {member} depends on {OriginText(shown)}, which is not static"
                : $"Common Function conversion requires an Owned environment (SPEC 7.7.4, 15.2.3); the capture {member} is not proven Owned";
        }
        else
        {
            // An inherited Origin (its member row's kind) is an Origin that is not static.
            note = $"Common Function conversion requires Owned bound generic arguments (SPEC 7.7.4, 15.2.3); the {member} " +
                (kind == OwnedMemberKind.InheritedOrigin ? "is not static" : "is not proven Owned");
        }

        object[] evidence = origin is { } fact ? [subject, member, fact] : [subject, member];
        node.ReportIn(store, problem.Requirement, problem.Code, note: note, evidence: evidence, related: related, relatedSpans: spans, at: at, condition: problem.Condition);

        static string OriginText(DiagnosticOrigin origin) => origin.Kind switch
        {
            "borrow" => "the borrow " + origin.Text,
            "omitted" => "the omitted Origin of " + origin.Text,
            "closure" => "the closure's " + origin.Text,
            _ => origin.Text,
        };
    }

    // A failed erasure's outcome (ErasesToFunction): its first failed part and its Owned failure.
    private readonly record struct ErasureOutcome(ErasurePart Part, OwnedFact Owned);

    // An erasure's Owned fact (R4-M161; G379 R4, OwnedMember): an Error's held cause; the explaining member (-1 none, -2 no work) with
    // its Origin; whether a part at any depth is Refuted in the forming body; and whether one is decided only once the body is bound
    // (Final: read by applicability, ErasedArgumentsEnvironment; the record keeps O-57's recorded limit).
    private readonly record struct OwnedFact(ICheckCause? Cause, int Member, BoundOrigin? Origin, bool Refuted, bool Final);
}
