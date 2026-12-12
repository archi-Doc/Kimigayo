// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The producer of the C1-F4 view, under its contract (TyCtxt.Origins.cs; 2a0-D §2-§4 with DECISIONS R4-M101): one walk over the
// obligations on a pass's first read, each Origin row in the unit of the body Binding formed it in (BindingObligation.Body); a body's slice
// on its first read, a constructor's own rows then its layer's (E4), each row's Site converted once to the SourceRef MIR names syntax by
// (DECISIONS R4-M113). The slice's atom table is Binding.OriginRows.Atoms.cs's, the body's fixed-fixed oracle Binding.OriginRows.Oracle.cs's.
// Input: the pass's obligations of the body-origin deadline. Output: OriginRows (a body's OriginRowSet; the layer key's is its layer
// body's, the one source of that slice, DECISIONS R7-M115).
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

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The pass's rows by body, each unit's in obligation order (ends resolved and canonical, CaseMask in the body's binder order), the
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

        List<byte> Parts { get; }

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

    // The walk: every Origin obligation of the body-origin deadline, each in its body's unit; a declaration's row is a broken contract.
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
                obligation is not { Longer: { } longer, Shorter: { } shorter })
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
            longer = this.CanonicalOrigin(this.OriginAtUse(longer, obligation));
            shorter = this.CanonicalOrigin(this.OriginAtUse(shorter, obligation));
            if (!ReferenceEquals(longer, shorter))
            {
                var source = obligation.Clause is not null ? OriginRowSource.Declared : obligation.WellFormed ? OriginRowSource.WellFormed : OriginRowSource.Fit;
                var mask = this.BodyCaseMask(obligation.Condition, obligation.Use, obligation.Body);
                var unit = this.OriginUnit(obligation.Body);
                OriginRowDraft row = new(obligation.Site ?? obligation.Use, longer, shorter, obligation.Equality, source, obligation.Clause, obligation.Type, mask, obligation.FixedBy, supplier);
                unit.Add(row);
                this.AddRegionValueRows(unit, longer, obligation, mask);
                this.AddRegionValueRows(unit, shorter, obligation, mask);
                this.AddCallValueRows(unit, row, obligation.Body);
                if (obligation.Equality)
                {
                    this.AddCallValueRows(unit, row with { Longer = shorter, Shorter = longer, Supplier = obligation.Shorter }, obligation.Body);
                }
            }
        }

        this.originRowsVersion = this.storageVersion; // Once the walk passed its checks (BU-102).
    }

    // PLAN G492-a (ii), the owner's O-363 (a): a row that names a `let` region of its own body as the region (a comparison's row; the
    // owner's O-397 (A): a nested signature's written result formed where written, whose occurrence lies in the nested signature, so
    // its clause names the region, PLAN G962) names an inference variable no other row of the body names (they read its value). Its
    // value, which the declaration fixes, is its bound: the row `value outlives region` beside it, under its condition, so A5 solves
    // the region from the value and the row alone (the region stays the region; SPEC 15.3.4). The value is the published one
    // (Binding.LocalRegions.cs), its receivers resolved (RegionValue); a region of another body (an enclosing one, fixed in a nested
    // body, DECISIONS BU-28) and any other end form no row.
    private void AddRegionValueRows(List<OriginRowDraft> unit, BoundOrigin end, in BindingObligation obligation, ulong mask)
    {
        var parts = end.Kind == OriginKind.Intersection ? end.Operands.Count : 1;
        for (var i = 0; i < parts; i++)
        {
            var region = parts == 1 ? end : end.Operands[i];
            if (region.Body == obligation.Body && this.Region(region) is { Value: { } value })
            {
                unit.Add(new(obligation.Site ?? obligation.Use, this.CanonicalOrigin(this.RegionValue(region)!), region, false, OriginRowSource.Fit, null, null, mask, null, value));
            }
        }
    }

    // RS-F4 (SPEC 8.15.2, 15.3.6, 15.6.5): a row whose shorter end names a region fixed at its call that is a fixed Origin in the row's least
    // case (the row's own binders alone borrows), not in every one: a bound only some cases have is a finite Origin or an inferred region, so
    // the region's one class is Inferred (ClassifyAtom) and A5 judges no case's value. Beside it stands, for each fixed or finite Origin the
    // longer end reaches (itself, or a region's sources, each in its cases: LocalRegionSources), the row `origin outlives value` in the least
    // case that has both, with the end's value there. Together they judge what the cases require: a case with more borrows only adds
    // operands to the value's meet, which the Origin then outlives too (15.3.6), and a case without a fixed value has none above it. The
    // longer end itself is no such Origin where it is a region: its own value differs by case too (a chain of such calls). A value holding
    // the Origin is proven by the meet's law and adds no row. A temporary structure: removed when RS-6 reads the region's value per class.
    private void AddCallValueRows(List<OriginRowDraft> unit, in OriginRowDraft row, ExecutableBody body)
    {
        if (this.FixedEnd(row.Shorter, ulong.MaxValue, body) is not null || this.FixedEnd(row.Shorter, row.CaseMask, body) is null)
        {
            return;
        }

        var parts = row.Longer.Kind == OriginKind.Intersection ? row.Longer.Operands.Count : 1;
        for (var i = 0; i < parts; i++)
        {
            var longer = parts == 1 ? row.Longer : row.Longer.Operands[i];
            RegionEntry own = new(longer, 0);
            scoped var reached = this.LocalRegionSources(longer);
            if (reached.IsEmpty && !IsLocalRegion(longer))
            {
                reached = new(in own);
            }

            foreach (var (origin, condition) in reached)
            {
                if (this.FixedEnd(row.Shorter, row.CaseMask | condition, body) is { } value && !HoldsOrigin(value, origin))
                {
                    unit.Add(row with { Longer = origin, Shorter = value, Equality = false, CaseMask = row.CaseMask | condition, Supplier = ReferenceEquals(origin, row.Longer) ? row.Supplier : origin });
                }
            }
        }
    }

    // The fixed Origin a row's end is in `body` in the cases whose borrows include `borrows`, each region fixed at its call that it names read
    // at its value there (FixedCallValue); null where an operand is none.
    private BoundOrigin? FixedEnd(BoundOrigin end, ulong borrows, ExecutableBody body)
    {
        if (FixedIn(end, body))
        {
            return end;
        }

        if (end.Kind != OriginKind.Intersection)
        {
            return this.FixedAtCall(end) ? this.FixedCallValue(end, borrows) : null;
        }

        var result = BoundOrigin.Static;
        for (var i = 0; i < end.Operands.Count; i++)
        {
            if (this.FixedEnd(end.Operands[i], borrows, body) is not { } operand)
            {
                return null;
            }

            result = this.Meet(result, operand);
        }

        return result;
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
            builder.Rows.Add(new(SourceRef.Of(draft.Site), longer, shorter, draft.Equality, draft.Source, draft.Clause, draft.Destination, draft.CaseMask, draft.FixedBy, draft.Supplier));
        }
    }

    /// <summary>A body's slice of the view: its rows, a constructor's layer rows from <see cref="LayerStart"/>, and its atom table.</summary>
    internal sealed class OriginRowSet : IOriginRowSetBuilder
    {
        private readonly List<OriginRow> rows = [];
        private readonly List<OriginAtomEntry> atoms = [];
        private readonly Dictionary<BoundOrigin, int> index = new(ReferenceEqualityComparer.Instance);
        private readonly List<byte> parts = [];

        List<OriginRow> IOriginRowSetBuilder.Rows => this.rows;

        List<OriginAtomEntry> IOriginRowSetBuilder.Atoms => this.atoms;

        Dictionary<BoundOrigin, int> IOriginRowSetBuilder.Index => this.index;

        List<byte> IOriginRowSetBuilder.Parts => this.parts;

        internal ExecutableBody Body { get; private set; }

        /// <summary>Gets the layer whose rows follow <see cref="LayerStart"/>, judged with its oracle (DECISIONS R4-M101 E4); no body when none.</summary>
        internal ExecutableBody Layer { get; private set; }

        internal int LayerStart { get; private set; }

        internal IReadOnlyList<OriginRow> Rows => this.rows;

        internal IReadOnlyList<OriginAtomEntry> Atoms => this.atoms;

        void IOriginRowSetBuilder.Reset(ExecutableBody body, ExecutableBody layer)
        {
            (this.Body, this.Layer, this.LayerStart) = (body, layer, 0);
            this.rows.Clear();
            this.atoms.Clear();
            this.index.Clear();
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
        ulong CaseMask,
        Koto? FixedBy,
        BoundOrigin Supplier);
}
