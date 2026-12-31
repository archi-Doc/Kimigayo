// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the problems of one Binding pass (DIAGNOSTICS 4.1; R7-E1): Binding's record beside MirReport, over the same fact vocabulary
// (ProblemFact), one problem per check key (Subject, Requirement, Condition).
// Input: Add calls of Binding's recorder (Binding.Problems.cs), each a problem and its facts; Keep calls, each a Type-, length- or Origin-valued fact's value
// (KeepChecked a Checked fact's packed one); KeepSlot calls, each the problem that failed its subject first;
// Complete calls, each the facts of a problem whose check knew them only later (a duplicate declaration's, once its group is whole);
// Unlink and Restore calls of a retried or abandoned attempt.
// Output: a subject's problems in recording order, a problem by its key, the problem that failed a subject (Slot), its facts, a fact's kept value.
// Invariants: a linked subject's rows, its slot and the key index agree, Unlink and Restore keeping them in step; a report
// of a linked key equals the first but in its causes, which merge (ProblemFact.MergeCauses), or it is a broken contract (DIAGNOSTICS 4.3):
// an InternalInvariant_Kd problem at its subject, as MirReport's; an unlinked problem stays in its rows, unreachable, so that a saved chain
// can come back, and Count still counts it; a fact's Value is the kind's (ProblemFact.cs), an index in the kept values for a value-holding
// kind; the storage stays between passes, so a warm pass allocates nothing once its sizes are reached.
// Must not decide a failure, derive a requirement from a code, or keep or render text.

#pragma warning disable SA1402 // The problem and its report belong together.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

/// <summary>A side of a mismatch that is no Type (SPEC 23.3): a closed row, whose text Binding's adapter owns, so no check writes one.</summary>
internal enum MismatchForm : byte
{
    AnonymousFunction, // With its parameter count, or none where no Function Type is expected.
    IntegerLiteral,
    FloatingPointLiteral,
    PositionType, // A Type proven Position or PositionRange.
    FixedArray, // A fixed array a local annotation requires (SPEC 4.3.1).
    Option, // The operand of a named term without a Type (SPEC 14.10.1).
}

/// <summary>A problem Binding found: its check key (DIAGNOSTICS 4.1) and code; its facts are in the report.</summary>
/// <param name="Code">The code.</param>
/// <param name="Requirement">The requirement its check judged.</param>
/// <param name="Subject">The node the check is about.</param>
/// <param name="Condition">The part of the requirement, 0 for the only one.</param>
internal readonly record struct BindingProblem(DiagnosticCode Code, DiagnosticRequirement Requirement, SourceRef Subject, ushort Condition);

/// <summary>A side of a mismatch (SPEC 23.3): a Type, or a closed form that is no Type.</summary>
/// <param name="Type">The Type, or null for a form.</param>
/// <param name="Form">The form's row.</param>
/// <param name="Count">An anonymous function's parameter count, or -1.</param>
internal readonly record struct MismatchSide(BoundType? Type, MismatchForm Form = default, int Count = -1)
{
    public static implicit operator MismatchSide(BoundType type) => new(type);
}

/// <summary>The problems of one Binding pass, per check key and, in recording order, per subject.</summary>
internal sealed class BindingReport
{
    /// <summary>The chain of a subject without problems.</summary>
    internal static readonly (int First, int Last, int Slot) NoChain = (-1, -1, -1);

    private readonly Dictionary<(SourceRef Subject, DiagnosticRequirement Requirement, ushort Condition), int> index = new(); // The linked problem of each key.
    private readonly Dictionary<SourceRef, (int First, int Last, int Slot)> chains = new(); // Each subject's linked problems and the one that failed it first, or -1.
    private readonly List<BindingProblem> problems = [];
    private readonly List<(int Start, int Count, int Next)> rows = []; // Each problem's facts, its causes last, and the next problem of its subject.
    private readonly List<ProblemFact> facts = [];
    private readonly List<object> sides = []; // Each kept Type, length or Origin (a mismatch side, an operator's Type, an Owned record's inherited Origin: the kind's value).
    private readonly List<BoundConstraint> constraints = [];
    private readonly List<OriginRecord> origins = [];

    /// <summary>Gets a value indicating whether no subject has a problem, as in a valid program: the guard of every read by subject.</summary>
    internal bool IsEmpty => this.chains.Count == 0;

    /// <summary>Gets the number of problems this pass added, unlinked ones included.</summary>
    internal int Count => this.problems.Count;

    /// <summary>Gets a problem.</summary>
    /// <param name="problem">The problem's index.</param>
    /// <returns>The problem.</returns>
    internal BindingProblem Problem(int problem) => this.problems[problem];

    /// <summary>Gets the facts of a problem but its causes: what its record shows, and what tells it from another of its key.</summary>
    /// <param name="problem">The problem's index.</param>
    /// <returns>Its facts.</returns>
    internal ReadOnlySpan<ProblemFact> Facts(int problem) => this.Row(problem)[..^this.Causes(problem).Length];

    /// <summary>Gets the causes of a problem: the failed inputs its check named (SPEC 23.1.2; ProblemFact.cs), none for one that stands by
    /// itself.</summary>
    /// <param name="problem">The problem's index.</param>
    /// <returns>Its Cause facts.</returns>
    internal ReadOnlySpan<ProblemFact> Causes(int problem)
    {
        var facts = this.Row(problem);
        return facts[^ProblemFact.Causes(facts)..];
    }

    /// <summary>Gets the first linked problem of a subject.</summary>
    /// <param name="subject">The subject.</param>
    /// <returns>Its index, or -1.</returns>
    internal int First(SourceRef subject) => this.chains.TryGetValue(subject, out var chain) ? chain.First : -1;

    /// <summary>Gets the next problem of the same subject.</summary>
    /// <param name="problem">The problem's index.</param>
    /// <returns>The next index, or -1.</returns>
    internal int Next(int problem) => this.rows[problem].Next;

    /// <summary>Finds a linked problem by its check key.</summary>
    /// <param name="subject">The subject.</param>
    /// <param name="requirement">The requirement.</param>
    /// <param name="condition">The condition.</param>
    /// <returns>Its index, or -1.</returns>
    internal int Find(SourceRef subject, DiagnosticRequirement requirement, ushort condition)
        => this.index.TryGetValue((subject, requirement, condition), out var found) ? found : -1;

    /// <summary>Gets the problem that failed a subject first (<see cref="KeepSlot"/>), which its first linked problem need not be: a
    /// problem beside a node sets none.</summary>
    /// <param name="subject">The subject.</param>
    /// <returns>Its index, or -1 for a subject that no problem failed.</returns>
    internal int Slot(SourceRef subject) => this.chains.TryGetValue(subject, out var chain) ? chain.Slot : -1;

    /// <summary>Keeps the problem that failed its subject first, with the subject's chain, so <see cref="Unlink"/> and
    /// <see cref="Restore"/> carry it with the problems.</summary>
    /// <param name="subject">The subject, which the problem linked.</param>
    /// <param name="problem">The problem's index.</param>
    internal void KeepSlot(SourceRef subject, int problem)
    {
        Debug.Assert(this.problems[problem] is var kept && this.Find(subject, kept.Requirement, kept.Condition) == problem, "A subject's slot is a problem linked at it (InternalInvariant).");
        CollectionsMarshal.GetValueRefOrNullRef(this.chains, subject).Slot = problem;
    }

    /// <summary>Keeps a Type-valued fact's Type: a reference only, so a warm pass boxes nothing.</summary>
    /// <param name="type">The Type.</param>
    /// <returns>Its index, the fact's Value.</returns>
    internal long Keep(BoundType type)
    {
        this.sides.Add(type);
        return this.sides.Count - 1;
    }

    /// <summary>Keeps a length-valued side of a mismatch, as <see cref="Keep(BoundType)"/> a Type.</summary>
    /// <param name="length">The length.</param>
    /// <returns>Its index, the fact's Value.</returns>
    internal long Keep(BoundLength length)
    {
        this.sides.Add(length);
        return this.sides.Count - 1;
    }

    /// <summary>Keeps an Origin-valued side, as <see cref="Keep(BoundType)"/> a Type: an Owned record's inherited Origin (R7-E4 E4e).</summary>
    /// <param name="origin">The Origin.</param>
    /// <returns>Its index, the fact's Value.</returns>
    internal long Keep(BoundOrigin origin)
    {
        this.sides.Add(origin);
        return this.sides.Count - 1;
    }

    /// <summary>Keeps a Constraint fact's proposition: an interned reference.</summary>
    /// <param name="constraint">The proposition.</param>
    /// <returns>Its index, the fact's Value.</returns>
    internal long Keep(BoundConstraint constraint)
    {
        this.constraints.Add(constraint);
        return this.constraints.Count - 1;
    }

    /// <summary>Keeps an Origin record, an OriginRecord fact's value (the kept Origin record store, as the kept sides; DECISIONS R7-M95
    /// E4d).</summary>
    /// <param name="record">The record.</param>
    /// <returns>Its index, the fact's Value.</returns>
    internal long Keep(in OriginRecord record)
    {
        this.origins.Add(record);
        return this.origins.Count - 1;
    }

    /// <summary>Keeps a Checked fact's value (ProblemFact.cs; the packing's one writer): its expected Type, kept as a side, times two, plus
    /// one where the part's resolution there is ambiguous.</summary>
    /// <param name="expected">The Type the part was checked against.</param>
    /// <param name="ambiguous">Whether its resolution there is ambiguous (else none applies).</param>
    /// <returns>The fact's Value.</returns>
    internal long KeepChecked(BoundType expected, bool ambiguous) => (this.Keep(expected) << 1) | (ambiguous ? 1L : 0L);

    /// <summary>Gets a Type-valued fact's Type.</summary>
    /// <param name="fact">The fact.</param>
    /// <returns>The Type.</returns>
    internal BoundType Value(in ProblemFact fact) => (BoundType)this.sides[(int)fact.Value];

    /// <summary>Gets a Checked fact's expected Type and its part's outcome there (the packing's one reader, KeepChecked's).</summary>
    /// <param name="fact">The fact.</param>
    /// <returns>The Type, and whether the part's resolution there is ambiguous (else none applies).</returns>
    internal (BoundType Expected, bool Ambiguous) Checked(in ProblemFact fact) => ((BoundType)this.sides[(int)(fact.Value >> 1)], (fact.Value & 1) != 0);

    /// <summary>Gets a length-valued side's length.</summary>
    /// <param name="fact">The fact.</param>
    /// <returns>The length.</returns>
    internal BoundLength Length(in ProblemFact fact) => (BoundLength)this.sides[(int)fact.Value];

    /// <summary>Gets an Origin-valued side's Origin.</summary>
    /// <param name="fact">The fact.</param>
    /// <returns>The Origin.</returns>
    internal BoundOrigin OriginSide(in ProblemFact fact) => (BoundOrigin)this.sides[(int)fact.Value];

    /// <summary>Gets a Constraint fact's proposition.</summary>
    /// <param name="fact">The fact.</param>
    /// <returns>The proposition.</returns>
    internal BoundConstraint Constraint(in ProblemFact fact) => this.constraints[(int)fact.Value];

    /// <summary>Gets an OriginRecord fact's record.</summary>
    /// <param name="fact">The fact.</param>
    /// <returns>The record.</returns>
    internal OriginRecord Origin(in ProblemFact fact) => this.origins[(int)fact.Value];

    /// <summary>Numbers a problem of a subject that may hold several of its requirement (DIAGNOSTICS 3, 4.1; one rule for a further
    /// problem at one key): an equal problem's condition, else the problem's own condition (its check's ordinal) or, when the subject
    /// has recorded one of the same requirement at or after it, the condition after that requirement's last, in recording order, so new
    /// facts take a new key. Other requirements' problems never move it: the key and the semantic order compare the requirement before
    /// the condition, and a requirement's first problem stays at its check's condition.</summary>
    /// <param name="problem">The problem, at its check's condition: an Origin record and a refining Contract's conflict at 0.</param>
    /// <param name="facts">Its facts.</param>
    /// <returns>Its condition.</returns>
    internal ushort Condition(in BindingProblem problem, ReadOnlySpan<ProblemFact> facts)
    {
        var next = (int)problem.Condition;
        for (var i = this.First(problem.Subject); i >= 0; i = this.Next(i))
        {
            if (this.problems[i].Requirement != problem.Requirement)
            {
                continue;
            }

            if (this.Equal(i, problem.Code, facts))
            {
                return this.problems[i].Condition;
            }

            next = Math.Max(next, this.problems[i].Condition + 1);
        }

        return (ushort)next;
    }

    /// <summary>Adds a problem with its facts. A second report of a linked key must equal the first but in its causes (DIAGNOSTICS 4.3).
    /// One without a cause takes the first's away, else they are the union (ProblemFact.MergeCauses).</summary>
    /// <param name="problem">The problem.</param>
    /// <param name="facts">Its facts.</param>
    /// <returns>The problem's index, the first one's when the key is linked; -1 for a defect.</returns>
    internal int Add(in BindingProblem problem, ReadOnlySpan<ProblemFact> facts = default)
    {
        ref var slot = ref CollectionsMarshal.GetValueRefOrAddDefault(this.index, (problem.Subject, problem.Requirement, problem.Condition), out var exists);
        if (exists)
        {
            if (!this.Equal(slot, problem.Code, facts))
            {
                return this.Defect(problem);
            }

            var row = this.rows[slot];
            (row.Start, row.Count) = ProblemFact.MergeCauses(this.facts, (row.Start, row.Count), facts);
            this.rows[slot] = row;
            return slot;
        }

        var added = slot = this.problems.Count;
        this.problems.Add(problem);
        this.rows.Add((this.facts.Count, facts.Length, -1));
        foreach (var fact in facts)
        {
            this.facts.Add(fact);
        }

        ref var chain = ref CollectionsMarshal.GetValueRefOrAddDefault(this.chains, problem.Subject, out var linked);
        if (linked)
        {
            this.rows[chain.Last] = this.rows[chain.Last] with { Next = added };
            chain.Last = added;
        }
        else
        {
            chain = (added, added, -1);
        }

        return added;
    }

    /// <summary>Gives a problem the facts its check knew only after it recorded the problem (a duplicate declaration's, once its group is
    /// whole), in place of those it was recorded with.</summary>
    /// <param name="problem">The problem's index.</param>
    /// <param name="facts">Its facts.</param>
    internal void Complete(int problem, ReadOnlySpan<ProblemFact> facts)
    {
        this.rows[problem] = this.rows[problem] with { Start = this.facts.Count, Count = facts.Length };
        this.facts.AddRange(facts);
    }

    /// <summary>Names one more cause of a problem: an input that failed after the check that read it (SPEC 23.1.2).</summary>
    /// <param name="problem">The problem's index.</param>
    /// <param name="input">The failed input.</param>
    internal void AddCause(int problem, SourceRef input)
    {
        var row = this.rows[problem];
        this.rows[problem] = row with { Start = this.facts.Count, Count = row.Count + 1 }; // The problem's facts move to the end with the new one.
        for (var i = 0; i < row.Count; i++)
        {
            this.facts.Add(this.facts[row.Start + i]);
        }

        this.facts.Add(new(ProblemFactKind.Cause, input));
    }

    /// <summary>Unlinks a subject's problems: the attempt that found them is retried.</summary>
    /// <param name="subject">The subject.</param>
    /// <returns>Its chain, which <see cref="Restore"/> links back, or <see cref="NoChain"/>.</returns>
    internal (int First, int Last, int Slot) Unlink(SourceRef subject)
    {
        if (!this.chains.Remove(subject, out var chain))
        {
            return NoChain;
        }

        for (var i = chain.First; i >= 0; i = this.rows[i].Next)
        {
            this.index.Remove((subject, this.problems[i].Requirement, this.problems[i].Condition));
        }

        return chain;
    }

    /// <summary>Gives a subject the chain it had: the retried attempt is abandoned, with what it recorded.</summary>
    /// <param name="subject">The subject.</param>
    /// <param name="chain">The chain <see cref="Unlink"/> returned.</param>
    internal void Restore(SourceRef subject, (int First, int Last, int Slot) chain)
    {
        this.Unlink(subject);
        if (chain.First < 0)
        {
            return;
        }

        this.chains[subject] = chain;
        for (var i = chain.First; i >= 0; i = this.rows[i].Next)
        {
            this.index[(subject, this.problems[i].Requirement, this.problems[i].Condition)] = i;
        }
    }

    /// <summary>Removes every problem, keeping the storage.</summary>
    internal void Clear()
    {
        this.index.Clear();
        this.chains.Clear();
        this.problems.Clear();
        this.rows.Clear();
        this.facts.Clear();
        this.sides.Clear();
        this.constraints.Clear();
        this.origins.Clear();
    }

    private ReadOnlySpan<ProblemFact> Row(int problem) => CollectionsMarshal.AsSpan(this.facts).Slice(this.rows[problem].Start, this.rows[problem].Count);

    private bool Equal(int first, DiagnosticCode code, ReadOnlySpan<ProblemFact> reported)
    {
        var kept = this.Facts(first);
        reported = reported[..^ProblemFact.Causes(reported)];
        if (this.problems[first].Code != code || kept.Length != reported.Length)
        {
            return false;
        }

        for (var i = 0; i < kept.Length; i++)
        {
            if (kept[i].Kind != reported[i].Kind || kept[i].Site != reported[i].Site || !this.EqualValue(kept[i], reported[i]))
            {
                return false;
            }
        }

        return true;
    }

    private bool EqualValue(in ProblemFact kept, in ProblemFact reported) => kept.Kind switch
    {
        ProblemFactKind.Actual or ProblemFactKind.Expected or ProblemFactKind.Operand or ProblemFactKind.Terminal or ProblemFactKind.Key or ProblemFactKind.Instance
            => Equals(this.sides[(int)kept.Value], this.sides[(int)reported.Value]),
        ProblemFactKind.Checked => this.Checked(kept).Equals(this.Checked(reported)),
        ProblemFactKind.Constraint => ReferenceEquals(this.Constraint(kept), this.Constraint(reported)),
        ProblemFactKind.OriginRecord => this.Origin(kept) == this.Origin(reported),
        _ => kept.Value == reported.Value,
    };

    // A recording rule's defect in place of a report (DIAGNOSTICS 4.3, as MirReport.Add's): one InternalInvariant_Kd problem at its subject;
    // -1, Add's value for it.
    private int Defect(in BindingProblem problem)
    {
        this.Add(new(DiagnosticCode.InternalInvariant_Kd, DiagnosticRequirement.Binding(BindingRequirement.Internal), problem.Subject, 0));
        return -1;
    }
}
