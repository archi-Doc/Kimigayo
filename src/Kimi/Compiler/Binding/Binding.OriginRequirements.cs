// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly List<OriginRequirementWork> activeOriginRequirements = new();
    private readonly Queue<OriginRequirementWork> originRequirementQueue = new();
    private uint originRequirementPass;
    private uint originRequirementConsumer;

    // The words of one binder ordinal beyond 63 (SingleBinder), one array per ordinal, and the buffer NestedUse builds a use's binders
    // into, both reused across passes (OrdinalSet.Union).
    private ulong[]?[] binderSingles = [];
    private ulong[]? binderScratch;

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
    // Dependents (the edges to their consumers, read only inside the call). Only an active work gains an edge (CollectRequirementEdges
    // reads the call's pass stamp), so between calls every work's Dependents is empty.
    private void ComputeOriginRequirements()
    {
        try
        {
            this.SolveOriginRequirements();
        }
        finally
        {
            foreach (var work in this.activeOriginRequirements)
            {
                work.Dependents.Clear();
            }

            this.activeOriginRequirements.Clear();
        }
    }

    private void SolveOriginRequirements()
    {
        this.originRequirementQueue.Clear();
        // Retained work survives between passes so summaries and lists are reused. A pass
        // stamp keeps declarations that dropped out from accumulating dependents forever.
        if (++this.originRequirementPass == Frozen32)
        {
            this.originRequirementPass++; // A work's Pass copies it: never Frozen32, a frozen work's (FreezeRequirementWorks).
        }

        for (var i = 0; i < this.nodes.Count; i++)
        {
            var node = this.nodes[i];
            if (node is not (FunctionKoto or DeclarationContainerKoto or PropertyAccessorKoto) || HirTables.Symbol(node)?.Schema is not { } schema)
            {
                continue;
            }

            if (schema.Origins.Count == 0 && schema.GenericSlots.Count == 0)
            {
                continue;
            }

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
            }

            if (!OriginRequirementRows.TryGetValue(node, out var work))
            {
                OriginRequirementRows.Add(node, work = new(node, schema));
            }

            work.Schema = schema;
            work.Pass = this.originRequirementPass;
            work.Queued = true;
            this.activeOriginRequirements.Add(work);
            this.originRequirementQueue.Enqueue(work);
        }

        for (var i = 0; i < this.activeOriginRequirements.Count; i++)
        {
            // One consumer at a time, so a monotonic stamp on the producer replaces an edge set.
            this.originRequirementConsumer++;
            this.VisitRequirementTypes(this.activeOriginRequirements[i], collectEdges: true);
        }

        // First discover structural variance (phase 0). Then close unproven phantom positions as invariant and propagate that fact
        // through all consumers using the same queue (phase 1): a Type slot no position uses, and a Type's reached Origin slot Phantom in
        // every admitted case (SPEC 15.3.5; DECISIONS BU-44) unless a stored Function Type's signature reaches it (InStoredSignature). An
        // Origin slot no position has reached stays Unused through phase 1: a position behind a Type slot phase 1 closes (SPEC 15.3.5's
        // Tagged family) reaches it there at sign 0, so as invariant, as closing it first would; phase 2 closes the rest.
        for (var phase = 0; phase < 3; phase++)
        {
            if (phase == 1)
            {
                foreach (var item in this.activeOriginRequirements)
                {
                    for (var i = 0; i < item.Schema.Origins.Count; i++)
                    {
                        var origin = item.Schema.Origins[i];
                        if (origin.Variance != OriginVariance.Unused && item.Owner is DeclarationContainerKoto && origin.Stored.IsNone && !origin.InStoredSignature)
                        {
                            origin.Variance = OriginVariance.Invariant;
                        }
                    }

                    for (var i = 0; i < item.Schema.GenericSlots.Count; i++)
                    {
                        var slot = item.Schema.GenericSlots[i];
                        if (slot.OriginVariance == OriginVariance.Unused)
                        {
                            slot.OriginVariance = OriginVariance.Invariant;
                        }
                    }

                    item.Queued = true;
                    this.originRequirementQueue.Enqueue(item);
                }
            }
            else if (phase == 2)
            {
                // SPEC 15.3.5, 8.15.2 (DECISIONS R7-M280; PLAN G1801 (12)): an Origin slot still Unused when phase 1 drains is one no
                // position reaches. It is invariant and, being no pair layer's slot, an occurrence in every case, as
                // OriginArgumentOccurrence reads it while pending; its consumers are visited again, so a slot named through it gets that
                // through NestedUse. A slot a position reaches keeps that position's occurrence (R7-M265): at a pair layer's slot its
                // binder's cases alone, and none where only an owner instance names it.
                foreach (var item in this.activeOriginRequirements)
                {
                    var closed = false;
                    for (var i = 0; i < item.Schema.Origins.Count; i++)
                    {
                        var origin = item.Schema.Origins[i];
                        if (origin.Variance == OriginVariance.Unused)
                        {
                            origin.Variance = OriginVariance.Invariant;
                            _ = origin.AbsorbOccurrence(new SlotCases(true, default));
                            closed = true;
                        }
                    }

                    if (closed)
                    {
                        this.QueueDependents(item);
                    }
                }
            }

            while (this.originRequirementQueue.TryDequeue(out var work))
            {
                work.Queued = false;
                if (this.VisitRequirementTypes(work, collectEdges: false))
                {
                    this.QueueDependents(work);
                }
            }
        }
    }

    // Queues each consumer of `work` (its Dependents) not yet queued, after a change to `work`'s schema.
    private void QueueDependents(OriginRequirementWork work)
    {
        for (var i = 0; i < work.Dependents.Count; i++)
        {
            var dependent = work.Dependents[i];
            if (!dependent.Queued)
            {
                dependent.Queued = true;
                this.originRequirementQueue.Enqueue(dependent);
            }
        }
    }

    private bool VisitRequirementTypes(OriginRequirementWork work, bool collectEdges)
    {
        var changed = false;
        if (work.Owner is FunctionKoto function)
        {
            for (var i = 0; i < function.Parameters.Count; i++)
            {
                if (this.ParameterOf(new FnSig(function), i) is { } input)
                {
                    Visit(input, -1);
                }
            }

            if (function.ReturnType is { } returnType && HirTables.TypeOf(returnType) is { } result)
            {
                Visit(result, 1);
            }
        }
        else if (work.Owner is PropertyAccessorKoto accessor)
        {
            var operation = Accessor(accessor);
            if (operation.Receiver is { } receiver)
            {
                Visit(receiver, -1);
            }

            if (operation.Input is { } input)
            {
                Visit(input, -1);
            }

            if (operation.Result is { } result)
            {
                Visit(result, 1);
            }
        }
        else if (work.Owner is DeclarationContainerKoto container && HirTables.Symbol(container) is { Adt: { } shape })
        {
            for (var i = 0; i < shape.Types.Count; i++)
            {
                if (HirTables.TypeOf(shape.Types[i]) is { } type)
                {
                    Visit(type, 1);
                }
            }
        }

        return changed;

        void Visit(BoundType type, int polarity)
        {
            if (collectEdges)
            {
                var query = this.visitedParts.Begin(this.storageVersion);
                try
                {
                    this.CollectRequirementEdges(type, work, query);
                }
                finally
                {
                    this.visitedParts.End(query);
                }
            }
            else
            {
                changed |= this.AccumulateRequirements(type, work.Schema, polarity);
            }
        }
    }

    // The edges from the declarations a Type names to their consumer, each distinct part visited once per call: a part's edge is added
    // once per consumer (its Consumer mark), so a part met again adds nothing (DECISIONS BU-55, BU-58).
    private void CollectRequirementEdges(BoundType type, OriginRequirementWork consumer, uint query)
    {
        if (type.Symbol?.Declaration is { } declaration && OriginRequirementRows.TryGetValue(declaration, out var source) &&
            source.Pass == this.originRequirementPass && source.Consumer != this.originRequirementConsumer)
        {
            source.Consumer = this.originRequirementConsumer;
            source.Dependents.Add(consumer);
        }

        var parts = this.PartsOf(type);
        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (this.FirstVisit(parts.Types[i], query))
            {
                this.CollectRequirementEdges(parts.Types[i], consumer, query);
            }
        }

        // SPEC 15:393 (R7-P7b-3): RequirementPart walks a stored Closure's signature, so the declarations it names are sources too.
        if (type.Kind == BoundTypeKind.Closure && this.ClosureSignature(type) is { } signature && this.FirstVisit(signature, query))
        {
            this.CollectRequirementEdges(signature, consumer, query);
        }
    }

    // SPEC 15.3.5 (DECISIONS BU-44): a conditional slot, the outer Origin of a pair layer of `whole`'s binder, is a use only in that
    // binder's borrow cases: that binder when it admits a borrow and `schema` lists it, every case where the schema lists no such binder (a
    // function's or accessor's use of its Container's), and no use where it admits no borrow.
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

        return use; // Its binders may live in binderScratch until the next NestedUse: AccumulateRequirements reads them first.
    }

    internal sealed class OriginRequirementWork(Koto owner, DeclarationSchema schema)
    {
        internal Koto Owner { get; } = owner;

        internal DeclarationSchema Schema { get; set; } = schema;

        internal List<OriginRequirementWork> Dependents { get; } = new();

        internal uint Pass { get; set; }

        internal uint Consumer { get; set; }

        internal bool Queued { get; set; }
    }

    // PLAN G949 S1-1's freeze of the library's works (FreezeLibrary): a frozen work is never active, since no call counter takes Frozen32,
    // so a program pass's call adds no edge to it and writes neither its Consumer nor its Dependents.
    private void FreezeRequirementWorks()
    {
        foreach (var work in OriginRequirementRows.Rows(this.Library.Kotonoha.Syntax))
        {
            if (work is not null)
            {
                work.Pass = Frozen32;
            }
        }
    }

    /// <summary>The `originRequirementNodes` family's one accessor (DECISIONS BU-220): a kept family, a declaration's Origin requirement
    /// work, made once and reused by each pass (ComputeOriginRequirements), kept in its key node's module's NodeColumns at its SyntaxId.
    /// Its members keep the names its readers use.</summary>
    private readonly struct OriginRequirementRows
    {
        internal static void Add(Koto node, OriginRequirementWork value)
        {
            ref var row = ref HirTables.Of(node).Families.OriginRequirementNodes.Ref(node.SyntaxId);
            row = row is null ? value : throw new ArgumentException($"`originRequirementNodes` already holds a row at `{node}`.", nameof(node));
        }

        internal static PagedColumn<OriginRequirementWork?>.Enumerator Rows(SyntaxTable table) => HirTables.In(table).Families.OriginRequirementNodes.Enumerate();

        internal static bool TryGetValue(Koto node, [NotNullWhen(true)] out OriginRequirementWork? value)
            => (value = node.SyntaxOwner is { } table ? HirTables.In(table).Families.OriginRequirementNodes.Get(node.SyntaxId) : null) is not null;
    }
}
