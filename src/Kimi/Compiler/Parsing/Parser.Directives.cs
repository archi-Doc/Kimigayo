// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// SPEC 19: compile-time directives. A directive body is parsed by the item loop of its enclosing owner; selected
// syntax goes into that owner and excluded syntax is parsed with the same grammar into the directive's marker, registering
// nothing (SPEC 19.4). Each directive has one marker (CompileTimeSwitchKoto), which holds its Conditions and excluded parts; a
// directive inside the excluded syntax a marker owns joins that marker instead (G144-27 N8), so no marker holds a marker.
public static partial class Parser
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsCompileTimeSwitchStart(ref TokenReader reader)
        => reader.CurrentTokenKind == TokenKind.Sharp && reader.PeekKind(1) == TokenKind.Switch;

    /// <summary>Enters the excluded syntax of the pending target, or of a <c>#switch</c> arm.</summary>
    /// <param name="reader">The token reader positioned at the excluded syntax.</param>
    /// <param name="marker">The marker of the innermost excluding directive, which owns the excluded parts.</param>
    /// <param name="directive">The innermost excluding directive.</param>
    /// <param name="documentationStart">Where documentation exclusion begins.</param>
    /// <returns>The state that <see cref="EndExcludedRegion"/> restores.</returns>
    internal static ExcludedRegion BeginExcludedRegion(ref TokenReader reader, CompileTimeSwitchKoto marker, SourceSpan directive, int documentationStart)
    {
        var region = new ExcludedRegion(reader.CurrentTokenRange.Start, documentationStart, reader.ExcludingDirective, reader.ExcludingMarker);
        EnterExcludingMarker(ref reader, marker);
        reader.ExclusionDepth++;
        reader.ExcludingDirective = directive;
        return region;
    }

    /// <summary>Enters the excluded syntax that the current item's directive prefixes selected out.</summary>
    /// <param name="reader">The token reader positioned at the excluded item.</param>
    /// <returns>The state that <see cref="EndExcludedRegion"/> restores.</returns>
    internal static ExcludedRegion BeginExcludedRegion(ref TokenReader reader)
    {
        var region = BeginExcludedRegion(ref reader, reader.PendingMarker!, reader.PendingExclusion, reader.DocumentationExcludedStart);
        // The target starts after the excluding header, so later prefixes and modifiers belong to it too. Once entered,
        // ExclusionDepth owns this interval; clearing an item's context must not finish or leak the pending exclusion.
        reader.IsExcluded = false;
        return region with { Start = reader.PendingExclusionStart };
    }

    /// <summary>Leaves excluded syntax: its documentation is excluded and its range is recorded for <c>excludedBy</c> (SPEC 19.4, 23.3).</summary>
    /// <param name="reader">The token reader positioned after the excluded syntax.</param>
    /// <param name="region">The state returned by <see cref="BeginExcludedRegion(ref TokenReader, CompileTimeSwitchKoto, SourceSpan, int)"/>.</param>
    internal static void EndExcludedRegion(ref TokenReader reader, in ExcludedRegion region)
    {
        var end = reader.PreviousSyntaxEnd;
        reader.CodeContext.Documentation?.Exclude(region.DocumentationStart, end, reader.CurrentTokenRange.Start);
        if (end > region.Start)
        {
            reader.CodeContext.RecordExcludedRange(SourceSpan.FromBounds(region.Start, end), reader.ExcludingDirective);
        }

        reader.ExclusionDepth--;
        reader.ExcludingDirective = region.PreviousDirective;
        reader.ExcludingMarker = region.PreviousMarker;
    }

    /// <summary>
    /// The arms of one <c>#switch</c> (SPEC 19.3), walked by the item loop of the enclosing owner. <see cref="Begin"/> validates the
    /// Case Group and enters its arm list; <see cref="TryNext"/> leaves the reader at each arm body or invalid item segment,
    /// and the owner parses it with its own item grammar, keeping excluded and invalid syntax in the <see cref="Marker"/> (SPEC 19.4).
    /// </summary>
    internal struct CompileTimeSwitchArms
    {
        private readonly int start;
        private readonly CompileTimeSwitchSelection selection;
        private bool inArmList;
        private int next;

        private CompileTimeSwitchArms(int start, CompileTimeSwitchSelection selection, CompileTimeSwitchKoto marker, bool inArmList)
        {
            this.start = start;
            this.selection = selection;
            this.Marker = marker;
            this.inArmList = inArmList;
        }

        /// <summary>Gets the marker of the <c>#switch</c>, which holds its Conditions and its excluded and invalid syntax.</summary>
        internal readonly CompileTimeSwitchKoto Marker { get; }

        /// <summary>Scans the <c>#switch</c> at the reader, reports Attributes dangling before it and enters its arm list.</summary>
        /// <param name="reader">The token reader positioned at <c>#switch</c>.</param>
        /// <returns>The arm walk.</returns>
        internal static CompileTimeSwitchArms Begin(ref TokenReader reader)
        {
            // Attributes before the Case Group are reported first: no Condition takes them (SPEC 6.7).
            RejectDirectiveBlockAttributes(ref reader);
            var start = reader.CurrentTokenRange.Start;
            var owner = OwningMarker(ref reader);
            var marker = owner ?? new CompileTimeSwitchKoto(ref reader, reader.CurrentTokenRange);
            var arms = new CompileTimeSwitchArms(start, ScanCompileTimeSwitch(ref reader, marker), marker, BeginCompileTimeSwitchArms(ref reader));
            if (owner is null && !arms.IsItem(ref reader))
            {
                PlaceMarker(ref reader, marker);
            }

            return arms;
        }

        /// <summary>Moves to the next arm body or invalid item segment; the scan reported invalid placement and missing bodies.</summary>
        /// <param name="reader">The token reader inside the arm list.</param>
        /// <param name="arm">The arm or invalid item segment at the reader.</param>
        /// <returns><see langword="false"/> after the arm list, whose <see cref="TokenKind.EndBlock"/> is then consumed.</returns>
        internal bool TryNext(ref TokenReader reader, out CompileTimeSwitchArm arm)
        {
            while (this.inArmList)
            {
                reader.SkipSeparators();
                if (reader.CurrentTokenKind == TokenKind.EndBlock)
                {
                    reader.Advance();
                    break;
                }

                if (!reader.CanRead)
                {
                    break;
                }

                if (!IsCompileTimeCaseStart(ref reader))
                {
                    arm = new(CompileTimeSwitchArmKind.InvalidItems, default);
                    return true;
                }

                var start = reader.CurrentTokenRange.Start;
                reader.Advance(2);
                SkipCompileTimeHeaderRemainder(ref reader);
                var header = SourceSpan.FromBounds(start, reader.PreviousEnd);
                var index = this.next++;
                if (!reader.TrySkipSeparatorsTo(TokenKind.StartBlock))
                {
                    continue;
                }

                if (this.selection is { Selected: < 0, Cause: not null })
                {
                    reader.Written?.Fail(header);
                }

                arm = new(index == this.selection.Selected ? CompileTimeSwitchArmKind.Selected : CompileTimeSwitchArmKind.Excluded, header);
                return true;
            }

            this.inArmList = false;
            arm = default;
            return false;
        }

        /// <summary>Ends the Case Group and gets the marker of a <c>#switch</c> outside excluded syntax that selected no arm, once its
        /// arms are parsed; that marker, the list item, takes the Case Group's span.</summary>
        /// <param name="reader">The token reader positioned after the Case Group.</param>
        /// <returns>The marker, or <see langword="null"/> when an arm was selected or the Case Group is excluded syntax.</returns>
        /// <remarks>The marker is the recovery of the Error that kept the Case Group from selecting an arm, so no later check of it
        /// is reported again (DIAGNOSTICS.md §4.3). A decided marker keeps its header's span: it may be the marker of an enclosing
        /// directive, which this <c>#switch</c> joined.</remarks>
        internal readonly CompileTimeSwitchKoto? Unselected(ref TokenReader reader)
        {
            if (!this.IsItem(ref reader))
            {
                return null;
            }

            this.Marker.Span = SourceSpan.FromBounds(this.start, Math.Max(this.start, reader.PreviousSyntaxEnd));
            if (this.selection.Cause is { } cause)
            {
                reader.CodeContext.RecordRecovery(this.Marker, cause);
            }

            return this.Marker;
        }

        // A #switch outside excluded syntax that selects no arm is its list's item; any other is decided, and its marker is placed.
        private readonly bool IsItem(ref TokenReader reader)
            => this.selection.Selected < 0 && !reader.InExcludedSyntax;
    }

    /// <summary>Starts recovery of misplaced Case Group items. They establish nothing, without inventing an excluding arm; the
    /// <c>#switch</c>'s marker keeps them.</summary>
    /// <param name="reader">The reader at the first misplaced item.</param>
    /// <param name="marker">The marker of the <c>#switch</c>.</param>
    /// <returns>The state that <see cref="EndInvalidSwitchItems"/> restores; its start is that of the syntax whose documentation must
    /// be discarded.</returns>
    internal static ExcludedRegion BeginInvalidSwitchItems(ref TokenReader reader, CompileTimeSwitchKoto marker)
    {
        var start = reader.CurrentTokenRange.Start;
        var region = new ExcludedRegion(start, start, reader.ExcludingDirective, reader.ExcludingMarker);
        EnterExcludingMarker(ref reader, marker);
        reader.ExclusionDepth++;
        return region;
    }

    /// <summary>Finishes recovery without consuming the next arm or Case Group end.</summary>
    /// <param name="reader">The reader at that boundary.</param>
    /// <param name="region">The state returned by <see cref="BeginInvalidSwitchItems"/>.</param>
    internal static void EndInvalidSwitchItems(ref TokenReader reader, in ExcludedRegion region)
    {
        reader.ClearContext();
        reader.CodeContext.Documentation?.Exclude(region.Start, reader.PreviousSyntaxEnd, reader.CurrentTokenRange.Start);
        reader.ExclusionDepth--;
        reader.ExcludingMarker = region.PreviousMarker;
    }

    /// <summary>Reports Attributes left before a directive Block or <c>#switch</c>: no declaration at their indentation follows (SPEC 6.7).</summary>
    /// <param name="reader">The token reader.</param>
    internal static void RejectDirectiveBlockAttributes(ref TokenReader reader)
    {
        if (reader.AttributeKoto is not null)
        {
            reader.Expect(SyntaxForm.Declaration);
            reader.AttributeKoto = null;
        }
    }

    // The marker owns the parts of the excluded syntax it enters, unless the list began inside excluded syntax: such a list keeps its
    // parts (ParseItemList), as its container is already the excluded syntax's own.
    private static void EnterExcludingMarker(ref TokenReader reader, CompileTimeSwitchKoto marker)
    {
        if (!reader.InExcludedSyntax || reader.ExcludingMarker is not null)
        {
            reader.ExcludingMarker = marker;
        }
    }

    /// <summary>Gets the marker that owns the excluded syntax at the reader: an earlier prefix's of the same item that excludes its
    /// target, otherwise the innermost excluding directive's. A directive there joins that marker, its Conditions and parts going
    /// into the owner's source slot, so a marker's source slot holds no marker (G144-27 N8: SyntaxNesting counts no level at a
    /// marker).</summary>
    /// <param name="reader">The token reader.</param>
    /// <returns>The owning marker, or <see langword="null"/> when the directive gets its own.</returns>
    private static CompileTimeSwitchKoto? OwningMarker(ref TokenReader reader)
        => reader.IsExcluded ? reader.PendingMarker : reader.ExcludingMarker;

    /// <summary>Places a directive's own marker among the current list's markers (<see cref="TokenReader.ListMarkers"/>).</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="marker">The marker.</param>
    private static void PlaceMarker(ref TokenReader reader, CompileTimeSwitchKoto marker)
        => (reader.ListMarkers ??= []).Add(marker);

    /// <summary>Validates every arm header and Condition of a <c>#switch</c> before any arm body is parsed (SPEC 19.3).</summary>
    /// <param name="reader">The token reader positioned at <c>#switch</c>; it is not advanced.</param>
    /// <param name="marker">The marker of the <c>#switch</c>, which receives each arm's Condition.</param>
    /// <returns>The arm that the <c>#switch</c> would select, independent of enclosing exclusion.</returns>
    /// <remarks>
    /// Header, structure and Condition diagnostics are reported here exactly once; the arm walk that follows
    /// (<see cref="BeginCompileTimeSwitchArms"/>, <see cref="CompileTimeSwitchArms.TryNext"/>) skips arm headers silently.
    /// </remarks>
    private static CompileTimeSwitchSelection ScanCompileTimeSwitch(ref TokenReader reader, CompileTimeSwitchKoto marker)
    {
        var scan = reader; // A copy: the arms are walked again to parse their bodies.
        var groupStart = scan.CurrentTokenRange.Start;
        var header = scan.CurrentTokenRange;
        scan.Advance(2); // #switch has no subject or condition on its header.
        var invalid = !ExpectCompileTimeHeaderEnd(ref scan);
        if (!scan.TrySkipSeparatorsTo(TokenKind.StartBlock))
        {
            scan.Diagnostic.Add(header, DiagnosticCode.EmptyCompileTimeSwitch_Kd);
            return new(-1, scan.Diagnostic.LastError);
        }

        scan.Advance(); // The arm list is not a new lookup scope.
        var armCount = 0;
        var selected = -1;
        Koto? cause = null; // The cause of the Conditions that are an Error.
        var fallback = default(CaseFallbackRule);
        while (scan.CanRead)
        {
            scan.SkipSeparators();
            if (scan.CurrentTokenKind == TokenKind.EndBlock)
            {
                scan.Advance();
                break;
            }

            if (!scan.CanRead)
            {
                break;
            }

            if (!IsCompileTimeCaseStart(ref scan))
            {
                scan.AddDiagnostic(DiagnosticCode.InvalidCompileTimeSwitchItem_Kd);
                invalid = true;
                SkipCompileTimeHeaderRemainder(ref scan);
                if (scan.TrySkipSeparatorsTo(TokenKind.StartBlock))
                {
                    scan.SkipCurrentBlock();
                }

                continue;
            }

            // SwitchArm := "#" "case" (CompileCondition | "_") IndentedList<Item> (SPEC F.11), part by part. The Conditions' cause
            // follows each Condition's rule (G144-23): a recorded Error's takes it from a skip mark, so it is a skip mark only where
            // every Condition that is an Error is cut.
            var result = ScanCompileTimeCaseCondition(ref scan, ref fallback, marker, out var conditionCause);
            if (result == CompileTimeConditionResult.Error)
            {
                _ = CompileTimeConditionEvaluator.Fail(conditionCause!, ref cause);
            }

            invalid |= !ExpectCompileTimeHeaderEnd(ref scan);
            if (scan.TrySkipSeparatorsTo(TokenKind.StartBlock))
            {
                scan.SkipCurrentBlock();
            }
            else
            {
                // An arm without a body leaves the Case Group invalid, as a malformed header does (SPEC 19.3).
                scan.Expect(SyntaxForm.Body);
                invalid = true;
            }

            if (selected < 0 && result == CompileTimeConditionResult.True)
            {
                selected = armCount;
            }

            armCount++;
        }

        if (armCount == 0)
        {
            scan.Diagnostic.Add(header, DiagnosticCode.EmptyCompileTimeSwitch_Kd);
            return new(-1, scan.Diagnostic.LastError);
        }

        var partsPresent = !invalid && !fallback.Broken;
        if (RestOnCutSelection(ref reader, marker, cause, partsPresent))
        {
            return new(-1, null); // The marker takes no recovery cause.
        }

        if (!partsPresent || cause is not null)
        {
            return new(-1, scan.Diagnostic.LastError);
        }

        if (selected < 0 && reader.InSelectedSyntax)
        {
            // A valid #switch with no True arm and no catch-all, where selection actually happens (SPEC 19.3). The Case Group ends
            // at its last written token, before the blank and comment lines that precede the dedented line.
            scan.Diagnostic.Add(SourceSpan.FromBounds(groupStart, scan.PreviousSyntaxEnd), DiagnosticCode.NonExhaustiveCompileTimeCase_Kd);
            return new(-1, scan.Diagnostic.LastError);
        }

        return new(selected, null);
    }

    /// <summary>Rests the Compilation on a directive whose selection cannot complete (IMPL 21.3.2): selection happens at it, outside
    /// excluded syntax, its Conditions are an Error only through parts the syntax depth limit cut, and every other part of the directive
    /// (SPEC F.11: its header lines, each arm's body, an <c>#if</c>'s target) is present, nothing else of it in error.</summary>
    /// <param name="reader">The token reader at the directive.</param>
    /// <param name="marker">The directive's marker.</param>
    /// <param name="cause">The cause of the directive's Conditions that are an Error (G144-23), or <see langword="null"/>: they are
    /// an Error only through cut parts where it is an <see cref="ErrorKoto.IsSkip"/> mark.</param>
    /// <param name="partsPresent">Whether every other part of the directive is present and in no error.</param>
    /// <returns><see langword="true"/> when the Compilation rests on the directive.</returns>
    private static bool RestOnCutSelection(ref TokenReader reader, CompileTimeSwitchKoto marker, Koto? cause, bool partsPresent)
    {
        if (cause is not ErrorKoto { IsSkip: true } || !partsPresent || !reader.InSelectedSyntax)
        {
            return false;
        }

        reader.CodeContext.Kotonoha.RecordRestingSelection(marker);
        return true;
    }

    /// <summary>Gets whether an <c>#if</c>'s target (SPEC F.11: <c>NEWLINE Item | IndentedList&lt;Item&gt;</c>) follows its header's
    /// line: it is missing where the enclosing list or the source ends there.</summary>
    /// <param name="next">A copy of the token reader at the header's end.</param>
    /// <returns><see langword="true"/> when an item or an indented list follows.</returns>
    private static bool HasCompileTimeIfTarget(TokenReader next)
    {
        next.SkipSeparators();
        return next.CanRead && next.CurrentTokenKind != TokenKind.EndBlock;
    }

    /// <summary>Consumes a <c>#switch</c> header whose diagnostics <see cref="ScanCompileTimeSwitch"/> reported.</summary>
    /// <param name="reader">The token reader positioned at <c>#switch</c>.</param>
    /// <returns><see langword="true"/> when the arm list follows.</returns>
    private static bool BeginCompileTimeSwitchArms(ref TokenReader reader)
    {
        reader.Advance(2);
        SkipCompileTimeHeaderRemainder(ref reader);
        if (!reader.TrySkipSeparatorsTo(TokenKind.StartBlock))
        {
            return false;
        }

        reader.Advance();
        return true;
    }

    private static bool IsCompileTimeCaseStart(ref TokenReader reader)
        => reader.CurrentTokenKind == TokenKind.Sharp && reader.PeekKind(1) == TokenKind.Case;

    /// <summary>Whether the reader stands where misplaced Case Group items end: the next SwitchArm or the arm list's end (SPEC F.11
    /// <c>SwitchDirective</c>, whose list holds only SwitchArms), which the arm walk consumes.</summary>
    private static bool IsCaseGroupBoundary(ref TokenReader reader)
        => reader.CurrentTokenKind == TokenKind.EndBlock || IsCompileTimeCaseStart(ref reader);

    /// <summary>Scans the <c>"#" "case" (CompileCondition | "_")</c> of an arm (SPEC F.11) and evaluates it.</summary>
    /// <param name="scan">The scanning reader positioned at <c>#case</c>.</param>
    /// <param name="fallback">The <c>#case _</c> rule of the arm list.</param>
    /// <param name="marker">The marker of the <c>#switch</c>, which receives the Condition.</param>
    /// <param name="cause">The Error's cause (<see cref="CompileTimeConditionEvaluator.Evaluate"/>), or <see langword="null"/>.</param>
    /// <returns>The Condition's result; a <c>_</c> is True.</returns>
    private static CompileTimeConditionResult ScanCompileTimeCaseCondition(ref TokenReader scan, ref CaseFallbackRule fallback, CompileTimeSwitchKoto marker, out Koto? cause)
    {
        cause = null;
        if (fallback.TryRead(ref scan))
        {
            return CompileTimeConditionResult.True;
        }

        var condition = ParseRequiredCompileTimeCondition(ref scan);
        marker.AddSource(condition);
        return CompileTimeConditionEvaluator.Evaluate(scan.CodeContext.Compilation, condition, out cause);
    }

    // A directive header ends with its line: a NEWLINE or an IndentedList follows it (SPEC F.11).
    private static bool IsCompileTimeHeaderEnd(ref TokenReader reader)
        => !reader.CanRead || reader.CurrentTokenKind is TokenKind.Separator or TokenKind.StartBlock or TokenKind.EndBlock;

    /// <summary>Ends a directive header: tokens left on its line are reported once and skipped.</summary>
    /// <param name="reader">The token reader positioned after the header's last part.</param>
    /// <returns><see langword="false"/> when tokens were left on the line.</returns>
    private static bool ExpectCompileTimeHeaderEnd(ref TokenReader reader)
    {
        if (IsCompileTimeHeaderEnd(ref reader))
        {
            return true;
        }

        reader.Expect(SyntaxForm.LineEnd);
        SkipCompileTimeHeaderRemainder(ref reader);
        return false;
    }

    private static void SkipCompileTimeHeaderRemainder(ref TokenReader reader)
    {
        while (!IsCompileTimeHeaderEnd(ref reader))
        {
            reader.Advance();
        }
    }

    // A Condition is a header expression: the indented body after it is the directive's target, never part of it (SPEC 19.1).
    private static Koto ParseRequiredCompileTimeCondition(ref TokenReader reader)
    {
        var previous = reader.IsParsingCompileTimeCondition;
        reader.IsParsingCompileTimeCondition = true;
        try
        {
            return SyntaxNesting.MarkPastLimit(ParseHeaderExpression(ref reader), reader.Depth); // Evaluated before the module's walk.
        }
        finally
        {
            reader.IsParsingCompileTimeCondition = previous;
        }
    }

    private static void ParseCompileTimeIfPrefix(ref TokenReader reader)
    {
        // Every Condition is validated, including inside excluded syntax (SPEC 19.3).
        var start = reader.CurrentTokenRange.Start;
        reader.Advance(2); // The caller saw '#' and 'if'.
        var condition = ParseRequiredCompileTimeCondition(ref reader);
        reader.Written?.Control(start, reader.PreviousSyntaxEnd);
        var invalidHeader = !ExpectCompileTimeHeaderEnd(ref reader);
        var result = CompileTimeConditionEvaluator.Evaluate(reader.CodeContext.Compilation, condition, out var cause);
        var owner = OwningMarker(ref reader);
        var marker = owner ?? new CompileTimeSwitchKoto(ref reader, SourceSpan.FromBounds(start, reader.PreviousEnd));
        if (owner is null)
        {
            PlaceMarker(ref reader, marker);
        }

        // The parts besides the Condition are the header's line and the target (SPEC F.11).
        _ = RestOnCutSelection(ref reader, marker, cause, !invalidHeader && HasCompileTimeIfTarget(reader));
        marker.AddSource(condition);
        if (invalidHeader || result != CompileTimeConditionResult.True)
        {
            ExcludeTarget(ref reader, marker, condition.Span, condition.Span.End);
        }

        if (invalidHeader || result == CompileTimeConditionResult.Error)
        {
            reader.Written?.Fail(condition.Span);
        }
    }

    /// <summary>Validates a <c>#case</c> outside a <c>#switch</c> body and makes its body an excluded target.</summary>
    /// <param name="reader">The token reader positioned at <c>#case</c>.</param>
    /// <returns><see langword="true"/> when an indented body follows and is now the pending excluded target.</returns>
    /// <remarks>Attributes before it are reported first, as before a <c>#switch</c>: its body is a block and its Condition takes
    /// none. Without a body, the <c>#case</c> line is the whole item, and an enclosing prefix's exclusion ends with it.</remarks>
    private static bool ParseOrphanCompileTimeCase(ref TokenReader reader)
    {
        RejectDirectiveBlockAttributes(ref reader);
        var start = reader.CurrentTokenRange.Start;
        reader.AddDiagnostic(DiagnosticCode.CompileTimeCaseOutsideSwitch_Kd);
        reader.Advance(2); // '#' 'case'
        Koto? condition = null;
        if (!reader.TryConsume(TokenKind.Underscore))
        {
            condition = ParseRequiredCompileTimeCondition(ref reader);
            _ = CompileTimeConditionEvaluator.Evaluate(reader.CodeContext.Compilation, condition, out _);
        }

        _ = ExpectCompileTimeHeaderEnd(ref reader);
        var header = SourceSpan.FromBounds(start, reader.PreviousEnd);
        var owner = OwningMarker(ref reader);
        var marker = owner ?? new CompileTimeSwitchKoto(ref reader, header);
        if (owner is null)
        {
            PlaceMarker(ref reader, marker);
        }

        if (condition is not null)
        {
            marker.AddSource(condition);
        }

        if (!reader.TrySkipSeparatorsTo(TokenKind.StartBlock))
        {
            reader.Expect(SyntaxForm.Body);
            reader.ClearContext();
            return false;
        }

        reader.Written?.Fail(header);
        ExcludeTarget(ref reader, marker, header, start);
        return true;
    }

    /// <summary>Marks the pending target as excluded syntax because of the directive at <paramref name="directive"/>.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="marker">The directive's marker, which owns the target's parts.</param>
    /// <param name="directive">The excluding Condition or <c>#case</c> header: the innermost excluding directive.</param>
    /// <param name="documentationStart">Where documentation exclusion begins when this is the outermost exclusion of the target.</param>
    private static void ExcludeTarget(ref TokenReader reader, CompileTimeSwitchKoto marker, SourceSpan directive, int documentationStart)
    {
        if (reader.IsExcluded)
        {
            // This header is the previous directive's target, never its own. Finish that segment before changing cause.
            reader.RecordPendingExclusion(reader.PreviousSyntaxEnd);
        }
        else
        {
            reader.DocumentationExcludedStart = documentationStart;
        }

        reader.IsExcluded = true;
        reader.PendingExclusion = directive;
        reader.PendingMarker = marker;
        reader.PendingExclusionStart = reader.PreviousSyntaxEnd + 1;
    }

    /// <summary>Consumes one syntax item for error recovery, without constructing Koto nodes.</summary>
    /// <param name="reader">The token reader positioned at the item.</param>
    private static void SkipItemForRecovery(ref TokenReader reader)
    {
        if (IsCompileTimeSwitchStart(ref reader) || IsCompileTimeCaseStart(ref reader))
        {
            reader.Advance(2);
            SkipCompileTimeHeaderRemainder(ref reader);
            if (reader.TrySkipSeparatorsTo(TokenKind.StartBlock))
            {
                reader.SkipCurrentBlock();
            }

            return;
        }

        if (reader.CurrentTokenKind == TokenKind.StartBlock)
        {
            reader.SkipCurrentBlock();
            return;
        }

        var startsWithPrefix = reader.CurrentTokenKind == TokenKind.Sharp;
        _ = reader.SkipUntil(TokenKind.Separator, TokenKind.EndBlock);
        if (reader.TrySkipSeparatorsTo(TokenKind.StartBlock))
        {
            reader.SkipCurrentBlock();
            return;
        }

        reader.SkipSeparators();
        if (startsWithPrefix && reader.CanRead && reader.CurrentTokenKind != TokenKind.EndBlock)
        {
            SkipItemForRecovery(ref reader);
        }
    }

    /// <summary>The state that leaving excluded syntax restores.</summary>
    /// <param name="Start">The start of the excluded syntax.</param>
    /// <param name="DocumentationStart">Where documentation exclusion begins.</param>
    /// <param name="PreviousDirective">The enclosing excluding directive.</param>
    /// <param name="PreviousMarker">The marker that owned the excluded parts before the region.</param>
    internal readonly record struct ExcludedRegion(int Start, int DocumentationStart, SourceSpan PreviousDirective, CompileTimeSwitchKoto? PreviousMarker);

    /// <summary>One step of the arm walk: a SwitchArm (SPEC F.11) with its selection, or the items misplaced between arms.</summary>
    /// <param name="Kind">What the owner parses at the reader.</param>
    /// <param name="Header">The arm header, the excluding directive of an excluded arm; empty for invalid items.</param>
    internal readonly record struct CompileTimeSwitchArm(CompileTimeSwitchArmKind Kind, SourceSpan Header);

    /// <summary>What the arm walk leaves at the reader for the owner's item grammar (SPEC 19.4).</summary>
    internal enum CompileTimeSwitchArmKind : byte
    {
        /// <summary>The body of the arm the <c>#switch</c> selects.</summary>
        Selected,

        /// <summary>The body of an arm the <c>#switch</c> does not select: excluded syntax of its header.</summary>
        Excluded,

        /// <summary>Items misplaced in the arm list, up to the next arm or the list's end: source-checked and discarded.</summary>
        InvalidItems,
    }

    /// <summary>The arm a <c>#switch</c> would select.</summary>
    /// <param name="Selected">The selected arm index, or -1 when the <c>#switch</c> selects nothing.</param>
    /// <param name="Cause">The Error that keeps the <c>#switch</c> from selecting an arm, if one was reported.</param>
    private readonly record struct CompileTimeSwitchSelection(int Selected, DiagnosticKey? Cause);

    /// <summary>The <c>#case _</c> rule over one arm list: it occurs at most once, as the last arm (SPEC F.11).</summary>
    private struct CaseFallbackRule
    {
        private SourceSpan? first;

        /// <summary>Gets a value indicating whether an arm followed <c>#case _</c>, which leaves the Case Group invalid.</summary>
        public bool Broken { get; private set; }

        /// <summary>Reads the <c>"#" "case"</c> of an arm and its <c>_</c>, if written.</summary>
        /// <param name="scan">The scanning reader positioned at <c>#case</c>.</param>
        /// <returns><see langword="true"/> for <c>#case _</c>; otherwise the reader is at the arm's Condition.</returns>
        /// <remarks>The first <c>#case _</c> is reported once when an arm follows it, and each later one as a duplicate.</remarks>
        public bool TryRead(ref TokenReader scan)
        {
            if (this.first is { } fallback && !this.Broken)
            {
                scan.Diagnostic.Add(fallback, DiagnosticCode.CompileTimeCaseFallbackMustBeLast_Kd);
                this.Broken = true;
            }

            var sharp = scan.Read();
            scan.Advance(); // The arm list saw '#' and 'case'.
            if (scan.CurrentTokenKind != TokenKind.Underscore)
            {
                return false;
            }

            var underscore = scan.Read();
            if (this.first is null)
            {
                this.first = SourceSpan.FromBounds(sharp.Span.Start, underscore.Span.End);
            }
            else
            {
                scan.Diagnostic.Add(underscore.Span, DiagnosticCode.DuplicateCompileTimeCaseFallback_Kd);
            }

            return true;
        }
    }

    /// <summary>The Constraint-prefix state of one executable body, shared by its directive targets and arms (SPEC 7.5, 19.4).</summary>
    /// <param name="function">The function whose body this is, if any.</param>
    /// <param name="originOwner">The declaration that owns leading Origin relations, if not the function.</param>
    private struct ExecutableItemState(FunctionKoto? function, Koto? originOwner)
    {
        public readonly FunctionKoto? Function = function;

        public readonly Koto? OriginOwner = originOwner;

        public bool SeenExecutableItem;
    }
}
