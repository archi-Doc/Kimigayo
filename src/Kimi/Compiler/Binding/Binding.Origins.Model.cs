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

    // SPEC 5.2.2: the fresh anchor of a raw Place borrow, shared or exclusive; Binder is the borrow. It has no upper bound, so it fits every
    // destination like static (SPEC 15.6.5). Ownership analysis checks the borrow's Loan and those derived from it under the anchor.
    Anchor,

    // SPEC 15.3.4 (DECISIONS BU-100): the Origin that a conformance clause declares and no relation fixes, its Binder and Name the written Name's. A
    // fixed Origin about which only its declaration's clauses say anything: no caller, conformance or nested signature substitutes it, and storage
    // and the Type's other Constraints reject it.
    // SPEC 15.8.2, 15.3.6 (PLAN G1982): also the Origin that a Closure's inferred result publishes for a region of the body without a
    // value (Binding.FixedResultOrigin): Binder is the literal, Slot 0. No clause says anything about it; the literal's body holds with it at
    // `static`, so it outlives every Origin. Binding.FixedByResult tells the two producers apart by the Binder, and every reader of that rule
    // asks it, so the rule never reaches the first producer's Origin, whose conformance holds for every choice.
    // SPEC 15.6.4 (PLAN G3471): also a place of a Type whose places are read apart (Binding.PlacesApart): Binder is the Type's declaration, Slot the
    // place's number. It stays in that reading: every row that leaves it has the Type's own Origin instead.
    ConstraintSet,
}

public enum OriginVariance : byte
{
    Unused,
    Covariant,
    Contravariant,
    Invariant,
}

/// <summary>The Semantics cases of a declaration's pair binders in which a declared slot has a property (SPEC 15.3.5, 8.15.2; DECISIONS
/// BU-44): all of them, or the borrow cases of each binder in <see cref="Binders"/>. A member is a pair binder's ordinal among the pair
/// slots of the schema listing the slot (own then inherited; Type slots take none), for a binder admitting a borrow.</summary>
/// <param name="Unconditional">Whether the slot has the property in every case.</param>
/// <param name="Binders">The pair binders in whose borrow cases it has it.</param>
public readonly record struct SlotCases(bool Unconditional, OrdinalSet Binders)
{
    /// <summary>Gets a value indicating whether the slot has the property in no case.</summary>
    public bool IsNone => !this.Unconditional && this.Binders.IsEmpty;
}

/// <summary>A set of ordinals, such as the pair-slot ordinals of a <see cref="SlotCases"/>'s binders (DECISIONS BU-44), with no width
/// limit: ordinals below 64 inline and the others in words beyond them, word i holding ordinals 64 + 64i to 127 + 64i. Sets compare by
/// their members. Every operation on a set goes through these members; only the slot fixed point builds a set beyond 64 into a
/// buffer, its slot's or a reused scratch one (<see cref="Union(OrdinalSet, ref ulong[], out bool)"/>).</summary>
public readonly struct OrdinalSet : IEquatable<OrdinalSet>
{
    private readonly ulong low;
    private readonly ulong[]? high;

    internal OrdinalSet(ulong low, ulong[]? high) => (this.low, this.high) = (low, high);

    /// <summary>Gets a value indicating whether the set has no member.</summary>
    public bool IsEmpty => this.Next(0) < 0;

    // The words beyond the 64th ordinal, the buffer a slot's own set is built into (OriginParameter.AbsorbStored).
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

    // The empty set over this set's words, cleared and kept for a new pass of the fixed point (OriginParameter.ResetCases).
    internal OrdinalSet Cleared()
    {
        if (this.high is not null)
        {
            Array.Clear(this.high);
        }

        return new(0, this.high);
    }

    // Whether every member of `other` is one of this set's.
    internal bool Contains(OrdinalSet other)
    {
        var missing = other.low & ~this.low;
        for (var i = 0; missing == 0 && other.high is not null && i < other.high.Length; i++)
        {
            missing = other.high[i] & ~Word(this.high, i);
        }

        return missing == 0;
    }

    // This set with `ordinal` added where it is no member, without it where it is one; its words beyond 64 are its own.
    internal OrdinalSet Toggle(int ordinal)
    {
        if (ordinal < 64)
        {
            return new(this.low ^ (1UL << ordinal), this.high);
        }

        var words = new ulong[Math.Max(this.high?.Length ?? 0, ((ordinal - 64) / 64) + 1)];
        this.high?.CopyTo(words, 0);
        words[(ordinal - 64) / 64] ^= 1UL << ((ordinal - 64) % 64);
        return new(this.low, words);
    }

    // The union with `other`, in words of its own where it is neither.
    internal OrdinalSet Union(OrdinalSet other)
    {
        ulong[]? words = null;
        return this.Union(other, ref words, out _);
    }

    // The union with `other`, whether `other` added a member; beyond 64 built into `buffer`, the caller's (a slot's own words, a scratch
    // one), reused and grown only when an ordinal needs a word it lacks. Each word is read before it is written, so either set may live
    // there; a set another holds is never written.
    internal OrdinalSet Union(OrdinalSet other, ref ulong[]? buffer, out bool added)
    {
        added = !this.Contains(other);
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

    /// <summary>A result slot's default (SPEC 15.4.3 rule 4) whose inputs' Owned its last resolution deferred while a body was bound: an
    /// Owned obligation at the slot with no Type, judged at Final over the slot's deferred inputs (SPEC 15.4.4, 8.3.3).</summary>
    ResultDefault,
}

/// <summary>The slot fixed point's walk state at a part of a declaration's stored Type (SlotPropertyPart; PLAN G1456, G1466),
/// ordered by strength: a chain passes through a part only where a chain of the part's declaration does (SPEC 15.3.5), so the walk
/// takes the weaker of its own position and the part's, as it composes polarity there, and a slot publishes the strongest
/// (GenericSlot.Position).</summary>
public enum StoragePosition : byte
{
    /// <summary>A virtual slot's signature (SPEC 15.3.5, Virtual slots and Phantom Origins' last sentence; the owner's O-839 (A), PLAN G2278):
    /// a variance position that is no storage, the weakest, so no use, mark or Position is written there, and a join into a Phantom slot is
    /// none (Binding.JoinsAt).</summary>
    Virtual,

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

/// <summary>What else than shared layers stands at a position (SPEC 15.6.3, 15.6.4; PLAN G3008), of a Type or of a slot of a declaration: joined over
/// every occurrence, so one only adds.</summary>
[Flags]
public enum PositionLayers : byte
{
    /// <summary>Shared layers alone, or none.</summary>
    None = 0,

    /// <summary>A layer that is written through: `uniq`, `objuniq`, a pair layer that some case of its binder makes no shared one, or an abstract part, which may
    /// hold one; or what the declaration does not show, which may be one: what an instance puts in a projection, or what a stored Closure holds. A raw layer has
    /// Written alone, which a shared layer above it takes away.</summary>
    Exclusive = 1,

    /// <summary>The outermost layer above the position that lends or shares is a shared one (`ref`, `objref`, `rc`, `arc`, a Slice): nothing is written past
    /// it. Of a slot: such a way leads to it through the storage that the declaration shows.</summary>
    BelowShared = 2,

    /// <summary>The same with an exclusive one: what stands past a shared layer below it is replaced with that layer's whole value.</summary>
    BelowExclusive = 4,

    /// <summary>A callable's signature in a Field names it. Without Named, that signature alone names it, and it stands where the value stands.</summary>
    Signature = 8,

    /// <summary>Beside Signature: it is named otherwise too.</summary>
    Named = 16,

    /// <summary>Of a slot alone: a way leads to it with no layer above it that lends or shares; or no Field shows it to be stored, so it stands where the
    /// value stands (SPEC 15.6).</summary>
    Inline = 32,

    /// <summary>Beside Signature: such a signature gives a value at an Origin that each call of it chooses, so a call that is given the callable may put a
    /// Loan at what it names, whatever stands above (SPEC 15.6).</summary>
    Gives = 64,

    /// <summary>One way to it is written through and past no shared layer first, so a callable that is given the whole may write there (SPEC 15.6.4; PLAN
    /// G3404). Without it, every such layer above the position stands past a shared one, whatever other ways lead to it.</summary>
    Written = 128,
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
    public StoragePosition Position { get; internal set; } = StoragePosition.Unstored;

    // SPEC 8.1.1, 8.1.2, 15.3.5 (G1466b): the strongest position at which a chain of the declaration reaches a pair argument's outer
    // Origin, never above Position: an occurrence without its own Origin (a Type slot's `T`, the unannotated original `s/T`) stores it,
    // an annotated original or a bare target keeps only the target. An argument bound to the slot has its outer Origin walked there.
    // The fixed point's, reset with Position.
    public StoragePosition OuterPosition { get; internal set; } = StoragePosition.Unstored;

    // SPEC 15.6.4 (PLAN G3008): what else than shared layers stands above the parameter's occurrences in stored content (Binding.AccumulateLayers).
    // The fixed point's, reset with OriginVariance.
    public PositionLayers Layers { get; internal set; }

    // SPEC 15.3.5, Virtual slots (PLAN G3474): whether each Function Type in an argument keeps its per-call Origins whatever OriginVariance
    // says: a virtual's Constraint names the slot, here or in a declaration to which this one passes it on. The fixed point's, reset with
    // OriginVariance.
    public bool KeepsQuantification { get; internal set; }

    // SPEC 15.3.5, Phantom Origins: no chain of the declaration reaches the slot at a stored or signature position, so it is invariant
    // (the fixed point's phase 1).
    internal bool Phantom => this.Position == StoragePosition.Unstored;
}

/// <summary>Declaration-bound Origin identity and inferred declaration requirements.</summary>
public sealed class OriginParameter(string name, int slot, BoundOrigin origin, SourceSpan span)
{
    public string Name { get; } = name;

    public int Slot { get; } = slot;

    public BoundOrigin Origin { get; } = origin;

    public SourceSpan Span { get; } = span;

    public OriginVariance Variance { get; internal set; }

    // SPEC 15.3.5: the cases in which a chain of stored Fields reaches the slot in a stored safe reference or `Loan<T>` Field; in any other
    // the slot is Phantom. The fixed point's, reset with Occurrence.
    public SlotCases Stored { get; internal set; }

    // SPEC 15.3.5, 8.15.2 (DECISIONS R7-M265; PLAN G1801 (12)): where the slot is named in its declaration's storage, at every position
    // Variance reads (stored, in a stored signature, or unstored), as Stored's representation: unconditional where an occurrence exists in
    // every case, and each pair binder whose slot an occurrence is; for a slot no position reaches, which the fixed point's last phase
    // closes as Invariant, unconditional, as an Unused slot is read (SlotProperties; DECISIONS R7-M280). The fixed point's, reset with
    // Stored; read by OriginDeclarations' OriginArgumentOccurrence, so a published position reads the cases an instance's arguments select.
    public SlotCases Occurrence { get; internal set; }

    // SPEC 15.3.5: a chain reaches the slot in a stored Function Type's signature, directly or through a nested Type's slot bound to it,
    // so a slot Phantom in every admitted case keeps its variance from storage (StoragePosition.Signature); the fixed point's, reset with
    // Variance.
    public bool InStoredSignature { get; internal set; }

    // SPEC 15.6.4 (PLAN G3008): as GenericSlot.Layers, the layer whose own Origin the slot is included. The fixed point's, reset with Variance.
    public PositionLayers Layers { get; internal set; }

    // SPEC 15.3.5, Phantom Origins: Phantom in every admitted case, with no chain in a stored signature, so a Type's slot is invariant
    // (the fixed point's phase 1).
    internal bool Phantom => this.Stored.IsNone && !this.InStoredSignature;

    // Joins the cases of a stored use into Stored, the fixed point being its one writer; whether it changed.
    internal bool AbsorbStored(SlotCases use)
    {
        this.Stored = Joined(this.Stored, use, out var changed);
        return changed;
    }

    // Joins an occurrence's cases into Occurrence as AbsorbStored joins a use's; whether it changed.
    internal bool AbsorbOccurrence(SlotCases occurrence)
    {
        this.Occurrence = Joined(this.Occurrence, occurrence, out var changed);
        return changed;
    }

    // Starts a pass of the fixed point: no case of either, their binders' words cleared and kept (OrdinalSet.Cleared).
    internal void ResetCases() => (this.Stored, this.Occurrence) = (new(false, this.Stored.Binders.Cleared()), new(false, this.Occurrence.Binders.Cleared()));

    private static SlotCases Joined(SlotCases into, SlotCases cases, out bool changed)
    {
        var words = into.Binders.Words;
        var binders = into.Binders.Union(cases.Binders, ref words, out var added);
        changed = added || (cases.Unconditional && !into.Unconditional);
        return changed ? new(into.Unconditional || cases.Unconditional, binders) : into;
    }
}

/// <summary>An associated projection that a declaration's storage has (<see cref="DeclarationSchema.Kept"/>), with what a <see cref="GenericSlot"/> says of a Type argument.</summary>
/// <param name="Projection">The projection, over the declaration's own parameters.</param>
/// <param name="Variance">Its variance in the storage.</param>
/// <param name="Layers">What stands above it there.</param>
/// <param name="Carried">Whether it is only part of what the declaration's premises give (<see cref="Binding"/>.StandsAt).</param>
internal record struct KeptProjection(BoundType Projection, OriginVariance Variance, PositionLayers Layers, bool Carried);

/// <summary>Shared ordered generic and Origin binders for one declaration.</summary>
public sealed class DeclarationSchema(GenericSlot[] slots, OriginParameter[] origins)
{
    public IReadOnlyList<GenericSlot> GenericSlots { get; } = slots;

    public IReadOnlyList<OriginParameter> Origins { get; } = origins;

    // SPEC 15.3.5, 15.6 (PLAN G4072): each associated projection that the declaration's storage has, also in the declared Types that it stores, over the declaration's own
    // parameters. For Loans each is one more Type argument, after the declared ones: it stands where the storage puts it and is at an instance what the projection is there. One that
    // a callable's signature alone names is none. Found by the slot fixed point (Binding.AccumulateLayers), in the order of the first meeting; empty until the conformances
    // stand (Binding.KeepProjections).
    internal List<KeptProjection> Kept { get; } = [];

    // Whether the storage leads to more of them than the limit, as declared Types do that grow with each step, or has a Type of a declaration that does: none is kept then, and a
    // contract that has a Type of the declaration is no whole one (Binding.Grows).
    internal bool IsKeptPast { get; set; }

    // Whether the storage has any, kept or not.
    internal bool Keeps => this.IsKeptPast || this.Kept.Count > 0;
}

/// <summary>Immutable Origin expression. Identity belongs to its binder, or to the root occurrence of the Borrow it names
/// (<see cref="BorrowRoot"/>), never its spelling.</summary>
public sealed class BoundOrigin
{
    internal BoundOrigin(OriginKind kind, Koto? binder = null, int slot = 0, string? name = null, BoundOrigin[]? operands = null)
    {
        this.Kind = kind;
        this.Binder = binder;
        this.Declaration = binder;
        this.Slot = slot;
        this.Name = name ?? kind.ToString();
        this.Operands = operands ?? [];
        this.InputIndex = this.IsRigid ? slot % RigidLevel : slot;
        this.IsPerCall = kind is OriginKind.Input or OriginKind.Parameter ? binder is FunctionTypeKoto : operands is not null && Array.Exists(operands, static x => x.IsPerCall);
    }

    private const int RigidLevel = 1 << 16; // The slots of one level (InputSlot).

    public static BoundOrigin Static { get; } = new(OriginKind.Static, name: "static");

    public OriginKind Kind { get; }

    public Koto? Binder { get; }

    public int Slot { get; }

    public string Name { get; }

    public IReadOnlyList<BoundOrigin> Operands { get; }

    /// <summary>Gets the value input carrying this Origin; distinct from its inference slot. Below 0: an Origin of a signature at no input, as one that the
    /// header of a nested signature declares.</summary>
    public int InputIndex { get; internal init; }

    // SPEC 15.2.3, 15.3.4 (DECISIONS BU-73, R7-M561): what a Type as a borrow layer stores it (Binding.StoredSignature, its one writer) holds in the
    // place of each per-call Origin. It is `static` to every relation and every meet, which read the Kind, but no Origin that a Type stores:
    // the stored walk (StoredOrigins) leaves it out and gives a written `static`, and it bounds no region (HeldAlone). An identity of Types
    // compares the atom, so a Type closed to it is never one that a premise names: the question `is Owned` closes to `static` itself.
    internal static BoundOrigin Closed { get; } = new(OriginKind.Static, name: "static");

    // The bit of the input in a set over a signature's inputs; none for an Origin at no input and past the 64th.
    internal ulong InputBit => (uint)this.InputIndex < 64 ? 1UL << this.InputIndex : 0;

    // SPEC 8.2.3, 8.10, 15.3.4: whether a Function Type quantifies the Origin, or an operand of the meet that it is (a result's `{a and b}` over
    // two inputs, 15.3.1): the quantification structure of 8.2.3's Function row.
    internal bool IsPerCall { get; }

    // SPEC 15.6.4: whether this is what a part of a callable's signature that a contract shows at some choice of the callable (Binding.ChoiceOf, its one asker)
    // holds in the place of an Origin that a call of it chooses, by the number of that Origin in the part (TyCtxt.Choice), its slot. It is `static` to every
    // relation and every meet, like Closed, but may be any Origin, the same one at each place in the part, so no part that names it is proven equal to one
    // that does not: none of them, one at `static` included, outlives what it does (Binding.EqualOrigins).
    internal bool IsChoice => this.Kind == OriginKind.Static && this.Slot > 0;

    internal Koto? Occurrence { get; init; }

    // SPEC 15.2.3, 15.6.1 (PLAN G2134): the abstract Type whose owned atom this is (Binding.OwnedOrigin, its one writer): the meet of
    // OwnedOrigins(A) under every binding, a fixed Origin of A's declaring scope. Null for every other atom.
    internal BoundType? OwnedType { get; init; }

    internal bool IsOwned => this.OwnedType is not null;

    // SPEC 15.6.4, the names of a Type: the owned atom that stands for the content of a Type parameter in the graph of a call (ContractFlow), this one's own but for
    // that of an unresolved projection, or of the target made of a Type, which has the content of what it is rooted at (Rooted, written with OwnedType).
    internal BoundOrigin Content => this.Rooted ?? this;

    internal BoundOrigin? Rooted { get; init; }

    // SPEC 8.1.1, 15.2.3, 15.6.4 (PLAN G4060): whether, in the terms of its declaration, a use's Type arguments give the whole of this Origin: an
    // owned atom, a pair's outer Origin `o` (Binding.PairOuterOrigin), or a meet of which every operand is one. Asked of a declared end, never of
    // its image, which in a generic caller or in the declaration's own body is such an Origin too.
    internal bool GivenByArgument
    {
        get
        {
            var given = this.IsOwned || this.Operands.Count != 0 || this is { Kind: OriginKind.Parameter, Slot: < 0 };
            for (var i = 0; given && i < this.Operands.Count; i++)
            {
                given = this.Operands[i].GivenByArgument;
            }

            return given;
        }
    }

    // SPEC 15.2.3, Unresolved projections (PLAN G2264): the unresolved projection whose stored Origins this owned atom stands for; null for
    // every other atom, a Type parameter's and a pair target's included. The readers that relate such an atom by its parts read it.
    internal BoundType? Projection => this.OwnedType is { Kind: BoundTypeKind.AssociatedProjection } type ? type : null;

    // SPEC 8.2.3, 15.2.3: the Type of an owned atom that a view may have under another name: an unresolved projection, or the target made of a Type (BoundType.Stands).
    internal BoundType? Named => this.Projection ?? (this.OwnedType is { Stands: not null } made ? made : null);

    // SPEC 15.6.5, 15.3.4 (DECISIONS R7-M363): the declaration whose contract this atom belongs to, set when the atom is created: its
    // binder, except an owned atom's, which is its parameter's declaring declaration (Binding.OwnedOrigin). The ownership predicates read it
    // (Binding.InContract); identity, the interner's key and the atoms' order stay the binder's.
    internal Koto? Declaration { get; init; }

    // SPEC 15.6.5: the root occurrence of the one Borrow a Place atom names (Binding.PlaceAtom), its identity beside its binder, which
    // stays the Place's declaration: the owner-keyed interner and CompareOrigins read `BorrowRoot ?? Binder`. So is the call of an Unbound atom that
    // it has as its own of its callee's signature, whose binder is the part that failed there (Binding.SlotImage). Null for every other atom.
    internal Koto? BorrowRoot { get; init; }

    // SPEC 15.3.4, 15.3.7: whether this is a comparison's rigid Origin (InputSlot), not an input's declared one.
    internal bool IsRigid => this.Kind == OriginKind.Input && this.Slot >= RigidLevel;

    internal int TargetSlot { get; init; }

    // SPEC 10.8, 15.3.6: an inferred region, either temporary signature evidence or a body-local omitted Origin.
    // Its binder and slot give stable identity; local constraints and value flow determine the actual Loans.
    internal bool Open { get; init; }

    internal BindingSymbol? BorrowCondition { get; set; }

    // The body whose binding first formed the atom (Binding.ExecutableBodies.cs; DECISIONS R4-M101 E5): defined for a non-declaration
    // binder, which one body binds; a declaration binder's atom is read by its slot's role instead.
    internal ExecutableBody Body { get; init; }

    // SPEC 15.3.4, 15.3.7: the slot of input `input`'s atom at `level`, the one owner of the levels. Level 0 is the per-call Origin that a
    // signature's syntax declares. A comparison nested in n others (ComparisonPremises) reads its required signature's as the atom at level
    // n + 1: one Origin for one comparison and slot, another at every other level of its chain. The level is part of the identity as the
    // slot; Binder, Declaration and InputIndex are the declared atom's, so a record shows it as that input's
    // omitted Origin. Nothing limits a signature's inputs, so one with RigidLevel of them is refused here, before two levels share a slot.
    internal static int InputSlot(int level, int input)
        => input < RigidLevel ? checked((level * RigidLevel) + input)
            : throw new InvalidOperationException($"A compared signature has {RigidLevel} inputs or more (InternalInvariant; PLAN G2248).");

    // SPEC 15.4.4: whether this is a local input, the region slot of a local (Binding.DeclaredRegion) that its annotation declares in an input of the
    // innermost Function Type around it, a `var` local's region for a `let` too: a level below the local's other slots, so none of them is its atom.
    internal bool IsLocalInput => this is { Kind: OriginKind.Inference, Open: false } && this.Slot < -RigidLevel;

    internal static int LocalInputSlot(int slot) => slot - RigidLevel;

    // The level of a slot that InputSlot made.
    internal static int InputLevel(int slot) => slot / RigidLevel;
}

/// <summary>A retained semantic requirement, independent of successful name resolution. An <see cref="BindingObligationKind.OriginOutlives"/>
/// obligation with <c>Equality</c> requires <c>Longer == Shorter</c>, the relation at an invariant position (SPEC 15.6.1); one with a
/// <c>Clause</c> is a substituted declaration clause at its supplying argument or Type occurrence <c>Use</c> (SPEC 15.3.3, 15.6.1); one with
/// <c>WellFormed</c> is the well-formedness of the Type occurrence <c>Use</c> (SPEC 15.6.1), a callee's result premise substituted at the
/// call <c>Use</c>, the well-formedness of its result, or the intrinsic relation of an input's instantiated Type at that input (SPEC 15.3.7,
/// 15.6.4 step 3); one with neither is a fit, the producer's statement every consumer reads for the
/// record's source. <c>Discharge</c> names the check responsible for the obligation. <c>Cases</c> are the Semantics cases
/// the relation is required in (SPEC 15.6.5), by the pair binders in scope of <c>Use</c>
/// (<see cref="Binding.PairSlotCondition"/>): a debt says where it is owed as the premise it is owed for says where it holds; its proof may use the premises of exactly those cases. <c>Site</c> (H11b D5,
/// DECISIONS R4-M113) is its record's location when that is not <c>Use</c>: a local annotation's fit at the local's
/// initializer (DIAGNOSTICS); <c>Use</c> still resolves the ends and gives the premises and the
/// case mask. <c>Body</c> is the executable body Binding formed it in, none for a declaration's (Binding.ExecutableBodies.cs), part of its
/// identity. <c>Domain</c>: the domain of an associated Type applied among a nested signature's inputs (SPEC 15.6.1; PLAN G2498, G2485), which a
/// container's formation row keeps (OriginRelation.Domain); not in its key (ObligationKey).</summary>
public readonly record struct BindingObligation(BindingObligationKind Kind, Koto Use, BindingDeadline Deadline, BoundType? Type = null, BoundOrigin? Longer = null, BoundOrigin? Shorter = null, BoundLength? Length = null, bool Equality = false, Koto? Clause = null, bool WellFormed = false, OriginDischarge Discharge = OriginDischarge.Judgment, Koto? FixedBy = null, Koto? Site = null, bool Domain = false)
{
    internal ExecutableBody Body { get; init; }

    // The Semantics cases that require the relation (above). The region graph records it in the same cases (Binding.BoundOf).
    internal RegionCases Cases { get; init; }

    // OriginRelation.OnOpenPath: a use that the Final check refuses has not the path, so the row asks nothing (PrepareOriginRows); a Callable's row of one of several ways alike (AddWays).
    internal bool OnOpenPath { get; init; }

    // A Callable comparison's row (Binding.LeavesBodyRows, PLAN G492-a (ii)): its ends are read as the comparison reads them, a `let`
    // region of the use's body as the region (Binding.OriginAtUse with an obligation; the owner's O-363 (a)).
    internal bool Compared { get; init; }

    // A clause's OriginRelation.Layer, which a holder's formation keeps.
    internal BindingSymbol? Layer { get; init; }

    // SPEC 15.8.2 ("a relation that a Type or an Origin clause only states bounds the region and is no source"): the well-formedness or a clause of a Type
    // where the body writes or infers it, or a check over an Origin whose own equality failed in the call (OweOverMarks). Any other row may be what a value or a callee supplies "by its contract": a callee's
    // clause, what its body assumes of its inputs, its result and its constructor's Type (15.6.4). In its key, so that a stated row never stands for a supply.
    internal bool Stated { get; init; }

    // SPEC 15.6.4 step 3: a clause of the called signature (FormCallClauses), a Contract's that the signature reads included, or what a parameter's Type needs where no argument's own
    // Type stands (RequireInputPremises: a literal, a default): the call owes it, and no Type of an argument states it.
    internal bool OfSignature { get; init; }

    // SPEC 15.3.6: an own relation that its producer alone knows as one, since other rows name the same regions: of a Type argument of a call, which its solution owes
    // (RequireFormation; what the callee writes gives none), or what a compared Type needs of an Origin that an initializer infers (Binding.BoundInitializerOrigin).
    internal bool Own { get; init; }

    // SPEC 15.8.2 ("a callable that either calls, hands on or converts may supply, a callable by its contract"): a relation of a comparison that holds, whatever
    // proves it (Binding.PublishSupply). It is no row and no premise: only the reader that forms the comparison's rows takes it (FormComparisonRows, AddHandedBy), as a supply. A premise of a callee's input is one too (SupplyInput), which FormBodyRelation records.
    internal bool SupplyOnly { get; init; }

    // SPEC 15.3.6 ("What is only checked"), 10.1: a relation that "takes no part in a candidate": its body's judge follows it as any row, and it bounds neither of its ends, where it stands beside
    // the bounds (LocalRegion.Supplied, CheckedTargets), as a value that goes out may hold what it lets in and a caller may not choose what it asks (15.8.2). In its key: the row that bounds is another.
    // It goes to AddObligation, never through FormBodyRelation: the fit there bounds an open initializer's omitted Origin by the relation (ConjunctFit.Initializer).
    internal bool OnlyChecks { get; init; }
}

internal enum TypePosition : byte
{
    Explicit,
    Parameter,
    Result,
    Local,
    InstanceStorage,
    StaticStorage,

    // SPEC 15.4.2: a written Type that takes the Origins it omits from a given Type at the same position: a conversion's target outside a local's
    // declaration, from the operand (13.5.1; Owner is the conversion), or a Type argument in a Case Pattern, from the matched Type (6.5.2; Owner is
    // the Case reference).
    Given,

    // SPEC 13.6.4, 13.6.5: the target of a runtime Type test or a checked cast, which writes no Origin: each one is `static`, but a Function Type's own (15.3.4) (Target
    // completion's second row; Binding.CompleteTarget gives the first row's); Owner is the test or the cast's name (IsTestTarget).
    TestTarget,

    // SPEC 15.3.6, 15.4.2 (PLAN G2771): a Type written in an expression of an executable body (a function's or an accessor's), outside a
    // local and a Pattern; Owner is the expression it parameterizes or qualifies (Binding.IntroducingExpression). Every reader reads it as
    // it read a body's Explicit (OmittedOrigin's MissingOrigin) until G2771 c2 gives it the expression's inferred Origins.
    Expression,
}

// SPEC 15.3.7, the owner's (a): the required signatures of the Callable comparisons that enclose one, innermost first, each with its
// binder (CallableInstance.ExpectedBinder). A proof request made in a comparison assumes the well-formedness of its own required
// signature and of each enclosing one (ExtractOriginPremises); no other request sees them.
internal sealed class ComparisonPremises(BoundType required, Koto? binder, ComparisonPremises? outer)
{
    internal BoundType Required { get; } = required;

    internal Koto? Binder { get; } = binder;

    internal ComparisonPremises? Outer { get; } = outer;
}

// SPEC 8.4.3, 8.6.3, 8.8.2, 15.3.7 (PLAN G2607): the requirement that a conformance's comparison is made for, in the conforming
// declaration's terms: the declaration that states it (Binder), the conformance's bound reference (Reference), at which each part and
// premise of it is read (Binding.RequirementPart, AddRequirementPremises), the conformance itself (Conformance), whose published conditions
// are premises too, and the scope of D, P and its premises (Scope), in which the comparison is judged. Every comparison nested in the root
// carries it. The declaration itself is no place of the comparison, which is made
// at the conformance: its frames, as written, speak of the Contract's own parameters and Origins and of its enclosing declarations', which
// the conforming declaration can spell too (`Self is (G{z}).K` in G). Default: no conformance's comparison. Of a conformance alone, without a
// requirement: what is judged for one path at its clause or a specification (Binding.AddConformancePremises).
// Evidence: what the publication gives a request beside these while no column stands (PremiseEvidence); null in every judged comparison.
internal readonly struct ComparedRequirement(Koto? binder, BoundType? declared, BoundConformancePath conformance, BoundType? reference, BoundType? self, BindingScope? scope)
{
    internal ComparedRequirement(BoundConformancePath conformance)
        : this(null, null, conformance, null, null, null)
    {
    }

    internal Koto? Binder { get; } = binder;

    // The requirement's signature as its declaration writes it, before the reference and Self: what its own text states, apart from what a
    // binding, an argument of the reference or Self holds (Binding.AddRequirementPremises).
    internal BoundType? Declared { get; } = declared;

    internal BoundConformancePath? Conformance { get; } = conformance;

    internal BoundType? Reference { get; } = reference;

    // The conforming Type, the requirement's Self.
    internal BoundType? Self { get; } = self;

    internal BindingScope? Scope { get; } = scope;

    internal PremiseEvidence? Evidence { get; init; }

    // Whether `other` is this requirement of this conformance, which give its reference, Self and scope, beside the same evidence.
    internal bool Same(in ComparedRequirement other)
        => ReferenceEquals(this.Binder, other.Binder) && ReferenceEquals(this.Conformance, other.Conformance) && ReferenceEquals(this.Evidence, other.Evidence);
}

// SPEC 8.6.1 (PLAN G3186): what the evidence for the premises of a compared signature gives (Rows), which each request made in the comparison assumes too
// (Binding.Assume), and what a whole comparison made with it takes: each relation that the same comparison without the rows (Without) leaves unproven and that they prove (Taken; Binding.Take).
internal sealed class PremiseEvidence(List<Binding.OriginRelation> rows)
{
    private PremiseEvidence? without;

    internal List<Binding.OriginRelation> Rows { get; } = rows;

    internal List<Binding.OriginRelation> Taken { get; } = [];

    // One object, by which the requests without the rows share their environment (ComparedRequirement.Same); inside nested signatures it holds what their inputs give.
    internal PremiseEvidence Without
    {
        get => this.without ??= new([]);
        init => this.without = value;
    }

    // The same evidence inside nested signatures, by the set of their inputs (Binding.EvidenceAround).
    internal Dictionary<BoundType, PremiseEvidence> Around { get; } = [];
}

// SPEC 10.7, 15.3.4, 15.3.7: one Callable comparison of an implementation with a required signature (Expected), nested in the
// comparisons Outer names. Expected is the required signature opened (Binding.OpenedSignature): its own per-call Origins are this
// comparison's rigid ones (BoundOrigin.InputSlot), which no other comparison of the chain names, whatever syntax formed its signatures; a
// requirement's are its declaration's. They are related only by the required signatures' own well-formedness. The implementation is
// compared as its solution's image: a nested Function Type's own per-call Origins replaced by the required inputs' outer Origins at their
// positions (RelationWalk.FunctionFits), a definition's by its solve (ContractFits, CompareCallableContracts), so every Origin of a
// compared part is compared as written. Rows is the comparison's row sink (DECISIONS <G492-a (iii)>,
// SPEC 15.6.1 under the owner's O-261 Q2 (a)): the reader that built the query takes the region conjuncts its premises leave unproven
// (Binding.LeavesBodyRows) and forms or drops them; null: no reader, so such a conjunct is not proven. A nested comparison inherits it.
internal readonly struct CallableInstance
{
    private readonly BoundType? expected;
    private readonly Koto? expectedBinder;
    private readonly ComparisonPremises? outer;

    internal CallableInstance(BoundType? expected, Koto? expectedBinder, ComparisonPremises? outer)
    {
        this.expected = expected;
        this.expectedBinder = expectedBinder;
        this.outer = outer;
    }

    // The binder of the required signature's generic parameters (SignatureEquals' slots); null where the comparison has no such signature.
    internal Koto? ExpectedBinder => this.expectedBinder;

    // The required signature whose own well-formedness the comparison's proofs assume; null outside a comparison.
    internal BoundType? Expected => this.expected;

    internal ComparisonPremises? Outer => this.outer;

    // The requirement whose implementation a conformance compares; default for any other comparison.
    internal ComparedRequirement Requirement { get; init; }

    // SPEC 8.8.2: the scope the comparison is judged in when no syntax gives it, a conformance scope of D, P and the requirement's
    // premises; null: the scope of the use it is made at (Binding.RelationScope).
    internal BindingScope? Scope => this.Requirement.Scope;

    // The row sink of the reader that built the query (see the type's contract); a nested comparison carries it.
    internal List<BindingObligation>? Rows { get; init; }

    // SPEC 15.3.6: whether the request tries one operand of a meet at the shorter end (Binding.ComparedFit): it leaves no row (Binding.LeavesBodyRows),
    // since the row would be the whole meet's, and keeps the sink, whose rows are premises of each request of the comparison (Binding.AssumeOwed).
    internal bool MeetOperand { get; init; }

    // SPEC 15.8.2: whether the comparison publishes to Rows, marked, what holds too, a supply of the body that hands on or converts the callable (Binding.PublishSupply,
    // Binding.MayStore); a nested comparison carries it.
    internal bool Supplies { get; init; }

    // SPEC 8.3, 15.6.1: a whole-contract comparison that nothing continues, a Constraint's proof: it takes no row, and no later use of the
    // compared Type decides what it leaves open, so it decides each condition itself but what its body still infers (Binding.ComparedAtRegion).
    // The walk says so at each comparison of such a query (RelationWalk.FunctionFits).
    internal bool Proof { get; init; }

    // SPEC 15.3.7, 15.6.1 (PLAN G2224): the anonymous function whose contract a root comparison made at its own literal judges, which is
    // a premise of its body alone, so no request of the comparison assumes its frame (ExtractOriginPremises); a nested comparison carries it
    // (RelationWalk.Comparison). Null: the implementation is no such literal.
    internal FunctionKoto? Literal { get; init; }

    // The same literal without the comparison's required sides: the request of a comparison that asks without them on purpose, since a
    // later use of the compared Type has no such premise (LeavesBodyRows' gate, ComparedRegionLimit, the walk's Regional). InComparison is
    // false for it and it has no row sink, so it reads values as a request outside a comparison does.
    internal CallableInstance LiteralAlone => new() { Literal = this.Literal };

    // SPEC 15.6.1 ("unless the requirement's own premises prove it"; DECISIONS R7-M516, PLAN G2819), the mirror of LiteralAlone: the same
    // comparison without the place where it is made: its required sides (Expected, its binder, Outer, Requirement), no row sink and
    // no literal. A request in it assumes what the comparison itself brings (Binding.Assume: the required signatures' own well-formedness,
    // a required definition's result clauses, the conformance) with the solver's premise-free rules, and nothing of the place: no
    // enclosing definition's premises and no relation of the body (R5, J1, the owed rows), which are no premises (15.6.1 Errors). Its
    // readers are LeavesBodyRows' Row, a conjunct it proves is exempt, any other conjunct over a body region is the body's relation, and SupposesMore.
    internal CallableInstance RequirementAlone => new(this.expected, this.expectedBinder, this.outer) { Requirement = this.Requirement, RequirementOnly = true };

    // Whether the request is RequirementAlone's: the premise session keys its environment apart (OriginPremiseSession.Environment) and
    // BeginRequest builds it from Assume alone.
    internal bool RequirementOnly { get; private init; }

    // What the request asks for (BindingObligation's marks): neither, a fit of two parts, which is evidence of a region that it bounds; or what a Type needs of itself, a clause that a callable or
    // its Type declares, or a layer's or a stored part's well-formedness, which gives a region nothing (SPEC 10.8, 15.3.6). Who asks says it (Needing), and each row that the request leaves
    // to the body carries it (Binding.LeavesBodyRows, their one writer).
    internal Koto? Clause { get; private init; }

    internal bool WellFormed { get; private init; }

    // Whether it asks what a Type needs of itself, an own relation of a Type with inference variables of its own (SPEC 15.3.6).
    internal bool IsNeed => this.WellFormed || this.Clause is not null;

    // The same comparison, asked for `clause`, or without one for a Type's well-formedness (WellFormedPremise.Clause).
    internal CallableInstance Needing(Koto? clause) => this with { Clause = clause, WellFormed = clause is null };

    // The enclosing premises of a comparison nested in this one: this comparison's required signature before its own enclosing ones.
    // A signature that carries no Origin has no well-formedness, so it adds no node.
    internal ComparisonPremises? Enclosing => this.expected is { CarriesOrigin: true } required ? new(required, this.expectedBinder, this.outer) : this.outer;

    // Whether `other` is this comparison: the same required signature, binder, enclosing comparisons, requirement, literal and row sink
    // (without a boxing Equals).
    internal bool Same(in CallableInstance other)
        => ReferenceEquals(this.expected, other.expected) &&
            ReferenceEquals(this.expectedBinder, other.expectedBinder) && ReferenceEquals(this.outer, other.outer) && this.Requirement.Same(other.Requirement) &&
            ReferenceEquals(this.Literal, other.Literal) && ReferenceEquals(this.Rows, other.Rows);

    // SPEC 15.3.7: whether the comparison quantifies `origin`, or an operand of it: an Origin that its required signature declares, or a
    // required per-call Origin, this comparison's or an enclosing one's (BoundOrigin.IsRigid); the implementation's own are replaced by
    // their images before it is compared. Every other Origin is compared as written, as at the use.
    internal bool Quantifies(BoundOrigin origin)
    {
        if (origin.IsRigid || (origin is { Kind: OriginKind.Parameter or OriginKind.Input, Binder: { } binder } && ReferenceEquals(binder, this.expectedBinder)))
        {
            return true;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.Quantifies(origin.Operands[i]))
            {
                return true;
            }
        }

        return false;
    }
}

// CallQualifier: the Type expression qualifies a called member in an expression (SPEC 15.4.4), whose omitted Origin slots the call
// infers; Member judges them once the member is known.
// Projected: the Type stands in a projection's subject or Contract reference, which the projection's Type does not hold (SPEC 8.2.3).
// Inputs: the inputs of the Function Type whose result the Type is, as formed so far, since no node keeps a withheld one's (InputLoan).
// InExpression: the Type stands in an expression outside a local (SPEC 15.3.6, 15.4.4: a body, a Property's initializer, a default, a base call) or in a
// length (9.7.2), whichever row completes what it omits. StandsInExpression (15.6.1: whose node owes its
// clauses) holds in a local's initializer and at a conversion's target too.
internal readonly record struct TypeBindingContext(TypePosition Position, Koto Owner, int Slot = 0, bool Direct = false, bool SuppressOuter = false, bool CallQualifier = false, bool Projected = false, BoundType? Inputs = null, bool InExpression = false)
{
    internal TypeBindingContext Nested => this with { Direct = false, SuppressOuter = false };
}

// The Origin declaration of a definition, a Type or a local (SPEC 15.3.1-15.3.6): the names it declares outside a signature, the replacements that resolve its
// omitted Origins, its pending slots and its clauses, with the records they are made of (Binding.OriginDeclarations.cs binds them).
// OriginDeclaration's contract (its state has one read path, its members below, and one formation, `Forming`):
// - Responsibility: the state of one owner's Origin declaration across a bind, and every answer another component reads from it.
// - Inputs: the formation's writes (BeginOriginDeclaration, CompleteOriginDeclaration and its failure scope, the local and initializer
//   inference, a function's inherited contract), made only through `Forming` in the formation's files (ArchitectureRulesTest). An
//   occurrence of that name forms the declaration it names: it reads no other declaration and answers no other component.
// - Outputs: `Resolves`, `Substitution`, `Substitutions` and `SubstitutionPairs` (ResolveOrigin follows them; a function's inherited
//   contract copies its original's, a local's declaration fixes its regions); `Completed` and `Relations`; `PendingCause`;
//   `DeclaredAt`; a struct's or enum's `FormationRows`, the rows of its stored Types, its base included, the declaration judge publishes
//   (PublishFormations, SPEC 15.3.2, 15.3.3; O-757 (A), O-819 (B)), and its `FormationEvidence`, the conditions of the conformances
//   that their formation uses (SPEC 15.6.1; PublishEvidence; PLAN G2242). Each is the state as the formation left it, with no judgment.
// - A failed clause's answers (SPEC 15.3.3, 23.1.2; H11b-0 B1): a clause that does not bind fails itself, never its owner or the
//   declaration's other clauses. A failed clause's bound Origins (the formation's FailedClauses)
//   are no premise or obligation anywhere and name only the slots it leaves Unbound (RestsOnFailedClause). Every other
//   answer is the declaration's without the failed clauses: its bound clauses are `Relations`, its equalities make `Substitution`s
//   (a local's slot, by the conditions that its Types publish, its region valued by the other end, FixedRegion; SPEC 15.3.6),
//   it `Resolves` and is `Completed` as one with no failed clause, and only the pending slots a failed clause names (RestsOnFailedClause)
//   stay Unbound, each resting on `PendingCause`: the first failed clause, or the Type or alias target that failed
//   before completion, or a local's initializer that gave no Type (RestPendingOn).
// - Before completion ends: begun, `DeclaredAt` answers and `Relations` is empty; during completion `Relations` holds the clauses bound so far.
// - Invariants: a state member is private; every read outside the formation's files is one of the read members, so the readers of a
//   declaration are their callers; Reset returns every answer to the unbegun declaration's (not `Resolves`, not `Completed`, empty).
// - Prohibitions: no read member writes or decides; no second copy of a state member; `Forming` outside the formation's files.
public sealed partial class Binding
{
    internal sealed class OriginDeclaration(Koto owner)
    {
        private readonly Dictionary<string, IdentifierNameKoto> declared = new(StringComparer.Ordinal);
        private readonly Dictionary<BoundOrigin, BoundOrigin> replacements = new(ReferenceEqualityComparer.Instance);
        private readonly List<PendingOriginSlot> pending = new(2);
        private readonly List<OriginRelation> relations = new(2);
        private List<OriginRelation>? formation;
        private List<OriginRelation>? evidence;
        private List<(BoundType Subject, BindingSymbol Contract)>? projections;
        private bool published;
        private BindingScope? scope;

        // 0: not begun. 1: begun, its pending slots collected. 2: its pending slots completing. 3: completed.
        private int state;

        // The failed part its pending Origins rest on (RestPendingOn): a failed clause, or its Type or alias target that
        // failed before completion, or a local's initializer that gave no Type. Written for every owner and read by UnboundCause, for
        // Binding's readers of an Unbound atom (RestingPart, a declaration's rows); A5's view classes every Unbound atom Dependent
        // (DECISIONS R4-M118).
        private Koto? pendingFailure;

        // The bound Origins of each clause that failed, null where an operand is unavailable (FailOriginClause): it leaves Unbound only
        // the inference variables they name (RestsOnFailedClause; DECISIONS BU-68). Kept across binds.
        private List<(BoundOrigin? Left, BoundOrigin? Right)>? failedClauses;

        internal Koto Owner { get; } = owner;

        // A local's (a FieldKoto, the parser's local declaration), which has no clause (SPEC 15.3.3) and whose slots are its regions; every
        // other owner's clauses are its contract.
        internal bool IsLocal => this.Owner is FieldKoto;

        // The formation's view of the state, named only in the formation's files.
        internal Formation Forming => new(this);

        // Whether its substitutions are published: its pending slots are completing or it is completed.
        internal bool Resolves => this.state >= 2;

        // Whether its completion ended: its clauses are bound (each failed one aside) and its substitutions made.
        internal bool Completed => this.state == 3;

        // Whether it stands for a function that writes no line, made by a projection of its header or kept from the last pass: the header reads as one with
        // no declaration until its end (BindFunctionHeader).
        internal bool Filed => this.state == 0 && this.Owner is FunctionKoto && OriginClauses.Get(this.Owner).Count == 0;

        // The number of substitutions, ResolveOrigin's bound on a chain.
        internal int Substitutions => this.replacements.Count;

        // Each substitution, an Origin and what replaces it: what a function's inherited contract copies from its original's, and the
        // region slots a local's declaration fixes (FixDeclaredRegions).
        internal SubstitutionList SubstitutionPairs => new(this.replacements);

        // The clauses that bound, in order, each failed one aside: empty before completion, which adds them one by one. A signature's domains
        // (StateDomains) and the conditions of the conformances that its Types use as evidence (StateEvidence) follow them, each under its rule.
        internal ReadOnlySpan<OriginRelation> Relations => CollectionsMarshal.AsSpan(this.relations);

        // A struct's or enum's published well-formedness beside its clauses, in its own terms (PublishFormations): empty for every other
        // owner and before the declaration judge publishes it.
        internal ReadOnlySpan<OriginRelation> FormationRows => CollectionsMarshal.AsSpan(this.formation);

        // SPEC 15.3.2, 15.6.1, 8.6.1 (PLAN G2242): the Origin conditions of the conformances that the formation of its stored Types uses as
        // evidence, in its own terms as its rows are (Binding.PublishEvidence, their one writer): owed where the Type is formed
        // and assumed where it is assumed well formed, as every row of the one list (Binding.NextClause). A signature's are those of its Relations that
        // its written projections use (Binding.StateProjections): no part of its resolved Types shows them to a solve (CollectDeclaredRelations).
        internal ReadOnlySpan<OriginRelation> FormationEvidence => CollectionsMarshal.AsSpan(this.evidence);

        // The projections that a function's contract writes in its signature outside every nested result, in its own terms. A header that restates its
        // original's contract (SPEC 8.13.2) has none: it takes the original's (CompleteImplementationOrigins).
        internal ReadOnlySpan<(BoundType Subject, BindingSymbol Contract)> ContractProjections => CollectionsMarshal.AsSpan(this.projections);

        // Whether the declaration judge published its formation (PublishFormations ended, its one writer; false for every other owner):
        // before it the formation is no premise (rule W, DECISIONS R7-M422), which its two premise readers test (ExtractOriginPremises' own
        // Type, AddTypeClausePremises' formation part); the obligation side reads the formation under construction.
        internal bool FormationPublished => this.published;

        // The failed part its Unbound pending Origins rest on (RestPendingOn), or null.
        internal Koto? PendingCause => this.pendingFailure;

        // One step of ResolveOrigin: the Origin an equality, a completed pending slot or an inferred bound substitutes for `origin`.
        internal BoundOrigin? Substitution(BoundOrigin origin) => this.replacements.GetValueOrDefault(origin);

        // Whether the declaration declares a name outside a signature's list (DeclaredAt).
        internal bool HasSets => this.declared.Count != 0;

        // The Name that declares the Origin `name` in the declaration outside a signature's list (SPEC 15.3.4), a refused one among them, whatever its
        // completion's outcome; its parent is the Type it stands in.
        internal IdentifierNameKoto? DeclaredAt(string name) => this.declared.GetValueOrDefault(name);

        // These Names, each under its name: what a function's inherited contract takes from its original's.
        internal DeclaredNameList DeclaredNames => new(this.declared);

        // A local's open slots that the clauses of its declared Types, taken together, make equal (SPEC 15.3.6; CloseEqualities), which
        // FixDeclaredRegions records as region bounds.
        internal List<(BoundOrigin Longer, BoundOrigin Shorter)> Equal { get; } = new();

        internal void AddProjection(BoundType subject, BindingSymbol contract) => (this.projections ??= new(1)).Add((subject, contract));

        internal void Reset()
        {
            this.state = 0;
            this.Equal.Clear();
            this.pendingFailure = null;
            this.failedClauses?.Clear();
            this.scope = null;
            this.declared.Clear();
            this.replacements.Clear();
            this.pending.Clear();
            this.relations.Clear();
            this.formation?.Clear();
            this.evidence?.Clear();
            this.projections?.Clear();
            this.published = false;
        }

        internal readonly struct Formation(OriginDeclaration declaration)
        {
            internal ref BindingScope? Scope => ref declaration.scope;

            internal ref int State => ref declaration.state;

            internal ref Koto? PendingFailure => ref declaration.pendingFailure;

            internal ref List<(BoundOrigin? Left, BoundOrigin? Right)>? FailedClauses => ref declaration.failedClauses;

            internal Dictionary<string, IdentifierNameKoto> Declared => declaration.declared;

            internal Dictionary<BoundOrigin, BoundOrigin> Replacements => declaration.replacements;

            internal List<PendingOriginSlot> Pending => declaration.pending;

            internal List<OriginRelation> Relations => declaration.relations;

            internal List<OriginRelation> FormationRows => declaration.formation ??= new(2);

            internal List<OriginRelation> FormationEvidence => declaration.evidence ??= new(2);

            internal ref bool Published => ref declaration.published;
        }

        // The substitutions as pairs for `foreach`, in the order the formation made them; it hands out no collection.
        internal readonly struct SubstitutionList(Dictionary<BoundOrigin, BoundOrigin> pairs)
        {
            public Dictionary<BoundOrigin, BoundOrigin>.Enumerator GetEnumerator() => pairs.GetEnumerator();
        }

        // The declared Names for `foreach`, as SubstitutionList.
        internal readonly struct DeclaredNameList(Dictionary<string, IdentifierNameKoto> names)
        {
            public Dictionary<string, IdentifierNameKoto>.Enumerator GetEnumerator() => names.GetEnumerator();
        }
    }

    internal readonly record struct PendingOriginSlot(Koto Use, BindingScope Scope, TypeBindingContext Context, bool Exclusive, int Slot, BoundOrigin Origin, BindingSymbol? BorrowCondition)
    {
        // SPEC 15.3.4, 15.3.6, 15.4.3: whether a slot of a local's written Type is one of the local's inference variables, which the equalities of its
        // declaration fix: one of its own Type or of a nested signature's input. An Origin omitted in a nested result is none: the result's defaults
        // complete it (OmittedOrigin), with an Origin of each call or `static`, whatever a condition says of it.
        internal bool Inferred => this.Context.Position != TypePosition.Result;
    }

    // A clause (Syntax its OriginRelationKoto, every case) or a formation row (Syntax the stored Type's layer node, Cases its Semantics
    // cases in its declaration's pair binders, SPEC 15.6.5).
    // `Rule`: the rule that every premise walk enters the row under, where the row has one of its own (null: the walk's). Domain: a condition of an
    // associated Type that a written Type applies (StateDomains: a signature's; a Field's among a nested signature's inputs, its container's
    // formation row, MoveFormationRows), no clause of the declaration: every reader takes it as one, but a call's solve takes it as the
    // well-formedness that it is (CollectDeclaredRelations). Evidence: a condition of a conformance (a path's OriginConditions, FormationEvidence, a
    // signature's StateEvidence), which bounds a solve with the part that uses the conformance (BoundingEvidence; a written projection's, with the
    // clauses) and fixes no slot.
    // `Cases`: where the row holds. One that a borrow layer stores needs the binder's borrow (PairSlotCondition), one of a binder's `owner` case excludes its
    // numbers (AddCopyRows; never All). Every reader of a premise takes both (AddPremise), and so does a use that owes the row (BindingObligation.Cases), whose
    // judge asks it in those cases alone.
    // `Layer`: for the row of a pair's own layer `t{r}/X` (OwnLayer), t: its longer end at a use is TargetImage's.
    internal readonly record struct OriginRelation(
        BoundOrigin Longer, BoundOrigin Shorter, bool Equality, Koto Syntax, RegionCases Cases = default, OriginPremiseRule? Rule = null,
        BindingSymbol? Layer = null)
    {
        // Whether the row is a condition of a conformance whose path was open where the use owed it (AddEvidenceRows).
        internal bool OnOpenPath { get; init; }

        // SPEC 8.3.3: whether a column has the row only since a way that leads back counts there (Owed): an inherited path that fails by such rows alone is Unknown (VerifyInheritedConformance).
        internal bool Counted { get; init; }

        // Whether the row is one that a Callable condition leaves to the body (Binding.CallableRows; BindingObligation.Compared): what makes a way available, and none that the way leaves (AddWays).
        internal bool Compared { get; init; }

        // Whether the body of the use decides the row (Binding.AssumedRows), of a reading that passes Loans alone.
        internal bool Assumed { get; init; }

        // Such a row's BindingObligation.WellFormed.
        internal bool WellFormed { get; init; }
    }
}
