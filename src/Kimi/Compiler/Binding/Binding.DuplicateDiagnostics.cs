// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 6.1, 9.1, 23.1.2: the pairwise checks (FailDuplicate: scopes, aliases, conformance registration, signatures, specializations)
    // record each declaration's Duplicate as it joins its group; only failed declarations need this storage. Each group retains its first
    // declaration and its earliest later one, independently of the order in which the pairwise checks find collisions, and
    // CompleteDuplicateGroups gives the records their facts once the pass's last pairwise check has run. A declaration's group row is the
    // DuplicateDeclarations pass family (DuplicateDeclarationRows), and duplicateOrder lists the declarations in the order they joined.
    // CheckConformance's guard reads a conformance clause's group (FirstDuplicateDeclaration, G1141-B2): a later member's conformance is
    // not verified, the group's record being its record; the first's is: a group VerifyCollisions joins after completion (ContractAgreement,
    // O-639 (e) A1b) drops the verdicts completion kept on its later members (DropRefusedVerdicts).
    private readonly DuplicateDeclarationRows duplicateDeclarations;

    // The pass's working order of groups: every declaration FailDuplicate joined to a group, in the order it first joined one, which
    // CompleteDuplicateGroups walks; a library declaration, whose row is the pass's foreign entry's, is walked too. Precedent:
    // PassPart.Nodes (the pass's nodes in binding order, which CountStates walks while reading each node's columns) and
    // PassPart.ForeignFailures (in first-failure order); its reset is the ResetPrerequisites list's (restStore).
    // - Owner: DuplicateDiagnostics.
    // - Reset: ResetPrerequisites' Clear, its capacity kept, so a warm rebind allocates nothing; the rows read absent by the pass stamp,
    //   so both are empty at a pass's start.
    // - Invariant: a declaration is listed iff its row is present; one site writes both (DuplicateDeclarationRows.Join).
    private readonly List<Koto> duplicateOrder = [];

    private static int CompareDeclarations(Koto left, Koto right)
    {
        var requirement = DiagnosticRequirement.Binding(BindingRequirement.Duplicate);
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

    // A later declaration's record: its name, at its declaring syntax, an anonymous function's parameter at its own name (RecordRedeclared's
    // part), related to the group's first.
    private static void ReportDuplicate(Koto node, DiagnosticCollection? store, in BindingProblem problem, Koto first, SourceSpan? parameter)
    {
        var name = node switch
        {
            FunctionKoto function when parameter is { } at => function.Parameters.First(x => x.InternalNameSpan == at).InternalName,
            AliasKoto alias => alias.Name!,
            IsKoto conformance => conformance.Right.ToString(),
            _ => HirTables.Symbol(node)?.Name ?? (node as FunctionKoto)?.Name ?? "declaration",
        };
        node.ReportIn(store, problem.Requirement, problem.Code, evidence: [name], condition: problem.Condition, span: parameter ?? DuplicateSpan(node), relatedSpans: [("declaration", first, DuplicateSpan(first), "first declaration")]);
    }

    // SPEC 9.3, 23.1.2: a declaration that redeclares the active contextual binding `active`, related to the function or accessor whose body
    // has it. No group is joined: that declaration did not fail, so its uses are judged.
    private void RecordRedeclared(Koto node, string name, BindingSymbolKind kind, BindingSymbol active)
    {
        ProblemFact first = new(ProblemFactKind.Related, this.FactSite(active.Scope.Owner), 0);
        _ = kind == BindingSymbolKind.Parameter && node is FunctionKoto function
            ? this.RecordNumbered(node, BindingRequirement.Duplicate, [first, LocatedFact(node, function.Parameters.First(x => x.InternalName == name).InternalNameSpan)])
            : this.RecordNumbered(node, BindingRequirement.Duplicate, [first]);
    }

    private void FailDuplicate(Koto first, Koto second, bool unresolved = false)
    {
        var groups = this.duplicateDeclarations;
        groups.Join(first, unresolved);
        groups.Join(second, unresolved);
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
        groups[first] = groups[first] with { Next = next is not null && CompareDeclarations(next, second) < 0 ? next : second };
        groups[second] = groups[second] with { Parent = first, Next = null };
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
    // when each group is whole: a later declaration's problem relates the group's first (Related); the first's rests on its earliest
    // later (Cause), so it is derived from that record, or shows no other declaration where it has none (a declaration paired with itself:
    // one clause that states a conformance twice, ContractAgreement; a function that repeats a parameter Name, DeclareParameter). A pass reaches the step once: LearnBases' rerun, asked before the step, is a new pass (RunPass) whose start
    // empties the report. The declarations of the ranks lowest to highest (InRanks).
    private void CompleteDuplicateGroups(int lowest, int highest)
    {
        foreach (var node in this.duplicateOrder)
        {
            if (!InRanks(HirTables.Symbol(node), lowest, highest))
            {
                continue;
            }

            var first = this.FirstDuplicateDeclaration(node);
            var (_, next, problem) = this.duplicateDeclarations[node];
            this.report.Complete(
                problem,
                !ReferenceEquals(node, first) ? [new(ProblemFactKind.Related, this.FactSite(first), 0)] : next is null ? [] : [this.Cause(next)]);
        }
    }

    // R7-N5 E: the DuplicateDeclarations family's one accessor (DECISIONS BU-220): a declaration's group row, its parent toward the
    // group's first (the first itself at the first), at the first its earliest later declaration, and its problem; Parent null: absent. Pass: written
    // and read only by the pass's pairwise checks and CompleteDuplicateGroups, and read by CheckConformance's guard (FirstDuplicateDeclaration,
    // G1141-B2: a conformance clause's group is whole before ValidateConformances' checks read it, joined by ContractAgreement's
    // VerifyCollisions at completion's end, which drops the verdicts kept before it (O-639 (e) A1b));
    // the library pass writes none (a library Duplicate refuses it: FreezeLibrary). Stored by the recorder's decision (RecordedFact, SetRecordedFact): Join records the declaration's problem
    // first, so a library declaration (a library clause RegisterConformanceDeclaration pairs with a program use) has the pass's entry
    // and keeps its row there.
    private readonly struct DuplicateDeclarationRows(Binding binding)
    {
        internal static ref StampedColumn<(Koto? Parent, Koto? Next, int Problem), PassCounter> Family(ref NodeColumns columns)
            => ref columns.DuplicateDeclarations;

        internal (Koto? Parent, Koto? Next, int Problem) this[Koto node]
        {
            get => binding.RecordedFact(node, Family);
            set => binding.SetRecordedFact(node, Family, value);
        }

        // A declaration's first row, its own group, with its Duplicate problem and its listing (duplicateOrder's invariant); one already in
        // a group keeps them. The problem relates the declaration itself until the group is whole (CompleteDuplicateGroups), a fact no other Duplicate has:
        // a further one of the declaration (an inherited name, a reserved or module name, a Semantics name, a written receiver) keeps its
        // own key beside it (RecordNumbered; R7-E2 E2-4b's O-d (b)).
        internal void Join(Koto node, bool unresolved)
        {
            if (this[node].Parent is not null)
            {
                binding.Invalidated();
                return;
            }

            ReadOnlySpan<ProblemFact> facts = [new(ProblemFactKind.Related, SourceRef.Of(node), 0)];
            _ = unresolved ? binding.RecordNumberedPending(node, BindingRequirement.Duplicate, facts) : binding.RecordNumbered(node, BindingRequirement.Duplicate, facts);
            this[node] = (node, null, binding.report.Count - 1);
            binding.duplicateOrder.Add(node);
        }
    }
}
