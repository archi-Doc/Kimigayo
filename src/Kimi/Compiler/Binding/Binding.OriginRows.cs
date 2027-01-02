// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The producer of the C1-F4 view, under its contract (TyCtxt.Origins.cs; 2a0-D §2-§4 with DECISIONS R4-M101): one walk over the
// obligations on a pass's first read, each Origin row in the unit of the body Binding formed it in (BindingObligation.Body); a body's slice
// on its first read, a constructor's own rows then its layer's (E4), each row's Site converted once to the SourceRef MIR names syntax by
// (DECISIONS R4-M113). The slice's atom table is Binding.OriginRows.Atoms.cs's, the body's fixed-fixed oracle Binding.OriginRows.Oracle.cs's.
// Input: the pass's obligations of the body-origin deadline. Output:
// OriginRows (a body's OriginRowSet with its ValueBinders; the layer key's is its layer body's, the one source of that slice, DECISIONS
// R7-M115).
// A place's region (SPEC 14.9.2) is read in a row as its value, as a call's is, but where the row asks it more than its end gave it (AsksMore); a relation that a part's
// fit states is no row again (StatedByParts).
// Invariants: a slice is read-only for consumers and filled only through IOriginRowSetBuilder; a row formed with no body is in no slice
// (DECISIONS BU-26); storage is kept across passes. The view is its own validator (DECISIONS BU-102). Its contract: no row with no body
// is left (the declaration judge consumes every one whose ends are declaration atoms, and a header or a nested signature's per-call row
// formed in a body names no other, R4-M101 E1, BU-89, R7-O3 U-O3);
// a case binder is its body's (only a declaration declares a pair binder, so the binders at a use are its body root's); every atom has a
// class and none is Dependent (a body stamps each non-declaration atom it forms, E1; only a Binding failure leaves an Unbound or pending
// atom, R4-M118: the intake completes a deferred result slot's atom Final proved first, InternAtom, R7-O2 O2-F); a unit names a non-Fixed atom of its own part or of none (an atom's part is its forming unit's, E4, and one body forms
// a meet's operands). A break throws at its site in a complete compilation, ending the check as CheckFaulted_Kd (BrokenContract); the
// pass's state is stored only after its check passes, so every later read throws again. In an incomplete compilation such a state rests
// on a Binding failure (SPEC 23.1.2, R4-M118) and the view keeps it. Unverified (R4-M118, BU-102): an Unbound atom left by path d
// (PendingAssociatedType's early return) or at a use outside its owner's subtree that OriginAtUse cannot resolve, which only the throw
// closes; showing that a later bind completes every Type that return leaves or an Error rests on it, and that no row or atom names an
// Unbound atom outside its owner's subtree, verifies them.
// Must not: judge a relation, decode a slot for MIR, or keep a broken contract for a later reader.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The pass's rows by body, each unit's in obligation order (ends resolved and canonical, Condition in the body's binder order), the
    // slices read so far this pass, and reused scratch; their storage is kept across passes.
    private readonly Dictionary<ExecutableBody, int> originUnitIndex = [];
    private readonly List<List<OriginRowDraft>> originUnits = [];
    private readonly Dictionary<ExecutableBody, int> originSliceIndex = [];
    private readonly List<OriginRowSet> originSlices = [];

    private int originUnitCount;
    private int originSliceCount;
    private ulong originRowsVersion;

    // The producer's access to a slice it fills; consumers read a slice only through its read-only members (immutable after Bind).
    private interface IOriginRowSetBuilder
    {
        List<OriginRow> Rows { get; }

        List<OriginAtomEntry> Atoms { get; }

        // Each atom's table index, and its part (1 own, 2 layer, 0 none): its forming unit's (PartOf).
        Dictionary<BoundOrigin, int> Index { get; }

        // Each meet read as the premise graph has it (DistinctOperands; PLAN G2801), once per slice, its operands' values among them.
        Dictionary<BoundOrigin, BoundOrigin> Distinct { get; }

        List<byte> Parts { get; }

        // The slice's ValueBinders, none until its first read (Binding.ValueBinders).
        BorrowPattern? ValueBinders { get; set; }

        void Reset(ExecutableBody body, ExecutableBody layer);

        // Ends the body's own rows: the layer's rows, if any, follow.
        void EndOwnRows();
    }

    // A body's slice, materialized on its first read this pass: its unit's rows, then for a constructor's own body its layer's (R4-M101 E4).
    internal OriginRowSet OriginRows(ExecutableBody body)
    {
        this.PrepareOriginRows();
        body = AccessorBody(body);
        if (this.originSliceIndex.TryGetValue(body, out var index))
        {
            return this.originSlices[index];
        }

        if (this.originSliceCount == this.originSlices.Count)
        {
            this.originSlices.Add(new());
        }

        var slice = this.originSlices[this.originSliceCount];
        IOriginRowSetBuilder builder = slice;

        // E4: the layer's initializers run in the constructor's own body, never in the template of one of its defaults (the body key decides).
        var layer = AdtDef.IsConstructor(body.Definition) && body.Index < 0 ? LayerOf(body.Definition!) : default;
        builder.Reset(body, layer);
        this.AddOriginRows(slice, body, 1);
        builder.EndOwnRows();
        if (layer.IsBody)
        {
            this.AddOriginRows(slice, layer, 2);
        }

        this.originSliceIndex.Add(body, this.originSliceCount++); // Once its atoms passed their checks (BU-102).
        return slice;
    }

    // RS-6b (§2, M's rulings 2.2 and 4.2, amended by M's o757 ruling 47): a body's ValueBinders, the binders the values and the premises its
    // view reads depend on. A nested body's: every binder of its definition's cases (VaryingBinders; SPEC 8.15.2), as it may name a region of a body around it (row 6) at an end of its
    // rows, in a premise or in the Type of a place that it borrows through, and reads its value in the one case that a class stands for. The values of its own: the union of Table.Binders
    // over its own call regions fixed at their calls, a layer's included (CallRegionsFixedIn: row 5), never the slice's atoms, which A5
    // extends after formation. The readers of a value: each binder of the body where one of its regions is taken in one case and not in another
    // (TakenBinders), and those of the value taken where A5 relates a row to it (TakenValueBinders, asked of the ends that the slice's rows gave it), as A5 asks
    // both of a class's least case alone (ReadsShorter, ReadOperandImage). The premises: the binders an edge of the body's own oracle
    // fixes as no borrow, whatever its rule (OriginPremiseClosure.OwnerCases), read from `relations`, that oracle, which A5 holds open for the body; none for a body with one view,
    // whose cases no binder splits. Formed at its first read, once no body is being bound, and kept on the slice (a body's table holds once
    // its slice forms; nothing Table.Binders reaches moves the region-graph version after Bind). A5 reads it
    // as its classes' key and F (MirOrigins.Classify), so each pair that the oracle's graph writes of an enclosing region by case (AddRegionPairs) is followed in the class of that case.
    internal BorrowPattern ValueBinders(ExecutableBody body, UniversalRelations? relations)
    {
        var slice = this.OriginRows(body);
        IOriginRowSetBuilder builder = slice;
        if (builder.ValueBinders is { } formed)
        {
            return formed;
        }

        var binders = relations?.OwnerCases ?? BorrowPattern.None;
        if (relations is not null && EvaluatingBody(slice.Body).IsBody)
        {
            binders |= this.VaryingBinders(slice.Body.Definition!.Declaration) ?? BorrowPattern.None;
        }

        for (var i = 0; i < slice.Atoms.Count; i++)
        {
            var atom = slice.Atoms[i].Atom;
            binders |= RegionIn(atom, slice.Body) ? this.TakenValueBinders(atom, false) : BorrowPattern.None;
            for (var k = 0; k < atom.Operands.Count; k++)
            {
                binders |= RegionIn(atom.Operands[k], slice.Body) ? this.TakenValueBinders(atom.Operands[k], true) : BorrowPattern.None;
            }
        }

        for (var part = slice.Body; part.IsBody; part = part == slice.Body ? slice.Layer : default)
        {
            foreach (var region in this.CallRegionsFixedIn(part))
            {
                binders |= this.Table.Binders(region) | this.TakenBinders(region);
            }
        }

        builder.ValueBinders = binders;
        return binders;
    }

    // MIR keys a Getter or Setter by the function its calls target; the formation context names the accessor itself.
    private static ExecutableBody AccessorBody(ExecutableBody body)
        => body.Definition?.Declaration is FunctionKoto view && HirTables.Accessor(view)?.SignatureSymbol is { } accessor ? new(accessor) : body;

    // The declaration a body's premises and pair binders start from: its definition's, a layer's struct, a module's generated function.
    private Koto? BodyRoot(ExecutableBody body)
    {
        var modules = this.compilation.SourceModules;
        return body.Definition?.Declaration ?? ((uint)body.Index < (uint)modules.Length ? modules[body.Index].GeneratedFunction : null);
    }

    // DECISIONS BU-102: a broken view contract throws in a complete compilation, without recovery (CheckFaulted_Kd, as Readable's); in
    // an incomplete one the state rests on a Binding failure (SPEC 23.1.2, R4-M118) and the view keeps it.
    private void BrokenContract(Koto site)
    {
        if (this.Result.IsComplete)
        {
            throw new InvalidOperationException($"The C1-F4 view's contract is broken at `{site}` in a complete compilation (InternalInvariant; BU-102).");
        }
    }

    // The walk: every Origin obligation of the body-origin deadline, each in its body's unit, but what a call that no use selected owes
    // (IsUnselected); a declaration's row is a broken contract.
    private void PrepareOriginRows()
    {
        if (this.originRowsVersion == this.storageVersion)
        {
            return;
        }

        (this.originUnitCount, this.originSliceCount) = (0, 0);
        this.originUnitIndex.Clear();
        this.originSliceIndex.Clear();
        foreach (var obligation in this.obligationsView)
        {
            if (obligation is not { Kind: BindingObligationKind.OriginOutlives, Deadline: BindingDeadline.BodyOrigins } ||
                obligation is not { Longer: { } longer, Shorter: { } shorter } || (obligation.OnOpenPath && this.Refused(this.VerdictUse(obligation.Use))) || this.IsUnselected(obligation.Use))
            {
                continue;
            }

            if (!obligation.Body.IsBody)
            {
                // DECISIONS BU-26, BU-89: Binding's declaration judge consumes every row formed with no body whose ends are Unbound or
                // fixed in its frame (JudgeDeclarationRows), so a remaining one is a broken contract.
                this.BrokenContract(obligation.Use);
                continue;
            }

            var supplier = longer; // As formed (R4-M133): the adapter shows its Borrow (OriginRow.Supplier).
            longer = this.AsksPlace(longer) && (obligation.Equality || this.AsksMore(longer, shorter, obligation)) ? longer : this.OriginAtUse(longer, obligation);
            shorter = obligation.Equality && this.AsksPlace(shorter) ? shorter : this.OriginAtUse(shorter, obligation);
            if (!ReferenceEquals(longer, shorter) && !FailedPlace(longer) && !FailedPlace(shorter) && !this.StatedByParts(longer, shorter) && !AskedInside(obligation, longer, shorter))
            {
                var source = obligation.Clause is not null ? OriginRowSource.Declared : obligation.WellFormed ? OriginRowSource.WellFormed : OriginRowSource.Fit;
                var cases = this.InBody(obligation.Cases, obligation.Use, obligation.Body);
                var unit = this.OriginUnit(obligation.Body);
                unit.Add(new(obligation.Site ?? obligation.Use, longer, shorter, obligation.Equality, source, obligation.Clause, obligation.Type, cases, obligation.FixedBy, supplier));
                this.AddRegionValueRows(unit, longer, obligation, cases);
                this.AddRegionValueRows(unit, shorter, obligation, cases);
            }
        }

        this.originRowsVersion = this.storageVersion; // Once the walk passed its checks (BU-102).

        // SPEC 15.6.5, 23.1.2 (PLAN G4317): a literal's row (FormBodyRows), whose site is a relation of the literal's body, between two Origins that are fixed in the body around: that body inferred
        // neither from it, so the relation is the nested body's alone, whose own row asks it. No other row may have this shape: it would be asked by none.
        static bool AskedInside(in BindingObligation row, BoundOrigin longer, BoundOrigin shorter)
            => row is { Use: FunctionKoto { IsAnonymous: true } literal, Site: { } site } && !ReferenceEquals(site, literal) && IsWithin(site, literal) &&
                FixedIn(longer, row.Body) && FixedIn(shorter, row.Body);

        bool FailedPlace(BoundOrigin end) => IsPlaceRegion(end) && this.RecordedFailure(end.Binder!) != BindingRequirement.None; // 23.1.2: the row rests on the root's record.
    }

    // PLAN G492-a (ii), the owner's O-363 (a): a row that names a region of its own body that has a value as the region (a comparison's row
    // over one published as an inclusion, EqualValue) names an inference variable no other row of the body names (they read its value). Its
    // value, which the declaration fixes, is its bound: the row `value outlives region` beside it, in its cases, so A5 solves
    // the region from the value and the row alone (the region stays the region; SPEC 15.3.4). The value is the published one
    // (Binding.LocalRegions.cs): one row per published entry, `entry outlives region` in the obligation's cases where the entry
    // stands (RegionEntry.Cases), the entry completed and its receivers resolved: in each
    // case their conjunction is the value there outliving the region (SPEC 15.3.6's solver law). A region of another body (an
    // enclosing one, fixed in a nested body, DECISIONS BU-28) and any other end form no row, nor does a region that each class reads as
    // its value (ReadByCase): the row would relate the value to itself, and an operand of it that gives nothing (SPEC 15.3.6) to the
    // value, a second relation into the last end of a chain at a place whose own relation holds (15.6.5).
    private void AddRegionValueRows(List<OriginRowDraft> unit, BoundOrigin end, in BindingObligation obligation, RegionCases cases)
    {
        var parts = end.Kind == OriginKind.Intersection ? end.Operands.Count : 1;
        for (var i = 0; i < parts; i++)
        {
            var region = parts == 1 ? end : end.Operands[i];
            if (region.Body == obligation.Body && !this.ReadByCase(region, obligation.Body) && this.Region(region) is { Published.IsEmpty: false } row)
            {
                foreach (var entry in row.Published)
                {
                    unit.Add(new(obligation.Site ?? obligation.Use, this.ResolveReceiver(this.CompletedOrigin(entry.Origin)), region, false, OriginRowSource.Fit, null, null, cases.And(entry.Cases), null, entry.Origin));
                }
            }
        }
    }

    private List<OriginRowDraft> OriginUnit(ExecutableBody body)
    {
        if (this.originUnitIndex.TryGetValue(body, out var index))
        {
            return this.originUnits[index];
        }

        if (this.originUnitCount == this.originUnits.Count)
        {
            this.originUnits.Add([]);
        }

        var unit = this.originUnits[this.originUnitCount];
        unit.Clear();
        this.originUnitIndex.Add(body, this.originUnitCount++);
        return unit;
    }

    private void AddOriginRows(OriginRowSet slice, ExecutableBody unit, byte part)
    {
        if (!this.originUnitIndex.TryGetValue(unit, out var index))
        {
            return;
        }

        IOriginRowSetBuilder builder = slice;
        foreach (var draft in this.originUnits[index])
        {
            var longer = this.InternAtom(slice, draft.Longer, draft.Site, part);
            var shorter = this.InternAtom(slice, draft.Shorter, draft.Site, part);
            builder.Rows.Add(new(SourceRef.Of(draft.Site), longer, shorter, draft.Equality, draft.Source, draft.Clause, draft.Destination, draft.Cases, draft.FixedBy, draft.Supplier));
        }
    }

    /// <summary>A body's slice of the view: its rows, a constructor's layer rows from <see cref="LayerStart"/>, and its atom table.</summary>
    internal sealed class OriginRowSet : IOriginRowSetBuilder
    {
        private readonly List<OriginRow> rows = [];
        private readonly List<OriginAtomEntry> atoms = [];
        private readonly Dictionary<BoundOrigin, int> index = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<BoundOrigin, BoundOrigin> distinct = new(ReferenceEqualityComparer.Instance);
        private readonly List<byte> parts = [];
        private BorrowPattern? valueBinders; // Binding.ValueBinders, none until its first read.

        List<OriginRow> IOriginRowSetBuilder.Rows => this.rows;

        List<OriginAtomEntry> IOriginRowSetBuilder.Atoms => this.atoms;

        Dictionary<BoundOrigin, int> IOriginRowSetBuilder.Index => this.index;

        Dictionary<BoundOrigin, BoundOrigin> IOriginRowSetBuilder.Distinct => this.distinct;

        List<byte> IOriginRowSetBuilder.Parts => this.parts;

        BorrowPattern? IOriginRowSetBuilder.ValueBinders { get => this.valueBinders; set => this.valueBinders = value; }

        internal ExecutableBody Body { get; private set; }

        /// <summary>Gets the layer whose rows follow <see cref="LayerStart"/>, judged with its oracle (DECISIONS R4-M101 E4); no body when none.</summary>
        internal ExecutableBody Layer { get; private set; }

        internal int LayerStart { get; private set; }

        internal IReadOnlyList<OriginRow> Rows => this.rows;

        internal IReadOnlyList<OriginAtomEntry> Atoms => this.atoms;

        void IOriginRowSetBuilder.Reset(ExecutableBody body, ExecutableBody layer)
        {
            (this.Body, this.Layer, this.LayerStart, this.valueBinders) = (body, layer, 0, null);
            this.rows.Clear();
            this.atoms.Clear();
            this.index.Clear();
            this.distinct.Clear();
            this.parts.Clear();
        }

        void IOriginRowSetBuilder.EndOwnRows() => this.LayerStart = this.rows.Count;

        /// <summary>Gets whether an atom belongs to the layer's part (DECISIONS R4-M101 E4, R4-M114, BU-102): a non-Fixed atom a Field
        /// initializer formed; a Fixed atom is shared by both parts.</summary>
        /// <param name="atom">The atom's index.</param>
        /// <returns>Whether it is the layer's.</returns>
        internal bool InLayer(int atom) => this.parts[atom] == 2 && this.atoms[atom].Kind != OriginAtomKind.Fixed;
    }

    // A row of a body's unit before its slice indexes its ends.
    private readonly record struct OriginRowDraft(
        Koto Site,
        BoundOrigin Longer,
        BoundOrigin Shorter,
        bool Equality,
        OriginRowSource Source,
        Koto? Clause,
        BoundType? Destination,
        RegionCases Cases,
        Koto? FixedBy,
        BoundOrigin Supplier);
}
