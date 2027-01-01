// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Documentation;

namespace Kimi.Checking;

#pragma warning disable SA1402, SA1600, SA1649 // The internal, detached Hover vocabulary is kept together.

// Arrays are created and owned by the projection. No compiler node or declaration identity crosses this boundary.
internal sealed record HoverOrigin(string Project, string Source, SourceSpan Name, string? LogicalName = null);

internal sealed record HoverDocumentation(
    SourceDocument Source,
    SourceSpan Span,
    int Indent,
    string Project,
    string? LogicalName,
    string? ModId,
    int AdditionOrder,
    SourceSpan DeclarationSpan,
    DocumentationMarkdownParameter[] Parameters,
    HoverPlacement? Placement = null)
{
    internal string SourcePath => this.Source.Path;

    // The comment as it is written, its markers included.
    internal ReadOnlySpan<char> Written => this.Source.AsSpan().Slice(this.Span.Start, this.Span.Length);

    // The comment's text without its markers, made at each call.
    internal string Text() => DocumentationComment.Extract(this.Source, this.Span, this.Indent).Text;
}

// What a declaration is to others: a Contract's requirement, a virtual function's slot, or what fills one.
internal enum HoverRole : byte
{
    None,
    Requirement,
    Virtual,
    Override,
}

internal sealed record HoverDeclaration(
    string Kind,
    string Owner,
    string Header,
    HoverOrigin[] Origins,
    HoverDocumentation[] Documentation,
    string? DocumentationNotice = null,
    string? Parameter = null,
    HoverDetails? Facts = null,
    bool ImplementationNote = false,
    HoverKey? Identity = null,
    HoverRole Role = HoverRole.None)
{
    internal string? Details => this.Facts?.Text;
}

// The records below are facts with the one text that shows them, formed once from the other fields (HoverText) when the builder makes the
// record, so a limit that the text passes ends the projection there.

// What a declaration leaves to Binding, beside its header. Note: text that nobody reads in parts: a Property's accessors, the Constraints on
// a parameter, an operation's explanation, a variable's declared Type.
internal sealed record HoverDetails(string? Note = null, HoverSlot? Slot = null, string? ImplicitResult = null, HoverInference[]? Inferred = null)
{
    internal string Text { get; } = HoverText.Details(Note, Slot, ImplicitResult, Inferred ?? []);
}

// The slot that a virtual function declares or an override fills (no Name: Binding found none), and the state of the function's checks.
internal sealed record HoverSlot(bool IsOverride, string? Name, string Binding, string Ownership);

internal sealed record HoverInference(string Contract, string Name, string Type, string Source);

// What a call selected; a virtual function named without a call has no Result.
internal sealed record HoverCall(string? Result, string[] StaticArguments, HoverDispatch? Dispatch = null)
{
    internal string Text { get; } = HoverText.Call(Result, StaticArguments, Dispatch);
}

// BaseLookup and Erasure are ready lines: nobody reads their parts.
internal sealed record HoverDispatch(string Slot, bool IsDirect = false, string? BaseLookup = null, string? Implementation = null, HoverReceiver? Receiver = null, string? Erasure = null);

internal sealed record HoverReceiver(string Source, string Target, string Compatibility);

// The bound that holds where a call is written: of a slot, a requirement or a Callable (Role), with every ground.
internal sealed record HoverBound(string Call, string Role, string Of, bool IsConfined, HoverEvidence[] Evidence)
{
    internal string Text { get; } = HoverText.Bound(Call, Role, Of, IsConfined, Evidence);
}

// Premise: none for a virtual slot's own guarantee. Where: the declaration that states it. Place: the `effect` item.
internal sealed record HoverEvidence(string DeclaredBy, string? Premise, string Where, HoverOrigin? Place);

// CopyType, Semantics and TypeIdentity are a Type's full text, its outer Semantics and its key; a variable has its Semantics in Variable.
internal sealed record HoverInfo(
    HoverDeclaration[] Declarations,
    string? CopyType = null,
    ConstraintProof? Copy = null,
    string? Semantics = null,
    HoverCall? Call = null,
    HoverBound? Bound = null,
    HoverKey? TypeIdentity = null,
    HoverVariable? Variable = null)
{
    internal string? Use => this.Call?.Text ?? (this.Semantics is { } semantics ? "Type: " + this.CopyType + "\nSemantics: " + semantics : null);

    internal string? Effects => this.Bound?.Text;

    internal string? CopyText => this.Copy switch { null => null, ConstraintProof.Proven => "Yes", ConstraintProof.Refuted => "No", ConstraintProof.Unknown => "Unknown", _ => "Error" };
}

internal sealed record HoverVariable(HoverDeclaration Declaration, string Semantics, string? Referent, string Target);

/// <summary>A detached structural identity DAG. Equal hashes or equal presentation never replace exact comparison.</summary>
internal sealed record HoverKey(string Value, HoverKey[] Parts)
{
    internal static readonly HoverKey Missing = new("missing", []);
}

internal readonly record struct HoverEntry(SourceSpan Span, HoverInfo Info);

/// <summary>One own-project source's immutable token index, also usable before the editor opens the source.</summary>
internal sealed class HoverDocument(SourceDocument source, HoverEntry[] entries)
{
    internal SourceDocument Source { get; } = source;

    internal ReadOnlySpan<HoverEntry> Entries => entries;

    internal int Find(int offset)
    {
        var low = 0;
        var high = entries.Length - 1;
        while (low <= high)
        {
            var middle = low + ((high - low) >> 1);
            var span = entries[middle].Span;
            if (offset < span.Start)
            {
                high = middle - 1;
            }
            else if (offset >= span.End)
            {
                low = middle + 1;
            }
            else
            {
                return middle;
            }
        }

        return -1;
    }
}
