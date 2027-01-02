// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Diagnostics;

#pragma warning disable SA1402 // The comparison and why there is none are one unit.

namespace Kimi.Csp;

/// <summary>Why the records of a unit are not compared with those of an earlier state.</summary>
internal enum NotCompared : byte
{
    NoUnitBefore,
    NoUnitNow,
    NotCompletedBefore,
    NotCompletedNow,
}

/// <summary>A unit's records against those that it has in an earlier state (settled design 5.6). That a record stayed does not say that its cause did, and that it is
/// no longer reported not that it is mended.</summary>
/// <param name="Mode">The unit's mode.</param>
/// <param name="Reason">Why they are not compared; null where they are.</param>
/// <param name="Stayed">Of each later record, in the result's order, whether the earlier result has it, too, or it is new.</param>
/// <param name="Gone">The earlier result with those of its records alone that are no longer reported, each without what explains or mends it.</param>
/// <param name="GoneMayBeHidden">Whether there are such, and an error now behind which they may be hidden (SPEC 23.1.2).</param>
/// <param name="NewMayHaveBeenHidden">Whether there are new ones, and an error before behind which they may have been hidden.</param>
internal sealed record UnitDifference(CheckMode Mode, NotCompared? Reason, bool[]? Stayed = null, CheckUnitResult? Gone = null, bool GoneMayBeHidden = false, bool NewMayHaveBeenHidden = false)
{
    /// <summary>Compares the results of two states of a project. Two records are one where code, message, label and facts are equal, and the place, carried over what
    /// changed in its file; of equal ones the k-th is the k-th.</summary>
    /// <param name="from">The earlier state.</param>
    /// <param name="before">The results of its units.</param>
    /// <param name="to">The later state.</param>
    /// <param name="after">The results of the later state's units.</param>
    /// <param name="made">The changes that made the later state from the earlier one, where they are known; else the files of the two tell them.</param>
    /// <returns>The units that one of the two has.</returns>
    public static UnitDifference[] Of(Snapshot from, CheckUnitResult[] before, Snapshot to, CheckUnitResult[] after, IReadOnlyList<PathChange>? made)
    {
        var (changes, edits) = (made ?? [.. to.Since(from.States)], new Dictionary<SourceIdentity, TextEdit[]>());
        return [.. before.Concat(after).Select(static x => x.Unit.Mode).Distinct().Order().Select(x => Compare(x, Array.Find(before, y => y.Unit.Mode == x), Array.Find(after, y => y.Unit.Mode == x)))];

        UnitDifference Compare(CheckMode mode, CheckUnitResult? earlier, CheckUnitResult? later)
        {
            if (earlier is not { Outcome: CheckOutcome.Completed } || later is not { Outcome: CheckOutcome.Completed })
            {
                // What is so now is said first: where nothing was checked now, no target says which unit of the earlier state was meant.
                return new(mode, later is null ? NotCompared.NoUnitNow : later.Outcome != CheckOutcome.Completed ? NotCompared.NotCompletedNow : earlier is null ? NotCompared.NoUnitBefore : NotCompared.NotCompletedBefore);
            }

            var (was, now) = (Array.ConvertAll(earlier.Diagnostics, x => Said(x, earlier, true)), Array.ConvertAll(later.Diagnostics, x => Said(x, later, false)));
            var (kept, stayed) = (In(was, now), In(now, was));
            return new(mode, null, stayed, earlier with { Diagnostics = [.. earlier.Diagnostics.Where((_, i) => !kept[i]).Select(Bare)] }, kept.Contains(false) && Fails(later), stayed.Contains(false) && Fails(earlier));
        }

        // What is compared of a record, with its place as it is in the later state; one that cannot be carried is nowhere.
        (SourceIdentity File, CheckDiagnostic Record) Said(CheckDiagnostic x, CheckUnitResult unit, bool earlier)
        {
            var file = x.Source < 0 ? default : SourceIdentity.FromPath(unit.Sources[x.Source].Path);
            return (file, Bare(x) with { Source = 0, Span = earlier && x.Span is { } span ? TextEdits.Carry(span, Edits(file)) ?? new(-1, 0) : x.Span, Display = null });
        }

        TextEdit[] Edits(SourceIdentity file)
            => edits.TryGetValue(file, out var known) ? known : edits[file] = changes.FirstOrDefault(x => x.File == file)?.Exact() ?? [];

        // Of each, whether the others have as many equal ones as it is the k-th of.
        static bool[] In((SourceIdentity File, CheckDiagnostic Record)[] records, (SourceIdentity File, CheckDiagnostic Record)[] others)
        {
            var left = others.CountBy(static x => x).ToDictionary();
            return Array.ConvertAll(records, x => left.TryGetValue(x, out var count) && (left[x] = count - 1) >= 0);
        }

        // A record without what explains or mends it, the declaration to write too.
        static CheckDiagnostic Bare(CheckDiagnostic x)
            => x with { Related = null, RelatedLines = null, Note = null, Omissions = null, Repairs = null, Reason = x.Reason is null ? null : Array.FindAll(x.Reason, static y => y.Kind != DiagnosticValueKind.Declaration) };

        static bool Fails(CheckUnitResult unit) => Array.Exists(unit.Diagnostics, static x => x.Severity == DiagnosticSeverity.Error);
    }
}
