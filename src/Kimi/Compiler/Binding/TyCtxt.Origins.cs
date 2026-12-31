// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the C1-F4 view (SPEC 15.6.1, 15.6.5; DECISIONS R4-M94, R4-M101): a body's Origin rows and atom table, an atom's class in a body, and
// the body's fixed-fixed oracle, which A5 judges with (MirOrigins); Binding.OriginRows.cs computes them.
// Input: a body as an ExecutableBody (MIR's key form, MirDefKey.Body; a Getter's or Setter's execution function names its accessor), after
// Bind, and for an atom MIR reads the MIR site it is read at.
// Output: OriginRows, OriginAtom (an atom's index in the body's table), MeetAtom (a canonical meet's), MeetOperand (an operand of a table
// meet, as the meet holds it), ReadMeet (a table meet with its regions read as their values), ValueBinders (the binders the values
// and the premises the body reads depend on, RS-6b), ClassKind (an atom's kind and value in a class, RS-6b) and UniversalRelations.
// Every site the view publishes or takes is a SourceRef, the one way MIR names syntax (ARCH rows 29 and 90; DECISIONS R4-M113): the view
// converts its rows' sites once and reads a MIR site's syntax itself.
// Invariants: built on a pass's first read and immutable after Bind but for the atoms MIR appends; every end and atom resolved once, at its
// use: a row's end as its row reads it (a Compared row's as the slot), a MIR Origin at its site as the value, a meet's operands as the meet
// holds them; meets canonical (Meet); no row from a Constraint proof (T1); a row formed with no body (a declaration's) is Binding's
// to judge (DECISIONS BU-26) and in no slice; a constructor's own body's slice is its rows, then its layer's (the struct's Field
// initializers), each atom in its forming unit's part, Fixed atoms shared, and a layer key's slice is its own rows, the one source of that
// slice (DECISIONS R7-M115); a broken contract throws in a complete compilation
// (CheckFaulted_Kd, DECISIONS BU-102), so MIR trusts every row and atom it reads.
// Must not: decode a Projection slot for MIR (only ProjectionRole leaves the view, D7), read MirBodyKind, or judge a relation.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

#pragma warning disable SA1402 // The view's records.

/// <summary>Where a row comes from (2a0-D D2, DECISIONS R4-M101 E6).</summary>
internal enum OriginRowSource : byte
{
    Fit,
    Declared,
    WellFormed,

    // MirOrigins' own containment edges (SPEC 15.6.3); Binding forms none.
    Contained,
}

/// <summary>SPEC 15.6.5's kinds of an Origin relative to the checked body (2a0-D D6), and Dependent (SPEC 23.1.2, DECISIONS R4-M118), an
/// end a Binding failure left Unbound, an unclassified Closure's pending atom (R4-M126 §2.5 (c)), an atom no row classes in an incomplete
/// compilation (§3 rows 1 and 9, BU-102's placeholder), a meet with such an operand, or an enclosing body's region whose carried value is
/// Dependent (row 6), never in a complete compilation: never a source or
/// a judged target, it records nothing itself, and a chain through it is judged between its ends.</summary>
internal enum OriginAtomKind : byte
{
    Fixed,
    Finite,
    Inferred,
    Dependent,
}

/// <summary>The role of a Projection's slot, which only the view decodes (2a0-D D7); None for any other atom.</summary>
internal enum ProjectionRole : byte
{
    None,
    Place,
    Parameter,
    Receiver,
    Helper,
    Environment,
    ClosureValue,
    Storage,
}

/// <summary>One relation a body checks (2a0-D D2): its <c>Site</c>, the syntax it is checked at as a SourceRef (DECISIONS R4-M113); its ends,
/// indices in the body's atom table; <c>Cases</c>, the Semantics cases it is required in (BindingObligation.Cases), by the body's pair binders
/// (<c>MirBody.Binders</c>' numbering). <c>Clause</c>, <c>Destination</c>, <c>FixedBy</c> (the input whose equality fixed a call's fresh Origin, SPEC 15.6.1) and
/// <c>Supplier</c> (the longer end as Binding formed it, before the view resolved it, a Closure's receiver resolution included: the record shows
/// the Borrow that supplied its end from it, DECISIONS R4-M133) are the diagnostics adapter's: MirOrigins reads none of them. <c>Own</c>: whether it is an own
/// relation (SPEC 15.3.6; Binding.OwnRelation), which supplies no source.</summary>
internal readonly record struct OriginRow(
    SourceRef Site,
    int Longer,
    int Shorter,
    bool Equality,
    OriginRowSource Source,
    Koto? Clause,
    BoundType? Destination,
    RegionCases Cases,
    Koto? FixedBy,
    BoundOrigin Supplier,
    bool Own);

/// <summary>An atom of a body's table with its class there; <c>EnclosingUnread</c>: the atom is an enclosing body's region whose value only
/// that body decides, a call region still forming (Binding.FormingCallRegion), the published Origin of a Closure that was handed on, which a
/// call of it solves (Binding.SolvedAtCalls; PLAN G1982), or a meet with such an operand, which A5's failing chains read (the nested-body limit);
/// <c>ByValue</c>: the atom is read by value (RS-6b rule 7; PLAN G492-a (ii), G2146; DECISIONS BU-127, O-422 (a)), a region the body
/// carries (row 6) or one of its own regions fixed at its call (row 5), or a meet naming one: its kind and value are its class's
/// (TyCtxt.ClassKind), and <c>Kind</c> is its kind where the class gives it no value.</summary>
internal readonly record struct OriginAtomEntry(BoundOrigin Atom, OriginAtomKind Kind, ProjectionRole Role, bool EnclosingUnread = false, bool ByValue = false);

internal sealed partial class TyCtxt
{
    // SPEC 15.3.6 (RS-6b design row 13; M's rs-6b ruling 12.1): the operands of `held`, an atom's value in a class (ClassKind) that A5
    // passes in (MeetNode's operands of a non-Fixed node, A5's split of a failed source): an Intersection's operands, else the Origin
    // itself, one; each interned by HeldAtom.
    internal static int HeldOperands(BoundOrigin held) => held.Kind == OriginKind.Intersection ? held.Operands.Count : 1;

    internal static BoundOrigin HeldOperand(BoundOrigin held, int index) => held.Kind == OriginKind.Intersection ? held.Operands[index] : held;

    // SPEC 15.8.2: whether an atom is an Origin that the inferred result of `body`, or of a body around it, publishes per call (Binding.SolvedAtCalls).
    internal static bool PublishedPerCall(BoundOrigin origin, ExecutableBody body) => Binding.SolvedAtCalls(origin) && Binding.RunsIn(origin, body);

    // SPEC 15.6.1: a body's rows and atom table, a constructor's followed by its layer's.
    internal Binding.OriginRowSet OriginRows(ExecutableBody body) => binding.OriginRows(body);

    // SPEC 15.6.5: an atom's index in a body's table, resolved at its use (a MIR site) and classed there; an atom no row names is appended.
    internal int OriginAtom(ExecutableBody body, BoundOrigin origin, SourceRef site) => binding.OriginAtomIn(body, origin, site);

    // SPEC 15.3.6: the index of an operand of a meet atom of a body's table, as the meet holds it (the view resolved the meet once, at its
    // use); never resolved again at the asking site, which only locates a broken contract.
    internal int MeetOperand(ExecutableBody body, int meet, int index, SourceRef site) => binding.MeetOperandIn(body, meet, index, site);

    // SPEC 15.3.6: the index of an Origin A5 holds (an operand of an atom's value in a class, HeldOperand), interned as it is, as a meet's
    // operand is.
    internal int HeldAtom(ExecutableBody body, BoundOrigin held, SourceRef site) => binding.HeldAtomIn(binding.OriginRows(body), held, site);

    // SPEC 15.3.6: the index of the canonical meet of two atoms of a body's table (A5's meet law), interned there once; a meet of Fixed atoms
    // is Fixed, and its part is its operands' union (PartOf), as for every meet, also when their parts differ (a layer atom beside a body
    // atom): A5 chooses a derived edge's oracle by its in-edge's row, as for every row edge, and by the ends only for a containment in-edge.
    internal int MeetAtom(ExecutableBody body, int a, int b, SourceRef site) => binding.MeetAtomIn(body, a, b, site);

    // SPEC 15.3.6, 15.6.5: the index of a table meet with each region of the body it names read as its value, where one is read (Binding.ReadOperandImage), over the
    // class's case set (B, F) (RS-6b c2a), in turn (A5's meet law); the meet itself where none is.
    internal int ReadMeet(ExecutableBody body, int meet, BorrowPattern borrows, BorrowPattern numbers, SourceRef site)
        => binding.ReadMeetIn(body, meet, borrows, numbers, site);

    // A row's end as a class reads it (Binding.ReadCaseIn).
    internal int ReadCase(ExecutableBody body, int end, BorrowPattern borrows, SourceRef site) => binding.ReadCaseIn(body, end, borrows, site);

    // SPEC 15.3.6, 15.6.5 (PLAN G2297, G2267, G2420): whether what a reader takes as an atom's value in the case whose borrows are `borrows`
    // (A5's class) may be no end of everything above the atom (A5's meet law).
    internal bool ReadsShorter(BoundOrigin origin, BorrowPattern borrows) => binding.ReadsShorter(origin, borrows);

    // SPEC 15.3.6: whether a relation of the body only checks the region (Binding.OnlyChecked).
    internal bool OnlyChecked(BoundOrigin origin) => binding.OnlyChecked(origin);

    // SPEC 8.15.2, 15.3.6, 15.6.5 (RS-6b): the binders the values of the regions the body's view reads by value (rows 5 and 6) and the
    // premises of `relations`, the body's own oracle (none for a body with one view), depend on, formed at the first read
    // (Binding.ValueBinders).
    internal BorrowPattern ValueBinders(ExecutableBody body, Binding.UniversalRelations? relations) => binding.ValueBinders(body, relations);

    // SPEC 15.3.6, 15.6.5 (RS-6b rule 7; PLAN G2146): an atom's kind in the class of the body's views whose least case is `borrows` and
    // which agree with it on `numbers` (the class's cases Exact(B, F), Close's name), with the value of an atom read by value
    // there (OriginAtomEntry.ByValue; Binding.ClassKindIn).
    internal (OriginAtomKind Kind, BoundOrigin? Value) ClassKind(ExecutableBody body, int atom, BorrowPattern borrows, BorrowPattern numbers)
        => binding.ClassKindIn(body, atom, borrows, numbers);

    // SPEC 15.3.6: whether a region that `origin` names has no value in the case of `borrows` though it has bounds there
    // (Binding.StandsUnread).
    internal bool StandsUnread(BoundOrigin origin, BorrowPattern borrows) => binding.StandsUnread(origin, borrows);

    // SPEC 23.1.2: whether an atom names a region of a call that failed (Binding.RestsOnCall).
    internal bool RestsOnCall(BoundOrigin origin) => binding.RestsOnCall(origin);

    // SPEC 14.9.2: whether an atom is a place's region whose end valued it by a lower bound (Binding.AsksPlace).
    internal bool AsksPlace(BoundOrigin origin) => binding.AsksPlace(origin);

    // SPEC 15.3.3: whether an atom is a quantified Origin of another declaration that a call took as a bound (Binding.BoundByQuantified).
    internal bool BoundByQuantified(BoundOrigin origin, ExecutableBody body) => binding.BoundByQuantified(origin, body);

    // SPEC 15.3.6, 15.6.5: the body's fixed-fixed oracle, extracted at its root (a layer's at its struct); disposed after use.
    internal Binding.UniversalRelations UniversalRelations(ExecutableBody body) => binding.UniversalRelationsOf(body);
}
