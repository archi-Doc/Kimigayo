// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 6.1, 9.1, 23.1.2: the pairwise checks (FailDuplicate: scopes, aliases, conformance registration, signatures, specializations)
    // fail both declarations and join their groups; only failed declarations need this storage. Each group retains its first declaration
    // and its earliest later one, independently of the order in which the pairwise checks find collisions, and RecordDuplicateGroups,
    // which owns the group's records, records them once the pass's last pairwise check has run. A declaration's group row is the
    // DuplicateDeclarations pass family (DuplicateDeclarationRows), and duplicateOrder lists the declarations in the order they joined.
    // CheckConformance's guard reads a conformance clause's group (FirstDuplicateDeclaration, G1141-B2): a later member's conformance is
    // not verified, the group's record being its record; the first's is: a group VerifyCollisions joins after completion (ContractAgreement,
    // O-639 (e) A1b) drops the verdicts completion kept on its later members (DropRefusedVerdicts).
    private readonly DuplicateDeclarationRows duplicateDeclarations;

    // The pass's working order of groups: every declaration FailDuplicate joined to a group, in the order it first joined one, which
    // RecordDuplicateGroups walks, so the records keep dev's order (its Dictionary enumerated its rows so) and a library declaration
    // whose row is the pass's foreign entry's is walked too. Precedent: PassPart.Nodes (the pass's nodes in binding order, which
    // CountStates walks while reading each node's columns) and PassPart.ForeignFailures (in first-failure order); its reset is the
    // ResetPrerequisites lists' (restStore, consulted).
    // - Owner: DuplicateDiagnostics.
    // - Reset: ResetPrerequisites' Clear, its capacity kept, so a warm rebind allocates nothing; the rows read absent by the pass stamp,
    //   so both are empty at a pass's start.
    // - Invariant: a declaration is listed iff its row is present; one site writes both (DuplicateDeclarationRows.Join).
    // - Removal: it goes with the column if RecordDuplicateGroups stops walking groups (an R7-E5 change); otherwise it is the pass's
    //   working order.
    private readonly List<Koto> duplicateOrder = [];

    private static int CompareDeclarations(Koto left, Koto right)
    {
        var requirement = DiagnosticRequirement.Binding(BindingFailure.Duplicate);
        var x = left.KeyOf(requirement);
        var y = right.KeyOf(requirement);
        var order = (x.Source < 0 ? int.MaxValue : x.Source).CompareTo(y.Source < 0 ? int.MaxValue : y.Source);
        order = order != 0 ? order : x.Start.CompareTo(y.Start);
        return order != 0 ? order : x.Length.CompareTo(y.Length);
    }

    private static SourceSpan DuplicateSpan(Koto node) => node switch
    {
        VariableKoto variable => variable.NameKoto.Span,
        FunctionKoto function when function.SignatureSpan.Length != 0 => function.SignatureSpan,
        _ => node.Span,
    };

    // A later declaration's record: its name, at its declaring syntax, related to the group's first.
    private static void ReportDuplicate(Koto node, DiagnosticCollection? store, in BindingProblem problem, Koto first)
    {
        var name = node switch
        {
            AliasKoto alias => alias.Name!,
            IsKoto conformance => conformance.Right.ToString(),
            _ => HirTables.Symbol(node)?.Name ?? (node as FunctionKoto)?.Name ?? "declaration",
        };
        node.ReportIn(store, problem.Requirement, problem.Code, evidence: [name], condition: problem.Condition, span: DuplicateSpan(node), relatedSpans: [("declaration", first, DuplicateSpan(first), "first declaration")]);
    }

    private void FailDuplicate(Koto first, Koto second, bool unresolved = false)
    {
        this.Fail(first, BindingFailure.Duplicate, unresolved);
        this.Fail(second, BindingFailure.Duplicate, unresolved);
        if (ReferenceEquals(first, second))
        {
            return;
        }

        var groups = this.duplicateDeclarations;
        groups.Join(first);
        groups.Join(second);
        first = this.FirstDuplicateDeclaration(first);
        second = this.FirstDuplicateDeclaration(second);
        if (ReferenceEquals(first, second))
        {
            return;
        }

        if (CompareDeclarations(first, second) > 0)
        {
            (first, second) = (second, first);
        }

        var next = groups[first].Next;
        groups[first] = (first, next is not null && CompareDeclarations(next, second) < 0 ? next : second);
        groups[second] = (first, null);
    }

    private Koto FirstDuplicateDeclaration(Koto node)
    {
        while (this.duplicateDeclarations[node].Parent is { } parent && !ReferenceEquals(parent, node))
        {
            node = parent;
        }

        return node;
    }

    // SPEC 23.1.2: the step after the pass's last pairwise check (BindDeclarations' PrepareSpecializations; Index declared every scope),
    // when each group is whole: one problem per later declaration, relating the group's first (Related); the first rests on its earliest
    // later (Cause), so it is derived from that record. Both declarations stay failed, as the pairwise check left them. A pass reaches
    // the step once: VerifyEarlyReads' rerun, asked before the step, is a new pass (RunPass) whose start empties the report, so a group
    // is recorded once it is whole. Numbered (RecordNumbered): a declaration's further
    // Duplicate problem recorded before the step (an inherited name, a reserved or module name, a Semantics name, a written receiver)
    // keeps its own key beside the group's (R7-E2 E2-4b's O-d (b), superseding E2-4's R2.1 B1 (a)). The declarations of the ranks lowest
    // to highest (InRanks).
    private void RecordDuplicateGroups(int lowest, int highest)
    {
        foreach (var node in this.duplicateOrder)
        {
            if (!InRanks(HirTables.Symbol(node), lowest, highest))
            {
                continue;
            }

            var first = this.FirstDuplicateDeclaration(node);
            if (!ReferenceEquals(node, first))
            {
                this.RecordNumbered(node, BindingFailure.Duplicate, [new(ProblemFactKind.Related, this.FactSite(first), 0)]);
            }
            else if (this.duplicateDeclarations[node].Next is { } later)
            {
                this.RecordNumbered(node, BindingFailure.Duplicate, [new(ProblemFactKind.Cause, this.FactSite(later), -1)]);
            }
        }
    }

    // R7-N5 E: the DuplicateDeclarations family's one accessor (DECISIONS BU-220): a declaration's group row, its parent toward the
    // group's first (the first itself at the first) and, at the first, its earliest later declaration; Parent null: absent. Pass: written
    // and read only by the pass's pairwise checks and RecordDuplicateGroups, and read by CheckConformance's guard (FirstDuplicateDeclaration,
    // G1141-B2: a conformance clause's group is whole before ValidateConformances' checks read it, joined by ContractAgreement's
    // VerifyCollisions at completion's end, which drops the verdicts kept before it (O-639 (e) A1b));
    // the library pass writes none (a library Duplicate refuses it: FreezeLibrary). Stored by the recorder's decision (RecordedFact, SetRecordedFact): FailDuplicate fails both declarations
    // first, so a library declaration (a library clause RegisterConformanceDeclaration pairs with a program use) has the pass's entry
    // and keeps its row there.
    private readonly struct DuplicateDeclarationRows(Binding binding)
    {
        internal static ref StampedColumn<(Koto? Parent, Koto? Next), PassCounter> Family(ref NodeColumns columns)
            => ref columns.DuplicateDeclarations;

        internal (Koto? Parent, Koto? Next) this[Koto node]
        {
            get => binding.RecordedFact(node, Family);
            set => binding.SetRecordedFact(node, Family, value);
        }

        // A declaration's first row, its own group, and its listing (duplicateOrder's invariant); one already in a group keeps its row.
        internal void Join(Koto node)
        {
            if (this[node].Parent is null)
            {
                this[node] = (node, null);
                binding.duplicateOrder.Add(node);
            }
        }
    }
}
