// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the value identity of a syntax location across compiler phases.
// Input: a module's numbered node. Output: its module ordinal and SyntaxId.
// The default names no node; later phases use this pair when referring to syntax.
// Must not carry syntax structure or semantic state.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

/// <summary>A syntax node as a value: the ordinal of the module whose <see cref="SyntaxTable"/> numbers it and its
/// <see cref="Koto.SyntaxId"/> there. MIR and the records made from it name syntax only through it; the default names no node.</summary>
/// <param name="Module">The module ordinal (<see cref="SyntaxTable.Module"/>).</param>
/// <param name="Id">The node's id in that module; 0 is no node.</param>
internal readonly record struct SourceRef(ushort Module, int Id)
{
    /// <summary>Gets a value indicating whether the node is the Kimi library's (<see cref="SyntaxTable.LibraryModule"/>).</summary>
    internal bool IsLibrary => this.Module == SyntaxTable.LibraryModule;

    /// <summary>Orders two subjects (DIAGNOSTICS rule 6; DECISIONS R5-M171): by module, then by id, the syntax table's pre-order of parsed
    /// nodes, after which nodes outside the tree (Binding's synthesized ones) follow in creation order.</summary>
    /// <param name="x">The first subject.</param>
    /// <param name="y">The second subject.</param>
    /// <returns>Their order.</returns>
    internal static int Order(SourceRef x, SourceRef y) => x.Module != y.Module ? x.Module - y.Module : x.Id.CompareTo(y.Id);

    /// <summary>Orders two uses of a limit (DECISIONS R5-M171; PLAN G651 U2b R6): an after-run body site's own subject, a fallback, after
    /// every use subject, then <see cref="Order"/>.</summary>
    /// <param name="x">The first use: whether it is a fallback, and its subject.</param>
    /// <param name="y">The second use.</param>
    /// <returns>Their order.</returns>
    internal static int UseOrder((bool Fallback, SourceRef Subject) x, (bool Fallback, SourceRef Subject) y)
        => x.Fallback != y.Fallback ? (x.Fallback ? 1 : -1) : Order(x.Subject, y.Subject);

    /// <summary>Gets the reference of a node without numbering it, as a table's read does: no semantic write reached a node without an id, so
    /// no table has it.</summary>
    /// <param name="node">The node, or null for none.</param>
    /// <returns>Its module ordinal and id, or the default.</returns>
    internal static SourceRef Written(Koto? node) => node?.SyntaxOwner is { } table ? new(table.Module, node.SyntaxId) : default;

    /// <summary>Gets the reference of a node, giving a node without an id the next id of its module, with its row
    /// (<see cref="HirTables.EnsureRow"/>).</summary>
    /// <param name="node">The node.</param>
    /// <returns>Its module ordinal and id.</returns>
    internal static SourceRef Of(Koto node)
    {
        var id = HirTables.EnsureRow(node);
        return new(node.SyntaxOwner!.Module, id);
    }
}

/// <summary>Where a MIR local, statement or terminator comes from (plan 5.4): its syntax, its scope in the body and whether it
/// starts a source statement, where debug information steps.</summary>
/// <param name="Syntax">The syntax.</param>
/// <param name="Scope">The index of its scope in the body's scope table.</param>
/// <param name="StatementStart">Whether it starts a source statement.</param>
internal readonly record struct SourceInfo(SourceRef Syntax, int Scope, bool StatementStart);
