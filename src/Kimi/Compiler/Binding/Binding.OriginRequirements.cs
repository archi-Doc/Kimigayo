// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly List<OriginRequirementWork> activeOriginRequirements = new();
    private readonly Queue<OriginRequirementWork> originRequirementQueue = new();

    private readonly List<ProblemFact> slotCaseFacts = []; // RecordFailingCase's facts, a kept scratch, so a warm rebind allocates none.

    // SPEC 15.3.5 stored projections, 8.2.3 (G1466 part 2 I2; B1 §1.4): the evaluation's rows in progress, a stack of (projection, scope)
    // (RowUse: a row met again reads none, the text's least uses; a stack past ProjectionBound is Open), and per in-progress depth a kept
    // scratch schema whose one Origin parameter is the Origin a case-1 Type's use is measured for (TypeUse). A depth's scratch is read
    // only at its depth, so an inner row's walk never clears an outer scratch whose rows are still read; both keep their capacity.
    private readonly List<(BoundType Projection, BindingScope Scope)> rowsInProgress = new();
    private readonly List<(OriginParameter[] Slot, DeclarationSchema Schema)> rowSchemas = new();
    private uint originRequirementPass;
    private uint originRequirementConsumer;

    // The words of one binder ordinal beyond 63 (SingleBinder), one array per ordinal, and the buffer NestedUse builds a use's binders
    // into, both reused across passes (OrdinalSet.Union).
    private ulong[]?[] binderSingles = [];
    private ulong[]? binderScratch;

    // SPEC 15.3.5, 8.15.2 (DECISIONS BU-44; G1466 part 2): the one evaluation of a declared slot's Loan requirement, which every reader
    // reads and passes on (RecordFailingCase), never recomputing it: over the Semantics cases `instance` may select, or with no instance
    // its declaration's admitted cases, for the judgment at `site` in its judging `scope`. The readers' one ladder: a decided Strongest
    // failing the reader's row is its Language record; else Rest, no record (SPEC 23.1.2); else Open, the located Unsupported_Kd at the
    // reader's site; else none. The unconditional part joined with the binders' selected cases (a slot without binders reads its
    // unconditional part at once) and with each stored-projection row's use of the slot's argument (RowsAt), which reads `scope` and
    // `site` and gives Rest and Open. The argument is the instance's, as written (Q1-A (c)); one the reader is completing is the Unbound
    // atom no premise names (C4); with no instance, the slot's own Origin. The completion's read (CompleteOrigins) may refuse past the
    // closure limit (ClassOmits; SPEC 8.3.3), as ProjectionSpecification's does.
    internal SlotRange RequirementAt(OriginParameter slot, BoundType? instance, BindingScope scope, QuerySite site)
    {
        var requirement = slot.Requirement;
        var (weakest, strongest) = requirement.Binders.IsEmpty ? (requirement.Unconditional, requirement.Unconditional)
            : this.RequirementOf(requirement, ListingSchema(slot, instance), instance);
        var range = new SlotRange(weakest, strongest, null, false);
        if (requirement.Projections.IsEmpty)
        {
            return range;
        }

        // The instance's Origin arguments as read: an argument the completion owner supplied at the reader's node (D4, completedArguments),
        // or one still null, is the Unbound atom of that node and ordinal, the atom a completing reader's missing argument is.
        var schema = ListingSchema(slot, instance);
        var index = SlotIndex(schema, slot);
        Span<BoundOrigin> single = [BoundOrigin.Static];
        var arguments = instance is null ? default : OccurrenceOrigins(instance, single);
        var completed = instance is null || site.Node is null ? default : this.completedArguments.Of(site.Node);
        var read = instance is null || (completed.IsEmpty && !instance.OriginArguments.Contains(null!)) ? null
            : this.originScratch.Rent(arguments.Length);
        try
        {
            if (read is not null)
            {
                for (var i = 0; i < arguments.Length; i++)
                {
                    read[i] = arguments[i] is null || completed.Next(i) == i ? this.OriginAtom(site.Node!, OriginKind.Unbound, i) : arguments[i];
                }

                arguments = read.AsSpan(0, arguments.Length);
            }

            var x = instance is null ? slot.Origin
                : index < arguments.Length ? arguments[index]
                : this.OriginAtom(site.Node ?? throw new InvalidOperationException("A completing reader names its node (InternalInvariant; G1466 part 2)."), OriginKind.Unbound, index);
            return this.RowsAt(range, schema, requirement.Projections, instance, arguments, slot, x, scope, site);
        }
        finally
        {
            if (read is not null)
            {
                this.originScratch.Return(read, clearArray: true);
            }
        }
    }

    // The schema whose pair slots a slot's binders number (SlotRequirement): the one listing it, its declaring schema for its own slot and
    // the instance's for an inherited copy, which records the nested declaration's own uses (SPEC 6.1.3).
    private static DeclarationSchema ListingSchema(OriginParameter slot, BoundType? instance)
    {
        var declaring = HirTables.Symbol(slot.Origin.Binder!)!.Schema!;
        return ReferenceEquals(declaring.Origins[slot.Slot], slot) || instance?.Symbol?.Schema is not { } listing ? declaring : listing;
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
    // order, where an enclosing declaration's slots follow a nested declaration's own (SPEC 6.1.3), or with no instance (or before a Type
    // is complete) the binder's own pair W, which selects every admitted case.
    private static BoundType Selecting(DeclarationSchema schema, int ordinal, BoundType? instance)
    {
        var k = -1;
        for (var seen = -1; seen < ordinal;)
        {
            seen += schema.GenericSlots[++k].Semantics is null ? 0 : 1;
        }

        var at = (instance?.Symbol?.Schema?.GenericSlots.Count ?? 0) - schema.GenericSlots.Count + k;
        return instance is not null && (uint)at < (uint)instance.Components.Count ? instance.Components[at] : schema.GenericSlots[k].Symbol.WholeType!;
    }

    // The Semantics a case Type takes, a layer's or owner.
    private static SemanticsMask CaseSemantics(BoundType type) => type.Kind == BoundTypeKind.Semantics ? type.Semantics.ToMask() : SemanticsMask.Owner;

    // The Semantics an argument takes in its case `mode` (SelectedCases): a family's case Type's, any other's the case's own.
    private static SemanticsMask Taken(BoundType argument, SemanticsKind mode)
        => argument.Kind == BoundTypeKind.SemanticsAdaptation && FamilyCase(argument, mode) is { } child ? CaseSemantics(child) : mode.ToMask();

    // The Loan class of a Semantics (SPEC 15.3.5): `uniq` for uniq and objuniq, `ref` for ref and objref, `none` otherwise.
    private static LoanRequirement ClassOf(SemanticsMask semantics) => semantics switch
    {
        SemanticsMask.Uniq or SemanticsMask.ObjUniq => LoanRequirement.Uniq,
        SemanticsMask.Ref or SemanticsMask.ObjRef => LoanRequirement.Ref,
        _ => LoanRequirement.None,
    };

    private static LoanRequirement Max(LoanRequirement a, LoanRequirement b) => a < b ? b : a;

    private static LoanRequirement Min(LoanRequirement a, LoanRequirement b) => a < b ? a : b;

    // A slot's index in the schema listing it (ListingSchema); -1 where it lists none.
    private static int SlotIndex(DeclarationSchema schema, OriginParameter slot)
    {
        var index = schema.Origins.Count - 1;
        while (index >= 0 && !ReferenceEquals(schema.Origins[index], slot))
        {
            index--;
        }

        return index;
    }

    // `range` joined componentwise with the use each row of `rows` (ordinals of `schema`'s StoredProjections) makes of `slot`'s argument `x`
    // (B1 §1.4, Reading a row): the row's projection with `instance`'s Type arguments and its Origin arguments as read (`arguments`)
    // substituted, each Origin as written (with no instance, the declaration's own formals), read in `scope` (RowUse). A position naming
    // the slot alone measures `x`; one naming it in an intersection measures that position's whole substituted Origin (F's G-a: `static
    // and v.b` is `v.b`; the text's "an intersection passed as an argument gives its use to each operand"), joined over the positions.
    private SlotRange RowsAt(SlotRange range, DeclarationSchema schema, OrdinalSet rows, BoundType? instance, ReadOnlySpan<BoundOrigin> arguments, OriginParameter slot, BoundOrigin x, BindingScope scope, QuerySite site)
    {
        for (var row = rows.Next(0); row >= 0; row = rows.Next(row + 1))
        {
            var projection = schema.StoredProjections[row].Projection;
            var read = projection is null || instance is null ? projection
                : this.SubstituteType(projection, instance.Symbol!.Declaration, (BoundType[])instance.Components, default, arguments)
                    ?? throw new InvalidOperationException("A stored projection substitutes under its declaration's instance (InternalInvariant; G1466 part 2).");
            range = Join(range, this.RowUse(read, x, scope, site));
            if (projection is null || instance is null)
            {
                continue;
            }

            foreach (var position in this.SummaryOf(projection).Nodes)
            {
                if (position.Kind == OriginKind.Intersection && Names(position, schema, slot))
                {
                    var whole = this.SubstituteStoredOrigin(position, instance.Symbol!.Declaration, arguments);
                    range = Join(range, this.RowUse(read, whole, scope, site));
                }
            }
        }

        return range;

        static SlotRange Join(SlotRange a, SlotRange b) => new(Max(a.Weakest, b.Weakest), Max(a.Strongest, b.Strongest), a.Rest ?? b.Rest, a.Open || b.Open);

        // Whether an intersection position names the slot among its operands (SlotMatch).
        static bool Names(BoundOrigin position, DeclarationSchema schema, OriginParameter slot)
        {
            foreach (var named in new SlotMatch(position, schema))
            {
                if (ReferenceEquals(named, slot))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // The use a row's projection, read in `scope`, makes of `x` (SPEC 15.3.5's three cases; B1 §1.4, §1.8 with F's D-a): the cut (no
    // projection) and a stack past ProjectionBound are Open; a rested projection rests on its record (R7-M275); a projection in
    // progress in `scope`, its Origin arguments aside, reads none; else ProjectionReading's outcome: a Type, case 1 (TypeUse); Failed,
    // Rest on its record; Undecided, Open; no Type (`Pending` never read), the case-2 query (TypeIdentity.ClassOmits): true none (case
    // 2), false `uniq` in some case (case 3), and a class not One (Limit, Unsupported, Unproven, Cyclic, Conflict) Rest on the scope's
    // record (every state has one, H6): the premise error RecordIdentityPremiseError records, or, for a Limit ClassOmits answers past
    // the closure limit (SPEC 8.3.3), the declaration's refusal (RefuseProof).
    private SlotRange RowUse(BoundType? projection, BoundOrigin x, BindingScope scope, QuerySite site)
    {
        if (projection is null || this.rowsInProgress.Count >= ProjectionBound)
        {
            return new(LoanRequirement.None, LoanRequirement.None, null, true);
        }

        if (projection.Kind == BoundTypeKind.RestedProjection)
        {
            return new(LoanRequirement.None, LoanRequirement.None, projection.Rest, false);
        }

        foreach (var (held, heldScope) in this.rowsInProgress)
        {
            if (ReferenceEquals(heldScope, scope) && SameErased(held, projection))
            {
                return default;
            }
        }

        this.rowsInProgress.Add((projection, scope));
        try
        {
            var outcome = this.ProjectionReading(projection, scope, site);
            if (outcome.Type is { } type)
            {
                // A selected binding is in its subject declaration's terms (ProjectionOutcome): read under its Subject, as ContractTypeCore
                // does; an instance refused there has no decided value (B1 §1.8: Open).
                var read = outcome.Subject is { } subject ? this.StoredType(type, subject) : type;
                return read is null ? new(LoanRequirement.None, LoanRequirement.None, null, true) : this.TypeUse(read, x, scope, site);
            }

            if (outcome.Failed)
            {
                return new(LoanRequirement.None, LoanRequirement.None, outcome.Rest ?? throw new InvalidOperationException("A Failed outcome rests on a record (InternalInvariant; R7-M233)."), false);
            }

            if (outcome.Undecided)
            {
                return new(LoanRequirement.None, LoanRequirement.None, null, true);
            }

            var omits = this.ClassOmits(projection, x, scope, out var state);
            return state != IdentityClasses.One ? new(LoanRequirement.None, LoanRequirement.None, scope.Owner, false)
                : new(LoanRequirement.None, omits ? LoanRequirement.None : LoanRequirement.Uniq, null, false);
        }
        finally
        {
            this.rowsInProgress.RemoveAt(this.rowsInProgress.Count - 1);
        }

        // The same projection, its Origin arguments aside (B1 §1.4's in-progress set): its kind, declaration and components (interned).
        static bool SameErased(BoundType a, BoundType b)
        {
            if (a.Kind != b.Kind || !ReferenceEquals(a.Symbol, b.Symbol) || a.Components.Count != b.Components.Count)
            {
                return false;
            }

            for (var i = 0; i < a.Components.Count; i++)
            {
                if (!ReferenceEquals(a.Components[i], b.Components[i]))
                {
                    return false;
                }
            }

            return true;
        }
    }

    // Case 1 (SPEC 15.3.5, B1 §1.4): the use a Type makes of `x`, the requirement walk's one entry over it at Stored
    // (AccumulateRequirements) into the current depth's kept scratch schema, whose one Origin parameter is `x`: its unconditional part (a
    // scratch lists no pair binder, so ConditionalUse gives a pair layer's strongest class) joined with its own rows, judged again by this
    // evaluation in `scope` (RowsAt, no instance).
    private SlotRange TypeUse(BoundType type, BoundOrigin x, BindingScope scope, QuerySite site)
    {
        var depth = this.rowsInProgress.Count - 1;
        if (depth == this.rowSchemas.Count)
        {
            var one = new OriginParameter[1];
            this.rowSchemas.Add((one, new DeclarationSchema([], one)));
        }

        var (slots, schema) = this.rowSchemas[depth];
        if (slots[0] is not { } slot || !ReferenceEquals(slot.Origin, x))
        {
            slots[0] = slot = new OriginParameter(x.Name, 0, x, default);
        }

        slot.ResetRequirement();
        schema.ResetRows();
        this.AccumulateRequirements(type, schema, 1, site.Node ?? throw new InvalidOperationException("A reader names its node (InternalInvariant; G1466 part 2)."), 0);
        var requirement = slot.Requirement;
        var range = new SlotRange(requirement.Unconditional, requirement.Unconditional, null, false);
        return requirement.Projections.IsEmpty ? range : this.RowsAt(range, schema, requirement.Projections, null, default, slot, x, scope, site);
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
                work.Schema.Work = -1;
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
                schema.Origins[0].Requirement = new(LoanRequirement.Ref, default, default);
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
            schema.Work = this.activeOriginRequirements.Count;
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
                        if (origin.Variance != OriginVariance.Unused && item.Owner is DeclarationContainerKoto && origin.Requirement == default && !origin.InStoredSignature)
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
                            _ = origin.AbsorbOccurrence(new SlotRequirement(LoanRequirement.Ref, default, default));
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
                    Visit(input, -1, function.Parameters[i].Type, i);
                }
            }

            if (function.ReturnType is { } returnType && HirTables.TypeOf(returnType) is { } result)
            {
                Visit(result, 1, returnType, function.Parameters.Count);
            }
        }
        else if (work.Owner is PropertyAccessorKoto accessor)
        {
            var operation = Accessor(accessor);
            if (operation.Receiver is { } receiver)
            {
                Visit(receiver, -1, accessor, 0);
            }

            if (operation.Input is { } input)
            {
                Visit(input, -1, accessor, 0);
            }

            if (operation.Result is { } result)
            {
                Visit(result, 1, accessor, 0);
            }
        }
        else if (work.Owner is DeclarationContainerKoto container && HirTables.Symbol(container) is { Adt: { } shape })
        {
            for (var i = 0; i < shape.Types.Count; i++)
            {
                if (HirTables.TypeOf(shape.Types[i]) is { } type)
                {
                    Visit(type, 1, shape.Types[i], i);
                }
            }
        }

        return changed;

        // `site`, the visit's node, is where its stored-projection rows are (G1466 part 2): a Field's Type, a parameter, a result, an
        // accessor; `siteIndex` its ordinal among the owner's sites (one per node), which keys the rows.
        void Visit(BoundType type, int polarity, Koto site, int siteIndex)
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
                changed |= this.AccumulateRequirements(type, work.Schema, polarity, site, siteIndex);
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
    // binder's borrow cases: that binder when it admits a borrow and `schema` lists it, its strongest class in every case where the schema
    // lists no such binder (a function's or accessor's use of its Container's), and no use where it admits no borrow.
    private SlotRequirement ConditionalUse(DeclarationSchema schema, BoundType whole)
    {
        var strongest = this.ClassRange(whole).Strongest;
        var ordinal = strongest == LoanRequirement.None ? -1 : PairOrdinal(schema, whole);
        return ordinal < 0 ? new(strongest, default, default) : new(LoanRequirement.None, this.SingleBinder(ordinal), default);
    }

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

    // A nested slot's requirement as a use in `outer` (SPEC 15.3.5): its unconditional part, and per binder of it the instance's argument:
    // a pair layer is a conditional use of its own binder (ConditionalUse), any other its strongest class (none for a Type parameter or
    // projection, which selects no case). Its stored-projection rows are not mapped through it (G1466 part 2: one path per row).
    private SlotRequirement NestedUse(SlotRequirement nested, BoundType instance, DeclarationSchema outer)
    {
        var use = new SlotRequirement(nested.Unconditional, default, default);
        for (var ordinal = nested.Binders.Next(0); ordinal >= 0; ordinal = nested.Binders.Next(ordinal + 1))
        {
            var argument = Selecting(instance.Symbol!.Schema!, ordinal, instance);
            var part = TryPairLayer(argument, out var whole, out _) ? this.ConditionalUse(outer, whole) : new(this.ClassRange(argument).Strongest, default, default);
            use = new(Max(use.Unconditional, part.Unconditional), use.Binders.Union(part.Binders, ref this.binderScratch, out _), default);
        }

        return use; // Its binders may live in binderScratch until the next NestedUse: AccumulateRequirements reads them first.
    }

    // The requirement over the cases `instance` selects of the binders in `requirement`, ordinals of `schema` (RequirementAt): the unconditional
    // part joined per binder with the classes of its selected cases; an argument selecting none leaves no case, which claims nothing,
    // neither Phantom nor `uniq` (Uniq, None).
    private (LoanRequirement Weakest, LoanRequirement Strongest) RequirementOf(SlotRequirement requirement, DeclarationSchema schema, BoundType? instance)
    {
        var weakest = requirement.Unconditional;
        var strongest = weakest;
        for (var ordinal = requirement.Binders.Next(0); ordinal >= 0; ordinal = requirement.Binders.Next(ordinal + 1))
        {
            var (least, most) = this.ClassRange(Selecting(schema, ordinal, instance));
            if (least > most)
            {
                return (LoanRequirement.Uniq, LoanRequirement.None);
            }

            (weakest, strongest) = (Max(weakest, least), Max(strongest, most));
        }

        return (weakest, strongest);
    }

    // The Semantics cases an argument of a pair slot selects (SPEC 8.15.2), by the Semantics of the binder naming each (`binder`): a pair
    // layer's admitted set and a family's, by their pair binder; a concrete Type's own Semantics, by none; no case for a Type parameter or
    // projection, which never passes formation. Each case takes the Semantics Taken gives.
    private SemanticsMask SelectedCases(BoundType argument, out BindingSymbol? binder)
    {
        binder = argument.Symbol;
        if (argument.Kind == BoundTypeKind.SemanticsAdaptation)
        {
            return (SemanticsMask)argument.Length;
        }

        if (TryPairLayer(argument, out _, out _))
        {
            return this.LayerAdmitted(argument);
        }

        binder = null;
        return argument.IsAbstractType
            ? SemanticsMask.None : CaseSemantics(argument);
    }

    // The weakest and strongest Loan class over the cases an argument selects (SelectedCases, Taken); over no case (uniq, none).
    private (LoanRequirement Weakest, LoanRequirement Strongest) ClassRange(BoundType argument)
    {
        var cases = this.SelectedCases(argument, out _);
        var weakest = LoanRequirement.Uniq;
        var strongest = LoanRequirement.None;
        foreach (var mode in SemanticsOrder)
        {
            if ((cases & mode.ToMask()) != 0)
            {
                var loan = ClassOf(Taken(argument, mode));
                (weakest, strongest) = (Min(weakest, loan), Max(strongest, loan));
            }
        }

        return (weakest, strongest);
    }

    // SPEC 23.1.2, 15.3.5 (DECISIONS BU-44; R7-E4 E4c): a slot case's record at `node`, a slot whose requirement is `uniq` in some case
    // of `instance` (a `during static` uniq slot), by position (ReportOriginSlotCase): the declaration of the schema listing the slot
    // (ListingSchema; Related, role 0) with the instance (Instance) when there is one; Reason 1 the failing row (`uniq`), the slot's index
    // in that schema above bit 8; then one Reason per binder of the slot's requirement, in its order, always present: that binder's `uniq`
    // cases where the instance leaves them open (SelectedCases: a pair layer's or a family's, or the declaring binder with no instance) and
    // they are some but not all of its cases, else 0, as the concrete twin's record names none, with the binder's ordinal above bit 16, so
    // the adapter reads the record's facts alone. `range` is the slot's range its reader judged by (RequirementAt), never a recompute.
    private void RecordFailingCase(Koto node, OriginParameter slot, BoundType? instance, SlotRange range)
    {
        var schema = ListingSchema(slot, instance);
        var index = SlotIndex(schema, slot);
        if (index < 0)
        {
            this.Fail(node, BindingFailure.Internal); // Every caller reads the slot from the schema listing it.
            return;
        }

        var declaration = ReferenceEquals(schema, HirTables.Symbol(slot.Origin.Binder!)!.Schema) ? slot.Origin.Binder! : instance!.Symbol!.Declaration!;
        var (related, subject) = (this.FactSite(declaration), SourceRef.Of(node));
        var facts = this.slotCaseFacts;
        facts.Clear();
        facts.Add(new(ProblemFactKind.Related, related, 0));
        if (instance is not null)
        {
            facts.Add(new(ProblemFactKind.Instance, related, this.report.Keep(instance)));
        }

        facts.Add(new(ProblemFactKind.Reason, subject, (long)LoanRequirement.Uniq | ((long)index << 8)));
        var binders = slot.Requirement.Binders;
        for (var ordinal = binders.Next(0); ordinal >= 0; ordinal = binders.Next(ordinal + 1))
        {
            var argument = Selecting(schema, ordinal, instance);
            var modes = this.SelectedCases(argument, out var binder);
            var named = SemanticsMask.None;
            foreach (var mode in SemanticsOrder)
            {
                if (range.Weakest != range.Strongest && binder is not null && (modes & mode.ToMask()) != 0 &&
                    ClassOf(Taken(argument, mode)) == LoanRequirement.Uniq)
                {
                    named |= mode.ToMask();
                }
            }

            facts.Add(new(ProblemFactKind.Reason, subject, (long)(named == modes ? SemanticsMask.None : named) | ((long)ordinal << 16))); // Every case fails: none named.
        }

        this.Record(node, BindingFailure.InvalidOrigin, CollectionsMarshal.AsSpan(facts));
    }

    // SPEC 15.2.3 (G1466 part 2, F's D-d): a fixed-argument row's record at its site (ValidateFixedRows), RecordFailingCase's shape with
    // no instance and no binder Reasons: the associated declaration whose Origin parameter the fixed argument binds (Related, role 0) and
    // Reason 1 the failing row (`uniq`) with that argument's ordinal above bit 8. Numbered (RecordNumbered): two rows at one site with
    // other facts are two problems.
    private void RecordFixedRow(Koto site, BoundType projection, int ordinal)
    {
        var facts = this.slotCaseFacts;
        facts.Clear();
        facts.Add(new(ProblemFactKind.Related, this.FactSite(projection.Symbol!.Declaration!), 0));
        facts.Add(new(ProblemFactKind.Reason, SourceRef.Of(site), (long)LoanRequirement.Uniq | ((long)ordinal << 8)));
        this.RecordNumbered(site, BindingFailure.InvalidOrigin, CollectionsMarshal.AsSpan(facts));
    }

    /// <summary>A slot's requirement range at one reading (RequirementAt; SPEC 15.3.5, G1466 part 2): the join of its unconditional part,
    /// its binders' selected cases and its stored-projection rows' uses, componentwise.</summary>
    /// <param name="Weakest">The weakest requirement over the cases: `none` is Phantom in some case.</param>
    /// <param name="Strongest">The strongest: `uniq` is exclusive in some case.</param>
    /// <param name="Rest">A failed input's record some row rests on (SPEC 23.1.2), or null.</param>
    /// <param name="Open">Whether a row has no decided value (the cut), so the reader's site takes the located Unsupported_Kd.</param>
    internal readonly record struct SlotRange(LoanRequirement Weakest, LoanRequirement Strongest, Koto? Rest, bool Open)
    {
        /// <summary>Gets a value indicating whether the readers' ladder's third step holds (B1 §1.3): a row with no decided value and no
        /// rest (the cut), so the reader's site takes the located Unsupported_Kd.</summary>
        internal bool LocatedLimit => this.Rest is null && this.Open;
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
