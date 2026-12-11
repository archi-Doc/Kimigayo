// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;

namespace Kimi.Diagnostics;

/// <summary>
/// A recording target of a <see cref="DiagnosticOwner"/>, bound to one module and optionally one document. Lexical and
/// syntax reports are problems whose subject is their span; an analysis reports keyed problems.
/// </summary>
public sealed class DiagnosticCollection
{
    private readonly int module;

    internal DiagnosticCollection(DiagnosticOwner owner, string name, int module, SourceDocument? document = null)
    {
        this.Owner = owner;
        this.Name = name;
        this.module = module;
        this.Document = document;
    }

    /// <summary>Gets the owner.</summary>
    public DiagnosticOwner Owner { get; }

    /// <summary>Gets the name, which also names sources parsed from text through this target.</summary>
    public string Name { get; }

    /// <summary>Gets the document a report without an explicit document belongs to, fixed when the target is created.</summary>
    public SourceDocument? Document { get; }

    /// <summary>Gets the key of the last lexical or syntax Error reported through this target; parser recovery names it as the cause of what it synthesizes.</summary>
    internal DiagnosticKey? LastError { get; private set; }

    /// <summary>Gets a target bound to one document, registering the document in the source table in consumption order.</summary>
    /// <param name="document">The document.</param>
    /// <returns>The bound target.</returns>
    public DiagnosticCollection For(SourceDocument document)
    {
        if (ReferenceEquals(document, this.Document))
        {
            return this;
        }

        var module = this.CurrentModule();
        this.Owner.DocumentSource(document, module);
        return new(this.Owner, this.Name, module, document);
    }

    /// <summary>Registers a document in the source table in consumption order, without creating a target.</summary>
    /// <param name="document">The document.</param>
    public void Register(SourceDocument document)
        => this.SourceOf(document);

    /// <summary>Reports a lexical or syntax problem of this target's module; its subject is its span.</summary>
    /// <param name="range">The span; it must be the default value when no source applies.</param>
    /// <param name="code">The code.</param>
    /// <param name="obj">The first message argument.</param>
    /// <param name="obj2">The second message argument.</param>
    /// <param name="sourceDocument">The source the span belongs to; the target's document by default.</param>
    /// <param name="note">A Note formed from the facts.</param>
    /// <returns><see langword="true"/> when the report is an Error.</returns>
    public bool Add(SourceSpan range, DiagnosticCode code, object? obj = null, object? obj2 = null, SourceDocument? sourceDocument = null, string? note = null)
        => this.AddSyntax(range, code, obj, obj2, sourceDocument, note);

    // SPEC 23.1: a report that breaks its code's definition is a compiler defect, never a diagnostic of the source.
    internal static DiagnosticEntry Validate(SourceSpan range, DiagnosticCode code, object? first, object? second, SourceDocument? document, DiagnosticKey[]? derivedFrom)
    {
        if (DiagnosticEntries.Anomalies.Count != 0)
        {
            throw new DiagnosticContractException(DiagnosticFault.Catalog, DiagnosticEntries.Anomalies[0]);
        }

        if (DiagnosticRequirements.Anomalies.Count != 0)
        {
            throw new DiagnosticContractException(DiagnosticFault.Catalog, DiagnosticRequirements.Anomalies[0]);
        }

        if (code == DiagnosticCode.Template_Kd || !DiagnosticEntries.TryGet(code, out var entry))
        {
            throw new DiagnosticContractException(DiagnosticFault.UnknownCode, code.ToString());
        }

        var count = second is not null ? 2 : first is not null ? 1 : 0;
        if (count != entry.Arity || (second is not null && first is null))
        {
            throw new DiagnosticContractException(DiagnosticFault.InvalidArgument, $"{entry.Name} takes {entry.Arity} arguments, not {count}.");
        }

        if (count > 0)
        {
            entry.ValidateValue(entry.ArgumentSchema[0], first);
        }

        if (count > 1)
        {
            entry.ValidateValue(entry.ArgumentSchema[1], second);
        }

        // Invariant: a problem is derived, reported as PrerequisiteUnavailable_Kd, exactly when it names prerequisites.
        if ((code == DiagnosticCode.PrerequisiteUnavailable_Kd) != (derivedFrom is { Length: > 0 }))
        {
            throw new DiagnosticContractException(DiagnosticFault.InvalidArgument, $"{entry.Name} is derived exactly when it names prerequisites.");
        }

        if (document is null ? range != default : range.Start < 0 || range.Length < 0 || range.Start > document.SourceText.Length - range.Length)
        {
            throw new DiagnosticContractException(DiagnosticFault.InvalidLocation, $"{entry.Name} at {range} in {document?.Path ?? "no source"}.");
        }

        return entry;
    }

    // SPEC 23.1, 23.1.3: a candidate names a catalog kind with that kind's facts, has edits that do not overlap, judges each
    // relevant condition exactly once, and never belongs to a derived record. Edits are ordered by position with insertions at one
    // point joined, and the candidates by kind then first edit, so repeated reports and outputs compare one form.
    internal static DiagnosticRepairFact[] ValidateRepairs(DiagnosticEntry entry, DiagnosticRepairFact[] repairs, bool derived)
    {
        if (RepairKinds.Anomalies.Count != 0)
        {
            throw new DiagnosticContractException(DiagnosticFault.Catalog, RepairKinds.Anomalies[0]);
        }

        if (derived)
        {
            throw new DiagnosticContractException(DiagnosticFault.InvalidArgument, $"{entry.Name} is derived and offers repair candidates.");
        }

        var candidates = new DiagnosticRepairFact[repairs.Length];
        for (var i = 0; i < repairs.Length; i++)
        {
            var repair = repairs[i];
            if (!RepairKinds.TryGet(repair.Kind, out var kind))
            {
                throw new DiagnosticContractException(DiagnosticFault.InvalidArgument, $"{entry.Name} offers a repair of the unknown kind {repair.Kind}.");
            }

            var facts = repair.Facts ?? [];
            if (facts.Length != kind.FactSchema.Length)
            {
                throw new DiagnosticContractException(DiagnosticFault.InvalidArgument, $"{kind.Name} takes {kind.FactSchema.Length} facts, not {facts.Length}.");
            }

            for (var j = 0; j < facts.Length; j++)
            {
                DiagnosticEntry.ValidateValue(kind.Name, kind.FactSchema[j], facts[j]);
            }

            var judged = repair.Verified | repair.Required;
            if ((repair.Verified & repair.Required) != 0 || (judged & ~kind.Relevant) != 0 || (judged | kind.Conditional) != kind.Relevant)
            {
                throw new DiagnosticContractException(DiagnosticFault.InvalidArgument, $"{kind.Name} judges each of its conditions ({kind.Conditions}) exactly once; verified {repair.Verified}, required {repair.Required}.");
            }

            if (repair.Edits is not { Length: > 0 })
            {
                throw new DiagnosticContractException(DiagnosticFault.InvalidArgument, $"{kind.Name} offers a repair without edits.");
            }

            candidates[i] = repair with { Facts = facts.Length == 0 ? null : DiagnosticOwner.Capture(facts), Edits = OrderEdits(kind.Name, repair.Edits) };
        }

        Array.Sort(candidates, static (x, y) =>
        {
            var order = x.Kind.CompareTo(y.Kind);
            order = order != 0 ? order : x.Edits[0].Source.CompareTo(y.Edits[0].Source);
            return order != 0 ? order : x.Edits[0].Start.CompareTo(y.Edits[0].Start);
        });
        return candidates;
    }

    /// <summary>Records excluded syntax of this target's document (SPEC 19.4).</summary>
    /// <param name="range">The excluded syntax.</param>
    /// <param name="directive">The innermost excluding directive.</param>
    internal void RecordExcludedRange(SourceSpan range, SourceSpan directive)
    {
        if (this.Document is { } document)
        {
            this.Owner.RecordExcludedRange(document, range, directive);
        }
    }

    /// <summary>Records a syntax problem with optional related evidence, preserving the parser's recovery cause.</summary>
    /// <param name="range">The primary span.</param>
    /// <param name="code">The diagnostic code.</param>
    /// <param name="obj">The first message argument.</param>
    /// <param name="obj2">The second message argument.</param>
    /// <param name="sourceDocument">The source; the target's document by default.</param>
    /// <param name="note">A Note formed from the facts.</param>
    /// <param name="related">Locations obtained through <see cref="Relate"/>.</param>
    /// <param name="repairs">The repair candidates the report offers (SPEC 23.1.3), with edits located by <see cref="Edit"/>.</param>
    /// <returns>Whether the report is an Error.</returns>
    internal bool AddSyntax(SourceSpan range, DiagnosticCode code, object? obj = null, object? obj2 = null, SourceDocument? sourceDocument = null, string? note = null, DiagnosticRelatedFact[]? related = null, DiagnosticRepairFact[]? repairs = null)
    {
        sourceDocument ??= this.Document;
        var source = this.SourceOf(sourceDocument);
        var length = sourceDocument is null ? -1 : range.Length;

        // A syntax problem is its token, code and expectation: two expectations at one token are two problems.
        var context = obj is null ? null : obj2 is null ? obj.ToString() : string.Concat(obj.ToString(), "\u001f", obj2.ToString());
        var key = new DiagnosticKey(default, source, range.Start, length, DiagnosticRequirement.Syntax, 0, context);
        var isError = this.Report(DiagnosticPartition.Syntax, key, range, code, obj, obj2, note, null, sourceDocument, related: related, repairs: repairs);
        if (isError)
        {
            this.LastError = key;
        }

        return isError;
    }

    /// <summary>Records that a form of syntax is expected, missing or not permitted at a span (docs/dev/DIAGNOSTICS.md §4.4). The
    /// form is the requirement of the check; its phrase comes from the requirement table, so the recorder supplies no
    /// text beyond the token it found. The report becomes <see cref="LastError"/>, which the parser's recovery rests on.</summary>
    /// <param name="range">The found token, the insertion point of the missing form, or the misplaced syntax.</param>
    /// <param name="code"><c>ExpectedSyntax_Kd</c>, <c>MissingSyntax_Kd</c> or <c>MisplacedSyntax_Kd</c>.</param>
    /// <param name="form">The form.</param>
    /// <param name="found">The text of the token found where the form was expected; <see langword="null"/> for the other codes.</param>
    /// <param name="document">The source; the target's document by default.</param>
    /// <param name="related">Locations obtained through <see cref="Relate"/>, such as the opening delimiter of a missing closer.</param>
    /// <param name="repairs">The repair candidates the report offers (SPEC 23.1.3), such as the missing closer at its insertion point.</param>
    /// <returns>The key of the check.</returns>
    internal DiagnosticKey ReportSyntax(SourceSpan range, DiagnosticCode code, SyntaxForm form, string? found, SourceDocument? document = null, DiagnosticRelatedFact[]? related = null, DiagnosticRepairFact[]? repairs = null)
    {
        document ??= this.Document;
        var requirement = DiagnosticRequirement.SyntaxOf(form);
        var key = new DiagnosticKey(default, this.SourceOf(document), range.Start, document is null ? -1 : range.Length, requirement);
        this.Report(DiagnosticPartition.Syntax, key, range, code, requirement, found, null, null, document, related: related, repairs: repairs);
        this.LastError = key;
        return key;
    }

    /// <summary>Records a syntax check whose decision depends on an earlier lexical or syntax failure.</summary>
    /// <param name="range">The check's source boundary.</param>
    /// <param name="condition">The syntax expected at that boundary.</param>
    /// <param name="cause">The failed prerequisite.</param>
    /// <param name="document">The source being recovered.</param>
    internal void AddDependentSyntax(SourceSpan range, string condition, DiagnosticKey cause, SourceDocument document)
    {
        var key = new DiagnosticKey(default, this.SourceOf(document), range.Start, range.Length, DiagnosticRequirement.Syntax, 0, condition);
        this.Report(DiagnosticPartition.Syntax, key, range, DiagnosticCode.PrerequisiteUnavailable_Kd, null, null, null, [cause], document);
        this.LastError = key;
    }

    /// <summary>Makes the lexical Error that rejected a token of this target's document the cause of the parser's recovery, without
    /// reporting the token again (SPEC 23.1.2).</summary>
    /// <param name="range">The rejected token's span, or the insertion point of a missing form.</param>
    /// <param name="requirement">The form whose Error is recalled; any syntax Error at the range by default.</param>
    /// <returns><see langword="true"/> when such an Error was recorded; it is then <see cref="LastError"/>.</returns>
    internal bool RecallError(SourceSpan range, DiagnosticRequirement? requirement = null)
    {
        if (this.Document is null || this.Owner.SyntaxErrorAt(this.CurrentModule(), this.SourceOf(this.Document), range, requirement) is not { } key)
        {
            return false;
        }

        this.LastError = key;
        return true;
    }

    /// <summary>Records a problem whose location is its subject (docs/dev/DIAGNOSTICS.md §4.1): a code without facts at a span, such as a
    /// later phase's location-only <c>Unsupported_Kd</c> (§2 rule 3) or <c>InternalInvariant_Kd</c>, so the reports of two nodes at one
    /// location, such as the siblings a transformation synthesizes with its span, are one problem.</summary>
    /// <param name="requirement">The requirement.</param>
    /// <param name="range">The location.</param>
    /// <param name="code">The code, which takes no message argument.</param>
    /// <param name="document">The location's document; the target's document by default.</param>
    /// <returns><see langword="true"/> when the report is an Error.</returns>
    internal bool ReportLocation(DiagnosticRequirement requirement, SourceSpan range, DiagnosticCode code, SourceDocument? document)
        => this.Report(requirement.Partition, this.LocationKey(requirement, range, document), range, code, null, null, null, null, document);

    /// <summary>Gets the key of a problem whose location is its subject, as <see cref="ReportLocation"/> records it, such as a derived
    /// problem's prerequisite.</summary>
    /// <param name="requirement">The requirement.</param>
    /// <param name="range">The location.</param>
    /// <param name="document">The location's document; the target's document by default.</param>
    /// <returns>The key.</returns>
    internal DiagnosticKey LocationKey(DiagnosticRequirement requirement, SourceSpan range, SourceDocument? document)
    {
        document ??= this.Document;
        return new(default, this.SourceOf(document), range.Start, document is null ? -1 : range.Length, requirement);
    }

    /// <summary>Gets the key of a check whose subject is a syntax node, read as a table reads it: a syntax requirement's subject is its
    /// location, since the parser records before any numbering (docs/dev/DIAGNOSTICS.md §4.1); an analysis subject was numbered by its
    /// recorder, and one without an id is a broken contract, never keyed by its location or numbered here.</summary>
    /// <param name="node">The subject's reference (<see cref="SourceRef.Written"/>).</param>
    /// <param name="span">The subject's span.</param>
    /// <param name="document">The node's document.</param>
    /// <param name="requirement">The requirement.</param>
    /// <param name="condition">The condition within the requirement.</param>
    /// <returns>The key.</returns>
    internal DiagnosticKey KeyOf(SourceRef node, SourceSpan span, SourceDocument? document, DiagnosticRequirement requirement, ushort condition = 0)
    {
        if (requirement.Partition == DiagnosticPartition.Syntax)
        {
            node = default;
        }
        else if (node.Id <= 0)
        {
            throw new InvalidOperationException($"A {DiagnosticRequirements.NameOf(requirement)} check's subject is a node its recorder did not number (InternalInvariant; DECISIONS R7-M<e5d>).");
        }

        document ??= this.Document;
        return new(node, this.SourceOf(document), span.Start, document is null ? -1 : span.Length, requirement, condition);
    }

    /// <summary>Reports one problem.</summary>
    /// <param name="partition">The partition of the requirement's phase.</param>
    /// <param name="key">The check key.</param>
    /// <param name="range">The primary span.</param>
    /// <param name="code">The code; <c>PrerequisiteUnavailable_Kd</c> exactly when <paramref name="derivedFrom"/> is not empty.</param>
    /// <param name="first">The first message argument.</param>
    /// <param name="second">The second message argument.</param>
    /// <param name="note">A Note formed from the facts.</param>
    /// <param name="derivedFrom">The unmet prerequisites.</param>
    /// <param name="document">The source the span belongs to; the target's document by default.</param>
    /// <param name="evidence">The code's evidence facts, all of them in catalog order, or <see langword="null"/> for none.</param>
    /// <param name="related">Locations related to the problem, located by <see cref="Relate"/>.</param>
    /// <param name="repairs">The repair candidates the report offers (SPEC 23.1.3), with edits located by <see cref="Edit"/>; <see langword="null"/> or empty for none.</param>
    /// <returns><see langword="true"/> when the report is an Error.</returns>
    internal bool Report(DiagnosticPartition partition, in DiagnosticKey key, SourceSpan range, DiagnosticCode code, object? first, object? second, string? note, DiagnosticKey[]? derivedFrom, SourceDocument? document, object?[]? evidence = null, DiagnosticRelatedFact[]? related = null, DiagnosticRepairFact[]? repairs = null)
    {
        document ??= this.Document;
        var entry = Validate(range, code, first, second, document, derivedFrom);
        if (evidence is not null && (Array.IndexOf(evidence, null) >= 0 || entry.EvidenceAlternative(evidence) < 0))
        {
            // A single alternative of the right arity names the fact whose kind is wrong.
            if (entry.EvidenceAlternatives.Length == 1 && evidence.Length == entry.EvidenceSchema.Length && Array.IndexOf(evidence, null) < 0)
            {
                for (var i = 0; i < evidence.Length; i++)
                {
                    entry.ValidateValue(entry.EvidenceSchema[i], evidence[i]);
                }
            }

            throw new DiagnosticContractException(DiagnosticFault.InvalidArgument, $"{entry.Name} takes all evidence facts of one alternative or none.");
        }

        var module = this.CurrentModule();
        var source = this.SourceOf(document);
        var isError = entry.Severity == DiagnosticSeverity.Error;
        var length = document is null ? -1 : range.Length;
        var causes = derivedFrom is { Length: > 0 } ? derivedFrom.Distinct().ToArray() : null;
        var capturedRelated = related is null ? null : DiagnosticOwner.OrderRelated(related.Distinct().ToArray());
        var candidates = repairs is { Length: > 0 } ? ValidateRepairs(entry, repairs, causes is not null) : null;
        this.Owner.Record(partition, module, new(code, key, source, range.Start, length, DiagnosticOwner.Capture(first), DiagnosticOwner.Capture(second), note, causes, DiagnosticOwner.Capture(evidence), capturedRelated, candidates), isError);
        return isError;
    }

    /// <summary>Locates one edit of a repair candidate in a recorded input (SPEC 23.1.3): a source whose immutable text the check
    /// read, never a built-in or generated source.</summary>
    /// <param name="span">The replaced span; an empty span is an insertion point.</param>
    /// <param name="text">The replacement text; empty for a deletion.</param>
    /// <param name="document">The span's source; the target's document by default.</param>
    /// <returns>The edit.</returns>
    internal DiagnosticEditFact Edit(SourceSpan span, string text, SourceDocument? document = null)
    {
        document ??= this.Document;
        if (document is null || span.Start < 0 || span.Length < 0 || span.Start > document.SourceText.Length - span.Length)
        {
            throw new DiagnosticContractException(DiagnosticFault.InvalidLocation, $"Repair edit at {span} in {document?.Path ?? "no source"}.");
        }

        if (document.Path.StartsWith(Checking.SourceIdentity.BuiltInPrefix, StringComparison.Ordinal))
        {
            throw new DiagnosticContractException(DiagnosticFault.InvalidLocation, $"Repair edit in the built-in source {document.Path}; edits reach recorded inputs only.");
        }

        if (text is null)
        {
            throw new DiagnosticContractException(DiagnosticFault.InvalidArgument, "A repair edit needs its replacement text.");
        }

        return new(this.SourceOf(document), span.Start, span.Length, text);
    }

    /// <summary>Locates a related location in the source table.</summary>
    /// <param name="role">The role, such as <c>candidate</c>.</param>
    /// <param name="span">The span.</param>
    /// <param name="document">The span's source, or <see langword="null"/> for a location outside every source.</param>
    /// <param name="label">A short description of the location.</param>
    /// <returns>The related location.</returns>
    internal DiagnosticRelatedFact Relate(string role, SourceSpan span, SourceDocument? document, string? label)
    {
        if (document is null ? span != default : span.Start < 0 || span.Length < 0 || span.Start > document.SourceText.Length - span.Length)
        {
            throw new DiagnosticContractException(DiagnosticFault.InvalidLocation, $"Related {role} at {span} in {document?.Path ?? "no source"}.");
        }

        if (string.IsNullOrWhiteSpace(role))
        {
            throw new DiagnosticContractException(DiagnosticFault.InvalidArgument, "A related location needs a role.");
        }

        return new(role, this.SourceOf(document), document is null ? 0 : span.Start, document is null ? -1 : span.Length, label);
    }

    internal bool HasSameTarget(DiagnosticCollection other)
        => ReferenceEquals(this.Owner, other.Owner) && this.CurrentModule() == other.CurrentModule();

    internal int CurrentModule()
        => this.module >= 0 ? this.module : this.Owner.UnattributedModule();

    private static DiagnosticEditFact[] OrderEdits(string kind, DiagnosticEditFact[] edits)
    {
        var ordered = (DiagnosticEditFact[])edits.Clone();
        Array.Sort(ordered, static (x, y) =>
        {
            var order = x.Source.CompareTo(y.Source);
            order = order != 0 ? order : x.Start.CompareTo(y.Start);
            return order != 0 ? order : x.Length.CompareTo(y.Length);
        });

        var count = 0;
        for (var i = 0; i < ordered.Length; i++)
        {
            var edit = ordered[i];
            if (count > 0 && ordered[count - 1] is var previous && previous.Source == edit.Source)
            {
                if (previous.Length == 0 && edit.Length == 0 && previous.Start == edit.Start)
                {
                    ordered[count - 1] = previous with { Text = previous.Text + edit.Text };
                    continue;
                }

                if (previous.Start + previous.Length > edit.Start)
                {
                    throw new DiagnosticContractException(DiagnosticFault.InvalidLocation, $"{kind} has overlapping edits at {previous.Start}+{previous.Length} and {edit.Start}+{edit.Length}.");
                }
            }

            ordered[count++] = edit;
        }

        return count == ordered.Length ? ordered : ordered[..count];
    }

    private int SourceOf(SourceDocument? document)
        => document is null ? -1 : this.Owner.DocumentSource(document, this.CurrentModule());
}
