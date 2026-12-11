// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

#pragma warning disable SA1402 // The fact and its keys are one unit.

using Kimi.Compiler;

namespace Kimi.Diagnostics;

/// <summary>
/// The identity of one check (docs/dev/DIAGNOSTICS.md §4.1): its subject, requirement, condition and context. A node subject is its
/// <see cref="SourceRef"/>, read as a table reads it and never numbered by the key, compared by value and ordered by
/// <see cref="SourceRef.Order"/> (DIAGNOSTICS rule 6); the default subject is the location, which also orders subjects (SPEC 23.1) and
/// comes before a node's at one location.
/// </summary>
internal readonly struct DiagnosticKey : IEquatable<DiagnosticKey>
{
    /// <summary>Initializes a new instance of the <see cref="DiagnosticKey"/> struct.</summary>
    /// <param name="subject">The subject node's reference, or the default when the location is the subject.</param>
    /// <param name="source">The source table index of the subject, or -1.</param>
    /// <param name="start">The subject's span start.</param>
    /// <param name="length">The subject's span length, or -1 for a whole input.</param>
    /// <param name="requirement">The requirement.</param>
    /// <param name="condition">The condition within the requirement.</param>
    /// <param name="context">The context: the observed failure of an input, or a syntax problem's expectation; <see langword="null"/> for none.</param>
    public DiagnosticKey(SourceRef subject, int source, int start, int length, DiagnosticRequirement requirement, ushort condition = 0, string? context = null)
    {
        this.Subject = subject;
        this.Source = source;
        this.Start = start;
        this.Length = length;
        this.Requirement = requirement;
        this.Condition = condition;
        this.Context = context;
    }

    /// <summary>Gets the mark of a prerequisite whose check is not known; it never resolves: its subject's id, -1, no node holds.</summary>
    public static DiagnosticKey Unresolved { get; } = new(new SourceRef(0, -1), -1, 0, -1, default);

    public SourceRef Subject { get; }

    public int Source { get; }

    public int Start { get; }

    public int Length { get; }

    public DiagnosticRequirement Requirement { get; }

    public ushort Condition { get; }

    public string? Context { get; }

    public bool IsUnresolved => this.Subject.Id < 0;

    public bool Equals(DiagnosticKey other)
        => this.Subject == other.Subject && (this.Subject != default || (this.Source == other.Source && this.Start == other.Start && this.Length == other.Length)) &&
            this.Requirement == other.Requirement && this.Condition == other.Condition && string.Equals(this.Context, other.Context, StringComparison.Ordinal);

    public override bool Equals(object? obj)
        => obj is DiagnosticKey other && this.Equals(other);

    public override int GetHashCode()
        => HashCode.Combine(this.Subject == default ? HashCode.Combine(this.Source, this.Start, this.Length) : this.Subject.GetHashCode(), this.Requirement, this.Condition, this.Context?.GetHashCode(StringComparison.Ordinal) ?? 0);

    /// <summary>Compares the requirement, condition and context of two keys; the context of an input failure is its observed failure.</summary>
    /// <param name="other">The other key.</param>
    /// <returns>The order.</returns>
    public int CompareCheck(in DiagnosticKey other)
    {
        var order = this.Requirement.Partition.CompareTo(other.Requirement.Partition);
        if (order == 0)
        {
            order = this.Requirement.Kind.CompareTo(other.Requirement.Kind);
        }

        if (order == 0)
        {
            order = this.Condition.CompareTo(other.Condition);
        }

        return order == 0 && this.Context is { } left && other.Context is { } right ? string.CompareOrdinal(left, right) : order;
    }
}

/// <summary>One recorded fact (docs/dev/DIAGNOSTICS.md §4.1).</summary>
/// <param name="Code">The code; <c>PrerequisiteUnavailable_Kd</c> exactly when <paramref name="DerivedFrom"/> is not empty.</param>
/// <param name="Key">The check key; with the code it identifies the problem.</param>
/// <param name="Source">The source table index of the primary location, or -1.</param>
/// <param name="Start">The primary span start.</param>
/// <param name="Length">The primary span length, or -1 without a span.</param>
/// <param name="First">The first message argument, captured as a value.</param>
/// <param name="Second">The second message argument, captured as a value.</param>
/// <param name="Note">A Note formed from the facts.</param>
/// <param name="DerivedFrom">The check keys of the unmet prerequisites.</param>
/// <param name="Evidence">The code's evidence facts, captured as values, or <see langword="null"/> when the report has none.</param>
/// <param name="Related">Locations the recorder relates to the problem, such as the candidates of a failed selection.</param>
/// <param name="Repairs">The repair candidates the recorder offers (SPEC 23.1.3), validated and ordered at the recording boundary, or <see langword="null"/> for none.</param>
internal readonly record struct DiagnosticFact(
    DiagnosticCode Code, DiagnosticKey Key, int Source, int Start, int Length, object? First, object? Second, string? Note, DiagnosticKey[]? DerivedFrom,
    object?[]? Evidence = null, DiagnosticRelatedFact[]? Related = null, DiagnosticRepairFact[]? Repairs = null)
{
    /// <summary>Gets a value indicating whether this fact is about one document, its own (PLAN G949 Stage 2 U3; the Front's U2b C3): every
    /// source index it holds, a subject-less <see cref="Key"/>'s, each <see cref="DerivedFrom"/> key's, each related location's and each
    /// repair edit's, is <see cref="Source"/> or -1 (a subject prerequisite's included). A subject primary key is identified by its node's
    /// reference, not its index, and may name another document than the fact's location (a node's report located at another node).
    /// <see cref="WithSource"/> rests on it.</summary>
    internal bool IsAboutOneDocument
    {
        get
        {
            var source = this.Source;
            var one = this.Key.Subject != default || Holds(this.Key.Source, source);
            foreach (var key in this.DerivedFrom ?? [])
            {
                one &= Holds(key.Source, source);
            }

            foreach (var related in this.Related ?? [])
            {
                one &= Holds(related.Source, source);
            }

            foreach (var repair in this.Repairs ?? [])
            {
                foreach (var edit in repair.Edits)
                {
                    one &= Holds(edit.Source, source);
                }
            }

            return one;

            static bool Holds(int index, int source) => index < 0 || index == source;
        }
    }

    /// <summary>Gets this fact numbered in another owner's source table (PLAN G949 Stage 2 U3; the Front's U2b C3): the one renumbering of a
    /// fact about one document (<see cref="IsAboutOneDocument"/>), which moves every source index it holds, <see cref="Source"/>, a
    /// subject-less <see cref="Key"/>, each <see cref="DerivedFrom"/> key, each related location and each repair edit, to the document's
    /// index there; -1 stays -1. No reader renumbers a field itself. A subject primary key keeps its index: it names the subject's document,
    /// not this fact's location, and no reader of a registered list reads it (equality, hash and order read the subject; the one reader of a
    /// subject key's index, <see cref="DiagnosticOwner.SyntaxTransfer"/>, never selects a detached library fact).</summary>
    /// <param name="source">The index of the fact's document in the other owner's source table.</param>
    /// <returns>The renumbered fact.</returns>
    internal DiagnosticFact WithSource(int source)
        => this with
        {
            Key = this.Key.Subject == default ? Moved(this.Key, source) : this.Key,
            Source = this.Source < 0 ? this.Source : source,
            DerivedFrom = this.DerivedFrom is { } derived ? Array.ConvertAll(derived, x => Moved(x, source)) : null,
            Related = this.Related is { } related ? Array.ConvertAll(related, x => x.Source < 0 ? x : x with { Source = source }) : null,
            Repairs = this.Repairs is { } repairs
                ? Array.ConvertAll(repairs, x => x with { Edits = Array.ConvertAll(x.Edits, y => y.Source < 0 ? y : y with { Source = source }) }) : null,
        };

    private static DiagnosticKey Moved(DiagnosticKey key, int source)
        => key.Source < 0 ? key : new(key.Subject, source, key.Start, key.Length, key.Requirement, key.Condition, key.Context);
}

/// <summary>A record taken out of its collection as a location and its code (PLAN G949 Stage 2 U2a: a refused library's records, which a
/// reading compilation publishes at their locations): no message argument, no fact beyond its requirement and location.</summary>
/// <param name="Code">The record's code.</param>
/// <param name="Requirement">The record's requirement.</param>
/// <param name="Document">The document of the record's source entry, or null for a record about an input without a document.</param>
/// <param name="Span">The location, or null for a record about a whole input (DIAGNOSTICS §4.1).</param>
internal readonly record struct LocatedRecord(DiagnosticCode Code, DiagnosticRequirement Requirement, SourceDocument? Document, SourceSpan? Span);

/// <summary>A module's syntax records taken out of their owner (PLAN G949 Stage 2 U2b; form (R)): the frozen library's syntax list, each
/// record with its document, and the excluded syntax of those documents (SPEC 19.4; B's U3 ruling 25), so a reading compilation that
/// registers it read-only from U3 names a record's excluding directive.</summary>
/// <param name="Facts">The records.</param>
/// <param name="Documents">Each record's document, or null for none.</param>
/// <param name="Excluded">Each excluded range of a record's document, with that document's index in the owner it was taken from.</param>
internal sealed record DetachedSyntax(DiagnosticFact[] Facts, SourceDocument?[] Documents, (int Source, DiagnosticOwner.ExcludedRange Range)[] Excluded)
{
    /// <summary>Gets an empty list.</summary>
    internal static DetachedSyntax Empty { get; } = new([], [], []);
}

/// <summary>One edit of a repair candidate as recorded: a span of a recorded input and its replacement (SPEC 23.1.3).</summary>
/// <param name="Source">The source table index of the recorded input.</param>
/// <param name="Start">The span start.</param>
/// <param name="Length">The span length; zero for an insertion point.</param>
/// <param name="Text">The replacement text; empty for a deletion.</param>
internal readonly record struct DiagnosticEditFact(int Source, int Start, int Length, string Text);

/// <summary>A repair candidate as recorded (SPEC 23.1.3): its kind, the kind's facts captured as values, its edits and the
/// judgment of its relevant conditions. A refuted condition is never recorded; the recorder withholds the candidate instead.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Facts">The kind's facts, or <see langword="null"/> when the kind names none.</param>
/// <param name="Edits">The edits, in position order and none overlapping once recorded.</param>
/// <param name="Verified">The relevant conditions the check established.</param>
/// <param name="Required">The relevant conditions the check could not decide.</param>
internal readonly record struct DiagnosticRepairFact(RepairKind Kind, object?[]? Facts, DiagnosticEditFact[] Edits, RepairConditionSet Verified, RepairConditionSet Required = RepairConditionSet.None)
{
    /// <summary>Compares two candidates by value, including their facts and edits.</summary>
    /// <param name="other">The other candidate.</param>
    /// <returns><see langword="true"/> when the candidates are the same.</returns>
    internal bool SameAs(in DiagnosticRepairFact other)
        => this.Kind == other.Kind && this.Verified == other.Verified && this.Required == other.Required && this.Edits.AsSpan().SequenceEqual(other.Edits) &&
            (this.Facts ?? []).AsSpan().SequenceEqual(other.Facts ?? []);

    /// <summary>Compares two candidate lists by value.</summary>
    /// <param name="left">One list.</param>
    /// <param name="right">The other list.</param>
    /// <returns><see langword="true"/> when both lists hold the same candidates in the same order.</returns>
    internal static bool SameAs(DiagnosticRepairFact[] left, DiagnosticRepairFact[] right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var i = 0; i < left.Length; i++)
        {
            if (!left[i].SameAs(right[i]))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>A location that a recorder relates to a problem, resolved to lines and columns only when the result is finalized.</summary>
/// <param name="Role">The role, such as <c>candidate</c>.</param>
/// <param name="Source">The source table index, or -1.</param>
/// <param name="Start">The span start.</param>
/// <param name="Length">The span length, or -1 without a span.</param>
/// <param name="Label">A short description of the location.</param>
internal readonly record struct DiagnosticRelatedFact(string Role, int Source, int Start, int Length, string? Label);
