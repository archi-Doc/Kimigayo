// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1402, CS1591 // Shared semantic vocabulary.

public enum GenericSlotKind : byte
{
    Type,
    Pair,
    Length,
}

public enum OriginKind : byte
{
    Static,
    Parameter,
    Input,
    Inference,
    Intersection,
    Projection,
    Unbound,

    // SPEC 5.2.2: the fresh anchor of a raw Place borrow; Binder is the borrow. It has no upper bound, so it fits every
    // destination like static, while ownership analysis checks the borrow's Loan and those derived from it under the anchor.
    Anchor,

    // SPEC 5.7 (DECISIONS BU-24): `self` on a raw layer in inline storage, the holding value; only in declared Field and payload
    // Types, never in an instance's stored Types; every read replaces it (Binding.ReadHolder).
    Holder,

    // SPEC 15.3.4 (DECISIONS BU-100): the Origin of a slot of a binding set that a Constraint names, that its declaration holds and that
    // no relation fixes; Binder is the set occurrence, Slot the set Type's aggregate slot, Name the set's (shown `set.slot`). A fixed
    // Origin about which only its declaration's clauses say anything: no caller, conformance or nested signature substitutes it, and
    // storage rejects it.
    ConstraintSet,
}

public enum OriginVariance : byte
{
    Unused,
    Covariant,
    Contravariant,
    Invariant,
}

public enum LoanRequirement : byte
{
    None,
    Ref,
    Uniq,
}

/// <summary>A declared slot's Loan requirement over the Semantics cases of its declaration's pair binders (SPEC 15.3.5; DECISIONS BU-44):
/// <see cref="Unconditional"/> in every case, joined in one case with the class of each binder in <see cref="Binders"/> that the case
/// gives a borrow Semantics (`ref` for ref and objref, `uniq` for uniq and objuniq), and with the use of each row in
/// <see cref="Projections"/> (SPEC 15.3.5 stored projections). A binder member is a pair binder's ordinal among the pair slots of the
/// schema listing the slot (own then inherited; Type slots take none), for a binder admitting a borrow; a projection member is a row of
/// that schema's <see cref="DeclarationSchema.StoredProjections"/> naming the slot. Binding.RequirementAt reads it at an instance.</summary>
/// <param name="Unconditional">The requirement in every case.</param>
/// <param name="Binders">The pair binders whose borrow cases use the slot.</param>
/// <param name="Projections">The stored-projection rows naming the slot.</param>
public readonly record struct SlotRequirement(LoanRequirement Unconditional, OrdinalSet Binders, OrdinalSet Projections);

/// <summary>A row of a declaration's stored-projection table (SPEC 15.3.5 stored projections; G1466 part 2): a projection the
/// declaration's storage holds, in the declaration's formals, or with no projection the cut, a row with no decided value (Q3 (A)).
/// A slot's <see cref="SlotRequirement.Projections"/> numbers the rows naming it.</summary>
/// <param name="Projection">The projection, an AssociatedProjection or RestedProjection; null for the cut.</param>
/// <param name="Site">Where the declaration's storage holds it, or where the cut is.</param>
/// <param name="Set">The requirement works whose tables the row has entered (C1's cut; work ordinals of the fixed point's call).</param>
/// <param name="Fixed">Whether the row is a fixed-argument row (SPEC 15.2.3): a `static`, which no slot holds, is among its Origin
/// arguments (Binding.FixedArgument), or it maps or cuts a nested row that is one; a slot's `static` argument makes none.</param>
public readonly record struct StoredProjection(BoundType? Projection, Koto Site, OrdinalSet Set, bool Fixed);

/// <summary>A set of ordinals, such as the pair-slot ordinals of a <see cref="SlotRequirement"/>'s binders (DECISIONS BU-44), with no width
/// limit: ordinals below 64 inline and the others in words beyond them, word i holding ordinals 64 + 64i to 127 + 64i. Sets compare by
/// their members. Every operation on a set goes through these members. A set beyond 64 is built (<see cref="Union"/>) only by the
/// requirement fixed point, into its holder's buffer (a slot's, a stored-projection row's, the cut summary's) or a reused scratch one,
/// and by the completed-argument rows (CompletedArgumentRows.Add, D4), into the row's words, empty on each pass: one array per pass per
/// node there.</summary>
public readonly struct OrdinalSet : IEquatable<OrdinalSet>
{
    private readonly ulong low;
    private readonly ulong[]? high;

    internal OrdinalSet(ulong low, ulong[]? high) => (this.low, this.high) = (low, high);

    /// <summary>Gets a value indicating whether the set has no member.</summary>
    public bool IsEmpty => this.Next(0) < 0;

    // The words beyond the 64th ordinal, the buffer a slot's own set is built into (OriginParameter.Absorb).
    internal ulong[]? Words => this.high;

    /// <summary>Tests two sets for equal members.</summary>
    /// <param name="left">A set.</param>
    /// <param name="right">Another set.</param>
    /// <returns>Whether their members are equal.</returns>
    public static bool operator ==(OrdinalSet left, OrdinalSet right) => left.Equals(right);

    /// <summary>Tests two sets for different members.</summary>
    /// <param name="left">A set.</param>
    /// <param name="right">Another set.</param>
    /// <returns>Whether their members differ.</returns>
    public static bool operator !=(OrdinalSet left, OrdinalSet right) => !left.Equals(right);

    /// <summary>Gets the least member at or after an ordinal, for iteration without allocation.</summary>
    /// <param name="ordinal">The least ordinal to consider, 0 or more.</param>
    /// <returns>The member, or -1 when none remains.</returns>
    public int Next(int ordinal)
    {
        if (ordinal < 64 && (this.low >> ordinal) != 0)
        {
            return ordinal + System.Numerics.BitOperations.TrailingZeroCount(this.low >> ordinal);
        }

        for (var i = Math.Max(ordinal - 64, 0) / 64; this.high is not null && i < this.high.Length; i++)
        {
            var skip = Math.Max(ordinal - 64 - (64 * i), 0);
            if ((this.high[i] >> skip) != 0)
            {
                return 64 + (64 * i) + skip + System.Numerics.BitOperations.TrailingZeroCount(this.high[i] >> skip);
            }
        }

        return -1;
    }

    /// <inheritdoc/>
    public bool Equals(OrdinalSet other)
    {
        for (var i = 0; i < Math.Max(this.high?.Length ?? 0, other.high?.Length ?? 0); i++)
        {
            if (Word(this.high, i) != Word(other.high, i))
            {
                return false;
            }
        }

        return this.low == other.low;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is OrdinalSet other && this.Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = this.low.GetHashCode();
        for (var i = 0; this.high is not null && i < this.high.Length; i++)
        {
            hash = this.high[i] == 0 ? hash : HashCode.Combine(hash, i, this.high[i]);
        }

        return hash;
    }

    // The set of one ordinal; one beyond 63 in `words`, the caller's array for it (a Binding keeps one per ordinal, so a warm pass
    // allocates nothing).
    internal static OrdinalSet Of(int ordinal, ulong[]? words)
    {
        if (words is null)
        {
            return new(1UL << ordinal, null);
        }

        words[(ordinal - 64) / 64] = 1UL << ((ordinal - 64) % 64);
        return new(0, words);
    }

    // The empty set over this set's words, cleared and kept for a new pass of the fixed point (OriginParameter.ResetRequirement).
    internal OrdinalSet Cleared()
    {
        if (this.high is not null)
        {
            Array.Clear(this.high);
        }

        return new(0, this.high);
    }

    // The union with `other`, whether `other` added a member; beyond 64 built into `buffer`, the caller's (a holder's own words, a scratch
    // one), reused and grown only when an ordinal needs a word it lacks. Each word is read before it is written, so either set may live
    // there; a set another holds is never written.
    internal OrdinalSet Union(OrdinalSet other, ref ulong[]? buffer, out bool added)
    {
        added = (other.low & ~this.low) != 0;
        for (var i = 0; !added && other.high is not null && i < other.high.Length; i++)
        {
            added = (other.high[i] & ~Word(this.high, i)) != 0;
        }

        var words = Math.Max(this.high?.Length ?? 0, other.high?.Length ?? 0);
        if (!added || words == 0)
        {
            return added ? new(this.low | other.low, null) : this;
        }

        var target = buffer is not null && buffer.Length >= words ? buffer : new ulong[words];
        for (var i = 0; i < target.Length; i++)
        {
            target[i] = Word(this.high, i) | Word(other.high, i);
        }

        buffer = target;
        return new(this.low | other.low, target);
    }

    private static ulong Word(ulong[]? words, int i) => words is not null && i < words.Length ? words[i] : 0;
}

public enum BindingObligationKind : byte
{
    OriginOutlives,
    OriginInference,
    TypeRole,
    TypeFormation,

    /// <summary>An erasure's Owned condition at <c>Use</c>, the converted value, whose proof read a region with no answer yet while a body
    /// is bound; <c>Type</c> is its subject, judged under Finality at the Final pass (SPEC 7.7.4, 15.8.1, 15.2.3, 8.3.3). With
    /// <see cref="OriginDischarge.ResultDefault"/>, a result slot's default at <c>Use</c>, the slot, with no <c>Type</c>.</summary>
    Owned,
}

public enum BindingDeadline : byte
{
    Definition,
    BodyOrigins,
    Instantiation,
}

/// <summary>The check that discharges an Origin obligation, recorded where the rule that requires it creates it (PLAN G74 U4).</summary>
public enum OriginDischarge : byte
{
    /// <summary>The obligation's one verdict once Binding is final: proven from the premises at its use, or a finite or inferred
    /// chain judged with region inference (SPEC 15.6.5).</summary>
    Judgment,

    /// <summary>The well-formedness of a direct borrowed input: its stored Origins outlive the borrow at each call, which judges the
    /// instantiated input's well-formedness (SPEC 8.1.2, 15.6.4 step 3).</summary>
    CallBorrows,

    /// <summary>A result slot's default (SPEC 15.4.3 rule 3) whose inputs' Owned its last resolution deferred while a body was bound: an
    /// Owned obligation at the slot with no Type, judged at Final over the slot's deferred inputs (SPEC 15.4.4, 8.3.3).</summary>
    ResultDefault,

    /// <summary>The well-formedness walk's state at a borrow layer of a definition's assumed result Type (SPEC 15.6.1, R3; AssumesResult):
    /// its rows are Judgment rows, which the result premise proves, and a held Function Type below the layer forms HeldResult rows. Never
    /// stored on an obligation: RetainInnerOutlives, the one writer of the rows it reaches, stores Judgment or HeldResult in its place. It
    /// goes with HeldResult (PLAN's O3-B2 issue).</summary>
    AssumedResult,

    /// <summary>A fixed Origin of a Function Type held below a borrow layer of a definition's assumed result Type (SPEC 15.2.3, 15.6.1):
    /// the result premise assumes it (StoredPremisePart, R3's held part: OriginPremiseRule.HeldResult) but no call carries that part yet
    /// (WellFormedPremises.EnterStored), so the definition proves it from its premises without that part; where they do not, the row is
    /// the located Unsupported_Kd at its use, the written borrow layer (CollectDeclarationRows, PublishedPremise). It goes when EnterStored
    /// carries a held Function Type's fixed Origins to each call and the whole-contract comparison discharges them over the
    /// implementation's solvable call Origins (SPEC 15.3.7; PLAN's O3-B2 issue).</summary>
    HeldResult,
}

/// <summary>The requirement fixed point's walk state at a part of a declaration's stored Type (RequirementPart; PLAN G1456, G1466),
/// ordered by strength: a chain passes through a part only where a chain of the part's declaration does (SPEC 15.3.5), so the walk
/// takes the weaker of its own position and the part's, as it composes polarity there, and a slot publishes the strongest
/// (GenericSlot.Position).</summary>
public enum StoragePosition : byte
{
    /// <summary>No chain of the declaration reaches the part (SPEC 15.3.5): a variance position only, with no use and no
    /// mark. Such a part is invariant (Phantom with no chain in a stored signature), so the walk meets it at sign 0 only.</summary>
    Unstored,

    /// <summary>A stored Function Type's signature, its parameters and result, or (at polarity 0, R7-P7b-3) a stored Closure's or Item's
    /// held part no signature names: a variance position and no use, since a callable signature alone stores nothing (SPEC 15.2.4) and an
    /// unnamed held slot is no use (03:102), so a slot reached there is marked (OriginParameter.InStoredSignature).</summary>
    Signature,

    /// <summary>Stored content: a borrow, pair or nested layer there is a use of its slot (SPEC 15.3.5).</summary>
    Stored,
}

/// <summary>A declared slot; a pair consumes one argument and retains its whole type.</summary>
public sealed class GenericSlot(GenericSlotKind kind, BindingSymbol symbol, BindingSymbol? semantics)
{
    public GenericSlotKind Kind { get; } = kind;

    public BindingSymbol Symbol { get; } = symbol;

    public BindingSymbol? Semantics { get; } = semantics;

    public OriginVariance OriginVariance { get; internal set; }

    // SPEC 15.3.5 (O-541 (i); DECISIONS BU-272): the strongest position at which a chain of the declaration reaches the parameter, an
    // occurrence of it being the whole Parameter or a pair's bare target; an argument bound to the slot is walked there. Only the
    // strongest is kept: an argument Origin a Stored chain reaches only through a raw layer, beside a signature chain, closes as
    // invariant in phase 1 though 15.3.5's signature exemption would keep its variance (pre-existing, PLAN G1670). The fixed point's,
    // reset with OriginVariance.
    public StoragePosition Position { get; internal set; }

    // SPEC 8.1.1, 8.1.2, 15.3.5 (G1466b): the strongest position at which a chain of the declaration reaches a pair argument's outer
    // Origin, never above Position: an occurrence without its own Origin (a Type slot's `T`, the unannotated original `s/T`) stores it,
    // an annotated original or a bare target keeps only the target. An argument bound to the slot has its outer Origin walked there.
    // The fixed point's, reset with Position.
    public StoragePosition OuterPosition { get; internal set; }
}

/// <summary>Declaration-bound Origin identity and inferred declaration requirements.</summary>
public sealed class OriginParameter(string name, int slot, BoundOrigin origin, SourceSpan span)
{
    public string Name { get; } = name;

    public int Slot { get; } = slot;

    public BoundOrigin Origin { get; } = origin;

    public SourceSpan Span { get; } = span;

    public OriginVariance Variance { get; internal set; }

    public SlotRequirement Requirement { get; internal set; }

    // SPEC 15.3.5, 8.15.2 (DECISIONS R7-M265; PLAN G1801 (12)): where the slot is named in its declaration's storage, at every position
    // Variance reads (stored, in a stored signature, or unstored), as Requirement's representation: Unconditional above none where an
    // occurrence exists in every case, and each pair binder whose slot an occurrence is; for a slot no position reaches, which the fixed
    // point's last phase closes as Invariant, Unconditional, as an Unused slot is read (OriginRequirements; DECISIONS R7-M280). The fixed
    // point's, reset with Requirement; read by OriginDeclarations' OriginArgumentOccurrence, so a published position reads the cases an
    // instance's arguments select.
    public SlotRequirement Occurrence { get; internal set; }

    // SPEC 15.3.5: a chain reaches the slot in a stored Function Type's signature, directly or through a nested Type's slot bound to it,
    // so a slot Phantom in every admitted case keeps its variance from storage (StoragePosition.Signature); the fixed point's, reset with
    // Variance.
    public bool InStoredSignature { get; internal set; }

    // Joins a use into Requirement (SPEC 15.3.5: the stronger unconditional part, every binder and every stored-projection row), the
    // requirement fixed point being its one writer; whether it changed.
    internal bool Absorb(SlotRequirement use)
    {
        this.Requirement = Joined(this.Requirement, use, out var changed);
        return changed;
    }

    // Joins an occurrence into Occurrence as Absorb joins a use; whether it changed.
    internal bool AbsorbOccurrence(SlotRequirement occurrence)
    {
        this.Occurrence = Joined(this.Occurrence, occurrence, out var changed);
        return changed;
    }

    // Starts a pass of the requirement fixed point: no requirement and no occurrence, both sets' words cleared and kept
    // (OrdinalSet.Cleared).
    internal void ResetRequirement() => (this.Requirement, this.Occurrence) = (Cleared(this.Requirement), Cleared(this.Occurrence));

    private static SlotRequirement Cleared(SlotRequirement requirement) => new(LoanRequirement.None, requirement.Binders.Cleared(), requirement.Projections.Cleared());

    private static SlotRequirement Joined(SlotRequirement into, SlotRequirement use, out bool changed)
    {
        var (binderWords, projectionWords) = (into.Binders.Words, into.Projections.Words);
        var binders = into.Binders.Union(use.Binders, ref binderWords, out var addedBinder);
        var projections = into.Projections.Union(use.Projections, ref projectionWords, out var addedProjection);
        changed = addedBinder || addedProjection || use.Unconditional > into.Unconditional;
        return changed ? new(use.Unconditional > into.Unconditional ? use.Unconditional : into.Unconditional, binders, projections) : into;
    }
}

/// <summary>Shared ordered generic and Origin binders for one declaration.</summary>
public sealed class DeclarationSchema(GenericSlot[] slots, OriginParameter[] origins)
{
    public IReadOnlyList<GenericSlot> GenericSlots { get; } = slots;

    public IReadOnlyList<OriginParameter> Origins { get; } = origins;

    // SPEC 15.3.5 stored projections (G1466 part 2): the rows its slots' SlotRequirement.Projections number, the requirement fixed point's
    // (Binding.RecordRow, RecordCut), one per (projection, site, set), a cut row one per site; beside them, so that an edge maps each row
    // once (Binding.MapRows; the re-scope's linear form amending B1 §1.4 and §1.7): the projection rows' ordinals, the cut's summary and the
    // edges' cursors. All are cleared at a pass's start (ResetRows), keeping their capacity; each row ordinal's words beyond 64 are kept.
    private readonly List<StoredProjection> storedProjections = new();
    private readonly List<int> projectionRows = new();
    private readonly List<ulong[]?> rowWords = new();
    private Dictionary<(BoundType? Projection, int Site, OrdinalSet Set), int>? rowOrdinals;
    private Dictionary<(int Site, BoundType Edge), int>? cursors;
    private ulong[]? cutOriginWords;
    private ulong[]? cutTypeWords;

    public IReadOnlyList<StoredProjection> StoredProjections => this.storedProjections;

    // The ordinals of the rows with a projection in the order they were added, a row listed again when it becomes Fixed (its mapped rows
    // inherit it): an edge's cursor counts the entries it has mapped.
    internal IReadOnlyList<int> ProjectionRows => this.projectionRows;

    // The cut's summary, which an edge maps as its one cut row: the Origin parameters holding a cut row, the Type parameters the rows a cut
    // replaced name (a cut naming only those records no row), and whether a cut row is Fixed.
    internal OrdinalSet CutOrigins { get; private set; }

    internal OrdinalSet CutTypes { get; private set; }

    internal bool CutFixed { get; private set; }

    // The requirement work's ordinal in the fixed point's running call (C1's sets), -1 outside it or for a schema no work owns.
    internal int Work { get; set; } = -1;

    // The ordinal of the row (projection, site, set), the site keyed by its ordinal among the declaration's sites (`siteIndex`), added
    // when new, its set copied into the row ordinal's own words (`set` may live in the caller's scratch); Fixed is an OR over its
    // derivations. Whether the table changed.
    internal int Row(BoundType? projection, Koto site, int siteIndex, OrdinalSet set, bool fixedRow, out bool changed)
    {
        this.rowOrdinals ??= new();
        if (this.rowOrdinals.TryGetValue((projection, siteIndex, set), out var row))
        {
            changed = fixedRow && !this.storedProjections[row].Fixed;
            if (changed)
            {
                this.storedProjections[row] = this.storedProjections[row] with { Fixed = true };
                this.ListProjection(row);
            }

            return row;
        }

        row = this.storedProjections.Count;
        if (row == this.rowWords.Count)
        {
            this.rowWords.Add(null);
        }

        set = default(OrdinalSet).Union(set, ref CollectionsMarshal.AsSpan(this.rowWords)[row], out _);
        this.storedProjections.Add(new(projection, site, set, fixedRow));
        this.rowOrdinals.Add((projection, siteIndex, set), row);
        this.ListProjection(row);
        changed = true;
        return row;
    }

    // Joins a cut into the summary; whether it grew.
    internal bool Cut(OrdinalSet origins, OrdinalSet types, bool fixedRow)
    {
        this.CutOrigins = this.CutOrigins.Union(origins, ref this.cutOriginWords, out var addedOrigin);
        this.CutTypes = this.CutTypes.Union(types, ref this.cutTypeWords, out var addedType);
        var changed = addedOrigin || addedType || (fixedRow && !this.CutFixed);
        this.CutFixed |= fixedRow;
        return changed;
    }

    // The count of `ProjectionRows` entries the edge (site, Type) has mapped in this pass, set to `count`.
    internal int Advance(int siteIndex, BoundType edge, int count)
    {
        this.cursors ??= new();
        ref var cursor = ref CollectionsMarshal.GetValueRefOrAddDefault(this.cursors, (siteIndex, edge), out _);
        (var mapped, cursor) = (cursor, count);
        return mapped;
    }

    // Starts a pass of the requirement fixed point: no row, no cut and no cursor (OriginParameter.ResetRequirement clears the slots'
    // ordinals).
    internal void ResetRows()
    {
        this.storedProjections.Clear();
        this.projectionRows.Clear();
        this.rowOrdinals?.Clear();
        this.cursors?.Clear();
        (this.CutOrigins, this.CutTypes, this.CutFixed) = (this.CutOrigins.Cleared(), this.CutTypes.Cleared(), false);
    }

    private void ListProjection(int row)
    {
        if (this.storedProjections[row].Projection is not null)
        {
            this.projectionRows.Add(row);
        }
    }
}

/// <summary>Immutable Origin expression. Identity belongs to its binder, or to the root occurrence of the Borrow it names
/// (<see cref="BorrowRoot"/>), never its spelling.</summary>
public sealed class BoundOrigin
{
    internal BoundOrigin(OriginKind kind, Koto? binder = null, int slot = 0, string? name = null, BoundOrigin[]? operands = null)
    {
        this.Kind = kind;
        this.Binder = binder;
        this.Slot = slot;
        this.Name = name ?? kind.ToString();
        this.Operands = operands ?? [];
        this.InputIndex = slot;
    }

    public static BoundOrigin Static { get; } = new(OriginKind.Static, name: "static");

    public OriginKind Kind { get; }

    public Koto? Binder { get; }

    public int Slot { get; }

    public string Name { get; }

    public IReadOnlyList<BoundOrigin> Operands { get; }

    /// <summary>Gets the value input carrying this Origin; distinct from its inference slot.</summary>
    public int InputIndex { get; internal init; }

    internal static BoundOrigin Holder { get; } = new(OriginKind.Holder, name: "self");

    internal Koto? Occurrence { get; init; }

    // SPEC 15.6.5: the root occurrence of the one Borrow a Place atom names (Binding.PlaceAtom), its identity beside its binder, which
    // stays the Place's declaration: the owner-keyed interner and CompareOrigins read `BorrowRoot ?? Binder`. Null for every other atom.
    internal Koto? BorrowRoot { get; init; }

    internal int TargetSlot { get; init; }

    // A nested anonymous/local Function input is fixed in its enclosing body, never a temporary signature-evidence stand-in.
    internal bool IsLocalInput { get; init; }

    // SPEC 10.8, 15.3.6: an inferred region, either temporary signature evidence or a body-local omitted Origin.
    // Its binder and slot give stable identity; local constraints and value flow determine the actual Loans.
    internal bool Open { get; init; }

    // An open stand-in, which later evidence or the body's solve fills (a call's region, an argument's per-call stand-in): Open and
    // not a local input, which is fixed in its enclosing body (SPEC 15 Nested signatures). Its readers (PLAN G1127 R1): the display
    // of an omitted Origin (OmittedAt), J2's opening (OpensAsSlotRegion), which keeps only a stand-in, the fill of open positions
    // by another argument's Origin (FillOpenOrigins), which fills only a stand-in, and the each-bound reading of a call's open region
    // (the body oracle's source arm, UniversalRelations.Outlives, and SolvedStatic; PLAN G1756), which a local input, a region
    // variable (Binding.LocalRegions' RegionVariable), never takes. `HasOpenOrigin` and Fill's `supplied.Open` ask
    // about any open Origin (a pre-gate, an inferred value no identity refutes, two open positions keeping the earlier region).
    internal bool IsOpenStandIn => this.Open && !this.IsLocalInput;

    internal BindingSymbol? BorrowCondition { get; set; }

    // The body whose binding first formed the atom (Binding.ExecutableBodies.cs; DECISIONS R4-M101 E5): defined for a non-declaration
    // binder, which one body binds; a declaration binder's atom is read by its slot's role instead.
    internal ExecutableBody Body { get; init; }

    // A raw anchor's stated Origin (SPEC 5.2.2): the Origin of the pointer its raw Place is reached through, null when the pointer
    // states none. RawAnchor writes it as the atom is formed, and the premise graph reads it (OriginPremiseClosure.Node).
    internal BoundOrigin? Within { get; init; }
}

/// <summary>A retained semantic requirement, independent of successful name resolution. An <see cref="BindingObligationKind.OriginOutlives"/>
/// obligation with <c>Equality</c> requires <c>Longer == Shorter</c>, the relation at an invariant position (SPEC 15.6.1); one with a
/// <c>Clause</c> is a substituted declaration clause at its supplying argument or Type occurrence <c>Use</c> (SPEC 15.3.3, 15.6.1); one with
/// <c>WellFormed</c> is the well-formedness of the Type occurrence <c>Use</c> (SPEC 15.6.1), a callee's result premise substituted at the
/// call <c>Use</c>, the well-formedness of its result, or the intrinsic relation of an input's instantiated Type at that input (SPEC 15.3.7,
/// 15.6.4 step 3); one with neither is a fit, the producer's statement every consumer reads for the
/// record's source. <c>Discharge</c> names the check responsible for the obligation. <c>Condition</c> is the Semantics case
/// the relation is required in (SPEC 15.6.5): the pair binders in scope of <c>Use</c> that must all be borrows, as bits of their
/// order there (<see cref="Binding.PairSlotCondition"/>); its proof may use the premises of exactly those cases. <c>Site</c> (H11b D5,
/// DECISIONS R4-M113) is its record's location when that is not <c>Use</c>: a local annotation's fit at the local's initializer, a local
/// clause at the initializer that supplies one of its ends (DIAGNOSTICS); <c>Use</c> still resolves the ends and gives the premises and the
/// case mask. <c>Body</c> is the executable body Binding formed it in, none for a declaration's (Binding.ExecutableBodies.cs), part of its
/// identity.</summary>
public readonly record struct BindingObligation(BindingObligationKind Kind, Koto Use, BindingDeadline Deadline, BoundType? Type = null, BoundOrigin? Longer = null, BoundOrigin? Shorter = null, BoundLength? Length = null, bool Equality = false, Koto? Clause = null, bool WellFormed = false, OriginDischarge Discharge = OriginDischarge.Judgment, ulong Condition = 0, Koto? FixedBy = null, Koto? Site = null)
{
    internal ExecutableBody Body { get; init; }

    // A Callable comparison's row (Binding.LeavesBodyRows, PLAN G492-a (ii)): its ends are read as the comparison reads them, a `let`
    // region of the use's body as the region (Binding.OriginAtUse with an obligation; the owner's O-363 (a)).
    internal bool Compared { get; init; }
}

internal enum TypePosition : byte
{
    Explicit,
    Parameter,
    Result,
    Local,
    InstanceStorage,
    StaticStorage,

    // SPEC 15.4.2 ("Adaptation Target: From the operand"), 13.5.1: a conversion's target outside a local's declaration; Owner is the conversion.
    AdaptationTarget,
}

// SPEC 15.3.7, the owner's (a): the required signatures of the Callable comparisons that enclose one, innermost first. A proof request
// made in a comparison assumes the well-formedness of its own required signature and of each enclosing one (ExtractOriginPremises);
// no other request sees them.
internal sealed class ComparisonPremises(BoundType required, ComparisonPremises? outer)
{
    internal BoundType Required { get; } = required;

    internal ComparisonPremises? Outer { get; } = outer;
}

// SPEC 10.7, 15.3.7: one Callable comparison of an implementation signature (Actual) with a required one (Expected), nested in the
// comparisons Outer names. The Origins that the implementation binds per call are instantiated at the required inputs in the same
// positions; the required per-call Origins are rigid symbols of the comparison, related only through the required signatures' own
// well-formedness, and every other Origin is compared as written. A comparison without an implementation signature (ContractFits
// solves the implementation's Origins itself) only carries the premises. Rows is the comparison's row sink (DECISIONS <G492-a (iii)>,
// SPEC 15.6.1 under the owner's O-261 Q2 (a)): the reader that built the query takes the region conjuncts its premises leave unproven
// (Binding.LeavesBodyRows) and forms or drops them; null: no reader, so such a conjunct is not proven. A nested comparison inherits it.
internal readonly struct CallableInstance
{
    private readonly BoundType? actual;
    private readonly Koto? actualBinder;
    private readonly BoundType? expected;
    private readonly Koto? expectedBinder;
    private readonly ComparisonPremises? outer;

    internal CallableInstance(BoundType? actual, Koto? actualBinder, BoundType? expected, Koto? expectedBinder, ComparisonPremises? outer)
    {
        this.actual = actual;
        this.actualBinder = actualBinder;
        this.expected = expected;
        this.expectedBinder = expectedBinder;
        this.outer = outer;
    }

    internal BoundType? Actual => this.actual;

    // The binders of the two signatures' generic parameters (SignatureEquals' slots); null where the comparison has no such signature.
    internal Koto? ActualBinder => this.actualBinder;

    internal Koto? ExpectedBinder => this.expectedBinder;

    // The required signature whose own well-formedness the comparison's proofs assume; null outside a comparison.
    internal BoundType? Expected => this.expected;

    internal ComparisonPremises? Outer => this.outer;

    // SPEC 8.8.2: the scope the comparison is judged in when no syntax gives it, a conformance scope of D, P and the requirement's
    // premises; null: the scope of the use it is made at (Binding.RelationScope).
    internal BindingScope? Scope { get; init; }

    // The row sink of the reader that built the query (see the type's contract); a nested comparison and an exchanged one carry it.
    internal List<BindingObligation>? Rows { get; init; }

    // The enclosing premises of a comparison nested in this one: this comparison's required signature before its own enclosing ones.
    // A signature that carries no Origin has no well-formedness, so it adds no node.
    internal ComparisonPremises? Enclosing => this.expected is { CarriesOrigin: true } required ? new(required, this.outer) : this.outer;

    // The comparison with its sides exchanged, nested in the same comparisons and judged in the same scope: the second half of an
    // invariant position's two-way relation (SPEC 3.8, 15.3.5; RelationWalk.Fits).
    internal CallableInstance Exchanged => new(this.expected, this.expectedBinder, this.actual, this.actualBinder, this.outer) { Scope = this.Scope, Rows = this.Rows };

    // Whether `other` is this comparison: the same signatures, binders, enclosing comparisons, scope and row sink (without a boxing Equals).
    internal bool Same(in CallableInstance other)
        => ReferenceEquals(this.actual, other.actual) && ReferenceEquals(this.actualBinder, other.actualBinder) && ReferenceEquals(this.expected, other.expected) &&
            ReferenceEquals(this.expectedBinder, other.expectedBinder) && ReferenceEquals(this.outer, other.outer) && ReferenceEquals(this.Scope, other.Scope) &&
            ReferenceEquals(this.Rows, other.Rows);

    // A direct input whose outer Origin the implementation binds at that input's own position.
    internal bool IsQuantifiedInput(BoundType input, int position)
        => this.actualBinder is not null && Binding.IsBorrow(input.Semantics) && input is { Kind: BoundTypeKind.Semantics, Components.Count: 1, OriginArguments.Count: 0, Origin: { Kind: OriginKind.Input, Occurrence: null } origin } &&
            ReferenceEquals(origin.Binder, this.actualBinder) && origin.Slot == position;

    internal BoundOrigin Instantiate(BoundOrigin origin)
    {
        if (this.actual is null || this.actualBinder is null || origin is not { Kind: OriginKind.Input, Occurrence: null } || !ReferenceEquals(origin.Binder, this.actualBinder) ||
            (uint)origin.Slot >= (uint)this.actual.Components[0].Components.Count || this.expected is null ||
            (uint)origin.Slot >= (uint)this.expected.Components[0].Components.Count)
        {
            return origin;
        }

        var input = this.actual.Components[0].Components[origin.Slot];
        return ReferenceEquals(input.Origin, origin) && this.IsQuantifiedInput(input, origin.Slot) && this.expected.Components[0].Components[origin.Slot].Origin is { } required ? required : origin;
    }

    // A per-call Origin of the required signature: the outer Origin of a direct required input, bound by that signature at its slot.
    internal bool IsRequiredSlot(BoundOrigin origin)
        => this.expected is not null && this.expectedBinder is not null && origin is { Kind: OriginKind.Input, Occurrence: null } && ReferenceEquals(origin.Binder, this.expectedBinder) &&
            (uint)origin.Slot < (uint)this.expected.Components[0].Components.Count && ReferenceEquals(this.expected.Components[0].Components[origin.Slot].Origin, origin);

    // SPEC 10.7, 15.3.6: a universal Origin of the implementation that none of its inputs mentions, such as the result-only `s` of
    // `constant() -> ref/i32 during s`, is a call-time Origin that each call instantiates; it is instantiated to an open region of the
    // call, a local region that holds no Loans and is solved by its uses.
    internal bool IsResultOnlyOrigin(BoundOrigin origin, Binding owner)
        => this.actual is not null && this.actualBinder is FunctionKoto && origin.Kind == OriginKind.Parameter && ReferenceEquals(origin.Binder, this.actualBinder) &&
            !Mentions(owner, this.actual.Components[0], origin);

    private static bool Mentions(Binding owner, BoundType type, BoundOrigin origin)
    {
        if (!type.CarriesOrigin)
        {
            return false;
        }

        if (Names(type.Origin, origin))
        {
            return true;
        }

        var parts = owner.PartsOf(type);
        for (var i = 0; i < parts.Origins.Count; i++)
        {
            if (Names(parts.Origins[i], origin))
            {
                return true;
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (Mentions(owner, parts.Types[i], origin))
            {
                return true;
            }
        }

        return false;

        static bool Names(BoundOrigin? candidate, BoundOrigin origin)
        {
            if (candidate is null)
            {
                return false;
            }

            if (ReferenceEquals(candidate, origin) || (candidate.Kind == OriginKind.Parameter && ReferenceEquals(candidate.Binder, origin.Binder) && candidate.Slot == origin.Slot))
            {
                return true;
            }

            for (var i = 0; i < candidate.Operands.Count; i++)
            {
                if (Names(candidate.Operands[i], origin))
                {
                    return true;
                }
            }

            return false;
        }
    }
}

// CallQualifier: the Type expression qualifies a called member in an expression (SPEC 15.4.4), whose omitted Origin slots the call
// infers; Member judges them once the member is known.
internal readonly record struct TypeBindingContext(TypePosition Position, Koto Owner, int Slot = 0, bool Direct = false, bool SuppressOuter = false, bool CallQualifier = false)
{
    internal TypeBindingContext Nested => this with { Direct = false, SuppressOuter = false };
}

// The Origin declaration of a definition, a Type or a local (SPEC 15.3.1-15.3.6): its binding sets, the replacements that resolve its
// omitted Origins, its pending slots and its clauses, with the records they are made of (Binding.OriginDeclarations.cs binds them).
// OriginDeclaration's contract (its state has one read path, its members below, and one formation, `Forming`):
// - Responsibility: the state of one owner's Origin declaration across a bind, and every answer another component reads from it.
// - Inputs: the formation's writes (BeginOriginDeclaration, CompleteOriginDeclaration and its failure scope, the local and initializer
//   inference, a function's inherited contract), made only through `Forming` in the formation's files (ArchitectureRulesTest). An
//   occurrence of that name forms the declaration it names: it reads no other declaration and answers no other component.
// - Outputs: `Resolves`, `Substitution`, `Substitutions` and `SubstitutionPairs` (ResolveOrigin follows them; a function's inherited
//   contract copies its original's, a local's declaration fixes its regions); `Completed`, `Relations` and `Body`; `PendingCause`;
//   `Set`. Each is the state as the formation left it, with no judgment.
// - A failed clause's answers (SPEC 15.3.3, 23.1.2; H11b-0 B1): a clause that does not bind fails itself, never its owner or the
//   declaration's other clauses. A failed clause's bound Origins (the formation's FailedClauses)
//   are no premise or obligation anywhere and name only the slots it leaves Unbound (RestsOnFailedClause). Every other
//   answer is the declaration's without the failed clauses: its bound clauses are `Relations`, its equalities make `Substitution`s
//   (a local's slot by its region valued by the other end, FixedRegion: its clauses assume nothing, SPEC 15.3.3, 15.3.6),
//   it `Resolves` and is `Completed` as one with no failed clause, and only the pending slots a failed clause names (RestsOnFailedClause)
//   stay Unbound, each resting on `PendingCause`: the first failed clause, or the Type, alias target or payload operand that failed
//   before completion (RestPendingOn).
// - Before completion ends: begun, `Set` answers and `Relations` is empty; during completion `Relations` holds the clauses bound so far.
// - Invariants: a state member is private; every read outside the formation's files is one of the read members, so the readers of a
//   declaration are their callers; Reset returns every answer to the unbegun declaration's (not `Resolves`, not `Completed`, empty).
// - Prohibitions: no read member writes or decides; no second copy of a state member; `Forming` outside the formation's files.
public sealed partial class Binding
{
    internal sealed class OriginDeclaration(Koto owner)
    {
        private readonly Dictionary<string, TypeSemanticsKoto> sets = new(StringComparer.Ordinal);
        private readonly Dictionary<BoundOrigin, BoundOrigin> replacements = new(ReferenceEqualityComparer.Instance);
        private readonly List<PendingOriginSlot> pending = new(2);
        private readonly List<OriginRelation> relations = new(2);
        private BindingScope? scope;

        // The body that opened it: a local's, or none for a declaration's (DECISIONS R4-M101 E1), whose late rows it owns.
        private ExecutableBody body;

        // 0: not begun. 1: begun, its pending slots collected. 2: its pending slots completing. 3: completed.
        private int state;

        // The failed part its pending Origins rest on (RestPendingOn): a failed clause, or its Type, alias target or payload operand that
        // failed before completion. Written for every owner and read only for a declaration's rows (UnboundCause): a local's pending
        // Origins reach body rows only, which A5 judges (DECISIONS R4-M118).
        private Koto? pendingFailure;

        // The bound Origins of each clause that failed, null where an operand is unavailable (FailOriginClause): it leaves Unbound only
        // the inference variables they name (RestsOnFailedClause; DECISIONS BU-68). Kept across binds.
        private List<(BoundOrigin? Left, BoundOrigin? Right)>? failedClauses;

        internal Koto Owner { get; } = owner;

        // A local's (a FieldKoto, the parser's local declaration), whose clauses are checks that assume nothing (SPEC 15.3.3); every
        // other owner's clauses are its contract.
        internal bool IsLocal => this.Owner is FieldKoto;

        // The formation's view of the state, named only in the formation's files.
        internal Formation Forming => new(this);

        internal ExecutableBody Body => this.body;

        // Whether its substitutions are published: its pending slots are completing or it is completed.
        internal bool Resolves => this.state >= 2;

        // Whether its completion ended: its clauses are bound (each failed one aside) and its substitutions made.
        internal bool Completed => this.state == 3;

        // The number of substitutions, ResolveOrigin's bound on a chain.
        internal int Substitutions => this.replacements.Count;

        // Each substitution, an Origin and what replaces it: what a function's inherited contract copies from its original's, and the
        // region slots a local's declaration fixes (FixDeclaredRegions).
        internal SubstitutionList SubstitutionPairs => new(this.replacements);

        // The clauses that bound, in order, each failed one aside: empty before completion, which adds them one by one.
        internal ReadOnlySpan<OriginRelation> Relations => CollectionsMarshal.AsSpan(this.relations);

        // The failed part its Unbound pending Origins rest on (RestPendingOn), or null.
        internal Koto? PendingCause => this.pendingFailure;

        // One step of ResolveOrigin: the Origin an equality, a completed pending slot or an inferred bound substitutes for `origin`.
        internal BoundOrigin? Substitution(BoundOrigin origin) => this.replacements.GetValueOrDefault(origin);

        // The binding set the declaration holds under `label` (SPEC 15.3.4), whatever its completion's outcome.
        internal TypeSemanticsKoto? Set(string label) => this.sets.GetValueOrDefault(label);

        internal void Reset()
        {
            this.state = 0;
            this.pendingFailure = null;
            this.failedClauses?.Clear();
            this.scope = null;
            this.body = default;
            this.sets.Clear();
            this.replacements.Clear();
            this.pending.Clear();
            this.relations.Clear();
        }

        internal readonly struct Formation(OriginDeclaration declaration)
        {
            internal ref BindingScope? Scope => ref declaration.scope;

            internal ref ExecutableBody Body => ref declaration.body;

            internal ref int State => ref declaration.state;

            internal ref Koto? PendingFailure => ref declaration.pendingFailure;

            internal ref List<(BoundOrigin? Left, BoundOrigin? Right)>? FailedClauses => ref declaration.failedClauses;

            internal Dictionary<string, TypeSemanticsKoto> Sets => declaration.sets;

            internal Dictionary<BoundOrigin, BoundOrigin> Replacements => declaration.replacements;

            internal List<PendingOriginSlot> Pending => declaration.pending;

            internal List<OriginRelation> Relations => declaration.relations;
        }

        // The substitutions as pairs for `foreach`, in the order the formation made them; it hands out no collection.
        internal readonly struct SubstitutionList(Dictionary<BoundOrigin, BoundOrigin> pairs)
        {
            public Dictionary<BoundOrigin, BoundOrigin>.Enumerator GetEnumerator() => pairs.GetEnumerator();
        }
    }

    internal readonly record struct PendingOriginSlot(Koto Use, BindingScope Scope, TypeBindingContext Context, LoanRequirement Requirement, int Slot, BoundOrigin Origin, BindingSymbol? BorrowCondition);

    internal readonly record struct OriginRelation(BoundOrigin Longer, BoundOrigin Shorter, bool Equality, OriginRelationKoto Syntax);
}
