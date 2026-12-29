// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The C1-F4 view's atom table (2a0-D §3, D4, D7; DECISIONS R4-M101 E4, E5): an atom's identity (resolved at its use, a meet canonical),
// its class in a body by §3's precedence, first match deciding, the part of a constructor's slice it belongs to (E4), and the index MIR
// reads an atom by (OriginAtomIn, at a MIR site; MeetOperandIn, an operand of a table meet as the meet holds it; ReadMeetIn, a table meet
// with its regions read as their values, those that ReadOperandImage reads).
// Input: an atom, the slice it is interned in and the use or MIR site it is resolved at. Output: the atom's index in the slice's table and
// its part (OriginRowSet.InLayer).
// Invariants: a meet holds each Origin once, as the premise graph has it (DistinctOperands, read before an atom is interned; PLAN G2801);
// an atom is classed once, on its first appearance in a slice; an atom read by value (rows 5 and 6) is marked so, its value
// and kind read per class (ClassKindIn), never when it is classed (PLAN G2146);
// a class no precedence row gives, and a Dependent atom (an end a Binding failure left Unbound, DECISIONS R4-M118, an unclassified
// Closure's pending atom, R4-M126 §2.5 (c), or an enclosing body's region whose carried value is Dependent), is a broken contract in
// a complete compilation (BrokenContract, DECISIONS BU-102); roots by the forming body for non-declaration binders and by slot role for
// declaration binders; an atom's part is its forming unit's on every path (PartOf; DECISIONS R4-M114, BU-102): a declaration atom or
// another body's names none, and a unit names a non-Fixed atom of its own part or none (else a broken contract). An atom is stored only
// after its class's check passes, and the part check runs at every read. A table atom is resolved once, when it is interned: nothing
// resolves a table atom or a part of one again (PLAN G492-a (ii), the owner's O-385 (a)).
// Must not: let a slot or binder leave the view (only ProjectionRole does, D7).

using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly Dictionary<BoundOrigin, BoundOrigin> readRegions = []; // ReadMeetIn's regions read in turn in one read, each once.

    // ClassKindIn's reads in the slice classKindSlice, by atom and class.
    private readonly Dictionary<(BoundOrigin Atom, RegionCases Cases), (OriginAtomKind Kind, BoundOrigin? Value)> classKinds = [];
    private OriginRowSet? classKindSlice;

    // An atom MIR reads (a Ref's or a dereferenced layer's Origin) at a MIR site: resolved at the site's syntax, classed in the body's table,
    // named by its own part's unit, and returned as its index there.
    internal int OriginAtomIn(ExecutableBody body, BoundOrigin origin, SourceRef site)
    {
        var slice = this.OriginRows(body);
        var use = this.compilation.SyntaxOf(site);
        var atom = this.OriginAtUse(origin, use, RegionCases.Every);
        Debug.Assert(InMeetOrder(atom), "A meet's operands are in Meet's order: every meet is Meet's, and one built outside it bypasses the owner (PLAN G2066).");
        return this.InternAtom(slice, atom, use, PartOf(atom, slice));
    }

    // An operand of a meet atom of a body's table (TyCtxt.MeetOperand: MeetNode's rule and A5's meet law), as the meet holds it. The meet
    // was resolved once, when it was interned (a row's end as the row reads it, a MIR Origin at its site), and its operands with it, so
    // an operand is interned as it is and never resolved again: a `let` region a Compared row names stays the region (PLAN G492-a (ii)).
    // The site only locates a broken contract, which the meet's classification excludes (it classed every operand when it was interned).
    internal int MeetOperandIn(ExecutableBody body, int meet, int index, SourceRef site)
    {
        var slice = this.OriginRows(body);
        return this.HeldAtomIn(slice, slice.Atoms[meet].Atom.Operands[index], site);
    }

    // An Origin a table atom holds (a meet's operand, or an operand of an atom's value in the class's case, A5's split), interned
    // as it is and never resolved again (the header's invariant); the site only locates a broken contract.
    internal int HeldAtomIn(OriginRowSet slice, BoundOrigin held, SourceRef site)
        => this.InternAtom(slice, held, this.compilation.SyntaxOf(site), PartOf(held, slice));

    // SPEC 15.3.6: the canonical meet of two atoms of a body's table (TyCtxt.MeetAtom), interned and classed there like every atom.
    internal int MeetAtomIn(ExecutableBody body, int a, int b, SourceRef site)
    {
        var slice = this.OriginRows(body);
        var meet = this.Meet(slice.Atoms[a].Atom, slice.Atoms[b].Atom);
        return this.InternAtom(slice, meet, this.compilation.SyntaxOf(site), PartOf(meet, slice));
    }

    // SPEC 15.6.1: the atom of `end`, an end of the body row `row`, in its body's table as the view's row holds it: read as the row's producer
    // read it (OriginAtUse with the row, PrepareOriginRows' reading, at the row's Condition) and interned as it is. A census of the view's
    // rows against Binding's obligations reads a row's ends so (OriginRowsTest), never as an atom at a MIR site (OriginAtomIn, no case).
    internal int RowEndAtomIn(in BindingObligation row, BoundOrigin end)
    {
        var (slice, read) = (this.OriginRows(row.Body), this.OriginAtUse(end, row));
        return this.InternAtom(slice, read, row.Site ?? row.Use, PartOf(read, slice));
    }

    // SPEC 15.3.6 ("Each variable's other bounds are then checked against its candidate"), 15.6.5 (the owner's O-728 (A)), 8.15.2 (PLAN
    // G1975, G2006, G2034, G3630): the index of a table meet with each operand that is a region of `body` read as its value (ReadOperandImage) in the Semantics case whose
    // borrow binders are `borrows`, over the class's cases Exact(borrows, numbers) (RS-6b c2a: a class reads its values there,
    // A5's meet law), the value a reader outside the body's chains takes for it (a Closure body, a published result, `Owned`):
    // a region variable's RegionValue, a call's open region's SourcesValue, read in turn; a region with none there stays, a raw anchor
    // among them, whose `static` no reader takes (the owner's O-822 (B)). The meet itself
    // where no operand has one. A5's meet law relates the meet's in-edge to it (MirOrigins.Meets.cs): the one form in which a reader's
    // candidate enters the meet (DECISIONS R7-M302).
    internal int ReadMeetIn(ExecutableBody body, int meet, BorrowPattern borrows, BorrowPattern numbers, SourceRef site)
    {
        var slice = this.OriginRows(body);
        var held = slice.Atoms[meet].Atom;
        this.readRegions.Clear();
        var image = new ReadOperandImage(this, RegionCases.Exact(borrows, numbers), body);
        var read = this.MeetImage(held, ref image, out _);
        return ReferenceEquals(read, held) ? meet : this.HeldAtomIn(slice, read, site);
    }

    // SPEC 15.6.5 ("in its own body it is read as that candidate"), 8.15.2: a row's end in the class whose least case is `borrows`: the atom of the table's
    // `end` with each `let` region of `body` that has a value per case, itself or an operand, read as its value there; `end` where none is.
    internal int ReadCaseIn(ExecutableBody body, int end, BorrowPattern borrows, SourceRef site)
    {
        var slice = this.OriginRows(body);
        var held = slice.Atoms[end].Atom;
        var read = this.ReadInCase(held, this.BodyFunction(slice.Body), borrows);
        if (slice.Layer.IsBody)
        {
            read = this.ReadInCase(read, this.BodyFunction(slice.Layer), borrows);
        }

        return ReferenceEquals(read, held) ? end : this.HeldAtomIn(slice, read, site);
    }

    // SPEC 15.3.6, 15.6.5 (RS-6b rule 7, M's ruling 3.1; PLAN G2146): an atom's kind in the class of `body`'s views whose least case is
    // `borrows` and which agree with it on `numbers` (RS-6b's (B, F), Close's name), with the value of an atom read by value there
    // (OriginAtomEntry.ByValue). A region of row 5 or 6 reads its value over the class's case set, At(region, Exact(B, F)) (Table.At, RS-6b
    // c2a; a region fixed at its call its sources' meet in B's case): row 5 (FixedAtCall,
    // as Table.At's own split) is a fixed Origin with that value where the value is fixed (A5's split, SplitValue), else Inferred where the
    // value is finite (the value's sources reach it through the rows that gave them: a row fixed at its call has a value or an upper
    // bound, as FixCallRegions requires), else the value's class; row 6 is Fixed with its value, Dependent where the value is
    // (DECISIONS R4-M118). A meet naming one is classed by rows 2 and 2' over its operands' kinds in the class; any other atom has its table
    // kind. Each valued operand of a value is read at the same (B, F), never D1 and never when it is classed, so the read ends by the
    // table's per-case invariant (a value names no region whose value names it back, at any case); once per (atom, B, F) and slice
    // (classKinds: B and F together are the case set the value is read over).
    internal (OriginAtomKind Kind, BoundOrigin? Value) ClassKindIn(ExecutableBody body, int atom, BorrowPattern borrows, BorrowPattern numbers)
    {
        var slice = this.OriginRows(body);
        if (!ReferenceEquals(this.classKindSlice, slice))
        {
            this.classKinds.Clear();
            this.classKindSlice = slice;
        }

        return this.ClassRead(slice.Atoms[atom], slice, borrows, numbers);
    }

    // The view's row 1 for a declaration's atom, a universal or per-call Origin: Fixed in body B when its Declaration is B's contract (its or an
    // enclosing declaration's), else another declaration's atom, which no row of B judges (a broken contract, ClassifyAtom). Obligation
    // formation reads the same predicate: a relation with such an end is its nested signature's declaration row, in no body (ForeignEnd). An
    // owned atom, a projection's included, has its root's declaration (OwnedOrigin).
    internal bool ForeignDeclarationAtom(BoundOrigin atom, ExecutableBody body)
        => atom.Kind is OriginKind.Parameter or OriginKind.Input && !this.InContract(atom.Declaration, body);

    // E4 (DECISIONS R4-M114, BU-102): an atom's part in a constructor's slice, the part whose unit formed it (1 the body's own, 2 its
    // layer's, the Field initializers'), a meet its operands' parts; a declaration atom or another body's names none, as no unit forms it.
    private static byte PartOf(BoundOrigin atom, OriginRowSet slice)
    {
        if (atom.Kind == OriginKind.Intersection)
        {
            byte part = 0;
            for (var i = 0; i < atom.Operands.Count; i++)
            {
                part |= PartOf(atom.Operands[i], slice);
            }

            return part;
        }

        return !slice.Layer.IsBody || !atom.Body.IsBody ? (byte)0 : atom.Body == slice.Layer ? (byte)2 : atom.Body == slice.Body ? (byte)1 : (byte)0;
    }

    // A Projection slot's role (2a0-D D7: only the view decodes slots; DECISIONS R4-M101 E5): a declaration binder (a function, accessor
    // or Property) by its slot, any other binder its own place.
    private static ProjectionRole RoleOf(BoundOrigin atom) => atom.Kind != OriginKind.Projection ? ProjectionRole.None : atom.Binder switch
    {
        FunctionKoto when atom.Slot == ClosureValueSlot => ProjectionRole.ClosureValue,
        FunctionKoto when atom.Slot == CallResultSlot => ProjectionRole.CallResult,
        FunctionKoto when atom.Slot == ReceiverSlot => ProjectionRole.Receiver,
        FunctionKoto when atom.Slot == HelperSlot => ProjectionRole.Helper,
        FunctionKoto when atom.Slot == ClosureTemporarySlot => ProjectionRole.Place, // A literal's own temporary.
        FunctionKoto when atom.Slot <= EnvironmentSlot(0) => ProjectionRole.Environment,
        FunctionKoto or PropertyAccessorKoto => ProjectionRole.Parameter,
        PropertyKoto => ProjectionRole.Storage,
        _ => ProjectionRole.Place,
    };

    // Whether an atom is a root of a body, by the body that formed it (a non-declaration binder) or by its slot's role (E5): parameter j
    // of f is a root of f's body and of each template (f, i) with j < i, and a receiver and a helper borrow of f's body alone (SPEC 7.2.3,
    // ParameterInScope); an environment binding and a call result of their Closure's; a Closure's receiver Origin ρ, where it reaches the
    // body that evaluates the literal through the Closure's Type (an erasure), of that body; an accessor's self and value of the
    // accessor's; an instance Property's storage of each of its accessors' (one atom, whichever formed it first), and a Borrow of a static
    // var's `storage`, which a Closure in the accessor may form too, of the body that formed it (BorrowRoot; SPEC 7.7.2, 15.6.5). A
    // literal's own temporary is a Place of the body that formed it.
    private static bool RootOf(BoundOrigin atom, ProjectionRole role, ExecutableBody body) => role switch
    {
        ProjectionRole.None or ProjectionRole.Place => atom.Body == body,
        ProjectionRole.Storage when atom.BorrowRoot is not null => atom.Body == body,
        ProjectionRole.Storage => body.Definition?.Declaration is PropertyAccessorKoto { Parent: var property } && ReferenceEquals(property, atom.Binder),
        ProjectionRole.ClosureValue => body.IsBody && EvaluatingBody(new(HirTables.Symbol(atom.Binder!))) == body,
        ProjectionRole.Parameter or ProjectionRole.Receiver or ProjectionRole.Helper when atom.Binder is FunctionKoto
            => DeclaredBy(atom, body) && ParameterInScope(atom.Slot, body.Index),
        _ => DeclaredBy(atom, body),
    };

    private static bool DeclaredBy(BoundOrigin atom, ExecutableBody body) => body.Definition is { } symbol && ReferenceEquals(symbol.Declaration, atom.Binder);

    // Rows 2 and 2': a meet's kind by its operands' (ClassifyMeet, ClassMeetKind).
    private static OriginAtomKind MeetKind(OriginAtomKind kind, OriginAtomKind operand)
        => kind == OriginAtomKind.Dependent || operand == OriginAtomKind.Dependent ? OriginAtomKind.Dependent
            : operand == OriginAtomKind.Fixed ? kind : OriginAtomKind.Inferred;

    // SPEC 15.6.5 (PLAN G3630): the image of a meet's operand: a `var` region only in a case where a reader takes its value (TakenIn; the region outlives
    // that value there, with a candidate or without one) or where it has a candidate (O-728 (A)); any other region with a value reads it (ReadAt).
    private readonly struct ReadOperandImage(Binding binding, RegionCases cases, ExecutableBody body) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => RegionIn(atom, body) && binding.ReadsVarPath(atom, binding.Region(atom)) &&
            !binding.TakenIn(atom, cases.Fixed) && !binding.HasCandidateAt(atom, cases.Fixed) ? atom : binding.ReadAt(atom, cases, body);
    }

    private readonly struct ReadAtImage(Binding binding, RegionCases cases, ExecutableBody body) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.ReadAt(atom, cases, body);
    }

    // `origin` with each region of `body` read as its candidate in turn (ReadMeetIn), `origin` itself where nothing is read; each region
    // once (readRegions), so a read is linear in the regions it reaches. The split is RegionVariable: a `let` region fixed
    // with no candidate reads RegionValue, which gives none, so it stays (SPEC 15.3.6; 15.6.5 asks a candidate alone, the owner's
    // O-728 (A)), where a published position reads its sources, all that its values may hold (15.8.2, SourcesAbove), or, an input,
    // what leads to it (LeadsTo). A value names no region whose value names it back, so the reads end.
    private BoundOrigin ReadAt(BoundOrigin origin, RegionCases cases, ExecutableBody body)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            var image = new ReadAtImage(this, cases, body);
            return this.MeetImage(origin, ref image, out _);
        }

        if (!RegionIn(origin, body))
        {
            return origin;
        }

        if (this.readRegions.TryGetValue(origin, out var known))
        {
            return known;
        }

        var value = RegionVariable(origin) ? this.Table.At(origin, cases) : this.SourcesValue(origin, cases.Fixed);
        known = value is null ? origin : this.ReadAt(value, cases, body);
        this.readRegions[origin] = known;
        return known;
    }

    // An atom's index in the slice's table, classed and given its part on its first appearance, as the unit of part `unit` names it (a
    // row's, or for an atom MIR reads its own); a class no precedence row gives, or a Dependent one, is a broken contract (BrokenContract),
    // checked before the atom is stored; in an incomplete compilation an atom no row classes rests on a Binding failure and is Dependent.
    // An owned atom, a projection's included, is classed as any declaration's atom (O-757 C1).
    private int InternAtom(OriginRowSet slice, BoundOrigin atom, Koto site, byte unit)
    {
        atom = this.CompletedOrigin(atom); // R7-O2 O2-F: a deferred slot's atom Final proved enters the view as its completion.
        atom = this.DistinctOperands(atom, slice);
        IOriginRowSetBuilder builder = slice;
        if (!builder.Index.TryGetValue(atom, out var index))
        {
            var entry = this.ClassifyAtom(atom, slice);
            if (entry is null or { Kind: OriginAtomKind.Dependent })
            {
                this.BrokenContract(site);
            }

            index = builder.Atoms.Count;
            builder.Index.Add(atom, index);
            builder.Atoms.Add(entry ?? new(atom, OriginAtomKind.Dependent, RoleOf(atom)));
            builder.Parts.Add(PartOf(atom, slice));
        }

        // E4: a unit names a non-Fixed atom of its own part or of none, so a chain never crosses from one oracle's part to the other's.
        if ((builder.Parts[index] | unit) == 3 && builder.Atoms[index].Kind != OriginAtomKind.Fixed)
        {
            this.BrokenContract(site);
        }

        return index;
    }

    // SPEC 15.2.2, 15.6.5 (PLAN G2801): a meet as the premise graph has it, each operand read as OriginPremiseClosure.Node reads it
    // (DistinctRead) and the meet formed again, so two operands that are one node of the graph are one operand and MeetNode's rule forms
    // one edge, one judgment and one record for them: a waiting body's call value that names an enclosing call's waited region beside its
    // evidence, `(E and region)`, once that call has fixed the region, at any depth of waiting bodies. Any other atom is interned as written,
    // so its record names the Origin as the body wrote it. Each meet is read once per slice (Distinct, as Node's index reads each node once),
    // so a dag of values is read in linear time and a warm read is one lookup; a meet whose operands all read as they are is itself, with no
    // Meet.
    private BoundOrigin DistinctOperands(BoundOrigin atom, OriginRowSet slice)
    {
        if (atom.Kind != OriginKind.Intersection)
        {
            return atom;
        }

        IOriginRowSetBuilder builder = slice;
        if (builder.Distinct.TryGetValue(atom, out var known))
        {
            return known;
        }

        var operands = atom.Operands;
        var first = 0;
        var meet = atom;
        while (first < operands.Count && ReferenceEquals(meet = this.DistinctRead(operands[first], slice), operands[first]))
        {
            first++;
        }

        if (first == operands.Count)
        {
            meet = atom;
        }
        else
        {
            for (var i = first + 1; i < operands.Count; i++)
            {
                meet = this.Meet(meet, this.DistinctRead(operands[i], slice));
            }

            for (var i = 0; i < first; i++)
            {
                meet = this.Meet(meet, operands[i]);
            }
        }

        builder.Distinct.Add(atom, meet);
        return meet;
    }

    // SPEC 15.6.5 (PLAN G2801): an operand as the premise graph names it, EqualRaw's read, where that read is a meet with its operands read
    // in turn (OriginPremiseClosure.Node interns each operand of a meet it reads through Node again). It ends: each EqualRaw step leaves a
    // body outward and none returns to a region it left (EqualRaw's contract).
    private BoundOrigin DistinctRead(BoundOrigin operand, OriginRowSet slice)
    {
        var read = this.EqualRaw(operand, slice.Body);
        return ReferenceEquals(read, operand) ? operand : this.DistinctOperands(read, slice);
    }

    // SPEC 15.6.5 and 2a0-D §3's precedence (E4, E5): an atom's class in body B, the first row matching; null when none does (a broken
    // contract): rows 1 and 9, another declaration's atom or another body's root, which Binding forms in no row of B (U-O3: a nested
    // signature's per-call row is its declaration's, ForeignEnd; DECISIONS BU-263: a function declares in the body it is declared in).
    // Roots, their order given by role (rows 3, 4, 5, 7, 8), and atoms of an enclosing body (row 6) exclude each other.
    private OriginAtomEntry? ClassifyAtom(BoundOrigin atom, OriginRowSet slice)
    {
        switch (atom.Kind)
        {
            case OriginKind.Static:
                return new(atom, OriginAtomKind.Fixed, ProjectionRole.None);
            case OriginKind.ConstraintSet:
                // DECISIONS BU-100: fixed in every body; its conformance holds for every choice, so only `static` can carry it into one. A Closure
                // result's (PLAN G1982) is fixed outside the literal's body, whose check holds for every choice, `static` among them.
                return new(atom, OriginAtomKind.Fixed, ProjectionRole.None);
            case OriginKind.Parameter or OriginKind.Input:
                return this.ForeignDeclarationAtom(atom, slice.Body) ? null : new(atom, OriginAtomKind.Fixed, ProjectionRole.None);
            case OriginKind.Intersection:
                return this.ClassifyMeet(atom, slice);
            case OriginKind.Unbound:
                return new(atom, OriginAtomKind.Dependent, ProjectionRole.None); // Only a Binding failure leaves one (DECISIONS R4-M118).
        }

        var role = RoleOf(atom);
        if (!this.ClassedIn(atom, slice.Body) && !(slice.Layer.IsBody && RootOf(atom, role, slice.Layer)))
        {
            return null; // E5 (a non-declaration atom first formed outside every body) or row 9 (another body's root seen from B).
        }

        if (PendingAtom(atom))
        {
            // DECISIONS R4-M126 §2.5 (c), D-3: an unclassified Closure's receiver or environment atom, Dependent (R4-M118); only a Closure
            // whose body no binding bound, so a failed one, leaves it after Bind.
            return new(atom, OriginAtomKind.Dependent, role);
        }

        if (OwnCallAtom(atom, slice.Body))
        {
            return new(atom, OriginAtomKind.Fixed, role); // Row 5: B's own call receiver and call result.
        }

        if (RootOf(atom, role, slice.Body) || (slice.Layer.IsBody && RootOf(atom, role, slice.Layer)))
        {
            // R7-M256 (amended; PLAN G1862; SPEC 15.3.6, 15.6.5): a region fixed at its call reads as its value in each class (ClassKindIn),
            // marked here; its kind where no value is read is its root's.
            return new(atom, this.RootKind(atom, role), role, false, this.ReadByCase(atom, slice.Body));
        }

        // Row 6, the class left (ClassedIn): an enclosing body's atom, Fixed, whether this body reads no value of it (EnclosingUnread: a call
        // region still forming, FormingCallRegion; an open region of an enclosing literal's result, ResultForm; a `let` region with a published row is read, as its one value in every case by EqualRaw,
        // else per case by R-7's pairs at its interning, AddRegionPairs: RS-7f c2, PLAN G2760), and for a region B carries in some case, in turn included (CarriedIn; R7-O2 A1), the mark that it reads as its value in each class
        // (ClassKindIn; PLAN G492-a (ii)). Its value and kind are read per class, never here: D1 answers each region at its own case, so the
        // D1 values of two carried regions can name each other, and a read of them while classing would not end (PLAN G2146).
        var carried = this.CarriedIn(atom, slice.Body.Definition?.Declaration, out _) != 0;
        return new(atom, OriginAtomKind.Fixed, role, this.FormingCallRegion(atom) || atom is { IsOpenStandIn: true, Binder: FunctionKoto { IsAnonymous: true } }, carried);
    }

    private (OriginAtomKind Kind, BoundOrigin? Value) ClassRead(OriginAtomEntry entry, OriginRowSet slice, BorrowPattern borrows, BorrowPattern numbers)
    {
        if (!entry.ByValue)
        {
            return (entry.Kind, null);
        }

        var cases = RegionCases.Exact(borrows, numbers);
        if (this.classKinds.TryGetValue((entry.Atom, cases), out var known))
        {
            return known;
        }

        if (entry.Atom.Kind == OriginKind.Intersection)
        {
            known = (this.ClassMeetKind(entry.Atom, slice, borrows, numbers), null);
        }
        else if (this.Table.At(entry.Atom, cases) is not { } value)
        {
            known = (entry.Kind, null);
        }
        else
        {
            var kind = this.ClassAtomKind(value, slice, borrows, numbers);
            known = !this.ReadByCase(entry.Atom, slice.Body) ? (kind == OriginAtomKind.Dependent ? kind : OriginAtomKind.Fixed, value)
                : kind == OriginAtomKind.Fixed ? (kind, value) : (kind == OriginAtomKind.Finite ? OriginAtomKind.Inferred : kind, null);
        }

        this.classKinds[(entry.Atom, cases)] = known;
        return known;
    }

    // An Origin's kind in the class (ClassKindIn), its table entry's where it is interned, else its class (ClassifyAtom); one no row classes
    // is a broken contract, located at the body.
    private OriginAtomKind ClassAtomKind(BoundOrigin origin, OriginRowSet slice, BorrowPattern borrows, BorrowPattern numbers)
    {
        origin = this.CompletedOrigin(origin);
        if (origin.Kind == OriginKind.Intersection)
        {
            return this.ClassMeetKind(origin, slice, borrows, numbers);
        }

        IOriginRowSetBuilder builder = slice;
        if ((builder.Index.TryGetValue(origin, out var index) ? slice.Atoms[index] : this.ClassifyAtom(origin, slice)) is not { } entry)
        {
            this.BrokenContract(this.BodyRoot(slice.Body)!);
            return OriginAtomKind.Dependent;
        }

        return this.ClassRead(entry, slice, borrows, numbers).Kind;
    }

    // Rows 2 and 2' in a class (ClassifyMeet's rule over the operands' kinds there).
    private OriginAtomKind ClassMeetKind(BoundOrigin meet, OriginRowSet slice, BorrowPattern borrows, BorrowPattern numbers)
    {
        var kind = OriginAtomKind.Fixed;
        for (var i = 0; i < meet.Operands.Count; i++)
        {
            kind = MeetKind(kind, this.ClassAtomKind(meet.Operands[i], slice, borrows, numbers));
        }

        return kind;
    }

    // A root's class: an inference or a raw anchor of B Inferred (row 8; SPEC 15.6.5); a Borrow of mutable static storage formed
    // in B, a site's or an accessor's `storage`, Finite (row 7; an immutable one's is `static` and no atom, PlaceOrigin); a place read through a
    // reference Inferred (row 3's
    // referent clause: a Borrow through a referent, or a stored accessor's instance `storage` through its receiver); any other root Finite
    // (rows 3-5).
    private OriginAtomKind RootKind(BoundOrigin atom, ProjectionRole role)
    {
        if (role == ProjectionRole.None)
        {
            return OriginAtomKind.Inferred;
        }

        if (role is not (ProjectionRole.Place or ProjectionRole.Storage))
        {
            return OriginAtomKind.Finite;
        }

        if (HirTables.Symbol(atom.Binder!) is { } symbol && IsStatic(symbol) && IsMutableDeclaration(symbol.Declaration))
        {
            return OriginAtomKind.Finite;
        }

        return role == ProjectionRole.Storage || this.ReadsReferent(atom.Binder!) ? OriginAtomKind.Inferred : OriginAtomKind.Finite;
    }

    // SPEC 15.6.5: whether an atom is a finite Origin whose bound is the body that formed it: a Borrow's that is rooted in a local, a
    // parameter, a temporary or a constructor's or `drop`'s receiver of that body, in mutable static storage, or in an environment binding in
    // a Consuming call. Read after the receiver resolution (ResolveReceiver), which gives an environment binding's Borrow ρ under a borrowed
    // receiver: fixed in its Closure's body and no Borrow of the evaluating one's, whichever body formed its atom first. Never a raw anchor,
    // which has no bound, nor an Origin that is fixed or pending there.
    private bool BoundByItsBody(BoundOrigin atom)
        => atom is { Kind: OriginKind.Projection, Body: { IsBody: true } body } && RoleOf(atom) is not ProjectionRole.ClosureValue and var role && RootOf(atom, role, body) &&
            !FixedIn(atom, body) && !PendingAtom(atom) && this.RootKind(atom, role) == OriginAtomKind.Finite;

    // SPEC 15.6.5 ("a fixed Origin contains every point of the body"): whether an Origin is fixed in `body` by a contract that encloses it or by
    // an enclosing body, a meet when each operand is. Not an Origin of a declaration that does not enclose `body` (ForeignDeclarationAtom) or one
    // that a conformance clause declares, for which a use may choose an Origin of `body`; nor, conservatively, a Closure result's (FixedByResult); an
    // abstract Type's owned atom only where every Origin its Type names is (PartsFixedAround): it stands for OwnedOrigins of the Type's binding,
    // which may be any of them (SPEC 15.2.3, Unresolved projections; PLAN G2692: `OwnedOrigins(P.(K).X(r.p))` with r.p a region of `body`).
    private bool FixedAround(BoundOrigin origin, ExecutableBody body)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (!this.FixedAround(origin.Operands[i], body))
            {
                return false;
            }
        }

        origin = this.ResolveReceiver(origin);
        return FixedIn(origin, body) && origin.Kind != OriginKind.ConstraintSet && !this.ForeignDeclarationAtom(origin, body) &&
            (origin.OwnedType is not { } type || this.PartsFixedAround(type, body));
    }

    // SPEC 15.2.3: whether every Origin that a Type names is fixed around `body` (FixedAround): each Origin its parts state, its Origin arguments
    // and its Contract reference's included (SummaryOf), and the owned atom of each abstract part (a projection's subject, a chain's step).
    private bool PartsFixedAround(BoundType type, ExecutableBody body)
    {
        var summary = this.SummaryOf(type);
        foreach (var nodes in (ReadOnlySpan<BoundOrigin[]>)[summary.Nodes, summary.RawNodes])
        {
            foreach (var node in nodes)
            {
                if (!this.FixedAround(node, body))
                {
                    return false;
                }
            }
        }

        var parts = this.PartsOf(type).Types;
        for (var i = 0; i < parts.Count; i++)
        {
            if (parts[i].HasAbstractPart && !(parts[i].IsAbstractType ? this.FixedAround(this.OwnedOrigin(parts[i])!, body) : this.PartsFixedAround(parts[i], body)))
            {
                return false;
            }
        }

        return true;
    }

    // Rows 2 and 2': a meet is one Fixed node when every operand is Fixed, a Dependent node when an operand is Dependent (DECISIONS
    // R4-M118), an Inferred meet node otherwise, and no class when an operand has none; this body reads no value of it (EnclosingUnread)
    // when it reads none of an operand, and its kind is its class's when an operand is read by value (ClassKindIn).
    private OriginAtomEntry? ClassifyMeet(BoundOrigin meet, OriginRowSet slice)
    {
        var (kind, region, byValue) = (OriginAtomKind.Fixed, false, false);
        for (var i = 0; i < meet.Operands.Count; i++)
        {
            if (this.ClassifyAtom(meet.Operands[i], slice) is not { } operand)
            {
                return null;
            }

            (kind, region, byValue) = (MeetKind(kind, operand.Kind), region || operand.EnclosingUnread, byValue || operand.ByValue);
        }

        return new(meet, kind, ProjectionRole.None, region, byValue);
    }

    // SPEC 15.3.4: a declaration atom is B's contract when its Declaration owns B's definition or a scope enclosing it. An implementation
    // holds its inherited contract in atoms of its own (InheritOrigins).
    private bool InContract(Koto? declaration, ExecutableBody body)
    {
        if (this.BodyRoot(body) is not { } root)
        {
            return false;
        }

        for (var scope = this.scopes.GetValueOrDefault(root) ?? HirTables.Symbol(root)?.Scope; scope is not null; scope = scope.Parent)
        {
            if (ReferenceEquals(scope.Owner, declaration))
            {
                return true;
            }
        }

        return ReferenceEquals(root, declaration);
    }
}
