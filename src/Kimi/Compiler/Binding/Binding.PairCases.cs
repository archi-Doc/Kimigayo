// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

/// <summary>Semantics cases of pair binders (SPEC 8.15): the outer Origin <c>o</c> of a pair's whole Type (SPEC 8.1.1; a raw
/// argument's binding states none, <c>TyCtxt.PairBinding</c>), the complete Type every pair layer takes in one admitted case, the
/// bare-acquisition plan per case (SPEC 8.14), the binders in scope of a body, the one enumeration of a node's case assignments
/// (<c>Cases</c>, <c>ResolvedCases</c>), the cases a pair layer's slot exists in (<c>PairSlotCases</c>, read by <c>PairSlotCondition</c>
/// and a result default), a binder's number as a <see cref="BorrowPattern"/> (<see cref="PairBinder.Bit"/>, written by
/// <c>PairBinders</c> alone and read by <c>PairSlotCondition</c> and <c>ScopeNumbers</c>), a Condition's contract test in a body
/// (<c>InBody</c>) and the located limit of an argument whose split differs by case at a slot whose declaration reads the split
/// (<c>LimitSplits</c> with <c>ReadsSlotSplit</c>, temporary).</summary>
public sealed partial class Binding
{
    /// <summary>The Semantics in <see cref="SemanticsMask"/> bit order, the enumeration order of Semantics cases (SPEC 8.15).</summary>
    internal static readonly SemanticsKind[] SemanticsOrder =
    [
        SemanticsKind.Owner, SemanticsKind.Ref, SemanticsKind.Uniq, SemanticsKind.Obj, SemanticsKind.Rc, SemanticsKind.Arc, SemanticsKind.ObjRef, SemanticsKind.ObjUniq, SemanticsKind.Raw,
    ];

    // PairBinders' lists, nested scratch: a collection admits sets (AdmittedSemantics), which may reach another PairSlotCondition or
    // InBody, so each caller rents its own list and returns it in reverse renting order (ScratchBuffers' contract). The lists
    // are retained, so a warm query allocates nothing.
    private readonly List<List<PairBinder>> binderLists = new();

    // LimitSplits' working state (ResetSplits empties it), retained, so a warm pass allocates nothing: the uses it judges; the Types walked and the
    // arguments recorded in a premise scope; ReadsSlotSplit's answers, and what its query in progress asked so far (none: no query is
    // in progress).
    private readonly List<SplitUse> splitUses = [];
    private readonly HashSet<(BoundType Part, BindingScope Scope)> limitTypes = [];
    private readonly HashSet<(BoundType Argument, BindingScope Scope)> limitArguments = [];
    private readonly Dictionary<(BindingSymbol Declaration, BindingSymbol Slot), bool> slotSplitReads = [];
    private readonly HashSet<(BindingSymbol Declaration, BindingSymbol Slot)> slotSplitAsked = [];

    private int binderDepth;

    // PairSlotCases' moment before clausesBindable: set when BindConstraints has bound every Semantics premise (BindSemanticsPremises),
    // cleared by ResetPass, read by PairSlotCases alone, and removed with its Unsettled answer (PairSlotCases' contract).
    private bool semanticsBound;

    private SlotSplitHeader? slotSplitHeader; // ReadsSlotSplit's walk, made once.

    /// <summary>The admitted cases of its binder a pair layer's outer-Origin slot exists in (<see cref="PairSlotCases"/>); Unsettled while
    /// clause binding may still narrow the set (PairSlotCases' contract).</summary>
    internal enum SlotPresence : byte
    {
        Never,
        Every,
        Some,
        Unsettled,
    }

    /// <summary>Appends the Semantics of a mask in bit order, separated.</summary>
    /// <param name="text">The text to append to.</param>
    /// <param name="mask">The Semantics.</param>
    /// <param name="separator">The separator between two Semantics.</param>
    internal static void AppendSemantics(StringBuilder text, SemanticsMask mask, string separator)
    {
        var first = true;
        for (var i = 0; i < SemanticsOrder.Length; i++)
        {
            if ((mask & SemanticsOrder[i].ToMask()) != 0)
            {
                text.Append(first ? string.Empty : separator).Append(SemanticsOrder[i].ToText());
                first = false;
            }
        }
    }

    /// <summary>Gets the point whose Semantics premises give one pair binder's admitted set where a relation is judged (SPEC 8.3.4,
    /// 8.8.2; PLAN G801): the relation's scope (<see cref="RelationScope(ref UseScope, in CallableInstance)"/>) when the binder is in scope there, its declaring scope on
    /// that scope's chain (a conforming Type's binder in its conformance scope, a requirement's own in its premises scope, which states its
    /// clauses at the bound reference, a body's or its Type's binder at a use). Any other binder a relation meets belongs to another
    /// signature (an implementation's own before correspondence, a callee's), whose clauses are all its premises: its declaring scope. A declaration's own relation has no scope and reads that
    /// scope too.</summary>
    /// <param name="binder">The pair binder.</param>
    /// <param name="relation">The relation's scope; none for a declaration's own relation.</param>
    /// <returns>The scope whose premises give the binder's admitted set.</returns>
    internal static BindingScope AdmittedScope(BindingSymbol binder, BindingScope? relation)
    {
        for (var current = relation; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current.Requirement ?? current, binder.Scope))
            {
                return relation!;
            }
        }

        return binder.Scope;
    }

    /// <summary>Tests whether a layer's Origin is an outer Origin (SPEC 8.1.1's "Outer Origin: yes" rows, 8.1.2): a safe borrow's, the
    /// one <see cref="Form"/> keeps, or a pair layer's outer-Origin slot (<see cref="OuterOrigin"/>). A Slice's own Origin is none.</summary>
    /// <param name="layer">A Type.</param>
    /// <returns>Whether its Origin is its outer Origin.</returns>
    internal static bool HasOuterOrigin(BoundType layer)
        => IsBorrow(layer.Semantics) || TryPairLayer(layer, out _, out _);

    /// <summary>Tells whether a bare acquisition of a pair-layer Place Reborrows in some admitted case (SPEC 8.14): the use is then
    /// exclusive in that case, the strongest a Closure's receiver can be over its cases (SPEC 7.7.3).</summary>
    /// <param name="type">The stored Type of the Place.</param>
    /// <param name="node">The acquiring syntax, whose scope supplies the premises.</param>
    /// <returns>Whether an admitted case Reborrows.</returns>
    internal bool BareReborrows(BoundType type, Koto node)
    {
        this.BareAcquisition(type, node, out var reborrow);
        return reborrow != SemanticsMask.None;
    }

    /// <summary>Tells whether a pair layer is invariant in its target (SPEC 15.3.5): its binder admits <c>uniq</c>, <c>obj</c>,
    /// <c>objuniq</c> or <c>raw</c>, so a relation between its targets must hold as an equality in a generic body; the admitted set
    /// is read at the binder's point (<see cref="AdmittedScope"/>).</summary>
    /// <param name="type">A Type.</param>
    /// <param name="use">The use the relation is judged at; none for a declaration's own relation.</param>
    /// <param name="comparison">The comparison the relation belongs to.</param>
    /// <returns>Whether <paramref name="type"/> is a pair layer with an invariant admitted Semantics.</returns>
    internal bool InvariantAdmitted(BoundType type, Koto? use, in CallableInstance comparison)
    {
        if (type.Kind == BoundTypeKind.SemanticsAdaptation)
        {
            // Each child is a complete case Type and enforces its own layer variance.
            return false;
        }

        return TryPairLayer(type, out var whole, out _) && type.Symbol is { } binder &&
            (this.AdmittedSemantics(whole, AdmittedScope(binder, this.RelationScope(use, comparison))) & InvariantTargets) != 0;
    }

    /// <summary>Gets the scope a relation is judged in (SPEC 8.3.4, 8.8.2; PLAN G801): its comparison's own (a conformance scope),
    /// else its use's, which the holder of the use finds once (<see cref="UseScope"/>).</summary>
    /// <param name="use">The use the relation is judged at.</param>
    /// <param name="comparison">The comparison the relation belongs to.</param>
    /// <returns>The relation's scope.</returns>
    internal BindingScope RelationScope(ref UseScope use, in CallableInstance comparison)
        => comparison.Scope ?? use.Scope(this);

    /// <summary>Gets the scope a relation is judged in (<see cref="RelationScope(ref UseScope, in CallableInstance)"/>) for a use held
    /// as syntax; a declaration's own relation has no use, so only its comparison's scope, if any.</summary>
    /// <param name="use">The use the relation is judged at; none for a declaration's own relation.</param>
    /// <param name="comparison">The comparison the relation belongs to.</param>
    /// <returns>The relation's scope, or null.</returns>
    internal BindingScope? RelationScope(Koto? use, in CallableInstance comparison)
    {
        if (use is null)
        {
            return comparison.Scope;
        }

        var at = new UseScope(use);
        return this.RelationScope(ref at, comparison);
    }

    /// <summary>Gets the admitted set of a pair layer's binder (SPEC 8.3), from its declaring scope, which every occurrence of the layer
    /// shares; None for another Type.</summary>
    /// <param name="type">A Type.</param>
    /// <returns>The admitted Semantics.</returns>
    internal SemanticsMask LayerAdmitted(BoundType type)
        => TryPairLayer(type, out var whole, out _) && type.Symbol is { Scope: { } scope } ? this.AdmittedSemantics(whole, scope) : SemanticsMask.None;

    /// <summary>Tests whether a Type has a borrow value's outer Semantics (SPEC 3.4.1, 10.2.2 item 2): <c>ref</c>, <c>uniq</c>,
    /// <c>objref</c> or <c>objuniq</c>, or a pair layer whose binder's admitted set lies within <c>borrow</c> (SPEC 8.3.4,
    /// <see cref="LayerAdmitted"/>; PLAN G924, the owner's O-416 (b)).</summary>
    /// <param name="type">A Type.</param>
    /// <returns>Whether its outer Semantics is a borrow's.</returns>
    internal bool HasBorrowSemantics(BoundType type)
        => TryPairLayer(type, out _, out _)
            ? this.LayerAdmitted(type) is not SemanticsMask.None and var admitted && (admitted & ~SemanticsMask.Borrow) == 0
            : type.Kind == BoundTypeKind.Semantics && IsBorrow(type.Semantics);

    /// <summary>Gets the outer Origin <c>o</c> of a pair's whole Type (SPEC 8.1.1): one fixed Origin per pair binder, shared by every
    /// occurrence of the original <c>s/T</c>, present only in the admitted borrow cases and never written in source. The whole Type
    /// itself keeps no Origin; this atom is the binder's and is obtained only through <see cref="OuterOrigin"/>.</summary>
    /// <param name="target">The pair's SemanticsTarget symbol.</param>
    /// <returns>The interned atom, stable across rebinds.</returns>
    internal BoundOrigin PairOuterOrigin(BindingSymbol target)
    {
        // A negative slot keeps the atom apart from the declared Origins of the same binder (slots 0 and up, Binding.Origins);
        // the closure environment slots of Binding.ArgumentOperations are Projection atoms and never meet a Parameter atom.
        var key = (target.Scope.Owner, OriginKind.Parameter, -1 - target.Slot, target.Scope.Owner, false);
        if (!this.originAtoms.TryGetValue(key, out var origin))
        {
            this.originAtoms.Add(key, origin = new(OriginKind.Parameter, key.Item1, key.Item3, target.Pair?.Name ?? target.Name) { Occurrence = target.Declaration });
        }

        return origin;
    }

    /// <summary>Gets the owned atom of an abstract Type <c>A</c> (SPEC 15.2.3, 15.6.1, 8.15.1; PLAN G2134): one fixed Origin of A's
    /// declaring scope standing for the meet of OwnedOrigins(A) under every binding (15.3.6: <c>(a and b) outlives c</c> exactly when both
    /// do; <c>static</c> when empty), which every walk of the Origins a Type stores relates as a written stored Origin. A use binding A to
    /// W walks W, never this atom. Keyed by A's root (o757 C1 fix-design 1.2, 8.4.6; <see cref="BoundType.AtomRoot"/>): the first Type
    /// parameter, pair target or Contract <c>Self</c> met through A's subject chain and then its Components depth-first (<c>T.Item</c>,
    /// <c>D12&lt;T&gt;.Item</c>, <c>Box&lt;T.Y&gt;.X</c>), its declaration node (a Type parameter's or a pair's GenericParameterKoto, a
    /// Contract's node for its <c>Self</c>) as Binder and Occurrence; a closed projection, which names none (<c>i32.Up</c>,
    /// <c>Src.Item</c>), by the Contract that declares its associated Type, the key space Self-rooted projections use, where a Contract
    /// declares no Origin slot (SPEC 15.3). The slot is 0 for the root itself and else the projection's Type id, never 0 (DECISIONS
    /// BU-220); never a negative slot (the pair's <c>o</c>, <see cref="PairOuterOrigin"/>). An edit that interns A anew replaces the atom,
    /// as OriginAtom's edit rule does.</summary>
    /// <param name="type">A Type.</param>
    /// <returns>The interned atom, with <see cref="BoundOrigin.OwnedType"/>; null for a Type that is no abstract Type.</returns>
    internal BoundOrigin? OwnedOrigin(BoundType type)
    {
        if (!type.IsAbstractType)
        {
            return null;
        }

        var root = type.AtomRoot;
        var binder = root is null ? type.Symbol?.Scope.Owner as ContractKoto : root.Symbol?.Declaration;
        if (binder is null or FunctionKoto or FunctionTypeKoto)
        {
            throw new InvalidOperationException($"The abstract Type `{type}` has no root for its owned atom (InternalInvariant; PLAN G2134).");
        }

        var key = (binder, OriginKind.Parameter, ReferenceEquals(root, type) ? 0 : type.Id, binder, false);
        if (!this.originAtoms.TryGetValue(key, out var origin) || !ReferenceEquals(origin.OwnedType, type))
        {
            this.originAtoms[key] = origin = new(OriginKind.Parameter, binder, key.Item3, $"OwnedOrigins({type})")
            {
                Occurrence = binder, OwnedType = type, Declaration = binder is GenericParameterKoto ? root!.Symbol!.Scope.Owner : binder, // A Contract's Self and a closed projection: its Contract.
            };
        }

        return origin;
    }

    /// <summary>Gets the outer-Origin slot of a pair occurrence (SPEC 8.1.2): its annotation, the own slot of an application
    /// <c>s/U</c> (which never copies <c>W</c>'s outer Origin and may have none), or, for the original <c>s/T</c>, <c>W</c>'s own
    /// outer Origin <c>o</c>.</summary>
    /// <param name="occurrence">A pair layer.</param>
    /// <returns>The slot, or null for an application without one.</returns>
    internal BoundOrigin? OuterOrigin(BoundType occurrence)
        => occurrence.Origin ?? (occurrence.Kind == BoundTypeKind.Parameter && occurrence.Symbol is { Kind: BindingSymbolKind.SemanticsTarget } target ? this.PairOuterOrigin(target) : null);

    /// <summary>Gets the Semantics-case condition under which a pair layer's outer-Origin slot exists at a use (SPEC 8.1.2, 15.6.5):
    /// no condition when every admitted case of its binder is a borrow, the binder's number (<see cref="PairBinder.Bit"/>) when its
    /// admitted set mixes borrows with other Semantics, and null when no admitted case is a borrow, so the slot never exists. A binder that
    /// is not in scope, or has no number (the located limit of a definition with parts, <see cref="CheckCaseBound"/>), is
    /// <see cref="BorrowPattern.All"/>: a premise under it is never usable, and a relation required under it is judged unconditionally. No
    /// Condition is formed while clauses are open (<c>ClausesOpen</c>; RetainLayerOutlives defers its rows): such a call is a broken
    /// contract.</summary>
    /// <param name="layer">A Type; only a pair layer has a condition.</param>
    /// <param name="use">The use whose binders give the bits outside a comparison with a scope; only a pair layer finds its scope.</param>
    /// <param name="comparison">The comparison the relation belongs to, whose scope gives the admitted set and the bits
    /// (<see cref="RelationScope(ref UseScope, in CallableInstance)"/>);
    /// every caller states it, <c>default</c> for a relation outside any comparison.</param>
    /// <returns>The condition, or null when the slot never exists.</returns>
    internal BorrowPattern? PairSlotCondition(BoundType layer, ref UseScope use, in CallableInstance comparison)
    {
        if (!TryPairLayer(layer, out var whole, out _))
        {
            return BorrowPattern.None;
        }

        // Kept with clausesBindable (DECISIONS R7-M640, Q39): a row formed while clauses bind would lack a premise written later in the scope.
        if (this.ClausesOpen)
        {
            throw new InvalidOperationException($"A Condition was formed at `{use.Use}` before clause binding ended (InternalInvariant; DECISIONS R7-M348).");
        }

        // The relation's scope gives the admitted set (PairSlotCases) and the binder's number.
        var cases = this.PairSlotCases(layer, ref use, comparison);
        if (cases != SlotPresence.Some)
        {
            return cases == SlotPresence.Every ? BorrowPattern.None : null;
        }

        return this.Numbered(whole, ref use, comparison)?.Bit ?? BorrowPattern.All;
    }

    /// <summary>Gets the admitted cases of its binder a pair layer's outer-Origin slot exists in at a use (SPEC 8.1.2, 15.6.5), from the
    /// admitted set at the relation's scope (<see cref="RelationScope(ref UseScope, in CallableInstance)"/>): none when no admitted case is
    /// a borrow, every one when each is (the slot of a Type that is no pair layer is the same in every case), and some when the binder
    /// mixes a borrow with another Semantics. It is <see cref="PairSlotCondition"/>'s admitted-set half and needs no number, so a result
    /// default formed during clause binding reads it (SPEC 15.4.3). The answer is settled once no clause is open (<c>ClausesOpen</c>). Before, it is
    /// settled once every Semantics premise is bound (<c>semanticsBound</c>) where no premise bound later can change it: none and every
    /// whatever comes later (a later supply only intersects the set, and an emptied set is SPEC 8.3.4's Error), some only where no such
    /// supply can reach the set (<c>NoSupplyReaches</c>, W); any other answer is Unsettled (kept with
    /// <c>clausesBindable</c>: DECISIONS R7-M640, Q39).</summary>
    /// <param name="layer">A Type.</param>
    /// <param name="use">The use the relation is judged at.</param>
    /// <param name="comparison">The comparison the relation belongs to, as <see cref="PairSlotCondition"/> takes it.</param>
    /// <returns>The cases the slot exists in.</returns>
    internal SlotPresence PairSlotCases(BoundType layer, ref UseScope use, in CallableInstance comparison)
    {
        if (!TryPairLayer(layer, out var whole, out _))
        {
            return SlotPresence.Every;
        }

        if (!this.clausesBindable && !this.semanticsBound)
        {
            return SlotPresence.Unsettled;
        }

        var scope = AdmittedScope(layer.Symbol!, this.RelationScope(ref use, comparison));
        var admitted = this.AdmittedSemantics(whole, scope);
        return (admitted & SemanticsMask.Borrow) == 0 ? SlotPresence.Never : !PairBinder.MixesBorrow(admitted) ? SlotPresence.Every
            : !this.ClausesOpen || this.NoSupplyReaches(scope) ? SlotPresence.Some : SlotPresence.Unsettled;
    }

    /// <summary>Gets the outer Origin a Type stores at a use and the Semantics case it is stored in (SPEC 8.1.2, 15.6.5): a pair layer's
    /// slot, the implicit <c>o</c> of an original <c>s/T</c> included, in its binder's borrow cases (<see cref="PairSlotCondition"/>), and
    /// any other Type's written Origin in every case.</summary>
    /// <param name="type">A Type, such as a pattern's layer or its substitution at a use.</param>
    /// <param name="use">The use whose binders give the condition's bits.</param>
    /// <param name="condition">The Semantics case of the storage, None for every case.</param>
    /// <param name="comparison">The comparison the relation belongs to, as <see cref="PairSlotCondition"/> takes it; every caller states it.</param>
    /// <returns>The stored outer Origin, or null when no case stores one.</returns>
    internal BoundOrigin? StoredSlot(BoundType type, ref UseScope use, out BorrowPattern condition, in CallableInstance comparison)
    {
        condition = BorrowPattern.None;
        if (!type.ContainsPairLayer)
        {
            return type.Origin;
        }

        if (this.PairSlotCondition(type, ref use, comparison) is not { } slot)
        {
            return null;
        }

        condition = slot;
        return this.OuterOrigin(type);
    }

    /// <summary>Gets the layer a Type forms for well-formedness at a use (SPEC 15.6.1, 8.1.2, 15.6.5), whose target's stored Origins
    /// outlive its outer Origin: a safe borrow or a Slice in every case, and a pair layer within its stored slot (<see cref="StoredSlot"/>)
    /// in its binder's borrow cases. The condition is the raw <see cref="PairSlotCondition"/>: each consumer applies its own contract to
    /// <see cref="BorrowPattern.All"/>.</summary>
    /// <param name="type">A Type.</param>
    /// <param name="use">The use whose binders give the condition's bits.</param>
    /// <param name="comparison">The comparison the relation belongs to, as <see cref="StoredSlot"/> takes it; every caller states it.</param>
    /// <returns>The layer's target, its outer Origin and the Semantics case it exists in, or null when no case forms a layer.</returns>
    internal (BoundType Target, BoundOrigin Outer, BorrowPattern Condition)? WellFormedLayer(BoundType type, ref UseScope use, in CallableInstance comparison)
    {
        BoundType target;
        if (IsBorrow(type.Semantics) || type.Kind == BoundTypeKind.Slice)
        {
            if (type.Components.Count == 0)
            {
                return null;
            }

            target = type.Components[0];
        }
        else if (!TryPairLayer(type, out _, out target))
        {
            return null;
        }

        return this.StoredSlot(type, ref use, out var condition, comparison) is { } outer ? (target, outer, condition) : null;
    }

    /// <summary>Forms the complete Type a Type takes in one Semantics case (SPEC 8.15): every pair layer of a binder in
    /// <paramref name="cases"/> becomes the Type of that binder's Semantics over its direct target with the layer's outer-Origin
    /// slot (<c>U</c> for owner, <c>s/U during o</c> for a borrow, <c>s/U</c> otherwise), other Types map their components (a
    /// Struct's or Enum's pair-slot component kept as formed), and a Type that mentions no such layer is returned as is. The target of an
    /// original <c>s/T</c>, which the declared Type does not show, is the case's own (<see cref="PairCase"/>).</summary>
    /// <param name="type">The declared Type.</param>
    /// <param name="cases">The Semantics of each resolved binder in scope.</param>
    /// <returns>The interned case Type.</returns>
    internal BoundType CaseType(BoundType type, ReadOnlySpan<PairCase> cases)
    {
        if (!type.ContainsPairLayer)
        {
            return type;
        }

        if (type.Kind == BoundTypeKind.Parameter)
        {
            return type.Symbol is { Kind: BindingSymbolKind.SemanticsTarget, Type: { } projection } target && PairCase.Of(cases, target) is { } at
                ? this.Form(at.Semantics, this.CaseType(at.Stored ?? projection, cases), this.OuterOrigin(type)) : type;
        }

        if (type.Kind == BoundTypeKind.SemanticsAdaptation && PairCase.Of(cases, type.Symbol!) is { } selected)
        {
            return FamilyCase(type, selected.Semantics) is { } child ? this.CaseType(child, cases) : type;
        }

        // DECISIONS BU-60: the Type instance a closure's context holds takes the cases with the Closure Type.
        var context = this.types.HeldInstance(type) is { } held ? this.types.MapHeld(type, this.CaseType(held, cases)) : type.InstanceContext;
        if (type.Components.Count == 0)
        {
            return this.WithContext(type, context);
        }

        // SPEC 8.15.2: a Struct's or Enum's instance is the case its arguments select, so a pair slot, which holds its binder's whole
        // Type (R4-M246), holds its component as formed (HeldCase); Component i holds the schema's slot i.
        var slots = AdtDef.IsStruct(type) || AdtDef.IsEnum(type) ? type.Symbol!.Schema?.GenericSlots : null;
        var scratch = this.RentTypes(type.Components.Count);
        try
        {
            var changed = false;
            for (var i = 0; i < type.Components.Count; i++)
            {
                scratch[i] = slots is not null && i < slots.Count && slots[i].Kind == GenericSlotKind.Pair
                    ? this.HeldCase(type.Components[i], cases) : this.CaseType(type.Components[i], cases);
                changed |= !ReferenceEquals(scratch[i], type.Components[i]);
            }

            if (type.Kind == BoundTypeKind.SemanticsApplication && type.Symbol is { } selector && PairCase.Of(cases, selector) is { } applied)
            {
                return this.Form(applied.Semantics, scratch[0], type.Origin);
            }

            return this.WithContext(
                changed ? this.types.Rebuild(type, scratch.AsSpan(0, type.Components.Count), type.Origin, (BoundOrigin[])type.OriginArguments) : type, context);
        }
        finally
        {
            this.typeScratch.Return(scratch, clearArray: true);
        }
    }

    // SPEC 8.15.2: a Type that a pair slot or a call's substitution holds, in the cases: as formed (R4-M246), since a pair layer there says which
    // case its slot's binder has and its case form does not; but an adaptation family `x@s` is no layer, it is one complete Type per case,
    // whose Semantics says the binder's case, and nothing reads its parts before the case is known. So a Type with one is read in its case.
    internal BoundType HeldCase(BoundType type, ReadOnlySpan<PairCase> cases) => type.ContainsFamily ? this.CaseType(type, cases) : type;

    // SPEC 3.5, 3.5.1, 8.14, 15.1.5: the bare acquisition of a Place storing the Type, taken by value without an operator: a Copy-proven
    // Type Copies, a pair layer whose every admitted case Copies or Reborrows acquires by case, a stored exclusive reference whose path
    // grants exclusive access Reborrows in its own mode, and any other Place, one reached through a shared layer too, needs an explicit
    // operation (the Move row: TransferRequired); the proof tells an unproven Copy from a refuted one.
    internal HirAcquire BareAcquire(BoundType type, Koto node, out ConstraintProof proof) => this.BareAcquire(type, node, [], out proof, out _);

    /// <summary>Plans the bare acquisition of a pair-layer Place per admitted case (SPEC 3.5, 8.14, 8.15.2: each case acquires its
    /// complete Type, <see cref="CaseType"/>, by BareAcquire's rows, the binder's own layers on the path taking the case, SPEC 3.5.1),
    /// for every pair layer (SPEC 13.5.5: the original <c>s/T</c>, an application <c>s/U</c>, an adaptation family <c>p@s</c>): a shared or
    /// raw reference Copies, an exclusive reference whose path grants exclusive access Reborrows, the owner case is the target's own plan
    /// (a nested pair layer acquires by its own cases), and any other case has no plan, a definition error naming that case.</summary>
    /// <param name="type">The stored Type of the Place, a pair layer.</param>
    /// <param name="node">The acquiring syntax, whose scope supplies the premises.</param>
    /// <param name="reborrow">The cases that Reborrow, the owner case where its target Reborrows in some case of its own.</param>
    /// <returns>The admitted cases that neither Copy nor Reborrow; None when every case has a plan.</returns>
    internal SemanticsMask BareAcquisition(BoundType type, Koto node, out SemanticsMask reborrow) => this.BareAcquisition(type, node, [], out reborrow);

    // PairBinder.Collect.
    internal void PairBinders(Koto entry, List<PairBinder> binders) => this.PairBinders(this.ConstraintScope(entry), binders);

    // The pair binders in scope of a constraint scope, outer to inner in slot order, each with its admitted set and its numbers
    // (PairBinder.Collect); in a requirement's premises scope the requirement's own follow the conforming declaration's
    // (BindingScope.Requirement). The count is the numbering's one owner and the one caller of BorrowPattern.Of(int) and OtherOf(int): of the binders
    // whose set in its own declaring scope mixes (PairBinder.MixesBorrow), or admits `owner` and one that is neither it nor a borrow (AdmitsOther), the
    // n-th has Of(n) for the first and OtherOf(n) for the second, and All (no number) from the 65th on; None where its set does not.
    internal void PairBinders(BindingScope scope, List<PairBinder> binders)
    {
        binders.Clear();
        for (var current = scope; current is not null; current = current.Parent)
        {
            if ((current.Requirement ?? current).Parameters is not { } parameters)
            {
                continue;
            }

            // Each scope's binders go to the front, in slot order, so outer scopes precede inner ones.
            var count = 0;
            foreach (var symbol in parameters.Types.Values)
            {
                if (symbol.Kind != BindingSymbolKind.SemanticsTarget || symbol.WholeType is not { } whole)
                {
                    continue;
                }

                var at = 0;
                while (at < count && binders[at].Target.Slot < symbol.Slot)
                {
                    at++;
                }

                binders.Insert(at, new(symbol, this.AdmittedSemantics(whole, scope), BorrowPattern.None, BorrowPattern.None));
                count++;
            }
        }

        var number = 0; // An enclosing scope's stay a prefix.
        for (var i = 0; i < binders.Count; i++)
        {
            var (target, admitted) = (binders[i].Target, binders[i].Admitted);
            var declared = ReferenceEquals(target.Scope, scope) ? admitted : this.AdmittedSemantics(target.WholeType!, target.Scope);
            var (mixes, others) = (PairBinder.MixesBorrow(declared), declared.Contains(SemanticsKind.Owner) && PairBinder.AdmitsOther(declared));
            binders[i] = binders[i] with
            {
                Bit = !mixes ? BorrowPattern.None : number < 64 ? BorrowPattern.Of(number) : BorrowPattern.All,
                Other = !others ? BorrowPattern.None : number < 64 ? BorrowPattern.OtherOf(number) : BorrowPattern.All,
            };
            number += mixes || others ? 1 : 0;
        }
    }

    // The numbers of the pair binders in scope of `entry`, both of each (PairBinder.Bit, PairBinder.Other; All with a binder that has none): what a Condition,
    // the numbers left out or a case at `entry` names is within them (a request is clipped to them once where it enters). They are no case themselves where a binder has
    // two: the cases are those within them (BorrowPattern.Next), the last one that where each binder is a borrow if it can be (BorrowPattern.Before).
    internal BorrowPattern ScopeNumbers(Koto entry)
    {
        var binders = this.RentBinders();
        try
        {
            this.PairBinders(entry, binders);
            var numbers = BorrowPattern.None;
            foreach (var binder in binders)
            {
                numbers |= binder.Bit | binder.Other;
            }

            return numbers;
        }
        finally
        {
            this.ReturnBinders(binders);
        }
    }

    // Whether a clause has a `not` (JoinCases).
    private static bool Negates(BoundConstraint? of) => of is not null && (of.Kind == ConstraintKind.Not || Negates(of.Left) || Negates(of.Right));

    // The condition of a relation required where a slot exists: a binder without a bit is judged in every case. Never a premise's: a relation
    // given under All is given in no case, so a premise reads the slot's raw Condition (PairSlotCondition).
    private static BorrowPattern RequiredCondition(BorrowPattern? condition) => condition is { } value && value != BorrowPattern.All ? value : BorrowPattern.None;

    // The same of the cases of a row that a use owes.
    private static RegionCases Required(RegionCases cases) => new(RequiredCondition(cases.Fixed), cases.Absent);

    // Whether a selector has a case for owner beside another Semantics (LimitSplits).
    private static bool MixesOwner(SemanticsMask admitted) => admitted.Contains(SemanticsKind.Owner) && admitted != SemanticsMask.Owner;

    // The slot of a Type's declaration (its Symbol's) whose argument component `index` is: its schema's Type or pair slot, or an Item's own
    // slot (ItemComponent); none for a length or another component.
    private static BindingSymbol? DeclaredSlot(BoundType type, int index)
    {
        if (type is { Kind: BoundTypeKind.FunctionItem, Symbol.Declaration: FunctionKoto function })
        {
            for (var slot = 0; slot < function.GenericArguments.Count; slot++)
            {
                if (function.GenericArguments[slot] is not LengthParameterKoto && ItemComponent(function, slot) == index)
                {
                    return HirTables.Symbol(function.GenericArguments[slot]);
                }
            }

            return null;
        }

        return type.Kind is BoundTypeKind.Nominal or BoundTypeKind.Constructed && type.Symbol?.Schema is { } schema && index < schema.GenericSlots.Count &&
            schema.GenericSlots[index] is { Kind: not GenericSlotKind.Length } generic ? generic.Symbol : null;
    }

    // What a call of a named callee holds beside its operands, by index from 0 until none is left: its declaring, conforming and result Types,
    // its requirement's Contract and its virtual slot's Type; then, for each reader (the callee, and the parameter of each default the call
    // omits and so evaluates, MirBuilder.Defaults), each argument the call binds with the slot it stands at (null: a length's): its Type
    // arguments at the callee's own slots, its declaring Type's at that Type's. A value call holds none: its callee's Type is a node's, and
    // it omits no default.
    private static bool CallPart(CallPlan call, int index, out BoundType? part, out BindingSymbol? reader, out BindingSymbol? slot)
    {
        const int Types = 5;
        (part, reader, slot) = (null, null, null);
        if (call.Kind == CalleeKind.Value)
        {
            return false;
        }

        if (index < Types)
        {
            part = index switch
            {
                0 => call.DeclaringType,
                1 => call.ConformingType,
                2 => call.ReturnType,
                3 => call.RequirementContract?.Type,
                _ => call.VirtualSlotType,
            };
            return true;
        }

        index -= Types;
        var (own, arguments) = (call.TypeArguments.Length, call.TypeArguments.Length + (call.DeclaringType?.Components.Count ?? 0));
        if (index >= arguments * (call.DefaultArguments.Length + 1))
        {
            return false;
        }

        reader = index < arguments ? call.Target : call.DefaultArguments[(index / arguments) - 1].Parameter;
        index %= arguments;
        if (index >= own)
        {
            part = call.DeclaringType!.Components[index - own];
            slot = DeclaredSlot(call.DeclaringType, index - own);
        }
        else
        {
            part = call.TypeArguments[index];
            slot = CallOwnSlots(call.Target.Declaration) is var slots && index < slots.Count && HirTables.Symbol(slots[index]) is { Kind: not BindingSymbolKind.LengthParameter } symbol ? symbol : null;
        }

        return true;
    }

    // The slot whole: its Parameter without an Origin of its own, the one Type its argument is in every case.
    private static bool IsWhole(BoundType type, BindingSymbol slot) => type is { Kind: BoundTypeKind.Parameter, Origin: null } && ReferenceEquals(type.Symbol, slot);

    // SPEC 8.15.2: the cases in which a Type, a layer or an argument of a pair slot, is `owner`, as the numbers absent there (PairBinder.NotOwner): None for
    // every case, null for none, All where no number names them (a family, SPEC 13.5.5, or a binder without one), which a use owes in every
    // case and nothing gives. PairSlotCondition's counterpart, by the same scopes. Of `s/V` it reads s alone: where s is mixed and V always a borrow, the pair
    // that V makes is never `owner`, but a signature refuses that Type (Unsupported_Kd); what takes that limit away reads V here too.
    private BorrowPattern? OwnerCase(BoundType type, ref UseScope use, in CallableInstance comparison)
    {
        if (!TryPairLayer(type, out var whole, out _))
        {
            return type.Kind == BoundTypeKind.SemanticsAdaptation ? BorrowPattern.All : type.Semantics == SemanticsKind.Owner ? BorrowPattern.None : null;
        }

        var admitted = this.AdmittedSemantics(whole, AdmittedScope(type.Symbol!, this.RelationScope(ref use, comparison)));
        return !admitted.Contains(SemanticsKind.Owner) ? null : !MixesOwner(admitted) ? BorrowPattern.None : this.Numbered(whole, ref use, comparison)?.NotOwner(admitted) ?? BorrowPattern.All;
    }

    // The binder of `whole` with its numbers in the relation's scope; null for one that is not in it.
    private PairBinder? Numbered(BoundType whole, ref UseScope use, in CallableInstance comparison)
    {
        var binders = this.RentBinders();
        try
        {
            this.PairBinders(this.RelationScope(ref use, comparison), binders);
            foreach (var binder in binders)
            {
                if (ReferenceEquals(binder.Target.WholeType, whole))
                {
                    return binder;
                }
            }

            return null;
        }
        finally
        {
            this.ReturnBinders(binders);
        }
    }

    // A Condition or a case (the pair binders in scope of `use`) in `body`'s binders, MirBody.Binders' order: one numbering in every scope
    // (PairBinder.Bit), so it is returned as is after its contract test, within the numbers of the body's root (a
    // prefix of the use's list, outer scopes first). A row with no body root (a header's, or one stamped Declarations: a body's per-call row,
    // or the declaration judge's own re-formed row) is tested against its use's binders. A binder outside the body is a broken contract.
    private BorrowPattern InBody(BorrowPattern condition, Koto use, ExecutableBody body)
    {
        if (condition.IsNone)
        {
            return condition;
        }

        if (!condition.Less(this.ScopeNumbers(this.BodyRoot(body) ?? use)).IsNone)
        {
            this.BrokenContract(use);
        }

        return condition;
    }

    // The same of a set.
    private RegionCases InBody(RegionCases cases, Koto use, ExecutableBody body) => new(this.InBody(cases.Fixed, use, body), this.InBody(cases.Absent, use, body));

    // The Origins a Type stores at a use (OwnedOrigins, SPEC 15.2.3, 8.1.2), a fold of the one stored walk (StoredOrigins): the meet of those
    // every Semantics case holds (null where none), each pair slot that only its binder's borrow cases hold going to `slots` with its raw
    // Condition (All for a binder without a number, never joined to what every case holds), made at the first (SPEC 8.1.1, 8.1.2, 15.6.1: `o`
    // is absent in the others). A written `static` is one of them, the whole meet where nothing else is stored. Its readers: OwnedImage, and an
    // identity premise's ends (OwnedAtomNode, AddMeetPremises).
    private BoundOrigin? StoredMeet(BoundType type, Koto use, in CallableInstance comparison, ref List<(BoundOrigin Slot, BorrowPattern Case)>? slots)
    {
        var at = new UseScope(use);
        var meet = (BoundOrigin?)null;
        foreach (var stored in new StoredOrigins(this, type, ref at, comparison))
        {
            if (stored.Origin is not { } origin)
            {
                continue;
            }

            if (!stored.Case.IsNone)
            {
                (slots ??= new(1)).Add((origin, stored.Case));
            }
            else
            {
                meet = meet is null ? origin : this.Meet(meet, origin);
            }
        }

        return meet;
    }

    // An end of a formation row at an occurrence of its declaration in every Semantics case (SPEC 15.2.3, 15.3.6, 15.6.1; O-757 (A), G2134's
    // stop 1): OwnedImage's end with each pair slot it states apart met back, since a meet holds only where each operand does. The meet of no
    // Origin is `static`, its identity: its readers (a shorter end, an equality's ends, a join) read a meet, never a set.
    private BoundOrigin OwnedMeet(BoundOrigin origin, in CallSubstitution occurrence, Koto use, in CallableInstance comparison)
    {
        var slots = (List<(BoundOrigin Slot, BorrowPattern Case)>?)null;
        var meet = this.OwnedImage(origin, occurrence, use, comparison, ref slots);
        for (var i = 0; i < (slots?.Count ?? 0); i++)
        {
            meet = meet is null ? slots![i].Slot : this.Meet(meet, slots![i].Slot);
        }

        return meet ?? BoundOrigin.Static;
    }

    // An end of a formation row at an occurrence of its declaration, already substituted through the occurrence's Origin and pair arguments, per
    // Semantics case (SPEC 15.2.3, 15.6.1, 8.1.1, 8.1.2; O-757 (A); DECISIONS R7-M422 S6): an owned atom of a Type parameter of the
    // declaration stands for OwnedOrigins of that parameter's Type argument there, the Origins the argument stores (StoredMeet), each pair
    // slot that only its binder's borrow cases hold stated apart with those cases in `slots` (made at the first), at any depth, the rest met;
    // an identity occurrence (the Type's own SelfType) and every other Origin keep the end; a meet is rebuilt operand by operand. An empty
    // owned image is no Origin, never `static` (SPEC 15.6.1, 15.3.6; o757 ruling 39.3): an operand with none is left out of the meet, and an
    // end with none is null. A written `static` is an Origin the argument stores, in a held Function Type too, so an image of only `static`
    // is `static` (SPEC 15.2.3; DECISIONS R7-M561). The relation scope of `use` and `comparison` gives a pair slot's case (PairSlotCondition).
    private BoundOrigin? OwnedImage(BoundOrigin origin, in CallSubstitution occurrence, Koto use, in CallableInstance comparison, ref List<(BoundOrigin Slot, BorrowPattern Case)>? slots)
    {
        if (origin.Kind == OriginKind.Intersection && origin.Operands.Count != 0)
        {
            var result = (BoundOrigin?)null;
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (this.OwnedImage(origin.Operands[i], occurrence, use, comparison, ref slots) is { } operand)
                {
                    result = result is null ? operand : this.Meet(result, operand);
                }
            }

            return result;
        }

        if (origin.OwnedType is not { } owned || this.Substitute(owned, occurrence) is not { } substituted ||
            ReferenceEquals(substituted, owned) || this.CompleteProjections(substituted, occurrence.Binder) is not { } image)
        {
            return origin; // A projection the completion leaves with no Type rests on that failure's record.
        }

        return this.StoredMeet(image, use, comparison, ref slots);
    }

    // SPEC 8.6.3, 15.6.5: `cases`, a row's (OriginRelation) in the comparison of a requirement, in the numbers of the conformance at
    // `use`, for a relation over its Origins alone: the binders of its declaration have the same there (PairBinders). A case of the requirement's own binder is
    // one that some use of it takes, so the relation is owed whatever that binder is.
    private RegionCases CasesAt(RegionCases cases, Koto use)
    {
        var numbers = this.ScopeNumbers(use);
        return new(cases.Fixed & numbers, cases.Absent & numbers);
    }

    // The longer end of a row at an occurrence of its declaration: OwnedImage's, but for a pair's own layer whose argument there is `s/V`.
    private BoundOrigin? RowImage(in OriginRelation row, BoundOrigin longer, in CallSubstitution occurrence, Koto use, in CallableInstance comparison, ref List<(BoundOrigin Slot, BorrowPattern Case)>? slots)
        => LayerArgument(row, occurrence) is { Kind: BoundTypeKind.SemanticsApplication } argument
            ? this.TargetImage(argument, use, comparison, ref slots) : this.OwnedImage(longer, occurrence, use, comparison, ref slots);

    // SPEC 8.1.1 (PLAN G2904): what the target X of a pair's own layer `t/X during r` stores where t's argument is `s/V`: owner/V splits as V does,
    // so X is V where s borrows and, by the same step, V's own target where s owns. So the own slot of a layer of V is stored in X where a selector
    // above it borrows, stated apart once for each, and what lies below a selector that always borrows, or below V's layers, always.
    private BoundOrigin? TargetImage(BoundType argument, Koto use, in CallableInstance comparison, ref List<(BoundOrigin Slot, BorrowPattern Case)>? slots)
    {
        var at = new UseScope(use);
        var (top, target) = (argument, argument.Components[0]);
        for (var depth = 1; this.PairSlotCondition(top, ref at, comparison) is not { IsNone: true } && PartCount(target) == 1 && (IsBorrow(target.Semantics) || TryPairLayer(target, out _, out _)); depth++)
        {
            if (this.StoredSlot(target, ref at, out var slot, comparison) is { } outer)
            {
                for (var (i, above) = (0, argument); i < depth; (i, above) = (i + 1, Part(above, 0)))
                {
                    if (this.PairSlotCondition(above, ref at, comparison) is { } borrows)
                    {
                        (slots ??= new(1)).Add((outer, slot | borrows));
                    }
                }
            }

            (top, target) = (target, Part(target, 0));
        }

        return this.StoredMeet(target, use, comparison, ref slots);
    }

    // SPEC 8.1.1, 8.15.2 (PLAN G2904): the one reading of how a pair t/X splits at its argument: the cases in which t borrows there, null for none.
    // owner/V splits as V does: where s is owner alone `argument` becomes V, whose target X is, but for an abstract V, which has none to name.
    // Where s admits owner beside another Semantics but no borrow and V may borrow, or the argument is abstract, no binder numbers the cases:
    // All, which keeps the row for G2158's limit. Any other pair layer borrows as its binder does (PairSlotCondition), any other Type in every
    // case or none.
    private BorrowPattern? SplitCase(ref BoundType argument, ref UseScope at, in CallableInstance comparison)
    {
        if (!TryPairLayer(argument, out var whole, out var target))
        {
            return argument.IsAbstractType ? BorrowPattern.All : this.TakesBorrow(argument) ? BorrowPattern.None : null;
        }

        var admitted = argument.Kind == BoundTypeKind.SemanticsApplication ? this.AdmittedSemantics(whole, AdmittedScope(argument.Symbol!, this.RelationScope(ref at, comparison))) : SemanticsMask.None;
        var owned = admitted.Contains(SemanticsKind.Owner) ? this.SplitCase(ref target, ref at, comparison) : null;
        argument = admitted == SemanticsMask.Owner && !target.IsAbstractType ? target : argument;
        return admitted == SemanticsMask.Owner ? owned : this.PairSlotCondition(argument, ref at, comparison) ?? (owned | BorrowPattern.All);
    }

    // SPEC 15.6.5, 8.15.2 (O-757 (A)): a formation row's Semantics cases at an occurrence of its declaration, in the use's binders. What it needs (RegionCases.Fixed)
    // names pair binders of its declaration (their Bits there: a holder's row has the Syntax of what it stores); the Type argument each binder has
    // at the occurrence (CallSubstitution.Slot) selects them (SplitCase; a premise never uses All and a bound never reads it), and `occurrence`
    // becomes the one with each argument that the row's cases or its own layer read split. A binder the occurrence does not bind keeps no bit.
    // Null where an argument selects no borrow case, so the row never applies. A declared clause holds in every case (Every). What it excludes (Absent) is read
    // from the other side: an argument that is always a borrow selects none of the row's cases, an `owner` one all of them, and a pair layer those
    // where its own binder is `owner` (OwnerCase, of what the split leaves; All where the split has no number); one that the occurrence does not bind is
    // itself there. A row that is given in no case (All) stays so at every occurrence.
    private RegionCases? FormationCase(ref CallSubstitution occurrence, in OriginRelation row, Koto use, in CallableInstance comparison)
    {
        if (row.Cases.IsEvery && row.Layer is null)
        {
            return RegionCases.Every;
        }

        var binders = this.RentBinders();
        try
        {
            this.PairBinders(occurrence.Binder, binders);
            var at = new UseScope(use);
            var given = row.Cases.Fixed == BorrowPattern.All ? BorrowPattern.None : row.Cases.Fixed;
            var cases = new RegionCases(row.Cases.Fixed.Less(given));
            for (var i = 0; i < binders.Count; i++)
            {
                var target = binders[i].Target;
                var borrows = !binders[i].Bit.IsNone && binders[i].Bit.PresentIn(given);
                var owner = !(binders[i].Numbers & row.Cases.Absent).IsNone;
                if (!borrows && !owner && !ReferenceEquals(target, row.Layer))
                {
                    continue;
                }

                var slot = occurrence.Slot(target, out var column);
                var bound = (uint)slot < (uint)column.Length ? column[slot] : null;
                if (slot < 0 && !owner)
                {
                    continue;
                }

                var argument = bound ?? target.WholeType!;
                var selected = this.SplitCase(ref argument, ref at, comparison);
                if ((borrows || (owner && selected == BorrowPattern.All) ? selected : owner ? this.OwnerCase(argument, ref at, comparison) : BorrowPattern.None) is not { } bit)
                {
                    return null; // The argument selects none of the row's cases.
                }

                if (bound is { Kind: BoundTypeKind.SemanticsApplication })
                {
                    occurrence = this.WithArgument(occurrence, column, slot, argument);
                }

                // All: a binder the use does not number, whose row is given in no case (PairSlotCondition's contract), whichever side it names.
                cases = cases.And(borrows || bit == BorrowPattern.All ? new(bit) : new(BorrowPattern.None, bit));
            }

            return cases.Fixed == BorrowPattern.All || !cases.IsEmpty ? cases : null; // One binder at both sides: in no case.
        }
        finally
        {
            this.ReturnBinders(binders);
        }
    }

    // `occurrence` with `argument` at `slot` of `column`, its own or its declaring Type's (CallSubstitution.Slot).
    private CallSubstitution WithArgument(CallSubstitution occurrence, scoped ReadOnlySpan<BoundType?> column, int slot, BoundType argument)
    {
        BoundType[] arguments = [.. column!];
        arguments[slot] = argument;
        return column == occurrence.Types ? occurrence with { Types = arguments }
            : occurrence with { Declaring = this.types.Rebuild(occurrence.Declaring!, arguments, occurrence.Declaring!.Origin, (BoundOrigin[])occurrence.Declaring.OriginArguments) };
    }

    // W (PairSlotCases; DECISIONS R7-M372; kept with clausesBindable: R7-M640, Q39): a mixing admitted set read during clause binding
    // is final only where no premise bound after the Semantics premises can narrow it, a whitelist over the scopes AdmittedSemantics reads
    // from `scope` whose premises are still to be expanded (after clausesBindable, a body's functions' alone: AwaitsSupply): none is a
    // Contract's (its inherited Constraints, SPEC 8.4.3), and no clause of their lists (a function's, a Container's, a conditional
    // conformance's premises) names a non-intrinsic Contract (a Contract premise's supply, SPEC 8.3.2, O-784 (A)), read in the clause
    // order's NamesContract row whatever the clause's binding state. A missing row reads as naming no Contract,
    // the whitelist's permissive side, and no clause that can supply lacks one: the sweep decides every clause of these lists before
    // semanticsBound is set, except a recovery clause (BindConstraintClause binds it as an Error fact, which supplies nothing) and a
    // premise that is no IsKoto (invalid; it supplies nothing).
    private bool NoSupplyReaches(BindingScope scope)
    {
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (this.clausesBindable && !this.AwaitsSupply(current))
            {
                continue;
            }

            if (current.Owner is ContractKoto)
            {
                return false;
            }

            foreach (var premise in ConditionalPremises(current.Owner) is { } premises ? premises.Operands : [])
            {
                if (NamesRow(premise))
                {
                    return false;
                }
            }

            var clauses = ClauseList(current.Owner);
            for (var i = 0; i < clauses.Count; i++)
            {
                if (NamesRow(clauses[i]))
                {
                    return false;
                }
            }
        }

        return true;

        bool NamesRow(Koto clause)
            => clause is IsKoto written && this.deferredConstraints.TryGetValue(written, out var order) && (order & ClauseOrder.NamesContract) != 0;
    }

    private List<PairBinder> RentBinders()
    {
        if (this.binderDepth == this.binderLists.Count)
        {
            this.binderLists.Add(new());
        }

        return this.binderLists[this.binderDepth++];
    }

    private void ReturnBinders(List<PairBinder> binders)
    {
        if (!ReferenceEquals(this.binderLists[--this.binderDepth], binders))
        {
            throw new InvalidOperationException("Scratch must be returned in nested order.");
        }

        binders.Clear();
    }

    // SPEC 8.15: the one enumeration of the Semantics cases of the resolved pair binders in scope of `node` (PairBinders): cases 0 to the
    // product of their admitted sets less one, at most PairBinder.CaseBound, each the assignment PairBinder.Case decodes, so case i is a
    // case mask's bit i (AcquisitionCaseMask). A conversion's guard reads it too. Its binder list and assignment are nested scratch.
    private ResolvedCases Cases(Koto node)
    {
        var binders = this.RentBinders();
        this.PairBinders(node, binders);
        var resolved = 0;
        var count = 1;
        foreach (var binder in binders)
        {
            if (binder.Resolved)
            {
                count *= System.Numerics.BitOperations.PopCount((uint)binder.Admitted);
                resolved++;
            }
        }

        return new(this, binders, this.caseScratch.Rent(resolved), resolved, Math.Min(count, PairBinder.CaseBound));
    }

    // SPEC 8.15.2, 8.3.2: a callee's clause with `not`, asked of its pairs' cases together, is Unknown where an atom differs by case (CommonVerdict).
    // So it is asked in each case, where `not` negates that case's own answer, and the answers are joined after that: one case that refutes it refutes
    // it. Such an answer is the callee's whole clause's alone (CheckConstraints), no atom's: a further `not` or an `or` would read what one case
    // refutes as refuted in every case.
    private ConstraintProof JoinCases(BoundConstraint clause, BindingScope scope)
    {
        var (reads, joined) = (this.ScopeReads, ConstraintProof.Proven);
        foreach (var at in this.Cases(JudgedAt(scope)))
        {
            var one = this.CaseConstraint(clause, at);
            joined = CombineProof(joined, ReferenceEquals(one, clause) ? ConstraintProof.Unknown : this.ProveConstraint(one, scope, QuerySite.Nested), true);
        }

        this.ScopeReads = reads; // What the clause rests on is what its own judgment read.
        return joined;
    }

    // A constraint at the Types of one case (CaseType). A Semantics atom stays: it reads its pair's set (SPEC 8.3.4), which a case's Type does not show.
    private BoundConstraint CaseConstraint(BoundConstraint of, ReadOnlySpan<PairCase> at) => of switch
    {
        { Kind: ConstraintKind.Not } => this.NegateConstraint(this.CaseConstraint(of.Left!, at)),
        { Left: { } left, Right: { } right } => this.InternConstraint(new(of.Kind, left: this.CaseConstraint(left, at), right: this.CaseConstraint(right, at))),
        { Kind: ConstraintKind.Semantics } or { Subject: null } => of,
        _ => this.InternConstraint(new(of.Kind, this.CaseType(of.Subject, at), of.RequiredType is { } required ? this.CaseType(required, at) : null, of.Contract is { } contract && HasArguments(contract) ? this.BoundContractReference(this.CaseType(contract.Type!, at)) : of.Contract, of.Mask)),
    };

    // SPEC 8.1.1 table: the complete Type of one case over the direct target; only a safe borrow keeps the outer-Origin slot (so the raw
    // case states none, as a raw argument's binding does, TyCtxt.PairBinding).
    private BoundType Form(SemanticsKind semantics, BoundType target, BoundOrigin? origin)
        => semantics == SemanticsKind.Owner ? target : this.types.Intern(BoundTypeKind.Semantics, null, semantics, [target], origin: IsBorrow(semantics) ? origin : null);

    /// <summary>Binds the outer Origin <c>o</c> of a pair through its Type argument in the column the one pass picks for its slot
    /// (SPEC 8.1.1, 8.1.2, 15.6.4; <c>CallSubstitution.Slot</c>, R7-M153): the outer Origin of a borrow binding, nothing for a value
    /// binding (static, the identity of a meet), and the outer-Origin slot of an abstract binding.</summary>
    /// <param name="origin">An Origin atom.</param>
    /// <param name="substitution">The substitution.</param>
    /// <returns>The image, or null when <paramref name="origin"/> is no <c>o</c> of a pair the column holds, an inherited one included
    /// (SPEC 6.1.3), or the column does not bind its slot (an own slot past its column stays unbound).</returns>
    private BoundOrigin? PairOuterImage(BoundOrigin origin, in CallSubstitution substitution)
        => origin is { Kind: OriginKind.Parameter, Slot: < 0, Occurrence: GenericParameterKoto declaration } && HirTables.Symbol(declaration) is { } target &&
            substitution.Slot(target, out var arguments) is >= 0 and var slot && slot < arguments.Length && arguments[slot] is { } bound
            ? IsBorrow(bound.Semantics) ? bound.Origin ?? BoundOrigin.Static : this.OuterOrigin(bound) ?? BoundOrigin.Static
            : null;

    // A pair's `o` under a binder's own Type arguments (SlotImage's), the same one pass over the binder's own substitution.
    private BoundOrigin? PairOuterImage(BoundOrigin origin, Koto binder, ReadOnlySpan<BoundType?> arguments)
        => this.PairOuterImage(origin, new CallSubstitution(binder, arguments) { SlotOwner = binder });

    // BareAcquire's rows under a case assignment, the cases of the enclosing pair layers whose owner case stores this Type (SPEC 8.15.2).
    private HirAcquire BareAcquire(BoundType type, Koto node, ReadOnlySpan<PairCase> assignment, out ConstraintProof proof, out SemanticsMask reborrow)
    {
        reborrow = SemanticsMask.None;
        proof = this.ProveCopy(type, this.ConstraintScope(EvaluatedAt(node)), QuerySite.Owing(node, node));
        if (proof == ConstraintProof.Proven)
        {
            return HirAcquire.Copy;
        }

        if (TryAdaptationSelector(type, out _))
        {
            return this.BareAcquisition(type, node, assignment, out reborrow) == SemanticsMask.None ? HirAcquire.ByCase : HirAcquire.Move;
        }

        return type is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Uniq or SemanticsKind.ObjUniq, Components.Count: 1 } &&
                this.PathAuthority(node, assignment) != SemanticsKind.Ref ? HirAcquire.Reborrow : HirAcquire.Move;
    }

    // BareAcquisition under a case assignment (BareAcquire's): every pair layer, an adaptation family included (TryAdaptationSelector),
    // takes in each admitted case its complete Type (CaseType), which BareAcquire's rows plan with the path read under the assignment
    // extended by that case (SPEC 3.5.1, 8.15.2), in nested scratch (caseScratch), so a nested level allocates nothing warm.
    private SemanticsMask BareAcquisition(BoundType type, Koto node, ReadOnlySpan<PairCase> assignment, out SemanticsMask reborrow)
    {
        reborrow = SemanticsMask.None;
        if (!TryAdaptationSelector(type, out var whole))
        {
            return SemanticsMask.None;
        }

        var admitted = this.AdmittedSemantics(whole, this.ConstraintScope(node));
        var copy = SemanticsMask.None;
        var scratch = this.caseScratch.Rent(assignment.Length + 1);
        try
        {
            var cases = scratch.AsSpan(0, assignment.Length + 1);
            assignment.CopyTo(cases);
            for (var i = 0; i < SemanticsOrder.Length; i++)
            {
                var mode = SemanticsOrder[i].ToMask();
                if ((admitted & mode) == 0)
                {
                    continue;
                }

                cases[^1] = new(type.Symbol!, SemanticsOrder[i]);
                var plan = this.BareAcquire(this.CaseType(type, cases), node, cases, out _, out var inner);
                var reborrows = plan == HirAcquire.Reborrow || (plan == HirAcquire.ByCase && inner != SemanticsMask.None);
                reborrow |= reborrows ? mode : SemanticsMask.None;
                copy |= !reborrows && plan is HirAcquire.Copy or HirAcquire.ByCase ? mode : SemanticsMask.None;
            }

            return admitted & ~(reborrow | copy);
        }
        finally
        {
            this.caseScratch.Return(scratch, clearArray: true);
        }
    }

    // SPEC 8.1.1, 8.15.2, 23.1.1 (PLAN G2158, form N-narrow; the representation is the owner's case judged as a view of its own, whose
    // landing removes this limit): a slot splits the complete argument it is bound to where its declaration reads the split. Where the
    // argument is `s/V`, s admits owner beside another Semantics and V is not proven an owner Type, owner/V normalizes to V, whose own outer
    // layer is the split in that case, so the split differs by case and no one Type states it (SplitVaries). Binding reads such an argument
    // as split by s: where the declaration reads the split (ReadsSlotSplit), the form is valid and its reading unrepresented, so the definition
    // that puts it there gets one located Unsupported_Kd per argument. A declaration that takes the argument only whole reads one Type in
    // every case, which Binding represents (O-777: no blanket prohibition of case-dependent pair bindings).
    // - Place: the end of a Final pass's production, over the pass's nodes (Index lists every syntax node, AddSynthesizedCall every call
    //   Binding made), so no selection, inference or fit reads the answer and the Types stay as Binding formed them.
    // - What a node puts at a slot: the arguments of its Type and its components, of an instance a Closure or Item holds, and of its
    //   call's Types and the callee's own slots. A declaration's stored parts, clauses and members are its own fact's (ReadsSlotSplit), so an
    //   argument handed on whole through a plain slot is met at the first slot, and no reader is listed.
    // - Record: beside a Resolved node (RecordBeside), at the written Type where one holds it, else at the first expression.
    private void LimitSplits()
    {
        if (!this.types.HoldsApplication)
        {
            return;
        }

        // One walk finds the nodes in whose premise scope a selector has such a case; the ranks then order those few alone.
        (BindingScope? Scope, bool Mixes) last = default;
        for (var i = 0; i < this.nodes.Count; i++)
        {
            var node = this.nodes[i];
            if (HirTables.State(node) != BindingState.Resolved ||
                (HirTables.TypeOf(node) is not { HasAbstractPart: true } && (node is not InvocationKoto invocation || this.CallOf(invocation) is null)))
            {
                continue;
            }

            var scope = this.ConstraintScope(node);
            while (scope is { Constraints: null, Parameters: null, Parent: { } parent })
            {
                scope = parent; // A scope that states no premise and declares no parameter reads its parent's.
            }

            if (!ReferenceEquals(scope, last.Scope))
            {
                last = (scope, this.MixesOwner(scope));
            }

            if (last.Mixes)
            {
                this.splitUses.Add(new(node, scope));
            }
        }

        for (var rank = 0; rank < 3; rank++)
        {
            foreach (var use in this.splitUses)
            {
                if (rank == (FormedTypeRows.Contains(use.Node) ? 0 : use.Node is DeclarationKoto ? 2 : 1))
                {
                    this.LimitSplits(use);
                }
            }
        }

        this.ResetSplits();
    }

    // Empties LimitSplits' working state: at its end, and at the start of a pass, as a pass that stopped at a fault did not reach that end.
    private void ResetSplits()
    {
        this.splitUses.Clear();
        this.limitTypes.Clear();
        this.limitArguments.Clear();
        this.slotSplitReads.Clear();
        this.slotSplitAsked.Clear();
    }

    private void LimitSplits(in SplitUse use)
    {
        var site = this.OpenQuerySite(use.Node);
        this.WalkSplits(HirTables.TypeOf(use.Node), use);
        if (use.Node is InvocationKoto invocation && this.CallOf(invocation) is { } call)
        {
            this.WalkSplits(call, use);
        }

        this.CloseQuerySite(site);
    }

    // Whether a selector in scope (a pair binder, or a Type parameter whose premises fix its outer Semantics) admits owner beside another
    // Semantics: the gate of a definition's walk.
    private bool MixesOwner(BindingScope scope)
    {
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Parameters is not { } parameters)
            {
                continue;
            }

            foreach (var symbol in parameters.Types.Values)
            {
                if (symbol.Kind is BindingSymbolKind.SemanticsTarget or BindingSymbolKind.TypeParameter && MixesOwner(this.SelectorCases(symbol, scope)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private SemanticsMask SelectorCases(BindingSymbol selector, BindingScope scope) => (selector.WholeType ?? selector.Type) is { } whole ? this.AdmittedSemantics(whole, scope) : SemanticsMask.None;

    // Whether a pair argument's split differs by Semantics case: an application `s/V` with a case for owner beside another, whose V in the
    // owner case is not proven an owner Type; V itself where s is owner alone; a family where a case's Type does. A selector of another
    // declaration (no binder of the scope's chain) was judged there.
    private bool SplitVaries(BoundType argument, in SplitUse use)
    {
        if (argument.Kind == BoundTypeKind.SemanticsAdaptation)
        {
            for (var i = 0; i < argument.Components.Count; i++)
            {
                if (this.SplitVaries(argument.Components[i], use))
                {
                    return true;
                }
            }

            return false;
        }

        if (argument is not { Kind: BoundTypeKind.SemanticsApplication, Symbol: { } selector, Components: [var target] } || !InChain(selector.Scope, use.Scope))
        {
            return false;
        }

        var admitted = this.SelectorCases(selector, use.Scope);
        if (admitted == SemanticsMask.Owner)
        {
            return this.SplitVaries(target, use);
        }

        if (!MixesOwner(admitted))
        {
            return false;
        }

        ReadOnlySpan<PairCase> owner = [new(selector, SemanticsKind.Owner)];
        target = this.CaseType(target, owner);
        return this.TargetCases(target, use.Scope, owner) != SemanticsMask.Owner && this.ResultSemantics(target, use.Scope, use.Node) != SemanticsMask.Owner;

        static bool InChain(BindingScope declaring, BindingScope? scope)
        {
            for (; scope is not null; scope = scope.Parent)
            {
                if (ReferenceEquals(scope, declaring))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // A Type's arguments at its declaration's slots, its components', and those of the instance a Closure or an Item holds and of a member
    // Item's declaring Type; each distinct Type once per premise scope.
    private void WalkSplits(BoundType? type, in SplitUse use)
    {
        if (type is not { HasAbstractPart: true } || !this.limitTypes.Add((type, use.Scope)))
        {
            return;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            if (DeclaredSlot(type, i) is { } slot)
            {
                this.LimitSplit(type.Components[i], type.Symbol!, slot, use);
            }

            this.WalkSplits(type.Components[i], use);
        }

        this.WalkSplits(this.types.HeldInstance(type), use);
        if (type is { Kind: BoundTypeKind.FunctionItem, Symbol.Declaration: FunctionKoto function })
        {
            this.WalkSplits(ItemDeclaringType(type, function), use);
        }
    }

    // A call's Types, and the arguments it binds at the slots its callee and the defaults it omits read (CallPart).
    private void WalkSplits(CallPlan call, in SplitUse use)
    {
        for (var i = 0; CallPart(call, i, out var part, out var reader, out var slot); i++)
        {
            if (part is not null && slot is not null)
            {
                this.LimitSplit(part, reader!, slot, use);
            }

            this.WalkSplits(part, use);
        }
    }

    private void LimitSplit(BoundType argument, BindingSymbol declaration, BindingSymbol slot, in SplitUse use)
    {
        if (this.SplitVaries(argument, use) && this.ReadsSlotSplit(declaration, slot) && this.limitArguments.Add((argument, use.Scope)))
        {
            var at = this.VerdictUse(use.Node);
            this.RecordBeside(at, BindingRequirement.Unsupported, [LocatedFact(at, at.Span)]);
        }
    }

    // SPEC 8.1.1, 8.15.1 (PLAN G2158 N-narrow): whether a declaration reads its slot's split, a pair slot or a plain one: whether a Type it
    // keeps (HoldsSlotSplit) holds the slot's target, an application or family of its binder, its original annotated with an Origin or the pair's
    // `o`, or hands the slot whole to a slot of a declaration that reads it. Its Types are its header's: a signature with its completed
    // Origins, Fields, payloads, its base and parents, clauses, associated bindings and its members' headers. A default is a declaration of its
    // own here, its parameter: the call that omits it reads it, evaluating a copy under its own substitution (SPEC 7.2.3, MirBuilder.Defaults).
    // A body is an instance of its own, whose key states each case's split, and is checked over its own binder in every case.
    // The least fixed point, memoized per pass, each declaration walked once a query: what a query asked already answers false so far. A
    // reader makes every declaration open above it one, so a query that ends false met none and all it asked are false; a query that ends
    // true keeps its readers alone, since another answer may rest on a declaration still open.
    private bool ReadsSlotSplit(BindingSymbol declaration, BindingSymbol slot)
    {
        if (this.slotSplitReads.TryGetValue((declaration, slot), out var known))
        {
            return known;
        }

        var outermost = this.slotSplitAsked.Count == 0;
        if (!this.slotSplitAsked.Add((declaration, slot)))
        {
            return false;
        }

        var reads = (this.slotSplitHeader ??= new(this)).Reads(declaration.Kind == BindingSymbolKind.Parameter ? DefaultDecl.Of(declaration).Expression : declaration.Declaration, slot);
        if (reads)
        {
            this.slotSplitReads.Add((declaration, slot), true);
        }
        else if (outermost)
        {
            foreach (var asked in this.slotSplitAsked)
            {
                this.slotSplitReads.Add(asked, false);
            }
        }

        if (outermost)
        {
            this.slotSplitAsked.Clear();
        }

        return reads;
    }

    // ReadsSlotSplit's test on one kept Type: the slot alone, without an Origin of its own, is the argument whole.
    private bool HoldsSlotSplit(BoundType? type, BindingSymbol slot)
    {
        if (type is null)
        {
            return false;
        }

        if ((ReferenceEquals(type.Symbol?.Root, slot) && !IsWhole(type, slot)) || this.HoldsSlotSplit(type.Origin, slot))
        {
            return true;
        }

        for (var i = 0; i < type.OriginArguments.Count; i++)
        {
            if (this.HoldsSlotSplit(type.OriginArguments[i], slot))
            {
                return true;
            }
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            if (this.HoldsSlotSplit(type.Components[i], type.Symbol, DeclaredSlot(type, i), slot))
            {
                return true;
            }
        }

        return false;
    }

    // A part and the slot of `declaration` it stands at (null: none): the slot handed whole is what that declaration reads of its own.
    private bool HoldsSlotSplit(BoundType? part, BindingSymbol? declaration, BindingSymbol? passed, BindingSymbol slot)
        => part is not null && passed is not null && IsWhole(part, slot) ? this.ReadsSlotSplit(declaration!, passed) : this.HoldsSlotSplit(part, slot);

    // A call in a default (CallPart); a default it omits of a function local to that default reads the slot itself.
    private bool HoldsSlotSplit(CallPlan call, BindingSymbol slot)
    {
        for (var i = 0; CallPart(call, i, out var part, out var reader, out var passed); i++)
        {
            if (this.HoldsSlotSplit(part, reader, passed, slot))
            {
                return true;
            }
        }

        foreach (ref readonly var omitted in call.DefaultArguments)
        {
            if (call.Kind != CalleeKind.Value && this.ReadsSlotSplit(omitted.Parameter, slot))
            {
                return true;
            }
        }

        return false;
    }

    // The pair's `o` (PairOuterOrigin's atom), or the owned atom of a Type that reads the split (an elided Origin completed to it).
    private bool HoldsSlotSplit(BoundOrigin? origin, BindingSymbol slot)
    {
        if (origin is null)
        {
            return false;
        }

        if ((origin is { Kind: OriginKind.Parameter, Slot: < 0 } && ReferenceEquals(origin.Occurrence, slot.Declaration)) || this.HoldsSlotSplit(origin.OwnedType, slot))
        {
            return true;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.HoldsSlotSplit(origin.Operands[i], slot))
            {
                return true;
            }
        }

        return false;
    }

    // A clause as bound: a premise on the binder's Semantics names the slot whole.
    private bool HoldsSlotSplit(BoundConstraint? clause, BindingSymbol slot)
        => clause is not null && (this.HoldsSlotSplit(clause.Subject, slot) || this.HoldsSlotSplit(clause.RequiredType, slot) || this.HoldsSlotSplit(clause.Contract?.Type, slot) ||
            this.HoldsSlotSplit(clause.Left, slot) || this.HoldsSlotSplit(clause.Right, slot));

    // A function's parameters as its header completed them (their symbols' Types, FnSig.Input).
    private bool HoldsParameterSlotSplit(FunctionKoto function, BindingSymbol slot)
    {
        for (var i = 0; i < function.Parameters.Count; i++)
        {
            if (this.HoldsSlotSplit(this.ParameterSymbol(function, i).Type, slot))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A use whose constraint scope (<see cref="ConstraintScope"/>) a pair layer's slot condition reads: found when the first
    /// pair layer at the use needs it and kept for the Types its holder judges there, since every other Type's slot is the same in
    /// every scope (SPEC 15.6.5; PLAN G778).</summary>
    internal struct UseScope
    {
        private BindingScope? scope;

        /// <summary>Initializes a new instance of the <see cref="UseScope"/> struct.</summary>
        /// <param name="use">The use.</param>
        internal UseScope(Koto use) => this.Use = use;

        /// <summary>Gets the use.</summary>
        internal Koto Use { get; }

        /// <summary>Gets the use's constraint scope, found on the first call.</summary>
        /// <param name="binding">The Binding whose scopes the use is in.</param>
        /// <returns>The scope.</returns>
        internal BindingScope Scope(Binding binding) => this.scope ??= binding.ConstraintScope(this.Use);
    }

    // LimitSplits' use: the node that holds a Type or a call, and the premise scope it is judged in.
    private readonly record struct SplitUse(Koto Node, BindingScope Scope);

    // ReadsSlotSplit's walk over a declaration's syntax but its bodies and defaults, or over a default's expression, reading what Binding
    // kept: a written Type's Type at the node that forms it, which covers its syntax (FormedTypeRows); a clause as bound; a declaration's
    // symbol Type (a Field's, a function's result) and a function's parameters; each call of a node (CallPlan.Of), whose solved arguments no
    // node's Type states. Every other node is entered, whatever Type completes it (an enum Case, its payloads and a conditional conformance
    // complete with a placeholder). A nested Type declaration and a default have a fact of their own; a body (a function's, a Closure's, an
    // accessor's, a Property's initializer) is an instance of its own.
    private sealed class SlotSplitHeader(Binding binding) : KotoVisitor
    {
        private Koto? declaration;
        private BindingSymbol? slot;
        private bool reads;

        public override void Visit(Koto node)
        {
            if (this.reads || (!ReferenceEquals(node, this.declaration) && (node is GenericParameterKoto or DeclarationContainerKoto || IsBody(node))))
            {
                return;
            }

            if (node is IsKoto clauseNode && HirTables.Constraint(clauseNode) is { } clause)
            {
                this.reads = binding.HoldsSlotSplit(clause, this.slot!);
                return;
            }

            this.reads = binding.HoldsSlotSplit(node is DeclarationKoto ? HirTables.Symbol(node)?.Type : HirTables.TypeOf(node), this.slot!) ||
                (node is FunctionKoto function && binding.HoldsParameterSlotSplit(function, this.slot!));
            for (var i = 0; !this.reads && CallPlan.Of(binding, node, i) is { } call; i++)
            {
                this.reads = binding.HoldsSlotSplit(call, this.slot!);
            }

            if (!this.reads && !FormedTypeRows.CoversSyntax(node))
            {
                node.VisitChildren(this);
            }
        }

        // ReadsSlotSplit's fixed point starts a walk inside a walk: the outer one's state is kept.
        internal bool Reads(Koto declaration, BindingSymbol slot)
        {
            var outer = (this.declaration, this.slot, this.reads);
            (this.declaration, this.slot, this.reads) = (declaration, slot, false);
            this.Visit(declaration);
            var reads = this.reads;
            (this.declaration, this.slot, this.reads) = outer;
            return reads;
        }

        // A body, or a default, which the call that omits it reads.
        private static bool IsBody(Koto node) => node.Parent switch
        {
            FunctionKoto function => ReferenceEquals(node, function.Body) || ReferenceEquals(node, function.ExpressionBody) || ReferenceEquals(node, function.BaseInitializer) ||
                KotoHelper.IsParameterDefault(function, node),
            PropertyAccessorKoto accessor => ReferenceEquals(node, accessor.Body),
            PropertyKoto property => ReferenceEquals(node, property.InitializerKoto),
            _ => false,
        };
    }

    // Cases' enumeration: a foreach decodes each case into Current and returns the nested scratch at its end (Dispose), so a warm
    // enumeration allocates nothing.
    private ref struct ResolvedCases
    {
        private readonly Binding binding;
        private readonly List<PairBinder> binders;
        private readonly PairCase[] assignment;
        private readonly int resolved;
        private readonly int count;
        private int index;

        internal ResolvedCases(Binding binding, List<PairBinder> binders, PairCase[] assignment, int resolved, int count)
            => (this.binding, this.binders, this.assignment, this.resolved, this.count, this.index) = (binding, binders, assignment, resolved, count, -1);

        public readonly ReadOnlySpan<PairCase> Current => this.assignment.AsSpan(0, this.resolved);

        // The binders that are borrows in the current case (PairBinder.Borrows), so an entry of Condition c is present in the case where
        // c.PresentIn(Borrows) holds (G944; CheckCaseConstraints).
        internal readonly BorrowPattern Borrows => PairBinder.Borrows(this.binders, this.Current).Borrows;

        public readonly ResolvedCases GetEnumerator() => this;

        public bool MoveNext()
        {
            if (++this.index >= this.count)
            {
                return false;
            }

            PairBinder.Case(this.binders, this.index, this.assignment.AsSpan(0, this.resolved));
            return true;
        }

        public readonly void Dispose()
        {
            this.binding.caseScratch.Return(this.assignment, clearArray: true);
            this.binding.ReturnBinders(this.binders);
        }
    }
}
