// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The role of a Related fact at an earlier function that has a Signature in common with the later one only once defaulted parameters are
    // omitted (SPEC 9.1); 1 and 2 are a reused Origin name's (RecordReusedName).
    private const int DefaultsOmitted = 3;

    // SPEC 6.1, 9.1, 23.1.2: the pairwise checks (FailDuplicate: scopes, aliases, conformance registration, signatures, specializations)
    // record each declaration's Duplicate as its first pair is found; only failed declarations need this storage. Each check gives every pair
    // that it finds, and a declaration keeps the earliest earlier one and the earliest later one that it was paired with, so the order in
    // which the checks find the pairs decides nothing, and no declaration is related to one that it does not collide with (PLAN G3986);
    // CompleteDuplicateGroups gives the records their facts once the pass's last pairwise check has run. A declaration's row is the
    // DuplicateDeclarations pass family (DuplicateDeclarationRows), and duplicateOrder lists the declarations in the order they joined.
    // CheckConformance's guard reads a conformance clause's row (IsLaterDuplicate, G1141-B2): the conformance of a clause with an earlier one
    // is not verified, its Duplicate being its record; any other's is: the pairs VerifyCollisions finds after completion (ContractAgreement,
    // O-639 (e) A1b) drop the verdicts completion kept on the later clauses (DropRefusedVerdicts).
    private readonly DuplicateDeclarationRows duplicateDeclarations;

    // The pass's working order of duplicates: every declaration of a pair FailDuplicate was given, in the order it first was in one, which
    // CompleteDuplicateGroups walks; a library declaration, whose row is the pass's foreign entry's, is walked too. Precedent:
    // PassPart.Nodes (the pass's nodes in binding order, which CountStates walks while reading each node's columns) and
    // PassPart.ForeignFailures (in first-failure order); its reset is the ResetPrerequisites list's (restStore).
    // - Owner: DuplicateDiagnostics.
    // - Reset: ResetPrerequisites' Clear, its capacity kept, so a warm rebind allocates nothing; the rows read absent by the pass stamp,
    //   so both are empty at a pass's start.
    // - Invariant: a declaration is listed iff its row is present; one site writes both (DuplicateDeclarationRows.Join).
    private readonly List<Koto> duplicateOrder = [];

    private static SourceSpan DuplicateSpan(Koto node) => node switch
    {
        VariableKoto variable => variable.NameKoto.Span,
        FunctionKoto function when function.SignatureSpan.Length != 0 => function.SignatureSpan,
        AliasKoto alias => alias.NameSpan,
        _ => node.Span,
    };

    // A later declaration's record: its name, at its declaring syntax, an anonymous function's parameter at its own name (RecordRedeclared's
    // part) and a Function Type's input at its own (RepeatsInputName), related to the earliest declaration it collides with (`role`, its Related fact's).
    private static void ReportDuplicate(Koto node, DiagnosticCollection? store, in BindingProblem problem, Koto first, long role, SourceSpan? parameter)
    {
        var name = node switch
        {
            FunctionKoto function when parameter is { } at => function.Parameters.First(x => x.InternalNameSpan == at).InternalName,
            FunctionTypeKoto signature => signature.InputNames!.First(x => x.Span == parameter).Name!,
            AliasKoto alias => alias.Name!,
            IsKoto conformance => conformance.Right.ToString(),
            _ => HirTables.Symbol(node)?.Name ?? (node as FunctionKoto)?.Name ?? "declaration",
        };
        var note = role == DefaultsOmitted ? $"'{name}' and an earlier '{name}' have the same Signature once defaulted parameters are omitted (SPEC 9.1)" : null;
        node.ReportIn(store, problem.Requirement, problem.Code, note: note, evidence: [name], condition: problem.Condition, span: parameter ?? DuplicateSpan(node), relatedSpans: [("declaration", first, DuplicateSpan(first), "first declaration")]);
    }

    // SPEC 9.3, 23.1.2: a declaration that redeclares the active contextual binding `active`, related to the function or accessor whose body
    // has it. No pair is joined: that declaration did not fail, so its uses are judged.
    private void RecordRedeclared(Koto node, string name, BindingSymbolKind kind, BindingSymbol active)
    {
        ProblemFact first = new(ProblemFactKind.Related, this.FactSite(active.Scope.Owner), 0);
        _ = kind == BindingSymbolKind.Parameter && node is FunctionKoto function
            ? this.RecordNumbered(node, BindingRequirement.Duplicate, [first, LocatedFact(node, function.Parameters.First(x => x.InternalName == name).InternalNameSpan)])
            : this.RecordNumbered(node, BindingRequirement.Duplicate, [first]);
    }

    // The library's declarations stand before every other, in the library's own order, so what is wrong with a pair is reported in the program;
    // any other stands by its source, position and length, as the store that its records go to keys it (StoreOf).
    private int CompareDeclarations(Koto left, Koto right)
    {
        return At(left).CompareTo(At(right));

        (int Source, int Start, int Length) At(Koto node)
        {
            if (SourceRef.Written(node) is { IsLibrary: true } library)
            {
                return (-1, library.Id, 0);
            }

            var key = node.KeyIn(this.compilation.StoreOf(node), DiagnosticRequirement.Binding(BindingRequirement.Duplicate));
            return (key.Source < 0 ? int.MaxValue : key.Source, key.Start, key.Length);
        }
    }

    // Two declarations that collide, in either order: each keeps the other where it is its earliest so far, the later one with its `role`.
    private void FailDuplicate(Koto first, Koto second, bool unresolved = false, int role = 0)
    {
        var rows = this.duplicateDeclarations;
        rows.Join(first, unresolved);
        rows.Join(second, unresolved);
        if (this.CompareDeclarations(first, second) > 0)
        {
            (first, second) = (second, first);
        }

        if (!ReferenceEquals(first, second) && (rows[first].Next is not { } next || this.CompareDeclarations(second, next) < 0))
        {
            rows[first] = rows[first] with { Next = second };
        }

        if (this.CompareDeclarations(first, rows[second].Parent!) < 0)
        {
            rows[second] = rows[second] with { Parent = first, Role = role };
        }
    }

    // Whether a declaration collides with an earlier one, so its Duplicate is reported; an earlier one's is derived from it.
    private bool IsLaterDuplicate(Koto node) => this.duplicateDeclarations[node].Parent is { } parent && !ReferenceEquals(parent, node);

    // Whether a declaration is one of a pair, the earlier one too, or repeats an inherited Name or a contextual binding, which join no pair.
    private bool IsDuplicate(Koto node)
        => HirTables.State(node) == BindingState.Invalid && (this.duplicateDeclarations[node].Parent is not null || this.RecordedFailure(node) == BindingRequirement.Duplicate);

    // As IsDuplicate, without the earlier one of the pair: what is left of a group is the functions that the Duplicates do not concern, each once.
    private bool RepeatsAnother(Koto node) => this.IsDuplicate(node) && !ReferenceEquals(this.duplicateDeclarations[node].Parent, node);

    // SPEC 23.1.2: the step after the pass's last pairwise check (BindDeclarations' PrepareSpecializations; Index declared every scope),
    // when every pair is known: a later declaration's problem relates the earliest it collides with (Related); one that collides with later
    // declarations alone rests on the earliest of them (Cause), so it is derived from that record, or shows no other declaration where it
    // has none (a declaration paired with itself: one clause that states a conformance twice, ContractAgreement; a function that repeats a
    // parameter Name, DeclareParameter). The declarations of the ranks lowest to highest (InRanks).
    private void CompleteDuplicateGroups(int lowest, int highest)
    {
        foreach (var node in this.duplicateOrder)
        {
            if (!InRanks(HirTables.Symbol(node), lowest, highest))
            {
                continue;
            }

            var (earlier, next, problem, role) = this.duplicateDeclarations[node];
            this.report.Complete(
                problem,
                this.IsLaterDuplicate(node) ? [new(ProblemFactKind.Related, this.FactSite(earlier!), role)] : next is null ? [] : [this.Cause(next)]);
        }
    }

    // R7-N5 E: the DuplicateDeclarations family's one accessor (DECISIONS BU-220): a declaration's row, its Parent the earliest earlier
    // declaration that it collides with (itself where it has none), its Next the earliest later one, its problem and its Parent's role;
    // Parent null: absent. Pass: written and read only by the pass's pairwise checks and CompleteDuplicateGroups, and read by
    // CheckConformance's guard (IsLaterDuplicate, G1141-B2: a conformance clause's pairs are all known before ValidateConformances' checks
    // read them, given by ContractAgreement's VerifyCollisions at completion's end, which drops the verdicts kept before it (O-639 (e)
    // A1b)); the library pass writes none (a library Duplicate refuses it: FreezeLibrary). Stored by the recorder's decision (RecordedFact,
    // SetRecordedFact): Join records the declaration's problem first, so a library declaration (a library clause
    // RegisterConformanceDeclaration pairs with a program use) has the pass's entry and keeps its row there.
    private readonly struct DuplicateDeclarationRows(Binding binding)
    {
        internal static ref StampedColumn<(Koto? Parent, Koto? Next, int Problem, int Role), PassCounter> Family(ref NodeColumns columns)
            => ref columns.DuplicateDeclarations;

        internal (Koto? Parent, Koto? Next, int Problem, int Role) this[Koto node]
        {
            get => binding.RecordedFact(node, Family);
            set => binding.SetRecordedFact(node, Family, value);
        }

        // A declaration's first row, itself, with its Duplicate problem and its listing (duplicateOrder's invariant); one that has a row
        // keeps them. The problem relates the declaration itself until every pair is known (CompleteDuplicateGroups), a fact no other Duplicate has:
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
            this[node] = (node, null, binding.report.Count - 1, 0);
            binding.duplicateOrder.Add(node);
        }
    }
}
