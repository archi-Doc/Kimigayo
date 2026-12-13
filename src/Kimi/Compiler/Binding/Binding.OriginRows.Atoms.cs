// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The C1-F4 view's atom table (2a0-D §3, D4, D7; DECISIONS R4-M101 E4, E5): an atom's identity (resolved at its use, a meet canonical),
// its class in a body by §3's precedence, first match deciding, the part of a constructor's slice it belongs to (E4), and the index MIR
// reads an atom by (OriginAtomIn, at a MIR site; MeetOperandIn, an operand of a table meet as the meet holds it; ReadMeetIn, a table meet
// with its regions read as their candidates).
// Input: an atom, the slice it is interned in and the use or MIR site it is resolved at. Output: the atom's index in the slice's table and
// its part (OriginRowSet.InLayer).
// Invariants: an atom is classed once, on its first appearance in a slice, a carried region's value as an atom of the table too (row 6);
// a class no precedence row gives, and a Dependent atom (an end a Binding failure left Unbound, DECISIONS R4-M118, an unclassified
// Closure's pending atom, R4-M126 §2.5 (c), or an enclosing body's region whose carried value is Dependent), is a broken contract in
// a complete compilation (BrokenContract, DECISIONS BU-102); roots by the forming body for non-declaration binders and by slot role for
// declaration binders; an atom's part is its forming unit's on every path (PartOf; DECISIONS R4-M114, BU-102): a declaration atom or
// another body's names none, and a unit names a non-Fixed atom of its own part or none (else a broken contract). An atom is stored only
// after its class's check passes, and the part check runs at every read. A table atom is resolved once, when it is interned: nothing
// resolves a table atom or a part of one again (PLAN G492-a (ii), the owner's O-385 (a)).
// Must not: let a slot or binder leave the view (only ProjectionRole does, D7).

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly Dictionary<BoundOrigin, BoundOrigin> readRegions = []; // ReadMeetIn's regions read in turn in one read, each once.

    // An atom MIR reads (a Ref's or a dereferenced layer's Origin) at a MIR site: resolved at the site's syntax, classed in the body's table,
    // named by its own part's unit, and returned as its index there.
    internal int OriginAtomIn(ExecutableBody body, BoundOrigin origin, SourceRef site)
    {
        var slice = this.OriginRows(body);
        var use = this.compilation.SyntaxOf(site);
        var atom = this.CanonicalOrigin(this.OriginAtUse(origin, use));
        return this.InternAtom(slice, atom, use, PartOf(atom, slice));
    }

    // An operand of a meet atom of a body's table (TyCtxt.MeetOperand: MeetNode's rule and A5's meet law), as the meet holds it. The meet
    // was resolved once, when it was interned (a row's end as the row reads it, a MIR Origin at its site), and its operands with it, so
    // an operand is interned as it is and never resolved again: a `let` region a Compared row names stays the region (PLAN G492-a (ii)).
    // The site only locates a broken contract, which the meet's classification excludes (it classed every operand when it was interned).
    // A row-6 local region's operands are its solved value's, the value itself when it is no meet (OriginAtomEntry.HeldOperand; read
    // for a non-Fixed entry, MirOrigins.MeetOperands).
    internal int MeetOperandIn(ExecutableBody body, int meet, int index, SourceRef site)
    {
        var slice = this.OriginRows(body);
        return this.HeldAtomIn(slice, slice.Atoms[meet].HeldOperand(index), site);
    }

    // An Origin a table atom holds (a meet's operand, or an operand of a failed source's value in the class's case, A5's split), interned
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

    // SPEC 15.3.6 ("Each variable's other bounds are then checked against its candidate"), 15.6.5 (the owner's O-728 (A)), 8.15.2 (PLAN
    // G1975, G2006, G2034): the index of a table meet with each region of `body` it names read as its candidate in the Semantics case whose
    // borrow binders are `borrows`, the value a reader outside the body's chains takes for it (a Closure body, a published result, `Owned`):
    // a region variable's RegionValue, a call's open region's SourcesValue, a raw anchor that Owned read by its sources that reading
    // (AnchorReading, the view's anchorReadings; the owner's O-744 (A), DECISIONS R7-M333), read in turn; a region with none there stays. The meet itself
    // where no operand has one. A5's meet law relates the meet's in-edge to it (MirOrigins.Meets.cs): the one form in which a reader's
    // candidate enters the meet (DECISIONS R7-M302).
    internal int ReadMeetIn(ExecutableBody body, int meet, ulong borrows, SourceRef site)
    {
        var slice = this.OriginRows(body);
        var held = slice.Atoms[meet].Atom;
        this.readRegions.Clear();
        var read = this.ReadAt(held, borrows, body);
        return ReferenceEquals(read, held) ? meet : this.HeldAtomIn(slice, read, site);
    }

    // The view's row 1 for a declaration's atom, a universal or per-call Origin: Fixed in body B when its binder is B's contract (its or an
    // enclosing declaration's), else another declaration's atom, which no row of B judges (a broken contract, ClassifyAtom). Obligation
    // formation reads the same predicate: a relation with such an end is its nested signature's declaration row, in no body (ForeignEnd).
    internal bool ForeignDeclarationAtom(BoundOrigin atom, ExecutableBody body)
        => atom.Kind is OriginKind.Parameter or OriginKind.Input && !this.InContract(atom.Binder, body);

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
    // accessor's; a Property's storage of each of its accessors' (one atom, whichever formed it first). A literal's own temporary is a
    // Place of the body that formed it.
    private static bool RootOf(BoundOrigin atom, ProjectionRole role, ExecutableBody body) => role switch
    {
        ProjectionRole.None or ProjectionRole.Place => atom.Body == body,
        ProjectionRole.Storage => body.Definition?.Declaration is PropertyAccessorKoto { Parent: var property } && ReferenceEquals(property, atom.Binder),
        ProjectionRole.ClosureValue => body.IsBody && EvaluatingBody(new(HirTables.Symbol(atom.Binder!))) == body,
        ProjectionRole.Parameter or ProjectionRole.Receiver or ProjectionRole.Helper when atom.Binder is FunctionKoto
            => DeclaredBy(atom, body) && ParameterInScope(atom.Slot, body.Index),
        _ => DeclaredBy(atom, body),
    };

    private static bool DeclaredBy(BoundOrigin atom, ExecutableBody body) => body.Definition is { } symbol && ReferenceEquals(symbol.Declaration, atom.Binder);

    // SPEC 15.3.6: a meet in its canonical form, operands flattened, deduplicated and ordered, static dropped (Meet).
    private BoundOrigin CanonicalOrigin(BoundOrigin origin)
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            return origin;
        }

        var result = BoundOrigin.Static;
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            result = this.Meet(result, origin.Operands[i]);
        }

        return result;
    }

    // `origin` with each region of `body` read as its candidate in turn (ReadMeetIn), and each raw anchor that Owned read by its sources,
    // of whichever body, as that reading (anchorReadings), `origin` itself where nothing is read; each region
    // once (readRegions), so a read is linear in the regions it reaches. The split is RegionVariable, not ValueAt's ReadsSources: a `let`
    // region fixed with no candidate reads RegionValue, which gives none, so it stays (SPEC 15.3.6; 15.6.5 asks a candidate alone, the
    // owner's O-728 (A)), where a published position reads its sources, all that its values may hold (15.8.2, ValueAt). A value names no
    // region whose value names it back, so the reads end.
    private BoundOrigin ReadAt(BoundOrigin origin, ulong borrows, ExecutableBody body)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            var (read, moved) = (BoundOrigin.Static, false);
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                var operand = this.ReadAt(origin.Operands[i], borrows, body);
                (read, moved) = (this.Meet(read, operand), moved || !ReferenceEquals(operand, origin.Operands[i]));
            }

            return moved ? read : origin;
        }

        var anchor = origin.Kind == OriginKind.Anchor && this.anchorReadings.ContainsKey(origin);
        if (!anchor && !RegionIn(origin, body))
        {
            return origin;
        }

        if (this.readRegions.TryGetValue(origin, out var known))
        {
            return known;
        }

        BoundOrigin? value;
        if (anchor)
        {
            value = this.anchorReadings[origin];
        }
        else if (RegionVariable(origin))
        {
            // The case-free read stores the value and its set's mark for the graph version, so the case read below takes RegionValue's
            // stored path (its contract: VarCandidate at that case with no mark, the pass over the mark's regions with one), not the pass
            // by reach of a region with no current mark.
            _ = this.RegionValue(origin);
            value = this.RegionValue(origin, this.PairBinderMask(origin.Binder!) & ~borrows).Value;
        }
        else
        {
            value = this.SourcesValue(origin, borrows);
        }

        known = value is null ? origin : this.ReadAt(value, borrows, body);
        this.readRegions[origin] = known;
        return known;
    }

    // An atom's index in the slice's table, classed and given its part on its first appearance, as the unit of part `unit` names it (a
    // row's, or for an atom MIR reads its own); a class no precedence row gives, or a Dependent one, is a broken contract (BrokenContract),
    // checked before the atom is stored; in an incomplete compilation an atom no row classes rests on a Binding failure and is Dependent.
    private int InternAtom(OriginRowSet slice, BoundOrigin atom, Koto site, byte unit)
    {
        atom = this.CompletedOrigin(atom); // R7-O2 O2-F: a deferred slot's atom Final proved enters the view as its completion.
        IOriginRowSetBuilder builder = slice;
        if (!builder.Index.TryGetValue(atom, out var index))
        {
            var entry = this.ClassifyAtom(atom, slice, site);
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

    // SPEC 15.6.5 and 2a0-D §3's precedence (E4, E5): an atom's class in body B, the first row matching; null when none does (a broken
    // contract): rows 1 and 9, another declaration's atom or another body's root, which Binding forms in no row of B (U-O3: a nested
    // signature's per-call row is its declaration's, ForeignEnd; DECISIONS BU-263: a function declares in the body it is declared in).
    // Roots, their order given by role (rows 3, 4, 5, 7, 7', 8), and atoms of an enclosing body (row 6) exclude each other. `site` locates
    // a broken contract of a value row 6 interns.
    private OriginAtomEntry? ClassifyAtom(BoundOrigin atom, OriginRowSet slice, Koto site)
    {
        switch (atom.Kind)
        {
            case OriginKind.Static:
                return new(atom, OriginAtomKind.Fixed, ProjectionRole.None);
            case OriginKind.ConstraintSet:
                // DECISIONS BU-100: fixed in every body; its callers prove every choice, so only `static` can carry it into one.
                return new(atom, OriginAtomKind.Fixed, ProjectionRole.None);
            case OriginKind.Parameter or OriginKind.Input:
                return this.ForeignDeclarationAtom(atom, slice.Body) ? null : new(atom, OriginAtomKind.Fixed, ProjectionRole.None);
            case OriginKind.Intersection:
                return this.ClassifyMeet(atom, slice, site);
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
            // R7-M256 (amended; PLAN G1862; SPEC 15.3.6, 15.6.5): a region fixed at its call reads as its value, its row's candidate at the call:
            // a fixed Origin where that value is one (its Value marks it for A5's split, SplitValue); else, where the value is finite, an
            // inferred region, which the value's sources reach through the rows that gave them (a row fixed at its call has an upper bound:
            // FixCallRegions requires one, and RecordOpening records its case limit), so a finite value is no second source; else its
            // value's class. The oracle equates it either way (OwnFixed).
            if (this.FixedAtCall(atom) && this.RegionValue(atom) is { } callValue)
            {
                var callKind = slice.Atoms[this.InternAtom(slice, callValue, site, PartOf(callValue, slice))].Kind;
                return callKind == OriginAtomKind.Fixed ? new(atom, callKind, role, false, callValue) : new(atom, callKind == OriginAtomKind.Finite ? OriginAtomKind.Inferred : callKind, role);
            }

            return new(atom, this.RootKind(atom, role), role);
        }

        // Row 6, the class left (ClassedIn): an enclosing body's atom, whether it is a call region still forming (FormingCallRegion), and for
        // a region B carries in some case, in turn included, its value (CarriedIn; R7-O2 A1): A5 judges a relation the region fails at a
        // longer end as the value's (PLAN G492-a (ii)), where the class's cases carry it (SplitValue). A region B carries reads as its value,
        // so it is Dependent where its value is (DECISIONS R4-M118), as a meet is where an operand is; the value is classed once per slice,
        // as an atom of the table (InternAtom, before the region).
        var value = this.CarriedIn(atom, slice.Body.Definition?.Declaration, out _) != 0 ? this.RegionValue(atom) : null;
        var kind = value is not null && slice.Atoms[this.InternAtom(slice, value, site, PartOf(value, slice))].Kind == OriginAtomKind.Dependent
            ? OriginAtomKind.Dependent : OriginAtomKind.Fixed;
        return new(atom, kind, role, this.FormingCallRegion(atom), value);
    }

    // A root's class: an inference or a shared raw anchor of B Inferred, an exclusive raw anchor Finite (row 8; SPEC 15.6.5: its bound excludes
    // only `static`, which its judge asks, MirOrigins.AtStatic); a Borrow of static storage formed in B, a site's or an accessor's
    // `storage`, Finite when mutable, Inferred when immutable (rows 7, 7'); a place read through a reference Inferred (row 3's referent
    // clause: a Borrow through a referent, or a stored accessor's instance `storage` through its receiver); any other root Finite (rows 3-5).
    private OriginAtomKind RootKind(BoundOrigin atom, ProjectionRole role)
    {
        if (role == ProjectionRole.None)
        {
            return atom.Exclusive ? OriginAtomKind.Finite : OriginAtomKind.Inferred;
        }

        if (role is not (ProjectionRole.Place or ProjectionRole.Storage))
        {
            return OriginAtomKind.Finite;
        }

        if (HirTables.Symbol(atom.Binder!) is { } symbol && IsStatic(symbol))
        {
            return IsMutableDeclaration(symbol.Declaration) ? OriginAtomKind.Finite : OriginAtomKind.Inferred;
        }

        return role == ProjectionRole.Storage || this.ReadsReferent(atom.Binder!) ? OriginAtomKind.Inferred : OriginAtomKind.Finite;
    }

    // Rows 2 and 2': a meet is one Fixed node when every operand is Fixed, a Dependent node when an operand is Dependent (DECISIONS
    // R4-M118), an Inferred meet node otherwise, and no class when an operand has none; it is an enclosing body's call region when an
    // operand is.
    private OriginAtomEntry? ClassifyMeet(BoundOrigin meet, OriginRowSet slice, Koto site)
    {
        var (kind, region) = (OriginAtomKind.Fixed, false);
        for (var i = 0; i < meet.Operands.Count; i++)
        {
            if (this.ClassifyAtom(meet.Operands[i], slice, site) is not { } operand)
            {
                return null;
            }

            kind = kind == OriginAtomKind.Dependent || operand.Kind == OriginAtomKind.Dependent ? OriginAtomKind.Dependent
                : operand.Kind == OriginAtomKind.Fixed ? kind : OriginAtomKind.Inferred;
            region |= operand.EnclosingCallRegion;
        }

        return new(meet, kind, ProjectionRole.None, region);
    }

    // SPEC 15.3.4: a declaration atom is B's contract when its binder owns B's definition or a scope enclosing it; SPEC 8.13.2: a verified
    // specialization keeps its original's call contract, so the original's binders (an inherited result-only Origin) are its contract too.
    private bool InContract(Koto? binder, ExecutableBody body)
    {
        if (this.BodyRoot(body) is not { } root)
        {
            return false;
        }

        for (var scope = this.scopes.GetValueOrDefault(root) ?? HirTables.Symbol(root)?.Scope; scope is not null; scope = scope.Parent)
        {
            if (ReferenceEquals(scope.Owner, binder))
            {
                return true;
            }
        }

        return ReferenceEquals(root, binder) || (root is FunctionKoto function && ReferenceEquals(this.GetSpecializationOriginal(function), binder));
    }
}
