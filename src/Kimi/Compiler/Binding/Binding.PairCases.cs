// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

/// <summary>Semantics cases of pair binders (SPEC 8.15): the outer Origin <c>o</c> of a pair's whole Type (SPEC 8.1.1; a raw
/// argument's binding states none, <c>TyCtxt.PairBinding</c>), the complete Type every pair layer takes in one admitted case, the
/// bare-acquisition plan per case (SPEC 8.14), the binders in scope of a body, the located limit of one without a bit in a Condition
/// (<c>LimitPairBinders</c>), the one enumeration of a node's case assignments (<c>Cases</c>, <c>ResolvedCases</c>) and the one
/// renumbering of a Condition to a body's binders (<c>BodyCaseMask</c>).</summary>
public sealed partial class Binding
{
    /// <summary>The Semantics in <see cref="SemanticsMask"/> bit order, the enumeration order of Semantics cases (SPEC 8.15).</summary>
    internal static readonly SemanticsKind[] SemanticsOrder =
    [
        SemanticsKind.Owner, SemanticsKind.Ref, SemanticsKind.Uniq, SemanticsKind.Obj, SemanticsKind.Rc, SemanticsKind.Arc, SemanticsKind.ObjRef, SemanticsKind.ObjUniq, SemanticsKind.Raw,
    ];

    // PairBinders' lists, nested scratch: a collection admits sets (AdmittedSemantics), which may reach another PairSlotCondition or
    // BodyCaseMask, so each caller rents its own list and returns it in reverse renting order (ScratchBuffers' contract). The lists
    // are retained, so a warm query allocates nothing.
    private readonly List<List<PairBinder>> binderLists = new();
    private int binderDepth;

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
    /// that scope's chain (a conforming Type's binder in its conformance scope, a body's or its Type's binder at a use). Any other
    /// binder a relation meets belongs to another signature (a requirement's own, an implementation's own before correspondence, a
    /// callee's), whose clauses are all its premises: its declaring scope. A declaration's own relation has no scope and reads that
    /// scope too.</summary>
    /// <param name="binder">The pair binder.</param>
    /// <param name="relation">The relation's scope; none for a declaration's own relation.</param>
    /// <returns>The scope whose premises give the binder's admitted set.</returns>
    internal static BindingScope AdmittedScope(BindingSymbol binder, BindingScope? relation)
    {
        for (var current = relation; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, binder.Scope))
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

        return TryPairLayer(type, out var whole, out _) && whole.Symbol is { } binder &&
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
        => TryPairLayer(type, out var whole, out _) && whole.Symbol is { Scope: { } scope } ? this.AdmittedSemantics(whole, scope) : SemanticsMask.None;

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

    /// <summary>Gets the outer-Origin slot of a pair occurrence (SPEC 8.1.2): its annotation, the own slot of an application
    /// <c>s/U</c> (which never copies <c>W</c>'s outer Origin and may have none), or, for the original <c>s/T</c>, <c>W</c>'s own
    /// outer Origin <c>o</c>.</summary>
    /// <param name="occurrence">A pair layer.</param>
    /// <returns>The slot, or null for an application without one.</returns>
    internal BoundOrigin? OuterOrigin(BoundType occurrence)
        => occurrence.Origin ?? (occurrence.Kind == BoundTypeKind.Parameter && occurrence.Symbol is { Kind: BindingSymbolKind.SemanticsTarget } target ? this.PairOuterOrigin(target) : null);

    /// <summary>Gets the Semantics-case condition under which a pair layer's outer-Origin slot exists at a use (SPEC 8.1.2, 15.6.5):
    /// no condition when every admitted case of its binder is a borrow, the binder's bit in the order of
    /// <see cref="PairBinders(BindingScope, List{PairBinder})"/> in the use's scope when its admitted set mixes borrows with other
    /// Semantics, and null when no admitted case is a borrow, so the slot never exists. A binder that is not in scope, or beyond the 64th
    /// (the located limit at its declaration, <see cref="LimitPairBinders"/>), is <see cref="ulong.MaxValue"/>: a premise under it is never
    /// usable, and a relation required under it is judged unconditionally.</summary>
    /// <param name="layer">A Type; only a pair layer has a condition.</param>
    /// <param name="use">The use whose binders give the bits; only a pair layer finds its scope.</param>
    /// <param name="comparison">The comparison the relation belongs to, whose scope gives the admitted set
    /// (<see cref="RelationScope(ref UseScope, in CallableInstance)"/>);
    /// every caller states it, <c>default</c> for a relation outside any comparison.</param>
    /// <returns>The condition, or null when the slot never exists.</returns>
    internal ulong? PairSlotCondition(BoundType layer, ref UseScope use, in CallableInstance comparison)
    {
        if (!TryPairLayer(layer, out var whole, out _))
        {
            return 0;
        }

        // The relation's scope gives the admitted set; the use's scope the bits.
        var admitted = this.AdmittedSemantics(whole, AdmittedScope(whole.Symbol!, this.RelationScope(ref use, comparison)));
        if ((admitted & SemanticsMask.Borrow) == 0)
        {
            return null;
        }

        if (!PairBinder.MixesBorrow(admitted))
        {
            return 0;
        }

        var binders = this.RentBinders();
        try
        {
            this.PairBinders(use.Scope(this), binders);
            for (var i = 0; i < binders.Count && i < 64; i++)
            {
                if (ReferenceEquals(binders[i].Target.WholeType, whole))
                {
                    return 1UL << i;
                }
            }

            return ulong.MaxValue;
        }
        finally
        {
            this.ReturnBinders(binders);
        }
    }

    /// <summary>Gets the outer Origin a Type stores at a use and the Semantics case it is stored in (SPEC 8.1.2, 15.6.5): a pair layer's
    /// slot, the implicit <c>o</c> of an original <c>s/T</c> included, in its binder's borrow cases (<see cref="PairSlotCondition"/>), and
    /// any other Type's written Origin in every case.</summary>
    /// <param name="type">A Type, such as a pattern's layer or its substitution at a use.</param>
    /// <param name="use">The use whose binders give the condition's bits.</param>
    /// <param name="condition">The Semantics case of the storage, 0 for every case.</param>
    /// <param name="comparison">The comparison the relation belongs to, as <see cref="PairSlotCondition"/> takes it; every caller states it.</param>
    /// <returns>The stored outer Origin, or null when no case stores one.</returns>
    internal BoundOrigin? StoredSlot(BoundType type, ref UseScope use, out ulong condition, in CallableInstance comparison)
    {
        condition = 0;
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
    /// <see cref="ulong.MaxValue"/>.</summary>
    /// <param name="type">A Type.</param>
    /// <param name="use">The use whose binders give the condition's bits.</param>
    /// <param name="comparison">The comparison the relation belongs to, as <see cref="StoredSlot"/> takes it; every caller states it.</param>
    /// <returns>The layer's target, its outer Origin and the Semantics case it exists in, or null when no case forms a layer.</returns>
    internal (BoundType Target, BoundOrigin Outer, ulong Condition)? WellFormedLayer(BoundType type, ref UseScope use, in CallableInstance comparison)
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
    /// Struct's or Enum's pair-slot component kept as formed), and a Type that mentions no such layer is returned as is.</summary>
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
            return type.Symbol is { Kind: BindingSymbolKind.SemanticsTarget, Type: { } projection } target && PairCase.Of(cases, target) is { } semantics
                ? this.Form(semantics, projection, this.OuterOrigin(type)) : type;
        }

        if (type.Kind == BoundTypeKind.SemanticsAdaptation && PairCase.Of(cases, type.Symbol!) is { } selected)
        {
            return FamilyCase(type, selected) is { } child ? this.CaseType(child, cases) : type;
        }

        // DECISIONS BU-60: the Type instance a closure's context holds takes the cases with the Closure Type.
        var context = this.types.HeldInstance(type) is { } held ? this.types.MapHeld(type, this.CaseType(held, cases)) : type.InstanceContext;
        if (type.Components.Count == 0)
        {
            return this.WithContext(type, context);
        }

        // SPEC 8.15.2: a Struct's or Enum's instance is the case its arguments select, so a pair slot, which holds its binder's whole
        // Type (R4-M246), keeps its component as formed; Component i holds the schema's slot i.
        var slots = AdtDef.IsStruct(type) || AdtDef.IsEnum(type) ? type.Symbol!.Schema?.GenericSlots : null;
        var scratch = this.RentTypes(type.Components.Count);
        try
        {
            var changed = false;
            for (var i = 0; i < type.Components.Count; i++)
            {
                scratch[i] = slots is not null && i < slots.Count && slots[i].Kind == GenericSlotKind.Pair
                    ? type.Components[i] : this.CaseType(type.Components[i], cases);
                changed |= !ReferenceEquals(scratch[i], type.Components[i]);
            }

            if (type.Kind == BoundTypeKind.SemanticsApplication && type.Symbol is { } selector && PairCase.Of(cases, selector) is { } applied)
            {
                return this.Form(applied, scratch[0], type.Origin);
            }

            return this.WithContext(
                changed ? this.types.Rebuild(type, scratch.AsSpan(0, type.Components.Count), type.Origin, (BoundOrigin[])type.OriginArguments) : type, context);
        }
        finally
        {
            this.typeScratch.Return(scratch, clearArray: true);
        }
    }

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

    // The pair binders in scope of a constraint scope, outer to inner in slot order, each with its admitted set (PairBinder.Collect).
    internal void PairBinders(BindingScope scope, List<PairBinder> binders)
    {
        binders.Clear();
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Parameters is not { } parameters)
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

                binders.Insert(at, new(symbol, this.AdmittedSemantics(whole, scope)));
                count++;
            }
        }
    }

    // The case with every pair binder in scope of `entry` a borrow, one bit per binder in PairBinders' order (every bit from 64 on): a
    // Condition of `entry`'s numbering is within it, and its complement in it is a case's borrows.
    internal ulong PairBinderMask(Koto entry)
    {
        var binders = this.RentBinders();
        try
        {
            this.PairBinders(entry, binders);
            return binders.Count >= 64 ? ulong.MaxValue : (1UL << binders.Count) - 1;
        }
        finally
        {
            this.ReturnBinders(binders);
        }
    }

    // The condition of a relation required where a slot exists: a binder without a bit is judged in every case.
    private static ulong RequiredCondition(ulong? condition) => condition is { } value && value != ulong.MaxValue ? value : 0;

    private static int BodyBinder(List<PairBinder> binders, BindingSymbol target)
    {
        for (var i = 0; i < binders.Count; i++)
        {
            if (ReferenceEquals(binders[i].Target, target))
            {
                return i;
            }
        }

        return -1;
    }

    // SPEC 8.15.2, 15.6.5, 23.1 (PLAN G1943): a pair binder beyond the 64th of its declaration's scope has no bit in a Condition
    // (PairSlotCondition), so where its slot exists only in its borrow cases (PairBinder.MixesBorrow) a bound or row under it would hold in
    // every case: the located Unsupported_Kd at the binder, recorded after the pass's clauses are bound (BindConstraints), which settle its
    // admitted set. Index and set are its declaring scope's: an inner scope's list continues an outer one's and its clauses only narrow a
    // set, so every reader of the slot is covered. Renumbering by the binders that mix in their declaring scopes removes the limit.
    private void LimitPairBinders(Koto declaration)
    {
        if (declaration is not (FunctionKoto or DeclarationContainerKoto) || this.scopes.GetValueOrDefault(declaration) is not { Parameters: not null } scope)
        {
            return;
        }

        var binders = this.RentBinders();
        try
        {
            this.PairBinders(scope, binders);
            for (var i = 64; i < binders.Count; i++)
            {
                if (ReferenceEquals(binders[i].Target.Scope, scope) && PairBinder.MixesBorrow(binders[i].Admitted))
                {
                    this.Fail(binders[i].Target.Declaration, BindingFailure.Unsupported);
                }
            }
        }
        finally
        {
            this.ReturnBinders(binders);
        }
    }

    // A Condition (bits of the pair binders in scope of `use`, PairBinders' order) renumbered to `body`'s binders, MirBody.Binders'
    // order: its root's, a prefix of the use's list (outer scopes first). A row with no body root (a header's, or one stamped
    // Declarations: a body's per-call row, or the declaration judge's own re-formed row) is numbered by its use's binders, as the
    // declaration judge and the region rows it writes read it. A binder outside the body is a broken contract.
    private ulong BodyCaseMask(ulong condition, Koto use, ExecutableBody body)
    {
        if (condition == 0)
        {
            return 0;
        }

        var useBinders = this.RentBinders();
        var bodyBinders = this.RentBinders();
        try
        {
            this.PairBinders(use, useBinders);
            this.PairBinders(this.BodyRoot(body) ?? use, bodyBinders);
            var mask = 0UL;
            for (var bits = condition; bits != 0; bits &= bits - 1)
            {
                var bit = System.Numerics.BitOperations.TrailingZeroCount(bits);
                var at = bit < useBinders.Count ? BodyBinder(bodyBinders, useBinders[bit].Target) : -1;
                if (at < 0)
                {
                    this.BrokenContract(use);
                    continue;
                }

                mask |= 1UL << at;
            }

            return mask;
        }
        finally
        {
            this.ReturnBinders(bodyBinders);
            this.ReturnBinders(useBinders);
        }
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

    // SPEC 8.1.1 table: the complete Type of one case over the direct target; only a safe borrow keeps the outer-Origin slot (so the raw
    // case states none, as a raw argument's binding does, TyCtxt.PairBinding).
    private BoundType Form(SemanticsKind semantics, BoundType target, BoundOrigin? origin)
        => semantics == SemanticsKind.Owner ? target : this.types.Intern(BoundTypeKind.Semantics, null, semantics, [target], origin: IsBorrow(semantics) ? origin : null);

    /// <summary>Binds the outer Origin <c>o</c> of a pair through its Type argument in the column the one pass picks for its slot
    /// (SPEC 8.1.1, 8.1.2, 15.6.4; <c>CallSubstitution.Slot</c>, R7-M153): the outer Origin of a borrow binding, nothing for a value
    /// binding (static, the identity of a meet, which no exclusive slot accepts), and the outer-Origin slot of an abstract binding.</summary>
    /// <param name="origin">An Origin atom.</param>
    /// <param name="substitution">The substitution.</param>
    /// <returns>The image, or null when <paramref name="origin"/> is no <c>o</c> of the binder owning that column or the column does not
    /// bind its slot (an own slot past its column stays unbound).</returns>
    private BoundOrigin? PairOuterImage(BoundOrigin origin, in CallSubstitution substitution)
        => origin is { Kind: OriginKind.Parameter, Slot: < 0, Occurrence: GenericParameterKoto declaration } && HirTables.Symbol(declaration) is { } target &&
            substitution.Slot(target, out var arguments, out var owner) is >= 0 and var slot && ReferenceEquals(origin.Binder, owner) &&
            slot < arguments.Length && arguments[slot] is { } bound
            ? IsBorrow(bound.Semantics) ? bound.Origin ?? BoundOrigin.Static : this.OuterOrigin(bound) ?? BoundOrigin.Static
            : null;

    // A pair's `o` under a binder's own Type arguments (SlotImage's), the same one pass over the binder's own substitution.
    private BoundOrigin? PairOuterImage(BoundOrigin origin, Koto binder, ReadOnlySpan<BoundType?> arguments)
        => this.PairOuterImage(origin, new CallSubstitution(binder, arguments) { SlotOwner = binder });

    // BareAcquire's rows under a case assignment, the cases of the enclosing pair layers whose owner case stores this Type (SPEC 8.15.2).
    private HirAcquire BareAcquire(BoundType type, Koto node, ReadOnlySpan<PairCase> assignment, out ConstraintProof proof, out SemanticsMask reborrow)
    {
        reborrow = SemanticsMask.None;
        proof = this.ProveCopy(type, node);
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

                cases[^1] = new(whole.Symbol!, SemanticsOrder[i]);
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

        // The binders that are borrows in the current case, by their bits in PairBinders' numbering, a Condition's (PairSlotCondition), so
        // an entry of Condition c is present in the case where RegionEntry.PresentIn(c, Borrows) holds (G944; CheckCaseConstraints).
        internal readonly ulong Borrows
        {
            get
            {
                var borrows = 0UL;
                for (int b = 0, j = 0; b < this.binders.Count && j < this.resolved; b++)
                {
                    if (this.binders[b].Resolved)
                    {
                        borrows |= IsBorrow(this.assignment[j++].Semantics) && b < 64 ? 1UL << b : 0;
                    }
                }

                return borrows;
            }
        }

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
