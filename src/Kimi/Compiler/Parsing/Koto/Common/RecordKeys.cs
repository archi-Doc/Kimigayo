// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the walk over the record keys one node holds (each the key of a syntax-partition record that a later check of the node rests
// on), shared by both moves of a node's diagnostic owner: relocation and root provenance replacement (Koto.Relocation.cs).
// Input: one node's rows (Koto.ForEachRecordKey) and one move's transfers by donor owner. Output: a collecting walk includes each key
// in its donor owner's transfer; a carrying walk re-keys each key through that transfer and records the node's recovery in the target.
// Invariants: each row is `this.Key = keys.Key(this.Key)` or a held off-tree node's ForEachRecordKey, never a Walk; a node without keys
// reads no diagnostic collection and makes no transfer; a move makes at most one transfer per donor owner, and none where donor and
// destination share a target. Must not read a key's meaning, move a context or walk children (ChildSlots walks; this lists keys).

using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>
/// The one walk over the record keys of a node: a move collects them into its transfers, copies the transfers, then carries them. A
/// node lists its keys once (<see cref="Koto.ForEachRecordKey"/>), writing each back as <c>this.Key = keys.Key(this.Key)</c>; the
/// recovery that a context records for any node is the walk's own row.
/// </summary>
internal ref struct RecordKeys
{
    private readonly CodeContext? destination;
    private readonly CodeContext? target;
    private Dictionary<DiagnosticOwner, DiagnosticOwner.SyntaxTransfer>? transfers;
    private CodeContext? donor;
    private DiagnosticOwner.SyntaxTransfer? transfer;
    private bool resolved;

    /// <summary>Initializes a new instance of the <see cref="RecordKeys"/> struct: a collecting walk, which includes each key in its
    /// donor owner's transfer to a destination.</summary>
    /// <param name="destination">The context the move attaches the node to.</param>
    /// <param name="transfers">The move's transfers by donor owner, or null until the walk makes the first one.</param>
    internal RecordKeys(CodeContext destination, Dictionary<DiagnosticOwner, DiagnosticOwner.SyntaxTransfer>? transfers)
    {
        this.destination = destination;
        this.transfers = transfers;
    }

    /// <summary>Initializes a new instance of the <see cref="RecordKeys"/> struct: a carrying walk, which re-keys each key through its
    /// copied transfer and records the node's recovery in the target.</summary>
    /// <param name="transfers">The move's copied transfers by donor owner, or null when it made none.</param>
    /// <param name="target">The context the node takes.</param>
    internal RecordKeys(Dictionary<DiagnosticOwner, DiagnosticOwner.SyntaxTransfer>? transfers, CodeContext target)
    {
        this.transfers = transfers;
        this.target = target;
    }

    /// <summary>Gets the move's transfers by donor owner, or null while it made none.</summary>
    internal readonly Dictionary<DiagnosticOwner, DiagnosticOwner.SyntaxTransfer>? Transfers => this.transfers;

    /// <summary>Walks the keys of one node, before the move gives it another context.</summary>
    /// <param name="node">The node.</param>
    internal void Walk(Koto node)
    {
        var context = node.CodeContext;
        this.donor = context;
        this.transfer = null;
        this.resolved = false;
        var recovery = this.Key(context.RecoveryCause(node));
        node.ForEachRecordKey(ref this);
        if (recovery is { } key && this.target is { } target)
        {
            target.RecordRecovery(node, key, context.BreaksList(node));
        }
    }

    /// <summary>Walks one key.</summary>
    /// <param name="key">The key the row holds, or null.</param>
    /// <returns>The key the row holds after the walk.</returns>
    internal DiagnosticKey? Key(DiagnosticKey? key)
    {
        if (key is not { } met)
        {
            return null;
        }

        if (!this.resolved)
        {
            this.resolved = true;
            this.transfer = this.Resolve();
        }

        if (this.destination is not null)
        {
            this.transfer?.Include(met);
            return met;
        }

        return this.transfer is { } carried ? carried.Key(met) : met;
    }

    // The donor owner's transfer, resolved on the walk's first key, so a node without keys reads no collection (a detached library
    // context has none). A carry finds the transfer its collect made for the same donor and target.
    private DiagnosticOwner.SyntaxTransfer? Resolve()
    {
        if (this.destination is null && this.transfers is null)
        {
            return null;
        }

        var source = this.donor!.DiagnosticCollection;
        var receiver = (this.destination ?? this.target!).DiagnosticCollection;
        if (source.HasSameTarget(receiver))
        {
            return null;
        }

        if (this.destination is null)
        {
            return this.transfers![source.Owner];
        }

        this.transfers ??= new(ReferenceEqualityComparer.Instance);
        if (!this.transfers.TryGetValue(source.Owner, out var made))
        {
            made = new(source.Owner, receiver);
            this.transfers.Add(source.Owner, made);
        }

        return made;
    }
}
