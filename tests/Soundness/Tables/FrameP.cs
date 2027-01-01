// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// Frame P: a lender whose contract states "b outlives e", a use that must prove it, and a frame in which the short storage dies.
// This class is the tables: one file for the Sources, the Uses, the other axes, and the rules between the axes. The rows are data that a
// person reviews; TwinWriter puts their texts together and Validity reads the rules.
//
// The order of an axis's rows is their order of simplicity: the first is the simplest, and the reducer goes towards it.
//
// Holes of a text: $(b) $(e) the short and the long Origin where the text stands (a and z in the lender's definition, b and e in the caller);
// $(h) in a Type: the braces that name its Slots; $(V) the stored Type in a Layer, $(W) the layered Type in Parts and in Fh; $(v) $(p) $(u) $(mv) in a
// lender's statement: the lent value, the long input, the lent borrow, a move of the value; $(w) $(o8) $(q9) in an Evidence: the layered Type, a short
// and a long borrow of the caller's; $(ov) $(short) $(lent) $(long) $(locals) $(outer) $(get) $(call): what a caller passes. The holes of a Use's text are
// composed in TwinWriter.DeclareLender. $(+name) alone on a line is a block at that indentation.
//
// The Types of a signature that has a hole, or that a hole goes into, only name their Origins: Headers declares them. A whole declaration is written with its header.

/// <summary>The tables of frame P.</summary>
internal static partial class FrameP
{
    /// <summary>The rows of each axis, by <see cref="Axis"/>.</summary>
    internal static readonly Row[][] Rows;

    static FrameP() => Rows = [Sources, Positions, Uses, Routes, Layers, Parts, Lents, Evidences, Callers, Deaths];
}
