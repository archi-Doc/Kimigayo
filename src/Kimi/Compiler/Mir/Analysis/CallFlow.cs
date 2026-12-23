// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Mir;

// What one call or one `drop` body allows (SPEC 15.6.4; PLAN G3008), as its body's analysis reads it: where a Loan that stands at a place of an
// operand may stand after it. MirBorrows.Contracts.cs makes one per location and view; MirBorrows' delivery is its reader.
// Input: the numbered contract's graph with what this body decides of it, in the maker's arrays.
// Output: the node at each position of the contract's own Types, the Places' positions that stand there, the edges, the exits, the relations that last, and
// what it is worth.
// Invariants: an input is an operand's index, and the call's Count the callee operand of a Value call; a drop has the one input 0, the destroyed
// part, and no result. Two positions of a contract may stand at one of the operand's, whose Type has one Origin where the declaration has two. A graph
// without nodes has no position, so no edge, exit or relation: State says why.
// Must not: decide anything. Its spans live until the next view of the body.

/// <summary>What a call or a `drop` body allows: the graph over the places of its inputs and its result.</summary>
internal readonly ref struct CallFlow
{
    private readonly ReadOnlySpan<int> starts;
    private readonly ReadOnlySpan<short> nodes;
    private readonly ReadOnlySpan<(bool Exit, bool Many)> bits;
    private readonly ReadOnlySpan<int> standing;
    private readonly ReadOnlySpan<short> stands;

    /// <summary>Initializes a new instance of the <see cref="CallFlow"/> struct over its maker's arrays.</summary>
    /// <param name="state">What the graph is worth.</param>
    /// <param name="starts">Where each input's positions begin, then the result's, and their number.</param>
    /// <param name="nodes">The node at each of them, or -1.</param>
    /// <param name="bits">Whether the call may leave a Loan at each of them, and whether it stands at more than one place.</param>
    /// <param name="edges">The edges, closed.</param>
    /// <param name="tied">The relations that last.</param>
    /// <param name="stands">The Places' positions that stand at each of them, one run after another.</param>
    /// <param name="standing">Where each of those runs begins, and their end.</param>
    internal CallFlow(
        FlowState state, ReadOnlySpan<int> starts, ReadOnlySpan<short> nodes, ReadOnlySpan<(bool Exit, bool Many)> bits, ReadOnlySpan<(short From, short To)> edges, ReadOnlySpan<FlowTie> tied, ReadOnlySpan<short> stands, ReadOnlySpan<int> standing = default)
    {
        this.State = state;
        this.starts = starts;
        this.nodes = nodes;
        this.bits = bits;
        this.Edges = edges;
        this.Tied = tied;
        this.stands = stands;
        this.standing = standing;
    }

    /// <summary>Gets what the graph is worth to its reader.</summary>
    internal FlowState State { get; }

    /// <summary>Gets the edges between two nodes, closed: a Loan at the first may stand at the second. That it may stay where it is always
    /// holds and is no edge.</summary>
    internal ReadOnlySpan<(short From, short To)> Edges { get; }

    /// <summary>Gets the relations that last, each directed. A default copy's graph has none, since the call that it is a copy for has them, nor has
    /// a `drop`'s, since the call that gave the value has.</summary>
    internal ReadOnlySpan<FlowTie> Tied { get; }

    /// <summary>Gets the node at each position of an input's Type, as the contract has it, or of the result's (<see cref="ContractFlow.Result"/>).</summary>
    /// <param name="input">The input or the result.</param>
    /// <returns>The nodes; -1 where no Loan that ends stands. None for a graph without nodes.</returns>
    internal ReadOnlySpan<short> Nodes(int input)
    {
        var run = this.Run(input);
        return this.nodes[this.starts[run]..this.starts[run + 1]];
    }

    /// <summary>Gets the positions of the operand's Type, or the destination's, that stand at a position of an input's or the result's.</summary>
    /// <param name="input">The input or the result.</param>
    /// <param name="position">The position in its Type.</param>
    /// <returns>The positions, each once.</returns>
    internal ReadOnlySpan<short> Stands(int input, int position)
    {
        var at = this.starts[this.Run(input)] + position;
        return this.stands[this.standing[at]..this.standing[at + 1]];
    }

    /// <summary>Gets whether a Loan that did not stand at a place may stand there afterwards.</summary>
    /// <param name="input">The input or the result.</param>
    /// <param name="position">The position in its Type.</param>
    /// <returns>Whether it may.</returns>
    internal bool Exit(int input, int position)
    {
        var at = this.starts[this.Run(input)] + position;
        return this.nodes[at] >= 0 && this.bits[at].Exit;
    }

    /// <summary>Gets whether an exclusive position stands at more than one place of its Type (<see cref="OriginPlace.Many"/>): an exit there takes what came
    /// from the position itself too.</summary>
    /// <param name="input">The input or the result.</param>
    /// <param name="position">The position in its Type.</param>
    /// <returns>Whether it does.</returns>
    internal bool Many(int input, int position) => this.bits[this.starts[this.Run(input)] + position].Many;

    private int Run(int input) => input < 0 ? this.starts.Length - 2 : input;
}
