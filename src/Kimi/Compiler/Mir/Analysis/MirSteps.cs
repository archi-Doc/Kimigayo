// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns A5's Place steps (SPEC 15.6.2, 15.6.3; design A3 3, E13 (4), E17; DECISIONS R4-M94 D12, R4-M100): a Place's projections under the
// selected view as classed steps, root first. MirBorrows reads them now (it compares them by prefix and walks them for reads and stores),
// and MirOrigins from 2a-1a (DECISIONS R4-M94 D12).
// Input: the selected view (MirCases) and a Place of its validated body (its projections, Types and the roles of its locals). Output: Walk's
// steps, each with its projection kind and argument, its MirStepClass and its Prefix, the projection id of the Place the step applies to (0 at
// the root; the whole Place for a Reborrow's added Deref), whose case Type a Deref's class is read from; Prepared, whether a root is a
// default template's PreparedInput; and Called, whether an Index step is a conformance index's referent (SPEC 4.7.1; not a fixed
// array's: "A direct fixed-array element is a built-in projection"), where MirBorrows' referent bound may start.
// Invariants: a Base of depth d is d steps and an owner-case pair layer none; a Deref or another pair layer is classed by the Semantics of
// the Type it applies to, an Index by its sequence's Type (SPEC 4.7.1: a view's, an Array's or a fixed array's; SPEC 5.3: a raw
// pointer's); a default template's Deref directly on a PreparedInput is the caller's pending slot itself, Inline (E17). The scratch is
// the projection chain, reset by counts.
// Must not read MirBorrows' state, syntax or HIR, judge Origins or conflicts, intern projections, or copy the body per view.

using SemanticsKind = Kimi.Compiler.Parsing.SemanticsKind;

namespace Kimi.Compiler.Mir;

/// <summary>The class of a Place's step (A3 3): an inline step, an index into inline storage that forms no Move Path (a runtime one, or
/// a fixed array's constant index on an Index row, D-910), an Array's element (ArrayElement), an owning handle's payload, a shared or
/// exclusive borrow Deref (a Slice's index is a shared one, E6), or a raw pointer's referent, its Deref's or its element's (SPEC 5.3:
/// `p[n]` is `*(p + n)`, the builder's lowering of it; MirSteps.Index's table).</summary>
internal enum MirStepClass : byte
{
    Inline,
    Index,

    // An Array's element: the referent of its `index` or `indexUniq` call, which borrows the whole Array (SPEC 4.7.1, D-920; the
    // statement TyCtxt.RawPart makes for raw Places, PLAN G672). Every reader but MirBorrows' conflicts relation (Loan.ReceiverSteps)
    // and the referent bound (MirSteps.Called, read by MirBorrows.Values' Sources) reads it as Index.
    ArrayElement,
    Own,
    Shared,
    Uniq,
    Raw,
}

/// <summary>A step of a Place: its projection kind and argument (a Base of depth 1), its class and its prefix.</summary>
/// <param name="Kind">The projection kind (a pair layer that is a Deref is one; an Index at a constant index, its row's Position, is a
/// ConstIndex one at that position, classed Index: SPEC 15.6.2 compares constant indices, and it forms no Move Path).</param>
/// <param name="Class">The step's class.</param>
/// <param name="Arg">The projection's argument.</param>
/// <param name="Prefix">The projection id of the Place prefix the step applies to: 0 at the root, the whole Place for a Reborrow's added
/// Deref, and for each step of a Base of depth d the Place before the Base.</param>
internal readonly record struct MirStep(MirProjectionKind Kind, MirStepClass Class, int Arg, int Prefix);

/// <summary>The steps of a Place under the selected view of <paramref name="cases"/> (A3 3).</summary>
/// <param name="cases">The Semantics case views, a view of the body selected.</param>
internal sealed class MirSteps(MirCases cases)
{
    private int[] chain = []; // A Place's projections, last first.

    /// <summary>Gets whether a root is a local whose role is PreparedInput, a default template's prepared input.</summary>
    /// <param name="body">The body.</param>
    /// <param name="root">The root: a local; a negative root (a static) or an index past the body's locals is not one.</param>
    /// <returns>Whether the root is a local whose role is PreparedInput.</returns>
    internal static bool Prepared(MirBody body, int root) => (uint)root < (uint)body.Locals.Length && body.Locals[root].Role == MirLocalRole.PreparedInput;

    // Whether an Index step of the sequence is the referent of a conformance's index call (SPEC 4.7.1: an Array's element or a view's),
    // not a fixed array's ("A direct fixed-array element is a built-in projection", 4.7.1) or a raw pointer's element (5.3).
    internal bool Called(MirPlace sequence) => this.Index(sequence) is MirStepClass.ArrayElement or MirStepClass.Shared or MirStepClass.Uniq;

    /// <summary>Walks the steps of a Place under the view, root first (A3 3): a Base of depth d is d steps, an owner-case pair layer is none
    /// (SPEC 13.5.5) and another a Deref, the step a borrow Deref of its case is (A3 E13 (4), review N3), a default template's Deref
    /// directly on a PreparedInput is the caller's pending slot itself, Inline (A3 E17, SPEC 7.2.3; MirBorrows.Defaults), and a Reborrow
    /// adds its referent's exclusive Deref.</summary>
    /// <param name="place">A Place of the selected view's body (<see cref="MirCases.Body"/>).</param>
    /// <param name="reborrow">Whether the Place is a Reborrow's, which adds its referent's exclusive Deref.</param>
    /// <param name="into">The steps, grown as needed.</param>
    /// <returns>The number of steps.</returns>
    internal int Walk(MirPlace place, bool reborrow, ref MirStep[] into)
    {
        var projections = cases.Body.Projections;
        var length = 0;
        for (var id = place.Projection; id > 0; id = projections[id].Prefix)
        {
            MirDataflow.Grow(ref this.chain, length + 1);
            this.chain[length++] = id;
        }

        var count = 0;
        for (var i = length - 1; i >= 0; i--)
        {
            var id = this.chain[i];
            var row = projections[this.chain[i]];
            var prefix = place with { Projection = row.Prefix };
            var @class = row.Kind switch
            {
                MirProjectionKind.Deref => row.Prefix == 0 && Prepared(cases.Body, place.Root)
                    ? MirStepClass.Inline : Deref(cases.TypeOf(prefix).Semantics),
                MirProjectionKind.PairLayer => cases.Layer(place with { Projection = id }) is { } layer ? Deref(layer.Semantics) : (MirStepClass?)null,
                MirProjectionKind.Index => this.Index(prefix),
                _ => MirStepClass.Inline,
            };

            for (var depth = row.Kind == MirProjectionKind.Base ? row.Arg : 1; @class is { } known && depth > 0; depth--)
            {
                MirDataflow.Grow(ref into, count + 2);
                var (kind, arg) = row switch
                {
                    { Kind: MirProjectionKind.PairLayer, Position: >= 0 } => (MirProjectionKind.Deref, row.Position),
                    { Kind: MirProjectionKind.PairLayer } => (MirProjectionKind.Deref, row.Arg),
                    { Kind: MirProjectionKind.Base, Position: >= 0 } => (MirProjectionKind.ConstIndex, 1),
                    { Kind: MirProjectionKind.Base } => (MirProjectionKind.Base, 1),
                    { Position: >= 0 } => (MirProjectionKind.ConstIndex, row.Position),
                    _ => (row.Kind, row.Arg),
                };
                into[count++] = new(kind, known, arg, row.Prefix);
            }
        }

        MirDataflow.Grow(ref into, count + 1);
        if (reborrow)
        {
            into[count++] = new(MirProjectionKind.Deref, MirStepClass.Uniq, 0, place.Projection);
        }

        return count;
    }

    // A sequence Place's element step after its count steps, classed as an Index of it walks (Index's table: a raw pointer's element is
    // its raw referent, SPEC 5.3, as the builder lowers `p[n]`); a Storage's walk (O-92 (a)). Returns the new count.
    internal int Element(MirPlace place, int count, ref MirStep[] into)
    {
        MirDataflow.Grow(ref into, count + 1);
        into[count] = new(MirProjectionKind.Index, this.Index(place), -1, place.Projection);
        return count + 1;
    }

    // A Deref's class by the Semantics of the Type it applies to: a shared or exclusive borrow, an owning handle's payload, or a raw
    // pointer's referent.
    private static MirStepClass Deref(SemanticsKind semantics) => semantics switch
    {
        SemanticsKind.Ref or SemanticsKind.ObjRef => MirStepClass.Shared,
        SemanticsKind.Uniq or SemanticsKind.ObjUniq => MirStepClass.Uniq,
        SemanticsKind.Raw => MirStepClass.Raw,
        _ => MirStepClass.Own,
    };

    // An Index step's class by its sequence's Type (SPEC 4.7.1's table): a view's Deref (a Slice's index is a shared one, E6), an Array's
    // element, its index call's referent (ArrayElement), a raw pointer's element, its raw referent (SPEC 5.3: `p[n]` is `*(p + n)`, which
    // the builder lowers to a Deref of the displaced pointer; a Storage over a raw pointer Place, L2), else a fixed array's built-in
    // projection, an Index into inline storage.
    private MirStepClass Index(MirPlace sequence) => cases.TypeOf(sequence) switch
    {
        var type when MirTypes.View(type) is { } view => Deref(view),
        { Kind: BoundTypeKind.Array } => MirStepClass.ArrayElement,
        { IsPointer: true } => MirStepClass.Raw,
        _ => MirStepClass.Index,
    };
}
