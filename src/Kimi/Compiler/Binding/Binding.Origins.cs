// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Origin expressions (SPEC 15.3.1, 15.3.6): atoms interned per owner (a Borrow's root occurrence, else the binder) and AtomKey
// (OriginAtom, kept in the owner's module's NodeColumns: OriginAtomRows, DECISIONS BU-220), meets interned in one canonical operand
// order (Meet, CompareOrigins; over the library layer's frozen level and the compilation's, PassPart.Levels, PLAN G949 Stage 2 U4) and the
// context-free outlives facts (OriginOutlives), and the Type of a borrow a body forms, its raw anchors in the borrow's mode (BorrowType,
// LentOrigin); an obligation's record is
// Binding.Obligations.cs's. Declaration schemas are Binding.Origins.Schemas.cs's; a Type position's written and omitted Origins
// Binding.Origins.Annotations.cs's.
public sealed partial class Binding
{
    // An owner-keyed interner's row key (KeyedRow: originAtoms, openOrigins): an atom's kind, its slot, whether it names one Borrow, and
    // its binder (ruling G922-19, -22). With its owner it is the atom's whole identity: a row's atoms are its owner's own (the owner their
    // binder) or name a Borrow rooted at it (BorrowRoot; their binder the root's declaration, Binding.PlaceAtom), of several binders at
    // one root occurrence when it is a capture list's literal.
    private static readonly Func<BoundOrigin, AtomRowKey> AtomKey = static x => new(x.Kind, x.Slot, x.BorrowRoot is not null, x.Binder);

    private readonly OriginAtomRows originAtoms;

    private readonly Dictionary<int, List<BoundOrigin>> originExpressions = new();
    private long originRowProbes;

    // The program's atoms at binders of the frozen library table (OriginAtomRows, OpenOriginRows; ruling 203 (4)): the families' column form over the
    // library's ids (DECISIONS BU-220), outside the frozen layer; emptied where the item contexts are (Invalidate), whose memoized plans
    // hold its atoms, never per pass, so one key keeps one atom object across Binds until an edit (G949 ruling 205 N4).
    private PagedColumn<BoundOrigin?[]?> programAtoms;

    /// <summary>Gets the entries the owner-keyed Origin interners' row searches (KeyedRow: originAtoms, openOrigins) probed over the
    /// Binding's lifetime, which a scaling check reads.</summary>
    internal long OriginRowWork => this.originRowProbes;

    internal static bool IsBorrow(SemanticsKind semantics) => semantics is SemanticsKind.Ref or SemanticsKind.Uniq or SemanticsKind.ObjRef or SemanticsKind.ObjUniq;

    // The atom of `binder`'s slot, owned by `borrowRoot` when it names one Borrow (PlaceAtom alone passes it) and else by its binder.
    internal BoundOrigin OriginAtom(Koto binder, OriginKind kind, int slot, string? name = null, Koto? borrowRoot = null)
    {
        var key = (borrowRoot ?? binder, kind, slot, binder, borrowRoot is not null);
        if (!this.originAtoms.TryGetValue(key, out var origin) || (name is not null && origin.Name != name))
        {
            // An edited declaration may reuse a slot with a different name. Keep old expressions immutable while rebuilding the current
            // signature; unchanged passes retain the same interned atom.
            this.originAtoms[key] = origin = new(kind, binder, slot, name) { Body = this.formingBody, BorrowRoot = borrowRoot };
        }

        return origin;
    }

    private static bool IsExclusive(SemanticsKind semantics) => semantics is SemanticsKind.Uniq or SemanticsKind.ObjUniq;

    private static int CompareOrigins(BoundOrigin a, BoundOrigin b)
    {
        if (ReferenceEquals(a, b))
        {
            return 0;
        }

        var order = ((int)a.Kind).CompareTo((int)b.Kind);
        if (order != 0)
        {
            return order;
        }

        if ((a.BorrowRoot ?? a.Binder) is { } left && (b.BorrowRoot ?? b.Binder) is { } right)
        {
            order = CompareNodes(left, right);
            if (order != 0)
            {
                return order;
            }
        }

        order = a.Slot.CompareTo(b.Slot);
        if (order != 0)
        {
            return order;
        }

        order = a.Operands.Count.CompareTo(b.Operands.Count);
        for (var i = 0; order == 0 && i < a.Operands.Count; i++)
        {
            order = CompareOrigins(a.Operands[i], b.Operands[i]);
        }

        // The binder last (ruling G922-19): an atom naming a Borrow and its root's own atom share kind, owner and slot.
        return order != 0 || a.Binder is not { } x || b.Binder is not { } y ? order : CompareNodes(x, y);
    }

    // Whether `origin`, where it is a meet, has its operands in Meet's order (CompareOrigins), as every meet Meet forms has.
    private static bool InMeetOrder(BoundOrigin origin)
    {
        for (var i = 1; origin.Kind == OriginKind.Intersection && i < origin.Operands.Count; i++)
        {
            if (CompareOrigins(origin.Operands[i - 1], origin.Operands[i]) > 0)
            {
                return false;
            }
        }

        return true;
    }

    // A node's place among every source: its module, its source path, its span, for a source-less generated fragment its immutable source
    // snapshot, and last its id: nodes of one position (the calls a string interpolation synthesizes, a synthesized call and its source)
    // stand in their module's numbering, whose relative order a renumbering keeps (SyntaxTable). An atom's owner has its id from the atom's
    // own row (OriginAtoms), and a binder, a declaration, from its source's numbering or its own HIR row. So the order is total, and a meet
    // of one set is one object whatever the order of its operands (Meet; PLAN G2872). Never order by addresses.
    private static int CompareNodes(Koto left, Koto right)
    {
        var order = StringComparer.Ordinal.Compare(left.CodeContext.Kotonoha.Name, right.CodeContext.Kotonoha.Name);
        if (order == 0)
        {
            order = StringComparer.Ordinal.Compare(left.CodeContext.SourceDocument?.Path, right.CodeContext.SourceDocument?.Path);
        }

        if (order == 0)
        {
            order = left.Span.Start.CompareTo(right.Span.Start);
        }

        if (order == 0)
        {
            order = left.Span.End.CompareTo(right.Span.End);
        }

        if (order == 0)
        {
            order = StringComparer.Ordinal.Compare(left.CodeContext.SourceDocument?.SourceText, right.CodeContext.SourceDocument?.SourceText);
        }

        return order != 0 ? order : left.SyntaxId.CompareTo(right.SyntaxId);
    }

    /// <summary>Proves only context-independent outlives facts; lack of proof is not equality. `static` outlives every Origin, and so does the
    /// fixed Origin that a Closure's inferred result publishes (FixedByResult). A raw anchor has none but its own identity:
    /// its Origin is an inferred region (SPEC 15.6.5, 5.2.2), above every Origin of its own body only as that body's relation, which the
    /// premise closure reads (OriginPremiseRule.Anchor) and a fit records as its row.</summary>
    private static bool OriginOutlives(BoundOrigin a, BoundOrigin b)
    {
        if (ReferenceEquals(a, b) || IsTop(a))
        {
            return true;
        }

        if (a.Kind == OriginKind.Intersection)
        {
            for (var i = 0; i < a.Operands.Count; i++)
            {
                if (!OriginOutlives(a.Operands[i], b))
                {
                    return false;
                }
            }

            return true;
        }

        if (b.Kind == OriginKind.Intersection)
        {
            for (var i = 0; i < b.Operands.Count; i++)
            {
                if (OriginOutlives(a, b.Operands[i]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether `a outlives b` holds with nothing left to state: OriginOutlives, but for a longer end that a relation states something with.
    // An anchor is above every Origin of its body as an end of its own, yet it names the Loan of a raw Place's Borrow, so a meet keeps it,
    // and a relation over it is a relation of the body, which relates what is put above it (SPEC 15.6.5; PLAN G1997, G2002). `static`
    // outlives every Origin, yet `static outlives v` is a variable v's upper bound, which SPEC 15.3.6 follows bounds to: its candidate
    // where it is the only one (PLAN G1944); so is a Closure result's fixed Origin (FixedByResult), which a meet keeps, as it is never `static`. A
    // meet keeps each, alone or as an operand (HasTop, HasAnchor), so a meet of one set is one whatever the order of its operands (PLAN G2748). A
    // relation so formed between fixed Origins is Proven where it is judged. What a signature closes (BoundOrigin.Closed) is no Origin that a
    // Type stores, so it is no bound either: an inference never takes it as a value (SPEC 15.2.3, 15.3.6; DECISIONS R7-M561).
    private static bool HeldAlone(BoundOrigin a, BoundOrigin b)
        => ReferenceEquals(a, b) || ReferenceEquals(a, BoundOrigin.Closed) || (!HasTop(a) && !HasAnchor(a) && OriginOutlives(a, b));

    private static bool HasTop(BoundOrigin origin)
    {
        if (IsTop(origin))
        {
            return true;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (IsTop(origin.Operands[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAnchor(BoundOrigin origin)
    {
        if (origin.Kind == OriginKind.Anchor)
        {
            return true;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (origin.Operands[i].Kind == OriginKind.Anchor)
            {
                return true;
            }
        }

        return false;
    }

    // The atom an owner-keyed interner puts at its owner's key (KeyedRow: originAtoms, openOrigins), which is its whole identity: its owner
    // (its BorrowRoot, else its binder) and its row key (AtomKey).
    private static BoundOrigin Interned(BoundOrigin atom, Koto owner, AtomRowKey key)
        => ReferenceEquals(atom.BorrowRoot ?? atom.Binder, owner) && AtomKey(atom) == key ? atom
            : throw new InvalidOperationException($"{atom} was interned at ({owner}, {key}) (InternalInvariant; DECISIONS BU-220).");

    // An owner-keyed interner's atom of `owner` at `row`: its family's (`atoms`), else, where the owner is the frozen library's, the program's.
    private BoundOrigin? FindAtom(in PagedColumn<BoundOrigin?[]?> atoms, Koto owner, AtomRowKey row)
        => KeyedRow.Find(atoms.Get(owner.SyntaxId), row, AtomKey, ref this.originRowProbes) ??
            (owner.SyntaxOwner is { Frozen: true } ? KeyedRow.Find(this.programAtoms.Get(owner.SyntaxId), row, AtomKey, ref this.originRowProbes) : null);

    // Whether `owner` is the frozen library's, whose atoms formed since are the program's.
    private bool PutProgramAtom(Koto owner, BoundOrigin atom)
    {
        if (owner.SyntaxOwner is not { Frozen: true } library)
        {
            return false;
        }

        this.programAtoms.Grow(library.Count); // A frozen table's count is final.
        KeyedRow.Put(ref this.programAtoms.Ref(owner.SyntaxId), atom, AtomKey, ref this.originRowProbes);
        return true;
    }

    // SPEC 15.2.3, Unresolved projections (PLAN G2264): the one atom for what the unresolved projection `type` stores, whatever that is:
    // O-757 C1's owned atom (OwnedOrigin, keyed by the projection's root). A layer over the projection relates this atom, never the Origins
    // that the projection names: their relations imply the atom's, and neither implication holds in reverse. Any other Type is a broken
    // contract.
    private BoundOrigin ProjectionAtom(BoundType type)
        => type.Kind == BoundTypeKind.AssociatedProjection && this.OwnedOrigin(type) is { } atom ? atom
            : throw new InvalidOperationException($"`{type}` is no unresolved projection, which alone has an atom for what it stores (InternalInvariant; PLAN G2264).");

    // SPEC 5.2.2, 15.2.3: the Origin that a borrow this body forms, exclusive or shared, takes of a Place whose Origin is `origin`: an
    // exclusive one takes each raw anchor the body formed, alone or as a meet's operand, in the exclusive mode (BoundOrigin.Exclusive), any
    // other Origin as it is. A Place names its anchor in the shared mode (PlaceOrigin, a published element's included), so the mode is the
    // former's: BorrowType's, or a former's whose Semantics is a pair's (one Origin in every case, exclusive where a case is:
    // BindSemanticsAdaptation, AdaptationFamily, FitsResult), keeps the Semantics (Shortened) or states no Type (ReceiverImage).
    [return: NotNullIfNotNull(nameof(origin))]
    private BoundOrigin? LentOrigin(BoundOrigin? origin, bool exclusive)
    {
        if (!exclusive || origin is null || !HasAnchor(origin))
        {
            return origin;
        }

        if (origin.Kind == OriginKind.Anchor)
        {
            return origin.Exclusive || origin.Body != this.formingBody ? origin
                : this.OriginAtom(origin.Binder!, OriginKind.Anchor, BoundOrigin.ExclusiveAnchorSlot, origin.Name);
        }

        var image = new LentImage(this);
        return this.MeetImage(origin, ref image, out _);
    }

    // LentOrigin's exclusive image of one atom.
    private readonly struct LentImage(Binding binding) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.LentOrigin(atom, exclusive: true);
    }

    // SPEC 13.5.6, 5.2.2: the Type of the borrow of `referent` in `semantics` this body forms, at the Origin of the Place it lends
    // (LentOrigin). Every former of a borrow layer whose mode may be exclusive takes it, and MirValidator checks that none is missed
    // (LendsRawShared); a substituted or written layer, and the access a Place is read through (AccessType), keeps its Origin.
    private BoundType BorrowType(SemanticsKind semantics, BoundType referent, BoundOrigin? origin)
        => this.types.Reference(semantics, referent, this.LentOrigin(origin, IsExclusive(semantics)));

    private BoundOrigin Meet(BoundOrigin a, BoundOrigin b)
    {
        if (a.Kind == OriginKind.Static || HeldAlone(a, b))
        {
            return b;
        }

        if (b.Kind == OriginKind.Static || HeldAlone(b, a))
        {
            return a;
        }

        return this.MeetOf([a, b]);
    }

    // The meet of `origins`, the union of their operands without `static`, interned once: `static` where nothing is left (what a signature closes,
    // where each is that), an atom alone where one is. The one union past Meet's shortcuts, for its two and for every operand's image of a meet (MeetImage).
    private BoundOrigin MeetOf(ReadOnlySpan<BoundOrigin> origins)
    {
        var capacity = 0;
        foreach (var origin in origins)
        {
            capacity += origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1;
        }

        var scratch = this.originScratch.Rent(capacity);
        try
        {
            var count = 0;
            foreach (var origin in origins)
            {
                Add(origin);
            }

            if (count <= 1)
            {
                return count != 0 ? scratch[0] : origins.ContainsAnyExcept(BoundOrigin.Closed) ? BoundOrigin.Static : BoundOrigin.Closed;
            }

            this.OriginProofMetrics?.Union();

            // Small Origin sets: insertion sort avoids a comparison delegate or boxed enumerator.
            for (var i = 1; i < count; i++)
            {
                var item = scratch[i];
                var j = i;
                while (j > 0 && CompareOrigins(item, scratch[j - 1]) < 0)
                {
                    scratch[j] = scratch[j - 1];
                    j--;
                }

                Debug.Assert(j == 0 || CompareOrigins(item, scratch[j - 1]) > 0, "Two atoms never share a place, so a set is interned once (InternalInvariant; PLAN G2872).");
                scratch[j] = item;
            }

            var hash = default(HashCode);
            for (var i = 0; i < count; i++)
            {
                hash.Add(RuntimeHelpers.GetHashCode(scratch[i]));
            }

            // The one find over the two levels (PassPart.Levels; PLAN G949 Stage 2 U4).
            var key = hash.ToHashCode();
            var levels = PassPart.Interned(this.Library, this.Library.Layer.Intersections, this.originExpressions);
            foreach (var level in levels)
            {
                if (level.TryGetValue(key, out var bucket) && Match(bucket, scratch, count) is { } found)
                {
                    return found;
                }
            }

            var open = levels.Open;
            if (!open.TryGetValue(key, out var into))
            {
                open.Add(key, into = new(1));
            }

            var created = new BoundOrigin(OriginKind.Intersection, operands: scratch.AsSpan(0, count).ToArray());
            into.Add(created);
            return created;

            static BoundOrigin? Match(List<BoundOrigin> bucket, BoundOrigin[] scratch, int count)
            {
                for (var i = 0; i < bucket.Count; i++)
                {
                    var candidate = bucket[i];
                    var equal = candidate.Operands.Count == count;
                    for (var j = 0; equal && j < count; j++)
                    {
                        equal = ReferenceEquals(candidate.Operands[j], scratch[j]);
                    }

                    if (equal)
                    {
                        return candidate;
                    }
                }

                return null;
            }

            void Add(BoundOrigin origin)
            {
                if (origin.Kind == OriginKind.Intersection)
                {
                    for (var i = 0; i < origin.Operands.Count; i++)
                    {
                        Add(origin.Operands[i]);
                    }

                    return;
                }

                if (origin.Kind == OriginKind.Static)
                {
                    return;
                }

                for (var i = 0; i < count; i++)
                {
                    if (ReferenceEquals(scratch[i], origin))
                    {
                        return;
                    }
                }

                scratch[count++] = origin;
            }
        }
        finally
        {
            this.originScratch.Return(scratch, clearArray: true);
        }
    }

    /// <summary>The `originAtoms` family's one accessor (DECISIONS BU-220): a kept interner, an owner's atoms (a Borrow's root occurrence,
    /// else the binder) in its module's NodeColumns at its SyntaxId, one KeyedRow of them by AtomKey, never reset; a renumbering
    /// moves the row with its owner. From the freeze (PLAN G949 S1-1; ruling 203 (4)) an atom a later step interns at an owner of the
    /// frozen library table, such as a library requirement member's Input atoms that an Item's call context interns at MIR time
    /// (RequirementItemContext, `Body` the forming body), is a program fact: a row of the program's (programAtoms: the same KeyedRow form
    /// at the owner's library id, emptied with the item contexts at an edit), found after the library's column, so the frozen layer holds
    /// no row a later step made. Its members keep the names and the tuple key its readers use.</summary>
    private readonly struct OriginAtomRows(Binding binding)
    {
        internal BoundOrigin this[(Koto Owner, OriginKind Kind, int Slot, Koto Binder, bool HasBorrowRoot) key]
        {
            set
            {
                var atom = Interned(value, key.Owner, new(key.Kind, key.Slot, key.HasBorrowRoot, key.Binder));
                if (!binding.PutProgramAtom(key.Owner, atom))
                {
                    KeyedRow.Put(ref HirTables.Of(key.Owner).Families.OriginAtoms.Ref(key.Owner.SyntaxId), atom, AtomKey, ref binding.originRowProbes);
                }
            }
        }

        internal bool TryGetValue((Koto Owner, OriginKind Kind, int Slot, Koto Binder, bool HasBorrowRoot) key, [NotNullWhen(true)] out BoundOrigin? origin)
        {
            origin = key.Owner.SyntaxOwner is { } table ? binding.FindAtom(HirTables.In(table).Families.OriginAtoms, key.Owner, new(key.Kind, key.Slot, key.HasBorrowRoot, key.Binder)) : null;
            return origin is not null;
        }

        internal void Add((Koto Owner, OriginKind Kind, int Slot, Koto Binder, bool HasBorrowRoot) key, BoundOrigin origin)
        {
            if (this.TryGetValue(key, out _))
            {
                throw new ArgumentException($"An atom is already interned at {key}.", nameof(key));
            }

            this[key] = origin;
        }
    }

    // AtomKey's value, ordered for KeyedRow: kind, slot and HasBorrowRoot first (a row with one binder keeps that order), then the
    // binder as CompareOrigins orders it last (CompareNodes); its equality is the binder's reference.
    private readonly record struct AtomRowKey(OriginKind Kind, int Slot, bool HasBorrowRoot, Koto? Binder) : IComparable<AtomRowKey>
    {
        public int CompareTo(AtomRowKey other)
        {
            var order = ((int)this.Kind).CompareTo((int)other.Kind);
            order = order != 0 ? order : this.Slot.CompareTo(other.Slot);
            order = order != 0 ? order : this.HasBorrowRoot.CompareTo(other.HasBorrowRoot);
            return order != 0 || ReferenceEquals(this.Binder, other.Binder) ? order
                : this.Binder is not { } left ? -1 : other.Binder is not { } right ? 1 : CompareNodes(left, right);
        }
    }
}
