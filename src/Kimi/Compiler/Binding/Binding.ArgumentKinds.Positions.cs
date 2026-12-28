// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Argument positions (SPEC 10.5.1, 4.3.1, 14.9.2; DECISIONS BU-2 U3, BU-43): the parameter positions that the parts of an argument
// occupy, which the evidence walk (SlotSolution.InferPosition), the defaults (SlotSolution.DefaultPosition) and the whole Type at a bare
// slot (WholeEvidence, Binding.ArgumentKinds.Wholes.cs) recurse into.
// - Responsibility: the expected Type of every part's child positions (ExpectedChild) and of a value part (ExpectedTypeOf); a position
//   is the argument parts at one parameter position, a range of positionParts: a call argument or a Case
//   payload; each part of a Tuple, array or Dictionary literal part (LiteralPart), which SPEC 10.5.1 classifies one by one at its
//   component, element, key or value Type;
//   and a control-flow part its call classifies by element (ClassifiedByCall; the owner, 2026-10-26): its one child position is its
//   results at its own parameter Type, the parts of a join that supplies no candidate (Binding.ResultPropagation.Parts.cs), whose
//   child positions are its aggregate parts' by index (SPEC 10.5.1: an array result's too, at every number of sources, each index
//   holding the elements of the sources that have it; the owner, 2026-10-31), while its Type is formed with an array's one element
//   position (14.9.2 step 2, AddPartsAt). AddResultPart forms every part of a child position (Never dropped, the forms that deliver it
//   passed, a waiting join flattened). A position of several parts has one kind (PositionKind), typed first
//   (SPEC 14.9.2 step 2): Typed at its typed parts' common Type (one evidence) whatever else it holds, its literals and the parts
//   awaiting their call beside them taking it (step 3), and its aggregate parts meeting it at their places without adaptation (SPEC
//   4.3.1: PlaceType in a join's formation, the evidence walk at a call, PLAN G1841); a position whose typed parts have no common Type
//   waits (Call; U1.6g (a); its typed parts still met below a slot the candidate does not fix: SlotSolution.InferParts, SPEC 10.5.1
//   ¶2), and one with no typed part, and so no candidate, waits (Call) when a part awaits its call, its aggregate parts still met at
//   their places where no part failed (SPEC 10.5.1; PLAN G2551); then Aggregate when its parts are
//   aggregates, Literal when only literals remain; with no part (Never in every source, or only failed parts) it is Typed with no
//   Type: no evidence, and no Type at a slot that takes the whole (SPEC 10.8, BU-2 U3's D6). A failed part (PartFailed) makes its
//   position Call, Waiting under 10.5.1 (U1.6h site 3; DECISIONS BU-78): it is no evidence and fits every candidate (SPEC 23.1.2), and
//   its siblings are checked at the selected candidate's Type. Every
//   reader (the evidence, the defaults, WholeEvidence, the fit) takes the kind from it.
// - Inputs: a part (its syntax and recorded kind), a child index and the position's Type pattern or Type; for the expected Type
//   (SPEC 10.2's fixed expected Type, 12.3.1; PLAN G924 rule A) the part's form and the position's Type alone.
// - Outputs: OpenPosition and ClosePosition, a walk's position of one part; ChildPositions and AddChildPosition, a position's (or a
//   part's) child positions and the parameter Type at each; EvidencePlaces and AddEvidencePlace, the places (SPEC 4.3.1) at which the
//   evidence walk and the parts' own Types meet them (an array's one element place; PLAN G1841); PositionKind. The expected Type (SPEC
//   10.2's fixed expected Type, PLAN G924): ExpectedChild, the one table of a part's child positions' Types (rows: a Tuple element, an array element, a
//   Dictionary key and value, a join's results), read by every walk, the rows, the fit and the waiting callables; ExpectedTypeOf, a
//   value part's at a position (`ref/U` gives U), read by the fit, the completion, the evidence walk and Materialization.
// - Invariants: a walk removes the parts it appended before it returns, so nested walks share the list; a position's parts end where
//   the list ends when its walk begins.
// - Prohibitions: no fit, evidence or record here; the walks decide what a position's parts are to their candidate. No second table of
//   a child position's Type.
public sealed partial class Binding
{
    private readonly List<ArgumentPart> positionParts = new();

    // SPEC 3.8, 10.5.1: whether a Tuple literal has the Type's shape, a Tuple of its length: the one Tuple shape rule of the walks, the
    // fit, the late Type, BindTuple and the shape evidence (arrays: ArrayShapeAt).
    private static bool TupleShapeAt(TupleLiteralKoto tuple, BoundType? type)
        => type is { Kind: BoundTypeKind.Tuple } && type.Components.Count == tuple.Elements.Count;

    // SPEC 10.2, 10.5.1, 12.3.1, 4.6.2 (PLAN G924 rule A): the expected Type at child position `index` of a part `core` (unwrapped) at
    // the Type `pattern`, one row per form: a Tuple literal's element its component (of a Tuple of its length), an array literal's or
    // fill's element the element Type, a Dictionary literal's key and value the key and value Types, a range's boundary its S or E (of
    // a range Type); a join (a selection, `do` or `loop`, through a label: ComposedJoin) gives its results the join's own. Null where
    // the pattern's shape differs; any other form has no child position.
    private static BoundType? ExpectedChild(Koto core, int index, BoundType? pattern) => core switch
    {
        TupleLiteralKoto tuple => TupleShapeAt(tuple, pattern) && index < tuple.Elements.Count ? pattern!.Components[index] : null,
        ArrayLiteralKoto => pattern is { Kind: BoundTypeKind.Array or BoundTypeKind.FixedArray } ? pattern.Components[0] : null,
        DictionaryLiteralKoto => pattern is { Kind: BoundTypeKind.Dictionary, Components.Count: 2 } ? pattern.Components[index] : null,
        RangeKoto => pattern is { Kind: BoundTypeKind.Constructed, Components.Count: 2 } ? pattern.Components[index] : null,
        _ when ControlFlowExpression(core) is not null => pattern,
        _ => throw new InvalidOperationException("A child position belongs to a literal, a range or a join (InternalInvariant)."),
    };

    // SPEC 10.5.1 (the owner, 2026-10-31, reading I): an aggregate literal part's child positions by index, as an argument's elements
    // are classified one by one: a Tuple's or array's elements, a Dictionary's key and value.
    private static int IndexedChildren(Koto part) => part switch
    {
        TupleLiteralKoto tuple => tuple.Elements.Count,
        ArrayLiteralKoto array => array.Elements.Count,
        DictionaryLiteralKoto => 2,
        _ => throw new InvalidOperationException("An aggregate part is a Tuple, array or Dictionary literal."),
    };

    // SPEC 10.2 row 2, 3.4.1, 3.6: the expected Type of a value part at a position of Type `position`: at `ref/U` the referent U, the
    // owner temporary's Type (Materialization, its one reader for a part; a call's returned value, TryCandidateCore), else the
    // position's own. A U with a borrow value's outer Semantics (HasBorrowSemantics: a pair `s/X` whose binder's admitted set lies
    // within `borrow` included) has no owner temporary (its value is a borrow value, which is never borrowed again implicitly), so there
    // the position's own (10.2.2 item 2; PLAN G924, the owner's O-407 (a) and O-416 (b)).
    [return: NotNullIfNotNull(nameof(position))]
    private BoundType? ExpectedTypeOf(BoundType? position)
        => position is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref, Components: [var referent] } &&
            !this.HasBorrowSemantics(referent) ? referent : position;

    // SPEC 10.2.1, 12.3.1 (the one Literal layer rule, the owner's O-372 (a)): the Type a Literal meets at a parameter Type: a pair layer
    // that formed nothing (an application under a binding that forms no Type, BU-240) passes to its target, one fixed ref layer to the
    // value part's expected Type there (ExpectedTypeOf: its referent, a borrowed temporary, unless that is a borrow value), and any
    // other fixed layer (uniq, an object form, raw) is met as it is, which no Literal fits.
    private BoundType LiteralInputType(BoundType parameter)
    {
        var borrowed = false;
        while (true)
        {
            if (parameter is { Kind: BoundTypeKind.SemanticsApplication, Components: [var target] })
            {
                parameter = target;
            }
            else if (!borrowed && this.ExpectedTypeOf(parameter) is var referent && !ReferenceEquals(referent, parameter))
            {
                parameter = referent;
                borrowed = true;
            }
            else
            {
                return parameter;
            }
        }
    }

    // A walk's position of one argument part; ClosePosition removes it with every part appended after it.
    private int OpenPosition(in ArgumentPart part)
    {
        var start = this.positionParts.Count;
        this.positionParts.Add(part);
        return start;
    }

    // The evidence's place of an argument: a join its call classifies is its sources there, as at an element's place (AddResultPart;
    // SPEC 10.5.1, 14.9.2), each evidence at the place's own pattern.
    private int OpenPlace(in ArgumentPart part)
    {
        if (Core(part).Node is not { } core || this.ComposedJoin(core) is not { } join)
        {
            return this.OpenPosition(part);
        }

        var start = this.positionParts.Count;
        this.AddResults(join);
        return start;
    }

    private void ClosePosition(int start) => this.positionParts.RemoveRange(start, this.positionParts.Count - start);

    // The child positions of [start, end), by index (SPEC 10.5.1; the owner, 2026-10-31): of one part, its literal's (IndexedChildren;
    // bound or not: the late evidence walks a bound one's), or the one position of a join's results its call classifies; of
    // several parts, a join's, those of its aggregate parts (IndexedChildren), so that arrays of unequal length have the longest one's.
    private int ChildPositions(int start, int end)
    {
        if (end - start != 1)
        {
            var count = 0;
            for (var i = start; i < end; i++)
            {
                if (this.IsAggregatePart(this.positionParts[i]))
                {
                    count = Math.Max(count, IndexedChildren(this.positionParts[i].Node!));
                }
            }

            return count;
        }

        return this.ChildPositions(this.positionParts[start]);
    }

    // The child positions of one part: its literal's (LiteralPartCount's forms, IndexedChildren), or the one position of a join's
    // results.
    private int ChildPositions(Koto part)
    {
        part = KotoHelper.UnwrapParentheses(part);
        return LiteralPartCount(part) >= 0 ? IndexedChildren(part) : this.ComposedJoin(part) is null ? 0 : 1;
    }

    // Appends the parts of child position `index` of [start, end), each part's there (AddIndexedChild), and gives the parameter Type at
    // it: a Tuple element's component, an array element's element Type, a Dictionary key's or value's, a join's results its own; null
    // where the pattern's shape differs.
    private BoundType? AddChildPosition(int start, int end, int index, BoundType? pattern)
    {
        if (end - start != 1)
        {
            for (var i = start; i < end; i++)
            {
                if (this.IsAggregatePart(this.positionParts[i]))
                {
                    this.AddIndexedChild(this.positionParts[i].Node!, index);
                }
            }

            return ExpectedChild(this.PartsShape(start, end)!, index, pattern);
        }

        var part = Core(this.positionParts[start]).Node!;
        if (LiteralPartCount(part) >= 0)
        {
            this.AddIndexedChild(part, index);
        }
        else
        {
            this.AddResults(this.ComposedJoin(part)!);
        }

        return ExpectedChild(part, index, pattern);
    }

    // SPEC 4.3.1 Places, 10.5.1 ¶2 (PLAN G1841, G978): the evidence's child places of [start, end), read by the evidence walk
    // (SlotSolution.InferComposite), the own Types after selection (DefaultChildren) and the Type a call takes alone (AskAlone): where it
    // holds an aggregate part, that shape's places (ShapeChildren: a Tuple's components, an
    // array's or fill's one element place, a Dictionary's key and value places), each holding the parts its Type is formed from
    // (Places' AddPartsAt, the one walk of a whole's places), whose meet, not each part's own Type, is the evidence there; else its
    // child positions: a join's results at the join's own place, and a literal already bound, whose elements are typed parts. The
    // fit, the rows and the shape evidence classify by index (ChildPositions).
    private int EvidencePlaces(int start, int end)
        => this.PartsShape(start, end) is { } shape ? ShapeChildren(shape) : this.ChildPositions(start, end);

    // Appends the parts of evidence place `index` of [start, end) (EvidencePlaces) and gives the parameter Type there.
    private BoundType? AddEvidencePlace(int start, int end, int index, BoundType? pattern)
    {
        if (this.PartsShape(start, end) is not { } shape)
        {
            return this.AddChildPosition(start, end, index, pattern);
        }

        this.AddPartsAt(start, end, index);
        return ExpectedChild(shape, index, pattern);
    }

    // Appends a part's child `index` (IndexedChildren), formed by AddResultPart: its element there, none for a Tuple or array without
    // one (Tuple results of other lengths wait under U1.6g (a) and fail their shape per candidate), a Dictionary's keys or values.
    private void AddIndexedChild(Koto part, int index)
    {
        switch (part)
        {
            case TupleLiteralKoto tuple when index < tuple.Elements.Count:
                this.AddResultPart(tuple.Elements[index]);
                break;
            case ArrayLiteralKoto array when index < array.Elements.Count:
                this.AddResultPart(array.Elements[index]);
                break;
            case DictionaryLiteralKoto dictionary:
                foreach (var entry in dictionary.Entries)
                {
                    this.AddResultPart(index == 0 ? entry.Key : entry.Value);
                }

                break;
        }
    }

    // The join of a control-flow part its call completes by its results: a Join (ClassifiedByCall), or a nested join that waits for its
    // position (WaitingResult), walked as a result source's is (AddResultPart); null otherwise, a Literal one included, which its call
    // completes as one literal (ClassifiedByCall).
    private Koto? ComposedJoin(Koto part)
        => this.KindOf(part) is var kind && (kind == PartKind.Join || (kind != PartKind.Literal && this.WaitingResult(PartCore(part)) is not null))
            ? ControlFlowExpression(part) : null;

    // The kind of a position of several parts, a join's, typed first (SPEC 14.9.2 step 2): Typed at the common Type of its typed parts,
    // whatever else it holds, or with no Type when it has no part; Call when its typed parts have no common Type (U1.6g (a)) or, with
    // no typed part, when a part awaits its call (AwaitsCall), then Aggregate when its parts are aggregates, then Literal when only
    // literals remain. A failed part (PartFailed) makes the position Call (U1.6h site 3; SPEC 10.5.1, 23.1.2): it fixes no complete
    // Type, so the position waits for its call. `typed` is PositionType's: whether the position holds a typed part, so a Call position
    // with it is one whose typed parts have no common Type, which the evidence walk still meets below a slot the candidate does not fix
    // (SlotSolution.InferParts; SPEC 10.5.1 ¶2; PLAN G1841); false at a failed part's position (rule W: no evidence). `failed` tells
    // that position: a Call one where no part failed waits for its call, so its aggregate parts' places are still walked (PLAN G2551).
    private PartKind PositionKind(int start, int end, out BoundType? type, ref bool typed, out bool failed)
    {
        type = null;
        typed = false;
        failed = false;
        var literal = false;
        var waits = false;
        for (var i = start; i < end; i++)
        {
            var part = this.positionParts[i].Node!;
            if (IsUnfittedLiteral(part))
            {
                literal = true;
            }
            else if (!this.IsAggregatePart(part) && this.AwaitsCall(part))
            {
                waits = true;
            }
            else if (this.PartFailed(part))
            {
                failed = true;
            }
        }

        if (failed)
        {
            return PartKind.Call; // U1.6h site 3: Waiting under 10.5.1.
        }

        if (end == start || (type = this.PositionType(start, end, this.ConstraintScope(this.positionParts[start].Location), PlaceAt(this.positionParts[start].Node!), out typed, out _)) is not null)
        {
            return PartKind.Typed;
        }

        // SPEC 10.5.1, 14.9.2 step 2 (U1.6g (a)): typed parts with no common Type fix no Type without the call: the position waits.
        return (waits || typed, literal) switch
        {
            (true, _) => PartKind.Call,
            _ when this.PartsShape(start, end) is not null => PartKind.Aggregate,
            (_, true) => PartKind.Literal,
            _ => PartKind.Typed,
        };
    }

    // SPEC 10.5.1 bullet 2, 14.9.2 step 3: whether every typed part of [start, end) took its own Type for its call (DefaultOf), which binds a
    // slot in the own Types' step alone; none does beside a part that has its Type otherwise (FormPlaces).
    private bool TypedAlone(int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            if (this.TypedPositionPart(this.positionParts[i].Node!) is not null && this.DefaultOf(this.positionParts[i]) is null)
            {
                return false;
            }
        }

        return true;
    }

    // The literal part of [start, end) whose default a Literal position, or a waiting one beside its literals, takes (SPEC 10.5.1,
    // 10.2.1): the first that has one, since a literal without a default (`null`) binds nothing and is checked at the Type the others
    // give, else the first; null when it holds none.
    private Koto? FirstLiteral(int start, int end)
    {
        Koto? first = null;
        for (var i = start; i < end; i++)
        {
            if (this.positionParts[i].Node! is var part && IsUnfittedLiteral(part))
            {
                if (this.LiteralDefault(part) is not null)
                {
                    return part;
                }

                first ??= part;
            }
        }

        return first;
    }
}
