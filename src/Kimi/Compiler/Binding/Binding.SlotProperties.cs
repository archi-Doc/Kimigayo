// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private const PositionLayers Signed = PositionLayers.Signature | PositionLayers.Gives;

    // What a layer that is written through, or a part that may hold one, puts below it.
    private const PositionLayers WrittenThrough = PositionLayers.Exclusive | PositionLayers.Written;

    // What a raw layer puts below it: written through where no shared layer comes first, and only there (SPEC 15.6.2), so without Exclusive.
    private const PositionLayers BelowRaw = PositionLayers.Written | PositionLayers.BelowExclusive;

    // How many kept projections the walk of a declaration's storage (LayersPart) goes into one below the other, before the declaration keeps none (KeepNone).
    private const int KeptLimit = 64;

    private readonly List<SlotPropertyWork> activeSlotWorks = new();
    private readonly Queue<SlotPropertyWork> slotWorkQueue = new();
    private readonly TypeMemo<BoundType, BoundType> storedForms = new(); // StoredForm's composite parts.
    private readonly List<FunctionKoto> slotOriginals = new(); // VisitSlotTypes' virtual and override members of one struct (AddSlotMembers).
    private readonly HashSet<(SlotPropertyWork Work, BoundType Kept)> keptEdges = new(); // The kept Types whose edges to a work are there (KeptForm).
    private bool keptReady; // Whether the pass's conformances say what a stored projection is (KeepProjections).
    private bool keptAsked; // Whether a declaration of the pass stores a projection, itself or in a declared Type.
    private uint slotWorkPass;
    private uint slotWorkConsumer;
    private int slotPhase; // SolveSlotProperties' phase: from 1 on, every way to a slot is known; in 3 every fact but Gives is final.
    private ulong positionsVersion = 1; // Of the slots' facts, which PositionsOf forms its rows on; 0 is a row's that is not formed.
    private int slotVisits;

    // The words of one binder ordinal beyond 63 (SingleBinder), one array per ordinal, and the buffer NestedUse builds a use's binders
    // into, both reused across passes (OrdinalSet.Union).
    private ulong[]?[] binderSingles = [];
    private ulong[]? binderScratch;

    /// <summary>Gets the declarations that the slots' fixed point visited in this compilation and the rows of positions formed in it, for the scaling tests.</summary>
    internal (int Visits, int Rows) SlotWork => (this.slotVisits, this.rowsFormed);

    // The schema whose pair slots a slot's binders number (SlotCases): the one listing it, its declaring schema for its own slot and
    // the instance's for an inherited copy, which records the nested declaration's own uses (SPEC 6.1.3).
    private static DeclarationSchema ListingSchema(OriginParameter slot, BoundType instance)
    {
        var declaring = HirTables.Symbol(slot.Origin.Binder!)!.Schema!;
        return ReferenceEquals(declaring.Origins[slot.Slot], slot) || instance.Symbol?.Schema is not { } listing ? declaring : listing;
    }

    // A pair binder's ordinal among the schema's pair slots, own then inherited (Type slots take none); -1 when the schema lists no such
    // binder.
    private static int PairOrdinal(DeclarationSchema schema, BoundType whole)
    {
        for (int k = 0, ordinal = 0; k < schema.GenericSlots.Count; k++)
        {
            if (schema.GenericSlots[k].Semantics is null)
            {
                continue;
            }

            if (ReferenceEquals(schema.GenericSlots[k].Symbol.WholeType, whole))
            {
                return ordinal;
            }

            ordinal++;
        }

        return -1;
    }

    // The argument selecting the cases of the pair binder at `ordinal` of `schema` (PairOrdinal): the instance's, in its own-then-inherited
    // order, where an enclosing declaration's slots follow a nested declaration's own (SPEC 6.1.3), or before a Type is complete the
    // binder's own pair W, which selects every admitted case.
    private static BoundType Selecting(DeclarationSchema schema, int ordinal, BoundType instance)
    {
        var k = -1;
        for (var seen = -1; seen < ordinal;)
        {
            seen += schema.GenericSlots[++k].Semantics is null ? 0 : 1;
        }

        var at = (instance.Symbol?.Schema?.GenericSlots.Count ?? 0) - schema.GenericSlots.Count + k;
        return (uint)at < (uint)instance.Components.Count ? instance.Components[at] : schema.GenericSlots[k].Symbol.WholeType!;
    }

    // The argument at an occurrence of the pair whose own layer states the row (OriginRelation.Layer); null for any other row.
    private static BoundType? LayerArgument(in OriginRelation row, in CallSubstitution occurrence)
        => row.Layer is { } pair && occurrence.Slot(pair, out var column) is var slot && (uint)slot < (uint)column.Length ? column[slot] : null;

    // Whether an argument of a pair slot takes a borrow in some Semantics case it selects (SPEC 8.15.2): a pair layer in its binder's
    // admitted set, a family in a case Type, a concrete Type by its own Semantics; a Type parameter or projection, which never passes
    // formation, selects no case.
    private bool TakesBorrow(BoundType argument)
    {
        if (argument.Kind != BoundTypeKind.SemanticsAdaptation)
        {
            return TryPairLayer(argument, out _, out _) ? (this.LayerAdmitted(argument) & SemanticsMask.Borrow) != 0
                : argument.Kind == BoundTypeKind.Semantics && IsBorrow(argument.Semantics);
        }

        for (var i = 0; i < argument.Components.Count; i++)
        {
            if (argument.Components[i] is { Kind: BoundTypeKind.Semantics } child && IsBorrow(child.Semantics))
            {
                return true;
            }
        }

        return false;
    }

    // The call's scratch, emptied on every exit (PLAN G949 S1-e), so a Bind that throws leaves the next none: the active works and their
    // Dependents (the edges to their consumers, read only inside the call). Only an active work gains an edge (CollectSlotEdges
    // reads the call's pass stamp), so between calls every work's Dependents is empty.
    private void ComputeSlotProperties()
    {
        try
        {
            this.SolveSlotProperties();
        }
        finally
        {
            foreach (var work in this.activeSlotWorks)
            {
                work.Dependents.Clear();
            }

            this.activeSlotWorks.Clear();
            this.keptEdges.Clear();
        }
    }

    // SPEC 15.3.5, 15.6 (PLAN G4072): from here on the conformances say what a stored projection is at a Type (KeptType), so each declaration keeps those of its storage
    // (DeclarationSchema.Kept), and a position is one of theirs too. The slots are solved again where a declaration of the pass stores one; the library's have theirs.
    private void KeepProjections()
    {
        this.keptReady = true;
        this.positionsVersion++;
        if (this.keptAsked)
        {
            this.ComputeSlotProperties();
        }
    }

    private void SolveSlotProperties()
    {
        this.slotWorkQueue.Clear();
        // Retained work survives between passes so summaries and lists are reused. A pass
        // stamp keeps declarations that dropped out from accumulating dependents forever.
        if (++this.slotWorkPass == Frozen32)
        {
            this.slotWorkPass++; // A work's Pass copies it: never Frozen32, a frozen work's (FreezeSlotWorks).
        }

        for (var i = 0; i < this.nodes.Count; i++)
        {
            var node = this.nodes[i];
            if (node is not DeclarationContainerKoto || HirTables.Symbol(node)?.Schema is not { } schema)
            {
                continue;
            }

            if (schema.Origins.Count == 0 && schema.GenericSlots.Count == 0)
            {
                continue;
            }

            // Where a slot stands is found anew by each solve: a way that the one before did not know keeps a slot from being closed as unshown (Unshown).
            for (var k = 0; k < schema.Origins.Count; k++)
            {
                schema.Origins[k].Layers = PositionLayers.None;
            }

            for (var k = 0; k < schema.GenericSlots.Count; k++)
            {
                schema.GenericSlots[k].Layers = PositionLayers.None;
            }

            schema.Kept.Clear();
            schema.IsKeptPast = false;
            if (ReferenceEquals(node, this.Library.Slice.Declaration) && schema.Origins.Count == 1 && schema.GenericSlots.Count == 1)
            {
                // The validated intrinsic has compiler-managed shared storage, not a
                // user Phantom Origin; preserve its published dependency metadata.
                schema.Origins[0].Variance = OriginVariance.Covariant;
                schema.Origins[0].Stored = new(true, default);
                schema.GenericSlots[0].OriginVariance = OriginVariance.Covariant;
                schema.GenericSlots[0].Position = StoragePosition.Stored;
                schema.GenericSlots[0].OuterPosition = StoragePosition.Stored;
            }

            // SPEC 15.3.5: a Loan<T> Field is analyzed as storing its borrow Type T.
            if (HirTables.Symbol(node)?.LibraryDeclaration == KimiDeclarationId.Loan && schema.GenericSlots.Count == 1)
            {
                schema.GenericSlots[0].OriginVariance = OriginVariance.Covariant;
                schema.GenericSlots[0].Position = StoragePosition.Stored;
                schema.GenericSlots[0].OuterPosition = StoragePosition.Stored;
                schema.GenericSlots[0].Layers = PositionLayers.Inline;
            }

            if (!SlotPropertyRows.TryGetValue(node, out var work))
            {
                SlotPropertyRows.Add(node, work = new(node, schema));
            }

            work.Schema = schema;
            work.Pass = this.slotWorkPass;
            work.Queued = true;
            this.activeSlotWorks.Add(work);
            this.slotWorkQueue.Enqueue(work);
        }

        for (var i = 0; i < this.activeSlotWorks.Count; i++)
        {
            // One consumer at a time, so a monotonic stamp on the producer replaces an edge set.
            this.slotWorkConsumer++;
            this.VisitSlotTypes(this.activeSlotWorks[i], collectEdges: true);
        }

        // First discover structural variance (phase 0). Then close unproven phantom positions as invariant and propagate that fact
        // through all consumers using the same queue (phase 1): a Type slot no position uses, and a Type's reached Origin slot Phantom in
        // every admitted case (SPEC 15.3.5; DECISIONS BU-44) unless a stored Function Type's signature reaches it (InStoredSignature). An
        // Origin slot no position has reached stays Unused through phase 1: a position behind a Type slot phase 1 closes (SPEC 15.3.5's
        // Tagged family) reaches it there at sign 0, so as invariant, as closing it first would; phase 2 closes the rest. Where a slot stands
        // (SPEC 15.6) is closed here for each: every way to it is known (Unshown).
        for (var phase = 0; phase < 4; phase++)
        {
            this.slotPhase = phase;
            if (phase == 1)
            {
                foreach (var item in this.activeSlotWorks)
                {
                    for (var i = 0; i < item.Schema.Origins.Count; i++)
                    {
                        var origin = item.Schema.Origins[i];
                        origin.Layers = Unshown(origin.Layers, origin.Phantom);
                        origin.Variance = origin.Phantom && origin.Variance != OriginVariance.Unused ? OriginVariance.Invariant : origin.Variance;
                    }

                    for (var i = 0; i < item.Schema.GenericSlots.Count; i++)
                    {
                        // An Unstored slot is met at sign 0 only (StoragePosition.Unstored), so this closes exactly the Unused ones.
                        var slot = item.Schema.GenericSlots[i];
                        slot.Layers = Unshown(slot.Layers, slot.Phantom);
                        slot.OriginVariance = slot.Phantom ? OriginVariance.Invariant : slot.OriginVariance;
                    }

                    item.Queued = true;
                    this.slotWorkQueue.Enqueue(item);
                }
            }
            else if (phase == 2)
            {
                // SPEC 15.3.5, 8.15.2 (DECISIONS R7-M280; PLAN G1801 (12)): an Origin slot still Unused when phase 1 drains is one no
                // position reaches. It is invariant and, being no pair layer's slot, an occurrence in every case, as
                // OriginArgumentOccurrence reads it while pending; its consumers are visited again, so a slot named through it gets that
                // through NestedUse. A slot a position reaches keeps that position's occurrence (R7-M265): at a pair layer's slot its
                // binder's cases alone, and none where only an owner instance names it. One that phase 1 reached closes here too.
                foreach (var item in this.activeSlotWorks)
                {
                    var closed = false;
                    for (var i = 0; i < item.Schema.Origins.Count; i++)
                    {
                        var origin = item.Schema.Origins[i];
                        if (origin.Variance == OriginVariance.Unused)
                        {
                            _ = origin.AbsorbOccurrence(new SlotCases(true, default));
                        }

                        if (origin.Phantom && origin.Variance != OriginVariance.Invariant)
                        {
                            origin.Variance = OriginVariance.Invariant;
                            closed = true;
                        }
                    }

                    if (closed)
                    {
                        this.QueueDependents(item);
                    }
                }
            }
            else if (phase == 3)
            {
                // SPEC 15.6: what a stored signature gives (Gives) rests on the other facts of the slots in it, so it is asked once they are final. It only
                // adds marks, each of which can only make another signature give.
                this.positionsVersion++;
                foreach (var item in this.activeSlotWorks)
                {
                    if (item.Schema.Origins.Any(static x => (x.Layers & Signed) != 0) || item.Schema.GenericSlots.Any(static x => (x.Layers & Signed) != 0))
                    {
                        item.Queued = true;
                        this.slotWorkQueue.Enqueue(item);
                    }
                }
            }

            while (this.slotWorkQueue.TryDequeue(out var work))
            {
                work.Queued = false;
                this.slotVisits++;
                if (this.VisitSlotTypes(work, collectEdges: false))
                {
                    this.positionsVersion++;
                    this.QueueDependents(work);
                }
            }
        }
    }

    // Queues each consumer of `work` (its Dependents) not yet queued, after a change to `work`'s schema.
    private void QueueDependents(SlotPropertyWork work)
    {
        for (var i = 0; i < work.Dependents.Count; i++)
        {
            var dependent = work.Dependents[i];
            if (!dependent.Queued)
            {
                dependent.Queued = true;
                this.slotWorkQueue.Enqueue(dependent);
            }
        }
    }

    private bool VisitSlotTypes(SlotPropertyWork work, bool collectEdges)
    {
        var changed = false;
        if (work.Owner is DeclarationContainerKoto container && HirTables.Symbol(container) is { Adt: { } shape })
        {
            for (var i = 0; i < shape.Types.Count; i++)
            {
                if (HirTables.TypeOf(shape.Types[i]) is { } type)
                {
                    Visit((this.keptReady ? this.KeptForm(type, HirTables.Symbol(container)!.SelfSymbol!.Type!, container) : null) ?? this.StoredForm(type, this.scopes[container]), 1, StoragePosition.Stored);
                }
            }

            // SPEC 15.3.5, Virtual slots; 6.4.1 (the owner's O-839 (A); PLAN G2278): each virtual slot a struct declares, only an open
            // one, counts for variance as a stored Function Type of the original's signature without its receiver, at Virtual, with the
            // premises its body is given (JoinVirtualPremises), each Type as the original's scope reads it (StoredForm). An inherited slot
            // counts through the base clause, a stored Type above; an override adds no occurrence.
            if (IsOpenStruct(container))
            {
                this.slotOriginals.Clear();
                AddSlotMembers(container.Members, this.slotOriginals);
                foreach (var original in this.slotOriginals)
                {
                    // SPEC 6.4.1, 23.1.2: a virtual whose declaration failed declares no slot: the eligibility ValidateVirtualDeclarations
                    // publishes, which slot selection and FillVTable read too.
                    if (!original.IsVirtual || this.RecordedFailure(original) != BindingRequirement.None)
                    {
                        continue;
                    }

                    var scope = this.scopes[original];
                    var signature = new FnSig(original);
                    for (var i = 0; i < original.Parameters.Count; i++)
                    {
                        if (i != signature.ReceiverIndex && this.ParameterOf(signature, i) is { } input)
                        {
                            Visit(this.StoredForm(input, scope), -1, StoragePosition.Virtual);
                        }
                    }

                    if (original.ReturnType is { } returnType && HirTables.TypeOf(returnType) is { } result)
                    {
                        Visit(this.StoredForm(result, scope), 1, StoragePosition.Virtual);
                    }

                    changed |= !collectEdges && this.JoinVirtualPremises(original, work.Schema);
                }
            }
        }

        return changed;

        void Visit(BoundType type, int polarity, StoragePosition position)
        {
            if (collectEdges)
            {
                this.CollectSlotEdges(type, work);
            }
            else
            {
                // SPEC 15.3.5, Input premises: the premises its Function Types' inputs supply join the same fields (the premise scan).
                changed |= this.AccumulateSlots(type, work.Schema, polarity, position) | this.AccumulatePremises(type, work, polarity, position);
                if (position == StoragePosition.Stored)
                {
                    changed |= this.AccumulateLayers(type, work);
                }
            }
        }
    }

    // SPEC 15.3.5 (Fixed points), 8.2.3 (PLAN G2270): a stored Type as its declaration reads it, the one Type the slot walks read: each
    // associated projection that a premise of `scope`, the declaration's own, identifies with another Type (a fixed right-hand side, a
    // child Contract's `associate`, an identity Constraint; SPEC 8.5.3, 8.5.4) is that Type, its class's form there (ClassForm), and any
    // other stays a projection; a layer over one is formed from that Type (FormedOver). So a slot's properties are the declaration's, never an instance's. A Type parameter stays as written, an
    // occurrence of its own slot. It is formed whole, not where a walk meets it, for the readers that ask a composite: the premise scan of a
    // Function Type's input (InputPremises), and a nested slot's use by its pair binder's argument (NestedUse).
    private BoundType StoredForm(BoundType type, BindingScope scope)
    {
        if (!type.NamesAssociatedProjection)
        {
            return type;
        }

        var query = this.storedForms.Begin(this.storageVersion);
        try
        {
            return this.StoredForm(type, scope, query);
        }
        finally
        {
            this.storedForms.End(query);
        }
    }

    // SPEC 15.3.5, 15.6 (PLAN G4072): what a Type that the declaration of `owner` stores is at `owner` (KeptType), without raw Origins, and as the declaration `reader`, which has
    // `owner` in its storage, reads it (StoredForm), where there is one; null where it names no Type. `owner` stands, so its Constraints hold there, and a projection has the form
    // that its Self's conformance states whatever Origins its conditions name (KnownForm).
    private BoundType? KeptForm(BoundType stored, BoundType owner, Koto? reader)
    {
        if (!stored.NamesAssociatedProjection)
        {
            return stored;
        }

        var kept = this.KeptType(stored, owner) is { } part ? this.WithoutRawOrigins(this.KnownForm(part, this.scopes[owner.Symbol!.Declaration])) : null;
        return kept is null || reader is null ? kept : this.StoredForm(kept, this.scopes[reader]);
    }

    // One answer per distinct part in a query, as every walk of the Type has (DECISIONS BU-19, BU-55).
    private BoundType StoredForm(BoundType type, BindingScope scope, uint query)
    {
        if (!type.NamesAssociatedProjection)
        {
            return type;
        }

        if (type.Kind == BoundTypeKind.AssociatedProjection)
        {
            return this.ClassForm(type, scope, out _);
        }

        if (this.storedForms.TryGet(type, query, out var formed))
        {
            return formed;
        }

        var count = type.Components.Count;
        var components = this.RentTypes(count);
        try
        {
            for (var i = 0; i < count; i++)
            {
                components[i] = this.StoredForm(type.Components[i], scope, query);
            }

            formed = this.types.Rebuild(type, components.AsSpan(0, count), type.Origin, (BoundOrigin[])type.OriginArguments);
            formed = type.Stands is { } selected ? this.FormedOver(formed, selected, this.StoredForm(selected, scope, query)) : formed;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }

        this.storedForms.Set(type, query, formed);
        return formed;
    }

    // The edges from the declarations a Type names to their consumer, each distinct part visited once per call: a part's edge is added
    // once per consumer (its Consumer mark), so a part met again adds nothing (DECISIONS BU-55, BU-58).
    private void CollectSlotEdges(BoundType type, SlotPropertyWork consumer)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.CollectSlotEdges(type, consumer, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    private void CollectSlotEdges(BoundType type, SlotPropertyWork consumer, uint query)
    {
        if (type.Symbol?.Declaration is { } declaration && SlotPropertyRows.TryGetValue(declaration, out var source) &&
            source.Pass == this.slotWorkPass && source.Consumer != this.slotWorkConsumer)
        {
            source.Consumer = this.slotWorkConsumer;
            source.Dependents.Add(consumer);
        }

        var parts = this.PartsOf(type);
        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (this.FirstVisit(parts.Types[i], query))
            {
                this.CollectSlotEdges(parts.Types[i], consumer, query);
            }
        }
    }

    // SPEC 15.3.5 (DECISIONS BU-44): a conditional slot, the outer Origin of a pair layer of `whole`'s binder, is a use only in that
    // binder's borrow cases: that binder when it admits a borrow and `schema` lists it, every case where the schema lists no such binder,
    // and no use where it admits no borrow.
    private SlotCases ConditionalUse(DeclarationSchema schema, BoundType whole)
        => !this.TakesBorrow(whole) ? default : PairOrdinal(schema, whole) is >= 0 and var ordinal ? new(false, this.SingleBinder(ordinal)) : new(true, default);

    // The binder set of one ordinal (OrdinalSet.Of), its words beyond 63 one array per ordinal for this Binding.
    private OrdinalSet SingleBinder(int ordinal)
    {
        var index = ordinal - 64;
        if (index >= this.binderSingles.Length)
        {
            Array.Resize(ref this.binderSingles, Math.Max(index + 1, 2 * this.binderSingles.Length));
        }

        return OrdinalSet.Of(ordinal, index < 0 ? null : (this.binderSingles[index] ??= new ulong[(index / 64) + 1]));
    }

    // A nested slot's cases as a use in `outer` (SPEC 15.3.5): every case it has, and per binder of it the instance's argument: a pair layer
    // is a conditional use of its own binder (ConditionalUse), any other a use in every case where it takes a borrow (TakesBorrow).
    private SlotCases NestedUse(SlotCases nested, BoundType instance, DeclarationSchema outer)
    {
        var use = new SlotCases(nested.Unconditional, default);
        for (var ordinal = nested.Binders.Next(0); ordinal >= 0; ordinal = nested.Binders.Next(ordinal + 1))
        {
            var argument = Selecting(instance.Symbol!.Schema!, ordinal, instance);
            var part = TryPairLayer(argument, out var whole, out _) ? this.ConditionalUse(outer, whole) : new(this.TakesBorrow(argument), default);
            use = new(use.Unconditional || part.Unconditional, use.Binders.Union(part.Binders, ref this.binderScratch, out _));
        }

        return use; // Its binders may live in binderScratch until the next NestedUse: AccumulateSlots reads them first.
    }

    internal sealed class SlotPropertyWork(Koto owner, DeclarationSchema schema)
    {
        internal Koto Owner { get; } = owner;

        internal DeclarationSchema Schema { get; set; } = schema;

        internal List<SlotPropertyWork> Dependents { get; } = new();

        internal uint Pass { get; set; }

        internal uint Consumer { get; set; }

        internal bool Queued { get; set; }
    }

    // PLAN G949 S1-1's freeze of the library's works (FreezeLibrary): a frozen work is never active, since no call counter takes Frozen32,
    // so a program pass's call adds no edge to it and writes neither its Consumer nor its Dependents.
    private void FreezeSlotWorks()
    {
        foreach (var work in SlotPropertyRows.Rows(this.Library.Kotonoha.Syntax))
        {
            if (work is not null)
            {
                work.Pass = Frozen32;
            }
        }
    }

    /// <summary>The `slotPropertyNodes` family's one accessor (DECISIONS BU-220): a kept family, a declaration's slot property
    /// work, made once and reused by each pass (ComputeSlotProperties), kept in its key node's module's NodeColumns at its SyntaxId.
    /// Its members keep the names its readers use.</summary>
    private readonly struct SlotPropertyRows
    {
        internal static void Add(Koto node, SlotPropertyWork value)
        {
            ref var row = ref HirTables.Of(node).Families.SlotPropertyNodes.Ref(node.SyntaxId);
            row = row is null ? value : throw new ArgumentException($"`slotPropertyNodes` already holds a row at `{node}`.", nameof(node));
        }

        internal static PagedColumn<SlotPropertyWork?>.Enumerator Rows(SyntaxTable table) => HirTables.In(table).Families.SlotPropertyNodes.Enumerate();

        internal static bool TryGetValue(Koto node, [NotNullWhen(true)] out SlotPropertyWork? value)
            => (value = node.SyntaxOwner is { } table ? HirTables.In(table).Families.SlotPropertyNodes.Get(node.SyntaxId) : null) is not null;
    }
}
